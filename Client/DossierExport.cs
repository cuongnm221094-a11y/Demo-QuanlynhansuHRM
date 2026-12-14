using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using System.Xml.Linq;

namespace BaoLai.Client;

public static class DossierExport
{
    public static void Write(string path, JsonObject dossier)
    {
        var sheets = new List<(string Name, Field[] Fields, List<JsonObject> Rows)>();
        var employee = dossier["employee"]!.AsObject();
        sheets.Add((
            "Thông tin nhân viên",
            [.. Schema.Employee, new("tenure", "Thâm niên"), new("currentContractNumber", "Hợp đồng hiện tại"), new("contractEndDate", "Hết hạn hợp đồng", "date"), new("currentSalary", "Tổng lương hiện tại", "money"), new("salaryEffectiveDate", "Hiệu lực lương", "date")],
            [employee]));

        foreach (var (kind, name) in new[]
        {
            ("contracts", "Hợp đồng"), ("statuses", "Công tác"), ("salary", "Lịch sử lương"),
            ("discipline", "Khen thưởng Kỷ luật"), ("leaves", "Nghỉ phép"), ("attendance", "Chấm công"),
            ("overtime", "Tăng ca OT"), ("advances", "Tạm ứng lương"), ("dependents", "Người thân"),
            ("insurance", "Bảo hiểm xã hội"), ("assets", "Tài sản"), ("training", "Đào tạo Chứng chỉ"),
            ("reviews", "Đánh giá KPI"), ("files", "Tài liệu"), ("timeline", "Dòng thời gian")
        })
        {
            if (dossier[kind] is not JsonArray array) continue;
            var fields = kind == "timeline"
                ? new Field[] { new("date", "Ngày", "date"), new("title", "Nghiệp vụ"), new("detail", "Chi tiết"), new("future", "Hiệu lực") }
                : kind == "files"
                    ? Schema.Columns("files").Where(f => f.Key != "employeeName").ToArray()
                    : Schema.Get(kind).Where(f => f.Key != "employeeId").ToArray();
            if (kind == "statuses") fields = [.. fields, new("eventType", "Loại nghiệp vụ"), new("sourceRecordId", "ID nghiệp vụ nguồn")];
            if (kind == "discipline") fields = [.. fields, new("caseStatus", "Tiến độ")];
            sheets.Add((name, fields, array.Select(x => x!.AsObject()).ToList()));
        }

        if (dossier["approvals"] is JsonArray approvals)
            sheets.Add(("Đề xuất phê duyệt", [new("title", "Nội dung"), new("status", "Trạng thái"), new("effectiveDate", "Ngày áp dụng", "date"), new("createdBy", "Người đề xuất"), new("createdAt", "Ngày gửi"), new("reviewedBy", "Người xử lý"), new("reviewedAt", "Ngày xử lý"), new("comment", "Ý kiến", "memo")], approvals.Select(x => x!.AsObject()).ToList()));
        if (dossier["tasks"] is JsonArray tasks)
            sheets.Add(("Tiếp nhận bàn giao", [new("title", "Công việc"), new("status", "Trạng thái"), new("dueDate", "Đến hạn", "date"), new("assignee", "Người phụ trách"), new("notes", "Ghi chú", "memo"), new("completedAt", "Hoàn tất lúc"), new("linkedRecordId", "Tham chiếu nghiệp vụ nguồn")], tasks.Select(x => x!.AsObject()).ToList()));

        WriteSheets(path, sheets);
    }

    public static void WriteSummaryReport(string path, JsonObject dashboard, List<JsonObject> employees, List<JsonObject> reminders, bool privileged, string appName)
    {
        var sheets = new List<(string Name, Field[] Fields, List<JsonObject> Rows)>();

        var kpiRows = new List<JsonObject>
        {
            new() { ["metric"] = "Đơn vị / Hệ thống", ["value"] = appName, ["note"] = "Xuất lúc " + DateTime.Now.ToString("dd/MM/yyyy HH:mm") },
            new() { ["metric"] = "Tổng hồ sơ nhân sự", ["value"] = dashboard["total"]?.ToString() ?? employees.Count.ToString(), ["note"] = "Toàn bộ trạng thái" },
            new() { ["metric"] = "Đang làm chính thức", ["value"] = dashboard["active"]?.ToString() ?? "0", ["note"] = "" },
            new() { ["metric"] = "Đang thử việc", ["value"] = dashboard["probation"]?.ToString() ?? "0", ["note"] = "" },
            new() { ["metric"] = "Tạm nghỉ", ["value"] = dashboard["onLeave"]?.ToString() ?? "0", ["note"] = "" },
            new() { ["metric"] = "Đã nghỉ việc", ["value"] = dashboard["left"]?.ToString() ?? "0", ["note"] = "" },
            new() { ["metric"] = "Nhân sự mới trong tháng", ["value"] = dashboard["newHiresThisMonth"]?.ToString() ?? "0", ["note"] = "Theo ngày vào làm" },
            new() { ["metric"] = "Nghỉ việc trong tháng", ["value"] = dashboard["leftThisMonth"]?.ToString() ?? "0", ["note"] = "Theo quyết định nghỉ việc" },
            new() { ["metric"] = "Tỷ lệ nghỉ việc tháng (%)", ["value"] = (dashboard["turnoverRate"]?.ToString() ?? "0") + "%", ["note"] = "" },
            new() { ["metric"] = "Tổng việc cần xử lý", ["value"] = reminders.Count.ToString(), ["note"] = "Hợp đồng, thử việc, đề xuất, công việc, OT, tạm ứng" }
        };
        if (privileged)
        {
            if (dashboard["totalPayroll"] != null)
                kpiRows.Add(new JsonObject { ["metric"] = "Quỹ lương hiện hành (VNĐ)", ["value"] = Ui.FormatValue("currentSalary", dashboard["totalPayroll"]!.ToString()), ["note"] = "Tổng lương hiệu lực của nhân sự chưa nghỉ việc" });
            if (dashboard["totalEmployerCost"] != null)
                kpiRows.Add(new JsonObject { ["metric"] = "Tổng chi phí NS dự kiến (gồm BH DN 21.5%)", ["value"] = Ui.FormatValue("currentSalary", dashboard["totalEmployerCost"]!.ToString()), ["note"] = "Ước tính theo lương hiện hành + BHXH doanh nghiệp" });
            if (dashboard["averageProfileCompleteness"] != null)
                kpiRows.Add(new JsonObject { ["metric"] = "Độ hoàn thiện hồ sơ trung bình (%)", ["value"] = dashboard["averageProfileCompleteness"] + "%", ["note"] = "Tính trên 16 tiêu chí hồ sơ chuẩn" });
        }
        sheets.Add(("Tổng quan & Biến động", [new("metric", "Chỉ tiêu"), new("value", "Giá trị"), new("note", "Ghi chú")], kpiRows));

        List<JsonObject> PairRows(string key) =>
            (dashboard[key] as JsonArray)?.OfType<JsonObject>().Select(x => (JsonObject)x.DeepClone()).ToList() ?? [];

        sheets.Add(("Phân bổ phòng ban", [new("name", "Phòng ban"), new("count", "Số nhân sự")], PairRows("departments")));
        sheets.Add(("Cơ cấu thâm niên", [new("name", "Nhóm thâm niên"), new("count", "Số nhân sự")], PairRows("tenureGroups")));
        sheets.Add(("Cơ cấu hợp đồng", [new("name", "Loại hợp đồng"), new("count", "Số nhân sự")], PairRows("contractTypes")));

        var staffFields = privileged
            ? new Field[] { new("code", "Mã NV"), new("name", "Họ tên"), new("department", "Phòng ban"), new("position", "Vị trí"), new("status", "Trạng thái"), new("joinDate", "Ngày vào làm", "date"), new("tenure", "Thâm niên"), new("currentContractNumber", "Hợp đồng"), new("contractEndDate", "Hết hạn HĐ", "date"), new("currentSalary", "Tổng lương", "money") }
            : new Field[] { new("code", "Mã NV"), new("name", "Họ tên"), new("department", "Phòng ban"), new("position", "Vị trí"), new("status", "Trạng thái"), new("joinDate", "Ngày vào làm", "date"), new("tenure", "Thâm niên"), new("currentContractNumber", "Hợp đồng"), new("contractEndDate", "Hết hạn HĐ", "date") };
        sheets.Add(("Danh sách nhân sự", staffFields, employees));
        sheets.Add(("Việc cần xử lý", Schema.Columns("dashboard"), reminders));
        sheets.Add(("Sinh nhật tháng này", [new("code", "Mã NV"), new("name", "Họ tên"), new("department", "Phòng ban"), new("birthDate", "Ngày sinh", "date")], PairRows("birthdays")));

        if (privileged)
        {
            sheets.Add(("Phân bổ quỹ lương", [new("name", "Phòng ban"), new("amount", "Quỹ lương tháng (VNĐ)", "money")], PairRows("payrollByDepartment")));
            sheets.Add(("Phễu tuyển dụng", [new("name", "Giai đoạn tuyển dụng"), new("count", "Số ứng viên")], PairRows("candidateFunnel")));
            var leaveCompFields = new Field[] { new("code", "Mã NV"), new("name", "Họ tên"), new("department", "Phòng ban"), new("annualLeaveQuota", "Phép năm định mức"), new("annualLeaveUsed", "Đã nghỉ"), new("annualLeaveRemaining", "Phép còn lại"), new("monthOvertimeHours", "Giờ OT tháng"), new("profileCompleteness", "Hoàn thiện HS (%)"), new("missingSummary", "Thông tin còn thiếu") };
            sheets.Add(("Phép năm & Hoàn thiện HS", leaveCompFields, employees.Where(e => e["status"]?.ToString() != "Đã nghỉ").ToList()));
        }

        WriteSheets(path, sheets);
    }

    /// <summary>Exports Vietnam BHXH D02-LT monthly increase/decrease/adjustment report joined with Employee Core.</summary>
    public static void WriteInsuranceD02Report(string path, List<JsonObject> insuranceRows, List<JsonObject> employees)
    {
        static string S(JsonObject? o, string k) => o?[k]?.ToString()?.Trim() ?? "";
        static decimal Num(JsonObject? o, string k) => decimal.TryParse(S(o, k), NumberStyles.Number, CultureInfo.InvariantCulture, out var v) ? v : 0m;
        var empById = employees.ToDictionary(e => S(e, "id"), StringComparer.Ordinal);
        var detailRows = new List<JsonObject>();
        decimal totalSalary = 0m, totalEmpPay = 0m, totalOrgPay = 0m;
        int incCount = 0, decCount = 0, adjCount = 0;

        foreach (var ins in insuranceRows)
        {
            empById.TryGetValue(S(ins, "employeeId"), out var emp);
            var sal = Num(ins, "insuranceSalary");
            var empPay = Math.Round(sal * 0.105m, 0, MidpointRounding.AwayFromZero);
            var orgPay = Math.Round(sal * 0.215m, 0, MidpointRounding.AwayFromZero);
            var ev = S(ins, "eventType");
            if (ev == "Báo tăng") incCount++;
            else if (ev == "Báo giảm") decCount++;
            else if (ev == "Điều chỉnh mức đóng") adjCount++;
            if (ev != "Báo giảm") { totalSalary += sal; totalEmpPay += empPay; totalOrgPay += orgPay; }

            detailRows.Add(new JsonObject
            {
                ["code"] = emp != null ? S(emp, "code") : "",
                ["name"] = emp != null ? S(emp, "name") : S(ins, "employeeName"),
                ["socialInsuranceNo"] = S(ins, "socialInsuranceNo") != "" ? S(ins, "socialInsuranceNo") : S(emp, "socialInsuranceNo"),
                ["birthDate"] = S(emp, "birthDate"),
                ["gender"] = S(emp, "gender"),
                ["idNumber"] = S(emp, "idNumber"),
                ["department"] = S(emp, "department"),
                ["position"] = S(emp, "position"),
                ["eventType"] = ev,
                ["effectiveDate"] = S(ins, "effectiveDate"),
                ["insuranceSalary"] = sal.ToString(CultureInfo.InvariantCulture),
                ["empContribution"] = empPay.ToString(CultureInfo.InvariantCulture),
                ["orgContribution"] = orgPay.ToString(CultureInfo.InvariantCulture),
                ["totalContribution"] = (empPay + orgPay).ToString(CultureInfo.InvariantCulture),
                ["hospital"] = S(ins, "hospital") != "" ? S(ins, "hospital") : S(emp, "healthInsurancePlace"),
                ["status"] = S(ins, "status"),
                ["notes"] = S(ins, "notes")
            });
        }

        var d02Fields = new Field[]
        {
            new("code", "Mã NV"), new("name", "Họ và tên"), new("socialInsuranceNo", "Mã số BHXH"),
            new("birthDate", "Ngày sinh", "date"), new("gender", "Giới tính"), new("idNumber", "Số CCCD"),
            new("department", "Phòng ban"), new("position", "Chức danh / Công việc"),
            new("eventType", "Nghiệp vụ (D02-LT)"), new("effectiveDate", "Ngày hiệu lực", "date"),
            new("insuranceSalary", "Mức lương đóng BH", "money"), new("empContribution", "NLĐ đóng (10.5%)", "money"),
            new("orgContribution", "DN đóng (21.5%)", "money"), new("totalContribution", "Tổng đóng (32%)", "money"),
            new("hospital", "Nơi ĐK KCB ban đầu"), new("status", "Trạng thái"), new("notes", "Ghi chú")
        };
        var summaryRows = new List<JsonObject>
        {
            new() { ["metric"] = "Số lao động Báo tăng", ["value"] = incCount.ToString(CultureInfo.InvariantCulture), ["note"] = "Tham gia mới / tăng lại" },
            new() { ["metric"] = "Số lao động Báo giảm", ["value"] = decCount.ToString(CultureInfo.InvariantCulture), ["note"] = "Nghỉ việc / nghỉ không lương >= 14 ngày" },
            new() { ["metric"] = "Số lao động Điều chỉnh mức đóng", ["value"] = adjCount.ToString(CultureInfo.InvariantCulture), ["note"] = "" },
            new() { ["metric"] = "Tổng quỹ lương tham gia BHXH (VNĐ)", ["value"] = totalSalary.ToString(CultureInfo.InvariantCulture), ["note"] = "Không gồm hồ sơ báo giảm" },
            new() { ["metric"] = "Tổng NLĐ đóng 10.5% (VNĐ)", ["value"] = totalEmpPay.ToString(CultureInfo.InvariantCulture), ["note"] = "BHXH 8% · BHYT 1.5% · BHTN 1%" },
            new() { ["metric"] = "Tổng DN đóng 21.5% (VNĐ)", ["value"] = totalOrgPay.ToString(CultureInfo.InvariantCulture), ["note"] = "BHXH 17.5% · BHYT 3% · BHTN 1%" },
            new() { ["metric"] = "Tổng số tiền nộp cơ quan BHXH 32% (VNĐ)", ["value"] = (totalEmpPay + totalOrgPay).ToString(CultureInfo.InvariantCulture), ["note"] = "Đối chiếu biểu mẫu D02-LT" }
        };
        WriteSheets(path, [
            ("Danh sách D02-LT", d02Fields, detailRows),
            ("Tổng hợp nộp BHXH", [new("metric", "Chỉ tiêu"), new("value", "Giá trị"), new("note", "Ghi chú")], summaryRows)
        ]);
    }

    /// <summary>Exports Department Payroll Cost Allocation & Vietnam Accounting Journal Entries (TT200/TT133: 642/334/338/3335).</summary>
    public static void WritePayrollAllocationReport(string path, string period, List<JsonObject> allocationRows)
    {
        var fields = new Field[]
        {
            new("department", "Phòng ban / Trung tâm chi phí"), new("headcount", "Số nhân sự"),
            new("debitAccount", "TK Nợ chi phí (gợi ý)"), new("grossSalary", "Tổng lương Gross (Có 334)", "money"),
            new("otPay", "Trong đó Lương OT", "money"), new("insuranceEmployee", "BH NLĐ 10.5% (Nợ 334/Có 338)", "money"),
            new("insuranceEmployer", "BH DN 21.5% (Nợ CP/Có 338)", "money"), new("pitTax", "Thuế TNCN (Nợ 334/Có 3335)", "money"),
            new("advanceDeduction", "Khấu trừ tạm ứng (Nợ 334/Có 141)", "money"), new("netSalary", "Thực lĩnh chuyển khoản", "money"),
            new("employerTotalCost", "Tổng chi phí nhân sự DN", "money")
        };
        WriteSheets(path, [("Phân bổ lương " + period, fields, allocationRows)]);
    }

    /// <summary>Exports Annual Personal Income Tax Settlement (Mẫu 05-1/BK-QTT-TNCN).</summary>
    public static void WriteAnnualTaxSettlementReport(string path, JsonObject report)
    {
        var year = report["year"]?.ToString() ?? DateTime.Today.Year.ToString(CultureInfo.InvariantCulture);
        var regime = report["taxRegime"]?.ToString() ?? "2026";
        var rows = (report["rows"] as JsonArray)?.OfType<JsonObject>().ToList() ?? [];
        var fields = new Field[]
        {
            new("employeeCode", "Mã NV"), new("fullName", "Họ và tên"), new("taxCode", "Mã số thuế"),
            new("idNumber", "Số CCCD"), new("department", "Phòng ban"), new("monthsCount", "Số tháng có TN"),
            new("dependentMonths", "Tổng tháng NPT"), new("totalGross", "Tổng TN chịu thuế (Gross)", "money"),
            new("totalTaxExempt", "TN miễn thuế (OT / phụ cấp)", "money"), new("totalInsuranceEmployee", "BH bắt buộc NLĐ đóng", "money"),
            new("totalPersonalDeduction", "Tổng giảm trừ gia cảnh", "money"), new("annualAssessableIncome", "TN tính thuế cả năm", "money"),
            new("annualTaxDue", "Thuế TNCN phải nộp cả năm", "money"), new("totalTaxWithheld", "Thuế đã khấu trừ trong năm", "money"),
            new("taxDifference", "Chênh lệch (+Nộp thêm / -Hoàn)", "money"), new("settlementStatus", "Kết quả quyết toán")
        };
        var summary = new List<JsonObject>
        {
            new() { ["metric"] = "Năm quyết toán", ["value"] = year, ["note"] = regime == "2020" ? "Biểu 7 bậc (NQ 954/2020: 11tr / 4,4tr)" : "Biểu 5 bậc (Luật Thuế TNCN 2026 & NQ 110/2025: 15,5tr / 6,2tr)" },
            new() { ["metric"] = "Số cá nhân quyết toán", ["value"] = rows.Count.ToString(CultureInfo.InvariantCulture), ["note"] = "" },
            new() { ["metric"] = "Tổng thu nhập Gross cả năm (VNĐ)", ["value"] = report["totalGross"]?.ToString() ?? "0", ["note"] = "" },
            new() { ["metric"] = "Tổng thuế TNCN phải nộp (VNĐ)", ["value"] = report["totalAnnualTaxDue"]?.ToString() ?? "0", ["note"] = "" },
            new() { ["metric"] = "Tổng thuế đã khấu trừ theo tháng (VNĐ)", ["value"] = report["totalTaxWithheld"]?.ToString() ?? "0", ["note"] = "" },
            new() { ["metric"] = "Chênh lệch tổng (VNĐ)", ["value"] = report["totalDifference"]?.ToString() ?? "0", ["note"] = "Dương = nộp thêm · Âm = nộp thừa / hoàn thuế" }
        };
        WriteSheets(path, [
            ("05-1 BK-QTT-TNCN " + year, fields, rows),
            ("Tổng hợp quyết toán", [new("metric", "Chỉ tiêu"), new("value", "Giá trị"), new("note", "Ghi chú")], summary)
        ]);
    }

    public static void WritePrintableProfileHtml(string path, JsonObject dossier, string appName, bool privileged)
    {
        var employee = dossier["employee"]!.AsObject();
        static string E(string? value) => WebUtility.HtmlEncode(value ?? "");
        static string S(JsonObject o, string key) => o[key]?.ToString() ?? "";

        var sb = new StringBuilder();
        sb.AppendLine("<!doctype html><html lang=\"vi\"><head><meta charset=\"utf-8\">");
        sb.AppendLine($"<title>Hồ sơ nhân sự · {E(S(employee, "code"))} - {E(S(employee, "name"))}</title>");
        sb.AppendLine("""
            <style>
              * { box-sizing: border-box; }
              body { font-family: "Segoe UI", system-ui, sans-serif; color: #1F2937; background: #F1F4F9; margin: 0; padding: 24px; line-height: 1.5; }
              .page { max-width: 900px; margin: 0 auto; background: #fff; border: 1px solid #E5E7EB; border-radius: 12px; padding: 32px 36px; }
              .topbar { display: flex; justify-content: space-between; align-items: flex-start; border-bottom: 2px solid #2563EB; padding-bottom: 16px; margin-bottom: 20px; }
              .brand { font-size: 12px; font-weight: 700; color: #2563EB; text-transform: uppercase; letter-spacing: .05em; }
              h1 { margin: 6px 0 4px; font-size: 26px; }
              .sub { color: #64748B; font-size: 13px; }
              .badge { display: inline-block; padding: 4px 10px; border-radius: 10px; background: #EBF3FF; color: #2563EB; font-weight: 600; font-size: 12px; }
              .print-btn { background: #2563EB; color: #fff; border: 0; border-radius: 8px; padding: 9px 16px; font-weight: 600; cursor: pointer; }
              h2 { font-size: 15px; color: #1D4ED8; border-bottom: 1px solid #E5E7EB; padding-bottom: 6px; margin: 22px 0 12px; }
              .grid { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 10px 24px; }
              .kv { font-size: 13px; }
              .k { color: #64748B; font-size: 11px; display: block; }
              .v { font-weight: 600; }
              table { width: 100%; border-collapse: collapse; font-size: 12.5px; margin-top: 6px; }
              th, td { border: 1px solid #E5E7EB; padding: 7px 9px; text-align: left; }
              th { background: #F8FAFC; color: #475569; font-weight: 600; }
              @media print { body { background: #fff; padding: 0; } .page { border: 0; padding: 0; max-width: none; } .print-btn { display: none; } }
            </style>
            """);
        sb.AppendLine("</head><body><div class=\"page\">");
        sb.AppendLine("<div class=\"topbar\"><div>");
        sb.AppendLine($"<div class=\"brand\">{E(appName)} · SƠ YẾU LÝ LỊCH NHÂN SỰ</div>");
        sb.AppendLine($"<h1>{E(S(employee, "name"))}</h1>");
        var meta = string.Join(" · ", new[] { S(employee, "code"), S(employee, "department"), S(employee, "position") }.Where(x => x != ""));
        sb.AppendLine($"<div class=\"sub\">{E(meta)}</div>");
        var tenure = S(employee, "tenure");
        sb.AppendLine($"<div style=\"margin-top:8px\"><span class=\"badge\">{E(S(employee, "status"))}</span>{(tenure.Length > 0 ? $" <span class=\"sub\" style=\"margin-left:8px\">Thâm niên: <strong>{E(tenure)}</strong></span>" : "")}</div>");
        sb.AppendLine("</div><div><button class=\"print-btn\" onclick=\"window.print()\">In / Lưu PDF</button></div></div>");

        var hiddenForViewer = new HashSet<string>(StringComparer.Ordinal) { "idNumber", "idDate", "idExpiryDate", "taxCode", "socialInsuranceNo", "healthInsurancePlace", "bankAccount", "bank", "currentSalary", "baseSalary", "kpi", "allowance", "insuranceSalary" };
        foreach (var group in Schema.Employee.GroupBy(f => EditWindow.SectionFor("employees", f.Key)))
        {
            var visibleFields = group.Where(f => privileged || !hiddenForViewer.Contains(f.Key)).ToArray();
            if (visibleFields.Length == 0) continue;
            sb.AppendLine($"<h2>{E(group.Key)}</h2><div class=\"grid\">");
            foreach (var f in visibleFields)
            {
                var raw = f.Key == "managerId" ? S(employee, "managerName") : S(employee, f.Key);
                var val = raw == "" ? "—" : Ui.FormatValue(f.Key, raw);
                sb.AppendLine($"<div class=\"kv\"><span class=\"k\">{E(f.Label.TrimEnd(' ', '*'))}</span><span class=\"v\">{E(val)}</span></div>");
            }
            sb.AppendLine("</div>");
        }

        void RenderTable(string heading, string key, Field[] cols)
        {
            if (dossier[key] is not JsonArray arr || arr.Count == 0) return;
            sb.AppendLine($"<h2>{E(heading)} ({arr.Count})</h2><table><thead><tr>");
            foreach (var c in cols) sb.Append($"<th>{E(c.Label)}</th>");
            sb.AppendLine("</tr></thead><tbody>");
            foreach (var item in arr.OfType<JsonObject>())
            {
                sb.Append("<tr>");
                foreach (var c in cols)
                {
                    var val = Ui.FormatValue(c.Key, S(item, c.Key));
                    sb.Append($"<td>{E(val == "" ? "—" : val)}</td>");
                }
                sb.AppendLine("</tr>");
            }
            sb.AppendLine("</tbody></table>");
        }

        RenderTable("Hợp đồng lao động", "contracts", [new("number", "Số HĐ"), new("type", "Loại"), new("startDate", "Hiệu lực"), new("endDate", "Hết hạn"), new("state", "Tình trạng")]);
        RenderTable("Quá trình công tác", "statuses", [new("effectiveDate", "Ngày hiệu lực"), new("eventType", "Nghiệp vụ"), new("status", "Trạng thái"), new("department", "Phòng ban"), new("position", "Vị trí"), new("reason", "Lý do")]);
        if (privileged)
        {
            RenderTable("Lịch sử lương", "salary", [new("effectiveDate", "Ngày hiệu lực"), new("currentSalary", "Tổng lương"), new("baseSalary", "Lương cơ bản"), new("kpi", "KPI"), new("allowance", "Phụ cấp"), new("notes", "Ghi chú")]);
            RenderTable("Khen thưởng & Kỷ luật", "discipline", [new("eventDate", "Ngày"), new("recordType", "Loại"), new("title", "Nội dung"), new("measure", "Hình thức"), new("rewardAmount", "Mức thưởng/phạt"), new("number", "Số QĐ")]);
            RenderTable("Người thân & Người phụ thuộc", "dependents", [new("fullName", "Họ tên"), new("relationship", "Quan hệ"), new("birthDate", "Ngày sinh"), new("isTaxDependent", "Giảm trừ TNCN"), new("deductionStart", "Từ ngày"), new("deductionEnd", "Đến ngày")]);
            RenderTable("Nghỉ phép", "leaves", [new("leaveType", "Loại nghỉ"), new("startDate", "Từ ngày"), new("endDate", "Đến ngày"), new("days", "Số ngày"), new("status", "Trạng thái"), new("reason", "Lý do")]);
            RenderTable("Tăng ca (OT)", "overtime", [new("workDate", "Ngày"), new("otType", "Loại OT"), new("hours", "Số giờ"), new("status", "Trạng thái"), new("reason", "Nội dung")]);
            RenderTable("Tạm ứng lương", "advances", [new("requestDate", "Ngày đề nghị"), new("deductPeriod", "Kỳ trừ"), new("amount", "Số tiền"), new("status", "Trạng thái"), new("reason", "Lý do")]);
            RenderTable("Bảo hiểm xã hội", "insurance", [new("effectiveDate", "Hiệu lực"), new("eventType", "Nghiệp vụ"), new("insuranceSalary", "Mức đóng"), new("status", "Trạng thái")]);
            RenderTable("Tài sản cấp phát", "assets", [new("assetCode", "Mã TS"), new("assetName", "Tên tài sản"), new("assignedDate", "Ngày giao"), new("returnedDate", "Ngày trả"), new("status", "Trạng thái")]);
            RenderTable("Đào tạo & Chứng chỉ", "training", [new("courseName", "Khóa học / Chứng chỉ"), new("recordType", "Phân loại"), new("startDate", "Ngày cấp"), new("expiryDate", "Hết hạn"), new("result", "Kết quả")]);
            RenderTable("Đánh giá & KPI", "reviews", [new("reviewDate", "Ngày ĐG"), new("reviewType", "Loại"), new("period", "Kỳ"), new("score", "Điểm"), new("kpiCompletion", "% KPI"), new("rating", "Xếp loại"), new("recommendation", "Đề xuất")]);
        }

        sb.AppendLine($"<p class=\"sub\" style=\"margin-top:24px;text-align:right\">Xuất từ {E(appName)} lúc {DateTime.Now:dd/MM/yyyy HH:mm}</p>");
        sb.AppendLine("</div></body></html>");
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
    }

    internal static void WriteSheets(string path, List<(string Name, Field[] Fields, List<JsonObject> Rows)> sheets)
    {
        XNamespace n = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        XNamespace r = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        XNamespace p = "http://schemas.openxmlformats.org/package/2006/relationships";
        XNamespace t = "http://schemas.openxmlformats.org/package/2006/content-types";

        using var memory = new MemoryStream();
        using var zip = new ZipArchive(memory, ZipArchiveMode.Create, true);

        void Xml(string name, XElement element)
        {
            using var writer = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
            writer.Write(element.ToString());
        }

        Xml("_rels/.rels", new XElement(p + "Relationships",
            new XElement(p + "Relationship", new XAttribute("Id", "rId1"), new XAttribute("Type", r.NamespaceName + "/officeDocument"), new XAttribute("Target", "xl/workbook.xml"))));

        var types = new XElement(t + "Types",
            new XElement(t + "Default", new XAttribute("Extension", "rels"), new XAttribute("ContentType", "application/vnd.openxmlformats-package.relationships+xml")),
            new XElement(t + "Default", new XAttribute("Extension", "xml"), new XAttribute("ContentType", "application/xml")),
            new XElement(t + "Override", new XAttribute("PartName", "/xl/workbook.xml"), new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml")),
            new XElement(t + "Override", new XAttribute("PartName", "/xl/styles.xml"), new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml")));

        var rels = new XElement(p + "Relationships",
            new XElement(p + "Relationship", new XAttribute("Id", "styles"), new XAttribute("Type", r.NamespaceName + "/styles"), new XAttribute("Target", "styles.xml")));
        var workbookSheets = new XElement(n + "sheets");

        static string Col(int i)
        {
            var s = "";
            for (i++; i > 0; i = (i - 1) / 26) s = (char)('A' + (i - 1) % 26) + s;
            return s;
        }

        for (int i = 0; i < sheets.Count; i++)
        {
            var sheet = sheets[i];
            var id = i + 1;
            types.Add(new XElement(t + "Override", new XAttribute("PartName", $"/xl/worksheets/sheet{id}.xml"), new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml")));
            rels.Add(new XElement(p + "Relationship", new XAttribute("Id", "rId" + id), new XAttribute("Type", r.NamespaceName + "/worksheet"), new XAttribute("Target", $"worksheets/sheet{id}.xml")));
            workbookSheets.Add(new XElement(n + "sheet", new XAttribute("name", sheet.Name), new XAttribute("sheetId", id), new XAttribute(r + "id", "rId" + id)));

            var data = new XElement(n + "sheetData");
            data.Add(new XElement(n + "row", new XAttribute("r", 1),
                sheet.Fields.Select((f, c) => new XElement(n + "c", new XAttribute("r", Col(c) + "1"), new XAttribute("s", 3), new XAttribute("t", "inlineStr"),
                    new XElement(n + "is", new XElement(n + "t", f.Label))))));

            for (int row = 0; row < sheet.Rows.Count; row++)
            {
                var element = new XElement(n + "row", new XAttribute("r", row + 2));
                for (int col = 0; col < sheet.Fields.Length; col++)
                {
                    var f = sheet.Fields[col];
                    var value = sheet.Rows[row][f.Key]?.ToString() ?? "";
                    var cell = new XElement(n + "c", new XAttribute("r", Col(col) + (row + 2)));
                    if (f.Type == "money" && decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var amount))
                    {
                        cell.Add(new XAttribute("s", 2), new XElement(n + "v", amount.ToString(CultureInfo.InvariantCulture)));
                    }
                    else if (f.Type == "date" && DateTime.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                    {
                        cell.Add(new XAttribute("s", 1), new XElement(n + "v", date.ToOADate().ToString(CultureInfo.InvariantCulture)));
                    }
                    else
                    {
                        cell.Add(new XAttribute("t", "inlineStr"), new XElement(n + "is", new XElement(n + "t", new XAttribute(XNamespace.Xml + "space", "preserve"), value)));
                    }
                    element.Add(cell);
                }
                data.Add(element);
            }

            Xml($"xl/worksheets/sheet{id}.xml", new XElement(n + "worksheet",
                new XElement(n + "sheetViews", new XElement(n + "sheetView", new XAttribute("workbookViewId", 0),
                    new XElement(n + "pane", new XAttribute("ySplit", 1), new XAttribute("topLeftCell", "A2"), new XAttribute("state", "frozen")))),
                new XElement(n + "cols", sheet.Fields.Select((f, c) => new XElement(n + "col", new XAttribute("min", c + 1), new XAttribute("max", c + 1), new XAttribute("width", f.Type == "memo" ? 48 : 25), new XAttribute("customWidth", 1)))),
                data,
                new XElement(n + "autoFilter", new XAttribute("ref", "A1:" + Col(sheet.Fields.Length - 1) + (sheet.Rows.Count + 1)))));
        }

        Xml("xl/workbook.xml", new XElement(n + "workbook", new XAttribute(XNamespace.Xmlns + "r", r), workbookSheets));
        Xml("xl/_rels/workbook.xml.rels", rels);
        Xml("[Content_Types].xml", types);
        var styles = XElement.Parse("<styleSheet xmlns=\"" + n + "\"><numFmts count=\"1\"><numFmt numFmtId=\"164\" formatCode=\"dd/mm/yyyy\"/></numFmts><fonts count=\"2\"><font><sz val=\"11\"/><name val=\"Calibri\"/></font><font><b/><sz val=\"11\"/><color rgb=\"FFFFFFFF\"/><name val=\"Calibri\"/></font></fonts><fills count=\"3\"><fill><patternFill patternType=\"none\"/></fill><fill><patternFill patternType=\"gray125\"/></fill><fill><patternFill patternType=\"solid\"><fgColor rgb=\"FF2563EB\"/><bgColor indexed=\"64\"/></patternFill></fill></fills><borders count=\"1\"><border/></borders><cellStyleXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/></cellStyleXfs><cellXfs count=\"4\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\"/><xf numFmtId=\"164\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyNumberFormat=\"1\"/><xf numFmtId=\"4\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyNumberFormat=\"1\"/><xf numFmtId=\"0\" fontId=\"1\" fillId=\"2\" borderId=\"0\" xfId=\"0\" applyFont=\"1\" applyFill=\"1\"/></cellXfs></styleSheet>");
        Xml("xl/styles.xml", styles);
        zip.Dispose();

        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        File.WriteAllBytes(temporary, memory.ToArray());
        File.Move(temporary, path, true);
    }
}
