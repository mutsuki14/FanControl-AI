using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace FanControl.AIPlugin
{
    /// <summary>
    /// 本地 Web 配置面板。
    /// 启动一个本地 HTTP 服务，提供图形化配置界面和实时状态监控。
    /// </summary>
    public class WebConfigPanel : IDisposable
    {
        private readonly Action<string>? _logAction;
        private HttpListener? _listener;
        private CancellationTokenSource? _cts;
        private Task? _serverTask;
        private bool _disposed;

        // 外部注入的数据获取委托
        public Func<AIConfig>? GetConfig { get; set; }
        public Action<AIConfig>? SaveConfig { get; set; }
        public Func<PerformanceSummary>? GetPerformance { get; set; }
        public Func<UsageStats>? GetSessionStats { get; set; }
        public Func<UsageStats>? GetLifetimeStats { get; set; }
        public Func<string>? GetCurrentScene { get; set; }
        public Action<string>? SwitchScene { get; set; }
        public Func<Dictionary<string, float>>? GetTemperatures { get; set; }
        public Func<bool>? GetEmergencyStatus { get; set; }

        /// <summary>监听端口。</summary>
        public int Port { get; set; } = 24680;

        /// <summary>是否正在运行。</summary>
        public bool IsRunning => _serverTask != null && !_serverTask.IsCompleted;

        public WebConfigPanel(Action<string>? logAction = null)
        {
            _logAction = logAction;
        }

        /// <summary>
        /// 启动 Web 服务。
        /// </summary>
        public void Start()
        {
            try
            {
                _listener = new HttpListener();
                _listener.Prefixes.Add($"http://localhost:{Port}/");
                _listener.Start();
                _cts = new CancellationTokenSource();
                _serverTask = Task.Run(() => ListenLoop(_cts.Token));
                _logAction?.Invoke($"[WebPanel] Started on http://localhost:{Port}/");
            }
            catch (Exception ex)
            {
                _logAction?.Invoke($"[WebPanel] Failed to start: {ex.Message}");
            }
        }

        private async Task ListenLoop(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested && _listener != null && _listener.IsListening)
            {
                try
                {
                    var context = await _listener.GetContextAsync();
                    _ = Task.Run(() => HandleRequest(context), ct);
                }
                catch (ObjectDisposedException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    if (!ct.IsCancellationRequested)
                    {
                        _logAction?.Invoke($"[WebPanel] Error: {ex.Message}");
                    }
                }
            }
        }

        private void HandleRequest(HttpListenerContext context)
        {
            try
            {
                var path = context.Request.Url?.AbsolutePath ?? "/";
                var method = context.Request.HttpMethod;

                string responseBody;
                string contentType = "application/json";
                int statusCode = 200;

                switch (path)
                {
                    case "/":
                        responseBody = GetDashboardHtml();
                        contentType = "text/html; charset=utf-8";
                        break;

                    case "/api/status":
                        responseBody = GetStatusJson();
                        break;

                    case "/api/config":
                        if (method == "GET")
                            responseBody = GetConfigJson();
                        else if (method == "POST")
                            responseBody = UpdateConfig(context);
                        else
                        {
                            responseBody = "{\"error\":\"Method not allowed\"}";
                            statusCode = 405;
                        }
                        break;

                    case "/api/scene":
                        if (method == "POST")
                            responseBody = HandleSceneSwitch(context);
                        else
                            responseBody = JsonConvert.SerializeObject(new { scene = GetCurrentScene?.Invoke() ?? "unknown" });
                        break;

                    case "/api/performance":
                        responseBody = JsonConvert.SerializeObject(GetPerformance?.Invoke());
                        break;

                    case "/api/usage":
                        responseBody = JsonConvert.SerializeObject(new
                        {
                            session = GetSessionStats?.Invoke(),
                            lifetime = GetLifetimeStats?.Invoke()
                        });
                        break;

                    default:
                        responseBody = "{\"error\":\"Not found\"}";
                        statusCode = 404;
                        break;
                }

                var buffer = Encoding.UTF8.GetBytes(responseBody);
                context.Response.StatusCode = statusCode;
                context.Response.ContentType = contentType;
                context.Response.ContentLength64 = buffer.Length;
                context.Response.Headers.Add("Access-Control-Allow-Origin", "*");
                context.Response.OutputStream.Write(buffer, 0, buffer.Length);
                context.Response.Close();
            }
            catch (Exception ex)
            {
                _logAction?.Invoke($"[WebPanel] Request error: {ex.Message}");
                try { context.Response.Close(); } catch { }
            }
        }

        private string GetStatusJson()
        {
            var temps = GetTemperatures?.Invoke() ?? new Dictionary<string, float>();
            return JsonConvert.SerializeObject(new
            {
                scene = GetCurrentScene?.Invoke() ?? "unknown",
                emergency = GetEmergencyStatus?.Invoke() ?? false,
                temperatures = temps,
                timestamp = DateTime.Now.ToString("o")
            });
        }

        private string GetConfigJson()
        {
            var config = GetConfig?.Invoke();
            return config != null
                ? JsonConvert.SerializeObject(config, Formatting.Indented)
                : "{\"error\":\"Config not available\"}";
        }

        private string UpdateConfig(HttpListenerContext context)
        {
            try
            {
                using var reader = new StreamReader(context.Request.InputStream);
                var body = reader.ReadToEnd();
                var newConfig = JsonConvert.DeserializeObject<AIConfig>(body);
                if (newConfig != null)
                {
                    SaveConfig?.Invoke(newConfig);
                    return "{\"success\":true}";
                }
                return "{\"error\":\"Invalid config\"}";
            }
            catch (Exception ex)
            {
                return JsonConvert.SerializeObject(new { error = ex.Message });
            }
        }

        private string HandleSceneSwitch(HttpListenerContext context)
        {
            try
            {
                using var reader = new StreamReader(context.Request.InputStream);
                var body = reader.ReadToEnd();
                var data = JsonConvert.DeserializeAnonymousType(body, new { scene = "" });
                if (!string.IsNullOrWhiteSpace(data?.scene))
                {
                    SwitchScene?.Invoke(data!.scene!);
                    return JsonConvert.SerializeObject(new { success = true, scene = data!.scene });
                }
                return "{\"error\":\"Missing scene name\"}";
            }
            catch (Exception ex)
            {
                return JsonConvert.SerializeObject(new { error = ex.Message });
            }
        }

        private string GetDashboardHtml()
        {
            return @"<!DOCTYPE html>
<html lang=""en"">
<head>
    <meta charset=""UTF-8"">
    <meta name=""viewport"" content=""width=device-width, initial-scale=1.0"">
    <title>FanControl AI - Dashboard</title>
    <style>
        * { margin: 0; padding: 0; box-sizing: border-box; }
        body { font-family: 'Segoe UI', system-ui, sans-serif; background: #0a0a0f; color: #e0e0e0; }
        .header { background: linear-gradient(135deg, #1a1a2e 0%, #16213e 100%); padding: 20px 30px; border-bottom: 1px solid #2a2a4a; }
        .header h1 { font-size: 24px; color: #4fc3f7; }
        .header .subtitle { color: #888; font-size: 14px; margin-top: 4px; }
        .container { max-width: 1200px; margin: 0 auto; padding: 20px; }
        .grid { display: grid; grid-template-columns: repeat(auto-fit, minmax(350px, 1fr)); gap: 20px; margin-top: 20px; }
        .card { background: #12121a; border: 1px solid #2a2a4a; border-radius: 12px; padding: 20px; }
        .card h2 { font-size: 16px; color: #4fc3f7; margin-bottom: 15px; display: flex; align-items: center; gap: 8px; }
        .stat-row { display: flex; justify-content: space-between; padding: 8px 0; border-bottom: 1px solid #1a1a2a; }
        .stat-label { color: #888; }
        .stat-value { font-weight: 600; color: #e0e0e0; }
        .stat-value.hot { color: #ff5252; }
        .stat-value.warm { color: #ffa726; }
        .stat-value.cool { color: #66bb6a; }
        .scene-btn { padding: 8px 16px; border: 1px solid #2a2a4a; border-radius: 8px; background: #1a1a2e; color: #e0e0e0; cursor: pointer; transition: all 0.2s; }
        .scene-btn:hover { background: #2a2a4e; border-color: #4fc3f7; }
        .scene-btn.active { background: #1a3a5e; border-color: #4fc3f7; color: #4fc3f7; }
        .scene-grid { display: flex; gap: 10px; flex-wrap: wrap; }
        .emergency { background: #2a0a0a; border-color: #ff5252; animation: pulse 1s infinite; }
        @keyframes pulse { 0%, 100% { opacity: 1; } 50% { opacity: 0.7; } }
        .refresh-info { text-align: center; color: #555; font-size: 12px; margin-top: 20px; }
    </style>
</head>
<body>
    <div class=""header"">
        <h1>FanControl AI Dashboard</h1>
        <div class=""subtitle"">Intelligent Fan Speed Control powered by AI</div>
    </div>
    <div class=""container"">
        <div class=""grid"">
            <div class=""card"" id=""status-card"">
                <h2>System Status</h2>
                <div id=""status-content"">Loading...</div>
            </div>
            <div class=""card"">
                <h2>Scene Control</h2>
                <div class=""scene-grid"" id=""scene-buttons"">
                    <button class=""scene-btn"" onclick=""switchScene('silent')"">Silent</button>
                    <button class=""scene-btn"" onclick=""switchScene('balanced')"">Balanced</button>
                    <button class=""scene-btn"" onclick=""switchScene('performance')"">Performance</button>
                    <button class=""scene-btn"" onclick=""switchScene('gaming')"">Gaming</button>
                </div>
            </div>
            <div class=""card"">
                <h2>Temperatures</h2>
                <div id=""temp-content"">Loading...</div>
            </div>
            <div class=""card"">
                <h2>Performance</h2>
                <div id=""perf-content"">Loading...</div>
            </div>
            <div class=""card"">
                <h2>API Usage (Session)</h2>
                <div id=""usage-content"">Loading...</div>
            </div>
        </div>
        <div class=""refresh-info"">Auto-refreshes every 5 seconds</div>
    </div>
    <script>
        async function fetchData() {
            try {
                const [status, perf, usage] = await Promise.all([
                    fetch('/api/status').then(r => r.json()),
                    fetch('/api/performance').then(r => r.json()),
                    fetch('/api/usage').then(r => r.json())
                ]);
                updateStatus(status);
                updateTemperatures(status.temperatures);
                updatePerformance(perf);
                updateUsage(usage);
                updateSceneButtons(status.scene);
                const card = document.getElementById('status-card');
                card.classList.toggle('emergency', status.emergency);
            } catch(e) { console.error(e); }
        }
        function updateStatus(s) {
            document.getElementById('status-content').innerHTML =
                `<div class='stat-row'><span class='stat-label'>Scene</span><span class='stat-value'>${s.scene}</span></div>` +
                `<div class='stat-row'><span class='stat-label'>Emergency</span><span class='stat-value ${s.emergency?""hot"":""cool""}'>${s.emergency?""ACTIVE"":""Normal""}</span></div>`;
        }
        function updateTemperatures(temps) {
            let html = '';
            for (const [k, v] of Object.entries(temps || {})) {
                if (k.endsWith('_trend')) continue;
                const cls = v > 80 ? 'hot' : v > 60 ? 'warm' : 'cool';
                html += `<div class='stat-row'><span class='stat-label'>${k}</span><span class='stat-value ${cls}'>${v.toFixed(1)} C</span></div>`;
            }
            document.getElementById('temp-content').innerHTML = html || 'No data';
        }
        function updatePerformance(p) {
            document.getElementById('perf-content').innerHTML =
                `<div class='stat-row'><span class='stat-label'>Total Queries</span><span class='stat-value'>${p?.totalQueries||0}</span></div>` +
                `<div class='stat-row'><span class='stat-label'>Success Rate</span><span class='stat-value'>${(p?.successRate||0).toFixed(1)}%</span></div>` +
                `<div class='stat-row'><span class='stat-label'>Avg Response</span><span class='stat-value'>${(p?.averageResponseTimeMs||0).toFixed(0)}ms</span></div>` +
                `<div class='stat-row'><span class='stat-label'>Cache Hits</span><span class='stat-value'>${p?.cacheHitQueries||0}</span></div>`;
        }
        function updateUsage(u) {
            const s = u?.session || {};
            document.getElementById('usage-content').innerHTML =
                `<div class='stat-row'><span class='stat-label'>Calls</span><span class='stat-value'>${s.totalCalls||0}</span></div>` +
                `<div class='stat-row'><span class='stat-label'>Input Tokens</span><span class='stat-value'>${s.totalInputTokens||0}</span></div>` +
                `<div class='stat-row'><span class='stat-label'>Output Tokens</span><span class='stat-value'>${s.totalOutputTokens||0}</span></div>`;
        }
        function updateSceneButtons(current) {
            document.querySelectorAll('.scene-btn').forEach(btn => {
                btn.classList.toggle('active', btn.textContent.toLowerCase() === current);
            });
        }
        async function switchScene(name) {
            await fetch('/api/scene', { method: 'POST', headers: {'Content-Type':'application/json'}, body: JSON.stringify({scene:name}) });
            fetchData();
        }
        fetchData();
        setInterval(fetchData, 5000);
    </script>
</body>
</html>";
        }

        /// <summary>
        /// 停止 Web 服务。
        /// </summary>
        public void Stop()
        {
            _cts?.Cancel();
            _listener?.Stop();
            _logAction?.Invoke("[WebPanel] Stopped.");
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Stop();
            _listener?.Close();
            _cts?.Dispose();
        }
    }
}
