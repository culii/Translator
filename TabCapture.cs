using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using System.Net.WebSockets;
using System.Net;

sealed class TabCapture
{
    WebApplication app;
    int active;
    public string Url { get; private set; }
    readonly string secret = Guid.NewGuid().ToString("N");
    public void Stop() { if (app != null) _ = app.StopAsync(); }
    public async Task Start(Action<short[]> deliver, Action<bool> changed)
    {
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { ContentRootPath = AppContext.BaseDirectory });
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(k => k.Listen(IPAddress.Loopback, 0));
        app = builder.Build();
        app.UseWebSockets();
        app.Use(async (ctx, next) => {
            if (ctx.Request.Host.Host != "127.0.0.1") { ctx.Response.StatusCode = 403; return; }
            ctx.Response.Headers["Cache-Control"] = "no-store";
            ctx.Response.Headers["Referrer-Policy"] = "no-referrer";
            ctx.Response.Headers["X-Frame-Options"] = "DENY";
            ctx.Response.Headers["Permissions-Policy"] = "microphone=(), camera=()";
            await next();
        });
        foreach (string file in new[]{"share.html","audio.js"})
            app.MapGet(file=="share.html"?"/":"/audio.js", () => Results.Stream(typeof(TabCapture).Assembly.GetManifestResourceStream(file), file=="share.html"?"text/html; charset=utf-8":"text/javascript"));
        app.MapGet("/stream/"+secret, async (HttpContext ctx) => {
            // Both clients must also present the random capability in this route.
            string origin = ctx.Request.Headers.Origin.ToString();
            const string scheme = "moz-extension://";
            bool firefox = origin.StartsWith(scheme, StringComparison.Ordinal) &&
                Guid.TryParseExact(origin[scheme.Length..], "D", out _);
            if (!ctx.WebSockets.IsWebSocketRequest || (!firefox && origin != "http://" + ctx.Request.Host.Value))
            { ctx.Response.StatusCode = 403; return; }
            if (Interlocked.Exchange(ref active, 1) != 0) { ctx.Response.StatusCode = 409; return; }
            try
            {
                using var socket = await ctx.WebSockets.AcceptWebSocketAsync();
                var bytes = new byte[4096];
                changed(true);
                while (socket.State == WebSocketState.Open)
                {
                    var r = await socket.ReceiveAsync(bytes.AsMemory(), ctx.RequestAborted);
                    if (r.MessageType != WebSocketMessageType.Binary || !r.EndOfMessage || r.Count%2 != 0 || r.Count==0) break;
                    var samples = new short[r.Count/2];
                    Buffer.BlockCopy(bytes, 0, samples, 0, r.Count);
                    deliver(samples);
                }
            }
            finally { changed(false); Interlocked.Exchange(ref active, 0); }
        });
        await app.StartAsync();
        Url = app.Urls.Single() + "/#" + secret;
    }
}
