/* Business validation/read models shared by every Google-backed write path. */
var Domain = (function () {
  var kinds = ['employees', 'contracts', 'statuses', 'discipline', 'salary', 'files'];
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
    } else if (s(db.record(s(o, 'employeeId')), 'kind') !== 'employees') return 'Nhân viên không tồn tại.';
    if ((kind === 'employees' || kind === 'statuses') && ['Thử việc', 'Đang làm', 'Tạm nghỉ', 'Đã nghỉ'].indexOf(s(o, 'status')) < 0) return 'Trạng thái phải là Thử việc, Đang làm, Tạm nghỉ hoặc Đã nghỉ.';
    var dates = ['birthDate', 'idDate', 'joinDate', 'probationStart', 'probationEnd', 'startDate', 'endDate', 'signedDate', 'eventDate', 'decisionDate', 'effectiveDate', 'terminationDate'];
    for (var i = 0; i < dates.length; i++) if (s(o, dates[i]) && !d(o, dates[i])) return 'Ngày ' + dates[i] + ' cần có dạng yyyy-MM-dd.';
    if (d(o, 'birthDate') && d(o, 'birthDate') > today()) return 'Ngày sinh không được ở tương lai.';
    if (d(o, 'probationEnd') && d(o, 'probationStart') && d(o, 'probationEnd') < d(o, 'probationStart')) return 'Ngày hết thử việc phải từ ngày bắt đầu trở đi.';
    var money = ['currentSalary', 'baseSalary', 'kpi', 'allowance', 'insuranceSalary', 'rewardAmount'];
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
    var result = clone(o);
    if (s(o, 'kind') === 'contracts') {
      result.state = contractState(o); result.remainingDays = d(o, 'endDate') ? diffDays(d(o, 'endDate'), today()) : null;
      result.overlap = s(o, 'type') !== 'Phụ lục' && (contracts || db.records('contracts')).some(function (x) {
        return s(x, 'type') !== 'Phụ lục' && s(x, 'id') !== s(o, 'id') && s(x, 'employeeId') === s(o, 'employeeId') && s(x, 'signed') === 'Đã ký' && s(o, 'signed') === 'Đã ký' && contractState(x) !== 'Đã chấm dứt' && contractState(o) !== 'Đã chấm dứt' && (d(x, 'startDate') || '9999-12-31') <= contractEnd(o) && (d(o, 'startDate') || '9999-12-31') <= contractEnd(x);
      }) ? 'Cần kiểm tra chồng lấn' : '';
    }
    if (s(o, 'kind') === 'discipline' && !s(result, 'recordType')) {
      result.recordType = 'Kỷ luật / Sự cố';
    }
    if (s(o, 'kind') === 'employees') {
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
    if (!privileged) ['currentSalary', 'baseSalary', 'kpi', 'allowance', 'insuranceSalary', 'bankAccount', 'bank', 'idNumber', 'taxCode', 'salaryRecordId', 'salaryEffectiveDate'].forEach(function (key) { delete result[key]; });
    return result;
  }
  function compare(a, b) { return a < b ? -1 : a > b ? 1 : 0; }
  return { kinds: kinds, s: s, date: date, d: d, dateAdd: dateAdd, diffDays: diffDays, number: number, compare: compare, validate: validate, contractState: contractState, display: display, safe: safe };
})();
