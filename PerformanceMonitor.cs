using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace FanControl.AIPlugin
{
    /// <summary>
    /// 性能监控仪表盘。
    /// 记录 AI 响应时间、成功率、推荐转速分布等统计数据，写入状态文件。
    /// </summary>
    public class PerformanceMonitor
    {
        private readonly Action<string>? _logAction;
        private readonly string _statusFilePath;
        private readonly Queue<PerformanceRecord> _recentRecords;
        private readonly int _maxRecords;
        private readonly object _lock = new object();

        public PerformanceMonitor(Action<string>? logAction = null, string statusDirectory = "", int maxRecords = 100)
        {
            _logAction = logAction;
            _maxRecords = maxRecords;
            _recentRecords = new Queue<PerformanceRecord>();

            var dir = string.IsNullOrEmpty(statusDirectory)
                ? Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Plugins")
                : statusDirectory;

            _statusFilePath = Path.Combine(dir, "FanControl.AIPlugin.status.json");
        }

        /// <summary>
        /// 记录一次 AI 查询的性能数据。
        /// </summary>
        public void Record(
            double responseTimeMs,
            bool success,
            Dictionary<string, int>? speeds = null,
            Dictionary<string, float>? temperatures = null,
            string? sceneName = null,
            bool fromCache = false)
        {
            lock (_lock)
            {
                var record = new PerformanceRecord
                {
                    Timestamp = DateTime.Now,
                    ResponseTimeMs = responseTimeMs,
                    Success = success,
                    FromCache = fromCache,
                    SceneName = sceneName ?? "unknown",
                    Speeds = speeds != null ? new Dictionary<string, int>(speeds) : null,
                    MaxTemperature = temperatures?.Values.Where(v => v > 0).DefaultIfEmpty(0).Max() ?? 0
                };

                _recentRecords.Enqueue(record);
                while (_recentRecords.Count > _maxRecords)
                {
                    _recentRecords.Dequeue();
                }
            }
        }

        /// <summary>
        /// 获取性能摘要。
        /// </summary>
        public PerformanceSummary GetSummary()
        {
            lock (_lock)
            {
                var records = _recentRecords.ToArray();
                if (records.Length == 0)
                {
                    return new PerformanceSummary();
                }

                var successRecords = records.Where(r => r.Success).ToArray();
                var nonCacheRecords = records.Where(r => !r.FromCache && r.Success).ToArray();

                return new PerformanceSummary
                {
                    TotalQueries = records.Length,
                    SuccessfulQueries = successRecords.Length,
                    CacheHitQueries = records.Count(r => r.FromCache),
                    AverageResponseTimeMs = nonCacheRecords.Length > 0
                        ? nonCacheRecords.Average(r => r.ResponseTimeMs) : 0,
                    MaxResponseTimeMs = nonCacheRecords.Length > 0
                        ? nonCacheRecords.Max(r => r.ResponseTimeMs) : 0,
                    MinResponseTimeMs = nonCacheRecords.Length > 0
                        ? nonCacheRecords.Min(r => r.ResponseTimeMs) : 0,
                    AverageMaxTemperature = records.Average(r => r.MaxTemperature),
                    AverageRecommendedSpeed = successRecords
                        .Where(r => r.Speeds != null && r.Speeds.Count > 0)
                        .Select(r => r.Speeds!.Values.Average())
                        .DefaultIfEmpty(0)
                        .Average(),
                    SuccessRate = (double)successRecords.Length / records.Length * 100,
                    LastUpdateTime = DateTime.Now
                };
            }
        }

        /// <summary>
        /// 将状态写入文件。
        /// </summary>
        public void WriteStatusFile()
        {
            try
            {
                var summary = GetSummary();
                var json = JsonConvert.SerializeObject(summary, Formatting.Indented);
                File.WriteAllText(_statusFilePath, json);
            }
            catch (Exception ex)
            {
                _logAction?.Invoke($"[PerfMonitor] Failed to write status: {ex.Message}");
            }
        }

        /// <summary>
        /// 获取状态文件路径。
        /// </summary>
        public string GetStatusFilePath() => _statusFilePath;
    }

    public class PerformanceRecord
    {
        public DateTime Timestamp { get; set; }
        public double ResponseTimeMs { get; set; }
        public bool Success { get; set; }
        public bool FromCache { get; set; }
        public string SceneName { get; set; } = "";
        public Dictionary<string, int>? Speeds { get; set; }
        public float MaxTemperature { get; set; }
    }

    public class PerformanceSummary
    {
        [JsonProperty("totalQueries")]
        public int TotalQueries { get; set; }

        [JsonProperty("successfulQueries")]
        public int SuccessfulQueries { get; set; }

        [JsonProperty("cacheHitQueries")]
        public int CacheHitQueries { get; set; }

        [JsonProperty("averageResponseTimeMs")]
        public double AverageResponseTimeMs { get; set; }

        [JsonProperty("maxResponseTimeMs")]
        public double MaxResponseTimeMs { get; set; }

        [JsonProperty("minResponseTimeMs")]
        public double MinResponseTimeMs { get; set; }

        [JsonProperty("averageMaxTemperature")]
        public double AverageMaxTemperature { get; set; }

        [JsonProperty("averageRecommendedSpeed")]
        public double AverageRecommendedSpeed { get; set; }

        [JsonProperty("successRate")]
        public double SuccessRate { get; set; }

        [JsonProperty("lastUpdateTime")]
        public DateTime LastUpdateTime { get; set; }
    }
}
