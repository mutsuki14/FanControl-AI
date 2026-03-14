using System;
using System.Collections.Generic;
using System.Linq;
using System.Management;
#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

namespace FanControl.AIPlugin
{
    /// <summary>
    /// 温度数据收集器。
    /// 
    /// 采用多种策略获取温度数据：
    ///   1. 优先使用 LibreHardwareMonitorLib（FanControl 自带）
    ///   2. 备选使用 WMI/OpenHardwareMonitor 共享数据
    ///   3. 最后尝试 WMI Win32_TemperatureProbe
    /// 
    /// 包含智能过滤：自动排除 SMU 偏移值、无效传感器等异常数据。
    /// 同时维护温度历史记录，用于趋势分析。
    /// </summary>
#if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
#endif
    public class TemperatureCollector
    {
        private readonly Action<string>? _logAction;
        private readonly Dictionary<string, Queue<float>> _temperatureHistory;
        private readonly int _historySize;

        // LibreHardwareMonitor 动态加载
        private object? _computer;
        private bool _lhmInitialized;
        private bool _lhmAvailable;

        // WMI 备选
        private bool _wmiChecked;
        private bool _wmiAvailable;

        // 传感器过滤黑名单关键字（不区分大小写匹配）
        private static readonly string[] SensorBlacklistKeywords = new[]
        {
            "SMU",                  // AMD SMU 偏移值，不是实际温度
            "Offset",              // 温度偏移值
            "Distance to TjMax",   // 距离最高温度的差值，不是温度
            "TjMax",               // 最高温度规格值，固定不变
            "Thermal Margin",      // 温度余量
        };

        // 传感器名称黑名单（精确匹配，不区分大小写）
        private static readonly string[] SensorExactBlacklist = new[]
        {
            "Core Max",            // 重复的聚合值
            "Core Average",        // 重复的聚合值
            "CCD Max",             // 重复的聚合值
            "CCD Average",         // 重复的聚合值
        };

        // 合理温度范围
        private const float MIN_VALID_TEMPERATURE = 10.0f;   // 低于 10°C 视为异常
        private const float MAX_VALID_TEMPERATURE = 125.0f;  // 高于 125°C 视为异常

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

        /// <summary>
        /// 被过滤掉的传感器数量（用于调试）。
        /// </summary>
        public int FilteredSensorCount { get; private set; }

        public TemperatureCollector(Action<string>? logAction = null, int historySize = 30)
        {
            _logAction = logAction;
            _historySize = historySize;
            _temperatureHistory = new Dictionary<string, Queue<float>>();
            CurrentTemperatures = new Dictionary<string, float>();
        }

        /// <summary>
        /// 更新温度数据。按优先级尝试不同的数据源。
        /// </summary>
        public void Update()
        {
            try
            {
                // 每次更新前清空当前数据，重新采集
                CurrentTemperatures.Clear();
                FilteredSensorCount = 0;

                // 策略 1：使用 LibreHardwareMonitorLib（FanControl 自带）
                if (!_lhmInitialized)
                {
                    InitializeLibreHardwareMonitor();
                }

                if (_lhmAvailable)
                {
                    UpdateFromLibreHardwareMonitor();
                    if (CurrentTemperatures.Count > 0) return;
                }

                // 策略 2：使用 WMI OpenHardwareMonitor 数据
                if (!_wmiChecked)
                {
                    CheckWmiAvailability();
                }

                if (_wmiAvailable)
                {
                    UpdateFromWmi();
                    if (CurrentTemperatures.Count > 0) return;
                }

                // 策略 3：使用 Win32_TemperatureProbe（部分系统支持）
                UpdateFromWin32Temperature();
            }
            catch (Exception ex)
            {
                _logAction?.Invoke($"[TempCollector] Update error: {ex.Message}");
            }
        }

        #region 传感器过滤

        /// <summary>
        /// 检查传感器名称是否应该被过滤掉。
        /// </summary>
        private bool ShouldFilterSensor(string sensorName, string hardwareName)
        {
            if (string.IsNullOrWhiteSpace(sensorName)) return true;

            // 关键字黑名单匹配
            foreach (var keyword in SensorBlacklistKeywords)
            {
                if (sensorName.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }
            }

            // 精确名称黑名单匹配
            foreach (var exactName in SensorExactBlacklist)
            {
                if (string.Equals(sensorName.Trim(), exactName, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// 检查温度值是否在合理范围内。
        /// </summary>
        private bool IsValidTemperature(float temperature)
        {
            return temperature >= MIN_VALID_TEMPERATURE && temperature <= MAX_VALID_TEMPERATURE;
        }

        /// <summary>
        /// 对传感器名称进行智能归类，生成更友好的显示名称。
        /// </summary>
        private string NormalizeSensorName(string hardwareName, string sensorName)
        {
            // 移除多余的空格
            var hw = hardwareName.Trim();
            var sensor = sensorName.Trim();

            // 如果传感器名称已经包含硬件类型信息，直接使用
            if (sensor.IndexOf("CPU", StringComparison.OrdinalIgnoreCase) >= 0 ||
                sensor.IndexOf("GPU", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return SanitizeSensorId(sensor);
            }

            return SanitizeSensorId($"{hw}_{sensor}");
        }

        #endregion

        #region LibreHardwareMonitor（策略 1）

        /// <summary>
        /// 通过反射加载 LibreHardwareMonitorLib，避免编译时硬依赖。
        /// FanControl 运行时目录中已包含此 DLL。
        /// </summary>
        private void InitializeLibreHardwareMonitor()
        {
            _lhmInitialized = true;
            try
            {
                // 尝试加载 LibreHardwareMonitorLib
                var lhmAssembly = AppDomain.CurrentDomain.GetAssemblies()
                    .FirstOrDefault(a => a.GetName().Name == "LibreHardwareMonitorLib");

                if (lhmAssembly == null)
                {
                    // 尝试从 FanControl 目录加载
                    var basePath = AppDomain.CurrentDomain.BaseDirectory;
                    var dllPath = System.IO.Path.Combine(basePath, "LibreHardwareMonitorLib.dll");
                    if (System.IO.File.Exists(dllPath))
                    {
                        lhmAssembly = System.Reflection.Assembly.LoadFrom(dllPath);
                    }
                }

                if (lhmAssembly == null)
                {
                    _logAction?.Invoke("[TempCollector] LibreHardwareMonitorLib not found, trying WMI fallback.");
                    _lhmAvailable = false;
                    return;
                }

                // 创建 Computer 实例
                var computerType = lhmAssembly.GetType("LibreHardwareMonitor.Hardware.Computer");
                if (computerType == null)
                {
                    _lhmAvailable = false;
                    return;
                }

                _computer = Activator.CreateInstance(computerType);
                if (_computer == null)
                {
                    _lhmAvailable = false;
                    return;
                }

                // 启用 CPU、GPU、主板传感器
                SetProperty(_computer, "IsCpuEnabled", true);
                SetProperty(_computer, "IsGpuEnabled", true);
                SetProperty(_computer, "IsMotherboardEnabled", true);
                SetProperty(_computer, "IsStorageEnabled", true);

                // 调用 Open()
                var openMethod = computerType.GetMethod("Open");
                openMethod?.Invoke(_computer, null);

                _lhmAvailable = true;
                _logAction?.Invoke("[TempCollector] LibreHardwareMonitorLib initialized successfully.");
            }
            catch (Exception ex)
            {
                _logAction?.Invoke($"[TempCollector] LibreHardwareMonitorLib init failed: {ex.Message}");
                _lhmAvailable = false;
            }
        }

        /// <summary>
        /// 从 LibreHardwareMonitor 读取温度传感器数据。
        /// </summary>
        private void UpdateFromLibreHardwareMonitor()
        {
            if (_computer == null) return;

            try
            {
                var computerType = _computer.GetType();

                // 获取 Hardware 列表
                var hardwareProp = computerType.GetProperty("Hardware");
                var hardwareList = hardwareProp?.GetValue(_computer) as System.Collections.IList;
                if (hardwareList == null) return;

                foreach (var hardware in hardwareList)
                {
                    if (hardware == null) continue;

                    // 调用 Update()
                    var hwType = hardware.GetType();
                    var updateMethod = hwType.GetMethod("Update");
                    updateMethod?.Invoke(hardware, null);

                    // 读取传感器
                    ReadSensorsFromHardware(hardware);

                    // 读取子硬件
                    var subHardwareProp = hwType.GetProperty("SubHardware");
                    var subHardwareList = subHardwareProp?.GetValue(hardware) as System.Collections.IList;
                    if (subHardwareList != null)
                    {
                        foreach (var subHw in subHardwareList)
                        {
                            if (subHw == null) continue;
                            var subType = subHw.GetType();
                            var subUpdate = subType.GetMethod("Update");
                            subUpdate?.Invoke(subHw, null);
                            ReadSensorsFromHardware(subHw);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                _logAction?.Invoke($"[TempCollector] LHM read error: {ex.Message}");
            }
        }

        /// <summary>
        /// 从硬件对象中读取温度类型的传感器。
        /// 包含智能过滤：排除 SMU 偏移值、无效温度等。
        /// </summary>
        private void ReadSensorsFromHardware(object hardware)
        {
            try
            {
                var hwType = hardware.GetType();
                var sensorsProp = hwType.GetProperty("Sensors");
                var sensors = sensorsProp?.GetValue(hardware) as System.Collections.IList;
                if (sensors == null) return;

                var hwNameProp = hwType.GetProperty("Name");
                var hwName = hwNameProp?.GetValue(hardware)?.ToString() ?? "Unknown";

                foreach (var sensor in sensors)
                {
                    if (sensor == null) continue;

                    var sensorType = sensor.GetType();

                    // 检查传感器类型是否为 Temperature
                    var sensorTypeProp = sensorType.GetProperty("SensorType");
                    var sensorTypeValue = sensorTypeProp?.GetValue(sensor);
                    if (sensorTypeValue == null) continue;

                    // SensorType.Temperature 的枚举值为 2
                    if (Convert.ToInt32(sensorTypeValue) != 2) continue;

                    // 读取传感器名称和值
                    var nameProp = sensorType.GetProperty("Name");
                    var valueProp = sensorType.GetProperty("Value");

                    var sensorName = nameProp?.GetValue(sensor)?.ToString() ?? "Unknown";
                    var value = valueProp?.GetValue(sensor);

                    // 过滤：检查传感器名称是否在黑名单中
                    if (ShouldFilterSensor(sensorName, hwName))
                    {
                        FilteredSensorCount++;
                        continue;
                    }

                    if (value is float floatVal)
                    {
                        // 过滤：检查温度值是否在合理范围内
                        if (!IsValidTemperature(floatVal))
                        {
                            FilteredSensorCount++;
                            continue;
                        }

                        // 生成友好的传感器 ID
                        var sensorId = NormalizeSensorName(hwName, sensorName);
                        UpdateTemperature(sensorId, floatVal);
                    }
                }
            }
            catch
            {
                // 忽略单个硬件读取错误
            }
        }

        #endregion

        #region WMI OpenHardwareMonitor（策略 2）

        private void CheckWmiAvailability()
        {
            _wmiChecked = true;
            try
            {
                using (var searcher = new ManagementObjectSearcher(
                    "root\\OpenHardwareMonitor",
                    "SELECT * FROM Sensor WHERE SensorType='Temperature'"))
                {
                    var results = searcher.Get();
                    _wmiAvailable = results.Count > 0;
                    if (_wmiAvailable)
                    {
                        _logAction?.Invoke($"[TempCollector] WMI OpenHardwareMonitor available ({results.Count} temperature sensors).");
                    }
                }
            }
            catch
            {
                // 也尝试 LibreHardwareMonitor WMI 命名空间
                try
                {
                    using (var searcher = new ManagementObjectSearcher(
                        "root\\LibreHardwareMonitor",
                        "SELECT * FROM Sensor WHERE SensorType='Temperature'"))
                    {
                        var results = searcher.Get();
                        _wmiAvailable = results.Count > 0;
                        if (_wmiAvailable)
                        {
                            _logAction?.Invoke($"[TempCollector] WMI LibreHardwareMonitor available ({results.Count} temperature sensors).");
                        }
                    }
                }
                catch
                {
                    _wmiAvailable = false;
                }
            }
        }

        private void UpdateFromWmi()
        {
            try
            {
                // 尝试两个命名空间
                string[] namespaces = { "root\\LibreHardwareMonitor", "root\\OpenHardwareMonitor" };

                foreach (var ns in namespaces)
                {
                    try
                    {
                        using (var searcher = new ManagementObjectSearcher(
                            ns,
                            "SELECT Name, Value, Parent FROM Sensor WHERE SensorType='Temperature'"))
                        {
                            foreach (ManagementObject obj in searcher.Get())
                            {
                                var name = obj["Name"]?.ToString() ?? "Unknown";
                                var parent = obj["Parent"]?.ToString() ?? "";
                                var value = Convert.ToSingle(obj["Value"]);

                                // 过滤黑名单传感器
                                if (ShouldFilterSensor(name, parent))
                                {
                                    FilteredSensorCount++;
                                    continue;
                                }

                                if (IsValidTemperature(value))
                                {
                                    // 从 parent 路径提取硬件名
                                    var hwName = parent.Contains("/")
                                        ? parent.Substring(parent.LastIndexOf('/') + 1)
                                        : parent;

                                    var sensorId = NormalizeSensorName(hwName, name);
                                    UpdateTemperature(sensorId, value);
                                }
                                else
                                {
                                    FilteredSensorCount++;
                                }
                            }
                        }

                        if (CurrentTemperatures.Count > 0) return;
                    }
                    catch
                    {
                        continue;
                    }
                }
            }
            catch (Exception ex)
            {
                _logAction?.Invoke($"[TempCollector] WMI read error: {ex.Message}");
            }
        }

        #endregion

        #region Win32 Temperature（策略 3）

        private void UpdateFromWin32Temperature()
        {
            try
            {
                // 尝试 MSAcpi_ThermalZoneTemperature（需要管理员权限）
                using (var searcher = new ManagementObjectSearcher(
                    "root\\WMI",
                    "SELECT * FROM MSAcpi_ThermalZoneTemperature"))
                {
                    int index = 0;
                    foreach (ManagementObject obj in searcher.Get())
                    {
                        var tempKelvin = Convert.ToSingle(obj["CurrentTemperature"]);
                        // WMI 返回的是十分之一开尔文
                        var tempCelsius = (tempKelvin / 10.0f) - 273.15f;

                        if (IsValidTemperature(tempCelsius))
                        {
                            var instanceName = obj["InstanceName"]?.ToString() ?? $"ThermalZone_{index}";
                            var sensorId = SanitizeSensorId($"ACPI_{instanceName}");
                            UpdateTemperature(sensorId, tempCelsius);
                        }
                        index++;
                    }
                }
            }
            catch
            {
                // MSAcpi_ThermalZoneTemperature 不是所有系统都支持
            }
        }

        #endregion

        #region 公共方法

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
        /// 获取关键温度摘要（CPU 最高、GPU 最高、整体最高）。
        /// 用于 PID 控制器等需要简化输入的场景。
        /// </summary>
        public TemperatureSummary GetSummary()
        {
            var summary = new TemperatureSummary();

            foreach (var kvp in CurrentTemperatures)
            {
                if (kvp.Key.IndexOf("CPU", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    kvp.Key.IndexOf("Core", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    if (kvp.Value > summary.CpuMaxTemp)
                        summary.CpuMaxTemp = kvp.Value;
                }
                else if (kvp.Key.IndexOf("GPU", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    if (kvp.Value > summary.GpuMaxTemp)
                        summary.GpuMaxTemp = kvp.Value;
                }

                if (kvp.Value > summary.OverallMaxTemp)
                    summary.OverallMaxTemp = kvp.Value;
            }

            summary.OverallAvgTemp = CurrentTemperatures.Count > 0
                ? CurrentTemperatures.Values.Average()
                : 0f;

            return summary;
        }

        /// <summary>
        /// 清除所有温度数据。
        /// </summary>
        public void Clear()
        {
            CurrentTemperatures.Clear();
            _temperatureHistory.Clear();
        }

        /// <summary>
        /// 关闭并释放资源。
        /// </summary>
        public void Close()
        {
            if (_computer != null)
            {
                try
                {
                    var closeMethod = _computer.GetType().GetMethod("Close");
                    closeMethod?.Invoke(_computer, null);
                }
                catch { }
                _computer = null;
            }
        }

        #endregion

        #region 辅助方法

        private static string SanitizeSensorId(string raw)
        {
            // 将空格和特殊字符替换为下划线，生成干净的传感器 ID
            var sanitized = raw
                .Replace(" ", "_")
                .Replace("/", "_")
                .Replace("\\", "_")
                .Replace("#", "")
                .Replace("(", "")
                .Replace(")", "")
                .Replace(".", "_");

            // 去除连续的下划线
            while (sanitized.Contains("__"))
                sanitized = sanitized.Replace("__", "_");

            return sanitized.Trim('_');
        }

        private static void SetProperty(object obj, string propertyName, object value)
        {
            var prop = obj.GetType().GetProperty(propertyName);
            prop?.SetValue(obj, value);
        }

        #endregion
    }

    /// <summary>
    /// 温度摘要，用于 PID 控制器等简化场景。
    /// </summary>
    public class TemperatureSummary
    {
        public float CpuMaxTemp { get; set; }
        public float GpuMaxTemp { get; set; }
        public float OverallMaxTemp { get; set; }
        public float OverallAvgTemp { get; set; }
    }
}
