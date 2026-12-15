using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace BaoLai.Client;

public partial class MainWindow {
    bool employeeQuickView;
    Border employeeViewSwitch = new(), employeePreview = new();
    Button employeeListButton = new(), employeeQuickButton = new();
    ColumnDefinition employeePreviewColumn = new();
    ScrollViewer employeePreviewScroll = new();
    double employeeWorkspaceWidth;

    Border BuildEmployeeViewSwitch() {
        var modes = new StackPanel { Orientation = Orientation.Horizontal };
        employeeListButton = ModeButton("\uE8FD", "Danh sách", false);
        employeeQuickButton = ModeButton("\uE890", "Xem nhanh", true);
        modes.Children.Add(employeeListButton);
        modes.Children.Add(employeeQuickButton);
        employeeViewSwitch = new Border {
            Background = Ui.Brush("#EFF3F9"), CornerRadius = new CornerRadius(9), Padding = new Thickness(3),
            Margin = new Thickness(0, 0, 8, 4), HorizontalAlignment = HorizontalAlignment.Left, Child = modes
        };
        return employeeViewSwitch;

        Button ModeButton(string glyph, string label, bool showQuickView) {
            var button = Button(label, () => SetEmployeeView(showQuickView));
            button.Content = IconLabel(glyph, label);
            button.Margin = new Thickness(0);
            button.Padding = new Thickness(12, 4, 12, 4);
            button.MinHeight = 29;
            AutomationProperties.SetName(button, label);
            return button;
        }
    }

    Grid BuildEmployeeSplit(Grid host) {
        var tableHost = new Grid();
        host.ColumnDefinitions.Add(new ColumnDefinition());
        employeePreviewColumn = new ColumnDefinition { Width = new GridLength(0) };
        host.ColumnDefinitions.Add(employeePreviewColumn);
        host.Children.Add(tableHost);
        employeePreviewScroll = new ScrollViewer {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        employeePreview = new Border {
            Visibility = Visibility.Collapsed, BorderBrush = Ui.Brush(Ui.Line), BorderThickness = new Thickness(1, 1, 0, 0),
            Background = Ui.Brush("#F8FAFC"), Child = employeePreviewScroll
        };
        AutomationProperties.SetName(employeePreviewScroll, "Xem nhanh hồ sơ");
        Grid.SetColumn(employeePreview, 1);
        host.Children.Add(employeePreview);
        host.SizeChanged += (_, e) => {
            if (!e.WidthChanged) return;
            employeeWorkspaceWidth = e.NewSize.Width;
            ResizeEmployeePreview();
        };
        return tableHost;
    }

    bool ShowingEmployeePreview => kind == "employees" && employeeQuickView;

    void SetEmployeeView(bool quick) {
        if (kind != "employees" || employeeQuickView == quick) return;
        employeeQuickView = quick;
        ConfigureEmployeeView();
        ApplyEmployeeColumnVisibility();
        FitPrimaryColumns();
        UpdateEmployeePreview(chooseFirst: true);
    }

    void ConfigureEmployeeView() {
        var visible = kind == "employees";
        employeeViewSwitch.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        listTitle.Visibility = visible ? Visibility.Collapsed : Visibility.Visible;
        contractColumns.Visibility = visible && !employeeQuickView ? Visibility.Visible : Visibility.Collapsed;
        employeePreview.Visibility = ShowingEmployeePreview ? Visibility.Visible : Visibility.Collapsed;
        SetMode(employeeListButton, !employeeQuickView);
        SetMode(employeeQuickButton, employeeQuickView);
        ResizeEmployeePreview();
        if (ShowingEmployeePreview) message.Text = "Chọn nhân viên để xem nhanh hồ sơ bên phải. Nhấn Enter để mở hồ sơ chi tiết 360°.";
        else if (visible) message.Text = "Chọn một dòng và nhấn Enter hoặc nhấp đúp để mở hồ sơ 360°.";
    }

    static void SetMode(Button button, bool active) {
        button.Background = active ? Brushes.White : Brushes.Transparent;
        button.BorderBrush = active ? Ui.Brush("#DBEAFE") : Brushes.Transparent;
        button.Foreground = Ui.Brush(active ? Ui.Accent : Ui.Muted);
        if (button.Content is StackPanel sp) {
            var brush = Ui.Brush(active ? Ui.Accent : Ui.Muted);
            foreach (var child in sp.Children) if (child is TextBlock tb) tb.Foreground = brush;
        }
        AutomationProperties.SetItemStatus(button, active ? "Đang chọn" : "");
    }

    void ResizeEmployeePreview() {
        employeePreviewColumn.Width = ShowingEmployeePreview
            ? new GridLength(Math.Clamp(employeeWorkspaceWidth * .35, 244, 396))
            : new GridLength(0);
    }

    void ApplyEmployeeColumnVisibility() {
        if (kind != "employees") return;
        foreach (var column in table.Columns) {
            var hide = employeeQuickView && (column == table.Columns[^1] ||
                column.SortMemberPath is "[department]" or "[position]" or "[currentContractNumber]" or "[contractEndDate]");
            column.Visibility = hide ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    void UpdateEmployeePreview(bool chooseFirst = false) {
        if (!ShowingEmployeePreview) {
            employeePreviewScroll.Content = null;
            return;
        }
        if (chooseFirst && table.SelectedItem == null && table.Items.Count > 0) {
            table.SelectedIndex = 0;
            return;
        }
        employeePreviewScroll.Content = BuildEmployeePreview(Selected());
        employeePreviewScroll.ScrollToTop();
    }

    UIElement BuildEmployeePreview(JsonObject? employee) {
        var panel = new StackPanel { Margin = new Thickness(14, 12, 14, 14) };
        if (employee == null) {
            var empty = Ui.Text("Chọn một nhân viên trong danh sách để xem nhanh hồ sơ.", 12.5, Ui.Muted);
            empty.TextWrapping = TextWrapping.Wrap;
            panel.Children.Add(empty);
            return panel;
        }

        string Value(string key) => Ui.FormatValue(key, employee[key]?.ToString() ?? "");
        var id = Value("id");

        // MISA AMIS Drawer Hero Card with top blue accent strip
        var heroStack = new StackPanel();
        var heroCard = Ui.Card(heroStack, new Thickness(0));
        heroCard.ClipToBounds = true;
        panel.Children.Add(heroCard);

        var accentStrip = new Border { Height = 5, Background = Ui.Gradient("#2563EB", "#0EA5E9", 0) };
        heroStack.Children.Add(accentStrip);

        var identity = new StackPanel { Margin = new Thickness(13, 12, 13, 12) };
        heroStack.Children.Add(identity);

        var person = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        identity.Children.Add(person);
        var avatar = Ui.Avatar(Value("name"), 44);
        avatar.Margin = new Thickness(0, 0, 11, 0);
        avatar.VerticalAlignment = VerticalAlignment.Top;
        DockPanel.SetDock(avatar, Dock.Left);
        person.Children.Add(avatar);

        var labels = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        person.Children.Add(labels);
        var name = Ui.Text(Value("name"), 16, Ui.Ink, true);
        name.TextWrapping = TextWrapping.Wrap;
        labels.Children.Add(name);
        var codeText = Ui.Text(Value("code"), 11.5, Ui.Accent, true);
        codeText.Margin = new Thickness(0, 2, 0, 0);
        labels.Children.Add(codeText);

        var actions = new DockPanel();
        identity.Children.Add(actions);
        var status = Value("status");
        if (status.Length > 0) {
            var (ink, fill) = Ui.StatusColors(status);
            var badge = Ui.DotBadge(status, ink, fill);
            badge.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(badge, Dock.Left);
            actions.Children.Add(badge);
        }
        var actionButtons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var quickPdf = Button("Xuất PDF", async () => await Guard(() => ExportEmployeePdfQuick(id, employee)));
        quickPdf.Margin = new Thickness(0, 0, 6, 0);
        quickPdf.Padding = new Thickness(9, 5, 9, 5);
        quickPdf.MinHeight = 30;
        quickPdf.FontSize = 11.5;
        quickPdf.Background = Ui.Brush("#FEF2F2");
        quickPdf.Foreground = Ui.Brush("#B91C1C");
        quickPdf.BorderBrush = Ui.Brush("#FECACA");
        quickPdf.ToolTip = "Xuất hồ sơ cá nhân ra tệp PDF chuẩn A4";
        actionButtons.Children.Add(quickPdf);
        var open = Button("Mở hồ sơ  ›", async () => await Guard(() => OpenProfile(id)), true);
        open.Margin = new Thickness(0);
        open.Padding = new Thickness(11, 5, 11, 5);
        open.MinHeight = 30;
        open.FontSize = 12;
        actionButtons.Children.Add(open);
        actions.Children.Add(actionButtons);

        // Visual Profile Completeness Bar (non-viewer)
        if (role != "viewer" && employee["profileCompleteness"] != null && int.TryParse(employee["profileCompleteness"]!.ToString(), out var pct)) {
            var compRow = new DockPanel { Margin = new Thickness(0, 10, 0, 4) };
            var pctTxt = Ui.Text(pct + "%", 11, pct >= 85 ? "#047857" : pct >= 60 ? "#B45309" : "#DC2626", true);
            DockPanel.SetDock(pctTxt, Dock.Right);
            compRow.Children.Add(pctTxt);
            compRow.Children.Add(Ui.Text("Độ hoàn thiện hồ sơ", 11, Ui.Muted));
            identity.Children.Add(compRow);
            identity.Children.Add(Ui.ProgressBar(pct, 6));
        }

        // Work Details Card
        var work = new StackPanel();
        var workCard = Ui.Card(work, new Thickness(13, 11, 13, 11));
        workCard.Margin = new Thickness(0, 10, 0, 0);
        panel.Children.Add(workCard);
        work.Children.Add(Ui.Text("Thông tin công việc", 12.5, Ui.Ink, true));
        AddDetail("Phòng ban", Value("department"));
        AddDetail("Vị trí", Value("position"));
        AddDetail("Ngày vào làm", Value("joinDate"));
        if (Value("tenure").Length > 0) AddDetail("Thâm niên", Value("tenure"));
        if (status == "Thử việc") AddDetail("Hết thử việc", Value("probationEnd"));
        if (role != "viewer" && employee["annualLeaveQuota"] != null) AddDetail("Phép năm", $"{Value("annualLeaveRemaining")} / {Value("annualLeaveQuota")} ngày");
        if (role != "viewer" && Value("monthOvertimeHours") is string ot && ot.Length > 0 && ot != "0") AddDetail("OT tháng này", ot + " giờ");
        if (role != "viewer" && Value("pendingAdvanceAmount") is string adv && adv.Length > 0 && adv != "0") AddDetail("Tạm ứng chờ trừ", adv + " đ");
        if (role != "viewer" && Value("latestReviewRating").Length > 0) AddDetail("Đánh giá gần nhất", Value("latestReviewRating"));

        // Quick Module Links Card
        var related = new StackPanel();
        var relatedCard = Ui.Card(related, new Thickness(13, 11, 13, 11));
        relatedCard.Margin = new Thickness(0, 10, 0, 0);
        panel.Children.Add(relatedCard);
        related.Children.Add(Ui.Text("Nghiệp vụ liên quan", 12.5, Ui.Ink, true));
        var number = Value("currentContractNumber");
        var expiry = Value("contractEndDate");
        var links = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2, Margin = new Thickness(0, 6, -4, 0) };
        related.Children.Add(links);
        AddLink("Hợp đồng", "\uE8A5", "#2563EB", "#EFF6FF", "contracts", Value("currentContractId"));
        AddLink("Công tác", "\uE8AB", "#4F46E5", "#EEF2FF", "statuses");
        if (role != "viewer") {
            AddLink("Nghỉ phép", "\uE787", "#0D9488", "#F0FDFA", "leaves");
            AddLink("Tăng ca (OT)", "\uE916", "#0284C7", "#E0F2FE", "overtime");
            AddLink("Tạm ứng", "\uE8C7", "#CA8A04", "#FEFCE8", "advances");
            AddLink("Kỷ luật", "\uE7BA", "#DC2626", "#FEF2F2", "discipline");
            AddLink("Tài sản", "\uE7F8", "#0F766E", "#F0FDFA", "assets");
            AddLink("Tài liệu", "\uE8B7", "#475569", "#F1F5F9", "files");
        }
        if (number.Length > 0) {
            var contractPill = new Border {
                Background = Ui.Brush("#F8FAFC"), BorderBrush = Ui.Brush("#E5E7EB"), BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(7), Padding = new Thickness(9, 6, 9, 6), Margin = new Thickness(0, 8, 0, 0)
            };
            var contract = Ui.Text(expiry.Length > 0 ? $"{number} · Hết hạn {expiry}" : number, 11, "#475569", true);
            contract.TextWrapping = TextWrapping.Wrap;
            contractPill.Child = contract;
            related.Children.Add(contractPill);
        }
        return panel;

        void AddDetail(string label, string value) {
            var line = new Grid { Margin = new Thickness(0, 6, 0, 0) };
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
            line.ColumnDefinitions.Add(new ColumnDefinition());
            var key = Ui.Text(label, 11, Ui.Muted);
            key.VerticalAlignment = VerticalAlignment.Top;
            line.Children.Add(key);
            var detail = Ui.Text(value.Length == 0 ? "—" : value, 11.5, Ui.Ink, true);
            detail.TextWrapping = TextWrapping.Wrap;
            Grid.SetColumn(detail, 1);
            line.Children.Add(detail);
            work.Children.Add(line);
        }

        void AddLink(string label, string glyph, string color, string fill, string section, string? recordId = null) {
            var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var badge = Ui.IconBadge(glyph, color, fill, 22, 11, 6);
            badge.Margin = new Thickness(0, 0, 7, 0);
            row.Children.Add(badge);
            row.Children.Add(Ui.Text(label, 11.5, Ui.Ink, true));

            var link = Button(label, async () => await Guard(() => OpenProfile(id, section, recordId)));
            link.Content = row;
            link.HorizontalContentAlignment = HorizontalAlignment.Left;
            link.Background = Ui.Brush("#F8FAFC");
            link.BorderBrush = Ui.Brush("#E5E7EB");
            link.Margin = new Thickness(0, 0, 5, 5);
            link.Padding = new Thickness(7, 5, 6, 5);
            link.MinHeight = 31;
            AutomationProperties.SetName(link, label);
            links.Children.Add(link);
        }
    }

    async Task ExportEmployeePdfQuick(string employeeId, JsonObject employeeRow) {
        var dlg = new Microsoft.Win32.SaveFileDialog {
            Filter = "Tệp PDF|*.pdf",
            FileName = EmployeeProfilePdf.BuildSafeFileName(employeeRow)
        };
        if (dlg.ShowDialog(this) != true) return;
        var dossier = (await BrowseApi("employees/" + Uri.EscapeDataString(employeeId) + "/dossier")).AsObject();
        var appName = preferences.AppName;
        var privileged = role != "viewer";
        var logo = preferences.Logo;
        await Task.Run(() => EmployeeProfilePdf.Write(dlg.FileName, dossier, appName, privileged, logo));
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(dlg.FileName) { UseShellExecute = true });
        MessageBox.Show(this, $"Đã xuất hồ sơ nhân sự PDF chuẩn A4:\n{dlg.FileName}", appName, MessageBoxButton.OK, MessageBoxImage.Information);
    }

    static StackPanel IconLabel(string glyph, string label) {
        var line = new StackPanel { Orientation = Orientation.Horizontal };
        var icon = Ui.Icon(glyph, 13, Ui.Accent);
        icon.Margin = new Thickness(0, 0, 7, 0);
        line.Children.Add(icon);
        line.Children.Add(Ui.Text(label, 12, Ui.Ink, true));
        return line;
    }
}
