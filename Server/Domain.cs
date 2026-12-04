using System.Globalization;
using System.Text.Json.Nodes;
namespace BaoLai;
public static class Domain {
    public static readonly string[] Kinds=["employees","contracts","statuses","discipline","salary","files"];
    public static string S(this JsonObject o,string k)=>o[k]?.ToString().Trim()??"";
    public static DateOnly Today=>DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7));
    public static DateOnly? D(this JsonObject o,string k)=>DateOnly.TryParseExact(o.S(k),"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var d)?d:null;
    public static string? Validate(string kind,JsonObject o,Store store,string id){
        if(!Kinds.Contains(kind)||kind=="files")return "Loại dữ liệu không hợp lệ.";
        if(kind=="employees"){
            if(o.S("code")==""||o.S("name")=="")return "Cần nhập mã và họ tên nhân viên.";
            if(store.Records(kind).Any(e=>e.S("id")!=id&&e.S("code").Equals(o.S("code"),StringComparison.OrdinalIgnoreCase)))return "Mã nhân viên đã tồn tại.";
        }else if(store.Record(o.S("employeeId"))?.S("kind")!="employees")return "Nhân viên không tồn tại.";
        if(kind is "employees" or "statuses"&&o.S("status") is not("Thử việc" or "Đang làm" or "Tạm nghỉ" or "Đã nghỉ"))return "Trạng thái phải là Thử việc, Đang làm, Tạm nghỉ hoặc Đã nghỉ.";
        string[] dates=["birthDate","idDate","joinDate","probationStart","probationEnd","startDate","endDate","signedDate","eventDate","decisionDate","effectiveDate","terminationDate"];
        foreach(var f in dates)if(o.S(f)!=""&&o.D(f)==null)return $"Ngày {f} cần có dạng yyyy-MM-dd.";
        if(o.D("birthDate")>Today)return "Ngày sinh không được ở tương lai.";
        if(o.D("probationEnd")<o.D("probationStart"))return "Ngày hết thử việc phải từ ngày bắt đầu trở đi.";
        foreach(var f in new[]{"currentSalary","baseSalary","kpi","allowance","insuranceSalary"})if(o.S(f)!=""&&(!decimal.TryParse(o.S(f),NumberStyles.Number,CultureInfo.InvariantCulture,out var v)||v<0))return $"Giá trị {f} phải là số không âm.";
        if(kind=="contracts"){
            if(o.S("type") is not("Thử việc" or "Xác định thời hạn" or "Không xác định thời hạn" or "Phụ lục"))return "Loại hợp đồng không hợp lệ.";
            if(o.S("number")==""||o.D("startDate")==null||o.S("type")=="")return "Cần số hợp đồng, loại và ngày hiệu lực.";
            if(o.S("type") is not("Không xác định thời hạn" or "Phụ lục")&&o.D("endDate")==null)return "Hợp đồng có thời hạn cần ngày kết thúc.";
            if(o.S("type")=="Phụ lục"&&!store.Records(kind).Any(x=>x.S("employeeId")==o.S("employeeId")&&x.S("number")==o.S("parentNumber")&&x.S("type")!="Phụ lục"))return "Phụ lục cần số hợp đồng gốc của cùng nhân viên.";
            if(o.S("type")=="Không xác định thời hạn"&&o.D("endDate")!=null)return "Hợp đồng không thời hạn không có ngày kết thúc.";
            if(o.D("endDate")<o.D("startDate"))return "Ngày kết thúc phải từ ngày bắt đầu trở đi.";
            if(store.Records(kind).Any(e=>e.S("id")!=id&&e.S("number").Equals(o.S("number"),StringComparison.OrdinalIgnoreCase)))return "Số hợp đồng đã tồn tại.";
            if(o.S("signed")=="Đã ký"&&o.D("signedDate")==null)return "Hợp đồng đã ký cần ngày ký.";
        }
        if(kind=="statuses"&&(o.D("effectiveDate")==null||o.S("status")==""))return "Cần trạng thái và ngày hiệu lực.";
        if(kind=="discipline"&&(o.S("title")==""||o.D("eventDate")==null))return "Cần nội dung vụ việc và ngày xảy ra.";
        if(kind=="salary"&&o.D("effectiveDate")==null)return "Cần ngày hiệu lực của mức lương.";
        return null;
    }
    public static string ContractState(JsonObject o){if(o.S("type")=="Phụ lục")return "Phụ lục";if(o.S("terminated")=="Có"&&(o.D("terminationDate")==null||o.D("terminationDate")<=Today))return "Đã chấm dứt";if(o.S("signed")!="Đã ký")return "Chưa ký";if(o.D("startDate")>Today)return "Chưa hiệu lực";if(o.D("endDate")<Today)return "Hết hạn";return "Đang hiệu lực";}
    static DateOnly ContractEnd(JsonObject o){var end=o.D("endDate")??DateOnly.MaxValue;if(o.S("terminated")=="Có"&&o.D("terminationDate") is DateOnly t&&t>DateOnly.MinValue&&t.AddDays(-1)<end)end=t.AddDays(-1);return end;}
    public static JsonObject Display(JsonObject o,Store store,List<JsonObject>? contracts=null,List<JsonObject>? statuses=null){
        var result=(JsonObject)o.DeepClone();
        if(o.S("kind")=="contracts"){
            result["state"]=ContractState(o);
            result["remainingDays"]=o.D("endDate") is DateOnly d?JsonValue.Create(d.DayNumber-Today.DayNumber):null;
            result["overlap"]=o.S("type")!="Phụ lục"&&(contracts??store.Records("contracts")).Any(x=>x.S("type")!="Phụ lục"&&x.S("id")!=o.S("id")&&x.S("employeeId")==o.S("employeeId")&&x.S("signed")=="Đã ký"&&o.S("signed")=="Đã ký"&&ContractState(x)!="Đã chấm dứt"&&ContractState(o)!="Đã chấm dứt"&&(x.D("startDate")??DateOnly.MaxValue)<=ContractEnd(o)&&(o.D("startDate")??DateOnly.MaxValue)<=ContractEnd(x))?"Cần kiểm tra chồng lấn":"";
        }
        if(o.S("kind")=="employees"){
            var changes=(statuses??store.Records("statuses")).Where(x=>x.S("employeeId")==o.S("id")&&x.D("effectiveDate")<=Today).OrderBy(x=>x.D("effectiveDate")).ThenBy(x=>x.S("updatedAt")).ToList();
            foreach(var change in changes){result["status"]=change.S("status");if(change.S("department")!=""){result["department"]=change.S("department");result["departmentId"]=change.S("departmentId");}if(change.S("position")!=""){result["position"]=change.S("position");result["positionId"]=change.S("positionId");}}
            if(o.D("birthDate") is DateOnly b){var age=Today.Year-b.Year;if(b.AddYears(age)>Today)age--;result["age"]=age;result["birthMonth"]=b.Month;}
        }
        return result;
    }
}
