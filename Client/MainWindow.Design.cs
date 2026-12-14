using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Automation;
using System.Windows.Input;
using System.Data;
using WpfButton=System.Windows.Controls.Button;
using System.Text.Json.Nodes;

namespace BaoLai.Client;

public partial class MainWindow {
    readonly Dictionary<string,Button> navigation=new();
    Border analytics=new();
    TextBlock listTitle=new(),resultCount=new(),emptyLabel=new(),breadcrumb=new();
    StackPanel emptyState=new();
    Button addButton=new(),editButton=new(),importButton=new(),exportButton=new(),reportButton=new(),downloadButton=new(),convertButton=new(),offerButton=new(),d02Button=new();
    Button distributionButton=new();
    CheckBox contractColumns=new();
    bool showDistribution;
    string loadedAt="";
    System.Windows.Threading.DispatcherTimer? searchDebounce;

    (StackPanel panel,TextBox address,TextBox user,PasswordBox pass) LoginView(){
        var outer=new Grid{Margin=new Thickness(42)};Content=outer;
        var card=new Grid{MaxWidth=1040,VerticalAlignment=VerticalAlignment.Center};card.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1.05,GridUnitType.Star)});card.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});outer.Children.Add(card);
        var hero=new Border{Background=Ui.Brush("#18264C"),CornerRadius=new CornerRadius(18,0,0,18),Padding=new Thickness(40)};card.Children.Add(hero);
        var heroStack=new StackPanel{VerticalAlignment=VerticalAlignment.Center};hero.Child=heroStack;
        heroStack.Children.Add(BrandLine(preferences,38,20,"#FFFFFF"));
        var title=Ui.Text(offlineMode?"Kho nhân sự\ntrên máy này":"Quản lý\nnhân sự",39,"#FFFFFF",true);title.Margin=new Thickness(0,30,0,16);title.LineHeight=49;heroStack.Children.Add(title);
        var lead=Ui.Text(offlineMode?"Hồ sơ và tài liệu được lưu trên máy. Bạn có thể làm việc khi mất Internet.":"Kết nối đến kho dữ liệu của máy chủ công ty.",15,"#C1CBE2");lead.LineHeight=25;lead.TextWrapping=TextWrapping.Wrap;heroStack.Children.Add(lead);
        var journey=new StackPanel{Margin=new Thickness(0,36,0,36)};heroStack.Children.Add(journey);
        foreach(var (glyph,label) in new[]{("\uE716","Hồ sơ tập trung, tra cứu nhanh"),("\uE8A5","Hợp đồng và công tác liên kết"),("\uE787","Nhắc việc theo ngày hiệu lực")}){var line=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(0,0,0,18)};var icon=Ui.Icon(glyph,17,"#A9B8FF");icon.Margin=new Thickness(0,0,14,0);line.Children.Add(icon);line.Children.Add(Ui.Text(label,13,"#E4E9F7"));journey.Children.Add(line);}
        var right=new Border{Background=Brushes.White,CornerRadius=new CornerRadius(0,18,18,0),Padding=new Thickness(38,36,38,28)};Grid.SetColumn(right,1);card.Children.Add(right);var panel=new StackPanel{VerticalAlignment=VerticalAlignment.Center};right.Child=panel;
        panel.Children.Add(Ui.Text(offlineMode?"Đăng nhập ngoại tuyến":"Đăng nhập máy chủ",26,"#18243D",true));
        var address=new TextBox{Text=url};
        if(!offlineMode){panel.Children.Add(Ui.Text("Máy chủ kết nối",12,"#34415A",true));panel.Children.Add(address);}
        panel.Children.Add(Ui.Text("Tên đăng nhập",12,"#34415A",true));var user=new TextBox();panel.Children.Add(user);
        panel.Children.Add(Ui.Text("Mật khẩu",12,"#34415A",true));var pass=new PasswordBox();panel.Children.Add(pass);
        return(panel,address,user,pass);
    }

    void ShowShell(){
        searchDebounce?.Stop();
        navigation.Clear();pageViews.Clear();showDistribution=false;employeeQuickView=false;
        var root=new Grid{Background=Ui.Brush(Ui.Canvas)};root.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(206)});root.ColumnDefinitions.Add(new ColumnDefinition());Content=root;
        root.Resources[typeof(ScrollBar)]=FindResource("WorkspaceScrollBar");
        var sidebar=new Border{Background=Ui.Brush(Ui.Rail)};root.Children.Add(sidebar);var nav=new DockPanel();sidebar.Child=nav;
        shellBrand=new Border{Margin=new Thickness(17,20,12,16),Child=BrandLine(preferences,35,16,Ui.RailText)};
        DockPanel.SetDock(shellBrand,Dock.Top);nav.Children.Add(shellBrand);
        var account=new StackPanel{Margin=new Thickness(15,12,15,18)};DockPanel.SetDock(account,Dock.Bottom);nav.Children.Add(account);
        var person=new DockPanel{Margin=new Thickness(0,0,0,9)};account.Children.Add(person);var avatar=Ui.Avatar(username,29);DockPanel.SetDock(avatar,Dock.Left);person.Children.Add(avatar);
        var identity=new StackPanel{Margin=new Thickness(8,0,0,0)};person.Children.Add(identity);var who=Ui.Text(username,12,Ui.RailText,true);who.TextTrimming=TextTrimming.CharacterEllipsis;who.ToolTip=username;identity.Children.Add(who);identity.Children.Add(Ui.Text(role=="admin"?"Quản trị viên":role=="hr"?"Chuyên viên nhân sự":"Chỉ xem",11,Ui.RailMuted));
        var accountActions=new UniformGrid{Columns=2};account.Children.Add(accountActions);var password=Button(googleMode?"Google":"Mật khẩu",async()=>await Guard(async()=>{if(googleMode){System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("https://myaccount.google.com/"){UseShellExecute=true});return;}var f=new EditWindow("password",new(),[],rules){Owner=this};if(f.ShowDialog()==true){await Api("password",System.Net.Http.HttpMethod.Post,f.Result);MessageBox.Show("Đã đổi mật khẩu. Vui lòng đăng nhập lại.");ShowLogin();}}));password.FontSize=11;password.Padding=new Thickness(8);password.Margin=new Thickness(0,0,5,0);accountActions.Children.Add(password);
        var logout=Button("Đăng xuất",async()=>await Guard(async()=>{if(googleMode){google?.SignOut();DetachGoogle();}else await Api("logout",System.Net.Http.HttpMethod.Post);ShowLogin();}));logout.FontSize=11;logout.Padding=new Thickness(8);logout.Margin=new Thickness(5,0,0,0);accountActions.Children.Add(logout);
        foreach(Button action in accountActions.Children){action.Background=Ui.Brush(Ui.RailActive);action.Foreground=Ui.Brush(Ui.RailText);action.BorderThickness=new Thickness(0);}
        var links=new StackPanel{Margin=new Thickness(13,0,13,0)};nav.Children.Add(new ScrollViewer{VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Content=links});
        void Group(string label,params string[] pages){
            var t=Ui.Text(label,11,Ui.RailMuted,true);t.Margin=new Thickness(9,12,0,5);links.Children.Add(t);
            foreach(var page in pages){var button=NavButton(page,Schema.Names[page],async()=>await Guard(()=>Load(page)));navigation[page]=button;links.Children.Add(button);}
        }
        if(role=="viewer")Group("Nhân sự","dashboard","employees","organization");
        else Group("Nhân sự","dashboard","employees","organization","candidates");
        if(role=="viewer")Group("Nghiệp vụ","contracts","statuses");
        else Group("Nghiệp vụ","contracts","statuses","attendance","leaves","overtime","discipline","salary","advances","payroll","insurance","dependents","assets","training","reviews","files","approvals","tasks");
        if(role=="admin"){
            Group("Quản trị","users","audit");
            links.Children.Add(NavButton("rules","Quy tắc tính",async()=>await Guard(async()=>{var f=new EditWindow("rules",rules,[],rules){Owner=this};if(f.ShowDialog()==true){await Api("rules",System.Net.Http.HttpMethod.Put,f.Result);rules=(await Api("rules")).AsObject();}})));
            links.Children.Add(NavButton("backup","Sao lưu dữ liệu",async()=>await Guard(Backup)));
            if(offlineMode)links.Children.Add(NavButton("restore","Khôi phục sao lưu",async()=>await Guard(RestoreOfflineBackup)));
            if(googleMode)links.Children.Add(NavButton("migration","Chuyển dữ liệu từ 2.2",async()=>await Guard(MigrateToGoogle)));
        }
        var content=new DockPanel();Grid.SetColumn(content,1);root.Children.Add(content);
        var topbar=new Border{Height=49,Background=Brushes.White,BorderBrush=Ui.Brush(Ui.Line),BorderThickness=new Thickness(0,0,0,1),Padding=new Thickness(23,0,23,0)};DockPanel.SetDock(topbar,Dock.Top);content.Children.Add(topbar);var top=new DockPanel{VerticalAlignment=VerticalAlignment.Center};topbar.Child=top;
        var settings=Button("⚙  Cài đặt",async()=>await Guard(OpenSettings));
        settings.Margin=new Thickness(12,0,0,0);settings.Padding=new Thickness(10,3,10,3);settings.MinHeight=28;settings.FontSize=12;
        DockPanel.SetDock(settings,Dock.Right);top.Children.Add(settings);
        var date=Ui.Text(DateTime.Today.ToString("dd MMMM, yyyy",System.Globalization.CultureInfo.GetCultureInfo("vi-VN")),12,"#62718A");DockPanel.SetDock(date,Dock.Right);top.Children.Add(date);breadcrumb=Ui.Text("Không gian nhân sự  /  Tổng quan",12,"#62718A");top.Children.Add(breadcrumb);
        workspace=new DockPanel{Margin=new Thickness(22,16,22,12)};content.Children.Add(workspace);
        var foot=new DockPanel{Margin=new Thickness(1,12,1,0)};DockPanel.SetDock(foot,Dock.Bottom);workspace.Children.Add(foot);
        connectionStatus=Ui.Text(googleMode?"●  Đang đồng bộ Google":offlineMode?"●  Ngoại tuyến · Máy này":"●  Dữ liệu dùng chung",11,"#087A5A");
        connectionStatus.ToolTip=googleMode?googleEndpoint:offlineMode?OfflineRoot:url;
        DockPanel.SetDock(connectionStatus,Dock.Right);foot.Children.Add(connectionStatus);resultCount=Ui.Text("",11,"#62718A");foot.Children.Add(resultCount);
        main=new StackPanel();DockPanel.SetDock(main,Dock.Top);workspace.Children.Add(main);
        var titleRow=new DockPanel();main.Children.Add(titleRow);var quick=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Top};DockPanel.SetDock(quick,Dock.Right);titleRow.Children.Add(quick);
        var refresh=Button("↻  Làm mới",async()=>await Guard(async()=>{if(googleMode)google?.ClearBrowseCache();await Load(kind);}));refresh.Margin=new Thickness(0,3,8,0);refresh.ToolTip="Làm mới dữ liệu (F5 hoặc Ctrl+R)";quick.Children.Add(refresh);addButton=Button("+  Thêm nhân viên",async()=>await Guard(async()=>{if(kind=="dashboard")await Load("employees");await Edit(null);}),true);addButton.Margin=new Thickness(0,3,0,0);addButton.ToolTip="Thêm mới (Ctrl+N)";quick.Children.Add(addButton);
        distributionButton=Button("Báo cáo & Thống kê",()=>{showDistribution=!showDistribution;UpdateAnalyticsVisibility();});distributionButton.Margin=new Thickness(0,3,8,0);quick.Children.Insert(0,distributionButton);
        var headings=new StackPanel();titleRow.Children.Add(headings);heading=Ui.Text("",27,"#18243D",true);headings.Children.Add(heading);summary=Ui.Text("",12,"#62718A");summary.Margin=new Thickness(0,6,0,22);headings.Children.Add(summary);
        cards=new UniformGrid{Columns=3,Margin=new Thickness(0,0,-10,13)};main.Children.Add(cards);
        analytics=new Border{Margin=new Thickness(0,0,0,18),Visibility=Visibility.Collapsed};main.Children.Add(analytics);
        var listPanel=new DockPanel();var listCard=Ui.Card(listPanel,new Thickness(0));listCard.ClipToBounds=true;workspace.Children.Add(listCard);
        var listHead=new DockPanel{Margin=new Thickness(18,13,12,0)};DockPanel.SetDock(listHead,Dock.Top);listPanel.Children.Add(listHead);
        toolbar=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right};DockPanel.SetDock(toolbar,Dock.Right);listHead.Children.Add(toolbar);
        editButton=Button("Mở chi tiết",async()=>await Guard(()=>Edit(Selected()??throw new Exception("Chọn một dòng để mở chi tiết."))));toolbar.Children.Add(editButton);
        convertButton=Button("✓  Tiếp nhận thành NV",async()=>await Guard(ConvertSelectedCandidate),true);toolbar.Children.Add(convertButton);
        offerButton=Button("Thư mời Offer ▾",()=>{if(offerButton.ContextMenu!=null){offerButton.ContextMenu.PlacementTarget=offerButton;offerButton.ContextMenu.IsOpen=true;}});
        var offerMenu=new ContextMenu();
        var offerHtml=new MenuItem{Header="Xuất Thư mời nhận việc (HTML / In PDF)"};offerHtml.Click+=async(_,_)=>await Guard(()=>ExportOfferLetter(false));offerMenu.Items.Add(offerHtml);
        var offerDocx=new MenuItem{Header="Xuất Thư mời nhận việc (.docx Word)"};offerDocx.Click+=async(_,_)=>await Guard(()=>ExportOfferLetter(true));offerMenu.Items.Add(offerDocx);
        offerButton.ContextMenu=offerMenu;toolbar.Children.Add(offerButton);
        d02Button=Button("↑  Xuất mẫu D02-LT",async()=>await Guard(ExportInsuranceD02));toolbar.Children.Add(d02Button);
        reportButton=Button("↑  Báo cáo tổng hợp",async()=>await Guard(ExportSummaryReport));toolbar.Children.Add(reportButton);
        importButton=Button("↓  Nhập Excel",async()=>await Guard(Import));toolbar.Children.Add(importButton);exportButton=Button("↑  Xuất Excel",async()=>await Guard(Export));toolbar.Children.Add(exportButton);downloadButton=Button("Tải tài liệu",async()=>await Guard(Download));toolbar.Children.Add(downloadButton);
        foreach(Button b in toolbar.Children){b.FontSize=12;b.Padding=new Thickness(12,7,12,7);}
        listTitle=Ui.Text("",16,Ui.Ink,true);listTitle.Margin=new Thickness(0,0,8,8);
        listHead.Children.Add(new Grid{Children={listTitle,BuildEmployeeViewSwitch()}});
        var searchRow=new DockPanel{Margin=new Thickness(18,4,18,12)};DockPanel.SetDock(searchRow,Dock.Top);listPanel.Children.Add(searchRow);
        contractColumns=new CheckBox{Content="Cột hợp đồng",VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(10,0,0,0)};
        contractColumns.Checked+=(_,_)=>ApplyFilter();contractColumns.Unchecked+=(_,_)=>ApplyFilter();DockPanel.SetDock(contractColumns,Dock.Right);searchRow.Children.Add(contractColumns);
        departmentFilter=new ComboBox{Width=177,Margin=new Thickness(10,0,0,0),ToolTip="Lọc theo phòng ban"};DockPanel.SetDock(departmentFilter,Dock.Right);searchRow.Children.Add(departmentFilter);departmentFilter.SelectionChanged+=(_,_)=>ApplyFilter();filter=new ComboBox{Width=174,Margin=new Thickness(10,0,0,0),ToolTip="Lọc trạng thái hoặc nhóm nhắc việc"};DockPanel.SetDock(filter,Dock.Right);searchRow.Children.Add(filter);filter.SelectionChanged+=(_,_)=>ApplyFilter();
        var searchBox=new Grid();searchRow.Children.Add(searchBox);search=new TextBox{Margin=new Thickness(0),Padding=new Thickness(36,9,12,9),ToolTip="Tìm theo mã, tên, phòng ban hoặc nội dung (Ctrl+K)"};searchBox.Children.Add(search);var glass=Ui.Icon("\uE721",14);glass.HorizontalAlignment=HorizontalAlignment.Left;glass.Margin=new Thickness(13,0,0,0);glass.IsHitTestVisible=false;searchBox.Children.Add(glass);var placeholder=Ui.Text("Tìm nhân viên, mã hoặc nội dung… (Ctrl+K)",12,"#62718A");placeholder.Margin=new Thickness(36,0,0,0);placeholder.IsHitTestVisible=false;searchBox.Children.Add(placeholder);
        searchDebounce=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(160)};
        searchDebounce.Tick+=(_,_)=>{searchDebounce.Stop();ApplyFilter();};
        search.TextChanged+=(_,_)=>{
            placeholder.Visibility=search.Text.Length==0?Visibility.Visible:Visibility.Collapsed;
            if(renderingPage){searchDebounce.Stop();return;}
            if(search.IsKeyboardFocused){searchDebounce.Stop();searchDebounce.Start();}
            else{searchDebounce.Stop();ApplyFilter();}
        };
        message=Ui.Text("",11,"#62718A");message.Margin=new Thickness(18,10,18,12);DockPanel.SetDock(message,Dock.Bottom);listPanel.Children.Add(message);
        var gridHost=new Grid();listPanel.Children.Add(gridHost);table=new DataGrid();renderedColumnKey="";
        var tableHost=BuildEmployeeSplit(gridHost);
        table.MouseDoubleClick+=async(_,e)=>{if(Selected() is { } row&&e.OriginalSource is DependencyObject target&&FindRow(target)!=null)await Guard(()=>Edit(row));};
        table.PreviewKeyDown+=async(_,e)=>{if(e.Key==Key.Enter&&e.OriginalSource is not WpfButton&&Selected() is { } row){e.Handled=true;await Guard(()=>Edit(row));}};tableHost.Children.Add(table);
        table.SelectionChanged+=(_,_)=>{if(!renderingPage)UpdateEmployeePreview();};
        table.SizeChanged+=(_,e)=>{if(e.WidthChanged)FitPrimaryColumns();};
        AutomationProperties.SetName(search,"Tìm nhân viên hoặc nội dung");AutomationProperties.SetName(table,"Danh sách kết quả");
        emptyState=new StackPanel{HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,Visibility=Visibility.Collapsed,IsHitTestVisible=false};tableHost.Children.Add(emptyState);emptyState.Children.Add(Ui.Icon("\uE8A5",27,"#A3AEC2"));emptyLabel=Ui.Text("Chưa có dữ liệu",14,"#62718A",true);emptyLabel.Margin=new Thickness(0,12,0,4);emptyState.Children.Add(emptyLabel);emptyState.Children.Add(Ui.Text("Thử đổi bộ lọc hoặc thêm hồ sơ mới.",12,"#62718A"));
    }
    static DataGridRow? FindRow(DependencyObject? item){
        while(item!=null){
            if(item is WpfButton)return null;
            if(item is DataGridRow row)return row;
            item=item is Visual||item is System.Windows.Media.Media3D.Visual3D?VisualTreeHelper.GetParent(item):(item as FrameworkContentElement)?.Parent;
        }
        return null;
    }
    Button NavButton(string key,string label,Action action){
        var glyph=key switch{
            "dashboard"=>"\uE80F","employees"=>"\uE716","candidates"=>"\uE8FA","contracts"=>"\uE8A5","statuses"=>"\uE8AB",
            "attendance"=>"\uE823","leaves"=>"\uE787","overtime"=>"\uE916","discipline"=>"\uE7BA","salary"=>"\uE8D4",
            "advances"=>"\uE8C7","payroll"=>"\uE8EF","insurance"=>"\uE72E",
            "dependents"=>"\uE902","assets"=>"\uE7F8","training"=>"\uE7BE","reviews"=>"\uE734",
            "files"=>"\uE8B7","approvals"=>"\uE73E","tasks"=>"\uE9D5","organization"=>"\uE902",
            "users"=>"\uE77B","audit"=>"\uE81C","rules"=>"\uE713","restore"=>"\uE777",_=>"\uE74E"
        };
        var title=key switch{
            "dashboard"=>"Tổng quan","employees"=>"Nhân viên","candidates"=>"Tuyển dụng","statuses"=>"Công tác",
            "contracts"=>"Hợp đồng","attendance"=>"Chấm công","leaves"=>"Nghỉ phép","overtime"=>"Tăng ca (OT)",
            "discipline"=>"Khen thưởng / KL","salary"=>"Lương","advances"=>"Tạm ứng",
            "payroll"=>"Bảng lương","insurance"=>"Bảo hiểm XH","dependents"=>"Người thân","assets"=>"Tài sản",
            "training"=>"Đào tạo","reviews"=>"Đánh giá","approvals"=>"Phê duyệt","organization"=>"Tổ chức",_=>label
        };
        var row=new StackPanel{Orientation=Orientation.Horizontal};var icon=Ui.Icon(glyph,14,Ui.RailMuted);icon.Margin=new Thickness(0,0,9,0);row.Children.Add(icon);row.Children.Add(Ui.Text(title,12,Ui.RailText));
        var button=Button("",action);button.Content=row;button.Tag=key;button.Margin=new Thickness(0,0,0,1);button.Padding=new Thickness(9,5,9,5);button.MinHeight=30;button.HorizontalContentAlignment=HorizontalAlignment.Left;button.BorderThickness=new Thickness(0);button.Background=Brushes.Transparent;AutomationProperties.SetName(button,title);return button;
    }
    void UpdateNavigation(){foreach(var (key,b)in navigation){var active=key==kind;b.Background=active?Ui.Brush(Ui.RailActive):Brushes.Transparent;if(b.Content is StackPanel panel)foreach(TextBlock text in panel.Children){text.Foreground=Ui.Brush(active?"#B9F4E5":Ui.RailText);text.FontWeight=active?FontWeights.SemiBold:FontWeights.Normal;}}breadcrumb.Text="Nhân sự  /  "+(kind=="dashboard"?"Tổng quan":Schema.Names[kind]);}
    void UpdateAnalyticsVisibility(){
        var compact=ActualHeight<730;analytics.Visibility=kind=="dashboard"&&showDistribution?Visibility.Visible:Visibility.Collapsed;
        distributionButton.Content=showDistribution?"Ẩn báo cáo":"Báo cáo & Thống kê";
        summary.Visibility=compact?Visibility.Collapsed:Visibility.Visible;heading.Margin=new Thickness(0,0,0,compact?14:0);
        table.RowHeight=compact?39:45;
        foreach(Button button in cards.Children){button.Padding=compact?new Thickness(14,10,14,10):new Thickness(17,13,17,12);if(button.Content is Grid grid&&grid.Children[0] is StackPanel labels){((TextBlock)labels.Children[1]).FontSize=compact?24:28;labels.Children[2].Visibility=compact?Visibility.Collapsed:Visibility.Visible;}}
    }
    void SetPageActions(){
        UpdateNavigation();UpdateAnalyticsVisibility();addButton.Visibility=role=="viewer"||kind=="audit"?Visibility.Collapsed:Visibility.Visible;
        addButton.Content=kind switch{
            "employees" or "dashboard"=>"+  Thêm nhân viên","candidates"=>"+  Thêm ứng viên","contracts"=>"+  Lập hợp đồng",
            "statuses"=>"+  Thay đổi công tác","leaves"=>"+  Đăng ký nghỉ phép","overtime"=>"+  Đăng ký tăng ca",
            "salary"=>"+  Điều chỉnh lương","advances"=>"+  Đề nghị tạm ứng",
            "discipline"=>"+  Khen thưởng / Kỷ luật","dependents"=>"+  Thêm người thân","insurance"=>"+  Ghi nhận BHXH",
            "assets"=>"+  Cấp phát tài sản","training"=>"+  Thêm đào tạo","reviews"=>"+  Lập đánh giá",
            "files"=>"+  Thêm tài liệu",_=>"+  Thêm tài khoản"
        };
        toolbar.Visibility=Visibility.Visible;
        editButton.Visibility=kind is "dashboard" or "employees"||IsEmployeeModule(kind)?Visibility.Collapsed:Visibility.Visible;
        convertButton.Visibility=kind=="candidates"&&role!="viewer"?Visibility.Visible:Visibility.Collapsed;
        offerButton.Visibility=kind=="candidates"&&role!="viewer"?Visibility.Visible:Visibility.Collapsed;
        d02Button.Visibility=kind=="insurance"&&role!="viewer"?Visibility.Visible:Visibility.Collapsed;
        reportButton.Visibility=kind=="dashboard"&&role!="viewer"?Visibility.Visible:Visibility.Collapsed;
        importButton.Visibility=kind=="employees"&&role!="viewer"?Visibility.Visible:Visibility.Collapsed;
        exportButton.Visibility=role!="viewer"?Visibility.Visible:Visibility.Collapsed;
        downloadButton.Visibility=kind=="files"?Visibility.Visible:Visibility.Collapsed;
        departmentFilter.Visibility=kind is "users" or "audit"?Visibility.Collapsed:Visibility.Visible;
        distributionButton.Visibility=kind=="dashboard"?Visibility.Visible:Visibility.Collapsed;
        editButton.Content=kind=="employees"?"Mở hồ sơ":"Mở chi tiết";
        listTitle.Text=kind=="dashboard"?"Hàng đợi công việc":"Danh sách "+(kind=="employees"?"nhân viên":kind=="contracts"?"hợp đồng":kind=="candidates"?"ứng viên":kind=="users"?"tài khoản":"bản ghi");
        ConfigureEmployeeView();
    }
    void UpdateResultSummary(int count){emptyState.Visibility=count==0?Visibility.Visible:Visibility.Collapsed;emptyLabel.Text=kind=="dashboard"&&rows.Count==0?"Không có nhắc việc cần xử lý":rows.Count==0?"Chưa có dữ liệu":"Không tìm thấy kết quả";resultCount.Text=$"Hiển thị {count:N0} / {rows.Count:N0} bản ghi"+(loadedAt==""?"":"  ·  Cập nhật "+loadedAt);}
    void AddMetric(string label,int value,string note,string glyph,string color,string tint,Func<Task> action){var grid=new Grid();grid.ColumnDefinitions.Add(new ColumnDefinition());grid.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});var stack=new StackPanel();grid.Children.Add(stack);stack.Children.Add(Ui.Text(label,12,Ui.Muted,true));var number=Ui.Text(value.ToString("N0"),28,color,true);number.Margin=new Thickness(0,4,0,3);stack.Children.Add(number);stack.Children.Add(Ui.Text(note,11,Ui.Muted));var iconBox=new Border{Width=34,Height=34,CornerRadius=new CornerRadius(9),Background=Ui.Brush(tint),VerticalAlignment=VerticalAlignment.Top,Child=Ui.Icon(glyph,16,color)};Grid.SetColumn(iconBox,1);grid.Children.Add(iconBox);var button=Button("",async()=>await Guard(action));button.Content=grid;button.HorizontalContentAlignment=HorizontalAlignment.Stretch;button.Background=Brushes.White;button.Margin=new Thickness(0,0,10,0);button.Padding=new Thickness(14,10,14,10);AutomationProperties.SetName(button,label+": "+value);cards.Children.Add(button);}

    DataGridTemplateColumn OpenRowColumn(){
        var open=new FrameworkElementFactory(typeof(Button));
        open.SetValue(ContentControl.ContentProperty,"Mở ›");open.SetValue(MarginProperty,new Thickness(0));
        open.SetValue(PaddingProperty,new Thickness(5,2,5,2));open.SetValue(MinHeightProperty,25d);
        open.SetValue(ForegroundProperty,Ui.Brush(Ui.Accent));open.SetValue(BackgroundProperty,Ui.Brush(Ui.Mint));open.SetValue(BorderThicknessProperty,new Thickness(0));
        open.SetValue(AutomationProperties.NameProperty,kind=="dashboard"?"Mở nhắc việc":"Mở hồ sơ nhân viên");
        open.AddHandler(WpfButton.ClickEvent,new RoutedEventHandler(async(sender,_)=>{
            if(sender is Button{DataContext:DataRowView row}&&table.Items.Contains(row)){
                table.SelectedItem=row;
                if(Selected() is { } selected)await Guard(()=>Edit(selected));
            }
        }));
        return new DataGridTemplateColumn{Header=IsEmployeeModule(kind)?"Hồ sơ":"",Width=72,CanUserSort=false,CellTemplate=new DataTemplate{VisualTree=open}};
    }

    void FitPrimaryColumns(){
        if(kind is not("dashboard" or "employees")||table.ActualWidth<=0||table.Columns.Count<2)return;
        var columns=table.Columns.Take(table.Columns.Count-1).Where(column=>column.Visibility==Visibility.Visible).ToArray();
        var actionWidth=table.Columns[^1].Visibility==Visibility.Visible?table.Columns[^1].Width.Value:0;
        var extra=Math.Max(0,table.ActualWidth-SystemParameters.VerticalScrollBarWidth-actionWidth-2-columns.Sum(column=>column.MinWidth));
        var weights=columns.Select(column=>column.SortMemberPath switch{
            "[name]" or "[employeeName]" or "[title]"=>2d,
            "[position]"=>1.8,
            "[code]" or "[status]"=>.55,
            _=>1d
        }).ToArray();
        var totalWeight=weights.Sum();
        for(var index=0;index<columns.Length;index++)columns[index].Width=new DataGridLength(columns[index].MinWidth+extra*weights[index]/totalWeight);
    }
}
