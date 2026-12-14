using System.Globalization;
using System.Text.Json.Nodes;
using static BaoLai.Store;

namespace BaoLai;

/// <summary>Employee-core satellite workflows: Candidate conversion to employee and automated monthly payroll.</summary>
public static class HrExtensions
{
    static string Role(HttpContext c) => ((Dictionary<string, object>)c.Items["user"]!)["role"].ToString()!;
    static string Actor(HttpContext c) => ((Dictionary<string, object>)c.Items["user"]!)["username"].ToString()!;
    static IResult Error(string text, int status = 400) => Results.Json(new { error = text }, statusCode: status);

    public static void MapHrExtensions(this WebApplication app, Store db)
    {
        // Convert an approved candidate directly into an Employee Core record + onboarding checklist atomically.
        app.MapPost("/api/candidates/{id}/convert", (HttpContext ctx, string id, JsonObject input) =>
        {
            if (Role(ctx) is not ("admin" or "hr"))
                return Error("Bạn không có quyền tiếp nhận ứng viên.", 403);

            lock (db.Gate)
            {
                var candidate = db.Record(id);
                if (candidate?.S("kind") != "candidates") return Error("Không tìm thấy hồ sơ ứng viên.", 404);
                if (candidate.S("convertedEmployeeId") != "")
                    return Error("Ứng viên này đã được tiếp nhận thành nhân viên.", 409);

                var code = input.S("code");
                var joinDate = input.S("joinDate") == "" ? Domain.Today.ToString("yyyy-MM-dd") : input.S("joinDate");
                var status = input.S("status") == "" ? "Thử việc" : input.S("status");
                if (code == "") return Error("Cần nhập mã nhân viên cho hồ sơ mới.");

                var employeeId = Guid.NewGuid().ToString();
                var now = DateTimeOffset.UtcNow.ToString("O");
                var emp = new JsonObject
                {
                    ["id"] = employeeId,
                    ["kind"] = "employees",
                    ["version"] = 1,
                    ["updatedAt"] = now,
                    ["code"] = code,
                    ["name"] = candidate.S("fullName"),
                    ["gender"] = candidate.S("gender"),
                    ["birthDate"] = candidate.S("birthDate"),
                    ["phone"] = candidate.S("phone"),
                    ["personalEmail"] = candidate.S("email"),
                    ["department"] = input.S("department") != "" ? input.S("department") : candidate.S("department"),
                    ["position"] = input.S("position") != "" ? input.S("position") : candidate.S("position"),
                    ["source"] = candidate.S("source"),
                    ["joinDate"] = joinDate,
                    ["status"] = status,
                    ["notes"] = string.IsNullOrWhiteSpace(candidate.S("notes"))
                        ? "Tiếp nhận từ tuyển dụng."
                        : "Tiếp nhận từ tuyển dụng. " + candidate.S("notes")
                };

                if (status == "Thử việc" && DateOnly.TryParseExact(joinDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var jd))
                {
                    var probDays = int.TryParse(db.Rules().S("probationDays"), out var pd) && pd is >= 1 and <= 365 ? pd : 60;
                    emp["probationStart"] = joinDate;
                    emp["probationEnd"] = jd.AddDays(probDays).ToString("yyyy-MM-dd");
                }

                var assignmentError = HrOperations.ValidateAssignment(emp, db, null);
                if (assignmentError != null) return Error(assignmentError);
                var validationError = Domain.Validate("employees", emp, db, employeeId);
                if (validationError != null) return Error(validationError);

                var updatedCandidate = (JsonObject)candidate.DeepClone();
                updatedCandidate["stage"] = "Đã nhận việc";
                updatedCandidate["convertedEmployeeId"] = employeeId;
                updatedCandidate["convertedEmployeeCode"] = code;
                updatedCandidate["version"] = (candidate["version"]?.GetValue<int>() ?? 0) + 1;
                updatedCandidate["updatedAt"] = now;

                using var c = db.Open();
                using var tx = Begin(c);
                HrOperations.Write(c, emp);
                HrOperations.Write(c, updatedCandidate);
                Audit(c, Actor(ctx), "Tiếp nhận ứng viên thành nhân viên", employeeId, candidate.ToJsonString(), emp.ToJsonString());
                HrOperations.CreateChecklist(c, db, employeeId, "onboarding", joinDate, "", Actor(ctx));
                tx.Commit();

                return Results.Json(new JsonObject
                {
                    ["employee"] = new HrSnapshot(db).Employee(emp),
                    ["candidate"] = updatedCandidate
                });
            }
        });

        // Read monthly payroll records filtered by period (yyyy-MM)
        app.MapGet("/api/payroll", (HttpContext ctx, string? period) =>
        {
            if (Role(ctx) == "viewer") return Error("Tài khoản chỉ xem không có quyền truy cập bảng lương.", 403);
            lock (db.Gate)
            {
                var snapshot = new HrSnapshot(db);
                var list = snapshot.Data["payroll"]
                    .Where(r => string.IsNullOrWhiteSpace(period) || r.S("period") == period.Trim())
                    .OrderBy(r => r.S("employeeCode"))
                    .Select(r =>
                    {
                        var copy = (JsonObject)r.DeepClone();
                        if (snapshot.FindById(copy.S("employeeId")) is JsonObject emp)
                        {
                            copy["employeeCode"] = emp.S("code");
                            copy["employeeName"] = emp.S("code") + " — " + emp.S("name");
                        }
                        return (JsonNode)copy;
                    }).ToArray();
                return Results.Json(new JsonArray(list));
            }
        });

        // Auto-generate monthly payroll directly from Employee Core (salary, contracts, leaves, discipline, dependents) + optional attendance overrides.
        app.MapPost("/api/payroll/generate", (HttpContext ctx, JsonObject input) =>
        {
            if (Role(ctx) != "admin") return Error("Chỉ quản trị viên được lập bảng lương tháng.", 403);

            var period = input.S("period");
            if (!DateOnly.TryParseExact(period + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var monthStart))
                return Error("Kỳ lương cần có dạng yyyy-MM (ví dụ 2026-12).");

            var monthEnd = new DateOnly(monthStart.Year, monthStart.Month, DateTime.DaysInMonth(monthStart.Year, monthStart.Month));
            var standardDays = input.Num("standardDays");
            if (standardDays <= 0m || standardDays > 31m) standardDays = 26m;

            var attendance = input["attendance"] as JsonObject;

            lock (db.Gate)
            {
                var snapshot = new HrSnapshot(db);
                var existingByEmp = snapshot.Data["payroll"]
                    .Where(p => p.S("period") == period)
                    .ToDictionary(p => p.S("employeeId"), StringComparer.Ordinal);

                if (existingByEmp.Values.Any(p => p.S("status") is "Đã chốt" or "Đã chi trả"))
                    return Error($"Kỳ lương {period} đã chốt hoặc đã chi trả. Không thể ghi đè tự động.", 409);

                var employees = snapshot.Data["employees"].Select(snapshot.Employee).ToList();
                var generated = new List<JsonObject>();
                var now = DateTimeOffset.UtcNow.ToString("O");

                foreach (var e in employees)
                {
                    var empId = e.S("id");
                    var code = e.S("code");
                    var status = e.S("status");

                    // Skip employees who resigned before this month started, or joined after this month ended
                    if (e.D("joinDate") is DateOnly jd && jd > monthEnd) continue;
                    if (status == "Đã nghỉ")
                    {
                        var leftEvent = snapshot.For("statuses", empId).FirstOrDefault(s => s.S("status") == "Đã nghỉ");
                        if (leftEvent?.D("effectiveDate") is DateOnly ld && ld < monthStart) continue;
                    }

                    // 1. Salary effective in this period (latest effectiveDate <= monthEnd)
                    var sal = snapshot.For("salary", empId).FirstOrDefault(s => s.D("effectiveDate") <= monthEnd);
                    var currentSalary = sal?.Num("currentSalary") ?? e.Num("currentSalary");
                    var baseSalary = sal?.Num("baseSalary") ?? e.Num("baseSalary");
                    if (baseSalary <= 0m && currentSalary > 0m) baseSalary = currentSalary;
                    var kpi = sal?.Num("kpi") ?? e.Num("kpi");
                    var allowance = sal?.Num("allowance") ?? e.Num("allowance");
                    if (currentSalary <= 0m) currentSalary = baseSalary + kpi + allowance;

                    // 2. Insurance salary from active contract in period (fallback baseSalary)
                    var contract = snapshot.For("contracts", empId)
                        .FirstOrDefault(ct => ct.S("type") != "Phụ lục" && ct.S("signed") == "Đã ký"
                            && ct.D("startDate") <= monthEnd && (ct.D("endDate") == null || ct.D("endDate") >= monthStart));
                    var insSalary = contract?.Num("insuranceSalary") ?? 0m;
                    if (insSalary <= 0m) insSalary = baseSalary;

                    // 3. Approved leaves overlapping this period
                    decimal paidLeaveDays = 0m, unpaidLeaveDays = 0m;
                    foreach (var lv in snapshot.For("leaves", empId))
                    {
                        var disp = snapshot.DisplayRecord(lv);
                        if (disp.S("status") != "Đã duyệt") continue;
                        if (disp.D("startDate") is not DateOnly ls || disp.D("endDate") is not DateOnly le) continue;
                        if (le < monthStart || ls > monthEnd) continue;
                        var overlapStart = ls < monthStart ? monthStart : ls;
                        var overlapEnd = le > monthEnd ? monthEnd : le;
                        var overlapDays = (overlapStart == ls && overlapEnd == le && disp.Num("days") > 0m)
                            ? disp.Num("days")
                            : Domain.CountWorkingDays(overlapStart, overlapEnd);
                        if (disp.S("paid") == "Không" || disp.S("leaveType") == "Nghỉ không lương")
                            unpaidLeaveDays += overlapDays;
                        else
                            paidLeaveDays += overlapDays;
                    }

                    // 4. Rewards & disciplinary fines in period
                    decimal bonus = 0m, deduction = 0m;
                    foreach (var d in snapshot.For("discipline", empId))
                    {
                        var evDate = d.D("effectiveDate") ?? d.D("eventDate");
                        if (evDate is not DateOnly dt || dt < monthStart || dt > monthEnd) continue;
                        var amt = d.Num("rewardAmount");
                        if (amt <= 0m) continue;
                        if (d.S("recordType") == "Khen thưởng") bonus += amt;
                        else deduction += amt;
                    }

                    // 5. Attendance override (optional Excel import)
                    decimal workedDays = Math.Max(0m, standardDays - paidLeaveDays - unpaidLeaveDays);
                    if (attendance?[code] is JsonObject att)
                    {
                        if (att["workedDays"] != null && decimal.TryParse(att["workedDays"]!.ToString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var wd) && wd >= 0m)
                            workedDays = wd;
                        if (att["bonus"] != null && decimal.TryParse(att["bonus"]!.ToString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var extraBonus) && extraBonus > 0m)
                            bonus += extraBonus;
                        if (att["deduction"] != null && decimal.TryParse(att["deduction"]!.ToString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var extraDed) && extraDed > 0m)
                            deduction += extraDed;
                    }

                    var paidRatio = standardDays > 0m ? Math.Min(1.5m, (workedDays + paidLeaveDays) / standardDays) : 1m;
                    var grossSalary = Math.Round(currentSalary * paidRatio + bonus, 0, MidpointRounding.AwayFromZero);

                    // 6. Social Insurance (BHXH 8% + BHYT 1.5% + BHTN 1% = 10.5% employee; 21.5% employer)
                    // Exempt during probation or if unpaid leave >= 14 working days in month
                    var insuranceApplies = status != "Thử việc" && contract?.S("type") != "Thử việc" && unpaidLeaveDays < 14m && insSalary > 0m;
                    var bhxhEmp = insuranceApplies ? Math.Round(insSalary * 0.08m, 0, MidpointRounding.AwayFromZero) : 0m;
                    var bhytEmp = insuranceApplies ? Math.Round(insSalary * 0.015m, 0, MidpointRounding.AwayFromZero) : 0m;
                    var bhtnEmp = insuranceApplies ? Math.Round(insSalary * 0.01m, 0, MidpointRounding.AwayFromZero) : 0m;
                    var insuranceEmployer = insuranceApplies ? Math.Round(insSalary * 0.215m, 0, MidpointRounding.AwayFromZero) : 0m;

                    // 7. Tax dependents effective in this period
                    var dependentCount = snapshot.For("dependents", empId).Count(dep =>
                        dep.S("isTaxDependent") == "Có"
                        && (dep.D("deductionStart") == null || dep.D("deductionStart") <= monthEnd)
                        && (dep.D("deductionEnd") == null || dep.D("deductionEnd") >= monthStart));

                    // 8. Vietnam progressive PIT (personal deduction 11M + 4.4M per dependent)
                    var personalDeduction = 11_000_000m + dependentCount * 4_400_000m;
                    var taxableIncome = Math.Max(0m, grossSalary - bhxhEmp - bhytEmp - bhtnEmp - personalDeduction);
                    var pitTax = Domain.CalculateVietnamesePitTax(taxableIncome);
                    var netSalary = Math.Max(0m, grossSalary - bhxhEmp - bhytEmp - bhtnEmp - pitTax - deduction);

                    var existing = existingByEmp.GetValueOrDefault(empId);
                    var row = new JsonObject
                    {
                        ["id"] = existing?.S("id") ?? Guid.NewGuid().ToString(),
                        ["kind"] = "payroll",
                        ["employeeId"] = empId,
                        ["employeeCode"] = code,
                        ["employeeName"] = code + " — " + e.S("name"),
                        ["department"] = e.S("department"),
                        ["position"] = e.S("position"),
                        ["period"] = period,
                        ["standardDays"] = standardDays.ToString(CultureInfo.InvariantCulture),
                        ["workedDays"] = workedDays.ToString(CultureInfo.InvariantCulture),
                        ["paidLeaveDays"] = paidLeaveDays.ToString(CultureInfo.InvariantCulture),
                        ["unpaidLeaveDays"] = unpaidLeaveDays.ToString(CultureInfo.InvariantCulture),
                        ["baseSalary"] = baseSalary.ToString(CultureInfo.InvariantCulture),
                        ["kpi"] = kpi.ToString(CultureInfo.InvariantCulture),
                        ["allowance"] = allowance.ToString(CultureInfo.InvariantCulture),
                        ["insuranceSalary"] = (insuranceApplies ? insSalary : 0m).ToString(CultureInfo.InvariantCulture),
                        ["bonus"] = bonus.ToString(CultureInfo.InvariantCulture),
                        ["deduction"] = deduction.ToString(CultureInfo.InvariantCulture),
                        ["grossSalary"] = grossSalary.ToString(CultureInfo.InvariantCulture),
                        ["bhxhEmployee"] = bhxhEmp.ToString(CultureInfo.InvariantCulture),
                        ["bhytEmployee"] = bhytEmp.ToString(CultureInfo.InvariantCulture),
                        ["bhtnEmployee"] = bhtnEmp.ToString(CultureInfo.InvariantCulture),
                        ["insuranceEmployer"] = insuranceEmployer.ToString(CultureInfo.InvariantCulture),
                        ["dependentCount"] = dependentCount,
                        ["taxableIncome"] = taxableIncome.ToString(CultureInfo.InvariantCulture),
                        ["pitTax"] = pitTax.ToString(CultureInfo.InvariantCulture),
                        ["netSalary"] = netSalary.ToString(CultureInfo.InvariantCulture),
                        ["bankAccount"] = e.S("bankAccount"),
                        ["bank"] = e.S("bank"),
                        ["status"] = "Nháp",
                        ["notes"] = existing?.S("notes") ?? "",
                        ["version"] = (existing?["version"]?.GetValue<int>() ?? 0) + 1,
                        ["updatedAt"] = now
                    };
                    generated.Add(row);
                }

                using var c = db.Open();
                using var tx = Begin(c);
                foreach (var row in generated)
                {
                    HrOperations.Write(c, row);
                }
                Audit(c, Actor(ctx), "Lập bảng lương tháng", period, "", new JsonObject { ["period"] = period, ["count"] = generated.Count }.ToJsonString());
                tx.Commit();

                return Results.Json(new JsonObject
                {
                    ["period"] = period,
                    ["count"] = generated.Count,
                    ["rows"] = new JsonArray(generated.Select(r => (JsonNode)r).ToArray())
                });
            }
        });

        // Lock or mark paid for a payroll period
        app.MapPost("/api/payroll/lock", (HttpContext ctx, JsonObject input) =>
        {
            if (Role(ctx) != "admin") return Error("Chỉ quản trị viên được chốt bảng lương.", 403);
            var period = input.S("period");
            var targetStatus = input.S("status") == "Đã chi trả" ? "Đã chi trả" : "Đã chốt";

            lock (db.Gate)
            {
                var rows = db.Records("payroll").Where(r => r.S("period") == period).ToList();
                if (rows.Count == 0) return Error($"Chưa có bảng lương cho kỳ {period}.", 404);

                var now = DateTimeOffset.UtcNow.ToString("O");
                using var c = db.Open();
                using var tx = Begin(c);
                foreach (var r in rows)
                {
                    var updated = (JsonObject)r.DeepClone();
                    updated["status"] = targetStatus;
                    updated["version"] = (r["version"]?.GetValue<int>() ?? 0) + 1;
                    updated["updatedAt"] = now;
                    HrOperations.Write(c, updated);
                }
                Audit(c, Actor(ctx), "Chốt bảng lương", period, "", new JsonObject { ["period"] = period, ["status"] = targetStatus, ["count"] = rows.Count }.ToJsonString());
                tx.Commit();
                return Results.Json(new JsonObject { ["period"] = period, ["status"] = targetStatus, ["count"] = rows.Count });
            }
        });
    }
}
