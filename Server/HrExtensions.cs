using System.Globalization;
using System.Text.Json.Nodes;
using static BaoLai.Store;

namespace BaoLai;

/// <summary>Employee-core satellite workflows: Candidate conversion, Monthly Attendance & OT aggregation, Automated Payroll (2026 VN PIT/BHXH/KPI/Advances), and Annual PIT Settlement (05/QTT-TNCN).</summary>
public static class HrExtensions
{
    static string Role(HttpContext c) => ((Dictionary<string, object>)c.Items["user"]!)["role"].ToString()!;
    static string Actor(HttpContext c) => ((Dictionary<string, object>)c.Items["user"]!)["username"].ToString()!;
    static IResult Error(string text, int status = 400) => Results.Json(new { error = text }, statusCode: status);

    static decimal RuleDecimal(JsonObject rules, string key, decimal fallback) =>
        rules[key] != null && decimal.TryParse(rules[key]!.ToString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var val)
            ? val
            : fallback;

    static (decimal PaidLeave, decimal UnpaidLeave) ApprovedLeavesInPeriod(HrSnapshot snapshot, string empId, DateOnly monthStart, DateOnly monthEnd)
    {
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
        return (paidLeaveDays, unpaidLeaveDays);
    }

    static (decimal Weekday, decimal Weekend, decimal Holiday) ApprovedOvertimeInPeriod(HrSnapshot snapshot, string empId, DateOnly monthStart, DateOnly monthEnd)
    {
        decimal weekday = 0m, weekend = 0m, holiday = 0m;
        foreach (var ot in snapshot.For("overtime", empId))
        {
            var disp = snapshot.DisplayRecord(ot);
            if (disp.S("status") != "Đã duyệt") continue;
            if (disp.D("workDate") is not DateOnly wd || wd < monthStart || wd > monthEnd) continue;
            var hrs = disp.Num("hours");
            if (hrs <= 0m) continue;
            var mult = Domain.OvertimeMultiplier(disp.S("otType"));
            if (mult >= 3.0m) holiday += hrs;
            else if (mult >= 2.0m) weekend += hrs;
            else weekday += hrs;
        }
        return (weekday, weekend, holiday);
    }

    static bool EmployeeActiveInPeriod(HrSnapshot snapshot, JsonObject emp, DateOnly monthStart, DateOnly monthEnd)
    {
        if (emp.D("joinDate") is DateOnly jd && jd > monthEnd) return false;
        if (emp.S("status") == "Đã nghỉ")
        {
            var leftEvent = snapshot.For("statuses", emp.S("id")).FirstOrDefault(s => s.S("status") == "Đã nghỉ");
            if (leftEvent?.D("effectiveDate") is DateOnly ld && ld < monthStart) return false;
        }
        return true;
    }

    public static void MapHrExtensions(this WebApplication app, Store db)
    {
        // Convert an approved candidate directly into an Employee Core record + optional initial salary + onboarding checklist atomically.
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

                var initialOffer = input.Num("offerSalary") > 0m ? input.Num("offerSalary") : candidate.Num("offerSalary");
                JsonObject? initialSalary = null;
                if (initialOffer > 0m && DateOnly.TryParseExact(joinDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
                {
                    initialSalary = new JsonObject
                    {
                        ["id"] = Guid.NewGuid().ToString(),
                        ["kind"] = "salary",
                        ["employeeId"] = employeeId,
                        ["version"] = 1,
                        ["updatedAt"] = now,
                        ["effectiveDate"] = joinDate,
                        ["currentSalary"] = initialOffer.ToString(CultureInfo.InvariantCulture),
                        ["baseSalary"] = initialOffer.ToString(CultureInfo.InvariantCulture),
                        ["kpi"] = "0",
                        ["allowance"] = "0",
                        ["notes"] = "Mức lương khởi điểm theo Thư mời nhận việc."
                    };
                }

                var updatedCandidate = (JsonObject)candidate.DeepClone();
                updatedCandidate["stage"] = "Đã nhận việc";
                updatedCandidate["convertedEmployeeId"] = employeeId;
                updatedCandidate["convertedEmployeeCode"] = code;
                updatedCandidate["version"] = (candidate["version"]?.GetValue<int>() ?? 0) + 1;
                updatedCandidate["updatedAt"] = now;

                using var c = db.Open();
                using var tx = Begin(c);
                HrOperations.Write(c, emp);
                if (initialSalary != null) HrOperations.Write(c, initialSalary);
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

        // Read monthly attendance records filtered by period (yyyy-MM)
        app.MapGet("/api/attendance", (HttpContext ctx, string? period) =>
        {
            if (Role(ctx) == "viewer") return Error("Tài khoản chỉ xem không có quyền truy cập bảng chấm công.", 403);
            lock (db.Gate)
            {
                var snapshot = new HrSnapshot(db);
                var list = snapshot.Data["attendance"]
                    .Where(r => string.IsNullOrWhiteSpace(period) || r.S("period") == period.Trim())
                    .OrderBy(r => r.S("employeeCode"))
                    .Select(r =>
                    {
                        var copy = (JsonObject)snapshot.DisplayRecord(r).DeepClone();
                        if (snapshot.FindById(copy.S("employeeId")) is JsonObject emp)
                        {
                            copy["employeeCode"] = emp.S("code");
                            copy["employeeName"] = emp.S("code") + " — " + emp.S("name");
                            copy["department"] = emp.S("department");
                            copy["position"] = emp.S("position");
                        }
                        return (JsonNode)copy;
                    }).ToArray();
                return Results.Json(new JsonArray(list));
            }
        });

        // Auto-aggregate monthly attendance sheet from Employee Core + Approved Leaves + Approved Overtime + optional Excel import.
        app.MapPost("/api/attendance/generate", (HttpContext ctx, JsonObject input) =>
        {
            if (Role(ctx) is not ("admin" or "hr")) return Error("Bạn không có quyền tổng hợp bảng chấm công.", 403);

            var period = input.S("period");
            if (!DateOnly.TryParseExact(period + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var monthStart))
                return Error("Kỳ chấm công cần có dạng yyyy-MM (ví dụ 2026-12).");

            var monthEnd = new DateOnly(monthStart.Year, monthStart.Month, DateTime.DaysInMonth(monthStart.Year, monthStart.Month));
            var rules = db.Rules();
            var standardDays = input.Num("standardDays");
            if (standardDays <= 0m || standardDays > 31m) standardDays = RuleDecimal(rules, "standardWorkDays", 26m);
            var defaultShift = input.S("shiftName") == "" ? "Hành chính (8h)" : input.S("shiftName");
            var overrides = input["attendance"] as JsonObject;

            lock (db.Gate)
            {
                var snapshot = new HrSnapshot(db);
                var existingByEmp = snapshot.Data["attendance"]
                    .Where(a => a.S("period") == period)
                    .ToDictionary(a => a.S("employeeId"), StringComparer.Ordinal);

                if (existingByEmp.Values.Any(a => a.S("status") == "Đã chốt"))
                    return Error($"Bảng chấm công kỳ {period} đã chốt. Không thể tổng hợp đè.", 409);

                var employees = snapshot.Data["employees"].Select(snapshot.Employee).ToList();
                var generated = new List<JsonObject>();
                var now = DateTimeOffset.UtcNow.ToString("O");

                foreach (var e in employees)
                {
                    if (!EmployeeActiveInPeriod(snapshot, e, monthStart, monthEnd)) continue;
                    var empId = e.S("id");
                    var code = e.S("code");
                    var existing = existingByEmp.GetValueOrDefault(empId);

                    var (paidLeave, unpaidLeave) = ApprovedLeavesInPeriod(snapshot, empId, monthStart, monthEnd);
                    var (otWeekday, otWeekend, otHoliday) = ApprovedOvertimeInPeriod(snapshot, empId, monthStart, monthEnd);
                    decimal workedDays = Math.Max(0m, standardDays - paidLeave - unpaidLeave);
                    decimal lateCount = existing?.Num("lateCount") ?? 0m;
                    decimal lateMinutes = existing?.Num("lateMinutes") ?? 0m;
                    var shiftName = existing != null && existing.S("shiftName") != "" ? existing.S("shiftName") : defaultShift;
                    var notes = existing?.S("notes") ?? "";

                    if (overrides?[code] is JsonObject att)
                    {
                        if (att["workedDays"] != null && decimal.TryParse(att["workedDays"]!.ToString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var wd) && wd >= 0m) workedDays = wd;
                        if (att["lateCount"] != null && decimal.TryParse(att["lateCount"]!.ToString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var lc) && lc >= 0m) lateCount = lc;
                        if (att["lateMinutes"] != null && decimal.TryParse(att["lateMinutes"]!.ToString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var lm) && lm >= 0m) lateMinutes = lm;
                        if (att["otWeekdayHours"] != null && decimal.TryParse(att["otWeekdayHours"]!.ToString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var ow) && ow >= 0m) otWeekday = ow;
                        if (att["otWeekendHours"] != null && decimal.TryParse(att["otWeekendHours"]!.ToString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var owe) && owe >= 0m) otWeekend = owe;
                        if (att["otHolidayHours"] != null && decimal.TryParse(att["otHolidayHours"]!.ToString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var oh) && oh >= 0m) otHoliday = oh;
                        if (att["shiftName"] != null && att.S("shiftName") != "") shiftName = att.S("shiftName");
                        if (att["notes"] != null && att.S("notes") != "") notes = att.S("notes");
                    }

                    var row = new JsonObject
                    {
                        ["id"] = existing?.S("id") ?? Guid.NewGuid().ToString(),
                        ["kind"] = "attendance",
                        ["employeeId"] = empId,
                        ["employeeCode"] = code,
                        ["employeeName"] = code + " — " + e.S("name"),
                        ["department"] = e.S("department"),
                        ["position"] = e.S("position"),
                        ["period"] = period,
                        ["shiftName"] = shiftName,
                        ["standardDays"] = standardDays.ToString(CultureInfo.InvariantCulture),
                        ["workedDays"] = workedDays.ToString(CultureInfo.InvariantCulture),
                        ["paidLeaveDays"] = paidLeave.ToString(CultureInfo.InvariantCulture),
                        ["unpaidLeaveDays"] = unpaidLeave.ToString(CultureInfo.InvariantCulture),
                        ["lateCount"] = lateCount.ToString(CultureInfo.InvariantCulture),
                        ["lateMinutes"] = lateMinutes.ToString(CultureInfo.InvariantCulture),
                        ["otWeekdayHours"] = otWeekday.ToString(CultureInfo.InvariantCulture),
                        ["otWeekendHours"] = otWeekend.ToString(CultureInfo.InvariantCulture),
                        ["otHolidayHours"] = otHoliday.ToString(CultureInfo.InvariantCulture),
                        ["status"] = "Nháp",
                        ["notes"] = notes,
                        ["version"] = (existing?["version"]?.GetValue<int>() ?? 0) + 1,
                        ["updatedAt"] = now
                    };
                    generated.Add(row);
                }

                using var c = db.Open();
                using var tx = Begin(c);
                foreach (var row in generated) HrOperations.Write(c, row);
                Audit(c, Actor(ctx), "Tổng hợp chấm công tháng", period, "", new JsonObject { ["period"] = period, ["count"] = generated.Count }.ToJsonString());
                tx.Commit();

                return Results.Json(new JsonObject
                {
                    ["period"] = period,
                    ["count"] = generated.Count,
                    ["rows"] = new JsonArray(generated.Select(r => (JsonNode)r).ToArray())
                });
            }
        });

        // Lock attendance period (Admin only)
        app.MapPost("/api/attendance/lock", (HttpContext ctx, JsonObject input) =>
        {
            if (Role(ctx) != "admin") return Error("Chỉ quản trị viên được chốt bảng chấm công.", 403);
            var period = input.S("period");
            lock (db.Gate)
            {
                var rows = db.Records("attendance").Where(r => r.S("period") == period).ToList();
                if (rows.Count == 0) return Error($"Chưa có bảng chấm công cho kỳ {period}.", 404);

                var now = DateTimeOffset.UtcNow.ToString("O");
                using var c = db.Open();
                using var tx = Begin(c);
                foreach (var r in rows)
                {
                    var updated = (JsonObject)r.DeepClone();
                    updated["status"] = "Đã chốt";
                    updated["version"] = (r["version"]?.GetValue<int>() ?? 0) + 1;
                    updated["updatedAt"] = now;
                    HrOperations.Write(c, updated);
                }
                Audit(c, Actor(ctx), "Chốt bảng chấm công", period, "", new JsonObject { ["period"] = period, ["count"] = rows.Count }.ToJsonString());
                tx.Commit();
                return Results.Json(new JsonObject { ["period"] = period, ["status"] = "Đã chốt", ["count"] = rows.Count });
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

        // Annual PIT settlement summary (Mẫu 05-1/BK-QTT-TNCN) aggregated from monthly payrolls & Employee Core
        app.MapGet("/api/payroll/annual-tax", (HttpContext ctx, string? year, string? taxRegime) =>
        {
            if (Role(ctx) == "viewer") return Error("Tài khoản chỉ xem không có quyền truy cập quyết toán thuế TNCN.", 403);
            var targetYear = string.IsNullOrWhiteSpace(year) ? Domain.Today.Year.ToString(CultureInfo.InvariantCulture) : year.Trim();
            if (!int.TryParse(targetYear, out var yr) || yr is < 2000 or > 2100)
                return Error("Năm quyết toán không hợp lệ (ví dụ 2026).");

            lock (db.Gate)
            {
                var rules = db.Rules();
                var regime = !string.IsNullOrWhiteSpace(taxRegime) ? taxRegime.Trim()
                    : (rules.S("taxRegime") is "2020" or "2026" ? rules.S("taxRegime") : "2026");
                if (regime is not ("2026" or "2020")) regime = "2026";

                var snapshot = new HrSnapshot(db);
                var yearPrefix = targetYear + "-";
                var yearPayrolls = snapshot.Data["payroll"]
                    .Where(p => p.S("period").StartsWith(yearPrefix, StringComparison.Ordinal))
                    .GroupBy(p => p.S("employeeId"), StringComparer.Ordinal)
                    .ToList();

                var personalUnit = Domain.PersonalDeduction(regime);
                var depUnit = Domain.DependentDeduction(regime);
                var rows = new List<JsonObject>();

                foreach (var grp in yearPayrolls)
                {
                    var empRaw = snapshot.FindById(grp.Key);
                    var emp = empRaw != null ? snapshot.Employee(empRaw) : null;
                    var months = grp.Count();
                    var totalGross = grp.Sum(r => r.Num("grossSalary"));
                    var totalOtPay = grp.Sum(r => r.Num("otPay"));
                    var totalTaxExempt = grp.Sum(r => r.Num("taxExemptIncome") > 0m ? r.Num("taxExemptIncome") : r.Num("otTaxExempt"));
                    var totalInsEmp = grp.Sum(r => r.Num("bhxhEmployee") + r.Num("bhytEmployee") + r.Num("bhtnEmployee"));
                    var totalDepMonths = grp.Sum(r => int.TryParse(r.S("dependentCount"), out var d) ? d : 0);
                    // Vietnam 05-1/BK-QTT-TNCN: resident individual receives full 12-month personal deduction (186M in 2026 / 132M in 2020) + actual dependent months
                    var totalDeduction = 12m * personalUnit + totalDepMonths * depUnit;
                    var totalWithheld = grp.Sum(r => r.Num("pitTax"));
                    var totalNet = grp.Sum(r => r.Num("netSalary"));

                    var annualAssessable = Math.Max(0m, totalGross - totalTaxExempt - totalInsEmp - totalDeduction);
                    var annualTaxDue = Domain.CalculateAnnualVietnamesePitTax(annualAssessable, regime);
                    var diff = annualTaxDue - totalWithheld;

                    rows.Add(new JsonObject
                    {
                        ["employeeId"] = grp.Key,
                        ["employeeCode"] = emp?.S("code") ?? grp.First().S("employeeCode"),
                        ["employeeName"] = emp != null ? emp.S("code") + " — " + emp.S("name") : grp.First().S("employeeName"),
                        ["fullName"] = emp?.S("name") ?? grp.First().S("employeeName"),
                        ["department"] = emp?.S("department") ?? grp.First().S("department"),
                        ["taxCode"] = emp?.S("taxCode") ?? "",
                        ["idNumber"] = emp?.S("idNumber") ?? "",
                        ["monthsCount"] = months,
                        ["dependentMonths"] = totalDepMonths,
                        ["totalGross"] = totalGross.ToString(CultureInfo.InvariantCulture),
                        ["totalOtPay"] = totalOtPay.ToString(CultureInfo.InvariantCulture),
                        ["totalTaxExempt"] = totalTaxExempt.ToString(CultureInfo.InvariantCulture),
                        ["totalInsuranceEmployee"] = totalInsEmp.ToString(CultureInfo.InvariantCulture),
                        ["totalPersonalDeduction"] = totalDeduction.ToString(CultureInfo.InvariantCulture),
                        ["annualAssessableIncome"] = annualAssessable.ToString(CultureInfo.InvariantCulture),
                        ["annualTaxDue"] = annualTaxDue.ToString(CultureInfo.InvariantCulture),
                        ["totalTaxWithheld"] = totalWithheld.ToString(CultureInfo.InvariantCulture),
                        ["taxDifference"] = diff.ToString(CultureInfo.InvariantCulture),
                        ["settlementStatus"] = diff > 0m ? "Phải nộp thêm" : diff < 0m ? "Được hoàn / bù trừ" : "Khớp số đã khấu trừ",
                        ["totalNet"] = totalNet.ToString(CultureInfo.InvariantCulture)
                    });
                }

                rows = rows.OrderBy(r => r.S("employeeCode"), StringComparer.Ordinal).ToList();
                return Results.Json(new JsonObject
                {
                    ["year"] = targetYear,
                    ["taxRegime"] = regime,
                    ["count"] = rows.Count,
                    ["totalGross"] = rows.Sum(r => r.Num("totalGross")).ToString(CultureInfo.InvariantCulture),
                    ["totalTaxWithheld"] = rows.Sum(r => r.Num("totalTaxWithheld")).ToString(CultureInfo.InvariantCulture),
                    ["totalAnnualTaxDue"] = rows.Sum(r => r.Num("annualTaxDue")).ToString(CultureInfo.InvariantCulture),
                    ["totalDifference"] = rows.Sum(r => r.Num("taxDifference")).ToString(CultureInfo.InvariantCulture),
                    ["rows"] = new JsonArray(rows.Select(r => (JsonNode)r).ToArray())
                });
            }
        });

        // Auto-generate monthly payroll directly from Employee Core (salary, contracts, attendance, leaves, overtime, KPI reviews, discipline, advances, dependents) + optional overrides.
        app.MapPost("/api/payroll/generate", (HttpContext ctx, JsonObject input) =>
        {
            if (Role(ctx) != "admin") return Error("Chỉ quản trị viên được lập bảng lương tháng.", 403);

            var period = input.S("period");
            if (!DateOnly.TryParseExact(period + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var monthStart))
                return Error("Kỳ lương cần có dạng yyyy-MM (ví dụ 2026-12).");

            var monthEnd = new DateOnly(monthStart.Year, monthStart.Month, DateTime.DaysInMonth(monthStart.Year, monthStart.Month));
            var rules = db.Rules();
            var standardDays = input.Num("standardDays");
            if (standardDays <= 0m || standardDays > 31m) standardDays = RuleDecimal(rules, "standardWorkDays", 26m);
            var workHoursPerDay = RuleDecimal(rules, "workHoursPerDay", 8m);
            if (workHoursPerDay is < 4m or > 12m) workHoursPerDay = 8m;

            var taxRegime = input.S("taxRegime") is "2020" or "2026"
                ? input.S("taxRegime")
                : (rules.S("taxRegime") is "2020" or "2026" ? rules.S("taxRegime") : "2026");
            var insuranceCap = rules["insuranceCap"] != null ? Math.Max(0m, RuleDecimal(rules, "insuranceCap", 46_800_000m)) : 46_800_000m;
            var lunchExempt = Math.Max(0m, RuleDecimal(rules, "lunchAllowanceExempt", 0m));

            var attendanceOverrides = input["attendance"] as JsonObject;

            lock (db.Gate)
            {
                var snapshot = new HrSnapshot(db);
                var existingByEmp = snapshot.Data["payroll"]
                    .Where(p => p.S("period") == period)
                    .ToDictionary(p => p.S("employeeId"), StringComparer.Ordinal);

                if (existingByEmp.Values.Any(p => p.S("status") is "Đã chốt" or "Đã chi trả"))
                    return Error($"Kỳ lương {period} đã chốt hoặc đã chi trả. Không thể ghi đè tự động.", 409);

                var savedAttendanceByEmp = snapshot.Data["attendance"]
                    .Where(a => a.S("period") == period)
                    .ToDictionary(a => a.S("employeeId"), StringComparer.Ordinal);

                var employees = snapshot.Data["employees"].Select(snapshot.Employee).ToList();
                var generated = new List<JsonObject>();
                var now = DateTimeOffset.UtcNow.ToString("O");

                foreach (var e in employees)
                {
                    if (!EmployeeActiveInPeriod(snapshot, e, monthStart, monthEnd)) continue;
                    var empId = e.S("id");
                    var code = e.S("code");
                    var status = e.S("status");

                    // 1. Salary effective in this period (latest effectiveDate <= monthEnd)
                    var sal = snapshot.For("salary", empId).FirstOrDefault(s => s.D("effectiveDate") <= monthEnd);
                    var currentSalary = sal?.Num("currentSalary") ?? e.Num("currentSalary");
                    var baseSalary = sal?.Num("baseSalary") ?? e.Num("baseSalary");
                    if (baseSalary <= 0m && currentSalary > 0m) baseSalary = currentSalary;
                    var kpi = sal?.Num("kpi") ?? e.Num("kpi");
                    var allowance = sal?.Num("allowance") ?? e.Num("allowance");
                    if (currentSalary <= 0m) currentSalary = baseSalary + kpi + allowance;

                    // 2. KPI completion rate from performance reviews linked to this payroll period (EasyHRM / AMIS KPI link)
                    var kpiReview = snapshot.For("reviews", empId).FirstOrDefault(r =>
                        r.Num("kpiCompletion") > 0m && (r.S("payrollPeriod") == period || (r.S("payrollPeriod") == "" && r.S("period") == period)));
                    var kpiPercent = kpiReview != null ? kpiReview.Num("kpiCompletion") : 100m;
                    var actualKpi = Math.Round(kpi * (kpiPercent / 100m), 0, MidpointRounding.AwayFromZero);
                    var effectiveMonthlySalary = Math.Max(0m, (currentSalary - kpi) + actualKpi);

                    // 3. Insurance salary from active contract in period (fallback baseSalary), capped at statutory ceiling if configured
                    var contract = snapshot.For("contracts", empId)
                        .FirstOrDefault(ct => ct.S("type") != "Phụ lục" && ct.S("signed") == "Đã ký"
                            && ct.D("startDate") <= monthEnd && (ct.D("endDate") == null || ct.D("endDate") >= monthStart));
                    var rawInsSalary = contract?.Num("insuranceSalary") ?? 0m;
                    if (rawInsSalary <= 0m) rawInsSalary = baseSalary;
                    var insSalary = insuranceCap > 0m ? Math.Min(rawInsSalary, insuranceCap) : rawInsSalary;

                    // 4. Attendance, approved leaves & approved overtime (prefer saved Attendance sheet for period if present)
                    decimal workedDays, paidLeaveDays, unpaidLeaveDays, lateMinutes, otWeekday, otWeekend, otHoliday;
                    if (savedAttendanceByEmp.TryGetValue(empId, out var savedAtt))
                    {
                        workedDays = savedAtt.Num("workedDays");
                        paidLeaveDays = savedAtt.Num("paidLeaveDays");
                        unpaidLeaveDays = savedAtt.Num("unpaidLeaveDays");
                        lateMinutes = savedAtt.Num("lateMinutes");
                        otWeekday = savedAtt.Num("otWeekdayHours");
                        otWeekend = savedAtt.Num("otWeekendHours");
                        otHoliday = savedAtt.Num("otHolidayHours");
                    }
                    else
                    {
                        (paidLeaveDays, unpaidLeaveDays) = ApprovedLeavesInPeriod(snapshot, empId, monthStart, monthEnd);
                        (otWeekday, otWeekend, otHoliday) = ApprovedOvertimeInPeriod(snapshot, empId, monthStart, monthEnd);
                        workedDays = Math.Max(0m, standardDays - paidLeaveDays - unpaidLeaveDays);
                        lateMinutes = 0m;
                    }

                    // 5. Rewards & disciplinary fines in period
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

                    // 6. Optional Excel attendance override passed directly into payroll/generate
                    if (attendanceOverrides?[code] is JsonObject att)
                    {
                        if (att["workedDays"] != null && decimal.TryParse(att["workedDays"]!.ToString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var wd) && wd >= 0m)
                            workedDays = wd;
                        if (att["otWeekdayHours"] != null && decimal.TryParse(att["otWeekdayHours"]!.ToString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var ow) && ow >= 0m)
                            otWeekday = ow;
                        if (att["otWeekendHours"] != null && decimal.TryParse(att["otWeekendHours"]!.ToString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var owe) && owe >= 0m)
                            otWeekend = owe;
                        if (att["otHolidayHours"] != null && decimal.TryParse(att["otHolidayHours"]!.ToString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var oh) && oh >= 0m)
                            otHoliday = oh;
                        if (att["bonus"] != null && decimal.TryParse(att["bonus"]!.ToString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var extraBonus) && extraBonus > 0m)
                            bonus += extraBonus;
                        if (att["deduction"] != null && decimal.TryParse(att["deduction"]!.ToString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var extraDed) && extraDed > 0m)
                            deduction += extraDed;
                    }

                    // 7. Overtime pay & Vietnam statutory OT tax-exempt portion (excess over 100% normal hourly rate)
                    var otBaseSalary = baseSalary > 0m ? baseSalary : currentSalary;
                    var hourlyRate = standardDays > 0m && workHoursPerDay > 0m ? otBaseSalary / (standardDays * workHoursPerDay) : 0m;
                    var otPay = Math.Round(hourlyRate * (otWeekday * 1.5m + otWeekend * 2.0m + otHoliday * 3.0m), 0, MidpointRounding.AwayFromZero);
                    var otTaxExempt = Math.Round(hourlyRate * (otWeekday * 0.5m + otWeekend * 1.0m + otHoliday * 2.0m), 0, MidpointRounding.AwayFromZero);

                    var paidRatio = standardDays > 0m ? Math.Min(1.5m, (workedDays + paidLeaveDays) / standardDays) : 1m;
                    var grossSalary = Math.Round(effectiveMonthlySalary * paidRatio + otPay + bonus, 0, MidpointRounding.AwayFromZero);

                    // 8. Social Insurance (BHXH 8% + BHYT 1.5% + BHTN 1% = 10.5% employee; 21.5% employer)
                    var insuranceApplies = status != "Thử việc" && contract?.S("type") != "Thử việc" && unpaidLeaveDays < 14m && insSalary > 0m;
                    var bhxhEmp = insuranceApplies ? Math.Round(insSalary * 0.08m, 0, MidpointRounding.AwayFromZero) : 0m;
                    var bhytEmp = insuranceApplies ? Math.Round(insSalary * 0.015m, 0, MidpointRounding.AwayFromZero) : 0m;
                    var bhtnEmp = insuranceApplies ? Math.Round(insSalary * 0.01m, 0, MidpointRounding.AwayFromZero) : 0m;
                    var insuranceEmployer = insuranceApplies ? Math.Round(insSalary * 0.215m, 0, MidpointRounding.AwayFromZero) : 0m;

                    // 9. Tax dependents effective in this period & Vietnam PIT (2026 5-bracket 15.5M/6.2M or 2020 7-bracket 11M/4.4M)
                    var dependentCount = snapshot.For("dependents", empId).Count(dep =>
                        dep.S("isTaxDependent") == "Có"
                        && (dep.D("deductionStart") == null || dep.D("deductionStart") <= monthEnd)
                        && (dep.D("deductionEnd") == null || dep.D("deductionEnd") >= monthStart));
                    var personalDeduction = Domain.PersonalDeduction(taxRegime) + dependentCount * Domain.DependentDeduction(taxRegime);
                    var taxExemptIncome = Math.Min(grossSalary, otTaxExempt + lunchExempt);
                    var taxableIncome = Math.Max(0m, grossSalary - taxExemptIncome - bhxhEmp - bhytEmp - bhtnEmp - personalDeduction);
                    var pitTax = Domain.CalculateVietnamesePitTax(taxableIncome, taxRegime);

                    // 10. Approved salary advances scheduled for deduction in this period
                    decimal advanceDeduction = 0m;
                    foreach (var adv in snapshot.For("advances", empId))
                    {
                        var disp = snapshot.DisplayRecord(adv);
                        if (disp.S("deductPeriod") == period && disp.S("status") is "Đã duyệt" or "Đã khấu trừ")
                            advanceDeduction += disp.Num("amount");
                    }

                    var netSalary = Math.Max(0m, grossSalary - bhxhEmp - bhytEmp - bhtnEmp - pitTax - advanceDeduction - deduction);
                    var employerTotalCost = grossSalary + insuranceEmployer;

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
                        ["taxRegime"] = taxRegime,
                        ["standardDays"] = standardDays.ToString(CultureInfo.InvariantCulture),
                        ["workedDays"] = workedDays.ToString(CultureInfo.InvariantCulture),
                        ["paidLeaveDays"] = paidLeaveDays.ToString(CultureInfo.InvariantCulture),
                        ["unpaidLeaveDays"] = unpaidLeaveDays.ToString(CultureInfo.InvariantCulture),
                        ["lateMinutes"] = lateMinutes.ToString(CultureInfo.InvariantCulture),
                        ["otWeekdayHours"] = otWeekday.ToString(CultureInfo.InvariantCulture),
                        ["otWeekendHours"] = otWeekend.ToString(CultureInfo.InvariantCulture),
                        ["otHolidayHours"] = otHoliday.ToString(CultureInfo.InvariantCulture),
                        ["otPay"] = otPay.ToString(CultureInfo.InvariantCulture),
                        ["otTaxExempt"] = otTaxExempt.ToString(CultureInfo.InvariantCulture),
                        ["baseSalary"] = baseSalary.ToString(CultureInfo.InvariantCulture),
                        ["kpi"] = kpi.ToString(CultureInfo.InvariantCulture),
                        ["kpiPercent"] = kpiPercent.ToString(CultureInfo.InvariantCulture),
                        ["actualKpi"] = actualKpi.ToString(CultureInfo.InvariantCulture),
                        ["allowance"] = allowance.ToString(CultureInfo.InvariantCulture),
                        ["insuranceSalary"] = (insuranceApplies ? insSalary : 0m).ToString(CultureInfo.InvariantCulture),
                        ["bonus"] = bonus.ToString(CultureInfo.InvariantCulture),
                        ["advanceDeduction"] = advanceDeduction.ToString(CultureInfo.InvariantCulture),
                        ["deduction"] = deduction.ToString(CultureInfo.InvariantCulture),
                        ["grossSalary"] = grossSalary.ToString(CultureInfo.InvariantCulture),
                        ["bhxhEmployee"] = bhxhEmp.ToString(CultureInfo.InvariantCulture),
                        ["bhytEmployee"] = bhytEmp.ToString(CultureInfo.InvariantCulture),
                        ["bhtnEmployee"] = bhtnEmp.ToString(CultureInfo.InvariantCulture),
                        ["insuranceEmployer"] = insuranceEmployer.ToString(CultureInfo.InvariantCulture),
                        ["employerTotalCost"] = employerTotalCost.ToString(CultureInfo.InvariantCulture),
                        ["dependentCount"] = dependentCount,
                        ["personalDeduction"] = personalDeduction.ToString(CultureInfo.InvariantCulture),
                        ["taxExemptIncome"] = taxExemptIncome.ToString(CultureInfo.InvariantCulture),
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
                Audit(c, Actor(ctx), "Lập bảng lương tháng", period, "", new JsonObject { ["period"] = period, ["taxRegime"] = taxRegime, ["count"] = generated.Count }.ToJsonString());
                tx.Commit();

                return Results.Json(new JsonObject
                {
                    ["period"] = period,
                    ["taxRegime"] = taxRegime,
                    ["count"] = generated.Count,
                    ["rows"] = new JsonArray(generated.Select(r => (JsonNode)r).ToArray())
                });
            }
        });

        // Lock or mark paid for a payroll period; automatically settles approved advances for the same period.
        app.MapPost("/api/payroll/lock", (HttpContext ctx, JsonObject input) =>
        {
            if (Role(ctx) != "admin") return Error("Chỉ quản trị viên được chốt bảng lương.", 403);
            var period = input.S("period");
            var targetStatus = input.S("status") == "Đã chi trả" ? "Đã chi trả" : "Đã chốt";

            lock (db.Gate)
            {
                var rows = db.Records("payroll").Where(r => r.S("period") == period).ToList();
                if (rows.Count == 0) return Error($"Chưa có bảng lương cho kỳ {period}.", 404);

                var periodAdvances = db.Records("advances")
                    .Where(a => a.S("deductPeriod") == period && a.S("status") is "" or "Đã duyệt")
                    .ToList();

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
                foreach (var adv in periodAdvances)
                {
                    var updated = (JsonObject)adv.DeepClone();
                    updated["status"] = "Đã khấu trừ";
                    updated["version"] = (adv["version"]?.GetValue<int>() ?? 0) + 1;
                    updated["updatedAt"] = now;
                    HrOperations.Write(c, updated);
                }
                Audit(c, Actor(ctx), "Chốt bảng lương", period, "", new JsonObject { ["period"] = period, ["status"] = targetStatus, ["count"] = rows.Count, ["settledAdvances"] = periodAdvances.Count }.ToJsonString());
                tx.Commit();
                return Results.Json(new JsonObject { ["period"] = period, ["status"] = targetStatus, ["count"] = rows.Count, ["settledAdvances"] = periodAdvances.Count });
            }
        });
    }
}
