using System.Collections.Concurrent;
using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using static BaoLai.Store;

namespace BaoLai;

public static class HrService
{
    public const string LocalHeader = "X-BaoLai-Local";
    public const string ServerVersion = "2.3.0";

    static readonly HashSet<string> AllowedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".pdf", ".jpg", ".jpeg", ".png", ".docx", ".xlsx"
    };

    static readonly HashSet<string> ValidBackupKinds = new(StringComparer.Ordinal)
    {
        "employees", "contracts", "statuses", "discipline", "salary", "files",
        "dependents", "leaves", "assets", "insurance", "training", "reviews", "payroll", "candidates",
        "attendance", "overtime", "advances",
        "org_departments", "org_positions", "approvals", "tasks"
    };

    public static WebApplication CreateLocal(string root, string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        return Build([], root, key);
    }

    public static async Task RunAsync(string[] args)
    {
        await using var app = Build(args, null, null);
        if (args.Length < 2 || args[0] != "--restore")
            await app.RunAsync();
    }

    static WebApplication Build(string[] args, string? localRoot, string? localKey)
    {
        var builder = localRoot == null
            ? WebApplication.CreateBuilder(args)
            : WebApplication.CreateSlimBuilder(new WebApplicationOptions
            {
                Args = [],
                ApplicationName = typeof(HrService).Assembly.GetName().Name,
                EnvironmentName = Environments.Production
            });

        if (localRoot == null)
        {
            builder.Services.AddWindowsService(options => options.ServiceName = "DemoQuanLyNhanSu");
        }
        else
        {
            builder.Configuration.Sources.Clear();
            builder.Logging.ClearProviders();
            builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0));
        }

        // Allow up to 200 MB multipart uploads for local backup restore, while file uploads enforce 20 MB explicitly.
        var maxRequestBytes = localRoot != null ? 200L * 1024 * 1024 : 22L * 1024 * 1024;
        builder.Services.Configure<Microsoft.AspNetCore.Http.Features.FormOptions>(x => x.MultipartBodyLengthLimit = maxRequestBytes);
        builder.WebHost.ConfigureKestrel(x => x.Limits.MaxRequestBodySize = maxRequestBytes);

        builder.Services.AddSingleton(_ => new StorageLease(Store.ResolveRoot(builder.Configuration, localRoot)));
        builder.Services.AddSingleton(services =>
        {
            _ = services.GetRequiredService<StorageLease>();
            return new Store(builder.Configuration, localRoot);
        });

        var app = builder.Build();
        try
        {
            var db = app.Services.GetRequiredService<Store>();
            var attempts = new ConcurrentDictionary<string, (int Count, DateTimeOffset Time)>();
            var lockoutWindow = TimeSpan.FromMinutes(5);

            void PruneAttempts(DateTimeOffset now)
            {
                if (attempts.Count < 128) return;
                foreach (var entry in attempts)
                {
                    if (now - entry.Value.Time >= lockoutWindow)
                        attempts.TryRemove(entry.Key, out _);
                }
            }

            static string Hash(string password)
            {
                var salt = RandomNumberGenerator.GetBytes(16);
                return Convert.ToHexString(salt) + ":" + Convert.ToHexString(Rfc2898DeriveBytes.Pbkdf2(password, salt, 210000, HashAlgorithmName.SHA256, 32));
            }

            static bool Check(string password, string hash)
            {
                try
                {
                    var p = hash.Split(':');
                    if (p.Length != 2) return false;
                    return CryptographicOperations.FixedTimeEquals(
                        Convert.FromHexString(p[1]),
                        Rfc2898DeriveBytes.Pbkdf2(password, Convert.FromHexString(p[0]), 210000, HashAlgorithmName.SHA256, 32));
                }
                catch
                {
                    return false;
                }
            }

            static string TokenHash(string t) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(t)));
            static Dictionary<string, object> User(HttpContext c) => (Dictionary<string, object>)c.Items["user"]!;
            static bool Admin(HttpContext c) => (string)User(c)["role"] == "admin";
            static bool Can(HttpContext c, string kind, bool write = false) =>
                Admin(c) || (string)User(c)["role"] == "hr" || (!write && kind is "employees" or "contracts" or "statuses");
            static IResult Bad(string m) => Results.BadRequest(new { error = m });
            static IResult Denied() => Results.Json(new { error = "Bạn không có quyền thực hiện thao tác này." }, statusCode: 403);

            JsonObject Public(JsonObject o, HttpContext c)
            {
                if (!c.Items.TryGetValue("hrSnapshot", out var snapObj) || snapObj is not HrSnapshot snapshot)
                {
                    snapshot = new HrSnapshot(db);
                    c.Items["hrSnapshot"] = snapshot;
                }

                var x = o.S("kind") == "employees" ? snapshot.Employee(o) : snapshot.DisplayRecord(o);
                if (x.S("kind") == "files" && x.S("recordId") != "")
                    x["linkedTo"] = snapshot.FormatLinkedTarget(x.S("recordId"));

                return HrSnapshot.Safe(x, (string)User(c)["role"] != "viewer");
            }

            app.Use(async (ctx, next) =>
            {
                try
                {
                    if (localKey != null && !CryptographicOperations.FixedTimeEquals(
                        Encoding.UTF8.GetBytes(ctx.Request.Headers[LocalHeader].ToString()),
                        Encoding.UTF8.GetBytes(localKey)))
                    {
                        ctx.Response.StatusCode = 403;
                        return;
                    }

                    if (!ctx.Request.Path.StartsWithSegments("/api"))
                    {
                        await next();
                        return;
                    }

                    if (ctx.Request.Path == "/api/health" || ctx.Request.Path == "/api/setup" || ctx.Request.Path == "/api/login")
                    {
                        await next();
                        return;
                    }

                    var token = ctx.Request.Headers.Authorization.ToString();
                    if (!token.StartsWith("Bearer ", StringComparison.Ordinal))
                    {
                        ctx.Response.StatusCode = 401;
                        await ctx.Response.WriteAsJsonAsync(new { error = "Vui lòng đăng nhập." });
                        return;
                    }

                    using var c = db.Open();
                    var found = Query(c,
                        "SELECT u.* FROM users u JOIN sessions s ON s.user_id=u.id WHERE s.token=@t AND s.expires>@now AND u.active=1",
                        ("t", TokenHash(token[7..])),
                        ("now", DateTimeOffset.UtcNow.ToString("O")));

                    if (found.Count == 0)
                    {
                        ctx.Response.StatusCode = 401;
                        await ctx.Response.WriteAsJsonAsync(new { error = "Phiên đăng nhập hết hạn." });
                        return;
                    }

                    ctx.Items["user"] = found[0];
                    await next();
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"{DateTimeOffset.UtcNow:O} {ex.GetType().Name}: {ex.Message}");
                    if (!ctx.Response.HasStarted)
                    {
                        ctx.Response.StatusCode = 500;
                        await ctx.Response.WriteAsJsonAsync(new { error = "Máy chủ không hoàn tất thao tác. Vui lòng kiểm tra kết nối và nhật ký máy chủ." });
                    }
                }
            });

            app.MapGet("/api/health", () =>
            {
                using var c = db.Open();
                return Results.Ok(new
                {
                    service = "Demo Quản lý nhân sự",
                    version = ServerVersion,
                    needsSetup = Query(c, "SELECT id FROM users").Count == 0
                });
            });

            app.MapPost("/api/setup", (HttpContext ctx, JsonObject body) =>
            {
                if (ctx.Connection.RemoteIpAddress is null || !IPAddress.IsLoopback(ctx.Connection.RemoteIpAddress))
                    return Denied();

                lock (db.Gate)
                {
                    using var c = db.Open();
                    if (Query(c, "SELECT id FROM users").Count > 0)
                        return Bad("Hệ thống đã được thiết lập.");
                    if (body.S("username").Length < 3 || body.S("password").Length < 10)
                        return Bad("Tên đăng nhập tối thiểu 3 ký tự; mật khẩu tối thiểu 10 ký tự.");

                    Execute(c, "INSERT INTO users VALUES(@id,@name,@hash,'admin',1)",
                        ("id", Guid.NewGuid().ToString()),
                        ("name", body.S("username").ToLowerInvariant()),
                        ("hash", Hash(body.S("password"))));
                    return Results.Ok(new { ok = true });
                }
            });

            app.MapPost("/api/login", (HttpContext ctx, JsonObject body) =>
            {
                var ip = ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown";
                var normalizedUser = body.S("username").ToLowerInvariant();
                var rateKey = ip + "|" + normalizedUser;
                var now = DateTimeOffset.UtcNow;
                PruneAttempts(now);

                if (attempts.TryGetValue(rateKey, out var a) && a.Count >= 10 && now - a.Time < lockoutWindow)
                    return Results.Json(new { error = "Đăng nhập sai nhiều lần. Thử lại sau 5 phút." }, statusCode: 429);

                using var c = db.Open();
                var rows = Query(c, "SELECT * FROM users WHERE username=@u AND active=1", ("u", normalizedUser));
                if (rows.Count != 1 || !Check(body.S("password"), (string)rows[0]["hash"]))
                {
                    attempts.AddOrUpdate(rateKey, (1, now), (_, v) => now - v.Time >= lockoutWindow ? (1, now) : (v.Count + 1, v.Time));
                    return Results.Json(new { error = "Tên đăng nhập hoặc mật khẩu không đúng." }, statusCode: 401);
                }

                attempts.TryRemove(rateKey, out _);
                var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
                Execute(c, "DELETE FROM sessions WHERE expires<@now", ("now", now.ToString("O")));
                Execute(c, "INSERT INTO sessions VALUES(@t,@u,@e)",
                    ("t", TokenHash(token)),
                    ("u", rows[0]["id"]),
                    ("e", now.AddHours(8).ToString("O")));
                Audit(c, (string)rows[0]["username"], "Đăng nhập", "");
                return Results.Ok(new { token, username = rows[0]["username"], role = rows[0]["role"] });
            });

            app.MapPost("/api/logout", (HttpContext ctx) =>
            {
                using var c = db.Open();
                Execute(c, "DELETE FROM sessions WHERE token=@t", ("t", TokenHash(ctx.Request.Headers.Authorization.ToString()[7..])));
                return Results.Ok();
            });

            app.MapPost("/api/password", (HttpContext ctx, JsonObject b) =>
            {
                if (!Check(b.S("oldPassword"), (string)User(ctx)["hash"]) || b.S("password").Length < 10)
                    return Bad("Mật khẩu hiện tại không đúng hoặc mật khẩu mới dưới 10 ký tự.");

                lock (db.Gate)
                {
                    using var c = db.Open();
                    Execute(c, "UPDATE users SET hash=@h WHERE id=@id", ("h", Hash(b.S("password"))), ("id", User(ctx)["id"]));
                    Execute(c, "DELETE FROM sessions WHERE user_id=@id", ("id", User(ctx)["id"]));
                    Audit(c, (string)User(ctx)["username"], "Đổi mật khẩu", (string)User(ctx)["id"]);
                }
                return Results.Ok();
            });

            app.MapGet("/api/rules", () => Results.Json(db.Rules()));
            app.MapHrWorkspace(db);
            app.MapHrOperations(db);
            app.MapHrExtensions(db);

            app.MapPut("/api/rules", (HttpContext ctx, JsonObject b) =>
            {
                if (!Admin(ctx)) return Denied();
                var error = ValidateRules(b);
                if (error != null) return Bad(error);

                lock (db.Gate)
                {
                    using var c = db.Open();
                    var before = db.Rules().ToJsonString();
                    Execute(c, "UPDATE config SET body=@b WHERE id='rules'", ("b", b.ToJsonString()));
                    Audit(c, (string)User(ctx)["username"], "Cấu hình", "rules", before, b.ToJsonString());
                }
                return Results.Ok();
            });

            app.MapGet("/api/records/{kind}", (HttpContext ctx, string kind) =>
            {
                if (!Domain.Kinds.Contains(kind)) return Bad("Danh mục không hợp lệ.");
                if (!Can(ctx, kind)) return Denied();

                var snapshot = new HrSnapshot(db);
                ctx.Items["hrSnapshot"] = snapshot;
                return Results.Json(snapshot.Data[kind].Select(o => Public(o, ctx)).ToList());
            });

            app.MapPost("/api/records/{kind}", (HttpContext ctx, string kind, JsonObject body) => Save(ctx, kind, body));

            app.MapGet("/api/record/{id}", (HttpContext ctx, string id) =>
            {
                var row = db.Record(id);
                if (row == null) return Results.NotFound();
                if (!Domain.Kinds.Contains(row.S("kind")) || !Can(ctx, row.S("kind"))) return Denied();
                if ((string)User(ctx)["role"] == "viewer") return Results.Json(Public(row, ctx));
                return Results.Json(row);
            });

            app.MapPost("/api/import", (HttpContext ctx, JsonObject body) =>
            {
                if (!Can(ctx, "employees", true)) return Denied();
                if (body["rows"] is not JsonArray input || input.Count == 0 || input.Count > 5000 || !Guid.TryParse(body.S("batchId"), out _))
                    return Bad("Lô nhập không hợp lệ (1–5000 hồ sơ).");

                lock (db.Gate)
                {
                    using var c = db.Open();
                    var existing = Query(c, "SELECT after_json FROM audit WHERE action='Import' AND target=@id", ("id", body.S("batchId")));
                    if (existing.Count > 0)
                        return Results.Json(JsonNode.Parse((string)existing[0]["after_json"]));

                    var codes = db.Records("employees").Select(e => e.S("code")).ToHashSet(StringComparer.OrdinalIgnoreCase);
                    var catalog = new HrOperations.AssignmentCatalog(db);
                    var prepared = new List<JsonObject>(input.Count);
                    var index = 0;

                    foreach (var node in input)
                    {
                        index++;
                        if (node is not JsonObject row) return Bad("Dòng không hợp lệ.");
                        var candidate = (JsonObject)row.DeepClone();
                        var code = candidate.S("code");
                        if (code != "" && codes.Contains(code))
                            return Bad($"Dòng {index}: mã trùng. Chưa nhập dòng nào.");

                        var id = Guid.NewGuid().ToString();
                        var assignmentError = HrOperations.ValidateAssignment(candidate, catalog);
                        if (assignmentError != null)
                            return Bad($"Dòng {index}: {assignmentError} Chưa nhập dòng nào.");

                        var error = Domain.Validate("employees", candidate, db, id, codes);
                        if (error != null)
                            return Bad($"Dòng {index}: {error} Chưa nhập dòng nào.");

                        codes.Add(code);
                        candidate["id"] = id;
                        candidate["kind"] = "employees";
                        candidate["version"] = 1;
                        candidate["updatedAt"] = DateTimeOffset.UtcNow.ToString("O");
                        prepared.Add(candidate);
                    }

                    using var tx = Begin(c);
                    foreach (var b in prepared)
                    {
                        Execute(c, "INSERT INTO records VALUES(@id,'employees','',1,@body)",
                            ("id", b.S("id")), ("body", b.ToJsonString()));
                        Audit(c, (string)User(ctx)["username"], "Nhập hồ sơ", b.S("id"), "", b.ToJsonString());
                    }

                    var result = new JsonObject { ["count"] = prepared.Count, ["batchId"] = body.S("batchId") };
                    Audit(c, (string)User(ctx)["username"], "Import", body.S("batchId"), "", result.ToJsonString());
                    tx.Commit();
                    return Results.Json(result);
                }
            });

            IResult Save(HttpContext ctx, string kind, JsonObject body)
            {
                if (!Can(ctx, kind, true)) return Denied();
                if ((string)User(ctx)["role"] == "hr" && kind is "contracts" or "statuses" or "salary" or "discipline" or "leaves" or "overtime" or "advances" or "payroll")
                    return Results.Json(new { error = "Nghiệp vụ này cần tạo đề xuất hoặc quyền quản trị viên." }, statusCode: 403);
                if ((string)User(ctx)["role"] == "hr" && kind == "attendance" && body.S("status") == "Đã chốt")
                    return Results.Json(new { error = "Chỉ quản trị viên được chốt bảng chấm công." }, statusCode: 403);

                lock (db.Gate)
                {
                    var id = body.S("id");
                    if (id == "") id = Guid.NewGuid().ToString();
                    if (!Guid.TryParse(id, out _)) return Bad("ID không hợp lệ.");

                    var old = db.Record(id);
                    if (old != null && (old.S("kind") != kind || old.S("version") != body.S("version")))
                        return Results.Json(new { error = "Hồ sơ đã được người khác cập nhật. Tải lại và đối chiếu trước khi lưu." }, statusCode: 409);

                    if (old != null && kind == "payroll" && old.S("status") is "Đã chốt" or "Đã chi trả")
                        return Bad("Bảng lương đã chốt hoặc đã chi trả không thể chỉnh sửa trực tiếp.");
                    if (old != null && kind == "attendance" && old.S("status") == "Đã chốt")
                        return Bad("Bảng chấm công đã chốt không thể chỉnh sửa trực tiếp.");

                    var assignmentError = HrOperations.ValidateAssignment(body, db, old);
                    if (assignmentError != null) return Bad(assignmentError);

                    var error = Domain.Validate(kind, body, db, id);
                    if (error != null) return Bad(error);

                    if (old != null && old.S("sourceRecordId") != "")
                        return Bad("Bản ghi này được sinh từ nghiệp vụ liên kết. Chỉnh tại hợp đồng/quyết định nguồn để giữ đồng bộ.");
                    if (old != null && kind is not ("employees" or "candidates") && old.S("employeeId") != body.S("employeeId"))
                        return Bad("Không chuyển bản ghi lịch sử sang nhân viên khác.");
                    if (old != null && kind == "statuses" && (db.Records("salary").Any(x => x.S("sourceRecordId") == id) || db.Records("contracts").Any(x => x.S("terminationSourceId") == id)))
                        return Bad("Quyết định này liên kết lương/hợp đồng. Hãy ghi nhận một nghiệp vụ điều chỉnh mới để giữ lịch sử.");
                    if (old != null && kind == "contracts" && (old.S("workRecordId") != "" || old.S("salaryRecordId") != ""))
                        return Bad("Mở hồ sơ nhân viên và dùng chức năng sửa hợp đồng liên kết.");
                    if (old != null && kind == "employees" && new[] { "department", "position", "status", "departmentId", "positionId" }.Any(k => body.S(k) != old.S(k)))
                        return Bad("Thay đổi công việc hoặc trạng thái bằng nghiệp vụ Điều chuyển / Nghỉ việc trong hồ sơ để lưu lịch sử.");

                    var b = (JsonObject)body.DeepClone();
                    foreach (var k in new[]
                    {
                        "age", "birthMonth", "tenure", "tenureDays", "remainingDays", "state", "overlap",
                        "managerName", "dependentCount", "annualLeaveQuota", "annualLeaveUsed", "annualLeaveRemaining",
                        "unreturnedAssetsCount", "activeInsuranceStatus", "profileCompleteness", "missingSummary",
                        "monthOvertimeHours", "pendingAdvanceAmount", "latestReviewRating", "latestReviewScore"
                    })
                        b.Remove(k);
                    b["id"] = id;
                    b["kind"] = kind;
                    b["version"] = (old?["version"]?.GetValue<int>() ?? 0) + 1;
                    b["updatedAt"] = DateTimeOffset.UtcNow.ToString("O");

                    using var c = db.Open();
                    using var tx = Begin(c);
                    Execute(c,
                        "INSERT INTO records VALUES(@id,@kind,@emp,@v,@b) ON CONFLICT(id) DO UPDATE SET employee_id=excluded.employee_id,version=excluded.version,body=excluded.body",
                        ("id", id), ("kind", kind), ("emp", b.S("employeeId")), ("v", b["version"]!.GetValue<int>()), ("b", b.ToJsonString()));
                    Audit(c, (string)User(ctx)["username"], old == null ? "Tạo " + kind : "Sửa " + kind, id, old?.ToJsonString() ?? "", b.ToJsonString());
                    if (kind is not ("employees" or "candidates"))
                        HrWorkspace.BumpEmployee(c, db, b.S("employeeId"), (string)User(ctx)["username"], "Cập nhật liên kết " + kind);
                    tx.Commit();

                    ctx.Items.Remove("hrSnapshot");
                    return Results.Json(Public(b, ctx));
                }
            }

            app.MapGet("/api/users", (HttpContext ctx) =>
            {
                if (!Admin(ctx)) return Denied();
                using var c = db.Open();
                return Results.Json(Query(c, "SELECT id,username,role,active FROM users ORDER BY username"));
            });

            app.MapPost("/api/users", (HttpContext ctx, JsonObject b) =>
            {
                if (!Admin(ctx)) return Denied();
                if (b.S("username").Length < 3 || b.S("role") is not ("admin" or "hr" or "viewer"))
                    return Bad("Tên hoặc vai trò không hợp lệ.");

                lock (db.Gate)
                {
                    using var c = db.Open();
                    var all = Query(c, "SELECT id,role,active FROM users");
                    var id = b.S("id");
                    var old = all.FirstOrDefault(x => (string)x["id"] == id);
                    var active = b.S("active") == "0" ? 0 : 1;

                    if (old == null && b.S("password").Length < 10)
                        return Bad("Mật khẩu tối thiểu 10 ký tự.");
                    if (old != null
                        && (string)old["role"] == "admin"
                        && Convert.ToInt32(old["active"]) == 1
                        && (b.S("role") != "admin" || active == 0)
                        && all.Count(x => (string)x["role"] == "admin" && Convert.ToInt32(x["active"]) == 1) == 1)
                    {
                        return Bad("Phải còn ít nhất một quản trị viên hoạt động.");
                    }

                    if (Query(c, "SELECT id FROM users WHERE username=@u AND id<>@id", ("u", b.S("username").ToLowerInvariant()), ("id", id)).Count > 0)
                        return Bad("Tên đăng nhập đã tồn tại.");

                    if (old == null)
                    {
                        id = Guid.NewGuid().ToString();
                        Execute(c, "INSERT INTO users VALUES(@id,@u,@h,@r,@a)",
                            ("id", id), ("u", b.S("username").ToLowerInvariant()), ("h", Hash(b.S("password"))), ("r", b.S("role")), ("a", active));
                    }
                    else
                    {
                        if (b.S("password") != "" && b.S("password").Length < 10)
                            return Bad("Mật khẩu tối thiểu 10 ký tự.");
                        Execute(c, "UPDATE users SET username=@u,role=@r,active=@a WHERE id=@id",
                            ("u", b.S("username").ToLowerInvariant()), ("r", b.S("role")), ("a", active), ("id", id));
                        if (b.S("password") != "")
                            Execute(c, "UPDATE users SET hash=@h WHERE id=@id", ("h", Hash(b.S("password"))), ("id", id));
                        Execute(c, "DELETE FROM sessions WHERE user_id=@id", ("id", id));
                    }

                    Audit(c, (string)User(ctx)["username"], "Quản lý tài khoản", id);
                    return Results.Ok();
                }
            });

            app.MapGet("/api/audit", (HttpContext ctx) =>
            {
                if (!Admin(ctx)) return Denied();
                using var c = db.Open();
                return Results.Json(Query(c, "SELECT stamp,actor,action,target,before_json,after_json FROM audit ORDER BY stamp DESC LIMIT 1000"));
            });

            app.MapPost("/api/files", async (HttpContext ctx) =>
            {
                if (!Can(ctx, "files", true)) return Denied();
                var form = await ctx.Request.ReadFormAsync();
                var file = form.Files.FirstOrDefault();
                var emp = form["employeeId"].ToString();

                if (file == null || file.Length == 0 || file.Length > 20 * 1024 * 1024 || db.Record(emp)?.S("kind") != "employees")
                    return Bad("Chọn nhân viên và file tối đa 20 MB.");

                var recordId = form["recordId"].ToString();
                if (recordId != "")
                {
                    var record = db.Record(recordId);
                    if (record?.S("employeeId") != emp || record.S("kind") == "files")
                        return Bad("Tài liệu phải liên kết tới nghiệp vụ của đúng nhân viên.");
                }

                var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
                if (!AllowedExtensions.Contains(ext))
                    return Bad("Chỉ nhận PDF, JPG, PNG, DOCX hoặc XLSX.");

                var id = Guid.NewGuid().ToString();
                var path = Path.Combine(db.Root, "files", id + ext);
                try
                {
                    await using (var stream = File.Create(path))
                        await file.CopyToAsync(stream);

                    var b = new JsonObject
                    {
                        ["id"] = id,
                        ["kind"] = "files",
                        ["employeeId"] = emp,
                        ["recordId"] = recordId,
                        ["name"] = Path.GetFileName(file.FileName),
                        ["stored"] = id + ext,
                        ["size"] = file.Length,
                        ["version"] = 1,
                        ["updatedAt"] = DateTimeOffset.UtcNow.ToString("O")
                    };

                    lock (db.Gate)
                    {
                        using var c = db.Open();
                        using var tx = Begin(c);
                        Execute(c, "INSERT INTO records VALUES(@id,'files',@emp,1,@b)", ("id", id), ("emp", emp), ("b", b.ToJsonString()));
                        Audit(c, (string)User(ctx)["username"], "Tải lên tài liệu", id);
                        tx.Commit();
                    }

                    return Results.Json(b);
                }
                catch
                {
                    if (File.Exists(path))
                    {
                        try { File.Delete(path); } catch { }
                    }
                    throw;
                }
            });

            app.MapGet("/api/files/{id}", (HttpContext ctx, string id) =>
            {
                if (!Can(ctx, "files")) return Denied();
                var b = db.Record(id);
                if (b?.S("kind") != "files") return Results.NotFound();

                var filesDir = Path.GetFullPath(Path.Combine(db.Root, "files"));
                var stored = Path.GetFileName(b.S("stored"));
                var fullPath = Path.GetFullPath(Path.Combine(filesDir, stored));
                if (!fullPath.StartsWith(filesDir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) || !File.Exists(fullPath))
                    return Results.NotFound(new { error = "Không tìm thấy tệp tài liệu trên ổ đĩa." });

                return Results.File(fullPath, "application/octet-stream", b.S("name"));
            });

            app.MapGet("/api/backup", (HttpContext ctx) =>
            {
                if (!Admin(ctx)) return Denied();
                var tempPath = Path.Combine(db.Root, ".backup-" + Guid.NewGuid().ToString("N") + ".zip");
                try
                {
                    WriteBackupZip(db, tempPath);
                    using (var c = db.Open()) Audit(c, (string)User(ctx)["username"], "Sao lưu", "");
                    var stream = new FileStream(tempPath, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, FileOptions.DeleteOnClose);
                    return Results.Stream(stream, "application/zip", "Demo-QLNS-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".zip");
                }
                catch
                {
                    if (File.Exists(tempPath)) try { File.Delete(tempPath); } catch { }
                    throw;
                }
            });

            if (localRoot != null)
            {
                app.MapPost("/api/restore", async (HttpContext ctx) =>
                {
                    if (!Admin(ctx)) return Denied();
                    var form = await ctx.Request.ReadFormAsync();
                    var file = form.Files.FirstOrDefault();
                    if (file == null || file.Length == 0)
                        return Bad("Chọn tệp sao lưu .zip hợp lệ.");

                    var tempZip = Path.Combine(db.Root, ".restore-upload-" + Guid.NewGuid().ToString("N") + ".zip");
                    try
                    {
                        await using (var fs = File.Create(tempZip))
                            await file.CopyToAsync(fs);

                        var (count, recovery) = RestoreBackup(db, tempZip, (string)User(ctx)["username"]);
                        return Results.Json(new { ok = true, restored = count, recovery = Path.GetFileName(recovery) });
                    }
                    catch (InvalidDataException ex) { return Bad(ex.Message); }
                    catch (InvalidOperationException ex) { return Bad(ex.Message); }
                    finally
                    {
                        if (File.Exists(tempZip)) try { File.Delete(tempZip); } catch { }
                    }
                });
            }

            // Restore deliberately uses a server-side command with an explicit, existing backup path.
            if (args.Length >= 2 && args[0] == "--restore")
            {
                var (_, recovery) = RestoreBackup(db, Path.GetFullPath(args[1]), "cli-restore");
                Console.WriteLine("Restore completed; previous data saved at " + recovery);
                return app;
            }

            if (localRoot != null) return app;

            var timer = new Timer(_ =>
            {
                try
                {
                    var dir = Path.Combine(db.Root, "backups");
                    Directory.CreateDirectory(dir);
                    var dest = Path.Combine(dir, "Demo-QLNS-" + DateTime.Now.ToString("yyyyMMdd") + ".zip");
                    if (!File.Exists(dest))
                    {
                        var temp = dest + ".tmp";
                        WriteBackupZip(db, temp);
                        File.Move(temp, dest, true);
                    }
                    foreach (var f in Directory.GetFiles(dir, "Demo-QLNS-*.zip").OrderByDescending(x => x).Skip(14))
                        File.Delete(f);
                }
                catch (Exception e)
                {
                    Console.Error.WriteLine("Backup failed: " + e.Message);
                }
            }, null, TimeSpan.FromMinutes(1), TimeSpan.FromHours(1));

            app.Lifetime.ApplicationStopping.Register(timer.Dispose);
            Console.WriteLine("Demo Quản lý nhân sự server. Data: " + db.Root);
            return app;
        }
        catch
        {
            app.DisposeAsync().AsTask().GetAwaiter().GetResult();
            throw;
        }
    }

    static string? ValidateRules(JsonObject b)
    {
        if (!int.TryParse(b.S("probationDays"), out var days) || days is < 1 or > 365
            || !decimal.TryParse(b.S("kpiRate"), NumberStyles.Number, CultureInfo.InvariantCulture, out var rate) || rate is < 0 or > 1
            || !int.TryParse(b.S("warningDays"), out var warn) || warn is < 1 or > 365
            || b.S("termMode") is not ("calendar" or "fixed"))
        {
            return "Cấu hình không hợp lệ.";
        }
        var taxRegime = b.S("taxRegime");
        if (taxRegime != "" && taxRegime is not ("2026" or "2020"))
            return "Biểu thuế TNCN phải là 2026 (5 bậc) hoặc 2020 (7 bậc).";
        if (b.S("standardWorkDays") != "" && (!decimal.TryParse(b.S("standardWorkDays"), NumberStyles.Number, CultureInfo.InvariantCulture, out var swd) || swd is < 15 or > 31))
            return "Ngày công chuẩn tháng phải từ 15 đến 31.";
        if (b.S("workHoursPerDay") != "" && (!decimal.TryParse(b.S("workHoursPerDay"), NumberStyles.Number, CultureInfo.InvariantCulture, out var wh) || wh is < 4 or > 12))
            return "Số giờ làm việc/ngày phải từ 4 đến 12.";
        if (b.S("insuranceCap") != "" && (!decimal.TryParse(b.S("insuranceCap"), NumberStyles.Number, CultureInfo.InvariantCulture, out var cap) || cap < 0))
            return "Trần lương đóng BHXH phải là số không âm.";
        if (b.S("lunchAllowanceExempt") != "" && (!decimal.TryParse(b.S("lunchAllowanceExempt"), NumberStyles.Number, CultureInfo.InvariantCulture, out var lunch) || lunch < 0))
            return "Phụ cấp miễn thuế TNCN phải là số không âm.";
        return null;
    }

    internal static void WriteBackupZip(Store db, string destinationPath)
    {
        object snapshot;
        List<string> fileNames;

        lock (db.Gate)
        {
            using var c = db.Open();
            using var tx = Begin(c);
            var users = Query(c, "SELECT * FROM users");
            var records = Query(c, "SELECT * FROM records");
            var config = Query(c, "SELECT * FROM config");
            var audit = Query(c, "SELECT * FROM audit");
            tx.Commit();

            snapshot = new { format = 1, createdAt = DateTimeOffset.UtcNow, users, records, config, audit };
            fileNames = records
                .Where(r => (string)r["kind"] == "files")
                .Select(r => Path.GetFileName(JsonNode.Parse((string)r["body"])!.AsObject().S("stored")))
                .Where(f => f.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        using var stream = File.Create(destinationPath);
        using var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: false);
        using (var w = new StreamWriter(zip.CreateEntry("snapshot.json").Open(), Encoding.UTF8))
            w.Write(JsonSerializer.Serialize(snapshot));

        var filesDir = Path.Combine(db.Root, "files");
        foreach (var f in fileNames)
        {
            var sourcePath = Path.Combine(filesDir, f);
            if (File.Exists(sourcePath))
                zip.CreateEntryFromFile(sourcePath, "files/" + f);
        }
    }

    internal static (int RestoredCount, string RecoveryPath) RestoreBackup(Store db, string backupPath, string actor)
    {
        lock (db.Gate)
        {
            using var zip = ZipFile.OpenRead(backupPath);
            var entry = zip.GetEntry("snapshot.json") ?? throw new InvalidDataException("Tệp sao lưu thiếu snapshot.json.");
            JsonObject snap;
            using (var reader = new StreamReader(entry.Open(), Encoding.UTF8))
                snap = JsonNode.Parse(reader.ReadToEnd())?.AsObject() ?? throw new InvalidDataException("Nội dung snapshot.json không hợp lệ.");

            if (snap["format"]?.GetValue<int>() != 1)
                throw new InvalidDataException("Định dạng bản sao lưu không được hỗ trợ.");
            if (snap["records"] is not JsonArray records || snap["users"] is not JsonArray users || snap["config"] is not JsonArray configs || snap["audit"] is not JsonArray audits)
                throw new InvalidDataException("Bản sao lưu thiếu bảng dữ liệu bắt buộc.");

            var seenRecordIds = new HashSet<string>(StringComparer.Ordinal);
            var restoredFileNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var r in records)
            {
                if (r is not JsonObject row) throw new InvalidDataException("Bản ghi không hợp lệ trong bản sao lưu.");
                var id = row.S("id");
                var kind = row.S("kind");
                if (id == "" || !seenRecordIds.Add(id) || !ValidBackupKinds.Contains(kind))
                    throw new InvalidDataException("Bản sao lưu chứa mã bản ghi trùng hoặc danh mục không hợp lệ.");

                var b = JsonNode.Parse(row["body"]?.ToString() ?? "")?.AsObject()
                    ?? throw new InvalidDataException("Nội dung bản ghi bị hỏng.");
                if (b.S("kind") == "files")
                {
                    var f = b.S("stored");
                    if (f == "" || f != Path.GetFileName(f) || zip.GetEntry("files/" + f) == null)
                        throw new InvalidDataException("Thiếu hoặc không hợp lệ tài liệu đính kèm: " + b.S("name"));
                    restoredFileNames.Add(f);
                }
            }

            var hasActiveAdmin = users.Any(u => u is JsonObject user && user.S("role") == "admin" && user.S("active") == "1");
            if (!hasActiveAdmin)
                throw new InvalidDataException("Bản sao lưu phải có ít nhất một quản trị viên đang hoạt động.");

            var rulesRow = configs.OfType<JsonObject>().FirstOrDefault(x => x.S("id") == "rules");
            if (rulesRow == null)
                throw new InvalidDataException("Bản sao lưu thiếu cấu hình quy tắc.");
            var rulesBody = JsonNode.Parse(rulesRow["body"]?.ToString() ?? "")?.AsObject()
                ?? throw new InvalidDataException("Cấu hình quy tắc trong bản sao lưu không hợp lệ.");
            if (ValidateRules(rulesBody) != null)
                throw new InvalidDataException("Cấu hình quy tắc trong bản sao lưu không hợp lệ.");

            var recovery = Path.Combine(db.Root, "before-restore-" + DateTime.Now.ToString("yyyyMMddHHmmss") + ".zip");
            WriteBackupZip(db, recovery);

            using (var c = db.Open())
            {
                using var tx = Begin(c);
                foreach (var table in new[] { "sessions", "records", "users", "config", "audit" })
                    Execute(c, "DELETE FROM " + table);

                foreach (var (table, array, cols) in new (string, JsonArray, string[])[]
                {
                    ("users", users, ["id", "username", "hash", "role", "active"]),
                    ("records", records, ["id", "kind", "employee_id", "version", "body"]),
                    ("config", configs, ["id", "body"]),
                    ("audit", audits, ["id", "stamp", "actor", "action", "target", "before_json", "after_json"])
                })
                {
                    var sql = "INSERT INTO " + table + " (" + string.Join(',', cols) + ") VALUES (" + string.Join(',', cols.Select(x => "@" + x)) + ")";
                    foreach (var node in array)
                    {
                        var row = node!.AsObject();
                        var args = cols.Select(k => (k, (object?)(k is "active" or "version"
                            ? (object)int.Parse(row[k]!.ToString())
                            : row[k]!.ToString()))).ToArray();
                        Execute(c, sql, args);
                    }
                }

                var filesDir = Path.Combine(db.Root, "files");
                Directory.CreateDirectory(filesDir);
                foreach (var f in restoredFileNames)
                    zip.GetEntry("files/" + f)!.ExtractToFile(Path.Combine(filesDir, f), true);

                Audit(c, actor, "Khôi phục sao lưu", Path.GetFileName(backupPath), "", JsonSerializer.Serialize(new { count = records.Count, recovery = Path.GetFileName(recovery) }));
                tx.Commit();
            }

            // Clean up old files that are no longer referenced after successful commit.
            var existingFilesDir = Path.Combine(db.Root, "files");
            foreach (var filePath in Directory.GetFiles(existingFilesDir))
            {
                if (!restoredFileNames.Contains(Path.GetFileName(filePath)))
                {
                    try { File.Delete(filePath); } catch { }
                }
            }

            return (records.Count, recovery);
        }
    }

    sealed class StorageLease : IDisposable
    {
        readonly FileStream handle;

        public StorageLease(string root)
        {
            Directory.CreateDirectory(root);
            handle = new FileStream(Path.Combine(root, "server.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }

        public void Dispose() => handle.Dispose();
    }
}
