using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;

namespace FanControl.AIPlugin
{
    /// <summary>
    /// Webhook 通知系统。
    /// 温度异常或 AI 故障时，通过 Webhook 发送通知。
    /// 支持通用 Webhook、企业微信、钉钉、Telegram、Discord、Slack。
    /// </summary>
    public class WebhookNotifier : IDisposable
    {
        private readonly Action<string>? _logAction;
        private HttpClient? _httpClient;
        private bool _disposed;
        private DateTime _lastNotificationTime;
        private int _notificationCount;

        /// <summary>Webhook URL。</summary>
        public string WebhookUrl { get; set; } = "";

        /// <summary>Webhook 类型。</summary>
        public WebhookType Type { get; set; } = WebhookType.Generic;

        /// <summary>是否启用。</summary>
        public bool Enabled { get; set; } = false;

        /// <summary>最小通知间隔（秒），防止通知轰炸。</summary>
        public int MinIntervalSeconds { get; set; } = 300;

        /// <summary>通知发送次数。</summary>
        public int NotificationCount => _notificationCount;

        public WebhookNotifier(Action<string>? logAction = null)
        {
            _logAction = logAction;
            _httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        }

        /// <summary>
        /// 发送温度警告通知。
        /// </summary>
        public async Task NotifyTemperatureWarning(
            float maxTemperature,
            string sensorName,
            string sceneName)
        {
            var title = "🔥 FanControl AI - Temperature Warning";
            var message = $"High temperature detected!\n" +
                          $"Sensor: {sensorName}\n" +
                          $"Temperature: {maxTemperature:F1}°C\n" +
                          $"Scene: {sceneName}\n" +
                          $"Time: {DateTime.Now:yyyy-MM-dd HH:mm:ss}";

            await SendNotification(title, message);
        }

        /// <summary>
        /// 发送紧急模式通知。
        /// </summary>
        public async Task NotifyEmergencyMode(float maxTemperature, bool activated)
        {
            var status = activated ? "ACTIVATED" : "DEACTIVATED";
            var emoji = activated ? "🚨" : "✅";
            var title = $"{emoji} FanControl AI - Emergency Mode {status}";
            var message = $"Emergency mode has been {status.ToLower()}.\n" +
                          $"Max temperature: {maxTemperature:F1}°C\n" +
                          $"All fans set to: {(activated ? "100%" : "AI control")}\n" +
                          $"Time: {DateTime.Now:yyyy-MM-dd HH:mm:ss}";

            await SendNotification(title, message);
        }

        /// <summary>
        /// 发送 AI 故障通知。
        /// </summary>
        public async Task NotifyAIFailure(string errorMessage, int consecutiveFailures)
        {
            var title = "⚠️ FanControl AI - AI Service Failure";
            var message = $"AI service is experiencing issues.\n" +
                          $"Error: {errorMessage}\n" +
                          $"Consecutive failures: {consecutiveFailures}\n" +
                          $"Fallback mode: Active\n" +
                          $"Time: {DateTime.Now:yyyy-MM-dd HH:mm:ss}";

            await SendNotification(title, message);
        }

        /// <summary>
        /// 发送通用通知。
        /// </summary>
        public async Task SendNotification(string title, string message)
        {
            if (!Enabled || string.IsNullOrWhiteSpace(WebhookUrl)) return;

            // 检查通知间隔
            if ((DateTime.Now - _lastNotificationTime).TotalSeconds < MinIntervalSeconds)
            {
                _logAction?.Invoke("[Webhook] Notification throttled (too frequent).");
                return;
            }

            try
            {
                string json;

                switch (Type)
                {
                    case WebhookType.WeCom:
                        json = BuildWeComPayload(title, message);
                        break;
                    case WebhookType.DingTalk:
                        json = BuildDingTalkPayload(title, message);
                        break;
                    case WebhookType.Telegram:
                        json = BuildTelegramPayload(title, message);
                        break;
                    case WebhookType.Discord:
                        json = BuildDiscordPayload(title, message);
                        break;
                    case WebhookType.Slack:
                        json = BuildSlackPayload(title, message);
                        break;
                    default:
                        json = BuildGenericPayload(title, message);
                        break;
                }

                var content = new StringContent(json, Encoding.UTF8, "application/json");
                var response = await _httpClient!.PostAsync(WebhookUrl, content);

                _lastNotificationTime = DateTime.Now;
                _notificationCount++;

                if (response.IsSuccessStatusCode)
                {
                    _logAction?.Invoke($"[Webhook] Notification sent successfully ({Type}).");
                }
                else
                {
                    _logAction?.Invoke(
                        $"[Webhook] Notification failed: HTTP {(int)response.StatusCode}");
                }
            }
            catch (Exception ex)
            {
                _logAction?.Invoke($"[Webhook] Send failed: {ex.Message}");
            }
        }

        private string BuildGenericPayload(string title, string message)
        {
            return JsonConvert.SerializeObject(new
            {
                title,
                message,
                timestamp = DateTime.Now.ToString("o"),
                source = "FanControl.AIPlugin"
            });
        }

        private string BuildWeComPayload(string title, string message)
        {
            return JsonConvert.SerializeObject(new
            {
                msgtype = "markdown",
                markdown = new
                {
                    content = $"### {title}\n{message}"
                }
            });
        }

        private string BuildDingTalkPayload(string title, string message)
        {
            return JsonConvert.SerializeObject(new
            {
                msgtype = "markdown",
                markdown = new
                {
                    title,
                    text = $"### {title}\n{message}"
                }
            });
        }

        private string BuildTelegramPayload(string title, string message)
        {
            // Telegram Bot API 需要 chat_id，这里通过 URL 传递
            return JsonConvert.SerializeObject(new
            {
                text = $"*{title}*\n\n{message}",
                parse_mode = "Markdown"
            });
        }

        private string BuildDiscordPayload(string title, string message)
        {
            return JsonConvert.SerializeObject(new
            {
                embeds = new[]
                {
                    new
                    {
                        title,
                        description = message,
                        color = 16711680 // Red
                    }
                }
            });
        }

        private string BuildSlackPayload(string title, string message)
        {
            return JsonConvert.SerializeObject(new
            {
                text = $"*{title}*\n{message}"
            });
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _httpClient?.Dispose();
        }
    }

    /// <summary>
    /// Webhook 类型。
    /// </summary>
    public enum WebhookType
    {
        Generic,
        WeCom,
        DingTalk,
        Telegram,
        Discord,
        Slack
    }
}
