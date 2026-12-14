using System.Data.Common;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using static BaoLai.Store;

namespace BaoLai;

/// <summary>One aggregate per employee. Read models are derived from dated source records.</summary>
public sealed class HrSnapshot
{
    public readonly Dictionary<string, List<JsonObject>> Data;
    readonly Store store;
    readonly Dictionary<string, ILookup<string, JsonObject>> byEmployee;
    readonly Dictionary<string, JsonObject> byId;

    public HrSnapshot(Store db)
    {
        store = db;
        Data = db.RecordsByKind(Domain.Kinds);
        byEmployee = Domain.Kinds.ToDictionary(
            k => k,
            k => Data[k].ToLookup(x => x.S("employeeId"), StringComparer.Ordinal),
            StringComparer.Ordinal);
        byId = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        foreach (var list in Data.Values)
        {
            foreach (var row in list)
            {
                var id = row.S("id");
                if (id.Length > 0) byId[id] = row;
            }
        }
    }

    internal ILookup<string, JsonObject> ContractsByEmployee => byEmployee["contracts"];
    internal ILookup<string, JsonObject> StatusesByEmployee => byEmployee["statuses"];

    public JsonObject? FindById(string id) => byId.GetValueOrDefault(id);

    public List<JsonObject> For(string kind, string id) =>
        byEmployee[kind][id]
            .OrderByDescending(x => FirstDate(x))
            .ThenByDescending(x => x.S("updatedAt"))
            .ToList();

    static string FirstDate(JsonObject x)
    {
        foreach (var k in new[] { "effectiveDate", "startDate", "workDate", "requestDate", "eventDate", "reviewDate", "assignedDate", "appliedDate", "period" })
        {
            var v = x.S(k);
            if (v != "") return v;
        }
        return "";
    }

    public JsonObject DisplayRecord(JsonObject raw) =>
        Domain.Display(raw, store, Data["contracts"], Data["statuses"], ContractsByEmployee, StatusesByEmployee);

    public JsonObject Employee(JsonObject raw)
    {
        var e = DisplayRecord(raw);
        var id = e.S("id");

        var salary = For("salary", id).FirstOrDefault(x => x.D("effectiveDate") <= Domain.Today);
        if (salary != null)
        {
            foreach (var key in new[] { "currentSalary", "baseSalary", "kpi", "allowance", "effectiveDate" })
            {
                e[key == "effectiveDate" ? "salaryEffectiveDate" : key] = salary[key]?.DeepClone();
            }
            e["salaryRecordId"] = salary.S("id");
        }

        var contracts = For("contracts", id).Where(x => x.S("type") != "Phụ lục").ToList();
        var active = contracts
            .Where(x => Domain.ContractState(x) == "Đang hiệu lực")
            .OrderByDescending(x => x.D("startDate"))
            .ThenByDescending(x => x.S("updatedAt"))
            .ToList();

        var current = active.FirstOrDefault();
        e["currentContractId"] = current?.S("id") ?? "";
        e["currentContractNumber"] = current?.S("number") ?? "";
        e["contractEndDate"] = current?.S("endDate") ?? "";
        e["contractType"] = current?.S("type") ?? "";
        e["contractCount"] = contracts.Count;
        e["activeContractCount"] = active.Count;
        e["contractStatus"] = current != null
            ? (active.Count > 1 ? "Chồng lấn cần kiểm tra" : "Đang hiệu lực")
            : contracts.Count == 0
                ? "Chưa có hợp đồng"
                : "Chưa có HĐ hiệu lực";

        // Direct manager display name (for Org Chart & Reporting Line)
        var managerId = e.S("managerId");
        if (managerId != "" && FindById(managerId) is JsonObject mgr && mgr.S("kind") == "employees")
            e["managerName"] = mgr.S("code") + " — " + mgr.S("name");
        else
            e["managerName"] = "";

        // Active tax dependents count at Today
        var today = Domain.Today;
        var currentPeriod = today.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture);
        var dependentCount = byEmployee["dependents"][id].Count(d =>
            d.S("isTaxDependent") == "Có"
            && (d.D("deductionStart") == null || d.D("deductionStart") <= today)
            && (d.D("deductionEnd") == null || d.D("deductionEnd") >= today));
        e["dependentCount"] = dependentCount;

        // Annual leave balance derived from joinDate, seniority and approved leaves in current year
        var leaveQuota = Domain.AnnualLeaveQuota(e.D("joinDate"), e.S("status"), today);
        decimal leaveUsed = 0m;
        foreach (var lv in byEmployee["leaves"][id])
        {
            var disp = DisplayRecord(lv);
            if (disp.S("status") == "Đã duyệt" && disp.S("leaveType") == "Phép năm" && disp.D("startDate")?.Year == today.Year)
                leaveUsed += disp.Num("days");
        }
        e["annualLeaveQuota"] = leaveQuota;
        e["annualLeaveUsed"] = leaveUsed;
        e["annualLeaveRemaining"] = Math.Max(0m, leaveQuota - leaveUsed);

        // Current month approved overtime hours
        decimal monthOt = 0m;
        foreach (var ot in byEmployee["overtime"][id])
        {
            var disp = DisplayRecord(ot);
            if (disp.S("status") == "Đã duyệt" && disp.S("workDate").StartsWith(currentPeriod, StringComparison.Ordinal))
                monthOt += disp.Num("hours");
        }
        e["monthOvertimeHours"] = monthOt;

        // Approved salary advances pending deduction
        decimal pendingAdvance = 0m;
        foreach (var adv in byEmployee["advances"][id])
        {
            var disp = DisplayRecord(adv);
            if (disp.S("status") == "Đã duyệt")
                pendingAdvance += disp.Num("amount");
        }
        e["pendingAdvanceAmount"] = pendingAdvance;

        // Latest performance review summary
        var latestReview = For("reviews", id).FirstOrDefault();
        e["latestReviewRating"] = latestReview?.S("rating") ?? "";
        e["latestReviewScore"] = latestReview?.S("score") ?? "";

        // Unreturned company assets
        e["unreturnedAssetsCount"] = byEmployee["assets"][id].Count(a => a.S("status") is "" or "Đang sử dụng");

        // Latest social insurance state
        var latestInsurance = For("insurance", id).FirstOrDefault();
        e["activeInsuranceStatus"] = latestInsurance == null
            ? "Chưa khai báo"
            : latestInsurance.S("eventType") + " (" + (latestInsurance.S("status") == "" ? "Chờ thực hiện" : latestInsurance.S("status")) + ")";

        // Profile completeness score (16 essential checkpoints anchored on Employee Core)
        var checkpoints = new (bool Done, string Label)[]
        {
            (e.S("department") != "", "Phòng ban"),
            (e.S("position") != "", "Vị trí"),
            (e.S("joinDate") != "", "Ngày vào làm"),
            (e.S("gender") != "", "Giới tính"),
            (e.S("birthDate") != "", "Ngày sinh"),
            (e.S("idNumber") != "", "Số CCCD"),
            (e.S("idDate") != "", "Ngày cấp CCCD"),
            (e.S("idExpiryDate") != "", "Hạn CCCD"),
            (e.S("taxCode") != "", "Mã số thuế"),
            (e.S("socialInsuranceNo") != "", "Mã số BHXH"),
            (e.S("phone") != "", "Số điện thoại"),
            (e.S("workEmail") != "", "Email công việc"),
            (e.S("address") != "", "Địa chỉ"),
            (e.S("bankAccount") != "", "Số tài khoản"),
            (e.S("currentContractId") != "", "Hợp đồng hiệu lực"),
            (byEmployee["files"][id].Any(), "Tài liệu đính kèm")
        };
        var doneCount = checkpoints.Count(c => c.Done);
        e["profileCompleteness"] = (int)Math.Round(100.0 * doneCount / checkpoints.Length);
        e["missingSummary"] = string.Join(", ", checkpoints.Where(c => !c.Done).Select(c => c.Label).Take(5));
        return e;
    }

    public static JsonObject Safe(JsonObject source, bool privileged)
    {
        var x = (JsonObject)source.DeepClone();
        if (!privileged)
        {
            foreach (var key in new[]
            {
                "currentSalary", "baseSalary", "kpi", "allowance", "insuranceSalary",
                "bankAccount", "bank", "idNumber", "idDate", "idExpiryDate", "taxCode",
                "socialInsuranceNo", "healthInsurancePlace", "salaryRecordId", "salaryEffectiveDate",
                "dependentCount", "annualLeaveQuota", "annualLeaveUsed", "annualLeaveRemaining",
                "unreturnedAssetsCount", "activeInsuranceStatus", "profileCompleteness", "missingSummary",
                "monthOvertimeHours", "pendingAdvanceAmount", "latestReviewRating", "latestReviewScore"
            })
            {
                x.Remove(key);
            }
        }
        return x;
    }

    public string FormatLinkedTarget(string recordId)
    {
        var target = FindById(recordId);
        if (target == null) return "Hồ sơ";
        return target.S("kind") switch
        {
            "contracts" => "HĐ " + target.S("number"),
            "discipline" => (target.S("recordType") == "Khen thưởng" ? "Khen thưởng " : "Kỷ luật ") + target.S("number"),
            "salary" => "Lương " + target.S("effectiveDate"),
            "leaves" => "Nghỉ phép " + target.S("startDate"),
            "overtime" => "Tăng ca " + target.S("workDate"),
            "advances" => "Tạm ứng " + target.S("deductPeriod"),
            "attendance" => "Chấm công " + target.S("period"),
            "assets" => "Tài sản " + target.S("assetCode"),
            "insurance" => "BHXH " + target.S("effectiveDate"),
            "training" => "Đào tạo " + target.S("courseName"),
            "reviews" => "Đánh giá " + target.S("period"),
            _ => "Công tác " + target.S("effectiveDate")
        };
    }

    public JsonObject Dossier(string id, bool privileged)
    {
        var raw = FindById(id) ?? Data["employees"].First(x => x.S("id") == id);
        var e = Employee(raw);
        var result = new JsonObject { ["employee"] = Safe(e, privileged) };
        var timeline = new List<JsonObject>();

        var sections = privileged
            ? new[] { "contracts", "statuses", "salary", "discipline", "files", "dependents", "leaves", "attendance", "overtime", "advances", "assets", "insurance", "training", "reviews" }
            : new[] { "contracts", "statuses" };

        foreach (var kind in sections)
        {
            var records = For(kind, id).Select(x => Safe(DisplayRecord(x), privileged)).ToList();
            if (kind == "files")
            {
                foreach (var x in records)
                {
                    if (x.S("recordId") != "") x["linkedTo"] = FormatLinkedTarget(x.S("recordId"));
                }
            }

            result[kind] = new JsonArray(records.Select(x => (JsonNode)x).ToArray());
            if (kind is "files" or "dependents" or "assets" or "attendance") continue;

            foreach (var x in records)
            {
                var date = kind switch
                {
                    "contracts" or "leaves" or "training" => x.S("startDate"),
                    "overtime" => x.S("workDate"),
                    "advances" => x.S("requestDate"),
                    "discipline" => x.S("eventDate"),
                    "reviews" => x.S("reviewDate"),
                    _ => x.S("effectiveDate")
                };
                var title = kind switch
                {
                    "contracts" => x.S("type") + " · " + x.S("number"),
                    "statuses" => x.S("eventType") == "" ? x.S("status") : x.S("eventType"),
                    "salary" => "Điều chỉnh lương",
                    "discipline" => x.S("recordType") == "Khen thưởng" ? "Khen thưởng" : "Kỷ luật / sự cố",
                    "leaves" => "Nghỉ phép: " + x.S("leaveType") + " (" + x.S("days") + " ngày)",
                    "overtime" => "Tăng ca: " + x.S("otType") + " (" + x.S("hours") + " giờ)",
                    "advances" => "Tạm ứng lương kỳ " + x.S("deductPeriod"),
                    "insurance" => "BHXH · " + x.S("eventType"),
                    "training" => "Đào tạo / Chứng chỉ · " + x.S("courseName"),
                    "reviews" => x.S("reviewType") + " · " + x.S("period"),
                    _ => kind
                };
                var detail = kind switch
                {
                    "statuses" => string.Join(" · ", new[] { x.S("department"), x.S("position"), x.S("reason") }.Where(s => s != "")),
                    "discipline" => x.S("title"),
                    "contracts" => x.S("state"),
                    "leaves" => string.Join(" · ", new[] { x.S("status"), x.S("reason") }.Where(s => s != "")),
                    "overtime" => string.Join(" · ", new[] { x.S("status"), x.S("reason") }.Where(s => s != "")),
                    "advances" => string.Join(" · ", new[] { x.S("amount") + " VNĐ", x.S("status"), x.S("reason") }.Where(s => s != "")),
                    "insurance" => string.Join(" · ", new[] { x.S("status"), x.S("notes") }.Where(s => s != "")),
                    "training" => string.Join(" · ", new[] { x.S("recordType"), x.S("result"), x.S("certificateNo") }.Where(s => s != "")),
                    "reviews" => string.Join(" · ", new[] { x.S("rating"), x.S("kpiCompletion") != "" ? "KPI " + x.S("kpiCompletion") + "%" : "", x.S("recommendation") }.Where(s => s != "")),
                    _ => x.S("notes")
                };

                timeline.Add(new JsonObject
                {
                    ["id"] = x.S("id"),
                    ["kind"] = kind,
                    ["date"] = date,
                    ["title"] = title,
                    ["detail"] = detail,
                    ["future"] = DateOnly.TryParse(date, out var d) && d > Domain.Today ? "Chưa đến hiệu lực" : ""
                });
            }
        }

        result["timeline"] = new JsonArray(timeline.OrderByDescending(x => x.S("date")).Select(x => (JsonNode)x).ToArray());
        return result;
    }

    public JsonObject Dashboard(bool privileged)
    {
        var employees = Data["employees"].Select(Employee).ToList();
        var tasks = new List<JsonObject>();
        var warn = int.TryParse(store.Rules().S("warningDays"), out var configured) ? configured : 60;
        var today = Domain.Today;
        var currentMonth = today.Month;
        var currentYear = today.Year;
        var birthdays = new List<JsonObject>();
        var newHiresThisMonth = 0;
        var leftThisMonth = 0;
        decimal totalPayroll = 0m;
        decimal totalEmployerCost = 0m;
        int completenessSum = 0, workingCompletenessCount = 0;

        int tenureUnder3m = 0, tenure3To12m = 0, tenure1To3y = 0, tenureOver3y = 0;
        int unreturnedAssetsTotal = 0, pendingLeaveCount = 0, pendingOvertimeCount = 0, pendingAdvanceCount = 0;
        var genderCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var contractTypeCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var payrollByDept = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);

        void AddTask(JsonObject e, string group, string title, string date, string recordId, string targetKind)
        {
            tasks.Add(new JsonObject
            {
                ["id"] = group + ":" + e.S("id") + ":" + recordId,
                ["employeeId"] = e.S("id"),
                ["employeeName"] = e.S("code") + " — " + e.S("name"),
                ["department"] = e.S("department"),
                ["category"] = group,
                ["title"] = title,
                ["date"] = date,
                ["recordId"] = recordId,
                ["targetKind"] = targetKind
            });
        }

        foreach (var e in employees)
        {
            var id = e.S("id");
            var status = e.S("status");
            if (e.D("joinDate") is DateOnly joined && joined.Year == currentYear && joined.Month == currentMonth)
                newHiresThisMonth++;

            if (privileged)
            {
                var unreturned = byEmployee["assets"][id].Where(a => a.S("status") is "" or "Đang sử dụng").ToList();
                unreturnedAssetsTotal += unreturned.Count;

                if (status == "Đã nghỉ")
                {
                    foreach (var asset in unreturned)
                        AddTask(e, "Tài sản chưa thu hồi", $"Nhân sự đã nghỉ chưa trả {asset.S("assetCode")} — {asset.S("assetName")}", asset.S("assignedDate"), asset.S("id"), "assets");

                    var latestIns = For("insurance", id).FirstOrDefault();
                    if (latestIns != null && latestIns.S("eventType") is "Báo tăng" or "Điều chỉnh mức đóng")
                        AddTask(e, "Cần báo giảm BHXH", "Nhân sự đã nghỉ nhưng chưa ghi nhận báo giảm BHXH", latestIns.S("effectiveDate"), latestIns.S("id"), "insurance");
                }
            }

            if (status == "Đã nghỉ")
            {
                var leftStatus = For("statuses", id).FirstOrDefault(s => s.S("status") == "Đã nghỉ" && s.D("effectiveDate") is DateOnly ld && ld.Year == currentYear && ld.Month == currentMonth);
                if (leftStatus != null) leftThisMonth++;
                continue;
            }

            if (e.D("birthDate") is DateOnly birth && birth.Month == currentMonth)
            {
                birthdays.Add(new JsonObject
                {
                    ["employeeId"] = id,
                    ["code"] = e.S("code"),
                    ["name"] = e.S("name"),
                    ["department"] = e.S("department"),
                    ["birthDate"] = e.S("birthDate"),
                    ["day"] = birth.Day
                });
            }

            var gender = e.S("gender") is "" ? "Chưa khai báo" : e.S("gender");
            genderCounts[gender] = genderCounts.GetValueOrDefault(gender) + 1;

            var cType = e.S("contractType") is "" ? "Chưa có HĐ hiệu lực" : e.S("contractType");
            contractTypeCounts[cType] = contractTypeCounts.GetValueOrDefault(cType) + 1;

            if (e["tenureDays"] != null && int.TryParse(e["tenureDays"]!.ToString(), out var tDays))
            {
                if (tDays < 90) tenureUnder3m++;
                else if (tDays < 365) tenure3To12m++;
                else if (tDays < 1095) tenure1To3y++;
                else tenureOver3y++;
            }

            if (privileged)
            {
                if (e["profileCompleteness"] != null && int.TryParse(e["profileCompleteness"]!.ToString(), out var comp))
                {
                    completenessSum += comp;
                    workingCompletenessCount++;
                }

                if (decimal.TryParse(e.S("currentSalary"), System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var sal) && sal > 0)
                {
                    totalPayroll += sal;
                    var deptKey = e.S("department") == "" ? "Chưa phân phòng ban" : e.S("department");
                    payrollByDept[deptKey] = payrollByDept.GetValueOrDefault(deptKey) + sal;
                    var baseSal = e.Num("baseSalary") > 0m ? e.Num("baseSalary") : sal;
                    var estIns = status == "Thử việc" ? 0m : Math.Round(baseSal * 0.215m, 0, MidpointRounding.AwayFromZero);
                    totalEmployerCost += sal + estIns;
                }

                // CCCD expiry alert
                if (e.D("idExpiryDate") is DateOnly idExp && idExp.DayNumber - today.DayNumber <= warn)
                    AddTask(e, "CCCD sắp hết hạn", idExp < today ? "CCCD đã quá hạn, cần cập nhật lại" : "CCCD sắp hết hạn sử dụng", e.S("idExpiryDate"), "", "overview");

                // Dependent tax deduction expiry alert
                foreach (var dep in byEmployee["dependents"][id].Where(d => d.S("isTaxDependent") == "Có" && d.D("deductionEnd") is DateOnly de && de.DayNumber - today.DayNumber <= warn && de.DayNumber - today.DayNumber >= -30))
                    AddTask(e, "Phụ thuộc sắp hết hạn", $"Giảm trừ gia cảnh cho {dep.S("fullName")} sắp kết thúc", dep.S("deductionEnd"), dep.S("id"), "dependents");

                // Certificate / training expiry alert
                foreach (var tr in byEmployee["training"][id].Where(t => t.D("expiryDate") is DateOnly te && te.DayNumber - today.DayNumber <= warn))
                    AddTask(e, "Chứng chỉ sắp hết hạn", $"Chứng chỉ {tr.S("courseName")} sắp hết hiệu lực", tr.S("expiryDate"), tr.S("id"), "training");

                // Pending BHXH procedures
                foreach (var ins in byEmployee["insurance"][id].Where(i => i.S("status") is not "Hoàn tất"))
                    AddTask(e, "BHXH cần xử lý", $"{ins.S("eventType")} · {ins.S("status")}", ins.S("effectiveDate"), ins.S("id"), "insurance");

                // Pending leave requests
                foreach (var lv in byEmployee["leaves"][id].Where(l => l.S("status") == "Chờ duyệt"))
                {
                    pendingLeaveCount++;
                    AddTask(e, "Đơn nghỉ phép chờ duyệt", $"{lv.S("leaveType")} ({lv.S("days")} ngày)", lv.S("startDate"), lv.S("id"), "leaves");
                }

                // Pending overtime requests
                foreach (var ot in byEmployee["overtime"][id].Where(o => o.S("status") == "Chờ duyệt"))
                {
                    pendingOvertimeCount++;
                    AddTask(e, "Tăng ca chờ duyệt", $"{ot.S("otType")} ({ot.S("hours")} giờ)", ot.S("workDate"), ot.S("id"), "overtime");
                }

                // Pending salary advances
                foreach (var adv in byEmployee["advances"][id].Where(a => a.S("status") == "Chờ duyệt"))
                {
                    pendingAdvanceCount++;
                    AddTask(e, "Tạm ứng chờ duyệt", $"Tạm ứng {adv.S("amount")} đ (trừ kỳ {adv.S("deductPeriod")})", adv.S("requestDate"), adv.S("id"), "advances");
                }

                // Retention / performance risk signal (AMIS / FastHRM style)
                var latestRev = For("reviews", id).FirstOrDefault();
                if (latestRev != null && (latestRev.S("rating").Contains("Cần cải thiện") || latestRev.S("rating").Contains("Không đạt") || (latestRev.S("score") != "" && latestRev.Num("score") < 60m)))
                {
                    AddTask(e, "Rủi ro hiệu suất / nghỉ việc", $"Đánh giá gần nhất: {latestRev.S("rating")} ({latestRev.S("period")})", latestRev.S("reviewDate"), latestRev.S("id"), "reviews");
                }
            }

            if (status is not ("Đang làm" or "Thử việc")) continue;

            var contracts = For("contracts", id).Where(x => x.S("type") != "Phụ lục").ToList();
            var current = contracts.Where(x => Domain.ContractState(x) == "Đang hiệu lực").ToList();

            foreach (var c in current.Where(x => x.D("endDate") is DateOnly d && d.DayNumber - today.DayNumber <= warn))
            {
                AddTask(e, "Sắp hết hạn", "Hợp đồng " + c.S("number") + " sắp hết hạn", c.S("endDate"), c.S("id"), "contracts");
            }

            if (current.Count == 0)
            {
                var expired = contracts.Any(x => Domain.ContractState(x) == "Hết hạn");
                AddTask(
                    e,
                    expired ? "Chưa có HĐ hiệu lực" : "Chưa ký hợp đồng",
                    expired ? "Hợp đồng cũ hết hạn; kiểm tra hợp đồng nối tiếp" : "Nhân viên chưa có hợp đồng đang hiệu lực",
                    "",
                    contracts.FirstOrDefault()?.S("id") ?? "",
                    "contracts");
            }

            if (current.Count > 1)
                AddTask(e, "Chồng lấn hợp đồng", "Có nhiều hợp đồng cùng hiệu lực", "", current[0].S("id"), "contracts");

            if (status == "Thử việc" && e.D("probationEnd") is DateOnly end && end.DayNumber - today.DayNumber <= warn)
                AddTask(e, "Kết thúc thử việc", "Đánh giá / tiếp nhận chính thức", end.ToString("yyyy-MM-dd"), "", "reviews");

            if (privileged)
            {
                foreach (var d in For("discipline", id).Where(d => d.S("recordType") != "Khen thưởng" && d.S("caseStatus") is not ("Đã hoàn tất" or "Đã có quyết định")))
                {
                    AddTask(e, "Kỷ luật cần xử lý", d.S("title"), d.S("eventDate"), d.S("id"), "discipline");
                }
            }
        }

        var workingCount = employees.Count(e => e.S("status") != "Đã nghỉ");
        var turnoverRate = workingCount + leftThisMonth > 0
            ? Math.Round(100.0 * leftThisMonth / (workingCount + leftThisMonth), 1)
            : 0.0;

        var departments = employees
            .Where(e => e.S("status") != "Đã nghỉ")
            .GroupBy(e => e.S("department") == "" ? "Chưa phân phòng ban" : e.S("department"))
            .OrderByDescending(g => g.Count())
            .Select(g => (JsonNode)new JsonObject { ["name"] = g.Key, ["count"] = g.Count() })
            .ToArray();

        var tenureGroups = new JsonArray(
            new JsonObject { ["name"] = "Dưới 3 tháng", ["count"] = tenureUnder3m },
            new JsonObject { ["name"] = "3 – 12 tháng", ["count"] = tenure3To12m },
            new JsonObject { ["name"] = "1 – 3 năm", ["count"] = tenure1To3y },
            new JsonObject { ["name"] = "Trên 3 năm", ["count"] = tenureOver3y });

        var activeCandidates = Data["candidates"].Count(c => c.S("stage") is not ("Đã nhận việc" or "Không đạt" or "Ứng viên từ chối"));
        var candidateFunnel = Data["candidates"]
            .GroupBy(c => c.S("stage") == "" ? "Mới ứng tuyển" : c.S("stage"))
            .OrderByDescending(g => g.Count())
            .Select(g => (JsonNode)new JsonObject { ["name"] = g.Key, ["count"] = g.Count() })
            .ToArray();

        var dashboard = new JsonObject
        {
            ["total"] = employees.Count,
            ["active"] = employees.Count(e => e.S("status") == "Đang làm"),
            ["probation"] = employees.Count(e => e.S("status") == "Thử việc"),
            ["onLeave"] = employees.Count(e => e.S("status") == "Tạm nghỉ"),
            ["left"] = employees.Count(e => e.S("status") == "Đã nghỉ"),
            ["newHiresThisMonth"] = newHiresThisMonth,
            ["leftThisMonth"] = leftThisMonth,
            ["turnoverRate"] = turnoverRate,
            ["departments"] = new JsonArray(departments),
            ["tenureGroups"] = tenureGroups,
            ["contractTypes"] = new JsonArray(contractTypeCounts.OrderByDescending(p => p.Value).Select(p => (JsonNode)new JsonObject { ["name"] = p.Key, ["count"] = p.Value }).ToArray()),
            ["genderBreakdown"] = new JsonArray(genderCounts.OrderByDescending(p => p.Value).Select(p => (JsonNode)new JsonObject { ["name"] = p.Key, ["count"] = p.Value }).ToArray()),
            ["birthdays"] = new JsonArray(birthdays.OrderBy(b => b["day"]!.GetValue<int>()).Select(x => (JsonNode)x).ToArray()),
            ["tasks"] = new JsonArray(tasks.Select(x => (JsonNode)x).ToArray())
        };

        if (privileged)
        {
            dashboard["totalPayroll"] = totalPayroll;
            dashboard["totalEmployerCost"] = totalEmployerCost;
            dashboard["averageProfileCompleteness"] = workingCompletenessCount > 0 ? (int)Math.Round(1.0 * completenessSum / workingCompletenessCount) : 0;
            dashboard["activeCandidatesCount"] = activeCandidates;
            dashboard["unreturnedAssetsTotal"] = unreturnedAssetsTotal;
            dashboard["pendingLeaveCount"] = pendingLeaveCount;
            dashboard["pendingOvertimeCount"] = pendingOvertimeCount;
            dashboard["pendingAdvanceCount"] = pendingAdvanceCount;
            dashboard["payrollByDepartment"] = new JsonArray(payrollByDept.OrderByDescending(p => p.Value).Select(p => (JsonNode)new JsonObject { ["name"] = p.Key, ["amount"] = p.Value }).ToArray());
            dashboard["candidateFunnel"] = new JsonArray(candidateFunnel);
        }
        return dashboard;
    }
}

public static class HrWorkspace
{
    internal static string Role(HttpContext c) => ((Dictionary<string, object>)c.Items["user"]!)["role"].ToString()!;
    internal static string Actor(HttpContext c) => ((Dictionary<string, object>)c.Items["user"]!)["username"].ToString()!;
    internal static IResult Error(string text, int code = 400) => Results.Json(new { error = text }, statusCode: code);

    public static void MapHrWorkspace(this WebApplication app, Store db)
    {
        app.MapGet("/api/workspace", (HttpContext ctx) =>
        {
            lock (db.Gate)
            {
                var snapshot = new HrSnapshot(db);
                var result = snapshot.Dashboard(Role(ctx) != "viewer");
                if (Role(ctx) != "viewer")
                {
                    var userId = ((Dictionary<string, object>)ctx.Items["user"]!)["id"].ToString()!;
                    HrApprovals.AppendReminders(result, db, Role(ctx), Actor(ctx), userId, snapshot);
                    HrOperations.AppendTaskReminders(result, db, snapshot);
                }
                return Results.Json(result);
            }
        });

        app.MapGet("/api/employees/{id}/dossier", (HttpContext ctx, string id) =>
        {
            lock (db.Gate)
            {
                if (db.Record(id)?.S("kind") != "employees") return Results.NotFound();
                var snapshot = new HrSnapshot(db);
                var result = snapshot.Dossier(id, Role(ctx) != "viewer");
                if (Role(ctx) != "viewer")
                {
                    var userId = ((Dictionary<string, object>)ctx.Items["user"]!)["id"].ToString()!;
                    result["approvals"] = new JsonArray(HrApprovals.Visible(db, Role(ctx), Actor(ctx), userId)
                        .Where(x => x.S("employeeId") == id)
                        .Select(x => (JsonNode)x)
                        .ToArray());
                    result["tasks"] = new JsonArray(HrOperations.Tasks(db, id, snapshot)
                        .Select(x => (JsonNode)x)
                        .ToArray());
                }
                return Results.Json(result);
            }
        });

        app.MapPost("/api/workflows", (HttpContext ctx, JsonObject input) => ExecuteWorkflow(ctx, input, db));
        app.MapHrApprovals(db);
    }

    internal sealed class WorkflowException(string message, int status = 400) : Exception(message)
    {
        public int Status { get; } = status;
    }

    internal sealed record PreparedRecord(string Kind, JsonObject Body, JsonObject? Before);

    internal sealed record WorkflowPlan(
        string RequestId,
        string RequestHash,
        string EmployeeId,
        string Operation,
        string Date,
        JsonObject Data,
        JsonObject EmployeeBefore,
        List<PreparedRecord> Records,
        string TaskSourceId);

    // Deterministic object ordering makes harmless JSON property-order changes safe to retry.
    internal static string RequestHash(JsonNode value)
    {
        JsonNode? Canonical(JsonNode? node) => node switch
        {
            JsonObject obj => new JsonObject(obj
                .OrderBy(p => p.Key, StringComparer.Ordinal)
                .Select(p => new KeyValuePair<string, JsonNode?>(p.Key, Canonical(p.Value)))),
            JsonArray array => new JsonArray(array.Select(Canonical).ToArray()),
            _ => node?.DeepClone()
        };
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Canonical(value)!.ToJsonString())));
    }

    public static void BumpEmployee(DbConnection c, Store db, string id, string actor, string action)
    {
        var rows = Query(c, "SELECT body FROM records WHERE id=@id AND kind='employees'", ("id", id));
        if (rows.Count == 0) return;

        var employee = JsonNode.Parse((string)rows[0]["body"])!.AsObject();
        var before = employee.ToJsonString();
        var nextVersion = int.Parse(employee.S("version")) + 1;
        employee["version"] = nextVersion;
        employee["updatedAt"] = DateTimeOffset.UtcNow.ToString("O");
        Execute(c, "UPDATE records SET version=@v,body=@b WHERE id=@id",
            ("v", nextVersion), ("b", employee.ToJsonString()), ("id", id));
        Audit(c, actor, action, id, before, employee.ToJsonString());
    }

    internal static JsonObject? WorkflowReplay(DbConnection c, string requestId, string hash)
    {
        var replay = Query(c, "SELECT after_json FROM audit WHERE action='Workflow' AND target=@id", ("id", requestId));
        if (replay.Count == 0) return null;

        var saved = JsonNode.Parse((string)replay[0]["after_json"])!.AsObject();
        if (saved.S("requestHash") != hash)
            throw new WorkflowException("Yêu cầu này đã hoàn tất với nội dung khác. Tải lại hồ sơ trước khi tạo lần điều chỉnh mới.", 409);
        return saved;
    }

    static IResult ExecuteWorkflow(HttpContext ctx, JsonObject input, Store db)
    {
        if (Role(ctx) != "admin")
            return Error("Nghiệp vụ cần được gửi đề xuất để quản trị viên phê duyệt.", 403);

        try
        {
            lock (db.Gate)
            {
                if (db.Records("approvals").Any(x => x.S("requestId") == input.S("requestId")))
                    throw new WorkflowException("Mã yêu cầu thuộc một đề xuất. Xử lý tại mục Đề xuất & phê duyệt.", 409);

                using var connection = db.Open();
                var hash = RequestHash(input);
                var replay = WorkflowReplay(connection, input.S("requestId"), hash);
                if (replay != null) return Results.Json(replay);

                var plan = PrepareWorkflow(input, db, hash);
                using var transaction = Begin(connection);
                var result = ApplyPreparedWorkflow(connection, db, plan, Actor(ctx));
                transaction.Commit();
                return Results.Json(result);
            }
        }
        catch (WorkflowException ex) { return Error(ex.Message, ex.Status); }
        catch (ArgumentException ex) { return Error(ex.Message); }
    }

    // Validation/preparation never writes. Approval submission and application use this same path.
    internal static WorkflowPlan PrepareWorkflow(JsonObject input, Store db, string? requestHash = null)
    {
        var operation = input.S("operation");
        if (operation is not ("contract" or "transfer" or "salary" or "leave" or "discipline" or "leaveRequest" or "overtimeRequest" or "advanceRequest"))
            throw new WorkflowException("Nghiệp vụ không hợp lệ.");
        if (!Guid.TryParse(input.S("requestId"), out _))
            throw new WorkflowException("Thiếu mã yêu cầu hợp lệ.");

        var employee = db.Record(input.S("employeeId"));
        if (employee?.S("kind") != "employees")
            throw new WorkflowException("Không tìm thấy nhân viên.");
        if (employee.S("version") != input.S("expectedEmployeeVersion"))
            throw new WorkflowException("Hồ sơ hoặc nghiệp vụ liên quan vừa thay đổi. Tải lại hồ sơ rồi lập lại đề xuất.", 409);
        if (input["data"] is not JsonObject supplied)
            throw new WorkflowException("Thiếu thông tin nghiệp vụ.");

        var data = (JsonObject)supplied.DeepClone();
        var employeeBefore = new HrSnapshot(db).Employee(employee);
        var assignmentError = HrOperations.ValidateAssignment(data, db, employeeBefore);
        if (assignmentError != null) throw new WorkflowException(assignmentError);

        var date = operation switch
        {
            "contract" or "leaveRequest" => data.S("startDate"),
            "overtimeRequest" => data.S("workDate"),
            "advanceRequest" => data.S("requestDate"),
            "discipline" => data.S("eventDate"),
            _ => data.S("effectiveDate")
        };
        if (!DateOnly.TryParseExact(date, "yyyy-MM-dd", out var effective))
            throw new WorkflowException("Cần ngày hiệu lực hợp lệ.");

        var employeeId = employee.S("id");
        var prepared = new List<PreparedRecord>();
        var taskSourceId = "";

        JsonObject Prepare(string kind, JsonObject value, string? existingId = null)
        {
            var old = existingId is null ? null : db.Record(existingId);
            if (existingId is not null && (old?.S("kind") != kind || old.S("employeeId") != employeeId))
                throw new WorkflowException("Bản ghi liên kết không thuộc nhân viên này.");

            var body = old == null ? new JsonObject() : (JsonObject)old.DeepClone();
            foreach (var (key, v) in value) body[key] = v?.DeepClone();

            body["id"] = existingId ?? Guid.NewGuid().ToString();
            body["kind"] = kind;
            body["employeeId"] = employeeId;
            body["version"] = (old == null ? 0 : int.Parse(old.S("version"))) + 1;
            body["updatedAt"] = DateTimeOffset.UtcNow.ToString("O");
            body["workflowId"] = input.S("requestId");
            foreach (var key in new[] { "state", "remainingDays", "overlap" }) body.Remove(key);

            prepared.Add(new(kind, body, old));
            return body;
        }

        JsonObject Copy(params string[] keys)
        {
            var body = new JsonObject();
            foreach (var key in keys)
            {
                if (data[key] != null) body[key] = data[key]!.DeepClone();
            }
            return body;
        }

        void AddSalary(string sourceId, string? existing = null)
        {
            var body = Copy("currentSalary", "baseSalary", "kpi", "allowance", "notes");
            body["effectiveDate"] = date;
            body["sourceRecordId"] = sourceId;
            if (body.S("currentSalary") == "")
                throw new WorkflowException("Đồng bộ lương cần nhập tổng lương.");
            Prepare("salary", body, existing);
        }

        if (operation == "contract")
        {
            var contractId = data.S("id");
            var old = contractId == "" ? null : db.Record(contractId);
            if (old != null && old.S("version") != data.S("version"))
                throw new WorkflowException("Hợp đồng vừa thay đổi. Tải lại trước khi lưu.", 409);

            var body = Copy(
                "number", "unit", "type", "parentNumber", "signed", "signedDate", "startDate", "endDate",
                "currentSalary", "baseSalary", "kpi", "allowance", "insuranceSalary", "notes",
                "department", "departmentId", "position", "positionId", "predecessorId");

            if (body.S("predecessorId") != "")
            {
                var predecessor = db.Record(body.S("predecessorId"));
                if (predecessor?.S("kind") != "contracts" || predecessor.S("employeeId") != employeeId || predecessor.S("id") == contractId)
                    throw new WorkflowException("Hợp đồng tiền nhiệm không hợp lệ hoặc không thuộc nhân viên này.");
            }

            var contract = Prepare("contracts", body, contractId == "" ? null : contractId);
            if ((data.S("syncWork") == "Có" || data.S("syncSalary") == "Có") && body.S("signed") != "Đã ký")
                throw new WorkflowException("Chỉ cập nhật công tác/lương khi hợp đồng đã ký.");

            if (data.S("syncWork") == "Có")
            {
                var work = new JsonObject
                {
                    ["effectiveDate"] = date,
                    ["status"] = body.S("type") == "Thử việc" ? "Thử việc" : "Đang làm",
                    ["department"] = body.S("department"),
                    ["departmentId"] = body.S("departmentId"),
                    ["position"] = body.S("position"),
                    ["positionId"] = body.S("positionId"),
                    ["reason"] = "Theo hợp đồng " + body.S("number"),
                    ["eventType"] = "Ký hợp đồng",
                    ["sourceRecordId"] = contract.S("id")
                };
                var related = Prepare("statuses", work, old?.S("workRecordId") is string wid && wid != "" ? wid : null);
                contract["workRecordId"] = related.S("id");
            }
            else if (old?.S("workRecordId") is string workId && workId != "")
            {
                throw new WorkflowException("Hợp đồng đã liên kết công tác. Giữ tùy chọn cập nhật công tác để không lệch dữ liệu.");
            }

            if (data.S("syncSalary") == "Có")
            {
                AddSalary(contract.S("id"), old?.S("salaryRecordId") is string sid && sid != "" ? sid : null);
                contract["salaryRecordId"] = prepared.Last().Body.S("id");
            }
            else if (old?.S("salaryRecordId") is string salaryId && salaryId != "")
            {
                throw new WorkflowException("Hợp đồng đã liên kết lương. Giữ tùy chọn cập nhật lương.");
            }

            if (body.S("signed") == "Đã ký" && body.S("type") != "Phụ lục" && (old == null || old.S("signed") != "Đã ký"))
                taskSourceId = contract.S("id");
        }
        else if (operation is "transfer" or "leave")
        {
            var body = Copy("effectiveDate", "department", "departmentId", "position", "positionId", "reason", "number", "eventType", "status");
            if (operation == "leave")
            {
                body["status"] = "Đã nghỉ";
                body["eventType"] = "Nghỉ việc";
            }
            else if (body.S("eventType") == "")
            {
                body["eventType"] = "Điều chuyển";
            }

            if (body.S("reason") == "")
                throw new WorkflowException("Cần lý do hoặc căn cứ quyết định.");

            var status = Prepare("statuses", body);
            if (operation == "transfer" && data.S("syncSalary") == "Có")
                AddSalary(status.S("id"));

            if (operation == "leave")
            {
                taskSourceId = status.S("id");
                if (data.S("closeContracts") == "Có")
                {
                    foreach (var old in db.RecordsForEmployee("contracts", employeeId).Where(x =>
                        x.S("type") != "Phụ lục"
                        && x.S("signed") == "Đã ký"
                        && (x.S("terminated") != "Có" || x.D("terminationDate") > effective)
                        && (x.D("endDate") == null || x.D("endDate") >= effective)))
                    {
                        Prepare("contracts", new JsonObject
                        {
                            ["terminated"] = "Có",
                            ["terminationDate"] = date,
                            ["terminationReason"] = body.S("reason"),
                            ["terminationSourceId"] = status.S("id")
                        }, old.S("id"));
                    }
                }
            }
        }
        else if (operation == "salary")
        {
            AddSalary("");
        }
        else if (operation == "leaveRequest")
        {
            var leaveId = data.S("id");
            var old = leaveId == "" ? null : db.Record(leaveId);
            if (old != null && old.S("version") != data.S("version"))
                throw new WorkflowException("Đơn nghỉ phép vừa thay đổi. Tải lại trước khi lưu.", 409);

            var body = Copy("leaveType", "startDate", "endDate", "days", "paid", "reason", "notes");
            if (body.S("leaveType") == "") body["leaveType"] = "Phép năm";
            if (body.S("paid") == "") body["paid"] = body.S("leaveType") == "Nghỉ không lương" ? "Không" : "Có";
            if (body.D("startDate") is DateOnly ls && body.D("endDate") is DateOnly le && body.S("days") == "")
                body["days"] = Domain.CountWorkingDays(ls, le).ToString(System.Globalization.CultureInfo.InvariantCulture);
            body["status"] = "Đã duyệt";

            if (body.S("leaveType") == "Phép năm" && body.D("startDate") is DateOnly reqStart)
            {
                var quota = Domain.AnnualLeaveQuota(employeeBefore.D("joinDate"), employeeBefore.S("status"), Domain.Today);
                decimal used = 0m;
                foreach (var existing in db.RecordsForEmployee("leaves", employeeId))
                {
                    if (existing.S("id") == leaveId) continue;
                    if (existing.S("status") is "" or "Đã duyệt" && existing.S("leaveType") == "Phép năm" && existing.D("startDate")?.Year == reqStart.Year)
                        used += existing.Num("days");
                }
                var requested = body.Num("days");
                if (quota <= 0m)
                    throw new WorkflowException("Nhân sự chưa đủ điều kiện hưởng phép năm (đang thử việc, đã nghỉ hoặc chưa có ngày vào làm).");
                if (used + requested > quota)
                    throw new WorkflowException($"Số ngày phép năm vượt quỹ còn lại ({Math.Max(0m, quota - used):0.#} / {quota:0.#} ngày).");
            }

            Prepare("leaves", body, leaveId == "" ? null : leaveId);
        }
        else if (operation == "overtimeRequest")
        {
            var otId = data.S("id");
            var old = otId == "" ? null : db.Record(otId);
            if (old != null && old.S("version") != data.S("version"))
                throw new WorkflowException("Đơn tăng ca vừa thay đổi. Tải lại trước khi lưu.", 409);

            var body = Copy("workDate", "otType", "hours", "reason", "notes");
            if (body.S("otType") == "") body["otType"] = "Ngày thường (150%)";
            body["multiplier"] = Domain.OvertimeMultiplier(body.S("otType")).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
            body["status"] = "Đã duyệt";

            if (employeeBefore.S("status") == "Đã nghỉ")
                throw new WorkflowException("Không thể đăng ký tăng ca cho nhân sự đã nghỉ việc.");

            var monthPrefix = date[..7];
            decimal usedMonthHours = 0m;
            foreach (var existing in db.RecordsForEmployee("overtime", employeeId))
            {
                if (existing.S("id") == otId) continue;
                if (existing.S("status") is "" or "Đã duyệt" && existing.S("workDate").StartsWith(monthPrefix, StringComparison.Ordinal))
                    usedMonthHours += existing.Num("hours");
            }
            var requestedHours = body.Num("hours");
            if (usedMonthHours + requestedHours > 60m)
                throw new WorkflowException($"Tổng giờ tăng ca tháng {monthPrefix} vượt trần 60 giờ theo Bộ luật Lao động (đã duyệt: {usedMonthHours:0.#} giờ).");

            Prepare("overtime", body, otId == "" ? null : otId);
        }
        else if (operation == "advanceRequest")
        {
            var advId = data.S("id");
            var old = advId == "" ? null : db.Record(advId);
            if (old != null && old.S("version") != data.S("version"))
                throw new WorkflowException("Đề nghị tạm ứng vừa thay đổi. Tải lại trước khi lưu.", 409);
            if (old != null && old.S("status") == "Đã khấu trừ")
                throw new WorkflowException("Khoản tạm ứng đã được khấu trừ vào bảng lương, không thể chỉnh sửa.");

            var body = Copy("requestDate", "deductPeriod", "amount", "reason", "notes");
            if (body.S("deductPeriod") == "") body["deductPeriod"] = date[..7];
            body["status"] = "Đã duyệt";

            if (employeeBefore.S("status") == "Đã nghỉ")
                throw new WorkflowException("Không thể tạm ứng lương cho nhân sự đã nghỉ việc.");

            var monthlySalary = employeeBefore.Num("currentSalary");
            var deductPeriod = body.S("deductPeriod");
            decimal existingPeriodAdvance = 0m;
            foreach (var existing in db.RecordsForEmployee("advances", employeeId))
            {
                if (existing.S("id") == advId) continue;
                if (existing.S("status") is "" or "Đã duyệt" or "Đã khấu trừ" && existing.S("deductPeriod") == deductPeriod)
                    existingPeriodAdvance += existing.Num("amount");
            }
            var requestedAmount = body.Num("amount");
            if (monthlySalary > 0m && existingPeriodAdvance + requestedAmount > monthlySalary)
                throw new WorkflowException($"Tổng tạm ứng kỳ {deductPeriod} ({existingPeriodAdvance + requestedAmount:N0} đ) vượt quá tổng lương tháng hiện hành ({monthlySalary:N0} đ).");

            Prepare("advances", body, advId == "" ? null : advId);
        }
        else
        {
            var caseId = data.S("id");
            var old = caseId == "" ? null : db.Record(caseId);
            if (old != null && old.S("version") != data.S("version"))
                throw new WorkflowException("Vụ việc vừa thay đổi. Tải lại trước khi lưu.", 409);

            var body = Copy("recordType", "title", "eventDate", "number", "decisionDate", "effectiveDate", "measure", "rewardAmount", "handler", "notes", "caseStatus");
            if (body.S("recordType") == "") body["recordType"] = "Kỷ luật / Sự cố";
            if (body.S("recordType") is not ("Kỷ luật / Sự cố" or "Khen thưởng"))
                throw new WorkflowException("Loại ghi nhận phải là Khen thưởng hoặc Kỷ luật / Sự cố.");
            if (body.S("caseStatus") == "") body["caseStatus"] = body.S("recordType") == "Khen thưởng" ? "Đã có quyết định" : "Đang xác minh";
            if (body.S("caseStatus") is not ("Đang xác minh" or "Chờ quyết định" or "Đã có quyết định" or "Đã hoàn tất"))
                throw new WorkflowException("Tiến độ xử lý vụ việc không hợp lệ.");

            Prepare("discipline", body, caseId == "" ? null : caseId);
        }

        foreach (var record in prepared)
        {
            var error = Domain.Validate(record.Kind, record.Body, db, record.Body.S("id"));
            if (error != null) throw new WorkflowException(error);
        }

        return new(input.S("requestId"), requestHash ?? RequestHash(input), employeeId, operation, date, data, employeeBefore, prepared, taskSourceId);
    }

    // Caller owns the transaction. The approval row and every derived record commit or roll back together.
    internal static JsonObject ApplyPreparedWorkflow(DbConnection c, Store db, WorkflowPlan plan, string actor)
    {
        var currentEmployee = Query(c, "SELECT version FROM records WHERE id=@id AND kind='employees'", ("id", plan.EmployeeId));
        if (currentEmployee.Count != 1 || Convert.ToInt32(currentEmployee[0]["version"]).ToString() != plan.EmployeeBefore.S("version"))
            throw new WorkflowException("Hồ sơ vừa được cập nhật. Chưa áp dụng đề xuất; hãy làm mới và lập lại từ dữ liệu mới.", 409);

        foreach (var record in plan.Records)
        {
            var current = Query(c, "SELECT version FROM records WHERE id=@id", ("id", record.Body.S("id")));
            if (record.Before == null
                ? current.Count != 0
                : current.Count != 1 || Convert.ToInt32(current[0]["version"]).ToString() != record.Before.S("version"))
            {
                throw new WorkflowException("Một bản ghi liên kết vừa thay đổi. Chưa áp dụng nghiệp vụ.", 409);
            }

            Execute(c,
                "INSERT INTO records VALUES(@id,@kind,@emp,@version,@body) ON CONFLICT(id) DO UPDATE SET version=excluded.version,body=excluded.body",
                ("id", record.Body.S("id")),
                ("kind", record.Kind),
                ("emp", plan.EmployeeId),
                ("version", int.Parse(record.Body.S("version"))),
                ("body", record.Body.ToJsonString()));
            Audit(c, actor, "Nghiệp vụ " + plan.Operation, record.Body.S("id"), record.Before?.ToJsonString() ?? "", record.Body.ToJsonString());
        }

        if (plan.TaskSourceId != "")
            HrOperations.AddWorkflowTasks(c, db, plan.EmployeeId, plan.Operation, plan.Date, plan.TaskSourceId, actor);

        BumpEmployee(c, db, plan.EmployeeId, actor, "Liên kết nghiệp vụ " + plan.Operation);

        var result = new JsonObject
        {
            ["employeeId"] = plan.EmployeeId,
            ["operation"] = plan.Operation,
            ["count"] = plan.Records.Count,
            ["requestHash"] = plan.RequestHash,
            ["recordIds"] = new JsonArray(plan.Records.Select(x => (JsonNode)JsonValue.Create(x.Body.S("id"))!).ToArray())
        };
        Audit(c, actor, "Workflow", plan.RequestId, "", result.ToJsonString());
        return result;
    }
}
