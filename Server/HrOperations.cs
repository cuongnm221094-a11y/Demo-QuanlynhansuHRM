using System.Data.Common;
using System.Text.Json.Nodes;
using static BaoLai.Store;

namespace BaoLai;

public static class HrOperations
{
    static string Role(HttpContext c) => ((Dictionary<string, object>)c.Items["user"]!)["role"].ToString()!;
    static string Actor(HttpContext c) => ((Dictionary<string, object>)c.Items["user"]!)["username"].ToString()!;
    static IResult Error(string text, int status = 400) => Results.Json(new { error = text }, statusCode: status);
    static bool Active(JsonObject row) => row["active"]?.GetValue<bool>() ?? true;
    static bool Same(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);
    static JsonArray Array(IEnumerable<JsonObject> items) => new(items.Select(x => x.DeepClone()).ToArray());

    static JsonArray Strings(IEnumerable<string> values) =>
        new(values.Where(x => x != "").Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x).Select(x => (JsonNode?)JsonValue.Create(x)).ToArray());

    public static void Write(DbConnection c, JsonObject row) =>
        Execute(c,
            "INSERT INTO records(id,kind,employee_id,version,body) VALUES(@id,@kind,@emp,@v,@b) ON CONFLICT(id) DO UPDATE SET version=excluded.version,body=excluded.body",
            ("id", row.S("id")),
            ("kind", row.S("kind")),
            ("emp", row.S("employeeId")),
            ("v", int.Parse(row.S("version"))),
            ("b", row.ToJsonString()));

    static List<JsonObject> CurrentEmployees(Store db, HrSnapshot? snapshot = null)
    {
        var snap = snapshot ?? new HrSnapshot(db);
        return snap.Data["employees"].Select(snap.Employee).ToList();
    }

    internal sealed class AssignmentCatalog
    {
        public List<JsonObject> Departments { get; }
        public List<JsonObject> Positions { get; }
        public Dictionary<string, JsonObject> DepartmentsByName { get; }
        public Dictionary<string, JsonObject> PositionsByName { get; }
        readonly Lazy<HashSet<string>> legacyDepartments;
        readonly Lazy<HashSet<string>> legacyPositions;

        public AssignmentCatalog(Store db)
        {
            var data = db.RecordsByKind(["org_departments", "org_positions"]);
            Departments = data["org_departments"];
            Positions = data["org_positions"];
            DepartmentsByName = ToNameMap(Departments);
            PositionsByName = ToNameMap(Positions);
            legacyDepartments = new Lazy<HashSet<string>>(() => LoadLegacy(db, "department"));
            legacyPositions = new Lazy<HashSet<string>>(() => LoadLegacy(db, "position"));
        }

        static Dictionary<string, JsonObject> ToNameMap(List<JsonObject> items)
        {
            var map = new Dictionary<string, JsonObject>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in items)
            {
                var name = item.S("name");
                if (name.Length > 0) map.TryAdd(name, item);
            }
            return map;
        }

        static HashSet<string> LoadLegacy(Store db, string key)
        {
            var data = db.RecordsByKind(["employees", "statuses", "contracts"]);
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var list in data.Values)
            {
                foreach (var row in list)
                {
                    var name = row.S(key);
                    if (name.Length > 0) names.Add(name);
                }
            }
            return names;
        }

        public bool HasLegacy(string key, string name) =>
            (key == "department" ? legacyDepartments.Value : legacyPositions.Value).Contains(name);
    }

    public static void MapHrOperations(this WebApplication app, Store db)
    {
        app.MapGet("/api/organization", () =>
        {
            lock (db.Gate)
            {
                var employees = CurrentEmployees(db);
                var catalogs = db.RecordsByKind(["org_departments", "org_positions"]);
                var departments = catalogs["org_departments"];
                var positions = catalogs["org_positions"];

                var activeEmployees = employees.Where(e => e.S("status") != "Đã nghỉ").ToList();
                var activeCounts = activeEmployees
                    .Where(e => e.S("department") != "")
                    .GroupBy(e => e.S("department"), StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);

                var empMap = employees.ToDictionary(e => e.S("id"), StringComparer.Ordinal);
                foreach (var d in departments)
                {
                    d["employeeCount"] = activeCounts.GetValueOrDefault(d.S("name"), 0);
                    d["managerName"] = empMap.TryGetValue(d.S("managerId"), out var mgr)
                        ? mgr.S("code") + " — " + mgr.S("name")
                        : "";
                }

                var knownDepartments = departments.Select(d => d.S("name")).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var knownPositions = positions.Select(p => p.S("name")).ToHashSet(StringComparer.OrdinalIgnoreCase);

                var orgEmployees = activeEmployees
                    .OrderBy(e => e.S("department"))
                    .ThenBy(e => e.S("name"))
                    .Select(e => (JsonNode)new JsonObject
                    {
                        ["id"] = e.S("id"),
                        ["code"] = e.S("code"),
                        ["name"] = e.S("name"),
                        ["department"] = e.S("department"),
                        ["position"] = e.S("position"),
                        ["status"] = e.S("status"),
                        ["managerId"] = e.S("managerId")
                    }).ToArray();

                return Results.Json(new JsonObject
                {
                    ["departments"] = Array(departments),
                    ["positions"] = Array(positions),
                    ["employees"] = new JsonArray(orgEmployees),
                    ["legacyDepartments"] = Strings(employees.Select(e => e.S("department")).Where(name => !knownDepartments.Contains(name))),
                    ["legacyPositions"] = Strings(employees.Select(e => e.S("position")).Where(name => !knownPositions.Contains(name)))
                });
            }
        });

        app.MapPost("/api/organization/{section}", (HttpContext ctx, string section, JsonObject input) =>
        {
            if (Role(ctx) != "admin") return Error("Chỉ quản trị viên quản lý danh mục.", 403);
            if (section == "adopt") return Adopt(db, Actor(ctx));
            if (section is not ("departments" or "positions")) return Error("Danh mục không hợp lệ.");

            lock (db.Gate)
            {
                var kind = "org_" + section;
                var catalogs = db.RecordsByKind(["org_departments", "org_positions"]);
                var departments = catalogs["org_departments"];
                var positions = catalogs["org_positions"];
                var all = section == "departments" ? departments : positions;

                var id = input.S("id");
                var old = id == "" ? null : db.Record(id);
                if (id != "" && old?.S("kind") != kind) return Error("Không tìm thấy danh mục.", 404);
                if (old != null && old.S("version") != input.S("version")) return Error("Danh mục đã thay đổi. Tải lại trước khi sửa.", 409);

                var name = input.S("name");
                var code = input.S("code");
                if (name == "" || code == "") return Error("Cần mã và tên danh mục.");
                if (name.Length > 160 || code.Length > 40) return Error("Mã tối đa 40 ký tự, tên tối đa 160 ký tự.");
                if (all.Any(x => x.S("id") != id && (Same(x.S("code"), code) || Same(x.S("name"), name))))
                    return Error("Mã hoặc tên danh mục đã tồn tại.", 409);

                var active = true;
                if (input["active"] != null && !bool.TryParse(input.S("active"), out active))
                    return Error("Trạng thái danh mục không hợp lệ.");

                if (old != null && old.S("name") != name && AssignmentUsed(db, section, old))
                    return Error("Danh mục đã dùng trong hồ sơ/lịch sử. Giữ tên để bảo toàn liên kết; có thể ngừng sử dụng và tạo danh mục mới.", 409);

                var parent = input.S(section == "departments" ? "parentId" : "departmentId");
                if (parent != "" && !departments.Any(d => d.S("id") == parent))
                    return Error("Đơn vị cấp trên/phòng ban không tồn tại.");
                if (active && parent != "" && !departments.Any(d => d.S("id") == parent && Active(d)))
                    return Error("Không gắn danh mục đang dùng vào đơn vị đã ngừng sử dụng.");

                var managerId = section == "departments" ? input.S("managerId") : "";
                if (managerId != "" && db.Record(managerId)?.S("kind") != "employees")
                    return Error("Trưởng bộ phận không tồn tại trong hồ sơ nhân sự.");

                if (section == "departments")
                {
                    var seen = new HashSet<string> { id };
                    var ancestor = parent;
                    while (ancestor != "")
                    {
                        if (!seen.Add(ancestor)) return Error("Cơ cấu tổ chức không được tạo vòng lặp.");
                        ancestor = departments.FirstOrDefault(d => d.S("id") == ancestor)?.S("parentId") ?? "";
                    }
                    if (!active && (departments.Any(d => d.S("parentId") == id && Active(d)) || positions.Any(p => p.S("departmentId") == id && Active(p))))
                        return Error("Ngừng sử dụng các đơn vị con và chức danh trước.");
                }
                else if (old != null && old.S("departmentId") != parent && AssignmentUsed(db, section, old))
                {
                    return Error("Chức danh đã sử dụng không thể chuyển phòng ban. Tạo chức danh mới để giữ lịch sử.", 409);
                }

                var row = new JsonObject
                {
                    ["id"] = old?.S("id") ?? Guid.NewGuid().ToString(),
                    ["kind"] = kind,
                    ["employeeId"] = "",
                    ["code"] = code,
                    ["name"] = name,
                    ["active"] = active,
                    [section == "departments" ? "parentId" : "departmentId"] = parent,
                    ["version"] = (old?["version"]?.GetValue<int>() ?? 0) + 1,
                    ["updatedAt"] = DateTimeOffset.UtcNow.ToString("O")
                };
                if (section == "departments") row["managerId"] = managerId;

                using var c = db.Open();
                using var tx = Begin(c);
                Write(c, row);
                Audit(c, Actor(ctx), "Danh mục " + section, row.S("id"), old?.ToJsonString() ?? "", row.ToJsonString());
                tx.Commit();
                return Results.Json(row);
            }
        });

        app.MapGet("/api/task-assignees", (HttpContext c) =>
        {
            if (Role(c) == "viewer") return Error("Không có quyền xem phân công.", 403);
            using var connection = db.Open();
            return Results.Json(Query(connection, "SELECT id,username FROM users WHERE active=1 AND role IN ('admin','hr') ORDER BY username"));
        });

        app.MapGet("/api/tasks", (HttpContext c, string? employeeId) =>
        {
            if (Role(c) == "viewer") return Error("Không có quyền xem công việc nội bộ.", 403);
            lock (db.Gate) return Results.Json(Tasks(db, employeeId));
        });

        app.MapPost("/api/tasks", (HttpContext ctx, JsonObject input) => SaveTask(ctx, input, db));

        app.MapPost("/api/tasks/template", (HttpContext ctx, JsonObject input) =>
        {
            if (Role(ctx) == "viewer") return Error("Không có quyền tạo công việc.", 403);
            var type = input.S("type");
            if (type is not ("onboarding" or "offboarding")) return Error("Mẫu công việc không hợp lệ.");

            lock (db.Gate)
            {
                var emp = db.Record(input.S("employeeId"));
                if (emp?.S("kind") != "employees") return Error("Nhân viên không tồn tại.");
                var date = input.S("dueDate");
                if (date == "") date = Domain.Today.ToString("yyyy-MM-dd");
                if (!DateOnly.TryParseExact(date, "yyyy-MM-dd", out _)) return Error("Ngày mục tiêu không hợp lệ.");

                using var c = db.Open();
                using var tx = Begin(c);
                var count = CreateChecklist(c, db, emp.S("id"), type, date, "", Actor(ctx));
                tx.Commit();
                return Results.Json(new { count });
            }
        });
    }

    static bool AssignmentUsed(Store db, string section, JsonObject item)
    {
        var key = section == "departments" ? "department" : "position";
        var data = db.RecordsByKind(["employees", "statuses", "contracts", "approvals"]);
        foreach (var kind in new[] { "employees", "statuses", "contracts" })
        {
            if (data[kind].Any(r => r.S(key + "Id") == item.S("id") || Same(r.S(key), item.S("name"))))
                return true;
        }
        return data["approvals"].Any(r => r["data"] is JsonObject d && (d.S(key + "Id") == item.S("id") || Same(d.S(key), item.S("name"))));
    }

    static IResult Adopt(Store db, string actor)
    {
        lock (db.Gate)
        {
            var employees = CurrentEmployees(db);
            var catalogs = db.RecordsByKind(["org_departments", "org_positions"]);
            using var c = db.Open();
            using var tx = Begin(c);
            var count = 0;

            foreach (var (section, key, prefix) in new[] { ("departments", "department", "PB"), ("positions", "position", "CD") })
            {
                var existing = catalogs["org_" + section].Select(x => x.S("name")).ToHashSet(StringComparer.OrdinalIgnoreCase);
                foreach (var name in employees.Select(x => x.S(key)).Where(x => x != "").Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    if (!existing.Add(name)) continue;
                    var code = prefix + "-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
                    var row = new JsonObject
                    {
                        ["id"] = Guid.NewGuid().ToString(),
                        ["kind"] = "org_" + section,
                        ["employeeId"] = "",
                        ["version"] = 1,
                        ["code"] = code,
                        ["name"] = name,
                        ["active"] = true,
                        [section == "departments" ? "parentId" : "departmentId"] = "",
                        ["updatedAt"] = DateTimeOffset.UtcNow.ToString("O")
                    };
                    Write(c, row);
                    Audit(c, actor, "Chuẩn hóa danh mục", row.S("id"), "", row.ToJsonString());
                    count++;
                }
            }

            tx.Commit();
            return Results.Json(new { count });
        }
    }

    // Existing text assignments remain readable; new assignments resolve against managed catalogs.
    public static string? ValidateAssignment(JsonObject value, Store db, JsonObject? baseline = null) =>
        ValidateAssignment(value, new AssignmentCatalog(db), baseline);

    internal static string? ValidateAssignment(JsonObject value, AssignmentCatalog catalog, JsonObject? baseline = null)
    {
        var department = value.S("department");
        var departmentId = "";

        foreach (var (key, items, byName) in new[]
        {
            ("department", catalog.Departments, catalog.DepartmentsByName),
            ("position", catalog.Positions, catalog.PositionsByName)
        })
        {
            var name = value.S(key);
            if (name == "")
            {
                value.Remove(key + "Id");
                continue;
            }

            byName.TryGetValue(name, out var found);
            var specified = value.S(key + "Id");
            if (specified != "" && (found == null || found.S("id") != specified))
                return "Mã liên kết " + (key == "department" ? "phòng ban" : "chức danh") + " không khớp tên đã chọn.";

            if (found != null)
            {
                var unchanged = baseline != null && Same(baseline.S(key), name);
                if (!Active(found) && !unchanged)
                    return "Danh mục " + name + " đã ngừng sử dụng.";

                if (key == "position" && found.S("departmentId") != "")
                {
                    var effectiveDepartment = department != "" ? department : baseline?.S("department") ?? "";
                    catalog.DepartmentsByName.TryGetValue(effectiveDepartment, out var target);
                    if (target?.S("id") != found.S("departmentId"))
                        return "Chức danh đã chọn không thuộc phòng ban này.";
                }

                value[key] = found.S("name");
                value[key + "Id"] = found.S("id");
                if (key == "department") departmentId = found.S("id");
            }
            else
            {
                value.Remove(key + "Id");
                if (items.Count > 0 && !catalog.HasLegacy(key, name))
                    return "Tên " + (key == "department" ? "phòng ban" : "chức danh") + " chưa có trong danh mục. Quản trị viên cần khai báo trước.";
            }
        }

        if (department != "" && value.S("position") == "" && baseline != null)
        {
            if (catalog.PositionsByName.TryGetValue(baseline.S("position"), out var current)
                && current.S("departmentId") != ""
                && current.S("departmentId") != departmentId)
            {
                return "Chọn chức danh phù hợp với phòng ban mới.";
            }
        }

        return null;
    }

    public static List<JsonObject> Tasks(Store db, string? employeeId = null) =>
        Tasks(db, employeeId, snapshot: null);

    internal static List<JsonObject> Tasks(Store db, string? employeeId, HrSnapshot? snapshot)
    {
        var employees = CurrentEmployees(db, snapshot).ToDictionary(x => x.S("id"));
        using var c = db.Open();
        var users = Query(c, "SELECT id,username FROM users").ToDictionary(x => (string)x["id"], x => (string)x["username"]);
        var source = string.IsNullOrEmpty(employeeId) ? db.Records("tasks") : db.RecordsForEmployee("tasks", employeeId);

        return source
            .Select(t =>
            {
                if (employees.TryGetValue(t.S("employeeId"), out var e))
                {
                    t["employeeName"] = e.S("code") + " — " + e.S("name");
                    t["department"] = e.S("department");
                }
                t["assignee"] = users.GetValueOrDefault(t.S("assigneeId"), "");
                t["overdue"] = t.S("status") is not ("Hoàn tất" or "Đã hủy") && t.D("dueDate") < Domain.Today;
                return t;
            })
            .OrderBy(t => t.S("status") is "Hoàn tất" or "Đã hủy")
            .ThenBy(t => t.S("dueDate"))
            .ToList();
    }

    static IResult SaveTask(HttpContext ctx, JsonObject input, Store db)
    {
        if (Role(ctx) == "viewer") return Error("Không có quyền cập nhật công việc.", 403);

        lock (db.Gate)
        {
            var id = input.S("id");
            var old = id == "" ? null : db.Record(id);
            if (id != "" && old?.S("kind") != "tasks") return Error("Không tìm thấy công việc.", 404);
            if (old != null && old.S("version") != input.S("version"))
                return Error("Công việc đã được người khác cập nhật. Tải lại để đối chiếu.", 409);

            var employeeId = input.S("employeeId");
            if (db.Record(employeeId)?.S("kind") != "employees") return Error("Chọn nhân viên hợp lệ.");
            if (old != null && old.S("employeeId") != employeeId) return Error("Không chuyển công việc sang nhân viên khác.");

            var title = input.S("title");
            if (title.Length is 0 or > 300) return Error("Tên công việc bắt buộc, tối đa 300 ký tự.");
            var status = input.S("status");
            if (status is not ("Chưa làm" or "Đang làm" or "Hoàn tất" or "Đã hủy")) return Error("Trạng thái công việc không hợp lệ.");

            var due = input.S("dueDate");
            if (due != "" && !DateOnly.TryParseExact(due, "yyyy-MM-dd", out _)) return Error("Ngày đến hạn không hợp lệ.");

            var assignee = input.S("assigneeId");
            using var c = db.Open();
            if (assignee != "" && !Query(c, "SELECT id FROM users WHERE id=@id AND active=1 AND role IN ('admin','hr')", ("id", assignee)).Any() && assignee != old?.S("assigneeId"))
                return Error("Người phụ trách phải là tài khoản nhân sự/quản trị đang hoạt động.");

            var type = old?.S("type") ?? input.S("type");
            if (type == "") type = "general";
            if (type is not ("general" or "onboarding" or "offboarding")) return Error("Nhóm công việc không hợp lệ.");

            var linked = old?.S("linkedRecordId") ?? input.S("linkedRecordId");
            if (linked != "")
            {
                var source = db.Record(linked);
                if (source == null || source.S("employeeId") != employeeId || source.S("kind") is not ("contracts" or "statuses" or "discipline" or "salary"))
                    return Error("Nghiệp vụ liên kết không thuộc nhân viên này.");
            }

            var row = old == null
                ? new JsonObject
                {
                    ["id"] = Guid.NewGuid().ToString(),
                    ["kind"] = "tasks",
                    ["employeeId"] = employeeId,
                    ["createdBy"] = Actor(ctx),
                    ["createdAt"] = DateTimeOffset.UtcNow.ToString("O")
                }
                : old.DeepClone().AsObject();

            row["title"] = title;
            row["status"] = status;
            row["dueDate"] = due;
            row["assigneeId"] = assignee;
            row["notes"] = input.S("notes");
            row["type"] = type;
            row["linkedRecordId"] = linked;
            row["version"] = (old?["version"]?.GetValue<int>() ?? 0) + 1;
            row["updatedAt"] = DateTimeOffset.UtcNow.ToString("O");
            row["completedAt"] = status == "Hoàn tất"
                ? (old?.S("status") == "Hoàn tất" ? old.S("completedAt") : DateTimeOffset.UtcNow.ToString("O"))
                : "";

            using var tx = Begin(c);
            Write(c, row);
            Audit(c, Actor(ctx), "Cập nhật công việc", row.S("id"), old?.ToJsonString() ?? "", row.ToJsonString());
            tx.Commit();
            return Results.Json(row);
        }
    }

    public static void AddWorkflowTasks(DbConnection c, Store db, string employeeId, string operation, string date, string sourceId, string actor)
    {
        if (operation is not ("contract" or "leave")) return;

        var type = operation == "leave" ? "offboarding" : "onboarding";
        var existing = db.RecordsForEmployee("tasks", employeeId).Where(t => t.S("type") == type).ToList();
        var manual = existing.Where(t => t.S("templateKey") == employeeId + "|" + type + "|manual" && t.S("linkedRecordId") == "").ToList();

        if (manual.Count > 0)
        {
            foreach (var task in manual)
            {
                var before = task.ToJsonString();
                task["linkedRecordId"] = sourceId;
                task["templateKey"] = employeeId + "|" + type + "|" + sourceId;
                task["version"] = int.Parse(task.S("version")) + 1;
                task["updatedAt"] = DateTimeOffset.UtcNow.ToString("O");
                Write(c, task);
                Audit(c, actor, "Gắn công việc với nghiệp vụ", task.S("id"), before, task.ToJsonString());
            }
            return;
        }

        if (type == "onboarding" && existing.Count > 0) return;
        CreateChecklist(c, db, employeeId, type, date, sourceId, actor);
        if (type == "offboarding")
        {
            foreach (var asset in db.RecordsForEmployee("assets", employeeId).Where(a => a.S("status") is "" or "Đang sử dụng"))
            {
                var assetRow = new JsonObject
                {
                    ["id"] = Guid.NewGuid().ToString(),
                    ["kind"] = "tasks",
                    ["employeeId"] = employeeId,
                    ["version"] = 1,
                    ["type"] = "offboarding",
                    ["templateKey"] = employeeId + "|asset|" + asset.S("id") + "|" + sourceId,
                    ["title"] = $"Thu hồi tài sản: {asset.S("assetCode")} — {asset.S("assetName")}",
                    ["status"] = "Chưa làm",
                    ["dueDate"] = date,
                    ["assigneeId"] = "",
                    ["notes"] = "Tự động tạo từ danh mục tài sản đang cấp phát cho nhân sự nghỉ việc.",
                    ["linkedRecordId"] = sourceId,
                    ["createdBy"] = actor,
                    ["createdAt"] = DateTimeOffset.UtcNow.ToString("O"),
                    ["updatedAt"] = DateTimeOffset.UtcNow.ToString("O")
                };
                Write(c, assetRow);
                Audit(c, actor, "Tạo công việc thu hồi tài sản", assetRow.S("id"), "", assetRow.ToJsonString());
            }
        }
    }

    internal static int CreateChecklist(DbConnection c, Store db, string employeeId, string type, string date, string sourceId, string actor)
    {
        var key = employeeId + "|" + type + "|" + (sourceId == "" ? "manual" : sourceId);
        if (db.RecordsForEmployee("tasks", employeeId).Any(t => t.S("templateKey") == key || (sourceId == "" && t.S("type") == type)))
            return 0;

        var titles = type == "onboarding"
            ? new[]
            {
                "Kiểm tra và bổ sung hồ sơ nhân sự",
                "Lưu bản hợp đồng đã ký",
                "Bàn giao công cụ và tài khoản làm việc",
                "Xác nhận tiếp nhận tại phòng ban"
            }
            : new[]
            {
                "Xác nhận quyết định và ngày nghỉ việc",
                "Bàn giao công việc, tài liệu",
                "Thu hồi công cụ và quyền truy cập",
                "Đối chiếu các khoản thanh toán và hoàn tất hồ sơ"
            };

        foreach (var title in titles)
        {
            var row = new JsonObject
            {
                ["id"] = Guid.NewGuid().ToString(),
                ["kind"] = "tasks",
                ["employeeId"] = employeeId,
                ["version"] = 1,
                ["type"] = type,
                ["templateKey"] = key,
                ["title"] = title,
                ["status"] = "Chưa làm",
                ["dueDate"] = date,
                ["assigneeId"] = "",
                ["notes"] = "Ngày mục tiêu được gợi ý theo nghiệp vụ. Điều chỉnh theo kế hoạch thực tế.",
                ["linkedRecordId"] = sourceId,
                ["createdBy"] = actor,
                ["createdAt"] = DateTimeOffset.UtcNow.ToString("O"),
                ["updatedAt"] = DateTimeOffset.UtcNow.ToString("O")
            };
            Write(c, row);
            Audit(c, actor, "Tạo công việc liên kết", row.S("id"), "", row.ToJsonString());
        }

        return titles.Length;
    }

    public static void AppendTaskReminders(JsonObject dashboard, Store db) =>
        AppendTaskReminders(dashboard, db, snapshot: null);

    internal static void AppendTaskReminders(JsonObject dashboard, Store db, HrSnapshot? snapshot)
    {
        var open = Tasks(db, null, snapshot).Where(t => t.S("status") is not ("Hoàn tất" or "Đã hủy")).ToList();
        dashboard["openTaskCount"] = open.Count;
        var list = dashboard["tasks"]!.AsArray();
        var deadline = Domain.Today.AddDays(7);

        foreach (var t in open.Where(t => t.D("dueDate") <= deadline))
        {
            list.Add(new JsonObject
            {
                ["id"] = "task:" + t.S("id"),
                ["employeeId"] = t.S("employeeId"),
                ["employeeName"] = t.S("employeeName"),
                ["department"] = t.S("department"),
                ["category"] = t["overdue"]?.GetValue<bool>() == true ? "Công việc quá hạn" : "Tiếp nhận & bàn giao",
                ["title"] = t.S("title"),
                ["date"] = t.S("dueDate"),
                ["recordId"] = t.S("id"),
                ["targetKind"] = "tasks"
            });
        }
    }
}
