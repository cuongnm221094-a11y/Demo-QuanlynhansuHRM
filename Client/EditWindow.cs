using System.Globalization;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace BaoLai.Client;

public class EditWindow : Window
{
    readonly Dictionary<string, FrameworkElement> controls = new();
    readonly List<(Grid Grid, List<(FrameworkElement Element, bool Wide)> Fields)> layouts = new();
    readonly JsonObject original;
    readonly Dictionary<string, TextBlock> fieldErrors = new();
    readonly Dictionary<string, string> dateErrors = new();
    readonly List<JsonObject> catalogDepartments;
    readonly List<JsonObject> catalogPositions;
    readonly List<string> legacyDepartments;
    readonly List<string> legacyPositions;
    readonly Field[] formFields;
    bool refreshingPositions;
    readonly TextBlock feedback = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12 };
    readonly Border feedbackBox;
    bool saving;
    public JsonObject Result { get; private set; } = new();

    public EditWindow(string kind, JsonObject source, List<JsonObject> employees, JsonObject rules,
        bool readOnly = false, Func<JsonObject, Task>? onSave = null, JsonObject? organization = null)
    {
        Style = (Style)Application.Current.FindResource(typeof(Window));
        Language = System.Windows.Markup.XmlLanguage.GetLanguage("vi-VN");
        original = source;
        catalogDepartments = Entries(organization, "departments");
        catalogPositions = Entries(organization, "positions");
        legacyDepartments = LegacyNames("department", "legacyDepartments", catalogDepartments);
        legacyPositions = LegacyNames("position", "legacyPositions", catalogPositions);
        List<string> LegacyNames(string field, string catalogKey, List<JsonObject> entries) =>
            ((organization?[catalogKey] as JsonArray)?.Select(x => x?.ToString() ?? "") ?? [])
                .Concat(employees.Select(x => S(x, field))).Where(x => x != "" && !entries.Any(e => Same(S(e, "name"), x)))
                .Distinct(StringComparer.CurrentCultureIgnoreCase).OrderBy(x => x).ToList();
        Title = FormTitle(kind);
        var fields = formFields = Schema.Get(kind);
        var compact = kind == "upload";
        Width = fields.Length > 10 ? 900 : 780;
        Height = fields.Length > 10 ? 820 : fields.Length > 4 ? 690 : 480;
        MaxHeight = Math.Max(280, SystemParameters.WorkArea.Height - 40);
        MinWidth = 590; MinHeight = 280;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Icon = Ui.AppIcon;
        Background = Brush(Ui.Canvas);
        var root = new DockPanel(); Content = root;

        var header = new Border { Background = Brushes.White, BorderBrush = Brush(Ui.Line), BorderThickness = new Thickness(0, 0, 0, 1), Padding = compact ? new Thickness(26, 14, 26, 14) : new Thickness(26, 18, 26, 16), Effect = Ui.SoftShadow(10, 1, 0.04) };
        DockPanel.SetDock(header, Dock.Top); root.Children.Add(header);
        var headerContent = new StackPanel(); header.Child = headerContent;
        var headingRow = new DockPanel { Margin = new Thickness(0, 0, 0, 6), Visibility = compact ? Visibility.Collapsed : Visibility.Visible };
        var badge = Ui.DotBadge(readOnly ? "CHỈ XEM" : "BIỂU MẪU", readOnly ? Ui.Muted : Ui.Accent, readOnly ? "#F1F5F9" : Ui.Mint);
        DockPanel.SetDock(badge, Dock.Right); headingRow.Children.Add(badge);
        headingRow.Children.Add(new TextBlock { Text = $"{Ui.AppName.ToUpperInvariant()}  /  HỒ SƠ & NGHIỆP VỤ", Foreground = Brush(Ui.Accent), FontSize = 10, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        headerContent.Children.Add(headingRow);
        var title = new TextBlock { FontSize = compact ? 19 : 22, FontWeight = FontWeights.SemiBold, Foreground = Brush(Ui.Ink), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, compact ? 0 : 4) };
        title.SetBinding(TextBlock.TextProperty, new Binding(nameof(Title)) { Source = this }); headerContent.Children.Add(title);
        headerContent.Children.Add(new TextBlock { Text = readOnly ? "Thông tin được lưu trong hồ sơ nhân sự." : FormDescription(kind), Foreground = Brush(Ui.Muted), FontSize = 12, TextWrapping = TextWrapping.Wrap, Visibility = compact ? Visibility.Collapsed : Visibility.Visible });

        var footer = new Border { Background = Brushes.White, BorderBrush = Brush(Ui.Line), BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(26, 12, 26, 14) };
        DockPanel.SetDock(footer, Dock.Bottom); root.Children.Add(footer);
        var footerContent = new StackPanel(); footer.Child = footerContent;
        feedbackBox = new Border { CornerRadius = new CornerRadius(7), Padding = new Thickness(11, 8, 11, 8), Margin = new Thickness(0, 0, 0, 10), Visibility = Visibility.Collapsed, Child = feedback };
        footerContent.Children.Add(feedbackBox);
        var actions = new DockPanel(); footerContent.Children.Add(actions);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        DockPanel.SetDock(buttons, Dock.Right); actions.Children.Add(buttons);
        var cancel = new Button { Content = readOnly ? "Đóng" : "Hủy", MinWidth = 90, Margin = new Thickness(0, 0, 10, 0), IsCancel = true };
        cancel.Click += (_, _) => Close(); buttons.Children.Add(cancel);
        if (!readOnly)
        {
            var saveLabel = onSave == null ? "Lưu thông tin" : "Kiểm tra & lưu";
            var save = new Button { Content = saveLabel, MinWidth = 140, Margin = new Thickness(0), IsDefault = true, Background = Brush(Ui.Accent), Foreground = Brushes.White, BorderBrush = Brush(Ui.Accent) };
            save.Click += async (_, _) =>
            {
                try
                {
                    if (!ValidateFields()) return;
                    Result = Collect(); saving = true; save.IsEnabled = false; cancel.IsEnabled = false; save.Content = "Đang lưu…";
                    feedbackBox.Visibility = Visibility.Collapsed;
                    if (onSave != null) await onSave(Result);
                    saving = false; DialogResult = true;
                }
                catch (Exception ex) { ShowFeedback("Chưa lưu được. " + ex.Message, true); }
                finally { saving = false; save.IsEnabled = true; cancel.IsEnabled = true; save.Content = saveLabel; }
            };
            buttons.Children.Add(save);
        }
        actions.Children.Add(new TextBlock { Text = readOnly ? "Chế độ xem hồ sơ" : "* Thông tin bắt buộc", FontSize = 11, Foreground = Brush(Ui.Muted), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) });

        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Padding = compact ? new Thickness(24, 14, 24, 6) : new Thickness(24, 18, 24, 10) };
        root.Children.Add(scroll); var sections = new StackPanel(); scroll.Content = sections;
        foreach (var group in fields.GroupBy(f => SectionFor(kind, f.Key)))
        {
            var sectionContent = new StackPanel();
            var section = Ui.Card(sectionContent, compact ? new Thickness(18, 14, 18, 0) : new Thickness(20, 16, 20, 6));
            section.Margin = new Thickness(0, 0, 0, 14);
            sections.Children.Add(section);
            var secHead = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 14), Visibility = compact ? Visibility.Collapsed : Visibility.Visible };
            secHead.Children.Add(new Border { Width = 3, Height = 15, Background = Brush(Ui.Accent), CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center });
            secHead.Children.Add(new TextBlock { Text = group.Key, FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = Brush(Ui.Ink) });
            sectionContent.Children.Add(secHead);
            var grid = new Grid(); grid.ColumnDefinitions.Add(new ColumnDefinition()); grid.ColumnDefinitions.Add(new ColumnDefinition()); sectionContent.Children.Add(grid);
            var sectionFields = new List<(FrameworkElement Element, bool Wide)>();
            foreach (var f in group)
            {
                var panel = new StackPanel();
                panel.Children.Add(new TextBlock { Text = f.Label, FontSize = 12, FontWeight = FontWeights.Medium, Foreground = Brush("#4A5A73"), Margin = new Thickness(0, 0, 0, 7), TextWrapping = TextWrapping.Wrap });
                var value = source[f.Key]?.ToString() ?? "";
                FrameworkElement control;
                if (f.Type == "date")
                {
                    var date = new DatePicker { Padding = new Thickness(8, 5, 8, 5), SelectedDateFormat = DatePickerFormat.Short };
                    if (DateTime.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) date.SelectedDate = d;
                    date.DateValidationError += (_, e) => { e.ThrowException = false; dateErrors[f.Key] = "Ngày không hợp lệ. Nhập ngày/tháng/năm hoặc chọn trên lịch."; SetFieldError(f.Key, dateErrors[f.Key]); };
                    date.SelectedDateChanged += (_, _) => { dateErrors.Remove(f.Key); SetFieldError(f.Key, ""); };
                    date.PreviewKeyUp += (_, _) => { if (DateTextValid(DateText(date))) { dateErrors.Remove(f.Key); SetFieldError(f.Key, ""); } };
                    control = date;
                }
                else if (f.Key is "department" or "position")
                {
                    var names = (f.Key == "department" ? catalogDepartments : catalogPositions).Where(Active).Select(x => S(x, "name"))
                        .Concat(f.Key == "department" ? legacyDepartments : legacyPositions).Append(value).Where(x => x != "").Distinct(StringComparer.CurrentCultureIgnoreCase).OrderBy(x => x).ToList();
                    control = new ComboBox { ItemsSource = names, IsEditable = true, IsTextSearchEnabled = true, StaysOpenOnEdit = true, Text = value,
                        ToolTip = "Ưu tiên chọn từ danh mục cơ cấu tổ chức. Giữ nguyên tên cũ nếu hồ sơ chưa được chuẩn hóa." };
                }
                else if (f.Type == "select") control = new ComboBox { ItemsSource = f.Options, SelectedItem = value };
                else if (f.Type is "employee" or "employeeOptional")
                {
                    var selfId = S(source, "id");
                    var empChoices = new List<Choice>();
                    if (f.Type == "employeeOptional") empChoices.Add(new Choice("", "— Không chọn —"));
                    empChoices.AddRange(employees
                        .Where(e => f.Type == "employee" || S(e, "id") != selfId)
                        .Select(e => new Choice(e["id"]!.ToString(), e["code"] + " — " + e["name"])));
                    control = new ComboBox { ItemsSource = empChoices, DisplayMemberPath = "Label", SelectedValuePath = "Id", SelectedValue = value, IsTextSearchEnabled = true };
                }
                else if (f.Type == "password") control = new PasswordBox();
                else control = new TextBox { Text = value, AcceptsReturn = f.Type == "memo", TextWrapping = f.Type == "memo" ? TextWrapping.Wrap : TextWrapping.NoWrap, VerticalContentAlignment = f.Type == "memo" ? VerticalAlignment.Top : VerticalAlignment.Center };
                control.Margin = new Thickness(0); control.MinHeight = f.Type == "memo" ? 82 : 38;
                if (f.Type == "money") control.ToolTip = "Đơn vị VNĐ. Nhập số không có dấu phân cách, ví dụ 10000000.";
                if (f.Type == "date") control.ToolTip = "Ngày/tháng/năm. Có thể chọn trên lịch.";
                control.IsEnabled = !readOnly; controls[f.Key] = control; panel.Children.Add(control);
                var fieldError = new TextBlock { Foreground = Brush("#B42318"), FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 5, 0, 0), Visibility = Visibility.Collapsed };
                fieldErrors[f.Key] = fieldError; panel.Children.Add(fieldError); grid.Children.Add(panel);
                sectionFields.Add((panel, f.Type is "memo" or "employee" || f.Key == "address"));
            }
            layouts.Add((grid, sectionFields));
            if (!readOnly && ((kind == "employees" && group.Key == "Thử việc")
                || (kind is "contracts" or "contractFlow" && group.Key is "Thông tin hợp đồng" or "Thời hạn & hiệu lực")
                || (kind is "transferFlow" && group.Key == "Thông tin thay đổi công tác")
                || (kind is "leaveFlow" && group.Key == "Quyết định nghỉ việc")
                || (kind is "leaves" or "leaveRequestFlow" && group.Key == "Thời gian & loại nghỉ phép")
                || (kind == "assets" && group.Key == "Thông tin tài sản")
                || (kind == "reviews" && group.Key == "Kết quả đánh giá & KPI")
                || (kind is "discipline" or "disciplineFlow" && group.Key == "Quyết định & xử lý")
                || (kind is "salary" or "salaryFlow" or "transferFlow" or "contractFlow" && group.Key == "Thu nhập & phụ cấp")))
            {
                var suggestions = new WrapPanel { Margin = new Thickness(0, 0, 0, 12) }; sectionContent.Children.Add(suggestions);
                void AddSuggestion(string label, Action calculate)
                {
                    var suggest = new Button { Content = label, FontSize = 11, Padding = new Thickness(12, 7, 12, 7), Margin = new Thickness(0, 0, 8, 6), Background = Brush(Ui.Mint), Foreground = Brush(Ui.Accent), BorderBrush = Brush("#C4E2DA") };
                    suggest.Click += (_, _) => { try { calculate(); ShowFeedback("Đã điền giá trị gợi ý. Bạn có thể điều chỉnh trước khi lưu.", false); } catch (Exception ex) { ShowFeedback(ex.Message, true); } };
                    suggestions.Children.Add(suggest);
                }
                if (group.Key == "Thu nhập & phụ cấp") AddSuggestion("Tính KPI & phụ cấp", () =>
                {
                    var b = Collect();
                    if (!decimal.TryParse(b["currentSalary"]?.ToString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var total)
                        || !decimal.TryParse(b["baseSalary"]?.ToString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var basic))
                    {
                        throw new Exception("Nhập tổng lương và lương cơ bản hợp lệ trước khi tính gợi ý.");
                    }
                    var rate = decimal.TryParse(rules["kpiRate"]?.ToString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var configuredRate) ? configuredRate : 0.3m;
                    var (kpi, allowance) = Calculations.Salary(total, basic, rate);
                    Set("kpi", kpi.ToString(CultureInfo.InvariantCulture));
                    Set("allowance", allowance.ToString(CultureInfo.InvariantCulture));
                });
                else if (group.Key == "Thông tin hợp đồng") AddSuggestion("Sinh số hợp đồng tự động", () =>
                {
                    var stamp = DateTime.Now.ToString("yyyyMM", CultureInfo.InvariantCulture);
                    var suffix = Random.Shared.Next(100, 999);
                    var prefix = Value("type") == "Phụ lục" ? "PLHD" : Value("type") == "Thử việc" ? "HDTV" : "HDLD";
                    Set("number", $"{prefix}-{stamp}-{suffix}");
                });
                else if (group.Key is "Thông tin thay đổi công tác" or "Quyết định nghỉ việc" or "Quyết định & xử lý") AddSuggestion("Sinh số quyết định tự động", () =>
                {
                    var stamp = DateTime.Now.ToString("yyyyMM", CultureInfo.InvariantCulture);
                    var suffix = Random.Shared.Next(100, 999);
                    var prefix = kind == "leaveFlow" ? "QDNV" : kind is "discipline" or "disciplineFlow" ? (Value("recordType") == "Khen thưởng" ? "QDKT" : "QDKL") : "QDCT";
                    Set("number", $"{prefix}-{stamp}-{suffix}");
                });
                else if (group.Key == "Thời gian & loại nghỉ phép") AddSuggestion("Tính số ngày làm việc (trừ Chủ nhật)", () =>
                {
                    var start = ((DatePicker)controls["startDate"]).SelectedDate ?? throw new Exception("Chọn ngày bắt đầu nghỉ.");
                    var end = ((DatePicker)controls["endDate"]).SelectedDate ?? throw new Exception("Chọn ngày kết thúc nghỉ.");
                    if (end < start) throw new Exception("Ngày kết thúc phải từ ngày bắt đầu trở đi.");
                    var count = 0;
                    for (var d = start.Date; d <= end.Date; d = d.AddDays(1)) if (d.DayOfWeek != DayOfWeek.Sunday) count++;
                    Set("days", Math.Max(1, count).ToString(CultureInfo.InvariantCulture));
                    if (controls.GetValueOrDefault("paid") is ComboBox paidCombo)
                        paidCombo.SelectedItem = Value("leaveType") == "Nghỉ không lương" ? "Không" : "Có";
                });
                else if (group.Key == "Thông tin tài sản") AddSuggestion("Sinh mã tài sản tự động", () =>
                {
                    Set("assetCode", $"TS-{DateTime.Now:yyyyMM}-{Random.Shared.Next(100, 999)}");
                });
                else if (group.Key == "Kết quả đánh giá & KPI") AddSuggestion("Tính điểm tổng hợp (30% Tự ĐG + 70% QL)", () =>
                {
                    var hasSelf = decimal.TryParse(Value("selfScore"), NumberStyles.Number, CultureInfo.InvariantCulture, out var self);
                    var hasMgr = decimal.TryParse(Value("managerScore"), NumberStyles.Number, CultureInfo.InvariantCulture, out var mgr);
                    if (!hasSelf && !hasMgr) throw new Exception("Nhập ít nhất điểm Tự đánh giá hoặc Quản lý đánh giá.");
                    var finalScore = Math.Round(hasSelf && hasMgr ? self * 0.3m + mgr * 0.7m : hasMgr ? mgr : self, 1);
                    Set("score", finalScore.ToString(CultureInfo.InvariantCulture));
                    Set("kpiCompletion", Math.Round(finalScore, 0).ToString(CultureInfo.InvariantCulture));
                    if (controls.GetValueOrDefault("rating") is ComboBox rc)
                    {
                        rc.SelectedItem = finalScore >= 90 ? "Xuất sắc (A)" : finalScore >= 75 ? "Tốt (B)" : finalScore >= 60 ? "Đạt yêu cầu (C)" : "Cần cải thiện (D)";
                    }
                });
                else if (kind == "employees") AddSuggestion("Tính ngày hết thử việc", () =>
                {
                    var start = ((DatePicker)controls["probationStart"]).SelectedDate ?? throw new Exception("Nhập ngày bắt đầu thử việc.");
                    var probationDays = int.TryParse(rules["probationDays"]?.ToString(), out var configuredDays) && configuredDays is >= 1 and <= 365 ? configuredDays : 60;
                    ((DatePicker)controls["probationEnd"]).SelectedDate = Calculations.ProbationEnd(start, probationDays);
                });
                else
                {
                    void SetTerm(int months)
                    {
                        var start = ((DatePicker)controls["startDate"]).SelectedDate ?? throw new Exception("Nhập ngày hiệu lực.");
                        ((DatePicker)controls["endDate"]).SelectedDate = Calculations.ContractEnd(start, months, rules["termMode"]?.ToString() ?? "calendar");
                    }
                    AddSuggestion("Gợi ý 12 tháng", () => SetTerm(12)); AddSuggestion("Gợi ý 24 tháng", () => SetTerm(24));
                    sectionContent.Children.Add(new TextBlock { Text = "Đối chiếu ngày gợi ý với hợp đồng thực tế trước khi lưu.", FontSize = 11, Foreground = Brush("#62718A"), Margin = new Thickness(0, -6, 0, 14), TextWrapping = TextWrapping.Wrap });
                }
            }
        }
        if (controls.GetValueOrDefault("department") is ComboBox department)
        {
            department.AddHandler(TextBox.TextChangedEvent, new TextChangedEventHandler((_, _) => RefreshPositionChoices()));
            department.SelectionChanged += (_, _) => Dispatcher.BeginInvoke(new Action(RefreshPositionChoices));
        }
        RefreshPositionChoices();
        SizeChanged += (_, _) => ArrangeFields(); Loaded += (_, _) => ArrangeFields();
        Closing += (_, e) => { if (saving) e.Cancel = true; };
    }

    void ArrangeFields()
    {
        var columns = ActualWidth < 720 ? 1 : 2;
        foreach (var (grid, fields) in layouts)
        {
            grid.RowDefinitions.Clear(); var row = 0; var column = 0;
            foreach (var (element, wide) in fields)
            {
                if (wide && column > 0) { row++; column = 0; }
                while (grid.RowDefinitions.Count <= row) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                Grid.SetRow(element, row); Grid.SetColumn(element, column); Grid.SetColumnSpan(element, columns == 1 || wide ? 2 : 1);
                element.Margin = new Thickness(0, 0, !wide && columns == 2 && column == 0 ? 20 : 0, 18);
                column += wide ? columns : 1; if (column >= columns) { row++; column = 0; }
            }
        }
    }
    void ShowFeedback(string text, bool error)
    {
        feedback.Text = text; feedback.Foreground = Brush(error ? "#B42318" : Ui.Accent);
        feedbackBox.Background = Brush(error ? "#FFF0EE" : Ui.Mint); feedbackBox.Visibility = Visibility.Visible;
    }
    static string FormTitle(string kind) => kind switch
    {
        "personal" => "Thông tin cá nhân", "contractFlow" => "Hợp đồng & liên kết hồ sơ", "transferFlow" => "Thay đổi công tác", "leaveFlow" => "Ghi nhận nghỉ việc",
        "leaveRequestFlow" => "Đơn đăng ký nghỉ phép", "overtimeRequestFlow" => "Đăng ký tăng ca (OT)", "advanceRequestFlow" => "Đề nghị tạm ứng lương",
        "salaryFlow" => "Điều chỉnh lương", "disciplineFlow" => "Khen thưởng & Kỷ luật", "rules" => "Quy tắc tính & Thuế TNCN", "password" => "Đổi mật khẩu", "upload" => "Liên kết tài liệu",
        _ => Schema.Names.GetValueOrDefault(kind, "Chi tiết")
    };
    static string FormDescription(string kind) => kind switch
    {
        "contractFlow" => "Quản lý hợp đồng và chọn đồng bộ quá trình công tác, lịch sử lương của nhân viên.",
        "transferFlow" => "Ghi nhận thay đổi công tác theo ngày hiệu lực và điều chỉnh lương nếu cần.",
        "leaveFlow" => "Ghi nhận quyết định nghỉ việc, đối chiếu tài sản/đào tạo và chốt hợp đồng liên quan.",
        "leaveRequestFlow" or "leaves" => "Ghi nhận đơn nghỉ phép; Phép năm tự động kiểm tra quỹ phép theo thâm niên và đồng bộ sang Bảng chấm công & Bảng lương.",
        "overtimeRequestFlow" or "overtime" => "Đăng ký làm thêm giờ theo Điều 98 & 107 BLLĐ (150%/200%/300%, trần 60h/tháng); tự đồng bộ Bảng công và miễn thuế phần OT vượt chuẩn.",
        "advanceRequestFlow" or "advances" => "Ghi nhận tạm ứng lương; tự động khấu trừ vào Bảng lương của kỳ đã chọn và chốt trạng thái khi khóa lương.",
        "attendance" => "Điều chỉnh công thực tế, ca làm, đi muộn và giờ tăng ca cho nhân sự (khi bảng công ở trạng thái Nháp).",
        "salary" or "salaryFlow" => "Lưu mức thu nhập theo ngày hiệu lực. Các khoản tiền sử dụng đơn vị VNĐ.",
        "dependents" => "Khai báo thân nhân, liên hệ khẩn cấp và người phụ thuộc giảm trừ gia cảnh (tự đồng bộ tính thuế TNCN).",
        "assets" => "Quản lý thiết bị, công cụ cấp phát cho nhân sự; tự động đối chiếu khi bàn giao nghỉ việc.",
        "insurance" => "Theo dõi quá trình báo tăng, báo giảm, điều chỉnh mức đóng và chế độ BHXH / BHYT / BHTN.",
        "training" => "Quản lý khóa đào tạo, chứng chỉ hành nghề, ngày hết hạn và cam kết làm việc sau đào tạo.",
        "reviews" => "Đánh giá thử việc, định kỳ và KPI (nhân viên tự đánh giá + quản lý đánh giá); nhập Kỳ lương áp dụng để tự động gắn % KPI vào Bảng lương.",
        "candidates" => "Quản lý hồ sơ ứng viên, điểm phỏng vấn, mức Offer; có thể xuất Thư mời nhận việc (.docx/HTML) và chuyển thành nhân viên 1 chạm.",
        "rules" => "Thiết lập quy tắc thử việc, hợp đồng, ngày công chuẩn, trần BHXH và biểu thuế TNCN (chuẩn 2026 5 bậc hoặc 2020 7 bậc).",
        "password" => "Cập nhật mật khẩu để bảo vệ tài khoản của bạn.",
        "employees" or "personal" => "Hoàn thiện thông tin theo từng nhóm để hồ sơ dễ tra cứu và quản lý.",
        _ => "Kiểm tra thông tin trước khi lưu. Các mục có dấu * là thông tin bắt buộc."
    };
    internal static string SectionFor(string kind, string key)
    {
        if (key == "employeeId") return "Nhân viên liên quan";
        if (kind is "employees" or "personal") return key switch
        {
            "code" or "name" or "gender" or "birthDate" or "maritalStatus" or "children" or "ethnicity" or "religion" or "nationality" => "Thông tin cá nhân",
            "department" or "position" or "managerId" or "level" or "jobType" or "source" or "joinDate" or "status" => "Thông tin công việc",
            "idNumber" or "idDate" or "idExpiryDate" or "taxCode" or "socialInsuranceNo" or "healthInsurancePlace" => "Giấy tờ, thuế & bảo hiểm",
            "education" or "school" or "major" or "graduationYear" or "classification" => "Trình độ học vấn",
            "workEmail" or "personalEmail" or "phone" or "address" => "Thông tin liên hệ",
            "bankAccount" or "bank" => "Tài khoản ngân hàng", "probationStart" or "probationEnd" => "Thử việc", _ => "Ghi chú"
        };
        if (kind is "contracts" or "contractFlow") return key switch
        {
            "number" or "unit" or "type" or "parentNumber" => "Thông tin hợp đồng",
            "signed" or "signedDate" or "startDate" or "endDate" or "terminated" => "Thời hạn & hiệu lực",
            "department" or "position" or "syncWork" or "syncSalary" => "Liên kết hồ sơ nhân sự",
            "baseSalary" or "insuranceSalary" or "currentSalary" or "kpi" or "allowance" => "Thu nhập & phụ cấp", _ => "Nội dung & ghi chú"
        };
        if (kind is "salary" or "salaryFlow" or "transferFlow") return key switch
        {
            "currentSalary" or "baseSalary" or "kpi" or "allowance" or "syncSalary" => "Thu nhập & phụ cấp", "notes" => "Ghi chú",
            _ => kind == "transferFlow" ? "Thông tin thay đổi công tác" : "Thời điểm áp dụng"
        };
        return kind switch
        {
            "discipline" or "disciplineFlow" => key is "recordType" or "title" or "eventDate" ? "Thông tin khen thưởng / vụ việc" : "Quyết định & xử lý",
            "leaves" or "leaveRequestFlow" => key is "leaveType" or "startDate" or "endDate" or "days" or "paid" or "status" ? "Thời gian & loại nghỉ phép" : "Lý do & ghi chú",
            "overtime" or "overtimeRequestFlow" => key is "workDate" or "otType" or "hours" or "multiplier" or "status" ? "Thời gian & hệ số tăng ca" : "Nội dung & ghi chú",
            "advances" or "advanceRequestFlow" => key is "requestDate" or "deductPeriod" or "amount" or "status" ? "Thông tin tạm ứng & kỳ trừ" : "Lý do & ghi chú",
            "attendance" => key is "period" or "shiftName" or "standardDays" or "workedDays" or "paidLeaveDays" or "unpaidLeaveDays" or "status" ? "Công chuẩn & ngày công" : key is "lateCount" or "lateMinutes" or "otWeekdayHours" or "otWeekendHours" or "otHolidayHours" ? "Đi muộn & Tăng ca (OT)" : "Ghi chú",
            "dependents" => key is "isTaxDependent" or "deductionStart" or "deductionEnd" or "taxCode" ? "Giảm trừ gia cảnh (Thuế TNCN)" : "Thông tin thân nhân & liên hệ",
            "assets" => key is "assetCode" or "assetName" or "category" or "serialNumber" or "value" ? "Thông tin tài sản" : "Bàn giao & thu hồi",
            "insurance" => key is "eventType" or "effectiveDate" or "insuranceSalary" or "status" ? "Nghiệp vụ BHXH" : "Thông tin sổ BHXH & BHYT",
            "training" => key is "courseName" or "recordType" or "provider" or "certificateNo" or "result" ? "Thông tin khóa học / chứng chỉ" : "Thời hạn, chi phí & cam kết",
            "reviews" => key is "reviewType" or "period" or "reviewDate" or "reviewer" or "selfScore" or "managerScore" or "score" or "kpiCompletion" or "payrollPeriod" or "rating" or "recommendation" ? "Kết quả đánh giá & KPI" : "Nhận xét chi tiết",
            "candidates" => key is "department" or "position" or "source" or "appliedDate" or "expectedSalary" or "offerSalary" or "expectedJoinDate" or "interviewDate" or "interviewer" or "interviewScore" or "stage" or "rejectReason" ? "Thông tin ứng tuyển, phỏng vấn & Offer" : "Hồ sơ ứng viên",
            "rules" => key is "taxRegime" or "standardWorkDays" or "workHoursPerDay" or "insuranceCap" or "lunchAllowanceExempt" ? "Chính sách Chấm công, BHXH & Thuế TNCN" : "Quy tắc thử việc, hợp đồng & cảnh báo",
            "leaveFlow" => "Quyết định nghỉ việc", "statuses" => "Tình trạng & công tác", "users" => "Thông tin tài khoản",
            "password" => "Thông tin bảo mật", _ => "Thông tin chi tiết"
        };
    }
    static SolidColorBrush Brush(string color) => Ui.Brush(color);
    static string S(JsonObject item, string key) => item[key]?.ToString() ?? "";
    static bool Same(string a, string b) => a.Trim().Equals(b.Trim(), StringComparison.CurrentCultureIgnoreCase);
    static bool Active(JsonObject item) => S(item, "active") is not ("false" or "False" or "0");
    static List<JsonObject> Entries(JsonObject? value, string key) => (value?[key] as JsonArray)?.OfType<JsonObject>().ToList() ?? [];
    static string DateText(DatePicker date) => (date.Template?.FindName("PART_TextBox", date) as TextBox)?.Text ?? date.Text ?? "";
    static bool DateTextValid(string text) => string.IsNullOrWhiteSpace(text) || DateTime.TryParse(text, CultureInfo.GetCultureInfo("vi-VN"), DateTimeStyles.None, out _);
    string Value(string key) => controls.GetValueOrDefault(key) switch
    {
        TextBox text => text.Text.Trim(), PasswordBox password => password.Password,
        DatePicker date => date.SelectedDate?.ToString("yyyy-MM-dd") ?? "",
        ComboBox combo when combo.IsEditable => combo.Text.Trim(), ComboBox combo => combo.SelectedValue?.ToString() ?? "", _ => ""
    };
    JsonObject? DepartmentEntry() => catalogDepartments.FirstOrDefault(x => Same(S(x, "name"), controls.ContainsKey("department") ? Value("department") : S(original, "department")));
    IEnumerable<JsonObject> ApplicablePositions()
    {
        var departmentId = DepartmentEntry() is JsonObject department ? S(department, "id") : "";
        return catalogPositions.Where(x => S(x, "departmentId") == "" || S(x, "departmentId") == departmentId);
    }
    void RefreshPositionChoices()
    {
        if (refreshingPositions || controls.GetValueOrDefault("position") is not ComboBox position) return;
        refreshingPositions = true;
        try
        {
            var current = position.Text;
            position.ItemsSource = ApplicablePositions().Where(Active).Select(x => S(x, "name")).Concat(legacyPositions)
                .Append(S(original, "position")).Append(current).Where(x => x != "").Distinct(StringComparer.CurrentCultureIgnoreCase).OrderBy(x => x).ToList();
            position.Text = current;
        }
        finally { refreshingPositions = false; }
    }
    void SetFieldError(string key, string message)
    {
        if (!fieldErrors.TryGetValue(key, out var label)) return;
        label.Text = message; label.Visibility = message == "" ? Visibility.Collapsed : Visibility.Visible;
    }
    bool ValidateFields()
    {
        var invalid = new List<string>();
        void Invalid(string key, string message) { if (!controls.ContainsKey(key)) return; SetFieldError(key, message); if (!invalid.Contains(key)) invalid.Add(key); }
        foreach (var field in formFields)
        {
            SetFieldError(field.Key, ""); var value = Value(field.Key);
            if (field.Label.Contains('*') && value == "") Invalid(field.Key, "Vui lòng nhập " + field.Label.Replace("*", "").Trim().ToLowerInvariant() + ".");
            if (field.Type == "date" && controls[field.Key] is DatePicker date)
            {
                if (dateErrors.TryGetValue(field.Key, out var error) || !DateTextValid(DateText(date))) Invalid(field.Key, error ?? "Ngày không hợp lệ. Nhập ngày/tháng/năm hoặc chọn trên lịch.");
            }
            if (field.Type == "money" && value != "" && (!decimal.TryParse(value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount) || amount < 0))
                Invalid(field.Key, "Nhập số tiền không âm, không có dấu phân cách hàng nghìn. Phần thập phân dùng dấu chấm.");
        }
        if (controls.ContainsKey("department") && Value("department") != "" && catalogDepartments.Count > 0)
        {
            var entry = DepartmentEntry(); var unchanged = Same(Value("department"), S(original, "department"));
            if (entry != null && !Active(entry) && !unchanged) Invalid("department", "Phòng ban đã ngừng theo dõi. Chọn phòng ban đang hoạt động.");
            if (entry == null && !unchanged && !legacyDepartments.Any(x => Same(x, Value("department")))) Invalid("department", "Phòng ban chưa có trong danh mục. Nhờ quản trị viên khai báo tại Cơ cấu tổ chức.");
        }
        if (controls.ContainsKey("position") && Value("position") != "" && catalogPositions.Count > 0)
        {
            var unchanged = Same(Value("position"), S(original, "position")) && (!controls.ContainsKey("department") || Same(Value("department"), S(original, "department")));
            var named = catalogPositions.Where(x => Same(S(x, "name"), Value("position"))).ToList();
            var applicable = ApplicablePositions().FirstOrDefault(x => Same(S(x, "name"), Value("position")));
            if (!unchanged && named.Count > 0 && applicable == null) Invalid("position", "Vị trí này thuộc phòng ban khác. Chọn vị trí phù hợp hoặc vị trí dùng chung.");
            else if (!unchanged && applicable != null && !Active(applicable)) Invalid("position", "Vị trí đã ngừng theo dõi. Chọn vị trí đang hoạt động.");
            else if (!unchanged && named.Count == 0 && !legacyPositions.Any(x => Same(x, Value("position")))) Invalid("position", "Vị trí chưa có trong danh mục. Nhờ quản trị viên bổ sung tại Cơ cấu tổ chức.");
        }
        if (invalid.Count == 0) return true;
        ShowFeedback($"Có {invalid.Count} mục cần kiểm tra trước khi lưu.", true); controls[invalid[0]].BringIntoView(); controls[invalid[0]].Focus(); return false;
    }
    void Set(string key, string value) { if (controls[key] is TextBox t) t.Text = value; }
    JsonObject Collect()
    {
        var b = (JsonObject)original.DeepClone();
        foreach (var key in controls.Keys) b[key] = Value(key);
        if (controls.ContainsKey("department")) { b.Remove("departmentId"); if (DepartmentEntry() is JsonObject department) b["departmentId"] = S(department, "id"); }
        if (controls.ContainsKey("position"))
        {
            b.Remove("positionId");
            var position = ApplicablePositions().OrderByDescending(x => S(x, "departmentId") != "").FirstOrDefault(x => Same(S(x, "name"), Value("position")));
            if (position != null) b["positionId"] = S(position, "id");
        }
        return b;
    }
    record Choice(string Id, string Label);
}
