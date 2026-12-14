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

/// <summary>Monthly Attendance & Overtime aggregation window (MISA AMIS Chấm công / EasyHRM / FastHRM style) anchored on Employee Core.</summary>
public sealed class AttendanceWindow : Window
{
    readonly string role;
    readonly Func<string, HttpMethod?, JsonNode?, Task<JsonNode>> api;
    readonly List<JsonObject> employees;
    readonly JsonObject rules;
    readonly Func<string, Task>? openEmployee;
    readonly Func<string, Task>? openPayroll;
    readonly TextBox periodBox = new() { Width = 104, Margin = new Thickness(0, 0, 8, 6), VerticalContentAlignment = VerticalAlignment.Center };
    readonly TextBox stdDaysBox = new() { Width = 60, Margin = new Thickness(0, 0, 8, 6), VerticalContentAlignment = VerticalAlignment.Center };
    readonly ComboBox shiftBox = new() { Width = 148, Margin = new Thickness(0, 0, 10, 6), ItemsSource = Schema.ShiftNames, SelectedIndex = 0 };
    readonly TextBlock feedback = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 6, 0, 0) };
    readonly TextBlock totals = new() { FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Ui.Brush(Ui.Ink) };
    readonly DataGrid grid = new() { RowHeight = 42 };
    List<JsonObject> rows = [];
    JsonObject? importedAttendance;
    string attendanceLabel = "";
    bool busy;

    public AttendanceWindow(
        string userRole,
        Func<string, HttpMethod?, JsonNode?, Task<JsonNode>> request,
        List<JsonObject> staff,
        JsonObject config,
        Func<string, Task>? openEmployee = null,
        Func<string, Task>? openPayroll = null,
        string? initialPeriod = null)
    {
        role = userRole; api = request; employees = staff; rules = config; this.openEmployee = openEmployee; this.openPayroll = openPayroll;
        Style = (Style)Application.Current.FindResource(typeof(Window));
        Title = "Bảng chấm công & Tăng ca tháng · Liên kết Hồ sơ nhân sự";
        Width = 1320; Height = 830; MinWidth = 980; MinHeight = 600;
        MaxWidth = SystemParameters.WorkArea.Width; MaxHeight = SystemParameters.WorkArea.Height;
        Background = Ui.Brush(Ui.Canvas); WindowStartupLocation = WindowStartupLocation.CenterOwner; Icon = Ui.AppIcon;

        periodBox.Text = string.IsNullOrWhiteSpace(initialPeriod) ? DateTime.Today.ToString("yyyy-MM", CultureInfo.InvariantCulture) : initialPeriod.Trim();
        stdDaysBox.Text = rules["standardWorkDays"]?.ToString() is { Length: > 0 } sw ? sw : "26";

        var root = new DockPanel { Background = Ui.Brush(Ui.Canvas) }; Content = root;

        // Top Header Bar
        var topBanner = new Border { Background = Brushes.White, BorderBrush = Ui.Brush(Ui.Line), BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(22, 14, 22, 12), Effect = Ui.SoftShadow(10, 1, 0.04) };
        DockPanel.SetDock(topBanner, Dock.Top); root.Children.Add(topBanner);
        var head = new StackPanel(); topBanner.Child = head;
        var titleDock = new DockPanel { Margin = new Thickness(0, 0, 0, 10) }; head.Children.Add(titleDock);
        var modIcon = Ui.IconBadge("\uE823", "#059669", "#ECFDF5", 40, 18, 11); modIcon.Margin = new Thickness(0, 0, 12, 0);
        DockPanel.SetDock(modIcon, Dock.Left); titleDock.Children.Add(modIcon);
        var titleStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; titleDock.Children.Add(titleStack);
        titleStack.Children.Add(Ui.Text($"{Ui.AppName.ToUpperInvariant()}  /  CHẤM CÔNG & TĂNG CA THÁNG", 10, "#059669", true));
        titleStack.Children.Add(Ui.Text("Bảng chấm công tổng hợp & Tăng ca (OT)", 20, Ui.Ink, true));
        titleStack.Children.Add(new TextBlock
        {
            Text = "Tự động tổng hợp ngày công từ Hồ sơ nhân sự gốc, Đơn nghỉ phép đã duyệt và Đơn tăng ca (150% / 200% / 300%), liên thông trực tiếp sang Bảng lương.",
            Foreground = Ui.Brush(Ui.Muted), FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0)
        });

        var controls = new WrapPanel { VerticalAlignment = VerticalAlignment.Center }; head.Children.Add(controls);
        controls.Children.Add(Label("Kỳ công")); controls.Children.Add(periodBox);
        controls.Children.Add(Label("Công chuẩn")); controls.Children.Add(stdDaysBox);
        controls.Children.Add(Label("Ca mặc định")); controls.Children.Add(shiftBox);
        controls.Children.Add(Action("Tải bảng công", Reload));
        if (role is "admin" or "hr")
        {
            controls.Children.Add(Action("Tải mẫu Excel công & OT", DownloadTemplate));
            controls.Children.Add(Action("Nhập Excel công & OT", ImportTemplate));
            controls.Children.Add(Action("⚡ Tổng hợp từ Hồ sơ & Đơn từ", GenerateAttendance, primary: true));
            controls.Children.Add(Action("Sửa dòng chọn", EditSelected));
        }
        if (role == "admin")
            controls.Children.Add(Action("Chốt bảng công", LockPeriod));
        head.Children.Add(feedback);

        var bodyWrap = new DockPanel { Margin = new Thickness(20, 14, 20, 16) }; root.Children.Add(bodyWrap);
        var footer = new DockPanel { Margin = new Thickness(0, 12, 0, 0) }; DockPanel.SetDock(footer, Dock.Bottom); bodyWrap.Children.Add(footer);
        var exportBar = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right }; DockPanel.SetDock(exportBar, Dock.Right); footer.Children.Add(exportBar);
        exportBar.Children.Add(Action("Xuất Excel bảng công", ExportAttendanceExcel));
        if (openPayroll != null)
            exportBar.Children.Add(Action("→ Mở Bảng lương kỳ này", () => openPayroll(periodBox.Text.Trim()), primary: true));
        var totalsPill = new Border { Background = Brushes.White, BorderBrush = Ui.Brush("#E6EAF2"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 7, 12, 7), VerticalAlignment = VerticalAlignment.Center, Child = totals };
        footer.Children.Add(totalsPill);

        var columns = new Field[]
        {
            new("employeeName", "Nhân viên"),
            new("department", "Phòng ban"),
            new("shiftName", "Ca làm"),
            new("standardDays", "Công chuẩn"),
            new("workedDays", "Ngày công"),
            new("paidLeaveDays", "Phép HL"),
            new("unpaidLeaveDays", "Nghỉ KL"),
            new("lateCount", "Lần muộn"),
            new("lateMinutes", "Phút muộn"),
            new("otWeekdayHours", "OT 150% (h)"),
            new("otWeekendHours", "OT 200% (h)"),
            new("otHolidayHours", "OT 300% (h)"),
            new("status", "Trạng thái")
        };
        foreach (var col in columns) grid.Columns.Add(Ui.Column(col));
        grid.MouseDoubleClick += async (_, _) =>
        {
            if (Selected() is JsonObject row && openEmployee != null)
                await Guard(() => openEmployee(S(row, "employeeId")));
        };
        bodyWrap.Children.Add(Ui.Card(grid, new Thickness(0)));
    }

    static string S(JsonObject o, string key) => o[key]?.ToString() ?? "";
    static decimal Num(JsonObject o, string key) => decimal.TryParse(S(o, key), NumberStyles.Number, CultureInfo.InvariantCulture, out var v) ? v : 0m;
    static TextBlock Label(string text) => new() { Text = text, FontSize = 11.5, FontWeight = FontWeights.SemiBold, Foreground = Ui.Brush(Ui.Muted), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 6) };
    Button Action(string text, Func<Task> run, bool primary = false)
    {
        var b = new Button { Content = text, FontSize = 12, Padding = new Thickness(11, 6, 11, 6), Margin = new Thickness(0, 0, 7, 6), Background = primary ? Ui.Brush(Ui.Accent) : Brushes.White, Foreground = primary ? Brushes.White : Ui.Brush(Ui.Ink), BorderBrush = primary ? Ui.Brush(Ui.Accent) : Ui.Brush("#D6DCE5") };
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
        rows = (await api("attendance?period=" + Uri.EscapeDataString(period), null, null)).AsArray().OfType<JsonObject>().ToList();
        var dt = new DataTable(); dt.Columns.Add("_id");
        var keys = new[] { "employeeName", "department", "shiftName", "standardDays", "workedDays", "paidLeaveDays", "unpaidLeaveDays", "lateCount", "lateMinutes", "otWeekdayHours", "otWeekendHours", "otHolidayHours", "status" };
        foreach (var k in keys) dt.Columns.Add(k);
        foreach (var r in rows) dt.Rows.Add(new object[] { S(r, "id") }.Concat(keys.Select(k => (object)S(r, k))).ToArray());
        grid.ItemsSource = dt.DefaultView;

        var totalWorked = rows.Sum(r => Num(r, "workedDays"));
        var totalOt = rows.Sum(r => Num(r, "otWeekdayHours") + Num(r, "otWeekendHours") + Num(r, "otHolidayHours"));
        var totalLate = rows.Sum(r => Num(r, "lateMinutes"));
        totals.Text = rows.Count == 0
            ? $"Kỳ {period}: Chưa có bảng chấm công."
            : $"Kỳ {period} · {rows.Count} nhân sự · Tổng công: {totalWorked:0.#} ngày · Tổng giờ OT: {totalOt:0.#}h · Đi muộn: {totalLate:0} phút";
        if (attendanceLabel != "") Show($"Đang gắn file chấm công: {attendanceLabel}. Bấm “Tổng hợp từ Hồ sơ & Đơn từ” để nạp.");
        else Show(rows.Count == 0 ? $"Chưa có bảng công kỳ {period}. Bấm “Tổng hợp từ Hồ sơ & Đơn từ” để lập bảng công nháp." : $"Đã tải {rows.Count} dòng chấm công kỳ {period}. Nhấp đúp dòng để mở hồ sơ nhân viên.");
    }

    Task DownloadTemplate()
    {
        var std = decimal.TryParse(stdDaysBox.Text.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var s) && s > 0 ? s : 26m;
        var dlg = new SaveFileDialog { Filter = "Excel|*.xlsx", FileName = $"Mau-cham-cong-OT-{periodBox.Text.Trim()}.xlsx" };
        if (dlg.ShowDialog(this) == true)
        {
            Excel.WriteAttendanceTemplate(dlg.FileName, employees, std);
            Show("Đã xuất mẫu chấm công & tăng ca Excel. Điền số liệu rồi bấm “Nhập Excel công & OT”.");
        }
        return Task.CompletedTask;
    }

    Task ImportTemplate()
    {
        var dlg = new OpenFileDialog { Filter = "Bảng tính Excel (*.xlsx)|*.xlsx", CheckFileExists = true };
        if (dlg.ShowDialog(this) != true) return Task.CompletedTask;
        importedAttendance = Excel.ReadAttendance(dlg.FileName);
        attendanceLabel = $"{Path.GetFileName(dlg.FileName)} ({importedAttendance.Count} mã NV)";
        Show($"Đã nạp file chấm công: {attendanceLabel}. Bấm “Tổng hợp từ Hồ sơ & Đơn từ” để lưu vào kỳ {periodBox.Text.Trim()}.");
        return Task.CompletedTask;
    }

    async Task GenerateAttendance()
    {
        var period = periodBox.Text.Trim();
        var std = decimal.TryParse(stdDaysBox.Text.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var s) && s > 0 ? s : 26m;
        var payload = new JsonObject
        {
            ["period"] = period,
            ["standardDays"] = std,
            ["shiftName"] = shiftBox.SelectedItem?.ToString() ?? "Hành chính (8h)"
        };
        if (importedAttendance != null) payload["attendance"] = importedAttendance.DeepClone();
        var res = (await api("attendance/generate", HttpMethod.Post, payload)).AsObject();
        importedAttendance = null; attendanceLabel = "";
        await Reload();
        Show($"Đã tổng hợp bảng công kỳ {period} cho {res["count"]} nhân sự (đã kéo nghỉ phép & tăng ca đã duyệt).");
    }

    async Task EditSelected()
    {
        var row = Selected() ?? throw new Exception("Chọn một dòng nhân sự để điều chỉnh chấm công.");
        if (S(row, "status") == "Đã chốt") throw new Exception("Bảng công đã chốt không thể chỉnh sửa trực tiếp.");
        var raw = (await api("record/" + S(row, "id"), null, null)).AsObject();
        var dlg = new EditWindow("attendance", raw, employees, rules, false, async b => { await api("records/attendance", HttpMethod.Post, b); }) { Owner = this, Title = "Điều chỉnh chấm công · " + S(row, "employeeName") };
        if (dlg.ShowDialog() == true) await Reload();
    }

    async Task LockPeriod()
    {
        var period = periodBox.Text.Trim();
        if (rows.Count == 0) throw new Exception("Chưa có dữ liệu bảng công kỳ này để chốt.");
        if (MessageBox.Show(this, $"Xác nhận chốt bảng chấm công kỳ {period}? Sau khi chốt sẽ không thể sửa hoặc tổng hợp đè.", "Chốt bảng chấm công", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        await api("attendance/lock", HttpMethod.Post, new JsonObject { ["period"] = period });
        await Reload();
        Show($"Đã chốt bảng chấm công kỳ {period}. Có thể bấm “Mở Bảng lương kỳ này” để tính lương tự động.");
    }

    Task ExportAttendanceExcel()
    {
        if (rows.Count == 0) throw new Exception("Chưa có dữ liệu bảng chấm công để xuất.");
        var dlg = new SaveFileDialog { Filter = "Excel|*.xlsx", FileName = $"Bang-cham-cong-{periodBox.Text.Trim()}.xlsx" };
        if (dlg.ShowDialog(this) != true) return Task.CompletedTask;
        var fields = new Field[]
        {
            new("employeeCode", "Mã NV"), new("employeeName", "Nhân viên"), new("department", "Phòng ban"), new("position", "Chức danh"),
            new("shiftName", "Ca làm việc"), new("standardDays", "Công chuẩn"), new("workedDays", "Ngày công thực tế"),
            new("paidLeaveDays", "Nghỉ hưởng lương"), new("unpaidLeaveDays", "Nghỉ không lương"),
            new("lateCount", "Số lần đi muộn"), new("lateMinutes", "Tổng phút đi muộn"),
            new("otWeekdayHours", "OT 150% (giờ)"), new("otWeekendHours", "OT 200% (giờ)"), new("otHolidayHours", "OT 300% (giờ)"),
            new("status", "Trạng thái"), new("notes", "Ghi chú")
        };
        DossierExport.WriteSheets(dlg.FileName, [("Bảng công " + periodBox.Text.Trim(), fields, rows)]);
        Show($"Đã xuất bảng chấm công Excel ({rows.Count} nhân sự).");
        return Task.CompletedTask;
    }
}
