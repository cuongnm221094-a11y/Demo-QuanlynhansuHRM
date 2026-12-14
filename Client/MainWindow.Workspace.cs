using System.Net.Http;
using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace BaoLai.Client;

public partial class MainWindow
{
    System.Windows.Controls.Primitives.UniformGrid cards = new();
    WrapPanel toolbar = new();
    ComboBox departmentFilter = new();
    JsonObject? latestDashboard;

    static int ReminderPriority(JsonObject row) => row["category"]?.ToString() switch
    {
        "Công việc quá hạn" => 0,
        "Sắp hết hạn" or "CCCD sắp hết hạn" or "Cần báo giảm BHXH" => 1,
        "Đề xuất chờ duyệt" or "Đơn nghỉ phép chờ duyệt" or "Tăng ca chờ duyệt" or "Tạm ứng chờ duyệt" or "Tài sản chưa thu hồi" => 2,
        "Kết thúc thử việc" or "BHXH cần xử lý" or "Chứng chỉ sắp hết hạn" or "Phụ thuộc sắp hết hạn" or "Rủi ro hiệu suất / nghỉ việc" => 3,
        _ => 4
    };

    static int SafeInt(JsonNode? node) => int.TryParse(node?.ToString(), out var value) ? value : 0;

    void RenderDashboard(JsonObject dashboard)
    {
        latestDashboard = dashboard;
        summary.Text = "Mở một nhắc việc để tới đúng hồ sơ hoặc nghiệp vụ. Bấm Báo cáo & Thống kê để xem biểu đồ biến động nhân sự.";
        cards.Visibility = Visibility.Visible;
        AddMetric("Hồ sơ nhân sự", employees.Count, "Xem danh sách nhân viên", "\uE716", Ui.Accent, Ui.Mint, () => GoToFilteredPage("employees"));
        AddMetric("Hợp đồng sắp hết hạn", rows.Count(row => row["category"]?.ToString() == "Sắp hết hạn"), "Xem hợp đồng cần theo dõi", "\uE787", "#80501B", "#FFF2DC", () => GoToFilteredPage("contracts", "Sắp hết hạn"));
        if (role != "viewer")
            AddMetric("Đề xuất chờ duyệt", rows.Count(row => row["category"]?.ToString() == "Đề xuất chờ duyệt"), "Lọc hàng đợi công việc", "\uE9D5", Ui.Accent, Ui.Mint, () => GoToFilteredPage("dashboard", "Đề xuất chờ duyệt"));
        else
            AddMetric("Đang thử việc", SafeInt(dashboard["probation"]), "Xem hồ sơ thử việc", "\uE7C1", Ui.Accent, Ui.Mint, () => GoToFilteredPage("employees", "Thử việc"));

        BuildAnalytics(dashboard);
        var categories = rows.Select(row => row["category"]!.ToString());
        if (role != "viewer") categories = categories.Append("Đề xuất chờ duyệt");
        departmentFilter.ItemsSource = new[] { "Tất cả phòng ban" }
            .Concat(employees.Select(e => e["department"]?.ToString() ?? "").Where(x => x != "").Distinct().OrderBy(x => x));
        departmentFilter.SelectedIndex = 0;
        search.Text = "";
        filter.ItemsSource = new[] { "Tất cả" }.Concat(categories.Distinct());
        filter.SelectedIndex = 0;
        message.Text = "Chọn Mở để xem đúng nhắc việc, hợp đồng hoặc đề xuất.";
    }

    void BuildAnalytics(JsonObject dashboard)
    {
        var host = new StackPanel();
        analytics.Child = host;

        // AMIS / FastHRM style monthly headcount movement, completeness & payroll cost summary bar
        var activeCount = SafeInt(dashboard["active"]);
        var probationCount = SafeInt(dashboard["probation"]);
        var onLeaveCount = SafeInt(dashboard["onLeave"]);
        var newHires = SafeInt(dashboard["newHiresThisMonth"]);
        var leftThisMonth = SafeInt(dashboard["leftThisMonth"]);
        var turnover = dashboard["turnoverRate"]?.ToString() ?? "0";
        var payrollRaw = role != "viewer" ? dashboard["totalPayroll"]?.ToString() ?? "" : "";
        var employerCostRaw = role != "viewer" ? dashboard["totalEmployerCost"]?.ToString() ?? "" : "";
        var avgCompleteness = role != "viewer" ? SafeInt(dashboard["averageProfileCompleteness"]) : 0;
        var activeCandidates = role != "viewer" ? SafeInt(dashboard["activeCandidatesCount"]) : 0;
        var unreturnedAssets = role != "viewer" ? SafeInt(dashboard["unreturnedAssetsTotal"]) : 0;
        var pendingLeaves = role != "viewer" ? SafeInt(dashboard["pendingLeaveCount"]) : 0;
        var pendingOt = role != "viewer" ? SafeInt(dashboard["pendingOvertimeCount"]) : 0;
        var pendingAdvances = role != "viewer" ? SafeInt(dashboard["pendingAdvanceCount"]) : 0;

        var strip = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
        void Pill(string label, string value, string ink = Ui.Ink, string bg = "#FFFFFF")
        {
            var box = new StackPanel { Orientation = Orientation.Horizontal };
            box.Children.Add(Ui.Text(label + ": ", 11, Ui.Muted));
            box.Children.Add(Ui.Text(value, 11, ink, true));
            strip.Children.Add(new Border
            {
                Background = Ui.Brush(bg),
                BorderBrush = Ui.Brush(Ui.Line),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(10, 5, 10, 5),
                Margin = new Thickness(0, 0, 8, 6),
                Child = box
            });
        }
        Pill("Đang làm", activeCount.ToString("N0"), Ui.Accent, Ui.Mint);
        Pill("Thử việc", probationCount.ToString("N0"), "#80501B", "#FFF2DC");
        if (onLeaveCount > 0) Pill("Tạm nghỉ", onLeaveCount.ToString("N0"), "#506574");
        Pill("Mới tháng này", "+" + newHires.ToString("N0"), "#087A5A", "#E9F8F1");
        Pill("Nghỉ tháng này", "-" + leftThisMonth.ToString("N0") + $" ({turnover}%)", leftThisMonth > 0 ? "#A23434" : "#506574", leftThisMonth > 0 ? "#FFF0F0" : "#FFFFFF");
        if (avgCompleteness > 0) Pill("Hoàn thiện HS TB", avgCompleteness + "%", avgCompleteness >= 80 ? "#087A5A" : "#80501B", avgCompleteness >= 80 ? "#E9F8F1" : "#FFF2DC");
        if (payrollRaw.Length > 0 && decimal.TryParse(payrollRaw, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var payrollVal) && payrollVal > 0)
            Pill("Quỹ lương hiện hành", Ui.FormatValue("currentSalary", payrollRaw) + " đ", Ui.Accent, Ui.Mint);
        if (employerCostRaw.Length > 0 && decimal.TryParse(employerCostRaw, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var empCostVal) && empCostVal > 0)
            Pill("Tổng CP NS DN", Ui.FormatValue("employerTotalCost", employerCostRaw) + " đ", "#2D539E", "#EEF3FF");
        if (activeCandidates > 0) Pill("Ứng viên", activeCandidates.ToString("N0"), "#2D539E", "#EEF3FF");
        if (unreturnedAssets > 0) Pill("Tài sản đang giao", unreturnedAssets.ToString("N0"), "#506574");
        if (pendingLeaves > 0) Pill("Nghỉ phép chờ duyệt", pendingLeaves.ToString("N0"), "#80501B", "#FFF2DC");
        if (pendingOt > 0) Pill("OT chờ duyệt", pendingOt.ToString("N0"), "#80501B", "#FFF2DC");
        if (pendingAdvances > 0) Pill("Tạm ứng chờ duyệt", pendingAdvances.ToString("N0"), "#80501B", "#FFF2DC");
        host.Children.Add(strip);

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.0, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.0, GridUnitType.Star) });
        host.Children.Add(grid);

        void RenderBars(StackPanel panel, List<(string Name, int Count)> items, int total)
        {
            foreach (var (name, count) in items)
            {
                var line = new Grid { Margin = new Thickness(0, 8, 0, 0) };
                line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(122) });
                line.ColumnDefinitions.Add(new ColumnDefinition());
                line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
                panel.Children.Add(line);

                var label = Ui.Text(name, 11, "#4F5F79");
                label.TextTrimming = TextTrimming.CharacterEllipsis;
                label.ToolTip = name;
                line.Children.Add(label);

                var track = new Grid { Height = 6, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 8, 0) };
                Grid.SetColumn(track, 1);
                line.Children.Add(track);
                track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(1, count), GridUnitType.Star) });
                track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0, total - count), GridUnitType.Star) });
                var bg = new Border { Background = Ui.Brush(Ui.Mint), CornerRadius = new CornerRadius(3) };
                Grid.SetColumnSpan(bg, 2);
                track.Children.Add(bg);
                if (count > 0) track.Children.Add(new Border { Background = Ui.Brush(Ui.Accent), CornerRadius = new CornerRadius(3) });

                var number = Ui.Text(count.ToString("N0"), 11, "#34415A", true);
                number.HorizontalAlignment = HorizontalAlignment.Right;
                Grid.SetColumn(number, 2);
                line.Children.Add(number);
            }
        }

        // Column 1: Department distribution
        var departments = new StackPanel();
        var departmentCard = Ui.Card(departments, new Thickness(16, 13, 16, 13));
        departmentCard.Margin = new Thickness(0, 0, 12, 0);
        grid.Children.Add(departmentCard);
        departments.Children.Add(Ui.Text("Phân bổ phòng ban", 14, Ui.Ink, true));

        var deptList = (dashboard["departments"] as JsonArray)?.OfType<JsonObject>().ToList() ?? [];
        var deptTotal = deptList.Sum(x => SafeInt(x["count"]));
        var topDepts = deptList.Take(4).Select(x => (name: x["name"]?.ToString() ?? "", count: SafeInt(x["count"]))).ToList();
        if (deptList.Count > 4) topDepts.Add(("Phòng ban khác", deptList.Skip(4).Sum(x => SafeInt(x["count"]))));
        if (topDepts.Count > 0) RenderBars(departments, topDepts, Math.Max(1, deptTotal));
        else departments.Children.Add(new TextBlock { Text = "Thêm hồ sơ để xem phân bổ nhân sự.", FontSize = 12, Foreground = Ui.Brush("#62718A"), Margin = new Thickness(0, 18, 0, 6) });

        // Column 2: AMIS-style Seniority (Tenure) & Contract structure
        var structure = new StackPanel();
        var structureCard = Ui.Card(structure, new Thickness(16, 13, 16, 13));
        structureCard.Margin = new Thickness(0, 0, 12, 0);
        Grid.SetColumn(structureCard, 1);
        grid.Children.Add(structureCard);

        var tenureList = (dashboard["tenureGroups"] as JsonArray)?.OfType<JsonObject>()
            .Select(x => (name: x["name"]?.ToString() ?? "", count: SafeInt(x["count"]))).ToList() ?? [];
        var tenureTotal = tenureList.Sum(x => x.count);
        if (tenureTotal > 0)
        {
            structure.Children.Add(Ui.Text("Cơ cấu thâm niên", 14, Ui.Ink, true));
            RenderBars(structure, tenureList, tenureTotal);
        }
        else
        {
            var contracts = (dashboard["contractTypes"] as JsonArray)?.OfType<JsonObject>()
                .Select(x => (name: x["name"]?.ToString() ?? "", count: SafeInt(x["count"]))).Take(4).ToList() ?? [];
            structure.Children.Add(Ui.Text("Cơ cấu hợp đồng", 14, Ui.Ink, true));
            if (contracts.Count > 0) RenderBars(structure, contracts, Math.Max(1, contracts.Sum(x => x.count)));
            else structure.Children.Add(new TextBlock { Text = "Khai báo ngày vào làm để xem cơ cấu thâm niên.", FontSize = 12, Foreground = Ui.Brush("#62718A"), Margin = new Thickness(0, 18, 0, 6), TextWrapping = TextWrapping.Wrap });
        }

        // Column 3: Priority focus + Birthdays this month
        var rightCol = new StackPanel();
        var rightCard = Ui.Card(rightCol, new Thickness(16, 13, 16, 13));
        Grid.SetColumn(rightCard, 2);
        grid.Children.Add(rightCard);

        var birthdays = (dashboard["birthdays"] as JsonArray)?.OfType<JsonObject>().ToList() ?? [];
        if (birthdays.Count > 0)
        {
            var bdayHead = new DockPanel();
            rightCol.Children.Add(bdayHead);
            var bdayBadge = Ui.Badge(birthdays.Count.ToString(), Ui.Accent, Ui.Mint);
            DockPanel.SetDock(bdayBadge, Dock.Right);
            bdayHead.Children.Add(bdayBadge);
            bdayHead.Children.Add(Ui.Text("Sinh nhật tháng này", 14, Ui.Ink, true));

            foreach (var person in birthdays.Take(4))
            {
                var empId = person["employeeId"]?.ToString() ?? "";
                var row = new DockPanel();
                var dayBadge = Ui.Text(Ui.FormatValue("birthDate", person["birthDate"]?.ToString() ?? ""), 11, Ui.Accent, true);
                DockPanel.SetDock(dayBadge, Dock.Right);
                row.Children.Add(dayBadge);
                var nameText = Ui.Text(person["name"]?.ToString() ?? "", 11, "#4F5F79");
                nameText.TextTrimming = TextTrimming.CharacterEllipsis;
                row.Children.Add(nameText);

                var button = Button("", async () => await Guard(() => OpenProfile(empId)));
                button.Content = row;
                button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                button.Margin = new Thickness(0, 5, 0, 0);
                button.Padding = new Thickness(9, 2, 9, 2);
                button.MinHeight = 25;
                button.Background = Ui.Brush("#FAFBFE");
                button.BorderThickness = new Thickness(0);
                rightCol.Children.Add(button);
            }
        }
        else
        {
            rightCol.Children.Add(Ui.Text("Ưu tiên theo dõi", 14, Ui.Ink, true));
            var groups = rows.GroupBy(x => x["category"]!.ToString()).OrderByDescending(g => g.Count()).Take(3).ToArray();
            foreach (var group in groups)
            {
                var key = group.Key;
                var row = new DockPanel();
                var colors = Ui.StatusColors(key);
                var count = Ui.Badge(group.Count().ToString(), colors.ink, colors.fill);
                DockPanel.SetDock(count, Dock.Right);
                row.Children.Add(count);
                row.Children.Add(Ui.Text(key, 11, "#4F5F79"));

                var button = Button("", () =>
                {
                    departmentFilter.SelectedIndex = 0;
                    filter.SelectedItem = key;
                    search.Clear();
                });
                button.Content = row;
                button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                button.Margin = new Thickness(0, 5, 0, 0);
                button.Padding = new Thickness(9, 2, 9, 2);
                button.MinHeight = 25;
                button.Background = Ui.Brush("#FAFBFE");
                button.BorderThickness = new Thickness(0);
                rightCol.Children.Add(button);
            }
            if (groups.Length == 0)
            {
                var t = Ui.Text("Mọi nhắc việc đã được xử lý.", 12, "#087A5A");
                t.Margin = new Thickness(0, 18, 0, 6);
                rightCol.Children.Add(t);
            }
        }

        UpdateAnalyticsVisibility();
    }

    async Task ExportSummaryReport()
    {
        if (role == "viewer") throw new Exception("Tài khoản chỉ xem chưa có quyền xuất báo cáo tổng hợp.");
        var dashboard = latestDashboard ?? (await BrowseApi("workspace")).AsObject();
        var file = new SaveFileDialog
        {
            Filter = "Báo cáo Excel|*.xlsx",
            FileName = "Bao-cao-nhan-su-" + DateTime.Now.ToString("yyyyMMdd") + ".xlsx"
        };
        if (file.ShowDialog() != true) return;
        var staffCopy = employees.ToList();
        var remindersCopy = rows.ToList();
        var isPrivileged = role != "viewer";
        var appName = preferences.AppName;
        await Task.Run(() => DossierExport.WriteSummaryReport(file.FileName, dashboard, staffCopy, remindersCopy, isPrivileged, appName));
        MessageBox.Show(this, "Đã xuất báo cáo nhân sự tổng hợp (10 trang tính).", preferences.AppName, MessageBoxButton.OK, MessageBoxImage.Information);
    }

    Task OpenProfile(string id, string? section = null, string? recordId = null) => ShowProfile(id, section, recordId);

    async Task ShowProfile(string id, string? section, string? recordId, string? operation = null)
    {
        if (string.IsNullOrWhiteSpace(id)) throw new InvalidOperationException("Bản ghi chưa được gắn với hồ sơ nhân viên.");
        var parent = VisibleDialogs(this).LastOrDefault() ?? this;
        var revision = googleMode ? google?.Revision : null;
        var identity = employees.FirstOrDefault(item => item["id"]?.ToString() == id);
        var profile = new EmployeeProfileWindow(id, role, rules, BrowseApi, UploadForProfile, DownloadForProfile, path => googleMode && google != null ? google.RefreshBrowse(path) : Api(path)) { Owner = parent };
        profile.OpenOnLoad(section, recordId, identity?["name"]?.ToString(), operation);
        profile.ShowDialog();
        if (parent == this) await RestorePageAfterDialog(revision);
    }

    async Task RestorePageAfterDialog(string? before)
    {
        if (googleMode && !cloudSignedIn) return;
        if (before == null || before != google?.Revision) await Load(kind);
    }

    async Task PickEmployeeAndFlow()
    {
        if (role == "viewer") throw new Exception("Tài khoản chỉ xem không tạo nghiệp vụ.");
        var pick = new EditWindow("upload", new(), employees, rules) { Owner = this, Title = "Chọn nhân viên để thực hiện nghiệp vụ", Height = 300 };
        if (pick.ShowDialog() != true) return;
        var id = pick.Result["employeeId"]?.ToString();
        if (string.IsNullOrEmpty(id)) throw new Exception("Chọn nhân viên.");
        var operation = kind switch { "contracts" => "contract", "statuses" => "transfer", "salary" => "salary", "leaves" => "leaveRequest", "overtime" => "overtimeRequest", "advances" => "advanceRequest", "files" => "attachment", _ => "discipline" };
        await ShowProfile(id, kind, null, operation);
    }

    async Task UploadForProfile(string employeeId, string recordId)
    {
        var file = new OpenFileDialog { Filter = "Tài liệu|*.pdf;*.jpg;*.jpeg;*.png;*.docx;*.xlsx" };
        if (file.ShowDialog() != true) return;
        await UploadFile(employeeId, recordId, file.FileName);
    }

    async Task DownloadForProfile(JsonObject file)
    {
        var target = new SaveFileDialog { FileName = file["name"]!.ToString() };
        if (target.ShowDialog() != true) return;
        await File.WriteAllBytesAsync(target.FileName, await FileBytes(file["id"]!.ToString()));
    }
}
