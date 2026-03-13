using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Linq;

namespace FanControl.AIPlugin
{
    /// <summary>
    /// 定时任务调度器。
    /// 支持按时间段自动切换场景（如白天办公静音、晚上游戏性能）。
    /// </summary>
    public class ScheduleManager
    {
        private readonly Action<string>? _logAction;
        private readonly List<ScheduleRule> _rules;
        private string? _lastAppliedRule;

        public ScheduleManager(Action<string>? logAction = null)
        {
            _logAction = logAction;
            _rules = new List<ScheduleRule>();
        }

        /// <summary>
        /// 从配置中加载定时规则。
        /// </summary>
        public void LoadFromConfig(List<ScheduleRule>? rules)
        {
            _rules.Clear();
            if (rules == null) return;

            foreach (var rule in rules.Where(r => r.Enabled))
            {
                _rules.Add(rule);
                _logAction?.Invoke(
                    $"[Schedule] Loaded rule: {rule.Name} " +
                    $"({rule.StartTime}-{rule.EndTime}, days: {string.Join(",", rule.DaysOfWeek ?? new List<int>())}, " +
                    $"scene: {rule.SceneName})");
            }

            // 按优先级排序
            _rules.Sort((a, b) => b.Priority.CompareTo(a.Priority));
        }

        /// <summary>
        /// 检查当前时间是否匹配某个定时规则，返回应切换的场景名。
        /// </summary>
        /// <returns>匹配的场景名，无匹配返回 null</returns>
        public string? Evaluate()
        {
            if (_rules.Count == 0) return null;

            var now = DateTime.Now;
            var currentTime = now.TimeOfDay;
            var dayOfWeek = (int)now.DayOfWeek; // 0=Sunday

            foreach (var rule in _rules)
            {
                if (!rule.Enabled) continue;

                // 检查星期几
                if (rule.DaysOfWeek != null && rule.DaysOfWeek.Count > 0)
                {
                    if (!rule.DaysOfWeek.Contains(dayOfWeek)) continue;
                }

                // 解析时间
                if (!TimeSpan.TryParse(rule.StartTime, out var startTime) ||
                    !TimeSpan.TryParse(rule.EndTime, out var endTime))
                {
                    continue;
                }

                bool isInTimeRange;

                if (startTime <= endTime)
                {
                    // 正常时间范围（如 09:00 - 18:00）
                    isInTimeRange = currentTime >= startTime && currentTime < endTime;
                }
                else
                {
                    // 跨午夜时间范围（如 22:00 - 06:00）
                    isInTimeRange = currentTime >= startTime || currentTime < endTime;
                }

                if (isInTimeRange)
                {
                    var ruleId = $"{rule.Name}_{rule.StartTime}_{rule.EndTime}";

                    // 避免重复触发同一规则
                    if (_lastAppliedRule != ruleId)
                    {
                        _lastAppliedRule = ruleId;
                        _logAction?.Invoke(
                            $"[Schedule] Rule matched: {rule.Name} → scene: {rule.SceneName}");
                    }

                    return rule.SceneName;
                }
            }

            // 无匹配规则
            if (_lastAppliedRule != null)
            {
                _lastAppliedRule = null;
                _logAction?.Invoke("[Schedule] No active rules, returning to default scene.");
            }

            return null;
        }

        /// <summary>
        /// 获取当前活动的规则信息。
        /// </summary>
        public string GetActiveRuleInfo()
        {
            var result = Evaluate();
            if (result == null) return "No active schedule rule.";

            var activeRule = _rules.FirstOrDefault(r =>
                r.Enabled && r.SceneName == result);

            return activeRule != null
                ? $"Active: {activeRule.Name} ({activeRule.StartTime}-{activeRule.EndTime}) → {activeRule.SceneName}"
                : $"Active scene: {result}";
        }
    }

    /// <summary>
    /// 定时规则。
    /// </summary>
    public class ScheduleRule
    {
        /// <summary>规则名称。</summary>
        [JsonProperty("name")]
        public string Name { get; set; } = "";

        /// <summary>是否启用。</summary>
        [JsonProperty("enabled")]
        public bool Enabled { get; set; } = true;

        /// <summary>开始时间（HH:mm 格式）。</summary>
        [JsonProperty("startTime")]
        public string StartTime { get; set; } = "00:00";

        /// <summary>结束时间（HH:mm 格式）。</summary>
        [JsonProperty("endTime")]
        public string EndTime { get; set; } = "23:59";

        /// <summary>适用的星期几（0=周日, 1=周一, ..., 6=周六）。空列表表示每天。</summary>
        [JsonProperty("daysOfWeek")]
        public List<int>? DaysOfWeek { get; set; }

        /// <summary>要切换到的场景名称。</summary>
        [JsonProperty("sceneName")]
        public string SceneName { get; set; } = "balanced";

        /// <summary>优先级（越高越优先）。</summary>
        [JsonProperty("priority")]
        public int Priority { get; set; } = 0;
    }
}
