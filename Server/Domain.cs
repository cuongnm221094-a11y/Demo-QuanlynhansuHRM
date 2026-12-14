using System.Globalization;
using System.Text.Json.Nodes;

namespace BaoLai;

public static class Domain
{
    public static readonly string[] Kinds =
    [
        "employees", "contracts", "statuses", "discipline", "salary", "files",
        "dependents", "leaves", "assets", "insurance", "training", "reviews", "payroll", "candidates"
    ];

    static readonly string[] DateFields =
    [
        "birthDate", "idDate", "idExpiryDate", "joinDate", "probationStart", "probationEnd",
        "startDate", "endDate", "signedDate", "eventDate", "decisionDate",
        "effectiveDate", "terminationDate", "deductionStart", "deductionEnd",
        "assignedDate", "returnedDate", "expiryDate", "commitmentEndDate",
        "reviewDate", "appliedDate", "interviewDate"
    ];

    static readonly string[] MoneyFields =
    [
        "currentSalary", "baseSalary", "kpi", "allowance", "insuranceSalary", "rewardAmount",
        "value", "cost", "expectedSalary", "bonus", "deduction", "grossSalary",
        "bhxhEmployee", "bhytEmployee", "bhtnEmployee", "insuranceEmployer",
        "taxableIncome", "pitTax", "netSalary"
    ];

    public static string S(this JsonObject o, string k) => o[k]?.ToString().Trim() ?? "";

    public static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7));

    public static DateOnly? D(this JsonObject o, string k) =>
        DateOnly.TryParseExact(o.S(k), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? d
            : null;

    public static decimal Num(this JsonObject o, string k) =>
        decimal.TryParse(o.S(k), NumberStyles.Number, CultureInfo.InvariantCulture, out var v) ? v : 0m;

    public static string FormatTenure(DateOnly joinDate, DateOnly referenceDate)
    {
        if (joinDate > referenceDate) return "Chưa nhận việc";
        var years = referenceDate.Year - joinDate.Year;
        var months = referenceDate.Month - joinDate.Month;
        var days = referenceDate.Day - joinDate.Day;
        if (days < 0)
        {
            months--;
            var prev = referenceDate.AddMonths(-1);
            days += DateTime.DaysInMonth(prev.Year, prev.Month);
        }
        if (months < 0)
        {
            years--;
            months += 12;
        }
        if (years > 0) return months > 0 ? $"{years} năm {months} tháng" : $"{years} năm";
        if (months > 0) return days > 0 ? $"{months} tháng {days} ngày" : $"{months} tháng";
        return $"{Math.Max(0, days)} ngày";
    }

    public static int CompletedYears(DateOnly start, DateOnly referenceDate)
    {
        if (start > referenceDate) return 0;
        var years = referenceDate.Year - start.Year;
        if (start.AddYears(years) > referenceDate) years--;
        return Math.Max(0, years);
    }

    /// <summary>Vietnam Labor Code Art. 113-114: 12 days/year + 1 day per 5 years of seniority; prorated if joined in current year.</summary>
    public static decimal AnnualLeaveQuota(DateOnly? joinDate, string status, DateOnly referenceDate)
    {
        if (status is "Thử việc" or "Đã nghỉ" || joinDate is not DateOnly j || j > referenceDate)
            return 0m;
        if (j.Year == referenceDate.Year)
        {
            var months = 12 - j.Month + (j.Day <= 15 ? 1 : 0);
            return Math.Clamp(months, 1, 12);
        }
        return 12m + (CompletedYears(j, referenceDate) / 5);
    }

    public static decimal CountWorkingDays(DateOnly start, DateOnly end)
    {
        if (end < start) return 0m;
        var count = 0;
        for (var d = start; d <= end; d = d.AddDays(1))
        {
            if (d.DayOfWeek != DayOfWeek.Sunday) count++;
        }
        return count == 0 ? 1m : count;
    }

    /// <summary>Vietnam progressive 7-bracket PIT tax on monthly assessable income (VNĐ).</summary>
    public static decimal CalculateVietnamesePitTax(decimal assessableIncome)
    {
        if (assessableIncome <= 0m) return 0m;
        decimal tax = 0m;
        var brackets = new (decimal Limit, decimal Rate)[]
        {
            (5_000_000m, 0.05m),
            (10_000_000m, 0.10m),
            (18_000_000m, 0.15m),
            (32_000_000m, 0.20m),
            (52_000_000m, 0.25m),
            (80_000_000m, 0.30m),
            (decimal.MaxValue, 0.35m)
        };
        decimal prev = 0m;
        foreach (var (limit, rate) in brackets)
        {
            if (assessableIncome <= prev) break;
            var slice = Math.Min(assessableIncome, limit) - prev;
            tax += slice * rate;
            prev = limit;
        }
        return Math.Round(tax, 0, MidpointRounding.AwayFromZero);
    }

    public static string? Validate(string kind, JsonObject o, Store store, string id) =>
        Validate(kind, o, store, id, existingCodes: null);

    internal static string? Validate(string kind, JsonObject o, Store store, string id, HashSet<string>? existingCodes)
    {
        if (!Kinds.Contains(kind) || kind == "files")
            return "Loại dữ liệu không hợp lệ.";

        if (kind == "employees")
        {
            if (o.S("code") == "" || o.S("name") == "")
                return "Cần nhập mã và họ tên nhân viên.";

            if (existingCodes != null)
            {
                if (existingCodes.Contains(o.S("code")))
                    return "Mã nhân viên đã tồn tại.";
            }
            else if (store.Records(kind).Any(e => e.S("id") != id && e.S("code").Equals(o.S("code"), StringComparison.OrdinalIgnoreCase)))
            {
                return "Mã nhân viên đã tồn tại.";
            }

            var managerId = o.S("managerId");
            if (managerId != "")
            {
                if (managerId == id) return "Không thể chọn chính nhân viên làm quản lý trực tiếp.";
                if (store.Record(managerId)?.S("kind") != "employees") return "Quản lý trực tiếp không tồn tại.";
            }
        }
        else if (kind != "candidates" && store.Record(o.S("employeeId"))?.S("kind") != "employees")
        {
            return "Nhân viên không tồn tại.";
        }

        if (kind is "employees" or "statuses" && o.S("status") is not ("Thử việc" or "Đang làm" or "Tạm nghỉ" or "Đã nghỉ"))
            return "Trạng thái phải là Thử việc, Đang làm, Tạm nghỉ hoặc Đã nghỉ.";

        foreach (var f in DateFields)
        {
            if (o.S(f) != "" && o.D(f) == null)
                return $"Ngày {f} cần có dạng yyyy-MM-dd.";
        }

        if (o.D("birthDate") > Today)
            return "Ngày sinh không được ở tương lai.";

        if (o.D("probationEnd") < o.D("probationStart"))
            return "Ngày hết thử việc phải từ ngày bắt đầu trở đi.";

        foreach (var f in MoneyFields)
        {
            if (o.S(f) != "" && (!decimal.TryParse(o.S(f), NumberStyles.Number, CultureInfo.InvariantCulture, out var v) || v < 0))
                return $"Giá trị {f} phải là số không âm.";
        }

        if (kind == "contracts")
        {
            if (o.S("type") is not ("Thử việc" or "Xác định thời hạn" or "Không xác định thời hạn" or "Phụ lục"))
                return "Loại hợp đồng không hợp lệ.";
            if (o.S("number") == "" || o.D("startDate") == null || o.S("type") == "")
                return "Cần số hợp đồng, loại và ngày hiệu lực.";
            if (o.S("type") is not ("Không xác định thời hạn" or "Phụ lục") && o.D("endDate") == null)
                return "Hợp đồng có thời hạn cần ngày kết thúc.";

            var contracts = store.Records(kind);
            if (o.S("type") == "Phụ lục" && !contracts.Any(x => x.S("employeeId") == o.S("employeeId") && x.S("number") == o.S("parentNumber") && x.S("type") != "Phụ lục"))
                return "Phụ lục cần số hợp đồng gốc của cùng nhân viên.";
            if (o.S("type") == "Không xác định thời hạn" && o.D("endDate") != null)
                return "Hợp đồng không thời hạn không có ngày kết thúc.";
            if (o.D("endDate") < o.D("startDate"))
                return "Ngày kết thúc phải từ ngày bắt đầu trở đi.";
            if (contracts.Any(e => e.S("id") != id && e.S("number").Equals(o.S("number"), StringComparison.OrdinalIgnoreCase)))
                return "Số hợp đồng đã tồn tại.";
            if (o.S("signed") == "Đã ký" && o.D("signedDate") == null)
                return "Hợp đồng đã ký cần ngày ký.";
        }

        if (kind == "statuses" && (o.D("effectiveDate") == null || o.S("status") == ""))
            return "Cần trạng thái và ngày hiệu lực.";
        if (kind == "discipline" && (o.S("title") == "" || o.D("eventDate") == null))
            return "Cần nội dung vụ việc và ngày xảy ra.";
        if (kind == "salary" && o.D("effectiveDate") == null)
            return "Cần ngày hiệu lực của mức lương.";

        if (kind == "dependents")
        {
            if (o.S("fullName") == "" || o.S("relationship") == "")
                return "Cần họ tên thân nhân và mối quan hệ.";
            if (o.D("deductionStart") != null && o.D("deductionEnd") != null && o.D("deductionEnd") < o.D("deductionStart"))
                return "Ngày kết thúc giảm trừ phải từ ngày bắt đầu trở đi.";
        }

        if (kind == "leaves")
        {
            if (o.S("leaveType") == "" || o.D("startDate") == null || o.D("endDate") == null)
                return "Cần loại nghỉ, từ ngày và đến ngày.";
            if (o.D("endDate") < o.D("startDate"))
                return "Ngày kết thúc nghỉ phải từ ngày bắt đầu trở đi.";
            if (o.S("days") != "" && (!decimal.TryParse(o.S("days"), NumberStyles.Number, CultureInfo.InvariantCulture, out var days) || days <= 0 || days > 366))
                return "Số ngày nghỉ phải lớn hơn 0.";
            var st = o.S("status");
            if (st != "" && st is not ("Chờ duyệt" or "Đã duyệt" or "Từ chối" or "Đã hủy"))
                return "Trạng thái đơn nghỉ phép không hợp lệ.";
        }

        if (kind == "assets")
        {
            if (o.S("assetCode") == "" || o.S("assetName") == "" || o.D("assignedDate") == null)
                return "Cần mã tài sản, tên tài sản và ngày bàn giao.";
            if (o.D("returnedDate") != null && o.D("returnedDate") < o.D("assignedDate"))
                return "Ngày thu hồi phải từ ngày bàn giao trở đi.";
            var st = o.S("status");
            if (st != "" && st is not ("Đang sử dụng" or "Đã thu hồi" or "Báo mất / Hư hỏng"))
                return "Trạng thái tài sản không hợp lệ.";
        }

        if (kind == "insurance")
        {
            if (o.S("eventType") == "" || o.D("effectiveDate") == null)
                return "Cần nghiệp vụ BHXH và ngày hiệu lực.";
            var st = o.S("status");
            if (st != "" && st is not ("Chờ thực hiện" or "Đã nộp cơ quan BH" or "Hoàn tất"))
                return "Trạng thái hồ sơ BHXH không hợp lệ.";
        }

        if (kind == "training")
        {
            if (o.S("courseName") == "" || o.D("startDate") == null)
                return "Cần tên khóa học / chứng chỉ và ngày bắt đầu.";
            if (o.D("endDate") != null && o.D("endDate") < o.D("startDate"))
                return "Ngày kết thúc đào tạo phải từ ngày bắt đầu trở đi.";
        }

        if (kind == "reviews")
        {
            if (o.S("reviewType") == "" || o.S("period") == "" || o.D("reviewDate") == null || o.S("rating") == "")
                return "Cần loại đánh giá, kỳ đánh giá, ngày đánh giá và xếp loại.";
            if (o.S("score") != "" && (!decimal.TryParse(o.S("score"), NumberStyles.Number, CultureInfo.InvariantCulture, out var sc) || sc < 0 || sc > 100))
                return "Điểm đánh giá phải từ 0 đến 100.";
        }

        if (kind == "candidates")
        {
            if (o.S("fullName") == "" || o.D("appliedDate") == null)
                return "Cần họ tên ứng viên và ngày ứng tuyển.";
            if (o.S("stage") == "")
                return "Cần chọn giai đoạn tuyển dụng.";
        }

        if (kind == "payroll")
        {
            var period = o.S("period");
            if (!DateOnly.TryParseExact(period + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
                return "Kỳ lương phải có dạng yyyy-MM (ví dụ 2026-12).";
            var st = o.S("status");
            if (st != "" && st is not ("Nháp" or "Đã chốt" or "Đã chi trả"))
                return "Trạng thái bảng lương không hợp lệ.";
        }

        return null;
    }

    public static string ContractState(JsonObject o)
    {
        if (o.S("type") == "Phụ lục") return "Phụ lục";
        if (o.S("terminated") == "Có" && (o.D("terminationDate") == null || o.D("terminationDate") <= Today))
            return "Đã chấm dứt";
        if (o.S("signed") != "Đã ký") return "Chưa ký";
        if (o.D("startDate") > Today) return "Chưa hiệu lực";
        if (o.D("endDate") < Today) return "Hết hạn";
        return "Đang hiệu lực";
    }

    static DateOnly ContractEnd(JsonObject o)
    {
        var end = o.D("endDate") ?? DateOnly.MaxValue;
        if (o.S("terminated") == "Có" && o.D("terminationDate") is DateOnly t && t > DateOnly.MinValue && t.AddDays(-1) < end)
            end = t.AddDays(-1);
        return end;
    }

    public static JsonObject Display(JsonObject o, Store store, List<JsonObject>? contracts = null, List<JsonObject>? statuses = null) =>
        Display(o, store, contracts, statuses, contractsByEmployee: null, statusesByEmployee: null);

    internal static JsonObject Display(
        JsonObject o,
        Store store,
        List<JsonObject>? contracts,
        List<JsonObject>? statuses,
        ILookup<string, JsonObject>? contractsByEmployee,
        ILookup<string, JsonObject>? statusesByEmployee)
    {
        var result = (JsonObject)o.DeepClone();
        var kind = o.S("kind");

        if (kind == "contracts")
        {
            var state = ContractState(o);
            result["state"] = state;
            result["remainingDays"] = o.D("endDate") is DateOnly d ? JsonValue.Create(d.DayNumber - Today.DayNumber) : null;

            var employeeId = o.S("employeeId");
            IEnumerable<JsonObject> peerContracts = contractsByEmployee != null
                ? contractsByEmployee[employeeId]
                : (contracts ?? store.Records("contracts")).Where(x => x.S("employeeId") == employeeId);

            var hasOverlap = o.S("type") != "Phụ lục"
                && o.S("signed") == "Đã ký"
                && state != "Đã chấm dứt"
                && peerContracts.Any(x =>
                    x.S("type") != "Phụ lục"
                    && x.S("id") != o.S("id")
                    && x.S("signed") == "Đã ký"
                    && ContractState(x) != "Đã chấm dứt"
                    && (x.D("startDate") ?? DateOnly.MaxValue) <= ContractEnd(o)
                    && (o.D("startDate") ?? DateOnly.MaxValue) <= ContractEnd(x));

            result["overlap"] = hasOverlap ? "Cần kiểm tra chồng lấn" : "";
        }

        if (kind == "discipline" && result.S("recordType") == "")
            result["recordType"] = "Kỷ luật / Sự cố";

        if (kind == "leaves")
        {
            if (result.S("paid") == "")
                result["paid"] = result.S("leaveType") == "Nghỉ không lương" ? "Không" : "Có";
            if (result.S("status") == "")
                result["status"] = "Đã duyệt";
            if (result.S("days") == "" && result.D("startDate") is DateOnly ls && result.D("endDate") is DateOnly le)
                result["days"] = CountWorkingDays(ls, le).ToString(CultureInfo.InvariantCulture);
        }

        if (kind == "assets" && result.S("status") == "")
            result["status"] = "Đang sử dụng";

        if (kind == "insurance" && result.S("status") == "")
            result["status"] = "Chờ thực hiện";

        if (kind == "candidates" && result.S("stage") == "")
            result["stage"] = "Mới ứng tuyển";

        if (kind == "payroll" && result.S("status") == "")
            result["status"] = "Nháp";

        if (kind == "employees")
        {
            var employeeId = o.S("id");
            IEnumerable<JsonObject> employeeStatuses = statusesByEmployee != null
                ? statusesByEmployee[employeeId]
                : (statuses ?? store.Records("statuses")).Where(x => x.S("employeeId") == employeeId);

            var changes = employeeStatuses
                .Where(x => x.D("effectiveDate") <= Today)
                .OrderBy(x => x.D("effectiveDate"))
                .ThenBy(x => x.S("updatedAt"))
                .ToList();

            DateOnly? leaveDate = null;
            foreach (var change in changes)
            {
                result["status"] = change.S("status");
                if (change.S("status") == "Đã nghỉ" && change.D("effectiveDate") is DateOnly ld)
                    leaveDate = ld;
                if (change.S("department") != "")
                {
                    result["department"] = change.S("department");
                    result["departmentId"] = change.S("departmentId");
                }
                if (change.S("position") != "")
                {
                    result["position"] = change.S("position");
                    result["positionId"] = change.S("positionId");
                }
            }

            if (o.D("birthDate") is DateOnly b)
            {
                var age = Today.Year - b.Year;
                if (b.AddYears(age) > Today) age--;
                result["age"] = age;
                result["birthMonth"] = b.Month;
            }

            if (o.D("joinDate") is DateOnly j)
            {
                var endRef = result.S("status") == "Đã nghỉ" && leaveDate is DateOnly leftAt && leftAt >= j ? leftAt : Today;
                result["tenureDays"] = Math.Max(0, endRef.DayNumber - j.DayNumber);
                result["tenure"] = FormatTenure(j, endRef);
            }
        }

        return result;
    }
}
