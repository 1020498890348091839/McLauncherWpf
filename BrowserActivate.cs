using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace McLauncherWpf;

/// <summary>
/// 浏览器本地验证激活：HttpListener 绑 127.0.0.1 随机空闲端口，
/// 打开系统浏览器到 /verify?nonce=...（一次性 32 字节 hex nonce），
/// 页面 POST /callback {nonce, key} 回传；校验 nonce + 回环来源后激活。
/// 5 分钟超时自动关闭监听；成功 / 超时后 nonce 立即失效。
/// </summary>
public static class BrowserActivate
{
    private static int _running;

    /// <summary>是否已有验证在进行。</summary>
    public static bool Running => Volatile.Read(ref _running) == 1;

    private enum HandleResult
    {
        Continue,
        Success
    }

    /// <summary>发起一次浏览器验证；返回 (是否激活成功, 提示信息)。</summary>
    public static async Task<(bool ok, string message)> RunAsync(Action<string>? status = null)
    {
        if (Interlocked.Exchange(ref _running, 1) == 1)
            return (false, "已有浏览器验证在进行中，请先完成或等待 5 分钟超时");

        try
        {
            // 1) 一次性 nonce（32 字节 hex）
            var bytes = new byte[32];
            RandomNumberGenerator.Fill(bytes);
            var nonce = Convert.ToHexString(bytes).ToLowerInvariant();

            // 2) 随机空闲端口 + 只绑 127.0.0.1
            int port;
            try
            {
                port = GetFreePort();
            }
            catch (Exception ex)
            {
                return (false, "获取空闲端口失败：" + ex.Message);
            }

            var prefix = $"http://127.0.0.1:{port}/";
            using var listener = new HttpListener();
            listener.Prefixes.Add(prefix);

            try
            {
                listener.Start();
            }
            catch (HttpListenerException)
            {
                // 非管理员可能没有 127.0.0.1 的 URL ACL：回退 localhost（仍是回环，语义不变）
                listener.Prefixes.Clear();
                prefix = $"http://localhost:{port}/";
                listener.Prefixes.Add(prefix);
                try
                {
                    listener.Start();
                }
                catch (Exception ex2)
                {
                    return (false, "启动本地验证服务失败：" + ex2.Message);
                }
            }
            catch (Exception ex)
            {
                return (false, "启动本地验证服务失败：" + ex.Message);
            }

            var startUrl = $"{prefix}verify?nonce={nonce}";
            status?.Invoke($"本地验证服务已启动（127.0.0.1:{port}），请在浏览器完成激活，5 分钟内有效");
            DevTools.Log("BrowserActivate start " + startUrl);

            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = startUrl,
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                status?.Invoke("自动打开浏览器失败：" + ex.Message + "，请手动访问 " + startUrl);
            }

            // 3) 循环处理请求，5 分钟超时。
            //    关键：同一时刻只保留一个未完成的 GetContextAsync —— http.sys 会把到达的
            //    请求交给“最早的等待者”，如果每轮轮询都新建任务、又丢弃旧任务，
            //    请求会被交给没人等待的任务，连接永远得不到响应。
            var deadline = DateTime.UtcNow.AddMinutes(5);
            var success = false;
            var pending = listener.GetContextAsync();

            while (!success && DateTime.UtcNow < deadline)
            {
                var winner = await Task.WhenAny(pending, Task.Delay(300)).ConfigureAwait(false);
                if (winner != pending)
                    continue; // 还没来请求：继续等同一个 pending 任务

                HttpListenerContext ctx;
                try
                {
                    ctx = await pending.ConfigureAwait(false);
                }
                catch
                {
                    break; // 监听已关闭
                }

                // 已取走上下文，准备接收下一个请求
                pending = listener.GetContextAsync();

                try
                {
                    var r = await HandleAsync(ctx, nonce).ConfigureAwait(false);
                    if (r == HandleResult.Success)
                        success = true;
                }
                catch (Exception ex)
                {
                    DevTools.Log("BrowserActivate handle error: " + ex.Message);
                    TryReply(ctx, 500, Page("验证服务内部错误", Escape(ex.Message)));
                }
            }

            DevTools.Log($"BrowserActivate loop exit success={success} " +
                         $"timeout={!success}");

            try
            {
                listener.Stop();
            }
            catch
            {
                /* 已停止 */
            }

            // 观察尚未完成的 GetContextAsync：listener 停止/释放会让它以
            // ObjectDisposedException 结束，不观察会在终结器线程上变成
            // UnobservedTaskException。用续接观察而不是 await，避免阻塞。
            _ = pending.ContinueWith(t => _ = t.Exception,
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted |
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);

            if (success)
                return (true, "浏览器验证激活成功，已解锁赞助功能");

            return (false, "验证超时（5 分钟），已关闭本地验证服务，可重新发起");
        }
        finally
        {
            Volatile.Write(ref _running, 0);
        }
    }

    // ================= 请求处理 =================
    private static async Task<HandleResult> HandleAsync(HttpListenerContext ctx, string nonce)
    {
        // 只接受本机回环来源
        var remote = ctx.Request.RemoteEndPoint?.Address;
        if (remote is null || !IPAddress.IsLoopback(remote))
        {
            TryReply(ctx, 403, Page("拒绝访问", "仅允许 127.0.0.1 本机访问"));
            return HandleResult.Continue;
        }

        var path = ctx.Request.Url?.AbsolutePath ?? "/";
        DevTools.Log($"BrowserActivate req {ctx.Request.HttpMethod} {path} from {remote}");

        if (string.Equals(path, "/", StringComparison.Ordinal))
        {
            try
            {
                ctx.Response.StatusCode = 302;
                ctx.Response.RedirectLocation = $"/verify?nonce={nonce}";
                ctx.Response.Close();
            }
            catch
            {
                /* 客户端断开 */
            }

            return HandleResult.Continue;
        }

        if (string.Equals(path, "/verify", StringComparison.OrdinalIgnoreCase))
        {
            var q = ctx.Request.QueryString["nonce"];
            if (!string.Equals(q, nonce, StringComparison.Ordinal))
            {
                TryReply(ctx, 403, Page("链接无效", "nonce 不匹配或已失效，请回到启动器重新发起验证"));
                return HandleResult.Continue;
            }

            TryReply(ctx, 200, VerifyPage(nonce));
            return HandleResult.Continue;
        }

        if (string.Equals(path, "/callback", StringComparison.OrdinalIgnoreCase))
        {
            if (string.Equals(ctx.Request.HttpMethod, "POST", StringComparison.OrdinalIgnoreCase))
            {
                string formNonce;
                string key;
                try
                {
                    string body;
                    using (var sr = new StreamReader(ctx.Request.InputStream, Encoding.UTF8))
                        body = sr.ReadToEnd();

                    var fields = ParseForm(body);
                    formNonce = fields.TryGetValue("nonce", out var n) ? n : string.Empty;
                    key = fields.TryGetValue("key", out var k) ? k : string.Empty;
                }
                catch
                {
                    TryReply(ctx, 400, Page("请求格式错误", "无法读取表单内容"));
                    return HandleResult.Continue;
                }

                // nonce 必须一次性匹配
                if (!string.Equals(formNonce, nonce, StringComparison.Ordinal))
                {
                    TryReply(ctx, 403, Page("链接无效", "nonce 不匹配或已失效"));
                    return HandleResult.Continue;
                }

                var (ok, msg) = await Activation.ValidateAsync(key).ConfigureAwait(false);
                if (!ok)
                {
                    // 错误码：留在页面允许重试（激活码明文不落盘、不回显）
                    TryReply(ctx, 200, Page("激活失败", Escape(msg), retry: true));
                    return HandleResult.Continue;
                }

                TryReply(ctx, 200, Page("激活成功 ✓", "赞助功能已解锁，可以关闭本页回到启动器了。"));
                return HandleResult.Success;
            }

            TryReply(ctx, 405, Page("方法不允许", "请通过页面表单提交"));
            return HandleResult.Continue;
        }

        TryReply(ctx, 404, Page("未找到", "路径不存在"));
        return HandleResult.Continue;
    }

    /// <summary>随机空闲端口（先取后放，交给 HttpListener 立即绑定）。</summary>
    private static int GetFreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    /// <summary>解析 application/x-www-form-urlencoded 请求体。</summary>
    private static Dictionary<string, string> ParseForm(string body)
    {
        var d = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in body.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var i = pair.IndexOf('=');
            var rawKey = i < 0 ? pair : pair[..i];
            var rawVal = i < 0 ? string.Empty : pair[(i + 1)..];
            var key = Uri.UnescapeDataString(rawKey.Replace('+', ' '));
            var val = Uri.UnescapeDataString(rawVal.Replace('+', ' '));
            d[key] = val;
        }

        return d;
    }

    private static void TryReply(HttpListenerContext ctx, int status, string html)
    {
        try
        {
            var buf = Encoding.UTF8.GetBytes(html);
            ctx.Response.StatusCode = status;
            ctx.Response.ContentType = "text/html; charset=utf-8";
            ctx.Response.ContentLength64 = buf.Length;
            ctx.Response.OutputStream.Write(buf, 0, buf.Length);
            ctx.Response.Close();
        }
        catch
        {
            /* 客户端断开 */
        }
    }

    // ================= 页面 =================
    private static string VerifyPage(string nonce) => Page(
        "McLauncher 激活",
        """
        <p class="sub">输入收到的激活码完成验证，激活码仅在本机校验，不会保存。</p>
        <form method="post" action="/callback">
          <input type="hidden" name="nonce" value="__NONCE__">
          <input type="text" name="key" placeholder="激活码，例如 MCLAUNCHER-SPONSOR"
                 autocomplete="off" spellcheck="false" required autofocus>
          <button type="submit">激活</button>
        </form>
        <p class="hint">本服务只监听 127.0.0.1，5 分钟后自动关闭。</p>
        """.Replace("__NONCE__", nonce));

    private static string Page(string title, string body, bool retry = false)
    {
        var back = retry
            ? "<p class=\"hint\"><a href=\"#\" onclick=\"history.back();return false;\">返回重试</a></p>"
            : string.Empty;

        return $$"""
        <!DOCTYPE html>
        <html lang="zh-CN">
        <head>
        <meta charset="utf-8">
        <meta name="viewport" content="width=device-width, initial-scale=1">
        <title>{{title}} · McLauncher</title>
        <style>
          :root { color-scheme: light dark; --accent:#0067c0; --bg:#f3f3f3; --card:#fff;
                  --text:#1b1b1b; --muted:#5d5d5d; --border:#e5e5e5; }
          @media (prefers-color-scheme: dark) {
            :root { --bg:#202020; --card:#2b2b2b; --text:#f0f0f0; --muted:#a9a9a9;
                    --border:#3b3b3b; --accent:#4cc2ff; }
          }
          * { box-sizing:border-box; }
          body { margin:0; min-height:100vh; display:flex; align-items:center; justify-content:center;
                 background:var(--bg); color:var(--text);
                 font-family:"Segoe UI Variable Text","Segoe UI","Microsoft YaHei UI",system-ui,sans-serif; }
          .card { width:min(420px, 92vw); background:var(--card); border:1px solid var(--border);
                  border-radius:12px; padding:28px 26px; box-shadow:0 8px 28px rgba(0,0,0,.14); }
          h1 { margin:0 0 6px; font-size:20px; }
          .sub { margin:0 0 18px; color:var(--muted); font-size:14px; line-height:1.6; }
          input[type=text] { width:100%; padding:11px 12px; font-size:15px; border-radius:8px;
                 border:1px solid var(--border); background:var(--bg); color:var(--text); }
          input[type=text]:focus { outline:2px solid var(--accent); outline-offset:-1px; border-color:transparent; }
          button { width:100%; margin-top:12px; padding:11px; font-size:15px; font-weight:600;
                   border:0; border-radius:8px; background:var(--accent); color:#fff; cursor:pointer; }
          button:hover { filter:brightness(1.08); }
          .hint { margin:14px 0 0; font-size:13px; color:var(--muted); }
          a { color:var(--accent); }
          .ok { color:var(--accent); font-weight:600; }
        </style>
        </head>
        <body>
        <div class="card">
          <h1>{{title}}</h1>
          <div class="sub">{{body}}</div>
          {{back}}
        </div>
        </body>
        </html>
        """;
    }

    private static string Escape(string s) =>
        s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
}
