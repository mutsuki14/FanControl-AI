using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace FanControl.AIPlugin
{
    /// <summary>
    /// AI 最优曲线优化器。
    /// 
    /// 功能：通过自动化温度测试，在保证温度不明显上升的前提下，
    /// 找到每个温度点的最低可用转速，生成最优风扇曲线。
    /// 
    /// 工作流程：
    ///  1. 用户启动优化测试
    ///  2. 系统从高转速开始逐步降低，观察温度变化
    ///  3. 当温度上升超过阈值时，记录当前转速为该温度点的最低安全转速
    ///  4. 对多个温度区间重复此过程
    ///  5. 生成完整的温度-转速最优曲线
    ///  6. 导出为 CSV 和 FanControl Graph 格式
    /// </summary>
    public class CurveOptimizer
    {
        private readonly Action<string>? _logAction;
        private readonly string _dataDir;

        // 优化状态
        private bool _isRunning;
        private OptimizationPhase _currentPhase;
        private int _currentStepIndex;
        private DateTime _stepStartTime;
        private float _stepStartTemp;
        private readonly List<OptimizationStep> _steps;
        private readonly List<CurvePoint> _curvePoints;
        private readonly Dictionary<string, List<CurvePoint>> _perFanCurves;

        // 温度历史（用于判断稳定性）
        private readonly List<(DateTime Time, float Temp)> _tempHistory;

        // 配置
        public OptimizationConfig Config { get; set; }

        // 事件
        public Action<string>? OnStatusChanged;
        public Action<List<CurvePoint>>? OnOptimizationComplete;

        public bool IsRunning => _isRunning;
        public string CurrentStatus => GetStatusDescription();
        public float Progress => _steps.Count > 0 ? (float)_currentStepIndex / _steps.Count * 100f : 0f;

        public CurveOptimizer(Action<string>? logAction = null)
        {
            _logAction = logAction;
            _steps = new List<OptimizationStep>();
            _curvePoints = new List<CurvePoint>();
            _perFanCurves = new Dictionary<string, List<CurvePoint>>();
            _tempHistory = new List<(DateTime, float)>();
            Config = new OptimizationConfig();

            // 数据目录
            var pluginDir = Path.GetDirectoryName(
                System.Reflection.Assembly.GetExecutingAssembly().Location) ?? ".";
            _dataDir = Path.Combine(pluginDir, "CurveOptimizer");
            if (!Directory.Exists(_dataDir))
                Directory.CreateDirectory(_dataDir);
        }

        /// <summary>
        /// 启动曲线优化测试。
        /// </summary>
        /// <param name="fanIds">要优化的风扇 ID 列表</param>
        public void Start(List<string> fanIds)
        {
            if (_isRunning)
            {
                _logAction?.Invoke("Curve optimization is already running.");
                return;
            }

            _logAction?.Invoke("Starting curve optimization...");
            _logAction?.Invoke($"  Speed range: {Config.MinTestSpeed}% - {Config.MaxTestSpeed}%");
            _logAction?.Invoke($"  Step size: {Config.SpeedStepSize}%");
            _logAction?.Invoke($"  Stabilization time: {Config.StabilizationTimeSeconds}s");
            _logAction?.Invoke($"  Max temp rise: {Config.MaxTempRiseThreshold}°C");

            // 生成测试步骤
            _steps.Clear();
            _curvePoints.Clear();
            _perFanCurves.Clear();
            _tempHistory.Clear();

            foreach (var fanId in fanIds)
            {
                _perFanCurves[fanId] = new List<CurvePoint>();
            }

            // 从高转速向低转速测试
            for (int speed = Config.MaxTestSpeed; speed >= Config.MinTestSpeed; speed -= Config.SpeedStepSize)
            {
                _steps.Add(new OptimizationStep
                {
                    TargetSpeed = speed,
                    Phase = OptimizationPhase.Stabilizing,
                    FanIds = new List<string>(fanIds)
                });
            }

            _currentStepIndex = 0;
            _currentPhase = OptimizationPhase.Stabilizing;
            _stepStartTime = DateTime.Now;
            _stepStartTemp = 0;
            _isRunning = true;

            _logAction?.Invoke($"Generated {_steps.Count} test steps.");
            OnStatusChanged?.Invoke($"Starting optimization with {_steps.Count} steps...");
        }

        /// <summary>
        /// 停止优化测试。
        /// </summary>
        public void Stop()
        {
            if (!_isRunning) return;

            _logAction?.Invoke("Curve optimization stopped by user.");
            _isRunning = false;
            _currentPhase = OptimizationPhase.Idle;

            // 如果已有部分数据，也保存
            if (_curvePoints.Count > 0)
            {
                SaveResults();
            }

            OnStatusChanged?.Invoke("Optimization stopped.");
        }

        /// <summary>
        /// 每个更新周期调用。返回当前应设置的风扇转速。
        /// 如果返回 null，表示优化未运行。
        /// </summary>
        public Dictionary<string, int>? Update(Dictionary<string, float> temperatures)
        {
            if (!_isRunning || _currentStepIndex >= _steps.Count)
            {
                if (_isRunning)
                {
                    // 测试完成
                    CompleteOptimization();
                }
                return null;
            }

            var currentStep = _steps[_currentStepIndex];

            // 获取当前最高温度（排除趋势数据）
            var maxTemp = temperatures
                .Where(t => !t.Key.EndsWith("_trend") && t.Value > 0)
                .Select(t => t.Value)
                .DefaultIfEmpty(0f)
                .Max();

            // 记录温度历史
            _tempHistory.Add((DateTime.Now, maxTemp));

            // 清理过期历史（只保留最近 5 分钟）
            var cutoff = DateTime.Now.AddMinutes(-5);
            _tempHistory.RemoveAll(t => t.Time < cutoff);

            var elapsed = (DateTime.Now - _stepStartTime).TotalSeconds;

            switch (_currentPhase)
            {
                case OptimizationPhase.Stabilizing:
                    // 等待温度稳定
                    if (elapsed >= Config.StabilizationTimeSeconds)
                    {
                        // 检查温度是否已稳定（最近 10 秒内波动 < 1°C）
                        if (IsTemperatureStable())
                        {
                            _stepStartTemp = maxTemp;
                            _currentPhase = OptimizationPhase.Measuring;
                            _stepStartTime = DateTime.Now;
                            _logAction?.Invoke($"Step {_currentStepIndex + 1}/{_steps.Count}: " +
                                             $"Speed={currentStep.TargetSpeed}%, " +
                                             $"Baseline temp={maxTemp:F1}°C, measuring...");
                        }
                        else
                        {
                            // 温度未稳定，继续等待（但不超过最大等待时间）
                            if (elapsed >= Config.StabilizationTimeSeconds * 3)
                            {
                                _stepStartTemp = maxTemp;
                                _currentPhase = OptimizationPhase.Measuring;
                                _stepStartTime = DateTime.Now;
                                _logAction?.Invoke($"Step {_currentStepIndex + 1}/{_steps.Count}: " +
                                                 $"Speed={currentStep.TargetSpeed}%, " +
                                                 $"Temp not fully stable ({maxTemp:F1}°C), proceeding anyway.");
                            }
                        }
                    }
                    break;

                case OptimizationPhase.Measuring:
                    // 测量阶段：观察温度变化
                    var tempRise = maxTemp - _stepStartTemp;

                    if (elapsed >= Config.MeasurementTimeSeconds)
                    {
                        // 测量完成，记录结果
                        var point = new CurvePoint
                        {
                            SpeedPercent = currentStep.TargetSpeed,
                            Temperature = maxTemp,
                            BaselineTemperature = _stepStartTemp,
                            TemperatureRise = tempRise,
                            IsStable = tempRise <= Config.MaxTempRiseThreshold,
                            MeasurementTime = DateTime.Now
                        };

                        _curvePoints.Add(point);

                        foreach (var fanId in currentStep.FanIds)
                        {
                            if (_perFanCurves.ContainsKey(fanId))
                            {
                                _perFanCurves[fanId].Add(new CurvePoint
                                {
                                    SpeedPercent = currentStep.TargetSpeed,
                                    Temperature = maxTemp,
                                    BaselineTemperature = _stepStartTemp,
                                    TemperatureRise = tempRise,
                                    IsStable = point.IsStable,
                                    MeasurementTime = DateTime.Now
                                });
                            }
                        }

                        _logAction?.Invoke($"  Result: Speed={currentStep.TargetSpeed}%, " +
                                         $"Temp={maxTemp:F1}°C, Rise={tempRise:F1}°C, " +
                                         $"Stable={point.IsStable}");

                        // 如果温度上升过多，标记此转速不安全
                        if (tempRise > Config.MaxTempRiseThreshold * 2)
                        {
                            _logAction?.Invoke($"  Temperature rise too high ({tempRise:F1}°C), " +
                                             $"skipping lower speeds for safety.");
                            // 跳过更低的转速
                            CompleteOptimization();
                            return BuildSpeedDict(currentStep);
                        }

                        // 进入下一步
                        _currentStepIndex++;
                        _currentPhase = OptimizationPhase.Stabilizing;
                        _stepStartTime = DateTime.Now;

                        OnStatusChanged?.Invoke(
                            $"Step {_currentStepIndex}/{_steps.Count} " +
                            $"({Progress:F0}%) - Testing {(_currentStepIndex < _steps.Count ? _steps[_currentStepIndex].TargetSpeed + "%" : "complete")}");
                    }
                    else if (tempRise > Config.MaxTempRiseThreshold * 3)
                    {
                        // 温度急剧上升，提前结束此步骤
                        _logAction?.Invoke($"  Rapid temp rise detected ({tempRise:F1}°C), " +
                                         $"marking speed {currentStep.TargetSpeed}% as unsafe.");

                        _curvePoints.Add(new CurvePoint
                        {
                            SpeedPercent = currentStep.TargetSpeed,
                            Temperature = maxTemp,
                            BaselineTemperature = _stepStartTemp,
                            TemperatureRise = tempRise,
                            IsStable = false,
                            MeasurementTime = DateTime.Now
                        });

                        _currentStepIndex++;
                        _currentPhase = OptimizationPhase.Stabilizing;
                        _stepStartTime = DateTime.Now;
                    }
                    break;
            }

            return BuildSpeedDict(currentStep);
        }

        /// <summary>
        /// 检查温度是否已稳定。
        /// </summary>
        private bool IsTemperatureStable()
        {
            if (_tempHistory.Count < 10) return false;

            var recent = _tempHistory
                .Where(t => (DateTime.Now - t.Time).TotalSeconds <= 10)
                .Select(t => t.Temp)
                .ToList();

            if (recent.Count < 5) return false;

            var range = recent.Max() - recent.Min();
            return range < 1.5f;
        }

        /// <summary>
        /// 完成优化，生成最优曲线。
        /// </summary>
        private void CompleteOptimization()
        {
            _isRunning = false;
            _currentPhase = OptimizationPhase.Complete;

            _logAction?.Invoke("=== Curve Optimization Complete ===");
            _logAction?.Invoke($"Total data points: {_curvePoints.Count}");

            // 找到最优曲线
            var optimalCurve = GenerateOptimalCurve();

            _logAction?.Invoke("Optimal curve:");
            foreach (var point in optimalCurve)
            {
                _logAction?.Invoke($"  {point.Temperature:F0}°C -> {point.SpeedPercent}%");
            }

            // 保存结果
            SaveResults();

            OnOptimizationComplete?.Invoke(optimalCurve);
            OnStatusChanged?.Invoke("Optimization complete! Results saved.");
        }

        /// <summary>
        /// 从测试数据生成最优曲线（每个温度区间的最低安全转速）。
        /// </summary>
        public List<CurvePoint> GenerateOptimalCurve()
        {
            if (_curvePoints.Count == 0) return new List<CurvePoint>();

            // 按温度分组，找到每个温度区间的最低安全转速
            var tempGroups = new Dictionary<int, List<CurvePoint>>();

            foreach (var point in _curvePoints)
            {
                // 按 5°C 分组
                var tempBucket = ((int)point.Temperature / 5) * 5;
                if (!tempGroups.ContainsKey(tempBucket))
                    tempGroups[tempBucket] = new List<CurvePoint>();
                tempGroups[tempBucket].Add(point);
            }

            var optimalCurve = new List<CurvePoint>();

            foreach (var group in tempGroups.OrderBy(g => g.Key))
            {
                // 在安全的数据点中找最低转速
                var stablePoints = group.Value.Where(p => p.IsStable).ToList();

                if (stablePoints.Count > 0)
                {
                    var minSpeedPoint = stablePoints.OrderBy(p => p.SpeedPercent).First();
                    optimalCurve.Add(new CurvePoint
                    {
                        Temperature = group.Key,
                        SpeedPercent = minSpeedPoint.SpeedPercent,
                        IsStable = true,
                        BaselineTemperature = minSpeedPoint.BaselineTemperature,
                        TemperatureRise = minSpeedPoint.TemperatureRise
                    });
                }
                else
                {
                    // 没有安全点，使用最高转速
                    var maxSpeedPoint = group.Value.OrderByDescending(p => p.SpeedPercent).First();
                    optimalCurve.Add(new CurvePoint
                    {
                        Temperature = group.Key,
                        SpeedPercent = Math.Min(100, maxSpeedPoint.SpeedPercent + Config.SpeedStepSize),
                        IsStable = false,
                        BaselineTemperature = maxSpeedPoint.BaselineTemperature,
                        TemperatureRise = maxSpeedPoint.TemperatureRise
                    });
                }
            }

            // 确保曲线单调递增（温度越高，转速越高）
            for (int i = 1; i < optimalCurve.Count; i++)
            {
                if (optimalCurve[i].SpeedPercent < optimalCurve[i - 1].SpeedPercent)
                {
                    optimalCurve[i].SpeedPercent = optimalCurve[i - 1].SpeedPercent;
                }
            }

            return optimalCurve;
        }

        /// <summary>
        /// 保存优化结果到文件。
        /// </summary>
        private void SaveResults()
        {
            try
            {
                var timestamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");

                // 保存原始数据 CSV
                var rawCsvPath = Path.Combine(_dataDir, $"optimization_raw_{timestamp}.csv");
                using (var writer = new StreamWriter(rawCsvPath))
                {
                    writer.WriteLine("Speed%,Temperature,BaselineTemp,TempRise,IsStable,Time");
                    foreach (var point in _curvePoints)
                    {
                        writer.WriteLine($"{point.SpeedPercent}," +
                                       $"{point.Temperature:F1}," +
                                       $"{point.BaselineTemperature:F1}," +
                                       $"{point.TemperatureRise:F1}," +
                                       $"{point.IsStable}," +
                                       $"{point.MeasurementTime:yyyy-MM-dd HH:mm:ss}");
                    }
                }

                // 保存最优曲线 CSV
                var optimalCurve = GenerateOptimalCurve();
                var optimalCsvPath = Path.Combine(_dataDir, $"optimal_curve_{timestamp}.csv");
                using (var writer = new StreamWriter(optimalCsvPath))
                {
                    writer.WriteLine("Temperature,Speed%");
                    foreach (var point in optimalCurve)
                    {
                        writer.WriteLine($"{point.Temperature:F0},{point.SpeedPercent}");
                    }
                }

                // 保存 FanControl Graph 格式
                var graphPath = Path.Combine(_dataDir, $"fancontrol_graph_{timestamp}.json");
                var graphData = new
                {
                    name = $"AI Optimal Curve {timestamp}",
                    points = optimalCurve.Select(p => new { temp = (int)p.Temperature, speed = p.SpeedPercent }).ToArray()
                };
                File.WriteAllText(graphPath, JsonConvert.SerializeObject(graphData, Formatting.Indented));

                // 保存完整报告 JSON
                var reportPath = Path.Combine(_dataDir, $"optimization_report_{timestamp}.json");
                var report = new
                {
                    timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                    config = Config,
                    rawDataPoints = _curvePoints.Count,
                    optimalCurve = optimalCurve,
                    rawData = _curvePoints,
                    perFanCurves = _perFanCurves
                };
                File.WriteAllText(reportPath, JsonConvert.SerializeObject(report, Formatting.Indented));

                _logAction?.Invoke($"Results saved to: {_dataDir}");
                _logAction?.Invoke($"  Raw data: {rawCsvPath}");
                _logAction?.Invoke($"  Optimal curve: {optimalCsvPath}");
                _logAction?.Invoke($"  FanControl Graph: {graphPath}");
                _logAction?.Invoke($"  Full report: {reportPath}");
            }
            catch (Exception ex)
            {
                _logAction?.Invoke($"Failed to save optimization results: {ex.Message}");
            }
        }

        /// <summary>
        /// 获取已保存的优化结果列表。
        /// </summary>
        public List<string> GetSavedResults()
        {
            try
            {
                return Directory.GetFiles(_dataDir, "optimization_report_*.json")
                    .OrderByDescending(f => f)
                    .ToList();
            }
            catch
            {
                return new List<string>();
            }
        }

        /// <summary>
        /// 加载已保存的最优曲线。
        /// </summary>
        public List<CurvePoint>? LoadOptimalCurve(string reportPath)
        {
            try
            {
                var json = File.ReadAllText(reportPath);
                var report = JObject.Parse(json);
                var curveArray = report["optimalCurve"] as JArray;
                if (curveArray == null) return null;

                return curveArray.Select(p => new CurvePoint
                {
                    Temperature = p["Temperature"]?.Value<float>() ?? 0,
                    SpeedPercent = p["SpeedPercent"]?.Value<int>() ?? 50,
                    IsStable = p["IsStable"]?.Value<bool>() ?? true
                }).ToList();
            }
            catch (Exception ex)
            {
                _logAction?.Invoke($"Failed to load curve: {ex.Message}");
                return null;
            }
        }

        private Dictionary<string, int> BuildSpeedDict(OptimizationStep step)
        {
            var result = new Dictionary<string, int>();
            foreach (var fanId in step.FanIds)
            {
                result[fanId] = step.TargetSpeed;
            }
            return result;
        }

        private string GetStatusDescription()
        {
            if (!_isRunning) return _currentPhase == OptimizationPhase.Complete ? "Complete" : "Idle";

            if (_currentStepIndex >= _steps.Count) return "Completing...";

            var step = _steps[_currentStepIndex];
            var elapsed = (DateTime.Now - _stepStartTime).TotalSeconds;

            switch (_currentPhase)
            {
                case OptimizationPhase.Stabilizing:
                    return $"Stabilizing at {step.TargetSpeed}% ({elapsed:F0}s / {Config.StabilizationTimeSeconds}s)";
                case OptimizationPhase.Measuring:
                    return $"Measuring at {step.TargetSpeed}% ({elapsed:F0}s / {Config.MeasurementTimeSeconds}s)";
                default:
                    return "Unknown";
            }
        }
    }

    /// <summary>
    /// 优化阶段。
    /// </summary>
    public enum OptimizationPhase
    {
        Idle,
        Stabilizing,
        Measuring,
        Complete
    }

    /// <summary>
    /// 优化测试步骤。
    /// </summary>
    public class OptimizationStep
    {
        public int TargetSpeed { get; set; }
        public OptimizationPhase Phase { get; set; }
        public List<string> FanIds { get; set; } = new List<string>();
    }

    /// <summary>
    /// 曲线数据点。
    /// </summary>
    public class CurvePoint
    {
        [JsonProperty("Temperature")]
        public float Temperature { get; set; }

        [JsonProperty("SpeedPercent")]
        public int SpeedPercent { get; set; }

        [JsonProperty("BaselineTemperature")]
        public float BaselineTemperature { get; set; }

        [JsonProperty("TemperatureRise")]
        public float TemperatureRise { get; set; }

        [JsonProperty("IsStable")]
        public bool IsStable { get; set; }

        [JsonProperty("MeasurementTime")]
        public DateTime MeasurementTime { get; set; }
    }

    /// <summary>
    /// 曲线优化配置。
    /// </summary>
    public class OptimizationConfig
    {
        /// <summary>测试最低转速（%）。</summary>
        [JsonProperty("minTestSpeed")]
        public int MinTestSpeed { get; set; } = 20;

        /// <summary>测试最高转速（%）。</summary>
        [JsonProperty("maxTestSpeed")]
        public int MaxTestSpeed { get; set; } = 100;

        /// <summary>转速步进大小（%）。</summary>
        [JsonProperty("speedStepSize")]
        public int SpeedStepSize { get; set; } = 5;

        /// <summary>每步稳定等待时间（秒）。</summary>
        [JsonProperty("stabilizationTimeSeconds")]
        public int StabilizationTimeSeconds { get; set; } = 30;

        /// <summary>每步测量时间（秒）。</summary>
        [JsonProperty("measurementTimeSeconds")]
        public int MeasurementTimeSeconds { get; set; } = 60;

        /// <summary>最大允许温度上升（°C）。</summary>
        [JsonProperty("maxTempRiseThreshold")]
        public float MaxTempRiseThreshold { get; set; } = 5.0f;
    }
}
