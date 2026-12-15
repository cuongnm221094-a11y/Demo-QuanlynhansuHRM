using System.Globalization;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;

namespace BaoLai.Client;

public partial class MainWindow
{
    string dashDeptMode = "headcount";
    string dashDonutMode = "status";
    string dashPeopleMode = "birthdays";

    void RenderDashboard(JsonObject dashboard)
    {
        latestDashboard = dashboard;
        latestAlerts = rows.ToList();
        cards.Children.Clear();
        var privileged = role != "viewer";
        var monthLabel = DateTime.Today.ToString("MM/yyyy", CultureInfo.InvariantCulture);
        summary.Text = $"Trung tâm điều hành nhân sự · Tháng {monthLabel} · Bấm thẻ KPI, biểu đồ hoặc tác vụ nhanh để xử lý ngay.";
        cards.Visibility = Visibility.Visible;

        // Update top-bar notification bell badge and quick-jump alerts button
        UpdateNotificationBadge();
        distributionButton.Content = rows.Count > 0 ? $"📋  Nhắc việc ({rows.Count:N0})" : "📋  Nhắc việc (0)";

        var activeCount = SafeInt(dashboard["active"]);
        var probationCount = SafeInt(dashboard["probation"]);
        var onLeaveCount = SafeInt(dashboard["onLeave"]);
        var workingCount = activeCount + probationCount + onLeaveCount;
        var displayHeadcount = workingCount > 0 ? workingCount : employees.Count;
        var newHires = SafeInt(dashboard["newHiresThisMonth"]);
        var leftThisMonth = SafeInt(dashboard["leftThisMonth"]);
        var expiringContracts = rows.Count(row => row["category"]?.ToString() == "Sắp hết hạn");
        var probationEnding = rows.Count(row => row["category"]?.ToString() == "Kết thúc thử việc");
        var pendingApprovals = rows.Count(row => row["category"]?.ToString() == "Đề xuất chờ duyệt");
        var pendingLeaves = privileged ? SafeInt(dashboard["pendingLeaveCount"]) : 0;
        var pendingOt = privileged ? SafeInt(dashboard["pendingOvertimeCount"]) : 0;
        var pendingAdv = privileged ? SafeInt(dashboard["pendingAdvanceCount"]) : 0;
        var totalPending = pendingApprovals + pendingLeaves + pendingOt + pendingAdv;

        // KPI 1: Workforce Headcount & Monthly Movement
        var hcNote = $"Đang làm {activeCount:N0} · Thử việc {probationCount:N0}";
        if (newHires > 0 || leftThisMonth > 0) hcNote += $" · +{newHires}/-{leftThisMonth} tháng";
        AddMetric(
            "Nhân sự đang làm việc",
            displayHeadcount,
            hcNote,
            "\uE716", "#2563EB", "#EBF3FF",
            () => GoToFilteredPage("employees"));

        if (privileged)
        {
            // KPI 2: Monthly Payroll & Total Employer Cost
            var payrollRaw = dashboard["totalPayroll"]?.ToString() ?? "0";
            var employerCostRaw = dashboard["totalEmployerCost"]?.ToString() ?? "0";
            var hasEmpCost = decimal.TryParse(employerCostRaw, NumberStyles.Number, CultureInfo.InvariantCulture, out var ecVal) && ecVal > 0m;
            AddMetric(
                "Quỹ lương hiện hành",
                0,
                hasEmpCost ? $"Tổng CP DN (gồm BH): {FormatCompactMoney(employerCostRaw)}" : "Mở Bảng lương & Kế toán →",
                "\uE8EF", "#059669", "#ECFDF5",
                () => Load("payroll"),
                displayText: FormatCompactMoney(payrollRaw));

            // KPI 3: Pending Approvals & Requests
            var pendingNote = totalPending > 0
                ? $"Đề xuất {pendingApprovals} · Phép {pendingLeaves} · OT {pendingOt} · TƯ {pendingAdv}"
                : "Không có hồ sơ chờ duyệt ✓";
            AddMetric(
                "Chờ phê duyệt & Đơn từ",
                totalPending,
                pendingNote,
                "\uE73E", totalPending > 0 ? "#7C3AED" : "#059669", totalPending > 0 ? "#F5F3FF" : "#ECFDF5",
                () =>
                {
                    if (pendingApprovals > 0 || totalPending == 0) return Load("approvals");
                    var targetCat = pendingLeaves > 0 ? "Đơn nghỉ phép chờ duyệt" : pendingOt > 0 ? "Tăng ca chờ duyệt" : "Tạm ứng chờ duyệt";
                    return GoToFilteredPage("dashboard", targetCat, scrollToAlerts: true);
                });
        }
        else
        {
            // Viewer KPI 2: Probation Count
            var probPct = workingCount > 0 ? (int)Math.Round(100.0 * probationCount / workingCount) : 0;
            AddMetric(
                "Đang thử việc",
                probationCount,
                workingCount > 0 ? $"Chiếm {probPct}% nhân sự đang làm →" : "Xem danh sách thử việc →",
                "\uE7C1", "#7C3AED", "#F5F3FF",
                () => GoToFilteredPage("employees", "Thử việc"));

            // Viewer KPI 3: Departments & Org Chart
            var deptCount = (dashboard["departments"] as JsonArray)?.Count ?? 0;
            AddMetric(
                "Phòng ban & Đơn vị",
                deptCount,
                "Mở Sơ đồ tổ chức trực quan →",
                "\uE902", "#059669", "#ECFDF5",
                () => Load("organization"));
        }

        // KPI 4: Alerts, Expiring Contracts & Risks
        var alertAccent = rows.Count > 0 ? (expiringContracts > 0 ? "#D97706" : "#DC2626") : "#059669";
        var alertTint = rows.Count > 0 ? (expiringContracts > 0 ? "#FFFBEB" : "#FEF2F2") : "#ECFDF5";
        var alertNote = expiringContracts > 0
            ? $"HĐ sắp hết hạn: {expiringContracts}" + (probationEnding > 0 ? $" · Hết TV: {probationEnding}" : " · Xem ngay ↓")
            : rows.Count > 0
                ? "Bấm xem danh sách cần xử lý ↓"
                : "Mọi chỉ tiêu đều ổn định ✓";
        AddMetric(
            "Cảnh báo & Nhắc việc",
            rows.Count,
            alertNote,
            "\uEA8F", alertAccent, alertTint,
            () =>
            {
                ScrollDashboardToAlerts();
                return Task.CompletedTask;
            });

        BuildExecutiveDashboard(dashboard);
        UpdateAnalyticsVisibility();

        var categories = rows.Select(row => row["category"]!.ToString());
        if (privileged) categories = categories.Append("Đề xuất chờ duyệt");
        departmentFilter.ItemsSource = new[] { "Tất cả phòng ban" }
            .Concat(employees.Select(e => e["department"]?.ToString() ?? "").Where(x => x != "").Distinct().OrderBy(x => x));
        departmentFilter.SelectedIndex = 0;
        search.Text = "";
        filter.ItemsSource = new[] { "Tất cả" }.Concat(categories.Distinct());
        filter.SelectedIndex = 0;
        message.Text = "Nhấp đúp, chọn Mở hoặc nhấn Enter để đi tới đúng hồ sơ, hợp đồng hoặc đề xuất cần xử lý.";
    }

    void BuildExecutiveDashboard(JsonObject dashboard)
    {
        var privileged = role != "viewer";
        if (!privileged && dashDeptMode == "payroll") dashDeptMode = "headcount";

        var host = new StackPanel();
        analytics.Child = host;

        // 1. Executive Quick Command Center (distinct from Employees list)
        host.Children.Add(BuildQuickCommandCenter(dashboard, privileged));

        // 2. Primary Interactive Visual Charts Row (Department/Payroll Bar Chart + Vector Donut Chart)
        var chartsRow = new Grid { Margin = new Thickness(0, 0, 0, 12) };
        chartsRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.22, GridUnitType.Star) });
        chartsRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.0, GridUnitType.Star) });
        host.Children.Add(chartsRow);

        var deptHost = new Border { Margin = new Thickness(0, 0, 10, 0) };
        deptHost.Child = BuildDepartmentAnalyticsCard(dashboard, privileged, deptHost);
        chartsRow.Children.Add(deptHost);

        var donutHost = new Border();
        Grid.SetColumn(donutHost, 1);
        donutHost.Child = BuildDonutStructureCard(dashboard, donutHost);
        chartsRow.Children.Add(donutHost);

        // 3. Operational Intelligence Row (3 cards for privileged, 2 cards for viewer)
        var insightsRow = new Grid { Margin = new Thickness(0, 0, 0, 12) };
        if (privileged)
        {
            insightsRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            insightsRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            insightsRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var funnelCard = BuildRecruitmentAndMovementCard(dashboard);
            funnelCard.Margin = new Thickness(0, 0, 10, 0);
            insightsRow.Children.Add(funnelCard);

            var healthCard = BuildProfileHealthCard(dashboard);
            healthCard.Margin = new Thickness(0, 0, 10, 0);
            Grid.SetColumn(healthCard, 1);
            insightsRow.Children.Add(healthCard);

            var peopleHost = new Border();
            Grid.SetColumn(peopleHost, 2);
            peopleHost.Child = BuildPeopleSpotlightCard(dashboard, peopleHost);
            insightsRow.Children.Add(peopleHost);
        }
        else
        {
            insightsRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            insightsRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var focusCard = BuildViewerOverviewCard(dashboard);
            focusCard.Margin = new Thickness(0, 0, 10, 0);
            insightsRow.Children.Add(focusCard);

            var peopleHost = new Border();
            Grid.SetColumn(peopleHost, 1);
            peopleHost.Child = BuildPeopleSpotlightCard(dashboard, peopleHost);
            insightsRow.Children.Add(peopleHost);
        }
        host.Children.Add(insightsRow);

        // 4. Interactive Priority Alert Filter Chips (right above the embedded Action Queue)
        if (rows.Count > 0)
            host.Children.Add(BuildDashboardAlertChips());

        UpdateAnalyticsVisibility();
    }

    Border BuildQuickCommandCenter(JsonObject dashboard, bool privileged)
    {
        var panel = new StackPanel();
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        panel.Children.Add(head);

        var periodPill = Ui.Badge($"Kỳ {DateTime.Today:MM/yyyy} · {employees.Count:N0} hồ sơ", "#1D4ED8", "#EFF6FF");
        DockPanel.SetDock(periodPill, Dock.Right);
        head.Children.Add(periodPill);
        head.Children.Add(Ui.Text("Trung tâm nghiệp vụ nhanh", 13.5, Ui.Ink, true));

        var deptCount = (dashboard["departments"] as JsonArray)?.Count ?? 0;
        var activeCandidates = privileged ? SafeInt(dashboard["activeCandidatesCount"]) : 0;
        var pendingApprovals = rows.Count(r => r["category"]?.ToString() == "Đề xuất chờ duyệt");
        var pendingTotal = privileged
            ? pendingApprovals + SafeInt(dashboard["pendingLeaveCount"]) + SafeInt(dashboard["pendingOvertimeCount"]) + SafeInt(dashboard["pendingAdvanceCount"])
            : 0;

        var tilesGrid = new UniformGrid { Columns = privileged ? 7 : 4, Margin = new Thickness(0, 0, -8, 0) };
        panel.Children.Add(tilesGrid);

        void AddTile(string title, string sub, string glyph, string color, string tint, Func<Task> action)
        {
            var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            var icon = Ui.IconBadge(glyph, color, tint, 34, 15, 9);
            icon.HorizontalAlignment = HorizontalAlignment.Center;
            stack.Children.Add(icon);

            var t = Ui.Text(title, 11.8, Ui.Ink, true);
            t.HorizontalAlignment = HorizontalAlignment.Center;
            t.TextTrimming = TextTrimming.CharacterEllipsis;
            t.Margin = new Thickness(0, 6, 0, 1);
            stack.Children.Add(t);

            var s = Ui.Text(sub, 10.2, Ui.Muted);
            s.HorizontalAlignment = HorizontalAlignment.Center;
            s.TextTrimming = TextTrimming.CharacterEllipsis;
            stack.Children.Add(s);

            var btn = Button("", async () => await Guard(action));
            btn.Content = stack;
            btn.Background = Ui.Brush("#F8FAFC");
            btn.BorderBrush = Ui.Brush("#E2E8F0");
            btn.Padding = new Thickness(6, 9, 6, 9);
            btn.Margin = new Thickness(0, 0, 8, 0);
            btn.MinHeight = 76;
            btn.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            btn.ToolTip = $"{title} — {sub}";
            tilesGrid.Children.Add(btn);
        }

        if (privileged)
        {
            AddTile("Chấm công", $"Kỳ {DateTime.Today:MM/yyyy}", "\uE787", "#0284C7", "#E0F2FE", () => Load("attendance"));
            AddTile("Bảng lương", "Lương & Kế toán", "\uE8EF", "#059669", "#DCFCE7", () => Load("payroll"));
            AddTile("Phê duyệt", pendingTotal > 0 ? $"{pendingTotal} chờ xử lý" : "Đã xử lý gọn", "\uE73E", "#7C3AED", "#EDE9FE", () => Load("approvals"));
            AddTile("Tuyển dụng", activeCandidates > 0 ? $"{activeCandidates} ứng viên" : "Phễu tuyển dụng", "\uE77B", "#D97706", "#FEF3C7", () => Load("candidates"));
            AddTile("Sơ đồ tổ chức", $"{deptCount} phòng ban", "\uE902", "#0D9488", "#CCFBF1", () => Load("organization"));
            AddTile("Trợ lý AI", "Phân tích HRM", "\uE8BD", "#2563EB", "#DBEAFE", OpenAiAssistant);
            AddTile("Tiếp nhận NV", "+ Tạo hồ sơ mới", "\uE8FA", "#DC2626", "#FEE2E2", async () => { await Load("employees"); await Edit(null); });
        }
        else
        {
            AddTile("Hồ sơ nhân sự", $"{employees.Count:N0} nhân sự", "\uE716", "#2563EB", "#DBEAFE", () => Load("employees"));
            AddTile("Sơ đồ tổ chức", $"{deptCount} phòng ban", "\uE902", "#0D9488", "#CCFBF1", () => Load("organization"));
            AddTile("Hợp đồng LĐ", "Tra cứu hiệu lực", "\uE8A5", "#D97706", "#FEF3C7", () => Load("contracts"));
            AddTile("Trợ lý AI", "Hỏi đáp nhanh", "\uE8BD", "#7C3AED", "#EDE9FE", OpenAiAssistant);
        }

        var card = Ui.Card(panel, new Thickness(16, 13, 16, 13));
        card.Margin = new Thickness(0, 0, 0, 12);
        return card;
    }

    Border BuildDepartmentAnalyticsCard(JsonObject dashboard, bool privileged, Border hostContainer)
    {
        var panel = new StackPanel();

        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        panel.Children.Add(head);

        if (privileged)
        {
            var toggleBar = BuildSegmentedSwitch(
                [("headcount", "Nhân sự"), ("payroll", "Quỹ lương")],
                dashDeptMode,
                mode =>
                {
                    dashDeptMode = mode;
                    hostContainer.Child = BuildDepartmentAnalyticsCard(dashboard, privileged, hostContainer);
                });
            DockPanel.SetDock(toggleBar, Dock.Right);
            head.Children.Add(toggleBar);
        }
        else
        {
            var badge = Ui.Badge($"{employees.Count:N0} NS", "#2563EB", "#EBF3FF");
            DockPanel.SetDock(badge, Dock.Right);
            head.Children.Add(badge);
        }

        var titleStack = new StackPanel();
        titleStack.Children.Add(Ui.Text(
            dashDeptMode == "payroll" ? "Quỹ lương theo phòng ban" : "Phân bổ nhân sự theo phòng ban",
            13.5, Ui.Ink, true));
        titleStack.Children.Add(Ui.Text("Bấm vào từng phòng ban để lọc thẳng danh sách nhân sự", 10.5, Ui.Muted));
        head.Children.Add(titleStack);

        if (dashDeptMode == "payroll" && privileged)
        {
            var payList = (dashboard["payrollByDepartment"] as JsonArray)?.OfType<JsonObject>()
                .Select(x => (
                    Name: x["name"]?.ToString() ?? "Chưa phân phòng ban",
                    Amount: decimal.TryParse(x["amount"]?.ToString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var v) ? v : 0m))
                .Where(x => x.Amount > 0m)
                .ToList() ?? [];

            var totalPay = payList.Sum(x => x.Amount);
            if (payList.Count == 0)
            {
                panel.Children.Add(EmptyChartHint("Chưa có dữ liệu lương hiện hành theo phòng ban."));
            }
            else
            {
                var shown = payList.Take(6).ToList();
                if (payList.Count > 6) shown.Add(("Phòng ban khác", payList.Skip(6).Sum(x => x.Amount)));
                var maxVal = Math.Max(1m, shown.Max(x => x.Amount));

                for (var i = 0; i < shown.Count; i++)
                {
                    var (deptName, amount) = shown[i];
                    var pct = totalPay > 0m ? (int)Math.Round(amount * 100m / totalPay) : 0;
                    var color = Ui.ChartPalette[i % Ui.ChartPalette.Length];
                    var canDrill = deptName != "Phòng ban khác" && deptName != "Chưa phân phòng ban";
                    panel.Children.Add(BuildInteractiveBarRow(
                        deptName,
                        (double)(amount / maxVal),
                        $"{FormatCompactMoney(amount.ToString(CultureInfo.InvariantCulture))} ({pct}%)",
                        color,
                        canDrill ? () => GoToFilteredPage("employees", "Tất cả", deptName) : null));
                }

                var employerCostRaw = dashboard["totalEmployerCost"]?.ToString() ?? "";
                var footer = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
                footer.Children.Add(Ui.Text(
                    $"Tổng quỹ lương: {Ui.FormatValue("currentSalary", totalPay.ToString(CultureInfo.InvariantCulture))} đ" +
                    (decimal.TryParse(employerCostRaw, NumberStyles.Number, CultureInfo.InvariantCulture, out var ec) && ec > 0m
                        ? $"  ·  Chi phí DN (+21,5% BH): {FormatCompactMoney(employerCostRaw)}"
                        : ""),
                    10.8, "#047857", true));
                panel.Children.Add(footer);
            }
        }
        else
        {
            var deptList = (dashboard["departments"] as JsonArray)?.OfType<JsonObject>()
                .Select(x => (Name: x["name"]?.ToString() ?? "Chưa phân phòng ban", Count: SafeInt(x["count"])))
                .Where(x => x.Count > 0)
                .ToList() ?? [];
            var total = deptList.Sum(x => x.Count);
            if (deptList.Count == 0)
            {
                panel.Children.Add(EmptyChartHint("Thêm hồ sơ nhân sự để xem biểu đồ phân bổ phòng ban."));
            }
            else
            {
                var shown = deptList.Take(6).ToList();
                if (deptList.Count > 6) shown.Add(("Phòng ban khác", deptList.Skip(6).Sum(x => x.Count)));
                var maxCount = Math.Max(1, shown.Max(x => x.Count));

                for (var i = 0; i < shown.Count; i++)
                {
                    var (deptName, count) = shown[i];
                    var pct = total > 0 ? (int)Math.Round(count * 100.0 / total) : 0;
                    var color = Ui.ChartPalette[i % Ui.ChartPalette.Length];
                    var canDrill = deptName != "Phòng ban khác" && deptName != "Chưa phân phòng ban";
                    panel.Children.Add(BuildInteractiveBarRow(
                        deptName,
                        (double)count / maxCount,
                        $"{count:N0} NS ({pct}%)",
                        color,
                        canDrill ? () => GoToFilteredPage("employees", "Tất cả", deptName) : null));
                }

                var summaryFoot = Ui.Text(
                    $"Tổng {deptList.Count:N0} phòng ban hoạt động · {total:N0} nhân sự đang làm việc",
                    10.8, Ui.Muted);
                summaryFoot.Margin = new Thickness(0, 10, 0, 0);
                panel.Children.Add(summaryFoot);
            }
        }

        return Ui.Card(panel, new Thickness(16, 14, 16, 14));
    }

    Border BuildDonutStructureCard(JsonObject dashboard, Border hostContainer)
    {
        var panel = new StackPanel();
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        panel.Children.Add(head);

        var toggleBar = BuildSegmentedSwitch(
            [("status", "Trạng thái"), ("tenure", "Thâm niên"), ("contracts", "Hợp đồng"), ("gender", "Giới tính")],
            dashDonutMode,
            mode =>
            {
                dashDonutMode = mode;
                hostContainer.Child = BuildDonutStructureCard(dashboard, hostContainer);
            });
        DockPanel.SetDock(toggleBar, Dock.Right);
        head.Children.Add(toggleBar);
        head.Children.Add(Ui.Text("Cơ cấu nhân lực", 13.5, Ui.Ink, true));

        List<(string Name, int Count, string Color, string? FilterStatus)> slices = dashDonutMode switch
        {
            "tenure" => BuildListSlices(dashboard["tenureGroups"], ["#2563EB", "#10B981", "#8B5CF6", "#F59E0B"]),
            "contracts" => BuildListSlices(dashboard["contractTypes"], Ui.ChartPalette, maxItems: 5),
            "gender" => BuildListSlices(dashboard["genderBreakdown"], ["#2563EB", "#EC4899", "#8B5CF6", "#94A3B8"]),
            _ => BuildStatusSlices(dashboard)
        };

        var total = slices.Sum(x => x.Count);
        var centerCaption = dashDonutMode switch
        {
            "tenure" => "Có thâm niên",
            "contracts" => "Hồ sơ đang làm",
            "gender" => "Đang làm việc",
            _ => "Tổng nhân sự"
        };

        var body = new Grid { Margin = new Thickness(0, 4, 0, 0) };
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(148) });
        body.ColumnDefinitions.Add(new ColumnDefinition());
        panel.Children.Add(body);

        var donut = BuildDonutChart(slices.Select(s => (s.Name, s.Count, s.Color)).ToList(), total, centerCaption);
        donut.VerticalAlignment = VerticalAlignment.Center;
        body.Children.Add(donut);

        var legend = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
        Grid.SetColumn(legend, 1);
        body.Children.Add(legend);

        if (total == 0)
        {
            legend.Children.Add(EmptyChartHint("Chưa có dữ liệu cho góc nhìn này."));
        }
        else
        {
            foreach (var slice in slices)
            {
                if (slice.Count <= 0) continue;
                var pct = (int)Math.Round(slice.Count * 100.0 / total);
                var row = new DockPanel();
                var dot = new Ellipse
                {
                    Width = 8,
                    Height = 8,
                    Fill = Ui.Brush(slice.Color),
                    Margin = new Thickness(0, 0, 8, 0),
                    VerticalAlignment = VerticalAlignment.Center
                };
                DockPanel.SetDock(dot, Dock.Left);
                row.Children.Add(dot);

                var val = Ui.Text($"{slice.Count:N0} ({pct}%)", 11.5, Ui.Ink, true);
                DockPanel.SetDock(val, Dock.Right);
                row.Children.Add(val);

                var lbl = Ui.Text(slice.Name, 11.5, "#334155");
                lbl.TextTrimming = TextTrimming.CharacterEllipsis;
                lbl.Margin = new Thickness(0, 0, 6, 0);
                row.Children.Add(lbl);

                if (!string.IsNullOrEmpty(slice.FilterStatus))
                {
                    var st = slice.FilterStatus;
                    var btn = Button("", async () => await Guard(() => GoToFilteredPage("employees", st)));
                    btn.Content = row;
                    btn.Background = Brushes.Transparent;
                    btn.BorderThickness = new Thickness(0);
                    btn.Padding = new Thickness(5, 4, 5, 4);
                    btn.Margin = new Thickness(0, 1, 0, 1);
                    btn.MinHeight = 26;
                    btn.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                    btn.ToolTip = $"Bấm xem danh sách {slice.Name}";
                    legend.Children.Add(btn);
                }
                else
                {
                    row.Margin = new Thickness(5, 5, 5, 5);
                    legend.Children.Add(row);
                }
            }
        }

        return Ui.Card(panel, new Thickness(16, 14, 16, 14));
    }

    static List<(string Name, int Count, string Color, string? FilterStatus)> BuildStatusSlices(JsonObject dashboard)
    {
        var list = new List<(string, int, string, string?)>();
        var active = SafeInt(dashboard["active"]);
        var probation = SafeInt(dashboard["probation"]);
        var onLeave = SafeInt(dashboard["onLeave"]);
        var left = SafeInt(dashboard["left"]);
        if (active > 0) list.Add(("Đang làm", active, "#2563EB", "Đang làm"));
        if (probation > 0) list.Add(("Thử việc", probation, "#F59E0B", "Thử việc"));
        if (onLeave > 0) list.Add(("Tạm nghỉ", onLeave, "#8B5CF6", "Tạm nghỉ"));
        if (left > 0) list.Add(("Đã nghỉ", left, "#94A3B8", "Đã nghỉ"));
        return list;
    }

    static List<(string Name, int Count, string Color, string? FilterStatus)> BuildListSlices(JsonNode? arrayNode, string[] palette, int maxItems = 6)
    {
        var items = (arrayNode as JsonArray)?.OfType<JsonObject>()
            .Select(x => (Name: x["name"]?.ToString() ?? "", Count: SafeInt(x["count"])))
            .Where(x => x.Count > 0)
            .ToList() ?? [];
        if (items.Count > maxItems)
        {
            var extra = items.Skip(maxItems - 1).Sum(x => x.Count);
            items = items.Take(maxItems - 1).ToList();
            items.Add(("Khác", extra));
        }
        return items.Select((x, i) => (x.Name, x.Count, palette[i % palette.Length], (string?)null)).ToList();
    }

    static FrameworkElement BuildDonutChart(List<(string Name, int Count, string Color)> slices, int total, string centerCaption)
    {
        const double size = 140;
        const double cx = size / 2;
        const double cy = size / 2;
        const double rOut = 64;
        const double rIn = 42;

        var host = new Grid { Width = size, Height = size };
        var canvas = new Canvas { Width = size, Height = size };
        host.Children.Add(canvas);

        var nonZero = slices.Where(s => s.Count > 0).ToList();
        if (total <= 0 || nonZero.Count == 0)
        {
            var ring = new Ellipse
            {
                Width = rOut * 2,
                Height = rOut * 2,
                Stroke = Ui.Brush("#E2E8F0"),
                StrokeThickness = rOut - rIn
            };
            Canvas.SetLeft(ring, cx - rOut);
            Canvas.SetTop(ring, cy - rOut);
            canvas.Children.Add(ring);
        }
        else if (nonZero.Count == 1)
        {
            var only = nonZero[0];
            var ring = new Ellipse
            {
                Width = rOut * 2,
                Height = rOut * 2,
                Stroke = Ui.Brush(only.Color),
                StrokeThickness = rOut - rIn,
                ToolTip = $"{only.Name}: {only.Count:N0} (100%)"
            };
            Canvas.SetLeft(ring, cx - rOut);
            Canvas.SetTop(ring, cy - rOut);
            canvas.Children.Add(ring);
        }
        else
        {
            double angle = -90.0;
            const double gapDeg = 1.6;
            foreach (var slice in nonZero)
            {
                var rawSweep = 360.0 * slice.Count / total;
                var sweep = Math.Max(2.0, rawSweep - gapDeg);
                var startRad = angle * Math.PI / 180.0;
                var endRad = (angle + sweep) * Math.PI / 180.0;

                var p1 = new Point(cx + rOut * Math.Cos(startRad), cy + rOut * Math.Sin(startRad));
                var p2 = new Point(cx + rOut * Math.Cos(endRad), cy + rOut * Math.Sin(endRad));
                var p3 = new Point(cx + rIn * Math.Cos(endRad), cy + rIn * Math.Sin(endRad));
                var p4 = new Point(cx + rIn * Math.Cos(startRad), cy + rIn * Math.Sin(startRad));

                var fig = new PathFigure { StartPoint = p1, IsClosed = true, IsFilled = true };
                fig.Segments.Add(new ArcSegment(p2, new Size(rOut, rOut), 0, sweep > 180, SweepDirection.Clockwise, true));
                fig.Segments.Add(new LineSegment(p3, true));
                fig.Segments.Add(new ArcSegment(p4, new Size(rIn, rIn), 0, sweep > 180, SweepDirection.Counterclockwise, true));

                var geo = new PathGeometry();
                geo.Figures.Add(fig);
                var pct = (int)Math.Round(slice.Count * 100.0 / total);
                var path = new Path
                {
                    Data = geo,
                    Fill = Ui.Brush(slice.Color),
                    ToolTip = $"{slice.Name}: {slice.Count:N0} ({pct}%)"
                };
                canvas.Children.Add(path);
                angle += rawSweep;
            }
        }

        var centerStack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var bigNum = Ui.Text(total.ToString("N0"), 21, Ui.Ink, true);
        bigNum.HorizontalAlignment = HorizontalAlignment.Center;
        centerStack.Children.Add(bigNum);
        var cap = Ui.Text(centerCaption, 9.5, Ui.Muted);
        cap.HorizontalAlignment = HorizontalAlignment.Center;
        centerStack.Children.Add(cap);
        host.Children.Add(centerStack);

        return host;
    }

    Border BuildRecruitmentAndMovementCard(JsonObject dashboard)
    {
        var panel = new StackPanel();
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        panel.Children.Add(head);

        var openBtn = Button("Tuyển dụng ›", async () => await Guard(() => Load("candidates")));
        openBtn.Background = Ui.Brush("#EFF6FF");
        openBtn.Foreground = Ui.Brush("#1D4ED8");
        openBtn.BorderThickness = new Thickness(0);
        openBtn.FontSize = 11;
        openBtn.FontWeight = FontWeights.SemiBold;
        openBtn.Padding = new Thickness(8, 3, 8, 3);
        openBtn.MinHeight = 24;
        openBtn.Margin = new Thickness(0);
        DockPanel.SetDock(openBtn, Dock.Right);
        head.Children.Add(openBtn);
        head.Children.Add(Ui.Text("Tuyển dụng & Biến động tháng", 13.5, Ui.Ink, true));

        // 3 Mini KPI Tiles: New Hires / Left / Turnover Rate
        var newHires = SafeInt(dashboard["newHiresThisMonth"]);
        var leftMonth = SafeInt(dashboard["leftThisMonth"]);
        var turnover = dashboard["turnoverRate"]?.ToString() ?? "0";
        var assetsOut = SafeInt(dashboard["unreturnedAssetsTotal"]);

        var miniGrid = new UniformGrid { Columns = 3, Margin = new Thickness(0, 0, -6, 10) };
        void MiniBox(string label, string val, string ink, string fill)
        {
            var s = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            var v = Ui.Text(val, 15.5, ink, true);
            v.HorizontalAlignment = HorizontalAlignment.Center;
            s.Children.Add(v);
            var l = Ui.Text(label, 10, Ui.Muted);
            l.HorizontalAlignment = HorizontalAlignment.Center;
            s.Children.Add(l);
            miniGrid.Children.Add(new Border
            {
                Background = Ui.Brush(fill),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(6, 7, 6, 7),
                Margin = new Thickness(0, 0, 6, 0),
                Child = s
            });
        }
        MiniBox("Tuyển mới", "+" + newHires.ToString("N0"), "#047857", "#ECFDF5");
        MiniBox("Nghỉ việc", "-" + leftMonth.ToString("N0"), leftMonth > 0 ? "#DC2626" : "#64748B", leftMonth > 0 ? "#FEF2F2" : "#F8FAFC");
        MiniBox("Biến động", turnover + "%", "#1D4ED8", "#EFF6FF");
        panel.Children.Add(miniGrid);

        // Candidate Funnel bars ordered along hiring pipeline
        var stageOrder = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            ["Mới ứng tuyển"] = 0, ["Sàng lọc"] = 1, ["Phỏng vấn"] = 2,
            ["Đề nghị nhận việc"] = 3, ["Đã nhận việc"] = 4, ["Không đạt"] = 5, ["Ứng viên từ chối"] = 6
        };
        var funnel = (dashboard["candidateFunnel"] as JsonArray)?.OfType<JsonObject>()
            .Select(x => (Name: x["name"]?.ToString() ?? "Mới ứng tuyển", Count: SafeInt(x["count"])))
            .Where(x => x.Count > 0)
            .OrderBy(x => stageOrder.GetValueOrDefault(x.Name, 99))
            .Take(5)
            .ToList() ?? [];

        if (funnel.Count == 0)
        {
            panel.Children.Add(EmptyChartHint("Chưa có ứng viên trong phễu tuyển dụng."));
        }
        else
        {
            var maxStage = Math.Max(1, funnel.Max(x => x.Count));
            var funnelColors = new[] { "#2563EB", "#6366F1", "#8B5CF6", "#D97706", "#10B981" };
            for (var i = 0; i < funnel.Count; i++)
            {
                var (stageName, count) = funnel[i];
                panel.Children.Add(BuildInteractiveBarRow(
                    stageName,
                    (double)count / maxStage,
                    $"{count:N0} UV",
                    funnelColors[i % funnelColors.Length],
                    () => GoToFilteredPage("candidates", stageName),
                    labelWidth: 108,
                    valueWidth: 48));
            }
        }

        // Asset accountability footer button
        var assetRow = new DockPanel();
        var assetVal = Ui.Badge($"{assetsOut:N0} đang giao", "#0F766E", "#F0FDFA");
        DockPanel.SetDock(assetVal, Dock.Right);
        assetRow.Children.Add(assetVal);
        assetRow.Children.Add(Ui.Text("Tài sản cấp phát cho nhân sự", 11, "#334155"));
        var assetBtn = Button("", async () => await Guard(() => Load("assets")));
        assetBtn.Content = assetRow;
        assetBtn.Background = Ui.Brush("#F8FAFC");
        assetBtn.BorderBrush = Ui.Brush("#E2E8F0");
        assetBtn.Padding = new Thickness(9, 5, 9, 5);
        assetBtn.Margin = new Thickness(0, 10, 0, 0);
        assetBtn.MinHeight = 30;
        assetBtn.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        panel.Children.Add(assetBtn);

        return Ui.Card(panel, new Thickness(16, 14, 16, 14));
    }

    Border BuildProfileHealthCard(JsonObject dashboard)
    {
        var panel = new StackPanel();
        var avg = SafeInt(dashboard["averageProfileCompleteness"]);
        var (gradeText, gradeInk, gradeFill) = avg >= 90
            ? ("Xuất sắc", "#047857", "#ECFDF5")
            : avg >= 75
                ? ("Khá tốt", "#1D4ED8", "#EFF6FF")
                : ("Cần bổ sung", "#B45309", "#FFFBEB");

        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        panel.Children.Add(head);
        var badge = Ui.Badge($"{avg}% · {gradeText}", gradeInk, gradeFill);
        DockPanel.SetDock(badge, Dock.Right);
        head.Children.Add(badge);
        head.Children.Add(Ui.Text("Sức khỏe hồ sơ nhân sự", 13.5, Ui.Ink, true));

        // Visual progress bar for overall profile health
        var barGrid = new Grid { Height = 8, Margin = new Thickness(0, 2, 0, 10) };
        var fillPct = Math.Clamp(avg, 0, 100);
        barGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(1, fillPct), GridUnitType.Star) });
        barGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0, 100 - fillPct), GridUnitType.Star) });
        var trackBg = new Border { Background = Ui.Brush("#EEF2F7"), CornerRadius = new CornerRadius(4) };
        Grid.SetColumnSpan(trackBg, 2);
        barGrid.Children.Add(trackBg);
        if (fillPct > 0)
            barGrid.Children.Add(new Border { Background = Ui.Brush(gradeInk), CornerRadius = new CornerRadius(4) });
        panel.Children.Add(barGrid);

        // Top 4 working employees needing profile completion (computed client-side from already loaded employees)
        var incomplete = employees
            .Where(e => e["status"]?.ToString() != "Đã nghỉ" && e["profileCompleteness"] != null)
            .Select(e => (
                Id: e["id"]?.ToString() ?? "",
                Name: e["name"]?.ToString() ?? "",
                Dept: e["department"]?.ToString() ?? "",
                Score: SafeInt(e["profileCompleteness"]),
                Missing: e["missingSummary"]?.ToString() ?? ""))
            .Where(x => x.Id.Length > 0 && x.Score < 100)
            .OrderBy(x => x.Score)
            .ThenBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase)
            .Take(4)
            .ToList();

        if (incomplete.Count == 0)
        {
            var ok = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 14, 0, 6) };
            ok.Children.Add(Ui.IconBadge("\uE73E", "#047857", "#ECFDF5", 28, 13, 8));
            var txt = Ui.Text(employees.Count > 0 ? "100% hồ sơ đang làm đã đầy đủ thông tin chuẩn." : "Chưa có hồ sơ nhân sự để đánh giá.", 11.5, "#047857", true);
            txt.TextWrapping = TextWrapping.Wrap;
            txt.Margin = new Thickness(9, 0, 0, 0);
            ok.Children.Add(txt);
            panel.Children.Add(ok);
        }
        else
        {
            var sub = Ui.Text("Ưu tiên bổ sung hồ sơ còn thiếu thông tin:", 10.5, Ui.Muted);
            sub.Margin = new Thickness(0, 0, 0, 5);
            panel.Children.Add(sub);

            foreach (var item in incomplete)
            {
                var row = new DockPanel();
                var scoreColor = item.Score < 60 ? "#DC2626" : "#B45309";
                var scoreFill = item.Score < 60 ? "#FEF2F2" : "#FFFBEB";
                var pctPill = Ui.Badge($"{item.Score}%", scoreColor, scoreFill);
                pctPill.VerticalAlignment = VerticalAlignment.Center;
                DockPanel.SetDock(pctPill, Dock.Right);
                row.Children.Add(pctPill);

                var info = new StackPanel { Margin = new Thickness(0, 0, 8, 0) };
                var nm = Ui.Text(item.Name, 11.5, Ui.Ink, true);
                nm.TextTrimming = TextTrimming.CharacterEllipsis;
                info.Children.Add(nm);
                var miss = Ui.Text(string.IsNullOrWhiteSpace(item.Missing) ? item.Dept : "Thiếu: " + item.Missing, 10, Ui.Muted);
                miss.TextTrimming = TextTrimming.CharacterEllipsis;
                info.Children.Add(miss);
                row.Children.Add(info);

                var targetId = item.Id;
                var btn = Button("", async () => await Guard(() => OpenProfile(targetId)));
                btn.Content = row;
                btn.Background = Ui.Brush("#F8FAFC");
                btn.BorderThickness = new Thickness(0);
                btn.Padding = new Thickness(8, 5, 8, 5);
                btn.Margin = new Thickness(0, 0, 0, 4);
                btn.MinHeight = 36;
                btn.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                btn.ToolTip = $"Mở hồ sơ {item.Name} để bổ sung thông tin";
                panel.Children.Add(btn);
            }
        }

        return Ui.Card(panel, new Thickness(16, 14, 16, 14));
    }

    Border BuildViewerOverviewCard(JsonObject dashboard)
    {
        var panel = new StackPanel();
        panel.Children.Add(Ui.Text("Tình hình nhân sự & Hợp đồng", 13.5, Ui.Ink, true));
        var sub = Ui.Text("Tổng hợp thông tin công khai theo phân quyền Chỉ xem", 10.5, Ui.Muted);
        sub.Margin = new Thickness(0, 2, 0, 10);
        panel.Children.Add(sub);

        var contracts = (dashboard["contractTypes"] as JsonArray)?.OfType<JsonObject>()
            .Select(x => (Name: x["name"]?.ToString() ?? "", Count: SafeInt(x["count"])))
            .Where(x => x.Count > 0)
            .Take(5)
            .ToList() ?? [];
        var total = Math.Max(1, contracts.Sum(x => x.Count));
        if (contracts.Count == 0)
        {
            panel.Children.Add(EmptyChartHint("Chưa có dữ liệu hợp đồng lao động."));
        }
        else
        {
            var maxCount = Math.Max(1, contracts.Max(x => x.Count));
            for (var i = 0; i < contracts.Count; i++)
            {
                var (name, count) = contracts[i];
                var pct = (int)Math.Round(count * 100.0 / total);
                panel.Children.Add(BuildInteractiveBarRow(
                    name,
                    (double)count / maxCount,
                    $"{count:N0} ({pct}%)",
                    Ui.ChartPalette[i % Ui.ChartPalette.Length],
                    null,
                    labelWidth: 120,
                    valueWidth: 62));
            }
        }
        return Ui.Card(panel, new Thickness(16, 14, 16, 14));
    }

    Border BuildPeopleSpotlightCard(JsonObject dashboard, Border hostContainer)
    {
        var panel = new StackPanel();
        var birthdays = (dashboard["birthdays"] as JsonArray)?.OfType<JsonObject>().ToList() ?? [];

        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        panel.Children.Add(head);

        var toggleBar = BuildSegmentedSwitch(
            [("birthdays", $"Sinh nhật ({birthdays.Count})"), ("recent", "Mới gia nhập")],
            dashPeopleMode,
            mode =>
            {
                dashPeopleMode = mode;
                hostContainer.Child = BuildPeopleSpotlightCard(dashboard, hostContainer);
            });
        DockPanel.SetDock(toggleBar, Dock.Right);
        head.Children.Add(toggleBar);
        head.Children.Add(Ui.Text("Sự kiện nhân sự", 13.5, Ui.Ink, true));

        if (dashPeopleMode == "birthdays")
        {
            if (birthdays.Count == 0)
            {
                panel.Children.Add(EmptyChartHint($"Không có nhân sự sinh nhật trong tháng {DateTime.Today.Month}."));
            }
            else
            {
                foreach (var person in birthdays.Take(5))
                {
                    var empId = person["employeeId"]?.ToString() ?? "";
                    var personName = person["name"]?.ToString() ?? "";
                    var dept = person["department"]?.ToString() ?? "";
                    var day = SafeInt(person["day"]);
                    var isToday = day == DateTime.Today.Day;
                    var badgeText = isToday ? "Hôm nay 🎉" : Ui.FormatValue("birthDate", person["birthDate"]?.ToString() ?? "");
                    panel.Children.Add(BuildPersonSpotlightRow(
                        empId, personName, dept, badgeText,
                        isToday ? "#DB2777" : "#2563EB",
                        isToday ? "#FCE7F3" : "#EFF6FF"));
                }
            }
        }
        else
        {
            var recent = employees
                .Where(e => e["status"]?.ToString() != "Đã nghỉ" && !string.IsNullOrWhiteSpace(e["joinDate"]?.ToString()))
                .OrderByDescending(e => e["joinDate"]!.ToString(), StringComparer.Ordinal)
                .Take(5)
                .ToList();
            if (recent.Count == 0)
            {
                panel.Children.Add(EmptyChartHint("Chưa có dữ liệu ngày vào làm của nhân sự."));
            }
            else
            {
                foreach (var emp in recent)
                {
                    var empId = emp["id"]?.ToString() ?? "";
                    var name = emp["name"]?.ToString() ?? "";
                    var dept = emp["department"]?.ToString() ?? "";
                    var joinFormatted = Ui.FormatValue("joinDate", emp["joinDate"]?.ToString() ?? "");
                    panel.Children.Add(BuildPersonSpotlightRow(empId, name, dept, joinFormatted, "#047857", "#ECFDF5"));
                }
            }
        }

        return Ui.Card(panel, new Thickness(16, 14, 16, 14));
    }

    Button BuildPersonSpotlightRow(string empId, string name, string dept, string badgeText, string badgeInk, string badgeFill)
    {
        var row = new DockPanel();
        var av = Ui.Avatar(name, 26);
        av.Margin = new Thickness(0, 0, 9, 0);
        DockPanel.SetDock(av, Dock.Left);
        row.Children.Add(av);

        var badge = Ui.Badge(badgeText, badgeInk, badgeFill);
        badge.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(badge, Dock.Right);
        row.Children.Add(badge);

        var textStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
        var nm = Ui.Text(name, 11.5, Ui.Ink, true);
        nm.TextTrimming = TextTrimming.CharacterEllipsis;
        textStack.Children.Add(nm);
        if (!string.IsNullOrWhiteSpace(dept))
        {
            var dp = Ui.Text(dept, 10, Ui.Muted);
            dp.TextTrimming = TextTrimming.CharacterEllipsis;
            textStack.Children.Add(dp);
        }
        row.Children.Add(textStack);

        var button = Button("", async () => await Guard(() => OpenProfile(empId)));
        button.Content = row;
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        button.Margin = new Thickness(0, 0, 0, 4);
        button.Padding = new Thickness(7, 4, 7, 4);
        button.MinHeight = 36;
        button.Background = Ui.Brush("#F8FAFC");
        button.BorderThickness = new Thickness(0);
        return button;
    }

    Border BuildDashboardAlertChips()
    {
        var wrap = new WrapPanel { Margin = new Thickness(0, 0, 0, -4) };
        var groups = rows
            .GroupBy(r => r["category"]?.ToString() ?? "Nhắc việc")
            .OrderBy(g => ReminderPriority(g.First()))
            .ThenByDescending(g => g.Count())
            .ToList();

        void AddChip(string cat, int count, string ink, string fill)
        {
            var btn = Button($"{cat} ({count:N0})", () =>
            {
                departmentFilter.SelectedIndex = 0;
                filter.SelectedItem = filter.Items.Contains(cat) ? cat : "Tất cả";
                search.Clear();
                ScrollDashboardToAlerts();
            });
            btn.Background = Ui.Brush(fill);
            btn.Foreground = Ui.Brush(ink);
            btn.BorderBrush = Ui.Brush("#E2E8F0");
            btn.FontSize = 11.2;
            btn.FontWeight = FontWeights.SemiBold;
            btn.Padding = new Thickness(10, 4, 10, 4);
            btn.MinHeight = 27;
            btn.Margin = new Thickness(0, 0, 6, 4);
            wrap.Children.Add(btn);
        }

        AddChip("Tất cả", rows.Count, "#1D4ED8", "#EFF6FF");
        foreach (var g in groups)
        {
            var (ink, fill) = Ui.StatusColors(g.Key);
            AddChip(g.Key, g.Count(), ink, fill);
        }

        var box = new StackPanel();
        var lbl = Ui.Text("Lọc nhanh nhắc việc theo phân loại:", 11.5, Ui.Muted, true);
        lbl.Margin = new Thickness(0, 0, 0, 6);
        box.Children.Add(lbl);
        box.Children.Add(wrap);
        return Ui.Card(box, new Thickness(14, 10, 14, 10));
    }

    Border BuildSegmentedSwitch((string Key, string Label)[] options, string current, Action<string> onSelect)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (key, label) in options)
        {
            var active = key == current;
            var captured = key;
            var b = Button(label, () => { if (captured != current) onSelect(captured); });
            b.FontSize = 10.5;
            b.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
            b.Padding = new Thickness(8, 3, 8, 3);
            b.MinHeight = 23;
            b.Margin = new Thickness(1, 0, 1, 0);
            b.Background = active ? Brushes.White : Brushes.Transparent;
            b.Foreground = Ui.Brush(active ? Ui.AccentDark : Ui.Muted);
            b.BorderThickness = new Thickness(0);
            sp.Children.Add(b);
        }
        return new Border
        {
            Background = Ui.Brush("#F1F5F9"),
            CornerRadius = new CornerRadius(7),
            Padding = new Thickness(2),
            VerticalAlignment = VerticalAlignment.Center,
            Child = sp
        };
    }

    FrameworkElement BuildInteractiveBarRow(string label, double ratio, string valueText, string barColor, Func<Task>? onClick, double labelWidth = 128, double valueWidth = 86)
    {
        var line = new Grid();
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(labelWidth) });
        line.ColumnDefinitions.Add(new ColumnDefinition());
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(valueWidth) });

        var lbl = Ui.Text(label, 11.5, "#334155");
        lbl.TextTrimming = TextTrimming.CharacterEllipsis;
        lbl.VerticalAlignment = VerticalAlignment.Center;
        lbl.ToolTip = label;
        line.Children.Add(lbl);

        var clamped = Math.Clamp(ratio, 0.0, 1.0);
        var track = new Grid { Height = 9, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 8, 0) };
        Grid.SetColumn(track, 1);
        line.Children.Add(track);
        var fillStars = Math.Max(0.02, clamped);
        track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(fillStars, GridUnitType.Star) });
        track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.0, 1.0 - fillStars), GridUnitType.Star) });
        var bg = new Border { Background = Ui.Brush("#EEF2F7"), CornerRadius = new CornerRadius(4.5) };
        Grid.SetColumnSpan(bg, 2);
        track.Children.Add(bg);
        if (clamped > 0)
            track.Children.Add(new Border { Background = Ui.Brush(barColor), CornerRadius = new CornerRadius(4.5) });

        var val = Ui.Text(valueText, 11, Ui.Ink, true);
        val.HorizontalAlignment = HorizontalAlignment.Right;
        val.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(val, 2);
        line.Children.Add(val);

        if (onClick == null)
        {
            line.Margin = new Thickness(2, 5, 2, 5);
            return line;
        }

        var btn = Button("", async () => await Guard(onClick));
        btn.Content = line;
        btn.Background = Brushes.Transparent;
        btn.BorderThickness = new Thickness(0);
        btn.Padding = new Thickness(4, 4, 4, 4);
        btn.Margin = new Thickness(0, 1, 0, 1);
        btn.MinHeight = 28;
        btn.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        btn.ToolTip = $"Bấm xem chi tiết {label}";
        return btn;
    }

    static TextBlock EmptyChartHint(string text) =>
        new()
        {
            Text = text,
            FontSize = 11.5,
            Foreground = Ui.Brush(Ui.Muted),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 14, 0, 8)
        };
}
