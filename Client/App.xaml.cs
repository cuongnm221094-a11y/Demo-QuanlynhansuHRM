using System.Windows;
namespace BaoLai.Client;
public partial class App:Application {
    protected override void OnStartup(StartupEventArgs e){System.Windows.Media.RenderOptions.ProcessRenderMode=System.Windows.Interop.RenderMode.SoftwareOnly;base.OnStartup(e);DispatcherUnhandledException+=(s,a)=>{MessageBox.Show(a.Exception.Message,"Demo Quản lý nhân sự");a.Handled=true;};new MainWindow().Show();}
}
