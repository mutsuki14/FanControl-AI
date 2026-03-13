using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace FanControl.AIPlugin
{
    /// <summary>
    /// 温度数据收集器。
    /// 通过读取 FanControl 的 .sensor 文件或系统传感器来收集温度数据。
    /// 同时维护温度历史记录，用于趋势分析。
    /// </summary>
    public class TemperatureCollector
    {
        private readonly Action<string>? _logAction;
        private readonly Dictionary<string, Queue<float>> _temperatureHistory;
        private readonly int _historySize;

        /// <summary>
        /// 当前温度数据快照。
        /// </summary>
        public Dictionary<string, float> CurrentTemperatures { get; private set; }

        /// <summary>
        /// 最高温度值。
        /// </summary>
        public float MaxTemperature => CurrentTemperatures.Count > 0
            ? CurrentTemperatures.Values.Max()
            : 0f;

        /// <summary>
        /// 平均温度值。
        /// </summary>
        public float AverageTemperature => CurrentTemperatures.Count > 0
            ? CurrentTemperatures.Values.Average()
            : 0f;

        public TemperatureCollector(Action<string>? logAction = null, int historySize = 10)
        {
            _logAction = logAction;
            _historySize = historySize;
            _temperatureHistory = new Dictionary<string, Queue<float>>();
            CurrentTemperatures = new Dictionary<string, float>();
        }

        /// <summary>
        /// 更新温度数据。从 FanControl 的 sensor 文件目录读取温度值。
        /// </summary>
        public void UpdateFromSensorFiles(string? sensorDirectory = null)
        {
            try
            {
                if (string.IsNullOrEmpty(sensorDirectory))
                {
                    sensorDirectory = Path.Combine(
                        AppDomain.CurrentDomain.BaseDirectory, "Sensors");
                }

                if (!Directory.Exists(sensorDirectory))
                {
                    return;
                }

                var sensorFiles = Directory.GetFiles(sensorDirectory, "*.sensor");

                foreach (var file in sensorFiles)
                {
                    try
                    {
                        var content = File.ReadAllText(file).Trim();
                        if (float.TryParse(content, out float temp))
                        {
                            var sensorName = Path.GetFileNameWithoutExtension(file);
                            UpdateTemperature(sensorName, temp);
                        }
                    }
                    catch
                    {
                        // 忽略单个文件读取错误
                    }
                }
            }
            catch (Exception ex)
            {
                _logAction?.Invoke($"[AIPlugin] 读取传感器文件失败: {ex.Message}");
            }
        }

        /// <summary>
        /// 手动更新指定传感器的温度值。
        /// </summary>
        public void UpdateTemperature(string sensorId, float temperature)
        {
            CurrentTemperatures[sensorId] = temperature;

            if (!_temperatureHistory.ContainsKey(sensorId))
            {
                _temperatureHistory[sensorId] = new Queue<float>();
            }

            var history = _temperatureHistory[sensorId];
            history.Enqueue(temperature);

            while (history.Count > _historySize)
            {
                history.Dequeue();
            }
        }

        /// <summary>
        /// 批量更新温度数据。
        /// </summary>
        public void UpdateTemperatures(Dictionary<string, float> temperatures)
        {
            foreach (var kvp in temperatures)
            {
                UpdateTemperature(kvp.Key, kvp.Value);
            }
        }

        /// <summary>
        /// 获取指定传感器的温度变化趋势。
        /// 返回正值表示温度上升，负值表示温度下降。
        /// </summary>
        public float GetTemperatureTrend(string sensorId)
        {
            if (!_temperatureHistory.ContainsKey(sensorId))
                return 0f;

            var history = _temperatureHistory[sensorId].ToArray();
            if (history.Length < 2)
                return 0f;

            // 计算最近几次温度的平均变化率
            float totalChange = 0;
            for (int i = 1; i < history.Length; i++)
            {
                totalChange += history[i] - history[i - 1];
            }

            return totalChange / (history.Length - 1);
        }

        /// <summary>
        /// 获取包含趋势信息的温度数据（用于发送给 AI）。
        /// </summary>
        public Dictionary<string, float> GetTemperaturesWithTrends()
        {
            var result = new Dictionary<string, float>(CurrentTemperatures);

            foreach (var sensorId in CurrentTemperatures.Keys.ToList())
            {
                var trend = GetTemperatureTrend(sensorId);
                if (Math.Abs(trend) > 0.5f)
                {
                    result[$"{sensorId}_trend"] = trend;
                }
            }

            return result;
        }

        /// <summary>
        /// 清除所有温度数据。
        /// </summary>
        public void Clear()
        {
            CurrentTemperatures.Clear();
            _temperatureHistory.Clear();
        }
    }
}
