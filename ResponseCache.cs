using System;
using System.Collections.Generic;
using System.Linq;

namespace FanControl.AIPlugin
{
    /// <summary>
    /// AI 响应缓存系统。
    /// 当温度变化很小时，复用上次 AI 结果，减少不必要的 API 调用。
    /// </summary>
    public class ResponseCache
    {
        private readonly Action<string>? _logAction;
        private Dictionary<string, int>? _cachedSpeeds;
        private Dictionary<string, float>? _cachedTemperatures;
        private DateTime _cacheTime;
        private int _cacheHits;
        private int _cacheMisses;

        /// <summary>温度变化阈值（°C），低于此值时使用缓存。</summary>
        public float TemperatureThreshold { get; set; } = 2.0f;

        /// <summary>缓存最大有效时间（秒）。</summary>
        public int MaxCacheAgeSeconds { get; set; } = 120;

        /// <summary>缓存命中次数。</summary>
        public int CacheHits => _cacheHits;

        /// <summary>缓存未命中次数。</summary>
        public int CacheMisses => _cacheMisses;

        /// <summary>缓存命中率。</summary>
        public double HitRate => (_cacheHits + _cacheMisses) > 0
            ? (double)_cacheHits / (_cacheHits + _cacheMisses) * 100
            : 0;

        public ResponseCache(Action<string>? logAction = null)
        {
            _logAction = logAction;
        }

        /// <summary>
        /// 检查是否可以使用缓存。
        /// </summary>
        /// <param name="currentTemperatures">当前温度数据（不含趋势）</param>
        /// <param name="cachedResult">如果缓存有效，输出缓存的转速数据</param>
        /// <returns>缓存是否有效</returns>
        public bool TryGetCached(
            Dictionary<string, float> currentTemperatures,
            out Dictionary<string, int>? cachedResult)
        {
            cachedResult = null;

            // 无缓存
            if (_cachedSpeeds == null || _cachedTemperatures == null)
            {
                _cacheMisses++;
                return false;
            }

            // 缓存过期
            if ((DateTime.Now - _cacheTime).TotalSeconds > MaxCacheAgeSeconds)
            {
                _cacheMisses++;
                _logAction?.Invoke("[Cache] Cache expired.");
                return false;
            }

            // 检查温度变化
            var maxChange = GetMaxTemperatureChange(currentTemperatures);

            if (maxChange <= TemperatureThreshold)
            {
                _cacheHits++;
                cachedResult = new Dictionary<string, int>(_cachedSpeeds);
                _logAction?.Invoke(
                    $"[Cache] Cache hit (max temp change: {maxChange:F1}°C <= {TemperatureThreshold}°C). " +
                    $"Hit rate: {HitRate:F1}%");
                return true;
            }

            _cacheMisses++;
            _logAction?.Invoke(
                $"[Cache] Cache miss (max temp change: {maxChange:F1}°C > {TemperatureThreshold}°C).");
            return false;
        }

        /// <summary>
        /// 更新缓存。
        /// </summary>
        public void Update(
            Dictionary<string, float> temperatures,
            Dictionary<string, int> speeds)
        {
            _cachedTemperatures = new Dictionary<string, float>(
                temperatures.Where(t => !t.Key.EndsWith("_trend"))
                    .ToDictionary(t => t.Key, t => t.Value));
            _cachedSpeeds = new Dictionary<string, int>(speeds);
            _cacheTime = DateTime.Now;
        }

        /// <summary>
        /// 清除缓存。
        /// </summary>
        public void Invalidate()
        {
            _cachedSpeeds = null;
            _cachedTemperatures = null;
        }

        /// <summary>
        /// 获取当前温度与缓存温度的最大变化值。
        /// </summary>
        private float GetMaxTemperatureChange(Dictionary<string, float> currentTemperatures)
        {
            if (_cachedTemperatures == null) return float.MaxValue;

            float maxChange = 0;

            foreach (var kvp in currentTemperatures)
            {
                // 跳过趋势数据
                if (kvp.Key.EndsWith("_trend")) continue;

                if (_cachedTemperatures.TryGetValue(kvp.Key, out float cachedTemp))
                {
                    var change = Math.Abs(kvp.Value - cachedTemp);
                    if (change > maxChange) maxChange = change;
                }
                else
                {
                    // 新出现的传感器，视为缓存失效
                    return float.MaxValue;
                }
            }

            return maxChange;
        }

        /// <summary>
        /// 重置统计。
        /// </summary>
        public void ResetStats()
        {
            _cacheHits = 0;
            _cacheMisses = 0;
        }
    }
}
