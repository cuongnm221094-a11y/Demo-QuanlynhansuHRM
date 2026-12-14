using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace BaoLai.Client;

internal static class Ui {
    public const string Ink="#172B39", Muted="#506574", Accent="#0F665E", Mint="#E8F4F0", Canvas="#F4F7FA", Line="#DCE6ED", Rail="#152D3B", RailActive="#254754", RailText="#F3F8FA", RailMuted="#ACC0CD";
    static readonly Dictionary<string,SolidColorBrush> brushes=new(StringComparer.OrdinalIgnoreCase);
    public static SolidColorBrush Brush(string hex){
        lock(brushes){
            if(brushes.TryGetValue(hex,out var brush))return brush;
            brush=new((Color)ColorConverter.ConvertFromString(hex));brush.Freeze();brushes.Add(hex,brush);return brush;
        }
    }
    public static TextBlock Text(string text,double size=13,string color="#18243D",bool bold=false)=>new(){Text=text,FontSize=size,Foreground=Brush(color),FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,VerticalAlignment=VerticalAlignment.Center};
    public static TextBlock Icon(string glyph,double size=17,string color="#748198")=>new(){Text=glyph,FontFamily=new FontFamily("Segoe MDL2 Assets"),FontSize=size,Foreground=Brush(color),VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center};
    public static Border Card(UIElement child,Thickness? padding=null)=>new(){Background=Brushes.White,BorderBrush=Brush("#E5EAF3"),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(12),Padding=padding??new Thickness(20),Child=child};
    public static Border Badge(string text,string color=Accent,string background=Mint)=>new(){Background=Brush(background),CornerRadius=new CornerRadius(5),Padding=new Thickness(8,4,8,4),HorizontalAlignment=HorizontalAlignment.Left,Child=Text(text,11,color,true)};
    public static Border Avatar(string name,double size=36){var parts=name.Split(' ',StringSplitOptions.RemoveEmptyEntries);var initials=parts.Length==0?"HR":parts.Length==1?parts[0][..1].ToUpperInvariant():(parts[0][..1]+parts[^1][..1]).ToUpperInvariant();return new(){Width=size,Height=size,Background=Brush(Mint),CornerRadius=new CornerRadius(size/2),Child=new TextBlock{Text=initials,Foreground=Brush(Accent),FontWeight=FontWeights.SemiBold,FontSize=size/3,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center}};}
    public static (string ink,string fill) StatusColors(string text){
        if(text is "Đang làm" or "Đang hiệu lực" or "Đã ký" or "Đã hoàn tất" or "Hoàn tất" or "Đã duyệt" or "Đã khấu trừ" or "Hợp lệ" or "Đã nhập" or "Khen thưởng" or "Đã thu hồi" or "Đạt" or "Xuất sắc" or "Xuất sắc (A)" or "Tốt (B)" or "Đạt thử việc" or "Đã chốt" or "Đã chi trả" or "Đã nhận việc" or "Báo tăng" or "Có" or "Khớp số đã khấu trừ")return("#087A5A","#E9F8F1");
        if(text.StartsWith("Sắp hết hạn",StringComparison.OrdinalIgnoreCase)||text.Contains("chờ",StringComparison.OrdinalIgnoreCase)||text.Contains("thử việc",StringComparison.OrdinalIgnoreCase)||text.StartsWith("Chưa",StringComparison.OrdinalIgnoreCase)||text.StartsWith("Tạm",StringComparison.OrdinalIgnoreCase)||text is "Đang sử dụng" or "Đang học" or "Nháp" or "Đã nộp cơ quan BH" or "Đề nghị nhận việc (Offer)" or "Phỏng vấn vòng 1" or "Phỏng vấn vòng 2" or "Đạt yêu cầu (C)" or "Được hoàn / bù trừ")return("#80501B","#FFF2DC");
        if(text.Contains("hết hạn",StringComparison.OrdinalIgnoreCase)||text.Contains("quá hạn",StringComparison.OrdinalIgnoreCase)||text is "Đã nghỉ" or "Đã chấm dứt" or "Từ chối" or "Đã hủy" or "Cần sửa" or "Báo mất / Hư hỏng" or "Không đạt" or "Không đạt thử việc" or "Cần cải thiện (D)" or "Ứng viên từ chối" or "Báo giảm" or "Phải nộp thêm"||text.Contains("Kỷ luật")||text.Contains("chưa thu hồi")||text.Contains("Rủi ro"))return("#A23434","#FFF0F0");
        return("#385367","#EAF1F6");
    }
    public static string FormatValue(string key,string text){
        if(key is "currentSalary" or "baseSalary" or "insuranceSalary" or "kpi" or "allowance" or "rewardAmount" or "value" or "cost" or "expectedSalary" or "offerSalary" or "bonus" or "deduction" or "grossSalary" or "bhxhEmployee" or "bhytEmployee" or "bhtnEmployee" or "insuranceEmployer" or "taxableIncome" or "pitTax" or "netSalary" or "amount" or "otPay" or "otTaxExempt" or "taxExemptIncome" or "actualKpi" or "personalDeduction" or "advanceDeduction" or "employerTotalCost" or "insuranceCap" or "lunchAllowanceExempt" or "totalGross" or "totalOtPay" or "totalTaxExempt" or "totalInsuranceEmployee" or "totalPersonalDeduction" or "annualAssessableIncome" or "annualTaxDue" or "totalTaxWithheld" or "taxDifference" or "totalNet"
            &&decimal.TryParse(text,NumberStyles.Number,CultureInfo.InvariantCulture,out var amount))return amount.ToString("#,0.############################",CultureInfo.GetCultureInfo("vi-VN"));
        if((key.EndsWith("Date",StringComparison.Ordinal)||key is "date" or "probationStart" or "probationEnd" or "deductionStart" or "deductionEnd")&&DateTime.TryParseExact(text,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var date))return date.ToString("dd/MM/yyyy");
        return text;
    }
    public static DataGridColumn Column(Field field){
        var binding=new Binding("["+field.Key+"]");var width=new DataGridLength(field.Key is "name" or "employeeName" or "title" or "courseName" or "assetName" or "fullName"?2:1,DataGridLengthUnitType.Star);
        if(field.Key is "status" or "state" or "category" or "caseStatus" or "signed" or "importState" or "recordType" or "stage" or "rating" or "result" or "eventType" or "isTaxDependent" or "settlementStatus"){
            var badge=new FrameworkElementFactory(typeof(Border));badge.SetValue(Border.CornerRadiusProperty,new CornerRadius(5));badge.SetValue(Border.PaddingProperty,new Thickness(8,5,8,5));badge.SetValue(Border.HorizontalAlignmentProperty,HorizontalAlignment.Left);badge.SetBinding(Border.BackgroundProperty,new Binding(binding.Path.Path){Converter=new CellValueConverter("fill")});
            var label=new FrameworkElementFactory(typeof(TextBlock));label.SetBinding(TextBlock.TextProperty,binding);label.SetBinding(TextBlock.ForegroundProperty,new Binding(binding.Path.Path){Converter=new CellValueConverter("ink")});label.SetValue(TextBlock.FontSizeProperty,11.0);label.SetValue(TextBlock.FontWeightProperty,FontWeights.Medium);badge.AppendChild(label);
            return new DataGridTemplateColumn{Header=field.Label,SortMemberPath=binding.Path.Path,CellTemplate=new DataTemplate{VisualTree=badge},Width=width,MinWidth=field.Key=="category"?155:132};
        }
        binding.Converter=new CellValueConverter(field.Key);
        var style=new Style(typeof(TextBlock));style.Setters.Add(new Setter(TextBlock.TextTrimmingProperty,TextTrimming.CharacterEllipsis));style.Setters.Add(new Setter(TextBlock.ToolTipProperty,new Binding(binding.Path.Path)));
        if(field.Key is "name" or "employeeName" or "number" or "code")style.Setters.Add(new Setter(TextBlock.FontWeightProperty,FontWeights.SemiBold));
        return new DataGridTextColumn{Header=field.Label,Binding=binding,ElementStyle=style,Width=width,MinWidth=field.Key is "name" or "employeeName"?180:field.Key=="title"?215:108};
    }
}

internal sealed class CellValueConverter(string format):IValueConverter {
    public object Convert(object value,Type targetType,object parameter,CultureInfo culture){
        var text=value?.ToString()??"";if(format is "ink" or "fill"){var colors=Ui.StatusColors(text);return Ui.Brush(format=="ink"?colors.ink:colors.fill);}
        return Ui.FormatValue(format,text);
    }
    public object ConvertBack(object value,Type targetType,object parameter,CultureInfo culture)=>Binding.DoNothing;
}
