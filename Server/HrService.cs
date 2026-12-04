using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.IO.Compression;
using System.Collections.Concurrent;
using System.Net;
using static BaoLai.Store;

namespace BaoLai;

public static class HrService {
    public const string LocalHeader="X-BaoLai-Local";

    public static WebApplication CreateLocal(string root,string key) {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        return Build([],root,key);
    }

    public static async Task RunAsync(string[] args){
        await using var app=Build(args,null,null);
        if(args.Length<2||args[0]!="--restore")await app.RunAsync();
    }

    static WebApplication Build(string[] args,string? localRoot,string? localKey){
        var builder=localRoot==null?WebApplication.CreateBuilder(args):WebApplication.CreateSlimBuilder(new WebApplicationOptions{
            Args=[],ApplicationName=typeof(HrService).Assembly.GetName().Name,EnvironmentName=Environments.Production
        });
        if(localRoot==null)builder.Services.AddWindowsService(options=>options.ServiceName="BaoLaiHR");
        else{
            builder.Configuration.Sources.Clear();
            builder.Logging.ClearProviders();
            builder.WebHost.ConfigureKestrel(options=>options.Listen(IPAddress.Loopback,0));
        }
        builder.Services.Configure<Microsoft.AspNetCore.Http.Features.FormOptions>(x=>x.MultipartBodyLengthLimit=21*1024*1024);
        builder.WebHost.ConfigureKestrel(x=>x.Limits.MaxRequestBodySize=22*1024*1024);
        builder.Services.AddSingleton(_=>new StorageLease(Store.ResolveRoot(builder.Configuration,localRoot)));
        builder.Services.AddSingleton(services=>{
            _=services.GetRequiredService<StorageLease>();
            return new Store(builder.Configuration,localRoot);
        });
        var app=builder.Build();
        try{
            var db=app.Services.GetRequiredService<Store>();
            var attempts=new ConcurrentDictionary<string,(int Count,DateTimeOffset Time)>();
            string Hash(string password){var salt=RandomNumberGenerator.GetBytes(16);return Convert.ToHexString(salt)+":"+Convert.ToHexString(Rfc2898DeriveBytes.Pbkdf2(password,salt,210000,HashAlgorithmName.SHA256,32));}
            bool Check(string password,string hash){try{var p=hash.Split(':');return CryptographicOperations.FixedTimeEquals(Convert.FromHexString(p[1]),Rfc2898DeriveBytes.Pbkdf2(password,Convert.FromHexString(p[0]),210000,HashAlgorithmName.SHA256,32));}catch{return false;}}
            string TokenHash(string t)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(t)));
            Dictionary<string,object> User(HttpContext c)=>(Dictionary<string,object>)c.Items["user"]!;
            bool Admin(HttpContext c)=>(string)User(c)["role"]=="admin";
            bool Can(HttpContext c,string kind,bool write=false)=>Admin(c)||((string)User(c)["role"]=="hr")||(!write&&kind is "employees" or "contracts" or "statuses");
            IResult Bad(string m)=>Results.BadRequest(new{error=m});
            IResult Denied()=>Results.Json(new{error="Bạn không có quyền thực hiện thao tác này."},statusCode:403);
            JsonObject Public(JsonObject o,HttpContext c){if(!c.Items.ContainsKey("contracts"))c.Items["contracts"]=db.Records("contracts");if(!c.Items.ContainsKey("statuses"))c.Items["statuses"]=db.Records("statuses");if(!c.Items.ContainsKey("hrSnapshot"))c.Items["hrSnapshot"]=new HrSnapshot(db);var x=o.S("kind")=="employees"?((HrSnapshot)c.Items["hrSnapshot"]!).Employee(o):Domain.Display(o,db,(List<JsonObject>)c.Items["contracts"]!,(List<JsonObject>)c.Items["statuses"]!);if(x.S("kind")=="files"&&x.S("recordId")!=""){var target=db.Record(x.S("recordId"));x["linkedTo"]=target==null?"Hồ sơ":target.S("kind")=="contracts"?"HĐ "+target.S("number"):target.S("kind")=="discipline"?"Kỷ luật "+target.S("number"):target.S("kind")=="salary"?"Lương "+target.S("effectiveDate"):"Công tác "+target.S("effectiveDate");}return HrSnapshot.Safe(x,(string)User(c)["role"]!="viewer");}

            app.Use(async(ctx,next)=>{
                try{
                    if(localKey!=null&&!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(ctx.Request.Headers[LocalHeader].ToString()),Encoding.ASCII.GetBytes(localKey))){
                        ctx.Response.StatusCode=403;return;
                    }
                    if(!ctx.Request.Path.StartsWithSegments("/api")){await next();return;}
                    if(ctx.Request.Path=="/api/health"||ctx.Request.Path=="/api/setup"||ctx.Request.Path=="/api/login"){await next();return;}
                    var token=ctx.Request.Headers.Authorization.ToString();
                    if(!token.StartsWith("Bearer ")){ctx.Response.StatusCode=401;await ctx.Response.WriteAsJsonAsync(new{error="Vui lòng đăng nhập."});return;}
                    using var c=db.Open();var found=Query(c,"SELECT u.* FROM users u JOIN sessions s ON s.user_id=u.id WHERE s.token=@t AND s.expires>@now AND u.active=1",("t",TokenHash(token[7..])),("now",DateTimeOffset.UtcNow.ToString("O")));
                    if(found.Count==0){ctx.Response.StatusCode=401;await ctx.Response.WriteAsJsonAsync(new{error="Phiên đăng nhập hết hạn."});return;}
                    ctx.Items["user"]=found[0];await next();
                }catch(Exception ex){Console.Error.WriteLine($"{DateTimeOffset.UtcNow:O} {ex.GetType().Name}: {ex.Message}");if(!ctx.Response.HasStarted){ctx.Response.StatusCode=500;await ctx.Response.WriteAsJsonAsync(new{error="Máy chủ không hoàn tất thao tác. Vui lòng kiểm tra kết nối và nhật ký máy chủ."});}}
            });
            app.MapGet("/api/health",()=>{using var c=db.Open();return Results.Ok(new{service="Bảo Lai HR",version="2.2.0",needsSetup=Query(c,"SELECT id FROM users").Count==0});});
            app.MapPost("/api/setup",(HttpContext ctx,JsonObject body)=>{
                if(ctx.Connection.RemoteIpAddress is null||!System.Net.IPAddress.IsLoopback(ctx.Connection.RemoteIpAddress))return Denied();
                lock(db.Gate){using var c=db.Open();if(Query(c,"SELECT id FROM users").Count>0)return Bad("Hệ thống đã được thiết lập.");
                if(body.S("username").Length<3||body.S("password").Length<10)return Bad("Tên đăng nhập tối thiểu 3 ký tự; mật khẩu tối thiểu 10 ký tự.");
                Execute(c,"INSERT INTO users VALUES(@id,@name,@hash,'admin',1)",("id",Guid.NewGuid().ToString()),("name",body.S("username").ToLowerInvariant()),("hash",Hash(body.S("password"))));return Results.Ok(new{ok=true});}
            });
            app.MapPost("/api/login",(HttpContext ctx,JsonObject body)=>{
                var ip=ctx.Connection.RemoteIpAddress?.ToString()??"unknown";var now=DateTimeOffset.UtcNow;
                if(attempts.TryGetValue(ip,out var a)&&a.Count>=10&&now-a.Time<TimeSpan.FromMinutes(5))return Results.Json(new{error="Đăng nhập sai nhiều lần. Thử lại sau 5 phút."},statusCode:429);
                using var c=db.Open();var rows=Query(c,"SELECT * FROM users WHERE username=@u AND active=1",("u",body.S("username").ToLowerInvariant()));
                if(rows.Count!=1||!Check(body.S("password"),(string)rows[0]["hash"])){attempts.AddOrUpdate(ip,(1,now),(_,v)=>now-v.Time>=TimeSpan.FromMinutes(5)?(1,now):(v.Count+1,v.Time));return Results.Json(new{error="Tên đăng nhập hoặc mật khẩu không đúng."},statusCode:401);}
                attempts.TryRemove(ip,out _);var token=Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
                Execute(c,"DELETE FROM sessions WHERE expires<@now",("now",now.ToString("O")));
                Execute(c,"INSERT INTO sessions VALUES(@t,@u,@e)",("t",TokenHash(token)),("u",rows[0]["id"]),("e",now.AddHours(8).ToString("O")));
                Audit(c,(string)rows[0]["username"],"Đăng nhập","");return Results.Ok(new{token,username=rows[0]["username"],role=rows[0]["role"]});
            });
            app.MapPost("/api/logout",(HttpContext ctx)=>{using var c=db.Open();Execute(c,"DELETE FROM sessions WHERE token=@t",("t",TokenHash(ctx.Request.Headers.Authorization.ToString()[7..])));return Results.Ok();});
            app.MapPost("/api/password",(HttpContext ctx,JsonObject b)=>{if(!Check(b.S("oldPassword"),(string)User(ctx)["hash"])||b.S("password").Length<10)return Bad("Mật khẩu hiện tại không đúng hoặc mật khẩu mới dưới 10 ký tự.");lock(db.Gate){using var c=db.Open();Execute(c,"UPDATE users SET hash=@h WHERE id=@id",("h",Hash(b.S("password"))),("id",User(ctx)["id"]));Execute(c,"DELETE FROM sessions WHERE user_id=@id",("id",User(ctx)["id"]));Audit(c,(string)User(ctx)["username"],"Đổi mật khẩu",(string)User(ctx)["id"]);}return Results.Ok();});
            app.MapGet("/api/rules",()=>Results.Json(db.Rules()));
            app.MapHrWorkspace(db);
            app.MapHrOperations(db);
            app.MapPut("/api/rules",(HttpContext ctx,JsonObject b)=>{
                if(!Admin(ctx))return Denied();
                if(!int.TryParse(b.S("probationDays"),out var days)||days<1||days>365||!decimal.TryParse(b.S("kpiRate"),System.Globalization.NumberStyles.Number,System.Globalization.CultureInfo.InvariantCulture,out var rate)||rate<0||rate>1||!int.TryParse(b.S("warningDays"),out var warn)||warn<1||warn>365||b.S("termMode") is not("calendar" or "fixed"))return Bad("Cấu hình không hợp lệ.");
                lock(db.Gate){using var c=db.Open();var before=db.Rules().ToJsonString();Execute(c,"UPDATE config SET body=@b WHERE id='rules'",("b",b.ToJsonString()));Audit(c,(string)User(ctx)["username"],"Cấu hình", "rules",before,b.ToJsonString());}return Results.Ok();
            });
            app.MapGet("/api/records/{kind}",(HttpContext ctx,string kind)=>!Domain.Kinds.Contains(kind)?Bad("Danh mục không hợp lệ."):!Can(ctx,kind)?Denied():Results.Json(db.Records(kind).Select(o=>Public(o,ctx)).ToList()));
            app.MapPost("/api/records/{kind}",(HttpContext ctx,string kind,JsonObject body)=>Save(ctx,kind,body));
            app.MapGet("/api/record/{id}",(HttpContext ctx,string id)=>{var row=db.Record(id);if(row==null)return Results.NotFound();if(!Domain.Kinds.Contains(row.S("kind"))||!Can(ctx,row.S("kind")))return Denied();if((string)User(ctx)["role"]=="viewer")return Results.Json(Public(row,ctx));return Results.Json(row);});
            app.MapPost("/api/import",(HttpContext ctx,JsonObject body)=>{
                if(!Can(ctx,"employees",true))return Denied();
                if(body["rows"] is not JsonArray input||input.Count==0||input.Count>5000||!Guid.TryParse(body.S("batchId"),out _))return Bad("Lô nhập không hợp lệ (1–5000 hồ sơ).");
                lock(db.Gate){using var c=db.Open();var existing=Query(c,"SELECT after_json FROM audit WHERE action='Import' AND target=@id",("id",body.S("batchId")));if(existing.Count>0)return Results.Json(JsonNode.Parse((string)existing[0]["after_json"]));
                var codes=db.Records("employees").Select(e=>e.S("code")).ToHashSet(StringComparer.OrdinalIgnoreCase);var prepared=new List<JsonObject>();var index=0;
                foreach(var node in input){index++;if(node is not JsonObject row)return Bad("Dòng không hợp lệ.");if(!codes.Add(row.S("code")))return Bad($"Dòng {index}: mã trùng. Chưa nhập dòng nào.");var id=Guid.NewGuid().ToString();var assignmentError=HrOperations.ValidateAssignment(row,db);if(assignmentError!=null)return Bad($"Dòng {index}: {assignmentError} Chưa nhập dòng nào.");var error=Domain.Validate("employees",row,db,id);if(error!=null)return Bad($"Dòng {index}: {error} Chưa nhập dòng nào.");var b=(JsonObject)row.DeepClone();b["id"]=id;b["kind"]="employees";b["version"]=1;b["updatedAt"]=DateTimeOffset.UtcNow.ToString("O");prepared.Add(b);}
                using var tx=Begin(c);foreach(var b in prepared){Execute(c,"INSERT INTO records VALUES(@id,'employees','',1,@body)",("id",b.S("id")),("body",b.ToJsonString()));Audit(c,(string)User(ctx)["username"],"Nhập hồ sơ",b.S("id"),"",b.ToJsonString());}
                var result=new JsonObject{["count"]=prepared.Count,["batchId"]=body.S("batchId")};Audit(c,(string)User(ctx)["username"],"Import",body.S("batchId"),"",result.ToJsonString());tx.Commit();return Results.Json(result);}
            });
            IResult Save(HttpContext ctx,string kind,JsonObject body){
                if(!Can(ctx,kind,true))return Denied();
                if((string)User(ctx)["role"]=="hr"&&kind is "contracts" or "statuses" or "salary" or "discipline")return Results.Json(new{error="Nghiệp vụ này cần tạo đề xuất và được quản trị viên phê duyệt."},statusCode:403);
                lock(db.Gate){var id=body.S("id");if(id=="")id=Guid.NewGuid().ToString();if(!Guid.TryParse(id,out _))return Bad("ID không hợp lệ.");var old=db.Record(id);
                if(old!=null&&(old.S("kind")!=kind||old.S("version")!=body.S("version")))return Results.Json(new{error="Hồ sơ đã được người khác cập nhật. Tải lại và đối chiếu trước khi lưu."},statusCode:409);
                var assignmentError=HrOperations.ValidateAssignment(body,db,old);if(assignmentError!=null)return Bad(assignmentError);
                var error=Domain.Validate(kind,body,db,id);if(error!=null)return Bad(error);
                if(old!=null&&old.S("sourceRecordId")!="")return Bad("Bản ghi này được sinh từ nghiệp vụ liên kết. Chỉnh tại hợp đồng/quyết định nguồn để giữ đồng bộ.");
                if(old!=null&&kind!="employees"&&old.S("employeeId")!=body.S("employeeId"))return Bad("Không chuyển bản ghi lịch sử sang nhân viên khác.");
                if(old!=null&&kind=="statuses"&&(db.Records("salary").Any(x=>x.S("sourceRecordId")==id)||db.Records("contracts").Any(x=>x.S("terminationSourceId")==id)))return Bad("Quyết định này liên kết lương/hợp đồng. Hãy ghi nhận một nghiệp vụ điều chỉnh mới để giữ lịch sử.");
                if(old!=null&&kind=="contracts"&&(old.S("workRecordId")!=""||old.S("salaryRecordId")!=""))return Bad("Mở hồ sơ nhân viên và dùng chức năng sửa hợp đồng liên kết.");
                if(old!=null&&kind=="employees"&&new[]{"department","position","status"}.Any(k=>body.S(k)!=old.S(k)))return Bad("Thay đổi công việc hoặc trạng thái bằng nghiệp vụ Điều chuyển / Nghỉ việc trong hồ sơ để lưu lịch sử.");
                var b=(JsonObject)body.DeepClone();foreach(var k in new[]{"age","birthMonth","remainingDays","state","overlap"})b.Remove(k);
                b["id"]=id;b["kind"]=kind;b["version"]=(old?["version"]?.GetValue<int>()??0)+1;b["updatedAt"]=DateTimeOffset.UtcNow.ToString("O");
                using var c=db.Open();using var tx=Begin(c);
                Execute(c,"INSERT INTO records VALUES(@id,@kind,@emp,@v,@b) ON CONFLICT(id) DO UPDATE SET employee_id=excluded.employee_id,version=excluded.version,body=excluded.body",("id",id),("kind",kind),("emp",b.S("employeeId")),("v",b["version"]!.GetValue<int>()),("b",b.ToJsonString()));
                Audit(c,(string)User(ctx)["username"],old==null?"Tạo "+kind:"Sửa "+kind,id,old?.ToJsonString()??"",b.ToJsonString());if(kind!="employees")HrWorkspace.BumpEmployee(c,db,b.S("employeeId"),(string)User(ctx)["username"],"Cập nhật liên kết "+kind);tx.Commit();return Results.Json(Public(b,ctx));}
            }
            app.MapGet("/api/users",(HttpContext ctx)=>{if(!Admin(ctx))return Denied();using var c=db.Open();return Results.Json(Query(c,"SELECT id,username,role,active FROM users ORDER BY username"));});
            app.MapPost("/api/users",(HttpContext ctx,JsonObject b)=>{
                if(!Admin(ctx))return Denied();if(b.S("username").Length<3||b.S("role") is not("admin" or "hr" or "viewer"))return Bad("Tên hoặc vai trò không hợp lệ.");
                lock(db.Gate){using var c=db.Open();var all=Query(c,"SELECT id,role,active FROM users");var id=b.S("id");var old=all.FirstOrDefault(x=>(string)x["id"]==id);var active=b.S("active")=="0"?0:1;
                if(old==null&&b.S("password").Length<10)return Bad("Mật khẩu tối thiểu 10 ký tự.");
                if(old!=null&&(string)old["role"]=="admin"&&Convert.ToInt32(old["active"])==1&&(b.S("role")!="admin"||active==0)&&all.Count(x=>(string)x["role"]=="admin"&&Convert.ToInt32(x["active"])==1)==1)return Bad("Phải còn ít nhất một quản trị viên hoạt động.");
                if(Query(c,"SELECT id FROM users WHERE username=@u AND id<>@id",("u",b.S("username").ToLowerInvariant()),("id",id)).Count>0)return Bad("Tên đăng nhập đã tồn tại.");
                if(old==null){id=Guid.NewGuid().ToString();Execute(c,"INSERT INTO users VALUES(@id,@u,@h,@r,@a)",("id",id),("u",b.S("username").ToLowerInvariant()),("h",Hash(b.S("password"))),("r",b.S("role")),("a",active));}
                else{if(b.S("password")!=""&&b.S("password").Length<10)return Bad("Mật khẩu tối thiểu 10 ký tự.");Execute(c,"UPDATE users SET username=@u,role=@r,active=@a WHERE id=@id",("u",b.S("username").ToLowerInvariant()),("r",b.S("role")),("a",active),("id",id));if(b.S("password")!="")Execute(c,"UPDATE users SET hash=@h WHERE id=@id",("h",Hash(b.S("password"))),("id",id));Execute(c,"DELETE FROM sessions WHERE user_id=@id",("id",id));}
                Audit(c,(string)User(ctx)["username"],"Quản lý tài khoản",id);return Results.Ok();}
            });
            app.MapGet("/api/audit",(HttpContext ctx)=>{if(!Admin(ctx))return Denied();using var c=db.Open();return Results.Json(Query(c,"SELECT stamp,actor,action,target,before_json,after_json FROM audit ORDER BY stamp DESC LIMIT 1000"));});
            app.MapPost("/api/files",async(HttpContext ctx)=>{
                if(!Can(ctx,"files",true))return Denied();var form=await ctx.Request.ReadFormAsync();var file=form.Files.FirstOrDefault();var emp=form["employeeId"].ToString();
                if(file==null||file.Length==0||file.Length>20*1024*1024||db.Record(emp)?.S("kind")!="employees")return Bad("Chọn nhân viên và file tối đa 20 MB.");
                var recordId=form["recordId"].ToString();if(recordId!=""){var record=db.Record(recordId);if(record?.S("employeeId")!=emp||record.S("kind")=="files")return Bad("Tài liệu phải liên kết tới nghiệp vụ của đúng nhân viên.");}
                var ext=Path.GetExtension(file.FileName).ToLowerInvariant();if(!new[]{".pdf",".jpg",".jpeg",".png",".docx",".xlsx"}.Contains(ext))return Bad("Chỉ nhận PDF, JPG, PNG, DOCX hoặc XLSX.");
                var id=Guid.NewGuid().ToString();var path=Path.Combine(db.Root,"files",id+ext);using(var stream=File.Create(path))await file.CopyToAsync(stream);
                var b=new JsonObject{["id"]=id,["kind"]="files",["employeeId"]=emp,["recordId"]=recordId,["name"]=Path.GetFileName(file.FileName),["stored"]=id+ext,["size"]=file.Length,["version"]=1,["updatedAt"]=DateTimeOffset.UtcNow.ToString("O")};
                lock(db.Gate){using var c=db.Open();using var tx=Begin(c);Execute(c,"INSERT INTO records VALUES(@id,'files',@emp,1,@b)",("id",id),("emp",emp),("b",b.ToJsonString()));Audit(c,(string)User(ctx)["username"],"Tải lên tài liệu",id);tx.Commit();}return Results.Json(b);
            });
            app.MapGet("/api/files/{id}",(HttpContext ctx,string id)=>{if(!Can(ctx,"files"))return Denied();var b=db.Record(id);if(b?.S("kind")!="files")return Results.NotFound();return Results.File(Path.Combine(db.Root,"files",Path.GetFileName(b.S("stored"))),"application/octet-stream",b.S("name"));});

            byte[] Backup(){lock(db.Gate){using var c=db.Open();using var tx=Begin(c);var snapshot=new{format=1,createdAt=DateTimeOffset.UtcNow,users=Query(c,"SELECT * FROM users"),records=Query(c,"SELECT * FROM records"),config=Query(c,"SELECT * FROM config"),audit=Query(c,"SELECT * FROM audit")};using var ms=new MemoryStream();using(var zip=new ZipArchive(ms,ZipArchiveMode.Create,true)){using(var w=new StreamWriter(zip.CreateEntry("snapshot.json").Open(),Encoding.UTF8))w.Write(JsonSerializer.Serialize(snapshot));foreach(var r in snapshot.records.Where(r=>(string)r["kind"]=="files")){var o=JsonNode.Parse((string)r["body"])!.AsObject();var f=Path.GetFileName(o.S("stored"));zip.CreateEntryFromFile(Path.Combine(db.Root,"files",f),"files/"+f);}}tx.Commit();return ms.ToArray();}}
            app.MapGet("/api/backup",(HttpContext ctx)=>{if(!Admin(ctx))return Denied();var bytes=Backup();using var c=db.Open();Audit(c,(string)User(ctx)["username"],"Sao lưu","");return Results.File(bytes,"application/zip","BaoLai-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".zip");});
            // Restore deliberately uses a server-side command with an explicit, existing backup path.
            if(args.Length>=2&&args[0]=="--restore"){
                using var zip=ZipFile.OpenRead(Path.GetFullPath(args[1]));using var reader=new StreamReader(zip.GetEntry("snapshot.json")?.Open()??throw new Exception("Missing snapshot"));var snap=JsonNode.Parse(reader.ReadToEnd())!.AsObject();
                if(snap["format"]?.GetValue<int>()!=1)throw new Exception("Unsupported backup");
                foreach(var r in snap["records"]!.AsArray()){var b=JsonNode.Parse(r!["body"]!.ToString())!.AsObject();if(b.S("kind")=="files"){var f=b.S("stored");if(f!=Path.GetFileName(f)||zip.GetEntry("files/"+f)==null)throw new Exception("Missing or invalid attachment");}}
                var recovery=Path.Combine(db.Root,"before-restore-"+DateTime.Now.ToString("yyyyMMddHHmmss")+".zip");File.WriteAllBytes(recovery,Backup());
                using(var c=db.Open()){using var tx=Begin(c);foreach(var table in new[]{"sessions","records","users","config","audit"})Execute(c,"DELETE FROM "+table);
                foreach(var table in new[]{"users","records","config","audit"})foreach(var node in snap[table]!.AsArray()){var row=node!.AsObject();var cols=table switch{"users"=>new[]{"id","username","hash","role","active"},"records"=>new[]{"id","kind","employee_id","version","body"},"config"=>new[]{"id","body"},_=>new[]{"id","stamp","actor","action","target","before_json","after_json"}};Execute(c,"INSERT INTO "+table+" ("+string.Join(',',cols)+") VALUES ("+string.Join(',',cols.Select(x=>"@"+x))+")",cols.Select(k=>(k,(object?)(k is "active" or "version"?(object)int.Parse(row[k]!.ToString()):row[k]!.ToString()))).ToArray());}
                foreach(var r in snap["records"]!.AsArray()){var b=JsonNode.Parse(r!["body"]!.ToString())!.AsObject();if(b.S("kind")=="files")zip.GetEntry("files/"+b.S("stored"))!.ExtractToFile(Path.Combine(db.Root,"files",b.S("stored")),true);}
                tx.Commit();}Console.WriteLine("Restore completed; previous data saved at "+recovery);return app;
            }
            if(localRoot!=null)return app;
            var timer=new Timer(_=>{try{var dir=Path.Combine(db.Root,"backups");Directory.CreateDirectory(dir);var dest=Path.Combine(dir,"BaoLai-"+DateTime.Now.ToString("yyyyMMdd")+".zip");if(!File.Exists(dest)){var bytes=Backup();File.WriteAllBytes(dest+".tmp",bytes);File.Move(dest+".tmp",dest,true);}foreach(var f in Directory.GetFiles(dir,"BaoLai-*.zip").OrderByDescending(x=>x).Skip(14))File.Delete(f);}catch(Exception e){Console.Error.WriteLine("Backup failed: "+e.Message);}},null,TimeSpan.FromMinutes(1),TimeSpan.FromHours(1));
            app.Lifetime.ApplicationStopping.Register(timer.Dispose);
            Console.WriteLine("Bao Lai HR server. Data: "+db.Root);
            return app;
        }catch{
            app.DisposeAsync().AsTask().GetAwaiter().GetResult();
            throw;
        }
    }

    sealed class StorageLease : IDisposable {
        readonly FileStream handle;

        public StorageLease(string root){
            Directory.CreateDirectory(root);
            handle=new FileStream(Path.Combine(root,"server.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
        }

        public void Dispose()=>handle.Dispose();
    }
}
