using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace KGLite.KuGou
{
    internal sealed class TencentCaptchaResult
    {
        public string Ticket { get; set; }
        public string Randstr { get; set; }
    }

    /// <summary>
    /// Serves a local captcha page and receives ticket via POST (tickets are too long for query strings).
    /// </summary>
    internal static class TencentCaptchaBridge
    {
        public static async Task<TencentCaptchaResult> SolveAsync(string appId, TimeSpan timeout)
        {
            if (string.IsNullOrWhiteSpace(appId))
                throw new ArgumentException("txappid is empty.", "appId");

            var port = GetFreePort();
            var prefix = string.Format("http://127.0.0.1:{0}/", port);
            var listener = new HttpListener();
            listener.Prefixes.Add(prefix);
            listener.Start();

            var tcs = new TaskCompletionSource<TencentCaptchaResult>();
            var cts = new CancellationTokenSource(timeout);
            cts.Token.Register(delegate { tcs.TrySetCanceled(); });

            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = prefix,
                    UseShellExecute = true
                });

                while (!tcs.Task.IsCompleted)
                {
                    var contextTask = listener.GetContextAsync();
                    var finished = await Task.WhenAny(contextTask, tcs.Task).ConfigureAwait(false);
                    if (finished == tcs.Task)
                        break;

                    var context = await contextTask.ConfigureAwait(false);
                    HandleRequest(context, appId, tcs);
                }

                return await tcs.Task.ConfigureAwait(false);
            }
            catch (TaskCanceledException)
            {
                throw new TimeoutException("Tencent captcha timeout.");
            }
            finally
            {
                cts.Dispose();
                listener.Stop();
                listener.Close();
            }
        }

        private static void HandleRequest(HttpListenerContext context, string appId, TaskCompletionSource<TencentCaptchaResult> tcs)
        {
            var path = (context.Request.Url.AbsolutePath ?? "/").TrimEnd('/');
            if (string.IsNullOrEmpty(path))
                path = "/";

            try
            {
                if (path == "/" || path.Equals("/index.html", StringComparison.OrdinalIgnoreCase))
                {
                    WriteHtml(context.Response, BuildHtml(appId));
                    return;
                }

                if (path.Equals("/callback", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(context.Request.HttpMethod, "POST", StringComparison.OrdinalIgnoreCase))
                {
                    string body;
                    using (var reader = new StreamReader(context.Request.InputStream, context.Request.ContentEncoding ?? Encoding.UTF8))
                        body = reader.ReadToEnd();

                    var json = JObject.Parse(string.IsNullOrWhiteSpace(body) ? "{}" : body);
                    var ticket = json.Value<string>("ticket");
                    var randstr = json.Value<string>("randstr");
                    var error = json.Value<string>("error");
                    var ok = string.IsNullOrEmpty(error) && !string.IsNullOrEmpty(ticket) && !string.IsNullOrEmpty(randstr);

                    WriteJson(context.Response, ok
                        ? "{\"ok\":true}"
                        : "{\"ok\":false,\"error\":" + JsonConvert.SerializeObject(error ?? "unknown") + "}");

                    if (ok)
                    {
                        tcs.TrySetResult(new TencentCaptchaResult
                        {
                            Ticket = ticket,
                            Randstr = randstr
                        });
                    }
                    else
                    {
                        tcs.TrySetException(new InvalidOperationException(error ?? "Tencent captcha failed."));
                    }
                    return;
                }

                if (path.Equals("/done", StringComparison.OrdinalIgnoreCase))
                {
                    WriteHtml(context.Response,
                        "<html><body style='font-family:sans-serif;padding:24px'><h3>Done</h3><p>Return to the app.</p></body></html>");
                    return;
                }

                context.Response.StatusCode = 404;
                WriteText(context.Response, "not found");
            }
            catch (Exception ex)
            {
                tcs.TrySetException(ex);
                try
                {
                    context.Response.StatusCode = 500;
                    WriteText(context.Response, ex.Message);
                }
                catch
                {
                    /* ignore */
                }
            }
        }

        private static void WriteHtml(HttpListenerResponse response, string html)
        {
            var buffer = Encoding.UTF8.GetBytes(html);
            response.ContentType = "text/html; charset=utf-8";
            response.ContentLength64 = buffer.Length;
            response.OutputStream.Write(buffer, 0, buffer.Length);
            response.OutputStream.Close();
        }

        private static void WriteJson(HttpListenerResponse response, string json)
        {
            var buffer = Encoding.UTF8.GetBytes(json);
            response.ContentType = "application/json; charset=utf-8";
            response.ContentLength64 = buffer.Length;
            response.OutputStream.Write(buffer, 0, buffer.Length);
            response.OutputStream.Close();
        }

        private static void WriteText(HttpListenerResponse response, string text)
        {
            var buffer = Encoding.UTF8.GetBytes(text ?? string.Empty);
            response.ContentType = "text/plain; charset=utf-8";
            response.ContentLength64 = buffer.Length;
            response.OutputStream.Write(buffer, 0, buffer.Length);
            response.OutputStream.Close();
        }

        private static int GetFreePort()
        {
            var l = new TcpListener(IPAddress.Loopback, 0);
            l.Start();
            var port = ((IPEndPoint)l.LocalEndpoint).Port;
            l.Stop();
            return port;
        }

        private static string BuildHtml(string appId)
        {
            return string.Format(@"<!DOCTYPE html>
<html>
<head>
  <meta charset=""utf-8"" />
  <title>KGLite captcha</title>
  <script src=""https://turing.captcha.qcloud.com/TCaptcha.js""></script>
</head>
<body style=""font-family:Segoe UI,sans-serif;padding:24px"">
  <h3>KuGou security verify</h3>
  <p id=""msg"">Loading Tencent captcha...</p>
  <script>
    var appId = {0};
    function setMsg(msg) {{
      document.getElementById('msg').innerText = msg;
    }}
    function postResult(payload) {{
      return fetch('/callback', {{
        method: 'POST',
        headers: {{ 'Content-Type': 'application/json' }},
        body: JSON.stringify(payload)
      }}).then(function (r) {{ return r.json(); }});
    }}
    function fail(msg) {{
      setMsg(msg);
      postResult({{ error: msg }}).catch(function () {{}});
    }}
    function start() {{
      if (typeof TencentCaptcha === 'undefined') {{
        fail('TencentCaptcha load failed');
        return;
      }}
      var captcha = new TencentCaptcha(appId, function (res) {{
        if (res && res.ret === 0 && res.ticket && res.randstr) {{
          setMsg('Verified, posting ticket...');
          postResult({{ ticket: res.ticket, randstr: res.randstr }})
            .then(function () {{
              setMsg('Done. Return to the app.');
              location.href = '/done';
            }})
            .catch(function (e) {{
              fail('Post failed: ' + e);
            }});
        }} else {{
          fail('Cancelled or failed ret=' + (res && res.ret));
        }}
      }}, {{ type: '', showHeader: false, ready: function () {{}} }});
      captcha.show();
      setMsg('Complete the captcha');
    }}
    window.onload = start;
  </script>
</body>
</html>", ToJsString(appId));
        }

        private static string ToJsString(string value)
        {
            return "\"" + (value ?? string.Empty)
                .Replace("\\", "\\\\")
                .Replace("\"", "\\\"")
                .Replace("\r", "\\r")
                .Replace("\n", "\\n") + "\"";
        }
    }
}
