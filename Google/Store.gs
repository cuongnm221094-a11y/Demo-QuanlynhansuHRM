/* Google Sheets is the authoritative store. No successful write is returned
 * until one atomic Sheets batch has committed the records and revision. */
var CLOUD_VERSION = '3.0.0';
var CLOUD_TABLES = {
  employees:'Nhân viên', contracts:'Hợp đồng', statuses:'Công tác', salary:'Lương',
  discipline:'Kỷ luật', files:'Tài liệu',
  dependents:'Người thân', leaves:'Nghỉ phép', assets:'Tài sản', insurance:'BHXH',
  training:'Đào tạo', reviews:'Đánh giá', payroll:'Bảng lương', candidates:'Ứng viên',
  attendance:'Chấm công', overtime:'Tăng ca', advances:'Tạm ứng',
  org_departments:'Phòng ban', org_positions:'Chức danh', approvals:'Đề xuất', tasks:'Công việc',
  users:'Tài khoản', config:'Quy tắc', audit:'Nhật ký', meta:'_Hệ thống', requests:'_Yêu cầu', staging:'_Chuyển dữ liệu'
};
var CLOUD_KINDS = [
  'employees','contracts','statuses','salary','discipline','files',
  'dependents','leaves','assets','insurance','training','reviews','payroll','candidates',
  'attendance','overtime','advances',
  'org_departments','org_positions','approvals','tasks'
];
var CLOUD_PUBLIC_KINDS = [
  'employees','contracts','statuses','salary','discipline','files',
  'dependents','leaves','assets','insurance','training','reviews','payroll','candidates',
  'attendance','overtime','advances'
];
var CLOUD_OPTIONAL_KINDS = ['dependents','leaves','assets','insurance','training','reviews','payroll','candidates','attendance','overtime','advances'];
function clone(value) { return value === undefined ? undefined : JSON.parse(JSON.stringify(value)); }
function fail(message,status) { var error = new Error(message); error.status = status || 400; throw error; }
function uid() { return Utilities.getUuid(); }
function nowIso() { return new Date().toISOString(); }
function today() { return Utilities.formatDate(new Date(),'Asia/Bangkok','yyyy-MM-dd'); }
function cloudString(value) { return value === null || value === undefined ? '' : String(value).trim(); }
function cloudHash(value) {
  return Utilities.computeDigest(Utilities.DigestAlgorithm.SHA_256, typeof value==='string'?value:JSON.stringify(value), Utilities.Charset.UTF_8)
    .map(function(b){return ('0'+(b&255).toString(16)).slice(-2);}).join('');
}
function cloudCanonical(value) {
  if (Array.isArray(value)) return '['+value.map(cloudCanonical).join(',')+']';
  if (value && typeof value==='object') return '{'+Object.keys(value).sort().map(function(k){return JSON.stringify(k)+':'+cloudCanonical(value[k]);}).join(',')+'}';
  return JSON.stringify(value);
}
function cloudCell(value) {
  if (value === null || value === undefined) return {userEnteredValue:{stringValue:''}};
  if (typeof value==='boolean') return {userEnteredValue:{boolValue:value}};
  if (typeof value==='number') { if(!isFinite(value)) fail('Giá trị số không hợp lệ.'); return {userEnteredValue:{numberValue:value}}; }
  var text = typeof value==='object' ? '__JSON__'+JSON.stringify(value) : String(value);
  if (typeof value==='string' && /^(?:__JSON__|__TEXT__)/.test(text)) text='__TEXT__'+text;
  if(text.length>45000) fail('Một trường dữ liệu quá dài để lưu lên Google Sheets (tối đa 45.000 ký tự).');
  // stringValue deliberately prevents user text beginning with = becoming a formula.
  return {userEnteredValue:{stringValue:text}};
}
function cloudValue(value) {
  if(typeof value!=='string') return value;
  if(value.indexOf('__TEXT__')===0) return value.substring(8);
  if(value.indexOf('__JSON__')===0) { try{return JSON.parse(value.substring(8));}catch(e){fail('Dữ liệu JSON trong bảng tính bị thay đổi hoặc không hợp lệ.',409);} }
  return value;
}
function cloudRows(values) {
  if(!values || !values.length) return [];
  var headers=values[0].map(String), seen={};
  headers.forEach(function(k){if(!k || /^(?:__proto__|prototype|constructor)$/.test(k) || seen[k]) fail('Tiêu đề cột bị thay đổi hoặc trùng. Khôi phục cấu trúc bảng tính.',409); seen[k]=true;});
  return values.slice(1).filter(function(row){return row.some(function(v){return v!==''&&v!==null;});}).map(function(row){var object={};headers.forEach(function(k,i){object[k]=cloudValue(i<row.length?row[i]:'');});return object;});
}
function cloudColumns(rows) {
  var keys=['id']; rows.forEach(function(row){Object.keys(row).forEach(function(k){if(!/^(?:__proto__|prototype|constructor)$/.test(k)&&keys.indexOf(k)<0)keys.push(k);});});
  var preferred=['id','kind','employeeId','version','code','name','number','username','email','role','active'];
  return preferred.filter(function(k){return keys.indexOf(k)>=0;}).concat(keys.filter(function(k){return preferred.indexOf(k)<0;}).sort());
}
function CloudStore(options) {
  options=options||{}; var properties=PropertiesService.getScriptProperties();
  this.sheetId=options.sheetId||properties.getProperty('SPREADSHEET_ID');
  if(!this.sheetId)fail('Chưa thiết lập Google Sheets. Quản trị chạy setupNewWorkspace trong Apps Script.',503);
  this.sheetMap=options.sheetMap||JSON.parse(properties.getProperty('SHEET_IDS')||'{}');
  this.data={}; this.original={}; this.dirty=new Set(); this.createdFiles=[]; this.commitAttempted=false; this.byId=Object.create(null);
  var requested=options.light?['users','meta']:Object.keys(CLOUD_TABLES), self=this, kinds=[], ranges=[];
  requested.forEach(function(kind){
    if(self.sheetMap[kind]===undefined){
      if(CLOUD_OPTIONAL_KINDS.indexOf(kind)>=0){self.data[kind]=[];self.original[kind]={rows:0,columns:1};return;}
      fail('Thiếu danh mục '+kind+'.',503);
    }
    kinds.push(kind);
    ranges.push("'"+CLOUD_TABLES[kind].replace(/'/g,"''")+"'!A:ZZ");
  });
  var response=Sheets.Spreadsheets.Values.batchGet(this.sheetId,{ranges:ranges,valueRenderOption:'UNFORMATTED_VALUE',dateTimeRenderOption:'FORMATTED_STRING'});
  kinds.forEach(function(kind,i){
    var values=((response.valueRanges||[])[i]||{}).values||[];
    self.data[kind]=cloudRows(values);
    self.original[kind]={rows:values.length,columns:values.reduce(function(n,r){return Math.max(n,r.length);},1)};
    if(CLOUD_KINDS.indexOf(kind)>=0){
      self.data[kind].forEach(function(row){ if(row&&row.id) self.byId[row.id]=row; });
    }
  });
  this.users=this.data.users||[]; this.audits=this.data.audit||[];
  var revision=(this.data.meta||[]).filter(function(x){return x.id==='revision';})[0];
  this.revision=revision?String(revision.value):'0';
}
CloudStore.prototype.records=function(kind){return this.data[kind]||[];};
CloudStore.prototype.record=function(id){
  if(!id)return null;
  var indexed=this.byId&&this.byId[id];
  if(indexed&&indexed.id===id&&this.data[indexed.kind]&&this.data[indexed.kind].indexOf(indexed)>=0)return indexed;
  for(var i=0;i<CLOUD_KINDS.length;i++){
    var list=this.records(CLOUD_KINDS[i]);
    for(var j=0;j<list.length;j++){if(list[j].id===id){if(this.byId)this.byId[id]=list[j];return list[j];}}
  }
  return null;
};
CloudStore.prototype.rules=function(){var row=this.records('config').filter(function(x){return x.id==='rules';})[0];return clone(row?row.body:{probationDays:60,kpiRate:0.3,warningDays:60,termMode:'fixed',taxRegime:'2026',standardWorkDays:26,workHoursPerDay:8,insuranceCap:46800000,lunchAllowanceExempt:0});};
CloudStore.prototype.put=function(row){
  if(CLOUD_KINDS.indexOf(row.kind)<0 || !row.id)fail('Loại dữ liệu hoặc mã bản ghi không hợp lệ.');
  var list=this.data[row.kind]||(this.data[row.kind]=[]), index=list.findIndex(function(x){return x.id===row.id;});
  var saved=clone(row);
  if(index<0)list.push(saved);else list[index]=saved;
  if(this.byId)this.byId[saved.id]=saved;
  this.dirty.add(row.kind);
};
CloudStore.prototype.audit=function(actor,action,target,before,after){
  function json(value){return value===undefined||value===null?'':typeof value==='string'?value:JSON.stringify(value);}
  this.audits.push({id:uid(),stamp:nowIso(),actor:actor,action:action,target:target||'',before_json:json(before),after_json:json(after)});this.dirty.add('audit');
};
CloudStore.prototype.setRules=function(rules){this.data.config=[{id:'rules',body:clone(rules)}];this.dirty.add('config');};
CloudStore.prototype.receipt=function(id,actor,hash){
  var row=this.records('requests').filter(function(x){return x.id===id;})[0];if(!row)return null;
  if(row.actorId!==actor||row.hash!==hash)fail('Mã yêu cầu đã được dùng cho nội dung khác.',409);
  return clone(row.result);
};
CloudStore.prototype.addReceipt=function(id,actor,hash,result){
  var requests=this.data.requests||(this.data.requests=[]);
  requests.push({id:id,actorId:actor,hash:hash,result:clone(result),stamp:nowIso()});
  if(requests.length>2000)this.data.requests=requests.slice(requests.length-2000);
  this.dirty.add('requests');
};
CloudStore.prototype.commit=function(){
  if(!this.dirty.size)return this.revision;
  var revision=uid();this.data.meta=[{id:'revision',value:revision},{id:'updatedAt',value:nowIso()},{id:'schema',value:1}];this.dirty.add('meta');
  var requests=[],self=this,addedSheet=false;
  var maxId=Object.keys(self.sheetMap).reduce(function(m,k){return Math.max(m,Number(self.sheetMap[k])||0);},0);
  this.dirty.forEach(function(kind){
    var rows=kind==='users'?self.users:kind==='audit'?self.audits:self.records(kind), columns=cloudColumns(rows), old=self.original[kind]||{rows:0,columns:1};
    var height=Math.max(rows.length+1,old.rows,1),width=Math.max(columns.length,old.columns,1),sheetId=self.sheetMap[kind];
    if(sheetId===undefined){
      sheetId=++maxId;self.sheetMap[kind]=sheetId;addedSheet=true;
      requests.push({addSheet:{properties:{sheetId:sheetId,title:CLOUD_TABLES[kind],gridProperties:{rowCount:Math.max(height,1000),columnCount:Math.max(width,26),frozenRowCount:1}}}});
    }
    if(height>100000||width>702)fail('Danh mục vượt giới hạn thiết kế. Hãy lưu trữ bớt lịch sử trước khi tiếp tục.',413);
    requests.push({updateSheetProperties:{properties:{sheetId:sheetId,gridProperties:{rowCount:Math.max(height,1000),columnCount:Math.max(width,26)}},fields:'gridProperties.rowCount,gridProperties.columnCount'}});
    requests.push({updateCells:{range:{sheetId:sheetId,startRowIndex:0,endRowIndex:height,startColumnIndex:0,endColumnIndex:width},rows:[{values:columns.map(cloudCell)}].concat(rows.map(function(row){return {values:columns.map(function(k){return cloudCell(row[k]);})};})),fields:'userEnteredValue'}});
  });
  this.commitAttempted=true;
  Sheets.Spreadsheets.batchUpdate({requests:requests},this.sheetId);
  if(addedSheet)PropertiesService.getScriptProperties().setProperty('SHEET_IDS',JSON.stringify(self.sheetMap));
  this.revision=revision;this.dirty.clear();this.createdFiles=[];return revision;
};
CloudStore.prototype.rollbackFiles=function(){
  // A timeout after sending batchUpdate has an ambiguous outcome. Never delete
  // an attachment that might already be committed. A retry uses its receipt.
  if(this.commitAttempted)return;
  this.createdFiles.forEach(function(id){try{DriveApp.getFileById(id).setTrashed(true);}catch(ignore){}});this.createdFiles=[];
};
