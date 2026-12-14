using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using System.Xml.Linq;

namespace BaoLai.Client;

/// <summary>Generates official Vietnamese HR documents (HTML A4 print/PDF and pure OpenXML .docx) directly from Employee Core records.</summary>
public static class DocumentTemplates
{
    static string S(JsonObject? o, string key) => o?[key]?.ToString()?.Trim() ?? "";
    static string E(string? v) => WebUtility.HtmlEncode(v ?? "");
    static string DateVi(string raw) =>
        DateTime.TryParseExact(raw, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? d.ToString("dd/MM/yyyy")
            : (string.IsNullOrWhiteSpace(raw) ? "…/…/……" : raw);
    static string MoneyVi(string raw) =>
        decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out var d)
            ? d.ToString("#,0", CultureInfo.GetCultureInfo("vi-VN")) + " VNĐ"
            : "—";

    public static void WriteContractDocument(string path, JsonObject employee, JsonObject contract, string appName, bool docx)
    {
        var type = S(contract, "type");
        var docTitle = type == "Thử việc" ? "HỢP ĐỒNG THỬ VIỆC" : type == "Phụ lục" ? "PHỤ LỤC HỢP ĐỒNG LAO ĐỘNG" : "HỢP ĐỒNG LAO ĐỘNG";
        var number = S(contract, "number") == "" ? "……/HĐLĐ" : S(contract, "number");
        var unit = S(contract, "unit") == "" ? appName : S(contract, "unit");

        var paragraphs = new List<(string Text, bool Bold, bool Center, int Size)>
        {
            ("CỘNG HÒA XÃ HỘI CHỦ NGHĨA VIỆT NAM", true, true, 12),
            ("Độc lập – Tự do – Hạnh phúc", true, true, 12),
            ("----------------***----------------", false, true, 11),
            ("", false, false, 11),
            (docTitle, true, true, 16),
            ($"Số: {number}", true, true, 12),
            ($"Hôm nay, ngày {DateVi(S(contract, "signedDate") == "" ? S(contract, "startDate") : S(contract, "signedDate"))}, chúng tôi gồm có:", false, false, 11),
            ("BÊN A (NGƯỜI SỬ DỤNG LAO ĐỘNG):", true, false, 12),
            ($"- Đơn vị / Công ty: {unit}", false, false, 11),
            ("BÊN B (NGƯỜI LAO ĐỘNG):", true, false, 12),
            ($"- Ông / Bà: {S(employee, "name")}    (Mã NV: {S(employee, "code")})", true, false, 11),
            ($"- Ngày sinh: {DateVi(S(employee, "birthDate"))}    Giới tính: {S(employee, "gender")}", false, false, 11),
            ($"- Số CCCD: {S(employee, "idNumber")}    Ngày cấp: {DateVi(S(employee, "idDate"))}", false, false, 11),
            ($"- Địa chỉ thường trú / liên hệ: {S(employee, "address")}", false, false, 11),
            ($"- Điện thoại: {S(employee, "phone")}    Email: {(S(employee, "workEmail") != "" ? S(employee, "workEmail") : S(employee, "personalEmail"))}", false, false, 11),
            ("Hai bên thỏa thuận ký kết hợp đồng với các điều khoản sau:", false, false, 11),
            ("Điều 1. Thời hạn và công việc hợp đồng", true, false, 12),
            ($"- Loại hợp đồng: {type}" + (S(contract, "parentNumber") != "" ? $" (kèm HĐ gốc số {S(contract, "parentNumber")})" : ""), false, false, 11),
            ($"- Thời hạn hiệu lực: Từ ngày {DateVi(S(contract, "startDate"))}" + (S(contract, "endDate") != "" ? $" đến hết ngày {DateVi(S(contract, "endDate"))}" : " (Không xác định thời hạn)"), false, false, 11),
            ($"- Bộ phận / Phòng ban: {(S(contract, "department") != "" ? S(contract, "department") : S(employee, "department"))}", false, false, 11),
            ($"- Chức danh / Vị trí công việc: {(S(contract, "position") != "" ? S(contract, "position") : S(employee, "position"))}", false, false, 11),
            ("Điều 2. Quyền lợi, chế độ lương và bảo hiểm", true, false, 12),
            ($"- Mức lương cơ bản: {MoneyVi(S(contract, "baseSalary"))}", false, false, 11),
            ($"- Tổng thu nhập thỏa thuận: {MoneyVi(S(contract, "currentSalary") != "" ? S(contract, "currentSalary") : S(employee, "currentSalary"))}", false, false, 11),
            ($"- Mức lương làm căn cứ đóng BHXH: {MoneyVi(S(contract, "insuranceSalary") != "" ? S(contract, "insuranceSalary") : S(contract, "baseSalary"))}", false, false, 11),
            ($"- Tài khoản nhận lương: {S(employee, "bankAccount")} — {S(employee, "bank")}", false, false, 11),
            ("Điều 3. Điều khoản thi hành", true, false, 12),
            ($"- Ghi chú / Thỏa thuận bổ sung: {(S(contract, "notes") == "" ? "Theo Nội quy lao động và Quy chế công ty." : S(contract, "notes"))}", false, false, 11),
            ("- Hợp đồng được lập thành 02 bản có giá trị pháp lý như nhau, mỗi bên giữ 01 bản.", false, false, 11)
        };

        if (docx) WriteDocx(path, docTitle, paragraphs, ("ĐẠI DIỆN NGƯỜI SỬ DỤNG LAO ĐỘNG", "NGƯỜI LAO ĐỘNG"));
        else WriteOfficialHtml(path, docTitle, unit, paragraphs, ("ĐẠI DIỆN BÊN A", "NGƯỜI LAO ĐỘNG (BÊN B)"));
    }

    public static void WriteDecisionDocument(string path, string kind, JsonObject employee, JsonObject record, string appName, bool docx)
    {
        var number = S(record, "number") == "" ? "……/QĐ-NS" : S(record, "number");
        var dateStr = kind == "discipline" ? S(record, "decisionDate") : S(record, "effectiveDate");
        if (dateStr == "") dateStr = S(record, "eventDate") != "" ? S(record, "eventDate") : DateTime.Today.ToString("yyyy-MM-dd");

        string docTitle = kind switch
        {
            "statuses" => S(record, "status") == "Đã nghỉ" ? "QUYẾT ĐỊNH CHẤM DỨT HỢP ĐỒNG LAO ĐỘNG" : "QUYẾT ĐỊNH " + (S(record, "eventType") == "" ? "ĐIỀU CHUYỂN / BỔ NHIỆM" : S(record, "eventType").ToUpperInvariant()),
            "salary" => "QUYẾT ĐỊNH ĐIỀU CHỈNH MỨC LƯƠNG",
            "discipline" => S(record, "recordType") == "Khen thưởng" ? "QUYẾT ĐỊNH KHEN THƯỞNG NHÂN VIÊN" : "QUYẾT ĐỊNH XỬ LÝ KỶ LUẬT LAO ĐỘNG",
            _ => "QUYẾT ĐỊNH NHÂN SỰ"
        };

        var paragraphs = new List<(string Text, bool Bold, bool Center, int Size)>
        {
            (appName.ToUpperInvariant(), true, true, 12),
            ("CỘNG HÒA XÃ HỘI CHỦ NGHĨA VIỆT NAM · Độc lập – Tự do – Hạnh phúc", true, true, 11),
            ($"Số: {number}        Ngày {DateVi(dateStr)}", false, true, 11),
            ("", false, false, 11),
            (docTitle, true, true, 16),
            ("Căn cứ Bộ luật Lao động nước Cộng hòa Xã hội Chủ nghĩa Việt Nam;", false, false, 11),
            ($"Căn cứ Quy chế tổ chức và hoạt động của {appName};", false, false, 11),
            ("QUYẾT ĐỊNH:", true, true, 13),
            ($"Điều 1. Đối với Ông / Bà: {S(employee, "name")} (Mã NV: {S(employee, "code")})", true, false, 11),
            ($"- Phòng ban hiện tại: {S(employee, "department")}    Chức danh: {S(employee, "position")}", false, false, 11),
        };

        if (kind == "statuses")
        {
            paragraphs.Add(($"- Nội dung nghiệp vụ: {(S(record, "eventType") == "" ? S(record, "status") : S(record, "eventType"))} — Trạng thái: {S(record, "status")}", false, false, 11));
            if (S(record, "department") != "") paragraphs.Add(($"- Phòng ban áp dụng: {S(record, "department")}", false, false, 11));
            if (S(record, "position") != "") paragraphs.Add(($"- Chức danh áp dụng: {S(record, "position")}", false, false, 11));
            paragraphs.Add(($"- Ngày hiệu lực: {DateVi(S(record, "effectiveDate"))}", true, false, 11));
            paragraphs.Add(($"- Căn cứ / Lý do: {S(record, "reason")}", false, false, 11));
        }
        else if (kind == "salary")
        {
            paragraphs.Add(($"- Tổng mức lương mới: {MoneyVi(S(record, "currentSalary"))}", true, false, 11));
            paragraphs.Add(($"- Trong đó: Lương cơ bản {MoneyVi(S(record, "baseSalary"))} · KPI {MoneyVi(S(record, "kpi"))} · Phụ cấp {MoneyVi(S(record, "allowance"))}", false, false, 11));
            paragraphs.Add(($"- Ngày hiệu lực: {DateVi(S(record, "effectiveDate"))}", true, false, 11));
            if (S(record, "notes") != "") paragraphs.Add(($"- Ghi chú: {S(record, "notes")}", false, false, 11));
        }
        else if (kind == "discipline")
        {
            paragraphs.Add(($"- Phân loại: {(S(record, "recordType") == "" ? "Kỷ luật / Sự cố" : S(record, "recordType"))}", true, false, 11));
            paragraphs.Add(($"- Nội dung: {S(record, "title")}", false, false, 11));
            if (S(record, "measure") != "") paragraphs.Add(($"- Hình thức áp dụng: {S(record, "measure")}", false, false, 11));
            if (S(record, "rewardAmount") != "") paragraphs.Add(($"- Mức thưởng / phạt: {MoneyVi(S(record, "rewardAmount"))}", true, false, 11));
            paragraphs.Add(($"- Ngày hiệu lực: {DateVi(S(record, "effectiveDate") != "" ? S(record, "effectiveDate") : S(record, "eventDate"))}", false, false, 11));
        }

        paragraphs.Add(("Điều 2. Bộ phận Nhân sự, Kế toán, các phòng ban liên quan và Ông / Bà có tên tại Điều 1 chịu trách nhiệm thi hành Quyết định này.", false, false, 11));

        if (docx) WriteDocx(path, docTitle, paragraphs, ("NGƯỜI ĐƯỢC ÁP DỤNG", "GIÁM ĐỐC / NGƯỜI ĐẠI DIỆN"));
        else WriteOfficialHtml(path, docTitle, appName, paragraphs, ("NHÂN SỰ LIÊN QUAN", "GIÁM ĐỐC / ĐẠI DIỆN ĐƠN VỊ"));
    }

    public static void WriteEmploymentCertificate(string path, JsonObject employee, string appName, bool docx)
    {
        var docTitle = "GIẤY XÁC NHẬN CÔNG TÁC";
        var paragraphs = new List<(string Text, bool Bold, bool Center, int Size)>
        {
            (appName.ToUpperInvariant(), true, true, 12),
            ("CỘNG HÒA XÃ HỘI CHỦ NGHĨA VIỆT NAM", true, true, 12),
            ("Độc lập – Tự do – Hạnh phúc", true, true, 12),
            ("", false, false, 11),
            (docTitle, true, true, 16),
            ($"Ngày {DateTime.Today:dd} tháng {DateTime.Today:MM} năm {DateTime.Today:yyyy}", false, true, 11),
            ($"{appName} xác nhận nhân sự có thông tin sau đây đang công tác tại đơn vị:", false, false, 11),
            ($"- Họ và tên: {S(employee, "name")}    (Mã NV: {S(employee, "code")})", true, false, 11),
            ($"- Ngày sinh: {DateVi(S(employee, "birthDate"))}    Giới tính: {S(employee, "gender")}", false, false, 11),
            ($"- Số CCCD: {S(employee, "idNumber")}    Ngày cấp: {DateVi(S(employee, "idDate"))}", false, false, 11),
            ($"- Phòng ban: {S(employee, "department")}    Chức danh: {S(employee, "position")}", false, false, 11),
            ($"- Ngày bắt đầu làm việc: {DateVi(S(employee, "joinDate"))}" + (S(employee, "tenure") != "" ? $" (Thâm niên: {S(employee, "tenure")})" : ""), false, false, 11),
            ($"- Trạng thái công tác hiện tại: {S(employee, "status")}", true, false, 11),
            ($"- Loại hợp đồng hiện tại: {(S(employee, "contractType") == "" ? "—" : S(employee, "contractType"))} (Số: {(S(employee, "currentContractNumber") == "" ? "—" : S(employee, "currentContractNumber"))})", false, false, 11),
            ("Giấy xác nhận này được cấp theo đề nghị của nhân sự để bổ sung hồ sơ cá nhân theo quy định.", false, false, 11)
        };

        if (docx) WriteDocx(path, docTitle, paragraphs, ("NGƯỜI ĐỀ NGHỊ", "XÁC NHẬN CỦA ĐƠN VỊ"));
        else WriteOfficialHtml(path, docTitle, appName, paragraphs, ("NGƯỜI ĐỀ NGHỊ", "ĐẠI DIỆN ĐƠN VỊ"));
    }

    public static void WriteOfferLetter(string path, JsonObject candidate, string appName, bool docx)
    {
        var docTitle = "THƯ MỜI NHẬN VIỆC (OFFER LETTER)";
        var salaryStr = S(candidate, "offerSalary") != "" ? MoneyVi(S(candidate, "offerSalary")) : (S(candidate, "expectedSalary") != "" ? MoneyVi(S(candidate, "expectedSalary")) : "Theo thỏa thuận");
        var joinDate = S(candidate, "expectedJoinDate") != "" ? DateVi(S(candidate, "expectedJoinDate")) : "……/……/……";

        var paragraphs = new List<(string Text, bool Bold, bool Center, int Size)>
        {
            (appName.ToUpperInvariant(), true, true, 12),
            ("CỘNG HÒA XÃ HỘI CHỦ NGHĨA VIỆT NAM · Độc lập – Tự do – Hạnh phúc", true, true, 11),
            ($"Ngày {DateTime.Today:dd} tháng {DateTime.Today:MM} năm {DateTime.Today:yyyy}", false, true, 11),
            ("", false, false, 11),
            (docTitle, true, true, 16),
            ($"Kính gửi Ông / Bà: {S(candidate, "fullName")}", true, false, 12),
            ($"Điện thoại: {S(candidate, "phone")}    Email: {S(candidate, "email")}", false, false, 11),
            ($"Chúc mừng Ông / Bà đã vượt qua các vòng phỏng vấn tuyển dụng. {appName} trân trọng gửi Thư mời nhận việc với các thông tin chi tiết sau:", false, false, 11),
            ("1. Vị trí & Phòng ban công tác:", true, false, 12),
            ($"- Chức danh / Vị trí: {S(candidate, "position")}", false, false, 11),
            ($"- Bộ phận / Phòng ban: {S(candidate, "department")}", false, false, 11),
            ($"- Ngày dự kiến nhận việc: {joinDate}", true, false, 11),
            ("2. Chế độ thu nhập & Phúc lợi:", true, false, 12),
            ($"- Mức thu nhập đề nghị: {salaryStr} / tháng", true, false, 11),
            ("- Chế độ bảo hiểm (BHXH, BHYT, BHTN), phép năm, đánh giá KPI và thưởng lễ/Tết theo Quy chế công ty và Bộ luật Lao động Việt Nam.", false, false, 11),
            ("3. Hồ sơ cần chuẩn bị khi nhận việc:", true, false, 12),
            ("- CCCD gắn chip (bản sao công chứng), Sơ yếu lý lịch, Bằng cấp/Chứng chỉ liên quan, Số tài khoản ngân hàng và Mã số thuế / BHXH (nếu có).", false, false, 11),
            ($"- Ghi chú bổ sung: {(S(candidate, "notes") == "" ? "Vui lòng xác nhận phản hồi trước ngày nhận việc." : S(candidate, "notes"))}", false, false, 11),
            ($"Rất mong được chào đón Ông / Bà gia nhập đội ngũ {appName}!", false, false, 11)
        };

        if (docx) WriteDocx(path, docTitle, paragraphs, ("XÁC NHẬN CỦA ỨNG VIÊN", "ĐẠI DIỆN BỘ PHẬN NHÂN SỰ"));
        else WriteOfficialHtml(path, docTitle, appName, paragraphs, ("XÁC NHẬN CỦA ỨNG VIÊN", "ĐẠI DIỆN " + appName.ToUpperInvariant()));
    }

    static string PayslipBodyHtml(JsonObject row, string appName, bool includePrintButton)
    {
        var period = S(row, "period");
        var regime = S(row, "taxRegime") == "2020" ? "Biểu 7 bậc (2020)" : "Biểu 5 bậc (Luật 2026)";
        var sb = new StringBuilder();
        sb.AppendLine("<div class=\"slip\">");
        sb.Append($"<div class=\"head\"><div><div class=\"brand\">{E(appName)} · PHIẾU LƯƠNG CÁ NHÂN</div><h1>Kỳ lương tháng {E(period)}</h1><div class=\"sub\">{E(S(row, "employeeName"))} · {E(S(row, "department"))} · {E(S(row, "position"))}</div></div>");
        if (includePrintButton) sb.Append("<button class=\"btn\" onclick=\"window.print()\">In / Lưu PDF</button>");
        sb.AppendLine("</div>");
        sb.AppendLine("<table><thead><tr><th>Khoản mục</th><th style=\"text-align:right\">Giá trị</th></tr></thead><tbody>");
        void Row(string label, string val) => sb.AppendLine($"<tr><td>{E(label)}</td><td class=\"num\">{E(val)}</td></tr>");
        Row("Ngày công chuẩn / Thực tế", $"{S(row, "standardDays")} ngày / {S(row, "workedDays")} ngày");
        Row("Nghỉ hưởng lương / Nghỉ không lương", $"{S(row, "paidLeaveDays")} ngày / {S(row, "unpaidLeaveDays")} ngày");
        var otW = S(row, "otWeekdayHours"); var otWe = S(row, "otWeekendHours"); var otH = S(row, "otHolidayHours");
        if ((otW != "" && otW != "0") || (otWe != "" && otWe != "0") || (otH != "" && otH != "0"))
            Row("Giờ tăng ca (150% / 200% / 300%)", $"{(otW == "" ? "0" : otW)}h / {(otWe == "" ? "0" : otWe)}h / {(otH == "" ? "0" : otH)}h");
        Row("Lương cơ bản", MoneyVi(S(row, "baseSalary")));
        var kpiPct = S(row, "kpiPercent");
        var kpiVal = S(row, "actualKpi") != "" ? S(row, "actualKpi") : S(row, "kpi");
        Row(kpiPct != "" && kpiPct != "100" ? $"Lương KPI (Đạt {kpiPct}%)" : "Lương KPI", MoneyVi(kpiVal));
        Row("Phụ cấp", MoneyVi(S(row, "allowance")));
        if (S(row, "otPay") != "" && S(row, "otPay") != "0")
            Row($"Lương tăng ca OT (Miễn thuế: {MoneyVi(S(row, "otTaxExempt"))})", MoneyVi(S(row, "otPay")));
        Row("Thưởng trong kỳ", MoneyVi(S(row, "bonus")));
        Row("Tổng thu nhập (Gross)", MoneyVi(S(row, "grossSalary")));
        Row("BHXH NLĐ đóng (8%)", "- " + MoneyVi(S(row, "bhxhEmployee")));
        Row("BHYT NLĐ đóng (1.5%)", "- " + MoneyVi(S(row, "bhytEmployee")));
        Row("BHTN NLĐ đóng (1%)", "- " + MoneyVi(S(row, "bhtnEmployee")));
        Row($"Thuế TNCN ({regime} · NPT: {S(row, "dependentCount")})", "- " + MoneyVi(S(row, "pitTax")));
        if (S(row, "advanceDeduction") != "" && S(row, "advanceDeduction") != "0")
            Row("Khấu trừ tạm ứng lương", "- " + MoneyVi(S(row, "advanceDeduction")));
        Row("Khấu trừ / Kỷ luật khác", "- " + MoneyVi(S(row, "deduction")));
        sb.AppendLine($"<tr class=\"total\"><td>THỰC LĨNH (NET)</td><td class=\"num\">{E(MoneyVi(S(row, "netSalary")))}</td></tr>");
        sb.AppendLine("</tbody></table>");
        sb.AppendLine($"<p class=\"sub\" style=\"margin-top:14px\">Tài khoản nhận lương: <strong>{E(S(row, "bankAccount"))}</strong> — {E(S(row, "bank"))} · Trạng thái: <strong>{E(S(row, "status"))}</strong></p>");
        sb.AppendLine($"<p class=\"sub\" style=\"text-align:right\">Xuất từ {E(appName)} lúc {DateTime.Now:dd/MM/yyyy HH:mm}</p>");
        sb.AppendLine("</div>");
        return sb.ToString();
    }

    const string PayslipCss = """
        <style>
          * { box-sizing: border-box; }
          body { font-family: "Segoe UI", system-ui, sans-serif; color: #1F2937; background: #F1F4F9; margin: 0; padding: 24px; }
          .toolbar { max-width: 760px; margin: 0 auto 14px; display: flex; justify-content: space-between; align-items: center; }
          .slip { max-width: 760px; margin: 0 auto 24px; background: #fff; border: 1px solid #E5E7EB; border-radius: 12px; padding: 26px 32px; page-break-after: always; box-shadow: 0 2px 10px rgba(15, 23, 42, 0.05); }
          .slip:last-child { page-break-after: auto; }
          .head { display: flex; justify-content: space-between; align-items: flex-start; border-bottom: 2px solid #2563EB; padding-bottom: 14px; margin-bottom: 16px; }
          .brand { font-size: 12px; font-weight: 700; color: #2563EB; text-transform: uppercase; letter-spacing: 0.4px; }
          h1 { margin: 4px 0; font-size: 21px; color: #111827; }
          .sub { color: #64748B; font-size: 13px; }
          .btn { background: #2563EB; color: #fff; border: 0; border-radius: 7px; padding: 8px 15px; font-weight: 600; cursor: pointer; }
          .btn:hover { background: #1D4ED8; }
          table { width: 100%; border-collapse: collapse; margin-top: 10px; font-size: 13px; }
          th, td { border: 1px solid #E5E7EB; padding: 8px 10px; }
          th { background: #F8FAFC; text-align: left; color: #475569; }
          td.num { text-align: right; font-variant-numeric: tabular-nums; }
          tr.total td { background: #EBF3FF; font-weight: 700; color: #1D4ED8; font-size: 15px; }
          @media print { body { background: #fff; padding: 0; } .toolbar, .btn { display: none; } .slip { border: 0; margin: 0; box-shadow: none; } }
        </style>
        """;

    public static void WritePayslipHtml(string path, JsonObject row, string appName)
    {
        var sb = new StringBuilder();
        sb.AppendLine("<!doctype html><html lang=\"vi\"><head><meta charset=\"utf-8\">");
        sb.AppendLine($"<title>Phiếu lương {E(S(row, "period"))} · {E(S(row, "employeeName"))}</title>");
        sb.AppendLine(PayslipCss);
        sb.AppendLine("</head><body>");
        sb.Append(PayslipBodyHtml(row, appName, includePrintButton: true));
        sb.AppendLine("</body></html>");
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
    }

    public static void WriteBatchPayslipsHtml(string path, List<JsonObject> rows, string period, string appName)
    {
        var sb = new StringBuilder();
        sb.AppendLine("<!doctype html><html lang=\"vi\"><head><meta charset=\"utf-8\">");
        sb.AppendLine($"<title>Tập phiếu lương kỳ {E(period)} · {E(appName)}</title>");
        sb.AppendLine(PayslipCss);
        sb.AppendLine("</head><body>");
        sb.AppendLine($"<div class=\"toolbar\"><div class=\"sub\"><strong>{E(appName)}</strong> · Tập phiếu lương kỳ <strong>{E(period)}</strong> ({rows.Count} nhân sự — mỗi nhân sự 1 trang A4)</div><button class=\"btn\" onclick=\"window.print()\">In / Lưu PDF tất cả</button></div>");
        foreach (var row in rows)
            sb.Append(PayslipBodyHtml(row, appName, includePrintButton: false));
        sb.AppendLine("</body></html>");
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
    }

    static void WriteOfficialHtml(string path, string title, string orgName, List<(string Text, bool Bold, bool Center, int Size)> paragraphs, (string Left, string Right) signatures)
    {
        var sb = new StringBuilder();
        sb.AppendLine("<!doctype html><html lang=\"vi\"><head><meta charset=\"utf-8\">");
        sb.AppendLine($"<title>{E(title)} · {E(orgName)}</title>");
        sb.AppendLine("""
            <style>
              * { box-sizing: border-box; }
              body { font-family: "Times New Roman", Georgia, serif; color: #111827; background: #F1F4F9; margin: 0; padding: 24px; line-height: 1.65; }
              .sheet { max-width: 820px; margin: 0 auto; background: #fff; border: 1px solid #E5E7EB; border-radius: 10px; padding: 48px 56px; box-shadow: 0 2px 10px rgba(15, 23, 42, 0.05); }
              .bar { display: flex; justify-content: flex-end; margin-bottom: 12px; }
              .btn { font-family: "Segoe UI", sans-serif; background: #2563EB; color: #fff; border: 0; border-radius: 7px; padding: 8px 16px; font-weight: 600; cursor: pointer; }
              .btn:hover { background: #1D4ED8; }
              p { margin: 6px 0; font-size: 14pt; }
              .sigs { display: flex; justify-content: space-between; margin-top: 42px; text-align: center; }
              .sigs div { width: 45%; }
              .sigs strong { display: block; margin-bottom: 64px; }
              @media print { body { background: #fff; padding: 0; } .sheet { border: 0; padding: 0; max-width: none; box-shadow: none; } .bar { display: none; } }
            </style>
            """);
        sb.AppendLine("</head><body><div class=\"sheet\"><div class=\"bar\"><button class=\"btn\" onclick=\"window.print()\">In / Lưu PDF</button></div>");
        foreach (var (text, bold, center, size) in paragraphs)
        {
            if (text == "") { sb.AppendLine("<div style=\"height:8px\"></div>"); continue; }
            var style = $"font-size:{Math.Max(12, size + 1)}pt;{(bold ? "font-weight:700;" : "")}{(center ? "text-align:center;" : "")}";
            sb.AppendLine($"<p style=\"{style}\">{E(text)}</p>");
        }
        sb.AppendLine($"<div class=\"sigs\"><div><strong>{E(signatures.Left)}</strong><span>(Ký, ghi rõ họ tên)</span></div><div><strong>{E(signatures.Right)}</strong><span>(Ký, đóng dấu &amp; ghi rõ họ tên)</span></div></div>");
        sb.AppendLine("</div></body></html>");
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
    }

    /// <summary>Creates a standards-compliant .docx Word file using pure OpenXML (no Office/Interop required).</summary>
    static void WriteDocx(string path, string title, List<(string Text, bool Bold, bool Center, int Size)> paragraphs, (string Left, string Right) signatures)
    {
        XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        XNamespace rel = "http://schemas.openxmlformats.org/package/2006/relationships";
        XNamespace ct = "http://schemas.openxmlformats.org/package/2006/content-types";

        XElement Para(string text, bool bold = false, bool center = false, int sizePt = 12)
        {
            var pPr = new XElement(w + "pPr",
                center ? new XElement(w + "jc", new XAttribute(w + "val", "center")) : null,
                new XElement(w + "spacing", new XAttribute(w + "after", "100"), new XAttribute(w + "line", "300"), new XAttribute(w + "lineRule", "auto")));
            var rPr = new XElement(w + "rPr",
                new XElement(w + "rFonts", new XAttribute(w + "ascii", "Times New Roman"), new XAttribute(w + "hAnsi", "Times New Roman"), new XAttribute(w + "cs", "Times New Roman")),
                bold ? new XElement(w + "b") : null,
                new XElement(w + "sz", new XAttribute(w + "val", (sizePt * 2).ToString(CultureInfo.InvariantCulture))));
            return new XElement(w + "p", pPr,
                new XElement(w + "r", rPr, new XElement(w + "t", new XAttribute(XNamespace.Xml + "space", "preserve"), text)));
        }

        var body = new XElement(w + "body");
        foreach (var (text, bold, center, size) in paragraphs)
            body.Add(Para(text, bold, center, size));

        body.Add(Para(""));
        var sigTable = new XElement(w + "tbl",
            new XElement(w + "tblPr",
                new XElement(w + "tblW", new XAttribute(w + "w", "9600"), new XAttribute(w + "type", "dxa")),
                new XElement(w + "tblBorders",
                    new XElement(w + "top", new XAttribute(w + "val", "none")),
                    new XElement(w + "bottom", new XAttribute(w + "val", "none")),
                    new XElement(w + "left", new XAttribute(w + "val", "none")),
                    new XElement(w + "right", new XAttribute(w + "val", "none")),
                    new XElement(w + "insideH", new XAttribute(w + "val", "none")),
                    new XElement(w + "insideV", new XAttribute(w + "val", "none")))),
            new XElement(w + "tr",
                new XElement(w + "tc", Para(signatures.Left, true, true, 12), Para("(Ký, ghi rõ họ tên)", false, true, 11)),
                new XElement(w + "tc", Para(signatures.Right, true, true, 12), Para("(Ký, đóng dấu & ghi rõ họ tên)", false, true, 11))));
        body.Add(sigTable);
        body.Add(new XElement(w + "sectPr",
            new XElement(w + "pgSz", new XAttribute(w + "w", "11906"), new XAttribute(w + "h", "16838")),
            new XElement(w + "pgMar", new XAttribute(w + "top", "1134"), new XAttribute(w + "right", "1134"), new XAttribute(w + "bottom", "1134"), new XAttribute(w + "left", "1440"))));

        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
        {
            void Xml(string entryName, XElement el)
            {
                using var writer = new StreamWriter(zip.CreateEntry(entryName).Open(), new UTF8Encoding(false));
                writer.Write("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" + el);
            }
            Xml("[Content_Types].xml", new XElement(ct + "Types",
                new XElement(ct + "Default", new XAttribute("Extension", "rels"), new XAttribute("ContentType", "application/vnd.openxmlformats-package.relationships+xml")),
                new XElement(ct + "Default", new XAttribute("Extension", "xml"), new XAttribute("ContentType", "application/xml")),
                new XElement(ct + "Override", new XAttribute("PartName", "/word/document.xml"), new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"))));
            Xml("_rels/.rels", new XElement(rel + "Relationships",
                new XElement(rel + "Relationship", new XAttribute("Id", "rId1"), new XAttribute("Type", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument"), new XAttribute("Target", "word/document.xml"))));
            Xml("word/_rels/document.xml.rels", new XElement(rel + "Relationships"));
            Xml("word/document.xml", new XElement(w + "document", body));
        }

        File.WriteAllBytes(path, ms.ToArray());
    }
}
