using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace BaoLai.Client;

public sealed class GoogleApiException(string message,int status):Exception(message){public int Status{get;}=status;}
public sealed class GoogleConnection : IDisposable {
    public static string AppName { get; set; } = "Demo Quản lý nhân sự";
    readonly HttpClient client;
    readonly SemaphoreSlim gate = new(1,1);
    readonly string tokenPath;
    string idToken="",refreshToken="";
    DateTimeOffset expires=DateTimeOffset.MinValue;
    readonly Dictionary<string,string> pendingWrites=new();
    readonly object browseLock = new();
    readonly Dictionary<string, (JsonNode Data, DateTimeOffset LoadedAt)> browseCache = new();
    const int DossierCacheLimit=12;
    static readonly HashSet<string> BrowsePaths = new(StringComparer.Ordinal) {
        "workspace", "organization", "approvals", "tasks", "task-assignees", "rules",
        "records/employees", "records/contracts", "records/statuses", "records/salary",
        "records/discipline", "records/files"
    };
    public string Endpoint { get; }
    public string ClientId { get; }
    readonly string clientSecret;
    public string Revision { get; private set; }="";
    public bool HasSavedSession => File.Exists(tokenPath);
    public GoogleConnection(string endpoint,string clientId,string secret,string configFolder) : this(endpoint,clientId,secret,configFolder,null) {}
    internal GoogleConnection(string endpoint,string clientId,string secret,string configFolder,HttpMessageHandler? handler) {
        client=new HttpClient(handler??new HttpClientHandler()){Timeout=TimeSpan.FromSeconds(100)};
        if(!ValidEndpoint(endpoint))throw new Exception("Dùng địa chỉ triển khai Google kết thúc bằng /exec, không dùng đường dẫn Google Sheet.");
        if(!clientId.EndsWith(".apps.googleusercontent.com",StringComparison.Ordinal))throw new Exception("Chưa nhập cấu hình đăng nhập Google hợp lệ.");
        Endpoint=endpoint;ClientId=clientId;clientSecret=secret;
        var key=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(endpoint+"|"+clientId)))[..24];
        tokenPath=Path.Combine(configFolder,"google-"+key+".session");
        if(File.Exists(tokenPath))try {refreshToken=Unprotect(File.ReadAllText(tokenPath));}catch{refreshToken="";}
    }
    public static bool ValidEndpoint(string endpoint)=>Uri.TryCreate(endpoint,UriKind.Absolute,out var u)&&u.Scheme=="https"&&u.Host=="script.google.com"&&u.IsDefaultPort&&u.UserInfo==""&&u.Query==""&&u.Fragment==""&&System.Text.RegularExpressions.Regex.IsMatch(u.AbsolutePath,@"^/macros/s/[A-Za-z0-9_-]+/exec$");
    public static string Protect(string value)=>Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(value),null,DataProtectionScope.CurrentUser));
    public static string Unprotect(string value)=>Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(value),null,DataProtectionScope.CurrentUser));
    static string B64(byte[] bytes)=>Convert.ToBase64String(bytes).TrimEnd('=').Replace('+','-').Replace('/','_');
    public async Task SignIn(bool interactive) {
        if(!interactive){await EnsureToken();return;}
        var verifier=B64(RandomNumberGenerator.GetBytes(48));var state=B64(RandomNumberGenerator.GetBytes(32));var nonce=B64(RandomNumberGenerator.GetBytes(32));
        using var listener=new TcpListener(IPAddress.Loopback,0);listener.Start();
        var redirect="http://127.0.0.1:"+((IPEndPoint)listener.LocalEndpoint).Port+"/";
        var args=new Dictionary<string,string>{{"client_id",ClientId},{"redirect_uri",redirect},{"response_type","code"},{"scope","openid email profile"},{"state",state},{"nonce",nonce},{"code_challenge",B64(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)))},{"code_challenge_method","S256"},{"access_type","offline"},{"prompt","select_account consent"}};
        Process.Start(new ProcessStartInfo("https://accounts.google.com/o/oauth2/v2/auth?"+string.Join("&",args.Select(p=>Uri.EscapeDataString(p.Key)+"="+Uri.EscapeDataString(p.Value)))){UseShellExecute=true});
        using var cancel=new CancellationTokenSource(TimeSpan.FromMinutes(3));
        string code="";
        while(code=="") {
            using var socket=await listener.AcceptTcpClientAsync(cancel.Token);using var stream=socket.GetStream();using var reader=new StreamReader(stream,Encoding.ASCII,false,4096,true);
            var line=await reader.ReadLineAsync(cancel.Token)??"";if(line.Length>8192)throw new Exception("Phản hồi đăng nhập không hợp lệ.");
            var target=line.Split(' ').ElementAtOrDefault(1)??"/";
            var query=new Uri(new Uri(redirect),target).Query.TrimStart('?').Split('&',StringSplitOptions.RemoveEmptyEntries).Select(x=>x.Split('=',2)).ToDictionary(x=>Uri.UnescapeDataString(x[0]),x=>Uri.UnescapeDataString(x.ElementAtOrDefault(1)??""));
            var valid=query.GetValueOrDefault("state")==state;
            var safeApp=WebUtility.HtmlEncode(AppName);
            var responseText=valid?$"Đã nhận phản hồi. Bạn có thể đóng cửa sổ này và trở lại {safeApp}.":"Yêu cầu đăng nhập không hợp lệ.";
            var bytes=Encoding.UTF8.GetBytes($"<!doctype html><meta charset='utf-8'><title>{safeApp}</title><p>{responseText}</p>");
            var header=Encoding.ASCII.GetBytes("HTTP/1.1 "+(valid?"200 OK":"400 Bad Request")+"\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: "+bytes.Length+"\r\nConnection: close\r\n\r\n");await stream.WriteAsync(header,cancel.Token);await stream.WriteAsync(bytes,cancel.Token);
            if(!valid)continue;
            if(query.ContainsKey("error"))throw new Exception("Đăng nhập Google đã bị hủy hoặc chưa được cấp quyền.");
            code=query.GetValueOrDefault("code")??throw new Exception("Google chưa trả mã đăng nhập.");
        }
        var token=await TokenRequest(new(){{"code",code},{"redirect_uri",redirect},{"code_verifier",verifier},{"grant_type","authorization_code"}});
        var raw=token["id_token"]?.ToString()??"";var parts=raw.Split('.');if(parts.Length!=3)throw new Exception("Google chưa trả mã xác thực hợp lệ.");
        var b=parts[1].Replace('-','+').Replace('_','/');b=b.PadRight((b.Length+3)/4*4,'=');var claims=JsonNode.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(b)));
        if(claims?["nonce"]?.ToString()!=nonce)throw new Exception("Phản hồi đăng nhập không khớp phiên hiện tại.");
        AcceptToken(token);
    }
    async Task<JsonNode> TokenRequest(Dictionary<string,string> body) {
        body["client_id"]=ClientId;if(clientSecret!="")body["client_secret"]=clientSecret;
        using var res=await client.PostAsync("https://oauth2.googleapis.com/token",new FormUrlEncodedContent(body));
        if(!res.IsSuccessStatusCode)throw new GoogleApiException("Phiên đăng nhập Google đã hết hạn hoặc cấu hình chưa đúng. Hãy đăng nhập lại bằng Google.",401);
        return JsonNode.Parse(await res.Content.ReadAsStringAsync())!;
    }
    void AcceptToken(JsonNode data) {
        idToken=data["id_token"]?.ToString()??throw new Exception("Thiếu mã xác thực Google.");
        expires=DateTimeOffset.UtcNow.AddSeconds(int.Parse(data["expires_in"]?.ToString()??"3600")-120);
        if(data["refresh_token"]?.ToString() is string refresh&&refresh!=""){refreshToken=refresh;Directory.CreateDirectory(Path.GetDirectoryName(tokenPath)!);File.WriteAllText(tokenPath,Protect(refreshToken));}
    }
    async Task EnsureToken(){if(idToken!=""&&expires>DateTimeOffset.UtcNow)return;if(refreshToken=="")throw new Exception("Vui lòng đăng nhập bằng Google.");AcceptToken(await TokenRequest(new(){{"refresh_token",refreshToken},{"grant_type","refresh_token"}}));}
    static bool IsDossierPath(string path){
        const string prefix="employees/",suffix="/dossier";
        if(path.Length<=prefix.Length+suffix.Length||path.Length>120||!path.StartsWith(prefix,StringComparison.Ordinal)||!path.EndsWith(suffix,StringComparison.Ordinal))return false;
        return path.AsSpan(prefix.Length,path.Length-prefix.Length-suffix.Length).IndexOfAny('/', '?', '#')<0;
    }
    internal Task<JsonNode> Browse(string path, HttpMethod? method = null, JsonNode? body = null) {
        if ((method == null || method == HttpMethod.Get) && body == null && (BrowsePaths.Contains(path)||IsDossierPath(path)))
            return ReadBrowseCache(path) is { } data ? Task.FromResult(data) : Send(path, method, body, cacheRead: true);
        return Request(path, method, body);
    }
    internal Task<JsonNode> RefreshBrowse(string path)=>Send(path,null,null,cacheRead:BrowsePaths.Contains(path)||IsDossierPath(path),force:true);
    JsonNode? ReadBrowseCache(string path) {
        lock (browseLock) {
            var now = DateTimeOffset.UtcNow;
            if (expires > now && browseCache.TryGetValue(path, out var entry) && now - entry.LoadedAt < TimeSpan.FromMinutes(5))
                return entry.Data.DeepClone();
            return null;
        }
    }
    internal void ClearBrowseCache() { lock (browseLock) browseCache.Clear(); }
    public Task<JsonNode> Request(string path,HttpMethod? method=null,JsonNode? body=null) => Send(path, method, body, cacheRead: false);
    async Task<JsonNode> Send(string path,HttpMethod? method,JsonNode? body,bool cacheRead,bool force=false) {
        await gate.WaitAsync();try {
            if (cacheRead && !force && ReadBrowseCache(path) is { } cached) return cached;
            var verb=(method??HttpMethod.Get).Method;bool write=verb!="GET"&&path is not("login" or "logout");
            // An unanswered write may still have reached Sheets. Read fresh after any attempt.
            if (verb != "GET") ClearBrowseCache();
            if(path!="health")await EnsureToken();
            var fingerprint=path+"|"+verb+"|"+(body?.ToJsonString()??"");
            string requestId="";if(write){if(!pendingWrites.TryGetValue(fingerprint,out requestId!)){requestId=Guid.NewGuid().ToString();pendingWrites[fingerprint]=requestId;}}
            var envelope=new JsonObject{["path"]=path,["method"]=verb,["body"]=body?.DeepClone(),["token"]=path=="health"?"":idToken,["requestId"]=requestId};
            JsonNode result;
            try {
                using var response=await client.PostAsJsonAsync(Endpoint,envelope);var text=await response.Content.ReadAsStringAsync();
                if(!response.IsSuccessStatusCode)throw new HttpRequestException("Không kết nối được dịch vụ Google.");
                try {result=JsonNode.Parse(text)??throw new Exception();}catch{throw new Exception("Địa chỉ Google chưa được triển khai đúng. Kiểm tra bản triển khai /exec và quyền truy cập trong hướng dẫn.");}
            }catch(HttpRequestException){throw new Exception(write?"Chưa xác nhận được việc lưu lên Google. Giữ nguyên biểu mẫu và bấm Lưu lại; phần mềm sẽ kiểm tra để tránh tạo trùng.":"Không kết nối được Google. Dữ liệu đang hiển thị có thể chưa mới nhất.");}
            catch(TaskCanceledException){throw new Exception(write?"Google chưa phản hồi việc lưu. Giữ nguyên biểu mẫu và thử Lưu lại để kiểm tra kết quả.":"Google phản hồi chậm. Hãy kiểm tra kết nối và thử lại.");}
            if(result["ok"]?.GetValue<bool>()!=true){var status=result["status"]?.ToString();if(status is "401" or "403")ClearBrowseCache();if(status is not("429" or "500" or "502" or "503" or "504")&&write)pendingWrites.Remove(fingerprint);throw new GoogleApiException(result["error"]?.ToString()??"Google chưa xử lý được yêu cầu.",int.TryParse(status,out var code)?code:500);}
            if(write)pendingWrites.Remove(fingerprint);
            var revision = result["revision"]?.ToString() ?? Revision;
            var data = result["data"]?.DeepClone() ?? new JsonObject();
            lock (browseLock) {
                if (Revision != revision) browseCache.Clear();
                Revision = revision;
                if (cacheRead && revision.Length != 0 && idToken.Length != 0){
                    if(IsDossierPath(path)&&!browseCache.ContainsKey(path)){
                        var dossiers=browseCache.Where(entry=>IsDossierPath(entry.Key)).ToArray();
                        if(dossiers.Length>=DossierCacheLimit)browseCache.Remove(dossiers.MinBy(entry=>entry.Value.LoadedAt).Key);
                    }
                    browseCache[path] = (data.DeepClone(), DateTimeOffset.UtcNow);
                }
            }
            return data;
        }finally{gate.Release();}
    }
    public void SignOut(){idToken="";refreshToken="";expires=DateTimeOffset.MinValue;ClearBrowseCache();if(File.Exists(tokenPath))File.Delete(tokenPath);}
    public void Dispose(){client.Dispose();gate.Dispose();}
}
