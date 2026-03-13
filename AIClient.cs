using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace FanControl.AIPlugin
{
    /// <summary>
    /// AI 大模型客户端，通过 OpenAI 兼容 API 与各种大模型通信。
    /// 集成多语言 Prompt、负载感知、风扇映射、用量统计等功能。
    /// </summary>
    public class AIClient : IDisposable
    {
        private HttpClient? _httpClient;
        private readonly AIConfig _config;
        private readonly Action<string>? _logAction;
        private bool _disposed;

        // 上次推荐结果
        private Dictionary<string, int>? _lastRecommendation;

        // 外部注入的增强模块
        public SceneManager? SceneManager { get; set; }
        public FanMapping? FanMapping { get; set; }
        public SystemLoadCollector? SystemLoadCollector { get; set; }
        public UsageTracker? UsageTracker { get; set; }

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

            if (!string.IsNullOrWhiteSpace(_config.ApiKey) &&
                _config.ApiKey != "your-api-key-here")
            {
                _httpClient.DefaultRequestHeaders.Authorization =
                    new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", _config.ApiKey);
            }

            _httpClient.DefaultRequestHeaders.Add("User-Agent", "FanControl.AIPlugin/2.0");
        }

        /// <summary>
        /// 向 AI 模型发送温度数据，获取风扇转速建议。内置指数退避重试。
        /// </summary>
        public async Task<Dictionary<string, int>> GetFanSpeedRecommendationAsync(
            Dictionary<string, float> temperatureData,
            List<string> fanIds,
            CancellationToken cancellationToken = default)
        {
            Exception? lastException = null;
            int retryCount = 0;

            for (int attempt = 0; attempt <= _config.MaxRetries; attempt++)
            {
                try
                {
                    if (attempt > 0)
                    {
                        retryCount++;
                        var delay = _config.RetryBaseDelaySeconds * (int)Math.Pow(2, attempt - 1);
                        _logAction?.Invoke($"Retry {attempt}, waiting {delay}s...");
                        await Task.Delay(TimeSpan.FromSeconds(delay), cancellationToken);
                    }

                    var sw = Stopwatch.StartNew();
                    var result = await SendRequestAsync(temperatureData, fanIds, cancellationToken);
                    sw.Stop();

                    // 补全缺失的风扇 ID
                    foreach (var fanId in fanIds)
                    {
                        if (!result.ContainsKey(fanId))
                        {
                            result[fanId] = _lastRecommendation != null &&
                                            _lastRecommendation.TryGetValue(fanId, out int lastSpeed)
                                ? lastSpeed
                                : _config.FallbackSpeedPercent;
                        }
                    }

                    _lastRecommendation = new Dictionary<string, int>(result);

                    // 记录用量统计
                    UsageTracker?.RecordCall(true, 0, 0, sw.ElapsedMilliseconds, retryCount);

                    return result;
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    lastException = ex;
                    _logAction?.Invoke($"Request failed (attempt {attempt + 1}/{_config.MaxRetries + 1}): {ex.Message}");
                }
            }

            // 全部失败，记录统计
            UsageTracker?.RecordCall(false, 0, 0, 0, retryCount);
            throw lastException ?? new Exception("AI request failed after all retries.");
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
                throw new InvalidOperationException("HTTP client not initialized.");

            // 构建系统提示词
            var systemPrompt = BuildSystemPrompt();

            // 构建用户消息
            var userMessage = BuildUserMessage(temperatureData, fanIds);

            if (_config.EnableDebugLog)
            {
                _logAction?.Invoke($"[System Prompt]:\n{systemPrompt}");
                _logAction?.Invoke($"[User Message]:\n{userMessage}");
            }

            var requestBody = new
            {
                model = _config.ModelName,
                messages = new[]
                {
                    new { role = "system", content = systemPrompt },
                    new { role = "user", content = userMessage }
                },
                temperature = 0.2,
                max_tokens = 500
            };

            var jsonContent = JsonConvert.SerializeObject(requestBody);
            var httpContent = new StringContent(jsonContent, Encoding.UTF8, "application/json");
            var apiUrl = BuildApiUrl();

            _logAction?.Invoke($"Requesting AI: {_config.ModelName} @ {apiUrl}");

            var response = await _httpClient.PostAsync(apiUrl, httpContent, cancellationToken);
            var responseContent = await response.Content.ReadAsStringAsync();

            if (_config.EnableDebugLog)
            {
                _logAction?.Invoke($"AI response (HTTP {response.StatusCode}):\n{responseContent}");
            }

            if (!response.IsSuccessStatusCode)
            {
                throw new HttpRequestException(
                    $"AI API error (HTTP {(int)response.StatusCode}): {TruncateForLog(responseContent, 200)}");
            }

            return ParseAIResponse(responseContent, fanIds);
        }

        /// <summary>
        /// 构建系统提示词，集成场景模式、多语言和风扇映射信息。
        /// </summary>
        private string BuildSystemPrompt()
        {
            // 如果用户自定义了 SystemPrompt，优先使用
            if (!string.IsNullOrWhiteSpace(_config.SystemPrompt))
            {
                var prompt = _config.SystemPrompt;

                // 附加场景信息
                if (SceneManager != null)
                {
                    prompt += SceneManager.GetScenePromptSuffix();
                }

                // 附加风扇映射信息
                if (FanMapping != null && FanMapping.HasRules)
                {
                    prompt += FanMapping.GetMappingDescription();
                }

                return prompt;
            }

            // 使用多语言 Prompt 管理器
            var language = _config.Language ?? "zh";
            var basePrompt = PromptManager.GetSystemPrompt(language);

            // 附加场景信息
            if (SceneManager != null)
            {
                basePrompt += SceneManager.GetScenePromptSuffix();
            }

            // 附加风扇映射信息
            if (FanMapping != null && FanMapping.HasRules)
            {
                basePrompt += FanMapping.GetMappingDescription();
            }

            return basePrompt;
        }

        /// <summary>
        /// 构建用户消息，包含温度数据、趋势、负载和上次推荐。
        /// </summary>
        private string BuildUserMessage(Dictionary<string, float> temperatureData, List<string> fanIds)
        {
            var language = _config.Language ?? "zh";
            var templates = PromptManager.GetTemplates(language);

            var sb = new StringBuilder();
            sb.AppendLine(templates.SensorHeader);

            // 分离温度和趋势
            var temps = new Dictionary<string, float>();
            var trends = new Dictionary<string, float>();

            foreach (var kvp in temperatureData)
            {
                if (kvp.Key.EndsWith("_trend"))
                    trends[kvp.Key.Replace("_trend", "")] = kvp.Value;
                else
                    temps[kvp.Key] = kvp.Value;
            }

            foreach (var kvp in temps)
            {
                var trendStr = "";
                if (trends.TryGetValue(kvp.Key, out float trend))
                {
                    if (trend > 1.0f) trendStr = templates.TrendRapidUp;
                    else if (trend > 0.3f) trendStr = templates.TrendSlowUp;
                    else if (trend < -1.0f) trendStr = templates.TrendRapidDown;
                    else if (trend < -0.3f) trendStr = templates.TrendSlowDown;
                    else trendStr = templates.TrendStable;
                }
                sb.AppendLine($"  - {kvp.Key}: {kvp.Value:F1}°C{trendStr}");
            }

            // 系统负载信息
            if (SystemLoadCollector != null && SystemLoadCollector.IsAvailable)
            {
                sb.AppendLine();
                sb.Append(SystemLoadCollector.GetLoadSummary(templates));
            }

            sb.AppendLine();
            sb.AppendLine(templates.FanHeader);
            foreach (var fanId in fanIds)
            {
                sb.AppendLine($"  - {fanId}");
            }

            // 上次推荐
            if (_lastRecommendation != null && _lastRecommendation.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine(templates.LastRecommendation);
                foreach (var kvp in _lastRecommendation)
                {
                    sb.AppendLine($"  - {kvp.Key}: {kvp.Value}%");
                }
            }

            sb.AppendLine();
            sb.AppendLine(templates.Instruction);

            return sb.ToString();
        }

        /// <summary>
        /// 构建 API 请求 URL。
        /// </summary>
        private string BuildApiUrl()
        {
            var endpoint = _config.ApiEndpoint.TrimEnd('/');

            if (endpoint.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase))
                return endpoint;

            if (System.Text.RegularExpressions.Regex.IsMatch(endpoint, @"/v\d+$",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                return endpoint + "/chat/completions";

            if (endpoint.EndsWith("/compatible-mode/v1", StringComparison.OrdinalIgnoreCase) ||
                endpoint.EndsWith("/openai/v1", StringComparison.OrdinalIgnoreCase))
                return endpoint + "/chat/completions";

            return endpoint + "/v1/chat/completions";
        }

        /// <summary>
        /// 解析 AI 的 JSON 响应。
        /// </summary>
        private Dictionary<string, int> ParseAIResponse(string responseJson, List<string> fanIds)
        {
            var result = new Dictionary<string, int>();

            try
            {
                var responseObj = JObject.Parse(responseJson);
                var content = responseObj["choices"]?[0]?["message"]?["content"]?.ToString();

                // 尝试提取 Token 用量
                var usage = responseObj["usage"];
                if (usage != null && UsageTracker != null)
                {
                    var inputTokens = usage["prompt_tokens"]?.Value<int>() ?? 0;
                    var outputTokens = usage["completion_tokens"]?.Value<int>() ?? 0;
                    // 更新最近一次记录的 Token 数（覆盖之前记录的 0）
                    UsageTracker.RecordCall(true, inputTokens, outputTokens, 0, 0);
                }

                if (string.IsNullOrWhiteSpace(content))
                {
                    _logAction?.Invoke("No valid content in AI response.");
                    return GetFallbackSpeeds(fanIds);
                }

                var jsonContent = ExtractJsonFromContent(content ?? string.Empty);

                if (string.IsNullOrWhiteSpace(jsonContent))
                {
                    _logAction?.Invoke($"Cannot extract JSON from AI response: {TruncateForLog(content ?? string.Empty, 300)}");
                    return GetFallbackSpeeds(fanIds);
                }

                var fanData = JObject.Parse(jsonContent!);
                var fans = (fanData["fans"] as JObject) ?? fanData;

                foreach (var prop in fans.Properties())
                {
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

                _logAction?.Invoke($"AI recommended speeds: {JsonConvert.SerializeObject(result)}");
            }
            catch (Exception ex)
            {
                _logAction?.Invoke($"Failed to parse AI response: {ex.Message}");
                return GetFallbackSpeeds(fanIds);
            }

            return result;
        }

        /// <summary>
        /// 从 AI 响应内容中提取 JSON 字符串。
        /// </summary>
        private string? ExtractJsonFromContent(string content)
        {
            content = content.Trim();

            // 直接解析
            if (content.StartsWith("{"))
            {
                try { JObject.Parse(content); return content; }
                catch { }
            }

            // ```json 代码块
            var codeBlockStart = content.IndexOf("```json", StringComparison.OrdinalIgnoreCase);
            if (codeBlockStart >= 0)
            {
                var jsonStart = content.IndexOf('\n', codeBlockStart) + 1;
                var jsonEnd = content.IndexOf("```", jsonStart);
                if (jsonEnd > jsonStart)
                    return content.Substring(jsonStart, jsonEnd - jsonStart).Trim();
            }

            // ``` 代码块
            codeBlockStart = content.IndexOf("```", StringComparison.OrdinalIgnoreCase);
            if (codeBlockStart >= 0)
            {
                var jsonStart = content.IndexOf('\n', codeBlockStart) + 1;
                var jsonEnd = content.IndexOf("```", jsonStart);
                if (jsonEnd > jsonStart)
                    return content.Substring(jsonStart, jsonEnd - jsonStart).Trim();
            }

            // 花括号提取
            var firstBrace = content.IndexOf('{');
            var lastBrace = content.LastIndexOf('}');
            if (firstBrace >= 0 && lastBrace > firstBrace)
            {
                var candidate = content.Substring(firstBrace, lastBrace - firstBrace + 1);
                try { JObject.Parse(candidate); return candidate; }
                catch { }
            }

            return null;
        }

        private Dictionary<string, int> GetFallbackSpeeds(List<string> fanIds)
        {
            var result = new Dictionary<string, int>();
            foreach (var id in fanIds)
                result[id] = _config.FallbackSpeedPercent;
            return result;
        }

        /// <summary>
        /// 测试 API 连接。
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
                _logAction?.Invoke($"API connection test failed: {ex.Message}");
                return false;
            }
        }

        private static string TruncateForLog(string text, int maxLength)
        {
            if (string.IsNullOrEmpty(text) || text.Length <= maxLength) return text;
            return text.Substring(0, maxLength) + "...(truncated)";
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
