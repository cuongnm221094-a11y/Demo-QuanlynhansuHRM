/** Organization, onboarding/offboarding, candidate conversion, monthly attendance/OT, Employee-Core payroll (2026 VN PIT/BHXH/KPI/Advances), and annual PIT settlement. */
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
  function ruleNum(rules, key, fallback) { var v = rules && rules[key] != null ? Number(rules[key]) : NaN; return Number.isFinite(v) ? v : fallback; }

  function assignmentUsed(db, section, item) {
    var key = section === 'departments' ? 'department' : 'position';
    return ['employees', 'statuses', 'contracts'].some(function (kind) { return list(db, kind).some(function (row) { return s(row, key + 'Id') === item.id || same(s(row, key), item.name); }); }) ||
      list(db, 'approvals').some(function (row) { return row.data && (s(row.data, key + 'Id') === item.id || same(s(row.data, key), item.name)); });
  }

  function organization(db) {
    var current = employees(db), departments = list(db, 'org_departments'), positions = list(db, 'org_positions');
    var deptCounts = Object.create(null), knownDepts = Object.create(null), knownPositions = Object.create(null), empMap = Object.create(null);
    departments.forEach(function (d) { knownDepts[String(d.name || '').toLocaleLowerCase('vi')] = true; });
    positions.forEach(function (p) { knownPositions[String(p.name || '').toLocaleLowerCase('vi')] = true; });
    var activeEmps = [];
    current.forEach(function (e) {
      empMap[e.id] = e;
      if (e.status !== 'Đã nghỉ') {
        activeEmps.push(e);
        if (e.department) {
          var key = String(e.department).toLocaleLowerCase('vi');
          deptCounts[key] = (deptCounts[key] || 0) + 1;
        }
      }
    });
    departments.forEach(function (d) {
      d.employeeCount = deptCounts[String(d.name || '').toLocaleLowerCase('vi')] || 0;
      var mgr = empMap[s(d, 'managerId')];
      d.managerName = mgr ? s(mgr, 'code') + ' — ' + s(mgr, 'name') : '';
    });
    var orgEmployees = activeEmps.sort(function (a, b) { return s(a, 'department').localeCompare(s(b, 'department')) || s(a, 'name').localeCompare(s(b, 'name')); }).map(function (e) {
      return { id: e.id, code: s(e, 'code'), name: s(e, 'name'), department: s(e, 'department'), position: s(e, 'position'), status: s(e, 'status'), managerId: s(e, 'managerId') };
    });
    return {
      departments: departments,
      positions: positions,
      employees: orgEmployees,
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
    var managerId = section === 'departments' ? s(input, 'managerId') : '';
    if (managerId && s(db.record(managerId), 'kind') !== 'employees') fail('Trưởng bộ phận không tồn tại trong hồ sơ nhân sự.');
    if (section === 'departments') {
      var seen = {}, ancestor = parent; if (id) seen[id] = true;
      while (ancestor) { if (seen[ancestor]) fail('Cơ cấu tổ chức không được tạo vòng lặp.'); seen[ancestor] = true; var next = departments.find(function (d) { return d.id === ancestor; }); ancestor = s(next, 'parentId'); }
      if (!enabled && (departments.some(function (d) { return d.parentId === id && active(d); }) || list(db, 'org_positions').some(function (p) { return p.departmentId === id && active(p); }))) fail('Ngừng sử dụng các đơn vị con và chức danh trước.');
    } else if (old && s(old, 'departmentId') !== parent && assignmentUsed(db, section, old)) fail('Chức danh đã sử dụng không thể chuyển phòng ban. Tạo chức danh mới để giữ lịch sử.', 409);
    var row = { id: old ? old.id : uid(), kind: kind, employeeId: '', code: code, name: name, active: enabled, version: Number(old ? old.version : 0) + 1, updatedAt: nowIso() };
    row[parentKey] = parent;
    if (section === 'departments') row.managerId = managerId;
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
    if (type === 'offboarding') {
      db.records('assets').filter(function (a) { return s(a, 'employeeId') === employeeId && (!s(a, 'status') || s(a, 'status') === 'Đang sử dụng'); }).forEach(function (asset) {
        var assetRow = { id: uid(), kind: 'tasks', employeeId: employeeId, version: 1, type: 'offboarding', templateKey: employeeId + '|asset|' + asset.id + '|' + sourceId, title: 'Thu hồi tài sản: ' + s(asset, 'assetCode') + ' — ' + s(asset, 'assetName'), status: 'Chưa làm', dueDate: date, assigneeId: '', notes: 'Tự động tạo từ danh mục tài sản đang cấp phát cho nhân sự nghỉ việc.', linkedRecordId: sourceId, createdBy: actor, createdAt: nowIso(), updatedAt: nowIso() };
        write(db, actor, 'Tạo công việc thu hồi tài sản', assetRow);
      });
    }
  }

  function appendReminders(dashboard, db) {
    var open = tasks(db).filter(function (t) { return t.status !== 'Hoàn tất' && t.status !== 'Đã hủy'; }), nextWeek = new Date(today() + 'T00:00:00Z'); nextWeek.setUTCDate(nextWeek.getUTCDate() + 7); var limit = nextWeek.toISOString().slice(0, 10);
    dashboard.openTaskCount = open.length; if (!dashboard.tasks) dashboard.tasks = [];
    open.filter(function (t) { return dateValid(s(t, 'dueDate')) && t.dueDate <= limit; }).forEach(function (t) {
      dashboard.tasks.push({ id: 'task:' + t.id, employeeId: t.employeeId, employeeName: t.employeeName, department: t.department, category: t.overdue ? 'Công việc quá hạn' : 'Tiếp nhận & bàn giao', title: t.title, date: t.dueDate, recordId: t.id, targetKind: 'tasks' });
    });
  }

  function convertCandidate(ctx, db, id, input) {
    canWrite(ctx);
    var candidate = db.record(id);
    if (!candidate || candidate.kind !== 'candidates') fail('Không tìm thấy hồ sơ ứng viên.', 404);
    if (s(candidate, 'convertedEmployeeId')) fail('Ứng viên này đã được tiếp nhận thành nhân viên.', 409);
    var code = s(input, 'code'), joinDate = s(input, 'joinDate') || today(), status = s(input, 'status') || 'Thử việc';
    if (!code) fail('Cần nhập mã nhân viên cho hồ sơ mới.');
    var employeeId = uid(), now = nowIso();
    var emp = {
      id: employeeId, kind: 'employees', version: 1, updatedAt: now, code: code, name: s(candidate, 'fullName'),
      gender: s(candidate, 'gender'), birthDate: s(candidate, 'birthDate'), phone: s(candidate, 'phone'),
      personalEmail: s(candidate, 'email'), department: s(input, 'department') || s(candidate, 'department'),
      position: s(input, 'position') || s(candidate, 'position'), source: s(candidate, 'source'),
      joinDate: joinDate, status: status,
      notes: s(candidate, 'notes') ? 'Tiếp nhận từ tuyển dụng. ' + s(candidate, 'notes') : 'Tiếp nhận từ tuyển dụng.'
    };
    if (status === 'Thử việc' && Domain.date(joinDate)) {
      var probDays = Number(db.rules().probationDays || 60);
      emp.probationStart = joinDate;
      emp.probationEnd = Domain.dateAdd(joinDate, probDays);
    }
    var err = validateAssignment(emp, db, null); if (err) fail(err);
    err = Domain.validate('employees', emp, db, employeeId); if (err) fail(err);
    var initialOffer = Domain.num(input, 'offerSalary') > 0 ? Domain.num(input, 'offerSalary') : Domain.num(candidate, 'offerSalary');
    var initialSalary = (initialOffer > 0 && Domain.date(joinDate)) ? {
      id: uid(), kind: 'salary', employeeId: employeeId, version: 1, updatedAt: now, effectiveDate: joinDate,
      currentSalary: String(initialOffer), baseSalary: String(initialOffer), kpi: '0', allowance: '0',
      notes: 'Mức lương khởi điểm theo Thư mời nhận việc.'
    } : null;
    var updated = clone(candidate);
    updated.stage = 'Đã nhận việc'; updated.convertedEmployeeId = employeeId; updated.convertedEmployeeCode = code;
    updated.version = Number(candidate.version || 0) + 1; updated.updatedAt = now;
    db.put(emp);
    if (initialSalary) db.put(initialSalary);
    db.put(updated);
    db.audit(ctx.username, 'Tiếp nhận ứng viên thành nhân viên', employeeId, candidate, emp);
    createChecklist(db, employeeId, 'onboarding', joinDate, '', ctx.username);
    return { employee: Workspace.employee(db, emp), candidate: updated };
  }

  function employeeActiveInPeriod(db, e, monthStart, monthEnd) {
    if (Domain.d(e, 'joinDate') && e.joinDate > monthEnd) return false;
    if (s(e, 'status') === 'Đã nghỉ') {
      var leftEvent = db.records('statuses').filter(function (st) { return s(st, 'employeeId') === e.id && s(st, 'status') === 'Đã nghỉ'; }).sort(function (a, b) { return s(b, 'effectiveDate').localeCompare(s(a, 'effectiveDate')); })[0];
      if (leftEvent && Domain.d(leftEvent, 'effectiveDate') && leftEvent.effectiveDate < monthStart) return false;
    }
    return true;
  }

  function approvedLeavesInPeriod(db, empId, monthStart, monthEnd) {
    var paid = 0, unpaid = 0;
    db.records('leaves').filter(function (lv) { return s(lv, 'employeeId') === empId; }).forEach(function (lv) {
      var disp = Domain.display(lv, db);
      if (s(disp, 'status') !== 'Đã duyệt') return;
      var ls = Domain.d(disp, 'startDate'), le = Domain.d(disp, 'endDate');
      if (!ls || !le || le < monthStart || ls > monthEnd) return;
      var oStart = ls < monthStart ? monthStart : ls, oEnd = le > monthEnd ? monthEnd : le;
      var oDays = (oStart === ls && oEnd === le && Domain.num(disp, 'days') > 0) ? Domain.num(disp, 'days') : Domain.countWorkingDays(oStart, oEnd);
      if (s(disp, 'paid') === 'Không' || s(disp, 'leaveType') === 'Nghỉ không lương') unpaid += oDays;
      else paid += oDays;
    });
    return { paid: paid, unpaid: unpaid };
  }

  function approvedOvertimeInPeriod(db, empId, monthStart, monthEnd) {
    var weekday = 0, weekend = 0, holiday = 0;
    db.records('overtime').filter(function (ot) { return s(ot, 'employeeId') === empId; }).forEach(function (ot) {
      var disp = Domain.display(ot, db);
      if (s(disp, 'status') !== 'Đã duyệt') return;
      var wd = Domain.d(disp, 'workDate');
      if (!wd || wd < monthStart || wd > monthEnd) return;
      var hrs = Domain.num(disp, 'hours'); if (hrs <= 0) return;
      var mult = Domain.overtimeMultiplier(s(disp, 'otType'));
      if (mult >= 3) holiday += hrs;
      else if (mult >= 2) weekend += hrs;
      else weekday += hrs;
    });
    return { weekday: weekday, weekend: weekend, holiday: holiday };
  }

  function listAttendance(ctx, db, period) {
    if (ctx.role === 'viewer') fail('Tài khoản chỉ xem không có quyền truy cập bảng chấm công.', 403);
    var rows = list(db, 'attendance').filter(function (r) { return !period || s(r, 'period') === period; }).map(function (r) { return Domain.display(r, db); });
    rows.forEach(function (r) {
      var emp = db.record(s(r, 'employeeId'));
      if (emp) { r.employeeCode = s(emp, 'code'); r.employeeName = s(emp, 'code') + ' — ' + s(emp, 'name'); r.department = s(emp, 'department'); r.position = s(emp, 'position'); }
    });
    return rows.sort(function (a, b) { return s(a, 'employeeCode').localeCompare(s(b, 'employeeCode')); });
  }

  function generateAttendance(ctx, db, input) {
    canWrite(ctx);
    var period = s(input, 'period');
    if (!Domain.date(period + '-01')) fail('Kỳ chấm công cần có dạng yyyy-MM (ví dụ 2026-12).');
    var year = Number(period.slice(0, 4)), month = Number(period.slice(5, 7));
    var lastDay = new Date(Date.UTC(year, month, 0)).getUTCDate();
    var monthStart = period + '-01', monthEnd = period + '-' + String(lastDay).padStart(2, '0');
    var rules = db.rules();
    var standardDays = Number(input.standardDays);
    if (!Number.isFinite(standardDays) || standardDays <= 0 || standardDays > 31) standardDays = ruleNum(rules, 'standardWorkDays', 26);
    var defaultShift = s(input, 'shiftName') || 'Hành chính (8h)';
    var overrides = (input.attendance && typeof input.attendance === 'object') ? input.attendance : {};

    var existingByEmp = Object.create(null);
    db.records('attendance').filter(function (a) { return s(a, 'period') === period; }).forEach(function (a) { existingByEmp[s(a, 'employeeId')] = a; });
    if (Object.keys(existingByEmp).some(function (k) { return s(existingByEmp[k], 'status') === 'Đã chốt'; })) {
      fail('Bảng chấm công kỳ ' + period + ' đã chốt. Không thể tổng hợp đè.', 409);
    }

    var allEmps = employees(db), generated = [], now = nowIso();
    allEmps.forEach(function (e) {
      if (!employeeActiveInPeriod(db, e, monthStart, monthEnd)) return;
      var empId = e.id, code = s(e, 'code'), existing = existingByEmp[empId];
      var leaves = approvedLeavesInPeriod(db, empId, monthStart, monthEnd);
      var ot = approvedOvertimeInPeriod(db, empId, monthStart, monthEnd);
      var workedDays = Math.max(0, standardDays - leaves.paid - leaves.unpaid);
      var lateCount = existing ? Domain.num(existing, 'lateCount') : 0;
      var lateMinutes = existing ? Domain.num(existing, 'lateMinutes') : 0;
      var shiftName = existing && s(existing, 'shiftName') ? s(existing, 'shiftName') : defaultShift;
      var notes = existing ? s(existing, 'notes') : '';

      var att = overrides[code];
      if (att && typeof att === 'object') {
        if (att.workedDays !== undefined && Number.isFinite(Number(att.workedDays)) && Number(att.workedDays) >= 0) workedDays = Number(att.workedDays);
        if (att.lateCount !== undefined && Number.isFinite(Number(att.lateCount)) && Number(att.lateCount) >= 0) lateCount = Number(att.lateCount);
        if (att.lateMinutes !== undefined && Number.isFinite(Number(att.lateMinutes)) && Number(att.lateMinutes) >= 0) lateMinutes = Number(att.lateMinutes);
        if (att.otWeekdayHours !== undefined && Number.isFinite(Number(att.otWeekdayHours)) && Number(att.otWeekdayHours) >= 0) ot.weekday = Number(att.otWeekdayHours);
        if (att.otWeekendHours !== undefined && Number.isFinite(Number(att.otWeekendHours)) && Number(att.otWeekendHours) >= 0) ot.weekend = Number(att.otWeekendHours);
        if (att.otHolidayHours !== undefined && Number.isFinite(Number(att.otHolidayHours)) && Number(att.otHolidayHours) >= 0) ot.holiday = Number(att.otHolidayHours);
        if (s(att, 'shiftName')) shiftName = s(att, 'shiftName');
        if (s(att, 'notes')) notes = s(att, 'notes');
      }

      var row = {
        id: existing ? existing.id : uid(), kind: 'attendance', employeeId: empId, employeeCode: code,
        employeeName: code + ' — ' + s(e, 'name'), department: s(e, 'department'), position: s(e, 'position'),
        period: period, shiftName: shiftName, standardDays: String(standardDays), workedDays: String(workedDays),
        paidLeaveDays: String(leaves.paid), unpaidLeaveDays: String(leaves.unpaid),
        lateCount: String(lateCount), lateMinutes: String(lateMinutes),
        otWeekdayHours: String(ot.weekday), otWeekendHours: String(ot.weekend), otHolidayHours: String(ot.holiday),
        status: 'Nháp', notes: notes, version: Number(existing ? existing.version : 0) + 1, updatedAt: now
      };
      db.put(row);
      generated.push(row);
    });
    db.audit(ctx.username, 'Tổng hợp chấm công tháng', period, '', { period: period, count: generated.length });
    return { period: period, count: generated.length, rows: generated };
  }

  function lockAttendance(ctx, db, input) {
    if (ctx.role !== 'admin') fail('Chỉ quản trị viên được chốt bảng chấm công.', 403);
    var period = s(input, 'period');
    var rows = list(db, 'attendance').filter(function (r) { return s(r, 'period') === period; });
    if (!rows.length) fail('Chưa có bảng chấm công cho kỳ ' + period + '.', 404);
    var now = nowIso();
    rows.forEach(function (r) { r.status = 'Đã chốt'; r.version = Number(r.version || 0) + 1; r.updatedAt = now; db.put(r); });
    db.audit(ctx.username, 'Chốt bảng chấm công', period, '', { period: period, count: rows.length });
    return { period: period, status: 'Đã chốt', count: rows.length };
  }

  function listPayroll(ctx, db, period) {
    if (ctx.role === 'viewer') fail('Tài khoản chỉ xem không có quyền truy cập bảng lương.', 403);
    var rows = list(db, 'payroll').filter(function (r) { return !period || s(r, 'period') === period; });
    rows.forEach(function (r) {
      var emp = db.record(s(r, 'employeeId'));
      if (emp) { r.employeeCode = s(emp, 'code'); r.employeeName = s(emp, 'code') + ' — ' + s(emp, 'name'); }
    });
    return rows.sort(function (a, b) { return s(a, 'employeeCode').localeCompare(s(b, 'employeeCode')); });
  }

  function annualTax(ctx, db, year, taxRegimeParam) {
    if (ctx.role === 'viewer') fail('Tài khoản chỉ xem không có quyền truy cập quyết toán thuế TNCN.', 403);
    var targetYear = s({ y: year }, 'y') || today().slice(0, 4);
    var yr = Number(targetYear);
    if (!Number.isInteger(yr) || yr < 2000 || yr > 2100) fail('Năm quyết toán không hợp lệ (ví dụ 2026).');
    var rules = db.rules();
    var regime = (taxRegimeParam === '2020' || taxRegimeParam === '2026') ? taxRegimeParam : (rules.taxRegime === '2020' ? '2020' : '2026');
    var personalUnit = Domain.personalDeduction(regime), depUnit = Domain.dependentDeduction(regime);
    var prefix = targetYear + '-', byEmp = Object.create(null);
    db.records('payroll').filter(function (p) { return s(p, 'period').indexOf(prefix) === 0; }).forEach(function (p) {
      var eid = s(p, 'employeeId');
      if (!byEmp[eid]) byEmp[eid] = [];
      byEmp[eid].push(p);
    });
    var rows = Object.keys(byEmp).map(function (eid) {
      var grp = byEmp[eid], empRaw = db.record(eid), emp = empRaw ? Workspace.employee(db, empRaw) : null;
      var totalGross = 0, totalOtPay = 0, totalTaxExempt = 0, totalInsEmp = 0, totalDepMonths = 0, totalWithheld = 0, totalNet = 0;
      grp.forEach(function (r) {
        totalGross += Domain.num(r, 'grossSalary');
        totalOtPay += Domain.num(r, 'otPay');
        totalTaxExempt += Domain.num(r, 'taxExemptIncome') > 0 ? Domain.num(r, 'taxExemptIncome') : Domain.num(r, 'otTaxExempt');
        totalInsEmp += Domain.num(r, 'bhxhEmployee') + Domain.num(r, 'bhytEmployee') + Domain.num(r, 'bhtnEmployee');
        var dep = Number(r.dependentCount) || 0;
        totalDepMonths += dep;
        totalWithheld += Domain.num(r, 'pitTax');
        totalNet += Domain.num(r, 'netSalary');
      });
      var totalDeduction = 12 * personalUnit + totalDepMonths * depUnit;
      var annualAssessable = Math.max(0, totalGross - totalTaxExempt - totalInsEmp - totalDeduction);
      var annualTaxDue = Domain.annualPitTax(annualAssessable, regime);
      var diff = annualTaxDue - totalWithheld;
      return {
        employeeId: eid,
        employeeCode: emp ? s(emp, 'code') : s(grp[0], 'employeeCode'),
        employeeName: emp ? s(emp, 'code') + ' — ' + s(emp, 'name') : s(grp[0], 'employeeName'),
        fullName: emp ? s(emp, 'name') : s(grp[0], 'employeeName'),
        department: emp ? s(emp, 'department') : s(grp[0], 'department'),
        taxCode: emp ? s(emp, 'taxCode') : '',
        idNumber: emp ? s(emp, 'idNumber') : '',
        monthsCount: grp.length,
        dependentMonths: totalDepMonths,
        totalGross: String(totalGross),
        totalOtPay: String(totalOtPay),
        totalTaxExempt: String(totalTaxExempt),
        totalInsuranceEmployee: String(totalInsEmp),
        totalPersonalDeduction: String(totalDeduction),
        annualAssessableIncome: String(annualAssessable),
        annualTaxDue: String(annualTaxDue),
        totalTaxWithheld: String(totalWithheld),
        taxDifference: String(diff),
        settlementStatus: diff > 0 ? 'Phải nộp thêm' : diff < 0 ? 'Được hoàn / bù trừ' : 'Khớp số đã khấu trừ',
        totalNet: String(totalNet)
      };
    }).sort(function (a, b) { return s(a, 'employeeCode').localeCompare(s(b, 'employeeCode')); });
    var sum = function (k) { return String(rows.reduce(function (acc, r) { return acc + Domain.num(r, k); }, 0)); };
    return {
      year: targetYear, taxRegime: regime, count: rows.length,
      totalGross: sum('totalGross'), totalTaxWithheld: sum('totalTaxWithheld'),
      totalAnnualTaxDue: sum('annualTaxDue'), totalDifference: sum('taxDifference'),
      rows: rows
    };
  }

  function generatePayroll(ctx, db, input) {
    if (ctx.role !== 'admin') fail('Chỉ quản trị viên được lập bảng lương tháng.', 403);
    var period = s(input, 'period');
    if (!Domain.date(period + '-01')) fail('Kỳ lương cần có dạng yyyy-MM (ví dụ 2026-12).');
    var year = Number(period.slice(0, 4)), month = Number(period.slice(5, 7));
    var lastDay = new Date(Date.UTC(year, month, 0)).getUTCDate();
    var monthStart = period + '-01', monthEnd = period + '-' + String(lastDay).padStart(2, '0');
    var rules = db.rules();
    var standardDays = Number(input.standardDays);
    if (!Number.isFinite(standardDays) || standardDays <= 0 || standardDays > 31) standardDays = ruleNum(rules, 'standardWorkDays', 26);
    var workHoursPerDay = ruleNum(rules, 'workHoursPerDay', 8);
    if (workHoursPerDay < 4 || workHoursPerDay > 12) workHoursPerDay = 8;
    var taxRegime = (s(input, 'taxRegime') === '2020' || s(input, 'taxRegime') === '2026') ? s(input, 'taxRegime') : (rules.taxRegime === '2020' ? '2020' : '2026');
    var insuranceCap = rules.insuranceCap != null ? Math.max(0, Number(rules.insuranceCap) || 0) : 46800000;
    var lunchExempt = Math.max(0, ruleNum(rules, 'lunchAllowanceExempt', 0));
    var attendanceOverrides = (input.attendance && typeof input.attendance === 'object') ? input.attendance : {};

    var existingByEmp = Object.create(null);
    db.records('payroll').filter(function (p) { return s(p, 'period') === period; }).forEach(function (p) { existingByEmp[s(p, 'employeeId')] = p; });
    if (Object.keys(existingByEmp).some(function (k) { return ['Đã chốt', 'Đã chi trả'].indexOf(s(existingByEmp[k], 'status')) >= 0; })) {
      fail('Kỳ lương ' + period + ' đã chốt hoặc đã chi trả. Không thể ghi đè tự động.', 409);
    }

    var savedAttByEmp = Object.create(null);
    db.records('attendance').filter(function (a) { return s(a, 'period') === period; }).forEach(function (a) { savedAttByEmp[s(a, 'employeeId')] = a; });

    var allEmps = employees(db), generated = [], now = nowIso();
    allEmps.forEach(function (e) {
      if (!employeeActiveInPeriod(db, e, monthStart, monthEnd)) return;
      var empId = e.id, code = s(e, 'code'), status = s(e, 'status');

      var sal = db.records('salary').filter(function (x) { return s(x, 'employeeId') === empId && Domain.d(x, 'effectiveDate') && x.effectiveDate <= monthEnd; }).sort(function (a, b) { return s(b, 'effectiveDate').localeCompare(s(a, 'effectiveDate')) || s(b, 'updatedAt').localeCompare(s(a, 'updatedAt')); })[0];
      var currentSalary = sal ? Domain.num(sal, 'currentSalary') : Domain.num(e, 'currentSalary');
      var baseSalary = sal ? Domain.num(sal, 'baseSalary') : Domain.num(e, 'baseSalary');
      if (baseSalary <= 0 && currentSalary > 0) baseSalary = currentSalary;
      var kpi = sal ? Domain.num(sal, 'kpi') : Domain.num(e, 'kpi');
      var allowance = sal ? Domain.num(sal, 'allowance') : Domain.num(e, 'allowance');
      if (currentSalary <= 0) currentSalary = baseSalary + kpi + allowance;

      var kpiReview = db.records('reviews').filter(function (r) {
        return s(r, 'employeeId') === empId && Domain.num(r, 'kpiCompletion') > 0 && (s(r, 'payrollPeriod') === period || (!s(r, 'payrollPeriod') && s(r, 'period') === period));
      }).sort(function (a, b) { return s(b, 'reviewDate').localeCompare(s(a, 'reviewDate')); })[0];
      var kpiPercent = kpiReview ? Domain.num(kpiReview, 'kpiCompletion') : 100;
      var actualKpi = Math.round(kpi * (kpiPercent / 100));
      var effectiveMonthlySalary = Math.max(0, (currentSalary - kpi) + actualKpi);

      var contract = db.records('contracts').filter(function (ct) {
        return s(ct, 'employeeId') === empId && s(ct, 'type') !== 'Phụ lục' && s(ct, 'signed') === 'Đã ký' && Domain.d(ct, 'startDate') && ct.startDate <= monthEnd && (!Domain.d(ct, 'endDate') || ct.endDate >= monthStart);
      }).sort(function (a, b) { return s(b, 'startDate').localeCompare(s(a, 'startDate')); })[0];
      var rawInsSalary = contract ? Domain.num(contract, 'insuranceSalary') : 0;
      if (rawInsSalary <= 0) rawInsSalary = baseSalary;
      var insSalary = insuranceCap > 0 ? Math.min(rawInsSalary, insuranceCap) : rawInsSalary;

      var workedDays, paidLeaveDays, unpaidLeaveDays, lateMinutes, otWeekday, otWeekend, otHoliday;
      var savedAtt = savedAttByEmp[empId];
      if (savedAtt) {
        workedDays = Domain.num(savedAtt, 'workedDays');
        paidLeaveDays = Domain.num(savedAtt, 'paidLeaveDays');
        unpaidLeaveDays = Domain.num(savedAtt, 'unpaidLeaveDays');
        lateMinutes = Domain.num(savedAtt, 'lateMinutes');
        otWeekday = Domain.num(savedAtt, 'otWeekdayHours');
        otWeekend = Domain.num(savedAtt, 'otWeekendHours');
        otHoliday = Domain.num(savedAtt, 'otHolidayHours');
      } else {
        var leaves = approvedLeavesInPeriod(db, empId, monthStart, monthEnd);
        var ot = approvedOvertimeInPeriod(db, empId, monthStart, monthEnd);
        paidLeaveDays = leaves.paid; unpaidLeaveDays = leaves.unpaid;
        otWeekday = ot.weekday; otWeekend = ot.weekend; otHoliday = ot.holiday;
        workedDays = Math.max(0, standardDays - paidLeaveDays - unpaidLeaveDays);
        lateMinutes = 0;
      }

      var bonus = 0, deduction = 0;
      db.records('discipline').filter(function (d) { return s(d, 'employeeId') === empId; }).forEach(function (d) {
        var evDate = Domain.d(d, 'effectiveDate') || Domain.d(d, 'eventDate');
        if (!evDate || evDate < monthStart || evDate > monthEnd) return;
        var amt = Domain.num(d, 'rewardAmount'); if (amt <= 0) return;
        if (s(d, 'recordType') === 'Khen thưởng') bonus += amt; else deduction += amt;
      });

      var att = attendanceOverrides[code];
      if (att && typeof att === 'object') {
        if (att.workedDays !== undefined && Number.isFinite(Number(att.workedDays)) && Number(att.workedDays) >= 0) workedDays = Number(att.workedDays);
        if (att.otWeekdayHours !== undefined && Number.isFinite(Number(att.otWeekdayHours)) && Number(att.otWeekdayHours) >= 0) otWeekday = Number(att.otWeekdayHours);
        if (att.otWeekendHours !== undefined && Number.isFinite(Number(att.otWeekendHours)) && Number(att.otWeekendHours) >= 0) otWeekend = Number(att.otWeekendHours);
        if (att.otHolidayHours !== undefined && Number.isFinite(Number(att.otHolidayHours)) && Number(att.otHolidayHours) >= 0) otHoliday = Number(att.otHolidayHours);
        if (att.bonus !== undefined && Number.isFinite(Number(att.bonus)) && Number(att.bonus) > 0) bonus += Number(att.bonus);
        if (att.deduction !== undefined && Number.isFinite(Number(att.deduction)) && Number(att.deduction) > 0) deduction += Number(att.deduction);
      }

      var otBaseSalary = baseSalary > 0 ? baseSalary : currentSalary;
      var hourlyRate = (standardDays > 0 && workHoursPerDay > 0) ? otBaseSalary / (standardDays * workHoursPerDay) : 0;
      var otPay = Math.round(hourlyRate * (otWeekday * 1.5 + otWeekend * 2.0 + otHoliday * 3.0));
      var otTaxExempt = Math.round(hourlyRate * (otWeekday * 0.5 + otWeekend * 1.0 + otHoliday * 2.0));

      var paidRatio = standardDays > 0 ? Math.min(1.5, (workedDays + paidLeaveDays) / standardDays) : 1;
      var grossSalary = Math.round(effectiveMonthlySalary * paidRatio + otPay + bonus);
      var insuranceApplies = status !== 'Thử việc' && s(contract, 'type') !== 'Thử việc' && unpaidLeaveDays < 14 && insSalary > 0;
      var bhxhEmp = insuranceApplies ? Math.round(insSalary * 0.08) : 0;
      var bhytEmp = insuranceApplies ? Math.round(insSalary * 0.015) : 0;
      var bhtnEmp = insuranceApplies ? Math.round(insSalary * 0.01) : 0;
      var insuranceEmployer = insuranceApplies ? Math.round(insSalary * 0.215) : 0;

      var dependentCount = db.records('dependents').filter(function (dep) {
        return s(dep, 'employeeId') === empId && s(dep, 'isTaxDependent') === 'Có' && (!Domain.d(dep, 'deductionStart') || dep.deductionStart <= monthEnd) && (!Domain.d(dep, 'deductionEnd') || dep.deductionEnd >= monthStart);
      }).length;
      var personalDeduction = Domain.personalDeduction(taxRegime) + dependentCount * Domain.dependentDeduction(taxRegime);
      var taxExemptIncome = Math.min(grossSalary, otTaxExempt + lunchExempt);
      var taxableIncome = Math.max(0, grossSalary - taxExemptIncome - bhxhEmp - bhytEmp - bhtnEmp - personalDeduction);
      var pitTax = Domain.pitTax(taxableIncome, taxRegime);

      var advanceDeduction = 0;
      db.records('advances').filter(function (a) { return s(a, 'employeeId') === empId; }).forEach(function (a) {
        var disp = Domain.display(a, db);
        if (s(disp, 'deductPeriod') === period && (s(disp, 'status') === 'Đã duyệt' || s(disp, 'status') === 'Đã khấu trừ')) {
          advanceDeduction += Domain.num(disp, 'amount');
        }
      });

      var netSalary = Math.max(0, grossSalary - bhxhEmp - bhytEmp - bhtnEmp - pitTax - advanceDeduction - deduction);
      var employerTotalCost = grossSalary + insuranceEmployer;

      var existing = existingByEmp[empId];
      var row = {
        id: existing ? existing.id : uid(), kind: 'payroll', employeeId: empId, employeeCode: code,
        employeeName: code + ' — ' + s(e, 'name'), department: s(e, 'department'), position: s(e, 'position'),
        period: period, taxRegime: taxRegime, standardDays: String(standardDays), workedDays: String(workedDays),
        paidLeaveDays: String(paidLeaveDays), unpaidLeaveDays: String(unpaidLeaveDays), lateMinutes: String(lateMinutes),
        otWeekdayHours: String(otWeekday), otWeekendHours: String(otWeekend), otHolidayHours: String(otHoliday),
        otPay: String(otPay), otTaxExempt: String(otTaxExempt),
        baseSalary: String(baseSalary), kpi: String(kpi), kpiPercent: String(kpiPercent), actualKpi: String(actualKpi),
        allowance: String(allowance), insuranceSalary: String(insuranceApplies ? insSalary : 0),
        bonus: String(bonus), advanceDeduction: String(advanceDeduction), deduction: String(deduction),
        grossSalary: String(grossSalary), bhxhEmployee: String(bhxhEmp), bhytEmployee: String(bhytEmp),
        bhtnEmployee: String(bhtnEmp), insuranceEmployer: String(insuranceEmployer), employerTotalCost: String(employerTotalCost),
        dependentCount: dependentCount, personalDeduction: String(personalDeduction), taxExemptIncome: String(taxExemptIncome),
        taxableIncome: String(taxableIncome), pitTax: String(pitTax), netSalary: String(netSalary),
        bankAccount: s(e, 'bankAccount'), bank: s(e, 'bank'), status: 'Nháp', notes: existing ? s(existing, 'notes') : '',
        version: Number(existing ? existing.version : 0) + 1, updatedAt: now
      };
      db.put(row);
      generated.push(row);
    });
    db.audit(ctx.username, 'Lập bảng lương tháng', period, '', { period: period, taxRegime: taxRegime, count: generated.length });
    return { period: period, taxRegime: taxRegime, count: generated.length, rows: generated };
  }

  function lockPayroll(ctx, db, input) {
    if (ctx.role !== 'admin') fail('Chỉ quản trị viên được chốt bảng lương.', 403);
    var period = s(input, 'period'), targetStatus = s(input, 'status') === 'Đã chi trả' ? 'Đã chi trả' : 'Đã chốt';
    var rows = list(db, 'payroll').filter(function (r) { return s(r, 'period') === period; });
    if (!rows.length) fail('Chưa có bảng lương cho kỳ ' + period + '.', 404);
    var periodAdvances = list(db, 'advances').filter(function (a) { return s(a, 'deductPeriod') === period && (!s(a, 'status') || s(a, 'status') === 'Đã duyệt'); });
    var now = nowIso();
    rows.forEach(function (r) {
      r.status = targetStatus; r.version = Number(r.version || 0) + 1; r.updatedAt = now;
      db.put(r);
    });
    periodAdvances.forEach(function (a) {
      a.status = 'Đã khấu trừ'; a.version = Number(a.version || 0) + 1; a.updatedAt = now;
      db.put(a);
    });
    db.audit(ctx.username, 'Chốt bảng lương', period, '', { period: period, status: targetStatus, count: rows.length, settledAdvances: periodAdvances.length });
    return { period: period, status: targetStatus, count: rows.length, settledAdvances: periodAdvances.length };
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
    var convertMatch = /^candidates\/([^/]+)\/convert$/.exec(path);
    if (convertMatch && method === 'POST') return convertCandidate(ctx, db, convertMatch[1], input);
    if (path === 'attendance' && method === 'GET') {
      var apMatch = /(?:^|&)period=([^&]*)/.exec(query);
      return listAttendance(ctx, db, apMatch ? decodeURIComponent(apMatch[1]) : '');
    }
    if (path === 'attendance/generate' && method === 'POST') return generateAttendance(ctx, db, input);
    if (path === 'attendance/lock' && method === 'POST') return lockAttendance(ctx, db, input);
    if (path === 'payroll' && method === 'GET') {
      var pMatch = /(?:^|&)period=([^&]*)/.exec(query);
      return listPayroll(ctx, db, pMatch ? decodeURIComponent(pMatch[1]) : '');
    }
    if (path === 'payroll/annual-tax' && method === 'GET') {
      var yMatch = /(?:^|&)year=([^&]*)/.exec(query);
      var rMatch = /(?:^|&)taxRegime=([^&]*)/.exec(query);
      return annualTax(ctx, db, yMatch ? decodeURIComponent(yMatch[1]) : '', rMatch ? decodeURIComponent(rMatch[1]) : '');
    }
    if (path === 'payroll/generate' && method === 'POST') return generatePayroll(ctx, db, input);
    if (path === 'payroll/lock' && method === 'POST') return lockPayroll(ctx, db, input);
    return undefined;
  }
  return { route: route, organization: organization, createAssignmentContext: createAssignmentContext, validateAssignment: validateAssignment, tasks: tasks, addWorkflowTasks: addWorkflowTasks, appendReminders: appendReminders, appendTaskReminders: appendReminders };
})();
