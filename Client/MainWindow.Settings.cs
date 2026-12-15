using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace BaoLai.Client;

public partial class MainWindow {
    ClientPreferences preferences=new();
    StorageMode storageMode=StorageMode.Google;
    OfflineHost? offlineHost;
    Border shellBrand=new();
    bool googleMode=>storageMode==StorageMode.Google;
    bool offlineMode=>storageMode==StorageMode.Local;
    string ConfigFolder=>Path.GetDirectoryName(Path.GetFullPath(configPath))!;
    string PreferencesPath=>Path.Combine(ConfigFolder,"preferences.json");
    string OfflineRoot=>Path.Combine(ConfigFolder,"Offline");
    HttpClient DataHttp=>offlineMode?(offlineHost?.Client??throw new InvalidOperationException("Kho ngoại tuyến chưa mở.")):http;
    string DataAddress=>offlineMode?(offlineHost?.Address??throw new InvalidOperationException("Kho ngoại tuyến chưa mở.")):url;

    void ReadConfiguration(){
        preferences=ClientPreferences.Load(PreferencesPath);
        var config=ReadConnection();
        storageMode=preferences.Mode??(config["mode"]?.ToString()=="legacy"||(config["mode"]==null&&config["server"]!=null)
            ?StorageMode.Legacy:StorageMode.Google);
        if(!Enum.IsDefined(storageMode))storageMode=StorageMode.Google;
        url=config["server"]?.ToString()??url;
        googleEndpoint=config["googleEndpoint"]?.ToString()??"";
        googleClientId=config["googleClientId"]?.ToString()??"";
        if(config["googleSecret"]?.ToString() is { Length:>0 } encrypted){
            try{googleClientSecret=GoogleConnection.Unprotect(encrypted);}
            catch(Exception error) when(error is FormatException or System.Security.Cryptography.CryptographicException){}
        }
        ApplyBranding();
    }

    JsonObject ReadConnection(){
        try{return File.Exists(configPath)?JsonNode.Parse(File.ReadAllText(configPath))?.AsObject()??new():new();}
        catch(Exception error) when(error is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidOperationException){return new();}
    }

    void SaveConnection(Action<JsonObject> update){
        var config=ReadConnection();update(config);
        ClientPreferences.WriteFile(configPath,Encoding.UTF8.GetBytes(config.ToJsonString()));
    }

    void ApplyBranding(){
        Ui.AppName=preferences.AppName;
        GoogleConnection.AppName=preferences.AppName;
        Title=preferences.AppName+" "+typeof(MainWindow).Assembly.GetName().Version?.ToString(3);
        var resolvedIcon=(ImageSource?)ClientPreferences.LogoImage(preferences.Logo)??ClientPreferences.DefaultIcon();
        Ui.AppLogoBytes=preferences.Logo;
        Ui.AppIcon=resolvedIcon;
        Icon=resolvedIcon;
        shellBrand.Child=BrandLine(preferences,28,14,Ui.Ink);
        if(kind.Length>0)breadcrumb.Text=preferences.AppName+"  /  "+(kind=="dashboard"?"Tổng quan điều hành":Schema.Names.GetValueOrDefault(kind,kind));
        aiWindow?.UpdateAppName(preferences.AppName);
    }

    static DockPanel BrandLine(ClientPreferences value,double logoSize,double fontSize,string color){
        var line=new DockPanel();
        var custom=ClientPreferences.LogoImage(value.Logo);
        var image=(ImageSource?)custom??ClientPreferences.DefaultIcon();
        var mark=new Border{
            Width=logoSize,Height=logoSize,CornerRadius=new CornerRadius(8),Margin=new Thickness(0,0,9,0),
            Background=custom!=null?Ui.Brush("#FFFFFF"):image!=null?Brushes.Transparent:(Brush)Ui.Gradient("#2563EB","#0EA5E9",135),
            Padding=custom!=null?new Thickness(3):new Thickness(0)
        };
        if(image!=null){
            var img=new Image{Source=image,Stretch=Stretch.Uniform};
            RenderOptions.SetBitmapScalingMode(img,BitmapScalingMode.HighQuality);
            mark.Child=img;
        }else{
            var initial=Ui.Text(System.Globalization.StringInfo.GetNextTextElement(value.AppName),logoSize*.52,"#FFFFFF",true);
            initial.HorizontalAlignment=HorizontalAlignment.Center;
            mark.Child=initial;
        }
        DockPanel.SetDock(mark,Dock.Left);line.Children.Add(mark);
        var label=Ui.Text(value.AppName,fontSize,color,true);
        label.TextTrimming=TextTrimming.CharacterEllipsis;label.ToolTip=value.AppName;
        line.Children.Add(label);
        return line;
    }

    static string ModeName(StorageMode mode)=>mode switch{
        StorageMode.Google=>"Trực tuyến · Google",
        StorageMode.Local=>"Ngoại tuyến · Máy này",
        _=>"Kết nối máy chủ cũ"
    };

    void AddLoginActions(Panel panel){
        var actions=new WrapPanel{Margin=new Thickness(0,8,0,0)};
        actions.Children.Add(Button(googleMode?"Dùng ngoại tuyến":"Dùng Google",async()=>await Guard(()=>SelectStorage(googleMode?StorageMode.Local:StorageMode.Google))));
        actions.Children.Add(Button("Cài đặt",async()=>await Guard(OpenSettings)));
        actions.Children.Add(Button("Cài ứng dụng vào máy này",()=>{try{InstallClient();}catch(Exception error){MessageBox.Show(this,error.Message,"Cài ứng dụng");}}));
        panel.Children.Add(actions);
    }

    async Task OpenSettings(){
        var dialog=new Window{
            Owner=this,Title="Cài đặt",Style=(Style)Application.Current.FindResource(typeof(Window)),
            Width=565,SizeToContent=SizeToContent.Height,MaxHeight=SystemParameters.WorkArea.Height,
            ResizeMode=ResizeMode.NoResize,ShowInTaskbar=false,WindowStartupLocation=WindowStartupLocation.CenterOwner,Icon=Icon
        };
        var body=new StackPanel{Margin=new Thickness(22)};
        dialog.Content=new ScrollViewer{Content=body,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        body.Children.Add(Ui.Text("Cài đặt hệ thống",22,Ui.Ink,true));
        var intro=Ui.Text("Tên hiển thị, logo công ty và chế độ lưu trữ được lưu riêng cho tài khoản Windows này.",12,Ui.Muted);
        intro.TextWrapping=TextWrapping.Wrap;intro.Margin=new Thickness(0,4,0,14);body.Children.Add(intro);

        var appearance=new StackPanel();
        body.Children.Add(Ui.Card(appearance,new Thickness(16)));
        appearance.Children.Add(Ui.Text("Thương hiệu & Logo",14,Ui.Ink,true));
        var name=new TextBox{Text=preferences.AppName,MaxLength=48,ToolTip="Tên hiển thị của phần mềm"};
        System.Windows.Automation.AutomationProperties.SetName(name,"Tên phần mềm");
        appearance.Children.Add(name);
        var preview=new Border{Background=Ui.Brush("#EBF3FF"),BorderBrush=Ui.Brush("#BFDBFE"),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(9),Padding=new Thickness(12,10,12,10)};
        appearance.Children.Add(preview);
        var logo=preferences.Logo;
        string EditedName()=>name.Text.Trim() is {Length:>0} typed?typed:ClientPreferences.DefaultName;
        void PreviewBrand()=>preview.Child=BrandLine(new(EditedName(),logo),34,15,Ui.Ink);
        name.TextChanged+=(_,_)=>PreviewBrand();
        PreviewBrand();
        var logoActions=new WrapPanel{Margin=new Thickness(0,10,0,-4)};
        appearance.Children.Add(logoActions);
        var error=Ui.Text("",12,"#DC2626");
        error.TextWrapping=TextWrapping.Wrap;
        logoActions.Children.Add(Button("Chọn logo…",()=>{
            var picker=new OpenFileDialog{Filter="Ảnh logo (*.png;*.jpg;*.jpeg)|*.png;*.jpg;*.jpeg",CheckFileExists=true};
            if(picker.ShowDialog(dialog)!=true)return;
            try{logo=ClientPreferences.ReadLogo(picker.FileName);PreviewBrand();error.Text="";}
            catch(Exception issue){error.Text=issue.Message;}
        }));
        logoActions.Children.Add(Button("Dùng mặc định",()=>{logo=null;name.Text=ClientPreferences.DefaultName;PreviewBrand();error.Text="";}));

        var data=new StackPanel();
        var dataCard=Ui.Card(data,new Thickness(14));dataCard.Margin=new Thickness(0,10,0,0);
        body.Children.Add(dataCard);
        data.Children.Add(Ui.Text("Kho dữ liệu",14,Ui.Ink,true));
        var selected=storageMode;
        AddOption(StorageMode.Google,"Đồng bộ hồ sơ qua Google Sheets và tài liệu qua Drive.");
        AddOption(StorageMode.Local,"Lưu hồ sơ và tài liệu trên máy này. Lần đầu tạo tài khoản riêng.");
        if(storageMode==StorageMode.Legacy)AddOption(StorageMode.Legacy,"Dùng cơ sở dữ liệu của máy chủ Demo Quản lý nhân sự 2.2.");
        var note=Ui.Text("Hai kho Google và ngoại tuyến lưu dữ liệu riêng. Khi đổi kho, ứng dụng mở màn hình đăng nhập tương ứng.",11,Ui.Muted);
        note.TextWrapping=TextWrapping.Wrap;note.Margin=new Thickness(0,9,0,0);data.Children.Add(note);
        body.Children.Add(error);
        var actions=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,12,0,-8)};
        body.Children.Add(actions);
        actions.Children.Add(new Button{Content="Hủy",IsCancel=true});
        var save=Button("Lưu cài đặt",()=>{
            if(EditedName().Any(char.IsControl)){error.Text="Tên phần mềm chỉ được nhập trên một dòng.";return;}
            var updated=new ClientPreferences(EditedName(),logo,selected);
            try{updated.Save(PreferencesPath);preferences=updated;dialog.DialogResult=true;}
            catch(Exception issue){error.Text="Chưa lưu được cài đặt. "+issue.Message;}
        },true);
        save.IsDefault=true;actions.Children.Add(save);
        if(dialog.ShowDialog()!=true)return;
        ApplyBranding();
        if(selected!=storageMode)await SwitchStorage(selected);
        else if(role.Length==0)ShowLogin();

        void AddOption(StorageMode mode,string details){
            var option=new RadioButton{
                Content=Ui.Text(ModeName(mode),13,Ui.Ink,true),IsChecked=storageMode==mode,
                GroupName="DataMode",Margin=new Thickness(0,9,0,0)
            };
            option.Checked+=(_,_)=>selected=mode;
            data.Children.Add(option);
            var caption=Ui.Text(details,12,Ui.Muted);
            caption.TextWrapping=TextWrapping.Wrap;caption.Margin=new Thickness(19,2,0,0);data.Children.Add(caption);
        }
    }

    async Task SwitchStorage(StorageMode mode){
        DetachGoogle();
        http.DefaultRequestHeaders.Authorization=null;
        var local=offlineHost;offlineHost=null;
        storageMode=mode;
        ShowLogin();
        if(local!=null)await local.DisposeAsync();
        if(googleMode)_=ResumeGoogleSession();
    }

    async Task SelectStorage(StorageMode mode){
        var updated=preferences with{Mode=mode};
        updated.Save(PreferencesPath);preferences=updated;
        await SwitchStorage(mode);
    }

    void ShowOfflineLogin(){
        var (panel,_,user,pass)=LoginView();
        var hasLocalData=File.Exists(Path.Combine(OfflineRoot,"hr.db"));
        var info=Ui.Text(hasLocalData
            ?"Đăng nhập bằng tài khoản ngoại tuyến đã tạo trên máy này. Nếu quên mật khẩu hoặc muốn bắt đầu lại từ đầu, chọn Đặt lại dữ liệu ngoại tuyến bên dưới."
            :"Máy này chưa có dữ liệu ngoại tuyến. Nhập tên đăng nhập (từ 3 ký tự) và mật khẩu (từ 10 ký tự) bất kỳ để tạo tài khoản quản trị đầu tiên.",12,Ui.Muted);
        info.TextWrapping=TextWrapping.Wrap;info.Margin=new Thickness(0,0,0,12);panel.Children.Add(info);
        var signIn=Button(hasLocalData?"Đăng nhập":"Tạo tài khoản quản trị & Bắt đầu",async()=>await Guard(()=>LoginOffline(user.Text,pass.Password)),true);
        signIn.IsDefault=true;panel.Children.Add(signIn);
        if(hasLocalData){
            panel.Children.Add(Button("Đặt lại dữ liệu ngoại tuyến (làm mới từ đầu)",async()=>await Guard(ResetOfflineWorkspace)));
        }
        AddLoginActions(panel);
    }

    async Task ResetOfflineWorkspace(){
        var confirm=MessageBox.Show(this,
            "Thao tác này sẽ chuyển kho dữ liệu ngoại tuyến hiện tại sang thư mục dự phòng và đưa ứng dụng về trạng thái mới tinh để bạn tạo tài khoản quản trị mới.\n\nBạn có chắc chắn muốn đặt lại?",
            "Đặt lại dữ liệu ngoại tuyến",MessageBoxButton.YesNo,MessageBoxImage.Warning);
        if(confirm!=MessageBoxResult.Yes)return;

        var local=offlineHost;offlineHost=null;
        if(local!=null)await local.DisposeAsync();
        if(Directory.Exists(OfflineRoot)){
            var archive=Path.Combine(ConfigFolder,"Offline-cu-"+DateTime.Now.ToString("yyyyMMdd-HHmmss"));
            Directory.Move(OfflineRoot,archive);
            MessageBox.Show(this,
                $"Đã đặt lại kho ngoại tuyến thành công.\nDữ liệu cũ được giữ dự phòng tại:\n{archive}\n\nBây giờ bạn có thể tạo tài khoản quản trị mới.",
                "Đã đặt lại dữ liệu",MessageBoxButton.OK,MessageBoxImage.Information);
        }
        ShowLogin();
    }

    async Task LoginOffline(string account,string password){
        if(account.Trim().Length==0||password.Length==0)throw new InvalidOperationException("Nhập tên đăng nhập và mật khẩu.");
        offlineHost??=await OfflineHost.Start(OfflineRoot);
        var health=await Api("health");
        await AuthenticateLocal(account,password,health);
        await OpenWorkspace();
    }

    async Task AuthenticateLocal(string account,string password,JsonNode health){
        var credentials=new JsonObject{["username"]=account.Trim(),["password"]=password};
        if(health["needsSetup"]?.GetValue<bool>()==true)await Api("setup",HttpMethod.Post,credentials);
        var login=await Api("login",HttpMethod.Post,credentials);
        role=login["role"]!.ToString();username=login["username"]!.ToString();
        DataHttp.DefaultRequestHeaders.Authorization=new("Bearer",login["token"]!.ToString());
    }

    async Task OpenWorkspace(){
        rules=(await BrowseApi("rules")).AsObject();
        ShowShell();
        try{await Load("dashboard");}
        catch{ShowLogin();throw;}
    }
}
