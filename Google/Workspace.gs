/* A workflow is prepared without writes, then committed by CloudCore together with its approval and audit. */
var Workspace = (function () {
  function s(o, key) { return Domain.s(o, key); }
  function groupByEmployee(rows) {
    var map = Object.create(null);
    for (var i = 0; i < rows.length; i++) {
      var empId = s(rows[i], 'employeeId');
      if (!map[empId]) map[empId] = [];
      map[empId].push(rows[i]);
    }
    return map;
  }
  function createIndex(db) {
    return {
      contracts: groupByEmployee(db.records('contracts')),
      statuses: groupByEmployee(db.records('statuses')),
      salary: groupByEmployee(db.records('salary')),
      discipline: groupByEmployee(db.records('discipline')),
      files: groupByEmployee(db.records('files')),
      dependents: groupByEmployee(db.records('dependents')),
      leaves: groupByEmployee(db.records('leaves')),
      attendance: groupByEmployee(db.records('attendance')),
      overtime: groupByEmployee(db.records('overtime')),
      advances: groupByEmployee(db.records('advances')),
      assets: groupByEmployee(db.records('assets')),
      insurance: groupByEmployee(db.records('insurance')),
      training: groupByEmployee(db.records('training')),
      reviews: groupByEmployee(db.records('reviews'))
    };
  }
  function firstDate(x) {
    var keys = ['effectiveDate', 'startDate', 'workDate', 'requestDate', 'eventDate', 'reviewDate', 'assignedDate', 'appliedDate', 'period'];
    for (var i = 0; i < keys.length; i++) { var v = s(x, keys[i]); if (v) return v; }
    return '';
  }
  function sortEmployeeRecords(rows) {
    return rows.slice().sort(function (a, b) {
      return Domain.compare(firstDate(b), firstDate(a)) || Domain.compare(s(b, 'updatedAt'), s(a, 'updatedAt'));
    });
  }
  function forEmployee(db, kind, id, index) {
    var source = index && index[kind] ? (index[kind][id] || []) : db.records(kind).filter(function (x) { return s(x, 'employeeId') === id; });
    return sortEmployeeRecords(source);
  }
  function employee(db, raw, index) {
    var id = s(raw, 'id');
    var e = Domain.display(raw, db, index ? (index.contracts[id] || []) : null, index ? (index.statuses[id] || []) : null);
    var salary = forEmployee(db, 'salary', id, index).find(function (x) { return Domain.d(x, 'effectiveDate') && Domain.d(x, 'effectiveDate') <= today(); });
    if (salary) {
      ['currentSalary', 'baseSalary', 'kpi', 'allowance', 'effectiveDate'].forEach(function (key) { e[key === 'effectiveDate' ? 'salaryEffectiveDate' : key] = salary[key] === undefined ? null : clone(salary[key]); });
      e.salaryRecordId = s(salary, 'id');
    }
    var contracts = forEmployee(db, 'contracts', id, index).filter(function (x) { return s(x, 'type') !== 'Phụ lục'; });
    var active = contracts.filter(function (x) { return Domain.contractState(x) === 'Đang hiệu lực'; }).sort(function (a, b) { return Domain.compare(s(b, 'startDate'), s(a, 'startDate')) || Domain.compare(s(b, 'updatedAt'), s(a, 'updatedAt')); });
    var current = active[0];
    e.currentContractId = s(current, 'id'); e.currentContractNumber = s(current, 'number'); e.contractEndDate = s(current, 'endDate'); e.contractType = s(current, 'type'); e.contractCount = contracts.length; e.activeContractCount = active.length;
    e.contractStatus = current ? (active.length > 1 ? 'Chồng lấn cần kiểm tra' : 'Đang hiệu lực') : contracts.length === 0 ? 'Chưa có hợp đồng' : 'Chưa có HĐ hiệu lực';

    var mgr = s(e, 'managerId') ? db.record(s(e, 'managerId')) : null;
    e.managerName = mgr && s(mgr, 'kind') === 'employees' ? s(mgr, 'code') + ' — ' + s(mgr, 'name') : '';

    var nowDate = today(), currentYear = nowDate.slice(0, 4), currentPeriod = nowDate.slice(0, 7);
    var deps = index && index.dependents ? (index.dependents[id] || []) : db.records('dependents').filter(function (x) { return s(x, 'employeeId') === id; });
    e.dependentCount = deps.filter(function (d) {
      return s(d, 'isTaxDependent') === 'Có' && (!Domain.d(d, 'deductionStart') || d.deductionStart <= nowDate) && (!Domain.d(d, 'deductionEnd') || d.deductionEnd >= nowDate);
    }).length;

    var quota = Domain.annualLeaveQuota(Domain.d(e, 'joinDate'), s(e, 'status'), nowDate), used = 0;
    var empLeaves = index && index.leaves ? (index.leaves[id] || []) : db.records('leaves').filter(function (x) { return s(x, 'employeeId') === id; });
    empLeaves.forEach(function (lv) {
      var disp = Domain.display(lv, db);
      if (s(disp, 'status') === 'Đã duyệt' && s(disp, 'leaveType') === 'Phép năm' && s(disp, 'startDate').slice(0, 4) === currentYear) {
        used += Domain.num(disp, 'days');
      }
    });
    e.annualLeaveQuota = quota;
    e.annualLeaveUsed = used;
    e.annualLeaveRemaining = Math.max(0, quota - used);

    var monthOt = 0;
    var empOt = index && index.overtime ? (index.overtime[id] || []) : db.records('overtime').filter(function (x) { return s(x, 'employeeId') === id; });
    empOt.forEach(function (ot) {
      var disp = Domain.display(ot, db);
      if (s(disp, 'status') === 'Đã duyệt' && s(disp, 'workDate').slice(0, 7) === currentPeriod) monthOt += Domain.num(disp, 'hours');
    });
    e.monthOvertimeHours = monthOt;

    var pendingAdvance = 0;
    var empAdv = index && index.advances ? (index.advances[id] || []) : db.records('advances').filter(function (x) { return s(x, 'employeeId') === id; });
    empAdv.forEach(function (adv) {
      var disp = Domain.display(adv, db);
      if (s(disp, 'status') === 'Đã duyệt') pendingAdvance += Domain.num(disp, 'amount');
    });
    e.pendingAdvanceAmount = pendingAdvance;

    var latestReview = forEmployee(db, 'reviews', id, index)[0];
    e.latestReviewRating = latestReview ? s(latestReview, 'rating') : '';
    e.latestReviewScore = latestReview ? s(latestReview, 'score') : '';

    var empAssets = index && index.assets ? (index.assets[id] || []) : db.records('assets').filter(function (x) { return s(x, 'employeeId') === id; });
    e.unreturnedAssetsCount = empAssets.filter(function (a) { var st = s(a, 'status'); return !st || st === 'Đang sử dụng'; }).length;

    var latestIns = forEmployee(db, 'insurance', id, index)[0];
    e.activeInsuranceStatus = latestIns ? s(latestIns, 'eventType') + ' (' + (s(latestIns, 'status') || 'Chờ thực hiện') + ')' : 'Chưa khai báo';

    var empFiles = index && index.files ? (index.files[id] || []) : db.records('files').filter(function (x) { return s(x, 'employeeId') === id; });
    var checks = [
      [!!s(e, 'department'), 'Phòng ban'], [!!s(e, 'position'), 'Vị trí'], [!!s(e, 'joinDate'), 'Ngày vào làm'],
      [!!s(e, 'gender'), 'Giới tính'], [!!s(e, 'birthDate'), 'Ngày sinh'], [!!s(e, 'idNumber'), 'Số CCCD'],
      [!!s(e, 'idDate'), 'Ngày cấp CCCD'], [!!s(e, 'idExpiryDate'), 'Hạn CCCD'], [!!s(e, 'taxCode'), 'Mã số thuế'],
      [!!s(e, 'socialInsuranceNo'), 'Mã số BHXH'], [!!s(e, 'phone'), 'Số điện thoại'], [!!s(e, 'workEmail'), 'Email công việc'],
      [!!s(e, 'address'), 'Địa chỉ'], [!!s(e, 'bankAccount'), 'Số tài khoản'], [!!s(e, 'currentContractId'), 'Hợp đồng hiệu lực'],
      [empFiles.length > 0, 'Tài liệu đính kèm']
    ];
    var doneCount = checks.filter(function (c) { return c[0]; }).length;
    e.profileCompleteness = Math.round(100 * doneCount / checks.length);
    e.missingSummary = checks.filter(function (c) { return !c[0]; }).map(function (c) { return c[1]; }).slice(0, 5).join(', ');
    return e;
  }
  function linkedTo(db, row) {
    if (s(row, 'kind') !== 'files' || !s(row, 'recordId')) return row;
    var target = db.record(s(row, 'recordId')), tk = s(target, 'kind');
    row.linkedTo = !target ? 'Hồ sơ'
      : tk === 'contracts' ? 'HĐ ' + s(target, 'number')
      : tk === 'discipline' ? (s(target, 'recordType') === 'Khen thưởng' ? 'Khen thưởng ' : 'Kỷ luật ') + s(target, 'number')
      : tk === 'salary' ? 'Lương ' + s(target, 'effectiveDate')
      : tk === 'leaves' ? 'Nghỉ phép ' + s(target, 'startDate')
      : tk === 'overtime' ? 'Tăng ca ' + s(target, 'workDate')
      : tk === 'advances' ? 'Tạm ứng ' + s(target, 'deductPeriod')
      : tk === 'attendance' ? 'Chấm công ' + s(target, 'period')
      : tk === 'assets' ? 'Tài sản ' + s(target, 'assetCode')
      : tk === 'insurance' ? 'BHXH ' + s(target, 'effectiveDate')
      : tk === 'training' ? 'Đào tạo ' + s(target, 'courseName')
      : tk === 'reviews' ? 'Đánh giá ' + s(target, 'period')
      : 'Công tác ' + s(target, 'effectiveDate');
    return row;
  }
  function publicRecord(db, row, privileged, index) {
    if (s(row, 'kind') === 'employees') return Domain.safe(employee(db, row, index), privileged);
    var empId = s(row, 'employeeId');
    var displayed = Domain.display(row, db, index ? (index.contracts[empId] || []) : null, index ? (index.statuses[empId] || []) : null);
    return Domain.safe(linkedTo(db, displayed), privileged);
  }
  function publicRecords(db, kind, privileged) {
    var index = (kind === 'employees' || kind === 'contracts') ? createIndex(db) : null;
    return db.records(kind).map(function (row) { return publicRecord(db, row, privileged, index); });
  }
  function dossier(db, id, privileged) {
    var raw = db.record(id); if (s(raw, 'kind') !== 'employees') fail('Không tìm thấy nhân viên.', 404);
    var index = createIndex(db);
    var result = { employee: Domain.safe(employee(db, raw, index), privileged) }, timeline = [];
    var sections = privileged
      ? ['contracts', 'statuses', 'salary', 'discipline', 'files', 'dependents', 'leaves', 'attendance', 'overtime', 'advances', 'assets', 'insurance', 'training', 'reviews']
      : ['contracts', 'statuses'];
    sections.forEach(function (kind) {
      var records = forEmployee(db, kind, id, index).map(function (x) { return publicRecord(db, x, privileged, index); }); result[kind] = records;
      if (['files', 'dependents', 'assets', 'attendance'].indexOf(kind) >= 0) return;
      records.forEach(function (x) {
        var date = s(x, (kind === 'contracts' || kind === 'leaves' || kind === 'training') ? 'startDate' : kind === 'overtime' ? 'workDate' : kind === 'advances' ? 'requestDate' : kind === 'discipline' ? 'eventDate' : kind === 'reviews' ? 'reviewDate' : 'effectiveDate');
        var title = kind === 'contracts' ? s(x, 'type') + ' · ' + s(x, 'number')
          : kind === 'statuses' ? s(x, 'eventType') || s(x, 'status')
          : kind === 'salary' ? 'Điều chỉnh lương'
          : kind === 'discipline' ? (s(x, 'recordType') === 'Khen thưởng' ? 'Khen thưởng' : 'Kỷ luật / sự cố')
          : kind === 'leaves' ? 'Nghỉ phép: ' + s(x, 'leaveType') + ' (' + s(x, 'days') + ' ngày)'
          : kind === 'overtime' ? 'Tăng ca: ' + s(x, 'otType') + ' (' + s(x, 'hours') + ' giờ)'
          : kind === 'advances' ? 'Tạm ứng lương kỳ ' + s(x, 'deductPeriod')
          : kind === 'insurance' ? 'BHXH · ' + s(x, 'eventType')
          : kind === 'training' ? 'Đào tạo / Chứng chỉ · ' + s(x, 'courseName')
          : s(x, 'reviewType') + ' · ' + s(x, 'period');
        var detail = kind === 'statuses' ? ['department', 'position', 'reason'].map(function (key) { return s(x, key); }).filter(Boolean).join(' · ')
          : kind === 'discipline' ? s(x, 'title')
          : kind === 'contracts' ? s(x, 'state')
          : kind === 'leaves' ? [s(x, 'status'), s(x, 'reason')].filter(Boolean).join(' · ')
          : kind === 'overtime' ? [s(x, 'status'), s(x, 'reason')].filter(Boolean).join(' · ')
          : kind === 'advances' ? [s(x, 'amount') + ' VNĐ', s(x, 'status'), s(x, 'reason')].filter(Boolean).join(' · ')
          : kind === 'insurance' ? [s(x, 'status'), s(x, 'notes')].filter(Boolean).join(' · ')
          : kind === 'training' ? [s(x, 'recordType'), s(x, 'result'), s(x, 'certificateNo')].filter(Boolean).join(' · ')
          : kind === 'reviews' ? [s(x, 'rating'), s(x, 'kpiCompletion') ? 'KPI ' + s(x, 'kpiCompletion') + '%' : '', s(x, 'recommendation')].filter(Boolean).join(' · ')
          : s(x, 'notes');
        timeline.push({ id: s(x, 'id'), kind: kind, date: date, title: title, detail: detail, future: Domain.date(date) && date > today() ? 'Chưa đến hiệu lực' : '' });
      });
    });
    result.timeline = timeline.sort(function (a, b) { return Domain.compare(b.date, a.date); }); return result;
  }
  function dashboard(db, privileged) {
    var index = createIndex(db);
    var employees = db.records('employees').map(function (x) { return employee(db, x, index); }), tasks = [], birthdays = [], warn = Number(db.rules().warningDays || 60);
    var nowDate = today(), currentYearMonth = nowDate.slice(0, 7), currentMonth = Number(nowDate.slice(5, 7));
    var newHiresThisMonth = 0, leftThisMonth = 0, totalPayroll = 0, totalEmployerCost = 0;
    var completenessSum = 0, workingCompletenessCount = 0;
    var unreturnedAssetsTotal = 0, pendingLeaveCount = 0, pendingOvertimeCount = 0, pendingAdvanceCount = 0;
    var tenureUnder3m = 0, tenure3To12m = 0, tenure1To3y = 0, tenureOver3y = 0;
    var genderCounts = Object.create(null), contractTypeCounts = Object.create(null), payrollByDept = Object.create(null);
    function task(e, group, title, date, recordId, targetKind) { tasks.push({ id: group + ':' + e.id + ':' + recordId, employeeId: e.id, employeeName: s(e, 'code') + ' — ' + s(e, 'name'), department: s(e, 'department'), category: group, title: title, date: date, recordId: recordId, targetKind: targetKind }); }
    employees.forEach(function (e) {
      var st = s(e, 'status');
      if (Domain.d(e, 'joinDate') && e.joinDate.slice(0, 7) === currentYearMonth) newHiresThisMonth++;
      if (privileged) {
        var unreturned = (index.assets[e.id] || []).filter(function (a) { var ast = s(a, 'status'); return !ast || ast === 'Đang sử dụng'; });
        unreturnedAssetsTotal += unreturned.length;
        if (st === 'Đã nghỉ') {
          unreturned.forEach(function (a) { task(e, 'Tài sản chưa thu hồi', 'Nhân sự đã nghỉ chưa trả ' + s(a, 'assetCode') + ' — ' + s(a, 'assetName'), s(a, 'assignedDate'), a.id, 'assets'); });
          var latestIns = forEmployee(db, 'insurance', e.id, index)[0];
          if (latestIns && ['Báo tăng', 'Điều chỉnh mức đóng'].indexOf(s(latestIns, 'eventType')) >= 0) {
            task(e, 'Cần báo giảm BHXH', 'Nhân sự đã nghỉ nhưng chưa ghi nhận báo giảm BHXH', s(latestIns, 'effectiveDate'), latestIns.id, 'insurance');
          }
        }
      }
      if (st === 'Đã nghỉ') {
        if (forEmployee(db, 'statuses', e.id, index).some(function (x) { return s(x, 'status') === 'Đã nghỉ' && Domain.d(x, 'effectiveDate') && x.effectiveDate.slice(0, 7) === currentYearMonth; })) leftThisMonth++;
        return;
      }
      if (Domain.d(e, 'birthDate') && Number(e.birthDate.slice(5, 7)) === currentMonth) {
        birthdays.push({ employeeId: e.id, code: s(e, 'code'), name: s(e, 'name'), department: s(e, 'department'), birthDate: e.birthDate, day: Number(e.birthDate.slice(8, 10)) });
      }
      var g = s(e, 'gender') || 'Chưa khai báo'; genderCounts[g] = (genderCounts[g] || 0) + 1;
      var ct = s(e, 'contractType') || 'Chưa có HĐ hiệu lực'; contractTypeCounts[ct] = (contractTypeCounts[ct] || 0) + 1;
      if (typeof e.tenureDays === 'number') {
        if (e.tenureDays < 90) tenureUnder3m++;
        else if (e.tenureDays < 365) tenure3To12m++;
        else if (e.tenureDays < 1095) tenure1To3y++;
        else tenureOver3y++;
      }
      if (privileged) {
        if (typeof e.profileCompleteness === 'number') { completenessSum += e.profileCompleteness; workingCompletenessCount++; }
        var sal = Domain.number(s(e, 'currentSalary'));
        if (Number.isFinite(sal) && sal > 0) {
          totalPayroll += sal;
          var deptKey = s(e, 'department') || 'Chưa phân phòng ban';
          payrollByDept[deptKey] = (payrollByDept[deptKey] || 0) + sal;
          var baseSal = Domain.num(e, 'baseSalary') > 0 ? Domain.num(e, 'baseSalary') : sal;
          var estIns = st === 'Thử việc' ? 0 : Math.round(baseSal * 0.215);
          totalEmployerCost += sal + estIns;
        }
        if (Domain.d(e, 'idExpiryDate') && Domain.diffDays(e.idExpiryDate, nowDate) <= warn) {
          task(e, 'CCCD sắp hết hạn', e.idExpiryDate < nowDate ? 'CCCD đã quá hạn, cần cập nhật lại' : 'CCCD sắp hết hạn sử dụng', e.idExpiryDate, '', 'overview');
        }
        (index.dependents[e.id] || []).forEach(function (dep) {
          if (s(dep, 'isTaxDependent') === 'Có' && Domain.d(dep, 'deductionEnd')) {
            var diff = Domain.diffDays(dep.deductionEnd, nowDate);
            if (diff <= warn && diff >= -30) task(e, 'Phụ thuộc sắp hết hạn', 'Giảm trừ gia cảnh cho ' + s(dep, 'fullName') + ' sắp kết thúc', dep.deductionEnd, dep.id, 'dependents');
          }
        });
        (index.training[e.id] || []).forEach(function (tr) {
          if (Domain.d(tr, 'expiryDate') && Domain.diffDays(tr.expiryDate, nowDate) <= warn) {
            task(e, 'Chứng chỉ sắp hết hạn', 'Chứng chỉ ' + s(tr, 'courseName') + ' sắp hết hiệu lực', tr.expiryDate, tr.id, 'training');
          }
        });
        (index.insurance[e.id] || []).forEach(function (ins) {
          if (s(ins, 'status') !== 'Hoàn tất') task(e, 'BHXH cần xử lý', s(ins, 'eventType') + ' · ' + (s(ins, 'status') || 'Chờ thực hiện'), s(ins, 'effectiveDate'), ins.id, 'insurance');
        });
        (index.leaves[e.id] || []).forEach(function (lv) {
          if (s(lv, 'status') === 'Chờ duyệt') {
            pendingLeaveCount++;
            task(e, 'Đơn nghỉ phép chờ duyệt', s(lv, 'leaveType') + ' (' + s(lv, 'days') + ' ngày)', s(lv, 'startDate'), lv.id, 'leaves');
          }
        });
        (index.overtime[e.id] || []).forEach(function (ot) {
          if (s(ot, 'status') === 'Chờ duyệt') {
            pendingOvertimeCount++;
            task(e, 'Tăng ca chờ duyệt', s(ot, 'otType') + ' (' + s(ot, 'hours') + ' giờ)', s(ot, 'workDate'), ot.id, 'overtime');
          }
        });
        (index.advances[e.id] || []).forEach(function (adv) {
          if (s(adv, 'status') === 'Chờ duyệt') {
            pendingAdvanceCount++;
            task(e, 'Tạm ứng chờ duyệt', 'Tạm ứng ' + s(adv, 'amount') + ' đ (trừ kỳ ' + s(adv, 'deductPeriod') + ')', s(adv, 'requestDate'), adv.id, 'advances');
          }
        });
        var latestRev = forEmployee(db, 'reviews', e.id, index)[0];
        if (latestRev && (s(latestRev, 'rating').indexOf('Cần cải thiện') >= 0 || s(latestRev, 'rating').indexOf('Không đạt') >= 0 || (s(latestRev, 'score') && Domain.num(latestRev, 'score') < 60))) {
          task(e, 'Rủi ro hiệu suất / nghỉ việc', 'Đánh giá gần nhất: ' + s(latestRev, 'rating') + ' (' + s(latestRev, 'period') + ')', s(latestRev, 'reviewDate'), latestRev.id, 'reviews');
        }
      }
      if (st !== 'Đang làm' && st !== 'Thử việc') return;
      var contracts = forEmployee(db, 'contracts', e.id, index).filter(function (x) { return s(x, 'type') !== 'Phụ lục'; }), current = contracts.filter(function (x) { return Domain.contractState(x) === 'Đang hiệu lực'; });
      current.filter(function (c) { return Domain.d(c, 'endDate') && Domain.diffDays(c.endDate, nowDate) <= warn; }).forEach(function (c) { task(e, 'Sắp hết hạn', 'Hợp đồng ' + s(c, 'number') + ' sắp hết hạn', s(c, 'endDate'), c.id, 'contracts'); });
      if (!current.length) { var expired = contracts.some(function (c) { return Domain.contractState(c) === 'Hết hạn'; }); task(e, expired ? 'Chưa có HĐ hiệu lực' : 'Chưa ký hợp đồng', expired ? 'Hợp đồng cũ hết hạn; kiểm tra hợp đồng nối tiếp' : 'Nhân viên chưa có hợp đồng đang hiệu lực', '', s(contracts[0], 'id'), 'contracts'); }
      if (current.length > 1) task(e, 'Chồng lấn hợp đồng', 'Có nhiều hợp đồng cùng hiệu lực', '', current[0].id, 'contracts');
      if (st === 'Thử việc' && Domain.d(e, 'probationEnd') && Domain.diffDays(e.probationEnd, nowDate) <= warn) task(e, 'Kết thúc thử việc', 'Đánh giá / tiếp nhận chính thức', e.probationEnd, '', 'reviews');
      if (privileged) forEmployee(db, 'discipline', e.id, index).filter(function (d) { return s(d, 'recordType') !== 'Khen thưởng' && ['Đã hoàn tất', 'Đã có quyết định'].indexOf(s(d, 'caseStatus')) < 0; }).forEach(function (d) { task(e, 'Kỷ luật cần xử lý', s(d, 'title'), s(d, 'eventDate'), d.id, 'discipline'); });
    });
    var counts = Object.create(null), workingCount = 0;
    employees.filter(function (e) { return s(e, 'status') !== 'Đã nghỉ'; }).forEach(function (e) { workingCount++; var key = s(e, 'department') || 'Chưa phân phòng ban'; counts[key] = (counts[key] || 0) + 1; });
    var turnoverRate = workingCount + leftThisMonth > 0 ? Math.round(1000 * leftThisMonth / (workingCount + leftThisMonth)) / 10 : 0;
    birthdays.sort(function (a, b) { return a.day - b.day; });
    function toPairs(map) { return Object.keys(map).map(function (key) { return { name: key, count: map[key] }; }).sort(function (a, b) { return b.count - a.count; }); }
    var activeCandidates = db.records('candidates').filter(function (c) { return ['Đã nhận việc', 'Không đạt', 'Ứng viên từ chối'].indexOf(s(c, 'stage')) < 0; }).length;
    var funnelMap = Object.create(null);
    db.records('candidates').forEach(function (c) { var stg = s(c, 'stage') || 'Mới ứng tuyển'; funnelMap[stg] = (funnelMap[stg] || 0) + 1; });
    var out = {
      total: employees.length,
      active: employees.filter(function (e) { return s(e, 'status') === 'Đang làm'; }).length,
      probation: employees.filter(function (e) { return s(e, 'status') === 'Thử việc'; }).length,
      onLeave: employees.filter(function (e) { return s(e, 'status') === 'Tạm nghỉ'; }).length,
      left: employees.filter(function (e) { return s(e, 'status') === 'Đã nghỉ'; }).length,
      newHiresThisMonth: newHiresThisMonth,
      leftThisMonth: leftThisMonth,
      turnoverRate: turnoverRate,
      departments: toPairs(counts),
      tenureGroups: [
        { name: 'Dưới 3 tháng', count: tenureUnder3m },
        { name: '3 – 12 tháng', count: tenure3To12m },
        { name: '1 – 3 năm', count: tenure1To3y },
        { name: 'Trên 3 năm', count: tenureOver3y }
      ],
      contractTypes: toPairs(contractTypeCounts),
      genderBreakdown: toPairs(genderCounts),
      birthdays: birthdays,
      tasks: tasks
    };
    if (privileged) {
      out.totalPayroll = totalPayroll;
      out.totalEmployerCost = totalEmployerCost;
      out.averageProfileCompleteness = workingCompletenessCount > 0 ? Math.round(completenessSum / workingCompletenessCount) : 0;
      out.activeCandidatesCount = activeCandidates;
      out.unreturnedAssetsTotal = unreturnedAssetsTotal;
      out.pendingLeaveCount = pendingLeaveCount;
      out.pendingOvertimeCount = pendingOvertimeCount;
      out.pendingAdvanceCount = pendingAdvanceCount;
      out.payrollByDepartment = Object.keys(payrollByDept).map(function (k) { return { name: k, amount: payrollByDept[k] }; }).sort(function (a, b) { return b.amount - a.amount; });
      out.candidateFunnel = toPairs(funnelMap);
    }
    return out;
  }
  function canonical(node) {
    if (Array.isArray(node)) return node.map(canonical);
    if (node && typeof node === 'object') { var result = {}; Object.keys(node).sort().forEach(function (key) { result[key] = canonical(node[key]); }); return result; }
    return node;
  }
  function hash(value) { return Utilities.computeDigest(Utilities.DigestAlgorithm.SHA_256, JSON.stringify(canonical(value)), Utilities.Charset.UTF_8).map(function (b) { return ((b + 256) % 256).toString(16).padStart(2, '0'); }).join('').toUpperCase(); }
  function auditRows(db) { return typeof db.auditRows === 'function' ? db.auditRows() : db.audits || []; }
  function replay(db, requestId, requestHash) {
    var match = auditRows(db).find(function (a) { return a.action === 'Workflow' && a.target === requestId; }); if (!match) return null;
    var saved = typeof match.after_json === 'string' ? JSON.parse(match.after_json) : clone(match.after_json || match.after);
    if (s(saved, 'requestHash') !== requestHash) fail('Yêu cầu này đã hoàn tất với nội dung khác. Tải lại hồ sơ trước khi tạo lần điều chỉnh mới.', 409);
    return saved;
  }
  function bumpEmployee(db, id, actor, action) {
    var row = db.record(id); if (s(row, 'kind') !== 'employees') return;
    var before = clone(row); row = clone(row); row.version = Number(row.version) + 1; row.updatedAt = nowIso(); db.put(row); db.audit(actor, action, id, before, row);
  }
  function prepare(db, input) {
    var operation = s(input, 'operation');
    if (['contract', 'transfer', 'salary', 'leave', 'discipline', 'leaveRequest', 'overtimeRequest', 'advanceRequest'].indexOf(operation) < 0) fail('Nghiệp vụ không hợp lệ.');
    if (!/^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i.test(s(input, 'requestId'))) fail('Thiếu mã yêu cầu hợp lệ.');
    var raw = db.record(s(input, 'employeeId')); if (s(raw, 'kind') !== 'employees') fail('Không tìm thấy nhân viên.');
    if (s(raw, 'version') !== s(input, 'expectedEmployeeVersion')) fail('Hồ sơ hoặc nghiệp vụ liên quan vừa thay đổi. Tải lại hồ sơ rồi lập lại đề xuất.', 409);
    if (!input.data || Array.isArray(input.data) || typeof input.data !== 'object') fail('Thiếu thông tin nghiệp vụ.');
    var data = clone(input.data), employeeBefore = employee(db, raw), assignmentError = Operations.validateAssignment(data, db, employeeBefore);
    if (assignmentError) fail(assignmentError);
    var date = s(data, (operation === 'contract' || operation === 'leaveRequest') ? 'startDate' : operation === 'overtimeRequest' ? 'workDate' : operation === 'advanceRequest' ? 'requestDate' : operation === 'discipline' ? 'eventDate' : 'effectiveDate');
    if (!Domain.date(date)) fail('Cần ngày hiệu lực hợp lệ.');
    var employeeId = raw.id, prepared = [], taskSourceId = '';
    function record(kind, value, existingId) {
      var old = existingId ? db.record(existingId) : null;
      if (existingId && (s(old, 'kind') !== kind || s(old, 'employeeId') !== employeeId)) fail('Bản ghi liên kết không thuộc nhân viên này.');
      var body = old ? clone(old) : {}; Object.keys(value).forEach(function (key) { body[key] = clone(value[key]); });
      body.id = existingId || uid(); body.kind = kind; body.employeeId = employeeId; body.version = Number(old ? old.version : 0) + 1; body.updatedAt = nowIso(); body.workflowId = s(input, 'requestId');
      ['state', 'remainingDays', 'overlap'].forEach(function (key) { delete body[key]; });
      prepared.push({ kind: kind, body: body, before: old ? clone(old) : null }); return body;
    }
    function copy(keys) { var body = {}; keys.split(' ').forEach(function (key) { if (data[key] !== undefined && data[key] !== null) body[key] = clone(data[key]); }); return body; }
    function salary(sourceId, existingId) { var body = copy('currentSalary baseSalary kpi allowance notes'); body.effectiveDate = date; body.sourceRecordId = sourceId; if (!s(body, 'currentSalary')) fail('Đồng bộ lương cần nhập tổng lương.'); return record('salary', body, existingId); }
    if (operation === 'contract') {
      var contractId = s(data, 'id'), old = contractId ? db.record(contractId) : null;
      if (old && s(old, 'version') !== s(data, 'version')) fail('Hợp đồng vừa thay đổi. Tải lại trước khi lưu.', 409);
      var body = copy('number unit type parentNumber signed signedDate startDate endDate currentSalary baseSalary kpi allowance insuranceSalary notes department departmentId position positionId predecessorId');
      if (s(body, 'predecessorId')) { var predecessor = db.record(s(body, 'predecessorId')); if (s(predecessor, 'kind') !== 'contracts' || s(predecessor, 'employeeId') !== employeeId || s(predecessor, 'id') === contractId) fail('Hợp đồng tiền nhiệm không hợp lệ hoặc không thuộc nhân viên này.'); }
      var contract = record('contracts', body, contractId || null);
      if ((s(data, 'syncWork') === 'Có' || s(data, 'syncSalary') === 'Có') && s(body, 'signed') !== 'Đã ký') fail('Chỉ cập nhật công tác/lương khi hợp đồng đã ký.');
      if (s(data, 'syncWork') === 'Có') {
        var work = { effectiveDate: date, status: s(body, 'type') === 'Thử việc' ? 'Thử việc' : 'Đang làm', department: s(body, 'department'), departmentId: s(body, 'departmentId'), position: s(body, 'position'), positionId: s(body, 'positionId'), reason: 'Theo hợp đồng ' + s(body, 'number'), eventType: 'Ký hợp đồng', sourceRecordId: contract.id };
        contract.workRecordId = record('statuses', work, s(old, 'workRecordId') || null).id;
      } else if (s(old, 'workRecordId')) fail('Hợp đồng đã liên kết công tác. Giữ tùy chọn cập nhật công tác để không lệch dữ liệu.');
      if (s(data, 'syncSalary') === 'Có') contract.salaryRecordId = salary(contract.id, s(old, 'salaryRecordId') || null).id;
      else if (s(old, 'salaryRecordId')) fail('Hợp đồng đã liên kết lương. Giữ tùy chọn cập nhật lương.');
      if (s(body, 'signed') === 'Đã ký' && s(body, 'type') !== 'Phụ lục' && (!old || s(old, 'signed') !== 'Đã ký')) taskSourceId = contract.id;
    } else if (operation === 'transfer' || operation === 'leave') {
      var statusBody = copy('effectiveDate department departmentId position positionId reason number eventType status');
      if (operation === 'leave') { statusBody.status = 'Đã nghỉ'; statusBody.eventType = 'Nghỉ việc'; } else if (!s(statusBody, 'eventType')) statusBody.eventType = 'Điều chuyển';
      if (!s(statusBody, 'reason')) fail('Cần lý do hoặc căn cứ quyết định.');
      var status = record('statuses', statusBody);
      if (operation === 'transfer' && s(data, 'syncSalary') === 'Có') salary(status.id);
      if (operation === 'leave') {
        taskSourceId = status.id;
        if (s(data, 'closeContracts') === 'Có') db.records('contracts').filter(function (x) { return s(x, 'employeeId') === employeeId && s(x, 'type') !== 'Phụ lục' && s(x, 'signed') === 'Đã ký' && (s(x, 'terminated') !== 'Có' || (Domain.d(x, 'terminationDate') && Domain.d(x, 'terminationDate') > date)) && (!Domain.d(x, 'endDate') || Domain.d(x, 'endDate') >= date); }).forEach(function (oldContract) { record('contracts', { terminated: 'Có', terminationDate: date, terminationReason: s(statusBody, 'reason'), terminationSourceId: status.id }, oldContract.id); });
      }
    } else if (operation === 'salary') {
      salary('');
    } else if (operation === 'leaveRequest') {
      var leaveId = s(data, 'id'), prevLeave = leaveId ? db.record(leaveId) : null;
      if (prevLeave && s(prevLeave, 'version') !== s(data, 'version')) fail('Đơn nghỉ phép vừa thay đổi. Tải lại trước khi lưu.', 409);
      var leaveBody = copy('leaveType startDate endDate days paid reason notes');
      if (!s(leaveBody, 'leaveType')) leaveBody.leaveType = 'Phép năm';
      if (!s(leaveBody, 'paid')) leaveBody.paid = leaveBody.leaveType === 'Nghỉ không lương' ? 'Không' : 'Có';
      if (!s(leaveBody, 'days') && Domain.d(leaveBody, 'startDate') && Domain.d(leaveBody, 'endDate')) leaveBody.days = String(Domain.countWorkingDays(Domain.d(leaveBody, 'startDate'), Domain.d(leaveBody, 'endDate')));
      leaveBody.status = 'Đã duyệt';
      if (leaveBody.leaveType === 'Phép năm' && Domain.d(leaveBody, 'startDate')) {
        var reqYear = leaveBody.startDate.slice(0, 4);
        var quota = Domain.annualLeaveQuota(Domain.d(employeeBefore, 'joinDate'), s(employeeBefore, 'status'), today()), used = 0;
        db.records('leaves').forEach(function (existing) {
          if (s(existing, 'employeeId') !== employeeId || s(existing, 'id') === leaveId) return;
          var est = s(existing, 'status');
          if ((!est || est === 'Đã duyệt') && s(existing, 'leaveType') === 'Phép năm' && s(existing, 'startDate').slice(0, 4) === reqYear) used += Domain.num(existing, 'days');
        });
        var requested = Domain.num(leaveBody, 'days');
        if (quota <= 0) fail('Nhân sự chưa đủ điều kiện hưởng phép năm (đang thử việc, đã nghỉ hoặc chưa có ngày vào làm).');
        if (used + requested > quota) fail('Số ngày phép năm vượt quỹ còn lại (' + Math.max(0, quota - used) + ' / ' + quota + ' ngày).');
      }
      record('leaves', leaveBody, leaveId || null);
    } else if (operation === 'overtimeRequest') {
      var otId = s(data, 'id'), prevOt = otId ? db.record(otId) : null;
      if (prevOt && s(prevOt, 'version') !== s(data, 'version')) fail('Đơn tăng ca vừa thay đổi. Tải lại trước khi lưu.', 409);
      var otBody = copy('workDate otType hours reason notes');
      if (!s(otBody, 'otType')) otBody.otType = 'Ngày thường (150%)';
      otBody.multiplier = Domain.overtimeMultiplier(otBody.otType).toFixed(1);
      otBody.status = 'Đã duyệt';
      if (s(employeeBefore, 'status') === 'Đã nghỉ') fail('Không thể đăng ký tăng ca cho nhân sự đã nghỉ việc.');
      var monthPrefix = date.slice(0, 7), usedHours = 0;
      db.records('overtime').forEach(function (existing) {
        if (s(existing, 'employeeId') !== employeeId || s(existing, 'id') === otId) return;
        var est = s(existing, 'status');
        if ((!est || est === 'Đã duyệt') && s(existing, 'workDate').slice(0, 7) === monthPrefix) usedHours += Domain.num(existing, 'hours');
      });
      if (usedHours + Domain.num(otBody, 'hours') > 60) fail('Tổng giờ tăng ca tháng ' + monthPrefix + ' vượt trần 60 giờ theo Bộ luật Lao động (đã duyệt: ' + usedHours + ' giờ).');
      record('overtime', otBody, otId || null);
    } else if (operation === 'advanceRequest') {
      var advId = s(data, 'id'), prevAdv = advId ? db.record(advId) : null;
      if (prevAdv && s(prevAdv, 'version') !== s(data, 'version')) fail('Đề nghị tạm ứng vừa thay đổi. Tải lại trước khi lưu.', 409);
      if (prevAdv && s(prevAdv, 'status') === 'Đã khấu trừ') fail('Khoản tạm ứng đã được khấu trừ vào bảng lương, không thể chỉnh sửa.');
      var advBody = copy('requestDate deductPeriod amount reason notes');
      if (!s(advBody, 'deductPeriod')) advBody.deductPeriod = date.slice(0, 7);
      advBody.status = 'Đã duyệt';
      if (s(employeeBefore, 'status') === 'Đã nghỉ') fail('Không thể tạm ứng lương cho nhân sự đã nghỉ việc.');
      var monthlySalary = Domain.num(employeeBefore, 'currentSalary'), deductPeriod = s(advBody, 'deductPeriod'), existingAdv = 0;
      db.records('advances').forEach(function (existing) {
        if (s(existing, 'employeeId') !== employeeId || s(existing, 'id') === advId) return;
        var est = s(existing, 'status');
        if ((!est || est === 'Đã duyệt' || est === 'Đã khấu trừ') && s(existing, 'deductPeriod') === deductPeriod) existingAdv += Domain.num(existing, 'amount');
      });
      if (monthlySalary > 0 && existingAdv + Domain.num(advBody, 'amount') > monthlySalary) fail('Tổng tạm ứng kỳ ' + deductPeriod + ' vượt quá tổng lương tháng hiện hành.');
      record('advances', advBody, advId || null);
    } else {
      var caseId = s(data, 'id'), previousCase = caseId ? db.record(caseId) : null;
      if (previousCase && s(previousCase, 'version') !== s(data, 'version')) fail('Vụ việc vừa thay đổi. Tải lại trước khi lưu.', 409);
      var caseBody = copy('recordType title eventDate number decisionDate effectiveDate measure rewardAmount handler notes caseStatus');
      if (!s(caseBody, 'recordType')) caseBody.recordType = 'Kỷ luật / Sự cố';
      if (['Kỷ luật / Sự cố', 'Khen thưởng'].indexOf(s(caseBody, 'recordType')) < 0) fail('Loại ghi nhận phải là Khen thưởng hoặc Kỷ luật / Sự cố.');
      if (!s(caseBody, 'caseStatus')) caseBody.caseStatus = caseBody.recordType === 'Khen thưởng' ? 'Đã có quyết định' : 'Đang xác minh';
      if (['Đang xác minh', 'Chờ quyết định', 'Đã có quyết định', 'Đã hoàn tất'].indexOf(s(caseBody, 'caseStatus')) < 0) fail('Tiến độ xử lý vụ việc không hợp lệ.');
      record('discipline', caseBody, caseId || null);
    }
    prepared.forEach(function (r) { var error = Domain.validate(r.kind, r.body, db, r.body.id); if (error) fail(error); });
    return { requestId: s(input, 'requestId'), hash: hash(input), employeeId: employeeId, operation: operation, date: date, data: data, employeeBefore: employeeBefore, records: prepared, taskSourceId: taskSourceId };
  }
  function apply(db, plan, actor) {
    var current = db.record(plan.employeeId);
    if (s(current, 'kind') !== 'employees' || s(current, 'version') !== s(plan.employeeBefore, 'version')) fail('Hồ sơ vừa được cập nhật. Chưa áp dụng đề xuất; hãy làm mới và lập lại từ dữ liệu mới.', 409);
    // Validate every dependency before making any in-memory mutation.
    plan.records.forEach(function (record) { var row = db.record(record.body.id); if (!record.before ? !!row : !row || s(row, 'version') !== s(record.before, 'version')) fail('Một bản ghi liên kết vừa thay đổi. Chưa áp dụng nghiệp vụ.', 409); });
    plan.records.forEach(function (record) { db.put(clone(record.body)); db.audit(actor, 'Nghiệp vụ ' + plan.operation, record.body.id, record.before || '', record.body); });
    if (plan.taskSourceId) Operations.addWorkflowTasks(db, plan.employeeId, plan.operation, plan.date, plan.taskSourceId, actor);
    bumpEmployee(db, plan.employeeId, actor, 'Liên kết nghiệp vụ ' + plan.operation);
    var result = { employeeId: plan.employeeId, operation: plan.operation, count: plan.records.length, requestHash: plan.hash, recordIds: plan.records.map(function (record) { return record.body.id; }) };
    db.audit(actor, 'Workflow', plan.requestId, '', result); return result;
  }
  function route(ctx, db, path, method, body) {
    if (path === 'workspace' && method === 'GET') {
      var result = dashboard(db, ctx.role !== 'viewer');
      if (ctx.role !== 'viewer') { Approvals.appendReminders(result, db, ctx); Operations.appendTaskReminders(result, db); }
      return result;
    }
    var match = /^employees\/([^/]+)\/dossier$/.exec(path);
    if (match && method === 'GET') {
      var detail = dossier(db, match[1], ctx.role !== 'viewer');
      if (ctx.role !== 'viewer') { detail.approvals = Approvals.visible(db, ctx).filter(function (x) { return x.employeeId === match[1]; }); detail.tasks = Operations.tasks(db, match[1]); }
      return detail;
    }
    if (path === 'workflows' && method === 'POST') {
      if (ctx.role !== 'admin') fail('Nghiệp vụ cần được gửi đề xuất để quản trị viên phê duyệt.', 403);
      if (db.records('approvals').some(function (x) { return s(x, 'requestId') === s(body, 'requestId'); })) fail('Mã yêu cầu thuộc một đề xuất. Xử lý tại mục Đề xuất & phê duyệt.', 409);
      var previous = replay(db, s(body, 'requestId'), hash(body));
      return previous || apply(db, prepare(db, body), ctx.username);
    }
    return undefined;
  }
  return { employee: employee, publicRecord: publicRecord, publicRecords: publicRecords, dossier: dossier, dashboard: dashboard, prepare: prepare, apply: apply, bumpEmployee: bumpEmployee, hash: hash, requestHash: hash, route: route };
})();
