using System.Data;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace BaoLai.Client;

/// <summary>3-tab Payroll, Accounting Allocation (TT200/TT133), and Annual PIT Settlement (05-1/BK-QTT-TNCN) window modeled on MISA AMIS Tiền lương, EasyHRM, and FastHRM 3.0.</summary>
public sealed class PayrollWindow : Window
{
    readonly string role, appName;
    readonly Func<string, HttpMethod?, JsonNode?, Task<JsonNode>> api;
    readonly List<JsonObject> employees;
    readonly Func<string, Task>? openEmployee;
    readonly Func<string, Task>? openAttendance;

    // Tab 1: Monthly Payroll
    readonly TextBox periodBox = new() { Width = 98, Margin = new Thickness(0, 0, 8, 6), VerticalContentAlignment = VerticalAlignment.Center };
    readonly TextBox stdDaysBox = new() { Text = "26", Width = 54, Margin = new Thickness(0, 0, 8, 6), VerticalContentAlignment = VerticalAlignment.Center };
    readonly ComboBox taxRegimeBox = new() { Width = 192, Margin = new Thickness(0, 0, 8, 6), ItemsSource = new[] { "2026 · 5 bậc (15,5tr / 6,2tr)", "2020 · 7 bậc (11tr / 4,4tr)" }, SelectedIndex = 0 };
    readonly TextBlock feedback = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 6, 0, 0) };
    readonly TextBlock totals = new() { FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Ui.Brush(Ui.Ink), TextWrapping = TextWrapping.Wrap };
    readonly DataGrid grid = new() { RowHeight = 42 };
    List<JsonObject> rows = [];
    JsonObject? importedAttendance;
    string attendanceLabel = "";

    // Tab 2: Department Accounting Allocation
    readonly DataGrid allocGrid = new() { RowHeight = 42 };
    readonly TextBlock allocTotals = new() { FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Ui.Brush(Ui.Ink) };
    List<JsonObject> allocationRows = [];

    // Tab 3: Annual PIT Settlement
    readonly TextBox taxYearBox = new() { Width = 78, Margin = new Thickness(0, 0, 8, 6), VerticalContentAlignment = VerticalAlignment.Center };
    readonly ComboBox annualRegimeBox = new() { Width = 192, Margin = new Thickness(0, 0, 8, 6), ItemsSource = new[] { "2026 · 5 bậc (15,5tr / 6,2tr)", "2020 · 7 bậc (11tr / 4,4tr)" }, SelectedIndex = 0 };
    readonly DataGrid annualGrid = new() { RowHeight = 42 };
    readonly TextBlock annualTotals = new() { FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Ui.Brush(Ui.Ink), TextWrapping = TextWrapping.Wrap };
    JsonObject? annualReport;

    readonly TabControl tabs = new() { BorderThickness = new Thickness(0), Background = Brushes.Transparent };
    bool busy;

    public PayrollWindow(
        string userRole,
        Func<string, HttpMethod?, JsonNode?, Task<JsonNode>> request,
        List<JsonObject> staff,
        string brandName,
        Func<string, Task>? openEmployee = null,
        Func<string, Task>? openAttendance = null,
        string? initialPeriod = null,
        JsonObject? rules = null)
    {
        role = userRole; api = request; employees = staff; appName = brandName; this.openEmployee = openEmployee; this.openAttendance = openAttendance;
        Style = (Style)Application.Current.FindResource(typeof(Window));
        Title = "Bảng lương, Phân bổ Kế toán & Quyết toán Thuế TNCN";
        Width = 1360; Height = 850; MinWidth = 1020; MinHeight = 620;
        MaxWidth = SystemParameters.WorkArea.Width; MaxHeight = SystemParameters.WorkArea.Height;
        Background = Ui.Brush(Ui.Canvas); WindowStartupLocation = WindowStartupLocation.CenterOwner; Icon = Ui.AppIcon;

        periodBox.Text = string.IsNullOrWhiteSpace(initialPeriod) ? DateTime.Today.ToString("yyyy-MM", CultureInfo.InvariantCulture) : initialPeriod.Trim();
        taxYearBox.Text = periodBox.Text.Length >= 4 ? periodBox.Text[..4] : DateTime.Today.Year.ToString(CultureInfo.InvariantCulture);
        if (rules?["standardWorkDays"]?.ToString() is { Length: > 0 } sw) stdDaysBox.Text = sw;
        if (rules?["taxRegime"]?.ToString() == "2020") { taxRegimeBox.SelectedIndex = 1; annualRegimeBox.SelectedIndex = 1; }

        var root = new DockPanel { Background = Ui.Brush(Ui.Canvas) }; Content = root;
        var topBanner = new Border { Background = Brushes.White, BorderBrush = Ui.Brush(Ui.Line), BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(22, 13, 22, 10), Effect = Ui.SoftShadow(10, 1, 0.04) };
        DockPanel.SetDock(topBanner, Dock.Top); root.Children.Add(topBanner);
        var head = new StackPanel(); topBanner.Child = head;
        var titleDock = new DockPanel(); head.Children.Add(titleDock);
        var modIcon = Ui.IconBadge("\uE8EF", "#D97706", "#FFFBEB", 40, 18, 11); modIcon.Margin = new Thickness(0, 0, 12, 0);
        DockPanel.SetDock(modIcon, Dock.Left); titleDock.Children.Add(modIcon);
        var titleStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; titleDock.Children.Add(titleStack);
        titleStack.Children.Add(Ui.Text($"{(string.IsNullOrWhiteSpace(appName) ? Ui.AppName : appName).ToUpperInvariant()}  /  BẢNG LƯƠNG · HẠCH TOÁN · QUYẾT TOÁN THUẾ TNCN", 10, "#D97706", true));
        titleStack.Children.Add(Ui.Text("Bảng lương tháng, Phân bổ Kế toán & Quyết toán Thuế TNCN", 20, Ui.Ink, true));
        titleStack.Children.Add(new TextBlock
        {
            Text = "Liên thông từ Hồ sơ nhân sự gốc: Chấm công, Nghỉ phép, Tăng ca OT (miễn thuế phần chênh lệch), % KPI, Tạm ứng, BHXH và Thuế TNCN (Luật 2026 5 bậc 15,5tr/6,2tr hoặc 2020 7 bậc).",
            Foreground = Ui.Brush(Ui.Muted), FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0)
        });
        head.Children.Add(feedback);

        tabs.Items.Add(new TabItem { Header = "1. Bảng lương tháng & Phiếu lương", Content = BuildPayrollTab(), Padding = new Thickness(14, 9, 14, 9), FontSize = 12.5 });
        tabs.Items.Add(new TabItem { Header = "2. Phân bổ chi phí & Hạch toán Kế toán", Content = BuildAllocationTab(), Padding = new Thickness(14, 9, 14, 9), FontSize = 12.5 });
        tabs.Items.Add(new TabItem { Header = "3. Quyết toán Thuế TNCN năm (05/QTT)", Content = BuildAnnualTaxTab(), Padding = new Thickness(14, 9, 14, 9), FontSize = 12.5 });
        tabs.SelectionChanged += async (_, e) =>
        {
            if (e.Source == tabs && tabs.SelectedIndex == 2 && annualReport == null)
                await Guard(ReloadAnnualTax);
        };
        var bodyWrap = new Border { Margin = new Thickness(18, 10, 18, 16), Child = tabs };
        root.Children.Add(bodyWrap);
    }

    UIElement BuildPayrollTab()
    {
        var dock = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        var controls = new WrapPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 8) };
        DockPanel.SetDock(controls, Dock.Top); dock.Children.Add(controls);

        controls.Children.Add(Label("Kỳ lương")); controls.Children.Add(periodBox);
        controls.Children.Add(Label("Công chuẩn")); controls.Children.Add(stdDaysBox);
        controls.Children.Add(Label("Thuế TNCN")); controls.Children.Add(taxRegimeBox);
        controls.Children.Add(Action("Tải kỳ lương", Reload));
        if (openAttendance != null)
            controls.Children.Add(Action("Mở Bảng chấm công", () => openAttendance(periodBox.Text.Trim())));
        if (role == "admin")
        {
            controls.Children.Add(Action("Tải mẫu công Excel", DownloadAttendanceTemplate));
            controls.Children.Add(Action("Nhập công Excel", ImportAttendance));
            controls.Children.Add(Action("⚡ Tính lương tự động", GeneratePayroll, primary: true));
            controls.Children.Add(Action("Chốt kỳ lương", () => LockPeriod("Đã chốt")));
            controls.Children.Add(Action("Đã chi trả", () => LockPeriod("Đã chi trả")));
        }

        var footer = new DockPanel { Margin = new Thickness(0, 12, 0, 0) }; DockPanel.SetDock(footer, Dock.Bottom); dock.Children.Add(footer);
        var exportBar = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right }; DockPanel.SetDock(exportBar, Dock.Right); footer.Children.Add(exportBar);
        exportBar.Children.Add(Action("In phiếu lương chọn", PrintSelectedPayslip));
        exportBar.Children.Add(Action("In hàng loạt phiếu lương (A4)", PrintBatchPayslips));
        exportBar.Children.Add(Action("Xuất Excel bảng lương", ExportPayrollExcel));
        exportBar.Children.Add(Action("Xuất DS chuyển khoản NH", ExportBankExcel));
        footer.Children.Add(totals);

        var columns = new Field[]
        {
            new("employeeName", "Nhân viên"),
            new("department", "Phòng ban"),
            new("workedDays", "Công"),
            new("kpiPercent", "% KPI"),
            new("otPay", "Lương OT", "money"),
            new("grossSalary", "Tổng TN (Gross)", "money"),
            new("bhxhEmployee", "BHXH (8%)", "money"),
            new("bhytEmployee", "BHYT (1.5%)", "money"),
            new("bhtnEmployee", "BHTN (1%)", "money"),
            new("dependentCount", "NPT"),
            new("pitTax", "Thuế TNCN", "money"),
            new("advanceDeduction", "Tạm ứng", "money"),
            new("deduction", "Khấu trừ", "money"),
            new("netSalary", "Thực lĩnh (Net)", "money"),
            new("employerTotalCost", "Chi phí DN", "money"),
            new("status", "Trạng thái")
        };
        foreach (var col in columns) grid.Columns.Add(Ui.Column(col));
        grid.MouseDoubleClick += async (_, _) =>
        {
            if (Selected() is JsonObject row && openEmployee != null)
                await Guard(() => openEmployee(S(row, "employeeId")));
        };
        dock.Children.Add(Ui.Card(grid, new Thickness(10)));
        return dock;
    }

    UIElement BuildAllocationTab()
    {
        var dock = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 10) }; DockPanel.SetDock(top, Dock.Top); dock.Children.Add(top);
        var exportBtn = Action("Xuất bảng phân bổ Kế toán (.xlsx)", ExportAllocationExcel, primary: true);
        DockPanel.SetDock(exportBtn, Dock.Right); top.Children.Add(exportBtn);
        top.Children.Add(new TextBlock
        {
            Text = "Tổng hợp quỹ lương & bảo hiểm theo từng Phòng ban kèm tài khoản hạch toán gợi ý (Nợ 642/641/622 – Có 334, 338, 3335, 141) theo Thông tư 200 / 133.",
            Foreground = Ui.Brush(Ui.Muted), FontSize = 12, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center
        });

        var foot = new Border { Margin = new Thickness(0, 12, 0, 0), Child = allocTotals }; DockPanel.SetDock(foot, Dock.Bottom); dock.Children.Add(foot);

        var cols = new Field[]
        {
            new("department", "Phòng ban / Trung tâm chi phí"),
            new("headcount", "Số NS"),
            new("debitAccount", "TK Nợ CP"),
            new("grossSalary", "Gross (Có 334)", "money"),
            new("otPay", "Lương OT", "money"),
            new("insuranceEmployee", "BH NLĐ (10.5%)", "money"),
            new("insuranceEmployer", "BH DN (21.5%)", "money"),
            new("pitTax", "Thuế TNCN (3335)", "money"),
            new("advanceDeduction", "Tạm ứng (141)", "money"),
            new("netSalary", "Thực lĩnh", "money"),
            new("employerTotalCost", "Tổng chi phí DN", "money")
        };
        foreach (var col in cols) allocGrid.Columns.Add(Ui.Column(col));
        dock.Children.Add(Ui.Card(allocGrid, new Thickness(10)));
        return dock;
    }

    UIElement BuildAnnualTaxTab()
    {
        var dock = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        var controls = new WrapPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 10) };
        DockPanel.SetDock(controls, Dock.Top); dock.Children.Add(controls);
        controls.Children.Add(Label("Năm quyết toán")); controls.Children.Add(taxYearBox);
        controls.Children.Add(Label("Biểu thuế năm")); controls.Children.Add(annualRegimeBox);
        controls.Children.Add(Action("Tổng hợp quyết toán năm", ReloadAnnualTax, primary: true));
        controls.Children.Add(Action("Xuất Bảng kê 05-1/BK-QTT-TNCN (.xlsx)", ExportAnnualTaxExcel));

        var foot = new Border { Margin = new Thickness(0, 12, 0, 0), Child = annualTotals }; DockPanel.SetDock(foot, Dock.Bottom); dock.Children.Add(foot);

        var cols = new Field[]
        {
            new("employeeName", "Nhân viên"),
            new("taxCode", "Mã số thuế"),
            new("monthsCount", "Số tháng"),
            new("dependentMonths", "Tháng NPT"),
            new("totalGross", "Tổng TN (Gross)", "money"),
            new("totalTaxExempt", "TN miễn thuế", "money"),
            new("totalInsuranceEmployee", "BH bắt buộc", "money"),
            new("totalPersonalDeduction", "Giảm trừ GC", "money"),
            new("annualAssessableIncome", "TN tính thuế", "money"),
            new("annualTaxDue", "Thuế phải nộp", "money"),
            new("totalTaxWithheld", "Đã khấu trừ", "money"),
            new("taxDifference", "Chênh lệch", "money"),
            new("settlementStatus", "Kết quả")
        };
        foreach (var col in cols) annualGrid.Columns.Add(Ui.Column(col));
        dock.Children.Add(Ui.Card(annualGrid, new Thickness(10)));
        return dock;
    }

    string SelectedTaxRegime(ComboBox combo) => combo.SelectedIndex == 1 ? "2020" : "2026";
    static string S(JsonObject o, string key) => o[key]?.ToString() ?? "";
    static decimal Num(JsonObject o, string key) => decimal.TryParse(S(o, key), NumberStyles.Number, CultureInfo.InvariantCulture, out var v) ? v : 0m;
    static TextBlock Label(string text) => new() { Text = text, FontSize = 11.5, FontWeight = FontWeights.SemiBold, Foreground = Ui.Brush(Ui.Muted), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 6) };
    Button Action(string text, Func<Task> run, bool primary = false)
    {
        var b = new Button { Content = text, FontSize = 12, Padding = new Thickness(11, 7, 11, 7), Margin = new Thickness(0, 0, 8, 6), Background = primary ? Ui.Brush(Ui.Accent) : Brushes.White, Foreground = primary ? Brushes.White : Ui.Brush(Ui.Ink) };
        b.Click += async (_, _) => await Guard(run);
        return b;
    }
    async Task Guard(Func<Task> run)
    {
        if (busy) return;
        busy = true; IsEnabled = false;
        try { await run(); }
        catch (Exception ex) { Show(ex.Message, true); }
        finally { busy = false; IsEnabled = true; }
    }
    void Show(string msg, bool error = false) { feedback.Text = msg; feedback.Foreground = Ui.Brush(error ? "#B42318" : Ui.Accent); }
    JsonObject? Selected() => grid.SelectedItem is DataRowView view ? rows.FirstOrDefault(r => S(r, "id") == view["_id"].ToString()) : null;

    static string SuggestedDebitAccount(string department)
    {
        var d = department.ToLowerInvariant();
        if (d.Contains("sản xuất") || d.Contains("xưởng") || d.Contains("vận hành") || d.Contains("kho")) return "622 / 627";
        if (d.Contains("kinh doanh") || d.Contains("bán hàng") || d.Contains("marketing") || d.Contains("sales")) return "641";
        return "642";
    }

    void RefreshAllocation()
    {
        allocationRows = rows
            .GroupBy(r => S(r, "department") == "" ? "Chưa phân phòng ban" : S(r, "department"), StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(g => g.Sum(x => Num(x, "grossSalary")))
            .Select(g =>
            {
                var gross = g.Sum(x => Num(x, "grossSalary"));
                var ot = g.Sum(x => Num(x, "otPay"));
                var insEmp = g.Sum(x => Num(x, "bhxhEmployee") + Num(x, "bhytEmployee") + Num(x, "bhtnEmployee"));
                var insOrg = g.Sum(x => Num(x, "insuranceEmployer"));
                var pit = g.Sum(x => Num(x, "pitTax"));
                var adv = g.Sum(x => Num(x, "advanceDeduction"));
                var net = g.Sum(x => Num(x, "netSalary"));
                var totalCost = gross + insOrg;
                return new JsonObject
                {
                    ["department"] = g.Key,
                    ["headcount"] = g.Count().ToString(CultureInfo.InvariantCulture),
                    ["debitAccount"] = SuggestedDebitAccount(g.Key),
                    ["grossSalary"] = gross.ToString(CultureInfo.InvariantCulture),
                    ["otPay"] = ot.ToString(CultureInfo.InvariantCulture),
                    ["insuranceEmployee"] = insEmp.ToString(CultureInfo.InvariantCulture),
                    ["insuranceEmployer"] = insOrg.ToString(CultureInfo.InvariantCulture),
                    ["pitTax"] = pit.ToString(CultureInfo.InvariantCulture),
                    ["advanceDeduction"] = adv.ToString(CultureInfo.InvariantCulture),
                    ["netSalary"] = net.ToString(CultureInfo.InvariantCulture),
                    ["employerTotalCost"] = totalCost.ToString(CultureInfo.InvariantCulture)
                };
            }).ToList();

        var dt = new DataTable();
        var keys = new[] { "department", "headcount", "debitAccount", "grossSalary", "otPay", "insuranceEmployee", "insuranceEmployer", "pitTax", "advanceDeduction", "netSalary", "employerTotalCost" };
        foreach (var k in keys) dt.Columns.Add(k);
        foreach (var r in allocationRows) dt.Rows.Add(keys.Select(k => (object)S(r, k)).ToArray());
        allocGrid.ItemsSource = dt.DefaultView;

        var sumCost = allocationRows.Sum(r => Num(r, "employerTotalCost"));
        var sumOrgIns = allocationRows.Sum(r => Num(r, "insuranceEmployer"));
        allocTotals.Text = allocationRows.Count == 0
            ? "Chưa có dữ liệu bảng lương kỳ này để phân bổ."
            : $"Phân bổ {allocationRows.Count} phòng ban · BH DN đóng (21.5%): {Ui.FormatValue("grossSalary", sumOrgIns.ToString(CultureInfo.InvariantCulture))} đ · Tổng chi phí nhân sự DN: {Ui.FormatValue("grossSalary", sumCost.ToString(CultureInfo.InvariantCulture))} đ";
    }

    public async Task Reload()
    {
        var period = periodBox.Text.Trim();
        rows = (await api("payroll?period=" + Uri.EscapeDataString(period), null, null)).AsArray().OfType<JsonObject>().ToList();
        var dt = new DataTable(); dt.Columns.Add("_id");
        var keys = new[] { "employeeName", "department", "workedDays", "kpiPercent", "otPay", "grossSalary", "bhxhEmployee", "bhytEmployee", "bhtnEmployee", "dependentCount", "pitTax", "advanceDeduction", "deduction", "netSalary", "employerTotalCost", "status" };
        foreach (var k in keys) dt.Columns.Add(k);
        foreach (var r in rows) dt.Rows.Add(new object[] { S(r, "id") }.Concat(keys.Select(k => (object)S(r, k))).ToArray());
        grid.ItemsSource = dt.DefaultView;

        var sumGross = rows.Sum(r => Num(r, "grossSalary"));
        var sumNet = rows.Sum(r => Num(r, "netSalary"));
        var sumPit = rows.Sum(r => Num(r, "pitTax"));
        var sumInsEmp = rows.Sum(r => Num(r, "bhxhEmployee") + Num(r, "bhytEmployee") + Num(r, "bhtnEmployee"));
        var sumCost = rows.Sum(r => Num(r, "employerTotalCost") > 0 ? Num(r, "employerTotalCost") : Num(r, "grossSalary") + Num(r, "insuranceEmployer"));
        totals.Text = rows.Count == 0
            ? $"Kỳ {period}: Chưa có dữ liệu bảng lương."
            : $"Kỳ {period} · {rows.Count} NS · Gross: {Ui.FormatValue("grossSalary", sumGross.ToString(CultureInfo.InvariantCulture))} đ · BH NLĐ: {Ui.FormatValue("grossSalary", sumInsEmp.ToString(CultureInfo.InvariantCulture))} đ · Thuế TNCN: {Ui.FormatValue("grossSalary", sumPit.ToString(CultureInfo.InvariantCulture))} đ · Thực lĩnh: {Ui.FormatValue("netSalary", sumNet.ToString(CultureInfo.InvariantCulture))} đ · Tổng CP DN: {Ui.FormatValue("grossSalary", sumCost.ToString(CultureInfo.InvariantCulture))} đ";

        RefreshAllocation();
        if (attendanceLabel != "") Show($"Đang gắn dữ liệu chấm công: {attendanceLabel}. Bấm “Tính lương tự động” để áp dụng.");
        else Show(rows.Count == 0 ? $"Chưa có bảng lương kỳ {period}. Quản trị viên có thể bấm “Tính lương tự động”." : $"Đã tải {rows.Count} dòng bảng lương kỳ {period}. Nhấp đúp dòng để mở hồ sơ nhân viên.");
    }

    public async Task ReloadAnnualTax()
    {
        var year = taxYearBox.Text.Trim();
        var regime = SelectedTaxRegime(annualRegimeBox);
        annualReport = (await api($"payroll/annual-tax?year={Uri.EscapeDataString(year)}&taxRegime={Uri.EscapeDataString(regime)}", null, null)).AsObject();
        var list = (annualReport["rows"] as JsonArray)?.OfType<JsonObject>().ToList() ?? [];
        var dt = new DataTable();
        var keys = new[] { "employeeName", "taxCode", "monthsCount", "dependentMonths", "totalGross", "totalTaxExempt", "totalInsuranceEmployee", "totalPersonalDeduction", "annualAssessableIncome", "annualTaxDue", "totalTaxWithheld", "taxDifference", "settlementStatus" };
        foreach (var k in keys) dt.Columns.Add(k);
        foreach (var r in list) dt.Rows.Add(keys.Select(k => (object)S(r, k)).ToArray());
        annualGrid.ItemsSource = dt.DefaultView;

        annualTotals.Text = list.Count == 0
            ? $"Năm {year}: Chưa có bảng lương nào được lập trong năm này."
            : $"Quyết toán năm {year} (Biểu {regime}) · {list.Count} cá nhân · Tổng Gross: {Ui.FormatValue("totalGross", S(annualReport, "totalGross"))} đ · Thuế phải nộp: {Ui.FormatValue("annualTaxDue", S(annualReport, "totalAnnualTaxDue"))} đ · Đã khấu trừ: {Ui.FormatValue("totalTaxWithheld", S(annualReport, "totalTaxWithheld"))} đ · Chênh lệch: {Ui.FormatValue("taxDifference", S(annualReport, "totalDifference"))} đ";
    }

    Task DownloadAttendanceTemplate()
    {
        var std = decimal.TryParse(stdDaysBox.Text.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var s) && s > 0 ? s : 26m;
        var dlg = new SaveFileDialog { Filter = "Excel|*.xlsx", FileName = $"Mau-cham-cong-{periodBox.Text.Trim()}.xlsx" };
        if (dlg.ShowDialog(this) == true)
        {
            Excel.WriteAttendanceTemplate(dlg.FileName, employees, std);
            Show("Đã xuất mẫu chấm công & tăng ca Excel. Điền số liệu rồi bấm “Nhập công Excel”.");
        }
        return Task.CompletedTask;
    }

    Task ImportAttendance()
    {
        var dlg = new OpenFileDialog { Filter = "Bảng tính Excel (*.xlsx)|*.xlsx", CheckFileExists = true };
        if (dlg.ShowDialog(this) != true) return Task.CompletedTask;
        importedAttendance = Excel.ReadAttendance(dlg.FileName);
        attendanceLabel = $"{Path.GetFileName(dlg.FileName)} ({importedAttendance.Count} mã NV)";
        Show($"Đã nạp file chấm công: {attendanceLabel}. Bấm “Tính lương tự động” để tính bảng lương kỳ {periodBox.Text.Trim()}.");
        return Task.CompletedTask;
    }

    async Task GeneratePayroll()
    {
        var period = periodBox.Text.Trim();
        var std = decimal.TryParse(stdDaysBox.Text.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var s) && s > 0 ? s : 26m;
        var regime = SelectedTaxRegime(taxRegimeBox);
        var payload = new JsonObject { ["period"] = period, ["standardDays"] = std, ["taxRegime"] = regime };
        if (importedAttendance != null) payload["attendance"] = importedAttendance.DeepClone();
        var res = (await api("payroll/generate", HttpMethod.Post, payload)).AsObject();
        annualReport = null;
        await Reload();
        Show($"Đã tổng hợp xong bảng lương kỳ {period} (Biểu thuế {regime}) cho {res["count"]} nhân sự từ Hồ sơ gốc, Chấm công, OT, KPI & Tạm ứng.");
    }

    async Task LockPeriod(string targetStatus)
    {
        var period = periodBox.Text.Trim();
        if (rows.Count == 0) throw new Exception("Chưa có dữ liệu bảng lương kỳ này để chốt.");
        if (MessageBox.Show(this, $"Xác nhận chuyển toàn bộ bảng lương kỳ {period} sang trạng thái “{targetStatus}”? Các khoản tạm ứng kỳ này sẽ tự động chuyển sang “Đã khấu trừ”.", "Chốt bảng lương", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        var res = (await api("payroll/lock", HttpMethod.Post, new JsonObject { ["period"] = period, ["status"] = targetStatus })).AsObject();
        await Reload();
        Show($"Đã cập nhật trạng thái bảng lương kỳ {period} thành “{targetStatus}” (đã đối trừ {res["settledAdvances"] ?? 0} khoản tạm ứng).");
    }

    Task PrintSelectedPayslip()
    {
        var row = Selected() ?? throw new Exception("Chọn một dòng nhân viên để in phiếu lương.");
        var temp = Path.Combine(Path.GetTempPath(), $"phieu-luong-{S(row, "period")}-{S(row, "employeeCode")}-{Guid.NewGuid():N}.html");
        DocumentTemplates.WritePayslipHtml(temp, row, appName);
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(temp) { UseShellExecute = true });
        return Task.CompletedTask;
    }

    Task PrintBatchPayslips()
    {
        if (rows.Count == 0) throw new Exception("Chưa có dữ liệu bảng lương để in phiếu lương hàng loạt.");
        var temp = Path.Combine(Path.GetTempPath(), $"tap-phieu-luong-{periodBox.Text.Trim()}-{Guid.NewGuid():N}.html");
        DocumentTemplates.WriteBatchPayslipsHtml(temp, rows, periodBox.Text.Trim(), appName);
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(temp) { UseShellExecute = true });
        Show($"Đã mở tập phiếu lương ({rows.Count} nhân sự, phân trang sẵn theo khổ A4) để in hoặc lưu PDF.");
        return Task.CompletedTask;
    }

    Task ExportPayrollExcel()
    {
        if (rows.Count == 0) throw new Exception("Chưa có dữ liệu bảng lương để xuất.");
        var dlg = new SaveFileDialog { Filter = "Excel|*.xlsx", FileName = $"Bang-luong-{periodBox.Text.Trim()}.xlsx" };
        if (dlg.ShowDialog(this) != true) return Task.CompletedTask;
        var fields = new Field[]
        {
            new("employeeCode", "Mã NV"), new("employeeName", "Nhân viên"), new("department", "Phòng ban"), new("position", "Chức danh"),
            new("taxRegime", "Biểu thuế"), new("standardDays", "Công chuẩn"), new("workedDays", "Ngày công"), new("paidLeaveDays", "Phép HL"), new("unpaidLeaveDays", "Nghỉ KL"),
            new("otWeekdayHours", "OT 150% (h)"), new("otWeekendHours", "OT 200% (h)"), new("otHolidayHours", "OT 300% (h)"),
            new("otPay", "Lương OT", "money"), new("otTaxExempt", "OT miễn thuế", "money"),
            new("baseSalary", "Lương CB", "money"), new("kpi", "KPI định mức", "money"), new("kpiPercent", "% KPI"), new("actualKpi", "KPI thực nhận", "money"), new("allowance", "Phụ cấp", "money"),
            new("bonus", "Thưởng", "money"), new("grossSalary", "Tổng TN (Gross)", "money"),
            new("insuranceSalary", "Lương đóng BH", "money"), new("bhxhEmployee", "BHXH NLĐ", "money"), new("bhytEmployee", "BHYT NLĐ", "money"),
            new("bhtnEmployee", "BHTN NLĐ", "money"), new("insuranceEmployer", "BH DN đóng (21.5%)", "money"), new("employerTotalCost", "Tổng chi phí DN", "money"),
            new("dependentCount", "Số NPT"), new("personalDeduction", "Giảm trừ gia cảnh", "money"), new("taxExemptIncome", "TN miễn thuế", "money"),
            new("taxableIncome", "TN tính thuế", "money"), new("pitTax", "Thuế TNCN", "money"),
            new("advanceDeduction", "Tạm ứng", "money"), new("deduction", "Khấu trừ khác", "money"), new("netSalary", "Thực lĩnh (Net)", "money"), new("status", "Trạng thái")
        };
        DossierExport.WriteSheets(dlg.FileName, [("Bảng lương " + periodBox.Text.Trim(), fields, rows)]);
        Show($"Đã xuất bảng lương Excel ({rows.Count} nhân sự).");
        return Task.CompletedTask;
    }

    Task ExportBankExcel()
    {
        if (rows.Count == 0) throw new Exception("Chưa có dữ liệu bảng lương để xuất chuyển khoản.");
        var dlg = new SaveFileDialog { Filter = "Excel|*.xlsx", FileName = $"Chuyen-khoan-luong-{periodBox.Text.Trim()}.xlsx" };
        if (dlg.ShowDialog(this) != true) return Task.CompletedTask;
        var bankFields = new Field[]
        {
            new("employeeCode", "Mã NV"), new("employeeName", "Họ tên người thụ hưởng"), new("bankAccount", "Số tài khoản"),
            new("bank", "Ngân hàng"), new("netSalary", "Số tiền chuyển (VNĐ)", "money"), new("transferNote", "Nội dung chuyển khoản")
        };
        var bankRows = rows.Select(r => new JsonObject
        {
            ["employeeCode"] = S(r, "employeeCode"),
            ["employeeName"] = S(r, "employeeName"),
            ["bankAccount"] = S(r, "bankAccount"),
            ["bank"] = S(r, "bank"),
            ["netSalary"] = S(r, "netSalary"),
            ["transferNote"] = $"Thanh toan luong thang {S(r, "period")} - {S(r, "employeeCode")}"
        }).ToList();
        DossierExport.WriteSheets(dlg.FileName, [("Chuyển khoản lương", bankFields, bankRows)]);
        Show($"Đã xuất danh sách chuyển khoản ngân hàng ({bankRows.Count} nhân sự).");
        return Task.CompletedTask;
    }

    Task ExportAllocationExcel()
    {
        if (allocationRows.Count == 0) throw new Exception("Chưa có dữ liệu phân bổ kỳ này để xuất.");
        var dlg = new SaveFileDialog { Filter = "Excel|*.xlsx", FileName = $"Phan-bo-luong-ke-toan-{periodBox.Text.Trim()}.xlsx" };
        if (dlg.ShowDialog(this) != true) return Task.CompletedTask;
        DossierExport.WritePayrollAllocationReport(dlg.FileName, periodBox.Text.Trim(), allocationRows);
        Show($"Đã xuất bảng phân bổ chi phí lương kế toán ({allocationRows.Count} phòng ban).");
        return Task.CompletedTask;
    }

    Task ExportAnnualTaxExcel()
    {
        if (annualReport == null) throw new Exception("Bấm “Tổng hợp quyết toán năm” trước khi xuất Excel.");
        var year = S(annualReport, "year");
        var dlg = new SaveFileDialog { Filter = "Excel|*.xlsx", FileName = $"Quyet-toan-TNCN-05-1-{year}.xlsx" };
        if (dlg.ShowDialog(this) != true) return Task.CompletedTask;
        DossierExport.WriteAnnualTaxSettlementReport(dlg.FileName, annualReport);
        Show($"Đã xuất Bảng kê Quyết toán Thuế TNCN năm {year} (Mẫu 05-1/BK-QTT-TNCN).");
        return Task.CompletedTask;
    }
}
