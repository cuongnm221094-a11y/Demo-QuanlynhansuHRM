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

    static int ReminderPriority(JsonObject row) => row["category"]?.ToString() switch
    {
        "Công việc quá hạn" => 0,
        "Sắp hết hạn" => 1,
        "Đề xuất chờ duyệt" => 2,
        "Kết thúc thử việc" => 3,
        _ => 4
    };

    static int SafeInt(JsonNode? node) => int.TryParse(node?.ToString(), out var value) ? value : 0;

    void RenderDashboard(JsonObject dashboard)
    {
        summary.Text = "Mở một nhắc việc để tới đúng hồ sơ hoặc nghiệp vụ.";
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
        var birthdays = (dashboard["birthdays"] as JsonArray)?.OfType<JsonObject>().ToList() ?? [];
        var hasBirthdays = birthdays.Count > 0;

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.2, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        if (hasBirthdays) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        analytics.Child = grid;

        var departments = new StackPanel();
        var departmentCard = Ui.Card(departments, new Thickness(18, 14, 18, 14));
        departmentCard.Margin = new Thickness(0, 0, 14, 0);
        grid.Children.Add(departmentCard);

        var activeCount = SafeInt(dashboard["active"]);
        var probationCount = SafeInt(dashboard["probation"]);
        var onLeaveCount = SafeInt(dashboard["onLeave"]);
        var captionText = onLeaveCount > 0
            ? $"Đang làm {activeCount:N0} · Thử việc {probationCount:N0} · Tạm nghỉ {onLeaveCount:N0}"
            : $"Đang làm {activeCount:N0} · Thử việc {probationCount:N0}";

        var title = new DockPanel();
        departments.Children.Add(title);
        var caption = Ui.Text(captionText, 10, "#62718A");
        DockPanel.SetDock(caption, Dock.Right);
        title.Children.Add(caption);
        title.Children.Add(Ui.Text("Phân bổ phòng ban", 14, Ui.Ink, true));

        var list = (dashboard["departments"] as JsonArray)?.OfType<JsonObject>().ToList() ?? [];
        var total = list.Sum(x => SafeInt(x["count"]));
        var top = list.Take(3).Select(x => (name: x["name"]?.ToString() ?? "", count: SafeInt(x["count"]))).ToList();
        if (list.Count > 3) top.Add(("Phòng ban khác", list.Skip(3).Sum(x => SafeInt(x["count"]))));

        foreach (var (name, count) in top)
        {
            var line = new Grid { Margin = new Thickness(0, 9, 0, 0) };
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(135) });
            line.ColumnDefinitions.Add(new ColumnDefinition());
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
            departments.Children.Add(line);

            var label = Ui.Text(name, 11, "#4F5F79");
            label.TextTrimming = TextTrimming.CharacterEllipsis;
            label.ToolTip = name;
            line.Children.Add(label);

            var track = new Grid { Height = 6, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 10, 0) };
            Grid.SetColumn(track, 1);
            line.Children.Add(track);
            track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(1, count), GridUnitType.Star) });
            track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0, total - count), GridUnitType.Star) });
            var bg = new Border { Background = Ui.Brush(Ui.Mint), CornerRadius = new CornerRadius(3) };
            Grid.SetColumnSpan(bg, 2);
            track.Children.Add(bg);
            track.Children.Add(new Border { Background = Ui.Brush(Ui.Accent), CornerRadius = new CornerRadius(3) });

            var number = Ui.Text(count.ToString("N0"), 11, "#34415A", true);
            number.HorizontalAlignment = HorizontalAlignment.Right;
            Grid.SetColumn(number, 2);
            line.Children.Add(number);
        }

        if (top.Count == 0)
        {
            var t = Ui.Text("Thêm hồ sơ để xem phân bổ nhân sự.", 12, "#62718A");
            t.Margin = new Thickness(0, 25, 0, 10);
            departments.Children.Add(t);
        }

        var focus = new StackPanel();
        var focusCard = Ui.Card(focus, new Thickness(18, 14, 18, 14));
        if (hasBirthdays) focusCard.Margin = new Thickness(0, 0, 14, 0);
        Grid.SetColumn(focusCard, 1);
        grid.Children.Add(focusCard);
        focus.Children.Add(Ui.Text("Ưu tiên theo dõi", 14, Ui.Ink, true));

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
            button.MinHeight = 26;
            button.Background = Ui.Brush("#FAFBFE");
            button.BorderThickness = new Thickness(0);
            focus.Children.Add(button);
        }

        if (groups.Length == 0)
        {
            var t = Ui.Text("Mọi nhắc việc đã được xử lý.", 12, "#087A5A");
            t.Margin = new Thickness(0, 25, 0, 10);
            focus.Children.Add(t);
        }

        if (hasBirthdays)
        {
            var bdayPanel = new StackPanel();
            var bdayCard = Ui.Card(bdayPanel, new Thickness(18, 14, 18, 14));
            Grid.SetColumn(bdayCard, 2);
            grid.Children.Add(bdayCard);

            var bdayHead = new DockPanel();
            bdayPanel.Children.Add(bdayHead);
            var bdayBadge = Ui.Badge(birthdays.Count.ToString(), Ui.Accent, Ui.Mint);
            DockPanel.SetDock(bdayBadge, Dock.Right);
            bdayHead.Children.Add(bdayBadge);
            bdayHead.Children.Add(Ui.Text("Sinh nhật tháng này", 14, Ui.Ink, true));

            foreach (var person in birthdays.Take(3))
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
                button.MinHeight = 26;
                button.Background = Ui.Brush("#FAFBFE");
                button.BorderThickness = new Thickness(0);
                bdayPanel.Children.Add(button);
            }
        }

        UpdateAnalyticsVisibility();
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
        var operation = kind switch { "contracts" => "contract", "statuses" => "transfer", "salary" => "salary", "files" => "attachment", _ => "discipline" };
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
