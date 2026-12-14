using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Data;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Data;
using System.IO;
using System.Diagnostics;
using System.Globalization;
using System.Windows.Input;
using Microsoft.Win32;

namespace BaoLai.Client;
public partial class MainWindow:Window {
    readonly HttpClient http=new(){Timeout=TimeSpan.FromSeconds(45)};
    readonly string configPath=Environment.GetEnvironmentVariable("QLNS_CLIENT_CONFIG")??Environment.GetEnvironmentVariable("BAOLAI_CLIENT_CONFIG")??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"DemoQuanLyNhanSu","client.json");
    string url="http://127.0.0.1:5188",role="",username="",kind="employees";JsonObject rules=new();
    List<JsonObject> rows=[],employees=[];DataGrid table=new();TextBox search=new();ComboBox filter=new();TextBlock summary=new(),heading=new(),message=new();DockPanel workspace=new();StackPanel main=new();
    public MainWindow(){Style=(Style)Application.Current.FindResource(typeof(Window));Width=1320;Height=850;MinWidth=Math.Min(1000,SystemParameters.WorkArea.Width);MinHeight=Math.Min(550,SystemParameters.WorkArea.Height);MaxHeight=SystemParameters.WorkArea.Height;MaxWidth=SystemParameters.WorkArea.Width;WindowStartupLocation=WindowStartupLocation.CenterScreen;
        ReadConfiguration();SizeChanged+=(_,_)=>UpdateAnalyticsVisibility();InitializeGoogle();ShowLogin();
        PreviewKeyDown += async (_, e) =>
        {
            if (e.Key == Key.K && Keyboard.Modifiers == ModifierKeys.Control && search.IsVisible)
            {
                search.Focus();
                search.SelectAll();
                e.Handled = true;
            }
            else if (IsEnabled && role.Length > 0 && ((e.Key == Key.R && Keyboard.Modifiers == ModifierKeys.Control) || (e.Key == Key.F5 && Keyboard.Modifiers == ModifierKeys.None)))
            {
                e.Handled = true;
                await Guard(async () => { if (googleMode) google?.ClearBrowseCache(); await Load(kind); });
            }
            else if (IsEnabled && role.Length > 0 && e.Key == Key.N && Keyboard.Modifiers == ModifierKeys.Control && addButton.Visibility == Visibility.Visible)
            {
                e.Handled = true;
                await Guard(async () => { if (kind == "dashboard") await Load("employees"); await Edit(null); });
            }
        };
#if DEBUG
        if(Environment.GetEnvironmentVariable("BAOLAI_UI_TEST_TOKEN") is string testToken)Loaded+=async(_,_)=>{try{await RunUiPreview(testToken);}catch(Exception ex){File.WriteAllText((Environment.GetEnvironmentVariable("BAOLAI_UI_SNAPSHOT")??Path.Combine(AppContext.BaseDirectory,"preview"))+".error",ex.ToString());Close();}};
#endif
    }
    Button Button(string label,Action action,bool primary=false){var b=new Button{Content=label,HorizontalContentAlignment=HorizontalAlignment.Center};if(primary){b.Background=Ui.Brush(Ui.Accent);b.Foreground=Brushes.White;b.BorderBrush=b.Background;}b.Click+=(_,_)=>action();return b;}
    async Task Guard(Func<Task> action){try{IsEnabled=false;await action();}catch(Exception e){MessageBox.Show(e.Message,preferences.AppName,MessageBoxButton.OK,MessageBoxImage.Information);}finally{IsEnabled=true;}}
    async Task<JsonNode> Api(string path,HttpMethod? method=null,JsonNode? body=null){if(googleMode)return await (google??throw new InvalidOperationException("Cần đăng nhập Google.")).Request(path,method,body);using var req=new HttpRequestMessage(method??HttpMethod.Get,DataAddress+"/api/"+path);if(body!=null)req.Content=JsonContent.Create(body);using var response=await DataHttp.SendAsync(req);var text=await response.Content.ReadAsStringAsync();if(!response.IsSuccessStatusCode){string error;try{error=JsonNode.Parse(text)?["error"]?.ToString()??text;}catch{error=text;}throw new HttpRequestException(string.IsNullOrWhiteSpace(error)?$"Máy chủ trả lỗi {(int)response.StatusCode}.":error,null,response.StatusCode);}return string.IsNullOrWhiteSpace(text)?new JsonObject():JsonNode.Parse(text)!;}
    Task<JsonNode> BrowseApi(string path,HttpMethod? method=null,JsonNode? body=null) =>
        googleMode && google != null ? google.Browse(path, method, body) : Api(path, method, body);
    void ShowLegacyLogin(){http.DefaultRequestHeaders.Authorization=null;var(panel,address,user,pass)=LoginView();
        var info=new TextBlock{Text="Lần đầu: nhập tài khoản và mật khẩu từ 10 ký tự để tạo quản trị viên trên máy chủ.",TextWrapping=TextWrapping.Wrap,Foreground=Brushes.SlateGray,Margin=new Thickness(0,0,0,16)};panel.Children.Add(info);
        panel.Children.Add(Button("Đăng nhập / Thiết lập lần đầu",async()=>await Guard(async()=>{
            url=address.Text.Trim().TrimEnd('/');if(!Uri.TryCreate(url,UriKind.Absolute,out var uri)||uri.Scheme is not("http" or "https"))throw new Exception("Địa chỉ máy chủ cần bắt đầu bằng http:// hoặc https://.");
            if(uri.Scheme=="http"&&!uri.IsLoopback&&MessageBox.Show("Kết nối HTTP từ xa chỉ nên dùng trong VPN mã hóa đã cấu hình. Tiếp tục khi máy này đang kết nối VPN tin cậy?","Kết nối máy chủ",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;
            JsonNode health;try{health=await Api("health");}catch when(uri.IsLoopback&&uri.Port==5188){var server=Path.Combine(AppContext.BaseDirectory,"server","DemoQuanLyNhanSu.Server.exe");if(!File.Exists(server))throw new Exception("Chưa kết nối được máy chủ. Chạy máy chủ nội bộ hoặc kiểm tra địa chỉ.");Process.Start(new ProcessStartInfo(server){WorkingDirectory=Path.GetDirectoryName(server)!,UseShellExecute=false,CreateNoWindow=true});health=new JsonObject();for(int i=0;i<20;i++){await Task.Delay(500);try{health=await Api("health");break;}catch{if(i==19)throw new Exception("Không khởi động được máy chủ. Kiểm tra log hoặc cổng 5188.");}}}
            if(!Version.TryParse(health["version"]?.ToString(),out var serverVersion)||serverVersion<new Version(2,2,0))throw new Exception("Các nghiệp vụ mới cần máy chủ phiên bản 2.2 trở lên. Hãy sao lưu dữ liệu và khởi động phiên bản mới với cùng thư mục dữ liệu.");
            await AuthenticateLocal(user.Text,pass.Password,health);
            SaveConnection(config=>{config["mode"]="legacy";config["server"]=url;});
            await OpenWorkspace();
        }),true));
        AddLoginActions(panel);
    }
    void InstallClient(){var source=Environment.ProcessPath??throw new Exception("Không xác định được file chương trình.");var folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs","DemoQuanLyNhanSu");Directory.CreateDirectory(folder);var target=Path.Combine(folder,"DemoQuanLyNhanSu.exe");if(!Path.GetFullPath(source).Equals(Path.GetFullPath(target),StringComparison.OrdinalIgnoreCase))File.Copy(source,target,true);var type=Type.GetTypeFromProgID("WScript.Shell")??throw new Exception("Không tạo được shortcut trên Windows.");dynamic shell=Activator.CreateInstance(type)!;var invalid=Path.GetInvalidFileNameChars();var shortcutName=string.Concat(preferences.AppName.Select(c=>invalid.Contains(c)?'_':c)).Trim();if(shortcutName.Length==0)shortcutName=ClientPreferences.DefaultName;foreach(var location in new[]{Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),Environment.GetFolderPath(Environment.SpecialFolder.StartMenu)}){dynamic shortcut=shell.CreateShortcut(Path.Combine(location,shortcutName+".lnk"));shortcut.TargetPath=target;shortcut.WorkingDirectory=folder;shortcut.IconLocation=target+",0";shortcut.Save();}var help=Path.Combine(AppContext.BaseDirectory,"THIET-LAP-GOOGLE.html");var targetHelp=Path.Combine(folder,"THIET-LAP-GOOGLE.html");if(File.Exists(help)&&!Path.GetFullPath(help).Equals(Path.GetFullPath(targetHelp),StringComparison.OrdinalIgnoreCase))File.Copy(help,targetHelp,true);MessageBox.Show(googleMode?"Đã cài ứng dụng và tạo shortcut. Dùng cùng địa chỉ kết nối Google trên các máy; mỗi người đăng nhập tài khoản được cấp quyền.":"Đã cài ứng dụng thành công.",preferences.AppName);}
    sealed record PageData(List<JsonObject> Employees, List<JsonObject> Rows, JsonObject? Dashboard);
    int pageLoadSequence;
    bool renderingPage;
    async Task<PageData> ReadPage(string page,GoogleConnection? cloud=null){
        Task<JsonNode> Read(string path)=>cloud==null?BrowseApi(path):cloud.Browse(path);
        var staff=(await Read("records/employees")).AsArray().Select(x=>x!.AsObject()).ToList();
        if(page=="employees")return new(staff,staff,null);
        if(page=="dashboard"){
            var dashboard=(await Read("workspace")).AsObject();
            var reminders=dashboard["tasks"]!.AsArray().Select(x=>x!.AsObject())
                .OrderBy(ReminderPriority).ThenBy(row=>string.IsNullOrEmpty(row["date"]?.ToString())?"9999-12-31":row["date"]!.ToString(),StringComparer.Ordinal).ToList();
            return new(staff,reminders,dashboard);
        }
        var items=(await Read(page is "users" or "audit"?page:"records/"+page)).AsArray().Select(x=>x!.AsObject()).ToList();
        var byId=staff.ToLookup(e=>e["id"]?.ToString(),StringComparer.Ordinal);
        foreach(var item in items){
            if(item["employeeId"]?.ToString() is string id && byId[id].FirstOrDefault() is { } employee)
                item["employeeName"]=employee["code"]+" — "+employee["name"];
        }
        return new(staff,items,null);
    }
    async Task Load(string next){
        var sequence=++pageLoadSequence;
        if(next is "organization" or "approvals" or "tasks" or "payroll" or "attendance"){await OpenBusinessWindow(next);return;}
        var read=ReadPage(next);
        var previousMessage=message.Text;
        if(!read.IsCompleted)message.Text="Đang tải dữ liệu…";
        try {
            var data=await read;
            if(sequence==pageLoadSequence)RenderPage(next,data);
        }catch{
            if(sequence==pageLoadSequence)message.Text=previousMessage;
            throw;
        }
    }
    void RenderPage(string next,PageData data,bool preserveFilters=false){
        if(table.ItemsSource is DataView)pageViews[kind]=CaptureListView();
        var saved=preserveFilters?CaptureListView():pageViews.GetValueOrDefault(next);
        renderingPage=true;
        try {
            kind=next;employees=data.Employees;rows=data.Rows;
            heading.Text=kind switch{"dashboard"=>"Việc cần xử lý","employees"=>"Hồ sơ nhân sự",_=>Schema.Names[kind]};
            message.Text="Chọn một dòng và nhấn Enter để mở.";
            cards.Children.Clear();SetPageActions();loadedAt=DateTime.Now.ToString("HH:mm");
            if(data.Dashboard is { } dashboard)RenderDashboard(dashboard);
            else RenderRecordPage();
            search.Text=saved?.Query??"";
            if(saved?.Status is { } state&&filter.Items.Contains(state))filter.SelectedItem=state;
            if(saved?.Department is { } department&&departmentFilter.Items.Contains(department))departmentFilter.SelectedItem=department;
        }finally{renderingPage=false;}
        ApplyFilter(keepSelection:false);
        if(saved!=null)RestoreListPosition(saved);
        UpdateEmployeePreview(chooseFirst:true);
    }
    void RenderRecordPage(){
        departmentFilter.ItemsSource=new[]{"Tất cả phòng ban"}.Concat(employees.Select(e=>e["department"]?.ToString()??"").Concat(kind=="candidates"?rows.Select(r=>r["department"]?.ToString()??""):[]).Where(x=>x!="").Distinct().OrderBy(x=>x));departmentFilter.SelectedIndex=0;search.Text="";
        filter.ItemsSource=kind switch{
            "employees"=>new[]{"Tất cả"}.Concat(Schema.Statuses),
            "contracts"=>new[]{"Tất cả","Sắp hết hạn","Hết hạn","Đang hiệu lực","Chưa ký","Chưa hiệu lực","Đã chấm dứt"},
            "leaves"=>new[]{"Tất cả","Chờ duyệt","Đã duyệt","Từ chối","Đã hủy"},
            "overtime"=>new[]{"Tất cả","Chờ duyệt","Đã duyệt","Từ chối","Đã hủy"},
            "advances"=>new[]{"Tất cả"}.Concat(Schema.AdvanceStatuses),
            "discipline"=>new[]{"Tất cả","Khen thưởng","Kỷ luật / Sự cố"},
            "assets"=>new[]{"Tất cả"}.Concat(Schema.AssetStatuses),
            "insurance"=>new[]{"Tất cả"}.Concat(Schema.InsuranceStatuses),
            "candidates"=>new[]{"Tất cả"}.Concat(Schema.CandidateStages),
            _=>new[]{"Tất cả"}
        };
        filter.SelectedIndex=0;
        summary.Text=kind switch{
            "employees"=>$"{employees.Count:N0} hồ sơ · Tìm theo tên, mã nhân viên hoặc phòng ban",
            "candidates"=>"Quản lý hồ sơ ứng viên; xuất Thư mời Offer (HTML / .docx) và bấm “Tiếp nhận thành NV” để tạo hồ sơ, mức lương khởi điểm & checklist Onboarding.",
            "contracts"=>"Theo dõi hiệu lực, thời hạn và các hợp đồng liên kết.",
            "statuses"=>"Điều chuyển, bổ nhiệm và thay đổi trạng thái theo ngày hiệu lực.",
            "leaves"=>"Theo dõi nghỉ phép và quỹ phép năm tự động tính theo thâm niên; tự đồng bộ sang Chấm công & Bảng lương.",
            "overtime"=>"Đăng ký và phê duyệt giờ tăng ca (150% / 200% / 300%, trần 60h/tháng); tự động cộng sang Chấm công & Bảng lương.",
            "salary"=>"Lịch sử điều chỉnh và các thành phần lương theo nhân viên.",
            "advances"=>"Quản lý đề nghị tạm ứng lương giữa kỳ; tự động khấu trừ khi lập Bảng lương và tất toán khi chốt kỳ lương.",
            "discipline"=>"Theo dõi khen thưởng, kỷ luật, quyết định và hồ sơ xử lý.",
            "dependents"=>"Quản lý thân nhân, liên hệ khẩn cấp và người phụ thuộc giảm trừ gia cảnh thuế TNCN.",
            "insurance"=>"Theo dõi báo tăng, báo giảm, điều chỉnh mức đóng và xuất bảng kê BHXH mẫu D02-LT.",
            "assets"=>"Theo dõi tài sản, công cụ cấp phát cho nhân sự và tự động đối chiếu thu hồi khi nghỉ việc.",
            "training"=>"Theo dõi đào tạo, chứng chỉ hành nghề, ngày hết hạn và cam kết làm việc sau đào tạo.",
            "reviews"=>"Theo dõi đánh giá thử việc, đánh giá tái ký hợp đồng, chấm điểm 360 (Tự ĐG / Quản lý) và % hoàn thành KPI liên thông bảng lương.",
            "files"=>"Tài liệu được gắn với nhân viên và nghiệp vụ liên quan.",
            "users"=>"Quản lý tài khoản truy cập và vai trò sử dụng.",
            _=>"Tra cứu lịch sử cập nhật trong hệ thống."
        };
        cards.Visibility=Visibility.Collapsed;UpdateAnalyticsVisibility();
    }
    void ApplyFilter(bool keepSelection=true){
        if(renderingPage)return;
        var selectedId=ShowingEmployeePreview&&keepSelection?Selected()?["id"]?.ToString():null;
        var query=search.Text.Trim().Replace('đ','d').Replace('Đ','D');var state=filter.SelectedItem?.ToString()??"Tất cả";
        var columns=Schema.Columns(kind);
        var showContracts=kind=="employees"&&contractColumns.IsChecked==true;
        var columnKey=kind+(showContracts?"/contracts":"");
        var department=departmentFilter.SelectedItem?.ToString();
        var byId=string.IsNullOrEmpty(department)||department=="Tất cả phòng ban"?null:employees.ToLookup(e=>e["id"]?.ToString(),StringComparer.Ordinal);
        var warningDays=int.TryParse(rules["warningDays"]?.ToString(),out var warning)?warning:60;
        var sort=renderedColumnKey==columnKey?(table.ItemsSource as DataView)?.Sort:null;
        var data=new DataTable();data.Columns.Add("_index",typeof(int));
        foreach(var column in columns)data.Columns.Add(column.Key);
        for(var index=0;index<rows.Count;index++){
            var row=rows[index];
            if(byId!=null&&(row["department"]?.ToString()??byId[row["employeeId"]?.ToString()].FirstOrDefault()?["department"]?.ToString())!=department)continue;
            if(state!="Tất cả"&&!MatchesState(row,state,warningDays))continue;
            if(query.Length!=0&&!columns.Any(column=>MatchesSearch(row,column.Key,query)))continue;
            data.Rows.Add(new object[]{index}.Concat(columns.Select(column=>(object)(row[column.Key]?.ToString()??""))).ToArray());
        }
        if(renderedColumnKey!=columnKey){
            table.ItemsSource=null;
            table.FrozenColumnCount=0;
            table.Columns.Clear();
            if(IsEmployeeModule(kind)){table.Columns.Add(OpenRowColumn());table.FrozenColumnCount=1;}
            var visibleColumns=kind=="dashboard"?columns.Where(column=>column.Key!="department").OrderBy(column=>column.Key switch{"title"=>0,"employeeName"=>1,"date"=>2,_=>3}):columns.AsEnumerable();
            foreach(var column in visibleColumns){
                if(kind=="employees"&&!showContracts&&column.Key is "currentContractNumber" or "contractEndDate")continue;
                var gridColumn=Ui.Column(column);
                if(kind is "dashboard" or "employees")gridColumn.MinWidth=column.Key switch{"title"=>175,"category"=>133,"employeeName" or "name"=>154,"date" or "code"=>78,"status"=>98,_=>90};
                if(kind=="dashboard"&&column.Key=="date")gridColumn.Header="Ngày hạn";
                if(kind=="dashboard"&&column.Key=="category")gridColumn.Header="Loại việc";
                table.Columns.Add(gridColumn);
            }
            if(kind is "dashboard" or "employees")table.Columns.Add(OpenRowColumn());
            ApplyEmployeeColumnVisibility();
            renderedColumnKey=columnKey;
            FitPrimaryColumns();
        }
        if(!string.IsNullOrEmpty(sort))ApplyViewSort(data.DefaultView,sort);
        table.ItemsSource=data.DefaultView;UpdateResultSummary(data.Rows.Count);
        if(ShowingEmployeePreview&&keepSelection){
            if(selectedId!=null)SelectListRow(data.DefaultView,selectedId);
            UpdateEmployeePreview(chooseFirst:true);
        }
    }
    bool MatchesState(JsonObject row,string state,int warningDays)=>kind switch{
        "employees" or "leaves" or "overtime" or "advances" or "assets" or "insurance"=>row["status"]?.ToString()==state,
        "discipline"=>row["recordType"]?.ToString()==state,
        "candidates"=>row["stage"]?.ToString()==state,
        "dashboard"=>row["category"]?.ToString()==state,
        "contracts" when state=="Sắp hết hạn"=>row["state"]?.ToString()=="Đang hiệu lực"&&int.TryParse(row["remainingDays"]?.ToString(),out var days)&&days>=0&&days<=warningDays,
        "contracts"=>row["state"]?.ToString()==state,
        _=>true
    };
    static bool MatchesSearch(JsonObject row,string key,string query){
        var raw=row[key]?.ToString()??"";
        return Contains(raw)||Contains(Ui.FormatValue(key,raw));
        bool Contains(string value)=>CultureInfo.InvariantCulture.CompareInfo.IndexOf(value.Replace('đ','d').Replace('Đ','D'),query,CompareOptions.IgnoreCase|CompareOptions.IgnoreNonSpace)>=0;
    }
    JsonObject? Selected()=>table.SelectedItem is DataRowView r&&r["_index"] is int index&&index>=0&&index<rows.Count?rows[index]:null;
    static bool IsEmployeeModule(string page)=>page is "contracts" or "statuses" or "leaves" or "overtime" or "salary" or "advances" or "discipline" or "dependents" or "insurance" or "assets" or "training" or "reviews" or "files";
    static bool IsDirectSatelliteModule(string page)=>page is "dependents" or "insurance" or "assets" or "training" or "reviews";
    async Task Edit(JsonObject? row){
        if(row!=null&&kind=="dashboard"){
            await OpenProfile(row["employeeId"]?.ToString()??"",row["targetKind"]?.ToString(),row["recordId"]?.ToString());return;
        }
        if(row!=null&&kind=="employees"){await OpenProfile(row["id"]?.ToString()??"");return;}
        if(IsEmployeeModule(kind)){
            if(row==null){
                if(IsDirectSatelliteModule(kind)){
                    if(role=="viewer")throw new Exception("Tài khoản chỉ xem không thể thêm dữ liệu.");
                    var fresh=new JsonObject();
                    var todayStr=DateTime.UtcNow.AddHours(7).ToString("yyyy-MM-dd");
                    if(kind=="dependents"){fresh["isEmergencyContact"]="Không";fresh["isTaxDependent"]="Có";}
                    else if(kind=="assets"){fresh["assignedDate"]=todayStr;fresh["status"]="Đang sử dụng";fresh["condition"]="Mới";}
                    else if(kind=="insurance"){fresh["effectiveDate"]=todayStr;fresh["eventType"]="Báo tăng";fresh["status"]="Chờ thực hiện";}
                    else if(kind=="training"){fresh["startDate"]=todayStr;fresh["recordType"]="Chứng chỉ hành nghề";fresh["result"]="Đạt";}
                    else if(kind=="reviews"){fresh["reviewDate"]=todayStr;fresh["reviewType"]="Đánh giá định kỳ 6 tháng";fresh["period"]=$"Q{(DateTime.Today.Month+2)/3}/{DateTime.Today.Year}";fresh["kpiCompletion"]="100";}
                    var satDialog=new EditWindow(kind,fresh,employees,rules,false,async body=>{await Api("records/"+kind,HttpMethod.Post,body);}){Owner=this};
                    if(satDialog.ShowDialog()==true)await Load(kind);
                    return;
                }
                await PickEmployeeAndFlow();
            }else await OpenProfile(row["employeeId"]?.ToString()??"",kind,row["id"]?.ToString());
            return;
        }
        if(kind=="audit"){if(row!=null)MessageBox.Show(row.ToJsonString(new(){WriteIndented=true}),"Nhật ký");return;}
        if(role=="viewer"&&row==null)throw new Exception("Tài khoản chỉ xem không thể thêm dữ liệu.");
        var original=row==null?new JsonObject():kind=="users"?(JsonObject)row.DeepClone():(await Api("record/"+row["id"])).AsObject();
        original.Remove("employeeName");
        if(row==null&&kind=="employees")original["status"]="Đang làm";
        if(row==null&&kind=="candidates"){original["appliedDate"]=DateTime.UtcNow.AddHours(7).ToString("yyyy-MM-dd");original["stage"]="Mới ứng tuyển";}
        if(row==null&&kind=="users"){original["active"]="1";original["role"]="viewer";}
        if(kind=="users"&&googleMode){await EditGoogleUser(original);return;}
        var organization=(await Api("organization")).AsObject();
        var dialog=new EditWindow(kind,original,employees,rules,role=="viewer",async body=>{await Api(kind=="users"?"users":"records/"+kind,HttpMethod.Post,body);},organization){Owner=this};
        if(dialog.ShowDialog()==true)await Load(kind);
    }
    async Task ConvertSelectedCandidate(){
        if(kind!="candidates"||role=="viewer")return;
        var row=Selected()??throw new Exception("Chọn một ứng viên để tiếp nhận thành nhân viên.");
        if(!string.IsNullOrWhiteSpace(row["convertedEmployeeId"]?.ToString())){
            var empId=row["convertedEmployeeId"]!.ToString();
            if(MessageBox.Show(this,"Ứng viên này đã được tiếp nhận thành nhân viên. Mở hồ sơ nhân viên ngay?","Đã tiếp nhận",MessageBoxButton.YesNo,MessageBoxImage.Information)==MessageBoxResult.Yes)
                await OpenProfile(empId);
            return;
        }
        var dialog=new Window{Owner=this,Title="Tiếp nhận ứng viên thành nhân viên",Icon=Ui.AppIcon,Width=540,Height=450,WindowStartupLocation=WindowStartupLocation.CenterOwner,Style=(Style)Application.Current.FindResource(typeof(Window))};
        var panel=new StackPanel{Margin=new Thickness(24)};dialog.Content=panel;
        panel.Children.Add(Ui.Text(row["fullName"]?.ToString()??"",20,Ui.Ink,true));
        var desc=Ui.Text("Hệ thống sẽ tạo hồ sơ nhân viên mới từ ứng viên này, tự động sinh 4 đầu việc Onboarding và tạo mức lương khởi điểm nếu có Lương Offer.",12,Ui.Muted);desc.TextWrapping=TextWrapping.Wrap;desc.Margin=new Thickness(0,4,0,12);panel.Children.Add(desc);
        panel.Children.Add(Ui.Text("Mã nhân viên mới *",12,Ui.Ink,true));
        var codeBox=new TextBox{Text=$"NV-{employees.Count+1:0000}",Margin=new Thickness(0,4,0,10)};panel.Children.Add(codeBox);
        panel.Children.Add(Ui.Text("Ngày nhận việc (yyyy-MM-dd) *",12,Ui.Ink,true));
        var defaultJoin=row["expectedJoinDate"]?.ToString() is string ej&&!string.IsNullOrWhiteSpace(ej)?ej:DateTime.Today.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
        var joinBox=new TextBox{Text=defaultJoin,Margin=new Thickness(0,4,0,10)};panel.Children.Add(joinBox);
        panel.Children.Add(Ui.Text("Trạng thái ban đầu",12,Ui.Ink,true));
        var statusBox=new ComboBox{ItemsSource=new[]{"Thử việc","Đang làm"},SelectedIndex=0,Margin=new Thickness(0,4,0,10)};panel.Children.Add(statusBox);
        panel.Children.Add(Ui.Text("Mức lương Offer khởi điểm (VNĐ — tùy chọn)",12,Ui.Ink,true));
        var offerBox=new TextBox{Text=row["offerSalary"]?.ToString()??"",Margin=new Thickness(0,4,0,14)};panel.Children.Add(offerBox);
        var btns=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};panel.Children.Add(btns);
        var cancel=new Button{Content="Hủy",IsCancel=true,Margin=new Thickness(0,0,8,0)};btns.Children.Add(cancel);
        var confirm=new Button{Content="Xác nhận tiếp nhận",IsDefault=true,Background=Ui.Brush(Ui.Accent),Foreground=Brushes.White};
        confirm.Click+=(_,_)=>{if(string.IsNullOrWhiteSpace(codeBox.Text)){MessageBox.Show(dialog,"Nhập mã nhân viên.");return;}dialog.DialogResult=true;};
        btns.Children.Add(confirm);
        if(dialog.ShowDialog()!=true)return;
        var payload=new JsonObject{
            ["code"]=codeBox.Text.Trim(),["joinDate"]=joinBox.Text.Trim(),["status"]=statusBox.SelectedItem?.ToString()??"Thử việc"
        };
        if(!string.IsNullOrWhiteSpace(offerBox.Text))payload["offerSalary"]=offerBox.Text.Trim();
        var res=(await Api("candidates/"+row["id"]+"/convert",HttpMethod.Post,payload)).AsObject();
        if(googleMode)google?.ClearBrowseCache();
        await Load("candidates");
        var createdId=res["employee"]?["id"]?.ToString()??"";
        if(createdId!=""&&MessageBox.Show(this,$"Đã tiếp nhận ứng viên thành nhân viên mã {codeBox.Text.Trim()} và tạo checklist Onboarding. Mở hồ sơ nhân viên ngay?","Tiếp nhận thành công",MessageBoxButton.YesNo,MessageBoxImage.Information)==MessageBoxResult.Yes)
            await OpenProfile(createdId);
    }
    async Task ExportOfferLetter(bool docx){
        if(kind!="candidates"||role=="viewer")return;
        var row=Selected()??throw new Exception("Chọn một ứng viên để xuất Thư mời nhận việc.");
        var safeName=(row["fullName"]?.ToString()??"UngVien").Replace(' ','-');
        var file=new SaveFileDialog{
            Filter=docx?"Word Document|*.docx":"Trang in HTML / PDF|*.html",
            FileName=$"Thu-moi-nhan-viec-{safeName}."+(docx?"docx":"html")
        };
        if(file.ShowDialog()!=true)return;
        var candidate=(JsonObject)row.DeepClone();
        var appName=preferences.AppName;
        await Task.Run(()=>DocumentTemplates.WriteOfferLetter(file.FileName,candidate,appName,docx));
        Process.Start(new ProcessStartInfo(file.FileName){UseShellExecute=true});
        MessageBox.Show(this,"Đã xuất Thư mời nhận việc (Offer Letter).",preferences.AppName,MessageBoxButton.OK,MessageBoxImage.Information);
    }
    async Task ExportInsuranceD02(){
        if(kind!="insurance"||role=="viewer")return;
        var data=table.ItemsSource is DataView view?view.Cast<DataRowView>().Select(r=>rows[(int)r["_index"]]).ToList():rows.ToList();
        if(data.Count==0)throw new Exception("Chưa có hồ sơ bảo hiểm xã hội để xuất mẫu D02-LT.");
        var file=new SaveFileDialog{Filter="Excel|*.xlsx",FileName=$"BHXH-D02-LT-{DateTime.Now:yyyyMMdd}.xlsx"};
        if(file.ShowDialog()!=true)return;
        var staffCopy=employees.ToList();
        await Task.Run(()=>DossierExport.WriteInsuranceD02Report(file.FileName,data,staffCopy));
        MessageBox.Show(this,$"Đã xuất bảng kê BHXH mẫu D02-LT ({data.Count:N0} hồ sơ).",preferences.AppName,MessageBoxButton.OK,MessageBoxImage.Information);
    }
    async Task Export()
    {
        if (role == "viewer") throw new Exception("Tài khoản chỉ xem chưa có quyền xuất Excel.");
        var file = new SaveFileDialog { Filter = "Excel|*.xlsx", FileName = Schema.Names[kind] + ".xlsx" };
        if (file.ShowDialog() != true) return;
        var data = table.ItemsSource is DataView view ? view.Cast<DataRowView>().Select(r => rows[(int)r["_index"]]).ToList() : rows.ToList();
        var columns = Schema.Get(kind).Where(f => f.Type != "password").ToArray();
        if (columns.Length == 0) columns = Schema.Columns(kind);
        if (kind is not ("employees" or "candidates" or "users" or "audit")) columns = [new("employeeName", "Nhân viên"), .. columns.Where(f => f.Key is not ("employeeId" or "employeeName"))];
        await Task.Run(() => Excel.Write(file.FileName, columns, data));
        MessageBox.Show($"Đã xuất {data.Count:N0} dòng.", preferences.AppName, MessageBoxButton.OK, MessageBoxImage.Information);
    }
    async Task Backup()
    {
        var file = new SaveFileDialog { Filter = "Bản sao lưu|*.zip", FileName = "Demo-QLNS-backup-" + DateTime.Now.ToString("yyyyMMdd-HHmm") + ".zip" };
        if (file.ShowDialog() != true) return;
        if (googleMode && google != null) { await GoogleBackup(file.FileName); MessageBox.Show("Đã sao lưu dữ liệu Google và tài liệu Drive."); return; }
        using var res = await DataHttp.GetAsync(DataAddress + "/api/backup");
        if (!res.IsSuccessStatusCode) throw new Exception(await res.Content.ReadAsStringAsync());
        await File.WriteAllBytesAsync(file.FileName, await res.Content.ReadAsByteArrayAsync());
        MessageBox.Show("Đã lưu bản sao gồm dữ liệu và tài liệu. Giữ bản sao ở nơi có quyền truy cập hạn chế.");
    }
    async Task RestoreOfflineBackup()
    {
        if (!offlineMode || role != "admin") throw new Exception("Chỉ quản trị viên ở chế độ ngoại tuyến mới khôi phục bản sao cục bộ.");
        var picker = new OpenFileDialog { Filter = $"Bản sao lưu {preferences.AppName}|*.zip", CheckFileExists = true };
        if (picker.ShowDialog(this) != true) return;
        var confirm = MessageBox.Show(this,
            "Khôi phục sẽ thay thế toàn bộ dữ liệu và tài liệu ngoại tuyến hiện tại bằng bản sao đã chọn.\n\nHệ thống sẽ tự động tạo bản sao dự phòng trước khi khôi phục, sau đó đưa bạn về màn hình đăng nhập. Tiếp tục?",
            "Khôi phục sao lưu", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.Yes) return;

        using var multi = new MultipartFormDataContent();
        await using var stream = File.OpenRead(picker.FileName);
        multi.Add(new StreamContent(stream), "file", Path.GetFileName(picker.FileName));
        using var response = await DataHttp.PostAsync(DataAddress + "/api/restore", multi);
        var text = await response.Content.ReadAsStringAsync();
        if (!response.IsSuccessStatusCode)
        {
            string error;
            try { error = JsonNode.Parse(text)?["error"]?.ToString() ?? text; } catch { error = text; }
            throw new Exception(string.IsNullOrWhiteSpace(error) ? "Không khôi phục được bản sao lưu." : error);
        }

        var result = JsonNode.Parse(text)?.AsObject();
        var count = result?["restored"]?.ToString() ?? "0";
        var recovery = result?["recovery"]?.ToString() ?? "";
        MessageBox.Show(this,
            $"Đã khôi phục {count} bản ghi thành công.\nBản sao dự phòng trước khi khôi phục: {recovery}\n\nVui lòng đăng nhập lại.",
            "Khôi phục hoàn tất", MessageBoxButton.OK, MessageBoxImage.Information);
        ShowLogin();
    }
    async Task Download(){if(kind!="files"||Selected()==null)throw new Exception("Mở mục Tài liệu và chọn một dòng.");var row=Selected()!;var file=new SaveFileDialog{FileName=row["name"]!.ToString()};if(file.ShowDialog()!=true)return;await File.WriteAllBytesAsync(file.FileName,await FileBytes(row["id"]!.ToString()));}
    async Task Import(){
        if(kind!="employees"||role is not("admin" or "hr"))throw new Exception("Chỉ quản trị và nhân sự có quyền nhập hồ sơ.");
        var days=int.TryParse(rules["probationDays"]?.ToString(),out var configured)&&configured is >=1 and <=365?configured:60;
        var window=new EmployeeImportWindow(employees,days,body=>Api("import",HttpMethod.Post,body)){Owner=this};
        var allImported=window.ShowDialog()==true;
        if(!window.ImportAttempted)return;
        if(googleMode)google?.ClearBrowseCache();
        await Load("employees");
        if(allImported)MessageBox.Show(this,$"Đã nhập {window.ImportedCount:N0} hồ sơ nhân viên mới.","Nhập Excel");
    }
}
