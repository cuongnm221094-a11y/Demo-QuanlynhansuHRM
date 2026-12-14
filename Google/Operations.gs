/** Organization and linked onboarding/offboarding work. CloudCore owns the lock and commit. */
var Operations = (function () {
  function s(row, key) { return row && row[key] != null ? String(row[key]).trim() : ''; }
  function same(a, b) { return String(a || '').toLocaleLowerCase('vi') === String(b || '').toLocaleLowerCase('vi'); }
  function active(row) { return row.active !== false && row.active !== 'false' && row.active !== 0 && row.active !== '0'; }
  function list(db, kind) { return db.records(kind).map(clone); }
  function employees(db) { return list(db, 'employees').map(function (e) { return Workspace.employee(db, e); }); }
  function strings(values) { var seen = Object.create(null); return values.filter(function (v) { var key = String(v).toLocaleLowerCase('vi'); if (!v || seen[key]) return false; seen[key] = true; return true; }).sort(); }
  function dateValid(value) { if (!/^\d{4}-\d{2}-\d{2}$/.test(value) || value.slice(0, 4) === '0000') return false; var d = new Date(value + 'T00:00:00Z'); return !isNaN(d.getTime()) && d.toISOString().slice(0, 10) === value; }
  function canWrite(ctx) { if (ctx.role !== 'admin' && ctx.role !== 'hr') fail('Không có quyền cập nhật công việc.', 403); }
  function userActive(user) { return user.active === true || user.active === 1 || user.active === '1'; }
  function write(db, actor, action, row, before) { db.put(row); db.audit(actor, action, row.id, before || '', clone(row)); return clone(row); }

  function assignmentUsed(db, section, item) {
    var key = section === 'departments' ? 'department' : 'position';
    return ['employees', 'statuses', 'contracts'].some(function (kind) { return list(db, kind).some(function (row) { return s(row, key + 'Id') === item.id || same(s(row, key), item.name); }); }) ||
      list(db, 'approvals').some(function (row) { return row.data && (s(row.data, key + 'Id') === item.id || same(s(row.data, key), item.name)); });
  }

  function organization(db) {
    var current = employees(db), departments = list(db, 'org_departments'), positions = list(db, 'org_positions');
    var deptCounts = Object.create(null), knownDepts = Object.create(null), knownPositions = Object.create(null);
    departments.forEach(function (d) { knownDepts[String(d.name || '').toLocaleLowerCase('vi')] = true; });
    positions.forEach(function (p) { knownPositions[String(p.name || '').toLocaleLowerCase('vi')] = true; });
    current.forEach(function (e) {
      if (e.status !== 'Đã nghỉ' && e.department) {
        var key = String(e.department).toLocaleLowerCase('vi');
        deptCounts[key] = (deptCounts[key] || 0) + 1;
      }
    });
    departments.forEach(function (d) { d.employeeCount = deptCounts[String(d.name || '').toLocaleLowerCase('vi')] || 0; });
    return {
      departments: departments,
      positions: positions,
      legacyDepartments: strings(current.map(function (e) { return s(e, 'department'); }).filter(function (name) { return name && !knownDepts[String(name).toLocaleLowerCase('vi')]; })),
      legacyPositions: strings(current.map(function (e) { return s(e, 'position'); }).filter(function (name) { return name && !knownPositions[String(name).toLocaleLowerCase('vi')]; }))
    };
  }

  function adopt(db, actor) {
    var current = employees(db), count = 0;
    [['departments', 'department', 'PB'], ['positions', 'position', 'CD']].forEach(function (mapping) {
      var existing = list(db, 'org_' + mapping[0]);
      strings(current.map(function (e) { return s(e, mapping[1]); })).forEach(function (name) {
        if (existing.some(function (row) { return same(row.name, name); })) return;
        var row = { id: uid(), kind: 'org_' + mapping[0], employeeId: '', version: 1, code: mapping[2] + '-' + uid().replace(/-/g, '').slice(0, 8).toUpperCase(), name: name, active: true, updatedAt: nowIso() };
        row[mapping[0] === 'departments' ? 'parentId' : 'departmentId'] = '';
        write(db, actor, 'Chuẩn hóa danh mục', row); existing.push(row); count++;
      });
    });
    return { count: count };
  }

  function saveOrganization(ctx, db, section, input) {
    if (ctx.role !== 'admin') fail('Chỉ quản trị viên quản lý danh mục.', 403);
    if (section === 'adopt') return adopt(db, ctx.username);
    if (section !== 'departments' && section !== 'positions') fail('Danh mục không hợp lệ.');
    var kind = 'org_' + section, all = list(db, kind), id = s(input, 'id'), old = id ? db.record(id) : null;
    if (id && (!old || old.kind !== kind)) fail('Không tìm thấy danh mục.', 404);
    if (old && s(old, 'version') !== s(input, 'version')) fail('Danh mục đã thay đổi. Tải lại trước khi sửa.', 409);
    var name = s(input, 'name'), code = s(input, 'code');
    if (!name || !code) fail('Cần mã và tên danh mục.');
    if (name.length > 160 || code.length > 40) fail('Mã tối đa 40 ký tự, tên tối đa 160 ký tự.');
    if (all.some(function (row) { return row.id !== id && (same(row.code, code) || same(row.name, name)); })) fail('Mã hoặc tên danh mục đã tồn tại.', 409);
    var enabled = true;
    if (input.active != null) { if (s(input, 'active').toLowerCase() !== 'true' && s(input, 'active').toLowerCase() !== 'false') fail('Trạng thái danh mục không hợp lệ.'); enabled = s(input, 'active').toLowerCase() === 'true'; }
    if (old && old.name !== name && assignmentUsed(db, section, old)) fail('Danh mục đã dùng trong hồ sơ/lịch sử. Giữ tên để bảo toàn liên kết; có thể ngừng sử dụng và tạo danh mục mới.', 409);
    var parentKey = section === 'departments' ? 'parentId' : 'departmentId', parent = s(input, parentKey), departments = list(db, 'org_departments');
    if (parent && !departments.some(function (d) { return d.id === parent; })) fail('Đơn vị cấp trên/phòng ban không tồn tại.');
    if (enabled && parent && !departments.some(function (d) { return d.id === parent && active(d); })) fail('Không gắn danh mục đang dùng vào đơn vị đã ngừng sử dụng.');
    if (section === 'departments') {
      var seen = {}, ancestor = parent; if (id) seen[id] = true;
      while (ancestor) { if (seen[ancestor]) fail('Cơ cấu tổ chức không được tạo vòng lặp.'); seen[ancestor] = true; var next = departments.find(function (d) { return d.id === ancestor; }); ancestor = s(next, 'parentId'); }
      if (!enabled && (departments.some(function (d) { return d.parentId === id && active(d); }) || list(db, 'org_positions').some(function (p) { return p.departmentId === id && active(p); }))) fail('Ngừng sử dụng các đơn vị con và chức danh trước.');
    } else if (old && s(old, 'departmentId') !== parent && assignmentUsed(db, section, old)) fail('Chức danh đã sử dụng không thể chuyển phòng ban. Tạo chức danh mới để giữ lịch sử.', 409);
    var row = { id: old ? old.id : uid(), kind: kind, employeeId: '', code: code, name: name, active: enabled, version: Number(old ? old.version : 0) + 1, updatedAt: nowIso() }; row[parentKey] = parent;
    return write(db, ctx.username, 'Danh mục ' + section, row, old);
  }

  function createAssignmentContext(db) {
    var departments = db.records('org_departments'), positions = db.records('org_positions');
    var deptByName = Object.create(null), posByName = Object.create(null);
    departments.forEach(function (d) { var k = String(d.name || '').toLocaleLowerCase('vi'); if (k && !deptByName[k]) deptByName[k] = d; });
    positions.forEach(function (p) { var k = String(p.name || '').toLocaleLowerCase('vi'); if (k && !posByName[k]) posByName[k] = p; });
    var legacy = { department: null, position: null };
    function hasLegacy(key, name) {
      if (!legacy[key]) {
        var set = Object.create(null);
        ['employees', 'statuses', 'contracts'].forEach(function (kind) {
          db.records(kind).forEach(function (row) {
            var v = s(row, key); if (v) set[v.toLocaleLowerCase('vi')] = true;
          });
        });
        legacy[key] = set;
      }
      return !!legacy[key][String(name || '').toLocaleLowerCase('vi')];
    }
    return { departments: departments, positions: positions, deptByName: deptByName, posByName: posByName, hasLegacy: hasLegacy };
  }

  function validateAssignment(value, db, baseline, context) {
    var ctx = context || createAssignmentContext(db);
    var department = s(value, 'department'), departmentId = '';
    var pairs = [['department', ctx.departments, ctx.deptByName], ['position', ctx.positions, ctx.posByName]];
    for (var i = 0; i < pairs.length; i++) {
      var key = pairs[i][0], catalog = pairs[i][1], byName = pairs[i][2], name = s(value, key);
      if (!name) { delete value[key + 'Id']; continue; }
      var found = byName[name.toLocaleLowerCase('vi')], specified = s(value, key + 'Id');
      if (specified && (!found || found.id !== specified)) return 'Mã liên kết ' + (key === 'department' ? 'phòng ban' : 'chức danh') + ' không khớp tên đã chọn.';
      if (found) {
        var unchanged = baseline && same(s(baseline, key), name);
        if (!active(found) && !unchanged) return 'Danh mục ' + name + ' đã ngừng sử dụng.';
        if (key === 'position' && s(found, 'departmentId')) {
          var effectiveDepartment = department || s(baseline, 'department'), target = ctx.deptByName[effectiveDepartment.toLocaleLowerCase('vi')];
          if (!target || target.id !== found.departmentId) return 'Chức danh đã chọn không thuộc phòng ban này.';
        }
        value[key] = found.name; value[key + 'Id'] = found.id; if (key === 'department') departmentId = found.id;
      } else {
        delete value[key + 'Id'];
        if (catalog.length && !ctx.hasLegacy(key, name)) return 'Tên ' + (key === 'department' ? 'phòng ban' : 'chức danh') + ' chưa có trong danh mục. Quản trị viên cần khai báo trước.';
      }
    }
    if (department && !s(value, 'position') && baseline) {
      var current = ctx.posByName[s(baseline, 'position').toLocaleLowerCase('vi')];
      if (current && s(current, 'departmentId') && current.departmentId !== departmentId) return 'Chọn chức danh phù hợp với phòng ban mới.';
    }
    return null;
  }

  function tasks(db, employeeId) {
    var employeeMap = {}, users = {}; employees(db).forEach(function (e) { employeeMap[e.id] = e; }); (db.users || []).forEach(function (u) { users[u.id] = u.username; });
    return list(db, 'tasks').filter(function (t) { return !employeeId || t.employeeId === employeeId; }).map(function (t) {
      var e = employeeMap[t.employeeId]; if (e) { t.employeeName = s(e, 'code') + ' — ' + s(e, 'name'); t.department = s(e, 'department'); }
      t.assignee = users[t.assigneeId] || ''; t.overdue = t.status !== 'Hoàn tất' && t.status !== 'Đã hủy' && dateValid(s(t, 'dueDate')) && t.dueDate < today(); return t;
    }).sort(function (a, b) { var ac = a.status === 'Hoàn tất' || a.status === 'Đã hủy', bc = b.status === 'Hoàn tất' || b.status === 'Đã hủy'; return Number(ac) - Number(bc) || s(a, 'dueDate').localeCompare(s(b, 'dueDate')); });
  }

  function saveTask(ctx, db, input) {
    canWrite(ctx); var id = s(input, 'id'), old = id ? db.record(id) : null;
    if (id && (!old || old.kind !== 'tasks')) fail('Không tìm thấy công việc.', 404);
    if (old && s(old, 'version') !== s(input, 'version')) fail('Công việc đã được người khác cập nhật. Tải lại để đối chiếu.', 409);
    var employeeId = s(input, 'employeeId'), employee = db.record(employeeId);
    if (!employee || employee.kind !== 'employees') fail('Chọn nhân viên hợp lệ.');
    if (old && old.employeeId !== employeeId) fail('Không chuyển công việc sang nhân viên khác.');
    var title = s(input, 'title'), status = s(input, 'status');
    if (!title || title.length > 300) fail('Tên công việc bắt buộc, tối đa 300 ký tự.');
    if (['Chưa làm', 'Đang làm', 'Hoàn tất', 'Đã hủy'].indexOf(status) < 0) fail('Trạng thái công việc không hợp lệ.');
    var due = s(input, 'dueDate'), assignee = s(input, 'assigneeId');
    if (due && !dateValid(due)) fail('Ngày đến hạn không hợp lệ.');
    if (assignee && !(db.users || []).some(function (u) { return u.id === assignee && userActive(u) && (u.role === 'admin' || u.role === 'hr'); }) && assignee !== s(old, 'assigneeId')) fail('Người phụ trách phải là tài khoản nhân sự/quản trị đang hoạt động.');
    var type = old ? s(old, 'type') : s(input, 'type'); if (!type) type = 'general';
    if (['general', 'onboarding', 'offboarding'].indexOf(type) < 0) fail('Nhóm công việc không hợp lệ.');
    var linked = old ? s(old, 'linkedRecordId') : s(input, 'linkedRecordId');
    if (linked) { var source = db.record(linked); if (!source || source.employeeId !== employeeId || ['contracts', 'statuses', 'discipline', 'salary'].indexOf(source.kind) < 0) fail('Nghiệp vụ liên kết không thuộc nhân viên này.'); }
    var row = old ? clone(old) : { id: uid(), kind: 'tasks', employeeId: employeeId, createdBy: ctx.username, createdAt: nowIso() };
    row.title = title; row.status = status; row.dueDate = due; row.assigneeId = assignee; row.notes = s(input, 'notes'); row.type = type; row.linkedRecordId = linked; row.version = Number(old ? old.version : 0) + 1; row.updatedAt = nowIso();
    row.completedAt = status === 'Hoàn tất' ? (old && old.status === 'Hoàn tất' ? s(old, 'completedAt') : nowIso()) : '';
    return write(db, ctx.username, 'Cập nhật công việc', row, old);
  }

  function createChecklist(db, employeeId, type, date, sourceId, actor) {
    var key = employeeId + '|' + type + '|' + (sourceId || 'manual');
    if (list(db, 'tasks').some(function (t) { return t.templateKey === key || !sourceId && t.employeeId === employeeId && t.type === type; })) return 0;
    var titles = type === 'onboarding' ? ['Kiểm tra và bổ sung hồ sơ nhân sự', 'Lưu bản hợp đồng đã ký', 'Bàn giao công cụ và tài khoản làm việc', 'Xác nhận tiếp nhận tại phòng ban'] : ['Xác nhận quyết định và ngày nghỉ việc', 'Bàn giao công việc, tài liệu', 'Thu hồi công cụ và quyền truy cập', 'Đối chiếu các khoản thanh toán và hoàn tất hồ sơ'];
    titles.forEach(function (title) {
      var row = { id: uid(), kind: 'tasks', employeeId: employeeId, version: 1, type: type, templateKey: key, title: title, status: 'Chưa làm', dueDate: date, assigneeId: '', notes: 'Ngày mục tiêu được gợi ý theo nghiệp vụ. Điều chỉnh theo kế hoạch thực tế.', linkedRecordId: sourceId, createdBy: actor, createdAt: nowIso(), updatedAt: nowIso() };
      write(db, actor, 'Tạo công việc liên kết', row);
    }); return titles.length;
  }

  function addWorkflowTasks(db, employeeId, operation, date, sourceId, actor) {
    if (operation !== 'contract' && operation !== 'leave') return;
    var type = operation === 'leave' ? 'offboarding' : 'onboarding', existing = list(db, 'tasks').filter(function (t) { return t.employeeId === employeeId && t.type === type; });
    var manual = existing.filter(function (t) { return t.templateKey === employeeId + '|' + type + '|manual' && !s(t, 'linkedRecordId'); });
    if (manual.length) { manual.forEach(function (task) { var before = clone(task); task.linkedRecordId = sourceId; task.templateKey = employeeId + '|' + type + '|' + sourceId; task.version = Number(task.version) + 1; task.updatedAt = nowIso(); write(db, actor, 'Gắn công việc với nghiệp vụ', task, before); }); return; }
    if (type === 'onboarding' && existing.length) return;
    createChecklist(db, employeeId, type, date, sourceId, actor);
  }

  function appendReminders(dashboard, db) {
    var open = tasks(db).filter(function (t) { return t.status !== 'Hoàn tất' && t.status !== 'Đã hủy'; }), nextWeek = new Date(today() + 'T00:00:00Z'); nextWeek.setUTCDate(nextWeek.getUTCDate() + 7); var limit = nextWeek.toISOString().slice(0, 10);
    dashboard.openTaskCount = open.length; if (!dashboard.tasks) dashboard.tasks = [];
    open.filter(function (t) { return dateValid(s(t, 'dueDate')) && t.dueDate <= limit; }).forEach(function (t) {
      dashboard.tasks.push({ id: 'task:' + t.id, employeeId: t.employeeId, employeeName: t.employeeName, department: t.department, category: t.overdue ? 'Công việc quá hạn' : 'Tiếp nhận & bàn giao', title: t.title, date: t.dueDate, recordId: t.id, targetKind: 'tasks' });
    });
  }

  function route(ctx, db, path, method, input) {
    input = input || {}; var queryAt = path.indexOf('?'), query = queryAt < 0 ? '' : path.slice(queryAt + 1); path = queryAt < 0 ? path : path.slice(0, queryAt);
    if (path === 'organization' && method === 'GET') return organization(db);
    if (path.indexOf('organization/') === 0 && method === 'POST') return saveOrganization(ctx, db, path.slice(13), input);
    if (path === 'task-assignees' && method === 'GET') { canWrite(ctx); return (db.users || []).filter(function (u) { return userActive(u) && (u.role === 'admin' || u.role === 'hr'); }).map(function (u) { return { id: u.id, username: u.username }; }).sort(function (a, b) { return a.username.localeCompare(b.username); }); }
    if (path === 'tasks' && method === 'GET') { canWrite(ctx); var match = /(?:^|&)employeeId=([^&]*)/.exec(query); return tasks(db, match ? decodeURIComponent(match[1]) : null); }
    if (path === 'tasks' && method === 'POST') return saveTask(ctx, db, input);
    if (path === 'tasks/template' && method === 'POST') {
      canWrite(ctx); var type = s(input, 'type'); if (type !== 'onboarding' && type !== 'offboarding') fail('Mẫu công việc không hợp lệ.');
      var emp = db.record(s(input, 'employeeId')); if (!emp || emp.kind !== 'employees') fail('Nhân viên không tồn tại.');
      var date = s(input, 'dueDate') || today(); if (!dateValid(date)) fail('Ngày mục tiêu không hợp lệ.');
      return { count: createChecklist(db, emp.id, type, date, '', ctx.username) };
    }
    return undefined;
  }
  return { route: route, organization: organization, createAssignmentContext: createAssignmentContext, validateAssignment: validateAssignment, tasks: tasks, addWorkflowTasks: addWorkflowTasks, appendReminders: appendReminders, appendTaskReminders: appendReminders };
})();
