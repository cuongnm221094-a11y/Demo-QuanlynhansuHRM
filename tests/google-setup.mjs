// Exercises the real Apps Script setup/restore/store with isolated Google mocks.
// Synthetic data only; no network, credentials, user files, or live Google calls.
import fs from 'node:fs';
import vm from 'node:vm';
import crypto from 'node:crypto';
import assert from 'node:assert/strict';

const copy=x=>JSON.parse(JSON.stringify(x));
let checks=0, cases=0, failures=0;
const eq=(a,b)=>{assert.deepEqual(copy(a),copy(b));checks++;};
const yes=x=>{assert(x);checks++;};
const throws=(fn,pattern)=>{assert.throws(fn,pattern);checks++;};
function test(name,run){cases++;try{run();console.log('PASS '+name);}catch(error){failures++;console.error('FAIL '+name+': '+error.message);}}

function harness(){
  const state={props:{GOOGLE_CLIENT_ID:'synthetic.apps.googleusercontent.com'},owner:'owner@gmail.com',grids:{},files:new Map(),folders:new Map(),createdSheets:0,batches:0,backupCount:0,fileReads:0,fail:'',held:false,releaseCount:0};
  let ctx;
  const once=point=>{if(state.fail===point){state.fail='';throw Error('Simulated '+point);}};
  const iterator=items=>{let index=0;return{hasNext:()=>index<items.length,next:()=>items[index++]};};
  function file(id,text='',parents=[]){
    const f={id,text,parents,trashed:false,sharing:null,getId:()=>id,getBlob:()=>({getDataAsString:()=>f.text}),getParents:()=>iterator(f.parents.map(pid=>({getId:()=>pid}))),isTrashed:()=>f.trashed,setSharing:(access,permission)=>{f.sharing=[access,permission];return f;},moveTo:folder=>{once('moveTo');f.parents=[folder.getId()];return f;}};
    state.files.set(id,f);return f;
  }
  function folder(id){
    const f={getId:()=>id,sharing:null,setSharing:(access,permission)=>{f.sharing=[access,permission];return f;},createFile:(name,text,mime)=>{state.backupCount++;return file('backup-'+state.backupCount,text,[id]);}};
    state.folders.set(id,f);return f;
  }
  ctx=vm.createContext({console:{log:()=>{}},MimeType:{PLAIN_TEXT:'text/plain'},Utilities:{getUuid:()=>crypto.randomUUID(),formatDate:()=>new Date().toISOString().slice(0,10),DigestAlgorithm:{SHA_256:'sha256'},Charset:{UTF_8:'utf8'},computeDigest:(_,value)=>[...crypto.createHash('sha256').update(typeof value==='string'?value:Buffer.from(value)).digest()]},
    Session:{getEffectiveUser:()=>({getEmail:()=>state.owner})},
    PropertiesService:{getScriptProperties:()=>({getProperty:key=>state.props[key]??null,setProperties:values=>Object.assign(state.props,values),setProperty:(key,value)=>{if(key==='SETUP_COMPLETE'&&value==='1')once('completeProperty');state.props[key]=value;},deleteProperty:key=>delete state.props[key]})},
    LockService:{getScriptLock:()=>({waitLock:()=>{if(state.held)throw Error('Lock busy');state.held=true;},releaseLock:()=>{state.held=false;state.releaseCount++;}})},
    DriveApp:{Access:{PRIVATE:'private'},Permission:{NONE:'none'},createFolder:()=>folder('folder-'+(state.folders.size+1)),getFolderById:id=>{if(!state.folders.has(id))throw Error('Missing folder');return state.folders.get(id);},getFileById:id=>{state.fileReads++;if(!state.files.has(id))throw Error('Missing file');return state.files.get(id);}},
    Sheets:{Spreadsheets:{create:input=>{state.createdSheets++;const id='sheet-'+state.createdSheets;state.grids[id]={};for(const definition of input.sheets)state.grids[id][definition.properties.title]=[];file(id);return{spreadsheetId:id};},Values:{batchGet:(id,{ranges})=>({valueRanges:ranges.map(range=>({values:copy(state.grids[id]?.[range.slice(1,range.lastIndexOf("'"))]||[])}))})},batchUpdate:({requests},id)=>{state.batches++;once('beforeCommit');const next=copy(state.grids[id]);const map=JSON.parse(state.props.SHEET_IDS);for(const request of requests){if(!request.updateCells)continue;const update=request.updateCells,kind=Object.keys(map).find(key=>map[key]===update.range.sheetId);next[ctx.CLOUD_TABLES[kind]]=update.rows.map(row=>row.values.map(cell=>{const value=cell.userEnteredValue;return value.stringValue??value.numberValue??value.boolValue??'';}));}state.grids[id]=next;once('afterCommit');return{};}}}
  });
  for(const name of ['Store.gs','Code.gs','Setup.gs'])vm.runInContext(fs.readFileSync(new URL('../Google/'+name,import.meta.url),'utf8'),ctx,{filename:name});
  const rows=kind=>ctx.cloudRows(state.grids[state.props.SPREADSHEET_ID]?.[ctx.CLOUD_TABLES[kind]]||[]);
  const table=(kind,records)=>{const cols=ctx.cloudColumns(records);state.grids[state.props.SPREADSHEET_ID][ctx.CLOUD_TABLES[kind]]=[cols,...records.map(record=>cols.map(key=>{const value=ctx.cloudCell(record[key]).userEnteredValue;return value.stringValue??value.numberValue??value.boolValue??'';}))];};
  function initialize(){ctx.setupNewWorkspace();return state.props.SPREADSHEET_ID;}
  function snapshot(overrides={}){return{format:'baolai-google-1',createdAt:new Date().toISOString(),users:copy(rows('users')).map(({googleSub,...user})=>user),records:[{id:'synthetic-employee',kind:'employees',version:2,code:'TEST001',name:'Synthetic employee',status:'Đang làm'}],rules:{probationDays:60,kpiRate:0.3,warningDays:60,termMode:'fixed'},audit:[],...overrides};}
  function configureRestore(value){file('restore-json',JSON.stringify(value),[state.props.DRIVE_FOLDER_ID]);state.props.RESTORE_SNAPSHOT_FILE_ID='restore-json';}
  return{state,ctx,file,rows,table,initialize,snapshot,configureRestore};
}

test('setup rejects missing OAuth config and unknown owner without creating files',()=>{
  const h=harness();delete h.state.props.GOOGLE_CLIENT_ID;throws(()=>h.ctx.setupNewWorkspace(),/GOOGLE_CLIENT_ID/);eq(h.state.createdSheets,0);eq(h.state.folders.size,0);yes(!h.state.held);
  h.state.props.GOOGLE_CLIENT_ID='test.apps.googleusercontent.com';h.state.owner='';throws(()=>h.ctx.setupNewWorkspace(),/chủ sở hữu/);eq(h.state.folders.size,0);yes(!h.state.held);
});
test('fresh setup creates private workspace, all modules, admin and schema once',()=>{
  const h=harness();h.initialize();eq(h.state.props.SETUP_COMPLETE,'1');eq(h.state.createdSheets,1);eq(h.state.folders.size,1);eq(Object.keys(h.state.grids[h.state.props.SPREADSHEET_ID]).length,Object.keys(h.ctx.CLOUD_TABLES).length);eq(h.state.files.get(h.state.props.SPREADSHEET_ID).parents,[h.state.props.DRIVE_FOLDER_ID]);eq(h.state.files.get(h.state.props.SPREADSHEET_ID).sharing,['private','none']);eq(h.state.folders.get(h.state.props.DRIVE_FOLDER_ID).sharing,['private','none']);
  eq(h.rows('users').length,1);eq(h.rows('users')[0].email,'owner@gmail.com');eq(h.rows('users')[0].role,'admin');eq(h.rows('meta').find(x=>x.id==='schema').value,1);eq(h.rows('audit').length,1);yes(!h.state.held);
  throws(()=>h.ctx.setupNewWorkspace(),/Đã có kho/);eq(h.state.createdSheets,1);eq(h.state.folders.size,1);
});
for(const point of ['beforeCommit','afterCommit','completeProperty'])test('setup safely resumes '+point,()=>{
  const h=harness();h.state.fail=point;throws(()=>h.ctx.setupNewWorkspace(),/Simulated/);eq(h.state.props.SETUP_COMPLETE,'0');const sheet=h.state.props.SPREADSHEET_ID;yes(sheet);yes(!h.state.held);const batches=h.state.batches;
  h.ctx.finishWorkspaceSetup();eq(h.state.props.SPREADSHEET_ID,sheet);eq(h.state.createdSheets,1);eq(h.state.folders.size,1);eq(h.state.props.SETUP_COMPLETE,'1');eq(h.rows('users').length,1);eq(h.rows('audit').length,1);eq(h.state.batches,batches+(point==='beforeCommit'?1:0));
});
test('only owner may finish setup; existing business rows cannot be overwritten',()=>{
  const h=harness();h.state.fail='beforeCommit';throws(()=>h.ctx.setupNewWorkspace(),/Simulated/);const before=copy(h.state.grids);h.state.owner='other@gmail.com';throws(()=>h.ctx.finishWorkspaceSetup(),/Chỉ chủ/);eq(h.state.grids,before);yes(!h.state.held);
  h.state.owner='owner@gmail.com';h.table('employees',[{id:'existing',kind:'employees',name:'Existing'}]);const existing=copy(h.state.grids);throws(()=>h.ctx.finishWorkspaceSetup(),/đã có dữ liệu/);eq(h.state.grids,existing);eq(h.state.props.SETUP_COMPLETE,'0');
});
test('restore keeps an original backup and atomically replaces records and receipts',()=>{
  const h=harness();h.initialize();h.table('employees',[{id:'old',kind:'employees',code:'OLD'}]);h.table('requests',[{id:'old-receipt',actorId:'google:test',hash:'x',result:{ok:true}}]);const revision=h.rows('meta').find(x=>x.id==='revision').value;
  h.file('attachment','synthetic document',[h.state.props.DRIVE_FOLDER_ID]);const value=h.snapshot();value.records.push({id:'synthetic-file',kind:'files',employeeId:'synthetic-employee',driveId:'attachment',name:'sample.txt'});h.configureRestore(value);eq(h.ctx.restoreGoogleSnapshot().restored,2);
  eq(h.rows('employees')[0].id,'synthetic-employee');eq(h.rows('files')[0].driveId,'attachment');eq(h.rows('requests').length,0);yes(h.rows('meta').find(x=>x.id==='revision').value!==revision);eq(h.rows('audit').at(-1).action,'Khôi phục dữ liệu Google');eq(h.state.backupCount,1);eq(JSON.parse(h.state.files.get('backup-1').text).records[0].id,'old');yes(!h.state.props.RESTORE_SNAPSHOT_FILE_ID);yes(!h.state.held);
});
test('non-owner restore is rejected before reading Drive',()=>{
  const h=harness();h.initialize();h.configureRestore(h.snapshot());h.state.owner='other@gmail.com';const before=copy(h.state.grids),reads=h.state.fileReads;throws(()=>h.ctx.restoreGoogleSnapshot(),/Chỉ chủ sở hữu/);eq(h.state.fileReads,reads);eq(h.state.backupCount,0);eq(h.state.grids,before);yes(!h.state.held);
});
for(const [name,change,pattern] of [
  ['bad format',s=>s.format='legacy',/không hợp lệ/],
  ['duplicate record IDs',s=>s.records.push({...s.records[0]}),/Mã bản ghi/],
  ['unknown module',s=>s.records[0].kind='unknown',/danh mục/],
  ['missing owner',s=>s.users=[],/quản trị chủ kho/],
  ['disabled owner',s=>s.users[0].active=0,/quản trị chủ kho/],
])test('invalid snapshot rejected without changing Sheets: '+name,()=>{
  const h=harness();h.initialize();const value=h.snapshot();change(value);h.configureRestore(value);const before=copy(h.state.grids),batches=h.state.batches;throws(()=>h.ctx.restoreGoogleSnapshot(),pattern);eq(h.state.grids,before);eq(h.state.batches,batches);yes(h.state.props.RESTORE_SNAPSHOT_FILE_ID);yes(!h.state.held);
});
for(const [name,parent,trashed] of [['outside folder','foreign-folder',false],['in trash',null,true]])test('restore refuses attachment '+name,()=>{
  const h=harness();h.initialize();h.file('bad-attachment','test',[parent??h.state.props.DRIVE_FOLDER_ID]).trashed=trashed;const value=h.snapshot();value.records.push({id:'file-1',kind:'files',employeeId:'synthetic-employee',driveId:'bad-attachment'});h.configureRestore(value);const before=copy(h.state.grids);throws(()=>h.ctx.restoreGoogleSnapshot(),/đính kèm/);eq(h.state.grids,before);yes(!h.state.held);
});
test('restore commit failure preserves previous data and recovery backup',()=>{
  const h=harness();h.initialize();h.table('employees',[{id:'old',kind:'employees',code:'OLD'}]);h.configureRestore(h.snapshot());const before=copy(h.state.grids);h.state.fail='beforeCommit';throws(()=>h.ctx.restoreGoogleSnapshot(),/beforeCommit/);eq(h.state.grids,before);eq(h.state.backupCount,1);eq(JSON.parse(h.state.files.get('backup-1').text).records[0].id,'old');yes(h.state.props.RESTORE_SNAPSHOT_FILE_ID);yes(!h.state.held);
});

// Regressions for failures discovered while reviewing setup/restore.
test('setup can resume a Drive move failure without creating a second Sheet',()=>{
  const h=harness();h.state.fail='moveTo';throws(()=>h.ctx.setupNewWorkspace(),/moveTo/);yes(h.state.props.SPREADSHEET_ID);h.ctx.finishWorkspaceSetup();eq(h.state.createdSheets,1);eq(h.state.folders.size,1);eq(h.state.props.SETUP_COMPLETE,'1');eq(h.state.files.get(h.state.props.SPREADSHEET_ID).parents,[h.state.props.DRIVE_FOLDER_ID]);
});
test('invalid restore is validated before creating any recovery file',()=>{
  const h=harness();h.initialize();const value=h.snapshot({users:[]});h.configureRestore(value);throws(()=>h.ctx.restoreGoogleSnapshot(),/quản trị chủ kho/);eq(h.state.backupCount,0);
});
test('restore preserves existing Google identity binding for same account ID and email',()=>{
  const h=harness();h.initialize();const owner=h.rows('users')[0];h.table('users',[{...owner,googleSub:'stable-google-subject'}]);const value=h.snapshot();value.users[0].googleSub='snapshot-cannot-change-identity';value.users[0].hash='old-password-must-not-return';h.configureRestore(value);h.ctx.restoreGoogleSnapshot();eq(h.rows('users')[0].googleSub,'stable-google-subject');yes(!JSON.stringify(h.rows('users')).includes('old-password-must-not-return'));
});
test('restore keeps revoked roles and disabled users, plus accounts added after backup',()=>{
  const h=harness();h.initialize();const owner=h.rows('users')[0];const disabled={id:'disabled-user',username:'disabled@gmail.com',email:'disabled@gmail.com',role:'viewer',active:0,googleSub:'stable-disabled'};const added={id:'new-current-user',username:'new@gmail.com',email:'new@gmail.com',role:'hr',active:1,googleSub:'stable-new'};h.table('users',[owner,disabled,added]);
  const value=h.snapshot();value.users=value.users.filter(u=>u.id!==added.id);const stale=value.users.find(u=>u.id===disabled.id);stale.role='admin';stale.active=1;value.users.push({id:'old-removed-user',username:'old@gmail.com',email:'old@gmail.com',role:'admin',active:1,googleSub:'old-identity'});h.configureRestore(value);h.ctx.restoreGoogleSnapshot();
  const users=h.rows('users'),stillDisabled=users.find(u=>u.id===disabled.id);eq(stillDisabled.role,'viewer');eq(stillDisabled.active,0);eq(stillDisabled.googleSub,'stable-disabled');eq(users.find(u=>u.id===added.id),added);eq(users.find(u=>u.id==='old-removed-user').active,0);eq(users.find(u=>u.id==='old-removed-user').googleSub,'');
});
for(const [name,mutate] of [
  ['same ID with different email',(s,user)=>{s.users.find(u=>u.id===user.id).email='different@gmail.com';}],
  ['same email with different ID',(s,user)=>{s.users.find(u=>u.id===user.id).id='different-id';}],
  ['duplicate user IDs',(s,user)=>{s.users.push({...user,email:'duplicate@gmail.com'});}],
  ['duplicate email addresses',(s,user)=>{s.users.push({...user,id:'duplicate-id'});}],
  ['invalid account role',(s,user)=>{s.users.find(u=>u.id===user.id).role='superadmin';}],
])test('restore rejects ambiguous identities: '+name,()=>{
  const h=harness();h.initialize();const owner=h.rows('users')[0],user={id:'existing-user',username:'existing@gmail.com',email:'existing@gmail.com',role:'hr',active:1,googleSub:'google-existing'};h.table('users',[owner,user]);const value=h.snapshot();mutate(value,user);h.configureRestore(value);const before=copy(h.state.grids);throws(()=>h.ctx.restoreGoogleSnapshot(),/tài khoản|Tài khoản|danh tính|Email/);eq(h.state.grids,before);eq(h.state.backupCount,0);yes(!h.state.held);
});
test('restore rejects invalid rules rather than persisting unusable configuration',()=>{
  const h=harness();h.initialize();const value=h.snapshot({rules:{probationDays:-1,kpiRate:5,warningDays:0,termMode:'unknown'}});h.configureRestore(value);const before=copy(h.state.grids);throws(()=>h.ctx.restoreGoogleSnapshot(),/Cấu hình|Quy tắc|quy tắc/);eq(h.state.grids,before);eq(h.state.backupCount,0);
});
test('restore rejects invalid audit before creating a recovery file',()=>{
  const h=harness();h.initialize();h.configureRestore(h.snapshot({audit:{bad:'shape'}}));const before=copy(h.state.grids);throws(()=>h.ctx.restoreGoogleSnapshot(),/Cấu hình|nhật ký/);eq(h.state.grids,before);eq(h.state.backupCount,0);
});
console.log(`${checks} setup/restore assertions across ${cases} scenarios; ${failures} failed scenarios; no live Google calls.`);
if(failures)process.exitCode=1;
