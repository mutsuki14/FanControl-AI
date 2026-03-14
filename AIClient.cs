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
    /// 
    /// v2.1 改进：
    ///  - 支持 reasoning_content / reasoning 字段（Step 系列等推理模型）
    ///  - 增大 max_tokens 到 2048，防止推理内容占满输出
    ///  - 内置 PID 后备控制器，AI 失败时平滑过渡
    ///  - 转速稳定性优化：EMA 平滑 + 死区控制
    /// </summary>
    public class AIClient : IDisposable
    {
        private HttpClient? _httpClient;
        private readonly AIConfig _config;
        private readonly Action<string>? _logAction;
        private bool _disposed;

        // 上次推荐结果
        private Dictionary<string, int>? _lastRecommendation;

        // EMA（指数移动平均）平滑历史
        private readonly Dictionary<string, double> _emaSpeeds = new Dictionary<string, double>();
        private const double EMA_ALPHA = 0.3; // EMA 系数，越小越平滑
        private const int DEAD_ZONE = 3;      // 死区：变化小于此值时不更新

        // PID 后备控制器参数
        private float _pidIntegral;
        private float _pidLastError;
        private const float PID_KP = 2.0f;    // 比例系数
        private const float PID_KI = 0.05f;   // 积分系数
        private const float PID_KD = 0.5f;    // 微分系数
        private const float PID_TARGET_TEMP = 65.0f; // 目标温度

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

            _httpClient.DefaultRequestHeaders.Add("User-Agent", "FanControl.AIPlugin/2.1");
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

                    // 应用 EMA 平滑 + 死区控制，防止转速频繁波动
                    result = ApplySmoothing(result);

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

            // 全部 AI 请求失败，使用 PID 后备控制器
            UsageTracker?.RecordCall(false, 0, 0, 0, retryCount);

            _logAction?.Invoke("All AI attempts failed, using PID fallback controller.");
            return GetPIDFallbackSpeeds(temperatureData, fanIds);
        }

        /// <summary>
        /// PID 后备控制器：当 AI 不可用时，基于温度自动计算风扇转速。
        /// 比固定 50% 更智能，能根据温度动态调整。
        /// </summary>
        public Dictionary<string, int> GetPIDFallbackSpeeds(
            Dictionary<string, float> temperatureData,
            List<string> fanIds)
        {
            var result = new Dictionary<string, int>();

            // 获取最高温度（排除趋势数据）
            var maxTemp = temperatureData
                .Where(t => !t.Key.EndsWith("_trend"))
                .Select(t => t.Value)
                .DefaultIfEmpty(50f)
                .Max();

            // 获取目标温度（从场景配置或默认值）
            var targetTemp = PID_TARGET_TEMP;
            if (SceneManager != null)
            {
                var scene = SceneManager.CurrentScene;
                targetTemp = (scene.TemperatureThresholds.Medium + scene.TemperatureThresholds.High) / 2.0f;
            }

            // PID 计算
            var error = maxTemp - targetTemp;
            _pidIntegral += error;
            _pidIntegral = Math.Max(-100, Math.Min(100, _pidIntegral)); // 积分限幅
            var derivative = error - _pidLastError;
            _pidLastError = error;

            var pidOutput = PID_KP * error + PID_KI * _pidIntegral + PID_KD * derivative;

            // 基础转速 + PID 输出
            var baseSpeed = 30; // 基础转速 30%
            var speed = (int)Math.Round(baseSpeed + pidOutput);
            speed = Math.Max(15, Math.Min(100, speed));

            // 应用场景限制
            if (SceneManager != null)
            {
                var scene = SceneManager.CurrentScene;
                speed = Math.Max(scene.MinFanSpeed, Math.Min(scene.MaxFanSpeed, speed));
            }

            foreach (var fanId in fanIds)
            {
                result[fanId] = speed;
            }

            _logAction?.Invoke($"PID fallback: temp={maxTemp:F1}°C, target={targetTemp:F1}°C, " +
                             $"error={error:F1}, speed={speed}%");

            return result;
        }

        /// <summary>
        /// 应用 EMA 平滑和死区控制，防止转速频繁小幅波动。
        /// </summary>
        private Dictionary<string, int> ApplySmoothing(Dictionary<string, int> rawSpeeds)
        {
            var smoothed = new Dictionary<string, int>();

            foreach (var kvp in rawSpeeds)
            {
                var fanId = kvp.Key;
                var rawSpeed = kvp.Value;

                if (_emaSpeeds.TryGetValue(fanId, out double prevEma))
                {
                    // EMA 平滑
                    var newEma = EMA_ALPHA * rawSpeed + (1 - EMA_ALPHA) * prevEma;
                    var roundedSpeed = (int)Math.Round(newEma);

                    // 死区控制：如果变化小于死区阈值，保持上次值
                    if (Math.Abs(roundedSpeed - (int)Math.Round(prevEma)) < DEAD_ZONE)
                    {
                        roundedSpeed = (int)Math.Round(prevEma);
                    }

                    _emaSpeeds[fanId] = newEma;
                    smoothed[fanId] = Math.Max(0, Math.Min(100, roundedSpeed));
                }
                else
                {
                    // 首次记录，直接使用原始值
                    _emaSpeeds[fanId] = rawSpeed;
                    smoothed[fanId] = rawSpeed;
                }
            }

            return smoothed;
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

            // 构建请求体 - max_tokens 增大到 2048，防止推理模型的 reasoning 占满输出
            var requestBody = new Dictionary<string, object>
            {
                ["model"] = _config.ModelName,
                ["messages"] = new[]
                {
                    new { role = "system", content = systemPrompt },
                    new { role = "user", content = userMessage }
                },
                ["temperature"] = 0.1,  // 降低温度，减少随机性
                ["max_tokens"] = 2048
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
        /// 强调输出格式要求，减少推理模型的冗余输出。
        /// </summary>
        private string BuildSystemPrompt()
        {
            string prompt;

            // 如果用户自定义了 SystemPrompt，优先使用
            if (!string.IsNullOrWhiteSpace(_config.SystemPrompt))
            {
                prompt = _config.SystemPrompt;
            }
            else
            {
                // 使用多语言 Prompt 管理器
                var language = _config.Language ?? "zh";
                prompt = PromptManager.GetSystemPrompt(language);
            }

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

            // 强调输出格式（对推理模型特别重要）
            prompt += "\n\nIMPORTANT: You MUST respond with ONLY a JSON object. " +
                     "Do NOT include any explanation, reasoning, or markdown formatting. " +
                     "The response must be parseable as JSON directly. " +
                     "Format: {\"fans\": {\"fan_id\": speed_percent, ...}}";

            return prompt;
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

            // 上次推荐（帮助 AI 保持稳定）
            if (_lastRecommendation != null && _lastRecommendation.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine(templates.LastRecommendation);
                foreach (var kvp in _lastRecommendation)
                {
                    sb.AppendLine($"  - {kvp.Key}: {kvp.Value}%");
                }
                sb.AppendLine();
                // 明确要求保持稳定
                if (language == "zh")
                    sb.AppendLine("注意：如果温度变化不大（<3°C），请尽量保持与上次相同的转速，避免频繁变动。");
                else if (language == "ja")
                    sb.AppendLine("注意：温度変化が小さい場合（<3°C）、前回と同じ速度を維持してください。");
                else
                    sb.AppendLine("Note: If temperature change is small (<3°C), keep the same speeds as last time to avoid frequent changes.");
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
        /// 
        /// 支持多种响应格式：
        ///  1. 标准 OpenAI 格式：choices[0].message.content
        ///  2. 推理模型格式：choices[0].message.reasoning_content（Step 系列等）
        ///  3. 混合格式：content 为空但 reasoning_content 包含 JSON
        ///  4. 其他变体：reasoning、thinking 等字段
        /// </summary>
        private Dictionary<string, int> ParseAIResponse(string responseJson, List<string> fanIds)
        {
            var result = new Dictionary<string, int>();

            try
            {
                var responseObj = JObject.Parse(responseJson);

                // 提取 Token 用量
                var usage = responseObj["usage"];
                if (usage != null && UsageTracker != null)
                {
                    var inputTokens = usage["prompt_tokens"]?.Value<int>() ?? 0;
                    var outputTokens = usage["completion_tokens"]?.Value<int>() ?? 0;
                    UsageTracker.RecordCall(true, inputTokens, outputTokens, 0, 0);
                }

                var message = responseObj["choices"]?[0]?["message"];
                if (message == null)
                {
                    _logAction?.Invoke("No message in AI response.");
                    return GetFallbackSpeeds(fanIds);
                }

                // 按优先级尝试提取内容
                string? content = null;

                // 1. 首先尝试标准 content 字段
                var contentToken = message["content"];
                if (contentToken != null && contentToken.Type != JTokenType.Null)
                {
                    var contentStr = contentToken.ToString().Trim();
                    if (!string.IsNullOrWhiteSpace(contentStr))
                    {
                        content = contentStr;
                    }
                }

                // 2. 如果 content 为空，尝试 reasoning_content（Step 系列模型）
                if (string.IsNullOrWhiteSpace(content))
                {
                    var reasoningContent = message["reasoning_content"]?.ToString()?.Trim();
                    if (!string.IsNullOrWhiteSpace(reasoningContent))
                    {
                        _logAction?.Invoke("Using reasoning_content field (reasoning model detected).");
                        content = reasoningContent;
                    }
                }

                // 3. 尝试 reasoning 字段
                if (string.IsNullOrWhiteSpace(content))
                {
                    var reasoning = message["reasoning"]?.ToString()?.Trim();
                    if (!string.IsNullOrWhiteSpace(reasoning))
                    {
                        _logAction?.Invoke("Using reasoning field.");
                        content = reasoning;
                    }
                }

                // 4. 尝试 thinking 字段（部分模型使用）
                if (string.IsNullOrWhiteSpace(content))
                {
                    var thinking = message["thinking"]?.ToString()?.Trim();
                    if (!string.IsNullOrWhiteSpace(thinking))
                    {
                        _logAction?.Invoke("Using thinking field.");
                        content = thinking;
                    }
                }

                // 5. 如果 content 和 reasoning_content 都有值，优先从 content 提取 JSON
                //    如果 content 没有有效 JSON，再从 reasoning_content 提取
                if (content != null && contentToken != null && contentToken.Type != JTokenType.Null)
                {
                    var contentStr = contentToken.ToString().Trim();
                    if (!string.IsNullOrWhiteSpace(contentStr))
                    {
                        var jsonFromContent = ExtractJsonFromContent(contentStr);
                        if (jsonFromContent != null)
                        {
                            content = contentStr; // 优先使用 content
                        }
                    }
                }

                if (string.IsNullOrWhiteSpace(content))
                {
                    _logAction?.Invoke("No valid content in any response field (content/reasoning_content/reasoning/thinking).");
                    return GetFallbackSpeeds(fanIds);
                }

                // 从内容中提取 JSON
                var jsonContent = ExtractJsonFromContent(content!);

                if (string.IsNullOrWhiteSpace(jsonContent))
                {
                    _logAction?.Invoke($"Cannot extract JSON from AI response: {TruncateForLog(content!, 500)}");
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

                if (result.Count > 0)
                {
                    _logAction?.Invoke($"AI recommended speeds: {JsonConvert.SerializeObject(result)}");
                }
                else
                {
                    _logAction?.Invoke("Parsed JSON but found no valid fan speed entries.");
                    return GetFallbackSpeeds(fanIds);
                }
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
        /// 增强版：支持从推理模型的长文本中提取嵌入的 JSON。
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
                {
                    var candidate = content.Substring(jsonStart, jsonEnd - jsonStart).Trim();
                    try { JObject.Parse(candidate); return candidate; }
                    catch { }
                }
            }

            // ``` 代码块（无语言标记）
            codeBlockStart = content.IndexOf("```", StringComparison.OrdinalIgnoreCase);
            if (codeBlockStart >= 0)
            {
                var jsonStart = content.IndexOf('\n', codeBlockStart) + 1;
                var jsonEnd = content.IndexOf("```", jsonStart);
                if (jsonEnd > jsonStart)
                {
                    var candidate = content.Substring(jsonStart, jsonEnd - jsonStart).Trim();
                    try { JObject.Parse(candidate); return candidate; }
                    catch { }
                }
            }

            // 花括号提取 - 从最后一个完整 JSON 对象开始（推理模型通常在末尾输出 JSON）
            var lastBrace = content.LastIndexOf('}');
            if (lastBrace >= 0)
            {
                // 从后往前找匹配的 {
                int depth = 0;
                for (int i = lastBrace; i >= 0; i--)
                {
                    if (content[i] == '}') depth++;
                    else if (content[i] == '{') depth--;

                    if (depth == 0)
                    {
                        var candidate = content.Substring(i, lastBrace - i + 1);
                        try { JObject.Parse(candidate); return candidate; }
                        catch { break; }
                    }
                }
            }

            // 正向花括号提取（兜底）
            var firstBrace = content.IndexOf('{');
            lastBrace = content.LastIndexOf('}');
            if (firstBrace >= 0 && lastBrace > firstBrace)
            {
                var candidate = content.Substring(firstBrace, lastBrace - firstBrace + 1);
                try { JObject.Parse(candidate); return candidate; }
                catch { }
            }

            // 尝试匹配 "fans" 关键字附近的 JSON
            var fansIndex = content.IndexOf("\"fans\"", StringComparison.OrdinalIgnoreCase);
            if (fansIndex >= 0)
            {
                // 往前找 {
                for (int i = fansIndex; i >= 0; i--)
                {
                    if (content[i] == '{')
                    {
                        // 往后找匹配的 }
                        int depth2 = 0;
                        for (int j = i; j < content.Length; j++)
                        {
                            if (content[j] == '{') depth2++;
                            else if (content[j] == '}') depth2--;

                            if (depth2 == 0)
                            {
                                var candidate = content.Substring(i, j - i + 1);
                                try { JObject.Parse(candidate); return candidate; }
                                catch { break; }
                            }
                        }
                        break;
                    }
                }
            }

            return null;
        }

        private Dictionary<string, int> GetFallbackSpeeds(List<string> fanIds)
        {
            // 如果有上次推荐，优先使用上次推荐（保持稳定）
            if (_lastRecommendation != null && _lastRecommendation.Count > 0)
            {
                _logAction?.Invoke("Using last recommendation as fallback to maintain stability.");
                var result = new Dictionary<string, int>();
                foreach (var id in fanIds)
                {
                    result[id] = _lastRecommendation.TryGetValue(id, out int lastSpeed)
                        ? lastSpeed
                        : _config.FallbackSpeedPercent;
                }
                return result;
            }

            var fallback = new Dictionary<string, int>();
            foreach (var id in fanIds)
                fallback[id] = _config.FallbackSpeedPercent;
            return fallback;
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

        /// <summary>
        /// 重置 PID 控制器状态。
        /// </summary>
        public void ResetPID()
        {
            _pidIntegral = 0;
            _pidLastError = 0;
        }

        /// <summary>
        /// 重置 EMA 平滑历史。
        /// </summary>
        public void ResetSmoothing()
        {
            _emaSpeeds.Clear();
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
