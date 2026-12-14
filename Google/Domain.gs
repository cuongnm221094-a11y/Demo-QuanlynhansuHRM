/* Business validation/read models shared by every Google-backed write path. */
var Domain = (function () {
  var kinds = [
    'employees', 'contracts', 'statuses', 'discipline', 'salary', 'files',
    'dependents', 'leaves', 'assets', 'insurance', 'training', 'reviews', 'payroll', 'candidates',
    'attendance', 'overtime', 'advances'
  ];
  function s(o, k) { return o && o[k] !== null && o[k] !== undefined ? String(o[k]).trim() : ''; }
  function date(value) {
    if (typeof value !== 'string' || !/^\d{4}-\d{2}-\d{2}$/.test(value) || value.slice(0, 4) === '0000') return null;
    var stamp = Date.parse(value + 'T00:00:00Z');
    return Number.isFinite(stamp) && new Date(stamp).toISOString().slice(0, 10) === value ? value : null;
  }
  function d(o, k) { return date(s(o, k)); }
  function diffDays(a, b) { return Math.round((Date.parse(a + 'T00:00:00Z') - Date.parse(b + 'T00:00:00Z')) / 86400000); }
  function dateAdd(value, days) { return new Date(Date.parse(value + 'T00:00:00Z') + days * 86400000).toISOString().slice(0, 10); }
  function number(value) {
    var text = String(value).trim();
    if (!/^[+\-]?(?:\d+(?:,\d{3})*)(?:\.\d+)?$/.test(text)) return NaN;
    return Number(text.replace(/,/g, ''));
  }
  function num(o, k) { var n = number(s(o, k)); return Number.isFinite(n) ? n : 0; }
  function completedYears(startStr, refStr) {
    if (!startStr || startStr > refStr) return 0;
    var years = Number(refStr.slice(0, 4)) - Number(startStr.slice(0, 4));
    var anniversary = String(Number(startStr.slice(0, 4)) + years).padStart(4, '0') + startStr.slice(4);
    if (!date(anniversary) && startStr.slice(5) === '02-29') anniversary = String(Number(startStr.slice(0, 4)) + years).padStart(4, '0') + '-02-28';
    if (anniversary > refStr) years--;
    return Math.max(0, years);
  }
  function annualLeaveQuota(joinStr, status, refStr) {
    if (status === 'Thử việc' || status === 'Đã nghỉ' || !joinStr || joinStr > refStr) return 0;
    var jy = Number(joinStr.slice(0, 4)), jm = Number(joinStr.slice(5, 7)), jd = Number(joinStr.slice(8, 10));
    var ry = Number(refStr.slice(0, 4));
    if (jy === ry) {
      var months = 12 - jm + (jd <= 15 ? 1 : 0);
      return Math.max(1, Math.min(12, months));
    }
    return 12 + Math.floor(completedYears(joinStr, refStr) / 5);
  }
  function countWorkingDays(startStr, endStr) {
    if (!startStr || !endStr || endStr < startStr) return 0;
    var count = 0, cur = startStr;
    while (cur <= endStr) {
      if (new Date(cur + 'T00:00:00Z').getUTCDay() !== 0) count++;
      cur = dateAdd(cur, 1);
    }
    return count === 0 ? 1 : count;
  }
  function overtimeMultiplier(otType) {
    var t = String(otType || '').toLowerCase();
    if (t.indexOf('300') >= 0 || t.indexOf('lễ') >= 0 || t.indexOf('tết') >= 0) return 3.0;
    if (t.indexOf('200') >= 0 || t.indexOf('tuần') >= 0) return 2.0;
    return 1.5;
  }
  function personalDeduction(taxRegime) { return taxRegime === '2020' ? 11000000 : 15500000; }
  function dependentDeduction(taxRegime) { return taxRegime === '2020' ? 4400000 : 6200000; }
  function progressiveTax(income, brackets) {
    if (!Number.isFinite(income) || income <= 0) return 0;
    var tax = 0, prev = 0;
    for (var i = 0; i < brackets.length; i++) {
      if (income <= prev) break;
      var slice = Math.min(income, brackets[i][0]) - prev;
      tax += slice * brackets[i][1];
      prev = brackets[i][0];
    }
    return Math.round(tax);
  }
  function pitTax(assessableIncome, taxRegime) {
    var brackets = taxRegime === '2020'
      ? [[5000000, 0.05], [10000000, 0.10], [18000000, 0.15], [32000000, 0.20], [52000000, 0.25], [80000000, 0.30], [Infinity, 0.35]]
      : [[10000000, 0.05], [30000000, 0.10], [60000000, 0.20], [100000000, 0.30], [Infinity, 0.35]];
    return progressiveTax(assessableIncome, brackets);
  }
  function annualPitTax(annualAssessableIncome, taxRegime) {
    var brackets = taxRegime === '2020'
      ? [[60000000, 0.05], [120000000, 0.10], [216000000, 0.15], [384000000, 0.20], [624000000, 0.25], [960000000, 0.30], [Infinity, 0.35]]
      : [[120000000, 0.05], [360000000, 0.10], [720000000, 0.20], [1200000000, 0.30], [Infinity, 0.35]];
    return progressiveTax(annualAssessableIncome, brackets);
  }
  function validate(kind, o, db, id, context) {
    if (kinds.indexOf(kind) < 0 || kind === 'files') return 'Loại dữ liệu không hợp lệ.';
    if (kind === 'employees') {
      if (!s(o, 'code') || !s(o, 'name')) return 'Cần nhập mã và họ tên nhân viên.';
      var lowerCode = s(o, 'code').toLowerCase();
      if (context && context.existingCodes) {
        if (context.existingCodes[lowerCode] && context.existingCodes[lowerCode] !== id) return 'Mã nhân viên đã tồn tại.';
      } else if (db.records(kind).some(function (e) { return s(e, 'id') !== id && s(e, 'code').toLowerCase() === lowerCode; })) {
        return 'Mã nhân viên đã tồn tại.';
      }
      var managerId = s(o, 'managerId');
      if (managerId) {
        if (managerId === id) return 'Không thể chọn chính nhân viên làm quản lý trực tiếp.';
        if (s(db.record(managerId), 'kind') !== 'employees') return 'Quản lý trực tiếp không tồn tại.';
      }
    } else if (kind !== 'candidates' && s(db.record(s(o, 'employeeId')), 'kind') !== 'employees') {
      return 'Nhân viên không tồn tại.';
    }
    if ((kind === 'employees' || kind === 'statuses') && ['Thử việc', 'Đang làm', 'Tạm nghỉ', 'Đã nghỉ'].indexOf(s(o, 'status')) < 0) return 'Trạng thái phải là Thử việc, Đang làm, Tạm nghỉ hoặc Đã nghỉ.';
    var dates = [
      'birthDate', 'idDate', 'idExpiryDate', 'joinDate', 'probationStart', 'probationEnd',
      'startDate', 'endDate', 'signedDate', 'eventDate', 'decisionDate', 'effectiveDate', 'terminationDate',
      'deductionStart', 'deductionEnd', 'assignedDate', 'returnedDate', 'expiryDate', 'commitmentEndDate',
      'reviewDate', 'appliedDate', 'interviewDate', 'expectedJoinDate', 'workDate', 'requestDate'
    ];
    for (var i = 0; i < dates.length; i++) if (s(o, dates[i]) && !d(o, dates[i])) return 'Ngày ' + dates[i] + ' cần có dạng yyyy-MM-dd.';
    if (d(o, 'birthDate') && d(o, 'birthDate') > today()) return 'Ngày sinh không được ở tương lai.';
    if (d(o, 'probationEnd') && d(o, 'probationStart') && d(o, 'probationEnd') < d(o, 'probationStart')) return 'Ngày hết thử việc phải từ ngày bắt đầu trở đi.';
    var money = [
      'currentSalary', 'baseSalary', 'kpi', 'allowance', 'insuranceSalary', 'rewardAmount',
      'value', 'cost', 'expectedSalary', 'offerSalary', 'bonus', 'deduction', 'grossSalary',
      'bhxhEmployee', 'bhytEmployee', 'bhtnEmployee', 'insuranceEmployer', 'taxableIncome', 'pitTax', 'netSalary',
      'amount', 'otPay', 'otTaxExempt', 'taxExemptIncome', 'actualKpi', 'personalDeduction', 'advanceDeduction', 'employerTotalCost'
    ];
    for (var j = 0; j < money.length; j++) if (s(o, money[j]) && (!Number.isFinite(number(s(o, money[j]))) || number(s(o, money[j])) < 0)) return 'Giá trị ' + money[j] + ' phải là số không âm.';
    if (kind === 'contracts') {
      if (['Thử việc', 'Xác định thời hạn', 'Không xác định thời hạn', 'Phụ lục'].indexOf(s(o, 'type')) < 0) return 'Loại hợp đồng không hợp lệ.';
      if (!s(o, 'number') || !d(o, 'startDate')) return 'Cần số hợp đồng, loại và ngày hiệu lực.';
      if (['Không xác định thời hạn', 'Phụ lục'].indexOf(s(o, 'type')) < 0 && !d(o, 'endDate')) return 'Hợp đồng có thời hạn cần ngày kết thúc.';
      if (s(o, 'type') === 'Phụ lục' && !db.records(kind).some(function (x) { return s(x, 'employeeId') === s(o, 'employeeId') && s(x, 'number') === s(o, 'parentNumber') && s(x, 'type') !== 'Phụ lục'; })) return 'Phụ lục cần số hợp đồng gốc của cùng nhân viên.';
      if (s(o, 'type') === 'Không xác định thời hạn' && d(o, 'endDate')) return 'Hợp đồng không thời hạn không có ngày kết thúc.';
      if (d(o, 'endDate') && d(o, 'startDate') && d(o, 'endDate') < d(o, 'startDate')) return 'Ngày kết thúc phải từ ngày bắt đầu trở đi.';
      if (db.records(kind).some(function (e) { return s(e, 'id') !== id && s(e, 'number').toLowerCase() === s(o, 'number').toLowerCase(); })) return 'Số hợp đồng đã tồn tại.';
      if (s(o, 'signed') === 'Đã ký' && !d(o, 'signedDate')) return 'Hợp đồng đã ký cần ngày ký.';
    }
    if (kind === 'statuses' && (!d(o, 'effectiveDate') || !s(o, 'status'))) return 'Cần trạng thái và ngày hiệu lực.';
    if (kind === 'discipline' && (!s(o, 'title') || !d(o, 'eventDate'))) return 'Cần nội dung vụ việc và ngày xảy ra.';
    if (kind === 'salary' && !d(o, 'effectiveDate')) return 'Cần ngày hiệu lực của mức lương.';
    if (kind === 'dependents') {
      if (!s(o, 'fullName') || !s(o, 'relationship')) return 'Cần họ tên thân nhân và mối quan hệ.';
      if (d(o, 'deductionStart') && d(o, 'deductionEnd') && d(o, 'deductionEnd') < d(o, 'deductionStart')) return 'Ngày kết thúc giảm trừ phải từ ngày bắt đầu trở đi.';
    }
    if (kind === 'leaves') {
      if (!s(o, 'leaveType') || !d(o, 'startDate') || !d(o, 'endDate')) return 'Cần loại nghỉ, từ ngày và đến ngày.';
      if (d(o, 'endDate') < d(o, 'startDate')) return 'Ngày kết thúc nghỉ phải từ ngày bắt đầu trở đi.';
      if (s(o, 'days') && (!Number.isFinite(number(s(o, 'days'))) || number(s(o, 'days')) <= 0 || number(s(o, 'days')) > 366)) return 'Số ngày nghỉ phải lớn hơn 0.';
      if (s(o, 'status') && ['Chờ duyệt', 'Đã duyệt', 'Từ chối', 'Đã hủy'].indexOf(s(o, 'status')) < 0) return 'Trạng thái đơn nghỉ phép không hợp lệ.';
    }
    if (kind === 'assets') {
      if (!s(o, 'assetCode') || !s(o, 'assetName') || !d(o, 'assignedDate')) return 'Cần mã tài sản, tên tài sản và ngày bàn giao.';
      if (d(o, 'returnedDate') && d(o, 'returnedDate') < d(o, 'assignedDate')) return 'Ngày thu hồi phải từ ngày bàn giao trở đi.';
      if (s(o, 'status') && ['Đang sử dụng', 'Đã thu hồi', 'Báo mất / Hư hỏng'].indexOf(s(o, 'status')) < 0) return 'Trạng thái tài sản không hợp lệ.';
    }
    if (kind === 'insurance') {
      if (!s(o, 'eventType') || !d(o, 'effectiveDate')) return 'Cần nghiệp vụ BHXH và ngày hiệu lực.';
      if (s(o, 'status') && ['Chờ thực hiện', 'Đã nộp cơ quan BH', 'Hoàn tất'].indexOf(s(o, 'status')) < 0) return 'Trạng thái hồ sơ BHXH không hợp lệ.';
    }
    if (kind === 'training') {
      if (!s(o, 'courseName') || !d(o, 'startDate')) return 'Cần tên khóa học / chứng chỉ và ngày bắt đầu.';
      if (d(o, 'endDate') && d(o, 'endDate') < d(o, 'startDate')) return 'Ngày kết thúc đào tạo phải từ ngày bắt đầu trở đi.';
    }
    if (kind === 'reviews') {
      if (!s(o, 'reviewType') || !s(o, 'period') || !d(o, 'reviewDate') || !s(o, 'rating')) return 'Cần loại đánh giá, kỳ đánh giá, ngày đánh giá và xếp loại.';
      var scoreFields = ['score', 'selfScore', 'managerScore'];
      for (var sf = 0; sf < scoreFields.length; sf++) {
        if (s(o, scoreFields[sf]) && (!Number.isFinite(number(s(o, scoreFields[sf]))) || number(s(o, scoreFields[sf])) < 0 || number(s(o, scoreFields[sf])) > 100)) return 'Điểm đánh giá phải từ 0 đến 100.';
      }
      if (s(o, 'kpiCompletion') && (!Number.isFinite(number(s(o, 'kpiCompletion'))) || number(s(o, 'kpiCompletion')) < 0 || number(s(o, 'kpiCompletion')) > 300)) return 'Tỷ lệ hoàn thành KPI (%) phải từ 0 đến 300.';
      if (s(o, 'payrollPeriod') && !date(s(o, 'payrollPeriod') + '-01')) return 'Kỳ lương áp dụng KPI phải có dạng yyyy-MM (ví dụ 2026-12).';
    }
    if (kind === 'candidates') {
      if (!s(o, 'fullName') || !d(o, 'appliedDate')) return 'Cần họ tên ứng viên và ngày ứng tuyển.';
      if (!s(o, 'stage')) return 'Cần chọn giai đoạn tuyển dụng.';
      if (s(o, 'interviewScore') && (!Number.isFinite(number(s(o, 'interviewScore'))) || number(s(o, 'interviewScore')) < 0 || number(s(o, 'interviewScore')) > 100)) return 'Điểm phỏng vấn phải từ 0 đến 100.';
    }
    if (kind === 'payroll') {
      if (!date(s(o, 'period') + '-01')) return 'Kỳ lương phải có dạng yyyy-MM (ví dụ 2026-12).';
      if (s(o, 'status') && ['Nháp', 'Đã chốt', 'Đã chi trả'].indexOf(s(o, 'status')) < 0) return 'Trạng thái bảng lương không hợp lệ.';
    }
    if (kind === 'attendance') {
      if (!date(s(o, 'period') + '-01')) return 'Kỳ chấm công phải có dạng yyyy-MM (ví dụ 2026-12).';
      var attNums = ['standardDays', 'workedDays', 'paidLeaveDays', 'unpaidLeaveDays', 'lateCount', 'lateMinutes', 'otWeekdayHours', 'otWeekendHours', 'otHolidayHours'];
      for (var an = 0; an < attNums.length; an++) {
        if (s(o, attNums[an]) && (!Number.isFinite(number(s(o, attNums[an]))) || number(s(o, attNums[an])) < 0)) return 'Giá trị ' + attNums[an] + ' phải là số không âm.';
      }
      if (s(o, 'status') && ['Nháp', 'Đã chốt'].indexOf(s(o, 'status')) < 0) return 'Trạng thái bảng chấm công phải là Nháp hoặc Đã chốt.';
    }
    if (kind === 'overtime') {
      if (!d(o, 'workDate') || !s(o, 'otType')) return 'Cần ngày làm thêm và loại tăng ca.';
      var hrs = number(s(o, 'hours'));
      if (!Number.isFinite(hrs) || hrs <= 0 || hrs > 12) return 'Số giờ tăng ca trong ngày phải lớn hơn 0 và tối đa 12 giờ.';
      if (s(o, 'status') && ['Chờ duyệt', 'Đã duyệt', 'Từ chối', 'Đã hủy'].indexOf(s(o, 'status')) < 0) return 'Trạng thái đơn tăng ca không hợp lệ.';
    }
    if (kind === 'advances') {
      if (!d(o, 'requestDate')) return 'Cần ngày đề nghị tạm ứng.';
      if (!date(s(o, 'deductPeriod') + '-01')) return 'Kỳ khấu trừ tạm ứng phải có dạng yyyy-MM (ví dụ 2026-12).';
      var amt = number(s(o, 'amount'));
      if (!Number.isFinite(amt) || amt <= 0) return 'Số tiền tạm ứng phải lớn hơn 0.';
      if (s(o, 'status') && ['Chờ duyệt', 'Đã duyệt', 'Đã khấu trừ', 'Từ chối', 'Đã hủy'].indexOf(s(o, 'status')) < 0) return 'Trạng thái tạm ứng không hợp lệ.';
    }
    return null;
  }
  function formatTenure(joinStr, refStr) {
    if (joinStr > refStr) return 'Chưa nhận việc';
    var jy = Number(joinStr.slice(0, 4)), jm = Number(joinStr.slice(5, 7)), jd = Number(joinStr.slice(8, 10));
    var ry = Number(refStr.slice(0, 4)), rm = Number(refStr.slice(5, 7)), rd = Number(refStr.slice(8, 10));
    var years = ry - jy, months = rm - jm, days = rd - jd;
    if (days < 0) {
      months--;
      var prevDays = new Date(Date.UTC(ry, rm - 1, 0)).getUTCDate();
      days += prevDays;
    }
    if (months < 0) { years--; months += 12; }
    if (years > 0) return months > 0 ? years + ' năm ' + months + ' tháng' : years + ' năm';
    if (months > 0) return days > 0 ? months + ' tháng ' + days + ' ngày' : months + ' tháng';
    return Math.max(0, days) + ' ngày';
  }
  function contractState(o) {
    if (s(o, 'type') === 'Phụ lục') return 'Phụ lục';
    if (s(o, 'terminated') === 'Có' && (!d(o, 'terminationDate') || d(o, 'terminationDate') <= today())) return 'Đã chấm dứt';
    if (s(o, 'signed') !== 'Đã ký') return 'Chưa ký';
    if (d(o, 'startDate') && d(o, 'startDate') > today()) return 'Chưa hiệu lực';
    if (d(o, 'endDate') && d(o, 'endDate') < today()) return 'Hết hạn';
    return 'Đang hiệu lực';
  }
  function contractEnd(o) {
    var end = d(o, 'endDate') || '9999-12-31', termination = d(o, 'terminationDate');
    if (s(o, 'terminated') === 'Có' && termination && termination > '0001-01-01' && dateAdd(termination, -1) < end) end = dateAdd(termination, -1);
    return end;
  }
  function display(o, db, contracts, statuses) {
    var result = clone(o), kind = s(o, 'kind');
    if (kind === 'contracts') {
      result.state = contractState(o); result.remainingDays = d(o, 'endDate') ? diffDays(d(o, 'endDate'), today()) : null;
      result.overlap = s(o, 'type') !== 'Phụ lục' && (contracts || db.records('contracts')).some(function (x) {
        return s(x, 'type') !== 'Phụ lục' && s(x, 'id') !== s(o, 'id') && s(x, 'employeeId') === s(o, 'employeeId') && s(x, 'signed') === 'Đã ký' && s(o, 'signed') === 'Đã ký' && contractState(x) !== 'Đã chấm dứt' && contractState(o) !== 'Đã chấm dứt' && (d(x, 'startDate') || '9999-12-31') <= contractEnd(o) && (d(o, 'startDate') || '9999-12-31') <= contractEnd(x);
      }) ? 'Cần kiểm tra chồng lấn' : '';
    }
    if (kind === 'discipline' && !s(result, 'recordType')) result.recordType = 'Kỷ luật / Sự cố';
    if (kind === 'leaves') {
      if (!s(result, 'paid')) result.paid = s(result, 'leaveType') === 'Nghỉ không lương' ? 'Không' : 'Có';
      if (!s(result, 'status')) result.status = 'Đã duyệt';
      if (!s(result, 'days') && d(result, 'startDate') && d(result, 'endDate')) result.days = String(countWorkingDays(d(result, 'startDate'), d(result, 'endDate')));
    }
    if (kind === 'assets' && !s(result, 'status')) result.status = 'Đang sử dụng';
    if (kind === 'insurance' && !s(result, 'status')) result.status = 'Chờ thực hiện';
    if (kind === 'candidates' && !s(result, 'stage')) result.stage = 'Mới ứng tuyển';
    if (kind === 'payroll' && !s(result, 'status')) result.status = 'Nháp';
    if (kind === 'attendance') {
      if (!s(result, 'status')) result.status = 'Nháp';
      if (!s(result, 'shiftName')) result.shiftName = 'Hành chính (8h)';
    }
    if (kind === 'overtime') {
      if (!s(result, 'status')) result.status = 'Đã duyệt';
      if (!s(result, 'multiplier')) result.multiplier = overtimeMultiplier(s(result, 'otType')).toFixed(1);
    }
    if (kind === 'advances' && !s(result, 'status')) result.status = 'Đã duyệt';
    if (kind === 'employees') {
      var changes = (statuses || db.records('statuses')).filter(function (x) { return s(x, 'employeeId') === s(o, 'id') && d(x, 'effectiveDate') && d(x, 'effectiveDate') <= today(); });
      changes.sort(function (a, b) { return compare(s(a, 'effectiveDate'), s(b, 'effectiveDate')) || compare(s(a, 'updatedAt'), s(b, 'updatedAt')); });
      var leaveDate = null;
      changes.forEach(function (change) {
        result.status = s(change, 'status');
        if (s(change, 'status') === 'Đã nghỉ' && d(change, 'effectiveDate')) leaveDate = d(change, 'effectiveDate');
        if (s(change, 'department')) { result.department = s(change, 'department'); result.departmentId = s(change, 'departmentId'); }
        if (s(change, 'position')) { result.position = s(change, 'position'); result.positionId = s(change, 'positionId'); }
      });
      if (d(o, 'birthDate')) {
        var birth = d(o, 'birthDate'), year = Number(today().slice(0, 4)), age = year - Number(birth.slice(0, 4));
        var anniversary = String(year).padStart(4, '0') + birth.slice(4);
        if (!date(anniversary) && birth.slice(5) === '02-29') anniversary = String(year).padStart(4, '0') + '-02-28';
        if (anniversary > today()) age--;
        result.age = age; result.birthMonth = Number(birth.slice(5, 7));
      }
      if (d(o, 'joinDate')) {
        var join = d(o, 'joinDate'), endRef = result.status === 'Đã nghỉ' && leaveDate && leaveDate >= join ? leaveDate : today();
        result.tenureDays = Math.max(0, diffDays(endRef, join));
        result.tenure = formatTenure(join, endRef);
      }
    }
    return result;
  }
  function safe(source, privileged) {
    var result = clone(source);
    if (!privileged) [
      'currentSalary', 'baseSalary', 'kpi', 'allowance', 'insuranceSalary',
      'bankAccount', 'bank', 'idNumber', 'idDate', 'idExpiryDate', 'taxCode',
      'socialInsuranceNo', 'healthInsurancePlace', 'salaryRecordId', 'salaryEffectiveDate',
      'dependentCount', 'annualLeaveQuota', 'annualLeaveUsed', 'annualLeaveRemaining',
      'unreturnedAssetsCount', 'activeInsuranceStatus', 'profileCompleteness', 'missingSummary',
      'monthOvertimeHours', 'pendingAdvanceAmount', 'latestReviewRating', 'latestReviewScore'
    ].forEach(function (key) { delete result[key]; });
    return result;
  }
  function compare(a, b) { return a < b ? -1 : a > b ? 1 : 0; }
  return {
    kinds: kinds, s: s, date: date, d: d, dateAdd: dateAdd, diffDays: diffDays,
    number: number, num: num, compare: compare, annualLeaveQuota: annualLeaveQuota,
    countWorkingDays: countWorkingDays, overtimeMultiplier: overtimeMultiplier,
    personalDeduction: personalDeduction, dependentDeduction: dependentDeduction,
    pitTax: pitTax, annualPitTax: annualPitTax,
    validate: validate, contractState: contractState, display: display, safe: safe
  };
})();
