using System.Globalization;
using System.Net.Http;
using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using Microsoft.Win32;

namespace BaoLai.Client;

public partial class MainWindow
{
    UniformGrid cards = new();
    WrapPanel toolbar = new();
    ComboBox departmentFilter = new();
    JsonObject? latestDashboard;
    List<JsonObject> latestAlerts = [];
    Button bellButton = new();
    Popup? notificationPopup;
    DateTime notificationClosedAt = DateTime.MinValue;
    string notificationCategory = "Tất cả";

    static int ReminderPriority(JsonObject row) => row["category"]?.ToString() switch
    {
        "Công việc quá hạn" => 0,
        "Sắp hết hạn" or "CCCD sắp hết hạn" => 1,
        "Đề xuất chờ duyệt" or "Đơn nghỉ phép chờ duyệt" or "Tăng ca chờ duyệt" or "Tạm ứng chờ duyệt" or "Tài sản chưa thu hồi" => 2,
        "Kết thúc thử việc" or "Chứng chỉ sắp hết hạn" or "Rủi ro hiệu suất / nghỉ việc" => 3,
        _ => 4
    };

    static int SafeInt(JsonNode? node) => int.TryParse(node?.ToString(), out var value) ? value : 0;

    static string FormatCompactMoney(string raw)
    {
        if (!decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out var v) || v <= 0m) return "0 đ";
        if (v >= 1_000_000_000m) return (v / 1_000_000_000m).ToString("0.##", CultureInfo.GetCultureInfo("vi-VN")) + " tỷ";
        if (v >= 1_000_000m) return (v / 1_000_000m).ToString("0.#", CultureInfo.GetCultureInfo("vi-VN")) + " tr";
        return v.ToString("#,0", CultureInfo.GetCultureInfo("vi-VN")) + " đ";
    }

    void UpdateNotificationBadge()
    {
        alertBadge.Visibility = latestAlerts.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        alertBadgeText.Text = latestAlerts.Count > 99 ? "99+" : latestAlerts.Count.ToString(CultureInfo.InvariantCulture);
        bellButton.ToolTip = latestAlerts.Count > 0
            ? $"Thông báo & Nhắc việc ({latestAlerts.Count:N0} mục) · Nhấn để xem nhanh"
            : "Thông báo & Nhắc việc · Không có mục chờ xử lý";
    }

    async Task RefreshAlertsSnapshot()
    {
        var dash = (await BrowseApi("workspace")).AsObject();
        latestDashboard = dash;
        latestAlerts = (dash["tasks"] as JsonArray ?? [])
            .OfType<JsonObject>()
            .OrderBy(ReminderPriority)
            .ThenBy(row => string.IsNullOrEmpty(row["date"]?.ToString()) ? "9999-12-31" : row["date"]!.ToString(), StringComparer.Ordinal)
            .ToList();
        UpdateNotificationBadge();
    }

    async Task ToggleNotificationsPopup()
    {
        if (role.Length == 0) return;
        if (notificationPopup is { IsOpen: true })
        {
            notificationPopup.IsOpen = false;
            return;
        }
        if ((DateTime.UtcNow - notificationClosedAt).TotalMilliseconds < 220) return;

        if (latestAlerts.Count == 0)
        {
            try { await RefreshAlertsSnapshot(); } catch { }
        }

        notificationPopup ??= CreateNotificationPopup();
        if (notificationCategory != "Tất cả" && !latestAlerts.Any(a => a["category"]?.ToString() == notificationCategory))
            notificationCategory = "Tất cả";
        notificationPopup.Child = BuildNotificationCenterCard();
        notificationPopup.PlacementTarget = bellButton;
        notificationPopup.IsOpen = true;
    }

    Popup CreateNotificationPopup()
    {
        var p = new Popup
        {
            Placement = PlacementMode.Bottom,
            HorizontalOffset = -424,
            VerticalOffset = 6,
            StaysOpen = false,
            AllowsTransparency = true,
            PopupAnimation = PopupAnimation.Fade
        };
        p.Closed += (_, _) => notificationClosedAt = DateTime.UtcNow;
        return p;
    }

    Border BuildNotificationCenterCard()
    {
        var filtered = notificationCategory == "Tất cả"
            ? latestAlerts
            : latestAlerts.Where(a => a["category"]?.ToString() == notificationCategory).ToList();

        var root = new DockPanel();
        var card = new Border
        {
            Width = 468,
            MaxHeight = 560,
            Background = Brushes.White,
            BorderBrush = Ui.Brush("#CBD5E1"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14),
            Margin = new Thickness(10, 4, 10, 14),
            Effect = Ui.SoftShadow(24, 6, 0.16),
            ClipToBounds = true,
            Child = root
        };

        // Header
        var headerBorder = new Border
        {
            Background = Ui.Brush("#F8FAFC"),
            BorderBrush = Ui.Brush(Ui.Line),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(15, 11, 12, 11)
        };
        DockPanel.SetDock(headerBorder, Dock.Top);
        root.Children.Add(headerBorder);

        var headerDock = new DockPanel();
        headerBorder.Child = headerDock;

        var rightBtns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(rightBtns, Dock.Right);
        headerDock.Children.Add(rightBtns);

        var refreshBtn = new Button
        {
            Content = "↻",
            ToolTip = "Cập nhật thông báo mới nhất",
            Padding = new Thickness(7, 2, 7, 2),
            MinHeight = 26,
            Margin = new Thickness(0, 0, 5, 0),
            Background = Brushes.White,
            BorderBrush = Ui.Brush("#E2E8F0")
        };
        refreshBtn.Click += async (_, _) => await Guard(async () =>
        {
            await RefreshAlertsSnapshot();
            if (notificationPopup != null) notificationPopup.Child = BuildNotificationCenterCard();
        });
        rightBtns.Children.Add(refreshBtn);

        var closeBtn = new Button
        {
            Content = "✕",
            ToolTip = "Đóng",
            Padding = new Thickness(7, 2, 7, 2),
            MinHeight = 26,
            Margin = new Thickness(0),
            Background = Brushes.White,
            BorderBrush = Ui.Brush("#E2E8F0")
        };
        closeBtn.Click += (_, _) => { if (notificationPopup != null) notificationPopup.IsOpen = false; };
        rightBtns.Children.Add(closeBtn);

        var titleStack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        titleStack.Children.Add(Ui.Icon("\uEA8F", 15, Ui.Accent));
        var headingText = Ui.Text("Thông báo & Nhắc việc", 14, Ui.Ink, true);
        headingText.Margin = new Thickness(7, 0, 8, 0);
        titleStack.Children.Add(headingText);
        var countPill = Ui.Badge($"{latestAlerts.Count:N0} mục", latestAlerts.Count > 0 ? "#DC2626" : "#047857", latestAlerts.Count > 0 ? "#FEF2F2" : "#ECFDF5");
        countPill.VerticalAlignment = VerticalAlignment.Center;
        titleStack.Children.Add(countPill);
        headerDock.Children.Add(titleStack);

        // Category Filter Chips
        var groups = latestAlerts
            .GroupBy(a => a["category"]?.ToString() ?? "Nhắc việc")
            .OrderBy(g => ReminderPriority(g.First()))
            .ThenByDescending(g => g.Count())
            .ToList();

        if (groups.Count > 0)
        {
            var chipsWrap = new WrapPanel { Margin = new Thickness(12, 9, 12, 7) };
            void AddChip(string cat, int count)
            {
                var active = notificationCategory == cat;
                var chip = new Button
                {
                    Content = $"{cat} ({count:N0})",
                    FontSize = 11,
                    FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal,
                    Padding = new Thickness(9, 3, 9, 3),
                    MinHeight = 24,
                    Margin = new Thickness(0, 0, 5, 5),
                    Background = Ui.Brush(active ? Ui.Accent : "#F1F5F9"),
                    Foreground = active ? Brushes.White : Ui.Brush("#334155"),
                    BorderBrush = Ui.Brush(active ? Ui.Accent : "#E2E8F0")
                };
                chip.Click += (_, _) =>
                {
                    notificationCategory = cat;
                    if (notificationPopup != null) notificationPopup.Child = BuildNotificationCenterCard();
                };
                chipsWrap.Children.Add(chip);
            }
            AddChip("Tất cả", latestAlerts.Count);
            foreach (var g in groups) AddChip(g.Key, g.Count());
            var chipHost = new Border
            {
                BorderBrush = Ui.Brush("#F1F5F9"),
                BorderThickness = new Thickness(0, 0, 0, 1),
                Child = chipsWrap
            };
            DockPanel.SetDock(chipHost, Dock.Top);
            root.Children.Add(chipHost);
        }

        // Footer button to open full list on Dashboard
        var footer = new Border
        {
            Background = Ui.Brush("#F8FAFC"),
            BorderBrush = Ui.Brush(Ui.Line),
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(12, 9, 12, 9)
        };
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(footer);

        var openAllBtn = new Button
        {
            Content = notificationCategory == "Tất cả"
                ? $"Xem toàn bộ {latestAlerts.Count:N0} thông báo trên Tổng quan →"
                : $"Lọc \"{notificationCategory}\" ({filtered.Count:N0}) trên Tổng quan →",
            HorizontalContentAlignment = HorizontalAlignment.Center,
            Background = Ui.Brush("#EFF6FF"),
            Foreground = Ui.Brush("#1D4ED8"),
            BorderBrush = Ui.Brush("#BFDBFE"),
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            Padding = new Thickness(12, 6, 12, 6),
            MinHeight = 32,
            Margin = new Thickness(0)
        };
        openAllBtn.Click += async (_, _) =>
        {
            var targetCat = notificationCategory;
            if (notificationPopup != null) notificationPopup.IsOpen = false;
            await Guard(() => GoToFilteredPage("dashboard", targetCat, scrollToAlerts: true));
        };
        footer.Child = openAllBtn;

        // Scrollable notification items
        var listPanel = new StackPanel { Margin = new Thickness(8, 6, 8, 8) };
        if (filtered.Count == 0)
        {
            var empty = Ui.Text("✓ Hiện không có thông báo hay nhắc việc nào cần xử lý.", 12.5, "#047857", true);
            empty.HorizontalAlignment = HorizontalAlignment.Center;
            empty.Margin = new Thickness(16, 28, 16, 28);
            listPanel.Children.Add(empty);
        }
        else
        {
            const int MaxVisible = 40;
            foreach (var alert in filtered.Take(MaxVisible))
            {
                var cat = alert["category"]?.ToString() ?? "Nhắc việc";
                var title = alert["title"]?.ToString() ?? "";
                var empName = alert["employeeName"]?.ToString() ?? "";
                var dateRaw = alert["date"]?.ToString() ?? "";
                var dateFormatted = string.IsNullOrEmpty(dateRaw) ? "" : Ui.FormatValue("date", dateRaw);
                var (badgeInk, badgeFill) = Ui.StatusColors(cat);

                var rowDock = new DockPanel();
                var chevron = Ui.Text("Mở ›", 11, Ui.Accent, true);
                chevron.VerticalAlignment = VerticalAlignment.Center;
                chevron.Margin = new Thickness(8, 0, 2, 0);
                DockPanel.SetDock(chevron, Dock.Right);
                rowDock.Children.Add(chevron);

                var bar = new Border
                {
                    Width = 3,
                    CornerRadius = new CornerRadius(2),
                    Background = Ui.Brush(badgeInk),
                    Margin = new Thickness(0, 2, 10, 2)
                };
                DockPanel.SetDock(bar, Dock.Left);
                rowDock.Children.Add(bar);

                var infoStack = new StackPanel();
                var topLine = new DockPanel();
                if (dateFormatted.Length > 0)
                {
                    var dt = Ui.Text(dateFormatted, 10.5, Ui.Muted);
                    dt.VerticalAlignment = VerticalAlignment.Center;
                    DockPanel.SetDock(dt, Dock.Right);
                    topLine.Children.Add(dt);
                }
                var catPill = Ui.DotBadge(cat, badgeInk, badgeFill);
                catPill.HorizontalAlignment = HorizontalAlignment.Left;
                topLine.Children.Add(catPill);
                infoStack.Children.Add(topLine);

                var titleText = Ui.Text(title, 12.5, Ui.Ink, true);
                titleText.TextWrapping = TextWrapping.Wrap;
                titleText.Margin = new Thickness(0, 4, 0, 1);
                infoStack.Children.Add(titleText);

                if (empName.Length > 0)
                {
                    var empText = Ui.Text(empName, 11.5, Ui.Muted);
                    empText.TextTrimming = TextTrimming.CharacterEllipsis;
                    infoStack.Children.Add(empText);
                }
                rowDock.Children.Add(infoStack);

                var captured = alert;
                var itemBtn = new Button
                {
                    Content = rowDock,
                    Background = Brushes.White,
                    BorderBrush = Ui.Brush("#F1F5F9"),
                    BorderThickness = new Thickness(0, 0, 0, 1),
                    Padding = new Thickness(8, 8, 8, 8),
                    Margin = new Thickness(0, 0, 0, 2),
                    HorizontalContentAlignment = HorizontalAlignment.Stretch
                };
                itemBtn.Click += async (_, _) =>
                {
                    if (notificationPopup != null) notificationPopup.IsOpen = false;
                    await Guard(() => OpenNotificationItem(captured));
                };
                listPanel.Children.Add(itemBtn);
            }

            if (filtered.Count > MaxVisible)
            {
                var more = Ui.Text($"Đang hiển thị {MaxVisible} / {filtered.Count:N0} thông báo ưu tiên nhất — bấm nút bên dưới để xem tất cả.", 11, Ui.Muted);
                more.TextWrapping = TextWrapping.Wrap;
                more.HorizontalAlignment = HorizontalAlignment.Center;
                more.Margin = new Thickness(8, 8, 8, 4);
                listPanel.Children.Add(more);
            }
        }

        var scroll = new ScrollViewer
        {
            Content = listPanel,
            MaxHeight = 360,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        root.Children.Add(scroll);
        return card;
    }

    async Task OpenNotificationItem(JsonObject alert)
    {
        var employeeId = alert["employeeId"]?.ToString() ?? "";
        var targetKind = alert["targetKind"]?.ToString();
        var recordId = alert["recordId"]?.ToString();
        if (employeeId.Length > 0)
        {
            await OpenProfile(employeeId, targetKind, recordId);
            return;
        }
        if (targetKind == "approvals")
        {
            await OpenBusinessWindow("approvals");
            return;
        }
        await GoToFilteredPage("dashboard", alert["category"]?.ToString() ?? "Tất cả", scrollToAlerts: true);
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
