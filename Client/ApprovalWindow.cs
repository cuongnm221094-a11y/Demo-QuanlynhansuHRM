using System.Data;
using System.Globalization;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace BaoLai.Client;

public sealed class ApprovalWindow : Window {
    readonly string role;
    readonly string? employeeId;
    readonly Func<string,HttpMethod?,JsonNode?,Task<JsonNode>> api;
    readonly Func<string,string,Task>? openEmployee;
    readonly DataGrid list=new(){RowHeight=double.NaN,MinRowHeight=72};
    readonly StackPanel detail=new();
    readonly TextBox search=new(){Margin=new Thickness(0,0,0,8)};
    readonly ComboBox status=new(){Margin=new Thickness(0)};
    readonly TextBlock feedback=new(){TextWrapping=TextWrapping.Wrap,FontSize=12,Margin=new Thickness(0,10,0,0)};
    readonly TextBlock count=new(){Foreground=Ui.Brush("#62718A"),FontSize=12,Margin=new Thickness(0,9,0,9)};
    List<JsonObject> rows=[];
    JsonObject? selected;
    TextBox comment=new();
    string? selectId;
    int detailSequence;
    bool refreshing,busy;
    public bool CanAutoRefresh=>!refreshing&&!busy&&string.IsNullOrWhiteSpace(comment.Text);
    public bool Changed {get;private set;}

    public ApprovalWindow(string userRole,Func<string,HttpMethod?,JsonNode?,Task<JsonNode>> request,
        Func<string,string,Task>? openEmployee=null,string? employeeId=null,string? selectedApprovalId=null){
        role=userRole;api=request;this.openEmployee=openEmployee;this.employeeId=employeeId;selectId=selectedApprovalId;
        Style=(Style)Application.Current.FindResource(typeof(Window));Title="Đề xuất & phê duyệt";Icon=Ui.AppIcon;
        Width=1260;Height=850;MinWidth=980;MinHeight=620;MaxHeight=Math.Max(620,SystemParameters.WorkArea.Height-30);
        WindowStartupLocation=WindowStartupLocation.CenterOwner;Background=Ui.Brush(Ui.Canvas);
        var shell=new DockPanel{Background=Ui.Brush(Ui.Canvas)};Content=shell;
        var topBanner=new Border{Background=Brushes.White,BorderBrush=Ui.Brush(Ui.Line),BorderThickness=new Thickness(0,0,0,1),Padding=new Thickness(22,14,22,12),Effect=Ui.SoftShadow(10,1,0.04)};
        DockPanel.SetDock(topBanner,Dock.Top);shell.Children.Add(topBanner);
        var top=new StackPanel();topBanner.Child=top;
        var heading=new DockPanel();top.Children.Add(heading);
        var refresh=Button("↻  Làm mới",async()=>await Reload());refresh.VerticalAlignment=VerticalAlignment.Center;DockPanel.SetDock(refresh,Dock.Right);heading.Children.Add(refresh);
        var modIcon=Ui.IconBadge("\uE73E","#E11D48","#FFF1F2",40,18,11);modIcon.Margin=new Thickness(0,0,12,0);DockPanel.SetDock(modIcon,Dock.Left);heading.Children.Add(modIcon);
        var titleStack=new StackPanel{VerticalAlignment=VerticalAlignment.Center};heading.Children.Add(titleStack);
        titleStack.Children.Add(Ui.Text($"{Ui.AppName.ToUpperInvariant()}  /  PHÊ DUYỆT · QUY TRÌNH 2 LỚP",10,"#E11D48",true));
        titleStack.Children.Add(Ui.Text("Đề xuất & phê duyệt",20,Ui.Ink,true));
        titleStack.Children.Add(new TextBlock{Text=role=="admin"?"Đối chiếu nội dung đề xuất với hồ sơ trước khi áp dụng các nghiệp vụ liên kết.":"Theo dõi đề xuất của bạn. Hồ sơ chỉ thay đổi khi quản trị viên phê duyệt và đến ngày hiệu lực.",Foreground=Ui.Brush(Ui.Muted),FontSize=11.5,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,2,0,0)});
        top.Children.Add(feedback);
        var root=new DockPanel{Margin=new Thickness(20,14,20,16)};shell.Children.Add(root);
        var body=new Grid();body.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(410)});body.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(16)});body.ColumnDefinitions.Add(new ColumnDefinition());root.Children.Add(body);
        var left=new DockPanel();body.Children.Add(Ui.Card(left,new Thickness(16)));
        var filters=new StackPanel();DockPanel.SetDock(filters,Dock.Top);left.Children.Add(filters);filters.Children.Add(search);filters.Children.Add(status);
        status.ItemsSource=new[]{"Tất cả","Chờ duyệt","Đã duyệt","Từ chối","Đã hủy"};status.SelectedIndex=selectedApprovalId==null?1:0;
        search.ToolTip="Tìm theo nhân viên, tiêu đề hoặc người đề xuất";
        DockPanel.SetDock(count,Dock.Top);left.Children.Add(count);left.Children.Add(list);
        list.Columns.Add(new DataGridTextColumn{Header="Nhân viên / đề xuất",Binding=new Binding("[label]"),Width=new DataGridLength(1,DataGridLengthUnitType.Star),MinWidth=180,ElementStyle=WrapStyle()});
        list.Columns.Add(Ui.Column(new Field("status","Trạng thái")));
        var right=Ui.Card(new ScrollViewer{Content=detail,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled},new Thickness(22));Grid.SetColumn(right,2);body.Children.Add(right);
        search.TextChanged+=(_,_)=>ApplyFilter();status.SelectionChanged+=(_,_)=>ApplyFilter();
        list.SelectionChanged+=async(_,_)=>{if(!refreshing)await LoadSelected();};
        detail.Children.Add(Ui.Text("Chọn một đề xuất để xem chi tiết.",14,"#62718A"));
    }
    static Style WrapStyle(){var style=new Style(typeof(TextBlock));style.Setters.Add(new Setter(TextBlock.TextWrappingProperty,TextWrapping.Wrap));style.Setters.Add(new Setter(TextBlock.FontSizeProperty,12.0));return style;}
    static string S(JsonObject value,string key)=>value[key]?.ToString()??"";
    Button Button(string label,Func<Task> action,bool primary=false){var b=new Button{Content=label,Background=primary?Ui.Brush(Ui.Accent):Brushes.White,Foreground=primary?Brushes.White:Ui.Brush("#18243D"),Margin=new Thickness(0,0,8,0)};b.Click+=async(_,_)=>{try{await action();}catch(Exception ex){ShowMessage(ex.Message,true);}};return b;}
    void ShowMessage(string message,bool error=false){feedback.Text=message;feedback.Foreground=Ui.Brush(error?"#B23737":"#087A5A");}
    public async Task Reload(){
        if(role=="viewer")throw new InvalidOperationException("Tài khoản chỉ xem không có quyền truy cập đề xuất.");
        if(busy)return;
        selectId=selected?["id"]?.ToString()??selectId;
        if(employeeId!=null){await ShowEmployeeApprovals((await api("employees/"+Uri.EscapeDataString(employeeId)+"/dossier",null,null)).AsObject());return;}
        rows=(await api("approvals",null,null)).AsArray().OfType<JsonObject>().ToList();
        ApplyFilter(false);await LoadSelected();
    }
    internal async Task ShowEmployeeApprovals(JsonObject dossier){
        if(role=="viewer"||employeeId==null||dossier["employee"] is not JsonObject identity||S(identity,"id")!=employeeId)throw new InvalidOperationException("Không thể mở đề xuất ngoài hồ sơ đang xem.");
        Title="Đề xuất & phê duyệt · "+S(identity,"name");
        rows=(dossier["approvals"] as JsonArray)?.OfType<JsonObject>().Where(row=>S(row,"employeeId")==employeeId).ToList()??[];
        ApplyFilter(false);await LoadSelected(dossier);
    }
    void ApplyFilter(bool loadDetail=true){
        if(busy)return;
        var query=search.Text.Trim();var filter=status.SelectedItem?.ToString()??"Tất cả";
        var filtered=rows.Where(x=>(filter=="Tất cả"||S(x,"status")==filter)&&(query==""||new[]{"employeeName","title","createdBy"}.Any(k=>S(x,k).Contains(query,StringComparison.CurrentCultureIgnoreCase)))).ToList();
        var table=new DataTable();table.Columns.Add("id");table.Columns.Add("label");table.Columns.Add("status");
        foreach(var row in filtered)table.Rows.Add(S(row,"id"),S(row,"employeeName")+"\n"+S(row,"title"),S(row,"status"));
        refreshing=true;list.ItemsSource=table.DefaultView;
        list.SelectedItem=table.DefaultView.Cast<DataRowView>().FirstOrDefault(x=>x["id"].ToString()==selectId)??table.DefaultView.Cast<DataRowView>().FirstOrDefault();refreshing=false;
        count.Text=$"{filtered.Count} đề xuất";
        if(loadDetail)_=LoadSelected();
    }
    async Task LoadSelected(JsonObject? employeeDossier=null){
        var sequence=++detailSequence;var row=list.SelectedItem is DataRowView view?rows.FirstOrDefault(x=>S(x,"id")==view["id"].ToString()):null;
        if(row==null){selected=null;detail.Children.Clear();detail.Children.Add(Ui.Text("Không có đề xuất phù hợp.",14,"#62718A"));return;}
        var draft=selected!=null&&S(selected,"id")==S(row,"id")?comment.Text:"";
        selected=row;selectId=S(row,"id");detail.Children.Clear();detail.Children.Add(Ui.Text("Đang tải nội dung đề xuất…",14,"#62718A"));
        try{
            var dossier=employeeDossier??(await api("employees/"+Uri.EscapeDataString(S(row,"employeeId"))+"/dossier",null,null)).AsObject();
            var current=dossier["employee"]!.AsObject();var data=row["data"]?.AsObject()??new JsonObject();JsonObject? original=null;
            if(row["recordBefore"] is not JsonObject&&S(data,"id") is { Length:>0 } id){
                var section=S(row,"operation") switch{"contract"=>"contracts","discipline"=>"discipline","leaveRequest"=>"leaves","overtimeRequest"=>"overtime","advanceRequest"=>"advances",_=>null};
                if(section!=null)original=(dossier[section] as JsonArray)?.OfType<JsonObject>().FirstOrDefault(item=>S(item,"id")==id);
            }
            if(sequence!=detailSequence)return;RenderDetails(row,current,original,draft);
        }catch(Exception ex){if(sequence!=detailSequence)return;detail.Children.Clear();detail.Children.Add(new TextBlock{Text="Chưa tải được hồ sơ để đối chiếu. Bấm Làm mới để thử lại.\n"+ex.Message,TextWrapping=TextWrapping.Wrap,Foreground=Ui.Brush("#B23737")});}
    }
    void RenderDetails(JsonObject row,JsonObject current,JsonObject? original,string draft){
        detail.Children.Clear();var title=S(row,"title");var heading=Ui.Text(title==""?ApprovalPresentation.OperationName(S(row,"operation")):title,20,bold:true);heading.TextWrapping=TextWrapping.Wrap;detail.Children.Add(heading);
        detail.Children.Add(new TextBlock{Text=S(row,"employeeName"),FontSize=14,Foreground=Ui.Brush("#62718A"),Margin=new Thickness(0,6,0,12)});
        var colors=Ui.StatusColors(S(row,"status"));detail.Children.Add(Ui.Badge(S(row,"status"),colors.ink,colors.fill));
        var metadata="Đề xuất bởi "+S(row,"createdBy")+"  ·  "+ApprovalPresentation.Stamp(S(row,"createdAt"));
        if(S(row,"reviewedBy")!="")metadata+="\nXử lý bởi "+S(row,"reviewedBy")+"  ·  "+ApprovalPresentation.Stamp(S(row,"reviewedAt"));
        detail.Children.Add(new TextBlock{Text=metadata,FontSize=12,Foreground=Ui.Brush("#62718A"),TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,12,0,8)});
        detail.Children.Add(new TextBlock{Text="Cột trước thay đổi lưu thông tin tại thời điểm lập đề xuất. Nếu hồ sơ hiện tại đã thay đổi, cần lập lại đề xuất trước khi duyệt.",FontSize=11,Foreground=Ui.Brush("#62718A"),TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,14)});
        var data=row["data"]?.AsObject()??new JsonObject();
        detail.Children.Add(ApprovalPresentation.Changes(S(row,"operation"),data,row["before"] as JsonObject??current,row["recordBefore"] as JsonObject??original));
        detail.Children.Add(new TextBlock{Text=ApprovalPresentation.Impact(S(row,"operation"),data,S(row,"status")=="Chờ duyệt"),FontSize=12,TextWrapping=TextWrapping.Wrap,Foreground=Ui.Brush(Ui.Accent),Margin=new Thickness(0,14,0,14)});
        if(S(row,"comment")!=""){detail.Children.Add(Ui.Text("Ý kiến xử lý",13,bold:true));detail.Children.Add(new TextBlock{Text=S(row,"comment"),TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,6,0,16)});}
        if(openEmployee!=null){var open=Button("Mở hồ sơ nhân viên",()=>openEmployee(S(row,"employeeId"),S(row,"id")));open.HorizontalAlignment=HorizontalAlignment.Left;open.Margin=new Thickness(0,0,0,14);detail.Children.Add(open);}
        if(S(row,"status")!="Chờ duyệt")return;
        var stale=S(row,"expectedEmployeeVersion")!=S(current,"version");
        if(stale)detail.Children.Add(new TextBlock{Text="Hồ sơ đã thay đổi sau khi gửi đề xuất. Hãy hủy đề xuất này và lập lại từ hồ sơ mới trước khi phê duyệt.",Foreground=Ui.Brush("#A86B12"),TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,14)});
        detail.Children.Add(Ui.Text(role=="admin"?"Ý kiến phê duyệt / lý do từ chối":"Lý do hủy đề xuất",13,bold:true));
        comment=new TextBox{Text=draft,AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,MinHeight=75,MaxHeight=150,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};detail.Children.Add(comment);
        var actions=new WrapPanel();detail.Children.Add(actions);
        if(role=="admin"){var approve=Button("Phê duyệt & áp dụng",()=>Decide("approve"),true);approve.IsEnabled=!stale;actions.Children.Add(approve);actions.Children.Add(Button("Từ chối",()=>Decide("reject")));}
        actions.Children.Add(Button("Hủy đề xuất",()=>Decide("cancel")));
    }
    async Task Decide(string decision){
        if(busy||selected==null||S(selected,"status")!="Chờ duyệt")return;
        var reason=comment.Text.Trim();if(decision is "reject" or "cancel"&&reason==""){ShowMessage("Vui lòng nhập lý do để người đề xuất có thể theo dõi.",true);comment.Focus();return;}
        var label=decision=="approve"?"Phê duyệt và áp dụng các thay đổi đã đối chiếu?":decision=="reject"?"Từ chối đề xuất này?":"Hủy đề xuất này?";
        if(MessageBox.Show(this,label,"Xác nhận xử lý đề xuất",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return;
        busy=true;IsEnabled=false;
        try{
            await api("approvals/"+S(selected,"id")+"/decision",HttpMethod.Post,new JsonObject{["version"]=selected["version"]?.DeepClone(),["decision"]=decision,["comment"]=reason});
            Changed=true;
            busy=false;await Reload();ShowMessage(decision=="approve"?"Đã phê duyệt. Các nghiệp vụ liên kết đã được lưu theo ngày hiệu lực.":decision=="reject"?"Đã từ chối đề xuất.":"Đã hủy đề xuất.");
        }catch(Exception ex){ShowMessage(ex.Message+"\nChưa thay đổi nội dung trên màn hình. Nếu hồ sơ đã có phiên bản mới, hãy làm mới để đối chiếu rồi hủy và lập lại đề xuất; không tự ghi đè.",true);}
        finally{busy=false;IsEnabled=true;}
    }
}

internal static class ApprovalPresentation {
    static string S(JsonObject? value,string key)=>value?[key]?.ToString()??"";
    public static string OperationName(string operation)=>operation switch{"contract"=>"Ký / cập nhật hợp đồng","transfer"=>"Điều chuyển / bổ nhiệm","salary"=>"Điều chỉnh lương","leave"=>"Ghi nhận nghỉ việc","leaveRequest"=>"Đề xuất nghỉ phép","overtimeRequest"=>"Đăng ký tăng ca (OT)","advanceRequest"=>"Đề nghị tạm ứng lương","discipline"=>"Ghi nhận khen thưởng / kỷ luật",_=>"Đề xuất nhân sự"};
    public static string Stamp(string value)=>DateTimeOffset.TryParse(value,CultureInfo.InvariantCulture,DateTimeStyles.None,out var stamp)?stamp.ToOffset(TimeSpan.FromHours(7)).ToString("dd/MM/yyyy HH:mm"):value;
    static string Display(Field field,string value)=>value==""?"—":Ui.FormatValue(field.Key,value)+(field.Type=="money"?" đ":"");
    public static Grid Changes(string operation,JsonObject data,JsonObject current,JsonObject? original=null){
        var grid=new Grid();grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1.1,GridUnitType.Star)});grid.ColumnDefinitions.Add(new ColumnDefinition());grid.ColumnDefinitions.Add(new ColumnDefinition());
        void Row(string label,string before,string after,bool header=false){var index=grid.RowDefinitions.Count;grid.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});var changed=before!=after;
            foreach(var (text,column) in new[]{(label,0),(before,1),(after,2)}){var block=new TextBlock{Text=text,TextWrapping=TextWrapping.Wrap,FontSize=header?11:12,FontWeight=header||column==2&&changed?FontWeights.SemiBold:FontWeights.Normal,Foreground=Ui.Brush(column==2&&changed?Ui.Accent:column==0?"#62718A":"#18243D")};var cell=new Border{Child=block,Background=header?Ui.Brush("#F5F7FB"):Brushes.Transparent,BorderBrush=Ui.Brush("#E5EAF3"),BorderThickness=new Thickness(0,0,0,1),Padding=new Thickness(8,10,8,10)};Grid.SetRow(cell,index);Grid.SetColumn(cell,column);grid.Children.Add(cell);}}
        Row("Thông tin","Trước thay đổi","Nội dung đề xuất",true);
        if(operation=="leave")Row("Trạng thái",S(current,"status"),"Đã nghỉ");
        foreach(var field in Schema.Get(operation+"Flow").DistinctBy(x=>x.Key)){
            if(!data.ContainsKey(field.Key))continue;var next=S(data,field.Key);var before=S(original,field.Key);
            if(original==null&&(field.Key is "department" or "position" or "status" or "currentSalary" or "baseSalary" or "kpi" or "allowance"))before=S(current,field.Key);
            if(next==""&&before=="")continue;
            var after=(operation is "transfer" or "leave")&&(field.Key is "department" or "position")&&next==""?"Giữ nguyên":Display(field,next);
            Row(field.Label.TrimEnd(' ','*'),Display(field,before),after);
        }
        return grid;
    }
    public static string Impact(string operation,JsonObject data,bool pending=true){
        var lines=new List<string>();var date=S(data,operation is "contract" or "leaveRequest"?"startDate":operation=="overtimeRequest"?"workDate":operation=="advanceRequest"?"requestDate":operation=="discipline"?"eventDate":"effectiveDate");
        if(date!="")lines.Add((operation=="discipline"?"Ngày xảy ra: ":operation=="leaveRequest"?"Từ ngày: ":operation=="overtimeRequest"?"Ngày tăng ca: ":operation=="advanceRequest"?"Ngày đề nghị: ":"Ngày hiệu lực: ")+Ui.FormatValue("date",date)+".");
        if(operation=="leaveRequest"&&S(data,"days")!="")lines.Add($"Tổng thời gian nghỉ: {S(data,"days")} ngày ({S(data,"leaveType")}).");
        if(operation=="overtimeRequest"&&S(data,"hours")!="")lines.Add($"Tổng giờ tăng ca: {S(data,"hours")} giờ ({S(data,"otType")}) — tự đồng bộ sang Bảng chấm công & Bảng lương (miễn thuế phần chênh lệch OT).");
        if(operation=="advanceRequest"&&S(data,"amount")!="")lines.Add($"Số tiền tạm ứng: {Ui.FormatValue("amount",S(data,"amount"))} đ — tự khấu trừ vào Bảng lương kỳ {S(data,"deductPeriod")}.");
        if(S(data,"syncWork")=="Có")lines.Add("Đồng bộ quá trình công tác theo hợp đồng.");
        if(S(data,"syncSalary")=="Có")lines.Add("Ghi lịch sử lương trong cùng nghiệp vụ.");
        if(operation=="leave"&&S(data,"closeContracts")=="Có")lines.Add("Chấm dứt các hợp đồng còn thời hạn từ ngày nghỉ việc.");
        if(pending)lines.Add("Đề xuất chờ duyệt chưa thay đổi hồ sơ.");lines.Add("Khi áp dụng, các thay đổi công tác/lương/phép năm/tăng ca/tạm ứng được cập nhật đồng bộ.");return string.Join(" ",lines);
    }
}

internal sealed class WorkflowReviewWindow : Window {
    public bool SubmitForApproval { get; private set; }
    public WorkflowReviewWindow(string role,string operation,string title,JsonObject data,JsonObject current,JsonObject? original,List<string>? warnings=null){
        Style=(Style)Application.Current.FindResource(typeof(Window));Title="Đối chiếu nghiệp vụ";Width=900;Height=760;MinWidth=700;MinHeight=520;MaxHeight=SystemParameters.WorkArea.Height;MaxWidth=SystemParameters.WorkArea.Width;WindowStartupLocation=WindowStartupLocation.CenterOwner;
        Background=Ui.Brush("#F5F7FB");var root=new DockPanel{Margin=new Thickness(24)};Content=root;
        var heading=new StackPanel{Margin=new Thickness(0,0,0,16)};DockPanel.SetDock(heading,Dock.Top);root.Children.Add(heading);
        var caption=Ui.Text(title,22,bold:true);caption.TextWrapping=TextWrapping.Wrap;heading.Children.Add(caption);heading.Children.Add(new TextBlock{Text="Kiểm tra nội dung và ảnh hưởng đến các hồ sơ liên quan trước khi xác nhận.",TextWrapping=TextWrapping.Wrap,Foreground=Ui.Brush("#62718A"),Margin=new Thickness(0,6,0,0)});
        if(warnings is { Count:>0 }){
            var warnBox=new Border{Background=Ui.Brush("#FFF5F5"),BorderBrush=Ui.Brush("#F1B8B8"),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(8),Padding=new Thickness(14,10,14,10),Margin=new Thickness(0,12,0,0)};
            var warnStack=new StackPanel();warnBox.Child=warnStack;
            warnStack.Children.Add(Ui.Text("Cảnh báo liên kết hồ sơ cần kiểm tra trước khi xác nhận:",12,"#A23434",true));
            foreach(var w in warnings)warnStack.Children.Add(new TextBlock{Text="• "+w,FontSize=12,Foreground=Ui.Brush("#8F2626"),TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,4,0,0)});
            heading.Children.Add(warnBox);
        }
        var footer=new StackPanel{Margin=new Thickness(0,16,0,0)};DockPanel.SetDock(footer,Dock.Bottom);root.Children.Add(footer);
        var modes=new StackPanel{Margin=new Thickness(0,0,0,14)};footer.Children.Add(modes);
        var apply=new RadioButton{Content="Lưu và áp dụng nghiệp vụ",IsChecked=role=="admin",Margin=new Thickness(0,0,0,10),GroupName="WorkflowMode",Visibility=role=="admin"?Visibility.Visible:Visibility.Collapsed};modes.Children.Add(apply);
        var propose=new RadioButton{Content=role=="admin"?"Lưu thành đề xuất chờ phê duyệt":"Gửi đề xuất cho quản trị viên phê duyệt",IsChecked=role!="admin",GroupName="WorkflowMode"};modes.Children.Add(propose);
        var impact=new TextBlock{TextWrapping=TextWrapping.Wrap,Foreground=Ui.Brush(Ui.Accent),Margin=new Thickness(0,0,0,16)};footer.Children.Add(impact);
        var actions=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};footer.Children.Add(actions);
        var back=new Button{Content="Quay lại chỉnh sửa",IsCancel=true,Margin=new Thickness(0,0,10,0)};back.Click+=(_,_)=>DialogResult=false;actions.Children.Add(back);
        var confirm=new Button{IsDefault=true,Background=Ui.Brush(Ui.Accent),Foreground=Brushes.White,BorderBrush=Ui.Brush(Ui.Accent),MinWidth=150,Margin=new Thickness(0)};actions.Children.Add(confirm);
        void Update(){SubmitForApproval=role!="admin"||propose.IsChecked==true;confirm.Content=SubmitForApproval?"Xác nhận gửi duyệt":"Xác nhận áp dụng";impact.Text=ApprovalPresentation.Impact(operation,data,SubmitForApproval);}
        apply.Checked+=(_,_)=>Update();propose.Checked+=(_,_)=>Update();confirm.Click+=(_,_)=>{Update();DialogResult=true;};Update();
        var comparison=ApprovalPresentation.Changes(operation,data,current,original);root.Children.Add(Ui.Card(new ScrollViewer{Content=comparison,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled},new Thickness(16)));
    }
}
