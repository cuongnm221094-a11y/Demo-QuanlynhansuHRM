using System.Text.Json.Nodes;

namespace BaoLai.Client;
public partial class MainWindow {
    AiChatWindow? aiWindow;

    async Task OpenAiAssistant(){
        if(role.Length==0)return;
        if(latestDashboard==null){
            try{latestDashboard=(await BrowseApi("workspace")).AsObject();}catch{}
        }
        var staff=employees;
        if(staff.Count==0){
            try{staff=(await BrowseApi("records/employees")).AsArray().OfType<JsonObject>().ToList();}catch{}
        }
        var pageLabel=kind=="dashboard"?"Tổng quan điều hành":Schema.Names.GetValueOrDefault(kind,kind);
        if(aiWindow!=null){
            aiWindow.UpdateAppName(preferences.AppName);
            aiWindow.RefreshContext(latestDashboard,staff,pageLabel);
            if(aiWindow.WindowState==System.Windows.WindowState.Minimized)aiWindow.WindowState=System.Windows.WindowState.Normal;
            aiWindow.Activate();
            return;
        }
        aiWindow=new AiChatWindow(role,username,preferences.AppName,ConfigFolder,latestDashboard,staff,pageLabel){Owner=this};
        aiWindow.Closed+=(_,_)=>aiWindow=null;
        aiWindow.Show();
    }

    async Task OpenBusinessWindow(string module, string? initialPeriod = null){
        if(role=="viewer"&&module is "approvals" or "tasks" or "payroll" or "attendance")throw new Exception("Tài khoản chỉ xem không truy cập nghiệp vụ nội bộ.");
        var revision=googleMode?google?.Revision:null;
        if(module=="organization"){
            var org=new OrganizationWindow(role,BrowseApi,async department=>{await GoToFilteredPage("employees");departmentFilter.SelectedItem=department;},id=>OpenProfile(id)){Owner=this};await org.Reload();org.ShowDialog();
        }else if(module=="approvals"){
            var approval=new ApprovalWindow(role,BrowseApi,(id,record)=>OpenProfile(id,"approvals",record)){Owner=this};await approval.Reload();approval.ShowDialog();
        }else if(module=="attendance"){
            var staff=employees.Count>0?employees:(await BrowseApi("records/employees")).AsArray().OfType<JsonObject>().ToList();
            string? jumpToPayrollPeriod=null;
            AttendanceWindow? att=null;
            att=new AttendanceWindow(role,BrowseApi,staff,rules,id=>OpenProfile(id),p=>{jumpToPayrollPeriod=p;att?.Close();return Task.CompletedTask;},initialPeriod){Owner=this};
            await att.Reload();att.ShowDialog();
            if(!string.IsNullOrWhiteSpace(jumpToPayrollPeriod)){await OpenBusinessWindow("payroll",jumpToPayrollPeriod);return;}
        }else if(module=="payroll"){
            var staff=employees.Count>0?employees:(await BrowseApi("records/employees")).AsArray().OfType<JsonObject>().ToList();
            string? jumpToAttPeriod=null;
            PayrollWindow? payroll=null;
            payroll=new PayrollWindow(role,BrowseApi,staff,preferences.AppName,id=>OpenProfile(id),p=>{jumpToAttPeriod=p;payroll?.Close();return Task.CompletedTask;},initialPeriod,rules){Owner=this};
            await payroll.Reload();payroll.ShowDialog();
            if(!string.IsNullOrWhiteSpace(jumpToAttPeriod)){await OpenBusinessWindow("attendance",jumpToAttPeriod);return;}
        }else{
            var tasks=new TaskBoardWindow(role,BrowseApi,openEmployee:(id,record)=>OpenProfile(id,"tasks",record)){Owner=this};await tasks.Reload();tasks.ShowDialog();
        }
        await RestorePageAfterDialog(revision);
    }
}
