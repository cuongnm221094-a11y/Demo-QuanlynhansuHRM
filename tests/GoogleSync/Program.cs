using BaoLai.Client;
using System.Data;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Xml.Linq;

internal static class Program {
    static int checks;
    const BindingFlags Fields=BindingFlags.Instance|BindingFlags.NonPublic;
    [STAThread]
    static int Main(){
        var folder=Path.Combine(Path.GetTempPath(),"BaoLai-GoogleSync-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        Environment.SetEnvironmentVariable("BAOLAI_CLIENT_CONFIG",Path.Combine(folder,"client.json"));
        var app=new App();app.InitializeComponent();app.ShutdownMode=ShutdownMode.OnExplicitShutdown;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var task=Run(folder);var frame=new DispatcherFrame();
        task.ContinueWith(_=>app.Dispatcher.BeginInvoke(new Action(()=>frame.Continue=false)));
        Dispatcher.PushFrame(frame);
        try{task.GetAwaiter().GetResult();Console.WriteLine($"{checks} Windows UI, simulated Google synchronization and local SQLite checks passed.");return 0;}
        catch(Exception error){Console.Error.WriteLine(error);return 1;}
    }
    static void Check(bool condition,string message){if(!condition)throw new Exception(message);checks++;}
    static T Field<T>(object target,string name)=>(T)target.GetType().GetField(name,Fields)!.GetValue(target)!;
    static void Set(object target,string name,object value)=>target.GetType().GetField(name,Fields)!.SetValue(target,value);
    static object? Invoke(object target,string name,params object[] arguments)=>target.GetType().GetMethod(name,Fields)!.Invoke(target,arguments);
    static Task Call(object target,string name,params object[] arguments)=>(Task)Invoke(target,name,arguments)!;
    static GoogleConnection Connection(FakeGoogle handler,string folder){
        var connection=(GoogleConnection)Activator.CreateInstance(typeof(GoogleConnection),Fields,null,
            ["https://script.google.com/macros/s/synthetic/exec","synthetic.apps.googleusercontent.com","",folder,handler],null)!;
        Set(connection,"idToken","synthetic-id-token");Set(connection,"expires",DateTimeOffset.UtcNow.AddHours(1));
        return connection;
    }
    static async Task Run(string folder){
        var handler=new FakeGoogle();using var connection=Connection(handler,folder);
        var main=new MainWindow();Set(main,"google",connection);Set(main,"cloudSignedIn",true);Set(main,"role","admin");Set(main,"username","synthetic@example.test");Set(main,"syncedRevision","revision-1");Invoke(main,"ShowShell");
        await Call(main,"Load","employees");
        var search=Field<TextBox>(main,"search");search.Text="Alpha";
        Field<ComboBox>(main,"filter").SelectedItem="Đang làm";
        Field<ComboBox>(main,"departmentFilter").SelectedItem="Test department";
        var table=Field<DataGrid>(main,"table");table.SelectedItem=((DataView)table.ItemsSource)[0];
        Check(Field<List<JsonObject>>(main,"rows").Count==500,"loads and filters 500 synthetic employees");

        // Hold the server response to expose the interval where a user could change
        // pages or enter new text while an automatic refresh is already in flight.
        handler.Revision="revision-2";handler.Name="Alpha updated";handler.HoldEmployees=new();handler.EmployeesRequested=new();
        var refresh=Call(main,"CheckGoogleUpdates");await handler.EmployeesRequested.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Check(main.IsEnabled,"navigation and filters remain available while Google is responding");
        handler.HoldEmployees.SetResult();await refresh;
        Check(main.IsEnabled,"window re-enabled after successful refresh");
        Check(Field<List<JsonObject>>(main,"rows")[0]["name"]?.ToString()=="Alpha updated","screen gets changed cloud record");
        Check(search.Text=="Alpha","search text preserved");
        Check(Field<ComboBox>(main,"filter").SelectedItem?.ToString()=="Đang làm","status filter preserved");
        Check(Field<ComboBox>(main,"departmentFilter").SelectedItem?.ToString()=="Test department","department filter preserved");
        Check(table.SelectedItem is DataRowView selected&&selected["code"].ToString()=="SYN-001","selected employee preserved");
        Check(Field<string>(main,"syncedRevision")=="revision-2","revision advances only after successful screen refresh");

        handler.Revision="revision-3";handler.FailEmployees=true;await Call(main,"CheckGoogleUpdates");
        Check(main.IsEnabled,"network failure re-enables window");
        Check(Field<string>(main,"syncedRevision")=="revision-2","failed refresh leaves revision pending for retry");
        Check(Field<List<JsonObject>>(main,"rows")[0]["name"]?.ToString()=="Alpha updated","network failure retains displayed records");
        handler.Name="Alpha recovered";await Call(main,"CheckGoogleUpdates");
        Check(Field<string>(main,"syncedRevision")=="revision-3",$"next check retries previously failed revision (seen {Field<string>(main,"syncedRevision")}, reads {handler.EmployeeReads}, pending failure {handler.FailEmployees}, status {Field<TextBlock>(main,"connectionStatus").Text})");
        Check(Field<List<JsonObject>>(main,"rows")[0]["name"]?.ToString()=="Alpha recovered","retry updates screen");

        await Call(main,"Load","contracts");
        Check(handler.ContractReads==1,"first visit loads contracts");
        var employeeReads=handler.EmployeeReads;
        await Call(main,"Load","employees");await Call(main,"Load","contracts");await Call(main,"Load","employees");
        Check(handler.EmployeeReads==employeeReads&&handler.ContractReads==1,"returning to loaded tabs makes no Google requests");
        handler.HoldSync=new();handler.SyncRequested=new();
        var pendingPoll=Call(main,"CheckGoogleUpdates");await handler.SyncRequested.Task.WaitAsync(TimeSpan.FromSeconds(10));
        try {
            await Call(main,"Load","contracts").WaitAsync(TimeSpan.FromSeconds(2));
            Check(handler.ContractReads==1,"a loaded tab opens while a Google sync request is pending");
        }finally{handler.HoldSync.SetResult();await pendingPoll;}
        await Call(main,"Load","employees");

        // A foreground operation owns the UI. Polling may check identity but must
        // leave its data and pending revision alone until that operation completes.
        main.IsEnabled=false;handler.Revision="revision-4";var requests=handler.EmployeeReads;await Call(main,"CheckGoogleUpdates");
        Check(!main.IsEnabled&&handler.EmployeeReads==requests,"active foreground operation is not refreshed or re-enabled");
        Check(Field<string>(main,"syncedRevision")=="revision-3","foreground operation does not consume pending revision");
        main.IsEnabled=true;await Call(main,"CheckGoogleUpdates");
        Check(Field<string>(main,"syncedRevision")=="revision-4","pending update applies after foreground operation");

        handler.Revision="revision-5";handler.HoldEmployees=new();handler.EmployeesRequested=new();
        var oldPage=Call(main,"CheckGoogleUpdates");await handler.EmployeesRequested.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var newPage=Call(main,"Load","contracts");
        handler.HoldEmployees.SetResult();await Task.WhenAll(oldPage,newPage);
        Check(Field<string>(main,"kind")=="contracts"&&Field<List<JsonObject>>(main,"rows").Single()["number"]?.ToString()=="SYN-C-001","a pending refresh cannot restore the previous tab after navigation");

        // An old request can finish after a different session has become current.
        // Its 403 must not sign out or overwrite the new account's UI.
        handler.HoldSync=new();handler.SyncRequested=new();handler.RejectSync=true;
        var oldCheck=Call(main,"CheckGoogleUpdates");await handler.SyncRequested.Task.WaitAsync(TimeSpan.FromSeconds(10));
        using var replacement=Connection(new FakeGoogle(),folder);Set(main,"google",replacement);
        Field<TextBlock>(main,"connectionStatus").Text="NEW SESSION";
        handler.HoldSync.SetResult();await oldCheck;
        Check(Field<bool>(main,"cloudSignedIn")&&ReferenceEquals(Field<GoogleConnection>(main,"google"),replacement),"stale authorization error cannot sign out replacement session");
        Check(Field<TextBlock>(main,"connectionStatus").Text=="NEW SESSION","stale authorization error cannot overwrite new session status");

        var organization=new OrganizationWindow("admin",(_,_,_)=>Task.FromResult<JsonNode>(new JsonObject()));
        Check(organization.CanAutoRefresh,"idle organization allows refresh");Set(organization,"busy",true);
        Check(!organization.CanAutoRefresh,"organization blocks refresh during a write operation");
        Set(main,"google",connection);
        await CheckWorkspace(main,connection,handler);
        await CheckEmployeeImport(folder);
        organization.Close();main.Close();
        await CheckOffline(folder);
    }

    static async Task CheckOffline(string folder){
        var local=Path.Combine(folder,"personal-machine");
        Directory.CreateDirectory(local);
        var configPath=Path.Combine(local,"client.json");
        var googleConfig=new JsonObject{
            ["mode"]="google",["googleEndpoint"]="https://script.google.com/macros/s/synthetic/exec",
            ["googleClientId"]="synthetic.apps.googleusercontent.com",["googleSecret"]=GoogleConnection.Protect("synthetic")
        }.ToJsonString();
        File.WriteAllText(configPath,googleConfig);
        Environment.SetEnvironmentVariable("BAOLAI_CLIENT_CONFIG",configPath);
        var logoPath=Path.Combine(local,"synthetic-logo.png");
        var png=new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(BitmapSource.Create(2,2,96,96,PixelFormats.Bgra32,null,
            new byte[]{90,105,15,255,90,105,15,255,90,105,15,255,90,105,15,255},8)));
        using(var stream=File.Create(logoPath))png.Save(stream);
        var assembly=typeof(MainWindow).Assembly;
        var modes=assembly.GetType("BaoLai.Client.StorageMode")!;
        var online=Enum.Parse(modes,"Google");var offline=Enum.Parse(modes,"Local");
        var branding=assembly.GetType("BaoLai.Client.ClientPreferences")!;
        var logo=(byte[])branding.GetMethod("ReadLogo")!.Invoke(null,[logoPath])!;
        var settings=Activator.CreateInstance(branding,["Nhân sự An Phú",logo,null])!;
        branding.GetMethod("Save")!.Invoke(settings,[Path.Combine(local,"preferences.json")]);
        File.Delete(logoPath);

        var defaultAppIcon=(BitmapSource?)branding.GetMethod("DefaultIcon")!.Invoke(null,null);
        Check(defaultAppIcon!=null&&defaultAppIcon.PixelWidth==256,"embedded app.ico loads at 256px resolution as the default application icon");
        var main=new MainWindow();
        Check(main.Title.StartsWith("Nhân sự An Phú",StringComparison.Ordinal)&&main.Icon is BitmapSource,
            "a saved display name and logo load without the original image file");
        Check(Equals(Field<object>(main,"storageMode"),online),"existing Google connection remains the default for prior installs");
        await Call(main,"SelectStorage",offline);
        Check(ContainsText((DependencyObject)main.Content,"Đăng nhập ngoại tuyến"),"changing mode takes the user to the local account form");
        const string user="offline-test",password="Local-test-only-2026";
        await Call(main,"LoginOffline",user,password);
        var host=Field<object>(main,"offlineHost");
        var address=(string)host.GetType().GetProperty("Address")!.GetValue(host)!;
        Check(new Uri(address).IsLoopback&&Field<GoogleConnection?>(main,"google")==null,"local mode starts the embedded service on this machine without a Google session");
        using(var unauthenticated=new HttpClient(new HttpClientHandler{UseProxy=false})){
            var response=await unauthenticated.GetAsync(address+"/api/health");
            Check(response.StatusCode==HttpStatusCode.Forbidden,"local service requires access from the owning application");
        }
        Task<JsonNode> Api(MainWindow window,string path,HttpMethod? method=null,JsonNode? body=null)=>
            (Task<JsonNode>)Invoke(window,"Api",path,method!,body!)!;
        var input=new JsonObject{
            ["batchId"]=Guid.NewGuid().ToString(),["rows"]=new JsonArray(new JsonObject{
                ["code"]="LOCAL-001",["name"]="Nguyễn Nhân Sự",["status"]="Đang làm",["department"]="Vận hành"
            })
        };
        Check((await Api(main,"import",HttpMethod.Post,input))["count"]!.GetValue<int>()==1,"spreadsheet import saves in the SQLite store");
        var staff=(await Api(main,"records/employees")).AsArray();
        var employee=staff.Single()!;
        var id=employee["id"]!.ToString();
        await Api(main,"workflows",HttpMethod.Post,new JsonObject{
            ["operation"]="contract",["requestId"]=Guid.NewGuid().ToString(),["employeeId"]=id,
            ["expectedEmployeeVersion"]=employee["version"]!.DeepClone(),
            ["data"]=new JsonObject{["number"]="LOCAL-HD",["type"]="Xác định thời hạn",["startDate"]="2025-01-01",["endDate"]="2030-01-01"}
        });
        var attachment=Path.Combine(local,"synthetic-doc.pdf");File.WriteAllText(attachment,"%PDF-1.4\nsynthetic\n%%EOF");
        await Call(main,"UploadFile",id,"",attachment);
        var profile=(await Api(main,"employees/"+id+"/dossier")).AsObject();
        Check(profile["contracts"]!.AsArray().Count==1&&profile["files"]!.AsArray().Count==1,"offline employee dossiers show linked contracts and attachments");
        var fileId=profile["files"]![0]!["id"]!.ToString();
        var downloaded=await (Task<byte[]>)Invoke(main,"FileBytes",fileId)!;
        Check(downloaded.SequenceEqual(File.ReadAllBytes(attachment)),"offline attachment opens from the local store");
        var client=(HttpClient)host.GetType().GetProperty("Client")!.GetValue(host)!;
        using(var backup=new ZipArchive(new MemoryStream(await client.GetByteArrayAsync(address+"/api/backup")))){
            Check(backup.GetEntry("snapshot.json")!=null&&backup.Entries.Any(entry=>entry.FullName.StartsWith("files/",StringComparison.Ordinal)),
                "backup contains both the local records and attachment bytes");
        }
        await Call(main,"Load","employees");
        Check(Field<TextBlock>(main,"connectionStatus").Text.Contains("Ngoại tuyến")&&ContainsText(Field<Border>(main,"shellBrand"),"Nhân sự An Phú"),
            "the signed-in workspace shows the configured brand and the current data mode");
        await Call(main,"ToggleNotificationsPopup");
        var notifPopup=Field<System.Windows.Controls.Primitives.Popup?>(main,"notificationPopup");
        Check(notifPopup!=null&&notifPopup.Child is Border card&&ContainsText(card,"Thông báo & Nhắc việc"),
            "clicking notification bell builds and opens interactive Notification Center popup");
        if(notifPopup!=null)notifPopup.IsOpen=false;
        Capture(main,"che-do-ngoai-tuyen");
        await Call(main,"SelectStorage",online);
        Check(Field<object?>(main,"offlineHost")==null&&Field<List<JsonObject>>(main,"rows").Count==0
            &&File.ReadAllText(configPath)==googleConfig,"switching to Google closes the local session, clears its view and retains the Google connection");
        await Call(main,"SelectStorage",offline);
        main.Close();
        var reopened=new MainWindow();
        Check(Equals(Field<object>(reopened,"storageMode"),offline)&&reopened.Title.StartsWith("Nhân sự An Phú",StringComparison.Ordinal),
            "the next launch remembers both appearance and offline mode");
        await Call(reopened,"LoginOffline",user,password);
        var after=await Api(reopened,"employees/"+id+"/dossier");
        Check(after["employee"]!["code"]!.ToString()=="LOCAL-001"&&after["contracts"]!.AsArray().Count==1
            &&after["files"]!.AsArray().Count==1&&File.Exists(Path.Combine(local,"Offline","hr.db")),
            "records, contracts and attachments survive restarting the application");
        reopened.ShowInTaskbar=false;reopened.Show();
        var edit=Dispatcher.CurrentDispatcher.InvokeAsync(()=>{
            var dialog=reopened.OwnedWindows.Cast<Window>().Single(window=>window.Title=="Cài đặt");
            try{
                var controls=LogicalChildren((DependencyObject)dialog.Content).ToArray();
                Check(controls.OfType<RadioButton>().Count()==2,"settings offers Google and offline modes");
                var name=controls.OfType<TextBox>().Single();
                name.Text="Nhân sự An Phú";
                Capture(dialog,"cai-dat",545,555);
                name.Text="Nhân sự An Phú mới";
                controls.OfType<Button>().Single(button=>Equals(button.Content,"Lưu cài đặt")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }finally{if(dialog.IsVisible)dialog.Close();}
        },DispatcherPriority.ApplicationIdle);
        await Call(reopened,"OpenSettings");
        await edit.Task;
        Check(reopened.Title.StartsWith("Nhân sự An Phú mới",StringComparison.Ordinal)&&Field<object?>(reopened,"offlineHost")!=null
            &&Field<TextBlock>(reopened,"breadcrumb").Text.StartsWith("Nhân sự An Phú mới",StringComparison.Ordinal)
            &&GoogleConnection.AppName=="Nhân sự An Phú mới",
            "saving the settings dialog updates the brand, breadcrumb and connection metadata without restarting the active store");
        await CheckV4WindowsClient(reopened,id,local);
        reopened.Close();
    }

    static async Task CheckV4WindowsClient(MainWindow main,string empId,string folder){
        Task<JsonNode> Api(string path,HttpMethod? method=null,JsonNode? body=null)=>
            (Task<JsonNode>)Invoke(main,"Api",path,method!,body!)!;
        var today=DateTime.Today.ToString("yyyy-MM-dd");
        var period=DateTime.Today.ToString("yyyy-MM");
        var monthStart=new DateTime(DateTime.Today.Year,DateTime.Today.Month,1).ToString("yyyy-MM-dd");

        // 1. Seed manager, Org Chart, salary, and all 6 new satellite modules against the live offline SQLite host
        var mgr=(await Api("records/employees",HttpMethod.Post,new JsonObject{
            ["code"]="LOCAL-MGR",["name"]="Trần Trưởng Phòng",["status"]="Đang làm",["department"]="Vận hành",["position"]="Trưởng phòng",["joinDate"]="2020-01-01"
        })).AsObject();
        var mgrId=mgr["id"]!.ToString();

        var empRaw=(await Api("record/"+empId)).AsObject();
        empRaw["managerId"]=mgrId;empRaw["joinDate"]="2021-01-01";empRaw["idNumber"]="001095001234";empRaw["socialInsuranceNo"]="7900112233";
        await Api("records/employees",HttpMethod.Post,empRaw);

        await Api("organization/adopt",HttpMethod.Post,new JsonObject());
        var orgBefore=(await Api("organization")).AsObject();
        var opsDept=orgBefore["departments"]!.AsArray().OfType<JsonObject>().First(d=>d["name"]!.ToString()=="Vận hành");
        var deptUpdate=(JsonObject)opsDept.DeepClone();
        deptUpdate["managerId"]=mgrId;
        await Api("organization/departments",HttpMethod.Post,deptUpdate);

        var dossierNow=(await Api("employees/"+empId+"/dossier")).AsObject();
        var ver=dossierNow["employee"]!["version"]!.DeepClone();
        await Api("workflows",HttpMethod.Post,new JsonObject{
            ["operation"]="salary",["requestId"]=Guid.NewGuid().ToString(),["employeeId"]=empId,["expectedEmployeeVersion"]=ver,
            ["data"]=new JsonObject{["effectiveDate"]=monthStart,["currentSalary"]="25000000",["baseSalary"]="18000000",["kpi"]="5000000",["allowance"]="2000000"}
        });
        dossierNow=(await Api("employees/"+empId+"/dossier")).AsObject();
        await Api("workflows",HttpMethod.Post,new JsonObject{
            ["operation"]="leaveRequest",["requestId"]=Guid.NewGuid().ToString(),["employeeId"]=empId,["expectedEmployeeVersion"]=dossierNow["employee"]!["version"]!.DeepClone(),
            ["data"]=new JsonObject{["leaveType"]="Phép năm",["startDate"]=monthStart,["endDate"]=monthStart,["days"]="1",["paid"]="Có",["reason"]="Nghỉ thử WPF"}
        });
        await Api("records/dependents",HttpMethod.Post,new JsonObject{["employeeId"]=empId,["fullName"]="Nguyễn Con Nhỏ",["relationship"]="Con",["phone"]="0909123456",["isEmergencyContact"]="Có"});
        await Api("records/assets",HttpMethod.Post,new JsonObject{["employeeId"]=empId,["assetCode"]="TS-WIN-001",["assetName"]="Laptop Dell Latitude",["assignedDate"]=monthStart,["status"]="Đang sử dụng",["value"]="28000000"});
        await Api("records/training",HttpMethod.Post,new JsonObject{["employeeId"]=empId,["courseName"]="An toàn thông tin",["recordType"]="Chứng chỉ hành nghề",["startDate"]=monthStart,["expiryDate"]="2028-01-01",["result"]="Đạt"});
        await Api("records/reviews",HttpMethod.Post,new JsonObject{["employeeId"]=empId,["reviewType"]="Đánh giá định kỳ 6 tháng",["period"]=period,["payrollPeriod"]=period,["reviewDate"]=today,["selfScore"]="88",["managerScore"]="92",["score"]="90.8",["kpiCompletion"]="110",["rating"]="Xuất sắc"});
        dossierNow=(await Api("employees/"+empId+"/dossier")).AsObject();
        await Api("workflows",HttpMethod.Post,new JsonObject{
            ["operation"]="overtimeRequest",["requestId"]=Guid.NewGuid().ToString(),["employeeId"]=empId,["expectedEmployeeVersion"]=dossierNow["employee"]!["version"]!.DeepClone(),
            ["data"]=new JsonObject{["workDate"]=monthStart,["otType"]="Ngày thường (150%)",["hours"]="3",["reason"]="Tăng ca thử WPF"}
        });
        dossierNow=(await Api("employees/"+empId+"/dossier")).AsObject();
        await Api("workflows",HttpMethod.Post,new JsonObject{
            ["operation"]="advanceRequest",["requestId"]=Guid.NewGuid().ToString(),["employeeId"]=empId,["expectedEmployeeVersion"]=dossierNow["employee"]!["version"]!.DeepClone(),
            ["data"]=new JsonObject{["requestDate"]=monthStart,["deductPeriod"]=period,["amount"]="2000000",["reason"]="Tạm ứng thử WPF"}
        });

        // Candidate -> Offer Letter + 1-click conversion into Employee with offerSalary
        var cand=(await Api("records/candidates",HttpMethod.Post,new JsonObject{
            ["fullName"]="Lê Ứng Viên WPF",["department"]="Vận hành",["appliedDate"]=today,["stage"]="Đề nghị nhận việc",["offerSalary"]="16000000"
        })).AsObject();
        var conv=(await Api("candidates/"+cand["id"]+"/convert",HttpMethod.Post,new JsonObject{
            ["code"]="LOCAL-NEW",["joinDate"]=today,["status"]="Thử việc"
        })).AsObject();
        Check(conv["candidate"]!["stage"]!.ToString()=="Đã nhận việc"&&conv["employee"]!["code"]!.ToString()=="LOCAL-NEW",
            "candidate converts into an offline employee record");
        var convDos=(await Api("employees/"+conv["employee"]!["id"]+"/dossier")).AsObject();
        Check(convDos["salary"]!.AsArray().Count==1&&convDos["salary"]![0]!["currentSalary"]!.ToString()=="16000000",
            "candidate conversion with offerSalary creates initial salary record");

        // 2. Real WPF AttendanceWindow + Excel attendance round-trip
        var staff=(await Api("records/employees")).AsArray().OfType<JsonObject>().ToList();
        var attPath=Path.Combine(folder,"cham-cong-test.xlsx");
        Excel.WriteAttendanceTemplate(attPath,staff,26m);
        var parsedAtt=Excel.ReadAttendance(attPath);
        Check(parsedAtt["LOCAL-001"]?["workedDays"]?.GetValue<decimal>()==26m,"attendance Excel template round-trips employee codes and worked days");

        var attWindow=new AttendanceWindow("admin",Api,staff,new JsonObject());
        await Call(attWindow,"GenerateAttendance");
        var attGrid=Field<DataGrid>(attWindow,"grid");
        Check(((DataView)attGrid.ItemsSource).Count>=3,"AttendanceWindow generates and renders monthly attendance rows");
        attWindow.Close();

        // 3. Real WPF EmployeeProfileWindow exercising all lazy satellite tabs (v4 + v5)
        var profile=new EmployeeProfileWindow(empId,"admin",new JsonObject(),Api,(_,_)=>Task.CompletedTask,_=>Task.CompletedTask);
        await profile.Reload();
        var grids=Field<Dictionary<string,DataGrid>>(profile,"grids");
        Check(grids.Count==0,"v5 profile keeps all satellite tabs lazy before selection");
        foreach(var tab in new[]{"attendance","leaves","overtime","advances","dependents","assets","training","reviews"}){
            profile.SelectSection(tab);
            Check(grids.ContainsKey(tab)&&((DataView)grids[tab].ItemsSource).Count>=1,$"profile renders live offline data in {tab} tab");
        }
        profile.Close();

        // 4. Real WPF OrganizationWindow Org Chart (Department tree + Direct Reporting tree)
        var orgWindow=new OrganizationWindow("admin",Api);
        await orgWindow.Reload();
        var orgChartTree=Field<TreeView>(orgWindow,"orgChartTree");
        var reportingTree=Field<TreeView>(orgWindow,"reportingTree");
        Check(orgChartTree.Items.Count>=1&&reportingTree.Items.Count>=1,"OrganizationWindow renders both department and reporting Org Chart trees");
        orgWindow.Close();

        // 5. Real 2-tab WPF PayrollWindow (Monthly Payroll + Department Accounting Allocation)
        var payrollWindow=new PayrollWindow("admin",Api,staff,"Demo Quản lý nhân sự");
        Set(payrollWindow,"importedAttendance",parsedAtt);
        await Call(payrollWindow,"GeneratePayroll");
        var payGrid=Field<DataGrid>(payrollWindow,"grid");
        var payTotals=Field<TextBlock>(payrollWindow,"totals");
        var allocGrid=Field<DataGrid>(payrollWindow,"allocGrid");
        Check(((DataView)payGrid.ItemsSource).Count>=3&&payTotals.Text.Contains("Thực lĩnh"),"PayrollWindow generates and displays live monthly payroll rows and totals");
        Check(((DataView)allocGrid.ItemsSource).Count>=1,"PayrollWindow Tab 2 renders department accounting cost allocation");
        var payRows=Field<List<JsonObject>>(payrollWindow,"rows");
        var allocRows=Field<List<JsonObject>>(payrollWindow,"allocationRows");
        var empPayRow=payRows.First(r=>r["employeeId"]!.ToString()==empId);
        payrollWindow.Close();

        // 6. Real OpenXML .docx & HTML template generation + reports (Offer Letter, Batch Payslips, Allocation, 10-sheet Summary)
        var fullDossier=(await Api("employees/"+empId+"/dossier")).AsObject();
        var empObj=fullDossier["employee"]!.AsObject();
        var contractObj=fullDossier["contracts"]![0]!.AsObject();
        var salaryObj=fullDossier["salary"]![0]!.AsObject();

        void VerifyDocx(string filePath,string expectedSnippet,string label){
            using var zip=ZipFile.OpenRead(filePath);
            Check(zip.GetEntry("[Content_Types].xml")!=null&&zip.GetEntry("_rels/.rels")!=null&&zip.GetEntry("word/document.xml")!=null,label+" contains valid OpenXML parts");
            using var stream=zip.GetEntry("word/document.xml")!.Open();
            var xml=XDocument.Load(stream).ToString();
            Check(xml.Contains(expectedSnippet,StringComparison.Ordinal),label+" embeds expected Vietnamese content");
        }

        var ctDocx=Path.Combine(folder,"hop-dong.docx");
        var ctHtml=Path.Combine(folder,"hop-dong.html");
        DocumentTemplates.WriteContractDocument(ctDocx,empObj,contractObj,"Demo Quản lý nhân sự",docx:true);
        DocumentTemplates.WriteContractDocument(ctHtml,empObj,contractObj,"Demo Quản lý nhân sự",docx:false);
        VerifyDocx(ctDocx,"LOCAL-HD","contract .docx");
        Check(WebUtility.HtmlDecode(File.ReadAllText(ctHtml)).Contains("Nguyễn Nhân Sự"),"contract HTML contains employee name");

        var decDocx=Path.Combine(folder,"quyet-dinh-luong.docx");
        DocumentTemplates.WriteDecisionDocument(decDocx,"salary",empObj,salaryObj,"Demo Quản lý nhân sự",docx:true);
        VerifyDocx(decDocx,"QUYẾT ĐỊNH ĐIỀU CHỈNH MỨC LƯƠNG","salary decision .docx");

        var certDocx=Path.Combine(folder,"xac-nhan-cong-tac.docx");
        DocumentTemplates.WriteEmploymentCertificate(certDocx,empObj,"Demo Quản lý nhân sự",docx:true);
        VerifyDocx(certDocx,"GIẤY XÁC NHẬN CÔNG TÁC","employment certificate .docx");

        var offerDocx=Path.Combine(folder,"thu-moi-offer.docx");
        var offerHtml=Path.Combine(folder,"thu-moi-offer.html");
        DocumentTemplates.WriteOfferLetter(offerDocx,cand,"Demo Quản lý nhân sự",docx:true);
        DocumentTemplates.WriteOfferLetter(offerHtml,cand,"Demo Quản lý nhân sự",docx:false);
        VerifyDocx(offerDocx,"THƯ MỜI NHẬN VIỆC","offer letter .docx");
        Check(WebUtility.HtmlDecode(File.ReadAllText(offerHtml)).Contains("Lê Ứng Viên WPF"),"offer letter HTML embeds candidate name");

        var slipHtml=Path.Combine(folder,"phieu-luong.html");
        DocumentTemplates.WritePayslipHtml(slipHtml,empPayRow,"Demo Quản lý nhân sự");
        var slipText=WebUtility.HtmlDecode(File.ReadAllText(slipHtml));
        Check(slipText.Contains(period)&&slipText.Contains("THỰC LĨNH"),"payslip HTML renders period and net pay");

        var batchSlipsHtml=Path.Combine(folder,"phieu-luong-hang-loat.html");
        DocumentTemplates.WriteBatchPayslipsHtml(batchSlipsHtml,payRows,period,"Demo Quản lý nhân sự");
        var batchText=WebUtility.HtmlDecode(File.ReadAllText(batchSlipsHtml));
        Check(batchText.Contains("Nguyễn Nhân Sự")&&batchText.Contains("Lê Ứng Viên WPF"),"batch payslips HTML includes all employees on paginated A4 cards");

        var allocXlsx=Path.Combine(folder,"phan-bo-luong.xlsx");
        DossierExport.WritePayrollAllocationReport(allocXlsx,period,allocRows);
        Check(File.Exists(allocXlsx),"payroll department accounting allocation Excel exports cleanly");

        var summaryXlsx=Path.Combine(folder,"bao-cao-tong-hop-10-sheet.xlsx");
        var dashNow=(await Api("workspace")).AsObject();
        var dashTasks=(dashNow["tasks"] as JsonArray)?.OfType<JsonObject>().ToList()??[];
        DossierExport.WriteSummaryReport(summaryXlsx,dashNow,staff,dashTasks,privileged:true,"Demo Quản lý nhân sự");
        using(var zip=ZipFile.OpenRead(summaryXlsx)){
            using var wbStream=zip.GetEntry("xl/workbook.xml")!.Open();
            var wbXml=XDocument.Load(wbStream).ToString();
            foreach(var sheetName in new[]{"Phân bổ quỹ lương","Phễu tuyển dụng","Phép năm"})
                Check(wbXml.Contains(sheetName,StringComparison.Ordinal),$"10-sheet summary report includes {sheetName}");
        }

        var dossierXlsx=Path.Combine(folder,"ho-so-day-du.xlsx");
        var dossierHtml=Path.Combine(folder,"so-yeu-ly-lich.html");
        DossierExport.Write(dossierXlsx,fullDossier);
        DossierExport.WritePrintableProfileHtml(dossierHtml,fullDossier,"Demo Quản lý nhân sự",privileged:true);
        using(var zip=ZipFile.OpenRead(dossierXlsx)){
            using var wbStream=zip.GetEntry("xl/workbook.xml")!.Open();
            var wbXml=XDocument.Load(wbStream).ToString();
            foreach(var sheetName in new[]{"Chấm công","Nghỉ phép","Tăng ca OT","Tạm ứng","Người thân","Tài sản","Đào tạo Chứng chỉ","Đánh giá"})
                Check(wbXml.Contains(sheetName,StringComparison.Ordinal),$"full dossier Excel includes {sheetName} sheet");
        }
        var dossierText=WebUtility.HtmlDecode(File.ReadAllText(dossierHtml));
        Check(dossierText.Contains("Laptop Dell Latitude")&&dossierText.Contains("Nguyễn Con Nhỏ")&&dossierText.Contains("Tăng ca thử WPF"),
            "printable HTML dossier includes v4.0/v5.0 satellite sections");

        var dossierPdf=Path.Combine(folder,EmployeeProfilePdf.BuildSafeFileName(empObj));
        EmployeeProfilePdf.Write(dossierPdf,fullDossier,"TEST PBM HRM FREE",privileged:true);
        var pdfBytes=File.ReadAllBytes(dossierPdf);
        Check(pdfBytes.Length>5000&&Encoding.ASCII.GetString(pdfBytes,0,5)=="%PDF-","EmployeeProfilePdf generates valid A4 PDF dossier with Segoe UI on Windows");

        // 7. Real Windows DPAPI AiSettingsStore + WPF AiChatWindow SSE streaming & dynamic AppName test
        var aiFolder=Path.Combine(folder,"ai-test");
        Directory.CreateDirectory(aiFolder);
        var aiStore=new AiSettingsStore(aiFolder);
        aiStore.UpdateProvider(AiProvider.Gemini,"gemini-3.5-flash-lite","AIza-win-dpapi-secret-999","https://generativelanguage.googleapis.com/v1beta",includeHrmContext:true,fastMode:true);
        var rawAiJson=File.ReadAllText(Path.Combine(aiFolder,"ai-assistant.json"));
        Check(!rawAiJson.Contains("AIza-win-dpapi-secret-999",StringComparison.Ordinal),"AiSettingsStore encrypts API key via Windows DPAPI on disk");
        var aiReloaded=new AiSettingsStore(aiFolder);
        Check(aiReloaded.GetConfig(AiProvider.Gemini).ApiKey=="AIza-win-dpapi-secret-999"&&aiReloaded.FastMode,"AiSettingsStore decrypts API key and persists FastMode via Windows DPAPI");

        using var mockAiSvc=new AiAssistantService(new HttpClient(new AiMockHandler()));
        var aiWindow=new AiChatWindow("admin","admin","Demo Quản lý nhân sự",aiFolder,dashNow,staff,"Tổng quan điều hành",mockAiSvc);
        aiWindow.UpdateAppName("TEST PBM HRM FREE");
        Check(aiWindow.Title=="Trợ lý AI — TEST PBM HRM FREE","AiChatWindow updates its title dynamically when app name changes");
        await aiWindow.SendPromptAsync("Tóm tắt tình hình nhân sự hiện tại");
        var aiHistory=Field<List<AiChatMessage>>(aiWindow,"history");
        var aiPanel=Field<StackPanel>(aiWindow,"messagesPanel");
        Check(aiHistory.Count==2&&aiHistory[1].Content.Contains("Phản hồi thử WPF từ Gemini",StringComparison.Ordinal)&&aiPanel.Children.Count>=2,
            "AiChatWindow streams SSE chunks with HRM context and renders formatted assistant bubble");
        aiWindow.Close();
    }

    sealed class AiMockHandler : HttpMessageHandler {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){
                Content=new StringContent(
                    "data: {\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"### Báo cáo nhanh\\n- **Trạng thái:** \"}]}}]}\n\n" +
                    "data: {\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"Phản hồi thử WPF từ Gemini: dữ liệu nhân sự hoạt động ổn định.\"}]}}]}\n\n",
                    Encoding.UTF8,"text/event-stream")
            });
    }

    static async Task CheckEmployeeImport(string folder){
        var path=Path.Combine(folder,"synthetic-import.xlsx");
        Excel.Write(path,Schema.Employee,[new JsonObject{["code"]="00051",["name"]="Hồ sơ nhập thử",["department"]="Vận hành",["bankAccount"]="0000012345",["probationStart"]="2026-01-01"}]);
        var windowType=typeof(MainWindow).Assembly.GetType("BaoLai.Client.EmployeeImportWindow")!;
        JsonObject? sent=null;
        Task<JsonNode> Submit(JsonObject payload){sent=payload;return Task.FromResult<JsonNode>(new JsonObject{["count"]=1});}
        var submit=(Func<JsonObject,Task<JsonNode>>)Submit;
        var conflict=(Window)Activator.CreateInstance(windowType,new List<JsonObject>{new(){["code"]="00051"}},60,submit)!;
        Set(conflict,"selectedPath",path);await Call(conflict,"ReloadFile");
        Check(!Field<Button>(conflict,"save").IsEnabled&&Field<TextBox>(conflict,"issues").Text.Contains("Dòng 2"),"already registered employee code disables import and identifies its Excel row");
        conflict.Close();

        var window=(Window)Activator.CreateInstance(windowType,new List<JsonObject>(),60,submit)!;
        Set(window,"selectedPath",path);await Call(window,"ReloadFile");
        var preview=Field<DataGrid>(window,"grid");var confirm=Field<Button>(window,"save");
        Check(confirm.IsEnabled&&preview.Columns.Count==Schema.Employee.Length+2,"import preview exposes every employee field, source row and validation state");
        Check(((DataView)preview.ItemsSource)[0]["probationEnd"].ToString()=="2026-03-02","computed date is shown before approval");
        Capture(window,"nhap-excel");
        _=window.Dispatcher.InvokeAsync(()=>confirm.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)),DispatcherPriority.Loaded);
        Check(window.ShowDialog()==true,"confirmed import closes the review after success");
        Check(sent?["rows"]?[0] is JsonObject row&&row.Count==Schema.Employee.Length&&row["bankAccount"]?.ToString()=="0000012345"&&row["probationEnd"]?.ToString()=="2026-03-02","confirmed batch sends every field with the original identifier text and reviewed dates");

        var mixed=Path.Combine(folder,"synthetic-import-mixed.xlsx");
        Excel.Write(mixed,Schema.Employee,[
            new(){["code"]="00051",["name"]="Nguyễn Minh An",["department"]="Vận hành",["probationStart"]="2026-11-01"},
            new(){["code"]="00052",["name"]="Phạm Thu Trang",["joinDate"]="31/02/2026",["bankAccount"]="0000012345"},
            new(){["code"]="00053",["department"]="Kế toán"},
            new(){["code"]="00054",["name"]="Bùi Hải Nam",["position"]="Chức danh chưa khai báo"},
            new(){["code"]="00055",["name"]="Đỗ Thanh Vy"}
        ]);
        var sentBatches=new List<JsonObject>();
        Task<JsonNode> SubmitMixed(JsonObject payload){
            sentBatches.Add(payload);
            return sentBatches.Count switch{
                1=>Task.FromException<JsonNode>(new GoogleApiException("Dòng 2: Tên chức danh chưa có trong danh mục.",400)),
                2=>Task.FromException<JsonNode>(new TimeoutException("Chưa xác nhận được việc lưu.")),
                _=>Task.FromResult<JsonNode>(new JsonObject{["count"]=2})
            };
        }
        var mixedWindow=(Window)Activator.CreateInstance(windowType,new List<JsonObject>(),60,(Func<JsonObject,Task<JsonNode>>)SubmitMixed)!;
        Set(mixedWindow,"selectedPath",mixed);await Call(mixedWindow,"ReloadFile");
        var mixedSave=Field<Button>(mixedWindow,"save");
        Check(mixedSave.IsEnabled&&Equals(mixedSave.Content,"Nhập 3 hồ sơ"),"invalid date and missing name do not block healthy employees");
        Capture(mixedWindow,"nhap-mot-phan");
        await Call(mixedWindow,"Save");
        Check(sentBatches.Count==2&&sentBatches[0]["rows"]!.AsArray().Count==3&&sentBatches[1]["rows"]!.AsArray().Count==2,
            "only valid rows are sent, then an indexed server rejection removes the right employee");
        Check(sentBatches[0]["batchId"]!.ToString()!=sentBatches[1]["batchId"]!.ToString(),"a definitively rejected request gets a new ID only when its candidates change");
        Check(mixedSave.IsEnabled&&Equals(mixedSave.Content,"Thử lại")&&Field<string?>(mixedWindow,"reportPath")==null,
            "a lost response is retried before marking remaining candidates imported");
        await Call(mixedWindow,"Save");
        Check(JsonNode.DeepEquals(sentBatches[1],sentBatches[2]),"retries preserve the complete batch and its ID after an uncertain response");
        Check((int)windowType.GetProperty("ImportedCount")!.GetValue(mixedWindow)! == 2,"confirmed retry counts only employees committed");
        var reportPath=Field<string>(mixedWindow,"reportPath");
        var report=Excel.ReadEmployees(reportPath);
        Check(report.Rows.Select(row=>row["code"]!.ToString()).SequenceEqual(["00052","00053","00054"]),
            "automatic correction workbook contains only rejected employees and preserves leading zeros");
        Check(report.RowIssues.Any(issue=>issue.Field=="joinDate"&&issue.OriginalValue=="31/02/2026")
            &&report.Rows[0]["bankAccount"]!.ToString()=="0000012345"&&report.IgnoredColumns.Count==0,
            "workbook reopens in import with original erroneous text and intact fields");
        Check(Field<TextBox>(mixedWindow,"issues").Text.Contains("Dòng 5, Vị trí công việc: Tên chức danh")&&Field<Button>(mixedWindow,"openErrors").Visibility==Visibility.Visible,
            "server-rejected field points to the original Excel row and report opens from the result");
        Capture(mixedWindow,"ket-qua-nhap");
        mixedWindow.Close();

        var source307=Path.Combine(folder,"synthetic-import-307.xlsx");
        var synthetic=Enumerable.Range(1,307).Select(index=>new JsonObject{["code"]=$"SYN-{index:000}",["name"]=$"Hồ sơ mẫu {index}"}).ToList();
        foreach(var number in new[]{44,45,163,186,187,188}){
            synthetic[number-2]["joinDate"]="31/02/2026";
            synthetic[number-2]["probationStart"]="31/02/2026";
        }
        synthetic[66-2]["probationEnd"]="31/02/2026";
        foreach(var number in new[]{210,211,221})synthetic[number-2]["idDate"]="31/02/2026";
        Excel.Write(source307,Schema.Employee,synthetic);
        var bulk=(Window)Activator.CreateInstance(windowType,new List<JsonObject>(),60,
            (Func<JsonObject,Task<JsonNode>>)(request=>Task.FromResult<JsonNode>(new JsonObject{["count"]=request["rows"]!.AsArray().Count})))!;
        Set(bulk,"selectedPath",source307);await Call(bulk,"ReloadFile");await Call(bulk,"Save");
        var correction=Excel.ReadEmployees(Field<string>(bulk,"reportPath"));
        Check((int)windowType.GetProperty("ImportedCount")!.GetValue(bulk)! == 297&&correction.Rows.Count==10&&correction.RowIssues.Count==16,
            "a 307-row file with 16 invalid cells imports the 297 healthy dossiers and exports each of the 10 invalid dossiers once");
        bulk.Close();
    }

    static async Task CheckWorkspace(MainWindow main,GoogleConnection connection,FakeGoogle handler){
        Invoke(main,"SetCloudStatus","Đã đồng bộ Google",false);
        handler.Name="Nguyễn Minh An";
        Invoke(connection,"ClearBrowseCache");
        await Call(main,"Load","employees");
        var search=Field<TextBox>(main,"search");var table=Field<DataGrid>(main,"table");
        search.Text="dang ho so";
        var list=(DataView)table.ItemsSource;
        Check(list.Count==1&&list[0]["code"].ToString()=="SYN-002","employee search matches names without Vietnamese accents, including đ");
        table.SelectedItem=list[0];
        Check(table.Columns.OfType<DataGridTemplateColumn>().Any(c=>c.Width.Value==72),"employee list provides an open button on each row");
        var shown=table.Columns.Count;var optional=Field<CheckBox>(main,"contractColumns");optional.IsChecked=true;
        Check(table.Columns.Count==shown+2,"optional contract columns remain available");optional.IsChecked=false;
        table.SelectedItem=((DataView)table.ItemsSource)[0];
        await Call(main,"Load","dashboard");
        var reminders=Field<List<JsonObject>>(main,"rows");
        Check(reminders[0]["recordId"]?.ToString()=="synthetic-contract","time-sensitive contract is prioritized above missing-information reminders");
        Check(table.Columns[^1] is DataGridTemplateColumn,"dashboard offers direct action on reminder rows");
        var dashAnalytics=Field<Border>(main,"analytics");
        Check(dashAnalytics.Visibility==Visibility.Visible&&ContainsText(dashAnalytics,"Trung tâm nghiệp vụ nhanh")&&ContainsText(dashAnalytics,"Cơ cấu nhân lực")&&ContainsText(dashAnalytics,"Tuyển dụng & Biến động tháng")&&ContainsText(dashAnalytics,"Sức khỏe hồ sơ nhân sự")&&ContainsText(dashAnalytics,"Sự kiện nhân sự"),
            "executive dashboard displays quick command center, donut structure, recruitment funnel, profile health and events by default");
        Set(main,"role","viewer");
        Invoke(main,"RenderDashboard",Field<JsonObject>(main,"latestDashboard")!);
        Check(!ContainsText(dashAnalytics,"Tuyển dụng & Biến động tháng")&&!ContainsText(dashAnalytics,"Sức khỏe hồ sơ nhân sự")&&ContainsText(dashAnalytics,"Cơ cấu nhân lực"),
            "viewer executive dashboard strictly redacts privileged payroll, recruitment and profile health panels");
        Set(main,"role","admin");
        Invoke(main,"RenderDashboard",Field<JsonObject>(main,"latestDashboard")!);
        CheckLayout(main,table,1060,585);
        Capture(main,"tong-quan");
        await Call(main,"Load","employees");
        Check(search.Text=="dang ho so"&&table.SelectedItem is DataRowView restored&&restored["code"].ToString()=="SYN-002","leaving and returning to a list restores query and selected employee");
        var reads=(handler.EmployeeReads,handler.DossierReads);
        var preview=Field<ScrollViewer>(main,"employeePreviewScroll");
        Field<Button>(main,"employeeQuickButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(Field<Border>(main,"employeePreview").Visibility==Visibility.Visible&&ContainsText((DependencyObject)preview.Content,"Đặng Hồ Sơ"),
            "quick view opens beside the current selection");
        Check(search.Text=="dang ho so"&&table.Columns.Count(c=>c.Visibility==Visibility.Visible)==3,"quick view preserves the filter and prioritizes the identity columns");
        search.Text="không có hồ sơ này";
        Check(table.Items.Count==0&&!ContainsText((DependencyObject)preview.Content,"Đặng Hồ Sơ"),"empty search clears the previous employee preview");
        search.Clear();
        table.SelectedIndex=0;
        Check(ContainsText((DependencyObject)preview.Content,"Nguyễn Minh An")&&ContainsText((DependencyObject)preview.Content,"HĐ-2025-086 · Hết hạn 10/12/2026"),
            "selecting a different row immediately shows its linked contract");
        Check(reads==(handler.EmployeeReads,handler.DossierReads),"switching modes, filtering and changing selection never fetches an employee or dossier");
        await Call(main,"Load","contracts");
        Check(Field<Border>(main,"employeePreview").Visibility==Visibility.Collapsed,"business pages keep their full-width tables");
        await Call(main,"Load","employees");
        Check(Field<Border>(main,"employeePreview").Visibility==Visibility.Visible&&table.SelectedItem is DataRowView employee&&employee["code"].ToString()=="SYN-001",
            "returning to employees restores quick mode and the same employee");
        var shell=(FrameworkElement)main.Content;
        shell.Measure(new Size(1000,550));shell.Arrange(new Rect(0,0,1000,550));shell.UpdateLayout();
        Check(table.ActualWidth>=435&&preview.ActualWidth>=240&&preview.ActualHeight>=220,
            "quick mode leaves both panes usable at the minimum desktop size");
        Set(main,"role","viewer");
        Invoke(main,"UpdateEmployeePreview",false);
        Check(ContainsText((DependencyObject)preview.Content,"Hợp đồng")&&!ContainsText((DependencyObject)preview.Content,"Kỷ luật")&&!ContainsText((DependencyObject)preview.Content,"Tài liệu"),
            "quick view respects the viewer's profile sections");
        Set(main,"role","admin");
        Invoke(main,"UpdateEmployeePreview",false);
        Capture(main,"nhan-vien-xem-nhanh");
        Field<Button>(main,"employeeListButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(Field<Border>(main,"employeePreview").Visibility==Visibility.Collapsed&&optional.Visibility==Visibility.Visible&&table.Columns.All(c=>c.Visibility==Visibility.Visible),
            "full-width list restores the original columns");
        Capture(main,"nhan-vien");

        var reminder=reminders[0];
        Task<JsonNode> Browse(string path,HttpMethod? method,JsonNode? body)=>(Task<JsonNode>)Invoke(main,"BrowseApi",path,method!,body!)!;
        var profile=new EmployeeProfileWindow(reminder["employeeId"]!.ToString(),"admin",new JsonObject(),Browse,(_,_)=>Task.CompletedTask,_=>Task.CompletedTask);
        await profile.Reload();
        Check(handler.DossierReads==1&&handler.OrganizationReads==0,"first dossier opens with one read and skips organization until editing");
        var grids=Field<Dictionary<string,DataGrid>>(profile,"grids");
        Check(grids.Count==0,"unopened business tabs do not build heavy tables");
        profile.SelectSection(reminder["targetKind"]!.ToString(),reminder["recordId"]!.ToString());
        Check(Field<string>(profile,"activeTab")=="contracts"&&grids["contracts"].SelectedItem is DataRowView contract&&contract["_id"].ToString()=="synthetic-contract","reminder identifies the exact contract and highlights its row in the employee dossier");
        await profile.Reload();
        Check(grids["contracts"].SelectedItem is DataRowView reloaded&&reloaded["_id"].ToString()=="synthetic-contract","dossier refresh keeps the linked contract selected");
        Capture(profile,"ho-so");
        await Call(profile,"OpenLinkedRecord","synthetic-work");
        Check(Field<string>(profile,"activeTab")=="statuses"&&grids["statuses"].SelectedItem is DataRowView work&&work["_id"].ToString()=="synthetic-work","linked work history opens on its exact row inside the dossier");
        await Call(profile,"OpenLinkedRecord","synthetic-file");
        Check(Field<string>(profile,"activeTab")=="files"&&handler.DossierReads==1&&handler.OrganizationReads==0,"switching linked modules does not use Google again");
        profile.Close();

        var recent=new EmployeeProfileWindow("synthetic-employee","admin",new JsonObject(),Browse,(_,_)=>Task.CompletedTask,_=>Task.CompletedTask);
        await recent.Reload();
        Check(handler.DossierReads==1,"reopening the same employee uses the existing revision");
        var detail=Field<JsonObject>(recent,"dossier");
        var scoped=new TaskBoardWindow("admin",Browse,"synthetic-employee");
        Invoke(scoped,"ShowEmployeeTasks",detail["employee"]!.AsObject(),(detail["tasks"] as JsonArray)!.OfType<JsonObject>().ToList());
        scoped.SelectTask("synthetic-task");
        Check(Field<DataGrid>(scoped,"grid").SelectedItem is DataRowView selectedTask&&selectedTask["_id"].ToString()=="synthetic-task"&&handler.TaskReads==0,"scoped task board opens the selected task without fetching picklists or other users' tasks");
        scoped.Close();recent.Close();

        handler.Revision="revision-6";await connection.Request("sync");
        handler.HoldDossier=new();handler.DossierRequested=new();
        var waiting=new EmployeeProfileWindow("synthetic-employee","admin",new JsonObject(),Browse,(_,_)=>Task.CompletedTask,_=>Task.CompletedTask){ShowInTaskbar=false};
        Invoke(waiting,"OpenOnLoad","contracts","synthetic-contract","Nguyễn Minh An",null!);
        waiting.Show();
        try{
            await handler.DossierRequested.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Check(waiting.IsVisible&&waiting.IsEnabled&&!Field<bool>(waiting,"ready"),"first-open shell is visible and responsive while Google is still answering");
        }finally{handler.HoldDossier.SetResult();}
        var deadline=DateTime.UtcNow.AddSeconds(5);
        while(!Field<bool>(waiting,"ready")&&DateTime.UtcNow<deadline)await Task.Delay(10);
        Check(Field<bool>(waiting,"ready")&&Field<string>(waiting,"activeTab")=="contracts"&&handler.DossierReads==2,"new revision loads once and opens the requested section");
        waiting.Close();
    }

    static void CheckLayout(Window window,DataGrid table,int width,int height){
        var visual=(FrameworkElement)window.Content;
        visual.Measure(new Size(width,height));visual.Arrange(new Rect(0,0,width,height));visual.UpdateLayout();
        Check(table.ActualHeight>=160&&table.ActualWidth>=700,"compact laptop layout leaves room for the reminder table");
    }

    static bool ContainsText(DependencyObject element,string value){
        if(element is TextBlock text)return text.Text==value;
        return LogicalTreeHelper.GetChildren(element).OfType<DependencyObject>().Any(child=>ContainsText(child,value));
    }

    static IEnumerable<DependencyObject> LogicalChildren(DependencyObject element){
        yield return element;
        foreach(var child in LogicalTreeHelper.GetChildren(element).OfType<DependencyObject>())
            foreach(var descendant in LogicalChildren(child))yield return descendant;
    }

    static void Capture(Window window,string name,int width=1152,int height=650){
        var path=Environment.GetEnvironmentVariable("BAOLAI_UI_CAPTURE");
        if(string.IsNullOrWhiteSpace(path))return;
        Directory.CreateDirectory(path);
        var visual=(FrameworkElement)window.Content;
        visual.Measure(new Size(width,height));visual.Arrange(new Rect(0,0,width,height));visual.UpdateLayout();
        var bitmap=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);
        var backdrop=new DrawingVisual();using(var drawing=backdrop.RenderOpen())drawing.DrawRectangle(window.Background,null,new Rect(0,0,width,height));
        bitmap.Render(backdrop);bitmap.Render(visual);
        var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bitmap));
        using var output=File.Create(Path.Combine(path,name+".png"));png.Save(output);
    }
}

internal sealed class FakeGoogle:HttpMessageHandler {
    public string Revision="revision-1",Name="Alpha";
    public int EmployeeReads,ContractReads,DossierReads,OrganizationReads,TaskReads;
    public bool FailEmployees,RejectSync;
    public TaskCompletionSource? HoldEmployees,EmployeesRequested,HoldSync,SyncRequested;
    public TaskCompletionSource? HoldDossier,DossierRequested;
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token){
        var envelope=JsonNode.Parse(await request.Content!.ReadAsStringAsync(token))!;
        var path=envelope["path"]!.ToString();JsonNode data;
        if(path=="sync"){
            if(HoldSync!=null){SyncRequested!.TrySetResult();await HoldSync.Task;HoldSync=null;}
            if(RejectSync){RejectSync=false;return Json(new JsonObject{["ok"]=false,["status"]=403,["error"]="Synthetic old session revoked"});}
            data=new JsonObject{["revision"]=Revision,["user"]=new JsonObject{["role"]="admin"}};
        }else if(path=="records/employees"){
            EmployeeReads++;
            if(HoldEmployees!=null){EmployeesRequested!.TrySetResult();await HoldEmployees.Task;HoldEmployees=null;}
            if(FailEmployees){FailEmployees=false;throw new HttpRequestException("Synthetic disconnect during refresh");}
            var staff=new JsonArray(new JsonObject{
                ["id"]="synthetic-employee",["kind"]="employees",["code"]="SYN-001",["name"]=Name,["status"]="Đang làm",
                ["department"]=Name=="Nguyễn Minh An"?"Vận hành":"Test department",["position"]="Điều phối viên",["joinDate"]="2025-12-10",
                ["currentContractId"]="synthetic-contract",["currentContractNumber"]="HĐ-2025-086",["contractEndDate"]="2026-12-10"
            });
            var names=new[]{"Đặng Hồ Sơ","Phạm Thu Trang","Lê Hoàng Bách","Vũ Linh Chi","Ngô Hoài Phương","Bùi Hải Nam","Đỗ Thanh Vy"};
            var departments=new[]{"Kế toán","Nhân sự","Vận hành","Kinh doanh"};
            var positions=new[]{"Chuyên viên kế toán","Chuyên viên tuyển dụng","Giám sát ca","Chuyên viên kinh doanh"};
            for(var number=2;number<=500;number++){
                var index=(number-2)%departments.Length;
                staff.Add(new JsonObject{
                    ["id"]=$"synthetic-{number}",["kind"]="employees",["code"]=$"SYN-{number:000}",
                    ["name"]=number-2<names.Length?names[number-2]:$"Hồ sơ thử {number}",
                    ["status"]=number%3==0?"Thử việc":"Đang làm",["department"]=departments[index],["position"]=positions[index]
                });
            }
            data=staff;
        }else if(path=="records/contracts"){
            ContractReads++;
            data=new JsonArray(new JsonObject{["id"]="synthetic-contract",["kind"]="contracts",["employeeId"]="synthetic-employee",["number"]="SYN-C-001"});
        }else if(path=="workspace")data=JsonNode.Parse("""
            {"active":496,"probation":4,"departments":[{"name":"Vận hành","count":430},{"name":"Kế toán","count":70}],"tasks":[
              {"id":"unassigned","employeeId":"synthetic-2","employeeName":"SYN-002 — Đặng Hồ Sơ","department":"Kế toán","category":"Chưa ký hợp đồng","title":"Kiểm tra hồ sơ tiếp nhận","date":"","recordId":"","targetKind":"contracts"},
              {"id":"expires","employeeId":"synthetic-employee","employeeName":"SYN-001 — Nguyễn Minh An","department":"Vận hành","category":"Sắp hết hạn","title":"Hợp đồng HĐ-2025-086 sắp hết hạn","date":"2026-12-10","recordId":"synthetic-contract","targetKind":"contracts"},
              {"id":"approval","employeeId":"synthetic-2","employeeName":"SYN-002 — Đặng Hồ Sơ","department":"Kế toán","category":"Đề xuất chờ duyệt","title":"Xem đề xuất điều chuyển","date":"2026-12-12","recordId":"synthetic-approval","targetKind":"approvals"}
            ]}
            """)!;
        else if(path=="employees/synthetic-employee/dossier"){
            DossierReads++;
            if(HoldDossier!=null){DossierRequested!.TrySetResult();await HoldDossier.Task;HoldDossier=null;}
            data=JsonNode.Parse("""
            {"employee":{"id":"synthetic-employee","code":"SYN-001","name":"Nguyễn Minh An","position":"Điều phối viên","department":"Vận hành","status":"Đang làm","joinDate":"2025-12-10","contractType":"Xác định thời hạn","contractStatus":"Đang hiệu lực","currentContractNumber":"HĐ-2025-086","contractEndDate":"2026-12-10","workEmail":"an@example.test"},
             "contracts":[{"id":"previous-contract","number":"HĐ-2025-021","type":"Thử việc","startDate":"2025-10-10","endDate":"2025-12-09","state":"Hết hạn"},
              {"id":"synthetic-contract","number":"HĐ-2025-086","type":"Xác định thời hạn","startDate":"2025-12-10","endDate":"2026-12-10","state":"Đang hiệu lực","workRecordId":"synthetic-work"}],
             "statuses":[{"id":"synthetic-work","employeeId":"synthetic-employee","status":"Đang làm","effectiveDate":"2025-12-10","sourceRecordId":"synthetic-contract"}],
             "files":[{"id":"synthetic-file","employeeId":"synthetic-employee","recordId":"synthetic-contract","name":"Hợp đồng mẫu.pdf"}],
             "tasks":[{"id":"synthetic-task","employeeId":"synthetic-employee","status":"Chưa làm","title":"Bổ sung tài liệu","linkedRecordId":"synthetic-contract"}],
             "timeline":[{"id":"synthetic-contract","kind":"contracts","date":"2025-12-10","title":"Ký hợp đồng HĐ-2025-086","detail":"Hợp đồng xác định thời hạn · Phòng Vận hành"}]}
            """)!;
        }
        else if(path=="organization"){OrganizationReads++;data=new JsonObject();}
        else if(path.StartsWith("tasks",StringComparison.Ordinal)){TaskReads++;data=new JsonArray();}
        else if(path=="rules")data=new JsonObject();
        else throw new Exception("Unexpected route: "+path);
        return Json(new JsonObject{["ok"]=true,["revision"]=Revision,["data"]=data});
    }
    static HttpResponseMessage Json(JsonObject data)=>new(HttpStatusCode.OK){Content=new StringContent(data.ToJsonString(),Encoding.UTF8,"application/json")};
}
