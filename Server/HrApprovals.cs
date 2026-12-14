using System.Text.Json.Nodes;
using static BaoLai.Store;
using static BaoLai.HrWorkspace;

namespace BaoLai;

/// <summary>Immutable proposals; approval and all linked HR changes share a transaction.</summary>
public static class HrApprovals
{
    static string UserId(HttpContext ctx) => ((Dictionary<string, object>)ctx.Items["user"]!)["id"].ToString()!;

    static bool SameUser(JsonObject row, string nameKey, string idKey, string actor, string actorId) =>
        row.S(idKey) != "" ? row.S(idKey) == actorId : row.S(nameKey) == actor;

    public const string Pending = "Chờ duyệt", Approved = "Đã duyệt", Rejected = "Từ chối", Cancelled = "Đã hủy";

    public static void MapHrApprovals(this WebApplication app, Store db)
    {
        app.MapGet("/api/approvals", (HttpContext ctx) =>
        {
            if (Role(ctx) == "viewer") return Error("Bạn không có quyền truy cập đề xuất nhân sự.", 403);
            lock (db.Gate) return Results.Json(Visible(db, Role(ctx), Actor(ctx), UserId(ctx)));
        });
        app.MapPost("/api/approvals", (HttpContext ctx, JsonObject input) => Submit(ctx, input, db));
        app.MapPost("/api/approvals/{id}/decision", (HttpContext ctx, string id, JsonObject input) => Decide(ctx, id, input, db));
    }

    internal static List<JsonObject> Visible(Store db, string role, string actor, string actorId) =>
        db.Records("approvals")
            .Where(row => role == "admin" || (role == "hr" && SameUser(row, "createdBy", "createdById", actor, actorId)))
            .OrderByDescending(row => row.S("createdAt"))
            .Select(Public)
            .ToList();

    static JsonObject Public(JsonObject record)
    {
        var row = (JsonObject)record.DeepClone();
        row.Remove("submissionHash");
        return row;
    }

    internal static void AppendReminders(JsonObject dashboard, Store db, string role, string actor, string actorId, HrSnapshot? snapshot = null)
    {
        var pending = Visible(db, role, actor, actorId).Where(row => row.S("status") == Pending).ToList();
        var snap = snapshot ?? new HrSnapshot(db);

        foreach (var row in pending)
        {
            var employee = snap.FindById(row.S("employeeId"));
            dashboard["tasks"]!.AsArray().Add(new JsonObject
            {
                ["id"] = "approval:" + row.S("id"),
                ["employeeId"] = row.S("employeeId"),
                ["employeeName"] = row.S("employeeName"),
                ["department"] = employee == null ? "" : snap.DisplayRecord(employee).S("department"),
                ["category"] = "Đề xuất chờ duyệt",
                ["title"] = row.S("title"),
                ["date"] = row.S("effectiveDate"),
                ["recordId"] = row.S("id"),
                ["targetKind"] = "approvals"
            });
        }

        dashboard["pendingApprovalCount"] = pending.Count;
    }

    static string Title(string operation) => operation switch
    {
        "contract" => "Ký / cập nhật hợp đồng",
        "transfer" => "Điều chuyển / bổ nhiệm",
        "salary" => "Điều chỉnh lương",
        "leave" => "Ghi nhận nghỉ việc",
        "leaveRequest" => "Đề xuất nghỉ phép",
        "overtimeRequest" => "Đăng ký tăng ca (OT)",
        "advanceRequest" => "Đề nghị tạm ứng lương",
        "discipline" => "Ghi nhận khen thưởng / kỷ luật",
        _ => "Đề xuất nhân sự"
    };

    static IResult Submit(HttpContext ctx, JsonObject input, Store db)
    {
        if (Role(ctx) is not ("admin" or "hr")) return Error("Bạn không có quyền gửi đề xuất.", 403);

        try
        {
            lock (db.Gate)
            {
                var actor = Actor(ctx);
                var hash = RequestHash(input);
                var requestId = input.S("requestId");
                if (!Guid.TryParse(requestId, out _)) throw new WorkflowException("Thiếu mã yêu cầu hợp lệ.");

                var replay = db.Records("approvals").FirstOrDefault(row => row.S("requestId") == requestId);
                if (replay != null)
                {
                    if (!SameUser(replay, "createdBy", "createdById", actor, UserId(ctx)) || replay.S("submissionHash") != hash)
                        throw new WorkflowException("Mã gửi đề xuất đã được dùng cho nội dung khác. Tải lại rồi tạo đề xuất mới.", 409);
                    return Results.Json(Public(replay));
                }

                using var connection = db.Open();
                if (Query(connection, "SELECT id FROM audit WHERE action='Workflow' AND target=@id", ("id", requestId)).Count > 0)
                    throw new WorkflowException("Mã yêu cầu này đã thực hiện nghiệp vụ. Không gửi lại thành đề xuất.", 409);

                var plan = PrepareWorkflow(input, db);
                var title = input.S("title");
                if (title.Length > 250) throw new WorkflowException("Tiêu đề đề xuất tối đa 250 ký tự.");

                var now = DateTimeOffset.UtcNow.ToString("O");
                var row = new JsonObject
                {
                    ["id"] = Guid.NewGuid().ToString(),
                    ["kind"] = "approvals",
                    ["version"] = 1,
                    ["employeeId"] = plan.EmployeeId,
                    ["employeeName"] = plan.EmployeeBefore.S("code") + " — " + plan.EmployeeBefore.S("name"),
                    ["operation"] = plan.Operation,
                    ["title"] = title == "" ? Title(plan.Operation) : title,
                    ["status"] = Pending,
                    ["requestId"] = requestId,
                    ["submissionHash"] = hash,
                    ["createdBy"] = actor,
                    ["createdById"] = UserId(ctx),
                    ["createdAt"] = now,
                    ["updatedAt"] = now,
                    ["reviewedBy"] = "",
                    ["reviewedAt"] = "",
                    ["comment"] = "",
                    ["effectiveDate"] = plan.Date,
                    ["data"] = plan.Data.DeepClone(),
                    ["before"] = plan.EmployeeBefore.DeepClone(),
                    ["recordBefore"] = plan.Records.FirstOrDefault(p => p.Body.S("id") == plan.Data.S("id"))?.Before?.DeepClone(),
                    ["expectedEmployeeVersion"] = input["expectedEmployeeVersion"]?.DeepClone()
                };

                using var transaction = Begin(connection);
                Execute(connection, "INSERT INTO records VALUES(@id,'approvals',@employee,1,@body)",
                    ("id", row.S("id")), ("employee", plan.EmployeeId), ("body", row.ToJsonString()));
                Audit(connection, actor, "Gửi đề xuất", row.S("id"), "", row.ToJsonString());
                transaction.Commit();
                return Results.Json(Public(row));
            }
        }
        catch (WorkflowException ex) { return Error(ex.Message, ex.Status); }
        catch (ArgumentException ex) { return Error(ex.Message); }
    }

    static IResult Decide(HttpContext ctx, string id, JsonObject input, Store db)
    {
        var role = Role(ctx);
        var actor = Actor(ctx);
        if (role is not ("admin" or "hr")) return Error("Bạn không có quyền xử lý đề xuất.", 403);

        var decision = input.S("decision");
        if (decision is not ("approve" or "reject" or "cancel")) return Error("Lựa chọn xử lý không hợp lệ.");
        if (decision is "approve" or "reject" && role != "admin")
            return Error("Chỉ quản trị viên được phê duyệt hoặc từ chối đề xuất.", 403);

        var comment = input.S("comment");
        if (comment.Length > 4000) return Error("Ý kiến xử lý tối đa 4.000 ký tự.");
        if (decision is "reject" or "cancel" && comment == "")
            return Error("Nhập lý do từ chối hoặc hủy để lưu lịch sử xử lý.");

        try
        {
            lock (db.Gate)
            {
                var row = db.Record(id);
                if (row?.S("kind") != "approvals") return Results.NotFound();
                if (role != "admin" && !SameUser(row, "createdBy", "createdById", actor, UserId(ctx)))
                    return Error("Bạn chỉ được hủy đề xuất do mình gửi.", 403);

                var target = decision == "approve" ? Approved : decision == "reject" ? Rejected : Cancelled;
                if (row.S("status") != Pending)
                {
                    // A lost HTTP response may be safely retried without applying the HR changes again.
                    if (row.S("status") == target && SameUser(row, "reviewedBy", "reviewedById", actor, UserId(ctx)) && row.S("comment") == comment)
                        return Results.Json(Public(row));
                    throw new WorkflowException("Đề xuất đã được xử lý. Làm mới danh sách để xem kết quả.", 409);
                }

                if (row.S("version") != input.S("version"))
                    throw new WorkflowException("Đề xuất vừa thay đổi. Làm mới và đối chiếu trước khi xử lý.", 409);

                var before = row.ToJsonString();
                var previousVersion = int.Parse(row.S("version"));
                using var connection = db.Open();
                WorkflowPlan? plan = null;

                if (decision == "approve")
                {
                    if (Query(connection, "SELECT id FROM audit WHERE action='Workflow' AND target=@id", ("id", row.S("requestId"))).Count > 0)
                        throw new WorkflowException("Đã có nghiệp vụ mang mã yêu cầu này. Cần kiểm tra nhật ký trước khi xử lý.", 409);

                    var workflow = new JsonObject
                    {
                        ["operation"] = row["operation"]!.DeepClone(),
                        ["requestId"] = row["requestId"]!.DeepClone(),
                        ["employeeId"] = row["employeeId"]!.DeepClone(),
                        ["expectedEmployeeVersion"] = row["expectedEmployeeVersion"]!.DeepClone(),
                        ["data"] = row["data"]!.DeepClone()
                    };
                    plan = PrepareWorkflow(workflow, db);
                }

                using var transaction = Begin(connection);
                if (plan != null) row["result"] = ApplyPreparedWorkflow(connection, db, plan, actor);

                row["status"] = target;
                row["version"] = previousVersion + 1;
                row["reviewedBy"] = actor;
                row["reviewedById"] = UserId(ctx);
                row["reviewedAt"] = DateTimeOffset.UtcNow.ToString("O");
                row["updatedAt"] = row["reviewedAt"]!.DeepClone();
                row["comment"] = comment;

                if (Execute(connection,
                    "UPDATE records SET version=@version,body=@body WHERE id=@id AND kind='approvals' AND version=@previous",
                    ("version", previousVersion + 1),
                    ("body", row.ToJsonString()),
                    ("id", id),
                    ("previous", previousVersion)) != 1)
                {
                    throw new WorkflowException("Đề xuất vừa được người khác xử lý. Làm mới danh sách.", 409);
                }

                Audit(connection, actor,
                    decision == "approve" ? "Phê duyệt đề xuất" : decision == "reject" ? "Từ chối đề xuất" : "Hủy đề xuất",
                    id, before, row.ToJsonString());
                transaction.Commit();
                return Results.Json(Public(row));
            }
        }
        catch (WorkflowException ex) { return Error(ex.Message, ex.Status); }
        catch (ArgumentException ex) { return Error(ex.Message); }
    }
}
