using System.Text.Json.Nodes;

namespace BaoLai.Client;
public partial class MainWindow {
    async Task OpenBusinessWindow(string module){
        if(role=="viewer"&&module is "approvals" or "tasks" or "payroll")throw new Exception("Tài khoản chỉ xem không truy cập nghiệp vụ nội bộ.");
        var revision=googleMode?google?.Revision:null;
        if(module=="organization"){
            var org=new OrganizationWindow(role,BrowseApi,async department=>{await GoToFilteredPage("employees");departmentFilter.SelectedItem=department;},id=>OpenProfile(id)){Owner=this};await org.Reload();org.ShowDialog();
        }else if(module=="approvals"){
            var approval=new ApprovalWindow(role,BrowseApi,(id,record)=>OpenProfile(id,"approvals",record)){Owner=this};await approval.Reload();approval.ShowDialog();
        }else if(module=="payroll"){
            var staff=employees.Count>0?employees:(await BrowseApi("records/employees")).AsArray().OfType<JsonObject>().ToList();
            var payroll=new PayrollWindow(role,BrowseApi,staff,preferences.AppName,id=>OpenProfile(id)){Owner=this};await payroll.Reload();payroll.ShowDialog();
        }else{
            var tasks=new TaskBoardWindow(role,BrowseApi,openEmployee:(id,record)=>OpenProfile(id,"tasks",record)){Owner=this};await tasks.Reload();tasks.ShowDialog();
        }
        await RestorePageAfterDialog(revision);
    }
}
