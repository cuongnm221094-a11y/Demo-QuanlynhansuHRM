/* Run only from the Apps Script editor as the workspace owner. Never exposed
 * through doPost. Existing workspaces are never replaced by setup. */
function setupNewWorkspace() {
  var lock=LockService.getScriptLock();lock.waitLock(30000);
  try {
    var props=PropertiesService.getScriptProperties();
    if(props.getProperty('SETUP_COMPLETE')==='1')throw new Error('Đã có kho dữ liệu. Chạy workspaceInformation để xem thông tin; không tạo lại.');
    var clientId=props.getProperty('GOOGLE_CLIENT_ID');
    if(!clientId||!clientId.endsWith('.apps.googleusercontent.com'))throw new Error('Thêm Script property GOOGLE_CLIENT_ID từ cấu hình OAuth Desktop app trước.');
    var owner=Session.getEffectiveUser().getEmail().toLowerCase();
    if(!cloudValidEmail(owner))throw new Error('Không xác định được chủ sở hữu. Chạy trực tiếp từ trình chỉnh sửa bằng Gmail của quản trị.');
    var savedOwner=props.getProperty('WORKSPACE_OWNER');
    if(savedOwner&&savedOwner!==owner)throw new Error('Chỉ chủ kho dữ liệu được hoàn tất thiết lập.');
    if(!savedOwner&&(props.getProperty('SPREADSHEET_ID')||props.getProperty('DRIVE_FOLDER_ID')))throw new Error('Kho đã có mã dữ liệu nhưng thiếu chủ sở hữu. Kiểm tra cấu hình trước khi tiếp tục.');
    props.setProperties({WORKSPACE_OWNER:owner,SETUP_COMPLETE:'0'});
    finishWorkspaceSetup_();
    return workspaceInformation();
  } finally {lock.releaseLock();}
}
function finishWorkspaceSetup(){var lock=LockService.getScriptLock();lock.waitLock(30000);try{return finishWorkspaceSetup_();}finally{lock.releaseLock();}}
function finishWorkspaceSetup_(){
  var props=PropertiesService.getScriptProperties(),owner=props.getProperty('WORKSPACE_OWNER');
  if(!owner||Session.getEffectiveUser().getEmail().toLowerCase()!==owner)throw new Error('Chỉ chủ kho dữ liệu được hoàn tất thiết lập.');
  if(props.getProperty('SETUP_COMPLETE')==='1')return workspaceInformation();
  // Persist each created resource before any later Drive action can fail.
  // A resumed setup reuses these IDs, including after moving/sharing fails.
  var folderId=props.getProperty('DRIVE_FOLDER_ID'),folder;
  if(!folderId){folder=DriveApp.createFolder('Demo Quản lý nhân sự - Dữ liệu dùng chung');folderId=folder.getId();props.setProperty('DRIVE_FOLDER_ID',folderId);}
  else folder=DriveApp.getFolderById(folderId);
  folder.setSharing(DriveApp.Access.PRIVATE,DriveApp.Permission.NONE);
  var sheetId=props.getProperty('SPREADSHEET_ID');
  if(!sheetId){
    var definitions=Object.keys(CLOUD_TABLES).map(function(kind,index){return {properties:{sheetId:index+1,title:CLOUD_TABLES[kind],hidden:kind==='meta'||kind==='requests'||kind==='staging',gridProperties:{rowCount:1000,columnCount:80,frozenRowCount:1}}};});
    var created=Sheets.Spreadsheets.create({properties:{title:'Demo Quản lý nhân sự - Cơ sở dữ liệu',locale:'vi_VN',timeZone:'Asia/Bangkok'},sheets:definitions});
    sheetId=created.spreadsheetId;var map={};Object.keys(CLOUD_TABLES).forEach(function(kind,index){map[kind]=index+1;});
    props.setProperties({SPREADSHEET_ID:sheetId,SHEET_IDS:JSON.stringify(map)});
  }
  var file=DriveApp.getFileById(sheetId);file.moveTo(folder);file.setSharing(DriveApp.Access.PRIVATE,DriveApp.Permission.NONE);
  var db=new CloudStore();
  if(db.users.some(function(u){return u.email===owner&&u.role==='admin'&&cloudActive(u);})&&db.records('meta').some(function(m){return m.id==='schema'&&Number(m.value)===1;})){props.setProperty('SETUP_COMPLETE','1');return workspaceInformation();}
  if(db.users.length||CLOUD_KINDS.some(function(k){return db.records(k).length;}))throw new Error('Kho đã có dữ liệu. Không khởi tạo đè lên dữ liệu hiện tại.');
  db.users.push({id:uid(),username:owner,email:owner,role:'admin',active:1,googleSub:''});db.dirty.add('users');
  db.setRules({probationDays:60,kpiRate:0.3,warningDays:60,termMode:'fixed',taxRegime:'2026',standardWorkDays:26,workHoursPerDay:8,insuranceCap:46800000,lunchAllowanceExempt:0});
  Object.keys(CLOUD_TABLES).forEach(function(k){db.dirty.add(k);});db.audit(owner,'Thiết lập Google','',null,{version:CLOUD_VERSION});db.commit();
  props.setProperty('SETUP_COMPLETE','1');return workspaceInformation();
}
function workspaceInformation(){
  var props=PropertiesService.getScriptProperties();
  var result={spreadsheet:'https://docs.google.com/spreadsheets/d/'+props.getProperty('SPREADSHEET_ID')+'/edit',folder:'https://drive.google.com/drive/folders/'+props.getProperty('DRIVE_FOLDER_ID'),owner:props.getProperty('WORKSPACE_OWNER'),ready:props.getProperty('SETUP_COMPLETE')==='1'};
  console.log(JSON.stringify(result,null,2));return result;
}
// Restore is deliberately an editor-only operation. Put the JSON extracted
// from google-snapshot.json in a private Drive file and configure
// RESTORE_SNAPSHOT_FILE_ID. Attachments remain in the same workspace folder.
function restoreGoogleSnapshot(){
  var lock=LockService.getScriptLock();lock.waitLock(30000);try{
    var props=PropertiesService.getScriptProperties();if(Session.getEffectiveUser().getEmail().toLowerCase()!==props.getProperty('WORKSPACE_OWNER'))throw new Error('Chỉ chủ sở hữu được khôi phục.');
    var id=props.getProperty('RESTORE_SNAPSHOT_FILE_ID');if(!id)throw new Error('Chưa chọn RESTORE_SNAPSHOT_FILE_ID.');
    var snapshot=JSON.parse(DriveApp.getFileById(id).getBlob().getDataAsString('UTF-8'));if(snapshot.format!=='baolai-google-1'||!Array.isArray(snapshot.records)||!Array.isArray(snapshot.users))throw new Error('Bản sao Google không hợp lệ.');
    var db=new CloudStore(),folder=DriveApp.getFolderById(props.getProperty('DRIVE_FOLDER_ID'));
    var ids={};snapshot.records.forEach(function(r){if(!r.id||ids[r.id]||CLOUD_KINDS.indexOf(r.kind)<0)throw new Error('Mã bản ghi hoặc danh mục không hợp lệ.');ids[r.id]=true;if(r.kind==='files'){var f=DriveApp.getFileById(r.driveId),parents=f.getParents(),inside=false;while(parents.hasNext())if(parents.next().getId()===folder.getId())inside=true;if(!inside||f.isTrashed())throw new Error('Tài liệu đính kèm không còn trong thư mục. Cần khôi phục tài liệu trước.');}});
    if(!snapshot.users.some(function(u){return u.email===props.getProperty('WORKSPACE_OWNER')&&u.role==='admin'&&cloudActive(u);}))throw new Error('Bản sao phải giữ tài khoản quản trị chủ kho.');
    var userIds={},emails={},restoredUsers=snapshot.users.map(function(u){
      var email=cloudString(u.email).toLowerCase();
      if(!u.id||userIds[u.id]||['admin','hr','viewer'].indexOf(u.role)<0||(email&&!cloudValidEmail(email))||(!email&&cloudActive(u))||(email&&emails[email]))throw new Error('Tài khoản trong bản sao không hợp lệ hoặc trùng.');
      userIds[u.id]=true;if(email)emails[email]=true;
      var current=db.users.filter(function(x){return x.id===u.id;})[0];
      if(current&&cloudString(current.email).toLowerCase()!==email)throw new Error('Mã tài khoản trong bản sao thuộc một danh tính khác.');
      // Restoring HR records must not regrant revoked roles, unlock accounts,
      // or erase the signed Google identity of an existing account.
      return {id:u.id,username:email||cloudString(u.username),email:email,role:current?current.role:u.role,active:current?(cloudActive(current)?1:0):0,googleSub:current?current.googleSub||'':''};
    });
    db.users.forEach(function(u){if(!userIds[u.id]){if(u.email&&emails[String(u.email).toLowerCase()])throw new Error('Email trong bản sao đang thuộc một mã tài khoản khác.');restoredUsers.push(clone(u));}});
    if(!restoredUsers.some(function(u){return u.email===props.getProperty('WORKSPACE_OWNER')&&u.role==='admin'&&cloudActive(u);}))throw new Error('Tài khoản chủ kho hiện không có quyền quản trị hoạt động.');
    if(!snapshot.rules||typeof snapshot.rules!=='object'||Array.isArray(snapshot.rules)||!Array.isArray(snapshot.audit||[]))throw new Error('Cấu hình hoặc nhật ký trong bản sao không hợp lệ.');
    var rules=snapshot.rules,days=Number(rules.probationDays),rate=Number(rules.kpiRate),warning=Number(rules.warningDays);
    if(!Number.isInteger(days)||days<1||days>365||!isFinite(rate)||rate<0||rate>1||!Number.isInteger(warning)||warning<1||warning>365||['calendar','fixed'].indexOf(rules.termMode)<0)throw new Error('Cấu hình trong bản sao không hợp lệ.');
    var taxRegime=cloudString(rules.taxRegime)||'2026';
    if(['2026','2020'].indexOf(taxRegime)<0)throw new Error('Cấu hình thuế trong bản sao không hợp lệ.');
    snapshot.rules={probationDays:days,kpiRate:rate,warningDays:warning,termMode:rules.termMode,taxRegime:taxRegime,standardWorkDays:Number(rules.standardWorkDays)||26,workHoursPerDay:Number(rules.workHoursPerDay)||8,insuranceCap:rules.insuranceCap!=null?Number(rules.insuranceCap):46800000,lunchAllowanceExempt:Number(rules.lunchAllowanceExempt)||0};
    var old={format:'baolai-google-1',createdAt:nowIso(),users:db.users,records:CLOUD_KINDS.reduce(function(all,k){return all.concat(db.records(k));},[]),rules:db.rules(),audit:db.audits};
    folder.createFile('Truoc-khoi-phuc-'+Date.now()+'.json',JSON.stringify(old),MimeType.PLAIN_TEXT);
    CLOUD_KINDS.forEach(function(k){db.data[k]=snapshot.records.filter(function(r){return r.kind===k;});db.dirty.add(k);});
    db.users=restoredUsers;db.audits=clone(snapshot.audit||[]);db.dirty.add('users');db.dirty.add('audit');db.data.requests=[];db.dirty.add('requests');db.setRules(snapshot.rules);db.audit(props.getProperty('WORKSPACE_OWNER'),'Khôi phục dữ liệu Google','',null,{count:snapshot.records.length});db.commit();props.deleteProperty('RESTORE_SNAPSHOT_FILE_ID');
    return {restored:snapshot.records.length};
  }finally{lock.releaseLock();}
}
