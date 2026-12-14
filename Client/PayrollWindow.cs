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

public sealed class PayrollWindow : Window
{
    readonly string role, appName;
    readonly Func<string, HttpMethod?, JsonNode?, Task<JsonNode>> api;
    readonly List<JsonObject> employees;
    readonly Func<string, Task>? openEmployee;
    readonly TextBox periodBox = new() { Width = 104, Margin = new Thickness(0, 0, 8, 0), VerticalContentAlignment = VerticalAlignment.Center };
    readonly TextBox stdDaysBox = new() { Text = "26", Width = 64, Margin = new Thickness(0, 0, 10, 0), VerticalContentAlignment = VerticalAlignment.Center };
    readonly TextBlock feedback = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 8, 0, 0) };
    readonly TextBlock totals = new() { FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Ui.Brush(Ui.Ink) };
    readonly DataGrid grid = new() { RowHeight = 42 };
    List<JsonObject> rows = [];
    JsonObject? importedAttendance;
    string attendanceLabel = "";
    bool busy;

    public PayrollWindow(string userRole, Func<string, HttpMethod?, JsonNode?, Task<JsonNode>> request, List<JsonObject> staff, string brandName, Func<string, Task>? openEmployee = null)
    {
        role = userRole; api = request; employees = staff; appName = brandName; this.openEmployee = openEmployee;
        Style = (Style)Application.Current.FindResource(typeof(Window));
        Title = "Bảng lương tháng · Tổng hợp từ Hồ sơ nhân sự";
        Width = 1320; Height = 830; MinWidth = 980; MinHeight = 600;
        MaxWidth = SystemParameters.WorkArea.Width; MaxHeight = SystemParameters.WorkArea.Height;
        Background = Ui.Brush(Ui.Canvas); WindowStartupLocation = WindowStartupLocation.CenterOwner;

        periodBox.Text = DateTime.Today.ToString("yyyy-MM", CultureInfo.InvariantCulture);

        var root = new DockPanel { Margin = new Thickness(22) }; Content = root;
        var head = new StackPanel { Margin = new Thickness(0, 0, 0, 14) }; DockPanel.SetDock(head, Dock.Top); root.Children.Add(head);
        head.Children.Add(Ui.Text("Bảng lương tháng & Phiếu lương", 25, Ui.Ink, true));
        head.Children.Add(new TextBlock
        {
            Text = "Tự động kéo lương hiệu lực, lương đóng BHXH từ hợp đồng, ngày nghỉ phép đã duyệt, thưởng/phạt và số người phụ thuộc từ Hồ sơ nhân sự gốc.",
            Foreground = Ui.Brush(Ui.Muted), FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 5, 0, 12)
        });

        var controls = new WrapPanel { VerticalAlignment = VerticalAlignment.Center }; head.Children.Add(controls);
        controls.Children.Add(Label("Kỳ lương (yyyy-MM)")); controls.Children.Add(periodBox);
        controls.Children.Add(Label("Công chuẩn")); controls.Children.Add(stdDaysBox);
        controls.Children.Add(Action("Tải kỳ lương", Reload));
        if (role == "admin")
        {
            controls.Children.Add(Action("Tải mẫu chấm công", DownloadAttendanceTemplate));
            controls.Children.Add(Action("Nhập chấm công Excel", ImportAttendance));
            controls.Children.Add(Action("⚡ Tính lương từ Hồ sơ gốc", GeneratePayroll, primary: true));
            controls.Children.Add(Action("Chốt kỳ lương", () => LockPeriod("Đã chốt")));
            controls.Children.Add(Action("Đánh dấu đã chi trả", () => LockPeriod("Đã chi trả")));
        }
        head.Children.Add(feedback);

        var footer = new DockPanel { Margin = new Thickness(0, 12, 0, 0) }; DockPanel.SetDock(footer, Dock.Bottom); root.Children.Add(footer);
        var exportBar = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right }; DockPanel.SetDock(exportBar, Dock.Right); footer.Children.Add(exportBar);
        exportBar.Children.Add(Action("In phiếu lương NV chọn", PrintSelectedPayslip));
        exportBar.Children.Add(Action("Xuất Excel bảng lương", ExportPayrollExcel));
        exportBar.Children.Add(Action("Xuất DS chuyển khoản NH", ExportBankExcel));
        footer.Children.Add(totals);

        var columns = new Field[]
        {
            new("employeeName", "Nhân viên"),
            new("department", "Phòng ban"),
            new("workedDays", "Ngày công"),
            new("paidLeaveDays", "Phép HL"),
            new("unpaidLeaveDays", "Nghỉ KL"),
            new("grossSalary", "Tổng TN (Gross)", "money"),
            new("bhxhEmployee", "BHXH (8%)", "money"),
            new("bhytEmployee", "BHYT (1.5%)", "money"),
            new("bhtnEmployee", "BHTN (1%)", "money"),
            new("dependentCount", "NPT"),
            new("pitTax", "Thuế TNCN", "money"),
            new("bonus", "Thưởng", "money"),
            new("deduction", "Khấu trừ", "money"),
            new("netSalary", "Thực lĩnh (Net)", "money"),
            new("status", "Trạng thái")
        };
        foreach (var col in columns) grid.Columns.Add(Ui.Column(col));
        grid.MouseDoubleClick += async (_, _) =>
        {
            if (Selected() is JsonObject row && openEmployee != null)
                await Guard(() => openEmployee(S(row, "employeeId")));
        };
        root.Children.Add(Ui.Card(grid, new Thickness(10)));
    }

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

    public async Task Reload()
    {
        var period = periodBox.Text.Trim();
        rows = (await api("payroll?period=" + Uri.EscapeDataString(period), null, null)).AsArray().OfType<JsonObject>().ToList();
        var dt = new DataTable(); dt.Columns.Add("_id");
        var keys = new[] { "employeeName", "department", "workedDays", "paidLeaveDays", "unpaidLeaveDays", "grossSalary", "bhxhEmployee", "bhytEmployee", "bhtnEmployee", "dependentCount", "pitTax", "bonus", "deduction", "netSalary", "status" };
        foreach (var k in keys) dt.Columns.Add(k);
        foreach (var r in rows) dt.Rows.Add(new object[] { S(r, "id") }.Concat(keys.Select(k => (object)S(r, k))).ToArray());
        grid.ItemsSource = dt.DefaultView;

        var sumGross = rows.Sum(r => Num(r, "grossSalary"));
        var sumNet = rows.Sum(r => Num(r, "netSalary"));
        var sumPit = rows.Sum(r => Num(r, "pitTax"));
        var sumInsEmp = rows.Sum(r => Num(r, "bhxhEmployee") + Num(r, "bhytEmployee") + Num(r, "bhtnEmployee"));
        totals.Text = rows.Count == 0
            ? $"Kỳ {period}: Chưa có dữ liệu bảng lương."
            : $"Kỳ {period} · {rows.Count} nhân sự · Gross: {Ui.FormatValue("grossSalary", sumGross.ToString(CultureInfo.InvariantCulture))} đ · BH NLĐ: {Ui.FormatValue("grossSalary", sumInsEmp.ToString(CultureInfo.InvariantCulture))} đ · Thuế TNCN: {Ui.FormatValue("grossSalary", sumPit.ToString(CultureInfo.InvariantCulture))} đ · Thực lĩnh: {Ui.FormatValue("netSalary", sumNet.ToString(CultureInfo.InvariantCulture))} đ";
        if (attendanceLabel != "") Show($"Đang gắn dữ liệu chấm công: {attendanceLabel}. Bấm “Tính lương từ Hồ sơ gốc” để áp dụng.");
        else Show(rows.Count == 0 ? $"Chưa có bảng lương kỳ {period}. Quản trị viên có thể bấm “Tính lương từ Hồ sơ gốc”." : $"Đã tải {rows.Count} dòng bảng lương kỳ {period}. Nhấp đúp dòng để mở hồ sơ nhân viên.");
    }

    Task DownloadAttendanceTemplate()
    {
        var std = decimal.TryParse(stdDaysBox.Text.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var s) && s > 0 ? s : 26m;
        var dlg = new SaveFileDialog { Filter = "Excel|*.xlsx", FileName = $"Mau-cham-cong-{periodBox.Text.Trim()}.xlsx" };
        if (dlg.ShowDialog(this) == true)
        {
            Excel.WriteAttendanceTemplate(dlg.FileName, employees, std);
            Show("Đã xuất mẫu chấm công Excel. Điền cột Ngày công thực tế rồi bấm “Nhập chấm công Excel”.");
        }
        return Task.CompletedTask;
    }

    Task ImportAttendance()
    {
        var dlg = new OpenFileDialog { Filter = "Bảng tính Excel (*.xlsx)|*.xlsx", CheckFileExists = true };
        if (dlg.ShowDialog(this) != true) return Task.CompletedTask;
        importedAttendance = Excel.ReadAttendance(dlg.FileName);
        attendanceLabel = $"{Path.GetFileName(dlg.FileName)} ({importedAttendance.Count} mã NV)";
        Show($"Đã nạp file chấm công: {attendanceLabel}. Bấm “Tính lương từ Hồ sơ gốc” để tính bảng lương kỳ {periodBox.Text.Trim()}.");
        return Task.CompletedTask;
    }

    async Task GeneratePayroll()
    {
        var period = periodBox.Text.Trim();
        var std = decimal.TryParse(stdDaysBox.Text.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var s) && s > 0 ? s : 26m;
        var payload = new JsonObject { ["period"] = period, ["standardDays"] = std };
        if (importedAttendance != null) payload["attendance"] = importedAttendance.DeepClone();
        var res = (await api("payroll/generate", HttpMethod.Post, payload)).AsObject();
        await Reload();
        Show($"Đã tổng hợp xong bảng lương kỳ {period} cho {res["count"]} nhân sự từ Hồ sơ nhân sự gốc.");
    }

    async Task LockPeriod(string targetStatus)
    {
        var period = periodBox.Text.Trim();
        if (rows.Count == 0) throw new Exception("Chưa có dữ liệu bảng lương kỳ này để chốt.");
        if (MessageBox.Show(this, $"Xác nhận chuyển toàn bộ bảng lương kỳ {period} sang trạng thái “{targetStatus}”?", "Chốt bảng lương", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        await api("payroll/lock", HttpMethod.Post, new JsonObject { ["period"] = period, ["status"] = targetStatus });
        await Reload();
        Show($"Đã cập nhật trạng thái bảng lương kỳ {period} thành “{targetStatus}”.");
    }

    Task PrintSelectedPayslip()
    {
        var row = Selected() ?? throw new Exception("Chọn một dòng nhân viên để in phiếu lương.");
        var temp = Path.Combine(Path.GetTempPath(), $"phieu-luong-{S(row, "period")}-{S(row, "employeeCode")}-{Guid.NewGuid():N}.html");
        DocumentTemplates.WritePayslipHtml(temp, row, appName);
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(temp) { UseShellExecute = true });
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
            new("standardDays", "Công chuẩn"), new("workedDays", "Ngày công"), new("paidLeaveDays", "Phép HL"), new("unpaidLeaveDays", "Nghỉ KL"),
            new("baseSalary", "Lương CB", "money"), new("kpi", "KPI", "money"), new("allowance", "Phụ cấp", "money"),
            new("bonus", "Thưởng", "money"), new("grossSalary", "Tổng TN (Gross)", "money"),
            new("insuranceSalary", "Lương đóng BH", "money"), new("bhxhEmployee", "BHXH NLĐ", "money"), new("bhytEmployee", "BHYT NLĐ", "money"),
            new("bhtnEmployee", "BHTN NLĐ", "money"), new("insuranceEmployer", "BH DN đóng (21.5%)", "money"),
            new("dependentCount", "Số NPT"), new("taxableIncome", "TN tính thuế", "money"), new("pitTax", "Thuế TNCN", "money"),
            new("deduction", "Khấu trừ khác", "money"), new("netSalary", "Thực lĩnh (Net)", "money"), new("status", "Trạng thái")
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
}
