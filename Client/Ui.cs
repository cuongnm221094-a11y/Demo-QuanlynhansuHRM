using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;

namespace BaoLai.Client;

internal static class Ui {
    public static string AppName { get; set; } = ClientPreferences.DefaultName;
    static ImageSource? appIcon;
    public static ImageSource? AppIcon {
        get => appIcon ?? ClientPreferences.DefaultIcon();
        set => appIcon = value;
    }

    public const string Ink = "#1F2937",
        Muted = "#64748B",
        Accent = "#2563EB",
        AccentDark = "#1D4ED8",
        Mint = "#EBF3FF",         // Soft primary blue tint (kept name for compatibility across modules)
        Canvas = "#F1F4F9",       // Airy cool-gray workspace surface
        Line = "#E5E7EB",         // Hairline neutral border
        Rail = "#FFFFFF",         // Crisp white left navigation
        RailActive = "#EBF3FF",   // Active nav pill fill
        RailHover = "#F4F7FC",    // Hover nav fill
        RailText = "#1F2937",     // Dark slate nav label on white rail
        RailMuted = "#64748B";    // Muted section header on white rail

    public static readonly string[] ChartPalette = ["#2563EB", "#0EA5E9", "#10B981", "#F59E0B", "#8B5CF6", "#EC4899"];

    static readonly (string ink, string fill)[] AvatarPalettes = [
        ("#1D4ED8", "#DBEAFE"), ("#047857", "#D1FAE5"), ("#6D28D9", "#EDE9FE"), ("#C2410C", "#FFEDD5"),
        ("#0F766E", "#CCFBF1"), ("#BE123C", "#FFE4E6"), ("#4338CA", "#E0E7FF"), ("#B45309", "#FEF3C7")
    ];

    static readonly Dictionary<string, SolidColorBrush> brushes = new(StringComparer.OrdinalIgnoreCase);

    public static SolidColorBrush Brush(string hex) {
        lock (brushes) {
            if (brushes.TryGetValue(hex, out var brush)) return brush;
            brush = new((Color)ColorConverter.ConvertFromString(hex));
            brush.Freeze();
            brushes.Add(hex, brush);
            return brush;
        }
    }

    public static LinearGradientBrush Gradient(string fromHex, string toHex, double angleDegrees = 135) {
        var g = new LinearGradientBrush(
            (Color)ColorConverter.ConvertFromString(fromHex),
            (Color)ColorConverter.ConvertFromString(toHex),
            angleDegrees);
        g.Freeze();
        return g;
    }

    public static DropShadowEffect SoftShadow(double blur = 14, double depth = 2, double opacity = 0.06) =>
        new() { BlurRadius = blur, ShadowDepth = depth, Direction = 270, Opacity = opacity, Color = Color.FromRgb(15, 23, 42) };

    public static TextBlock Text(string text, double size = 13, string color = Ink, bool bold = false) =>
        new() { Text = text, FontSize = size, Foreground = Brush(color), FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center };

    public static TextBlock Icon(string glyph, double size = 16, string color = "#64748B") =>
        new() { Text = glyph, FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = size, Foreground = Brush(color), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };

    public static Border IconBadge(string glyph, string color, string fill, double boxSize = 36, double iconSize = 16, double radius = 10) =>
        new() {
            Width = boxSize, Height = boxSize, CornerRadius = new CornerRadius(radius),
            Background = Brush(fill), VerticalAlignment = VerticalAlignment.Center,
            Child = Icon(glyph, iconSize, color)
        };

    public static Border Card(UIElement child, Thickness? padding = null) =>
        new() {
            Background = Brushes.White,
            BorderBrush = Brush("#E6EAF2"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = padding ?? new Thickness(20),
            Effect = SoftShadow(),
            Child = child
        };

    public static Border Badge(string text, string color = Accent, string background = Mint) =>
        new() {
            Background = Brush(background),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(9, 3.5, 9, 3.5),
            HorizontalAlignment = HorizontalAlignment.Left,
            Child = Text(text, 11, color, true)
        };

    public static Border DotBadge(string text, string color = Accent, string background = Mint) {
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(new Ellipse { Width = 6, Height = 6, Fill = Brush(color), Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center });
        row.Children.Add(Text(text, 11, color, true));
        return new Border {
            Background = Brush(background),
            CornerRadius = new CornerRadius(11),
            Padding = new Thickness(9, 3.5, 10, 3.5),
            HorizontalAlignment = HorizontalAlignment.Left,
            Child = row
        };
    }

    public static Border Avatar(string name, double size = 36) {
        var clean = name?.Trim() ?? "";
        var parts = clean.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var initials = parts.Length == 0 ? "HR"
            : parts.Length == 1 ? parts[0][..Math.Min(2, parts[0].Length)].ToUpperInvariant()
            : (parts[0][..1] + parts[^1][..1]).ToUpperInvariant();
        var hash = 0;
        foreach (var ch in clean) hash = unchecked(hash * 31 + ch);
        var (ink, fill) = AvatarPalettes[Math.Abs(hash) % AvatarPalettes.Length];
        return new Border {
            Width = size, Height = size,
            Background = Brush(fill),
            CornerRadius = new CornerRadius(size / 2),
            Child = new TextBlock {
                Text = initials,
                Foreground = Brush(ink),
                FontWeight = FontWeights.Bold,
                FontSize = Math.Max(10, size * 0.34),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };
    }

    public static Border ProgressBar(int percent, double height = 6, string? fillHex = null) {
        var clamped = Math.Clamp(percent, 0, 100);
        var barColor = fillHex ?? (clamped >= 85 ? "#10B981" : clamped >= 60 ? "#F59E0B" : "#EF4444");
        var track = new Grid { Height = height };
        track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(1, clamped), GridUnitType.Star) });
        track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0, 100 - clamped), GridUnitType.Star) });
        var bg = new Border { Background = Brush("#E5E7EB"), CornerRadius = new CornerRadius(height / 2) };
        Grid.SetColumnSpan(bg, 2);
        track.Children.Add(bg);
        if (clamped > 0) track.Children.Add(new Border { Background = Brush(barColor), CornerRadius = new CornerRadius(height / 2) });
        return new Border { Child = track };
    }

    public static (string ink, string fill) StatusColors(string text) {
        if (text is "Đang làm" or "Đang hiệu lực" or "Đã ký" or "Đã hoàn tất" or "Hoàn tất" or "Đã duyệt" or "Đã khấu trừ" or "Hợp lệ" or "Đã nhập" or "Khen thưởng" or "Đã thu hồi" or "Đạt" or "Xuất sắc" or "Xuất sắc (A)" or "Tốt (B)" or "Đạt thử việc" or "Đã chốt" or "Đã chi trả" or "Đã nhận việc" or "Báo tăng" or "Có" or "Khớp số đã khấu trừ")
            return ("#047857", "#ECFDF5");
        if (text.StartsWith("Sắp hết hạn", StringComparison.OrdinalIgnoreCase) || text.Contains("chờ", StringComparison.OrdinalIgnoreCase) || text.Contains("thử việc", StringComparison.OrdinalIgnoreCase) || text.StartsWith("Chưa", StringComparison.OrdinalIgnoreCase) || text.StartsWith("Tạm", StringComparison.OrdinalIgnoreCase) || text is "Đang sử dụng" or "Đang học" or "Nháp" or "Đã nộp cơ quan BH" or "Đề nghị nhận việc (Offer)" or "Phỏng vấn vòng 1" or "Phỏng vấn vòng 2" or "Đạt yêu cầu (C)" or "Được hoàn / bù trừ")
            return ("#B45309", "#FFFBEB");
        if (text.Contains("hết hạn", StringComparison.OrdinalIgnoreCase) || text.Contains("quá hạn", StringComparison.OrdinalIgnoreCase) || text is "Đã nghỉ" or "Đã chấm dứt" or "Từ chối" or "Đã hủy" or "Cần sửa" or "Báo mất / Hư hỏng" or "Không đạt" or "Không đạt thử việc" or "Cần cải thiện (D)" or "Ứng viên từ chối" or "Báo giảm" or "Phải nộp thêm" || text.Contains("Kỷ luật") || text.Contains("chưa thu hồi") || text.Contains("Rủi ro"))
            return ("#DC2626", "#FEF2F2");
        return ("#2563EB", "#EBF3FF");
    }

    public static bool IsMoneyKey(string key) =>
        key is "currentSalary" or "baseSalary" or "insuranceSalary" or "kpi" or "allowance" or "rewardAmount" or "value" or "cost" or "expectedSalary" or "offerSalary" or "bonus" or "deduction" or "grossSalary" or "bhxhEmployee" or "bhytEmployee" or "bhtnEmployee" or "insuranceEmployer" or "taxableIncome" or "pitTax" or "netSalary" or "amount" or "otPay" or "otTaxExempt" or "taxExemptIncome" or "actualKpi" or "personalDeduction" or "advanceDeduction" or "employerTotalCost" or "insuranceCap" or "lunchAllowanceExempt" or "totalGross" or "totalOtPay" or "totalTaxExempt" or "totalInsuranceEmployee" or "totalPersonalDeduction" or "annualAssessableIncome" or "annualTaxDue" or "totalTaxWithheld" or "taxDifference" or "totalNet";

    public static string FormatValue(string key, string text) {
        if (IsMoneyKey(key) && decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out var amount))
            return amount.ToString("#,0.############################", CultureInfo.GetCultureInfo("vi-VN"));
        if ((key.EndsWith("Date", StringComparison.Ordinal) || key is "date" or "probationStart" or "probationEnd" or "deductionStart" or "deductionEnd") && DateTime.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            return date.ToString("dd/MM/yyyy");
        return text;
    }

    public static DataGridColumn Column(Field field) {
        var binding = new Binding("[" + field.Key + "]");
        var width = new DataGridLength(field.Key is "name" or "employeeName" or "title" or "courseName" or "assetName" or "fullName" ? 2 : 1, DataGridLengthUnitType.Star);
        if (field.Key is "status" or "state" or "category" or "caseStatus" or "signed" or "importState" or "recordType" or "stage" or "rating" or "result" or "eventType" or "isTaxDependent" or "settlementStatus") {
            var badge = new FrameworkElementFactory(typeof(Border));
            badge.SetValue(Border.CornerRadiusProperty, new CornerRadius(11));
            badge.SetValue(Border.PaddingProperty, new Thickness(9, 4, 10, 4));
            badge.SetValue(Border.HorizontalAlignmentProperty, HorizontalAlignment.Left);
            badge.SetBinding(Border.BackgroundProperty, new Binding(binding.Path.Path) { Converter = new CellValueConverter("fill") });

            var row = new FrameworkElementFactory(typeof(StackPanel));
            row.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
            row.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);

            var dot = new FrameworkElementFactory(typeof(Ellipse));
            dot.SetValue(FrameworkElement.WidthProperty, 6.0);
            dot.SetValue(FrameworkElement.HeightProperty, 6.0);
            dot.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 6, 0));
            dot.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            dot.SetBinding(Shape.FillProperty, new Binding(binding.Path.Path) { Converter = new CellValueConverter("ink") });
            row.AppendChild(dot);

            var label = new FrameworkElementFactory(typeof(TextBlock));
            label.SetBinding(TextBlock.TextProperty, binding);
            label.SetBinding(TextBlock.ForegroundProperty, new Binding(binding.Path.Path) { Converter = new CellValueConverter("ink") });
            label.SetValue(TextBlock.FontSizeProperty, 11.0);
            label.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
            row.AppendChild(label);

            badge.AppendChild(row);
            return new DataGridTemplateColumn { Header = field.Label, SortMemberPath = binding.Path.Path, CellTemplate = new DataTemplate { VisualTree = badge }, Width = width, MinWidth = field.Key == "category" ? 162 : 134 };
        }
        binding.Converter = new CellValueConverter(field.Key);
        var style = new Style(typeof(TextBlock));
        style.Setters.Add(new Setter(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis));
        style.Setters.Add(new Setter(TextBlock.ToolTipProperty, new Binding(binding.Path.Path)));
        if (field.Key is "name" or "employeeName" or "number" or "code" or "fullName") {
            style.Setters.Add(new Setter(TextBlock.FontWeightProperty, FontWeights.SemiBold));
            style.Setters.Add(new Setter(TextBlock.ForegroundProperty, Brush(field.Key == "code" ? Accent : Ink)));
        } else if (IsMoneyKey(field.Key)) {
            style.Setters.Add(new Setter(TextBlock.TextAlignmentProperty, TextAlignment.Right));
            style.Setters.Add(new Setter(TextBlock.FontWeightProperty, field.Key is "netSalary" or "grossSalary" or "currentSalary" or "employerTotalCost" ? FontWeights.SemiBold : FontWeights.Normal));
            style.Setters.Add(new Setter(TextBlock.ForegroundProperty, Brush(field.Key == "netSalary" ? "#047857" : Ink)));
        }
        return new DataGridTextColumn { Header = field.Label, Binding = binding, ElementStyle = style, Width = width, MinWidth = field.Key is "name" or "employeeName" ? 184 : field.Key == "title" ? 215 : 108 };
    }
}

internal sealed class CellValueConverter(string format) : IValueConverter {
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) {
        var text = value?.ToString() ?? "";
        if (format is "ink" or "fill") {
            var colors = Ui.StatusColors(text);
            return Ui.Brush(format == "ink" ? colors.ink : colors.fill);
        }
        return Ui.FormatValue(format, text);
    }
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}
