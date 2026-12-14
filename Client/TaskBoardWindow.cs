using System.Data;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace BaoLai.Client;

public sealed class TaskBoardWindow:Window {
    readonly string role;readonly string? employeeId;readonly Func<string,HttpMethod?,JsonNode?,Task<JsonNode>> api;readonly Func<string,string,Task>? openEmployee;
    List<JsonObject> tasks=[],employees=[],assignees=[];readonly DataGrid grid=new();readonly TextBox search=new(){Width=280,Margin=new Thickness(0,0,12,0)};
    readonly ComboBox status=new(){Width=175,Margin=new Thickness(0,0,12,0),ItemsSource=new[]{"Tất cả công việc","Chưa làm","Đang làm","Hoàn tất","Đã hủy","Quá hạn"},SelectedIndex=0};
    readonly ComboBox group=new(){Width=175,Margin=new Thickness(0),ItemsSource=new[]{"Tất cả nhóm","Tiếp nhận","Bàn giao nghỉ việc","Công việc khác"},SelectedIndex=0};
    readonly TextBlock counts=Ui.Text("",13,"#62718A");readonly TextBlock note=Ui.Text("",12,"#62718A");
    public bool Changed {get;private set;}
    static string S(JsonObject row,string key)=>row[key]?.ToString()??"";
    static string TypeLabel(string type)=>type=="onboarding"?"Tiếp nhận":type=="offboarding"?"Bàn giao nghỉ việc":"Công việc khác";
    public TaskBoardWindow(string role,Func<string,HttpMethod?,JsonNode?,Task<JsonNode>> api,string? employeeId=null,Func<string,string,Task>? openEmployee=null){
        this.role=role;this.api=api;this.employeeId=employeeId;this.openEmployee=openEmployee;Style=(Style)Application.Current.FindResource(typeof(Window));Title="Tiếp nhận & bàn giao";Icon=Ui.AppIcon;Width=1170;Height=780;MinWidth=950;MinHeight=600;MaxHeight=SystemParameters.WorkArea.Height;MaxWidth=SystemParameters.WorkArea.Width;WindowStartupLocation=WindowStartupLocation.CenterOwner;
        var shell=new DockPanel{Background=Ui.Brush(Ui.Canvas)};Content=shell;
        var topBanner=new Border{Background=Brushes.White,BorderBrush=Ui.Brush(Ui.Line),BorderThickness=new Thickness(0,0,0,1),Padding=new Thickness(22,14,22,10),Effect=Ui.SoftShadow(10,1,0.04)};
        DockPanel.SetDock(topBanner,Dock.Top);shell.Children.Add(topBanner);
        var head=new StackPanel();topBanner.Child=head;
        var titleDock=new DockPanel{Margin=new Thickness(0,0,0,10)};head.Children.Add(titleDock);
        var modIcon=Ui.IconBadge("\uE9D5",Ui.Accent,Ui.Mint,40,18,11);modIcon.Margin=new Thickness(0,0,12,0);DockPanel.SetDock(modIcon,Dock.Left);titleDock.Children.Add(modIcon);
        var titleStack=new StackPanel{VerticalAlignment=VerticalAlignment.Center};titleDock.Children.Add(titleStack);
        titleStack.Children.Add(Ui.Text($"{Ui.AppName.ToUpperInvariant()}  /  TIẾP NHẬN & BÀN GIAO",10,Ui.Accent,true));
        titleStack.Children.Add(Ui.Text("Tiếp nhận & bàn giao",20,Ui.Ink,true));
        titleStack.Children.Add(Ui.Text("Phân công và theo dõi các bước tiếp nhận nhân sự mới & bàn giao nghỉ việc theo từng nhân viên.",11.5,Ui.Muted));
        var actions=new WrapPanel();head.Children.Add(actions);actions.Children.Add(Action("+  Công việc",()=>Edit(null),true));actions.Children.Add(Action("Tạo từ danh sách mẫu",CreateTemplate));actions.Children.Add(Action("Cập nhật",()=>Edit(Selected())));actions.Children.Add(Action("Đánh dấu hoàn tất",Complete));if(openEmployee!=null)actions.Children.Add(Action("Mở hồ sơ",()=>{var task=Selected();return openEmployee(S(task,"employeeId"),S(task,"id"));}));actions.Children.Add(Action("↻  Làm mới",Reload));
        var root=new DockPanel{Margin=new Thickness(20,12,20,16)};shell.Children.Add(root);
        var barPanel=new StackPanel{Margin=new Thickness(0,0,0,10)};DockPanel.SetDock(barPanel,Dock.Top);root.Children.Add(barPanel);
        counts.Margin=new Thickness(0,0,0,8);barPanel.Children.Add(counts);
        var filters=new WrapPanel();barPanel.Children.Add(filters);search.ToolTip="Tìm công việc, nhân viên hoặc người phụ trách";filters.Children.Add(search);filters.Children.Add(status);filters.Children.Add(group);search.TextChanged+=(_,_)=>Filter();status.SelectionChanged+=(_,_)=>Filter();group.SelectionChanged+=(_,_)=>Filter();
        note.Text="Nhấp đúp để cập nhật. Các thay đổi được lưu trong nhật ký hệ thống.";note.Margin=new Thickness(0,10,0,0);DockPanel.SetDock(note,Dock.Bottom);root.Children.Add(note);root.Children.Add(Ui.Card(grid,new Thickness(0)));
        grid.MouseDoubleClick+=async(_,_)=>{if(grid.SelectedItem!=null)await Guard(()=>Edit(Selected()));};
    }
    Button Action(string text,Func<Task> work,bool primary=false){var b=new Button{Content=text,Background=primary?Ui.Brush(Ui.Accent):Brushes.White,Foreground=primary?Brushes.White:Ui.Brush(Ui.Ink),BorderBrush=primary?Ui.Brush(Ui.Accent):Ui.Brush("#D6DCE5")};b.Click+=async(_,_)=>await Guard(work);return b;}
    async Task Guard(Func<Task> work){try{IsEnabled=false;await work();}catch(Exception e){MessageBox.Show(this,e.Message,"Tiếp nhận & bàn giao");}finally{IsEnabled=true;}}
    public async Task Reload(){
        if(role=="viewer")throw new Exception("Tài khoản chỉ xem không được truy cập công việc nội bộ.");
        var selectedId=(grid.SelectedItem as DataRowView)?["_id"]?.ToString();
        tasks=(await api("tasks"+(employeeId==null?"":"?employeeId="+Uri.EscapeDataString(employeeId)),null,null)).AsArray().OfType<JsonObject>().ToList();
        RenderTasks();SelectTask(selectedId);
    }
    internal void ShowEmployeeTasks(JsonObject employee,IEnumerable<JsonObject> rows){
        if(role=="viewer"||employeeId==null||S(employee,"id")!=employeeId)throw new InvalidOperationException("Không thể mở công việc ngoài hồ sơ đang xem.");
        employees=[employee];
        tasks=rows.Where(row=>S(row,"employeeId")==employeeId).ToList();
        Title="Tiếp nhận & bàn giao · "+S(employee,"name");RenderTasks();
    }
    void RenderTasks(){var open=tasks.Count(t=>S(t,"status") is not("Hoàn tất" or "Đã hủy"));var overdue=tasks.Count(t=>t["overdue"]?.GetValue<bool>()==true);counts.Text=$"{tasks.Count} công việc  ·  {open} đang theo dõi  ·  {overdue} quá hạn  ·  {tasks.Count(t=>S(t,"status")=="Hoàn tất")} hoàn tất";Filter();}
    async Task PrepareEditor(bool withAssignees){
        if(employeeId==null||employees.Count==0)employees=(await api("records/employees",null,null)).AsArray().OfType<JsonObject>().ToList();
        if(withAssignees)assignees=(await api("task-assignees",null,null)).AsArray().OfType<JsonObject>().ToList();
    }
    async Task<JsonNode> SaveChange(string path,JsonObject value){
        var result=await api(path,HttpMethod.Post,value);Changed=true;return result;
    }
    JsonObject Selected()=>grid.SelectedItem is DataRowView row?tasks.First(t=>S(t,"id")==row["_id"].ToString()):throw new Exception("Chọn một công việc để tiếp tục.");
    public void SelectTask(string? id){
        if(string.IsNullOrEmpty(id)||grid.ItemsSource is not DataView view)return;
        grid.SelectedItem=view.Cast<DataRowView>().FirstOrDefault(row=>row["_id"].ToString()==id);
        if(grid.SelectedItem is { } selected)grid.ScrollIntoView(selected);
    }
    void Filter(){var query=search.Text.Trim();var selection=status.SelectedItem?.ToString()??"Tất cả công việc";var type=group.SelectedItem?.ToString()??"Tất cả nhóm";var list=tasks.Where(t=>(selection=="Tất cả công việc"||selection=="Quá hạn"&&t["overdue"]?.GetValue<bool>()==true||S(t,"status")==selection)&&(type=="Tất cả nhóm"||TypeLabel(S(t,"type"))==type)&&new[]{"title","employeeName","assignee","notes"}.Any(k=>S(t,k).Contains(query,StringComparison.CurrentCultureIgnoreCase))).ToList();var fields=new Field[]{new("employeeName","Nhân viên"),new("title","Công việc"),new("group","Nhóm"),new("dueDate","Đến hạn"),new("assignee","Phụ trách"),new("status","Trạng thái")};var table=new DataTable();table.Columns.Add("_id");grid.Columns.Clear();foreach(var f in fields){table.Columns.Add(f.Key);grid.Columns.Add(Ui.Column(f));}foreach(var t in list)table.Rows.Add(new object[]{S(t,"id")}.Concat(fields.Select(f=>(object)(f.Key=="group"?TypeLabel(S(t,"type")):S(t,f.Key)))).ToArray());grid.ItemsSource=table.DefaultView;note.Text=list.Count==0?"Không có công việc khớp bộ lọc. Có thể tạo từ danh sách mẫu hoặc thêm riêng.":$"Hiển thị {list.Count} công việc. Nhấp đúp để cập nhật; thay đổi có lưu nhật ký.";}
    async Task Complete(){var row=Selected();if(S(row,"status")=="Hoàn tất")return;if(MessageBox.Show(this,"Xác nhận công việc đã hoàn tất: "+S(row,"title"),"Hoàn tất công việc",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;var payload=row.DeepClone().AsObject();payload["status"]="Hoàn tất";await SaveChange("tasks",payload);await Reload();}
    async Task CreateTemplate(){
        await PrepareEditor(false);
        var dialog=new Window{Owner=this,Title="Tạo danh sách công việc",Icon=Ui.AppIcon,Width=610,Height=380,WindowStartupLocation=WindowStartupLocation.CenterOwner,Style=(Style)Application.Current.FindResource(typeof(Window))};var panel=new StackPanel{Margin=new Thickness(24)};dialog.Content=panel;
        panel.Children.Add(Ui.Text("Nhân viên",12,"#18243D",true));var employee=EmployeePicker(employeeId);panel.Children.Add(employee);panel.Children.Add(Ui.Text("Danh sách mẫu",12,"#18243D",true));var type=new ComboBox{ItemsSource=new[]{"Tiếp nhận","Bàn giao nghỉ việc"},SelectedIndex=0};panel.Children.Add(type);panel.Children.Add(Ui.Text("Ngày mục tiêu (có thể điều chỉnh từng việc sau khi tạo)",12,"#62718A"));var date=new DatePicker{SelectedDate=DateTime.Today,Margin=new Thickness(0,6,0,16)};panel.Children.Add(date);var create=new Button{Content="Tạo công việc",Background=Ui.Brush(Ui.Accent),Foreground=Brushes.White};panel.Children.Add(create);create.Click+=(_,_)=>{if(employee.SelectedValue==null){MessageBox.Show(dialog,"Chọn nhân viên.");return;}dialog.DialogResult=true;};if(dialog.ShowDialog()!=true)return;
        var result=await SaveChange("tasks/template",new JsonObject{["employeeId"]=employee.SelectedValue!.ToString(),["type"]=type.SelectedIndex==0?"onboarding":"offboarding",["dueDate"]=date.SelectedDate?.ToString("yyyy-MM-dd")??""});await Reload();if(result["count"]?.GetValue<int>()==0)MessageBox.Show(this,"Danh sách mẫu này đã được tạo cho nhân viên. Các công việc hiện có được giữ nguyên.");
    }
    ComboBox EmployeePicker(string? id)=>new(){ItemsSource=employees.Select(e=>new Choice(S(e,"id"),S(e,"code")+" — "+S(e,"name"))).ToList(),DisplayMemberPath="Label",SelectedValuePath="Id",SelectedValue=id,IsTextSearchEnabled=true};
    async Task Edit(JsonObject? original){
        await PrepareEditor(true);
        var dialog=new Window{Owner=this,Title=original==null?"Thêm công việc":"Cập nhật công việc",Icon=Ui.AppIcon,Width=720,Height=720,MinHeight=550,MaxHeight=SystemParameters.WorkArea.Height-20,WindowStartupLocation=WindowStartupLocation.CenterOwner,Style=(Style)Application.Current.FindResource(typeof(Window))};var root=new DockPanel{Margin=new Thickness(24)};dialog.Content=root;var bottom=new StackPanel();DockPanel.SetDock(bottom,Dock.Bottom);root.Children.Add(bottom);var error=new TextBlock{Foreground=Ui.Brush("#B42318"),TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,8,0,8)};bottom.Children.Add(error);var buttons=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};bottom.Children.Add(buttons);var cancel=new Button{Content="Hủy",IsCancel=true};buttons.Children.Add(cancel);cancel.Click+=(_,_)=>dialog.Close();var save=new Button{Content="Lưu công việc",Background=Ui.Brush(Ui.Accent),Foreground=Brushes.White};buttons.Children.Add(save);
        var fields=new StackPanel();root.Children.Add(new ScrollViewer{Content=fields,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});void Label(string text)=>fields.Children.Add(Ui.Text(text,12,"#34415A",true));
        Label("Nhân viên *");var emp=EmployeePicker(original==null?employeeId:S(original,"employeeId"));emp.IsEnabled=original==null&&employeeId==null;fields.Children.Add(emp);Label("Công việc *");var title=new TextBox{Text=original==null?"":S(original,"title")};fields.Children.Add(title);
        var pair=new Grid();pair.ColumnDefinitions.Add(new ColumnDefinition());pair.ColumnDefinitions.Add(new ColumnDefinition());fields.Children.Add(pair);var left=new StackPanel{Margin=new Thickness(0,0,12,0)};pair.Children.Add(left);var right=new StackPanel();Grid.SetColumn(right,1);pair.Children.Add(right);left.Children.Add(Ui.Text("Trạng thái",12,"#34415A",true));var state=new ComboBox{ItemsSource=new[]{"Chưa làm","Đang làm","Hoàn tất","Đã hủy"},SelectedItem=original==null?"Chưa làm":S(original,"status")};left.Children.Add(state);right.Children.Add(Ui.Text("Ngày đến hạn",12,"#34415A",true));var due=new DatePicker{Margin=new Thickness(0,4,0,12)};if(original!=null&&DateTime.TryParse(S(original,"dueDate"),out var d))due.SelectedDate=d;right.Children.Add(due);
        Label("Người phụ trách");var choices=new List<Choice>{new("","Chưa phân công")};choices.AddRange(assignees.Select(a=>new Choice(S(a,"id"),S(a,"username"))));if(original!=null&&S(original,"assigneeId")!=""&&!choices.Any(c=>c.Id==S(original,"assigneeId")))choices.Add(new(S(original,"assigneeId"),S(original,"assignee")+" (ngừng hoạt động)"));var responsible=new ComboBox{ItemsSource=choices,DisplayMemberPath="Label",SelectedValuePath="Id",SelectedValue=original==null?"":S(original,"assigneeId")};fields.Children.Add(responsible);
        Label("Ghi chú / kết quả bàn giao");var notes=new TextBox{Text=original==null?"":S(original,"notes"),Height=100,AcceptsReturn=true,TextWrapping=TextWrapping.Wrap};fields.Children.Add(notes);
        if(original!=null&&S(original,"linkedRecordId")!=""){var record=await api("record/"+S(original,"linkedRecordId"),null,null);var description=record["kind"]?.ToString()=="contracts"?"Hợp đồng "+record["number"]:"Quyết định "+record["number"]+" · "+record["effectiveDate"];var source=Ui.Text("Nguồn liên kết: "+description,12,Ui.Accent);source.TextWrapping=TextWrapping.Wrap;fields.Children.Add(source);}
        save.Click+=async(_,_)=>{try{if(emp.SelectedValue==null||string.IsNullOrWhiteSpace(title.Text))throw new Exception("Chọn nhân viên và nhập tên công việc.");var value=original?.DeepClone().AsObject()??new JsonObject();value["employeeId"]=emp.SelectedValue.ToString();value["title"]=title.Text.Trim();value["status"]=state.SelectedItem?.ToString();value["dueDate"]=due.SelectedDate?.ToString("yyyy-MM-dd")??"";value["assigneeId"]=responsible.SelectedValue?.ToString()??"";value["notes"]=notes.Text.Trim();save.IsEnabled=false;cancel.IsEnabled=false;await SaveChange("tasks",value);dialog.DialogResult=true;}catch(Exception ex){error.Text=ex.Message;}finally{save.IsEnabled=true;cancel.IsEnabled=true;}};
        if(dialog.ShowDialog()==true)await Reload();
    }
    record Choice(string Id,string Label);
}
