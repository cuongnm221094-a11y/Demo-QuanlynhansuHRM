using System.Data;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace BaoLai.Client;

public partial class MainWindow {
    sealed record ListViewState(string Query, string? Status, string? Department, string? SelectedId, double Offset, string Sort);
    readonly Dictionary<string,ListViewState> pageViews=new(StringComparer.Ordinal);
    string renderedColumnKey="";

    ListViewState CaptureListView()=>new(search.Text,filter.SelectedItem as string,departmentFilter.SelectedItem as string,
        Selected()?["id"]?.ToString(),GridScrollViewer(table)?.VerticalOffset??0,(table.ItemsSource as DataView)?.Sort??"");

    void RestoreListPosition(ListViewState state){
        if(table.ItemsSource is not DataView view)return;
        if(state.Sort.Length>0)ApplyViewSort(view,state.Sort);
        if(state.SelectedId is { } id)SelectListRow(view,id);
        var currentTable=table;
        _=Dispatcher.InvokeAsync(()=>{
            if(table!=currentTable||table.ItemsSource!=view)return;
            var scroll=GridScrollViewer(table);
            if(scroll!=null)scroll.ScrollToVerticalOffset(state.Offset);
            else if(table.SelectedItem is { } selected)table.ScrollIntoView(selected);
        },DispatcherPriority.Loaded);
    }

    void SelectListRow(DataView view,string id)=>
        table.SelectedItem=view.Cast<DataRowView>().FirstOrDefault(row=>rows[(int)row["_index"]]["id"]?.ToString()==id);

    static void ApplyViewSort(DataView view,string sort){
        try{view.Sort=sort;}
        catch(IndexOutOfRangeException){ /* A saved sort can refer to an optional column. */ }
    }

    static ScrollViewer? GridScrollViewer(DependencyObject node){
        for(var index=0;index<VisualTreeHelper.GetChildrenCount(node);index++){
            var child=VisualTreeHelper.GetChild(node,index);
            if(child is ScrollViewer scroll)return scroll;
            if(GridScrollViewer(child) is { } nested)return nested;
        }
        return null;
    }

    async Task GoToFilteredPage(string page,string status="Tất cả",string? department=null,bool scrollToAlerts=false){
        await Load(page);
        renderingPage=true;
        try{
            search.Clear();
            if(!string.IsNullOrWhiteSpace(department)&&departmentFilter.Items.Contains(department))
                departmentFilter.SelectedItem=department;
            else departmentFilter.SelectedIndex=0;
            filter.SelectedItem=filter.Items.Contains(status)?status:"Tất cả";
        }finally{renderingPage=false;}
        ApplyFilter();
        GridScrollViewer(table)?.ScrollToTop();
        if(page=="dashboard"&&(scrollToAlerts||status!="Tất cả"))ScrollDashboardToAlerts();
    }
}
