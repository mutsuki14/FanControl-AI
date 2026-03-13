using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace FanControl.AIPlugin
{
    /// <summary>
    /// AI 大模型客户端，通过 OpenAI 兼容 API 与各种大模型通信。
    /// 支持 OpenAI、DeepSeek、通义千问、Ollama 等兼容 OpenAI API 格式的模型。
    /// </summary>
    public class AIClient : IDisposable
    {
        private HttpClient? _httpClient;
        private readonly AIConfig _config;
        private readonly Action<string>? _logAction;
        private bool _disposed;

        // 保存上一次的推荐结果，用于在 AI 返回部分结果时补全
        private Dictionary<string, int>? _lastRecommendation;

        public AIClient(AIConfig config, Action<string>? logAction = null)
        {
            _config = config ?? throw new ArgumentNullException(nameof(config));
            _logAction = logAction;
            InitializeHttpClient();
        }

        private void InitializeHttpClient()
        {
            _httpClient?.Dispose();
            _httpClient = new HttpClient
            {
                Timeout = TimeSpan.FromSeconds(_config.RequestTimeoutSeconds)
            };

            // 本地部署模型（Ollama、LM Studio）不需要 API Key
            if (!string.IsNullOrWhiteSpace(_config.ApiKey) &&
                _config.ApiKey != "your-api-key-here")
            {
                _httpClient.DefaultRequestHeaders.Authorization =
                    new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", _config.ApiKey);
            }

            _httpClient.DefaultRequestHeaders.Add("User-Agent", "FanControl.AIPlugin/1.0");
        }

        /// <summary>
        /// 向 AI 模型发送温度数据，获取风扇转速建议。
        /// 内置指数退避重试机制。
        /// </summary>
        public async Task<Dictionary<string, int>> GetFanSpeedRecommendationAsync(
            Dictionary<string, float> temperatureData,
            List<string> fanIds,
            CancellationToken cancellationToken = default)
        {
            Exception? lastException = null;

            for (int attempt = 0; attempt <= _config.MaxRetries; attempt++)
            {
                try
                {
                    if (attempt > 0)
                    {
                        // 指数退避等待
                        var delay = _config.RetryBaseDelaySeconds * (int)Math.Pow(2, attempt - 1);
                        _logAction?.Invoke($"[AIPlugin] 第 {attempt} 次重试，等待 {delay} 秒...");
                        await Task.Delay(TimeSpan.FromSeconds(delay), cancellationToken);
                    }

                    var result = await SendRequestAsync(temperatureData, fanIds, cancellationToken);

                    // 补全缺失的风扇 ID（使用上次推荐值或后备值）
                    foreach (var fanId in fanIds)
                    {
                        if (!result.ContainsKey(fanId))
                        {
                            if (_lastRecommendation != null && _lastRecommendation.TryGetValue(fanId, out int lastSpeed))
                            {
                                result[fanId] = lastSpeed;
                            }
                            else
                            {
                                result[fanId] = _config.FallbackSpeedPercent;
                            }
                        }
                    }

                    _lastRecommendation = new Dictionary<string, int>(result);
                    return result;
                }
                catch (OperationCanceledException)
                {
                    throw; // 不重试取消操作
                }
                catch (Exception ex)
                {
                    lastException = ex;
                    _logAction?.Invoke($"[AIPlugin] 请求失败 (尝试 {attempt + 1}/{_config.MaxRetries + 1}): {ex.Message}");
                }
            }

            throw lastException ?? new Exception("AI 请求失败，已用尽所有重试次数。");
        }

        /// <summary>
        /// 发送单次 AI 请求。
        /// </summary>
        private async Task<Dictionary<string, int>> SendRequestAsync(
            Dictionary<string, float> temperatureData,
            List<string> fanIds,
            CancellationToken cancellationToken)
        {
            if (_httpClient == null)
            {
                throw new InvalidOperationException("HTTP client not initialized.");
            }

            // 构建用户消息
            var userMessage = BuildUserMessage(temperatureData, fanIds);

            if (_config.EnableDebugLog)
            {
                _logAction?.Invoke($"[AIPlugin] 发送请求到 AI:\n{userMessage}");
            }

            // 构建 OpenAI 兼容的请求体
            var requestBody = new
            {
                model = _config.ModelName,
                messages = new[]
                {
                    new { role = "system", content = _config.SystemPrompt },
                    new { role = "user", content = userMessage }
                },
                temperature = 0.2,
                max_tokens = 500
            };

            var jsonContent = JsonConvert.SerializeObject(requestBody);
            var httpContent = new StringContent(jsonContent, Encoding.UTF8, "application/json");

            // 构建完整的 API URL
            var apiUrl = BuildApiUrl();

            _logAction?.Invoke($"[AIPlugin] 正在请求 AI 模型: {_config.ModelName} @ {apiUrl}");

            var response = await _httpClient.PostAsync(apiUrl, httpContent, cancellationToken);
            var responseContent = await response.Content.ReadAsStringAsync();

            if (_config.EnableDebugLog)
            {
                _logAction?.Invoke($"[AIPlugin] AI 响应 (HTTP {response.StatusCode}):\n{responseContent}");
            }

            if (!response.IsSuccessStatusCode)
            {
                throw new HttpRequestException(
                    $"AI API 请求失败 (HTTP {(int)response.StatusCode}): {TruncateForLog(responseContent, 200)}");
            }

            // 解析响应
            return ParseAIResponse(responseContent, fanIds);
        }

        /// <summary>
        /// 构建发送给 AI 的用户消息，包含温度数据和趋势信息。
        /// </summary>
        private string BuildUserMessage(Dictionary<string, float> temperatureData, List<string> fanIds)
        {
            var sb = new StringBuilder();
            sb.AppendLine("当前传感器温度数据：");

            // 分离实际温度和趋势数据
            var temps = new Dictionary<string, float>();
            var trends = new Dictionary<string, float>();

            foreach (var kvp in temperatureData)
            {
                if (kvp.Key.EndsWith("_trend"))
                {
                    trends[kvp.Key.Replace("_trend", "")] = kvp.Value;
                }
                else
                {
                    temps[kvp.Key] = kvp.Value;
                }
            }

            foreach (var kvp in temps)
            {
                var trendStr = "";
                if (trends.TryGetValue(kvp.Key, out float trend))
                {
                    if (trend > 1.0f) trendStr = " [快速上升 ↑↑]";
                    else if (trend > 0.3f) trendStr = " [缓慢上升 ↑]";
                    else if (trend < -1.0f) trendStr = " [快速下降 ↓↓]";
                    else if (trend < -0.3f) trendStr = " [缓慢下降 ↓]";
                    else trendStr = " [稳定 →]";
                }
                sb.AppendLine($"  - {kvp.Key}: {kvp.Value:F1}°C{trendStr}");
            }

            sb.AppendLine();
            sb.AppendLine("需要控制的风扇 ID 列表：");
            foreach (var fanId in fanIds)
            {
                sb.AppendLine($"  - {fanId}");
            }

            // 如果有上次推荐结果，也提供给 AI 作为参考
            if (_lastRecommendation != null && _lastRecommendation.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("上一次推荐的风扇转速（供参考，避免频繁大幅变动）：");
                foreach (var kvp in _lastRecommendation)
                {
                    sb.AppendLine($"  - {kvp.Key}: {kvp.Value}%");
                }
            }

            sb.AppendLine();
            sb.AppendLine("请根据以上温度数据，为每个风扇推荐合适的转速百分比（0-100）。");

            return sb.ToString();
        }

        /// <summary>
        /// 构建 API 请求 URL。
        /// 智能处理各种端点格式。
        /// </summary>
        private string BuildApiUrl()
        {
            var endpoint = _config.ApiEndpoint.TrimEnd('/');

            // 如果端点已经包含 /chat/completions，直接使用
            if (endpoint.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase))
            {
                return endpoint;
            }

            // 如果端点以 /v1 或 /v4 等版本号结尾，追加 /chat/completions
            if (System.Text.RegularExpressions.Regex.IsMatch(endpoint, @"/v\d+$", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            {
                return endpoint + "/chat/completions";
            }

            // 如果端点以 /compatible-mode/v1 结尾（通义千问），追加 /chat/completions
            if (endpoint.EndsWith("/compatible-mode/v1", StringComparison.OrdinalIgnoreCase))
            {
                return endpoint + "/chat/completions";
            }

            // 如果端点以 /openai/v1 结尾（Groq），追加 /chat/completions
            if (endpoint.EndsWith("/openai/v1", StringComparison.OrdinalIgnoreCase))
            {
                return endpoint + "/chat/completions";
            }

            // 默认追加 /v1/chat/completions
            return endpoint + "/v1/chat/completions";
        }

        /// <summary>
        /// 解析 AI 的 JSON 响应，提取风扇转速建议。
        /// </summary>
        private Dictionary<string, int> ParseAIResponse(string responseJson, List<string> fanIds)
        {
            var result = new Dictionary<string, int>();

            try
            {
                var responseObj = JObject.Parse(responseJson);

                // 从 OpenAI 兼容格式中提取 assistant 消息内容
                var content = responseObj["choices"]?[0]?["message"]?["content"]?.ToString();

                if (string.IsNullOrWhiteSpace(content))
                {
                    _logAction?.Invoke("[AIPlugin] AI 响应中未找到有效内容。");
                    return GetFallbackSpeeds(fanIds);
                }

                // 尝试从内容中提取 JSON
                var jsonContent = ExtractJsonFromContent(content);

                if (string.IsNullOrWhiteSpace(jsonContent))
                {
                    _logAction?.Invoke($"[AIPlugin] 无法从 AI 响应中提取 JSON: {TruncateForLog(content, 300)}");
                    return GetFallbackSpeeds(fanIds);
                }

                var fanData = JObject.Parse(jsonContent);
                var fans = fanData["fans"] as JObject;

                if (fans == null)
                {
                    // 尝试直接将整个 JSON 作为 fans 字典解析
                    fans = fanData;
                }

                foreach (var prop in fans.Properties())
                {
                    // 跳过非风扇数据的属性
                    if (prop.Name.StartsWith("_")) continue;

                    if (prop.Value.Type == JTokenType.Integer || prop.Value.Type == JTokenType.Float)
                    {
                        int speed = (int)Math.Round(prop.Value.ToObject<double>());
                        result[prop.Name] = Math.Max(0, Math.Min(100, speed));
                    }
                    else if (int.TryParse(prop.Value.ToString(), out int speed))
                    {
                        result[prop.Name] = Math.Max(0, Math.Min(100, speed));
                    }
                }

                _logAction?.Invoke($"[AIPlugin] AI 推荐风扇转速: {JsonConvert.SerializeObject(result)}");
            }
            catch (Exception ex)
            {
                _logAction?.Invoke($"[AIPlugin] 解析 AI 响应失败: {ex.Message}");
                return GetFallbackSpeeds(fanIds);
            }

            return result;
        }

        /// <summary>
        /// 从 AI 响应内容中提取 JSON 字符串。
        /// AI 可能在 JSON 前后包含额外文字或 Markdown 代码块。
        /// </summary>
        private string? ExtractJsonFromContent(string content)
        {
            content = content.Trim();

            // 尝试直接解析（最理想的情况）
            if (content.StartsWith("{"))
            {
                try
                {
                    JObject.Parse(content);
                    return content;
                }
                catch
                {
                    // 不是有效 JSON，继续尝试其他方式
                }
            }

            // 尝试提取 ```json 代码块
            var codeBlockStart = content.IndexOf("```json", StringComparison.OrdinalIgnoreCase);
            if (codeBlockStart >= 0)
            {
                var jsonStart = content.IndexOf('\n', codeBlockStart) + 1;
                var jsonEnd = content.IndexOf("```", jsonStart);
                if (jsonEnd > jsonStart)
                {
                    return content.Substring(jsonStart, jsonEnd - jsonStart).Trim();
                }
            }

            // 尝试提取普通 ``` 代码块
            codeBlockStart = content.IndexOf("```", StringComparison.OrdinalIgnoreCase);
            if (codeBlockStart >= 0)
            {
                var jsonStart = content.IndexOf('\n', codeBlockStart) + 1;
                var jsonEnd = content.IndexOf("```", jsonStart);
                if (jsonEnd > jsonStart)
                {
                    return content.Substring(jsonStart, jsonEnd - jsonStart).Trim();
                }
            }

            // 尝试找到第一个 { 和最后一个 }
            var firstBrace = content.IndexOf('{');
            var lastBrace = content.LastIndexOf('}');
            if (firstBrace >= 0 && lastBrace > firstBrace)
            {
                var candidate = content.Substring(firstBrace, lastBrace - firstBrace + 1);
                try
                {
                    JObject.Parse(candidate);
                    return candidate;
                }
                catch
                {
                    // 提取的内容不是有效 JSON
                }
            }

            return null;
        }

        /// <summary>
        /// 获取后备风扇转速（当 AI 不可用时使用）。
        /// </summary>
        private Dictionary<string, int> GetFallbackSpeeds(List<string> fanIds)
        {
            var result = new Dictionary<string, int>();
            foreach (var id in fanIds)
            {
                result[id] = _config.FallbackSpeedPercent;
            }
            return result;
        }

        /// <summary>
        /// 测试 API 连接是否正常。
        /// </summary>
        public async Task<bool> TestConnectionAsync(CancellationToken cancellationToken = default)
        {
            try
            {
                var testTemp = new Dictionary<string, float> { { "CPU_Test", 45.0f } };
                var testFans = new List<string> { "test_fan" };
                var result = await GetFanSpeedRecommendationAsync(testTemp, testFans, cancellationToken);
                return result.Count > 0;
            }
            catch (Exception ex)
            {
                _logAction?.Invoke($"[AIPlugin] API 连接测试失败: {ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// 截断字符串用于日志输出，避免日志过长。
        /// </summary>
        private static string TruncateForLog(string text, int maxLength)
        {
            if (string.IsNullOrEmpty(text) || text.Length <= maxLength)
                return text;
            return text.Substring(0, maxLength) + "...(已截断)";
        }

        public void Dispose()
        {
            if (!_disposed)
            {
                _httpClient?.Dispose();
                _httpClient = null;
                _disposed = true;
            }
        }
    }
}
