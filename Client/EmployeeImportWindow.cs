using System.Data;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace BaoLai.Client;

internal sealed class EmployeeImportWindow : Window {
    readonly Func<JsonObject,Task<JsonNode>> submit;
    readonly HashSet<string> existingCodes;
    readonly int probationDays;
    readonly DataGrid grid=new(){RowHeight=38};
    readonly TextBox issues=new(){IsReadOnly=true,AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Visibility=Visibility.Collapsed,MinHeight=72,MaxHeight=114,Margin=new Thickness(0,6,0,0)};
    readonly TextBlock source=Ui.Text("Chọn file Excel để xem trước hồ sơ.",13,Ui.Muted);
    readonly TextBlock feedback=Ui.Text("",12,Ui.Muted);
    readonly ComboBox group=new(){Width=195,Margin=new Thickness(0)};
    readonly CheckBox calculate=new(){VerticalAlignment=VerticalAlignment.Center,IsChecked=true};
    readonly Button pick,save,exportErrors,openErrors;
    readonly Dictionary<string,Field[]> groups;
    Excel.Preview? preview;
    string? selectedPath;
    string? reportPath;
    List<int> pending=[];
    string batchId="";
    bool busy,completed;
    public int ImportedCount {get;private set;}
    public bool ImportAttempted {get;private set;}

    public EmployeeImportWindow(IEnumerable<JsonObject> existing,int probationDays,Func<JsonObject,Task<JsonNode>> submit){
        this.probationDays=probationDays;this.submit=submit;
        existingCodes=existing.Select(row=>row["code"]?.ToString()?.Trim()??"").ToHashSet(StringComparer.OrdinalIgnoreCase);
        groups=Schema.Employee.GroupBy(field=>EditWindow.SectionFor("employees",field.Key)).ToDictionary(section=>section.Key,section=>section.ToArray());
        Style=(Style)Application.Current.FindResource(typeof(Window));
        Title="Nhập hồ sơ nhân sự từ Excel";Width=1130;Height=690;
        MinWidth=Math.Min(820,SystemParameters.WorkArea.Width);MinHeight=Math.Min(480,SystemParameters.WorkArea.Height);
        MaxHeight=SystemParameters.WorkArea.Height;MaxWidth=SystemParameters.WorkArea.Width;
        WindowStartupLocation=WindowStartupLocation.CenterOwner;Icon=Ui.AppIcon;
        Closing+=(_,e)=>{if(busy)e.Cancel=true;};

        var shell=new DockPanel{Background=Ui.Brush(Ui.Canvas)};Content=shell;
        var topBanner=new Border{Background=Brushes.White,BorderBrush=Ui.Brush(Ui.Line),BorderThickness=new Thickness(0,0,0,1),Padding=new Thickness(22,14,22,12),Effect=Ui.SoftShadow(10,1,0.04)};
        DockPanel.SetDock(topBanner,Dock.Top);shell.Children.Add(topBanner);
        var head=new StackPanel();topBanner.Child=head;
        var titleDock=new DockPanel{Margin=new Thickness(0,0,0,10)};head.Children.Add(titleDock);
        var modIcon=Ui.IconBadge("\uE896","#059669","#ECFDF5",40,18,11);modIcon.Margin=new Thickness(0,0,12,0);DockPanel.SetDock(modIcon,Dock.Left);titleDock.Children.Add(modIcon);
        var titleStack=new StackPanel{VerticalAlignment=VerticalAlignment.Center};titleDock.Children.Add(titleStack);
        titleStack.Children.Add(Ui.Text($"{Ui.AppName.ToUpperInvariant()}  /  NHẬP KHẨU DỮ LIỆU EXCEL",10,"#059669",true));
        titleStack.Children.Add(Ui.Text("Nhập hồ sơ nhân sự từ Excel",20,Ui.Ink,true));
        titleStack.Children.Add(Ui.Text("Nhập các dòng hợp lệ và xuất riêng hồ sơ cần sửa. Mã nhân viên và họ tên là hai trường bắt buộc.",11.5,Ui.Muted));
        var options=new WrapPanel();head.Children.Add(options);
        pick=new Button{Content="Chọn file Excel…"};pick.Click+=async(_,_)=>await ChooseFile();options.Children.Add(pick);
        var download=new Button{Content="Tải mẫu Excel"};download.Click+=(_,_)=>DownloadTemplate();options.Children.Add(download);
        calculate.Content=$"Điền ngày hết thử việc nếu trống (+{probationDays} ngày)";
        calculate.Checked+=async(_,_)=>await ReloadFile();calculate.Unchecked+=async(_,_)=>await ReloadFile();options.Children.Add(calculate);
        source.Margin=new Thickness(0,4,0,0);source.TextWrapping=TextWrapping.Wrap;head.Children.Add(source);

        var root=new DockPanel{Margin=new Thickness(20,14,20,16)};shell.Children.Add(root);
        var footer=new StackPanel{Margin=new Thickness(0,12,0,0)};DockPanel.SetDock(footer,Dock.Bottom);root.Children.Add(footer);
        feedback.TextWrapping=TextWrapping.Wrap;feedback.Margin=new Thickness(0,0,0,8);footer.Children.Add(feedback);
        var commands=new DockPanel{LastChildFill=false};footer.Children.Add(commands);
        var buttons=new StackPanel{Orientation=Orientation.Horizontal};DockPanel.SetDock(buttons,Dock.Right);commands.Children.Add(buttons);
        openErrors=new Button{Content="Mở file lỗi",Visibility=Visibility.Collapsed};
        openErrors.Click+=(_,_)=>OpenReport();buttons.Children.Add(openErrors);
        exportErrors=new Button{Content="Lưu file lỗi…",Visibility=Visibility.Collapsed};
        exportErrors.Click+=async(_,_)=>await ExportReport();buttons.Children.Add(exportErrors);
        var cancel=new Button{Content="Đóng",IsCancel=true,Margin=new Thickness(0,0,8,0)};buttons.Children.Add(cancel);
        save=new Button{Content="Nhập hồ sơ mới",IsEnabled=false,Background=Ui.Brush(Ui.Accent),Foreground=Brushes.White,BorderBrush=Ui.Brush(Ui.Accent),Margin=new Thickness(0)};
        save.Click+=async(_,_)=>await Save();buttons.Children.Add(save);

        var previewPanel=new DockPanel();root.Children.Add(Ui.Card(previewPanel,new Thickness(9)));
        var bar=new WrapPanel{Margin=new Thickness(4,0,0,8)};DockPanel.SetDock(bar,Dock.Top);previewPanel.Children.Add(bar);
        var groupLabel=Ui.Text("Cột xem trước",12,Ui.Ink,true);groupLabel.Margin=new Thickness(0,0,9,0);bar.Children.Add(groupLabel);
        group.ItemsSource=new[]{"Tất cả thông tin"}.Concat(groups.Keys);group.SelectedIndex=0;
        group.SelectionChanged+=(_,_)=>RenderPreview();bar.Children.Add(group);
        DockPanel.SetDock(issues,Dock.Bottom);previewPanel.Children.Add(issues);previewPanel.Children.Add(grid);
    }

    async Task ChooseFile(){
        if(busy)return;
        var dialog=new OpenFileDialog{Filter="Bảng tính Excel (*.xlsx)|*.xlsx",CheckFileExists=true};
        if(dialog.ShowDialog(this)!=true)return;
        selectedPath=dialog.FileName;
        await ReloadFile();
    }

    void DownloadTemplate(){
        var dialog=new SaveFileDialog{Filter="Bảng tính Excel (*.xlsx)|*.xlsx",FileName="Mau-nhap-ho-so-nhan-su.xlsx"};
        if(dialog.ShowDialog(this)!=true)return;
        try{Excel.WriteEmployeeTemplate(dialog.FileName);SetFeedback("Đã lưu file mẫu. Nhập một nhân viên trên mỗi dòng, bắt đầu từ dòng 2.");}
        catch(Exception error){SetFeedback(error.Message,true);}
    }

    async Task ReloadFile(){
        if(busy||ImportAttempted||selectedPath is not { } path)return;
        SetBusy(true);preview=null;pending.Clear();reportPath=null;issues.Visibility=Visibility.Collapsed;grid.ItemsSource=null;
        source.Text="Đang kiểm tra "+Path.GetFileName(path)+"…";SetFeedback("");
        var days=calculate.IsChecked==true?probationDays:(int?)null;
        try{
            preview=await Task.Run(()=>Excel.ReadEmployees(path,days));
            for(var index=0;index<preview.Rows.Count;index++){
                var code=preview.Rows[index]["code"]?.ToString()??"";
                if(code.Length!=0&&existingCodes.Contains(code)){
                    var number=preview.RowNumbers[index];
                    preview.RowIssues.Add(new(number,"code",$"Dòng {number}, Mã nhân viên: mã đã có trong phần mềm."));
                }
            }
            batchId=Guid.NewGuid().ToString();
            var metadata=new List<string>{Path.GetFileName(path),$"{preview.Rows.Count:N0} dòng",$"{preview.MappedFields.Count}/{Schema.Employee.Length} trường khớp"};
            if(preview.FormulaValues>0)metadata.Add($"{preview.FormulaValues:N0} giá trị từ công thức");
            if(preview.CalculatedProbationDates>0)metadata.Add($"điền {preview.CalculatedProbationDates:N0} ngày hết thử việc");
            source.Text=string.Join("  ·  ",metadata);
            source.ToolTip=preview.IgnoredColumns.Count>0?"Cột ngoài hồ sơ: "+string.Join(", ",preview.IgnoredColumns):null;
            var rejected=preview.RowIssues.Select(issue=>issue.RowNumber).ToHashSet();
            if(preview.FileErrors.Count==0)pending=Enumerable.Range(0,preview.Rows.Count).Where(index=>!rejected.Contains(preview.RowNumbers[index])).ToList();
            RenderPreview();RenderIssues();
            if(preview.FileErrors.Count>0)SetFeedback("Cần sửa cấu trúc hoặc giới hạn của file trước khi nhập.",true);
            else if(preview.Rows.Count==0)SetFeedback("File chưa có dòng nhân viên để nhập.",true);
            else if(rejected.Count>0)SetFeedback($"{pending.Count:N0} dòng hợp lệ · {rejected.Count:N0} dòng cần sửa. "
                +(pending.Count>0?"Xác nhận để nhập các dòng hợp lệ và lưu file lỗi.":"Chọn Lưu file lỗi để sửa và nhập lại."),pending.Count==0);
            else SetFeedback($"{pending.Count:N0} dòng hợp lệ. Kiểm tra dữ liệu trước khi xác nhận.");
        }catch(InvalidDataException){source.Text=Path.GetFileName(path);SetFeedback("Không đọc được file .xlsx. Hãy mở file trong Excel và lưu lại dưới định dạng .xlsx.",true);}
        catch(Exception error){source.Text=Path.GetFileName(path);SetFeedback("Không đọc được file. "+error.Message,true);}
        finally{SetBusy(false);}
    }

    void RenderPreview(){
        if(preview==null)return;
        var fields=groups.GetValueOrDefault(group.SelectedItem?.ToString()??"")??Schema.Employee;
        var data=new DataTable();data.Columns.Add("excelRow",typeof(int));data.Columns.Add("importState");grid.ItemsSource=null;grid.Columns.Clear();
        grid.Columns.Add(new DataGridTextColumn{Header="Dòng Excel",Binding=new System.Windows.Data.Binding("[excelRow]"),Width=92});
        var stateColumn=Ui.Column(new("importState","Kết quả"));
        stateColumn.MinWidth=112;stateColumn.Width=112;grid.Columns.Add(stateColumn);
        foreach(var field in fields){data.Columns.Add(field.Key);var column=Ui.Column(field);column.Width=field.Key is "name" or "address" or "notes"?235:155;grid.Columns.Add(column);}
        var rejected=preview.RowIssues.ToLookup(issue=>issue.RowNumber);
        for(var index=0;index<preview.Rows.Count;index++){
            var row=preview.Rows[index];var number=preview.RowNumbers[index];
            var errors=rejected[number].ToArray();
            var state=errors.Length>0?"Cần sửa":completed?"Đã nhập":preview.FileErrors.Count>0?"Chưa kiểm tra":"Hợp lệ";
            data.Rows.Add(new object[]{number,state}.Concat(fields.Select(field=>(object)DisplayValue(field.Key))).ToArray());

            string DisplayValue(string key){
                var original=errors.FirstOrDefault(error=>error.Field==key&&error.OriginalValue!=null);
                return original?.OriginalValue??row[key]?.ToString()??"";
            }
        }
        grid.ItemsSource=data.DefaultView;
    }

    async Task Save(){
        if(busy||completed||pending.Count==0||preview is not { } batch)return;
        ImportAttempted=true;SetBusy(true);
        try{
            while(pending.Count>0){
                SetFeedback($"Đang lưu {pending.Count:N0} hồ sơ…");
                var payload=new JsonObject{["batchId"]=batchId,["rows"]=new JsonArray(pending.Select(index=>batch.Rows[index].DeepClone()).ToArray())};
                try{
                    var result=await submit(payload);
                    if(result["count"]?.GetValue<int>()!=pending.Count)
                        throw new InvalidDataException("Chưa xác nhận được số hồ sơ đã nhập.");
                    ImportedCount=pending.Count;
                    pending.Clear();
                }catch(Exception error) when(error is GoogleApiException{Status:400} or HttpRequestException{StatusCode:HttpStatusCode.BadRequest}){
                    // The existing import endpoint commits the entire request or rejects it.
                    // Only a definitive rejection lets us remove a row and assign a new batch ID.
                    var match=Regex.Match(error.Message,@"^Dòng (\d+):\s*(.+)$",RegexOptions.Singleline);
                    if(!match.Success||!int.TryParse(match.Groups[1].Value,out var inputRow)||inputRow<1||inputRow>pending.Count)throw;
                    var index=pending[inputRow-1];
                    var number=batch.RowNumbers[index];
                    var reason=match.Groups[2].Value.Replace(" Chưa nhập dòng nào.","",StringComparison.Ordinal);
                    var field=RejectedField(batch.Rows[index],reason);
                    var label=Schema.Employee.FirstOrDefault(column=>column.Key==field)?.Label.TrimEnd(' ','*');
                    var location=label==null?$"Dòng {number}":$"Dòng {number}, {label}";
                    batch.RowIssues.Add(new(number,field,$"{location}: {reason}"));
                    pending.RemoveAt(inputRow-1);
                    batchId=Guid.NewGuid().ToString();
                }
            }
            completed=true;RenderPreview();RenderIssues();
            if(batch.RowIssues.Count==0){busy=false;DialogResult=true;return;}
            var path=Path.Combine(Path.GetDirectoryName(selectedPath!)!,DefaultReportName());
            try{
                await Task.Run(()=>Excel.WriteEmployeeErrors(path,batch));
                ShowSavedReport(path);
            }catch(Exception error){
                SetFeedback(ResultSummary()+" Chưa lưu được file lỗi cạnh file nguồn. Chọn Lưu file lỗi để lưu ở thư mục khác.",true);
                feedback.ToolTip=error.Message;
            }
        }catch(Exception error){
            RenderPreview();RenderIssues();
            SetFeedback(error.Message+" Bấm Thử lại để kiểm tra kết quả của cùng lô nhập.",true);
        }finally{SetBusy(false);}
    }

    static string RejectedField(JsonObject row,string reason){
        if(reason.StartsWith("Mã nhân viên",StringComparison.OrdinalIgnoreCase)||reason.StartsWith("mã trùng",StringComparison.OrdinalIgnoreCase))return "code";
        if(reason.StartsWith("Danh mục ",StringComparison.OrdinalIgnoreCase)){
            foreach(var key in new[]{"department","position"})
                if(reason.StartsWith("Danh mục "+row[key]+" đã ngừng",StringComparison.OrdinalIgnoreCase))return key;
        }
        if(reason.Contains("chức danh",StringComparison.OrdinalIgnoreCase))return "position";
        if(reason.Contains("phòng ban",StringComparison.OrdinalIgnoreCase))return "department";
        return "";
    }

    void RenderIssues(){
        var errors=preview?.Errors??[];
        issues.Text=string.Join(Environment.NewLine,errors.Take(100));
        if(errors.Count>100)issues.AppendText($"{Environment.NewLine}Xem các lỗi còn lại trong file cần sửa.");
        issues.Visibility=errors.Count>0?Visibility.Visible:Visibility.Collapsed;
    }

    async Task ExportReport(){
        if(busy||preview is not { FileErrors.Count:0,RowIssues.Count:>0 } batch)return;
        var dialog=new SaveFileDialog{Filter="Bảng tính Excel (*.xlsx)|*.xlsx",FileName=DefaultReportName(),InitialDirectory=Path.GetDirectoryName(selectedPath)};
        if(dialog.ShowDialog(this)!=true)return;
        if(string.Equals(Path.GetFullPath(dialog.FileName),Path.GetFullPath(selectedPath!),StringComparison.OrdinalIgnoreCase)){
            SetFeedback("Chọn tên khác để giữ nguyên file nguồn.",true);return;
        }
        SetBusy(true);
        try{await Task.Run(()=>Excel.WriteEmployeeErrors(dialog.FileName,batch,replaceExisting:true));ShowSavedReport(dialog.FileName);}
        catch(Exception error){SetFeedback((completed?ResultSummary()+" ":"")+"Chưa lưu được file lỗi. "+error.Message,true);}
        finally{SetBusy(false);}
    }

    static string DefaultReportName()=>$"Ho-so-can-sua-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..6]}.xlsx";

    string ResultSummary(){
        var rejected=preview!.RowIssues.Select(issue=>issue.RowNumber).Distinct().Count();
        return $"Đã nhập {ImportedCount:N0} hồ sơ · {rejected:N0} dòng cần sửa.";
    }

    void ShowSavedReport(string path){
        reportPath=path;
        SetFeedback((completed?ResultSummary()+" ":"")+"Đã lưu "+Path.GetFileName(path)+".");
        feedback.ToolTip=path;
        openErrors.ToolTip=path;
    }

    void OpenReport(){
        if(reportPath is not { } path)return;
        try{Process.Start(new ProcessStartInfo(path){UseShellExecute=true});}
        catch(Exception error){SetFeedback((completed?ResultSummary()+" ":"")+"Không mở được file. "+error.Message,true);}
    }

    void SetBusy(bool value){
        busy=value;
        pick.IsEnabled=!value&&!ImportAttempted;calculate.IsEnabled=pick.IsEnabled;
        save.IsEnabled=!value&&!completed&&pending.Count>0;
        save.Visibility=completed?Visibility.Collapsed:Visibility.Visible;
        save.Content=ImportAttempted?"Thử lại":pending.Count>0?$"Nhập {pending.Count:N0} hồ sơ":"Nhập hồ sơ mới";
        exportErrors.Visibility=preview is { FileErrors.Count:0,RowIssues.Count:>0 }?Visibility.Visible:Visibility.Collapsed;
        exportErrors.IsEnabled=!value;
        openErrors.Visibility=reportPath==null?Visibility.Collapsed:Visibility.Visible;
        openErrors.IsEnabled=!value;
    }
    void SetFeedback(string text,bool error=false){feedback.Text=text;feedback.ToolTip=null;feedback.Foreground=Ui.Brush(error?"#A23434":Ui.Muted);}
}
