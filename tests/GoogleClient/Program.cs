using BaoLai.Client;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
var checks=0;
void Check(bool value,string name){if(!value)throw new Exception(name);checks++;}
var endpoint="https://script.google.com/macros/s/test_deployment/exec";
Check(GoogleConnection.ValidEndpoint(endpoint),"trusted deployment URL");
foreach(var invalid in new[]{"http://script.google.com/macros/s/a/exec","https://evil.test/macros/s/a/exec","https://script.google.com.evil.test/macros/s/a/exec",endpoint+"?token=x","https://script.google.com:444/macros/s/a/exec","https://user@script.google.com/macros/s/a/exec","https://docs.google.com/spreadsheets/d/abc/edit"})Check(!GoogleConnection.ValidEndpoint(invalid),"reject "+invalid);
var folder=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"test-session"));Directory.CreateDirectory(folder);
var clientId="test.apps.googleusercontent.com";
var key=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(endpoint+"|"+clientId)))[..24];
var tokenPath=Path.Combine(folder,"google-"+key+".session");
File.WriteAllText(tokenPath,GoogleConnection.Protect("synthetic-refresh-token"));
Check(!File.ReadAllText(tokenPath).Contains("synthetic-refresh-token"),"session encrypted for Windows user");
var handler=new FakeHandler();using var google=new GoogleConnection(endpoint,clientId,"",folder,handler);
await google.SignIn(false);Check(handler.RefreshCount==1,"restore saved login without browser");
handler.Failure="before";var body=new JsonObject{["name"]="Hồ sơ thử"};
try{await google.Request("records/employees",HttpMethod.Post,body);throw new Exception("expected failure");}catch(Exception e){Check(e.Message.Contains("Chưa xác nhận"),"network ambiguity explained");}
var failedId=handler.LastRequestId;await google.Request("records/employees",HttpMethod.Post,body);Check(handler.LastRequestId==failedId,"retry keeps mutation ID");
handler.Failure="500";try{await google.Request("records/employees",HttpMethod.Post,new JsonObject{["name"]="500"});}catch{}
failedId=handler.LastRequestId;await google.Request("records/employees",HttpMethod.Post,new JsonObject{["name"]="500"});Check(handler.LastRequestId==failedId,"server timeout retry keeps mutation ID");
handler.Failure="409";try{await google.Request("records/employees",HttpMethod.Post,new JsonObject{["name"]="conflict"});}catch{}
failedId=handler.LastRequestId;await google.Request("records/employees",HttpMethod.Post,new JsonObject{["name"]="conflict"});Check(handler.LastRequestId!=failedId,"resolved validation allows new request");
Check(body["name"]?.ToString()=="Hồ sơ thử","input remains intact");
await google.Request("sync");Check(google.Revision=="revision-2","read sees new cloud revision");Check(handler.RefreshCount==1,"reuse unexpired identity token");
var cached=await google.Browse("records/employees");cached["revision"]="local change";
var calls=handler.AppCalls;
Check((await google.Browse("records/employees"))["revision"]?.ToString()=="revision-2"&&handler.AppCalls==calls,"browse cache survives local UI edits without network calls");
handler.Revision="revision-3";
await google.Request("sync");
Check((await google.Browse("records/employees"))["revision"]?.ToString()=="revision-3"&&handler.AppCalls==calls+2,"a changed Google revision invalidates browse data");
await google.Request("records/employees",HttpMethod.Post,body);
calls=handler.AppCalls;
await google.Browse("records/employees");Check(handler.AppCalls==calls+1,"a local write invalidates browse data");
await google.Browse("record/synthetic");await google.Browse("record/synthetic");Check(handler.AppCalls==calls+3,"edit records always go to Google");
const string dossier="employees/synthetic/dossier";
await google.Browse(dossier);calls=handler.AppCalls;
await google.Browse(dossier);Check(handler.AppCalls==calls,"opening the same dossier again makes no request");
await google.RefreshBrowse(dossier);await google.Browse(dossier);
Check(handler.AppCalls==calls+1,"manual dossier refresh makes one request and replaces the cached data");
for(var employee=0;employee<13;employee++)await google.Browse($"employees/synthetic-{employee:D2}/dossier");
calls=handler.AppCalls;
await google.Browse("employees/synthetic-12/dossier");await google.Browse(dossier);
Check(handler.AppCalls==calls+1,"the bounded dossier cache keeps recent results and evicts older entries");
handler.Revision="revision-4";await google.Request("sync");calls=handler.AppCalls;
Check((await google.Browse(dossier))["revision"]?.ToString()=="revision-4"&&handler.AppCalls==calls+1,"a remote write discards cached dossiers");
handler.Failure="before";try{await google.Request("records/employees",HttpMethod.Post,body);}catch{}
calls=handler.AppCalls;await google.Browse(dossier);
Check(handler.AppCalls==calls+1,"uncertain writes also invalidate related cache entries");
google.SignOut();Check(!File.Exists(tokenPath),"logout forgets local Google session");
Console.WriteLine($"{checks} Google Windows-client transport/session checks passed (fake HTTP; no Google login).");
sealed class FakeHandler:HttpMessageHandler {
 public string Failure="",LastRequestId="",Revision="revision-2";public int RefreshCount,AppCalls;
 protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken cancellationToken){
  if(request.RequestUri!.Host=="oauth2.googleapis.com"){RefreshCount++;return Json("{\"id_token\":\"synthetic-id\",\"expires_in\":3600}");}
  AppCalls++;var body=JsonNode.Parse(await request.Content!.ReadAsStringAsync(cancellationToken))!;LastRequestId=body["requestId"]?.ToString()??"";var failure=Failure;Failure="";
  if(failure=="before")throw new HttpRequestException("simulated disconnect");
  if(failure is "500" or "409")return Json("{\"ok\":false,\"error\":\"simulated failure\",\"status\":"+failure+"}");
  return Json(new JsonObject{["ok"]=true,["revision"]=Revision,["data"]=new JsonObject{["revision"]=Revision}}.ToJsonString());
 }
 static HttpResponseMessage Json(string value)=>new(HttpStatusCode.OK){Content=new StringContent(value,Encoding.UTF8,"application/json")};
}
