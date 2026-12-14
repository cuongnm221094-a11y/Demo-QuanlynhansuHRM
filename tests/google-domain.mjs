import assert from 'node:assert/strict';
import fs from 'node:fs';
import vm from 'node:vm';
import crypto from 'node:crypto';

let checks = 0, clock = '2026-12-02';
const clone = value => value === undefined ? undefined : JSON.parse(JSON.stringify(value));
const context = vm.createContext({
  clone, uid: () => crypto.randomUUID(), today: () => clock, nowIso: () => clock + 'T12:00:00.000Z',
  fail: (message, status = 400) => { throw Object.assign(new Error(message), { status }); },
  Utilities: { DigestAlgorithm: { SHA_256: 'sha256' }, Charset: { UTF_8: 'utf8' }, computeDigest: (algorithm, text) => [...crypto.createHash(algorithm).update(text).digest()] },
  Operations: {
    validateAssignment: () => null,
    addWorkflowTasks: (db, employeeId, operation, date, sourceId) => {
      db.taskCalls.push({ employeeId, operation, date, sourceId });
    },
    tasks: () => [], appendTaskReminders: () => {}
  },
  Approvals: { visible: () => [], appendReminders: (result) => { result.pendingApprovalCount = 0; } }
});
for (const filename of ['Domain.gs', 'Workspace.gs']) vm.runInContext(fs.readFileSync(new URL('../Google/' + filename, import.meta.url), 'utf8'), context, { filename });
const { Domain: D, Workspace: W } = context;
class MemoryStore {
  constructor() { this.rows = new Map(); this.audits = []; this.taskCalls = []; this.users = []; }
  records(kind) { return [...this.rows.values()].filter(r => r.kind === kind).map(clone); }
  record(id) { return clone(this.rows.get(id) ?? null); }
  rules() { return { warningDays: 60, probationDays: 60, kpiRate: 0.3, termMode: 'fixed' }; }
  put(row) { this.rows.set(row.id, clone(row)); }
  audit(actor, action, target, before, after) { this.audits.push({ actor, action, target, before_json: typeof before === 'string' ? before : JSON.stringify(before), after_json: typeof after === 'string' ? after : JSON.stringify(after) }); }
}
function equal(actual, expected, title) { assert.deepEqual(clone(actual), clone(expected), title); checks++; }
function throws(run, status, title) { assert.throws(run, error => error.status === status, title); checks++; }
function employee(db, code = 'QA001', extra = {}) { const row = { id: crypto.randomUUID(), kind: 'employees', version: 1, updatedAt: '2020-01-01T00:00:00Z', code, name: 'Nhân viên thử ' + code, status: 'Thử việc', department: 'Phòng ban gốc', ...extra }; db.put(row); return row; }
const admin = { id: 'admin-id', username: 'admin@example.test', role: 'admin' };
const hr = { id: 'hr-id', username: 'hr@example.test', role: 'hr' };
const viewer = { id: 'viewer-id', username: 'viewer@example.test', role: 'viewer' };
const db = new MemoryStore(), e = employee(db, 'QA001', { idNumber: '001234567890', taxCode: '0123456789', bankAccount: '12345', birthDate: '1990-02-28' });
const call = request => W.route(admin, db, 'workflows', 'POST', request);
const request = (operation, data, extra = {}) => ({ operation, requestId: crypto.randomUUID(), employeeId: e.id, expectedEmployeeVersion: db.record(e.id).version, data, ...extra });
const contract = { number: 'HD-QA001', type: 'Xác định thời hạn', signed: 'Đã ký', signedDate: '2020-03-01', startDate: '2020-03-01', endDate: '2099-01-01', department: 'Phòng mới', departmentId: 'department-id', position: 'Chuyên viên', positionId: 'position-id', syncWork: 'Có', syncSalary: 'Có', currentSalary: '12000000', baseSalary: '7000000', kpi: '3600000', allowance: '1400000' };
const first = request('contract', contract);
const plan = W.prepare(db, first);
equal(db.rows.size, 1, 'Preparation is read-only');
equal(plan.records.length, 3, 'Contract prepares all linked records');
equal(call(first).count, 3, 'Contract writes contract/work/salary');
equal(call(first).count, 3, 'Exact retry replays prior result');
throws(() => call({ ...first, data: { ...contract, currentSalary: '99999999' } }), 409, 'Retry changed payload blocked');
let dossier = W.dossier(db, e.id, true), source = dossier.contracts[0];
equal([dossier.contracts.length, dossier.statuses.length, dossier.salary.length, dossier.timeline.length], [1, 1, 1, 3], 'Linked counts');
equal([dossier.employee.status, dossier.employee.department, dossier.employee.departmentId, dossier.employee.positionId, dossier.employee.currentSalary, dossier.employee.currentContractNumber], ['Đang làm', 'Phòng mới', 'department-id', 'position-id', '12000000', 'HD-QA001'], 'Current employee is derived from source records');
equal([dossier.statuses[0].sourceRecordId, dossier.salary[0].sourceRecordId], [source.id, source.id], 'Companion records point to contract');
equal(db.taskCalls.length, 1, 'Signed first contract requests onboarding');
throws(() => call({ ...first, requestId: crypto.randomUUID() }), 409, 'Stale employee version rejected');
const before = JSON.stringify([...db.rows.values()]);
throws(() => call(request('transfer', { effectiveDate: '2025-01-01', status: 'Đang làm', department: 'Phòng lỗi', reason: 'Thử lỗi', syncSalary: 'Có', currentSalary: '-1' })), 400, 'Invalid linked salary rejected');
equal(JSON.stringify([...db.rows.values()]), before, 'Invalid multi-record workflow writes nothing');
call(request('transfer', { effectiveDate: '2025-01-01', status: 'Đang làm', department: 'Ban điều hành', position: 'Trưởng nhóm', eventType: 'Bổ nhiệm', reason: 'Quyết định thử', syncSalary: 'Có', currentSalary: '15000000', baseSalary: '9000000', kpi: '4500000', allowance: '1500000' }));
dossier = W.dossier(db, e.id, true);
equal([dossier.employee.department, dossier.employee.currentSalary, dossier.salary.length], ['Ban điều hành', '15000000', 2], 'Transfer updates current work and salary together');
call(request('salary', { effectiveDate: '2090-01-01', currentSalary: '99999999', baseSalary: '90000000', kpi: '9999999', allowance: '0' }));
equal(W.employee(db, db.record(e.id)).currentSalary, '15000000', 'Future salary does not affect today');
call(request('contract', { ...contract, id: source.id, version: source.version, department: 'Phòng mới sửa', currentSalary: '12500000' }));
dossier = W.dossier(db, e.id, true);
equal([dossier.contracts.length, dossier.statuses.length, dossier.salary.length, dossier.employee.department], [1, 2, 3, 'Ban điều hành'], 'Edit linked contract retains companion IDs and dated ordering');
equal(db.taskCalls.length, 1, 'Editing signed contract does not request onboarding again');
throws(() => call(request('contract', { ...contract, id: source.id, version: source.version })), 409, 'Stale contract version blocked');
const updatedContract = db.record(source.id);
throws(() => call(request('contract', { ...contract, id: source.id, version: updatedContract.version, syncSalary: 'Không' })), 400, 'Existing salary linkage cannot be disconnected');
throws(() => call(request('contract', { ...contract, id: source.id, version: updatedContract.version, syncWork: 'Không' })), 400, 'Existing work linkage cannot be disconnected');
call(request('discipline', { eventDate: '2026-01-01', title: 'Vụ việc thử', caseStatus: 'Chờ quyết định', number: 'KL-QA' }));
dossier = W.dossier(db, e.id, true);
equal(dossier.discipline.length, 1, 'Discipline creation');
equal(W.dashboard(db, true).tasks.some(t => t.category === 'Kỷ luật cần xử lý' && t.employeeId === e.id), true, 'Unfinished discipline reminder');
call(request('discipline', { ...dossier.discipline[0], caseStatus: 'Đã hoàn tất' }));
equal(W.dossier(db, e.id, true).discipline.length, 1, 'Discipline edit updates same case');
equal(W.dashboard(db, true).tasks.some(t => t.category === 'Kỷ luật cần xử lý' && t.employeeId === e.id), false, 'Completed discipline leaves reminders');
const e2 = employee(db, 'QA002');
throws(() => call(request('contract', { ...contract, number: 'HD-BAD', predecessorId: source.id }, { employeeId: e2.id, expectedEmployeeVersion: e2.version })), 400, 'Cross-employee predecessor rejected');
throws(() => call(request('contract', { ...contract, id: source.id, version: db.record(source.id).version }, { employeeId: e2.id, expectedEmployeeVersion: e2.version })), 400, 'Cross-employee contract edit rejected');
call(request('leave', { effectiveDate: '2090-01-01', reason: 'Nghỉ tương lai', closeContracts: 'Có' }));
dossier = W.dossier(db, e.id, true);
equal([dossier.employee.status, dossier.contracts[0].state], ['Đang làm', 'Đang hiệu lực'], 'Future leave preserves current state');
call(request('leave', { effectiveDate: '2025-12-31', reason: 'Nghỉ việc thử', closeContracts: 'Có' }));
dossier = W.dossier(db, e.id, true);
equal([dossier.employee.status, dossier.contracts[0].state], ['Đã nghỉ', 'Đã chấm dứt'], 'Effective leave closes linked contracts');
equal(db.record(source.id).terminationSourceId, dossier.statuses.find(s => s.effectiveDate === '2025-12-31').id, 'Termination preserves decision source');
const safe = W.route(viewer, db, 'employees/' + e.id + '/dossier', 'GET');
equal([safe.salary, safe.discipline, safe.files, safe.employee.currentSalary, safe.employee.idNumber, safe.employee.taxCode, safe.employee.bankAccount, safe.approvals, safe.tasks], Array(9).fill(undefined), 'Viewer dossier excludes sensitive data and internal work');
equal(safe.timeline.every(t => ['contracts', 'statuses'].includes(t.kind)), true, 'Viewer timeline hides discipline and salary');
throws(() => W.route(hr, db, 'workflows', 'POST', first), 403, 'HR cannot apply directly');
throws(() => W.route(viewer, db, 'workflows', 'POST', first), 403, 'Viewer cannot apply directly');
equal(W.dashboard(db, false).tasks.every(t => t.targetKind !== 'discipline'), true, 'Viewer dashboard hides discipline');
equal(W.hash({ a: [1, 2], b: { d: 'x', c: 3 } }), W.hash({ b: { c: 3, d: 'x' }, a: [1, 2] }), 'Canonical hash ignores property order');
db.put({ id: crypto.randomUUID(), kind: 'approvals', requestId: first.requestId });
throws(() => call(first), 409, 'Proposal request IDs cannot bypass approval through direct apply');
equal(D.date('2026-02-29'), null, 'Invalid leap day rejected');
equal(D.date('2024-02-29'), '2024-02-29', 'Valid leap day accepted');
equal(D.date('2026-13-01'), null, 'Invalid month rejected');
equal(D.date('0000-01-01'), null, '.NET DateOnly minimum preserved');
equal(D.diffDays('2026-12-03', '2026-12-02'), 1, 'UTC day arithmetic');
equal(D.validate('employees', { ...e, code: 'qa002' }, db, e.id), 'Mã nhân viên đã tồn tại.', 'Employee code unique case-insensitively');
equal(D.validate('employees', { ...e, birthDate: '2090-01-01' }, db, e.id), 'Ngày sinh không được ở tương lai.', 'Future birth date rejected');
equal(D.validate('salary', { employeeId: e.id, effectiveDate: '2026-12-02', currentSalary: '1,234.56' }, db, 'new'), null, 'Invariant currency value accepted');
equal(D.validate('salary', { employeeId: e.id, effectiveDate: '2026-12-02', currentSalary: 'Infinity' }, db, 'new'), 'Giá trị currentSalary phải là số không âm.', 'Non-finite salary rejected');
equal(D.validate('contracts', { ...contract, employeeId: e.id, number: 'INDEF', type: 'Không xác định thời hạn' }, db, 'new'), 'Hợp đồng không thời hạn không có ngày kết thúc.', 'Indefinite contract cannot have end date');
equal(D.validate('contracts', { ...contract, employeeId: e.id, number: 'APPENDIX', type: 'Phụ lục', parentNumber: 'MISSING' }, db, 'new'), 'Phụ lục cần số hợp đồng gốc của cùng nhân viên.', 'Appendix requires same-employee parent');
clock = '2025-02-28';
equal(D.display({ ...e, birthDate: '2000-02-29' }, db).age, 25, 'Leap-day birthday age matches .NET AddYears February 28');
clock = '2026-12-02';
const db2 = new MemoryStore(), x = employee(db2, 'X');
const conflictPlan = W.prepare(db2, { operation: 'contract', requestId: crypto.randomUUID(), employeeId: x.id, expectedEmployeeVersion: x.version, data: contract });
db2.put({ ...conflictPlan.records[2].body, version: 9 });
throws(() => W.apply(db2, conflictPlan, 'admin'), 409, 'Late conflict in final companion is detected before first write');
equal(db2.records('contracts').length, 0, 'Late companion conflict does not partially apply contract');
const bdayEmp = employee(db2, 'BDAY', { birthDate: '1994-12-18', status: 'Tạm nghỉ', joinDate: '2024-06-02', gender: 'Nữ' });
const dispBday = D.display(bdayEmp, db2);
equal(dispBday.tenure, '2 năm 6 tháng', 'Tenure calculation matches expected Vietnamese seniority');
const newHireEmp = employee(db2, 'NEW1', { status: 'Thử việc', joinDate: '2026-12-01', gender: 'Nam' });
db2.put({ id: crypto.randomUUID(), kind: 'salary', version: 1, employeeId: bdayEmp.id, effectiveDate: '2026-01-01', currentSalary: '18000000' });
db2.put({ id: crypto.randomUUID(), kind: 'discipline', version: 1, employeeId: bdayEmp.id, recordType: 'Khen thưởng', eventDate: '2026-12-01', title: 'Khen thưởng tháng', rewardAmount: '2000000', caseStatus: 'Chờ quyết định' });
const dash2 = W.dashboard(db2, true);
equal(dash2.onLeave, 1, 'Dashboard counts on-leave employees');
equal(dash2.newHiresThisMonth, 1, 'Dashboard counts new hires in current month');
equal(dash2.totalPayroll, 30000000, 'Privileged dashboard sums current payroll (12M + 18M)');
equal(W.dashboard(db2, false).totalPayroll, undefined, 'Viewer dashboard omits totalPayroll');
equal(dash2.tenureGroups.some(g => g.name === '1 – 3 năm' && g.count >= 1), true, 'Dashboard computes tenure buckets');
equal(dash2.tasks.some(t => t.category === 'Kỷ luật cần xử lý'), false, 'Khen thưởng does not trigger discipline alert');
equal(dash2.birthdays.length, 1, 'Dashboard lists active/on-leave birthdays in current month');
equal(dash2.birthdays[0].employeeId, bdayEmp.id, 'Dashboard birthday references matching employee');
// Vietnam 2026 5-bracket PIT vs 2020 7-bracket PIT checks
equal(D.pitTax(10000000, '2026'), 500000, '2026 5-bracket PIT at 10M is 5%');
equal(D.pitTax(30000000, '2026'), 2500000, '2026 5-bracket PIT at 30M is 500k + 2M');
equal(D.pitTax(30000000, '2020'), 4350000, '2020 7-bracket PIT at 30M matches legacy formula');
equal(D.annualPitTax(120000000, '2026'), 6000000, '2026 annual 5-bracket PIT at 120M is 5%');
equal(D.personalDeduction('2026'), 15500000, '2026 personal deduction is 15.5M');
equal(D.dependentDeduction('2026'), 6200000, '2026 dependent deduction is 6.2M');
console.log(`${checks} Google domain/workflow checks passed (pure business logic, no Google service calls).`);
