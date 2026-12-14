using System.Data;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;

namespace BaoLai.Client;

public sealed class OrganizationWindow : Window {
    readonly string role;
    readonly Func<string,HttpMethod?,JsonNode?,Task<JsonNode>> api;
    readonly Func<string,Task>? openDepartment;
    readonly Func<string,Task>? openEmployee;
    readonly TreeView tree=new(){BorderThickness=new Thickness(0),Background=Brushes.White,Padding=new Thickness(4)};
    readonly TreeView orgChartTree=new(){BorderThickness=new Thickness(0),Background=Brushes.White,Padding=new Thickness(8)};
    readonly TreeView reportingTree=new(){BorderThickness=new Thickness(0),Background=Brushes.White,Padding=new Thickness(8)};
    readonly DataGrid positionsGrid=new(){RowHeight=48};
    readonly StackPanel departmentDetails=new();
    readonly TextBlock feedback=new(){TextWrapping=TextWrapping.Wrap,FontSize=12,Margin=new Thickness(0,10,0,0)};
    readonly TextBlock counts=new(){Foreground=Ui.Brush("#62718A"),FontSize=12};
    readonly TextBox search=new(){Margin=new Thickness(0,0,12,0),MinWidth=180};
    readonly CheckBox showInactive=new(){Content="Hiện mục ngừng theo dõi",IsChecked=true,VerticalAlignment=VerticalAlignment.Center};
    List<JsonObject> departments=[],positions=[],orgEmployees=[];
    List<string> legacyDepartments=[],legacyPositions=[];
    string selectedDepartmentId="";
    bool refreshing,busy;
    public bool CanAutoRefresh=>!refreshing&&!busy;

    public OrganizationWindow(string role,Func<string,HttpMethod?,JsonNode?,Task<JsonNode>> api,Func<string,Task>? openDepartment=null,Func<string,Task>? openEmployee=null){
        this.role=role;this.api=api;this.openDepartment=openDepartment;this.openEmployee=openEmployee;
        Style=(Style)Application.Current.FindResource(typeof(Window));Title="Cơ cấu tổ chức & sơ đồ nhân sự";
        Width=1240;Height=830;MinWidth=960;MinHeight=600;MaxWidth=SystemParameters.WorkArea.Width;MaxHeight=SystemParameters.WorkArea.Height;
        Background=Ui.Brush(Ui.Canvas);WindowStartupLocation=WindowStartupLocation.CenterOwner;Icon=Ui.AppIcon;
        var shell=new DockPanel{Background=Ui.Brush(Ui.Canvas)};Content=shell;
        var topBanner=new Border{Background=Brushes.White,BorderBrush=Ui.Brush(Ui.Line),BorderThickness=new Thickness(0,0,0,1),Padding=new Thickness(22,14,22,12),Effect=Ui.SoftShadow(10,1,0.04)};
        DockPanel.SetDock(topBanner,Dock.Top);shell.Children.Add(topBanner);
        var header=new StackPanel();topBanner.Child=header;
        var titleRow=new DockPanel();header.Children.Add(titleRow);
        var topActions=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Center};DockPanel.SetDock(topActions,Dock.Right);titleRow.Children.Add(topActions);
        topActions.Children.Add(Button("↻  Làm mới",Reload));
        if(role=="admin")topActions.Children.Add(Button("Chuẩn hóa từ hồ sơ",Adopt,true));
        var modIcon=Ui.IconBadge("\uE902","#4F46E5","#EEF2FF",40,18,11);modIcon.Margin=new Thickness(0,0,12,0);DockPanel.SetDock(modIcon,Dock.Left);titleRow.Children.Add(modIcon);
        var titleStack=new StackPanel{VerticalAlignment=VerticalAlignment.Center};titleRow.Children.Add(titleStack);
        titleStack.Children.Add(Ui.Text($"{Ui.AppName.ToUpperInvariant()}  /  PHÒNG BAN · VỊ TRÍ · SƠ ĐỒ TỔ CHỨC",10,"#4F46E5",true));
        titleStack.Children.Add(Ui.Text("Cơ cấu tổ chức & Sơ đồ Org Chart",20,Ui.Ink,true));
        titleStack.Children.Add(new TextBlock{Text="Dùng chung phòng ban, vị trí công việc và tuyến báo cáo quản lý trực tiếp từ hồ sơ nhân sự gốc.",Foreground=Ui.Brush(Ui.Muted),FontSize=11.5,Margin=new Thickness(0,2,0,0),TextWrapping=TextWrapping.Wrap});
        header.Children.Add(feedback);
        var root=new DockPanel{Margin=new Thickness(20,12,20,16)};shell.Children.Add(root);
        var footer=new DockPanel{Margin=new Thickness(0,10,0,0)};DockPanel.SetDock(footer,Dock.Bottom);root.Children.Add(footer);footer.Children.Add(counts);

        var mainTabs=new TabControl{BorderThickness=new Thickness(0),Background=Brushes.Transparent};
        root.Children.Add(mainTabs);

        // Tab 1: Danh mục Phòng ban & Vị trí (original structure preserved)
        var body=new Grid{Margin=new Thickness(0,10,0,0)};body.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(320)});body.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(16)});body.ColumnDefinitions.Add(new ColumnDefinition());
        var left=new DockPanel();body.Children.Add(Ui.Card(left,new Thickness(16)));
        var leftTop=new StackPanel{Margin=new Thickness(0,0,0,8)};DockPanel.SetDock(leftTop,Dock.Top);left.Children.Add(leftTop);leftTop.Children.Add(Ui.Text("Phòng ban / đơn vị",16,bold:true));
        if(role=="admin"){var add=Button("+ Thêm phòng ban",()=>EditEntry("departments",null),true);add.Margin=new Thickness(0,12,0,10);leftTop.Children.Add(add);}
        showInactive.FontSize=11;showInactive.Margin=new Thickness(0,6,0,8);leftTop.Children.Add(showInactive);left.Children.Add(tree);
        var itemStyle=new Style(typeof(TreeViewItem));itemStyle.Setters.Add(new Setter(TreeViewItem.PaddingProperty,new Thickness(4,7,4,7)));tree.ItemContainerStyle=itemStyle;
        var right=new DockPanel();Grid.SetColumn(right,2);body.Children.Add(right);
        var departmentCard=Ui.Card(departmentDetails,new Thickness(20));departmentCard.Margin=new Thickness(0,0,0,16);DockPanel.SetDock(departmentCard,Dock.Top);right.Children.Add(departmentCard);
        var positionPanel=new DockPanel();right.Children.Add(Ui.Card(positionPanel,new Thickness(16)));
        var positionTop=new DockPanel{Margin=new Thickness(0,0,0,12)};DockPanel.SetDock(positionTop,Dock.Top);positionPanel.Children.Add(positionTop);var positionActions=new WrapPanel();DockPanel.SetDock(positionActions,Dock.Right);positionTop.Children.Add(positionActions);
        if(role=="admin"){
            positionActions.Children.Add(Button("+ Thêm vị trí",()=>EditEntry("positions",null),true));
            positionActions.Children.Add(Button("Sửa vị trí",async()=>{var row=SelectedPosition()??throw new InvalidOperationException("Chọn một vị trí trong danh sách.");await EditEntry("positions",row);}));
            positionActions.Children.Add(Button("Đổi trạng thái",async()=>{var row=SelectedPosition()??throw new InvalidOperationException("Chọn một vị trí trong danh sách.");await Toggle("positions",row);}));
        }
        positionTop.Children.Add(Ui.Text("Vị trí công việc",16,bold:true));
        search.ToolTip="Tìm theo mã, tên hoặc phòng ban của vị trí";DockPanel.SetDock(search,Dock.Top);positionPanel.Children.Add(search);search.Margin=new Thickness(0,0,0,12);
        positionsGrid.Columns.Add(Ui.Column(new Field("code","Mã")));positionsGrid.Columns.Add(Ui.Column(new Field("name","Vị trí công việc")));positionsGrid.Columns.Add(Ui.Column(new Field("departmentName","Phạm vi")));positionsGrid.Columns.Add(Ui.Column(new Field("state","Trạng thái")));positionPanel.Children.Add(positionsGrid);
        positionsGrid.MouseDoubleClick+=async(_,_)=>{if(role=="admin"&&SelectedPosition() is JsonObject row)await Guard(()=>EditEntry("positions",row));};
        mainTabs.Items.Add(new TabItem{Header="Danh mục Phòng ban & Vị trí",Content=body,Padding=new Thickness(14,8,14,8)});

        // Tab 2: Sơ đồ tổ chức (Org Chart by Department + Direct Reporting Tree)
        var orgGrid=new Grid{Margin=new Thickness(0,10,0,0)};
        orgGrid.ColumnDefinitions.Add(new ColumnDefinition());orgGrid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(16)});orgGrid.ColumnDefinitions.Add(new ColumnDefinition());
        orgChartTree.ItemContainerStyle=itemStyle;reportingTree.ItemContainerStyle=itemStyle;
        var deptChartDock=new DockPanel();
        var deptChartHead=new StackPanel{Margin=new Thickness(0,0,0,10)};DockPanel.SetDock(deptChartHead,Dock.Top);deptChartDock.Children.Add(deptChartHead);
        deptChartHead.Children.Add(Ui.Text("Sơ đồ theo Phòng ban & Trưởng bộ phận",15,bold:true));
        deptChartHead.Children.Add(Ui.Text("Nhấp đúp vào tên nhân viên để mở thẳng hồ sơ nhân sự.",11,"#62718A"));
        deptChartDock.Children.Add(orgChartTree);
        orgGrid.Children.Add(Ui.Card(deptChartDock,new Thickness(16)));

        var repDock=new DockPanel();
        var repHead=new StackPanel{Margin=new Thickness(0,0,0,10)};DockPanel.SetDock(repHead,Dock.Top);repDock.Children.Add(repHead);
        repHead.Children.Add(Ui.Text("Sơ đồ theo Tuyến quản lý trực tiếp",15,bold:true));
        repHead.Children.Add(Ui.Text("Dựng tự động từ trường “Quản lý trực tiếp” trong Hồ sơ nhân sự.",11,"#62718A"));
        repDock.Children.Add(reportingTree);
        var repCard=Ui.Card(repDock,new Thickness(16));Grid.SetColumn(repCard,2);orgGrid.Children.Add(repCard);
        orgChartTree.MouseDoubleClick+=async(_,_)=>await OpenSelectedEmployee(orgChartTree);
        reportingTree.MouseDoubleClick+=async(_,_)=>await OpenSelectedEmployee(reportingTree);
        mainTabs.Items.Add(new TabItem{Header="Sơ đồ tổ chức (Org Chart)",Content=orgGrid,Padding=new Thickness(14,8,14,8)});

        tree.SelectedItemChanged+=(_,_)=>{if(refreshing)return;selectedDepartmentId=(tree.SelectedItem as TreeViewItem)?.Tag?.ToString()??"";RenderDepartment();FilterPositions();};
        search.TextChanged+=(_,_)=>FilterPositions();showInactive.Checked+=(_,_)=>RenderTree();showInactive.Unchecked+=(_,_)=>RenderTree();
        RenderDepartment();
    }
    static string S(JsonObject value,string key)=>value[key]?.ToString()??"";
    static bool Active(JsonObject value)=>S(value,"active") is not("false" or "False" or "0");
    static List<JsonObject> Entries(JsonObject value,string key)=>(value[key] as JsonArray)?.OfType<JsonObject>().ToList()??[];
    Button Button(string label,Func<Task> action,bool primary=false){var b=new Button{Content=label,FontSize=12,Padding=new Thickness(12,9,12,9),Margin=new Thickness(0,0,8,0),Background=primary?Ui.Brush(Ui.Accent):Brushes.White,Foreground=primary?Brushes.White:Ui.Brush("#18243D")};b.Click+=async(_,_)=>await Guard(action);return b;}
    async Task Guard(Func<Task> action){if(busy)return;busy=true;try{await action();}catch(Exception ex){Message(ex.Message,true);}finally{busy=false;}}
    void Message(string text,bool error=false){feedback.Text=text;feedback.Foreground=Ui.Brush(error?"#B42318":"#087A5A");}
    async Task OpenSelectedEmployee(TreeView view){
        if(openEmployee==null)return;
        var tag=(view.SelectedItem as TreeViewItem)?.Tag?.ToString()??"";
        if(tag.StartsWith("emp:",StringComparison.Ordinal))await Guard(()=>openEmployee(tag[4..]));
    }
    public async Task Reload(){
        var result=(await api("organization",null,null)).AsObject();departments=Entries(result,"departments");positions=Entries(result,"positions");
        orgEmployees=Entries(result,"employees");
        legacyDepartments=(result["legacyDepartments"] as JsonArray)?.Select(x=>x?.ToString()??"").Where(x=>x!="").ToList()??[];
        legacyPositions=(result["legacyPositions"] as JsonArray)?.Select(x=>x?.ToString()??"").Where(x=>x!="").ToList()??[];
        counts.Text=$"{departments.Count} phòng ban · {positions.Count} vị trí · {orgEmployees.Count} nhân sự đang hoạt động";
        if(legacyDepartments.Count+legacyPositions.Count>0)Message($"Có {legacyDepartments.Count} tên phòng ban và {legacyPositions.Count} tên vị trí từ hồ sơ cũ chưa được chuẩn hóa."+(role=="admin"?" Dùng “Chuẩn hóa từ hồ sơ” để tạo danh mục.":" Quản trị viên có thể chuẩn hóa danh mục."));
        else Message("Danh mục dùng chung và sơ đồ tổ chức đã đồng bộ từ hồ sơ nhân sự.");
        if(!departments.Any(x=>S(x,"id")==selectedDepartmentId))selectedDepartmentId="";
        RenderTree();RenderOrgCharts();
    }
    void RenderTree(){
        refreshing=true;tree.Items.Clear();var all=new TreeViewItem{Header=Ui.Text("Tất cả phòng ban",13,bold:true),Tag="",IsExpanded=true};tree.Items.Add(all);TreeViewItem? selected=selectedDepartmentId==""?all:null;
        var visible=departments.Where(x=>showInactive.IsChecked==true||Active(x)).ToList();var visibleIds=visible.Select(x=>S(x,"id")).ToHashSet();var added=new HashSet<string>();
        TreeViewItem Node(JsonObject department){
            var row=new StackPanel();row.Children.Add(Ui.Text(S(department,"name"),12,Active(department)?"#18243D":"#7E899D",true));
            var sub=S(department,"code")+" · "+(S(department,"employeeCount")==""?"0":S(department,"employeeCount"))+" hồ sơ";
            if(S(department,"managerName")!="")sub+=" · TB: "+S(department,"managerName");
            if(!Active(department))sub+=" · Ngừng theo dõi";
            row.Children.Add(Ui.Text(sub,10,"#62718A"));
            var node=new TreeViewItem{Header=row,Tag=S(department,"id"),IsExpanded=true};if(S(department,"id")==selectedDepartmentId)selected=node;return node;
        }
        void AddChildren(ItemsControl parent,string parentId){foreach(var department in visible.Where(x=>S(x,"parentId")==parentId).OrderBy(x=>S(x,"name"))){if(!added.Add(S(department,"id")))continue;var node=Node(department);parent.Items.Add(node);AddChildren(node,S(department,"id"));}}
        foreach(var department in visible.Where(x=>S(x,"parentId")==""||!visibleIds.Contains(S(x,"parentId"))).OrderBy(x=>S(x,"name"))){if(!added.Add(S(department,"id")))continue;var node=Node(department);all.Items.Add(node);AddChildren(node,S(department,"id"));}
        foreach(var department in visible.Where(x=>!added.Contains(S(x,"id"))))all.Items.Add(Node(department));
        if(selected==null){selectedDepartmentId="";selected=all;}selected.IsSelected=true;refreshing=false;RenderDepartment();FilterPositions();
    }
    void RenderOrgCharts(){
        orgChartTree.Items.Clear();reportingTree.Items.Clear();
        TreeViewItem EmpNode(JsonObject emp){
            var line=new StackPanel{Orientation=Orientation.Horizontal};
            line.Children.Add(Ui.Text(S(emp,"name"),12,Ui.Ink,true));
            var meta=string.Join(" · ",new[]{S(emp,"code"),S(emp,"position"),S(emp,"department")}.Where(x=>x!=""));
            if(meta!="")line.Children.Add(new TextBlock{Text="  —  "+meta,FontSize=11,Foreground=Ui.Brush(Ui.Muted),VerticalAlignment=VerticalAlignment.Center});
            return new TreeViewItem{Header=line,Tag="emp:"+S(emp,"id"),IsExpanded=true};
        }

        // 1. Department Org Chart
        var activeDepts=departments.Where(Active).ToList();var deptIds=activeDepts.Select(x=>S(x,"id")).ToHashSet();var added=new HashSet<string>();
        TreeViewItem DeptNode(JsonObject d){
            var box=new StackPanel();
            box.Children.Add(Ui.Text($"{S(d,"name")} ({S(d,"employeeCount")} NS)",12.5,Ui.Accent,true));
            if(S(d,"managerName")!="")box.Children.Add(Ui.Text("Trưởng bộ phận: "+S(d,"managerName"),10.5,"#506574"));
            var node=new TreeViewItem{Header=box,Tag="dept:"+S(d,"id"),IsExpanded=true};
            foreach(var emp in orgEmployees.Where(e=>S(e,"department").Equals(S(d,"name"),StringComparison.OrdinalIgnoreCase)))
                node.Items.Add(EmpNode(emp));
            return node;
        }
        void AddDeptKids(ItemsControl parent,string parentId){
            foreach(var d in activeDepts.Where(x=>S(x,"parentId")==parentId).OrderBy(x=>S(x,"name"))){
                if(!added.Add(S(d,"id")))continue;
                var n=DeptNode(d);parent.Items.Add(n);AddDeptKids(n,S(d,"id"));
            }
        }
        foreach(var d in activeDepts.Where(x=>S(x,"parentId")==""||!deptIds.Contains(S(x,"parentId"))).OrderBy(x=>S(x,"name"))){
            if(!added.Add(S(d,"id")))continue;
            var n=DeptNode(d);orgChartTree.Items.Add(n);AddDeptKids(n,S(d,"id"));
        }
        var knownNames=activeDepts.Select(x=>S(x,"name")).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var unassigned=orgEmployees.Where(e=>S(e,"department")==""||!knownNames.Contains(S(e,"department"))).ToList();
        if(unassigned.Count>0){
            var other=new TreeViewItem{Header=Ui.Text($"Chưa gắn danh mục phòng ban ({unassigned.Count})",12,Ui.Muted,true),IsExpanded=true};
            foreach(var e in unassigned)other.Items.Add(EmpNode(e));
            orgChartTree.Items.Add(other);
        }

        // 2. Direct Reporting Tree (managerId)
        var empIds=orgEmployees.Select(x=>S(x,"id")).ToHashSet(StringComparer.Ordinal);
        var visited=new HashSet<string>(StringComparer.Ordinal);
        void AddReports(ItemsControl parent,string managerId){
            foreach(var e in orgEmployees.Where(x=>S(x,"managerId")==managerId).OrderBy(x=>S(x,"name"))){
                if(!visited.Add(S(e,"id")))continue;
                var n=EmpNode(e);parent.Items.Add(n);AddReports(n,S(e,"id"));
            }
        }
        foreach(var rootEmp in orgEmployees.Where(e=>S(e,"managerId")==""||!empIds.Contains(S(e,"managerId"))).OrderBy(e=>S(e,"department")).ThenBy(e=>S(e,"name"))){
            if(!visited.Add(S(rootEmp,"id")))continue;
            var n=EmpNode(rootEmp);reportingTree.Items.Add(n);AddReports(n,S(rootEmp,"id"));
        }
    }
    void RenderDepartment(){
        departmentDetails.Children.Clear();var selected=departments.FirstOrDefault(x=>S(x,"id")==selectedDepartmentId);
        if(selected==null){departmentDetails.Children.Add(Ui.Text("Danh mục dùng chung",20,bold:true));departmentDetails.Children.Add(new TextBlock{Text="Chọn một đơn vị bên trái để xem các vị trí và hồ sơ liên kết. Chuyển sang tab “Sơ đồ tổ chức (Org Chart)” để xem cây nhân sự trực quan.",TextWrapping=TextWrapping.Wrap,Foreground=Ui.Brush("#62718A"),Margin=new Thickness(0,9,0,0)});return;}
        var title=new DockPanel();departmentDetails.Children.Add(title);var badge=Ui.Badge(Active(selected)?"Đang theo dõi":"Ngừng theo dõi",Active(selected)?"#087A5A":"#62718A",Active(selected)?"#E9F8F1":"#F1F4F8");DockPanel.SetDock(badge,Dock.Right);title.Children.Add(badge);var name=Ui.Text(S(selected,"name"),21,bold:true);name.TextWrapping=TextWrapping.Wrap;title.Children.Add(name);
        var parent=departments.FirstOrDefault(x=>S(x,"id")==S(selected,"parentId"));
        var sub="Mã: "+S(selected,"code")+" · Thuộc: "+(parent==null?"Cấp cao nhất":S(parent,"name"));
        if(S(selected,"managerName")!="")sub+=" · Trưởng bộ phận: "+S(selected,"managerName");
        departmentDetails.Children.Add(Ui.Text(sub,12,"#62718A"));
        var members=Ui.Text((S(selected,"employeeCount")==""?"0":S(selected,"employeeCount"))+" hồ sơ nhân viên liên kết",13);members.Margin=new Thickness(0,12,0,14);departmentDetails.Children.Add(members);
        var actions=new WrapPanel();departmentDetails.Children.Add(actions);
        if(openDepartment!=null)actions.Children.Add(Button("Xem nhân viên",async()=>{await openDepartment(S(selected,"name"));}));
        if(role=="admin"){actions.Children.Add(Button("Sửa phòng ban",()=>EditEntry("departments",selected)));actions.Children.Add(Button(Active(selected)?"Ngừng theo dõi":"Theo dõi lại",()=>Toggle("departments",selected)));}
    }
    void FilterPositions(){
        var query=search.Text.Trim();var items=positions.Where(x=>(showInactive.IsChecked==true||Active(x))&&(selectedDepartmentId==""||S(x,"departmentId")==""||S(x,"departmentId")==selectedDepartmentId));
        var table=new DataTable();foreach(var key in new[]{"id","code","name","departmentName","state"})table.Columns.Add(key);
        foreach(var position in items){var department=departments.FirstOrDefault(x=>S(x,"id")==S(position,"departmentId"));var departmentName=department==null?"Dùng chung":S(department,"name");if(query!=""&&!new[]{S(position,"code"),S(position,"name"),departmentName}.Any(x=>x.Contains(query,StringComparison.CurrentCultureIgnoreCase)))continue;table.Rows.Add(S(position,"id"),S(position,"code"),S(position,"name"),departmentName,Active(position)?"Đang theo dõi":"Ngừng theo dõi");}positionsGrid.ItemsSource=table.DefaultView;
    }
    JsonObject? SelectedPosition()=>positionsGrid.SelectedItem is DataRowView row?positions.FirstOrDefault(x=>S(x,"id")==row["id"].ToString()):null;
    async Task Adopt(){
        if(role!="admin")return;
        if(MessageBox.Show(this,"Tạo các phòng ban và vị trí còn thiếu từ tên đã có trong hồ sơ. Thao tác không đổi thông tin nhân viên hoặc quá trình công tác. Tiếp tục?","Chuẩn hóa danh mục",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return;
        await api("organization/adopt",HttpMethod.Post,new JsonObject());await Reload();Message("Đã bổ sung danh mục từ hồ sơ hiện có. Bạn có thể sắp xếp đơn vị cấp trên và phạm vi vị trí.");
    }
    async Task Toggle(string kind,JsonObject entry){
        if(role!="admin")return;var active=Active(entry);var action=active?"ngừng theo dõi":"theo dõi lại";
        if(MessageBox.Show(this,$"Bạn muốn {action} “{S(entry,"name") }”? Hồ sơ và lịch sử hiện có vẫn được giữ lại.","Trạng thái danh mục",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return;
        var body=(JsonObject)entry.DeepClone();body["active"]=!active;await api("organization/"+kind,HttpMethod.Post,body);await Reload();Message("Đã cập nhật trạng thái danh mục.");
    }
    async Task EditEntry(string kind,JsonObject? entry){
        if(role!="admin")return;var isDepartment=kind=="departments";var dialog=new Window{Owner=this,Title=(entry==null?"Thêm ":"Sửa ")+(isDepartment?"phòng ban":"vị trí công việc"),Icon=Ui.AppIcon,Width=580,Height=isDepartment?560:510,MinHeight=460,MinWidth=500,WindowStartupLocation=WindowStartupLocation.CenterOwner,Style=(Style)Application.Current.FindResource(typeof(Window))};
        var root=new DockPanel{Margin=new Thickness(24)};dialog.Content=root;var footer=new StackPanel{Margin=new Thickness(0,12,0,0)};DockPanel.SetDock(footer,Dock.Bottom);root.Children.Add(footer);var error=new TextBlock{Foreground=Ui.Brush("#B42318"),TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,10)};footer.Children.Add(error);var buttons=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};footer.Children.Add(buttons);
        var cancel=new Button{Content="Hủy",IsCancel=true,MinWidth=90};cancel.Click+=(_,_)=>dialog.Close();buttons.Children.Add(cancel);var save=new Button{Content="Lưu danh mục",IsDefault=true,MinWidth=130,Background=Ui.Brush(Ui.Accent),Foreground=Brushes.White};buttons.Children.Add(save);
        var panel=new StackPanel();root.Children.Add(new ScrollViewer{Content=panel,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled});panel.Children.Add(Ui.Text(dialog.Title,23,bold:true));var note=Ui.Text("Tên đã dùng trong hồ sơ được bảo vệ để giữ liên kết dữ liệu.",11,"#62718A");note.TextWrapping=TextWrapping.Wrap;note.Margin=new Thickness(0,7,0,20);panel.Children.Add(note);
        panel.Children.Add(Ui.Text("Mã *",12,bold:true));var code=new TextBox{Text=entry==null?"":S(entry,"code")};panel.Children.Add(code);panel.Children.Add(Ui.Text("Tên *",12,bold:true));var name=new TextBox{Text=entry==null?"":S(entry,"name")};panel.Children.Add(name);panel.Children.Add(Ui.Text(isDepartment?"Thuộc đơn vị":"Phạm vi phòng ban",12,bold:true));
        var excluded=new HashSet<string>();if(isDepartment&&entry!=null){excluded.Add(S(entry,"id"));bool changed;do{changed=false;foreach(var d in departments)if(excluded.Contains(S(d,"parentId")))changed|=excluded.Add(S(d,"id"));}while(changed);}
        var reference=isDepartment?"parentId":"departmentId";var oldParent=entry==null?selectedDepartmentId:S(entry,reference);
        var choices=new List<Choice>{new("",isDepartment?"Cấp cao nhất":"Dùng chung toàn công ty")};choices.AddRange(departments.Where(x=>!excluded.Contains(S(x,"id"))&&(Active(x)||S(x,"id")==oldParent)).OrderBy(x=>S(x,"name")).Select(x=>new Choice(S(x,"id"),S(x,"name"))));
        var parent=new ComboBox{ItemsSource=choices,DisplayMemberPath="Label",SelectedValuePath="Id",SelectedValue=oldParent};if(parent.SelectedIndex<0)parent.SelectedIndex=0;panel.Children.Add(parent);
        ComboBox? managerPicker=null;
        if(isDepartment){
            panel.Children.Add(Ui.Text("Trưởng bộ phận (từ hồ sơ nhân sự)",12,bold:true));
            var mgrChoices=new List<Choice>{new("","— Chưa chọn —")};
            mgrChoices.AddRange(orgEmployees.Select(e=>new Choice(S(e,"id"),S(e,"code")+" — "+S(e,"name"))));
            managerPicker=new ComboBox{ItemsSource=mgrChoices,DisplayMemberPath="Label",SelectedValuePath="Id",SelectedValue=entry==null?"":S(entry,"managerId"),IsTextSearchEnabled=true};
            if(managerPicker.SelectedIndex<0)managerPicker.SelectedIndex=0;
            panel.Children.Add(managerPicker);
        }
        var enabled=new CheckBox{Content="Đang theo dõi",IsChecked=entry==null||Active(entry),Margin=new Thickness(0,10,0,0)};panel.Children.Add(enabled);
        var saving=false;dialog.Closing+=(_,e)=>{if(saving)e.Cancel=true;};save.Click+=async(_,_)=>{
            if(saving)return;if(code.Text.Trim()==""||name.Text.Trim()==""){error.Text="Nhập đầy đủ mã và tên danh mục.";return;}
            try{saving=true;save.IsEnabled=false;cancel.IsEnabled=false;error.Text="";var body=entry==null?new JsonObject():(JsonObject)entry.DeepClone();body["code"]=code.Text.Trim();body["name"]=name.Text.Trim();body[reference]=parent.SelectedValue?.ToString()??"";if(isDepartment)body["managerId"]=managerPicker?.SelectedValue?.ToString()??"";body["active"]=enabled.IsChecked==true;await api("organization/"+kind,HttpMethod.Post,body);saving=false;dialog.DialogResult=true;}
            catch(Exception ex){error.Text=ex.Message;}
            finally{saving=false;save.IsEnabled=true;cancel.IsEnabled=true;}
        };
        if(dialog.ShowDialog()==true){await Reload();Message("Đã lưu danh mục. Các biểu mẫu sẽ sử dụng danh mục mới khi được mở lại.");}
    }
    record Choice(string Id,string Label);
}
