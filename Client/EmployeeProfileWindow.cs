using System.Data;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Input;
using Microsoft.Win32;

namespace BaoLai.Client;

public sealed class EmployeeProfileWindow:Window {
    readonly Func<string,HttpMethod?,JsonNode?,Task<JsonNode>> api;
    readonly Func<string,string,Task> upload;readonly Func<JsonObject,Task> download;
    readonly string employeeId,role;readonly JsonObject rules;JsonObject dossier=new(),employee=new();
    readonly Func<string,Task<JsonNode>>? freshRead;
    readonly Dictionary<string,(string Section,JsonObject Row)> linkedRecords=new(StringComparer.Ordinal);
    readonly Dictionary<string,Func<UIElement>> lazyTabs=new(StringComparer.Ordinal);
    readonly Dictionary<string,string> selections=new(StringComparer.Ordinal);
    const string Overview="overview";
    string DossierPath=>"employees/"+Uri.EscapeDataString(employeeId)+"/dossier";
    bool ready,closed,loading,buildingTabs;
    int activityVersion;
    static readonly Brush Ink=Ui.Brush(Ui.Ink);
    static readonly Brush Muted=Ui.Brush(Ui.Muted);
    static readonly Brush Accent=Ui.Brush(Ui.Accent);
    static readonly Brush Line=Ui.Brush(Ui.Line);
    static readonly Brush Canvas=Ui.Brush(Ui.Canvas);
    readonly DockPanel root=new(){Margin=new Thickness(18),Background=Canvas};
    readonly TabControl tabs=new(){BorderThickness=new Thickness(0),Background=Brushes.White,Padding=new Thickness(0)};
    readonly StackPanel header=new();readonly Dictionary<string,DataGrid> grids=new();
    string activeTab="overview";
    public EmployeeProfileWindow(string id,string userRole,JsonObject config,Func<string,HttpMethod?,JsonNode?,Task<JsonNode>> request,Func<string,string,Task> uploader,Func<JsonObject,Task> downloader,Func<string,Task<JsonNode>>? freshRead=null){
        employeeId=id;role=userRole;rules=config;api=request;upload=uploader;download=downloader;this.freshRead=freshRead;
        Style=(Style)Application.Current.FindResource(typeof(Window));Title="Hồ sơ nhân viên";Icon=Ui.AppIcon;Width=1320;Height=840;MinWidth=Math.Min(940,SystemParameters.WorkArea.Width);MinHeight=Math.Min(530,SystemParameters.WorkArea.Height);MaxHeight=SystemParameters.WorkArea.Height;MaxWidth=SystemParameters.WorkArea.Width;Background=Canvas;WindowStartupLocation=WindowStartupLocation.CenterOwner;Content=root;
        DockPanel.SetDock(header,Dock.Top);root.Children.Add(header);
        var tabCard=Ui.Card(tabs,new Thickness(14,4,14,12));
        root.Children.Add(tabCard);
        tabs.SelectionChanged+=(_,e)=>{
            if(buildingTabs||e.Source!=tabs||tabs.SelectedItem is not TabItem tab)return;
            foreach(var previous in e.RemovedItems.OfType<TabItem>()){
                var section=previous.Tag?.ToString()??"";
                if(grids.TryGetValue(section,out var grid)&&grid.SelectedItem is DataRowView oldRow)selections[section]=oldRow["_id"].ToString()!;
            }
            activeTab=tab.Tag?.ToString()??Overview;
            if(tab.Content==null&&lazyTabs.TryGetValue(activeTab,out var build))tab.Content=build();
            if(selections.TryGetValue(activeTab,out var selectedId))SelectRecord(activeTab,selectedId);
        };
        Closed+=(_,_)=>closed=true;
        PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Escape&&e.OriginalSource is not ComboBox{IsDropDownOpen:true}){e.Handled=true;Close();}};
    }
    static string S(JsonObject o,string key)=>o[key]?.ToString()??"";
    static string Date(string text)=>DateTime.TryParseExact(text,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var d)?d.ToString("dd/MM/yyyy"):text;
    static string Money(string text)=>decimal.TryParse(text,NumberStyles.Number,CultureInfo.InvariantCulture,out var d)?d.ToString("#,0.############################",CultureInfo.GetCultureInfo("vi-VN"))+" đ":"Chưa khai báo";
    string AppName=>Ui.AppName;
    List<JsonObject> Items(string kind)=>dossier[kind] is JsonArray list?list.OfType<JsonObject>().Where(row=>S(row,"employeeId") is "" || S(row,"employeeId")==employeeId).ToList():[];
    Button Action(string text,Func<Task> action,bool primary=false){var b=new Button{Content=text,FontSize=12,FontWeight=FontWeights.SemiBold,Padding=new Thickness(12,6,12,6),Margin=new Thickness(0,0,7,0),MinHeight=32,Background=primary?Accent:Brushes.White,Foreground=primary?Brushes.White:Ink,BorderBrush=primary?Accent:Ui.Brush("#D6DCE5")};b.Click+=async(_,_)=>await Guard(action);return b;}
    async Task Guard(Func<Task> work){activityVersion++;try{IsEnabled=false;await work();}catch(Exception e){if(!closed)MessageBox.Show(this,e.Message,"Hồ sơ nhân viên");}finally{if(!closed)IsEnabled=true;}}
    public async Task Reload()=>ApplyDossier((await api(DossierPath,null,null)).AsObject());
    async Task RefreshNow(){
        var latest=await (freshRead?.Invoke(DossierPath)??api(DossierPath,null,null));
        ApplyDossier(latest.AsObject());
    }
    public async Task<bool> RefreshInBackground(){
        if(!ready||closed||loading||!IsEnabled)return false;
        var version=activityVersion;
        var latest=(await api(DossierPath,null,null)).AsObject();
        if(closed||!IsEnabled||version!=activityVersion||OwnedWindows.Cast<Window>().Any(window=>window.IsVisible))return false;
        ApplyDossier(latest);return true;
    }
    internal void OpenOnLoad(string? section,string? recordId,string? employeeLabel=null,string? operation=null){
        var loadingPane=new StackPanel{Margin=new Thickness(14,16,14,16)};
        header.Children.Add(loadingPane);
        var title=Ui.Text(employeeLabel??"Hồ sơ nhân viên",24,Ui.Ink,true);loadingPane.Children.Add(title);
        var note=Ui.Text("Đang tải hồ sơ…",13,Ui.Muted);note.TextWrapping=TextWrapping.Wrap;note.Margin=new Thickness(0,8,0,8);loadingPane.Children.Add(note);
        var retry=new Button{Content="Thử lại",Visibility=Visibility.Collapsed,HorizontalAlignment=HorizontalAlignment.Left};loadingPane.Children.Add(retry);
        var back=new Button{Content="Quay lại",HorizontalAlignment=HorizontalAlignment.Left};back.Click+=(_,_)=>Close();loadingPane.Children.Add(back);
        async Task Start(){
            if(loading||closed)return;
            loading=true;note.Text="Đang tải hồ sơ…";retry.Visibility=Visibility.Collapsed;
            try{
                activeTab=section??Overview;
                if(recordId is { Length:>0 })selections[activeTab]=recordId;
                await Reload();
            }catch(Exception error){if(!closed){note.Text=error.Message;retry.Visibility=Visibility.Visible;}return;}
            finally{loading=false;}
            if(!closed&&operation!=null)await Guard(operation=="attachment"?()=>UploadAttachment(""):()=>Flow(operation));
        }
        retry.Click+=async(_,_)=>await Start();
        RoutedEventHandler? initialize=null;
        initialize=async(_,_)=>{Loaded-=initialize;await Start();};Loaded+=initialize;
    }
    void ApplyDossier(JsonObject latest){
        if(closed)return;
        if(latest["employee"] is not JsonObject identity||S(identity,"id")!=employeeId)throw new InvalidDataException("Không nhận được đúng hồ sơ nhân viên đã chọn.");
        if(ready&&JsonNode.DeepEquals(dossier,latest))return;
        dossier=latest;employee=identity;ready=true;
        linkedRecords.Clear();
        foreach(var section in AvailableRecordSections())foreach(var row in Items(section)){
            var id=S(row,"id");if(id.Length>0)linkedRecords.TryAdd(id,(section,row));
        }
        Title=S(employee,"code")+" · "+S(employee,"name");Render();
    }
    IEnumerable<string> AvailableRecordSections()=>role=="viewer"
        ?["contracts","statuses"]
        :["contracts","statuses","salary","attendance","leaves","overtime","advances","discipline","dependents","assets","training","reviews","files","approvals","tasks"];
    public void SelectSection(string key,string? recordId=null){
        var tab=tabs.Items.Cast<TabItem>().FirstOrDefault(item=>item.Tag?.ToString()==key);
        if(tab==null)return;
        if(recordId is { Length:>0 })selections[key]=recordId;
        tabs.SelectedItem=tab;
        if(tab.Content==null&&lazyTabs.TryGetValue(key,out var build))tab.Content=build();
        if(selections.TryGetValue(key,out var selectedId))SelectRecord(key,selectedId);
    }
    void SelectRecord(string section,string id){
        if(!grids.TryGetValue(section,out var grid)||grid.ItemsSource is not DataView view)return;
        var item=view.Cast<DataRowView>().FirstOrDefault(row=>row["_id"].ToString()==id);
        if(item==null)return;
        grid.SelectedItem=item;grid.ScrollIntoView(item);
    }
    Task OpenLinkedRecord(string id){
        if(!linkedRecords.TryGetValue(id,out var link))throw new Exception("Bản ghi liên kết không có trong hồ sơ này hoặc tài khoản không có quyền xem.");
        SelectSection(link.Section,id);return Task.CompletedTask;
    }
    void Render(){
        var preserveTab=activeTab;
        foreach(var (key,grid) in grids)if(grid.SelectedItem is DataRowView selected)selections[key]=selected["_id"].ToString()!;
        buildingTabs=true;
        header.Children.Clear();tabs.Items.Clear();grids.Clear();lazyTabs.Clear();
        var topNav=new DockPanel{Margin=new Thickness(0,0,0,8)};header.Children.Add(topNav);
        var back=new Button{Content="←  Quay lại danh sách",HorizontalAlignment=HorizontalAlignment.Left,Foreground=Accent,Background=Brushes.Transparent,BorderThickness=new Thickness(0),Padding=new Thickness(4,3,8,3),Margin=new Thickness(0),MinHeight=26,FontSize=12};back.Click+=(_,_)=>Close();
        DockPanel.SetDock(back,Dock.Left);topNav.Children.Add(back);
        var crumb=Ui.Text($"{AppName}  /  Hồ sơ nhân sự 360°  /  {S(employee,"code")}",11,Ui.Muted,true);crumb.HorizontalAlignment=HorizontalAlignment.Right;
        topNav.Children.Add(crumb);

        // Hero Identity Card with gradient top strip + shadow
        var heroOuter=new StackPanel();
        var heroCard=Ui.Card(heroOuter,new Thickness(0));heroCard.Margin=new Thickness(0,0,0,10);heroCard.ClipToBounds=true;
        header.Children.Add(heroCard);
        heroOuter.Children.Add(new Border{Height=4,Background=Ui.Gradient("#2563EB","#0EA5E9",0)});
        var identityCard=new StackPanel{Margin=new Thickness(18,14,18,13)};heroOuter.Children.Add(identityCard);

        var top=new DockPanel{LastChildFill=true};identityCard.Children.Add(top);
        var headerActions=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};DockPanel.SetDock(headerActions,Dock.Right);top.Children.Add(headerActions);
        if(role!="viewer"){headerActions.Children.Add(Action("✎  Sửa hồ sơ",EditPersonal));headerActions.Children.Add(Action("↑  Xuất Excel",ExportDossier));}
        var pdfBtn=Action("Xuất PDF",ExportPdf);
        pdfBtn.Background=Ui.Brush("#FEF2F2");pdfBtn.Foreground=Ui.Brush("#B91C1C");pdfBtn.BorderBrush=Ui.Brush("#FECACA");
        pdfBtn.ToolTip="Xuất hồ sơ nhân sự cá nhân dạng PDF chuẩn A4";
        headerActions.Children.Add(pdfBtn);
        // Documents dropdown menu (Xuất PDF, Sơ yếu lý lịch HTML, Giấy xác nhận công tác HTML/DOCX)
        var docMenu=new ContextMenu();
        void AddDocItem(string label,Func<Task> run){var mi=new MenuItem{Header=label};mi.Click+=async(_,_)=>await Guard(run);docMenu.Items.Add(mi);}
        AddDocItem("Xuất Hồ sơ cá nhân (.pdf chuẩn A4)",ExportPdf);
        AddDocItem("In Sơ yếu lý lịch (HTML)",PrintDossier);
        AddDocItem("In Giấy xác nhận công tác (HTML / PDF)",()=>GenerateCertificate(docx:false));
        AddDocItem("Xuất Word (.docx) Giấy xác nhận công tác",()=>GenerateCertificate(docx:true));
        var docBtn=new Button{Content="Văn bản ▾",FontSize=12,FontWeight=FontWeights.SemiBold,Padding=new Thickness(12,6,12,6),Margin=new Thickness(0,0,7,0),MinHeight=32,Background=Ui.Brush(Ui.Mint),Foreground=Accent,BorderBrush=Ui.Brush("#BFDBFE"),ContextMenu=docMenu};
        docBtn.Click+=(_,_)=>{docMenu.PlacementTarget=docBtn;docMenu.Placement=PlacementMode.Bottom;docMenu.IsOpen=true;};
        headerActions.Children.Add(docBtn);
        var refresh=Action("↻  Làm mới",RefreshNow);refresh.Margin=new Thickness(0);headerActions.Children.Add(refresh);

        var avatar=Ui.Avatar(S(employee,"name"),52);avatar.Margin=new Thickness(0,0,14,0);DockPanel.SetDock(avatar,Dock.Left);top.Children.Add(avatar);
        var identity=new StackPanel{VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,18,0)};top.Children.Add(identity);
        var nameRow=new WrapPanel{VerticalAlignment=VerticalAlignment.Center};identity.Children.Add(nameRow);
        nameRow.Children.Add(new TextBlock{Text=S(employee,"name"),FontSize=22,FontWeight=FontWeights.SemiBold,Foreground=Ink,Margin=new Thickness(0,0,10,2),TextTrimming=TextTrimming.CharacterEllipsis,ToolTip=S(employee,"name")});
        var codeChip=Ui.Badge(S(employee,"code"),Ui.Accent,Ui.Mint);codeChip.Margin=new Thickness(0,0,7,0);codeChip.VerticalAlignment=VerticalAlignment.Center;
        nameRow.Children.Add(codeChip);
        if(role!="viewer"&&employee["profileCompleteness"]!=null&&int.TryParse(employee["profileCompleteness"]!.ToString(),out var pct)){
            var (ink,fill)=pct>=85?("#047857","#ECFDF5"):pct>=60?("#B45309","#FFFBEB"):("#DC2626","#FEF2F2");
            var pill=Ui.DotBadge($"Hoàn thiện {pct}%",ink,fill);pill.VerticalAlignment=VerticalAlignment.Center;
            var missing=S(employee,"missingSummary");
            pill.ToolTip=missing==""?"Hồ sơ đã hoàn thiện đầy đủ các mục chuẩn.":"Còn thiếu: "+missing;
            nameRow.Children.Add(pill);
        }
        var subtitle=string.Join("  ·  ",new[]{S(employee,"department"),S(employee,"position"),S(employee,"managerName")==""?"":"QL: "+S(employee,"managerName")}.Where(x=>x!=""));
        identity.Children.Add(new TextBlock{Text=subtitle,FontSize=12.5,Foreground=Muted,Margin=new Thickness(0,3,0,0),TextTrimming=TextTrimming.CharacterEllipsis});

        var badges=new UniformGrid{Columns=role=="viewer"?3:5,Margin=new Thickness(-4,12,-4,0)};identityCard.Children.Add(badges);
        var tenureText=S(employee,"tenure");
        var joinDetail=S(employee,"joinDate")==""?"Chưa khai báo ngày vào làm":tenureText==""?"Từ ngày "+Date(S(employee,"joinDate")):$"Từ {Date(S(employee,"joinDate"))} · {tenureText}";
        Badge(badges,"Trạng thái làm việc",S(employee,"status"),joinDetail,true,section:"statuses",accentColor:"#2563EB");
        Badge(badges,"Hợp đồng hiện tại",S(employee,"currentContractNumber")==""?"Chưa có HĐ hiệu lực":S(employee,"currentContractNumber"),S(employee,"contractType"),section:"contracts",recordId:S(employee,"currentContractId"),accentColor:"#4F46E5");
        Badge(badges,"Hạn hợp đồng",S(employee,"contractType")=="Không xác định thời hạn"?"Không xác định":Date(S(employee,"contractEndDate")),S(employee,"contractStatus"),section:"contracts",recordId:S(employee,"currentContractId"),accentColor:"#D97706");
        if(role!="viewer"){
            var advAmt=S(employee,"pendingAdvanceAmount");
            var salDetail=advAmt!=""&&advAmt!="0"?$"Tạm ứng chờ trừ: {Money(advAmt)}":(S(employee,"salaryEffectiveDate")==""?"Chưa có ngày hiệu lực":"Hiệu lực "+Date(S(employee,"salaryEffectiveDate")));
            Badge(badges,"Tổng lương hiện tại",Money(S(employee,"currentSalary")),salDetail,section:"salary",recordId:S(employee,"salaryRecordId"),accentColor:"#059669");
            var rem=S(employee,"annualLeaveRemaining");var quota=S(employee,"annualLeaveQuota");
            var leaveValue=quota==""?"—":$"{rem} / {quota} ngày";
            var otMonth=S(employee,"monthOvertimeHours");
            var leaveDetail=$"OT tháng: {(otMonth==""?"0":otMonth)}h · Tài sản đang giữ: {(S(employee,"unreturnedAssetsCount")==""?"0":S(employee,"unreturnedAssetsCount"))}";
            Badge(badges,"Phép năm còn lại",leaveValue,leaveDetail,section:"leaves",accentColor:"#0D9488");
        }
        if(role!="viewer"){
            var actions=new WrapPanel{Margin=new Thickness(0,11,0,-5)};identityCard.Children.Add(actions);
            actions.Children.Add(Action("+  Ký / tái ký HĐ",()=>Flow("contract"),true));
            actions.Children.Add(Action("Điều chuyển / bổ nhiệm",()=>Flow("transfer")));
            actions.Children.Add(Action("Điều chỉnh lương",()=>Flow("salary")));
            actions.Children.Add(Action("Đơn nghỉ phép",()=>Flow("leaveRequest")));
            actions.Children.Add(Action("Tăng ca (OT)",()=>Flow("overtimeRequest")));
            actions.Children.Add(Action("Tạm ứng lương",()=>Flow("advanceRequest")));
            actions.Children.Add(Action("Khen thưởng / Kỷ luật",()=>Flow("discipline")));
            var leave=Action("Nghỉ việc",()=>Flow("leave"));leave.Background=Ui.Brush("#FEF2F2");leave.Foreground=Ui.Brush("#DC2626");leave.BorderBrush=Ui.Brush("#FECACA");actions.Children.Add(leave);
            foreach(Button button in actions.Children)button.Margin=new Thickness(0,0,7,5);
        }
        AddTab(Overview,"Hồ sơ",BuildOverview);
        foreach(var section in AvailableRecordSections())AddTab(section,SectionLabel(section),section switch{
            "approvals"=>BuildApprovalsTab,"tasks"=>BuildTasksTab,_=>()=>BuildRecordsTab(section)
        },Items(section).Count);
        AddTab("timeline","Dòng thời gian",BuildTimeline);
        buildingTabs=false;
        SelectSection(lazyTabs.ContainsKey(preserveTab)?preserveTab:Overview);
    }
    static string SectionLabel(string section)=>section switch{
        "contracts"=>"Hợp đồng","statuses"=>"Công tác","salary"=>"Lương","attendance"=>"Chấm công","leaves"=>"Nghỉ phép",
        "overtime"=>"Tăng ca","advances"=>"Tạm ứng","discipline"=>"Khen thưởng / KL",
        "dependents"=>"Người thân","assets"=>"Tài sản",
        "training"=>"Đào tạo","reviews"=>"Đánh giá KPI","files"=>"Tài liệu","approvals"=>"Đề xuất","tasks"=>"Tiếp nhận / bàn giao",_=>section
    };
    UIElement BuildOverview(){
        var overview=new UniformGrid{Columns=2,Margin=new Thickness(0,12,0,0)};
        var fields=Schema.Employee.Where(field=>field.Key is not("code" or "name" or "status"));
        if(role=="viewer")fields=fields.Where(field=>field.Key is "department" or "position" or "managerId" or "level" or "jobType" or "joinDate" or "workEmail");
        foreach(var section in fields.GroupBy(field=>EditWindow.SectionFor("employees",field.Key)))Section(overview,section.Key,section.ToArray());
        return new ScrollViewer{Content=overview,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
    }
    void Badge(Panel panel,string label,string value,string detail,bool status=false,string? section=null,string? recordId=null,string accentColor=Ui.Accent){
        var row=new DockPanel();
        var bar=new Border{Width=3,Background=Ui.Brush(accentColor),CornerRadius=new CornerRadius(2),Margin=new Thickness(0,0,10,0)};
        DockPanel.SetDock(bar,Dock.Left);row.Children.Add(bar);
        var stack=new StackPanel();row.Children.Add(stack);
        stack.Children.Add(new TextBlock{Text=label,FontSize=11,Foreground=Muted,FontWeight=FontWeights.Medium});
        var main=new TextBlock{Text=value==""?"—":value,FontSize=15.5,FontWeight=FontWeights.Bold,Foreground=Ink,Margin=new Thickness(0,4,0,3),TextTrimming=TextTrimming.CharacterEllipsis,ToolTip=value};
        if(status)main.Foreground=value.Contains("nghỉ",StringComparison.OrdinalIgnoreCase)?Ui.Brush("#DC2626"):Ui.Brush("#047857");
        stack.Children.Add(main);stack.Children.Add(new TextBlock{Text=detail==""?"Chưa khai báo":detail,FontSize=11,Foreground=Muted,TextTrimming=TextTrimming.CharacterEllipsis,ToolTip=detail});
        var tile=new Button{Content=row,Background=Ui.Brush("#F8FAFC"),BorderBrush=Ui.Brush("#E6EAF2"),BorderThickness=new Thickness(1),Padding=new Thickness(11,9,11,9),Margin=new Thickness(4,0,4,0),HorizontalContentAlignment=HorizontalAlignment.Stretch,ToolTip="Mở "+label.ToLowerInvariant()};
        if(section!=null)tile.Click+=(_,_)=>SelectSection(section,recordId);
        panel.Children.Add(tile);
    }
    void Section(Panel parent,string title,Field[] fields){
        var content=new StackPanel();parent.Children.Add(new Border{Background=Ui.Brush("#FAFBFD"),BorderBrush=Ui.Brush("#E6EAF2"),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(10),Padding=new Thickness(16,14,16,4),Margin=new Thickness(4,0,4,10),Child=content});
        var head=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(0,0,0,14)};
        head.Children.Add(new Border{Width=3,Height=15,Background=Accent,CornerRadius=new CornerRadius(2),Margin=new Thickness(0,0,8,0),VerticalAlignment=VerticalAlignment.Center});
        head.Children.Add(new TextBlock{Text=title,FontSize=14,FontWeight=FontWeights.SemiBold,Foreground=Ink});
        content.Children.Add(head);
        var grid=new UniformGrid{Columns=2};content.Children.Add(grid);
        foreach(var f in fields){
            if(role=="viewer"&&f.Key is "idNumber" or "idDate" or "idExpiryDate" or "taxCode" or "socialInsuranceNo" or "healthInsurancePlace" or "bankAccount" or "bank")continue;
            var p=new StackPanel{Margin=new Thickness(0,0,16,13)};p.Children.Add(new TextBlock{Text=f.Label,Foreground=Muted,FontSize=11});
            var value=f.Key=="managerId"?S(employee,"managerName"):S(employee,f.Key);
            p.Children.Add(new TextBlock{Text=value==""?"Chưa khai báo":Ui.FormatValue(f.Key,value),Foreground=value==""?Muted:Ink,FontSize=13,FontWeight=value==""?FontWeights.Normal:FontWeights.SemiBold,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,4,0,0)});
            grid.Children.Add(p);
        }
    }
    void AddTab(string key,string title,Func<UIElement> build,int? count=null){
        var label=new StackPanel{Orientation=Orientation.Horizontal};label.Children.Add(new TextBlock{Text=title,VerticalAlignment=VerticalAlignment.Center});
        if(count.HasValue){
            var hasItems=count.Value>0;
            label.Children.Add(new Border{Background=Ui.Brush(hasItems?"#EBF3FF":"#F1F5F9"),CornerRadius=new CornerRadius(9),Padding=new Thickness(6,1,6,1),Margin=new Thickness(5,0,0,0),Child=new TextBlock{Text=count.Value.ToString(),FontSize=10,FontWeight=hasItems?FontWeights.SemiBold:FontWeights.Normal,Foreground=Ui.Brush(hasItems?Ui.Accent:Ui.Muted)}});
        }
        lazyTabs.Add(key,build);
        tabs.Items.Add(new TabItem{Tag=key,Header=label,FontSize=12,Padding=new Thickness(10,11,10,11)});
    }
    static bool IsDirectSatelliteKind(string kind)=>kind is "dependents" or "assets" or "training" or "reviews" or "attendance";
    UIElement BuildRecordsTab(string kind){
        var data=Items(kind);var dock=new DockPanel{Margin=new Thickness(4,16,4,0)};
        var heading=new DockPanel{Margin=new Thickness(0,0,0,12)};DockPanel.SetDock(heading,Dock.Top);dock.Children.Add(heading);
        heading.Children.Add(new TextBlock{Text=Schema.Names.GetValueOrDefault(kind,kind),FontSize=16,FontWeight=FontWeights.SemiBold,Foreground=Ink});
        var toolbar=new WrapPanel{Margin=new Thickness(0,0,0,6)};DockPanel.SetDock(toolbar,Dock.Top);dock.Children.Add(toolbar);DataGrid grid=new(){RowHeight=44,ColumnHeaderHeight=40,HeadersVisibility=DataGridHeadersVisibility.Column,BorderThickness=new Thickness(0),Background=Brushes.White,AlternatingRowBackground=Brushes.White};grids[kind]=grid;
        JsonObject? Selected()=>grid.SelectedItem is DataRowView row?data.FirstOrDefault(x=>S(x,"id")==row["_id"].ToString()):null;
        var selection=Ui.Text(kind=="contracts"?"Chọn hợp đồng để xem thông tin liên quan":"",12,Ui.Muted);
        if(kind=="contracts"){
            selection.Margin=new Thickness(0,0,0,9);DockPanel.SetDock(selection,Dock.Top);dock.Children.Add(selection);
            grid.SelectionChanged+=(_,_)=>{
                var row=Selected();
                selection.Text=row==null?"Chọn hợp đồng để xem thông tin liên quan":string.Join("  ·  ",new[]{S(row,"number"),S(row,"state"),S(row,"endDate")==""?"":"Hết hạn "+Date(S(row,"endDate"))}.Where(value=>value!=""));
                selection.Foreground=row==null?Muted:Accent;
            };
        }
        if(role!="viewer"){
            if(kind=="files")toolbar.Children.Add(Action("+ Đính kèm tài liệu",()=>UploadAttachment(""),true));
            else if(IsDirectSatelliteKind(kind))toolbar.Children.Add(Action("+ Thêm mới",()=>EditSatelliteRecord(kind,null),true));
            else toolbar.Children.Add(Action("+ Thêm",()=>Flow(kind switch{"contracts"=>"contract","statuses"=>"transfer","salary"=>"salary","leaves"=>"leaveRequest","overtime"=>"overtimeRequest","advances"=>"advanceRequest",_=>"discipline"}),true));

            if(kind!="files"){
                if(IsDirectSatelliteKind(kind))toolbar.Children.Add(Action("Sửa bản ghi",()=>EditSatelliteRecord(kind,Selected()??throw new Exception("Chọn một bản ghi."))));
                else toolbar.Children.Add(Action(role=="admin"?"Sửa bản ghi":"Đề xuất điều chỉnh",()=>EditRecord(kind,Selected()??throw new Exception("Chọn một bản ghi."))));
            }
            if(kind=="contracts")toolbar.Children.Add(Action("Tái ký từ hợp đồng này",()=>Flow("contract",Selected()??throw new Exception("Chọn hợp đồng cần tái ký."),true)));
            if(kind=="reviews")toolbar.Children.Add(Action("Ký HĐ chính thức từ đánh giá",()=>Flow("contract")));
            if(kind!="files")toolbar.Children.Add(Action("Đính kèm vào bản ghi",()=>UploadAttachment(S(Selected()??throw new Exception("Chọn bản ghi để gắn tài liệu."),"id"))));
        }
        if(kind is "contracts" or "statuses" or "salary" or "discipline"){
            var printMenu=new ContextMenu();
            var mHtml=new MenuItem{Header="In / Lưu PDF (HTML chuẩn A4)"};mHtml.Click+=async(_,_)=>await Guard(()=>GenerateRecordDoc(kind,Selected()??throw new Exception("Chọn một bản ghi để xuất văn bản."),false));
            var mDocx=new MenuItem{Header="Xuất file Word (.docx)"};mDocx.Click+=async(_,_)=>await Guard(()=>GenerateRecordDoc(kind,Selected()??throw new Exception("Chọn một bản ghi để xuất văn bản."),true));
            printMenu.Items.Add(mHtml);printMenu.Items.Add(mDocx);
            var printBtn=new Button{Content="Xuất văn bản ▾",FontSize=12.5,FontWeight=FontWeights.SemiBold,Padding=new Thickness(12,8,12,8),MinHeight=34,Background=Ui.Brush(Ui.Mint),Foreground=Accent,ContextMenu=printMenu};
            printBtn.Click+=(_,_)=>{printMenu.PlacementTarget=printBtn;printMenu.Placement=PlacementMode.Bottom;printMenu.IsOpen=true;};
            toolbar.Children.Add(printBtn);
        }
        toolbar.Children.Add(Action(kind=="files"?"Tải xuống":"Tài liệu liên quan",async()=>{var row=Selected()??throw new Exception("Chọn một bản ghi.");if(kind=="files")await download(row);else ShowAttachments(S(row,"id"));}));
        if(kind is "contracts" or "statuses" or "salary" or "discipline" or "files"){
            var links=new ContextMenu();
            void Link(string label,Func<Task> open){var item=new MenuItem{Header=label};item.Click+=async(_,_)=>await Guard(open);links.Items.Add(item);}
            Link("Nghiệp vụ nguồn",()=>{var row=Selected()??throw new Exception("Chọn một bản ghi.");var key=kind=="files"?"recordId":kind=="contracts"?"predecessorId":"sourceRecordId";var id=S(row,key);if(id=="")throw new Exception("Bản ghi này được ghi nhận trực tiếp và không có nghiệp vụ nguồn.");return OpenLinkedRecord(id);});
            if(kind=="contracts"){
                Link("Công tác theo hợp đồng",()=>OpenLinked("workRecordId","công tác"));
                if(role!="viewer")Link("Lương theo hợp đồng",()=>OpenLinked("salaryRecordId","lương"));
            }
            Task OpenLinked(string field,string label){
                var row=Selected()??throw new Exception("Chọn hợp đồng.");var id=S(row,field);
                if(id=="")throw new Exception("Hợp đồng này chưa đồng bộ "+label+".");
                return OpenLinkedRecord(id);
            }
            var related=new Button{Content="Liên kết ▾",Background=Ui.Brush(Ui.Canvas),ContextMenu=links};
            related.Click+=(_,_)=>{links.PlacementTarget=related;links.Placement=PlacementMode.Bottom;links.IsOpen=true;};toolbar.Children.Add(related);
        }
        var cols=Schema.Columns(kind).Where(f=>f.Key!="employeeName").ToList();if(kind=="statuses")cols.Insert(1,new("eventType","Nghiệp vụ"));if(kind=="discipline")cols.Add(new("caseStatus","Tiến độ"));
        foreach(Button button in toolbar.Children)button.Margin=new Thickness(0,0,8,8);
        Fill(grid,data,cols);grid.MouseDoubleClick+=async(_,_)=>await Guard(async()=>{var row=Selected();if(row==null)return;if(kind=="files")await download(row);else if(role!="viewer"){if(IsDirectSatelliteKind(kind))await EditSatelliteRecord(kind,row);else await EditRecord(kind,row);}});
        var table=new Grid();table.Children.Add(grid);
        if(data.Count==0){var empty=new StackPanel{VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center,IsHitTestVisible=false,Margin=new Thickness(20,45,20,20)};empty.Children.Add(new TextBlock{Text="Chưa có bản ghi",FontSize=16,FontWeight=FontWeights.SemiBold,Foreground=Ink,TextAlignment=TextAlignment.Center});empty.Children.Add(new TextBlock{Text=role=="viewer"?"Dữ liệu sẽ xuất hiện khi hồ sơ được cập nhật.":kind=="files"?"Đính kèm tài liệu để hoàn thiện hồ sơ nhân viên.":"Thêm bản ghi để theo dõi đầy đủ vòng đời nhân sự.",FontSize=12,Foreground=Muted,Margin=new Thickness(0,7,0,0),TextWrapping=TextWrapping.Wrap,TextAlignment=TextAlignment.Center});table.Children.Add(empty);}
        dock.Children.Add(new Border{BorderBrush=Line,BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(8),Child=table});return dock;
    }
    static void Fill(DataGrid grid,List<JsonObject> data,IEnumerable<Field> fields){
        var dt=new DataTable();dt.Columns.Add("_id");var columns=fields.ToList();
        foreach(var f in columns){dt.Columns.Add(f.Key);grid.Columns.Add(Ui.Column(f));}
        foreach(var r in data)dt.Rows.Add(new object[]{S(r,"id")}.Concat(columns.Select(f=>(object)(f.Key.EndsWith("At",StringComparison.Ordinal)?ApprovalPresentation.Stamp(S(r,f.Key)):S(r,f.Key)))).ToArray());grid.ItemsSource=dt.DefaultView;
    }
    UIElement BuildTimeline(){
        var stack=new StackPanel{Margin=new Thickness(18,20,18,8)};
        stack.Children.Add(new TextBlock{Text="Quá trình công tác & hành trình nhân sự",FontSize=17,FontWeight=FontWeights.SemiBold,Foreground=Ink,Margin=new Thickness(0,0,0,5)});
        stack.Children.Add(new TextBlock{Text="Theo dõi các thay đổi và mở trực tiếp nghiệp vụ liên quan.",FontSize=12,Foreground=Muted,Margin=new Thickness(0,0,0,20)});
        var history=Items("timeline");
        foreach(var row in history){
            var k=S(row,"kind");var item=new DockPanel{Margin=new Thickness(0,0,0,12)};stack.Children.Add(item);
            var marker=new Border{Width=10,Height=10,CornerRadius=new CornerRadius(5),Background=Accent,Margin=new Thickness(0,18,16,0),VerticalAlignment=VerticalAlignment.Top};DockPanel.SetDock(marker,Dock.Left);item.Children.Add(marker);
            var content=new StackPanel();content.Children.Add(new TextBlock{Text=Date(S(row,"date"))+ (S(row,"future")==""?"":"  ·  "+S(row,"future")),FontSize=11,FontWeight=FontWeights.SemiBold,Foreground=Muted,Margin=new Thickness(0,0,0,5)});
            var button=Action(S(row,"title")+"  →",()=>{SelectSection(k,S(row,"id"));return Task.CompletedTask;});button.HorizontalAlignment=HorizontalAlignment.Left;button.Background=Brushes.Transparent;button.Foreground=Accent;button.Padding=new Thickness(0,3,0,3);button.MinHeight=26;button.Margin=new Thickness(0);content.Children.Add(button);
            content.Children.Add(new TextBlock{Text=S(row,"detail"),Foreground=Muted,FontSize=12,Margin=new Thickness(0,5,0,0),TextWrapping=TextWrapping.Wrap});
            item.Children.Add(new Border{Background=Canvas,CornerRadius=new CornerRadius(8),Padding=new Thickness(16,12,16,12),Child=content});
        }
        if(history.Count==0)stack.Children.Add(new Border{Background=Canvas,CornerRadius=new CornerRadius(10),Padding=new Thickness(24),Child=new TextBlock{Text="Chưa ghi nhận nghiệp vụ. Thêm hợp đồng hoặc quá trình công tác để bắt đầu lịch sử.",Foreground=Muted,TextWrapping=TextWrapping.Wrap}});
        return new ScrollViewer{Content=stack,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
    }
    async Task<JsonObject> GetOrganization()=>(await api("organization",null,null)).AsObject();
    async Task EditPersonal(){
        var raw=(await api("record/"+employeeId,null,null)).AsObject();
        List<JsonObject> allEmps=[];
        try{allEmps=(await api("records/employees",null,null)).AsArray().OfType<JsonObject>().ToList();}catch{}
        var form=new EditWindow("personal",raw,allEmps,rules,false,async b=>{await api("records/employees",HttpMethod.Post,b);}){Owner=this,Title="Thông tin cá nhân · "+S(employee,"name")};
        if(form.ShowDialog()==true)await Reload();
    }
    async Task EditSatelliteRecord(string kind,JsonObject? existing){
        var raw=existing==null?new JsonObject():(await api("record/"+S(existing,"id"),null,null)).AsObject();
        if(existing==null){
            raw["employeeId"]=employeeId;
            var todayStr=DateTime.UtcNow.AddHours(7).ToString("yyyy-MM-dd");
            if(kind=="dependents"){raw["isEmergencyContact"]="Có";}
            else if(kind=="assets"){raw["assignedDate"]=todayStr;raw["status"]="Đang sử dụng";raw["condition"]="Mới";}
            else if(kind=="attendance"){raw["period"]=DateTime.UtcNow.AddHours(7).ToString("yyyy-MM");raw["shiftName"]="Hành chính (8h)";raw["standardDays"]=rules["standardWorkDays"]?.ToString()??"26";raw["workedDays"]=raw["standardDays"]?.ToString()??"26";raw["status"]="Nháp";}
            else if(kind=="training"){raw["startDate"]=todayStr;raw["recordType"]="Chứng chỉ hành nghề";raw["result"]="Đạt";}
            else if(kind=="reviews"){raw["reviewDate"]=todayStr;raw["reviewType"]=S(employee,"status")=="Thử việc"?"Đánh giá thử việc":"Đánh giá KPI tháng";raw["period"]=DateTime.Today.ToString("yyyy-MM",CultureInfo.InvariantCulture);raw["payrollPeriod"]=DateTime.Today.ToString("yyyy-MM",CultureInfo.InvariantCulture);}
        }
        var form=new EditWindow(kind,raw,[employee],rules,false,async b=>{b["employeeId"]=employeeId;await api("records/"+kind,HttpMethod.Post,b);}){Owner=this,Title=(existing==null?"Thêm ":"Sửa ")+Schema.Names.GetValueOrDefault(kind,kind)+" · "+S(employee,"code")};
        if(form.ShowDialog()==true){activeTab=kind;await Reload();}
    }
    public async Task Flow(string operation,JsonObject? source=null,bool renew=false){
        if(role=="viewer")throw new InvalidOperationException("Tài khoản chỉ xem không tạo nghiệp vụ.");
        var value=new JsonObject();foreach(var k in new[]{"department","departmentId","position","positionId","status","currentSalary","baseSalary","kpi","allowance"})value[k]=employee[k]?.DeepClone();
        var todayStr=DateTime.UtcNow.AddHours(7).ToString("yyyy-MM-dd");
        value["effectiveDate"]=todayStr;value["syncWork"]="Không";value["syncSalary"]="Không";value["closeContracts"]="Không";value["eventType"]="Điều chuyển";value["recordType"]="Kỷ luật / Sự cố";value["caseStatus"]="Đang xác minh";value["eventDate"]=todayStr;
        JsonObject? original=null;
        if(operation=="contract"){
            value["type"]="Xác định thời hạn";value["signed"]="Chưa ký";value["startDate"]=todayStr;value["endDate"]=Calculations.ContractEnd(DateTime.Today,12,S(rules,"termMode")).ToString("yyyy-MM-dd");
            if(source!=null){var raw=(await api("record/"+S(source,"id"),null,null)).AsObject();foreach(var(k,v)in raw)value[k]=v?.DeepClone();
                if(renew){
                    foreach(var k in new[]{"id","version","workRecordId","salaryRecordId","workflowId","terminated","terminationDate","terminationReason","terminationSourceId"})value.Remove(k);
                    value["predecessorId"]=S(raw,"id");value["number"]="";value["signed"]="Chưa ký";value["signedDate"]="";
                    var start=DateTime.TryParseExact(S(raw,"endDate"),"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var end)?end.AddDays(1):DateTime.Today;
                    value["startDate"]=start.ToString("yyyy-MM-dd");value["type"]=S(raw,"type");value["endDate"]=S(raw,"type")=="Không xác định thời hạn"?"":Calculations.ContractEnd(start,12,S(rules,"termMode")).ToString("yyyy-MM-dd");
                }else{
                    original=raw;value["syncWork"]=S(raw,"workRecordId")==""?"Không":"Có";value["syncSalary"]=S(raw,"salaryRecordId")==""?"Không":"Có";
                    if(S(raw,"salaryRecordId")!=""){var linked=Items("salary").FirstOrDefault(x=>S(x,"id")==S(raw,"salaryRecordId"));if(linked!=null)foreach(var k in new[]{"currentSalary","baseSalary","kpi","allowance"})value[k]=linked[k]?.DeepClone();}
                }
            }
        }else if(operation=="leaveRequest"){
            value["leaveType"]="Phép năm";value["startDate"]=todayStr;value["endDate"]=todayStr;value["days"]="1";value["paid"]="Có";
            if(source!=null){original=(await api("record/"+S(source,"id"),null,null)).AsObject();foreach(var(k,v)in original)value[k]=v?.DeepClone();}
        }else if(operation=="overtimeRequest"){
            value["workDate"]=todayStr;value["otType"]="Ngày thường (150%)";value["hours"]="2";
            if(source!=null){original=(await api("record/"+S(source,"id"),null,null)).AsObject();foreach(var(k,v)in original)value[k]=v?.DeepClone();}
        }else if(operation=="advanceRequest"){
            value["requestDate"]=todayStr;value["deductPeriod"]=DateTime.UtcNow.AddHours(7).ToString("yyyy-MM");value["amount"]="2000000";
            if(source!=null){original=(await api("record/"+S(source,"id"),null,null)).AsObject();foreach(var(k,v)in original)value[k]=v?.DeepClone();}
        }else if(operation=="discipline"&&source!=null){original=(await api("record/"+S(source,"id"),null,null)).AsObject();foreach(var(k,v)in original)value[k]=v?.DeepClone();}
        var requestId=Guid.NewGuid().ToString();var expected=employee["version"]!.DeepClone();var title=operation=="contract"&&renew?"Tái ký hợp đồng":ApprovalPresentation.OperationName(operation);var submitted=false;
        JsonNode? saved=null;
        var organization=operation is "contract" or "transfer"?await GetOrganization():null;
        var warnings=new List<string>();
        if(operation=="leave"){
            var unreturned=Items("assets").Where(a=>S(a,"status") is "" or "Đang sử dụng").ToList();
            if(unreturned.Count>0)warnings.Add($"Nhân sự đang giữ {unreturned.Count} tài sản chưa thu hồi: {string.Join(", ",unreturned.Select(a=>S(a,"assetCode")+" ("+S(a,"assetName")+")"))}. Hệ thống sẽ tự thêm vào danh sách thu hồi.");
            var commitments=Items("training").Where(t=>S(t,"commitmentEndDate")!=""&&string.CompareOrdinal(S(t,"commitmentEndDate"),todayStr)>=0).ToList();
            foreach(var tr in commitments)warnings.Add($"Còn cam kết đào tạo “{S(tr,"courseName")}” đến ngày {Date(S(tr,"commitmentEndDate"))} (chi phí: {Money(S(tr,"cost"))}).");
            var pendingAdv=Items("advances").Where(a=>S(a,"status")=="Đã duyệt").ToList();
            if(pendingAdv.Count>0)warnings.Add($"Còn {pendingAdv.Count} khoản tạm ứng lương chưa khấu trừ (tổng {Money(pendingAdv.Sum(a=>decimal.TryParse(S(a,"amount"),NumberStyles.Number,CultureInfo.InvariantCulture,out var v)?v:0m).ToString(CultureInfo.InvariantCulture))}).");
        }
        var form=new EditWindow(operation+"Flow",value,[],rules,false,async b=>{
            var review=new WorkflowReviewWindow(role,operation,title+" · "+S(employee,"name"),b,employee,original,warnings){Owner=OwnedWindows.Cast<Window>().LastOrDefault()??this};
            if(review.ShowDialog()!=true)throw new Exception("Chưa xác nhận lưu. Bạn có thể tiếp tục chỉnh sửa.");
            submitted=review.SubmitForApproval;
            saved=await api(submitted?"approvals":"workflows",HttpMethod.Post,new JsonObject{["operation"]=operation,["requestId"]=requestId,["employeeId"]=employeeId,["expectedEmployeeVersion"]=expected.DeepClone(),["data"]=b.DeepClone(),["title"]=title});
        },organization:organization){Owner=this,Title=(role=="hr"?"Đề xuất · ":"")+title+" · "+S(employee,"code")};
        if(form.ShowDialog()==true){
            var section=submitted?"approvals":operation switch{"contract"=>"contracts","transfer" or "leave"=>"statuses","salary"=>"salary","leaveRequest"=>"leaves","overtimeRequest"=>"overtime","advanceRequest"=>"advances",_=>"discipline"};
            await Reload();
            var recordId=submitted?saved?["id"]?.ToString():(saved?["recordIds"] as JsonArray)?.Select(node=>node?.ToString())
                .FirstOrDefault(id=>id!=null&&linkedRecords.TryGetValue(id,out var link)&&link.Section==section);
            SelectSection(section,recordId);
            if(submitted)MessageBox.Show(this,"Đã gửi đề xuất. Hồ sơ và các nghiệp vụ liên kết sẽ được cập nhật khi quản trị viên phê duyệt.","Đề xuất nhân sự",MessageBoxButton.OK,MessageBoxImage.Information);
        }
    }
    async Task EditRecord(string kind,JsonObject row){
        if(kind=="contracts"){await Flow("contract",row);return;}
        if(kind=="leaves"){await Flow("leaveRequest",row);return;}
        if(kind=="overtime"){await Flow("overtimeRequest",row);return;}
        if(kind=="advances"){await Flow("advanceRequest",row);return;}
        var raw=(await api("record/"+S(row,"id"),null,null)).AsObject();
        if(S(raw,"sourceRecordId")!=""){
            if(linkedRecords.TryGetValue(S(raw,"sourceRecordId"),out var link)&&link.Section=="contracts"){await Flow("contract",link.Row);return;}
            if(role=="admin")throw new Exception("Bản ghi sinh từ quyết định công tác. Thực hiện một lần điều chỉnh mới để giữ lịch sử.");
        }
        if(role=="hr"){
            if(kind=="discipline"){await Flow("discipline",raw);return;}
            if(MessageBox.Show(this,"Lập đề xuất điều chỉnh mới theo ngày hiệu lực. Bản ghi lịch sử đang chọn được giữ nguyên.","Đề xuất điều chỉnh",MessageBoxButton.OKCancel,MessageBoxImage.Information)!=MessageBoxResult.OK)return;
            await Flow(kind=="salary"?"salary":"transfer");return;
        }
        var organization=kind=="statuses"?await GetOrganization():null;
        var form=new EditWindow(kind=="discipline"?"disciplineFlow":kind,raw,[employee],rules,false,async b=>{b["employeeId"]=employeeId;await api("records/"+kind,HttpMethod.Post,b);},organization:organization){Owner=this,Title="Điều chỉnh bản ghi · "+S(employee,"name")};if(form.ShowDialog()==true)await Reload();
    }
    async Task OpenApprovals(string? selectedId=null){
        var window=new ApprovalWindow(role,api,employeeId:employeeId,selectedApprovalId:selectedId){Owner=this};
        await window.ShowEmployeeApprovals(dossier);window.ShowDialog();
        if(window.Changed){activeTab="approvals";await Reload();}
    }
    UIElement BuildApprovalsTab(){
        var data=Items("approvals");var panel=new DockPanel{Margin=new Thickness(4,16,4,0)};var header=new StackPanel();DockPanel.SetDock(header,Dock.Top);panel.Children.Add(header);
        header.Children.Add(new TextBlock{Text=role=="admin"?"Đề xuất liên quan đến nhân viên":"Đề xuất của bạn cho nhân viên này",FontSize=16,FontWeight=FontWeights.SemiBold,Foreground=Ink});
        header.Children.Add(new TextBlock{Text="Theo dõi người đề xuất, nội dung và kết quả xử lý. Đề xuất chờ duyệt chưa thay đổi hồ sơ.",Foreground=Muted,FontSize=12,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,6,0,12)});
        var grid=new DataGrid{RowHeight=48};grids["approvals"]=grid;
        JsonObject? Selected()=>grid.SelectedItem is DataRowView r?data.FirstOrDefault(x=>S(x,"id")==r["_id"].ToString()):null;
        var open=Action(role=="admin"?"Mở & xử lý đề xuất":"Mở đề xuất",()=>OpenApprovals(Selected() is JsonObject r?S(r,"id"):null),true);open.HorizontalAlignment=HorizontalAlignment.Left;open.Margin=new Thickness(0,0,0,14);header.Children.Add(open);
        Fill(grid,data,[new("title","Nội dung"),new("status","Trạng thái"),new("createdBy","Người đề xuất"),new("createdAt","Ngày gửi"),new("reviewedBy","Người xử lý"),new("comment","Ý kiến")]);
        grid.MouseDoubleClick+=async(_,_)=>{if(Selected() is JsonObject row)await Guard(()=>OpenApprovals(S(row,"id")));};panel.Children.Add(grid);return panel;
    }
    UIElement BuildTasksTab(){
        var data=Items("tasks");var panel=new DockPanel{Margin=new Thickness(4,16,4,0)};var header=new StackPanel();DockPanel.SetDock(header,Dock.Top);panel.Children.Add(header);
        header.Children.Add(new TextBlock{Text="Tiếp nhận & bàn giao",FontSize=16,FontWeight=FontWeights.SemiBold,Foreground=Ink});
        var complete=data.Count(x=>S(x,"status")=="Hoàn tất");header.Children.Add(new TextBlock{Text=$"Hoàn tất {complete}/{data.Count} công việc. Mỗi công việc có hạn xử lý, người phụ trách và nghiệp vụ nguồn.",Foreground=Muted,FontSize=12,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,6,0,12)});
        var grid=new DataGrid{RowHeight=48};grids["tasks"]=grid;
        async Task OpenTasks(){
            var target=(grid.SelectedItem as DataRowView)?["_id"]?.ToString();
            var window=new TaskBoardWindow(role,api,employeeId){Owner=this};
            window.ShowEmployeeTasks(employee,data);window.SelectTask(target);window.ShowDialog();
            if(window.Changed){activeTab="tasks";await Reload();}
        }
        var actions=new WrapPanel{Margin=new Thickness(0,0,0,14)};header.Children.Add(actions);actions.Children.Add(Action("Mở công việc",OpenTasks,true));
        actions.Children.Add(Action("Mở nghiệp vụ nguồn",()=>{if(grid.SelectedItem is not DataRowView selected)throw new Exception("Chọn một công việc.");var row=data.First(x=>S(x,"id")==selected["_id"].ToString());var sourceId=S(row,"linkedRecordId");if(sourceId=="")throw new Exception("Công việc này được tạo thủ công và không có nghiệp vụ nguồn.");return OpenLinkedRecord(sourceId);}));
        Fill(grid,data,[new("title","Công việc"),new("status","Trạng thái"),new("dueDate","Hạn xử lý"),new("assignee","Người phụ trách")]);grid.MouseDoubleClick+=async(_,_)=>await Guard(OpenTasks);panel.Children.Add(grid);return panel;
    }
    async Task UploadAttachment(string recordId){if(recordId==""){var choices=new List<(string Id,string Label)>{("","Hồ sơ nhân viên (chung)")};foreach(var k in new[]{"contracts","statuses","salary","discipline","leaves","overtime","advances","assets","training","reviews"})foreach(var r in Items(k))choices.Add((S(r,"id"),Schema.Names.GetValueOrDefault(k,k)+" · "+(S(r,"number")!=""?S(r,"number"):S(r,"assetCode")!=""?S(r,"assetCode"):S(r,"courseName")!=""?S(r,"courseName"):S(r,"effectiveDate")!=""?S(r,"effectiveDate"):S(r,"workDate")!=""?S(r,"workDate"):S(r,"requestDate")!=""?S(r,"requestDate"):S(r,"startDate")!=""?S(r,"startDate"):S(r,"title"))));var dialog=new Window{Owner=this,Title="Gắn tài liệu vào nghiệp vụ",Icon=Ui.AppIcon,Width=620,Height=230,WindowStartupLocation=WindowStartupLocation.CenterOwner};var panel=new StackPanel{Margin=new Thickness(24)};dialog.Content=panel;panel.Children.Add(new TextBlock{Text="Tài liệu thuộc hồ sơ / hợp đồng / quyết định nào?"});var select=new ComboBox{ItemsSource=choices.Select(x=>x.Label).ToList(),SelectedIndex=0};panel.Children.Add(select);var choose=new Button{Content="Chọn file và tải lên"};choose.Click+=(_,_)=>dialog.DialogResult=true;panel.Children.Add(choose);if(dialog.ShowDialog()!=true)return;recordId=choices[select.SelectedIndex].Id;}await upload(employeeId,recordId);activeTab="files";await Reload();}
    void ShowAttachments(string recordId){var files=Items("files").Where(x=>S(x,"recordId")==recordId).ToList();if(files.Count==0){MessageBox.Show(this,"Chưa có tài liệu gắn với bản ghi này. Dùng nút Đính kèm vào bản ghi.");return;}var window=new Window{Owner=this,Title="Tài liệu liên quan",Icon=Ui.AppIcon,Width=680,Height=400,WindowStartupLocation=WindowStartupLocation.CenterOwner};var panel=new StackPanel{Margin=new Thickness(24)};window.Content=new ScrollViewer{Content=panel};foreach(var f in files){var button=new Button{Content=S(f,"name")};button.Click+=async(_,_)=>{try{await download(f);}catch(Exception ex){MessageBox.Show(window,ex.Message);}};panel.Children.Add(button);}window.ShowDialog();}
    Task ExportDossier(){var dialog=new SaveFileDialog{Filter="Excel|*.xlsx",FileName=S(employee,"code")+"-ho-so.xlsx"};if(dialog.ShowDialog()==true){DossierExport.Write(dialog.FileName,dossier);}return Task.CompletedTask;}
    async Task ExportPdf(){
        var dialog=new SaveFileDialog{Filter="Tệp PDF|*.pdf",FileName=EmployeeProfilePdf.BuildSafeFileName(employee)};
        if(dialog.ShowDialog()!=true)return;
        var snapshot=(JsonObject)dossier.DeepClone();
        var appName=AppName;
        var privileged=role!="viewer";
        var logo=Ui.AppLogoBytes;
        await Task.Run(()=>EmployeeProfilePdf.Write(dialog.FileName,snapshot,appName,privileged,logo));
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(dialog.FileName){UseShellExecute=true});
        MessageBox.Show(this,$"Đã xuất hồ sơ nhân sự PDF chuẩn A4:\n{dialog.FileName}",appName,MessageBoxButton.OK,MessageBoxImage.Information);
    }
    Task PrintDossier(){var temp=Path.Combine(Path.GetTempPath(),$"ho-so-{S(employee,"code")}-{Guid.NewGuid():N}.html");DossierExport.WritePrintableProfileHtml(temp,dossier,AppName,role!="viewer");System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(temp){UseShellExecute=true});return Task.CompletedTask;}
    Task GenerateCertificate(bool docx){
        if(docx){
            var dlg=new SaveFileDialog{Filter="Word Document|*.docx",FileName=$"Xac-nhan-cong-tac-{S(employee,"code")}.docx"};
            if(dlg.ShowDialog()==true){DocumentTemplates.WriteEmploymentCertificate(dlg.FileName,employee,AppName,true);MessageBox.Show(this,"Đã xuất Giấy xác nhận công tác (.docx).","Văn bản nhân sự",MessageBoxButton.OK,MessageBoxImage.Information);}
        }else{
            var temp=Path.Combine(Path.GetTempPath(),$"xac-nhan-cong-tac-{S(employee,"code")}-{Guid.NewGuid():N}.html");
            DocumentTemplates.WriteEmploymentCertificate(temp,employee,AppName,false);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(temp){UseShellExecute=true});
        }
        return Task.CompletedTask;
    }
    Task GenerateRecordDoc(string kind,JsonObject record,bool docx){
        var slug=kind=="contracts"?"Hop-dong":kind=="statuses"?"Quyet-dinh-cong-tac":kind=="salary"?"Quyet-dinh-luong":"Quyet-dinh-KTKL";
        if(docx){
            var dlg=new SaveFileDialog{Filter="Word Document|*.docx",FileName=$"{slug}-{S(employee,"code")}.docx"};
            if(dlg.ShowDialog()==true){
                if(kind=="contracts")DocumentTemplates.WriteContractDocument(dlg.FileName,employee,record,AppName,true);
                else DocumentTemplates.WriteDecisionDocument(dlg.FileName,kind,employee,record,AppName,true);
                MessageBox.Show(this,"Đã xuất văn bản Word (.docx) thành công.","Văn bản nhân sự",MessageBoxButton.OK,MessageBoxImage.Information);
            }
        }else{
            var temp=Path.Combine(Path.GetTempPath(),$"{slug}-{S(employee,"code")}-{Guid.NewGuid():N}.html");
            if(kind=="contracts")DocumentTemplates.WriteContractDocument(temp,employee,record,AppName,false);
            else DocumentTemplates.WriteDecisionDocument(temp,kind,employee,record,AppName,false);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(temp){UseShellExecute=true});
        }
        return Task.CompletedTask;
    }
}
