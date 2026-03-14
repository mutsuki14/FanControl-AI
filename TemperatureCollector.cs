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
        /// 更新温度数据。按优先级尝试不同的数据源。
        /// </summary>
        public void Update()
        {
            try
            {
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

                    if (value is float floatVal && floatVal > 0 && floatVal < 150)
                    {
                        // 生成唯一的传感器 ID
                        var sensorId = SanitizeSensorId($"{hwName}_{sensorName}");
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
                // 也尝试 LibreHardwareMonitor 的 WMI 命名空间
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

                                if (value > 0 && value < 150)
                                {
                                    // 从 parent 路径提取硬件名
                                    var hwName = parent.Contains("/")
                                        ? parent.Substring(parent.LastIndexOf('/') + 1)
                                        : parent;

                                    var sensorId = SanitizeSensorId($"{hwName}_{name}");
                                    UpdateTemperature(sensorId, value);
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

                        if (tempCelsius > 0 && tempCelsius < 150)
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
}
