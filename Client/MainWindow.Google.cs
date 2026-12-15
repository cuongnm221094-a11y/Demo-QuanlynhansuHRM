using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Win32;

namespace BaoLai.Client;
public partial class MainWindow {
    GoogleConnection? google;
    GoogleConnection? connectingGoogle;
    StackPanel googleLoginFields=new();
    bool syncBusy,cloudSignedIn;
    Task syncCheck=Task.CompletedTask;
    string googleEndpoint="",googleClientId="",googleClientSecret="",syncedRevision="";
    Window? syncedWindow;
    readonly DispatcherTimer syncTimer=new(){Interval=TimeSpan.FromSeconds(15)};
    TextBlock connectionStatus=new();
    void InitializeGoogle(){
        syncTimer.Tick+=(_,_)=>{if(syncCheck.IsCompleted)syncCheck=CheckGoogleUpdates();};
        Closed+=(_,_)=>{
            DetachGoogle();
            http.Dispose();
            if(offlineHost is { } local){
                offlineHost=null;
                Task.Run(async ()=>await local.DisposeAsync()).GetAwaiter().GetResult();
            }
        };
        Loaded+=async(_,_)=>await ResumeGoogleSession();
    }
    async Task ResumeGoogleSession(){
        if(!googleMode||googleEndpoint==""||googleClientId=="")return;
        var fields=googleLoginFields;
        fields.IsEnabled=false;
        try{await ConnectGoogle(false);}
        catch{if(googleMode&&!cloudSignedIn&&googleLoginFields==fields)ShowLogin();}
        finally{fields.IsEnabled=true;}
    }
    void DetachGoogle(){
        syncTimer.Stop();cloudSignedIn=false;
        if(google is not { } connection)return;
        google=null;
        if(connectingGoogle==connection)return;
        if(syncCheck.IsCompleted)connection.Dispose();
        else _=DisposeAfterPoll(connection,syncCheck);

        static async Task DisposeAfterPoll(GoogleConnection connection,Task pending){
            try{await pending.ConfigureAwait(false);}
            finally{connection.Dispose();}
        }
    }
    void SaveGoogleConfiguration()=>SaveConnection(config=>{
        config["mode"]="google";config["googleEndpoint"]=googleEndpoint;
        config["googleClientId"]=googleClientId;config["googleSecret"]=GoogleConnection.Protect(googleClientSecret);
    });
    void ShowLogin(){
        syncTimer.Stop();cloudSignedIn=false;pageLoadSequence++;
        aiWindow?.Close();aiWindow=null;latestDashboard=null;latestAlerts=[];if(notificationPopup!=null)notificationPopup.IsOpen=false;
        dashDeptMode="headcount";dashDonutMode="status";dashPeopleMode="birthdays";
        role=username="";rows=[];employees=[];rules=new();syncedWindow=null;pageViews.Clear();
        if(offlineHost!=null)offlineHost.Client.DefaultRequestHeaders.Authorization=null;
        if(googleMode)ShowGoogleLogin();
        else if(offlineMode)ShowOfflineLogin();
        else ShowLegacyLogin();
    }
    void ShowGoogleLogin(){
        CreateLoginShell(
            "Đồng bộ trực tuyến\ntrên Google Workspace",
            "Dữ liệu lưu an toàn trên Google Sheets & Google Drive của chính doanh nghiệp bạn — nhiều máy cùng nhập liệu, phân quyền theo Gmail.",
            out var panel);
        var title=Ui.Text("Đăng nhập trực tuyến",24,Ui.Ink,true);title.Margin=new Thickness(0,0,0,6);panel.Children.Add(title);
        var lead=Ui.Text("Nhập đường dẫn Apps Script (/exec) và tệp JSON OAuth Desktop của công ty để kết nối.",12.5,Ui.Muted);lead.TextWrapping=TextWrapping.Wrap;lead.Margin=new Thickness(0,0,0,16);panel.Children.Add(lead);
        googleLoginFields=new StackPanel();panel.Children.Add(googleLoginFields);
        googleLoginFields.Children.Add(Ui.Text("Địa chỉ kết nối Google (/exec)",12,"#334155",true));var address=new TextBox{Text=googleEndpoint,ToolTip="Địa chỉ Apps Script /exec từ bộ thiết lập"};googleLoginFields.Children.Add(address);
        var statusChip=Ui.DotBadge(googleClientId==""?"Chưa nhập tệp cấu hình OAuth":"Đã sẵn sàng cấu hình OAuth Google",googleClientId==""?"#B45309":"#047857",googleClientId==""?"#FFFBEB":"#ECFDF5");
        statusChip.Margin=new Thickness(0,2,0,12);googleLoginFields.Children.Add(statusChip);
        var configStatus=(TextBlock)((StackPanel)statusChip.Child).Children[1];
        googleLoginFields.Children.Add(Button("Nhập file cấu hình đăng nhập Google…",()=>{try{var picker=new OpenFileDialog{Filter="Cấu hình Google|*.json"};if(picker.ShowDialog()!=true)return;var data=JsonNode.Parse(File.ReadAllText(picker.FileName));var installed=data?["installed"]??throw new Exception("Chọn file cấu hình OAuth loại Desktop app trong hướng dẫn.");var id=installed["client_id"]?.ToString()??"";if(!id.EndsWith(".apps.googleusercontent.com"))throw new Exception("Cấu hình Google không hợp lệ.");googleClientId=id;googleClientSecret=installed["client_secret"]?.ToString()??"";configStatus.Text="Đã nhập cấu hình Google. Sẵn sàng kết nối.";configStatus.Foreground=Ui.Brush("#047857");statusChip.Background=Ui.Brush("#ECFDF5");}catch(Exception e){MessageBox.Show(e.Message,"Cấu hình Google");}}));
        var signInBtn=Button("Đăng nhập bằng Google",async()=>await Guard(async()=>{googleEndpoint=address.Text.Trim();await ConnectGoogle(true);}),true);
        signInBtn.Margin=new Thickness(0,4,0,8);googleLoginFields.Children.Add(signInBtn);
        if(googleEndpoint.Length>0||googleClientId.Length>0||Directory.Exists(ConfigFolder)&&Directory.GetFiles(ConfigFolder,"google-*.session").Length>0){
            googleLoginFields.Children.Add(Button("Xóa cấu hình Google đã lưu",()=>ClearSavedGoogleConfiguration()));
        }
        panel.Children.Add(Button("Hướng dẫn thiết lập Google lần đầu",()=>{var file=Path.Combine(AppContext.BaseDirectory,"THIET-LAP-GOOGLE.html");if(File.Exists(file))System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(file){UseShellExecute=true});else MessageBox.Show("Mở THIET-LAP-GOOGLE.html trong bộ phát hành. Quản trị viên tạo không gian Google một lần rồi gửi cùng địa chỉ kết nối cho các máy.");}));
        AddLoginActions(panel);
        var note=Ui.Text("Chỉ tài khoản được quản trị viên cấp quyền mới đăng nhập được. Khi mất mạng, dữ liệu đang xem được giữ nguyên; việc lưu cần kết nối Google.",11,Ui.Muted);note.TextWrapping=TextWrapping.Wrap;note.Margin=new Thickness(0,10,0,8);panel.Children.Add(note);
        panel.Children.Add(Button("Mở kết nối máy chủ cũ (2.2)",async()=>await Guard(()=>SelectStorage(StorageMode.Legacy))));
    }
    void ClearSavedGoogleConfiguration(){
        if(MessageBox.Show(this,
            "Xóa địa chỉ kết nối, tệp OAuth và phiên đăng nhập Google đã lưu trên máy này?\n\nDữ liệu trên Google Sheets/Drive của bạn sẽ không bị ảnh hưởng.",
            "Xóa cấu hình Google",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return;
        google?.SignOut();
        DetachGoogle();
        googleEndpoint="";googleClientId="";googleClientSecret="";syncedRevision="";
        SaveConnection(config=>{
            config.Remove("googleEndpoint");config.Remove("googleClientId");config.Remove("googleSecret");
            if(config["mode"]?.ToString()=="google")config.Remove("mode");
        });
        if(Directory.Exists(ConfigFolder)){
            foreach(var session in Directory.GetFiles(ConfigFolder,"google-*.session")){
                try{File.Delete(session);}catch{}
            }
        }
        ShowLogin();
    }
    async Task ConnectGoogle(bool interactive){
        DetachGoogle();
        var connection=new GoogleConnection(googleEndpoint,googleClientId,googleClientSecret,ConfigFolder);
        google=connectingGoogle=connection;
        try{
            await connection.SignIn(interactive);
            if(google!=connection)return;
            var health=await connection.Request("health");
            if(google!=connection)return;
            if(health["needsSetup"]?.GetValue<bool>()==true)throw new Exception("Không gian Google chưa được thiết lập. Quản trị viên cần hoàn tất bước tạo dữ liệu trong hướng dẫn.");
            if(!Version.TryParse(health["version"]?.ToString(),out var version)||version<new Version(3,0,0))throw new Exception("Cần triển khai dịch vụ Google bản 3.0 đi kèm bộ phần mềm.");
            var login=await connection.Request("login",HttpMethod.Post);
            if(google!=connection)return;
            // A concurrent change during the initial read must still be detected by polling.
            var revision=connection.Revision;
            var latestRules=(await connection.Browse("rules")).AsObject();
            if(google!=connection)return;
            var data=await ReadPage("dashboard",connection);
            if(google!=connection)return;
            SaveGoogleConfiguration();
            role=login["role"]!.ToString();username=login["username"]!.ToString();rules=latestRules;
            ShowShell();RenderPage("dashboard",data);
            syncedRevision=revision;syncedWindow=null;cloudSignedIn=true;
            SetCloudStatus("Đã đồng bộ Google · "+DateTime.Now.ToString("HH:mm:ss"));syncTimer.Start();
        }catch(Exception) when(google!=connection){
            // The user switched storage while Google was responding.
        }finally{
            if(connectingGoogle==connection)connectingGoogle=null;
            if(google!=connection)connection.Dispose();
        }
    }
    void SetCloudStatus(string text,bool problem=false){connectionStatus.Text="●  "+text;connectionStatus.Foreground=Ui.Brush(problem?"#A86B12":"#087A5A");connectionStatus.ToolTip=googleMode?"Tự kiểm tra thay đổi mỗi 15 giây. Tài liệu Drive được tải khi mở hoặc lưu xuống máy.":url;}
    async Task CheckGoogleUpdates(){
        if(!cloudSignedIn||google==null||syncBusy)return;syncBusy=true;var connection=google;
        try{
            var sync=await connection.Request("sync");var revision=sync["revision"]?.ToString()??connection.Revision;
            if(!cloudSignedIn||google!=connection)return;
            if(sync["user"]?["role"]?.ToString() is string newRole&&newRole!=role)throw new GoogleApiException("Quyền truy cập đã thay đổi. Đăng nhập lại để cập nhật.",403);
            var windows=VisibleDialogs(this).ToArray();
            var top=windows.LastOrDefault();
            if(revision!=syncedRevision||syncedWindow!=top){
                if(windows.Any(w=>w is not(EmployeeProfileWindow or OrganizationWindow or ApprovalWindow or TaskBoardWindow))){SetCloudStatus("Có cập nhật mới · giữ nguyên biểu mẫu đang nhập");return;}
                if(top is {IsEnabled:false})return;
                if(top is ApprovalWindow approval&&!approval.CanAutoRefresh){SetCloudStatus("Có cập nhật mới · giữ nguyên ý kiến đang nhập");return;}
                if(top is OrganizationWindow organization&&!organization.CanAutoRefresh){SetCloudStatus("Có cập nhật mới · chờ hoàn tất thao tác");return;}
                if(top is EmployeeProfileWindow profile){
                    if(!await profile.RefreshInBackground())return;
                }else if(top!=null){
                    top.IsEnabled=false;
                    try{switch(top){case OrganizationWindow o:await o.Reload();break;case ApprovalWindow a:await a.Reload();break;case TaskBoardWindow t:await t.Reload();break;}}
                    finally{top.IsEnabled=true;}
                }
                else if(!await RefreshCloudPage(connection))return;
                if(!cloudSignedIn||google!=connection)return;
                syncedRevision=revision;
                syncedWindow=top;
            }
            SetCloudStatus("Đã đồng bộ Google · "+DateTime.Now.ToString("HH:mm:ss"));
        }catch(GoogleApiException e)when(e.Status is 401 or 403){if(!cloudSignedIn||google!=connection)return;cloudSignedIn=false;syncTimer.Stop();foreach(Window window in OwnedWindows.Cast<Window>().ToArray())window.Close();rows.Clear();employees.Clear();rules=new();connection.SignOut();ShowLogin();MessageBox.Show(e.Message,"Đăng nhập Google");}
        catch(Exception){if(cloudSignedIn&&google==connection)SetCloudStatus("Chưa đồng bộ · kiểm tra mạng hoặc đăng nhập lại",true);}finally{syncBusy=false;}
    }
    static IEnumerable<Window> VisibleDialogs(Window owner){
        foreach(Window dialog in owner.OwnedWindows){
            if(!dialog.IsVisible)continue;
            yield return dialog;
            foreach(var child in VisibleDialogs(dialog))yield return child;
        }
    }
    async Task<bool> RefreshCloudPage(GoogleConnection connection){
        if(!IsEnabled)return false;
        var sequence=pageLoadSequence;
        var page=kind;
        var latestRules=(await connection.Browse("rules")).AsObject();
        if(!CanApply())return false;
        var data=await ReadPage(page,connection);
        if(!CanApply())return false;
        rules=latestRules;
        RenderPage(page,data,preserveFilters:true);
        return true;

        bool CanApply()=>cloudSignedIn&&google==connection&&pageLoadSequence==sequence&&IsEnabled&&!VisibleDialogs(this).Any();
    }
    async Task UploadFile(string employeeId,string recordId,string filePath){
        if(googleMode){var info=new FileInfo(filePath);if(info.Length>20*1024*1024)throw new Exception("Tài liệu tối đa 20 MB.");await Api("files",HttpMethod.Post,new JsonObject{["employeeId"]=employeeId,["recordId"]=recordId,["name"]=Path.GetFileName(filePath),["base64"]=Convert.ToBase64String(await File.ReadAllBytesAsync(filePath))});return;}
        using var multi=new MultipartFormDataContent();multi.Add(new StringContent(employeeId),"employeeId");multi.Add(new StringContent(recordId),"recordId");multi.Add(new ByteArrayContent(await File.ReadAllBytesAsync(filePath)),"file",Path.GetFileName(filePath));using var response=await DataHttp.PostAsync(DataAddress+"/api/files",multi);if(!response.IsSuccessStatusCode)throw new Exception(await response.Content.ReadAsStringAsync());
    }
    async Task<byte[]> FileBytes(string id){if(googleMode){var file=await Api("files/"+id);return Convert.FromBase64String(file["base64"]?.ToString()??throw new Exception("Chưa tải được tài liệu từ Drive."));}using var response=await DataHttp.GetAsync(DataAddress+"/api/files/"+id);if(!response.IsSuccessStatusCode)throw new Exception(await response.Content.ReadAsStringAsync());return await response.Content.ReadAsByteArrayAsync();}
    async Task GoogleBackup(string destination){
        var snapshot=await Api("backup");var startRevision=google!.Revision;var temp=destination+".partial";
        try{using(var stream=File.Create(temp))using(var zip=new ZipArchive(stream,ZipArchiveMode.Create)){using(var writer=new StreamWriter(zip.CreateEntry("google-snapshot.json").Open(),Encoding.UTF8))await writer.WriteAsync(snapshot.ToJsonString());
            var records=snapshot["records"] as JsonArray??new JsonArray();foreach(var item in records){var row=item?["body"] is JsonValue value?JsonNode.Parse(value.ToString()):item;if(row?["kind"]?.ToString()!="files")continue;var id=row["id"]!.ToString();var bytes=await FileBytes(id);using var target=zip.CreateEntry("files/"+id+Path.GetExtension(row["name"]?.ToString()??"")).Open();await target.WriteAsync(bytes);}}
            var revision=(await Api("sync"))["revision"]?.ToString()??google.Revision;if(revision!=startRevision)throw new Exception("Dữ liệu đã thay đổi trong lúc sao lưu. Hãy thử lại khi các máy tạm dừng nhập liệu.");File.Move(temp,destination,true);
        }catch{if(File.Exists(temp))File.Delete(temp);throw;}
    }
    async Task EditGoogleUser(JsonObject original){var form=new EditWindow("googleUsers",original,[],rules,false,async body=>{body["email"]=body["username"]?.DeepClone();await Api("users",HttpMethod.Post,body);}){Owner=this,Title="Cấp quyền tài khoản Google"};if(form.ShowDialog()==true)await Load("users");}
    async Task MigrateToGoogle(){
        if(!googleMode||role!="admin")throw new Exception("Cần đăng nhập Google bằng tài khoản quản trị.");
        var picker=new OpenFileDialog{Filter="Bản sao Demo Quản lý nhân sự 2.x|*.zip"};if(picker.ShowDialog()!=true)return;
        using var zip=ZipFile.OpenRead(picker.FileName);var entry=zip.GetEntry("snapshot.json")??throw new Exception("Không tìm thấy snapshot.json trong bản sao 2.x.");
        if(entry.Length>20*1024*1024)throw new Exception("Dữ liệu bản sao lớn hơn 20 MB. Cần chuyển theo đợt để phù hợp giới hạn Google.");
        JsonObject snapshot;using(var reader=new StreamReader(entry.Open()))snapshot=JsonNode.Parse(await reader.ReadToEndAsync())!.AsObject();
        if(snapshot["format"]?.ToString()!="1"||snapshot["records"] is not JsonArray records)throw new Exception("Bản sao không đúng định dạng 2.x.");
        var attachments=records.Select(r=>JsonNode.Parse(r!["body"]!.ToString())!.AsObject()).Where(r=>r["kind"]?.ToString()=="files").ToArray();
        foreach(var file in attachments){var stored=file["stored"]?.ToString()??"";if(stored!=Path.GetFileName(stored))throw new Exception("Tên tài liệu trong bản sao không hợp lệ.");var item=zip.GetEntry("files/"+stored)??throw new Exception("Thiếu tài liệu: "+file["name"]);if(item.Length!=long.Parse(file["size"]!.ToString())||item.Length>20*1024*1024)throw new Exception("Dung lượng tài liệu không khớp: "+file["name"]);}
        var dialog=new Window{Owner=this,Title="Chuyển dữ liệu lên Google",Icon=Ui.AppIcon,Width=640,Height=580,WindowStartupLocation=WindowStartupLocation.CenterOwner};var panel=new StackPanel{Margin=new Thickness(24)};dialog.Content=new ScrollViewer{Content=panel,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        panel.Children.Add(Ui.Text($"{records.Count} bản ghi · {attachments.Length} tài liệu",22,"#18243D",true));panel.Children.Add(Ui.Text("Chỉ chuyển vào kho Google đang trống. Bản cũ trên máy được giữ nguyên. Nhập email Google cho các tài khoản cũ để giữ quyền đối với đề xuất và công việc; để trống thì tài khoản đó bị khóa.",13,"#62718A"));
        var inputs=new Dictionary<string,TextBox>();foreach(var user in snapshot["users"]!.AsArray()){user!.AsObject().Remove("hash");panel.Children.Add(Ui.Text(user["username"]+" · "+user["role"],12,"#34415A",true));var box=new TextBox{ToolTip="Email Google hoặc để trống"};panel.Children.Add(box);inputs[user["id"]!.ToString()]=box;}
        panel.Children.Add(Button("Chuyển dữ liệu và tài liệu lên Google",()=>dialog.DialogResult=true,true));if(dialog.ShowDialog()!=true)return;
        var mapping=new JsonObject();foreach(var(id,box)in inputs)mapping[id]=box.Text.Trim();
        // Deterministic transfer ID permits continuing a partly uploaded backup.
        var hash=System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(snapshot.ToJsonString()));var batchId=new Guid(hash.AsSpan(0,16)).ToString();
        for(int i=0;i<attachments.Length;i++){var file=attachments[i];SetCloudStatus($"Đang chuyển tài liệu {i+1}/{attachments.Length}");using var source=zip.GetEntry("files/"+file["stored"])!.Open();using var buffer=new MemoryStream();await source.CopyToAsync(buffer);var bytes=buffer.ToArray();await Api("migration/file",HttpMethod.Post,new JsonObject{["batchId"]=batchId,["id"]=file["id"]?.DeepClone(),["name"]=file["name"]?.DeepClone(),["base64"]=Convert.ToBase64String(bytes),["sha256"]=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)).ToLowerInvariant()});}
        SetCloudStatus("Đang chuyển hồ sơ và các liên kết");var result=await Api("migration",HttpMethod.Post,new JsonObject{["batchId"]=batchId,["snapshot"]=snapshot.DeepClone(),["accountEmails"]=mapping});
        MessageBox.Show($"Đã chuyển {result["count"]} bản ghi và {result["files"]} tài liệu lên Google.\nĐối chiếu dữ liệu trước khi cho các máy nhập liệu tiếp.","Chuyển dữ liệu hoàn tất");await ConnectGoogle(false);
    }
}
