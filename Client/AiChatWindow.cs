using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace BaoLai.Client;

/// <summary>
/// Integrated AI HRM Assistant window with real-time SSE streaming, rich Markdown formatting,
/// Gemini Fast Mode, Groq ultra-fast free tier, OpenAI, Claude, and Ollama local support.
/// </summary>
public sealed class AiChatWindow : Window
{
    readonly string role;
    readonly string username;
    readonly AiSettingsStore store;
    readonly AiAssistantService ai;
    readonly bool ownsAi;
    readonly List<AiChatMessage> history = [];

    string appName;
    JsonObject? dashboard;
    IReadOnlyList<JsonObject> employees;
    string currentPage;
    CancellationTokenSource? activeRequest;
    bool loadingProviderUi;
    bool settingsVisible;

    // Header controls
    TextBlock subtitleText = new();
    Border statusPill = new();
    TextBlock statusPillText = new();
    CheckBox contextToggle = new();
    Button settingsToggleBtn = new();

    // Chat controls
    ScrollViewer chatScroll = new();
    StackPanel messagesPanel = new();
    TextBox inputBox = new();
    Button sendBtn = new();
    Button stopBtn = new();

    // Settings drawer controls
    Border settingsDrawer = new();
    ColumnDefinition drawerColumn = new();
    ComboBox providerCombo = new();
    TextBlock pricingNoteText = new();
    Button portalBtn = new();
    StackPanel customPresetRow = new();
    ComboBox modelCombo = new();
    Button refreshModelsBtn = new();
    CheckBox fastModeCheck = new();
    PasswordBox apiKeyBox = new();
    TextBlock apiKeyStatus = new();
    TextBox baseUrlBox = new();
    TextBlock settingsFeedback = new();
    Button testConnBtn = new();

    public AiChatWindow(
        string role,
        string username,
        string appName,
        string configFolder,
        JsonObject? dashboard,
        IReadOnlyList<JsonObject>? employees,
        string currentPage = "",
        AiAssistantService? service = null)
    {
        this.role = role;
        this.username = username;
        this.appName = string.IsNullOrWhiteSpace(appName) ? Ui.AppName : appName.Trim();
        this.dashboard = dashboard;
        this.employees = employees ?? [];
        this.currentPage = currentPage;
        store = new AiSettingsStore(configFolder);
        if (service != null) { ai = service; ownsAi = false; }
        else { ai = new AiAssistantService(); ownsAi = true; }

        Style = (Style)Application.Current.FindResource(typeof(Window));
        Icon = Ui.AppIcon;
        Title = $"Trợ lý AI — {this.appName}";
        Width = 1040;
        Height = 720;
        MinWidth = 760;
        MinHeight = 520;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        BuildLayout();
        settingsVisible = !store.HasReadyProvider();
        ApplyDrawerVisibility();
        LoadProviderIntoForm(store.ActiveProvider);
        UpdateStatusPill();
        RenderWelcomeIfEmpty();
    }

    public void RefreshContext(JsonObject? latestDashboard, IReadOnlyList<JsonObject>? latestEmployees, string page)
    {
        dashboard = latestDashboard ?? dashboard;
        employees = latestEmployees ?? employees;
        currentPage = page;
    }

    public void UpdateAppName(string newAppName)
    {
        var resolved = string.IsNullOrWhiteSpace(newAppName) ? Ui.AppName : newAppName.Trim();
        appName = resolved;
        Title = $"Trợ lý AI — {appName}";
        Icon = Ui.AppIcon;
        subtitleText.Text = $"Gemini (Miễn phí) · Groq (Siêu nhanh 1–2s) · ChatGPT · Claude · Ollama · {appName}";
        if (history.Count == 0) RenderWelcomeIfEmpty();
    }

    protected override void OnClosed(EventArgs e)
    {
        activeRequest?.Cancel();
        activeRequest?.Dispose();
        if (ownsAi) ai.Dispose();
        base.OnClosed(e);
    }

    void BuildLayout()
    {
        var root = new DockPanel { Background = Ui.Brush(Ui.Canvas) };
        Content = root;

        // 1. Top Header Bar
        var header = new Border
        {
            Background = Brushes.White,
            BorderBrush = Ui.Brush(Ui.Line),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(18, 12, 18, 12),
            Effect = Ui.SoftShadow(10, 1, 0.04)
        };
        DockPanel.SetDock(header, Dock.Top);
        root.Children.Add(header);

        var headerDock = new DockPanel();
        header.Child = headerDock;

        // Right controls
        var headerActions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(headerActions, Dock.Right);
        headerDock.Children.Add(headerActions);

        contextToggle = new CheckBox
        {
            Content = "Đọc dữ liệu tổng hợp HRM",
            IsChecked = store.IncludeHrmContext,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 12, 0),
            FontSize = 12,
            Foreground = Ui.Brush("#334155"),
            ToolTip = "Tự động tuân thủ phân quyền tài khoản và ẩn toàn bộ CCCD, số tài khoản ngân hàng, MST, số BHXH, SĐT, Email. Bỏ tích khi chỉ soạn mẫu văn bản để phản hồi nhanh hơn nữa."
        };
        contextToggle.Click += (_, _) =>
        {
            store.IncludeHrmContext = contextToggle.IsChecked == true;
            store.Save();
            if (history.Count == 0) RenderWelcomeIfEmpty();
        };
        headerActions.Children.Add(contextToggle);

        settingsToggleBtn = MakeButton("⚙ Cấu hình API", () =>
        {
            settingsVisible = !settingsVisible;
            ApplyDrawerVisibility();
        });
        settingsToggleBtn.Margin = new Thickness(0, 0, 8, 0);
        AutomationProperties.SetName(settingsToggleBtn, "Cấu hình API AI");
        headerActions.Children.Add(settingsToggleBtn);

        var newChatBtn = MakeButton("Cuộc trò chuyện mới", ClearConversation);
        newChatBtn.Margin = new Thickness(0);
        headerActions.Children.Add(newChatBtn);

        // Left title + provider status
        var titleRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        headerDock.Children.Add(titleRow);

        var iconBox = new Border
        {
            Width = 36,
            Height = 36,
            CornerRadius = new CornerRadius(10),
            Background = Ui.Gradient("#2563EB", "#0284C7", 135),
            Margin = new Thickness(0, 0, 11, 0),
            Child = Ui.Icon("\uE8BD", 17, "#FFFFFF")
        };
        titleRow.Children.Add(iconBox);

        var titleStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var titleLine = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        titleLine.Children.Add(Ui.Text("Trợ lý AI nhân sự", 15.5, Ui.Ink, true));
        statusPillText = Ui.Text("", 11, "#047857", true);
        statusPill = new Border
        {
            Background = Ui.Brush("#ECFDF5"),
            BorderBrush = Ui.Brush("#A7F3D0"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(8, 2, 8, 2),
            Margin = new Thickness(10, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = statusPillText
        };
        titleLine.Children.Add(statusPill);
        titleStack.Children.Add(titleLine);

        subtitleText = Ui.Text($"Gemini (Miễn phí) · Groq (Siêu nhanh 1–2s) · ChatGPT · Claude · Ollama · {appName}", 11.5, Ui.Muted);
        subtitleText.Margin = new Thickness(0, 2, 0, 0);
        titleStack.Children.Add(subtitleText);
        titleRow.Children.Add(titleStack);

        // 2. Main Body: Chat Pane (Left) + Collapsible Settings Drawer (Right)
        var body = new Grid();
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        drawerColumn = new ColumnDefinition { Width = new GridLength(360) };
        body.ColumnDefinitions.Add(drawerColumn);
        root.Children.Add(body);

        // Left Chat Column
        var chatArea = new DockPanel { Background = Ui.Brush("#F8FAFC") };
        Grid.SetColumn(chatArea, 0);
        body.Children.Add(chatArea);

        // Composer at bottom
        var composerBorder = new Border
        {
            Background = Brushes.White,
            BorderBrush = Ui.Brush(Ui.Line),
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(16, 12, 16, 12)
        };
        DockPanel.SetDock(composerBorder, Dock.Bottom);
        chatArea.Children.Add(composerBorder);

        var composerStack = new StackPanel();
        composerBorder.Child = composerStack;

        var inputDock = new DockPanel();
        composerStack.Children.Add(inputDock);

        var sendPanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(10, 0, 0, 0) };
        DockPanel.SetDock(sendPanel, Dock.Right);
        inputDock.Children.Add(sendPanel);

        stopBtn = MakeButton("■ Dừng", () => activeRequest?.Cancel());
        stopBtn.Background = Ui.Brush("#FEF2F2");
        stopBtn.Foreground = Ui.Brush("#DC2626");
        stopBtn.BorderBrush = Ui.Brush("#FECACA");
        stopBtn.Visibility = Visibility.Collapsed;
        stopBtn.Margin = new Thickness(0, 0, 6, 0);
        sendPanel.Children.Add(stopBtn);

        sendBtn = MakeButton("Gửi ➤", async () => await SendCurrentInput(), primary: true);
        sendBtn.MinWidth = 86;
        sendBtn.MinHeight = 42;
        sendBtn.Margin = new Thickness(0);
        AutomationProperties.SetName(sendBtn, "Gửi câu hỏi AI");
        sendPanel.Children.Add(sendBtn);

        inputBox = new TextBox
        {
            MinHeight = 42,
            MaxHeight = 120,
            TextWrapping = TextWrapping.Wrap,
            AcceptsReturn = true,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalContentAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0),
            Padding = new Thickness(11, 8, 11, 8),
            ToolTip = "Nhập câu hỏi (Enter để gửi, Shift+Enter xuống dòng)"
        };
        AutomationProperties.SetName(inputBox, "Ô nhập câu hỏi Trợ lý AI");
        inputBox.PreviewKeyDown += async (_, e) =>
        {
            if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None)
            {
                e.Handled = true;
                await SendCurrentInput();
            }
        };
        inputDock.Children.Add(inputBox);

        var composerHint = Ui.Text("Enter để gửi · Shift+Enter xuống dòng · Chữ chạy trực tiếp (Streaming) · Tự động ẩn CCCD, STK, MST, BHXH, SĐT & Email.", 11, Ui.Muted);
        composerHint.Margin = new Thickness(2, 6, 0, 0);
        composerHint.TextWrapping = TextWrapping.Wrap;
        composerStack.Children.Add(composerHint);

        // Chat message list scroll
        messagesPanel = new StackPanel { Margin = new Thickness(18, 16, 18, 16) };
        chatScroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = messagesPanel
        };
        chatArea.Children.Add(chatScroll);

        // Right Settings Drawer
        BuildSettingsDrawer();
        Grid.SetColumn(settingsDrawer, 1);
        body.Children.Add(settingsDrawer);
    }

    void BuildSettingsDrawer()
    {
        settingsDrawer = new Border
        {
            Background = Brushes.White,
            BorderBrush = Ui.Brush(Ui.Line),
            BorderThickness = new Thickness(1, 0, 0, 0)
        };

        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        settingsDrawer.Child = scroll;

        var panel = new StackPanel { Margin = new Thickness(16, 16, 16, 18) };
        scroll.Content = panel;

        var titleDock = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        var closeDrawerBtn = MakeButton("✕", () => { settingsVisible = false; ApplyDrawerVisibility(); });
        closeDrawerBtn.Padding = new Thickness(8, 3, 8, 3);
        closeDrawerBtn.MinHeight = 26;
        closeDrawerBtn.Margin = new Thickness(0);
        DockPanel.SetDock(closeDrawerBtn, Dock.Right);
        titleDock.Children.Add(closeDrawerBtn);
        titleDock.Children.Add(Ui.Text("Cấu hình API AI", 15, Ui.Ink, true));
        panel.Children.Add(titleDock);

        // Provider selector
        panel.Children.Add(FieldLabel("Nhà cung cấp AI"));
        providerCombo = new ComboBox { Margin = new Thickness(0, 0, 0, 10) };
        AutomationProperties.SetName(providerCombo, "Nhà cung cấp AI");
        foreach (var info in AiAssistantService.AllProviders)
            providerCombo.Items.Add(new ComboBoxItem { Content = info.DisplayName, Tag = info.Provider });
        providerCombo.SelectionChanged += (_, _) =>
        {
            if (loadingProviderUi) return;
            LoadProviderIntoForm(SelectedProvider());
        };
        panel.Children.Add(providerCombo);

        // Provider pricing/speed note box
        var noteCard = new Border
        {
            Background = Ui.Brush("#EFF6FF"),
            BorderBrush = Ui.Brush("#BFDBFE"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(9),
            Padding = new Thickness(11, 9, 11, 9),
            Margin = new Thickness(0, 0, 0, 12)
        };
        var noteStack = new StackPanel();
        noteCard.Child = noteStack;
        pricingNoteText = Ui.Text("", 11.5, "#1E3A8A");
        pricingNoteText.TextWrapping = TextWrapping.Wrap;
        pricingNoteText.LineHeight = 17;
        noteStack.Children.Add(pricingNoteText);

        portalBtn = MakeButton("Lấy API Key ↗", () =>
        {
            var url = AiAssistantService.GetInfo(SelectedProvider()).PortalUrl;
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
            catch (Exception ex) { settingsFeedback.Text = ex.Message; settingsFeedback.Foreground = Ui.Brush("#DC2626"); }
        });
        portalBtn.Margin = new Thickness(0, 8, 0, 0);
        portalBtn.Padding = new Thickness(10, 4, 10, 4);
        portalBtn.MinHeight = 28;
        portalBtn.HorizontalAlignment = HorizontalAlignment.Left;
        noteStack.Children.Add(portalBtn);
        panel.Children.Add(noteCard);

        // Quick presets for Custom provider (Ollama / OpenRouter)
        customPresetRow = new StackPanel { Margin = new Thickness(0, 0, 0, 10), Visibility = Visibility.Collapsed };
        customPresetRow.Children.Add(FieldLabel("Cài nhanh endpoint chuẩn OpenAI"));
        var presetWrap = new WrapPanel();
        void AddPreset(string label, string url, string model)
        {
            var b = MakeButton(label, () =>
            {
                baseUrlBox.Text = url;
                modelCombo.Text = model;
                settingsFeedback.Text = $"Đã điền mẫu {label}. Bấm 'Lưu cấu hình' để áp dụng.";
                settingsFeedback.Foreground = Ui.Brush(Ui.Accent);
            });
            b.Padding = new Thickness(8, 4, 8, 4);
            b.MinHeight = 26;
            b.FontSize = 11.5;
            b.Margin = new Thickness(0, 0, 6, 6);
            presetWrap.Children.Add(b);
        }
        AddPreset("Ollama cục bộ (0đ)", "http://localhost:11434/v1", "qwen2.5:7b");
        AddPreset("OpenRouter (Free)", "https://openrouter.ai/api/v1", "google/gemini-2.0-flash-exp:free");
        customPresetRow.Children.Add(presetWrap);
        panel.Children.Add(customPresetRow);

        // Model selector + Refresh list
        panel.Children.Add(FieldLabel("Model AI (chọn hoặc gõ mã model)"));
        var modelDock = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        refreshModelsBtn = MakeButton("↻ Tải DS", async () => await RefreshModelsFromApi());
        refreshModelsBtn.Padding = new Thickness(9, 4, 9, 4);
        refreshModelsBtn.MinHeight = 34;
        refreshModelsBtn.Margin = new Thickness(6, 0, 0, 0);
        refreshModelsBtn.ToolTip = "Gọi API lấy danh sách model đang hỗ trợ";
        DockPanel.SetDock(refreshModelsBtn, Dock.Right);
        modelDock.Children.Add(refreshModelsBtn);

        modelCombo = new ComboBox { IsEditable = true, Margin = new Thickness(0), MinHeight = 34 };
        AutomationProperties.SetName(modelCombo, "Model AI");
        modelDock.Children.Add(modelCombo);
        panel.Children.Add(modelDock);

        // Fast mode toggle (reduces Gemini thinking delay from 60s -> ~2-4s)
        fastModeCheck = new CheckBox
        {
            Content = "⚡ Trả lời nhanh (giảm thời gian suy nghĩ Gemini)",
            IsChecked = store.FastMode,
            FontSize = 12,
            Foreground = Ui.Brush("#047857"),
            Margin = new Thickness(0, 0, 0, 10),
            ToolTip = "Đặt mức suy luận minimal/low cho Gemini để tránh chờ 45–60 giây suy nghĩ ngầm trước khi xuất chữ."
        };
        panel.Children.Add(fastModeCheck);

        // API Key input
        panel.Children.Add(FieldLabel("API Key (để trống nếu giữ nguyên key đã lưu)"));
        apiKeyBox = new PasswordBox { Margin = new Thickness(0, 0, 0, 4) };
        AutomationProperties.SetName(apiKeyBox, "API Key AI");
        panel.Children.Add(apiKeyBox);

        apiKeyStatus = Ui.Text("", 11, Ui.Muted);
        apiKeyStatus.Margin = new Thickness(0, 0, 0, 10);
        apiKeyStatus.TextWrapping = TextWrapping.Wrap;
        panel.Children.Add(apiKeyStatus);

        // Base URL
        panel.Children.Add(FieldLabel("Địa chỉ API (Base URL)"));
        baseUrlBox = new TextBox { Margin = new Thickness(0, 0, 0, 12) };
        AutomationProperties.SetName(baseUrlBox, "Địa chỉ API AI");
        panel.Children.Add(baseUrlBox);

        // Action buttons
        var btnRow = new WrapPanel { Margin = new Thickness(0, 2, 0, 8) };
        var saveBtn = MakeButton("Lưu cấu hình", () => SaveSettingsFromForm(collapseIfReady: true), primary: true);
        saveBtn.Margin = new Thickness(0, 0, 6, 6);
        btnRow.Children.Add(saveBtn);

        testConnBtn = MakeButton("Kiểm tra kết nối", async () => await TestConnectionFromForm());
        testConnBtn.Margin = new Thickness(0, 0, 6, 6);
        btnRow.Children.Add(testConnBtn);

        var clearKeyBtn = MakeButton("Xóa key", () =>
        {
            var provider = SelectedProvider();
            store.ClearProviderKey(provider);
            apiKeyBox.Password = "";
            LoadProviderIntoForm(provider);
            UpdateStatusPill();
            settingsFeedback.Text = $"Đã xóa API Key của {AiAssistantService.GetInfo(provider).ShortName}.";
            settingsFeedback.Foreground = Ui.Brush("#B45309");
        });
        clearKeyBtn.Margin = new Thickness(0, 0, 0, 6);
        btnRow.Children.Add(clearKeyBtn);
        panel.Children.Add(btnRow);

        settingsFeedback = Ui.Text("", 11.5, Ui.Muted);
        settingsFeedback.TextWrapping = TextWrapping.Wrap;
        settingsFeedback.Margin = new Thickness(0, 0, 0, 10);
        panel.Children.Add(settingsFeedback);

        var secCard = new Border
        {
            Background = Ui.Brush("#F8FAFC"),
            BorderBrush = Ui.Brush("#E2E8F0"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 8, 10, 8)
        };
        var secText = Ui.Text("Bảo mật: API Key được mã hóa bằng Windows DPAPI trên riêng tài khoản Windows này, không lưu vào CSDL SQLite hay Google Sheets và tự động xóa khi chạy Lam-Sach-Du-Lieu.cmd.", 11, Ui.Muted);
        secText.TextWrapping = TextWrapping.Wrap;
        secText.LineHeight = 16;
        secCard.Child = secText;
        panel.Children.Add(secCard);
    }

    AiProvider SelectedProvider() =>
        providerCombo.SelectedItem is ComboBoxItem { Tag: AiProvider p } ? p : store.ActiveProvider;

    void LoadProviderIntoForm(AiProvider provider)
    {
        loadingProviderUi = true;
        try
        {
            var info = AiAssistantService.GetInfo(provider);
            var cfg = store.GetConfig(provider);

            for (var i = 0; i < providerCombo.Items.Count; i++)
            {
                if (providerCombo.Items[i] is ComboBoxItem { Tag: AiProvider tag } && tag == provider)
                {
                    providerCombo.SelectedIndex = i;
                    break;
                }
            }

            pricingNoteText.Text = info.PricingNote;
            portalBtn.Content = info.PortalLabel + " ↗";
            customPresetRow.Visibility = provider == AiProvider.Custom ? Visibility.Visible : Visibility.Collapsed;
            fastModeCheck.Visibility = provider == AiProvider.Gemini ? Visibility.Visible : Visibility.Collapsed;
            fastModeCheck.IsChecked = store.FastMode;

            modelCombo.Items.Clear();
            foreach (var preset in info.PresetModels)
                modelCombo.Items.Add(preset);
            modelCombo.Text = cfg.Model;

            baseUrlBox.Text = cfg.BaseUrl;
            baseUrlBox.IsReadOnly = provider != AiProvider.Custom;
            baseUrlBox.Background = Ui.Brush(provider == AiProvider.Custom ? "#FFFFFF" : "#F8FAFC");

            apiKeyBox.Password = "";
            if (!string.IsNullOrWhiteSpace(cfg.ApiKey))
            {
                var masked = cfg.ApiKey.Length > 8 ? cfg.ApiKey[..4] + "••••" + cfg.ApiKey[^4..] : "••••••••";
                apiKeyStatus.Text = $"✓ Đã lưu khóa mã hóa DPAPI ({masked}). Chỉ cần nhập mới khi muốn thay đổi.";
                apiKeyStatus.Foreground = Ui.Brush("#047857");
            }
            else if (!info.RequiresApiKey)
            {
                apiKeyStatus.Text = "Không bắt buộc với Ollama cục bộ (nhập API Key nếu dùng OpenRouter).";
                apiKeyStatus.Foreground = Ui.Brush("#0284C7");
            }
            else
            {
                apiKeyStatus.Text = "Chưa có API Key. Dán khóa vào ô trên rồi bấm Lưu cấu hình.";
                apiKeyStatus.Foreground = Ui.Brush("#B45309");
            }
            settingsFeedback.Text = "";
        }
        finally { loadingProviderUi = false; }
    }

    void ApplyDrawerVisibility()
    {
        settingsDrawer.Visibility = settingsVisible ? Visibility.Visible : Visibility.Collapsed;
        drawerColumn.Width = settingsVisible ? new GridLength(360) : new GridLength(0);
        settingsToggleBtn.Background = Ui.Brush(settingsVisible ? "#EBF3FF" : "#FFFFFF");
        settingsToggleBtn.BorderBrush = Ui.Brush(settingsVisible ? "#93C5FD" : "#CBD5E1");
        settingsToggleBtn.Foreground = Ui.Brush(settingsVisible ? Ui.Accent : Ui.Ink);
    }

    void UpdateStatusPill()
    {
        var cfg = store.GetConfig();
        var info = AiAssistantService.GetInfo(cfg.Provider);
        var ready = store.HasReadyProvider(cfg.Provider);
        var fastTag = cfg.Provider == AiProvider.Gemini && cfg.FastMode ? " · ⚡Nhanh" : "";
        if (ready)
        {
            statusPillText.Text = $"● {info.ShortName} · {cfg.Model}{fastTag}";
            statusPillText.Foreground = Ui.Brush("#047857");
            statusPill.Background = Ui.Brush("#ECFDF5");
            statusPill.BorderBrush = Ui.Brush("#A7F3D0");
        }
        else
        {
            statusPillText.Text = $"● {info.ShortName} · Chưa có API Key";
            statusPillText.Foreground = Ui.Brush("#B45309");
            statusPill.Background = Ui.Brush("#FFFBEB");
            statusPill.BorderBrush = Ui.Brush("#FDE68A");
        }
    }

    AiProviderConfig BuildEffectiveFormConfig(bool persist)
    {
        var provider = SelectedProvider();
        var info = AiAssistantService.GetInfo(provider);
        var model = string.IsNullOrWhiteSpace(modelCombo.Text) ? info.DefaultModel : modelCombo.Text.Trim();
        var baseUrl = provider == AiProvider.Custom
            ? (string.IsNullOrWhiteSpace(baseUrlBox.Text) ? info.DefaultBaseUrl : baseUrlBox.Text.Trim())
            : info.DefaultBaseUrl;
        var typedKey = apiKeyBox.Password.Trim();
        var existingKey = store.GetConfig(provider).ApiKey;
        var effectiveKey = typedKey.Length > 0 ? typedKey : existingKey;
        var includeContext = contextToggle.IsChecked == true;
        var fastMode = fastModeCheck.IsChecked != false;

        AiAssistantService.NormalizeBaseUrl(provider, baseUrl);
        if (persist)
        {
            store.UpdateProvider(provider, model, typedKey.Length > 0 ? typedKey : null, baseUrl, includeContext, fastMode);
            LoadProviderIntoForm(provider);
            UpdateStatusPill();
        }
        return new AiProviderConfig(provider, model, effectiveKey, baseUrl, includeContext, fastMode);
    }

    void SaveSettingsFromForm(bool collapseIfReady)
    {
        try
        {
            var cfg = BuildEffectiveFormConfig(persist: true);
            settingsFeedback.Text = $"Đã lưu cấu hình {AiAssistantService.GetInfo(cfg.Provider).ShortName} ({cfg.Model}).";
            settingsFeedback.Foreground = Ui.Brush("#047857");
            if (collapseIfReady && store.HasReadyProvider(cfg.Provider))
            {
                settingsVisible = false;
                ApplyDrawerVisibility();
            }
            if (history.Count == 0) RenderWelcomeIfEmpty();
        }
        catch (Exception ex)
        {
            settingsFeedback.Text = ex.Message;
            settingsFeedback.Foreground = Ui.Brush("#DC2626");
        }
    }

    async Task TestConnectionFromForm()
    {
        testConnBtn.IsEnabled = false;
        settingsFeedback.Text = "Đang kiểm tra kết nối tới API AI…";
        settingsFeedback.Foreground = Ui.Brush(Ui.Accent);
        try
        {
            var cfg = BuildEffectiveFormConfig(persist: true);
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(35));
            var reply = await ai.TestConnectionAsync(cfg, cts.Token);
            settingsFeedback.Text = $"✓ Thành công ({reply.Elapsed.TotalSeconds:0.0}s): {reply.Text}";
            settingsFeedback.Foreground = Ui.Brush("#047857");
            UpdateStatusPill();
        }
        catch (Exception ex)
        {
            settingsFeedback.Text = ex.Message;
            settingsFeedback.Foreground = Ui.Brush("#DC2626");
        }
        finally { testConnBtn.IsEnabled = true; }
    }

    async Task RefreshModelsFromApi()
    {
        refreshModelsBtn.IsEnabled = false;
        settingsFeedback.Text = "Đang tải danh sách model từ nhà cung cấp…";
        settingsFeedback.Foreground = Ui.Brush(Ui.Accent);
        try
        {
            var cfg = BuildEffectiveFormConfig(persist: false);
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(25));
            var models = await ai.ListModelsAsync(cfg, cts.Token);
            if (models.Count == 0)
            {
                settingsFeedback.Text = "Không nhận được danh sách model nào; hãy nhập tên model thủ công.";
                settingsFeedback.Foreground = Ui.Brush("#B45309");
                return;
            }
            var current = modelCombo.Text;
            modelCombo.Items.Clear();
            foreach (var m in models) modelCombo.Items.Add(m);
            modelCombo.Text = !string.IsNullOrWhiteSpace(current) && models.Contains(current, StringComparer.OrdinalIgnoreCase)
                ? current
                : models[0];
            settingsFeedback.Text = $"Đã tải {models.Count} model khả dụng.";
            settingsFeedback.Foreground = Ui.Brush("#047857");
        }
        catch (Exception ex)
        {
            settingsFeedback.Text = ex.Message;
            settingsFeedback.Foreground = Ui.Brush("#DC2626");
        }
        finally { refreshModelsBtn.IsEnabled = true; }
    }

    void ClearConversation()
    {
        activeRequest?.Cancel();
        history.Clear();
        messagesPanel.Children.Clear();
        RenderWelcomeIfEmpty();
    }

    void RenderWelcomeIfEmpty()
    {
        if (history.Count > 0) return;
        messagesPanel.Children.Clear();

        var welcome = new StackPanel { MaxWidth = 760, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 12, 0, 0) };
        messagesPanel.Children.Add(welcome);

        var hero = new Border
        {
            Background = Brushes.White,
            BorderBrush = Ui.Brush(Ui.Line),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(20, 18, 20, 18),
            Margin = new Thickness(0, 0, 0, 14),
            Effect = Ui.SoftShadow(14, 3, 0.05)
        };
        var heroStack = new StackPanel();
        hero.Child = heroStack;

        var title = Ui.Text($"Xin chào {username}, tôi là Trợ lý AI của {appName}", 17, Ui.Ink, true);
        title.TextWrapping = TextWrapping.Wrap;
        heroStack.Children.Add(title);

        var desc = Ui.Text(
            store.IncludeHrmContext
                ? (role == "viewer"
                    ? "Đang bật chế độ đọc tóm tắt danh mục nhân sự cơ bản (quyền Chỉ xem — ẩn hoàn toàn lương, đánh giá và thông tin cá nhân nhạy cảm)."
                    : "Đang bật chế độ đọc dữ liệu tổng hợp HRM (nhân sự, phòng ban, nhắc việc, quỹ lương) — tự động ẩn toàn bộ CCCD, tài khoản ngân hàng, MST, BHXH, SĐT & Email.")
                : "Đang ở chế độ Hỏi đáp chung (không gửi dữ liệu công ty ra ngoài) — phù hợp soạn thảo JD, thư mời, thông báo và tra cứu luật lao động.",
            12.5, Ui.Muted);
        desc.TextWrapping = TextWrapping.Wrap;
        desc.Margin = new Thickness(0, 6, 0, 0);
        desc.LineHeight = 19;
        heroStack.Children.Add(desc);

        if (!store.HasReadyProvider())
        {
            var tip = new Border
            {
                Background = Ui.Brush("#FFFBEB"),
                BorderBrush = Ui.Brush("#FDE68A"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(12, 9, 12, 9),
                Margin = new Thickness(0, 12, 0, 0)
            };
            var tipText = Ui.Text("Gợi ý miễn phí & nhanh: chọn Google Gemini (gemini-3.5-flash-lite) hoặc Groq (miễn phí, phản hồi 1–2 giây tại console.groq.com) ở khung Cấu hình API bên phải, hoặc dùng Ollama chạy cục bộ trên máy.", 12, "#92400E");
            tipText.TextWrapping = TextWrapping.Wrap;
            tip.Child = tipText;
            heroStack.Children.Add(tip);
        }

        welcome.Children.Add(hero);

        var promptHeading = Ui.Text("Gợi ý câu hỏi nhanh", 12.5, "#475569", true);
        promptHeading.Margin = new Thickness(2, 0, 0, 8);
        welcome.Children.Add(promptHeading);

        var grid = new UniformGrid { Columns = 2 };
        welcome.Children.Add(grid);

        (string icon, string label, string prompt)[] suggestions = role == "viewer"
            ? [
                ("\uE9D2", "Tóm tắt cơ cấu phòng ban", "Hãy tóm tắt ngắn gọn cơ cấu nhân sự theo phòng ban hiện tại."),
                ("\uE715", "Soạn thông báo nội bộ", "Soạn một thông báo nội bộ chuyên nghiệp gửi toàn thể nhân viên về lịch họp định kỳ tuần tới."),
                ("\uE8A5", "Soạn mẫu mô tả công việc (JD)", "Soạn mẫu mô tả công việc (JD) chuẩn Việt Nam cho vị trí Chuyên viên Hành chính Nhân sự."),
                ("\uE946", "Hỏi Luật Lao động VN", "Tóm tắt các quy định chính về thời gian thử việc và ngày nghỉ phép năm theo Bộ luật Lao động Việt Nam.")
            ]
            : [
                ("\uEA8F", "Tóm tắt việc cần xử lý hôm nay", "Dựa trên dữ liệu HRM hiện tại, hãy tóm tắt những việc cần ưu tiên xử lý hôm nay (hợp đồng sắp hết hạn, thử việc, đơn chờ duyệt, tài sản, chứng chỉ) theo thứ tự khẩn cấp."),
                ("\uE9D2", "Phân tích nhân sự & quỹ lương", "Phân tích nhanh cơ cấu nhân sự theo phòng ban, tình hình biến động tuyển mới/nghỉ việc và phân bổ quỹ lương hiện tại. Đưa ra 3 khuyến nghị thực tế."),
                ("\uE715", "Soạn thư mời phỏng vấn", "Soạn mẫu email thư mời phỏng vấn chuyên nghiệp, thân thiện bằng tiếng Việt (có chỗ điền tên ứng viên, vị trí, thời gian, địa điểm)."),
                ("\uE8A5", "Soạn mẫu JD tuyển dụng", "Soạn mẫu mô tả công việc (JD) chuẩn chuyên nghiệp cho vị trí Nhân viên Kinh doanh B2B gồm nhiệm vụ, yêu cầu và quyền lợi."),
                ("\uE823", "Soạn thông báo nghỉ lễ / chấm công", "Soạn thông báo nội bộ gửi toàn công ty về lịch nghỉ lễ sắp tới và nhắc nhở xác nhận chấm công đúng hạn."),
                ("\uE946", "Tư vấn phép năm & tăng ca OT", "Tóm tắt ngắn gọn quy định tính ngày phép năm theo thâm niên, giới hạn giờ tăng ca (OT) tối đa trong tháng và hệ số lương OT theo Bộ luật Lao động Việt Nam.")
            ];

        foreach (var (glyph, label, prompt) in suggestions)
        {
            var cardContent = new DockPanel();
            var iconChip = new Border
            {
                Width = 30,
                Height = 30,
                CornerRadius = new CornerRadius(8),
                Background = Ui.Brush("#EFF6FF"),
                Margin = new Thickness(0, 0, 10, 0),
                VerticalAlignment = VerticalAlignment.Top,
                Child = Ui.Icon(glyph, 14, Ui.Accent)
            };
            DockPanel.SetDock(iconChip, Dock.Left);
            cardContent.Children.Add(iconChip);

            var textCol = new StackPanel();
            textCol.Children.Add(Ui.Text(label, 12.5, Ui.Ink, true));
            var preview = Ui.Text(prompt, 11.5, Ui.Muted);
            preview.TextWrapping = TextWrapping.Wrap;
            preview.MaxHeight = 34;
            preview.TextTrimming = TextTrimming.CharacterEllipsis;
            preview.Margin = new Thickness(0, 2, 0, 0);
            textCol.Children.Add(preview);
            cardContent.Children.Add(textCol);

            var btn = new Button
            {
                Content = cardContent,
                Background = Brushes.White,
                BorderBrush = Ui.Brush("#E2E8F0"),
                Padding = new Thickness(12, 10, 12, 10),
                Margin = new Thickness(4),
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                VerticalContentAlignment = VerticalAlignment.Top
            };
            var captured = prompt;
            btn.Click += async (_, _) =>
            {
                if (!store.HasReadyProvider())
                {
                    inputBox.Text = captured;
                    settingsVisible = true;
                    ApplyDrawerVisibility();
                    apiKeyBox.Focus();
                    return;
                }
                await SendPromptAsync(captured);
            };
            grid.Children.Add(btn);
        }
    }

    public async Task SendCurrentInput()
    {
        var text = inputBox.Text.Trim();
        if (text.Length == 0 || activeRequest != null) return;
        inputBox.Text = "";
        await SendPromptAsync(text);
    }

    public async Task SendPromptAsync(string promptText)
    {
        if (string.IsNullOrWhiteSpace(promptText) || activeRequest != null) return;

        var cfg = store.GetConfig();
        try
        {
            AiAssistantService.ValidateConfig(cfg);
        }
        catch (Exception ex)
        {
            settingsVisible = true;
            ApplyDrawerVisibility();
            AppendErrorBubble(ex.Message);
            return;
        }

        if (history.Count == 0) messagesPanel.Children.Clear();
        var userMsg = new AiChatMessage("user", promptText.Trim(), DateTime.Now);
        history.Add(userMsg);
        AppendUserBubble(userMsg);

        var liveBubble = CreateStreamingAssistantBubble(cfg);
        var streamBuffer = new StringBuilder();
        var sw = Stopwatch.StartNew();
        long lastUiTick = 0;

        activeRequest = new CancellationTokenSource();
        sendBtn.IsEnabled = false;
        stopBtn.Visibility = Visibility.Visible;

        try
        {
            var systemPrompt = AiAssistantService.BuildSystemPrompt(
                appName,
                role,
                username,
                store.IncludeHrmContext,
                dashboard,
                employees,
                currentPage);

            var reply = await ai.SendChatStreamAsync(
                cfg,
                systemPrompt,
                history,
                delta =>
                {
                    streamBuffer.Append(delta);
                    var nowMs = sw.ElapsedMilliseconds;
                    if (nowMs - lastUiTick >= 55 || streamBuffer.Length <= delta.Length)
                    {
                        lastUiTick = nowMs;
                        var snapshot = streamBuffer.ToString();
                        var sec = sw.Elapsed.TotalSeconds;
                        Dispatcher.BeginInvoke(() =>
                        {
                            liveBubble.UpdateStreaming(snapshot, sec);
                            chatScroll.ScrollToEnd();
                        });
                    }
                },
                activeRequest.Token);

            var botMsg = new AiChatMessage("assistant", reply.Text, DateTime.Now);
            history.Add(botMsg);
            liveBubble.Complete(botMsg, reply);
        }
        catch (OperationCanceledException)
        {
            var partial = streamBuffer.ToString().Trim();
            if (partial.Length > 0)
            {
                var botMsg = new AiChatMessage("assistant", partial + "\n\n*(Đã dừng giữa chừng)*", DateTime.Now);
                history.Add(botMsg);
                liveBubble.Complete(botMsg, new AiReply(botMsg.Content, cfg.Model, cfg.Provider, sw.Elapsed));
            }
            else
            {
                messagesPanel.Children.Remove(liveBubble.Container);
                AppendErrorBubble("Đã dừng yêu cầu theo lệnh của bạn.");
            }
        }
        catch (Exception ex)
        {
            messagesPanel.Children.Remove(liveBubble.Container);
            AppendErrorBubble(ex.Message);
        }
        finally
        {
            activeRequest?.Dispose();
            activeRequest = null;
            sendBtn.IsEnabled = true;
            stopBtn.Visibility = Visibility.Collapsed;
            chatScroll.ScrollToEnd();
        }
    }

    void AppendUserBubble(AiChatMessage msg)
    {
        var outer = new Grid { Margin = new Thickness(60, 0, 0, 12) };
        var bubble = new Border
        {
            Background = Ui.Brush(Ui.Accent),
            CornerRadius = new CornerRadius(14, 14, 3, 14),
            Padding = new Thickness(14, 10, 14, 10),
            HorizontalAlignment = HorizontalAlignment.Right,
            Effect = Ui.SoftShadow(10, 2, 0.08)
        };
        var stack = new StackPanel();
        var text = new TextBox
        {
            Text = msg.Content,
            IsReadOnly = true,
            BorderThickness = new Thickness(0),
            Background = Brushes.Transparent,
            Foreground = Brushes.White,
            FontSize = 13,
            TextWrapping = TextWrapping.Wrap,
            Padding = new Thickness(0),
            Margin = new Thickness(0),
            MinHeight = 0
        };
        stack.Children.Add(text);
        var ts = Ui.Text(msg.Timestamp.ToString("HH:mm"), 10, "#DBEAFE");
        ts.HorizontalAlignment = HorizontalAlignment.Right;
        ts.Margin = new Thickness(0, 4, 0, 0);
        stack.Children.Add(ts);
        bubble.Child = stack;
        outer.Children.Add(bubble);
        messagesPanel.Children.Add(outer);
        chatScroll.ScrollToEnd();
    }

    sealed class LiveAssistantBubble(Grid container, TextBlock metaLabel, RichTextBox richBox, Button copyBtn, string providerShort, string model)
    {
        public Grid Container { get; } = container;
        string finalMarkdown = "";

        public void UpdateStreaming(string partialMarkdown, double elapsedSeconds)
        {
            finalMarkdown = partialMarkdown;
            metaLabel.Text = $"{providerShort} · {model} · Đang trả lời… {elapsedSeconds:0.0}s";
            richBox.Document = BuildMarkdownDocument(partialMarkdown);
        }

        public void Complete(AiChatMessage msg, AiReply reply)
        {
            finalMarkdown = msg.Content;
            metaLabel.Text = $"{AiAssistantService.GetInfo(reply.Provider).ShortName} · {reply.Model} · {reply.Elapsed.TotalSeconds:0.0}s · {msg.Timestamp:HH:mm}";
            richBox.Document = BuildMarkdownDocument(msg.Content);
            copyBtn.Visibility = Visibility.Visible;
        }

        public string CopyText => AiAssistantService.StripMarkdownForCopy(finalMarkdown);
    }

    LiveAssistantBubble CreateStreamingAssistantBubble(AiProviderConfig cfg)
    {
        var info = AiAssistantService.GetInfo(cfg.Provider);
        var outer = new Grid { Margin = new Thickness(0, 0, 40, 12) };
        var card = new Border
        {
            Background = Brushes.White,
            BorderBrush = Ui.Brush("#E2E8F0"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14, 14, 14, 3),
            Padding = new Thickness(15, 11, 15, 12),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Effect = Ui.SoftShadow(10, 2, 0.04)
        };
        var stack = new StackPanel();

        var topMeta = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        var copyBtn = new Button
        {
            Content = "Sao chép",
            Padding = new Thickness(8, 2, 8, 2),
            MinHeight = 24,
            FontSize = 11,
            Margin = new Thickness(10, 0, 0, 0),
            Visibility = Visibility.Collapsed
        };
        DockPanel.SetDock(copyBtn, Dock.Right);
        topMeta.Children.Add(copyBtn);

        var metaLabel = Ui.Text($"{info.ShortName} · {cfg.Model} · Đang kết nối…", 11, Ui.Accent, true);
        metaLabel.VerticalAlignment = VerticalAlignment.Center;
        topMeta.Children.Add(metaLabel);
        stack.Children.Add(topMeta);

        var richBox = new RichTextBox
        {
            IsReadOnly = true,
            IsReadOnlyCaretVisible = false,
            IsDocumentEnabled = true,
            BorderThickness = new Thickness(0),
            Background = Brushes.Transparent,
            Foreground = Ui.Brush(Ui.Ink),
            FontSize = 13,
            Padding = new Thickness(0),
            Margin = new Thickness(0),
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Document = BuildWaitingDocument()
        };
        // Forward mouse wheel scrolling to parent ScrollViewer so chat always scrolls smoothly
        richBox.PreviewMouseWheel += (_, e) =>
        {
            e.Handled = true;
            var forwarded = new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta)
            {
                RoutedEvent = UIElement.MouseWheelEvent,
                Source = richBox
            };
            chatScroll.RaiseEvent(forwarded);
        };
        stack.Children.Add(richBox);

        card.Child = stack;
        outer.Children.Add(card);
        messagesPanel.Children.Add(outer);
        chatScroll.ScrollToEnd();

        var live = new LiveAssistantBubble(outer, metaLabel, richBox, copyBtn, info.ShortName, cfg.Model);
        copyBtn.Click += async (_, _) =>
        {
            try
            {
                Clipboard.SetText(live.CopyText);
                copyBtn.Content = "✓ Đã sao chép";
                await Task.Delay(1500);
                copyBtn.Content = "Sao chép";
            }
            catch { }
        };
        return live;
    }

    static FlowDocument BuildWaitingDocument()
    {
        var doc = new FlowDocument { PagePadding = new Thickness(0), FontFamily = new FontFamily("Segoe UI"), FontSize = 13 };
        var p = new Paragraph { Margin = new Thickness(0) };
        p.Inlines.Add(new Run("Đang chờ phản hồi đầu tiên…") { Foreground = Ui.Brush(Ui.Muted), FontStyle = FontStyles.Italic });
        doc.Blocks.Add(p);
        return doc;
    }

    static FlowDocument BuildMarkdownDocument(string markdown)
    {
        var doc = new FlowDocument
        {
            PagePadding = new Thickness(0),
            FontFamily = new FontFamily("Segoe UI"),
            FontSize = 13,
            LineHeight = 20,
            Foreground = Ui.Brush(Ui.Ink)
        };

        var lines = (markdown ?? "").Replace("\r\n", "\n").Split('\n');
        var inCodeBlock = false;
        var codeBuf = new StringBuilder();

        void FlushCodeBlock()
        {
            if (codeBuf.Length == 0) return;
            var codePara = new Paragraph(new Run(codeBuf.ToString().TrimEnd()))
            {
                FontFamily = new FontFamily("Consolas"),
                FontSize = 12,
                Background = Ui.Brush("#F1F5F9"),
                Foreground = Ui.Brush("#0F172A"),
                Padding = new Thickness(10, 8, 10, 8),
                Margin = new Thickness(0, 4, 0, 8)
            };
            doc.Blocks.Add(codePara);
            codeBuf.Clear();
        }

        foreach (var raw in lines)
        {
            var trimmed = raw.Trim();
            if (trimmed.StartsWith("```", StringComparison.Ordinal))
            {
                if (inCodeBlock) FlushCodeBlock();
                inCodeBlock = !inCodeBlock;
                continue;
            }
            if (inCodeBlock)
            {
                codeBuf.AppendLine(raw);
                continue;
            }
            if (trimmed.Length == 0) continue;

            if (trimmed is "---" or "***" or "___")
            {
                doc.Blocks.Add(new BlockUIContainer(new Border
                {
                    Height = 1,
                    Background = Ui.Brush("#E2E8F0"),
                    Margin = new Thickness(0, 6, 0, 6)
                })
                { Margin = new Thickness(0) });
                continue;
            }

            // Headings (#, ##, ###)
            var hashes = 0;
            while (hashes < trimmed.Length && trimmed[hashes] == '#') hashes++;
            if (hashes is >= 1 and <= 4 && hashes < trimmed.Length && trimmed[hashes] == ' ')
            {
                var headingText = trimmed[(hashes + 1)..].Trim();
                var p = new Paragraph
                {
                    FontSize = hashes == 1 ? 15.5 : hashes == 2 ? 14.5 : 13.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = Ui.Brush(hashes <= 2 ? "#1E3A8A" : "#0F172A"),
                    Margin = new Thickness(0, doc.Blocks.Count == 0 ? 0 : 10, 0, 4)
                };
                AppendFormattedInlines(p.Inlines, headingText);
                doc.Blocks.Add(p);
                continue;
            }

            // Bullet items (- or *)
            if (trimmed.StartsWith("- ", StringComparison.Ordinal) || trimmed.StartsWith("* ", StringComparison.Ordinal) || trimmed.StartsWith("• ", StringComparison.Ordinal))
            {
                var indent = Math.Min(36, (raw.Length - raw.TrimStart().Length) * 6);
                var p = new Paragraph { Margin = new Thickness(12 + indent, 0, 0, 4) };
                p.Inlines.Add(new Run("• ") { Foreground = Ui.Brush(Ui.Accent), FontWeight = FontWeights.Bold });
                AppendFormattedInlines(p.Inlines, trimmed[2..].Trim());
                doc.Blocks.Add(p);
                continue;
            }

            // Numbered items (1. 2. ...)
            var dotIdx = trimmed.IndexOf(". ", StringComparison.Ordinal);
            if (dotIdx is >= 1 and <= 3 && trimmed[..dotIdx].All(char.IsDigit))
            {
                var p = new Paragraph { Margin = new Thickness(10, 0, 0, 4) };
                p.Inlines.Add(new Run(trimmed[..(dotIdx + 2)]) { Foreground = Ui.Brush(Ui.Accent), FontWeight = FontWeights.SemiBold });
                AppendFormattedInlines(p.Inlines, trimmed[(dotIdx + 2)..].Trim());
                doc.Blocks.Add(p);
                continue;
            }

            // Markdown table separator line (|---|---|) -> skip cleanly
            if (trimmed.StartsWith('|') && trimmed.EndsWith('|') && trimmed.All(c => c is '|' or '-' or ':' or ' '))
                continue;

            // Markdown table row -> clean separated text
            if (trimmed.StartsWith('|') && trimmed.EndsWith('|') && trimmed.Count(c => c == '|') >= 2)
            {
                var cells = trimmed.Trim('|').Split('|').Select(c => c.Trim()).Where(c => c.Length > 0).ToArray();
                var p = new Paragraph
                {
                    Margin = new Thickness(4, 1, 0, 3),
                    Background = Ui.Brush("#F8FAFC"),
                    Padding = new Thickness(6, 3, 6, 3)
                };
                for (var i = 0; i < cells.Length; i++)
                {
                    if (i > 0) p.Inlines.Add(new Run("   ·   ") { Foreground = Ui.Brush("#94A3B8") });
                    AppendFormattedInlines(p.Inlines, cells[i]);
                }
                doc.Blocks.Add(p);
                continue;
            }

            // Normal paragraph
            var para = new Paragraph { Margin = new Thickness(0, 0, 0, 6) };
            AppendFormattedInlines(para.Inlines, trimmed);
            doc.Blocks.Add(para);
        }

        if (inCodeBlock) FlushCodeBlock();
        return doc;
    }

    static void AppendFormattedInlines(InlineCollection inlines, string text)
    {
        var i = 0;
        var plain = new StringBuilder();

        void FlushPlain()
        {
            if (plain.Length == 0) return;
            inlines.Add(new Run(plain.ToString()));
            plain.Clear();
        }

        while (i < text.Length)
        {
            if (i + 1 < text.Length && text[i] == '*' && text[i + 1] == '*')
            {
                var end = text.IndexOf("**", i + 2, StringComparison.Ordinal);
                if (end > i + 2)
                {
                    FlushPlain();
                    inlines.Add(new Run(text[(i + 2)..end]) { FontWeight = FontWeights.SemiBold, Foreground = Ui.Brush("#0F172A") });
                    i = end + 2;
                    continue;
                }
            }
            if (text[i] == '`')
            {
                var end = text.IndexOf('`', i + 1);
                if (end > i + 1)
                {
                    FlushPlain();
                    inlines.Add(new Run(" " + text[(i + 1)..end] + " ")
                    {
                        FontFamily = new FontFamily("Consolas"),
                        FontSize = 12,
                        Background = Ui.Brush("#F1F5F9"),
                        Foreground = Ui.Brush("#1E293B")
                    });
                    i = end + 1;
                    continue;
                }
            }
            if (text[i] == '*' && (i + 1 < text.Length && text[i + 1] != ' '))
            {
                var end = text.IndexOf('*', i + 1);
                if (end > i + 1 && text[end - 1] != ' ')
                {
                    FlushPlain();
                    inlines.Add(new Run(text[(i + 1)..end]) { FontStyle = FontStyles.Italic });
                    i = end + 1;
                    continue;
                }
            }
            plain.Append(text[i++]);
        }
        FlushPlain();
    }

    void AppendErrorBubble(string errorMessage)
    {
        var card = new Border
        {
            Background = Ui.Brush("#FEF2F2"),
            BorderBrush = Ui.Brush("#FECACA"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(13, 10, 13, 10),
            Margin = new Thickness(0, 0, 44, 12)
        };
        var stack = new StackPanel();
        var text = Ui.Text(errorMessage, 12.5, "#B91C1C");
        text.TextWrapping = TextWrapping.Wrap;
        stack.Children.Add(text);

        if (!settingsVisible)
        {
            var openSettingsBtn = MakeButton("Mở Cấu hình API", () =>
            {
                settingsVisible = true;
                ApplyDrawerVisibility();
            });
            openSettingsBtn.Margin = new Thickness(0, 8, 0, 0);
            openSettingsBtn.Padding = new Thickness(10, 4, 10, 4);
            openSettingsBtn.MinHeight = 28;
            openSettingsBtn.HorizontalAlignment = HorizontalAlignment.Left;
            stack.Children.Add(openSettingsBtn);
        }

        card.Child = stack;
        messagesPanel.Children.Add(card);
        chatScroll.ScrollToEnd();
    }

    static TextBlock FieldLabel(string text)
    {
        var label = Ui.Text(text, 12, "#334155", true);
        label.Margin = new Thickness(0, 0, 0, 4);
        return label;
    }

    static Button MakeButton(string label, Action action, bool primary = false)
    {
        var b = new Button { Content = label, HorizontalContentAlignment = HorizontalAlignment.Center };
        if (primary)
        {
            b.Background = Ui.Brush(Ui.Accent);
            b.Foreground = Brushes.White;
            b.BorderBrush = b.Background;
        }
        b.Click += (_, _) => action();
        return b;
    }
}
