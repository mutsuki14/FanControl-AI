using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;

namespace FanControl.AIPlugin
{
    /// <summary>
    /// API 用量统计与费用估算。
    /// 记录 API 调用次数、Token 消耗、响应时间，并估算费用。
    /// </summary>
    public class UsageTracker
    {
        private readonly Action<string>? _logAction;
        private readonly string _statsFilePath;
        private readonly object _lock = new object();

        /// <summary>当前会话统计。</summary>
        public UsageStats CurrentSession { get; private set; }

        /// <summary>累计统计（跨会话）。</summary>
        public UsageStats Lifetime { get; private set; }

        /// <summary>每千 Token 的输入价格（美元）。</summary>
        public double InputPricePer1KTokens { get; set; } = 0.0;

        /// <summary>每千 Token 的输出价格（美元）。</summary>
        public double OutputPricePer1KTokens { get; set; } = 0.0;

        public UsageTracker(Action<string>? logAction = null, string statsDirectory = "")
        {
            _logAction = logAction;

            var dir = string.IsNullOrEmpty(statsDirectory)
                ? Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Plugins")
                : statsDirectory;

            _statsFilePath = Path.Combine(dir, "FanControl.AIPlugin.stats.json");

            CurrentSession = new UsageStats();
            Lifetime = LoadLifetimeStats();
        }

        /// <summary>
        /// 记录一次 API 调用。
        /// </summary>
        public void RecordCall(
            bool success,
            int inputTokens = 0,
            int outputTokens = 0,
            double responseTimeMs = 0,
            int retryCount = 0)
        {
            lock (_lock)
            {
                // 更新当前会话
                CurrentSession.TotalCalls++;
                if (success)
                    CurrentSession.SuccessfulCalls++;
                else
                    CurrentSession.FailedCalls++;

                CurrentSession.TotalInputTokens += inputTokens;
                CurrentSession.TotalOutputTokens += outputTokens;
                CurrentSession.TotalRetries += retryCount;

                if (responseTimeMs > 0)
                {
                    CurrentSession.TotalResponseTimeMs += responseTimeMs;
                    if (responseTimeMs < CurrentSession.MinResponseTimeMs || CurrentSession.MinResponseTimeMs == 0)
                        CurrentSession.MinResponseTimeMs = responseTimeMs;
                    if (responseTimeMs > CurrentSession.MaxResponseTimeMs)
                        CurrentSession.MaxResponseTimeMs = responseTimeMs;
                }

                // 更新累计统计
                Lifetime.TotalCalls++;
                if (success)
                    Lifetime.SuccessfulCalls++;
                else
                    Lifetime.FailedCalls++;

                Lifetime.TotalInputTokens += inputTokens;
                Lifetime.TotalOutputTokens += outputTokens;
                Lifetime.TotalRetries += retryCount;

                if (responseTimeMs > 0)
                {
                    Lifetime.TotalResponseTimeMs += responseTimeMs;
                    if (responseTimeMs < Lifetime.MinResponseTimeMs || Lifetime.MinResponseTimeMs == 0)
                        Lifetime.MinResponseTimeMs = responseTimeMs;
                    if (responseTimeMs > Lifetime.MaxResponseTimeMs)
                        Lifetime.MaxResponseTimeMs = responseTimeMs;
                }

                // 每 10 次调用保存一次
                if (Lifetime.TotalCalls % 10 == 0)
                {
                    SaveLifetimeStats();
                }
            }
        }

        /// <summary>
        /// 获取估算费用（美元）。
        /// </summary>
        public double GetEstimatedCost(bool lifetime = false)
        {
            var stats = lifetime ? Lifetime : CurrentSession;
            var inputCost = (stats.TotalInputTokens / 1000.0) * InputPricePer1KTokens;
            var outputCost = (stats.TotalOutputTokens / 1000.0) * OutputPricePer1KTokens;
            return inputCost + outputCost;
        }

        /// <summary>
        /// 获取统计摘要文本。
        /// </summary>
        public string GetSummary(bool lifetime = false)
        {
            var stats = lifetime ? Lifetime : CurrentSession;
            var label = lifetime ? "Lifetime" : "Session";
            var avgResponseTime = stats.TotalCalls > 0
                ? stats.TotalResponseTimeMs / stats.TotalCalls
                : 0;
            var successRate = stats.TotalCalls > 0
                ? (double)stats.SuccessfulCalls / stats.TotalCalls * 100
                : 0;

            return $"[{label} Stats] " +
                   $"Calls: {stats.TotalCalls} (success: {stats.SuccessfulCalls}, failed: {stats.FailedCalls}) | " +
                   $"Tokens: {stats.TotalInputTokens} in / {stats.TotalOutputTokens} out | " +
                   $"Avg response: {avgResponseTime:F0}ms | " +
                   $"Success rate: {successRate:F1}% | " +
                   $"Est. cost: ${GetEstimatedCost(lifetime):F4}";
        }

        /// <summary>
        /// 保存累计统计到文件。
        /// </summary>
        public void SaveLifetimeStats()
        {
            try
            {
                Lifetime.LastUpdated = DateTime.Now;
                var json = JsonConvert.SerializeObject(Lifetime, Formatting.Indented);
                File.WriteAllText(_statsFilePath, json);
            }
            catch (Exception ex)
            {
                _logAction?.Invoke($"[UsageTracker] Failed to save stats: {ex.Message}");
            }
        }

        private UsageStats LoadLifetimeStats()
        {
            try
            {
                if (File.Exists(_statsFilePath))
                {
                    var json = File.ReadAllText(_statsFilePath);
                    return JsonConvert.DeserializeObject<UsageStats>(json) ?? new UsageStats();
                }
            }
            catch (Exception ex)
            {
                _logAction?.Invoke($"[UsageTracker] Failed to load stats: {ex.Message}");
            }
            return new UsageStats();
        }
    }

    /// <summary>
    /// 用量统计数据。
    /// </summary>
    public class UsageStats
    {
        [JsonProperty("totalCalls")]
        public int TotalCalls { get; set; }

        [JsonProperty("successfulCalls")]
        public int SuccessfulCalls { get; set; }

        [JsonProperty("failedCalls")]
        public int FailedCalls { get; set; }

        [JsonProperty("totalInputTokens")]
        public long TotalInputTokens { get; set; }

        [JsonProperty("totalOutputTokens")]
        public long TotalOutputTokens { get; set; }

        [JsonProperty("totalRetries")]
        public int TotalRetries { get; set; }

        [JsonProperty("totalResponseTimeMs")]
        public double TotalResponseTimeMs { get; set; }

        [JsonProperty("minResponseTimeMs")]
        public double MinResponseTimeMs { get; set; }

        [JsonProperty("maxResponseTimeMs")]
        public double MaxResponseTimeMs { get; set; }

        [JsonProperty("lastUpdated")]
        public DateTime LastUpdated { get; set; } = DateTime.Now;

        [JsonIgnore]
        public double AverageResponseTimeMs => TotalCalls > 0
            ? TotalResponseTimeMs / TotalCalls
            : 0;

        [JsonIgnore]
        public double SuccessRate => TotalCalls > 0
            ? (double)SuccessfulCalls / TotalCalls * 100
            : 0;
    }
}
