using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Automation;
using System.Windows.Input;
using System.Data;
using WpfButton = System.Windows.Controls.Button;
using System.Text.Json.Nodes;

namespace BaoLai.Client;

public partial class MainWindow {
    readonly Dictionary<string, Button> navigation = new();
    readonly Dictionary<string, (Button Button, Border Bar, TextBlock Label)> suiteTabs = new();
    Border analytics = new();
    Border listCard = new();
    Grid recordHost = new();
    ScrollViewer dashboardScroll = new();
    StackPanel dashboardCanvas = new();
    Border dashboardTableHost = new();
    Border alertBadge = new();
    TextBlock alertBadgeText = new();
    TextBlock listTitle = new(), resultCount = new(), emptyLabel = new(), breadcrumb = new();
    StackPanel emptyState = new();
    Button addButton = new(), editButton = new(), importButton = new(), exportButton = new(), reportButton = new(), downloadButton = new(), convertButton = new(), offerButton = new();
    Button distributionButton = new(), dashboardReportButton = new();
    CheckBox contractColumns = new();
    bool showDistribution = true;
    string loadedAt = "";
    System.Windows.Threading.DispatcherTimer? searchDebounce;

    Grid CreateLoginShell(string heroHeadline, string heroLead, out StackPanel rightPanel) {
        var outer = new Grid { Background = Ui.Gradient("#EEF4FF", "#F8FAFC", 145) };
        Content = outer;

        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        outer.Children.Add(scroll);

        var wrapper = new Grid { Margin = new Thickness(36, 28, 36, 28), VerticalAlignment = VerticalAlignment.Center };
        scroll.Content = wrapper;

        var frame = new Border {
            MaxWidth = 1040,
            Background = Brushes.White,
            CornerRadius = new CornerRadius(18),
            BorderBrush = Ui.Brush("#E2E8F0"),
            BorderThickness = new Thickness(1),
            Effect = Ui.SoftShadow(30, 8, 0.10),
            ClipToBounds = true
        };
        wrapper.Children.Add(frame);

        var card = new Grid();
        card.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.95, GridUnitType.Star) });
        card.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.05, GridUnitType.Star) });
        frame.Child = card;

        // Left Blue Gradient Hero Panel
        var heroHost = new Grid { Background = Ui.Gradient("#1D4ED8", "#0284C7", 140), ClipToBounds = true };
        card.Children.Add(heroHost);
        // Subtle decorative glass circles
        heroHost.Children.Add(new Ellipse { Width = 280, Height = 280, Fill = new SolidColorBrush(Color.FromArgb(24, 255, 255, 255)), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, -90, -80, 0), IsHitTestVisible = false });
        heroHost.Children.Add(new Ellipse { Width = 220, Height = 220, Fill = new SolidColorBrush(Color.FromArgb(18, 255, 255, 255)), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(-70, 0, 0, -70), IsHitTestVisible = false });

        var heroStack = new StackPanel { Margin = new Thickness(38, 36, 36, 36), VerticalAlignment = VerticalAlignment.Center };
        heroHost.Children.Add(heroStack);
        heroStack.Children.Add(BrandLine(preferences, 38, 19, "#FFFFFF"));

        var suiteTag = new Border {
            Background = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(11, 4, 11, 4),
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 22, 0, 12),
            Child = Ui.Text("NỀN TẢNG QUẢN TRỊ NHÂN SỰ TOÀN DIỆN", 10.5, "#E0F2FE", true)
        };
        heroStack.Children.Add(suiteTag);

        var title = Ui.Text(heroHeadline, 31, "#FFFFFF", true);
        title.LineHeight = 40;
        title.TextWrapping = TextWrapping.Wrap;
        title.Margin = new Thickness(0, 0, 0, 12);
        heroStack.Children.Add(title);

        var lead = Ui.Text(heroLead, 13.5, "#DBEAFE");
        lead.LineHeight = 22;
        lead.TextWrapping = TextWrapping.Wrap;
        heroStack.Children.Add(lead);

        var features = new StackPanel { Margin = new Thickness(0, 28, 0, 0) };
        heroStack.Children.Add(features);
        foreach (var (glyph, label, sub) in new[] {
            ("\uE716", "Hồ sơ nhân sự 360° làm gốc", "Hợp đồng, công tác, tài sản, đào tạo & đánh giá KPI"),
            ("\uE823", "Chấm công & Tăng ca (OT)", "Tự động kéo nghỉ phép, kiểm soát trần 60h/tháng & chốt công"),
            ("\uE8EF", "Tiền lương & Khấu trừ tháng", "Tính lương Thực lĩnh (BHXH, Thuế TNCN) & hạch toán TT200/133"),
            ("\uE9D2", "Báo cáo điều hành tức thời", "Biểu đồ biến động, hoàn thiện hồ sơ & xuất Excel 10 sheet")
        }) {
            var item = new DockPanel { Margin = new Thickness(0, 0, 0, 14) };
            var iconBox = new Border {
                Width = 34, Height = 34, CornerRadius = new CornerRadius(9),
                Background = new SolidColorBrush(Color.FromArgb(36, 255, 255, 255)),
                Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Top,
                Child = Ui.Icon(glyph, 15, "#FFFFFF")
            };
            DockPanel.SetDock(iconBox, Dock.Left);
            item.Children.Add(iconBox);
            var textCol = new StackPanel();
            textCol.Children.Add(Ui.Text(label, 13, "#FFFFFF", true));
            var subText = Ui.Text(sub, 11.5, "#BFDBFE");
            subText.TextWrapping = TextWrapping.Wrap;
            textCol.Children.Add(subText);
            item.Children.Add(textCol);
            features.Children.Add(item);
        }

        // Right Pure White Auth Panel
        var right = new Border { Background = Brushes.White, Padding = new Thickness(40, 34, 40, 30) };
        Grid.SetColumn(right, 1);
        card.Children.Add(right);
        rightPanel = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        right.Child = rightPanel;

        // Clean mode pill switcher at top of login form
        var switcher = new Border {
            Background = Ui.Brush("#F1F5F9"),
            CornerRadius = new CornerRadius(9),
            Padding = new Thickness(3),
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 0, 0, 18)
        };
        var tabsRow = new StackPanel { Orientation = Orientation.Horizontal };
        switcher.Child = tabsRow;
        Button ModeTab(string label, bool active, StorageMode target) {
            var b = Button(label, async () => await Guard(() => SelectStorage(target)));
            b.Margin = new Thickness(0);
            b.Padding = new Thickness(14, 6, 14, 6);
            b.MinHeight = 30;
            b.FontSize = 12;
            b.Background = active ? Brushes.White : Brushes.Transparent;
            b.Foreground = Ui.Brush(active ? Ui.Accent : Ui.Muted);
            b.BorderBrush = active ? Ui.Brush("#DBEAFE") : Brushes.Transparent;
            return b;
        }
        tabsRow.Children.Add(ModeTab("Trực tuyến · Google", googleMode, StorageMode.Google));
        tabsRow.Children.Add(ModeTab("Ngoại tuyến · Máy này", offlineMode, StorageMode.Local));
        rightPanel.Children.Add(switcher);

        return outer;
    }

    (StackPanel panel, TextBox address, TextBox user, PasswordBox pass) LoginView() {
        CreateLoginShell(
            offlineMode ? "Kho nhân sự\nngay trên máy này" : "Quản trị nhân sự\nchuyên nghiệp",
            offlineMode ? "Toàn bộ hồ sơ, chấm công, tiền lương và tài liệu được lưu riêng tư ngay trên máy Windows — hoạt động 100% khi không có Internet."
                        : "Kết nối đến máy chủ dữ liệu nội bộ để làm việc đồng bộ.",
            out var panel);

        var title = Ui.Text(offlineMode ? "Đăng nhập ngoại tuyến" : "Đăng nhập máy chủ", 24, Ui.Ink, true);
        title.Margin = new Thickness(0, 0, 0, 6);
        panel.Children.Add(title);

        var address = new TextBox { Text = url };
        if (!offlineMode) {
            panel.Children.Add(Ui.Text("Địa chỉ máy chủ", 12, "#334155", true));
            panel.Children.Add(address);
        }
        panel.Children.Add(Ui.Text("Tên đăng nhập", 12, "#334155", true));
        var user = new TextBox();
        panel.Children.Add(user);
        panel.Children.Add(Ui.Text("Mật khẩu", 12, "#334155", true));
        var pass = new PasswordBox();
        panel.Children.Add(pass);
        return (panel, address, user, pass);
    }

    static (string glyph, string color, string fill, string title) NavMeta(string key, string fallbackLabel) => key switch {
        "dashboard" => ("\uE80F", "#2563EB", "#EBF3FF", "Tổng quan"),
        "employees" => ("\uE716", "#2563EB", "#EBF3FF", "Hồ sơ nhân sự"),
        "organization" => ("\uE902", "#4F46E5", "#EEF2FF", "Cơ cấu tổ chức"),
        "candidates" => ("\uE8FA", "#7C3AED", "#F3E8FF", "Tuyển dụng"),
        "attendance" => ("\uE823", "#059669", "#ECFDF5", "Chấm công"),
        "leaves" => ("\uE787", "#0D9488", "#F0FDFA", "Nghỉ phép"),
        "overtime" => ("\uE916", "#0284C7", "#E0F2FE", "Tăng ca (OT)"),
        "payroll" => ("\uE8EF", "#D97706", "#FFFBEB", "Bảng lương tháng"),
        "salary" => ("\uE8D4", "#EA580C", "#FFF7ED", "Hồ sơ lương"),
        "advances" => ("\uE8C7", "#CA8A04", "#FEFCE8", "Tạm ứng lương"),
        "contracts" => ("\uE8A5", "#2563EB", "#EFF6FF", "Hợp đồng"),
        "statuses" => ("\uE8AB", "#4F46E5", "#EEF2FF", "Quá trình công tác"),
        "reviews" => ("\uE734", "#9333EA", "#FAF5FF", "Đánh giá & KPI"),
        "training" => ("\uE7BE", "#7C3AED", "#F5F3FF", "Đào tạo & Chứng chỉ"),
        "assets" => ("\uE7F8", "#0F766E", "#F0FDFA", "Tài sản cấp phát"),
        "discipline" => ("\uE7BA", "#DC2626", "#FEF2F2", "Khen thưởng / KL"),
        "dependents" => ("\uE77B", "#0284C7", "#F0F9FF", "Người thân & Liên hệ"),
        "files" => ("\uE8B7", "#475569", "#F1F5F9", "Tài liệu hồ sơ"),
        "approvals" => ("\uE73E", "#E11D48", "#FFF1F2", "Phê duyệt"),
        "tasks" => ("\uE9D5", "#2563EB", "#EFF6FF", "Tiếp nhận & Bàn giao"),
        "users" => ("\uE77B", "#475569", "#F1F5F9", "Tài khoản & Vai trò"),
        "audit" => ("\uE81C", "#475569", "#F1F5F9", "Nhật ký hệ thống"),
        "rules" => ("\uE713", "#2563EB", "#EBF3FF", "Quy tắc lương & công"),
        "restore" => ("\uE777", "#059669", "#ECFDF5", "Khôi phục sao lưu"),
        "migration" => ("\uE898", "#4F46E5", "#EEF2FF", "Chuyển dữ liệu 2.2"),
        _ => ("\uE74E", "#475569", "#F1F5F9", fallbackLabel)
    };

    static string SuiteForPage(string page) => page switch {
        "dashboard" => "dashboard",
        "candidates" => "candidates",
        "attendance" or "leaves" or "overtime" => "attendance",
        "payroll" or "salary" or "advances" => "payroll",
        "organization" => "organization",
        "approvals" or "tasks" => "approvals",
        _ => "employees"
    };

    void ShowShell() {
        searchDebounce?.Stop();
        navigation.Clear(); suiteTabs.Clear(); pageViews.Clear(); showDistribution = true; employeeQuickView = false;

        var shell = new DockPanel { Background = Ui.Brush(Ui.Canvas) };
        shell.Resources[typeof(ScrollBar)] = FindResource("WorkspaceScrollBar");
        shell.SizeChanged += (_, e) => { if (e.HeightChanged) UpdateAnalyticsVisibility(); };
        Content = shell;

        // 1. MISA AMIS Top Application Bar (54px crisp white header with suite switcher + profile)
        var topHeader = new Border {
            Height = 54,
            Background = Brushes.White,
            BorderBrush = Ui.Brush(Ui.Line),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(14, 0, 14, 0),
            Effect = Ui.SoftShadow(10, 1, 0.04)
        };
        DockPanel.SetDock(topHeader, Dock.Top);
        shell.Children.Add(topHeader);

        var topDock = new DockPanel { VerticalAlignment = VerticalAlignment.Stretch };
        topHeader.Child = topDock;

        // Left: 9-dot AMIS launcher + Brand mark + HRM badge
        var brandGroup = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        DockPanel.SetDock(brandGroup, Dock.Left);
        topDock.Children.Add(brandGroup);

        var dots = new UniformGrid { Columns = 3, Width = 14, Height = 14 };
        for (var i = 0; i < 9; i++) dots.Children.Add(new Ellipse { Width = 3.2, Height = 3.2, Fill = Ui.Brush(i % 2 == 0 ? "#2563EB" : "#64748B") });
        var launcher = new Border { Width = 28, Height = 28, CornerRadius = new CornerRadius(7), Background = Ui.Brush("#F1F5F9"), Margin = new Thickness(0, 0, 8, 0), Child = dots, ToolTip = "Không gian quản trị nhân sự" };
        brandGroup.Children.Add(launcher);

        shellBrand = new Border { VerticalAlignment = VerticalAlignment.Center, MaxWidth = 185, Child = BrandLine(preferences, 28, 14, Ui.Ink) };
        brandGroup.Children.Add(shellBrand);

        var hrmBadge = Ui.Badge("HRM", Ui.Accent, Ui.Mint);
        hrmBadge.Margin = new Thickness(6, 0, 0, 0);
        hrmBadge.VerticalAlignment = VerticalAlignment.Center;
        brandGroup.Children.Add(hrmBadge);

        // Right: Alert Bell + Connection Pill + Settings + User Profile Dropdown
        var rightTools = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(rightTools, Dock.Right);
        topDock.Children.Add(rightTools);

        // Connection status pill
        connectionStatus = Ui.Text(googleMode ? "● Google" : offlineMode ? "● Ngoại tuyến" : "● Máy chủ", 11, "#047857", true);
        connectionStatus.ToolTip = googleMode ? googleEndpoint : offlineMode ? OfflineRoot : url;
        var connPill = new Border {
            Background = Ui.Brush("#ECFDF5"), BorderBrush = Ui.Brush("#A7F3D0"), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12), Padding = new Thickness(9, 3, 9, 3), Margin = new Thickness(0, 0, 7, 0),
            VerticalAlignment = VerticalAlignment.Center, Child = connectionStatus
        };
        rightTools.Children.Add(connPill);

        // Notification bell with crisp badge & interactive Notification Center popup
        var bellGrid = new Grid { Width = 36, Height = 32, ClipToBounds = false };
        bellGrid.Children.Add(Ui.Icon("\uEA8F", 15.5, "#475569"));
        alertBadgeText = Ui.Text("0", 9, "#FFFFFF", true);
        alertBadgeText.HorizontalAlignment = HorizontalAlignment.Center;
        alertBadgeText.VerticalAlignment = VerticalAlignment.Center;
        alertBadge = new Border {
            Background = Ui.Brush("#EF4444"), CornerRadius = new CornerRadius(8), MinWidth = 18, Height = 16,
            Padding = new Thickness(4, 0, 4, 0), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, -1, -1, 0), Visibility = Visibility.Collapsed, Child = alertBadgeText
        };
        bellGrid.Children.Add(alertBadge);
        bellButton = Button("", async () => await Guard(ToggleNotificationsPopup));
        bellButton.Content = bellGrid; bellButton.Padding = new Thickness(0); bellButton.Margin = new Thickness(0, 0, 7, 0);
        bellButton.MinHeight = 32; bellButton.Width = 38; bellButton.ClipToBounds = false;
        bellButton.Background = Ui.Brush("#F8FAFC"); bellButton.BorderBrush = Ui.Brush("#E5E7EB");
        bellButton.ToolTip = "Mở danh sách Thông báo & Nhắc việc";
        AutomationProperties.SetName(bellButton, "Thông báo");
        rightTools.Children.Add(bellButton);

        // AI Assistant button (Gemini / ChatGPT / Claude / Ollama)
        var aiBtnContent = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        aiBtnContent.Children.Add(Ui.Icon("\uE8BD", 13.5, "#1D4ED8"));
        var aiBtnText = Ui.Text("Trợ lý AI", 11.5, "#1D4ED8", true);
        aiBtnText.Margin = new Thickness(5, 0, 0, 0);
        aiBtnContent.Children.Add(aiBtnText);
        var aiBtn = Button("", async () => await Guard(OpenAiAssistant));
        aiBtn.Content = aiBtnContent;
        aiBtn.Padding = new Thickness(10, 0, 10, 0); aiBtn.Margin = new Thickness(0, 0, 7, 0);
        aiBtn.MinHeight = 32; aiBtn.Background = Ui.Brush("#EFF6FF"); aiBtn.BorderBrush = Ui.Brush("#BFDBFE");
        aiBtn.ToolTip = "Trợ lý Chatbot AI (Gemini Miễn phí / Groq Siêu nhanh 1–2s / ChatGPT / Claude / Ollama) · Ctrl+I";
        AutomationProperties.SetName(aiBtn, "Trợ lý AI");
        rightTools.Children.Add(aiBtn);

        // Settings gear button
        var settings = Button("", async () => await Guard(OpenSettings));
        settings.Content = Ui.Icon("\uE713", 15, "#475569");
        settings.Padding = new Thickness(0); settings.Margin = new Thickness(0, 0, 7, 0);
        settings.MinHeight = 32; settings.Width = 32; settings.Background = Ui.Brush("#F8FAFC"); settings.BorderBrush = Ui.Brush("#E5E7EB");
        settings.ToolTip = "Cài đặt tên, logo & kho dữ liệu";
        AutomationProperties.SetName(settings, "Cài đặt");
        rightTools.Children.Add(settings);

        // User Profile chip with ContextMenu
        var userMenu = new ContextMenu();
        var pwdMenuItem = new MenuItem { Header = googleMode ? "Quản lý tài khoản Google" : "Đổi mật khẩu" };
        pwdMenuItem.Click += async (_, _) => await Guard(async () => {
            if (googleMode) { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("https://myaccount.google.com/") { UseShellExecute = true }); return; }
            var f = new EditWindow("password", new(), [], rules) { Owner = this };
            if (f.ShowDialog() == true) { await Api("password", System.Net.Http.HttpMethod.Post, f.Result); MessageBox.Show("Đã đổi mật khẩu. Vui lòng đăng nhập lại."); ShowLogin(); }
        });
        userMenu.Items.Add(pwdMenuItem);
        var logoutMenuItem = new MenuItem { Header = "Đăng xuất" };
        logoutMenuItem.Click += async (_, _) => await Guard(async () => { if (googleMode) { google?.SignOut(); DetachGoogle(); } else await Api("logout", System.Net.Http.HttpMethod.Post); ShowLogin(); });
        userMenu.Items.Add(logoutMenuItem);

        var profileChip = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var topAvatar = Ui.Avatar(username, 26);
        profileChip.Children.Add(topAvatar);
        var userText = new StackPanel { Margin = new Thickness(7, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center };
        var whoTop = Ui.Text(username, 11.5, Ui.Ink, true); whoTop.MaxWidth = 88; whoTop.TextTrimming = TextTrimming.CharacterEllipsis;
        userText.Children.Add(whoTop);
        userText.Children.Add(Ui.Text(role == "admin" ? "Quản trị viên" : role == "hr" ? "Chuyên viên HR" : "Chỉ xem", 9.5, Ui.Muted));
        profileChip.Children.Add(userText);
        profileChip.Children.Add(Ui.Text("▾", 10, Ui.Muted));

        var userBtn = new Button {
            Content = profileChip, ContextMenu = userMenu,
            Padding = new Thickness(5, 2, 8, 2), Margin = new Thickness(0), MinHeight = 34,
            Background = Ui.Brush("#F8FAFC"), BorderBrush = Ui.Brush("#E5E7EB")
        };
        userBtn.Click += (_, _) => { userMenu.PlacementTarget = userBtn; userMenu.Placement = PlacementMode.Bottom; userMenu.IsOpen = true; };
        rightTools.Children.Add(userBtn);

        // Center: MISA AMIS Top Suite Navigation Tabs
        var suiteBar = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Stretch };
        var suiteHost = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, Content = suiteBar };
        topDock.Children.Add(suiteHost);
        void AddSuiteTab(string suiteKey, string label, string targetPage) {
            var stack = new DockPanel { Height = 52 };
            var bar = new Border { Height = 3, Background = Brushes.Transparent, CornerRadius = new CornerRadius(2, 2, 0, 0) };
            DockPanel.SetDock(bar, Dock.Bottom);
            stack.Children.Add(bar);
            var text = Ui.Text(label, 12, "#475569", false);
            text.HorizontalAlignment = HorizontalAlignment.Center;
            text.Margin = new Thickness(8, 0, 8, 0);
            stack.Children.Add(text);

            var btn = Button("", async () => await Guard(() => Load(targetPage)));
            btn.Content = stack;
            btn.Padding = new Thickness(0); btn.Margin = new Thickness(0, 0, 1, 0); btn.MinHeight = 52;
            btn.Background = Brushes.Transparent; btn.BorderThickness = new Thickness(0);
            suiteTabs[suiteKey] = (btn, bar, text);
            suiteBar.Children.Add(btn);
        }
        AddSuiteTab("dashboard", "Tổng quan", "dashboard");
        AddSuiteTab("employees", "Nhân sự", "employees");
        if (role != "viewer") {
            AddSuiteTab("candidates", "Tuyển dụng", "candidates");
            AddSuiteTab("attendance", "Chấm công", "attendance");
            AddSuiteTab("payroll", "Tiền lương", "payroll");
            AddSuiteTab("approvals", "Phê duyệt", "approvals");
        }
        AddSuiteTab("organization", "Tổ chức", "organization");

        // 2. Main Body Grid: Crisp White Left Sidebar (212px) + Airy Workspace (#F1F4F9)
        var body = new Grid { Background = Ui.Brush(Ui.Canvas) };
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(212) });
        body.ColumnDefinitions.Add(new ColumnDefinition());
        shell.Children.Add(body);

        var sidebar = new Border {
            Background = Ui.Brush(Ui.Rail),
            BorderBrush = Ui.Brush(Ui.Line),
            BorderThickness = new Thickness(0, 0, 1, 0)
        };
        body.Children.Add(sidebar);
        var nav = new DockPanel();
        sidebar.Child = nav;

        // Compact footer buttons at bottom of white sidebar
        var railFoot = new Border {
            BorderBrush = Ui.Brush(Ui.Line), BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(12, 10, 12, 12), Background = Ui.Brush("#FAFBFD")
        };
        DockPanel.SetDock(railFoot, Dock.Bottom);
        nav.Children.Add(railFoot);
        var accountActions = new UniformGrid { Columns = 2 };
        railFoot.Child = accountActions;
        var password = Button(googleMode ? "Google" : "Mật khẩu", async () => await Guard(async () => {
            if (googleMode) { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("https://myaccount.google.com/") { UseShellExecute = true }); return; }
            var f = new EditWindow("password", new(), [], rules) { Owner = this };
            if (f.ShowDialog() == true) { await Api("password", System.Net.Http.HttpMethod.Post, f.Result); MessageBox.Show("Đã đổi mật khẩu. Vui lòng đăng nhập lại."); ShowLogin(); }
        }));
        password.FontSize = 11.5; password.Padding = new Thickness(6, 5, 6, 5); password.MinHeight = 30; password.Margin = new Thickness(0, 0, 4, 0);
        accountActions.Children.Add(password);
        var logout = Button("Đăng xuất", async () => await Guard(async () => { if (googleMode) { google?.SignOut(); DetachGoogle(); } else await Api("logout", System.Net.Http.HttpMethod.Post); ShowLogin(); }));
        logout.FontSize = 11.5; logout.Padding = new Thickness(6, 5, 6, 5); logout.MinHeight = 30; logout.Margin = new Thickness(4, 0, 0, 0);
        accountActions.Children.Add(logout);

        // Scrollable categorized light navigation links
        var links = new StackPanel { Margin = new Thickness(10, 6, 10, 12) };
        nav.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = links });
        void Group(string label, params string[] pages) {
            var t = Ui.Text(label.ToUpperInvariant(), 10, "#94A3B8", true);
            t.Margin = new Thickness(10, 12, 0, 5);
            links.Children.Add(t);
            foreach (var page in pages) {
                var button = NavButton(page, Schema.Names[page], async () => await Guard(() => Load(page)));
                navigation[page] = button;
                links.Children.Add(button);
            }
        }
        if (role == "viewer") {
            Group("Không gian làm việc", "dashboard", "employees", "organization");
            Group("Hồ sơ & Công tác", "contracts", "statuses");
        } else {
            Group("Không gian làm việc", "dashboard", "employees", "organization", "candidates");
            Group("Chấm công & Tiền lương", "attendance", "leaves", "overtime", "payroll", "salary", "advances");
            Group("Hồ sơ & Phát triển", "contracts", "statuses", "reviews", "training", "assets", "discipline", "dependents", "files");
            Group("Phê duyệt & Công việc", "approvals", "tasks");
        }
        if (role == "admin") {
            Group("Quản trị hệ thống", "users", "audit");
            links.Children.Add(NavButton("rules", "Quy tắc lương & công", async () => await Guard(async () => {
                var f = new EditWindow("rules", rules, [], rules) { Owner = this };
                if (f.ShowDialog() == true) { await Api("rules", System.Net.Http.HttpMethod.Put, f.Result); rules = (await Api("rules")).AsObject(); }
            })));
            links.Children.Add(NavButton("backup", "Sao lưu dữ liệu", async () => await Guard(Backup)));
            if (offlineMode) links.Children.Add(NavButton("restore", "Khôi phục sao lưu", async () => await Guard(RestoreOfflineBackup)));
            if (googleMode) links.Children.Add(NavButton("migration", "Chuyển dữ liệu 2.2", async () => await Guard(MigrateToGoogle)));
        }

        // 3. Right Content Workspace
        var content = new DockPanel();
        Grid.SetColumn(content, 1);
        body.Children.Add(content);

        workspace = new DockPanel { Margin = new Thickness(18, 12, 18, 10) };
        content.Children.Add(workspace);

        var foot = new DockPanel { Margin = new Thickness(2, 8, 2, 0) };
        DockPanel.SetDock(foot, Dock.Bottom);
        workspace.Children.Add(foot);
        var date = Ui.Text(DateTime.Today.ToString("dddd, dd/MM/yyyy", System.Globalization.CultureInfo.GetCultureInfo("vi-VN")), 11, "#64748B");
        DockPanel.SetDock(date, Dock.Right);
        foot.Children.Add(date);
        resultCount = Ui.Text("", 11, "#64748B");
        foot.Children.Add(resultCount);

        main = new StackPanel();
        DockPanel.SetDock(main, Dock.Top);
        workspace.Children.Add(main);

        // Compact breadcrumb + page header row
        breadcrumb = Ui.Text($"{preferences.AppName}  /  Tổng quan", 11, "#64748B", true);
        breadcrumb.Margin = new Thickness(0, 0, 0, 2);
        main.Children.Add(breadcrumb);

        var titleRow = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        main.Children.Add(titleRow);
        var quick = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(quick, Dock.Right);
        titleRow.Children.Add(quick);

        dashboardReportButton = Button("↑  Báo cáo 10 sheet", async () => await Guard(ExportSummaryReport));
        dashboardReportButton.Margin = new Thickness(0, 0, 8, 0);
        dashboardReportButton.ToolTip = "Xuất báo cáo nhân sự tổng hợp 10 trang tính Excel";
        quick.Children.Add(dashboardReportButton);

        distributionButton = Button("📋  Việc cần xử lý", ScrollDashboardToAlerts);
        distributionButton.Margin = new Thickness(0, 0, 8, 0);
        distributionButton.ToolTip = "Cuộn nhanh xuống danh sách cảnh báo & nhắc việc ưu tiên";
        quick.Children.Add(distributionButton);

        var refresh = Button("↻  Làm mới", async () => await Guard(async () => { if (googleMode) google?.ClearBrowseCache(); await Load(kind); }));
        refresh.Margin = new Thickness(0, 0, 8, 0);
        refresh.ToolTip = "Làm mới dữ liệu (F5 hoặc Ctrl+R)";
        quick.Children.Add(refresh);

        addButton = Button("+  Thêm nhân viên", async () => await Guard(async () => { if (kind == "dashboard") await Load("employees"); await Edit(null); }), true);
        addButton.Margin = new Thickness(0);
        addButton.ToolTip = "Thêm mới (Ctrl+N)";
        quick.Children.Add(addButton);

        var headings = new StackPanel();
        titleRow.Children.Add(headings);
        heading = Ui.Text("", 23, Ui.Ink, true);
        headings.Children.Add(heading);
        summary = Ui.Text("", 12, Ui.Muted);
        summary.Margin = new Thickness(0, 3, 0, 0);
        headings.Children.Add(summary);

        // Workspace Body Host: Scrollable Executive Dashboard vs Full-Height Record DataGrid
        var bodyHost = new Grid();
        workspace.Children.Add(bodyHost);

        recordHost = new Grid();
        bodyHost.Children.Add(recordHost);

        dashboardCanvas = new StackPanel { Margin = new Thickness(0, 0, 4, 4) };
        cards = new UniformGrid { Columns = 4, Margin = new Thickness(0, 2, -10, 12) };
        dashboardCanvas.Children.Add(cards);

        analytics = new Border { Margin = new Thickness(0, 0, 0, 12), Visibility = Visibility.Collapsed };
        dashboardCanvas.Children.Add(analytics);

        dashboardTableHost = new Border { Height = 340, Margin = new Thickness(0, 0, 0, 6) };
        dashboardCanvas.Children.Add(dashboardTableHost);

        dashboardScroll = new ScrollViewer
        {
            Content = dashboardCanvas,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Visibility = Visibility.Collapsed
        };
        bodyHost.Children.Add(dashboardScroll);

        // Main Elevated White Data Card (reparented into dashboardTableHost on Dashboard, or recordHost on other pages)
        var listPanel = new DockPanel();
        listCard = Ui.Card(listPanel, new Thickness(0));
        listCard.ClipToBounds = true;
        recordHost.Children.Add(listCard);

        var listHead = new DockPanel { Margin = new Thickness(16, 12, 12, 6) };
        DockPanel.SetDock(listHead, Dock.Top);
        listPanel.Children.Add(listHead);

        toolbar = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
        DockPanel.SetDock(toolbar, Dock.Right);
        listHead.Children.Add(toolbar);

        editButton = Button("Mở chi tiết", async () => await Guard(() => Edit(Selected() ?? throw new Exception("Chọn một dòng để mở chi tiết."))));
        toolbar.Children.Add(editButton);
        convertButton = Button("✓  Tiếp nhận thành NV", async () => await Guard(ConvertSelectedCandidate), true);
        toolbar.Children.Add(convertButton);

        offerButton = Button("Thư mời Offer ▾", () => { if (offerButton.ContextMenu != null) { offerButton.ContextMenu.PlacementTarget = offerButton; offerButton.ContextMenu.IsOpen = true; } });
        var offerMenu = new ContextMenu();
        var offerHtml = new MenuItem { Header = "Xuất Thư mời nhận việc (HTML / In PDF)" }; offerHtml.Click += async (_, _) => await Guard(() => ExportOfferLetter(false)); offerMenu.Items.Add(offerHtml);
        var offerDocx = new MenuItem { Header = "Xuất Thư mời nhận việc (.docx Word)" }; offerDocx.Click += async (_, _) => await Guard(() => ExportOfferLetter(true)); offerMenu.Items.Add(offerDocx);
        offerButton.ContextMenu = offerMenu;
        toolbar.Children.Add(offerButton);

        reportButton = Button("↑  Báo cáo tổng hợp", async () => await Guard(ExportSummaryReport));
        toolbar.Children.Add(reportButton);
        importButton = Button("↓  Nhập Excel", async () => await Guard(Import));
        toolbar.Children.Add(importButton);
        exportButton = Button("↑  Xuất Excel", async () => await Guard(Export));
        toolbar.Children.Add(exportButton);
        downloadButton = Button("Tải tài liệu", async () => await Guard(Download));
        toolbar.Children.Add(downloadButton);
        foreach (Button b in toolbar.Children) { b.FontSize = 12; b.Padding = new Thickness(11, 6, 11, 6); b.MinHeight = 32; b.Margin = new Thickness(0, 0, 6, 4); }

        listTitle = Ui.Text("", 15, Ui.Ink, true);
        listTitle.Margin = new Thickness(0, 0, 8, 4);
        listHead.Children.Add(new Grid { Children = { listTitle, BuildEmployeeViewSwitch() } });

        var searchRow = new DockPanel { Margin = new Thickness(16, 2, 16, 10) };
        DockPanel.SetDock(searchRow, Dock.Top);
        listPanel.Children.Add(searchRow);

        contractColumns = new CheckBox { Content = "Cột hợp đồng", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
        contractColumns.Checked += (_, _) => ApplyFilter();
        contractColumns.Unchecked += (_, _) => ApplyFilter();
        DockPanel.SetDock(contractColumns, Dock.Right);
        searchRow.Children.Add(contractColumns);

        departmentFilter = new ComboBox { Width = 176, Margin = new Thickness(8, 0, 0, 0), ToolTip = "Lọc theo phòng ban" };
        DockPanel.SetDock(departmentFilter, Dock.Right);
        searchRow.Children.Add(departmentFilter);
        departmentFilter.SelectionChanged += (_, _) => ApplyFilter();

        filter = new ComboBox { Width = 174, Margin = new Thickness(8, 0, 0, 0), ToolTip = "Lọc trạng thái hoặc nhóm nhắc việc" };
        DockPanel.SetDock(filter, Dock.Right);
        searchRow.Children.Add(filter);
        filter.SelectionChanged += (_, _) => ApplyFilter();

        var searchBox = new Grid();
        searchRow.Children.Add(searchBox);
        search = new TextBox { Margin = new Thickness(0), Padding = new Thickness(34, 7, 12, 7), ToolTip = "Tìm theo mã, tên, phòng ban hoặc nội dung (Ctrl+K)" };
        searchBox.Children.Add(search);
        var glass = Ui.Icon("\uE721", 13.5, "#94A3B8");
        glass.HorizontalAlignment = HorizontalAlignment.Left; glass.Margin = new Thickness(12, 0, 0, 0); glass.IsHitTestVisible = false;
        searchBox.Children.Add(glass);
        var placeholder = Ui.Text("Tìm kiếm nhân viên, mã hồ sơ hoặc nội dung… (Ctrl+K)", 12, "#94A3B8");
        placeholder.Margin = new Thickness(34, 0, 0, 0); placeholder.IsHitTestVisible = false;
        searchBox.Children.Add(placeholder);

        searchDebounce = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(160) };
        searchDebounce.Tick += (_, _) => { searchDebounce.Stop(); ApplyFilter(); };
        search.TextChanged += (_, _) => {
            placeholder.Visibility = search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (renderingPage) { searchDebounce.Stop(); return; }
            if (search.IsKeyboardFocused) { searchDebounce.Stop(); searchDebounce.Start(); }
            else { searchDebounce.Stop(); ApplyFilter(); }
        };

        message = Ui.Text("", 11, Ui.Muted);
        message.Margin = new Thickness(16, 8, 16, 10);
        DockPanel.SetDock(message, Dock.Bottom);
        listPanel.Children.Add(message);

        var gridHost = new Grid();
        listPanel.Children.Add(gridHost);
        table = new DataGrid();
        renderedColumnKey = "";
        var tableHost = BuildEmployeeSplit(gridHost);
        table.MouseDoubleClick += async (_, e) => { if (Selected() is { } row && e.OriginalSource is DependencyObject target && FindRow(target) != null) await Guard(() => Edit(row)); };
        table.PreviewKeyDown += async (_, e) => { if (e.Key == Key.Enter && e.OriginalSource is not WpfButton && Selected() is { } row) { e.Handled = true; await Guard(() => Edit(row)); } };
        tableHost.Children.Add(table);
        table.SelectionChanged += (_, _) => { if (!renderingPage) UpdateEmployeePreview(); };
        table.SizeChanged += (_, e) => { if (e.WidthChanged) FitPrimaryColumns(); };

        AutomationProperties.SetName(search, "Tìm nhân viên hoặc nội dung");
        AutomationProperties.SetName(table, "Danh sách kết quả");

        emptyState = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed, IsHitTestVisible = false };
        tableHost.Children.Add(emptyState);
        emptyState.Children.Add(Ui.IconBadge("\uE8A5", Ui.Accent, Ui.Mint, 48, 22, 14));
        emptyLabel = Ui.Text("Chưa có dữ liệu", 14, Ui.Ink, true);
        emptyLabel.HorizontalAlignment = HorizontalAlignment.Center;
        emptyLabel.Margin = new Thickness(0, 12, 0, 4);
        emptyState.Children.Add(emptyLabel);
        var emptySub = Ui.Text("Thử đổi bộ lọc hoặc bấm nút Thêm mới ở góc trên bên phải.", 12, Ui.Muted);
        emptySub.HorizontalAlignment = HorizontalAlignment.Center;
        emptyState.Children.Add(emptySub);
    }

    static DataGridRow? FindRow(DependencyObject? item) {
        while (item != null) {
            if (item is WpfButton) return null;
            if (item is DataGridRow row) return row;
            item = item is Visual || item is System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(item) : (item as FrameworkContentElement)?.Parent;
        }
        return null;
    }

    Button NavButton(string key, string label, Action action) {
        var (glyph, color, fill, title) = NavMeta(key, label);
        var dock = new DockPanel { VerticalAlignment = VerticalAlignment.Center };
        var indicator = new Border { Width = 3, Height = 18, CornerRadius = new CornerRadius(2), Background = Brushes.Transparent, Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(indicator, Dock.Left);
        dock.Children.Add(indicator);

        var iconBox = Ui.IconBadge(glyph, color, fill, 24, 12.5, 6);
        iconBox.Margin = new Thickness(0, 0, 9, 0);
        DockPanel.SetDock(iconBox, Dock.Left);
        dock.Children.Add(iconBox);

        var text = Ui.Text(title, 12.2, "#334155");
        text.TextTrimming = TextTrimming.CharacterEllipsis;
        dock.Children.Add(text);

        var button = Button("", action);
        button.Content = dock;
        button.Tag = key;
        button.Margin = new Thickness(0, 0, 0, 2);
        button.Padding = new Thickness(4, 4, 8, 4);
        button.MinHeight = 33;
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        button.BorderThickness = new Thickness(0);
        button.Background = Brushes.Transparent;
        AutomationProperties.SetName(button, title);
        return button;
    }

    void UpdateNavigation() {
        foreach (var (key, b) in navigation) {
            var active = key == kind;
            b.Background = active ? Ui.Brush(Ui.RailActive) : Brushes.Transparent;
            if (b.Content is DockPanel dock && dock.Children.Count >= 3) {
                if (dock.Children[0] is Border indicator) indicator.Background = active ? Ui.Brush(Ui.Accent) : Brushes.Transparent;
                if (dock.Children[2] is TextBlock text) {
                    text.Foreground = Ui.Brush(active ? Ui.AccentDark : "#334155");
                    text.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
                }
            }
        }
        var activeSuite = SuiteForPage(kind);
        foreach (var (suiteKey, tab) in suiteTabs) {
            var active = suiteKey == activeSuite;
            tab.Bar.Background = active ? Ui.Brush(Ui.Accent) : Brushes.Transparent;
            tab.Label.Foreground = Ui.Brush(active ? Ui.Accent : "#475569");
            tab.Label.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
        }
        breadcrumb.Text = preferences.AppName + "  /  " + (kind == "dashboard" ? "Tổng quan điều hành" : Schema.Names[kind]);
    }

    void ConfigureDashboardLayout() {
        var isDash = kind == "dashboard";
        if (isDash) {
            if (recordHost.Children.Contains(listCard)) recordHost.Children.Remove(listCard);
            if (dashboardTableHost.Child != listCard) dashboardTableHost.Child = listCard;
            recordHost.Visibility = Visibility.Collapsed;
            dashboardScroll.Visibility = Visibility.Visible;
        } else {
            if (dashboardTableHost.Child == listCard) dashboardTableHost.Child = null;
            if (!recordHost.Children.Contains(listCard)) recordHost.Children.Add(listCard);
            dashboardScroll.Visibility = Visibility.Collapsed;
            recordHost.Visibility = Visibility.Visible;
        }
    }

    void ScrollDashboardToAlerts() {
        if (kind != "dashboard") return;
        _ = Dispatcher.InvokeAsync(() => {
            if (kind == "dashboard") dashboardTableHost.BringIntoView();
        }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    void UpdateAnalyticsVisibility() {
        var height = Content is FrameworkElement fe && fe.ActualHeight > 0 ? fe.ActualHeight : ActualHeight;
        var compact = height < 700;
        ConfigureDashboardLayout();
        cards.Visibility = cards.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        analytics.Visibility = kind == "dashboard" && showDistribution ? Visibility.Visible : Visibility.Collapsed;
        dashboardTableHost.Height = compact ? 295 : 350;
        summary.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        breadcrumb.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        table.RowHeight = compact ? 38 : 44;
        foreach (Button button in cards.Children) {
            button.Padding = compact ? new Thickness(12, 9, 12, 9) : new Thickness(15, 12, 15, 11);
            if (button.Content is DockPanel outer && outer.Children.Count > 1 && outer.Children[1] is Grid grid && grid.Children[0] is StackPanel labels) {
                ((TextBlock)labels.Children[1]).FontSize = compact ? 21 : 24;
                if (labels.Children.Count > 2) labels.Children[2].Visibility = Visibility.Visible;
            }
        }
    }

    void SetPageActions() {
        UpdateNavigation(); UpdateAnalyticsVisibility();
        addButton.Visibility = role == "viewer" || kind is "audit" or "dashboard" ? Visibility.Collapsed : Visibility.Visible;
        addButton.Content = kind switch {
            "employees" => "+  Thêm nhân viên", "candidates" => "+  Thêm ứng viên", "contracts" => "+  Lập hợp đồng",
            "statuses" => "+  Thay đổi công tác", "leaves" => "+  Đăng ký nghỉ phép", "overtime" => "+  Đăng ký tăng ca",
            "salary" => "+  Điều chỉnh lương", "advances" => "+  Đề nghị tạm ứng",
            "discipline" => "+  Khen thưởng / Kỷ luật", "dependents" => "+  Thêm người thân",
            "assets" => "+  Cấp phát tài sản", "training" => "+  Thêm đào tạo", "reviews" => "+  Lập đánh giá",
            "files" => "+  Thêm tài liệu", _ => "+  Thêm tài khoản"
        };
        toolbar.Visibility = Visibility.Visible;
        editButton.Visibility = kind is "dashboard" or "employees" || IsEmployeeModule(kind) ? Visibility.Collapsed : Visibility.Visible;
        convertButton.Visibility = kind == "candidates" && role != "viewer" ? Visibility.Visible : Visibility.Collapsed;
        offerButton.Visibility = kind == "candidates" && role != "viewer" ? Visibility.Visible : Visibility.Collapsed;
        reportButton.Visibility = Visibility.Collapsed;
        dashboardReportButton.Visibility = kind == "dashboard" && role != "viewer" ? Visibility.Visible : Visibility.Collapsed;
        importButton.Visibility = kind == "employees" && role != "viewer" ? Visibility.Visible : Visibility.Collapsed;
        exportButton.Visibility = role != "viewer" ? Visibility.Visible : Visibility.Collapsed;
        downloadButton.Visibility = kind == "files" ? Visibility.Visible : Visibility.Collapsed;
        departmentFilter.Visibility = kind is "users" or "audit" ? Visibility.Collapsed : Visibility.Visible;
        distributionButton.Visibility = kind == "dashboard" ? Visibility.Visible : Visibility.Collapsed;
        editButton.Content = kind == "employees" ? "Mở hồ sơ" : "Mở chi tiết";
        listTitle.Text = kind == "dashboard" ? "Trung tâm Nhắc việc & Cảnh báo ưu tiên" : "Danh sách " + (kind == "employees" ? "nhân viên" : kind == "contracts" ? "hợp đồng" : kind == "candidates" ? "ứng viên" : kind == "users" ? "tài khoản" : "bản ghi");
        ConfigureEmployeeView();
    }

    void UpdateResultSummary(int count) {
        emptyState.Visibility = count == 0 ? Visibility.Visible : Visibility.Collapsed;
        emptyLabel.Text = kind == "dashboard" && rows.Count == 0 ? "Không có nhắc việc cần xử lý" : rows.Count == 0 ? "Chưa có dữ liệu" : "Không tìm thấy kết quả";
        resultCount.Text = $"Hiển thị {count:N0} / {rows.Count:N0} bản ghi" + (loadedAt == "" ? "" : "  ·  Cập nhật " + loadedAt);
    }

    void AddMetric(string label, int value, string note, string glyph, string color, string tint, Func<Task> action, string? displayText = null) {
        var outer = new DockPanel();
        var topAccent = new Border { Height = 3, Background = Ui.Brush(color), CornerRadius = new CornerRadius(2), Margin = new Thickness(-2, -2, -2, 8) };
        DockPanel.SetDock(topAccent, Dock.Top);
        outer.Children.Add(topAccent);

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        outer.Children.Add(grid);

        var stack = new StackPanel();
        grid.Children.Add(stack);
        stack.Children.Add(Ui.Text(label, 11.5, Ui.Muted, true));
        var shown = displayText ?? value.ToString("N0");
        var number = Ui.Text(shown, 25, Ui.Ink, true);
        number.Margin = new Thickness(0, 3, 0, 2);
        number.TextTrimming = TextTrimming.CharacterEllipsis;
        stack.Children.Add(number);
        var noteText = Ui.Text(note, 11, color, true);
        noteText.TextTrimming = TextTrimming.CharacterEllipsis;
        stack.Children.Add(noteText);

        var iconBox = Ui.IconBadge(glyph, color, tint, 38, 17, 10);
        iconBox.VerticalAlignment = VerticalAlignment.Top;
        iconBox.Margin = new Thickness(8, 2, 0, 0);
        Grid.SetColumn(iconBox, 1);
        grid.Children.Add(iconBox);

        var button = Button("", async () => await Guard(action));
        button.Content = outer;
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        button.VerticalContentAlignment = VerticalAlignment.Stretch;
        button.Background = Brushes.White;
        button.BorderBrush = Ui.Brush("#E6EAF2");
        button.Margin = new Thickness(0, 0, 10, 0);
        button.Padding = new Thickness(14, 11, 14, 10);
        button.Effect = Ui.SoftShadow(12, 2, 0.05);
        AutomationProperties.SetName(button, label + ": " + shown);
        cards.Visibility = Visibility.Visible;
        cards.Children.Add(button);
    }

    DataGridTemplateColumn OpenRowColumn() {
        var open = new FrameworkElementFactory(typeof(Button));
        open.SetValue(ContentControl.ContentProperty, "Mở ›");
        open.SetValue(MarginProperty, new Thickness(0));
        open.SetValue(PaddingProperty, new Thickness(8, 3, 8, 3));
        open.SetValue(MinHeightProperty, 26d);
        open.SetValue(FontSizeProperty, 11.5);
        open.SetValue(ForegroundProperty, Ui.Brush(Ui.Accent));
        open.SetValue(BackgroundProperty, Ui.Brush(Ui.Mint));
        open.SetValue(BorderThicknessProperty, new Thickness(0));
        open.SetValue(AutomationProperties.NameProperty, kind == "dashboard" ? "Mở nhắc việc" : "Mở hồ sơ nhân viên");
        open.AddHandler(WpfButton.ClickEvent, new RoutedEventHandler(async (sender, _) => {
            if (sender is Button { DataContext: DataRowView row } && table.Items.Contains(row)) {
                table.SelectedItem = row;
                if (Selected() is { } selected) await Guard(() => Edit(selected));
            }
        }));
        return new DataGridTemplateColumn { Header = IsEmployeeModule(kind) ? "Hồ sơ" : "", Width = 72, CanUserSort = false, CellTemplate = new DataTemplate { VisualTree = open } };
    }

    void FitPrimaryColumns() {
        if (kind is not ("dashboard" or "employees") || table.ActualWidth <= 0 || table.Columns.Count < 2) return;
        var columns = table.Columns.Take(table.Columns.Count - 1).Where(column => column.Visibility == Visibility.Visible).ToArray();
        var actionWidth = table.Columns[^1].Visibility == Visibility.Visible ? table.Columns[^1].Width.Value : 0;
        var extra = Math.Max(0, table.ActualWidth - SystemParameters.VerticalScrollBarWidth - actionWidth - 2 - columns.Sum(column => column.MinWidth));
        var weights = columns.Select(column => column.SortMemberPath switch {
            "[name]" or "[employeeName]" or "[title]" => 2d,
            "[position]" => 1.8,
            "[code]" or "[status]" => .55,
            _ => 1d
        }).ToArray();
        var totalWeight = weights.Sum();
        for (var index = 0; index < columns.Length; index++) columns[index].Width = new DataGridLength(columns[index].MinWidth + extra * weights[index] / totalWeight);
    }
}
