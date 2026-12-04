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
console.log(`${checks} Google organization, checklist, approval, ownership and linkage checks passed (synthetic in-memory data).`);
