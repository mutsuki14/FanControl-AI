using System;
using System.Collections.Generic;
using System.Linq;

namespace FanControl.AIPlugin
{
    /// <summary>
    /// 紧急安全保护系统。
    /// 当温度超过危险阈值时，绕过 AI 直接强制全速运转，防止硬件损坏。
    /// </summary>
    public class SafetyGuard
    {
        private readonly Action<string>? _logAction;
        private bool _emergencyActive;
        private DateTime? _emergencyStartTime;
        private int _emergencyTriggerCount;

        /// <summary>是否处于紧急模式。</summary>
        public bool IsEmergencyActive => _emergencyActive;

        /// <summary>紧急模式触发次数。</summary>
        public int EmergencyTriggerCount => _emergencyTriggerCount;

        /// <summary>紧急模式持续时间。</summary>
        public TimeSpan? EmergencyDuration => _emergencyActive && _emergencyStartTime.HasValue
            ? DateTime.Now - _emergencyStartTime.Value
            : null;

        /// <summary>紧急模式下的强制风扇转速。</summary>
        public int EmergencyFanSpeed { get; set; } = 100;

        /// <summary>触发紧急模式的温度阈值（°C）。</summary>
        public int CriticalTemperature { get; set; } = 95;

        /// <summary>退出紧急模式的温度阈值（°C），必须低于触发阈值以形成迟滞。</summary>
        public int RecoveryTemperature { get; set; } = 80;

        /// <summary>紧急模式最短持续时间（秒），防止频繁切换。</summary>
        public int MinEmergencyDurationSeconds { get; set; } = 30;

        public SafetyGuard(Action<string>? logAction = null)
        {
            _logAction = logAction;
        }

        /// <summary>
        /// 检查温度数据，决定是否触发或解除紧急模式。
        /// </summary>
        /// <param name="temperatures">当前所有传感器温度</param>
        /// <returns>如果处于紧急模式，返回强制风扇转速；否则返回 null</returns>
        public int? Evaluate(Dictionary<string, float> temperatures)
        {
            if (temperatures == null || temperatures.Count == 0)
                return null;

            var maxTemp = temperatures.Values.Max();

            if (!_emergencyActive)
            {
                // 检查是否需要触发紧急模式
                if (maxTemp >= CriticalTemperature)
                {
                    ActivateEmergency(maxTemp, temperatures);
                    return EmergencyFanSpeed;
                }
                return null;
            }
            else
            {
                // 检查是否可以退出紧急模式
                var elapsed = DateTime.Now - (_emergencyStartTime ?? DateTime.Now);

                if (maxTemp <= RecoveryTemperature &&
                    elapsed.TotalSeconds >= MinEmergencyDurationSeconds)
                {
                    DeactivateEmergency(maxTemp);
                    return null;
                }

                return EmergencyFanSpeed;
            }
        }

        /// <summary>
        /// 对 AI 推荐的转速进行安全校验。
        /// 确保在高温时不会设置过低的风扇转速。
        /// </summary>
        public Dictionary<string, int> ValidateSpeeds(
            Dictionary<string, int> aiSpeeds,
            Dictionary<string, float> temperatures,
            TemperatureThresholds thresholds)
        {
            if (temperatures == null || temperatures.Count == 0)
                return aiSpeeds;

            var maxTemp = temperatures.Values.Max();
            var validated = new Dictionary<string, int>(aiSpeeds);

            // 根据温度区间设置最低转速保障
            int minimumSpeed = 0;

            if (maxTemp >= thresholds.Critical)
            {
                minimumSpeed = 90;
            }
            else if (maxTemp >= thresholds.High)
            {
                minimumSpeed = 60;
            }
            else if (maxTemp >= thresholds.Medium)
            {
                minimumSpeed = 35;
            }

            if (minimumSpeed > 0)
            {
                foreach (var key in validated.Keys.ToList())
                {
                    if (validated[key] < minimumSpeed)
                    {
                        _logAction?.Invoke(
                            $"[SafetyGuard] Fan '{key}' speed raised from {validated[key]}% to {minimumSpeed}% " +
                            $"(max temp: {maxTemp:F1}°C)");
                        validated[key] = minimumSpeed;
                    }
                }
            }

            return validated;
        }

        private void ActivateEmergency(float maxTemp, Dictionary<string, float> temperatures)
        {
            _emergencyActive = true;
            _emergencyStartTime = DateTime.Now;
            _emergencyTriggerCount++;

            var hotSensor = temperatures.OrderByDescending(t => t.Value).First();
            _logAction?.Invoke(
                $"[SafetyGuard] *** EMERGENCY MODE ACTIVATED *** " +
                $"Max temp: {maxTemp:F1}°C (sensor: {hotSensor.Key}), " +
                $"all fans set to {EmergencyFanSpeed}%. " +
                $"Total triggers: {_emergencyTriggerCount}");
        }

        private void DeactivateEmergency(float maxTemp)
        {
            var duration = DateTime.Now - (_emergencyStartTime ?? DateTime.Now);
            _emergencyActive = false;
            _emergencyStartTime = null;

            _logAction?.Invoke(
                $"[SafetyGuard] Emergency mode deactivated. " +
                $"Duration: {duration.TotalSeconds:F0}s, " +
                $"current max temp: {maxTemp:F1}°C. Returning to AI control.");
        }

        /// <summary>
        /// 重置紧急状态。
        /// </summary>
        public void Reset()
        {
            _emergencyActive = false;
            _emergencyStartTime = null;
        }
    }
}
