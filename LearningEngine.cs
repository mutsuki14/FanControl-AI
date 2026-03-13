using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace FanControl.AIPlugin
{
    /// <summary>
    /// 学习模式引擎。
    /// 记录历史温度和转速数据，分析规律后生成本地规则，逐步减少对 API 的依赖。
    /// </summary>
    public class LearningEngine
    {
        private readonly Action<string>? _logAction;
        private readonly string _dataFilePath;
        private readonly List<LearningRecord> _records;
        private readonly Dictionary<string, LearnedRule> _learnedRules;
        private readonly int _maxRecords;
        private readonly object _lock = new object();

        /// <summary>是否启用学习模式。</summary>
        public bool Enabled { get; set; } = true;

        /// <summary>需要多少条记录才能开始生成规则。</summary>
        public int MinRecordsForLearning { get; set; } = 50;

        /// <summary>学习置信度阈值（0-1），高于此值才使用本地规则。</summary>
        public float ConfidenceThreshold { get; set; } = 0.8f;

        /// <summary>已学习的规则数量。</summary>
        public int LearnedRuleCount => _learnedRules.Count;

        /// <summary>历史记录数量。</summary>
        public int RecordCount => _records.Count;

        /// <summary>本地规则命中次数。</summary>
        public int LocalRuleHits { get; private set; }

        public LearningEngine(Action<string>? logAction = null, string dataDirectory = "", int maxRecords = 5000)
        {
            _logAction = logAction;
            _maxRecords = maxRecords;
            _learnedRules = new Dictionary<string, LearnedRule>();

            var dir = string.IsNullOrEmpty(dataDirectory)
                ? Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Plugins")
                : dataDirectory;

            _dataFilePath = Path.Combine(dir, "FanControl.AIPlugin.learning.json");
            _records = LoadRecords();
        }

        /// <summary>
        /// 记录一次 AI 推荐结果，用于学习。
        /// </summary>
        public void RecordAIDecision(
            Dictionary<string, float> temperatures,
            Dictionary<string, int> speeds,
            string sceneName)
        {
            if (!Enabled) return;

            lock (_lock)
            {
                // 过滤趋势数据，只保留实际温度
                var temps = temperatures
                    .Where(t => !t.Key.EndsWith("_trend"))
                    .ToDictionary(t => t.Key, t => t.Value);

                _records.Add(new LearningRecord
                {
                    Timestamp = DateTime.Now,
                    Temperatures = temps,
                    Speeds = new Dictionary<string, int>(speeds),
                    SceneName = sceneName
                });

                // 限制记录数量
                while (_records.Count > _maxRecords)
                {
                    _records.RemoveAt(0);
                }

                // 每 50 条记录重新分析一次
                if (_records.Count % 50 == 0)
                {
                    AnalyzeAndLearn();
                }
            }
        }

        /// <summary>
        /// 尝试使用本地规则获取风扇转速。
        /// </summary>
        /// <param name="temperatures">当前温度</param>
        /// <param name="fanIds">风扇 ID 列表</param>
        /// <param name="sceneName">当前场景</param>
        /// <param name="localSpeeds">本地规则推荐的转速</param>
        /// <returns>是否成功使用本地规则</returns>
        public bool TryGetLocalPrediction(
            Dictionary<string, float> temperatures,
            List<string> fanIds,
            string sceneName,
            out Dictionary<string, int>? localSpeeds)
        {
            localSpeeds = null;
            if (!Enabled || _learnedRules.Count == 0) return false;

            var maxTemp = temperatures
                .Where(t => !t.Key.EndsWith("_trend"))
                .Select(t => t.Value)
                .DefaultIfEmpty(0)
                .Max();

            // 量化温度到 5°C 区间
            var tempBucket = ((int)maxTemp / 5) * 5;
            var ruleKey = $"{sceneName}_{tempBucket}";

            if (_learnedRules.TryGetValue(ruleKey, out var rule) &&
                rule.Confidence >= ConfidenceThreshold)
            {
                localSpeeds = new Dictionary<string, int>();
                foreach (var fanId in fanIds)
                {
                    if (rule.AverageSpeeds.TryGetValue(fanId, out int speed))
                    {
                        localSpeeds[fanId] = speed;
                    }
                    else
                    {
                        // 使用该规则的平均值
                        localSpeeds[fanId] = rule.AverageSpeeds.Values.Any()
                            ? (int)rule.AverageSpeeds.Values.Average()
                            : 50;
                    }
                }

                LocalRuleHits++;
                _logAction?.Invoke(
                    $"[Learning] Local rule hit: {ruleKey} (confidence: {rule.Confidence:F2}, " +
                    $"samples: {rule.SampleCount}). Total hits: {LocalRuleHits}");
                return true;
            }

            return false;
        }

        /// <summary>
        /// 分析历史数据，生成本地规则。
        /// </summary>
        public void AnalyzeAndLearn()
        {
            lock (_lock)
            {
                if (_records.Count < MinRecordsForLearning)
                {
                    _logAction?.Invoke(
                        $"[Learning] Not enough data for learning ({_records.Count}/{MinRecordsForLearning}).");
                    return;
                }

                _learnedRules.Clear();

                // 按场景和温度区间分组
                var groups = _records.GroupBy(r =>
                {
                    var maxTemp = r.Temperatures.Values.DefaultIfEmpty(0).Max();
                    var tempBucket = ((int)maxTemp / 5) * 5;
                    return $"{r.SceneName}_{tempBucket}";
                });

                foreach (var group in groups)
                {
                    var records = group.ToList();
                    if (records.Count < 3) continue; // 至少 3 条记录

                    var avgSpeeds = new Dictionary<string, int>();
                    var allFanIds = records.SelectMany(r => r.Speeds.Keys).Distinct();

                    foreach (var fanId in allFanIds)
                    {
                        var speeds = records
                            .Where(r => r.Speeds.ContainsKey(fanId))
                            .Select(r => r.Speeds[fanId])
                            .ToList();

                        if (speeds.Count > 0)
                        {
                            avgSpeeds[fanId] = (int)speeds.Average();
                        }
                    }

                    // 计算置信度：基于样本数和一致性
                    var consistency = CalculateConsistency(records);
                    var sampleFactor = Math.Min(1.0f, records.Count / 20.0f);
                    var confidence = consistency * sampleFactor;

                    _learnedRules[group.Key] = new LearnedRule
                    {
                        Key = group.Key,
                        AverageSpeeds = avgSpeeds,
                        SampleCount = records.Count,
                        Confidence = confidence
                    };
                }

                _logAction?.Invoke(
                    $"[Learning] Analysis complete. Generated {_learnedRules.Count} rules " +
                    $"from {_records.Count} records. " +
                    $"High-confidence rules: {_learnedRules.Values.Count(r => r.Confidence >= ConfidenceThreshold)}");

                SaveRecords();
            }
        }

        /// <summary>
        /// 计算一组记录中转速推荐的一致性（0-1）。
        /// </summary>
        private float CalculateConsistency(List<LearningRecord> records)
        {
            if (records.Count < 2) return 0;

            var allFanIds = records.SelectMany(r => r.Speeds.Keys).Distinct().ToList();
            if (allFanIds.Count == 0) return 0;

            float totalConsistency = 0;

            foreach (var fanId in allFanIds)
            {
                var speeds = records
                    .Where(r => r.Speeds.ContainsKey(fanId))
                    .Select(r => (float)r.Speeds[fanId])
                    .ToList();

                if (speeds.Count < 2) continue;

                var avg = speeds.Average();
                var variance = speeds.Sum(s => (s - avg) * (s - avg)) / speeds.Count;
                var stdDev = (float)Math.Sqrt(variance);

                // 标准差越小，一致性越高
                // stdDev = 0 → consistency = 1, stdDev = 25 → consistency ≈ 0
                var consistency = Math.Max(0, 1.0f - stdDev / 25.0f);
                totalConsistency += consistency;
            }

            return totalConsistency / allFanIds.Count;
        }

        /// <summary>
        /// 保存学习数据到文件。
        /// </summary>
        public void SaveRecords()
        {
            try
            {
                var data = new LearningData
                {
                    Records = _records.Skip(Math.Max(0, _records.Count - 1000)).ToList(), // 只保存最近 1000 条
                    Rules = new List<LearnedRule>(_learnedRules.Values),
                    LastSaved = DateTime.Now
                };

                var json = JsonConvert.SerializeObject(data, Formatting.Indented);
                File.WriteAllText(_dataFilePath, json);
            }
            catch (Exception ex)
            {
                _logAction?.Invoke($"[Learning] Failed to save data: {ex.Message}");
            }
        }

        private List<LearningRecord> LoadRecords()
        {
            try
            {
                if (File.Exists(_dataFilePath))
                {
                    var json = File.ReadAllText(_dataFilePath);
                    var data = JsonConvert.DeserializeObject<LearningData>(json);
                    if (data?.Records != null)
                    {
                        // 同时恢复已学习的规则
                        if (data.Rules != null)
                        {
                            foreach (var rule in data.Rules)
                            {
                                _learnedRules[rule.Key] = rule;
                            }
                        }
                        _logAction?.Invoke(
                            $"[Learning] Loaded {data.Records.Count} records and " +
                            $"{_learnedRules.Count} rules from file.");
                        return data.Records;
                    }
                }
            }
            catch (Exception ex)
            {
                _logAction?.Invoke($"[Learning] Failed to load data: {ex.Message}");
            }
            return new List<LearningRecord>();
        }

        /// <summary>
        /// 导出学习规则为可读文本。
        /// </summary>
        public string ExportRulesAsText()
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("=== FanControl AI - Learned Rules ===");
            sb.AppendLine($"Total records: {_records.Count}");
            sb.AppendLine($"Total rules: {_learnedRules.Count}");
            sb.AppendLine();

            foreach (var rule in _learnedRules.Values.OrderBy(r => r.Key))
            {
                sb.AppendLine($"Rule: {rule.Key}");
                sb.AppendLine($"  Samples: {rule.SampleCount}, Confidence: {rule.Confidence:F2}");
                foreach (var speed in rule.AverageSpeeds)
                {
                    sb.AppendLine($"  {speed.Key}: {speed.Value}%");
                }
                sb.AppendLine();
            }

            return sb.ToString();
        }
    }

    public class LearningRecord
    {
        [JsonProperty("timestamp")]
        public DateTime Timestamp { get; set; }

        [JsonProperty("temperatures")]
        public Dictionary<string, float> Temperatures { get; set; } = new();

        [JsonProperty("speeds")]
        public Dictionary<string, int> Speeds { get; set; } = new();

        [JsonProperty("sceneName")]
        public string SceneName { get; set; } = "";
    }

    public class LearnedRule
    {
        [JsonProperty("key")]
        public string Key { get; set; } = "";

        [JsonProperty("averageSpeeds")]
        public Dictionary<string, int> AverageSpeeds { get; set; } = new();

        [JsonProperty("sampleCount")]
        public int SampleCount { get; set; }

        [JsonProperty("confidence")]
        public float Confidence { get; set; }
    }

    public class LearningData
    {
        [JsonProperty("records")]
        public List<LearningRecord> Records { get; set; } = new();

        [JsonProperty("rules")]
        public List<LearnedRule>? Rules { get; set; }

        [JsonProperty("lastSaved")]
        public DateTime LastSaved { get; set; }
    }
}
