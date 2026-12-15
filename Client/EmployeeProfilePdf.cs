using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using QuestPDF.Drawing;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace BaoLai.Client;

/// <summary>
/// Cross-platform A4 executive PDF exporter for individual Employee Dossiers (Hồ sơ nhân sự cá nhân)
/// with full Vietnamese Unicode typography, logical multi-card layout, strict viewer privacy redaction,
/// automatic pagination, and signature confirmation block.
/// </summary>
public static class EmployeeProfilePdf
{
    static readonly object InitLock = new();
    static string? activeFontFamily;

    const string Primary = "#1D4ED8";
    const string Accent = "#2563EB";
    const string AccentSoft = "#EFF6FF";
    const string AccentBorder = "#BFDBFE";
    const string Ink = "#0F172A";
    const string Body = "#1E293B";
    const string Muted = "#64748B";
    const string Border = "#E2E8F0";
    const string Surface = "#F8FAFC";

    static readonly CultureInfo ViCulture = CultureInfo.GetCultureInfo("vi-VN");

    static string EnsureReady()
    {
        if (activeFontFamily != null) return activeFontFamily;
        lock (InitLock)
        {
            if (activeFontFamily != null) return activeFontFamily;
            QuestPDF.Settings.License = LicenseType.Community;
            QuestPDF.Settings.UseSystemFonts = true;
            QuestPDF.Settings.ThrowOnMissingFontFamilies = false;
            QuestPDF.Settings.ThrowOnMissingTextGlyphs = false;

            if (OperatingSystem.IsWindows())
            {
                var winFonts = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
                if (RegisterFonts(winFonts, "segoeui.ttf", "segoeuib.ttf", "segoeuii.ttf", "segoeuiz.ttf", "seguisb.ttf"))
                    return activeFontFamily = "Segoe UI";
                if (RegisterFonts(winFonts, "arial.ttf", "arialbd.ttf", "ariali.ttf", "arialbi.ttf"))
                    return activeFontFamily = "Arial";
                return activeFontFamily = "Segoe UI";
            }

            if (RegisterFonts("/usr/share/fonts/truetype/dejavu", "DejaVuSans.ttf", "DejaVuSans-Bold.ttf", "DejaVuSans-Oblique.ttf", "DejaVuSans-BoldOblique.ttf"))
                return activeFontFamily = "DejaVu Sans";
            if (RegisterFonts("/usr/share/fonts/truetype/liberation", "LiberationSans-Regular.ttf", "LiberationSans-Bold.ttf", "LiberationSans-Italic.ttf"))
                return activeFontFamily = "Liberation Sans";
            return activeFontFamily = "DejaVu Sans";
        }
    }

    static bool RegisterFonts(string directory, params string[] filenames)
    {
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory)) return false;
        var registered = 0;
        foreach (var file in filenames)
        {
            var full = Path.Combine(directory, file);
            if (!File.Exists(full)) continue;
            try
            {
                using var stream = File.OpenRead(full);
                FontManager.RegisterFontFromStream(stream);
                registered++;
            }
            catch { }
        }
        return registered > 0;
    }

    public static void Write(string path, JsonObject dossier, string appName, bool privileged, byte[]? logoBytes = null)
    {
        var doc = BuildDocument(dossier, appName, privileged, logoBytes);
        var dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);
        doc.GeneratePdf(path);
    }

    public static byte[] GenerateBytes(JsonObject dossier, string appName, bool privileged, byte[]? logoBytes = null) =>
        BuildDocument(dossier, appName, privileged, logoBytes).GeneratePdf();

    public static IEnumerable<byte[]> RenderPreviewImages(JsonObject dossier, string appName, bool privileged, byte[]? logoBytes = null) =>
        BuildDocument(dossier, appName, privileged, logoBytes).GenerateImages(new ImageGenerationSettings { ImageFormat = ImageFormat.Png, RasterDpi = 144 });

    public static string BuildSafeFileName(JsonObject employee)
    {
        var code = S(employee, "code");
        var name = RemoveVietnameseAccents(S(employee, "name"));
        var slug = new StringBuilder();
        foreach (var ch in name)
        {
            if (char.IsLetterOrDigit(ch)) slug.Append(ch);
            else if (ch is ' ' or '-' or '_' && (slug.Length == 0 || slug[^1] != '-')) slug.Append('-');
        }
        var cleanName = slug.ToString().Trim('-');
        var cleanCode = string.Concat(code.Where(c => char.IsLetterOrDigit(c) || c is '-' or '_'));
        if (cleanCode.Length == 0) cleanCode = "NhanSu";
        return cleanName.Length > 0 ? $"Ho-so-{cleanCode}-{cleanName}.pdf" : $"Ho-so-{cleanCode}.pdf";
    }

    static IDocument BuildDocument(JsonObject dossier, string appName, bool privileged, byte[]? logoBytes)
    {
        var font = EnsureReady();
        var employee = dossier["employee"] as JsonObject ?? new JsonObject();
        var brand = string.IsNullOrWhiteSpace(appName) ? "Demo Quản lý nhân sự" : appName.Trim();
        var exportedAt = DateTime.Now.ToString("dd/MM/yyyy HH:mm");

        return Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.MarginHorizontal(13, Unit.Millimetre);
                page.MarginVertical(12, Unit.Millimetre);
                page.PageColor(Colors.White);
                page.DefaultTextStyle(x => x.FontFamily(font).FontSize(9).FontColor(Body).LineHeight(1.32f));

                page.Header().Element(c => ComposeTopHeader(c, brand, employee, logoBytes));
                page.Content().PaddingTop(8).Element(c => ComposeBody(c, dossier, employee, privileged));
                page.Footer().Element(c => ComposeFooter(c, brand, exportedAt));
            });
        });
    }

    static void ComposeTopHeader(IContainer container, string brand, JsonObject employee, byte[]? logoBytes)
    {
        container.Column(col =>
        {
            col.Item().Height(3.5f).Background(Primary);
            col.Item().PaddingTop(8).PaddingBottom(8).BorderBottom(1).BorderColor(Border).Row(row =>
            {
                if (logoBytes is { Length: > 0 })
                {
                    try
                    {
                        row.ConstantItem(32).Height(32).PaddingRight(8).AlignMiddle().Image(logoBytes).FitArea();
                    }
                    catch { }
                }

                row.RelativeItem().Column(left =>
                {
                    left.Item().Text(brand.ToUpperInvariant()).FontSize(8.5f).Bold().FontColor(Accent).LetterSpacing(0.06f);
                    left.Item().PaddingTop(1).Text("HỒ SƠ NHÂN SỰ CÁ NHÂN").FontSize(14).Bold().FontColor(Ink);
                });

                row.ConstantItem(155).AlignRight().AlignMiddle().Column(right =>
                {
                    var code = S(employee, "code");
                    right.Item().AlignRight().Background(AccentSoft).Border(0.75f).BorderColor(AccentBorder).PaddingHorizontal(8).PaddingVertical(3)
                        .Text(code.Length > 0 ? $"Mã hồ sơ: {code}" : "Hồ sơ nhân sự").FontSize(8.5f).SemiBold().FontColor(Primary);
                    right.Item().PaddingTop(3).AlignRight().Text($"Ngày lập: {DateTime.Now:dd/MM/yyyy}").FontSize(8).FontColor(Muted);
                });
            });
        });
    }

    static void ComposeFooter(IContainer container, string brand, string exportedAt)
    {
        container.PaddingTop(6).BorderTop(0.75f).BorderColor(Border).PaddingTop(5).Row(row =>
        {
            row.RelativeItem().Text($"{brand}  ·  Hồ sơ nhân sự nội bộ").FontSize(7.8f).FontColor(Muted);
            row.ConstantItem(210).AlignRight().Text(text =>
            {
                text.DefaultTextStyle(s => s.FontSize(7.8f).FontColor(Muted));
                text.Span($"Xuất lúc {exportedAt}  ·  Trang ");
                text.CurrentPageNumber().SemiBold().FontColor(Body);
                text.Span(" / ");
                text.TotalPages().SemiBold().FontColor(Body);
            });
        });
    }

    static void ComposeBody(IContainer container, JsonObject dossier, JsonObject employee, bool privileged)
    {
        container.Column(col =>
        {
            col.Spacing(10);

            // 1. Hero Identity Card
            col.Item().ShowEntire().Element(c => ComposeHeroCard(c, employee, privileged));

            // 2. Executive KPI Summary Strip
            col.Item().ShowEntire().Element(c => ComposeKpiStrip(c, employee, privileged));

            // 3. Structured Core Information Cards (2 balanced columns per row)
            col.Item().ShowEntire().Row(row =>
            {
                row.Spacing(10);
                row.RelativeItem().Element(c => ComposeInfoCard(c, "I. THÔNG TIN CÔNG VIỆC & TỔ CHỨC", BuildJobFields(employee, privileged)));
                row.RelativeItem().Element(c => ComposeInfoCard(c, "II. THÔNG TIN CÁ NHÂN & LIÊN HỆ", BuildPersonalFields(employee, privileged)));
            });

            if (privileged)
            {
                col.Item().ShowEntire().Row(row =>
                {
                    row.Spacing(10);
                    row.RelativeItem().Element(c => ComposeInfoCard(c, "III. PHÁP LÝ, THUẾ, BHXH & NGÂN HÀNG", BuildLegalBankFields(employee)));
                    row.RelativeItem().Element(c => ComposeInfoCard(c, "IV. HỌC VẤN, CHUYÊN MÔN & GHI CHÚ", BuildEducationFields(employee)));
                });
            }
            else
            {
                col.Item().ShowEntire().Element(c => ComposeInfoCard(c, "III. HỌC VẤN & CHUYÊN MÔN", BuildEducationFields(employee)));
            }

            // 4. Logical History & Related Records Tables (only sections with data)
            ComposeTableSection(col, "HỢP ĐỒNG LAO ĐỘNG", Items(dossier, "contracts"), privileged
                ? [
                    new("number", "Số HĐ", 1.1f),
                    new("type", "Loại hợp đồng", 1.5f),
                    new("startDate", "Hiệu lực", 0.9f, "date"),
                    new("endDate", "Hết hạn", 0.9f, "date"),
                    new("baseSalary", "Lương cơ bản", 1.15f, "money"),
                    new("state", "Tình trạng", 1.05f)
                ]
                : [
                    new("number", "Số HĐ", 1.2f),
                    new("type", "Loại hợp đồng", 1.8f),
                    new("startDate", "Hiệu lực", 1.0f, "date"),
                    new("endDate", "Hết hạn", 1.0f, "date"),
                    new("state", "Tình trạng", 1.2f)
                ]);

            ComposeTableSection(col, "QUÁ TRÌNH CÔNG TÁC & ĐIỀU CHUYỂN", Items(dossier, "statuses"), [
                new("effectiveDate", "Ngày hiệu lực", 0.95f, "date"),
                new("eventType", "Nghiệp vụ", 1.1f),
                new("status", "Trạng thái", 0.95f),
                new("department", "Phòng ban", 1.2f),
                new("position", "Vị trí", 1.2f),
                new("reason", "Lý do / Căn cứ", 1.6f)
            ]);

            if (privileged)
            {
                ComposeTableSection(col, "LỊCH SỬ ĐIỀU CHỈNH LƯƠNG", Items(dossier, "salary"), [
                    new("effectiveDate", "Hiệu lực", 0.9f, "date"),
                    new("currentSalary", "Tổng lương", 1.15f, "money"),
                    new("baseSalary", "Lương CB", 1.1f, "money"),
                    new("kpi", "KPI", 1.0f, "money"),
                    new("allowance", "Phụ cấp", 1.0f, "money"),
                    new("notes", "Ghi chú", 1.45f)
                ]);

                ComposeTableSection(col, "NGƯỜI THÂN & LIÊN HỆ KHẨN CẤP", Items(dossier, "dependents"), [
                    new("fullName", "Họ và tên", 1.5f),
                    new("relationship", "Quan hệ", 0.9f),
                    new("birthDate", "Ngày sinh", 0.9f, "date"),
                    new("phone", "Số điện thoại", 1.05f),
                    new("isEmergencyContact", "Khẩn cấp", 0.75f),
                    new("notes", "Ghi chú", 1.4f)
                ]);

                ComposeTableSection(col, "TÀI SẢN CẤP PHÁT", Items(dossier, "assets"), [
                    new("assetCode", "Mã TS", 0.9f),
                    new("assetName", "Tên tài sản", 1.8f),
                    new("assignedDate", "Ngày giao", 0.9f, "date"),
                    new("returnedDate", "Ngày trả", 0.9f, "date"),
                    new("value", "Giá trị", 1.05f, "money"),
                    new("status", "Trạng thái", 1.05f)
                ]);

                ComposeTableSection(col, "ĐÀO TẠO & CHỨNG CHỈ HÀNH NGHỀ", Items(dossier, "training"), [
                    new("courseName", "Khóa học / Chứng chỉ", 2.0f),
                    new("recordType", "Phân loại", 1.2f),
                    new("startDate", "Ngày cấp", 0.9f, "date"),
                    new("expiryDate", "Hết hạn", 0.9f, "date"),
                    new("result", "Kết quả", 0.9f)
                ]);

                ComposeTableSection(col, "ĐÁNH GIÁ HIỆU SUẤT & KPI", Items(dossier, "reviews"), [
                    new("reviewDate", "Ngày ĐG", 0.9f, "date"),
                    new("reviewType", "Loại đánh giá", 1.35f),
                    new("period", "Kỳ", 0.8f),
                    new("score", "Điểm", 0.65f),
                    new("kpiCompletion", "% KPI", 0.65f),
                    new("rating", "Xếp loại", 1.05f),
                    new("recommendation", "Đề xuất", 1.3f)
                ]);

                ComposeTableSection(col, "KHEN THƯỞNG & KỶ LUẬT", Items(dossier, "discipline"), [
                    new("eventDate", "Ngày", 0.85f, "date"),
                    new("recordType", "Loại", 0.95f),
                    new("title", "Nội dung", 1.75f),
                    new("measure", "Hình thức", 1.1f),
                    new("rewardAmount", "Mức tiền", 1.05f, "money"),
                    new("number", "Số QĐ", 0.9f)
                ]);

                ComposeTableSection(col, "LỊCH SỬ NGHỈ PHÉP", Items(dossier, "leaves"), [
                    new("leaveType", "Loại nghỉ", 1.25f),
                    new("startDate", "Từ ngày", 0.9f, "date"),
                    new("endDate", "Đến ngày", 0.9f, "date"),
                    new("days", "Số ngày", 0.7f),
                    new("status", "Trạng thái", 1.0f),
                    new("reason", "Lý do", 1.75f)
                ]);

                ComposeTableSection(col, "LỊCH SỬ TĂNG CA (OT)", Items(dossier, "overtime"), [
                    new("workDate", "Ngày", 0.9f, "date"),
                    new("otType", "Loại OT", 1.55f),
                    new("hours", "Số giờ", 0.75f),
                    new("status", "Trạng thái", 1.05f),
                    new("reason", "Nội dung công việc", 2.0f)
                ]);

                ComposeTableSection(col, "TẠM ỨNG LƯƠNG", Items(dossier, "advances"), [
                    new("requestDate", "Ngày đề nghị", 0.95f, "date"),
                    new("deductPeriod", "Kỳ trừ", 0.85f),
                    new("amount", "Số tiền", 1.15f, "money"),
                    new("status", "Trạng thái", 1.05f),
                    new("reason", "Lý do", 2.0f)
                ]);
            }

            // 5. Confirmation Signature Footer Block (always kept intact on one page)
            col.Item().PaddingTop(8).ShowEntire().Element(ComposeSignatureBlock);
        });
    }

    static void ComposeHeroCard(IContainer container, JsonObject employee, bool privileged)
    {
        var fullName = S(employee, "name");
        if (fullName.Length == 0) fullName = "Chưa cập nhật họ tên";
        var status = S(employee, "status");
        var (stInk, stFill) = StatusColors(status);
        var initials = ExtractInitials(fullName);
        var dept = S(employee, "department");
        var pos = S(employee, "position");
        var mgr = S(employee, "managerName");

        container.Background(Surface).Border(0.75f).BorderColor(Border).Row(row =>
        {
            row.ConstantItem(4).Background(Accent);
            row.RelativeItem().Padding(12).Row(inner =>
            {
                // Monogram avatar (crisp 46x46 square)
                inner.ConstantItem(46).AlignMiddle().Height(46).Background(Accent).AlignCenter().AlignMiddle()
                    .Text(initials).FontSize(16).Bold().FontColor(Colors.White);

                // Identity details
                inner.RelativeItem().PaddingLeft(12).AlignMiddle().Column(info =>
                {
                    info.Item().Row(nameRow =>
                    {
                        nameRow.AutoItem().AlignMiddle().Text(fullName).FontSize(15).Bold().FontColor(Ink);
                        if (status.Length > 0)
                        {
                            nameRow.AutoItem().PaddingLeft(8).AlignMiddle().Background(stFill).Border(0.6f).BorderColor(stInk)
                                .PaddingHorizontal(7).PaddingVertical(2).Text(status).FontSize(8).SemiBold().FontColor(stInk);
                        }
                    });

                    var roleLine = string.Join("  ·  ", new[] { dept, pos, mgr.Length > 0 ? $"Quản lý trực tiếp: {mgr}" : "" }.Where(x => x.Length > 0));
                    if (roleLine.Length > 0)
                        info.Item().PaddingTop(2).Text(roleLine).FontSize(9.5f).FontColor(Muted);

                    var contactParts = new List<string>();
                    if (privileged && S(employee, "phone") is { Length: > 0 } phone) contactParts.Add($"ĐT: {phone}");
                    if (S(employee, "workEmail") is { Length: > 0 } workEmail) contactParts.Add($"Email: {workEmail}");
                    else if (privileged && S(employee, "personalEmail") is { Length: > 0 } pEmail) contactParts.Add($"Email: {pEmail}");
                    if (contactParts.Count > 0)
                        info.Item().PaddingTop(2).Text(string.Join("   |   ", contactParts)).FontSize(8.5f).FontColor(Body);
                });

                // Completeness meter (privileged only)
                if (privileged && int.TryParse(S(employee, "profileCompleteness"), out var pct))
                {
                    pct = Math.Clamp(pct, 0, 100);
                    var barColor = pct >= 85 ? "#059669" : pct >= 60 ? "#D97706" : "#DC2626";
                    inner.ConstantItem(112).AlignMiddle().Column(meter =>
                    {
                        meter.Item().AlignRight().Text($"Hoàn thiện hồ sơ: {pct}%").FontSize(8).SemiBold().FontColor(barColor);
                        meter.Item().PaddingTop(4).Height(5).Background("#E2E8F0").Row(bar =>
                        {
                            if (pct > 0) bar.RelativeItem(pct).Background(barColor);
                            if (pct < 100) bar.RelativeItem(100 - pct);
                        });
                        var rating = S(employee, "latestReviewRating");
                        if (rating.Length > 0)
                            meter.Item().PaddingTop(4).AlignRight().Text($"Đánh giá: {rating}").FontSize(7.8f).FontColor(Muted);
                    });
                }
            });
        });
    }

    static void ComposeKpiStrip(IContainer container, JsonObject employee, bool privileged)
    {
        var joinDate = FormatDate(S(employee, "joinDate"));
        var tenure = S(employee, "tenure");
        var contractNo = S(employee, "currentContractNumber");
        var contractType = S(employee, "contractType");
        var isIndefinite = contractType.Contains("Không xác định", StringComparison.OrdinalIgnoreCase);
        var contractEnd = isIndefinite ? "" : FormatDate(S(employee, "contractEndDate"));
        var contractSub = string.Join(" · ", new[] { contractType, contractEnd is { Length: > 0 } and not "—" ? $"Hạn {contractEnd}" : "" }.Where(x => x.Length > 0));

        container.Row(row =>
        {
            row.Spacing(8);
            row.RelativeItem().Element(c => ComposeKpiCard(c, "#2563EB", "NGÀY VÀO LÀM", joinDate, tenure.Length > 0 ? $"Thâm niên: {tenure}" : "Chưa tính thâm niên"));
            row.RelativeItem().Element(c => ComposeKpiCard(c, "#4F46E5", "HỢP ĐỒNG HIỆN TẠI", contractNo.Length > 0 ? contractNo : "Chưa có HĐ", contractSub.Length > 0 ? contractSub : "Chưa ký hợp đồng"));

            if (privileged)
            {
                var salary = FormatMoney(S(employee, "currentSalary"));
                var salEff = FormatDate(S(employee, "salaryEffectiveDate"));
                var advAmt = S(employee, "pendingAdvanceAmount");
                var salSub = advAmt.Length > 0 && advAmt != "0" ? $"Tạm ứng chờ trừ: {FormatMoney(advAmt)}" : (salEff != "—" ? $"Hiệu lực từ {salEff}" : "Chưa cập nhật");
                row.RelativeItem().Element(c => ComposeKpiCard(c, "#059669", "TỔNG LƯƠNG HIỆN HÀNH", salary, salSub));

                var rem = S(employee, "annualLeaveRemaining");
                var quota = S(employee, "annualLeaveQuota");
                var leaveMain = quota.Length > 0 ? $"{rem} / {quota} ngày" : "—";
                var assetsCount = S(employee, "unreturnedAssetsCount");
                var otMonth = S(employee, "monthOvertimeHours");
                var leaveSub = $"OT tháng: {(otMonth.Length > 0 ? otMonth : "0")}h · Tài sản: {(assetsCount.Length > 0 ? assetsCount : "0")}";
                row.RelativeItem().Element(c => ComposeKpiCard(c, "#0D9488", "PHÉP NĂM & TÀI SẢN", leaveMain, leaveSub));
            }
            else
            {
                var level = S(employee, "level");
                var jobType = S(employee, "jobType");
                row.RelativeItem().Element(c => ComposeKpiCard(c, "#059669", "CẤP BẬC & LOẠI HÌNH", level.Length > 0 ? level : "—", jobType.Length > 0 ? jobType : "Chưa khai báo"));
            }
        });
    }

    static void ComposeKpiCard(IContainer container, string accentColor, string label, string value, string sub)
    {
        container.Background(Colors.White).Border(0.75f).BorderColor(Border).Column(col =>
        {
            col.Item().Height(2.5f).Background(accentColor);
            col.Item().Padding(8).Column(body =>
            {
                body.Item().Text(label).FontSize(7.2f).Bold().FontColor(Muted).LetterSpacing(0.03f);
                body.Item().PaddingTop(3).Text(value).FontSize(10.8f).Bold().FontColor(Ink);
                body.Item().PaddingTop(2).Text(sub).FontSize(7.6f).FontColor(Muted);
            });
        });
    }

    static void ComposeInfoCard(IContainer container, string title, List<(string Label, string Value)> fields)
    {
        container.Background(Colors.White).Border(0.75f).BorderColor(Border).Column(col =>
        {
            col.Item().Background(Surface).BorderBottom(0.75f).BorderColor(Border).PaddingHorizontal(10).PaddingVertical(6).Row(hdr =>
            {
                hdr.ConstantItem(3).Height(11).Background(Accent);
                hdr.RelativeItem().PaddingLeft(6).AlignMiddle().Text(title).FontSize(8.5f).Bold().FontColor(Primary);
            });

            col.Item().PaddingHorizontal(10).PaddingVertical(7).Column(list =>
            {
                list.Spacing(4);
                foreach (var (label, value) in fields)
                {
                    var isEmpty = string.IsNullOrWhiteSpace(value) || value == "—";
                    list.Item().Row(r =>
                    {
                        r.ConstantItem(98).Text(label).FontSize(8.2f).FontColor(Muted);
                        var valText = r.RelativeItem().Text(isEmpty ? "Chưa khai báo" : value)
                            .FontSize(8.5f)
                            .FontColor(isEmpty ? "#94A3B8" : Ink);
                        if (!isEmpty) valText.SemiBold();
                    });
                }
            });
        });
    }

    sealed record PdfCol(string Key, string Header, float Width, string Type = "text");

    static void ComposeTableSection(ColumnDescriptor col, string title, List<JsonObject> rows, PdfCol[] columns)
    {
        if (rows.Count == 0) return;

        col.Item().Column(section =>
        {
            section.Item().EnsureSpace(45).PaddingBottom(4).Row(hdr =>
            {
                hdr.ConstantItem(3).Height(13).Background(Accent);
                hdr.AutoItem().PaddingLeft(7).AlignMiddle().Text(title).FontSize(9.5f).Bold().FontColor(Primary);
                hdr.AutoItem().PaddingLeft(6).AlignMiddle().Background(AccentSoft).PaddingHorizontal(6).PaddingVertical(1)
                    .Text($"{rows.Count}").FontSize(8).Bold().FontColor(Accent);
            });

            section.Item().Table(table =>
            {
                table.ColumnsDefinition(def =>
                {
                    foreach (var c in columns) def.RelativeColumn(c.Width);
                });

                table.Header(header =>
                {
                    foreach (var c in columns)
                    {
                        var cell = header.Cell().Background(AccentSoft).Border(0.6f).BorderColor(AccentBorder).PaddingHorizontal(6).PaddingVertical(5);
                        var txt = c.Type == "money" ? cell.AlignRight().Text(c.Header) : cell.Text(c.Header);
                        txt.FontSize(8).Bold().FontColor(Primary);
                    }
                });

                for (var i = 0; i < rows.Count; i++)
                {
                    var row = rows[i];
                    var bg = i % 2 == 1 ? Surface : "#FFFFFF";
                    foreach (var c in columns)
                    {
                        var raw = S(row, c.Key);
                        var formatted = c.Type switch
                        {
                            "date" => FormatDate(raw),
                            "money" => FormatMoney(raw),
                            _ => raw.Length > 0 ? raw : "—"
                        };
                        var cell = table.Cell().Background(bg).Border(0.5f).BorderColor(Border).PaddingHorizontal(6).PaddingVertical(4.5f);
                        var txt = c.Type == "money" ? cell.AlignRight().Text(formatted) : cell.Text(formatted);
                        txt.FontSize(8.1f).FontColor(formatted == "—" ? Muted : Body);
                    }
                }
            });
        });
    }

    static void ComposeSignatureBlock(IContainer container)
    {
        container.BorderTop(0.75f).BorderColor(Border).PaddingTop(10).Row(row =>
        {
            row.Spacing(12);
            void SignCol(string heading, string sub)
            {
                row.RelativeItem().Column(c =>
                {
                    c.Item().AlignCenter().Text(heading).FontSize(8.5f).Bold().FontColor(Ink);
                    c.Item().AlignCenter().Text(sub).FontSize(7.5f).Italic().FontColor(Muted);
                    c.Item().Height(42);
                    c.Item().AlignCenter().Width(110).BorderBottom(0.5f).BorderColor("#CBD5E1");
                });
            }
            SignCol("NGƯỜI LAO ĐỘNG", "(Ký và ghi rõ họ tên)");
            SignCol("PHÒNG HÀNH CHÍNH NHÂN SỰ", "(Người lập biểu / Xác nhận)");
            SignCol("BAN GIÁM ĐỐC", "(Phê duyệt)");
        });
    }

    static List<(string Label, string Value)> BuildJobFields(JsonObject e, bool privileged)
    {
        var list = new List<(string, string)>
        {
            ("Phòng ban", S(e, "department")),
            ("Vị trí công việc", S(e, "position")),
            ("Quản lý trực tiếp", S(e, "managerName")),
            ("Cấp bậc", S(e, "level")),
            ("Loại công việc", S(e, "jobType")),
            ("Ngày bắt đầu", FormatDate(S(e, "joinDate")))
        };
        if (privileged)
        {
            list.Add(("Nguồn tuyển dụng", S(e, "source")));
            var ps = FormatDate(S(e, "probationStart"));
            var pe = FormatDate(S(e, "probationEnd"));
            list.Add(("Thời gian thử việc", ps == "—" && pe == "—" ? "—" : $"{ps} – {pe}"));
        }
        return list;
    }

    static List<(string Label, string Value)> BuildPersonalFields(JsonObject e, bool privileged)
    {
        var list = new List<(string, string)>
        {
            ("Giới tính", S(e, "gender")),
            ("Email công việc", S(e, "workEmail"))
        };
        if (!privileged) return list;

        var birth = FormatDate(S(e, "birthDate"));
        var age = S(e, "age");
        list.Insert(1, ("Ngày sinh", birth != "—" && age.Length > 0 ? $"{birth} ({age} tuổi)" : birth));
        list.Add(("Hôn nhân / Con", Combine(S(e, "maritalStatus"), S(e, "children") is { Length: > 0 } ch ? $"{ch} con" : "")));
        list.Add(("Dân tộc / Quốc tịch", Combine(S(e, "ethnicity"), S(e, "nationality"))));
        list.Add(("Số điện thoại", S(e, "phone")));
        list.Add(("Email cá nhân", S(e, "personalEmail")));
        list.Add(("Địa chỉ liên hệ", S(e, "address")));
        return list;
    }

    static List<(string Label, string Value)> BuildLegalBankFields(JsonObject e) =>
    [
        ("Số CCCD / CMND", S(e, "idNumber")),
        ("Ngày cấp CCCD", FormatDate(S(e, "idDate"))),
        ("Hết hạn CCCD", FormatDate(S(e, "idExpiryDate"))),
        ("Mã số thuế", S(e, "taxCode")),
        ("Mã số BHXH", S(e, "socialInsuranceNo")),
        ("Nơi ĐK KCB BHYT", S(e, "healthInsurancePlace")),
        ("Số tài khoản", S(e, "bankAccount")),
        ("Ngân hàng", S(e, "bank"))
    ];

    static List<(string Label, string Value)> BuildEducationFields(JsonObject e) =>
    [
        ("Trình độ học vấn", S(e, "education")),
        ("Chuyên ngành", S(e, "major")),
        ("Nơi đào tạo", S(e, "school")),
        ("Năm TN / Xếp loại", Combine(S(e, "graduationYear"), S(e, "classification"))),
        ("Tôn giáo", S(e, "religion")),
        ("Ghi chú hồ sơ", S(e, "notes"))
    ];

    static List<JsonObject> Items(JsonObject dossier, string key) =>
        dossier[key] is JsonArray arr ? arr.OfType<JsonObject>().ToList() : [];

    static string S(JsonObject o, string key) => o[key]?.ToString()?.Trim() ?? "";

    static string Combine(string a, string b) =>
        a.Length > 0 && b.Length > 0 ? $"{a} · {b}" : a.Length > 0 ? a : b;

    static string FormatDate(string raw) =>
        DateTime.TryParseExact(raw, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? d.ToString("dd/MM/yyyy")
            : (string.IsNullOrWhiteSpace(raw) ? "—" : raw);

    static string FormatMoney(string raw) =>
        decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out var d)
            ? d.ToString("#,0.############################", ViCulture) + " đ"
            : "—";

    static (string Ink, string Fill) StatusColors(string status)
    {
        if (status.Contains("nghỉ", StringComparison.OrdinalIgnoreCase)) return ("#DC2626", "#FEF2F2");
        if (status.Contains("thử việc", StringComparison.OrdinalIgnoreCase) || status.Contains("tạm", StringComparison.OrdinalIgnoreCase)) return ("#B45309", "#FFFBEB");
        return ("#047857", "#ECFDF5");
    }

    static string ExtractInitials(string name)
    {
        var parts = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return "NV";
        if (parts.Length == 1) return parts[0][..Math.Min(2, parts[0].Length)].ToUpper(ViCulture);
        return (parts[0][..1] + parts[^1][..1]).ToUpper(ViCulture);
    }

    static string RemoveVietnameseAccents(string input)
    {
        if (string.IsNullOrWhiteSpace(input)) return "";
        var normalized = input.Replace('đ', 'd').Replace('Đ', 'D').Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(normalized.Length);
        foreach (var ch in normalized)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark)
                sb.Append(ch);
        }
        return sb.ToString().Normalize(NormalizationForm.FormC);
    }
}
