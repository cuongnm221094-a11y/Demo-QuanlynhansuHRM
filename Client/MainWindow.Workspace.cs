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
            await Guard(() => GoToFilteredPage("dashboard", targetCat));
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
        await GoToFilteredPage("dashboard", alert["category"]?.ToString() ?? "Tất cả");
    }

    void RenderDashboard(JsonObject dashboard)
    {
        latestDashboard = dashboard;
        latestAlerts = rows.ToList();
        summary.Text = "Bảng điều hành nhân sự trực quan · Nhấp vào thẻ KPI hoặc nhắc việc để xử lý ngay.";
        cards.Visibility = Visibility.Visible;

        // Update top-bar notification bell badge
        UpdateNotificationBadge();

        var activeCount = SafeInt(dashboard["active"]);
        var probationCount = SafeInt(dashboard["probation"]);
        var expiringContracts = rows.Count(row => row["category"]?.ToString() == "Sắp hết hạn");
        var pendingApprovals = rows.Count(row => row["category"]?.ToString() == "Đề xuất chờ duyệt");
        var pendingLeaves = role != "viewer" ? SafeInt(dashboard["pendingLeaveCount"]) : 0;
        var pendingOt = role != "viewer" ? SafeInt(dashboard["pendingOvertimeCount"]) : 0;
        var pendingAdv = role != "viewer" ? SafeInt(dashboard["pendingAdvanceCount"]) : 0;
        var totalPending = pendingApprovals + pendingLeaves + pendingOt + pendingAdv;

        AddMetric(
            "Tổng nhân sự",
            employees.Count,
            $"Đang làm {activeCount:N0} · Thử việc {probationCount:N0}",
            "\uE716", "#2563EB", "#EBF3FF",
            () => GoToFilteredPage("employees"));

        AddMetric(
            "Hợp đồng sắp hết hạn",
            expiringContracts,
            expiringContracts > 0 ? "Cần theo dõi & gia hạn →" : "Đều đang trong hạn",
            "\uE8A5", "#D97706", "#FFFBEB",
            () => GoToFilteredPage("contracts", "Sắp hết hạn"));

        if (role != "viewer")
        {
            AddMetric(
                "Chờ phê duyệt",
                totalPending,
                $"Đề xuất {pendingApprovals} · Đơn từ {pendingLeaves + pendingOt + pendingAdv}",
                "\uE73E", "#7C3AED", "#F5F3FF",
                () => pendingApprovals > 0 ? GoToFilteredPage("dashboard", "Đề xuất chờ duyệt") : Load("approvals"));

            var payrollRaw = dashboard["totalPayroll"]?.ToString() ?? "0";
            var avgComp = SafeInt(dashboard["averageProfileCompleteness"]);
            AddMetric(
                "Quỹ lương hiện hành",
                avgComp,
                avgComp > 0 ? $"Hoàn thiện HS TB: {avgComp}%" : "Mở Bảng lương & Thuế →",
                "\uE8EF", "#059669", "#ECFDF5",
                () => Load("payroll"),
                displayText: FormatCompactMoney(payrollRaw));
        }
        else
        {
            AddMetric(
                "Đang thử việc",
                probationCount,
                "Xem danh sách thử việc →",
                "\uE7C1", "#7C3AED", "#F5F3FF",
                () => GoToFilteredPage("employees", "Thử việc"));

            var deptCount = (dashboard["departments"] as JsonArray)?.Count ?? 0;
            AddMetric(
                "Phòng ban",
                deptCount,
                "Mở sơ đồ tổ chức →",
                "\uE902", "#059669", "#ECFDF5",
                () => Load("organization"));
        }

        BuildAnalytics(dashboard);
        UpdateAnalyticsVisibility();
        var categories = rows.Select(row => row["category"]!.ToString());
        if (role != "viewer") categories = categories.Append("Đề xuất chờ duyệt");
        departmentFilter.ItemsSource = new[] { "Tất cả phòng ban" }
            .Concat(employees.Select(e => e["department"]?.ToString() ?? "").Where(x => x != "").Distinct().OrderBy(x => x));
        departmentFilter.SelectedIndex = 0;
        search.Text = "";
        filter.ItemsSource = new[] { "Tất cả" }.Concat(categories.Distinct());
        filter.SelectedIndex = 0;
        message.Text = "Chọn nút Mở hoặc nhấn Enter để đi tới đúng hồ sơ, hợp đồng hoặc đề xuất.";
    }

    void BuildAnalytics(JsonObject dashboard)
    {
        var host = new StackPanel();
        analytics.Child = host;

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

        // Clean MISA AMIS quick metrics pill strip
        var strip = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
        void Pill(string label, string value, string dotColor, string ink = Ui.Ink)
        {
            var box = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            box.Children.Add(new Ellipse { Width = 7, Height = 7, Fill = Ui.Brush(dotColor), Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center });
            box.Children.Add(Ui.Text(label + ": ", 11, Ui.Muted));
            box.Children.Add(Ui.Text(value, 11.5, ink, true));
            strip.Children.Add(new Border
            {
                Background = Brushes.White,
                BorderBrush = Ui.Brush("#E6EAF2"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(14),
                Padding = new Thickness(10, 4.5, 11, 4.5),
                Margin = new Thickness(0, 0, 7, 6),
                Child = box
            });
        }
        Pill("Đang làm", activeCount.ToString("N0"), "#2563EB", "#1D4ED8");
        Pill("Thử việc", probationCount.ToString("N0"), "#F59E0B", "#B45309");
        if (onLeaveCount > 0) Pill("Tạm nghỉ", onLeaveCount.ToString("N0"), "#64748B");
        Pill("Tuyển mới tháng", "+" + newHires.ToString("N0"), "#10B981", "#047857");
        Pill("Nghỉ việc tháng", "-" + leftThisMonth.ToString("N0") + $" ({turnover}%)", leftThisMonth > 0 ? "#EF4444" : "#94A3B8", leftThisMonth > 0 ? "#DC2626" : Ui.Muted);
        if (avgCompleteness > 0) Pill("Hoàn thiện HS TB", avgCompleteness + "%", avgCompleteness >= 80 ? "#10B981" : "#F59E0B");
        if (payrollRaw.Length > 0 && decimal.TryParse(payrollRaw, NumberStyles.Number, CultureInfo.InvariantCulture, out var payrollVal) && payrollVal > 0)
            Pill("Quỹ lương", Ui.FormatValue("currentSalary", payrollRaw) + " đ", "#2563EB", "#1D4ED8");
        if (employerCostRaw.Length > 0 && decimal.TryParse(employerCostRaw, NumberStyles.Number, CultureInfo.InvariantCulture, out var empCostVal) && empCostVal > 0)
            Pill("Tổng CP NS DN", Ui.FormatValue("employerTotalCost", employerCostRaw) + " đ", "#4F46E5", "#4338CA");
        if (activeCandidates > 0) Pill("Ứng viên", activeCandidates.ToString("N0"), "#7C3AED", "#6D28D9");
        if (unreturnedAssets > 0) Pill("Tài sản đang giao", unreturnedAssets.ToString("N0"), "#0F766E");
        if (pendingLeaves > 0) Pill("Phép chờ duyệt", pendingLeaves.ToString("N0"), "#F59E0B", "#B45309");
        if (pendingOt > 0) Pill("OT chờ duyệt", pendingOt.ToString("N0"), "#0284C7", "#0369A1");
        if (pendingAdvances > 0) Pill("Tạm ứng chờ duyệt", pendingAdvances.ToString("N0"), "#EA580C", "#C2410C");
        host.Children.Add(strip);

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.15, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.0, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.0, GridUnitType.Star) });
        host.Children.Add(grid);

        void RenderColorfulBars(StackPanel panel, List<(string Name, int Count)> items, int total)
        {
            for (var i = 0; i < items.Count; i++)
            {
                var (name, count) = items[i];
                var barColor = Ui.ChartPalette[i % Ui.ChartPalette.Length];
                var pct = total > 0 ? (int)Math.Round(count * 100.0 / total) : 0;

                var line = new Grid { Margin = new Thickness(0, 7, 0, 0) };
                line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(116) });
                line.ColumnDefinitions.Add(new ColumnDefinition());
                line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(54) });
                panel.Children.Add(line);

                var label = Ui.Text(name, 11.5, "#334155");
                label.TextTrimming = TextTrimming.CharacterEllipsis;
                label.ToolTip = name;
                line.Children.Add(label);

                var track = new Grid { Height = 8, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 8, 0) };
                Grid.SetColumn(track, 1);
                line.Children.Add(track);
                track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(1, count), GridUnitType.Star) });
                track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0, total - count), GridUnitType.Star) });
                var bg = new Border { Background = Ui.Brush("#EEF2F7"), CornerRadius = new CornerRadius(4) };
                Grid.SetColumnSpan(bg, 2);
                track.Children.Add(bg);
                if (count > 0) track.Children.Add(new Border { Background = Ui.Brush(barColor), CornerRadius = new CornerRadius(4) });

                var number = Ui.Text($"{count} ({pct}%)", 11, "#334155", true);
                number.HorizontalAlignment = HorizontalAlignment.Right;
                Grid.SetColumn(number, 2);
                line.Children.Add(number);
            }
        }

        void RenderSegmentedStructure(StackPanel panel, List<(string Name, int Count)> items, int total)
        {
            // Stacked segmented horizontal proportion bar
            var stacked = new Grid { Height = 10, Margin = new Thickness(0, 10, 0, 8) };
            for (var i = 0; i < items.Count; i++)
            {
                if (items[i].Count <= 0) continue;
                stacked.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(items[i].Count, GridUnitType.Star) });
                var seg = new Border
                {
                    Background = Ui.Brush(Ui.ChartPalette[i % Ui.ChartPalette.Length]),
                    CornerRadius = new CornerRadius(3),
                    Margin = new Thickness(i == 0 ? 0 : 2, 0, 0, 0),
                    ToolTip = $"{items[i].Name}: {items[i].Count} nhân sự"
                };
                Grid.SetColumn(seg, stacked.ColumnDefinitions.Count - 1);
                stacked.Children.Add(seg);
            }
            panel.Children.Add(stacked);

            for (var i = 0; i < items.Count; i++)
            {
                var (name, count) = items[i];
                var pct = total > 0 ? (int)Math.Round(count * 100.0 / total) : 0;
                var row = new DockPanel { Margin = new Thickness(0, 5, 0, 0) };
                var dot = new Ellipse { Width = 8, Height = 8, Fill = Ui.Brush(Ui.ChartPalette[i % Ui.ChartPalette.Length]), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
                DockPanel.SetDock(dot, Dock.Left);
                row.Children.Add(dot);
                var val = Ui.Text($"{count:N0} ({pct}%)", 11.5, Ui.Ink, true);
                DockPanel.SetDock(val, Dock.Right);
                row.Children.Add(val);
                var lbl = Ui.Text(name, 11.5, "#475569");
                lbl.TextTrimming = TextTrimming.CharacterEllipsis;
                row.Children.Add(lbl);
                panel.Children.Add(row);
            }
        }

        // Column 1: Department distribution
        var departments = new StackPanel();
        var departmentCard = Ui.Card(departments, new Thickness(16, 13, 16, 13));
        departmentCard.Margin = new Thickness(0, 0, 10, 0);
        grid.Children.Add(departmentCard);
        var deptHead = new DockPanel();
        departments.Children.Add(deptHead);
        var deptCountBadge = Ui.Badge($"{employees.Count:N0} NS", "#2563EB", "#EBF3FF");
        DockPanel.SetDock(deptCountBadge, Dock.Right);
        deptHead.Children.Add(deptCountBadge);
        deptHead.Children.Add(Ui.Text("Phân bổ theo phòng ban", 13.5, Ui.Ink, true));

        var deptList = (dashboard["departments"] as JsonArray)?.OfType<JsonObject>().ToList() ?? [];
        var deptTotal = deptList.Sum(x => SafeInt(x["count"]));
        var topDepts = deptList.Take(4).Select(x => (name: x["name"]?.ToString() ?? "", count: SafeInt(x["count"]))).ToList();
        if (deptList.Count > 4) topDepts.Add(("Phòng ban khác", deptList.Skip(4).Sum(x => SafeInt(x["count"]))));
        if (topDepts.Count > 0) RenderColorfulBars(departments, topDepts, Math.Max(1, deptTotal));
        else departments.Children.Add(new TextBlock { Text = "Thêm hồ sơ nhân sự để xem biểu đồ phân bổ.", FontSize = 12, Foreground = Ui.Brush(Ui.Muted), Margin = new Thickness(0, 16, 0, 6) });

        // Column 2: Seniority / Contract Segmented Structure
        var structure = new StackPanel();
        var structureCard = Ui.Card(structure, new Thickness(16, 13, 16, 13));
        structureCard.Margin = new Thickness(0, 0, 10, 0);
        Grid.SetColumn(structureCard, 1);
        grid.Children.Add(structureCard);

        var tenureList = (dashboard["tenureGroups"] as JsonArray)?.OfType<JsonObject>()
            .Select(x => (name: x["name"]?.ToString() ?? "", count: SafeInt(x["count"]))).ToList() ?? [];
        var tenureTotal = tenureList.Sum(x => x.count);
        if (tenureTotal > 0)
        {
            structure.Children.Add(Ui.Text("Cơ cấu thâm niên", 13.5, Ui.Ink, true));
            RenderSegmentedStructure(structure, tenureList, tenureTotal);
        }
        else
        {
            var contracts = (dashboard["contractTypes"] as JsonArray)?.OfType<JsonObject>()
                .Select(x => (name: x["name"]?.ToString() ?? "", count: SafeInt(x["count"]))).Take(4).ToList() ?? [];
            structure.Children.Add(Ui.Text("Cơ cấu hợp đồng", 13.5, Ui.Ink, true));
            if (contracts.Count > 0) RenderSegmentedStructure(structure, contracts, Math.Max(1, contracts.Sum(x => x.count)));
            else structure.Children.Add(new TextBlock { Text = "Khai báo ngày vào làm để xem cơ cấu thâm niên.", FontSize = 12, Foreground = Ui.Brush(Ui.Muted), Margin = new Thickness(0, 16, 0, 6), TextWrapping = TextWrapping.Wrap });
        }

        // Column 3: Birthdays this month (with colorful avatars) OR Priority focus
        var rightCol = new StackPanel();
        var rightCard = Ui.Card(rightCol, new Thickness(16, 13, 16, 13));
        Grid.SetColumn(rightCard, 2);
        grid.Children.Add(rightCard);

        var birthdays = (dashboard["birthdays"] as JsonArray)?.OfType<JsonObject>().ToList() ?? [];
        if (birthdays.Count > 0)
        {
            var bdayHead = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
            rightCol.Children.Add(bdayHead);
            var bdayBadge = Ui.Badge($"{birthdays.Count} nhân sự", "#EC4899", "#FDF2F8");
            DockPanel.SetDock(bdayBadge, Dock.Right);
            bdayHead.Children.Add(bdayBadge);
            bdayHead.Children.Add(Ui.Text("Sinh nhật tháng này", 13.5, Ui.Ink, true));

            foreach (var person in birthdays.Take(4))
            {
                var empId = person["employeeId"]?.ToString() ?? "";
                var personName = person["name"]?.ToString() ?? "";
                var row = new DockPanel();
                var av = Ui.Avatar(personName, 24);
                av.Margin = new Thickness(0, 0, 8, 0);
                DockPanel.SetDock(av, Dock.Left);
                row.Children.Add(av);
                var dayBadge = Ui.Badge(Ui.FormatValue("birthDate", person["birthDate"]?.ToString() ?? ""), "#2563EB", "#EBF3FF");
                DockPanel.SetDock(dayBadge, Dock.Right);
                row.Children.Add(dayBadge);
                var nameText = Ui.Text(personName, 11.5, Ui.Ink, true);
                nameText.TextTrimming = TextTrimming.CharacterEllipsis;
                row.Children.Add(nameText);

                var button = Button("", async () => await Guard(() => OpenProfile(empId)));
                button.Content = row;
                button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                button.Margin = new Thickness(0, 5, 0, 0);
                button.Padding = new Thickness(7, 3, 7, 3);
                button.MinHeight = 30;
                button.Background = Ui.Brush("#F8FAFC");
                button.BorderThickness = new Thickness(0);
                rightCol.Children.Add(button);
            }
        }
        else
        {
            rightCol.Children.Add(Ui.Text("Ưu tiên theo dõi", 13.5, Ui.Ink, true));
            var groups = rows.GroupBy(x => x["category"]!.ToString()).OrderByDescending(g => g.Count()).Take(3).ToArray();
            foreach (var group in groups)
            {
                var key = group.Key;
                var row = new DockPanel();
                var colors = Ui.StatusColors(key);
                var count = Ui.Badge(group.Count().ToString(), colors.ink, colors.fill);
                DockPanel.SetDock(count, Dock.Right);
                row.Children.Add(count);
                row.Children.Add(Ui.Text(key, 11.5, "#334155"));

                var button = Button("", () =>
                {
                    departmentFilter.SelectedIndex = 0;
                    filter.SelectedItem = key;
                    search.Clear();
                });
                button.Content = row;
                button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                button.Margin = new Thickness(0, 6, 0, 0);
                button.Padding = new Thickness(9, 4, 9, 4);
                button.MinHeight = 28;
                button.Background = Ui.Brush("#F8FAFC");
                button.BorderThickness = new Thickness(0);
                rightCol.Children.Add(button);
            }
            if (groups.Length == 0)
            {
                var okRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 16, 0, 6) };
                okRow.Children.Add(Ui.IconBadge("\uE73E", "#047857", "#ECFDF5", 28, 13, 8));
                var t = Ui.Text("Mọi nhắc việc đã được xử lý gọn gàng.", 12, "#047857", true);
                t.Margin = new Thickness(9, 0, 0, 0);
                okRow.Children.Add(t);
                rightCol.Children.Add(okRow);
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
