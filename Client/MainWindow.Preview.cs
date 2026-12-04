#if DEBUG
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Text.Json.Nodes;

namespace BaoLai.Client;
public partial class MainWindow {
    async Task RunUiPreview(string token){
        storageMode=StorageMode.Legacy;
        http.DefaultRequestHeaders.Authorization=new("Bearer",token);role=Environment.GetEnvironmentVariable("BAOLAI_UI_ROLE")??"admin";username="HR Demo";
        rules=(await Api("rules")).AsObject();ShowShell();await Load(Environment.GetEnvironmentVariable("BAOLAI_UI_PAGE")??"dashboard");IsEnabled=true;
        if(Environment.GetEnvironmentVariable("BAOLAI_UI_VERIFY")=="1"){
            void Check(bool condition,string name){if(!condition)throw new Exception("UI check failed: "+name);}
            Check(Ui.FormatValue("code","2026-11-13")=="2026-11-13","date-like code stays literal");
            Check(Ui.FormatValue("endDate","2026-11-13")=="13/11/2026","date presentation");
            Check(Ui.FormatValue("kpi","3000000.3")=="3.000.000,3","fractional money preserved");
            Check(Ui.FormatValue("currentSalary","10000000")=="10.000.000","grouped money");
            var page=kind;await Load("employees");filter.SelectedItem="Đang làm";Check(table.Items.Count==employees.Count(x=>x["status"]?.ToString()=="Đang làm"),"status filter");
            filter.SelectedIndex=0;search.Text="__NO_MATCH_UI_CHECK__";Check(table.Items.Count==0&&emptyState.Visibility==Visibility.Visible,"empty results");
            search.Text="";Check(table.Items.Count==employees.Count,"clear search");
            await Load("contracts");if(rows.Count>0){var raw=rows[0]["endDate"]?.ToString()??"";search.Text=Ui.FormatValue("endDate",raw);Check(table.Items.Count>0,"displayed-date search");}
            await Load("salary");if(rows.Count>0){search.Text=Ui.FormatValue("currentSalary",rows[0]["currentSalary"]?.ToString()??"");Check(table.Items.Count>0,"displayed-money search");}
            await Load(page);File.WriteAllText(Environment.GetEnvironmentVariable("BAOLAI_UI_SNAPSHOT")+".checks","9 formatting and UI filter checks passed");
        }
        if(Environment.GetEnvironmentVariable("BAOLAI_UI_WIDTH") is string width)Width=double.Parse(width);
        if(Environment.GetEnvironmentVariable("BAOLAI_UI_HEIGHT") is string height)Height=double.Parse(height);
        if(Environment.GetEnvironmentVariable("BAOLAI_UI_SEARCH") is string query)search.Text=query;
        var output=Environment.GetEnvironmentVariable("BAOLAI_UI_SNAPSHOT");if(output==null)return;
        await Snapshot(this,output);
        foreach(var module in (Environment.GetEnvironmentVariable("BAOLAI_UI_BUSINESS")??"").Split(',',StringSplitOptions.RemoveEmptyEntries)){
            Window window;
            if(module=="organization"){var org=new OrganizationWindow(role,Api){Owner=this};await org.Reload();window=org;}
            else if(module=="approvals"){var approval=new ApprovalWindow(role,Api){Owner=this};await approval.Reload();window=approval;}
            else {var tasks=new TaskBoardWindow(role,Api){Owner=this};await tasks.Reload();window=tasks;}
            window.Show();await Snapshot(window,output+"."+module+".png");window.Close();
        }
        if(Environment.GetEnvironmentVariable("BAOLAI_UI_PROFILE") is string id&&!string.IsNullOrWhiteSpace(id)){var profile=new EmployeeProfileWindow(id,role,rules,Api,UploadForProfile,DownloadForProfile){Owner=this};await profile.Reload();if(Environment.GetEnvironmentVariable("BAOLAI_UI_SECTION") is string section)profile.SelectSection(section);profile.Show();await Snapshot(profile,output+".profile.png");profile.Close();}
        if(Environment.GetEnvironmentVariable("BAOLAI_UI_FORM") is string formKind&&!string.IsNullOrWhiteSpace(formKind)){var source=employees.FirstOrDefault()?.DeepClone().AsObject()??new JsonObject();if(formKind=="upload")source=new JsonObject();var organization=(await Api("organization")).AsObject();var form=new EditWindow(formKind,source,employees,rules,organization:organization){Owner=this};if(formKind=="upload")form.Height=300;form.Show();await Snapshot(form,output+".form.png");form.Close();}
        ShowLogin();await Snapshot(this,output+".login.png");
        File.WriteAllText(output+".done","Rendered successfully");Close();
    }
    static async Task Snapshot(Window window,string output){
        await window.Dispatcher.InvokeAsync(()=>{},System.Windows.Threading.DispatcherPriority.Render);window.UpdateLayout();await Task.Delay(150);
        var visual=(FrameworkElement)window.Content;var bitmap=new RenderTargetBitmap((int)(visual.ActualWidth+visual.Margin.Left+visual.Margin.Right),(int)(visual.ActualHeight+visual.Margin.Top+visual.Margin.Bottom),96,96,PixelFormats.Pbgra32);bitmap.Render(window);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));using var stream=File.Create(output);encoder.Save(stream);
    }
}
#endif
