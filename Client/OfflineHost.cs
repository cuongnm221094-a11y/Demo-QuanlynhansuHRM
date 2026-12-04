using System.Net.Http;
using System.Security.Cryptography;
using BaoLai;
using Microsoft.AspNetCore.Builder;

namespace BaoLai.Client;

internal sealed class OfflineHost(WebApplication app,HttpClient client) : IAsyncDisposable {
    public HttpClient Client=>client;
    public string Address=>app.Urls.Single();

    public static Task<OfflineHost> Start(string root)=>Task.Run(async ()=>{
        var key=Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var app=HrService.CreateLocal(root,key);
        var client=new HttpClient(new HttpClientHandler{UseProxy=false,AllowAutoRedirect=false}){Timeout=TimeSpan.FromSeconds(45)};
        client.DefaultRequestHeaders.Add(HrService.LocalHeader,key);
        var host=new OfflineHost(app,client);
        try{
            await app.StartAsync().ConfigureAwait(false);
            return host;
        }catch{
            await host.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    });

    public async ValueTask DisposeAsync(){
        client.Dispose();
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(4));
        try{await app.StopAsync(timeout.Token).ConfigureAwait(false);}
        catch(OperationCanceledException) when(timeout.IsCancellationRequested){}
        finally{await app.DisposeAsync().ConfigureAwait(false);}
    }
}
