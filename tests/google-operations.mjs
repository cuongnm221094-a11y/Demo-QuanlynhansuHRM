// Pure business tests: Apps Script services are not contacted; all data is synthetic.
import assert from 'node:assert/strict';
import fs from 'node:fs';
import vm from 'node:vm';
import crypto from 'node:crypto';

let checks = 0;
const clone = value => value == null ? value : JSON.parse(JSON.stringify(value));
const ctx = vm.createContext({
  clone, uid: () => crypto.randomUUID(), nowIso: () => '2026-12-02T01:00:00.000Z', today: () => '2026-12-02',
  fail: (message, status = 400) => { throw Object.assign(new Error(message), { status }); },
  Utilities: { DigestAlgorithm: { SHA_256: 'sha256' }, Charset: { UTF_8: 'utf8' }, computeDigest: (_, data) => [...crypto.createHash('sha256').update(data).digest()] }
});
for (const file of ['Domain.gs', 'Workspace.gs', 'Operations.gs', 'Approvals.gs']) vm.runInContext(fs.readFileSync(new URL('../Google/' + file, import.meta.url), 'utf8'), ctx, { filename: file });

const admin = { id: crypto.randomUUID(), username: 'admin@example.test', role: 'admin' };
const hr = { id: crypto.randomUUID(), username: 'hr@example.test', role: 'hr' };
const other = { id: crypto.randomUUID(), username: 'other@example.test', role: 'hr' };
const viewer = { id: crypto.randomUUID(), username: 'viewer@example.test', role: 'viewer' };
class MemoryStore {
  constructor() { this.rows = []; this.audits = []; this.users = [admin, hr, other, viewer].map(u => ({ ...u, active: 1 })); }
  records(kind) { return clone(this.rows.filter(r => r.kind === kind)); }
  record(id) { return clone(this.rows.find(r => r.id === id) || null); }
  rules() { return { probationDays: 60, warningDays: 60, kpiRate: 0.3, termMode: 'fixed' }; }
  put(row) { const index = this.rows.findIndex(r => r.id === row.id); if (index < 0) this.rows.push(clone(row)); else this.rows[index] = clone(row); }
  audit(actor, action, target, before, after) { this.audits.push({ id: crypto.randomUUID(), actor, action, target, before_json: typeof before === 'string' ? before : JSON.stringify(before), after_json: typeof after === 'string' ? after : JSON.stringify(after) }); }
}
const db = new MemoryStore();
function eq(actual, expected) { assert.deepEqual(clone(actual), clone(expected)); checks++; }
function yes(value) { assert(value); checks++; }
function request(actor, path, method = 'GET', body = {}, expected = 200) {
  const previous = clone({ rows: db.rows, audits: db.audits });
  try {
    let response;
    for (const module of [ctx.Operations, ctx.Approvals, ctx.Workspace]) { response = module.route(actor, db, path, method, clone(body)); if (response !== undefined) break; }
    assert.notEqual(response, undefined, 'Unmatched route ' + path);
    assert.equal(expected, 200, path + ': expected failure'); checks++;
    return clone(response);
  } catch (error) {
    db.rows = previous.rows; db.audits = previous.audits; // Outer CloudCore discards failed transactions.
    assert.equal(error.status, expected, path + ': ' + error.message); checks++;
    return undefined;
  }
}
function employee(code = 'GS001', extra = {}) {
  const row = { id: crypto.randomUUID(), kind: 'employees', version: 1, code, name: 'Nhân viên thử Google', department: 'Phòng cũ', position: 'Chuyên viên', status: 'Thử việc', ...extra }; db.put(row); return row;
}
const emp = employee();
eq(request(admin, 'organization/adopt', 'POST').count, 2);
eq(request(admin, 'organization/adopt', 'POST').count, 0);
let org = request(viewer, 'organization');
eq(org.departments[0].employeeCount, 1); eq(org.legacyDepartments, []);
request(hr, 'organization/departments', 'POST', { code: 'DENIED', name: 'Không có quyền' }, 403);
request(admin, 'organization/departments', 'POST', { ...org.departments[0], name: 'Đổi tên đã dùng' }, 409);
const parent = request(admin, 'organization/departments', 'POST', { code: 'COMPANY', name: 'Công ty', active: true });
const department = request(admin, 'organization/departments', 'POST', { code: 'NEW', name: 'Phòng mới', parentId: parent.id, active: true });
request(admin, 'organization/departments', 'POST', { ...parent, parentId: department.id }, 400);
request(admin, 'organization/departments', 'POST', { ...parent, active: false }, 400);
request(admin, 'organization/departments', 'POST', { code: 'new', name: 'Tên khác' }, 409);
request(admin, 'organization/departments', 'POST', { ...department, version: 0 }, 409);
request(admin, 'organization/departments', 'POST', { code: 'BAD', name: 'Trạng thái sai', active: '0' }, 400);
const position = request(admin, 'organization/positions', 'POST', { code: 'LEAD', name: 'Trưởng phòng mới', departmentId: department.id, active: true });
const assignment = { department: 'phòng mới', position: position.name };
eq(ctx.Operations.validateAssignment(assignment, db), null); eq(assignment.departmentId, department.id); eq(assignment.positionId, position.id);
yes(ctx.Operations.validateAssignment({ department: 'Phòng cũ', position: position.name }, db));
yes(ctx.Operations.validateAssignment({ department: 'Phòng lạ' }, db));
yes(ctx.Operations.validateAssignment({ department: department.name, departmentId: crypto.randomUUID() }, db));

const contractData = { number: 'GS-HD001', type: 'Xác định thời hạn', signed: 'Đã ký', signedDate: '2026-01-01', startDate: '2026-01-01', endDate: '2099-01-01', department: department.name, position: position.name, syncWork: 'Có', syncSalary: 'Có', currentSalary: '16000000.5', baseSalary: '9000000', kpi: '4800000.15', allowance: '2200000.35' };
const contract = { operation: 'contract', requestId: crypto.randomUUID(), employeeId: emp.id, expectedEmployeeVersion: emp.version, data: contractData };
request(viewer, 'approvals', 'GET', {}, 403); request(viewer, 'approvals', 'POST', contract, 403); request(hr, 'workflows', 'POST', contract, 403);
let proposal = request(hr, 'approvals', 'POST', contract);
eq(proposal.status, 'Chờ duyệt'); eq(proposal.createdById, hr.id); eq(proposal.submissionHash, undefined);
eq(request(hr, 'approvals', 'POST', { data: contract.data, employeeId: emp.id, expectedEmployeeVersion: 1, requestId: contract.requestId, operation: 'contract' }).id, proposal.id);
request(hr, 'approvals', 'POST', { ...contract, data: { ...contract.data, currentSalary: '17000000' } }, 409);
request(other, 'approvals', 'POST', contract, 409); request(admin, 'workflows', 'POST', contract, 409);
eq(db.records('contracts').length, 0); eq(db.records('salary').length, 0); eq(db.records('tasks').length, 0); eq(db.record(emp.id).version, 1);
eq(request(other, 'approvals').length, 0); eq(request(hr, 'approvals').length, 1);
request(hr, `approvals/${proposal.id}/decision`, 'POST', { version: 1, decision: 'approve' }, 403);
request(other, `approvals/${proposal.id}/decision`, 'POST', { version: 1, decision: 'cancel', comment: 'Không phải tác giả' }, 403);
request(admin, `approvals/${proposal.id}/decision`, 'POST', { version: 0, decision: 'approve' }, 409);
const decision = { version: 1, decision: 'approve', comment: 'Đã kiểm tra' };
proposal = request(admin, `approvals/${proposal.id}/decision`, 'POST', decision);
eq(proposal.status, 'Đã duyệt'); eq(request(admin, `approvals/${proposal.id}/decision`, 'POST', decision).id, proposal.id);
eq(db.records('contracts').length, 1); eq(db.records('salary').length, 1); eq(db.records('statuses').length, 1); eq(db.records('tasks').length, 4); eq(db.record(emp.id).version, 2);
let dossier = request(admin, `employees/${emp.id}/dossier`);
eq(dossier.employee.departmentId, department.id); eq(dossier.employee.positionId, position.id); eq(dossier.employee.currentSalary, '16000000.5'); eq(dossier.employee.status, 'Đang làm');
eq(dossier.tasks.length, 4); eq(dossier.approvals.length, 1); yes(dossier.tasks.every(t => t.linkedRecordId === dossier.contracts[0].id));
request(admin, 'organization/positions', 'POST', { ...position, departmentId: parent.id }, 409);
request(admin, 'organization/positions', 'POST', { ...position, name: 'Tên sửa phá lịch sử' }, 409);

request(viewer, 'tasks', 'GET', {}, 403); request(viewer, 'task-assignees', 'GET', {}, 403); request(viewer, 'tasks/template', 'POST', { employeeId: emp.id, type: 'onboarding' }, 403);
eq(request(hr, 'task-assignees').length, 3);
let tasks = request(hr, 'tasks?employeeId=' + emp.id), task = tasks[0];
request(hr, 'tasks', 'POST', { ...task, assigneeId: crypto.randomUUID() }, 400);
request(hr, 'tasks', 'POST', { ...task, dueDate: '2026-02-30' }, 400);
request(hr, 'tasks', 'POST', { ...task, dueDate: '0000-01-01' }, 400);
task = request(hr, 'tasks', 'POST', { ...task, assigneeId: hr.id, status: 'Đang làm' });
request(hr, 'tasks', 'POST', { ...tasks[0], status: 'Hoàn tất' }, 409);
task = request(hr, 'tasks', 'POST', { ...task, status: 'Hoàn tất' }); yes(task.completedAt);
eq(request(hr, 'tasks?employeeId=' + emp.id).find(t => t.id === task.id).assignee, hr.username);
const dash = request(admin, 'workspace'); yes(dash.tasks.some(t => t.targetKind === 'tasks')); yes(!dash.tasks.some(t => t.recordId === task.id));
eq(request(hr, 'tasks/template', 'POST', { employeeId: emp.id, type: 'onboarding' }).count, 0);
const second = employee('GS002', { department: department.name });
eq(request(hr, 'tasks/template', 'POST', { employeeId: second.id, type: 'onboarding', dueDate: '2026-01-02' }).count, 4);
const manual = request(hr, 'tasks?employeeId=' + second.id), ids = manual.map(t => t.id).sort();
request(admin, 'workflows', 'POST', { ...contract, requestId: crypto.randomUUID(), employeeId: second.id, expectedEmployeeVersion: 1, data: { ...contractData, number: 'GS-HD002' } });
const linked = request(hr, 'tasks?employeeId=' + second.id); eq(linked.map(t => t.id).sort(), ids); yes(linked.every(t => t.linkedRecordId)); yes(linked.every(t => t.dueDate === '2026-01-02'));
request(hr, 'tasks', 'POST', { employeeId: second.id, title: 'Sai liên kết', status: 'Chưa làm', linkedRecordId: dossier.contracts[0].id }, 400);

function propose(operation, data, actor = hr) { return request(actor, 'approvals', 'POST', { operation, requestId: crypto.randomUUID(), employeeId: emp.id, expectedEmployeeVersion: db.record(emp.id).version, data }); }
const stale = propose('salary', { effectiveDate: '2026-02-01', currentSalary: '18000000' });
const changed = db.record(emp.id); changed.version++; changed.notes = 'Thay đổi bởi máy khác'; db.put(changed);
request(admin, `approvals/${stale.id}/decision`, 'POST', { version: 1, decision: 'approve' }, 409);
eq(db.records('salary').filter(r => r.employeeId === emp.id).length, 1); eq(db.record(stale.id).status, 'Chờ duyệt');
request(hr, `approvals/${stale.id}/decision`, 'POST', { version: 1, decision: 'cancel' }, 400);
request(hr, `approvals/${stale.id}/decision`, 'POST', { version: 1, decision: 'cancel', comment: 'Lập lại theo dữ liệu mới' });
const rejected = propose('transfer', { effectiveDate: '2026-03-01', status: 'Đang làm', department: department.name, position: position.name, reason: 'Đề xuất thử' });
request(admin, `approvals/${rejected.id}/decision`, 'POST', { version: 1, decision: 'reject' }, 400);
request(admin, `approvals/${rejected.id}/decision`, 'POST', { version: 1, decision: 'reject', comment: 'Chưa đủ căn cứ' });
eq(db.record(rejected.id).status, 'Từ chối');
const disciplinary = propose('discipline', { title: 'Vụ việc thử', eventDate: '2026-01-01', caseStatus: 'Đang xác minh' });
request(admin, `approvals/${disciplinary.id}/decision`, 'POST', { version: 1, decision: 'approve' });
const caseRow = db.records('discipline')[0];
const caseUpdate = propose('discipline', { ...caseRow, caseStatus: 'Đã hoàn tất' });
eq(caseUpdate.recordBefore.caseStatus, 'Đang xác minh');
request(admin, `approvals/${caseUpdate.id}/decision`, 'POST', { version: 1, decision: 'approve' });
eq(db.records('discipline').length, 1); eq(db.records('discipline')[0].caseStatus, 'Đã hoàn tất'); eq(db.record(caseUpdate.id).recordBefore.caseStatus, 'Đang xác minh');
const pending = propose('leave', { effectiveDate: '2099-01-01', reason: 'Kế hoạch thử', closeContracts: 'Có' });
yes(request(hr, 'workspace').tasks.some(t => t.recordId === pending.id)); yes(!request(other, 'workspace').tasks.some(t => t.recordId === pending.id));
const renamed = { ...hr, username: 'renamed@example.test' }, reused = { ...other, username: hr.username };
yes(request(renamed, 'approvals').some(p => p.id === pending.id)); eq(request(reused, 'approvals').length, 0);
request(reused, `approvals/${pending.id}/decision`, 'POST', { version: 1, decision: 'cancel', comment: 'Tái sử dụng email cũ' }, 403);
request(renamed, `approvals/${pending.id}/decision`, 'POST', { version: 1, decision: 'cancel', comment: 'Đổi kế hoạch' });
const safe = request(viewer, `employees/${emp.id}/dossier`); eq(safe.tasks, undefined); eq(safe.approvals, undefined); eq(safe.salary, undefined);
const leave = propose('leave', { effectiveDate: '2026-11-30', reason: 'Quyết định nghỉ việc thử', closeContracts: 'Có' });
request(admin, `approvals/${leave.id}/decision`, 'POST', { version: 1, decision: 'approve' });
dossier = request(admin, `employees/${emp.id}/dossier`); eq(dossier.employee.status, 'Đã nghỉ'); eq(dossier.contracts[0].state, 'Đã chấm dứt'); eq(dossier.tasks.filter(t => t.type === 'offboarding').length, 4);
yes(dossier.tasks.filter(t => t.type === 'offboarding').every(t => dossier.statuses.some(s => s.id === t.linkedRecordId)));

const replayData = { operation: 'salary', requestId: crypto.randomUUID(), employeeId: second.id, expectedEmployeeVersion: db.record(second.id).version, data: { effectiveDate: '2026-11-01', currentSalary: '19000000' } };
request(admin, 'workflows', 'POST', replayData); request(hr, 'approvals', 'POST', replayData, 409);

// === v4.0 Employee-Core satellite modules, Org Chart, Candidate convert & Payroll ===
const v4Mgr = employee('V4MGR', { name: 'Trần Quản Lý', department: department.name, position: position.name, status: 'Đang làm', joinDate: '2020-01-01' });
const deptWithMgr = request(admin, 'organization/departments', 'POST', { ...department, managerId: v4Mgr.id });
eq(deptWithMgr.managerId, v4Mgr.id);
const v4Emp = employee('V4EMP', {
  name: 'Nguyễn Toàn Diện', department: department.name, position: position.name, status: 'Đang làm',
  managerId: v4Mgr.id, joinDate: '2020-01-01', idNumber: '001094012345', idExpiryDate: '2026-12-20',
  socialInsuranceNo: '7912345678', bankAccount: '1122334455', bank: 'VCB'
});
yes(ctx.Domain.validate('employees', { ...v4Emp, managerId: v4Emp.id }, db, v4Emp.id)); // self-manager rejected
const orgV4 = request(viewer, 'organization');
yes(orgV4.departments.some(d => d.id === department.id && d.managerName.includes('Trần Quản Lý')));
yes(orgV4.employees.some(e => e.id === v4Emp.id && e.managerId === v4Mgr.id));

// Active signed contract + salary for v4Emp
request(admin, 'workflows', 'POST', {
  operation: 'contract', requestId: crypto.randomUUID(), employeeId: v4Emp.id, expectedEmployeeVersion: db.record(v4Emp.id).version,
  data: { number: 'GS-V4-001', type: 'Không xác định thời hạn', signed: 'Đã ký', signedDate: '2025-01-01', startDate: '2025-01-01', department: department.name, position: position.name, insuranceSalary: '20000000', syncWork: 'Có', syncSalary: 'Có', currentSalary: '30000000', baseSalary: '20000000', kpi: '6000000', allowance: '4000000' }
});

// Add dependent, insurance, training (expiring), review, asset directly to store (validated by Domain)
const putValidated = (kind, obj) => {
  const row = { id: crypto.randomUUID(), kind, version: 1, updatedAt: ctx.nowIso(), ...obj };
  eq(ctx.Domain.validate(kind, row, db, row.id), null);
  db.put(row);
  return row;
};
putValidated('dependents', { employeeId: v4Emp.id, fullName: 'Con Phụ Thuộc', relationship: 'Con', isTaxDependent: 'Có', deductionStart: '2025-01-01', deductionEnd: '2026-12-20' });
putValidated('insurance', { employeeId: v4Emp.id, eventType: 'Báo tăng', effectiveDate: '2026-12-01', insuranceSalary: '20000000', status: 'Chờ thực hiện' });
putValidated('training', { employeeId: v4Emp.id, courseName: 'Chứng chỉ ATLĐ', recordType: 'Chứng chỉ hành nghề', startDate: '2025-01-01', expiryDate: '2026-12-15', result: 'Đạt' });
putValidated('reviews', { employeeId: v4Emp.id, reviewType: 'Đánh giá định kỳ 6 tháng', period: 'H2/2026', reviewDate: '2026-12-01', score: '95', rating: 'Xuất sắc' });
putValidated('assets', { employeeId: v4Emp.id, assetCode: 'TS-GS-01', assetName: 'MacBook Pro', assignedDate: '2025-06-01', status: 'Đang sử dụng', value: '40000000' });

// Leave request approval workflow + annual leave quota check (6 years seniority -> 13 days)
const lvProp = request(hr, 'approvals', 'POST', {
  operation: 'leaveRequest', requestId: crypto.randomUUID(), employeeId: v4Emp.id, expectedEmployeeVersion: db.record(v4Emp.id).version,
  data: { leaveType: 'Phép năm', startDate: '2026-12-01', endDate: '2026-12-02', days: '2', paid: 'Có', reason: 'Nghỉ phép năm' }
});
request(admin, `approvals/${lvProp.id}/decision`, 'POST', { version: lvProp.version, decision: 'approve', comment: 'OK' });
// Over-quota leave rejected
request(admin, 'workflows', 'POST', {
  operation: 'leaveRequest', requestId: crypto.randomUUID(), employeeId: v4Emp.id, expectedEmployeeVersion: db.record(v4Emp.id).version,
  data: { leaveType: 'Phép năm', startDate: '2026-12-10', endDate: '2026-12-28', days: '15', paid: 'Có' }
}, 400);
// 2 unpaid leave days + 2M reward in 2026-12
request(admin, 'workflows', 'POST', {
  operation: 'leaveRequest', requestId: crypto.randomUUID(), employeeId: v4Emp.id, expectedEmployeeVersion: db.record(v4Emp.id).version,
  data: { leaveType: 'Nghỉ không lương', startDate: '2026-12-07', endDate: '2026-12-08', days: '2', paid: 'Không' }
});
request(admin, 'workflows', 'POST', {
  operation: 'discipline', requestId: crypto.randomUUID(), employeeId: v4Emp.id, expectedEmployeeVersion: db.record(v4Emp.id).version,
  data: { recordType: 'Khen thưởng', eventDate: '2026-12-02', title: 'Thưởng tháng 12', rewardAmount: '2000000', caseStatus: 'Đã hoàn tất' }
});

// Candidate conversion -> employee + 4 onboarding tasks + 409 duplicate convert
const cand = putValidated('candidates', { fullName: 'Lê Ứng Viên', department: department.name, position: position.name, appliedDate: '2026-12-01', stage: 'Đề nghị nhận việc' });
const converted = request(hr, `candidates/${cand.id}/convert`, 'POST', { code: 'V4NEW', joinDate: '2026-12-02', status: 'Thử việc' });
eq(converted.candidate.stage, 'Đã nhận việc');
eq(converted.candidate.convertedEmployeeId, converted.employee.id);
eq(request(hr, 'tasks?employeeId=' + converted.employee.id).length, 4);
request(hr, `candidates/${cand.id}/convert`, 'POST', { code: 'V4DUP' }, 409);

// Payroll generate + attendance override + lock + viewer 403
request(viewer, 'payroll?period=2026-12', 'GET', {}, 403);
request(hr, 'payroll/generate', 'POST', { period: '2026-12' }, 403);
const payGen = request(admin, 'payroll/generate', 'POST', { period: '2026-12', standardDays: 26 });
const empPay = payGen.rows.find(r => r.employeeId === v4Emp.id);
eq(empPay.workedDays, '22'); eq(empPay.paidLeaveDays, '2'); eq(empPay.unpaidLeaveDays, '2');
const expectedGross = Math.round(30000000 * (24 / 26) + 2000000);
eq(empPay.grossSalary, String(expectedGross));
eq(empPay.bhxhEmployee, '1600000'); eq(empPay.bhytEmployee, '300000'); eq(empPay.bhtnEmployee, '200000'); eq(empPay.insuranceEmployer, '4300000');
eq(empPay.dependentCount, 1);
const expectedTaxable = Math.max(0, expectedGross - 2100000 - (15500000 + 6200000));
const expectedPit = ctx.Domain.pitTax(expectedTaxable, '2026');
eq(empPay.taxRegime, '2026');
eq(empPay.pitTax, String(expectedPit));
eq(empPay.netSalary, String(expectedGross - 2100000 - expectedPit));
eq(empPay.employerTotalCost, String(expectedGross + 4300000));
// Probation converted employee exempt from social insurance
eq(payGen.rows.find(r => r.employeeId === converted.employee.id).bhxhEmployee, '0');
// Attendance override
const payAtt = request(admin, 'payroll/generate', 'POST', { period: '2026-12', standardDays: 26, attendance: { V4EMP: { workedDays: 24, bonus: 500000 } } });
eq(payAtt.rows.find(r => r.employeeId === v4Emp.id).workedDays, '24');
eq(payAtt.rows.find(r => r.employeeId === v4Emp.id).bonus, '2500000');
// Lock payroll -> prevents regeneration
eq(request(admin, 'payroll/lock', 'POST', { period: '2026-12', status: 'Đã chốt' }).status, 'Đã chốt');
request(admin, 'payroll/generate', 'POST', { period: '2026-12' }, 409);

// Active-employee smart alerts (before resignation)
const activeDash = request(admin, 'workspace');
const activeCats = new Set(activeDash.tasks.map(t => t.category));
yes(activeCats.has('CCCD sắp hết hạn'));
yes(activeCats.has('BHXH cần xử lý'));
yes(activeCats.has('Phụ thuộc sắp hết hạn'));
yes(activeCats.has('Chứng chỉ sắp hết hạn'));

// Resignation with unreturned asset -> 5 offboarding tasks + offboarding alerts
request(admin, 'workflows', 'POST', {
  operation: 'leave', requestId: crypto.randomUUID(), employeeId: v4Emp.id, expectedEmployeeVersion: db.record(v4Emp.id).version,
  data: { effectiveDate: '2026-12-02', reason: 'Nghỉ việc thử', closeContracts: 'Có' }
});
const v4Dossier = request(admin, `employees/${v4Emp.id}/dossier`);
const v4OffTasks = v4Dossier.tasks.filter(t => t.type === 'offboarding');
eq(v4OffTasks.length, 5);
yes(v4OffTasks.some(t => t.title.includes('Thu hồi tài sản') && t.title.includes('TS-GS-01')));
const v4Dash = request(admin, 'workspace');
const v4Cats = new Set(v4Dash.tasks.map(t => t.category));
yes(v4Cats.has('Tài sản chưa thu hồi')); yes(v4Cats.has('Cần báo giảm BHXH'));
// Viewer dossier & employee snapshot omit sensitive v4/v5 fields
const v4ViewerDossier = request(viewer, `employees/${v4Emp.id}/dossier`);
eq(v4ViewerDossier.dependents, undefined); eq(v4ViewerDossier.leaves, undefined); eq(v4ViewerDossier.attendance, undefined);
eq(v4ViewerDossier.overtime, undefined); eq(v4ViewerDossier.advances, undefined); eq(v4ViewerDossier.assets, undefined);
eq(v4ViewerDossier.insurance, undefined); eq(v4ViewerDossier.training, undefined); eq(v4ViewerDossier.reviews, undefined);
eq(v4ViewerDossier.employee.profileCompleteness, undefined); eq(v4ViewerDossier.employee.annualLeaveQuota, undefined);
eq(v4ViewerDossier.employee.monthOvertimeHours, undefined); eq(v4ViewerDossier.employee.pendingAdvanceAmount, undefined);

// ---- v5.0 Google Apps Script parity checks (AMIS / EasyHRM / FastHRM) ----
// 1. Candidate conversion with offerSalary creates initial salary
const offerCand = putValidated('candidates', { fullName: 'Trần Offer GS', department: department.name, position: position.name, appliedDate: '2026-11-01', stage: 'Đề nghị nhận việc', offerSalary: '20000000' });
const offerConv = request(hr, `candidates/${offerCand.id}/convert`, 'POST', { code: 'V5OFFER', joinDate: '2026-11-01', status: 'Thử việc' });
const offerDos = request(admin, `employees/${offerConv.employee.id}/dossier`);
eq(offerDos.salary.length, 1); eq(offerDos.salary[0].currentSalary, '20000000');

// 2. High-earner for 2026-11: OT 150%/200%, 60h cap, Advance ceiling & auto-settlement, KPI 120%, Insurance cap 46.8M, Tax 2026 vs 2020, Annual PIT 05/QTT
const v5Emp = employee('V5EMP', { name: 'Phạm Lương Cao', status: 'Đang làm', department: department.name, position: position.name, joinDate: '2021-01-01', taxCode: '8099887766' });
request(admin, 'workflows', 'POST', {
  operation: 'contract', requestId: crypto.randomUUID(), employeeId: v5Emp.id, expectedEmployeeVersion: db.record(v5Emp.id).version,
  data: { number: 'GS-V5-01', type: 'Không xác định thời hạn', signed: 'Đã ký', signedDate: '2024-01-01', startDate: '2024-01-01', department: department.name, position: position.name, insuranceSalary: '50000000', syncWork: 'Có', syncSalary: 'Có', currentSalary: '60000000', baseSalary: '50000000', kpi: '8000000', allowance: '2000000' }
});
putValidated('dependents', { employeeId: v5Emp.id, fullName: 'Con V5', relationship: 'Con', isTaxDependent: 'Có', deductionStart: '2024-01-01' });
putValidated('reviews', { employeeId: v5Emp.id, reviewType: 'Đánh giá định kỳ 6 tháng', period: '2026-11', payrollPeriod: '2026-11', reviewDate: '2026-11-28', selfScore: '90', managerScore: '95', score: '93.5', kpiCompletion: '120', rating: 'Xuất sắc' });

// Overtime proposal + approval + 60h cap rejection
const otProp = request(hr, 'approvals', 'POST', {
  operation: 'overtimeRequest', requestId: crypto.randomUUID(), employeeId: v5Emp.id, expectedEmployeeVersion: db.record(v5Emp.id).version,
  data: { workDate: '2026-11-05', otType: 'Ngày thường (150%)', hours: '4', reason: 'OT 150%' }
});
request(admin, `approvals/${otProp.id}/decision`, 'POST', { version: otProp.version, decision: 'approve', comment: 'OK' });
request(admin, 'workflows', 'POST', {
  operation: 'overtimeRequest', requestId: crypto.randomUUID(), employeeId: v5Emp.id, expectedEmployeeVersion: db.record(v5Emp.id).version,
  data: { workDate: '2026-11-08', otType: 'Ngày nghỉ tuần (200%)', hours: '2', reason: 'OT 200%' }
});
request(admin, 'workflows', 'POST', {
  operation: 'overtimeRequest', requestId: crypto.randomUUID(), employeeId: v5Emp.id, expectedEmployeeVersion: db.record(v5Emp.id).version,
  data: { workDate: '2026-11-12', otType: 'Ngày thường (150%)', hours: '55', reason: 'Vượt 60h' }
}, 400);

// Salary advance proposal + ceiling check + approval
request(admin, 'workflows', 'POST', {
  operation: 'advanceRequest', requestId: crypto.randomUUID(), employeeId: v5Emp.id, expectedEmployeeVersion: db.record(v5Emp.id).version,
  data: { requestDate: '2026-11-10', deductPeriod: '2026-11', amount: '65000000', reason: 'Vượt trần' }
}, 400);
const advProp = request(hr, 'approvals', 'POST', {
  operation: 'advanceRequest', requestId: crypto.randomUUID(), employeeId: v5Emp.id, expectedEmployeeVersion: db.record(v5Emp.id).version,
  data: { requestDate: '2026-11-10', deductPeriod: '2026-11', amount: '5000000', reason: 'Tạm ứng tháng 11' }
});
request(admin, `approvals/${advProp.id}/decision`, 'POST', { version: advProp.version, decision: 'approve', comment: 'OK' });

// Attendance generation (HR allowed) + lock (HR forbidden, Admin locks -> blocks re-generate)
request(viewer, 'attendance?period=2026-11', 'GET', {}, 403);
const attGen = request(hr, 'attendance/generate', 'POST', { period: '2026-11', standardDays: 26 });
const v5Att = attGen.rows.find(r => r.employeeId === v5Emp.id);
eq(v5Att.workedDays, '26'); eq(v5Att.otWeekdayHours, '4'); eq(v5Att.otWeekendHours, '2');
request(hr, 'attendance/lock', 'POST', { period: '2026-11' }, 403);
eq(request(admin, 'attendance/lock', 'POST', { period: '2026-11' }).status, 'Đã chốt');
request(admin, 'attendance/generate', 'POST', { period: '2026-11' }, 409);

// Payroll 2026-11: compare 2020 vs 2026 PIT, OT pay/exempt, KPI 120%, insuranceCap 46.8M, advance deduction & auto-settlement
const p2020 = request(admin, 'payroll/generate', 'POST', { period: '2026-11', taxRegime: '2020' }).rows.find(r => r.employeeId === v5Emp.id);
const p2026 = request(admin, 'payroll/generate', 'POST', { period: '2026-11', taxRegime: '2026' }).rows.find(r => r.employeeId === v5Emp.id);
eq(p2026.kpiPercent, '120'); eq(p2026.actualKpi, '9600000'); eq(p2026.insuranceSalary, '46800000');
eq(p2026.bhxhEmployee, '3744000'); eq(p2026.bhytEmployee, '702000'); eq(p2026.bhtnEmployee, '468000');
eq(p2026.insuranceEmployer, '10062000'); eq(p2026.advanceDeduction, '5000000');
yes(Number(p2026.otPay) > 0 && Number(p2026.otTaxExempt) > 0);
yes(Number(p2026.pitTax) < Number(p2020.pitTax));
request(admin, 'payroll/lock', 'POST', { period: '2026-11', status: 'Đã chốt' });
const advAfter = db.records('advances').find(a => a.employeeId === v5Emp.id);
eq(advAfter.status, 'Đã khấu trừ');

// Annual PIT Settlement 05-1/BK-QTT-TNCN + viewer 403
request(viewer, 'payroll/annual-tax?year=2026', 'GET', {}, 403);
const annualTax = request(admin, 'payroll/annual-tax?year=2026&taxRegime=2026');
const v5Annual = annualTax.rows.find(r => r.employeeId === v5Emp.id);
eq(v5Annual.monthsCount, 1); eq(v5Annual.annualTaxDue, '0'); eq(v5Annual.settlementStatus, 'Được hoàn / bù trừ');

console.log(`${checks} Google organization, checklist, approval, ownership, linkage and v4.0/v5.0 Employee-Core checks passed (synthetic in-memory data).`);
