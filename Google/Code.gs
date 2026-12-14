/* Public HTTPS entry point. Authentication and authorization happen before
 * reading records or touching Drive. The spreadsheet itself stays private. */
function doGet() { return cloudOutput({ok:true,data:cloudHealth()}); }
function doPost(event) {
  try {
    var raw=event&&event.postData&&event.postData.contents;
    if(!raw || raw.length>29*1024*1024)fail('Yêu cầu trống hoặc quá lớn.',413);
    return cloudOutput(cloudHandle(JSON.parse(raw)));
  } catch(error) {
    return cloudOutput({ok:false,status:error.status||500,error:error.status?error.message:'Google chưa hoàn tất thao tác. Thử lại cùng yêu cầu; không tạo lại hồ sơ khi chưa xác định kết quả.'});
  }
}
function cloudOutput(value) { return ContentService.createTextOutput(JSON.stringify(value)).setMimeType(ContentService.MimeType.JSON); }
function cloudHealth() { var p=PropertiesService.getScriptProperties();return {service:'Demo Quản lý nhân sự',version:CLOUD_VERSION,mode:'google',needsSetup:!p.getProperty('SPREADSHEET_ID')||p.getProperty('SETUP_COMPLETE')!=='1',pollSeconds:15,maxFileBytes:20*1024*1024}; }
function cloudBase64Bytes(value) { try{return Utilities.base64DecodeWebSafe(value);}catch(e){fail('Mã đăng nhập Google không hợp lệ.',401);} }
function cloudBytesText(bytes) { return Utilities.newBlob(bytes).getDataAsString('UTF-8'); }
function cloudBytesBinary(bytes) { return bytes.map(function(b){return String.fromCharCode(b&255);}).join(''); }
function cloudBytesHex(bytes) { return bytes.map(function(b){return ('0'+(b&255).toString(16)).slice(-2);}).join(''); }
function cloudJwtClaims(token) {
  var clientId=PropertiesService.getScriptProperties().getProperty('GOOGLE_CLIENT_ID');
  if(!clientId)fail('Quản trị chưa cấu hình đăng nhập Google.',503);
  if(typeof token!=='string'||token.length>16000)fail('Vui lòng đăng nhập bằng Google.',401);
  var cache=CacheService.getScriptCache(),tokenKey='id:'+cloudHash(token),cached=cache.get(tokenKey),claims,current=Math.floor(Date.now()/1000);
  if(cached){claims=JSON.parse(cached);if(claims.aud===clientId&&Number(claims.exp)>current)return claims;}
  var parts=token.split('.');if(parts.length!==3)fail('Mã đăng nhập Google không hợp lệ.',401);
  var header;
  try{header=JSON.parse(cloudBytesText(cloudBase64Bytes(parts[0])));claims=JSON.parse(cloudBytesText(cloudBase64Bytes(parts[1])));}catch(error){fail('Mã đăng nhập Google không hợp lệ.',401);}
  if(header.alg!=='RS256'||typeof header.kid!=='string'||header.kid.length>200)fail('Chữ ký đăng nhập không hợp lệ.',401);
  var jwks=cache.get('google-jwks'),keys=jwks?JSON.parse(jwks):null;
  function refreshKeys(){
    var response=UrlFetchApp.fetch('https://www.googleapis.com/oauth2/v3/certs',{muteHttpExceptions:true,followRedirects:false});
    if(response.getResponseCode()!==200)fail('Chưa xác minh được tài khoản Google. Vui lòng thử lại.',503);
    var value=JSON.parse(response.getContentText());if(!Array.isArray(value.keys))fail('Phản hồi xác minh Google không hợp lệ.',503);
    var headers=response.getAllHeaders(),control=String(headers['Cache-Control']||headers['cache-control']||''),match=/max-age=(\d+)/.exec(control),ttl=Math.min(3600,match?Number(match[1]):300);
    cache.put('google-jwks',JSON.stringify(value.keys),Math.max(60,ttl));return value.keys;
  }
  if(!keys)keys=refreshKeys();
  var key=keys.filter(function(k){return k.kid===header.kid&&k.kty==='RSA'&&(!k.alg||k.alg==='RS256');})[0];
  if(!key&&jwks){keys=refreshKeys();key=keys.filter(function(k){return k.kid===header.kid&&k.kty==='RSA'&&(!k.alg||k.alg==='RS256');})[0];}
  if(!key)fail('Không xác minh được chữ ký Google.',401);
  var valid=false;
  try{
    var publicKey=forge.pki.rsa.setPublicKey(new forge.jsbn.BigInteger(cloudBytesHex(cloudBase64Bytes(key.n)),16),new forge.jsbn.BigInteger(cloudBytesHex(cloudBase64Bytes(key.e)),16));
    var digest=forge.md.sha256.create();digest.update(parts[0]+'.'+parts[1],'utf8');valid=publicKey.verify(digest.digest().bytes(),cloudBytesBinary(cloudBase64Bytes(parts[2])));
  }catch(ignore){}
  if(!valid||['accounts.google.com','https://accounts.google.com'].indexOf(claims.iss)<0||claims.aud!==clientId||(claims.azp&&claims.azp!==clientId)||!Number.isFinite(Number(claims.exp))||Number(claims.exp)<=current||Number(claims.iat)>current+120||!claims.sub||String(claims.sub).length>255||(claims.email_verified!==true&&claims.email_verified!=='true')||!cloudValidEmail(claims.email))fail('Phiên Google không hợp lệ hoặc đã hết hạn. Vui lòng đăng nhập lại.',401);
  // Cache only a signed identity; permissions are re-read from Sheets every call.
  claims={sub:String(claims.sub),email:claims.email.toLowerCase(),aud:claims.aud,exp:Number(claims.exp)};
  cache.put(tokenKey,JSON.stringify(claims),Math.min(60,Math.max(1,claims.exp-current)));return claims;
}
function cloudValidEmail(value) { return typeof value==='string'&&value.length<=254&&/^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(value); }
function cloudActive(user) { return user&&String(user.active)!=='0'&&user.active!==false; }
function cloudIdentity(db,claims,login) {
  var user=db.users.filter(function(x){return x.googleSub===claims.sub;})[0];
  if(!user)user=db.users.filter(function(x){return !x.googleSub&&String(x.email||x.username).toLowerCase()===claims.email;})[0];
  if(!cloudActive(user)||['admin','hr','viewer'].indexOf(user.role)<0)fail('Tài khoản Google này chưa được cấp quyền hoặc đã bị khóa.',403);
  if(!user.googleSub){if(!login)fail('Vui lòng đăng nhập Google trước khi đồng bộ.',401);user.googleSub=claims.sub;db.dirty.add('users');}
  return {id:user.id,username:user.username||user.email,email:user.email,role:user.role,googleSub:claims.sub};
}
function cloudHandle(envelope) {
  if(!envelope||Array.isArray(envelope)||typeof envelope!=='object')fail('Yêu cầu không hợp lệ.');
  var path=cloudString(envelope.path).replace(/^\/?api\//,'').replace(/^\//,''),method=cloudString(envelope.method||'GET').toUpperCase();
  if(['GET','POST','PUT'].indexOf(method)<0||path.length>500)fail('Phương thức không hợp lệ.');
  if(path==='health'&&method==='GET')return {ok:true,data:cloudHealth(),revision:null};
  var claims=cloudJwtClaims(envelope.token),lock=LockService.getScriptLock(),db;
  if(!lock.tryLock(25000))fail('Có người đang cập nhật. Vui lòng thử lại sau ít giây.',429);
  try{
    db=new CloudStore({light:path==='sync'&&method==='GET'});
    var ctx=cloudIdentity(db,claims,path==='login'&&method==='POST');
    if(path==='sync'&&method==='GET')return {ok:true,data:{revision:db.revision,serverTime:nowIso(),user:{id:ctx.id,username:ctx.username,role:ctx.role}},revision:db.revision};
    var body=envelope.body===undefined||envelope.body===null?{}:clone(envelope.body);
    if(typeof body!=='object'||Array.isArray(body))fail('Nội dung yêu cầu không hợp lệ.');
    var write=method!=='GET',requestId=cloudString(envelope.requestId),hash=cloudHash(cloudCanonical({path:path,method:method,body:body}));
    if(write&&path!=='login'&&path!=='logout'&&!/^[0-9a-fA-F-]{36}$/.test(requestId))fail('Thiếu mã yêu cầu để chống lưu trùng.');
    var receiptOwner='google:'+claims.sub;
    var previous=write&&requestId?db.receipt(requestId,receiptOwner,hash):null;
    if(previous!==null)return {ok:true,data:previous,revision:db.revision,replayed:true};
    var result=cloudRoute(ctx,db,path,method,body);
    if(result===undefined)fail('Chức năng chưa được hỗ trợ.',404);
    if(write&&requestId)db.addReceipt(requestId,receiptOwner,hash,result);
    db.commit();return {ok:true,data:result,revision:db.revision};
  }catch(error){if(db)db.rollbackFiles();throw error;}finally{lock.releaseLock();}
}
function cloudCan(ctx,kind,write) { return ctx.role==='admin'||ctx.role==='hr'||(!write&&['employees','contracts','statuses'].indexOf(kind)>=0); }
function cloudAdmin(ctx) { if(ctx.role!=='admin')fail('Bạn không có quyền thực hiện thao tác này.',403); }
function cloudPublic(ctx,db,row) { return Workspace.publicRecord(db,row,ctx.role!=='viewer'); }
function cloudRoute(ctx,db,path,method,body) {
  var match,result;
  if(path==='login'&&method==='POST'){db.audit(ctx.username,'Đăng nhập Google',ctx.id);return clone(ctx);}
  if(path==='logout'&&method==='POST')return {ok:true};
  if(path==='password')fail('Bản Google dùng tài khoản Google. Đổi mật khẩu trong tài khoản Google của bạn.');
  if(path==='rules'&&method==='GET')return db.rules();
  if(path==='rules'&&method==='PUT'){
    cloudAdmin(ctx);var days=Number(body.probationDays),rate=Number(body.kpiRate),warning=Number(body.warningDays);
    if(!Number.isInteger(days)||days<1||days>365||!isFinite(rate)||rate<0||rate>1||!Number.isInteger(warning)||warning<1||warning>365||['calendar','fixed'].indexOf(body.termMode)<0)fail('Cấu hình không hợp lệ.');
    var taxRegime=cloudString(body.taxRegime)||'2026';
    if(['2026','2020'].indexOf(taxRegime)<0)fail('Biểu thuế TNCN phải là 2026 (5 bậc) hoặc 2020 (7 bậc).');
    var swd=cloudString(body.standardWorkDays)?Number(body.standardWorkDays):26;
    if(!isFinite(swd)||swd<15||swd>31)fail('Ngày công chuẩn tháng phải từ 15 đến 31.');
    var wh=cloudString(body.workHoursPerDay)?Number(body.workHoursPerDay):8;
    if(!isFinite(wh)||wh<4||wh>12)fail('Số giờ làm việc/ngày phải từ 4 đến 12.');
    var cap=cloudString(body.insuranceCap)?Number(body.insuranceCap):46800000;
    if(!isFinite(cap)||cap<0)fail('Trần lương đóng BHXH phải là số không âm.');
    var lunch=cloudString(body.lunchAllowanceExempt)?Number(body.lunchAllowanceExempt):0;
    if(!isFinite(lunch)||lunch<0)fail('Phụ cấp miễn thuế TNCN phải là số không âm.');
    var value={probationDays:days,kpiRate:rate,warningDays:warning,termMode:body.termMode,taxRegime:taxRegime,standardWorkDays:swd,workHoursPerDay:wh,insuranceCap:cap,lunchAllowanceExempt:lunch};
    db.audit(ctx.username,'Cấu hình','rules',db.rules(),value);db.setRules(value);return {ok:true};
  }
  if((match=/^records\/([^/?]+)$/.exec(path))){
    var kind=match[1];if(CLOUD_PUBLIC_KINDS.indexOf(kind)<0)fail('Danh mục không hợp lệ.');if(!cloudCan(ctx,kind,method!=='GET'))fail('Bạn không có quyền truy cập danh mục này.',403);
    if(method==='GET')return Workspace.publicRecords(db,kind,ctx.role!=='viewer');
    if(method==='POST')return cloudSave(ctx,db,kind,body);
  }
  if((match=/^record\/([^/?]+)$/.exec(path))&&method==='GET'){
    var record=db.record(match[1]);if(!record)fail('Không tìm thấy bản ghi.',404);if(CLOUD_PUBLIC_KINDS.indexOf(record.kind)<0||!cloudCan(ctx,record.kind,false))fail('Bạn không có quyền truy cập bản ghi.',403);
    return ctx.role==='viewer'?cloudPublic(ctx,db,record):clone(record);
  }
  if(path==='import'&&method==='POST')return cloudImportEmployees(ctx,db,body);
  if(path==='users'&&method==='GET'){cloudAdmin(ctx);return db.users.map(function(u){return {id:u.id,username:u.username,email:u.email,role:u.role,active:u.active};});}
  if(path==='users'&&method==='POST')return cloudSaveUser(ctx,db,body);
  if(path==='audit'&&method==='GET'){cloudAdmin(ctx);return clone(db.audits.slice().sort(function(a,b){return b.stamp.localeCompare(a.stamp);}).slice(0,1000));}
  if(path==='files'&&method==='POST')return cloudUpload(ctx,db,body);
  if((match=/^files\/([^/?]+)$/.exec(path))&&method==='GET')return cloudDownload(ctx,db,match[1]);
  if(path==='backup'&&method==='GET'){
    cloudAdmin(ctx);return {format:'baolai-google-1',createdAt:nowIso(),revision:db.revision,users:db.users.map(function(x){return {id:x.id,email:x.email,username:x.username,role:x.role,active:x.active};}),records:CLOUD_KINDS.reduce(function(all,kind){return all.concat(clone(db.records(kind)));},[]),rules:db.rules(),audit:clone(db.audits)};
  }
  if(path==='migration'&&method==='POST')return cloudMigrate(ctx,db,body);
  if(path==='migration/file'&&method==='POST')return cloudStageFile(ctx,db,body);
  result=Workspace.route(ctx,db,path,method,body);if(result!==undefined)return result;
  result=Operations.route(ctx,db,path,method,body);if(result!==undefined)return result;
  return Approvals.route(ctx,db,path,method,body);
}
function cloudSave(ctx,db,kind,body) {
  if(kind==='files')fail('Tải tài liệu qua chức năng Thêm tài liệu.');
  if(ctx.role==='hr'&&['contracts','statuses','salary','discipline','leaves','overtime','advances','payroll'].indexOf(kind)>=0)fail('Nghiệp vụ này cần tạo đề xuất hoặc quyền quản trị viên.',403);
  if(ctx.role==='hr'&&kind==='attendance'&&cloudString(body.status)==='Đã chốt')fail('Chỉ quản trị viên được chốt bảng chấm công.',403);
  var id=cloudString(body.id)||uid(),old=db.record(id);
  if(!/^[0-9a-fA-F-]{36}$/.test(id))fail('ID không hợp lệ.');
  if(old&&(old.kind!==kind||String(old.version)!==String(body.version)))fail('Hồ sơ đã được người khác cập nhật. Tải lại và đối chiếu trước khi lưu.',409);
  if(old&&kind==='payroll'&&['Đã chốt','Đã chi trả'].indexOf(cloudString(old.status))>=0)fail('Bảng lương đã chốt hoặc đã chi trả không thể chỉnh sửa trực tiếp.');
  if(old&&kind==='attendance'&&cloudString(old.status)==='Đã chốt')fail('Bảng chấm công đã chốt không thể chỉnh sửa trực tiếp.');
  var error=Operations.validateAssignment(body,db,old);if(error)fail(error);error=Domain.validate(kind,body,db,id);if(error)fail(error);
  if(old&&cloudString(old.sourceRecordId))fail('Bản ghi này sinh từ nghiệp vụ liên kết. Chỉnh tại hợp đồng/quyết định nguồn.');
  if(old&&kind!=='employees'&&kind!=='candidates'&&old.employeeId!==body.employeeId)fail('Không chuyển bản ghi lịch sử sang nhân viên khác.');
  if(old&&kind==='statuses'&&(db.records('salary').some(function(x){return x.sourceRecordId===id;})||db.records('contracts').some(function(x){return x.terminationSourceId===id;})))fail('Quyết định này liên kết lương/hợp đồng. Hãy ghi nhận một nghiệp vụ điều chỉnh mới.');
  if(old&&kind==='contracts'&&(cloudString(old.workRecordId)||cloudString(old.salaryRecordId)))fail('Mở hồ sơ nhân viên và dùng chức năng sửa hợp đồng liên kết.');
  if(old&&kind==='employees'&&['department','position','status','departmentId','positionId'].some(function(k){return cloudString(old[k])!==cloudString(body[k]);}))fail('Thay đổi công việc hoặc trạng thái bằng nghiệp vụ Điều chuyển / Nghỉ việc để lưu lịch sử.');
  var value=clone(body);
  ['age','birthMonth','tenure','tenureDays','remainingDays','state','overlap','employeeName','managerName','dependentCount','annualLeaveQuota','annualLeaveUsed','annualLeaveRemaining','unreturnedAssetsCount','activeInsuranceStatus','profileCompleteness','missingSummary','monthOvertimeHours','pendingAdvanceAmount','latestReviewRating','latestReviewScore'].forEach(function(k){delete value[k];});
  value.id=id;value.kind=kind;value.version=Number(old&&old.version||0)+1;value.updatedAt=nowIso();db.put(value);
  db.audit(ctx.username,old?'Sửa '+kind:'Tạo '+kind,id,old,value);if(kind!=='employees'&&kind!=='candidates')Workspace.bumpEmployee(db,value.employeeId,ctx.username,'Cập nhật liên kết '+kind);return cloudPublic(ctx,db,value);
}
function cloudImportEmployees(ctx,db,body) {
  if(!cloudCan(ctx,'employees',true))fail('Bạn không có quyền nhập dữ liệu.',403);
  if(!Array.isArray(body.rows)||!body.rows.length||body.rows.length>5000||!/^[0-9a-fA-F-]{36}$/.test(body.batchId||''))fail('Lô nhập không hợp lệ (1–5000 hồ sơ).');
  var replay=db.audits.filter(function(x){return x.action==='Import'&&x.target===body.batchId;})[0];if(replay)return JSON.parse(replay.after_json);
  var existingCodes=Object.create(null);
  db.records('employees').forEach(function(e){var c=Domain.s(e,'code').toLowerCase();if(c)existingCodes[c]=e.id;});
  var assignmentCtx=Operations.createAssignmentContext(db), domainCtx={existingCodes:existingCodes}, prepared=[];
  body.rows.forEach(function(input,index){
    if(!input||Array.isArray(input)||typeof input!=='object')fail('Dòng '+(index+1)+' không hợp lệ.');
    var row=clone(input),id=uid(),error=Operations.validateAssignment(row,db,null,assignmentCtx);
    if(error)fail('Dòng '+(index+1)+': '+error);
    error=Domain.validate('employees',row,db,id,domainCtx);
    if(error)fail('Dòng '+(index+1)+': '+error);
    existingCodes[Domain.s(row,'code').toLowerCase()]=id;
    row.id=id;row.kind='employees';row.version=1;row.updatedAt=nowIso();
    prepared.push(row);
  });
  prepared.forEach(function(row){db.put(row);db.audit(ctx.username,'Nhập hồ sơ',row.id,'',row);});
  var result={count:prepared.length,batchId:body.batchId};db.audit(ctx.username,'Import',body.batchId,'',result);return result;
}
function cloudSaveUser(ctx,db,body) {
  cloudAdmin(ctx);var email=cloudString(body.email||body.username).toLowerCase(),role=cloudString(body.role),active=String(body.active)==='0'?0:1,id=cloudString(body.id)||uid(),old=db.users.filter(function(x){return x.id===id;})[0];
  if(!cloudValidEmail(email)||['admin','hr','viewer'].indexOf(role)<0)fail('Nhập địa chỉ Google và vai trò hợp lệ.');
  if(cloudString(body.password))fail('Không lưu mật khẩu Google trong phần mềm.');
  if(db.users.some(function(x){return x.id!==id&&String(x.email).toLowerCase()===email;}))fail('Địa chỉ Google đã được cấp quyền.');
  if(old&&old.email&&old.email!==email)fail('Email gắn với một người dùng cố định. Hãy khóa tài khoản cũ và tạo tài khoản mới khi đổi người sử dụng.');
  if(old&&old.role==='admin'&&cloudActive(old)&&(role!=='admin'||!active)&&db.users.filter(function(x){return x.role==='admin'&&cloudActive(x);}).length===1)fail('Phải còn ít nhất một quản trị viên hoạt động.');
  var row={id:id,username:email,email:email,role:role,active:active,googleSub:old&&old.email===email?old.googleSub||'':''};
  if(old)db.users[db.users.indexOf(old)]=row;else db.users.push(row);db.dirty.add('users');db.audit(ctx.username,'Quản lý tài khoản Google',id,old,row);return {ok:true,id:id};
}
function cloudUpload(ctx,db,body) {
  if(!cloudCan(ctx,'files',true))fail('Bạn không có quyền tải tài liệu.',403);
  var employee=db.record(body.employeeId),linked=body.recordId?db.record(body.recordId):null,name=cloudString(body.name).replace(/^.*[\\/]/,''),extension=(/\.([^.]+)$/.exec(name)||[])[1];
  if(!employee||employee.kind!=='employees')fail('Chọn nhân viên hợp lệ.');
  if(body.recordId&&(!linked||linked.employeeId!==body.employeeId||linked.kind==='files'))fail('Tài liệu phải liên kết tới nghiệp vụ của đúng nhân viên.');
  if(!name||name.length>240||!extension||['pdf','jpg','jpeg','png','docx','xlsx'].indexOf(extension.toLowerCase())<0)fail('Chỉ nhận PDF, JPG, PNG, DOCX hoặc XLSX.');
  if(typeof body.base64!=='string'||body.base64.length>Math.ceil(20*1024*1024/3)*4)fail('Tài liệu tối đa 20 MB.');
  var bytes;try{bytes=Utilities.base64Decode(body.base64);}catch(error){fail('Dữ liệu tài liệu không hợp lệ.');}if(!bytes.length||bytes.length>20*1024*1024)fail('Tài liệu phải từ 1 byte đến 20 MB.');
  var folderId=PropertiesService.getScriptProperties().getProperty('DRIVE_FOLDER_ID');if(!folderId)fail('Chưa cấu hình thư mục tài liệu.',503);
  var id=uid(),file=DriveApp.getFolderById(folderId).createFile(Utilities.newBlob(bytes,'application/octet-stream',id+'-'+name));db.createdFiles.push(file.getId());file.setSharing(DriveApp.Access.PRIVATE,DriveApp.Permission.NONE);
  var row={id:id,kind:'files',employeeId:body.employeeId,recordId:body.recordId||'',name:name,driveId:file.getId(),size:bytes.length,mimeType:'application/octet-stream',sha256:Utilities.computeDigest(Utilities.DigestAlgorithm.SHA_256,bytes).map(function(b){return ('0'+(b&255).toString(16)).slice(-2);}).join(''),version:1,updatedAt:nowIso()};db.put(row);db.audit(ctx.username,'Tải lên tài liệu',id,'',row);return cloudPublic(ctx,db,row);
}
function cloudDownload(ctx,db,id) {
  if(!cloudCan(ctx,'files',false))fail('Bạn không có quyền tải tài liệu.',403);var row=db.record(id);if(!row||row.kind!=='files'||!row.driveId)fail('Không tìm thấy tài liệu trên Google Drive.',404);
  var file=DriveApp.getFileById(row.driveId),parents=file.getParents(),folderId=PropertiesService.getScriptProperties().getProperty('DRIVE_FOLDER_ID'),inside=false;
  while(parents.hasNext()){if(parents.next().getId()===folderId)inside=true;}if(!inside||file.isTrashed())fail('Tài liệu không còn trong thư mục được cấp quyền.',404);
  var bytes=file.getBlob().getBytes();if(bytes.length>20*1024*1024)fail('Tài liệu vượt giới hạn 20 MB.',413);
  return {name:row.name,base64:Utilities.base64Encode(bytes),mimeType:row.mimeType||'application/octet-stream',size:bytes.length,sha256:row.sha256||''};
}
function cloudMigrate(ctx,db,body) {
  cloudAdmin(ctx);var migrationHash=cloudHash(cloudCanonical({snapshot:body.snapshot,accountEmails:body.accountEmails||{}}));
  var previous=db.audits.filter(function(r){return r.action==='Chuyển dữ liệu từ 2.x'&&r.target===body.batchId;})[0];
  if(previous){var prior=JSON.parse(previous.after_json);if(prior.hash!==migrationHash)fail('Lô chuyển đã dùng cho nội dung khác.',409);return prior;}
  if(CLOUD_KINDS.some(function(k){return db.records(k).length;}))fail('Chỉ chuyển dữ liệu vào kho Google mới, chưa có hồ sơ.',409);
  var source=body.snapshot;if(!source||source.format!==1||!Array.isArray(source.records))fail('Chọn bản sao lưu Demo Quản lý nhân sự 2.x hợp lệ.');
  var seen={},records=source.records.map(function(r){var row=typeof r.body==='string'?JSON.parse(r.body):clone(r.body||r);if(!row||!row.id||CLOUD_KINDS.indexOf(row.kind)<0||seen[row.id])fail('Bản sao có ID hoặc danh mục không hợp lệ.');seen[row.id]=true;return row;});
  var staged=db.records('staging').filter(function(r){return r.batchId===body.batchId&&r.actorId===ctx.id;});
  records.filter(function(r){return r.kind==='files';}).forEach(function(r){var f=staged.filter(function(x){return x.id===r.id;})[0];if(!f||Number(f.size)!==Number(r.size)||f.name!==r.name)fail('Chưa chuyển đủ tài liệu: '+r.name);r.driveId=f.driveId;r.sha256=f.sha256;r.mimeType='application/octet-stream';delete r.stored;});
  records.forEach(function(row){db.put(row);});
  records.forEach(function(row){if(['employees','org_departments','org_positions','candidates'].indexOf(row.kind)<0&&(!db.record(row.employeeId)||db.record(row.employeeId).kind!=='employees'))fail('Bản sao có liên kết nhân viên không hợp lệ.');});
  var config=(source.config||[]).filter(function(x){return x.id==='rules';})[0];if(config)db.setRules(typeof config.body==='string'?JSON.parse(config.body):config.body);
  // Keep stable user IDs for proposal ownership and checklist assignment.
  // Map identities explicitly; no password hashes or sessions enter Sheets.
  var mappings=body.accountEmails||{},owner=db.users.filter(function(u){return u.id===ctx.id;})[0],users=[],emails={};
  (source.users||[]).forEach(function(u){var email=cloudString(mappings[u.id]).toLowerCase();if(email&&!cloudValidEmail(email))fail('Email chuyển tài khoản không hợp lệ.');if(email&&emails[email])fail('Hai tài khoản cũ không được dùng cùng một email.');if(email)emails[email]=true;
    users.push({id:u.id,username:email||u.username,email:email,role:['admin','hr','viewer'].indexOf(u.role)>=0?u.role:'viewer',active:email?Number(u.active):0,googleSub:email===ctx.email?owner.googleSub:''});});
  if(!emails[ctx.email])users.push(clone(owner));
  if(!users.some(function(u){return u.email===ctx.email&&u.role==='admin'&&cloudActive(u);}))fail('Tài khoản Google đang chuyển dữ liệu phải tiếp tục có quyền quản trị.');
  db.users=users;db.dirty.add('users');
  (source.audit||[]).forEach(function(row){db.audits.push(clone(row));});db.dirty.add('audit');var result={count:records.length,files:records.filter(function(r){return r.kind==='files';}).length,signInAgain:true,hash:migrationHash};db.audit(ctx.username,'Chuyển dữ liệu từ 2.x',body.batchId,null,result);return result;
}
function cloudStageFile(ctx,db,body){
  cloudAdmin(ctx);
  if(!/^[0-9a-fA-F-]{36}$/.test(body.batchId||'')||!/^[0-9a-fA-F-]{36}$/.test(body.id||''))fail('Mã chuyển tài liệu không hợp lệ.');
  var name=cloudString(body.name),extension=(/\.([^.]+)$/.exec(name)||[])[1];if(!name||/[\\/]/.test(name)||name.length>240||!extension||['pdf','jpg','jpeg','png','docx','xlsx'].indexOf(extension.toLowerCase())<0)fail('Tên tài liệu không hợp lệ.');
  if(typeof body.base64!=='string'||body.base64.length>Math.ceil(20*1024*1024/3)*4)fail('Mỗi tài liệu tối đa 20 MB.');var bytes=Utilities.base64Decode(body.base64);if(!bytes.length||bytes.length>20*1024*1024)fail('Dung lượng tài liệu không hợp lệ.');
  var hash=cloudBytesHex(Utilities.computeDigest(Utilities.DigestAlgorithm.SHA_256,bytes));if(hash!==body.sha256)fail('Nội dung tài liệu không khớp bản sao.');
  var old=db.records('staging').filter(function(r){return r.batchId===body.batchId&&r.id===body.id;})[0];if(old){if((old.actorSubject?old.actorSubject!==ctx.googleSub:old.actorId!==ctx.id)||old.sha256!==hash||old.name!==name)fail('Tài liệu chuyển đã có nội dung khác.',409);return {id:body.id,staged:true};}
  if(CLOUD_KINDS.some(function(k){return db.records(k).length;}))fail('Chỉ chuyển tài liệu vào kho Google mới.',409);
  var folder=DriveApp.getFolderById(PropertiesService.getScriptProperties().getProperty('DRIVE_FOLDER_ID')),file=folder.createFile(Utilities.newBlob(bytes,'application/octet-stream',body.id+'-'+name));db.createdFiles.push(file.getId());file.setSharing(DriveApp.Access.PRIVATE,DriveApp.Permission.NONE);
  db.data.staging.push({id:body.id,batchId:body.batchId,actorId:ctx.id,actorSubject:ctx.googleSub,name:name,driveId:file.getId(),size:bytes.length,sha256:hash,stamp:nowIso()});db.dirty.add('staging');return {id:body.id,staged:true};
}
