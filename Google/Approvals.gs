/** Proposal decisions and linked HR changes are committed together by CloudCore. */
var Approvals = (function () {
  var Pending = 'Chờ duyệt', Approved = 'Đã duyệt', Rejected = 'Từ chối', Cancelled = 'Đã hủy';
  function s(row, key) { return row && row[key] != null ? String(row[key]).trim() : ''; }
  function sameUser(row, nameKey, idKey, ctx) { return s(row, idKey) ? row[idKey] === ctx.id : row[nameKey] === ctx.username; }
  function publicRow(record) { var row = clone(record); delete row.submissionHash; return row; }
  function visible(db, ctx) { return db.records('approvals').filter(function (row) { return ctx.role === 'admin' || ctx.role === 'hr' && sameUser(row, 'createdBy', 'createdById', ctx); }).sort(function (a, b) { return s(b, 'createdAt').localeCompare(s(a, 'createdAt')); }).map(publicRow); }
  function workflowExists(db, id) { return (db.audits || []).some(function (row) { return row.action === 'Workflow' && row.target === id; }); }
  function title(operation) { return { contract: 'Ký / cập nhật hợp đồng', transfer: 'Điều chuyển / bổ nhiệm', salary: 'Điều chỉnh lương', leave: 'Ghi nhận nghỉ việc', leaveRequest: 'Đề xuất nghỉ phép', overtimeRequest: 'Đăng ký tăng ca (OT)', advanceRequest: 'Đề nghị tạm ứng lương', discipline: 'Ghi nhận khen thưởng / kỷ luật' }[operation] || 'Đề xuất nhân sự'; }
  function canSubmit(ctx) { if (ctx.role !== 'admin' && ctx.role !== 'hr') fail('Bạn không có quyền gửi đề xuất.', 403); }

  function appendReminders(dashboard, db, ctx) {
    var pending = visible(db, ctx).filter(function (row) { return row.status === Pending; });
    if (!dashboard.tasks) dashboard.tasks = [];
    pending.forEach(function (row) {
      var employee = db.record(row.employeeId);
      dashboard.tasks.push({ id: 'approval:' + row.id, employeeId: row.employeeId, employeeName: row.employeeName, department: employee ? s(Workspace.employee(db, employee), 'department') : '', category: 'Đề xuất chờ duyệt', title: row.title, date: row.effectiveDate, recordId: row.id, targetKind: 'approvals' });
    }); dashboard.pendingApprovalCount = pending.length;
  }

  function submit(ctx, db, input) {
    canSubmit(ctx); var hash = Workspace.requestHash(input), requestId = s(input, 'requestId');
    if (!/^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(requestId)) fail('Thiếu mã yêu cầu hợp lệ.');
    var replay = db.records('approvals').find(function (row) { return row.requestId === requestId; });
    if (replay) { if (!sameUser(replay, 'createdBy', 'createdById', ctx) || replay.submissionHash !== hash) fail('Mã gửi đề xuất đã được dùng cho nội dung khác. Tải lại rồi tạo đề xuất mới.', 409); return publicRow(replay); }
    if (workflowExists(db, requestId)) fail('Mã yêu cầu này đã thực hiện nghiệp vụ. Không gửi lại thành đề xuất.', 409);
    var plan = Workspace.prepare(db, input), customTitle = s(input, 'title'); if (customTitle.length > 250) fail('Tiêu đề đề xuất tối đa 250 ký tự.');
    var beforeRecord = plan.records.find(function (record) { return record.body.id === s(plan.data, 'id'); });
    var row = { id: uid(), kind: 'approvals', version: 1, employeeId: plan.employeeId, employeeName: s(plan.employeeBefore, 'code') + ' — ' + s(plan.employeeBefore, 'name'), operation: plan.operation, title: customTitle || title(plan.operation), status: Pending,
      requestId: requestId, submissionHash: hash, createdBy: ctx.username, createdById: ctx.id, createdAt: nowIso(), updatedAt: nowIso(), reviewedBy: '', reviewedById: '', reviewedAt: '', comment: '', effectiveDate: plan.date,
      data: clone(plan.data), before: clone(plan.employeeBefore), recordBefore: beforeRecord && beforeRecord.before ? clone(beforeRecord.before) : null, expectedEmployeeVersion: input.expectedEmployeeVersion };
    db.put(row); db.audit(ctx.username, 'Gửi đề xuất', row.id, '', clone(row)); return publicRow(row);
  }

  function decide(ctx, db, id, input) {
    canSubmit(ctx); var decision = s(input, 'decision'), comment = s(input, 'comment');
    if (['approve', 'reject', 'cancel'].indexOf(decision) < 0) fail('Lựa chọn xử lý không hợp lệ.');
    if ((decision === 'approve' || decision === 'reject') && ctx.role !== 'admin') fail('Chỉ quản trị viên được phê duyệt hoặc từ chối đề xuất.', 403);
    if (comment.length > 4000) fail('Ý kiến xử lý tối đa 4.000 ký tự.');
    if ((decision === 'reject' || decision === 'cancel') && !comment) fail('Nhập lý do từ chối hoặc hủy để lưu lịch sử xử lý.');
    var stored = db.record(id); if (!stored || stored.kind !== 'approvals') fail('Không tìm thấy đề xuất.', 404);
    var row = clone(stored);
    if (ctx.role !== 'admin' && !sameUser(row, 'createdBy', 'createdById', ctx)) fail('Bạn chỉ được hủy đề xuất do mình gửi.', 403);
    var target = decision === 'approve' ? Approved : decision === 'reject' ? Rejected : Cancelled;
    if (row.status !== Pending) { if (row.status === target && sameUser(row, 'reviewedBy', 'reviewedById', ctx) && row.comment === comment) return publicRow(row); fail('Đề xuất đã được xử lý. Làm mới danh sách để xem kết quả.', 409); }
    if (s(row, 'version') !== s(input, 'version')) fail('Đề xuất vừa thay đổi. Làm mới và đối chiếu trước khi xử lý.', 409);
    var before = clone(row), plan = null;
    if (decision === 'approve') {
      if (workflowExists(db, row.requestId)) fail('Đã có nghiệp vụ mang mã yêu cầu này. Cần kiểm tra nhật ký trước khi xử lý.', 409);
      plan = Workspace.prepare(db, { operation: row.operation, requestId: row.requestId, employeeId: row.employeeId, expectedEmployeeVersion: row.expectedEmployeeVersion, data: clone(row.data) });
    }
    if (plan) row.result = Workspace.apply(db, plan, ctx.username);
    row.status = target; row.version = Number(row.version) + 1; row.reviewedBy = ctx.username; row.reviewedById = ctx.id; row.reviewedAt = nowIso(); row.updatedAt = row.reviewedAt; row.comment = comment;
    db.put(row); db.audit(ctx.username, decision === 'approve' ? 'Phê duyệt đề xuất' : decision === 'reject' ? 'Từ chối đề xuất' : 'Hủy đề xuất', row.id, before, clone(row));
    return publicRow(row);
  }

  function route(ctx, db, path, method, body) {
    if (path === 'approvals' && method === 'GET') { canSubmit(ctx); return visible(db, ctx); }
    if (path === 'approvals' && method === 'POST') return submit(ctx, db, body || {});
    var match = /^approvals\/([^/]+)\/decision$/.exec(path);
    if (match && method === 'POST') return decide(ctx, db, match[1], body || {});
    return undefined;
  }
  return { route: route, visible: visible, appendReminders: appendReminders, Pending: Pending, Approved: Approved, Rejected: Rejected, Cancelled: Cancelled };
})();
