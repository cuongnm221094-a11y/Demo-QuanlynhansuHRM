// Tests the actual Apps Script dispatcher/store and signed-token verifier.
// Only Google HTTP/storage services are simulated; no real accounts or data.
import fs from 'node:fs';
import vm from 'node:vm';
import crypto from 'node:crypto';
import assert from 'node:assert/strict';
let checks=0;
const eq=(a,b)=>{assert.deepEqual(JSON.parse(JSON.stringify(a)),JSON.parse(JSON.stringify(b)));checks++;};
const yes=x=>{assert(x);checks++;};
const copy=x=>JSON.parse(JSON.stringify(x));
const props={SPREADSHEET_ID:'test-sheet',DRIVE_FOLDER_ID:'test-folder',GOOGLE_CLIENT_ID:'test.apps.googleusercontent.com',SETUP_COMPLETE:'1'};
let grids={},commitMode='',locked=false,batches=0,jwksCalls=0;
const cache=new Map(),files=new Map();
const pair=crypto.generateKeyPairSync('rsa',{modulusLength:2048});
const jwk={...pair.publicKey.export({format:'jwk'}),kid:'test-key',alg:'RS256'};
const blob=data=>({getBytes:()=>Array.from(Buffer.from(data)),getDataAsString:()=>Buffer.from(data).toString('utf8')});
const ctx=vm.createContext({console,Utilities:{getUuid:()=>crypto.randomUUID(),formatDate:()=>new Date().toISOString().slice(0,10),DigestAlgorithm:{SHA_256:'sha256'},Charset:{UTF_8:'utf8'},computeDigest:(_,data)=>[...crypto.createHash('sha256').update(typeof data==='string'?data:Buffer.from(data)).digest()],base64Decode:v=>[...Buffer.from(v,'base64')],base64DecodeWebSafe:v=>[...Buffer.from(v,'base64url')],base64Encode:v=>Buffer.from(v).toString('base64'),newBlob:(v,type,name)=>({...blob(v),name})},
  PropertiesService:{getScriptProperties:()=>({getProperty:k=>props[k]??null,setProperty:(k,v)=>props[k]=v,setProperties:o=>Object.assign(props,o),deleteProperty:k=>delete props[k]})},
  CacheService:{getScriptCache:()=>({get:k=>cache.get(k)||null,put:(k,v)=>cache.set(k,v)})},
  UrlFetchApp:{fetch:url=>{assert.equal(url,'https://www.googleapis.com/oauth2/v3/certs');jwksCalls++;return{getResponseCode:()=>200,getContentText:()=>JSON.stringify({keys:[jwk]}),getAllHeaders:()=>({'Cache-Control':'max-age=300'})};}},
  LockService:{getScriptLock:()=>({tryLock:()=>!locked,releaseLock:()=>{}})},
  ContentService:{MimeType:{JSON:'json'},createTextOutput:t=>({text:t,setMimeType(){return this;}})},
  DriveApp:{Access:{PRIVATE:'private'},Permission:{NONE:'none'},getFolderById:id=>{assert.equal(id,'test-folder');return{createFile:b=>{const fid=crypto.randomUUID();const f={getId:()=>fid,setSharing:()=>{},setTrashed:v=>f.trashed=v,isTrashed:()=>!!f.trashed,getBlob:()=>blob(b.getBytes()),getParents:()=>{let n=0;return{hasNext:()=>n===0,next:()=>{n++;return{getId:()=>id};}};}};files.set(fid,f);return f;}};},getFileById:id=>{if(!files.has(id))throw Error('No file');return files.get(id);}},
  Sheets:{Spreadsheets:{Values:{batchGet:(id,{ranges})=>({valueRanges:ranges.map(r=>({values:copy(grids[r.slice(1,r.lastIndexOf("'"))]||[])}))})},batchUpdate:({requests},id)=>{batches++;if(commitMode==='before'){commitMode='';throw Error('Network before commit');}const next=copy(grids);const idToTitle=Object.create(null);const currentMap=JSON.parse(props.SHEET_IDS||'{}');Object.keys(currentMap).forEach(k=>idToTitle[currentMap[k]]=ctx.CLOUD_TABLES[k]);for(const req of requests){if(req.addSheet){const p=req.addSheet.properties;idToTitle[p.sheetId]=p.title;next[p.title]=next[p.title]||[];continue;}if(!req.updateCells)continue;const u=req.updateCells;const title=idToTitle[u.range.sheetId];if(!title)throw Error('Unknown sheetId '+u.range.sheetId);next[title]=u.rows.map(row=>row.values.map(c=>{const v=c.userEnteredValue;return v.stringValue??v.numberValue??v.boolValue??'';}));}grids=next;if(commitMode==='after'){commitMode='';throw Error('Response lost after commit');}return{};}}}
});
try {for(const name of ['Forge.gs','Store.gs','Domain.gs','Workspace.gs','Operations.gs','Approvals.gs','Code.gs'])vm.runInContext(fs.readFileSync(new URL('../Google/'+name,import.meta.url),'utf8'),ctx,{filename:name});}catch(e){console.error('Load failed: '+e.message);process.exit(1);}
const map={};Object.keys(ctx.CLOUD_TABLES).forEach((k,i)=>map[k]=i+1);props.SHEET_IDS=JSON.stringify(map);
const admin={id:crypto.randomUUID(),username:'owner@gmail.com',email:'owner@gmail.com',role:'admin',active:1,googleSub:'google-owner'};
const hr={id:crypto.randomUUID(),username:'hr@gmail.com',email:'hr@gmail.com',role:'hr',active:1,googleSub:'google-hr'};
const viewer={id:crypto.randomUUID(),username:'viewer@gmail.com',email:'viewer@gmail.com',role:'viewer',active:1,googleSub:'google-viewer'};
function rawTable(kind,rows){const cols=ctx.cloudColumns(rows);grids[ctx.CLOUD_TABLES[kind]]=[cols,...rows.map(r=>cols.map(k=>{const v=ctx.cloudCell(r[k]).userEnteredValue;return v.stringValue??v.numberValue??v.boolValue??'';}))];}
Object.keys(map).forEach(k=>rawTable(k,[]));rawTable('users',[admin,hr,viewer]);rawTable('meta',[{id:'revision',value:'0'}]);
function token(user,extra={}){const ts=Math.floor(Date.now()/1000);const claims={sub:user.googleSub,email:user.email,email_verified:true,aud:props.GOOGLE_CLIENT_ID,iss:'https://accounts.google.com',iat:ts,exp:ts+3600,...extra};const h=Buffer.from(JSON.stringify({alg:'RS256',kid:'test-key'})).toString('base64url'),p=Buffer.from(JSON.stringify(claims)).toString('base64url'),data=h+'.'+p;return data+'.'+crypto.sign('RSA-SHA256',Buffer.from(data),pair.privateKey).toString('base64url');}
const tokens={admin:token(admin),hr:token(hr),viewer:token(viewer)};
function request(who,path,method='GET',body={},requestId=crypto.randomUUID()){const output=ctx.doPost({postData:{contents:JSON.stringify({path,method,body,requestId,token:tokens[who]??who})}});return JSON.parse(output.text);}
function ok(result){if(!result.ok)throw Error(result.error+' ['+result.status+']');checks++;return result.data;}
function bad(result,status){eq(result.ok,false);eq(result.status,status);}
eq(ok(request('', 'health')).version,'3.0.0');bad(request('', 'records/employees'),401);bad(request(token(admin,{aud:'evil.apps.googleusercontent.com'}),'sync'),401);bad(request(token(admin,{exp:1}),'sync'),401);
const forged=tokens.admin.split('.');forged[1]=Buffer.from(JSON.stringify({sub:'google-owner',email:admin.email,aud:props.GOOGLE_CLIENT_ID,iss:'https://accounts.google.com',exp:9999999999,email_verified:true})).toString('base64url');bad(request(forged.join('.'),'sync'),401);
bad(request(token({...admin,googleSub:'outsider',email:'outside@gmail.com'}),'sync'),403);
eq(ok(request('admin','login','POST')).id,admin.id);eq(ok(request('hr','sync')).revision,ctx.cloudRows(grids[ctx.CLOUD_TABLES.meta])[0].value);yes(jwksCalls===1);
bad(request('viewer','users'),403);bad(request('viewer','records/files'),403);
for(const restricted of ['dependents','leaves','attendance','overtime','advances','assets','insurance','training','reviews','payroll','candidates'])bad(request('viewer','records/'+restricted),403);
const body={code:'A001',name:'Nhân viên mẫu',status:'Đang làm',notes:'=IMPORTRANGE("bad", "A1")'};
const createId=crypto.randomUUID();const first=ok(request('admin','records/employees','POST',body,createId));eq(first.notes,body.notes);eq(ok(request('admin','records/employees','POST',body,createId)).id,first.id);eq(ok(request('admin','records/employees')).length,1);
bad(request('admin','records/employees','POST',{...body,name:'Khác'},createId),409);
const edit={...first,name:'Đã cập nhật'};ok(request('hr','records/employees','POST',edit));bad(request('admin','records/employees','POST',{...first,name:'Ghi đè'}),409);
bad(request('viewer','records/employees','POST',body),403);bad(request('hr','records/salary','POST',{employeeId:first.id,effectiveDate:'2026-12-02'}),403);
bad(request('hr','records/leaves','POST',{employeeId:first.id,leaveType:'Phép năm',startDate:'2026-12-02',endDate:'2026-12-02'}),403);
bad(request('hr','records/overtime','POST',{employeeId:first.id,workDate:'2026-12-02',otType:'Ngày thường (150%)',hours:'2'}),403);
bad(request('hr','records/advances','POST',{employeeId:first.id,requestDate:'2026-12-02',deductPeriod:'2026-12',amount:'1000000'}),403);
bad(request('hr','records/attendance','POST',{employeeId:first.id,period:'2026-12',workedDays:'26',status:'Đã chốt'}),403);
bad(request('hr','records/payroll','POST',{employeeId:first.id,period:'2026-12'}),403);
const before=ok(request('admin','sync')).revision;commitMode='before';const failId=crypto.randomUUID();bad(request('admin','records/employees','POST',{...body,code:'A002'},failId),500);eq(ok(request('admin','sync')).revision,before);eq(ok(request('admin','records/employees')).length,1);ok(request('admin','records/employees','POST',{...body,code:'A002'},failId));
commitMode='after';const lostId=crypto.randomUUID();bad(request('admin','records/employees','POST',{...body,code:'A003'},lostId),500);const recovered=ok(request('admin','records/employees','POST',{...body,code:'A003'},lostId));yes(recovered.id);eq(ok(request('admin','records/employees')).length,3);
locked=true;bad(request('admin','records/employees','POST',{...body,code:'BLOCK'}),429);locked=false;eq(ok(request('admin','records/employees')).length,3);
const importRows=Array.from({length:497},(_,i)=>({code:'B'+String(i).padStart(4,'0'),name:'Nhân viên thử '+i,status:'Đang làm'}));ok(request('admin','import','POST',{batchId:crypto.randomUUID(),rows:importRows}));eq(ok(request('hr','records/employees')).length,500);
const oldCount=ok(request('admin','records/employees')).length;bad(request('admin','import','POST',{batchId:crypto.randomUUID(),rows:[{code:'NEW',name:'Tạm',status:'Đang làm'},{...body}]}),400);eq(ok(request('admin','records/employees')).length,oldCount);
const fileBody={employeeId:first.id,name:'hop-dong.pdf',base64:Buffer.from('synthetic pdf').toString('base64')};const fileId=crypto.randomUUID();const attached=ok(request('admin','files','POST',fileBody,fileId));eq(ok(request('hr','files/'+attached.id)).base64,fileBody.base64);eq(ok(request('admin','files','POST',fileBody,fileId)).id,attached.id);eq(files.size,1);bad(request('viewer','files/'+attached.id),403);
const records=ok(request('admin','records/employees'));const employee=records.find(r=>r.id===first.id);
const proposal=ok(request('hr','approvals','POST',{operation:'salary',requestId:crypto.randomUUID(),employeeId:first.id,expectedEmployeeVersion:employee.version,data:{effectiveDate:'2026-12-02',currentSalary:'10000000',baseSalary:'7000000',kpi:'2000000',allowance:'1000000'}}));
yes(proposal.id);eq(ok(request('hr','records/salary')).length,0);const approval=ok(request('admin','approvals'));yes(approval.some(x=>x.id===proposal.id));
ok(request('admin','approvals/'+proposal.id+'/decision','POST',{version:proposal.version,decision:'approve',comment:''}));eq(ok(request('hr','records/salary')).length,1);yes(!('currentSalary' in ok(request('viewer','records/employees'))[0]));
const backup=ok(request('admin','backup'));eq(backup.format,'baolai-google-1');yes(backup.records.some(r=>r.kind==='files'));yes(!JSON.stringify(backup).includes('refresh_token'));
bad(request('admin','users','POST',{...admin,username:'replacement@gmail.com',email:'replacement@gmail.com'}),400);
ok(request('admin','users','POST',{...hr,active:'0'}));bad(request('hr','sync'),403);
const db=new ctx.CloudStore();const encoded=ctx.cloudRows([['id','text','nested'],['x',ctx.cloudCell('__JSON__literal').userEnteredValue.stringValue,ctx.cloudCell({a:1}).userEnteredValue.stringValue]]);eq(encoded[0].text,'__JSON__literal');eq(encoded[0].nested,{a:1});
assert.throws(()=>ctx.cloudRows([['id','id'],['x','y']]));checks++;
// Backward compatibility: legacy v3.6/v4.0 spreadsheet missing optional v4.0/v5.0 tabs reads cleanly and auto-creates tabs on first write.
const legacySheetMap=JSON.parse(props.SHEET_IDS);
for(const opt of ctx.CLOUD_OPTIONAL_KINDS){delete legacySheetMap[opt];delete grids[ctx.CLOUD_TABLES[opt]];}
props.SHEET_IDS=JSON.stringify(legacySheetMap);
eq(ok(request('admin','records/candidates')).length,0);
eq(ok(request('admin','records/attendance')).length,0);
eq(ok(request('admin','records/overtime')).length,0);
eq(ok(request('admin','records/advances')).length,0);
const savedCand=ok(request('admin','records/candidates','POST',{fullName:'Ứng viên nâng cấp',appliedDate:'2026-12-02',stage:'Mới ứng tuyển'}));
yes(savedCand.id);
yes(JSON.parse(props.SHEET_IDS).candidates!==undefined);
eq(ok(request('admin','records/candidates')).length,1);
const savedOt=ok(request('admin','records/overtime','POST',{employeeId:first.id,workDate:'2026-12-02',otType:'Ngày thường (150%)',hours:'3',status:'Đã duyệt'}));
yes(savedOt.id);
yes(JSON.parse(props.SHEET_IDS).overtime!==undefined);
eq(ok(request('admin','records/overtime')).length,1);
// Restore full map before migration test
Object.keys(ctx.CLOUD_TABLES).forEach((k,i)=>map[k]=i+1);props.SHEET_IDS=JSON.stringify(map);
// Migrate an old ZIP snapshot with attached documents and stable user IDs.
Object.keys(map).forEach(k=>rawTable(k,[]));rawTable('users',[admin]);rawTable('meta',[{id:'revision',value:'0'}]);
const oldAdmin=crypto.randomUUID(),oldEmp=crypto.randomUUID(),oldFile=crypto.randomUUID(),migrationBatch=crypto.randomUUID();
const legacyEmployee={id:oldEmp,kind:'employees',version:3,code:'OLD001',name:'Hồ sơ từ bản cũ',status:'Đang làm'};
const document=Buffer.from('original legacy document');const legacyFile={id:oldFile,kind:'files',version:1,employeeId:oldEmp,name:'cu.pdf',stored:oldFile+'.pdf',size:document.length};
const legacy={format:1,users:[{id:oldAdmin,username:'oldadmin',hash:'do-not-store-password-hash',role:'admin',active:1}],records:[legacyEmployee,legacyFile].map(r=>({id:r.id,kind:r.kind,body:JSON.stringify(r)})),config:[],audit:[]};
const migrateBody={snapshot:legacy,batchId:migrationBatch,accountEmails:{[oldAdmin]:admin.email}};
bad(request('admin','migration','POST',migrateBody),400);eq(ok(request('admin','records/employees')).length,0);
const stageBody={id:oldFile,batchId:migrationBatch,name:'cu.pdf',base64:document.toString('base64'),sha256:crypto.createHash('sha256').update(document).digest('hex')};
ok(request('admin','migration/file','POST',stageBody));ok(request('admin','migration/file','POST',stageBody));
commitMode='after';const migrateRequest=crypto.randomUUID();bad(request('admin','migration','POST',migrateBody,migrateRequest),500);
eq(ok(request('admin','migration','POST',migrateBody,migrateRequest)).count,2);
eq(ok(request('admin','login','POST')).id,oldAdmin);eq(ok(request('admin','record/'+oldEmp)).version,3);eq(ok(request('admin','files/'+oldFile)).base64,document.toString('base64'));
yes(!JSON.stringify(grids).includes('do-not-store-password-hash'));
ok(request('admin','migration/file','POST',stageBody));eq(ok(request('admin','migration','POST',migrateBody)).count,2);
bad(request('admin','migration','POST',{...migrateBody,accountEmails:{[oldAdmin]:'new@gmail.com'}}),409);
console.log(`${checks} Google cloud-store/auth/atomicity/Drive/migration/API checks passed; 500 synthetic employees; no live Google calls.`);
