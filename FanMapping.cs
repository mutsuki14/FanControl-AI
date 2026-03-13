using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace FanControl.AIPlugin
{
    /// <summary>
    /// 温度-风扇映射关系管理器。
    /// 让用户指定哪些温度传感器影响哪些风扇，而不是让 AI 猜测。
    /// </summary>
    public class FanMapping
    {
        private readonly Action<string>? _logAction;
        private readonly Dictionary<string, FanMappingRule> _rules;

        public FanMapping(Action<string>? logAction = null)
        {
            _logAction = logAction;
            _rules = new Dictionary<string, FanMappingRule>();
        }

        /// <summary>
        /// 从配置中加载映射规则。
        /// </summary>
        public void LoadFromConfig(List<FanMappingRule>? rules)
        {
            _rules.Clear();
            if (rules == null) return;

            foreach (var rule in rules)
            {
                if (!string.IsNullOrWhiteSpace(rule.FanId))
                {
                    _rules[rule.FanId] = rule;
                    _logAction?.Invoke(
                        $"[FanMapping] Fan '{rule.FanId}' mapped to sensors: " +
                        $"{string.Join(", ", rule.SensorIds ?? new List<string>())}");
                }
            }
        }

        /// <summary>
        /// 获取指定风扇关联的温度传感器数据。
        /// </summary>
        public Dictionary<string, float> GetRelevantTemperatures(
            string fanId,
            Dictionary<string, float> allTemperatures)
        {
            if (!_rules.ContainsKey(fanId) ||
                _rules[fanId].SensorIds == null ||
                _rules[fanId].SensorIds!.Count == 0)
            {
                // 无映射规则，返回所有温度
                return allTemperatures;
            }

            var rule = _rules[fanId];
            return allTemperatures
                .Where(t => rule.SensorIds!.Any(s =>
                    t.Key.IndexOf(s, System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                    t.Key.EndsWith("_trend") && t.Key.Replace("_trend", "")
                        .IndexOf(s, System.StringComparison.OrdinalIgnoreCase) >= 0))
                .ToDictionary(t => t.Key, t => t.Value);
        }

        /// <summary>
        /// 生成映射关系描述，用于附加到 AI Prompt 中。
        /// </summary>
        public string GetMappingDescription()
        {
            if (_rules.Count == 0) return "";

            var sb = new StringBuilder();
            sb.AppendLine("\n温度传感器与风扇的对应关系：");

            foreach (var rule in _rules)
            {
                var sensors = rule.Value.SensorIds != null
                    ? string.Join(", ", rule.Value.SensorIds)
                    : "all";
                var priority = rule.Value.Priority > 0
                    ? $" (优先级: {rule.Value.Priority})"
                    : "";
                sb.AppendLine($"  - {rule.Key} ← 受 [{sensors}] 影响{priority}");

                if (!string.IsNullOrWhiteSpace(rule.Value.Description))
                {
                    sb.AppendLine($"    说明: {rule.Value.Description}");
                }
            }

            return sb.ToString();
        }

        /// <summary>
        /// 是否有映射规则。
        /// </summary>
        public bool HasRules => _rules.Count > 0;
    }

    /// <summary>
    /// 风扇映射规则。
    /// </summary>
    public class FanMappingRule
    {
        /// <summary>风扇 ID。</summary>
        [JsonProperty("fanId")]
        public string FanId { get; set; } = "";

        /// <summary>关联的温度传感器 ID 列表（支持模糊匹配）。</summary>
        [JsonProperty("sensorIds")]
        public List<string>? SensorIds { get; set; }

        /// <summary>优先级（1-10），越高表示该风扇越重要。</summary>
        [JsonProperty("priority")]
        public int Priority { get; set; } = 5;

        /// <summary>描述信息。</summary>
        [JsonProperty("description")]
        public string? Description { get; set; }
    }
}
