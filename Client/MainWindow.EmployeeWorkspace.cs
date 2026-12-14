using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace BaoLai.Client;

public partial class MainWindow {
    bool employeeQuickView;
    Border employeeViewSwitch=new(),employeePreview=new();
    Button employeeListButton=new(),employeeQuickButton=new();
    ColumnDefinition employeePreviewColumn=new();
    ScrollViewer employeePreviewScroll=new();
    double employeeWorkspaceWidth;

    Border BuildEmployeeViewSwitch(){
        var modes=new StackPanel{Orientation=Orientation.Horizontal};
        employeeListButton=ModeButton("\uE8FD","Danh sách",false);
        employeeQuickButton=ModeButton("\uE890","Xem nhanh",true);
        modes.Children.Add(employeeListButton);
        modes.Children.Add(employeeQuickButton);
        employeeViewSwitch=new Border{
            Background=Ui.Brush("#EFF4F6"),CornerRadius=new CornerRadius(9),Padding=new Thickness(3),
            Margin=new Thickness(0,0,8,8),HorizontalAlignment=HorizontalAlignment.Left,Child=modes
        };
        return employeeViewSwitch;

        Button ModeButton(string glyph,string label,bool showQuickView){
            var button=Button(label,()=>SetEmployeeView(showQuickView));
            button.Content=IconLabel(glyph,label);
            button.Margin=new Thickness(0);
            button.Padding=new Thickness(12,5,12,5);
            button.MinHeight=30;
            AutomationProperties.SetName(button,label);
            return button;
        }
    }

    Grid BuildEmployeeSplit(Grid host){
        var tableHost=new Grid();
        host.ColumnDefinitions.Add(new ColumnDefinition());
        employeePreviewColumn=new ColumnDefinition{Width=new GridLength(0)};
        host.ColumnDefinitions.Add(employeePreviewColumn);
        host.Children.Add(tableHost);
        employeePreviewScroll=new ScrollViewer{
            VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled
        };
        employeePreview=new Border{
            Visibility=Visibility.Collapsed,BorderBrush=Ui.Brush(Ui.Line),BorderThickness=new Thickness(1,1,0,1),
            Background=Ui.Brush("#F6F9FA"),Child=employeePreviewScroll
        };
        AutomationProperties.SetName(employeePreviewScroll,"Xem nhanh hồ sơ");
        Grid.SetColumn(employeePreview,1);
        host.Children.Add(employeePreview);
        host.SizeChanged+=(_,e)=>{
            if(!e.WidthChanged)return;
            employeeWorkspaceWidth=e.NewSize.Width;
            ResizeEmployeePreview();
        };
        return tableHost;
    }

    bool ShowingEmployeePreview=>kind=="employees"&&employeeQuickView;

    void SetEmployeeView(bool quick){
        if(kind!="employees"||employeeQuickView==quick)return;
        employeeQuickView=quick;
        ConfigureEmployeeView();
        ApplyEmployeeColumnVisibility();
        FitPrimaryColumns();
        UpdateEmployeePreview(chooseFirst:true);
    }

    void ConfigureEmployeeView(){
        var visible=kind=="employees";
        employeeViewSwitch.Visibility=visible?Visibility.Visible:Visibility.Collapsed;
        listTitle.Visibility=visible?Visibility.Collapsed:Visibility.Visible;
        contractColumns.Visibility=visible&&!employeeQuickView?Visibility.Visible:Visibility.Collapsed;
        employeePreview.Visibility=ShowingEmployeePreview?Visibility.Visible:Visibility.Collapsed;
        SetMode(employeeListButton,!employeeQuickView);
        SetMode(employeeQuickButton,employeeQuickView);
        ResizeEmployeePreview();
        if(ShowingEmployeePreview)message.Text="Chọn nhân viên để xem nhanh. Nhấn Enter để mở hồ sơ.";
        else if(visible)message.Text="Chọn một dòng và nhấn Enter để mở hồ sơ.";
    }

    static void SetMode(Button button,bool active){
        button.Background=active?Brushes.White:Brushes.Transparent;
        button.BorderBrush=active?Ui.Brush(Ui.Line):Brushes.Transparent;
        button.Foreground=Ui.Brush(active?Ui.Accent:Ui.Muted);
        AutomationProperties.SetItemStatus(button,active?"Đang chọn":"");
    }

    void ResizeEmployeePreview(){
        employeePreviewColumn.Width=ShowingEmployeePreview
            ?new GridLength(Math.Clamp(employeeWorkspaceWidth*.35,244,390))
            :new GridLength(0);
    }

    void ApplyEmployeeColumnVisibility(){
        if(kind!="employees")return;
        foreach(var column in table.Columns){
            var hide=employeeQuickView&&(column==table.Columns[^1]||
                column.SortMemberPath is "[department]" or "[position]" or "[currentContractNumber]" or "[contractEndDate]");
            column.Visibility=hide?Visibility.Collapsed:Visibility.Visible;
        }
    }

    void UpdateEmployeePreview(bool chooseFirst=false){
        if(!ShowingEmployeePreview){
            employeePreviewScroll.Content=null;
            return;
        }
        if(chooseFirst&&table.SelectedItem==null&&table.Items.Count>0){
            table.SelectedIndex=0;
            return; // SelectionChanged updates the panel.
        }
        employeePreviewScroll.Content=BuildEmployeePreview(Selected());
        employeePreviewScroll.ScrollToTop();
    }

    UIElement BuildEmployeePreview(JsonObject? employee){
        var panel=new StackPanel{Margin=new Thickness(14,12,14,12)};
        if(employee==null){
            var empty=Ui.Text("Chọn một nhân viên trong danh sách để xem hồ sơ.",13,Ui.Muted);
            empty.TextWrapping=TextWrapping.Wrap;
            panel.Children.Add(empty);
            return panel;
        }

        string Value(string key)=>Ui.FormatValue(key,employee[key]?.ToString()??"");
        var id=Value("id");
        var identity=new StackPanel();
        panel.Children.Add(Ui.Card(identity,new Thickness(12)));
        var person=new DockPanel{Margin=new Thickness(0,0,0,8)};
        identity.Children.Add(person);
        var avatar=Ui.Avatar(Value("name"),38);
        avatar.Margin=new Thickness(0,0,9,0);
        avatar.VerticalAlignment=VerticalAlignment.Top;
        DockPanel.SetDock(avatar,Dock.Left);
        person.Children.Add(avatar);
        var labels=new StackPanel();
        person.Children.Add(labels);
        var name=Ui.Text(Value("name"),17,Ui.Ink,true);
        name.TextWrapping=TextWrapping.Wrap;
        labels.Children.Add(name);
        labels.Children.Add(Ui.Text(Value("code"),12,Ui.Muted));
        var actions=new DockPanel();
        identity.Children.Add(actions);
        var status=Value("status");
        if(status.Length>0){
            var (ink,fill)=Ui.StatusColors(status);
            var badge=Ui.Badge(status,ink,fill);
            badge.VerticalAlignment=VerticalAlignment.Center;
            DockPanel.SetDock(badge,Dock.Left);
            actions.Children.Add(badge);
        }
        var open=Button("Mở hồ sơ  ›",async()=>await Guard(()=>OpenProfile(id)),true);
        open.Margin=new Thickness(0);
        open.Padding=new Thickness(10,5,10,5);
        open.MinHeight=29;
        open.FontSize=12;
        open.HorizontalAlignment=HorizontalAlignment.Right;
        actions.Children.Add(open);

        var work=new StackPanel();
        var workCard=Ui.Card(work,new Thickness(12,9,12,10));
        workCard.Margin=new Thickness(0,8,0,0);
        panel.Children.Add(workCard);
        work.Children.Add(Ui.Text("Thông tin công việc",13,Ui.Ink,true));
        AddDetail("Phòng ban",Value("department"));
        AddDetail("Vị trí",Value("position"));
        AddDetail("Ngày vào làm",Value("joinDate"));
        if(Value("tenure").Length>0)AddDetail("Thâm niên",Value("tenure"));
        if(status=="Thử việc")AddDetail("Hết thử việc",Value("probationEnd"));
        if(role!="viewer"&&employee["profileCompleteness"]!=null)AddDetail("Hoàn thiện",Value("profileCompleteness")+"%");
        if(role!="viewer"&&employee["annualLeaveQuota"]!=null)AddDetail("Phép năm",$"{Value("annualLeaveRemaining")} / {Value("annualLeaveQuota")} ngày");
        if(role!="viewer"&&Value("monthOvertimeHours") is string ot&&ot.Length>0&&ot!="0")AddDetail("OT tháng này",ot+" giờ");
        if(role!="viewer"&&Value("pendingAdvanceAmount") is string adv&&adv.Length>0&&adv!="0")AddDetail("Tạm ứng chờ trừ",adv+" đ");
        if(role!="viewer"&&Value("latestReviewRating").Length>0)AddDetail("Đánh giá gần nhất",Value("latestReviewRating"));

        var related=new StackPanel();
        var relatedCard=Ui.Card(related,new Thickness(12,9,12,9));
        relatedCard.Margin=new Thickness(0,8,0,0);
        panel.Children.Add(relatedCard);
        related.Children.Add(Ui.Text("Nghiệp vụ liên quan",13,Ui.Ink,true));
        var number=Value("currentContractNumber");
        var expiry=Value("contractEndDate");
        var links=new System.Windows.Controls.Primitives.UniformGrid{Columns=2,Margin=new Thickness(0,3,0,0)};
        related.Children.Add(links);
        AddLink("Hợp đồng","\uE8A5","contracts",Value("currentContractId"));
        AddLink("Công tác","\uE8AB","statuses");
        if(role!="viewer"){
            AddLink("Nghỉ phép","\uE787","leaves");
            AddLink("Tăng ca (OT)","\uE916","overtime");
            AddLink("Tạm ứng","\uE8C7","advances");
            AddLink("Kỷ luật","\uE7BA","discipline");
            AddLink("Tài sản","\uE7F8","assets");
            AddLink("Tài liệu","\uE8B7","files");
        }
        if(number.Length>0){
            var contract=Ui.Text(expiry.Length>0?$"{number} · Hết hạn {expiry}":number,11,Ui.Muted);
            contract.Margin=new Thickness(0,6,0,0);
            contract.TextWrapping=TextWrapping.Wrap;
            related.Children.Add(contract);
        }
        return panel;

        void AddDetail(string label,string value){
            var line=new Grid{Margin=new Thickness(0,5,0,0)};
            line.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(87)});
            line.ColumnDefinitions.Add(new ColumnDefinition());
            var key=Ui.Text(label,11,Ui.Muted);
            key.VerticalAlignment=VerticalAlignment.Top;
            line.Children.Add(key);
            var detail=Ui.Text(value.Length==0?"—":value,11,Ui.Ink,true);
            detail.TextWrapping=TextWrapping.Wrap;
            Grid.SetColumn(detail,1);
            line.Children.Add(detail);
            work.Children.Add(line);
        }

        void AddLink(string label,string glyph,string section,string? recordId=null){
            var link=Button(label,async()=>await Guard(()=>OpenProfile(id,section,recordId)));
            link.Content=IconLabel(glyph,label);
            link.HorizontalContentAlignment=HorizontalAlignment.Left;
            link.Foreground=Ui.Brush(Ui.Accent);
            link.Background=Ui.Brush("#EFF5F5");
            link.BorderBrush=Brushes.Transparent;
            link.Margin=new Thickness(0,3,4,0);
            link.Padding=new Thickness(6,3,5,3);
            link.MinHeight=25;
            AutomationProperties.SetName(link,label);
            links.Children.Add(link);
        }
    }

    static StackPanel IconLabel(string glyph,string label){
        var line=new StackPanel{Orientation=Orientation.Horizontal};
        var icon=Ui.Icon(glyph,13,Ui.Accent);
        icon.Margin=new Thickness(0,0,8,0);
        line.Children.Add(icon);
        line.Children.Add(Ui.Text(label,12,Ui.Ink,true));
        return line;
    }
}
