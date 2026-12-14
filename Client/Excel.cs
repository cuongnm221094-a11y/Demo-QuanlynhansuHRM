using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using System.Globalization;
using System.Text.RegularExpressions;
namespace BaoLai.Client;
public static class Excel {
    static XNamespace ns="http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    public sealed record RowIssue(int RowNumber,string Field,string Message,string? OriginalValue=null);
    public record Preview(List<JsonObject> Rows,List<string> FileErrors){
        public List<int> RowNumbers {get;}=[];
        public List<RowIssue> RowIssues {get;}=[];
        public IReadOnlyList<string> Errors=>[ ..FileErrors,..RowIssues.Select(issue=>issue.Message) ];
        public List<string> IgnoredColumns {get;}=[];
        public List<string> MappedFields {get;}=[];
        public string Sheet {get;init;}="";
        public int FormulaValues {get;set;}
        public int CalculatedProbationDates {get;set;}
    }
    const string SourceRowLabel="Dòng Excel gốc", CorrectionLabel="Trường và lỗi cần sửa";
    static readonly HashSet<string> IdentifierFields=new(StringComparer.Ordinal){"code","idNumber","taxCode","socialInsuranceNo","phone","bankAccount"};
    static readonly string[] DateFormats=["yyyy-MM-dd","d/M/yyyy","d-M-yyyy","d.M.yyyy","yyyy-MM-dd'T'HH:mm:ss","yyyy-MM-dd'T'HH:mm:ss.fff"];
    static string NormalizeLabel(string text){
        var normalized=text.Normalize(NormalizationForm.FormD).ToLowerInvariant().Replace('đ','d');
        return string.Concat(normalized.Where(char.IsLetterOrDigit));
    }
    static Dictionary<string,string> EmployeeAliases(){
        var aliases=new Dictionary<string,string>(StringComparer.Ordinal);
        void Add(string key,params string[] labels){foreach(var label in labels)aliases[NormalizeLabel(label)]=key;}
        foreach(var field in Schema.Employee)Add(field.Key,field.Label,field.Key);
        Add("code","Mã số NV","Mã NV","Mã số nhân viên");Add("name","Họ tên","Tên nhân viên");
        Add("department","Đơn vị","Bộ phận");Add("position","Chức danh","Vị trí");
        Add("managerId","ID quản lý","Quản lý");
        Add("status","Trạng thái","Tình trạng làm việc","Tình trạng công tác");
        Add("joinDate","Ngày vào làm","Ngày bắt đầu làm việc","Ngày gia nhập");
        Add("maritalStatus","Tình trạng hôn nhân");Add("children","Số người con");
        Add("idNumber","CCCD","CMND","Số CMND","CCCD/CMND","Số CCCD/CMND");Add("idDate","Ngày cấp","Ngày cấp giấy tờ");
        Add("idExpiryDate","Hạn CCCD","Ngày hết hạn CCCD/CMND");
        Add("socialInsuranceNo","Số sổ BHXH","Số BHXH","BHXH");
        Add("healthInsurancePlace","Nơi khám chữa bệnh","Nơi KCB ban đầu","Bệnh viện KCB");
        Add("education","Học vấn","Trình độ");Add("school","Trường","Trường đào tạo");
        Add("workEmail","Email công ty");Add("phone","Điện thoại","SĐT","Số ĐT");Add("bankAccount","STK","Tài khoản ngân hàng");
        Add("probationStart","Ngày thử việc","Ngày bắt đầu thử việc");Add("probationEnd","Ngày kết thúc thử việc","Ngày hết thử việc");
        Add("address","Địa chỉ liên hệ");Add("street","Số đường","Số nhà/đường");Add("district","Huyện/Quận","Quận/Huyện");Add("province","Tỉnh/TP","Tỉnh/Thành phố");
        return aliases;
    }
    public static Preview ReadEmployees(string path,int? probationDays=null){
        using var zip=ZipFile.OpenRead(path);
        if(zip.Entries.Sum(entry=>entry.Length)>100_000_000)throw new InvalidDataException("File Excel quá lớn.");
        XDocument Read(string part){using var stream=zip.GetEntry(part)?.Open()??throw new InvalidDataException("File Excel thiếu thành phần "+part);return XDocument.Load(stream);}
        var strings=zip.GetEntry("xl/sharedStrings.xml")!=null?Read("xl/sharedStrings.xml").Descendants(ns+"si").Select(item=>string.Concat(item.Descendants(ns+"t").Select(node=>node.Value))).ToArray():[];
        var workbook=Read("xl/workbook.xml");
        var epoch1904=(string?)workbook.Root?.Element(ns+"workbookPr")?.Attribute("date1904") is "1" or "true";
        var aliases=EmployeeAliases();var fields=Schema.Employee.ToDictionary(field=>field.Key);
        XNamespace rns="http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        var relationships=Read("xl/_rels/workbook.xml.rels").Root!.Elements().ToDictionary(node=>(string)node.Attribute("Id")!);
        string Value(XElement cell){
            var raw=cell.Element(ns+"v")?.Value??"";
            return (string?)cell.Attribute("t") switch{
                "s"=>int.TryParse(raw,out var index)&&index>=0&&index<strings.Length?strings[index]:"",
                "inlineStr"=>string.Concat(cell.Descendants(ns+"t").Select(node=>node.Value)),_=>raw
            };
        }
        var visible=workbook.Descendants(ns+"sheet").Where(sheet=>(string?)sheet.Attribute("state") is null or "visible").ToArray();
        var preferred=visible.FirstOrDefault(sheet=>NormalizeLabel((string?)sheet.Attribute("name")??"")=="danhsachnhanvien");
        var matches=new List<(string Name,XElement[] Rows,XElement Header)>();
        foreach(var sheet in preferred==null?visible:[preferred]){
            var id=(string?)sheet.Attribute(rns+"id")??"";
            if(!relationships.TryGetValue(id,out var relation)||(string?)relation.Attribute("TargetMode")=="External"||!((string?)relation.Attribute("Type")??"").EndsWith("/worksheet",StringComparison.Ordinal))continue;
            var target=(string?)relation.Attribute("Target")??"";
            var part=target.StartsWith('/')?target.TrimStart('/'):new Uri(new Uri("https://local/xl/"),target).AbsolutePath.TrimStart('/');
            var rows=Read(part).Root?.Element(ns+"sheetData")?.Elements(ns+"row").ToArray()??[];
            var header=rows.Take(50).FirstOrDefault(row=>{
                var keys=row.Elements(ns+"c").Select(cell=>aliases.GetValueOrDefault(NormalizeLabel(Value(cell)))).ToHashSet();
                return keys.Contains("code")&&keys.Contains("name");
            });
            if(header!=null)matches.Add(((string?)sheet.Attribute("name")??"",rows,header));
        }
        if(matches.Count==0)return new([], ["Không tìm thấy bảng có cả cột Mã nhân viên và Họ và tên trong 50 dòng đầu của trang tính hiển thị."]);
        if(matches.Count>1)return new([], ["Có nhiều trang tính chứa danh sách nhân viên. Đặt tên trang cần nhập là “Danh sách nhân viên”."]);
        var (sheetName,sourceRows,headerRow)=matches[0];
        var preview=new Preview([],[]){Sheet=sheetName};
        var mapping=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        foreach(var cell in headerRow.Elements(ns+"c")){
            var label=Value(cell).Trim();if(label.Length==0)continue;
            if(!aliases.TryGetValue(NormalizeLabel(label),out var key)){
                if(label is not(SourceRowLabel or CorrectionLabel))preview.IgnoredColumns.Add(label);
                continue;
            }
            if(mapping.ContainsValue(key)){preview.FileErrors.Add($"Tiêu đề bị trùng trường “{fields.GetValueOrDefault(key)?.Label??label}”. Giữ một cột cho mỗi thông tin.");continue;}
            mapping.Add(Column(cell),key);
            if(fields.ContainsKey(key))preview.MappedFields.Add(key);
        }
        if(preview.FileErrors.Count>0)return preview;
        var widths=IdentifierFormats(zip.GetEntry("xl/styles.xml") is null?null:Read("xl/styles.xml"));
        string EntryValue(XElement cell,string key){
            var value=Value(cell).Trim();
            return IdentifierFields.Contains(key)&&value is "-" or "–" or "—"?"":value;
        }
        foreach(var row in sourceRows.SkipWhile(node=>node!=headerRow).Skip(1)){
            var cells=row.Elements(ns+"c").Where(cell=>mapping.ContainsKey(Column(cell))).ToArray();
            var hasEntry=cells.Any(cell=>{
                var key=mapping[Column(cell)];
                return key is "code" or "name"
                    ?EntryValue(cell,key)!=""||(cell.Element(ns+"f")!=null&&cell.Element(ns+"v")==null)
                    :cell.Element(ns+"f")==null&&EntryValue(cell,key)!="";
            });
            if(!hasEntry)continue;
            if(preview.Rows.Count==5000){preview.FileErrors.Add("Mỗi lô nhập tối đa 5.000 hồ sơ. Chia file thành các đợt nhỏ hơn.");break;}
            var rowNumber=(int?)row.Attribute("r")??Array.IndexOf(sourceRows,row)+1;
            var obj=new JsonObject();
            foreach(var field in Schema.Employee)obj[field.Key]="";
            var addressParts=new Dictionary<string,string>(StringComparer.Ordinal);
            RowIssue? probationFormulaIssue=null;
            foreach(var cell in cells){
                var key=mapping[Column(cell)];var field=fields.GetValueOrDefault(key);
                var label=field?.Label.TrimEnd(' ','*')??key;
                var address=(string?)cell.Attribute("r")??rowNumber.ToString(CultureInfo.InvariantCulture);
                var raw=EntryValue(cell,key);var value=raw;var formula=cell.Element(ns+"f")!=null;var type=(string?)cell.Attribute("t")??"n";
                RowIssue Issue(string reason)=>new(rowNumber,key,$"Ô {address}, {label}: {reason}",raw);
                void Error(string reason)=>preview.RowIssues.Add(Issue(reason));
                if(type=="e"||(formula&&(cell.Element(ns+"v") is null||(type=="n"&&value.Length==0)))){
                    if(key=="probationEnd"&&probationDays is >=1 and <=365)probationFormulaIssue=Issue("Tính lại công thức trong Excel hoặc nhập ngày bắt đầu thử việc hợp lệ.");
                    else Error("Công thức chưa có kết quả hợp lệ. Tính lại trong Excel rồi lưu file.");
                    continue;
                }
                if(value.Length==0)continue;
                if(field?.Type=="date"&&!TryDate(value,type,epoch1904,out value)){Error("Ngày không hợp lệ. Dùng ngày Excel hoặc dd/mm/yyyy.");continue;}
                if(IdentifierFields.Contains(key)&&type=="n"){
                    if(!decimal.TryParse(value,NumberStyles.Float,CultureInfo.InvariantCulture,out var number)||number<0||number!=decimal.Truncate(number)||number>=1_000_000_000_000_000m){Error("Mã hoặc số định danh cần lưu dưới dạng Văn bản để giữ nguyên chữ số.");continue;}
                    var style=(int?)cell.Attribute("s")??0;
                    value=number.ToString("0",CultureInfo.InvariantCulture).PadLeft(widths.GetValueOrDefault(style),'0');
                }
                if(field?.Options is { } options){
                    var normalized=NormalizeLabel(value);
                    var option=options.FirstOrDefault(item=>NormalizeLabel(item)==normalized);
                    if(option==null){Error("Chọn một trong các giá trị: "+string.Join(", ",options)+".");continue;}
                    value=option;
                }
                if(formula)preview.FormulaValues++;
                if(field!=null)obj[key]=value;else addressParts[key]=value;
            }
            if(obj["code"]!.ToString()=="")preview.RowIssues.Add(new(rowNumber,"code",$"Dòng {rowNumber}: cần nhập Mã nhân viên."));
            if(obj["name"]!.ToString()=="")preview.RowIssues.Add(new(rowNumber,"name",$"Dòng {rowNumber}: cần nhập Họ và tên."));
            if(obj["status"]!.ToString()=="")obj["status"]="Đang làm";
            if(obj["address"]!.ToString()=="")obj["address"]=string.Join(", ",new[]{"street","district","province"}.Where(addressParts.ContainsKey).Select(key=>addressParts[key]));
            if(obj["probationEnd"]!.ToString()==""&&probationDays is >=1 and <=365&&DateTime.TryParseExact(obj["probationStart"]!.ToString(),"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var start)&&start<=DateTime.MaxValue.AddDays(-probationDays.Value)){
                obj["probationEnd"]=Calculations.ProbationEnd(start,probationDays.Value).ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);preview.CalculatedProbationDates++;
            }else if(probationFormulaIssue!=null)preview.RowIssues.Add(probationFormulaIssue);
            if(DateOnly.TryParseExact(obj["birthDate"]!.ToString(),"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var birth)&&birth>DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7)))preview.RowIssues.Add(new(rowNumber,"birthDate",$"Dòng {rowNumber}: ngày sinh không được ở tương lai."));
            if(obj["probationStart"]!.ToString()!=""&&obj["probationEnd"]!.ToString()!=""&&string.CompareOrdinal(obj["probationEnd"]!.ToString(),obj["probationStart"]!.ToString())<0)preview.RowIssues.Add(new(rowNumber,"probationEnd",$"Dòng {rowNumber}: ngày kết thúc thử việc trước ngày bắt đầu."));
            preview.Rows.Add(obj);preview.RowNumbers.Add(rowNumber);
        }
        var codes=preview.Rows.Select((row,index)=>(Code:row["code"]!.ToString(),RowNumber:preview.RowNumbers[index]))
            .Where(row=>row.Code!="").GroupBy(row=>row.Code,StringComparer.OrdinalIgnoreCase);
        foreach(var group in codes){
            var firstTwo=group.Take(2).ToArray();
            if(firstTwo.Length<2)continue;
            foreach(var row in group){
                var other=firstTwo[row.RowNumber==firstTwo[0].RowNumber?1:0].RowNumber;
                preview.RowIssues.Add(new(row.RowNumber,"code",$"Dòng {row.RowNumber}: mã nhân viên trùng với dòng {other}. Kiểm tra và cấp mã riêng cho mỗi nhân viên."));
            }
        }
        return preview;
    }
    static string Column(XElement cell)=>new(((string?)cell.Attribute("r")??"").TakeWhile(char.IsLetter).ToArray());
    static Dictionary<int,int> IdentifierFormats(XDocument? styles){
        var formats=styles?.Root?.Element(ns+"numFmts")?.Elements(ns+"numFmt").Select(node=>(Id:(int?)node.Attribute("numFmtId")??0,Format:(string?)node.Attribute("formatCode")??""))
            .Where(pair=>Regex.IsMatch(pair.Format,@"\A0{1,32}\z")).ToDictionary(pair=>pair.Id,pair=>pair.Format.Length)??[];
        return styles?.Root?.Element(ns+"cellXfs")?.Elements(ns+"xf").Select((node,index)=>(Index:index,Width:formats.GetValueOrDefault((int?)node.Attribute("numFmtId")??0))).Where(pair=>pair.Width>0).ToDictionary(pair=>pair.Index,pair=>pair.Width)??[];
    }
    static bool TryDate(string value,string type,bool epoch1904,out string normalized){
        normalized="";DateTime date;
        if(type=="n"&&double.TryParse(value,NumberStyles.Float,CultureInfo.InvariantCulture,out var serial)){
            if(!double.IsFinite(serial)||serial<(epoch1904?0:1)||(!epoch1904&&Math.Floor(serial)==60))return false;
            try{date=epoch1904?new DateTime(1904,1,1).AddDays(serial):DateTime.FromOADate(serial<60?serial+1:serial);}
            catch(ArgumentException){return false;}
        }else if(!DateTime.TryParseExact(value,DateFormats,CultureInfo.InvariantCulture,DateTimeStyles.None,out date))return false;
        normalized=date.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);return true;
    }
    public static void Write(string path,Field[] fields,List<JsonObject> data)=>Write(path,fields,data,template:false);
    public static void WriteEmployeeTemplate(string path)=>Write(path,Schema.Employee,[],template:true);
    public static void WriteEmployeeErrors(string path,Preview batch,bool replaceExisting=false){
        var byRow=batch.RowIssues.ToLookup(issue=>issue.RowNumber);
        var data=new List<JsonObject>();
        var highlights=new List<HashSet<string>>();
        for(var index=0;index<batch.Rows.Count;index++){
            var number=batch.RowNumbers[index];
            if(!byRow.Contains(number))continue;
            var reasons=byRow[number].ToArray();
            var row=(JsonObject)batch.Rows[index].DeepClone();
            foreach(var reason in reasons)
                if(reason.OriginalValue is { } value)row[reason.Field]=value;
            row["sourceRow"]=number.ToString(CultureInfo.InvariantCulture);
            row["correction"]=string.Join("\n",reasons.Select(reason=>reason.Message).Distinct());
            data.Add(row);
            highlights.Add(reasons.Select(reason=>reason.Field).ToHashSet());
        }
        Field[] fields=[..Schema.Employee.Take(2),new("sourceRow",SourceRowLabel),new("correction",CorrectionLabel),..Schema.Employee.Skip(2)];
        Write(path,fields,data,template:true,highlights,replaceExisting);
    }

    static void Write(string path,Field[] fields,List<JsonObject> data,bool template,List<HashSet<string>>? highlights=null,bool replaceExisting=true){
        using var bytes=new MemoryStream();using var zip=new ZipArchive(bytes,ZipArchiveMode.Create,true);
        void Put(string p,string content){using var writer=new StreamWriter(zip.CreateEntry(p).Open(),new UTF8Encoding(false));writer.Write(content);}
        var stylesType=template?"<Override PartName=\"/xl/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml\"/>":"";
        Put("[Content_Types].xml","<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/><Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/><Override PartName=\"/xl/worksheets/sheet1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>"+stylesType+"</Types>");
        Put("_rels/.rels","<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"xl/workbook.xml\"/></Relationships>");
        Put("xl/workbook.xml","<workbook xmlns=\""+ns+"\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"><sheets><sheet name=\"Danh sách nhân viên\" sheetId=\"1\" r:id=\"rId1\"/></sheets></workbook>");
        var stylesRel=template?"<Relationship Id=\"rId2\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles\" Target=\"styles.xml\"/>":"";
        Put("xl/_rels/workbook.xml.rels","<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet1.xml\"/>"+stylesRel+"</Relationships>");
        if(template)Put("xl/styles.xml","""
            <styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
              <numFmts count="1"><numFmt numFmtId="164" formatCode="dd/mm/yyyy"/></numFmts>
              <fonts count="2"><font><sz val="11"/><name val="Calibri"/></font><font><b/><color rgb="FFFFFFFF"/><sz val="11"/><name val="Calibri"/></font></fonts>
              <fills count="4"><fill><patternFill patternType="none"/></fill><fill><patternFill patternType="gray125"/></fill><fill><patternFill patternType="solid"><fgColor rgb="FF0F665E"/><bgColor indexed="64"/></patternFill></fill><fill><patternFill patternType="solid"><fgColor rgb="FFFFE5E5"/><bgColor indexed="64"/></patternFill></fill></fills>
              <borders count="1"><border><left/><right/><top/><bottom/><diagonal/></border></borders>
              <cellStyleXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/></cellStyleXfs>
              <cellXfs count="6">
                <xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0"/>
                <xf numFmtId="0" fontId="1" fillId="2" borderId="0" xfId="0" applyFont="1" applyFill="1" applyAlignment="1"><alignment vertical="center" wrapText="1"/></xf>
                <xf numFmtId="49" fontId="0" fillId="0" borderId="0" xfId="0" applyNumberFormat="1"/>
                <xf numFmtId="164" fontId="0" fillId="0" borderId="0" xfId="0" applyNumberFormat="1"/>
                <xf numFmtId="49" fontId="0" fillId="3" borderId="0" xfId="0" applyNumberFormat="1" applyFill="1"/>
                <xf numFmtId="49" fontId="0" fillId="0" borderId="0" xfId="0" applyNumberFormat="1" applyAlignment="1"><alignment vertical="center" wrapText="1"/></xf>
              </cellXfs>
              <cellStyles count="1"><cellStyle name="Normal" xfId="0" builtinId="0"/></cellStyles>
            </styleSheet>
            """);
        string Col(int n){var s="";for(n++;n>0;n=(n-1)/26)s=(char)('A'+(n-1)%26)+s;return s;}
        var sheet=new XElement(ns+"worksheet");
        if(template)sheet.Add(new XElement(ns+"sheetViews",new XElement(ns+"sheetView",new XAttribute("workbookViewId",0),new XElement(ns+"pane",new XAttribute("xSplit",2),new XAttribute("ySplit",1),new XAttribute("topLeftCell","C2"),new XAttribute("activePane","bottomRight"),new XAttribute("state","frozen")))));
        sheet.Add(new XElement(ns+"cols",fields.Select((field,index)=>new XElement(ns+"col",new XAttribute("min",index+1),new XAttribute("max",index+1),new XAttribute("width",field.Key switch{"correction"=>65,"sourceRow"=>17,"address" or "notes"=>40,"name"=>30,_=>23}),new XAttribute("customWidth",1),template&&IdentifierFields.Contains(field.Key)?new XAttribute("style",2):template&&field.Type=="date"?new XAttribute("style",3):null))));
        var sd=new XElement(ns+"sheetData");sheet.Add(sd);
        void Add(int index,IEnumerable<string> values,HashSet<string>? invalid=null,int height=0){
            sd.Add(new XElement(ns+"row",new XAttribute("r",index),
                height>0?new[]{new XAttribute("ht",height),new XAttribute("customHeight",1)}:null,
                values.Select((value,column)=>{
                    var key=fields[column].Key;
                    var style=template&&index==1?1:key=="correction"?5:invalid?.Contains(key)==true?4:0;
                    return new XElement(ns+"c",new XAttribute("r",Col(column)+index),new XAttribute("t","inlineStr"),
                        style>0?new XAttribute("s",style):null,
                        new XElement(ns+"is",new XElement(ns+"t",new XAttribute(XNamespace.Xml+"space","preserve"),value)));
                })));
        }
        Add(1,fields.Select(field=>field.Label),height:template?32:0);
        for(var index=0;index<data.Count;index++){
            var row=data[index];
            var height=highlights==null?0:Math.Min(180,16*row["correction"]!.ToString().Split('\n').Sum(line=>Math.Max(1,(line.Length+62)/63))+6);
            Add(index+2,fields.Select(field=>row[field.Key]?.ToString()??""),highlights?[index],height);
        }
        sheet.Add(new XElement(ns+"autoFilter",new XAttribute("ref","A1:"+Col(fields.Length-1)+(data.Count+1))));
        Put("xl/worksheets/sheet1.xml",sheet.ToString());zip.Dispose();
        if(highlights==null){File.WriteAllBytes(path,bytes.ToArray());return;}
        var temporary=Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!,Guid.NewGuid().ToString("N")+".tmp");
        try{
            File.WriteAllBytes(temporary,bytes.ToArray());
            File.Move(temporary,path,replaceExisting);
        }finally{File.Delete(temporary);}
    }

    public static void WriteAttendanceTemplate(string path,List<JsonObject> employees,decimal standardDays=26m){
        Field[] fields=[
            new("code","Mã nhân viên"),new("name","Họ và tên"),new("department","Phòng ban"),
            new("shiftName","Ca làm việc"),new("workedDays","Ngày công thực tế"),
            new("lateCount","Số lần đi muộn"),new("lateMinutes","Phút đi muộn"),
            new("otWeekdayHours","OT ngày thường 150% (giờ)"),new("otWeekendHours","OT cuối tuần 200% (giờ)"),new("otHolidayHours","OT lễ Tết 300% (giờ)"),
            new("bonus","Thưởng thêm (VNĐ)"),new("deduction","Khấu trừ khác (VNĐ)")
        ];
        var rows=employees.Where(e=>(e["status"]?.ToString()??"")!="Đã nghỉ").Select(e=>new JsonObject{
            ["code"]=e["code"]?.ToString()??"",["name"]=e["name"]?.ToString()??"",["department"]=e["department"]?.ToString()??"",
            ["shiftName"]="Hành chính (8h)",["workedDays"]=standardDays.ToString(CultureInfo.InvariantCulture),
            ["lateCount"]="0",["lateMinutes"]="0",["otWeekdayHours"]="0",["otWeekendHours"]="0",["otHolidayHours"]="0",
            ["bonus"]="0",["deduction"]="0"
        }).ToList();
        Write(path,fields,rows,template:true);
    }

    public static JsonObject ReadAttendance(string path){
        using var zip=ZipFile.OpenRead(path);
        if(zip.Entries.Sum(entry=>entry.Length)>50_000_000)throw new InvalidDataException("File chấm công quá lớn.");
        XDocument Read(string part){using var stream=zip.GetEntry(part)?.Open()??throw new InvalidDataException("File Excel thiếu thành phần "+part);return XDocument.Load(stream);}
        var strings=zip.GetEntry("xl/sharedStrings.xml")!=null?Read("xl/sharedStrings.xml").Descendants(ns+"si").Select(item=>string.Concat(item.Descendants(ns+"t").Select(node=>node.Value))).ToArray():[];
        string Value(XElement cell){
            var raw=cell.Element(ns+"v")?.Value??"";
            return (string?)cell.Attribute("t") switch{
                "s"=>int.TryParse(raw,out var index)&&index>=0&&index<strings.Length?strings[index]:"",
                "inlineStr"=>string.Concat(cell.Descendants(ns+"t").Select(node=>node.Value)),_=>raw
            };
        }
        var sheetEntry=zip.GetEntry("xl/worksheets/sheet1.xml")??throw new InvalidDataException("Không tìm thấy trang tính đầu tiên.");
        using var sheetStream=sheetEntry.Open();
        var rows=XDocument.Load(sheetStream).Root?.Element(ns+"sheetData")?.Elements(ns+"row").ToArray()??[];
        var result=new JsonObject();
        if(rows.Length<2)return result;
        var colMap=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        foreach(var cell in rows[0].Elements(ns+"c")){
            var label=NormalizeLabel(Value(cell));
            if(label is "manhanvien" or "manv" or "masonv" or "code")colMap[Column(cell)]="code";
            else if(label is "calamviec" or "calam" or "shift" or "shiftname")colMap[Column(cell)]="shiftName";
            else if(label is "ngaycong" or "ngaycongthucte" or "congthucte" or "workeddays")colMap[Column(cell)]="workedDays";
            else if(label is "solandimuon" or "dimuon" or "latecount")colMap[Column(cell)]="lateCount";
            else if(label is "phutdimuon" or "tongphutdimuon" or "lateminutes")colMap[Column(cell)]="lateMinutes";
            else if(label is "otngaythuong150gio" or "ot150" or "otngaythuong" or "otweekdayhours")colMap[Column(cell)]="otWeekdayHours";
            else if(label is "otcuoituan200gio" or "ot200" or "otcuoituan" or "otweekendhours")colMap[Column(cell)]="otWeekendHours";
            else if(label is "otletet300gio" or "ot300" or "otle" or "otholidayhours")colMap[Column(cell)]="otHolidayHours";
            else if(label is "thuong" or "thuongthem" or "thuongthemvnd" or "bonus")colMap[Column(cell)]="bonus";
            else if(label is "khautru" or "khautrukhac" or "khautrukhacvnd" or "deduction")colMap[Column(cell)]="deduction";
        }
        if(!colMap.ContainsValue("code"))throw new InvalidDataException("File chấm công cần có cột 'Mã nhân viên' (hoặc 'Mã NV').");
        foreach(var row in rows.Skip(1)){
            string code="",shiftName="";
            var nums=new Dictionary<string,decimal>(StringComparer.Ordinal);
            foreach(var cell in row.Elements(ns+"c")){
                if(!colMap.TryGetValue(Column(cell),out var key))continue;
                var val=Value(cell).Trim();if(val=="")continue;
                if(key=="code")code=val;
                else if(key=="shiftName")shiftName=val;
                else if(decimal.TryParse(val.Replace(",",""),NumberStyles.Number,CultureInfo.InvariantCulture,out var n))nums[key]=n;
            }
            if(code=="")continue;
            var entry=new JsonObject();
            if(shiftName!="")entry["shiftName"]=shiftName;
            foreach(var kv in nums)entry[kv.Key]=kv.Value;
            result[code]=entry;
        }
        return result;
    }
}
