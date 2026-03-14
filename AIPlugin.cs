using FanControl.Plugins;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif
using System.Threading;
using System.Threading.Tasks;

namespace FanControl.AIPlugin
{
    /// <summary>
    /// FanControl AI 插件主类 v2.1。
    /// 实现 IPlugin2 接口，通过 AI 大模型智能控制风扇转速。
    /// 
    /// v2.1 改进：
    ///  - 修复推理模型（Step 系列）响应解析
    ///  - EMA 平滑 + 死区控制，防止转速频繁波动
    ///  - PID 后备控制器，AI 失败时动态调速
    ///  - AI 最优曲线优化器
    ///  - 内嵌 WinForms 设置窗口
    /// </summary>
#if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
#endif
    public class AIPlugin : IPlugin2, IDisposable
    {
        private readonly IPluginLogger _logger;
        private readonly IPluginDialog _dialog;

        // 核心组件
        private ConfigManager? _configManager;
        private AIClient? _aiClient;
        private TemperatureCollector? _tempCollector;

        // 传感器
        private readonly List<AIControlSensor> _controlSensors;
        private AITemperatureSensor? _maxTempSensor;
        private AITemperatureSensor? _aiStatusSensor;

        // 增强模块
        private FileLogger? _fileLogger;
        private SceneManager? _sceneManager;
        private SafetyGuard? _safetyGuard;
        private ConfigWatcher? _configWatcher;
        private UsageTracker? _usageTracker;
        private ResponseCache? _responseCache;
        private PerformanceMonitor? _perfMonitor;
        private FanMapping? _fanMapping;
        private SystemLoadCollector? _systemLoad;
        private LearningEngine? _learningEngine;
        private ScheduleManager? _scheduleManager;
        private WebhookNotifier? _webhookNotifier;
        private WebConfigPanel? _webPanel;
        private CurveExporter? _curveExporter;

        // v2.1 新增模块
        private CurveOptimizer? _curveOptimizer;
        private SettingsForm? _settingsForm;
        private Thread? _settingsFormThread;

        // 运行状态
        private Stopwatch? _queryStopwatch;
        private CancellationTokenSource? _cts;
        private Task? _currentAITask;
        private bool _disposed;
        private bool _initialized;
        private int _consecutiveFailures;
        private int _statusWriteCounter;
        private const int MAX_CONSECUTIVE_FAILURES = 5;
        private const int STATUS_WRITE_INTERVAL = 10;

        // 当前风扇转速（供 SettingsForm 读取）
        private Dictionary<string, int> _currentSpeeds = new Dictionary<string, int>();

        // 日志缓冲（供 SettingsForm 读取）
        private readonly List<string> _logBuffer = new List<string>();
        private const int MAX_LOG_BUFFER = 500;
        private readonly object _logLock = new object();

        // 默认风扇通道
        private static readonly (string Id, string Name)[] DefaultFanChannels = new[]
        {
            ("ai_fan_cpu", "AI - CPU Fan"),
            ("ai_fan_gpu", "AI - GPU Fan"),
            ("ai_fan_case1", "AI - Case Fan 1"),
            ("ai_fan_case2", "AI - Case Fan 2")
        };

        public string Name => "AI Fan Control";

        public AIPlugin(IPluginLogger logger, IPluginDialog dialog)
        {
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
            _dialog = dialog ?? throw new ArgumentNullException(nameof(dialog));
            _controlSensors = new List<AIControlSensor>();
        }

        /// <summary>
        /// 插件初始化。加载配置，创建所有模块。
        /// </summary>
        public void Initialize()
        {
            try
            {
                Log("Initializing AI Fan Control plugin v2.1...");

                // 1. 加载配置
                _configManager = new ConfigManager(Log);
                var config = _configManager.Load();

                if (!config.Enabled)
                {
                    Log("Plugin is disabled in configuration.");
                    return;
                }

                // 2. 初始化独立日志
                InitializeFileLogger(config);

                // 3. 初始化场景管理器
                _sceneManager = new SceneManager(LogFull);
                _sceneManager.LoadFromConfig(config.CustomScenes);
                if (!string.IsNullOrWhiteSpace(config.DefaultScene))
                {
                    _sceneManager.SwitchScene(config.DefaultScene);
                }

                // 4. 初始化紧急安全保护
                _safetyGuard = new SafetyGuard(LogFull)
                {
                    CriticalTemperature = config.EmergencyCriticalTemp,
                    RecoveryTemperature = config.EmergencyRecoveryTemp,
                    EmergencyFanSpeed = config.EmergencyFanSpeed,
                    MinEmergencyDurationSeconds = config.EmergencyMinDuration
                };

                // 5. 初始化 API 用量统计
                _usageTracker = new UsageTracker(LogFull)
                {
                    InputPricePer1KTokens = config.InputPricePer1KTokens,
                    OutputPricePer1KTokens = config.OutputPricePer1KTokens
                };

                // 6. 初始化 AI 响应缓存
                _responseCache = new ResponseCache(LogFull)
                {
                    TemperatureThreshold = config.CacheTemperatureThreshold,
                    MaxCacheAgeSeconds = config.CacheMaxAgeSeconds
                };

                // 7. 初始化性能监控
                _perfMonitor = new PerformanceMonitor(LogFull);

                // 8. 初始化风扇映射
                _fanMapping = new FanMapping(LogFull);
                _fanMapping.LoadFromConfig(config.FanMappings);

                // 9. 初始化系统负载感知
                if (config.EnableSystemLoad)
                {
                    _systemLoad = new SystemLoadCollector(LogFull);
                }

                // 10. 初始化学习引擎
                if (config.EnableLearning)
                {
                    _learningEngine = new LearningEngine(LogFull)
                    {
                        Enabled = true,
                        MinRecordsForLearning = config.LearningMinRecords,
                        ConfidenceThreshold = config.LearningConfidenceThreshold
                    };
                }

                // 11. 初始化定时任务
                _scheduleManager = new ScheduleManager(LogFull);
                _scheduleManager.LoadFromConfig(config.ScheduleRules);

                // 12. 初始化 Webhook 通知
                if (config.WebhookEnabled)
                {
                    _webhookNotifier = new WebhookNotifier(LogFull)
                    {
                        Enabled = true,
                        WebhookUrl = config.WebhookUrl,
                        MinIntervalSeconds = config.WebhookMinInterval
                    };

                    if (Enum.TryParse<WebhookType>(config.WebhookType, true, out var whType))
                    {
                        _webhookNotifier.Type = whType;
                    }
                }

                // 13. 初始化曲线导出
                _curveExporter = new CurveExporter(LogFull, config.CurveExportDirectory);

                // 14. 初始化曲线优化器
                _curveOptimizer = new CurveOptimizer(LogFull);
                _curveOptimizer.Config = new OptimizationConfig
                {
                    MinTestSpeed = config.OptimizerMinSpeed,
                    MaxTestSpeed = config.OptimizerMaxSpeed,
                    SpeedStepSize = config.OptimizerSpeedStep,
                    StabilizationTimeSeconds = config.OptimizerStabilizationTime,
                    MeasurementTimeSeconds = config.OptimizerMeasurementTime,
                    MaxTempRiseThreshold = config.OptimizerMaxTempRise
                };
                _curveOptimizer.OnOptimizationComplete = OnOptimizationComplete;

                // 15. 检查预设
                if (!string.IsNullOrWhiteSpace(config.Preset) &&
                    config.Preset.ToLowerInvariant() != "custom")
                {
                    var preset = ModelPresets.GetPreset(config.Preset);
                    if (preset != null)
                        Log($"Using model preset: {preset.Name} ({preset.Description})");
                    else
                        Log($"Warning: Unknown preset '{config.Preset}'.");
                }

                // 16. 验证 API Key
                var needsApiKey = true;
                if (!string.IsNullOrWhiteSpace(config.Preset))
                {
                    var preset = ModelPresets.GetPreset(config.Preset);
                    if (preset != null) needsApiKey = preset.RequiresApiKey;
                }

                if (needsApiKey &&
                    (string.IsNullOrWhiteSpace(config.ApiKey) || config.ApiKey == "your-api-key-here"))
                {
                    var configPath = _configManager.GetConfigPath();
                    Log($"Warning: API Key not configured! Please edit: {configPath}");
                    _dialog.ShowMessageDialog(
                        $"AI Fan Control Plugin Setup\n\n" +
                        $"Please configure your AI model.\n" +
                        $"Config: {configPath}\n\n" +
                        $"Available presets: openai, deepseek, qwen, zhipu,\n" +
                        $"  moonshot, ollama, lmstudio, siliconflow, groq\n\n" +
                        $"Restart FanControl after configuration.");
                }

                // 17. 创建 AI 客户端
                _aiClient = new AIClient(config, LogFull)
                {
                    SceneManager = _sceneManager,
                    FanMapping = _fanMapping,
                    SystemLoadCollector = _systemLoad,
                    UsageTracker = _usageTracker
                };

                // 18. 创建温度收集器
                _tempCollector = new TemperatureCollector(LogFull);

                // 19. 初始化配置热重载
                _configWatcher = new ConfigWatcher(
                    _configManager.GetConfigPath(),
                    () => OnConfigReloaded(),
                    LogFull);
                _configWatcher.Start();

                // 20. 启动 Web 配置面板
                if (config.EnableWebPanel)
                {
                    InitializeWebPanel(config);
                }

                // 21. 启动设置窗口（在独立 STA 线程中）
                if (config.EnableSettingsForm)
                {
                    InitializeSettingsForm();
                }

                // 22. 初始化运行状态
                _queryStopwatch = Stopwatch.StartNew();
                _cts = new CancellationTokenSource();
                _consecutiveFailures = 0;
                _initialized = true;

                Log("AI Fan Control plugin v2.1 initialized successfully.");
                Log($"  Model: {config.ModelName}");
                Log($"  Endpoint: {config.ApiEndpoint}");
                Log($"  Scene: {_sceneManager.CurrentScene.DisplayName}");
                Log($"  Language: {config.Language}");
                Log($"  Query interval: {config.QueryIntervalSeconds}s");
                Log($"  Cache: {(config.EnableCache ? "ON" : "OFF")}");
                Log($"  Learning: {(config.EnableLearning ? "ON" : "OFF")}");
                Log($"  System load: {(config.EnableSystemLoad ? "ON" : "OFF")}");
                Log($"  Webhook: {(config.WebhookEnabled ? "ON" : "OFF")}");
                Log($"  Web panel: {(config.EnableWebPanel ? $"ON (port {config.WebPanelPort})" : "OFF")}");
                Log($"  Settings form: {(config.EnableSettingsForm ? "ON" : "OFF")}");
                Log($"  Curve optimizer: Ready");
            }
            catch (Exception ex)
            {
                Log($"Initialization failed: {ex.Message}");
                _fileLogger?.Error("Initialization failed", ex);
                throw;
            }
        }

        /// <summary>
        /// 加载传感器到 FanControl 容器中。
        /// </summary>
        public void Load(IPluginSensorsContainer container)
        {
            if (!_initialized || _configManager?.Config == null) return;

            try
            {
                var config = _configManager.Config;

                // 确定风扇通道
                var channels = new List<(string Id, string Name)>();

                if (config.FanChannels != null && config.FanChannels.Count > 0)
                {
                    foreach (var ch in config.FanChannels)
                    {
                        if (!string.IsNullOrWhiteSpace(ch.Id) && !string.IsNullOrWhiteSpace(ch.Name))
                            channels.Add((ch.Id, ch.Name));
                    }
                    Log($"Using {channels.Count} custom fan channel(s).");
                }

                if (channels.Count == 0)
                {
                    channels.AddRange(DefaultFanChannels);
                    Log($"Using {channels.Count} default fan channel(s).");
                }

                // 创建控制传感器
                foreach (var (id, name) in channels)
                {
                    var sensor = new AIControlSensor(
                        id, name,
                        config.FallbackSpeedPercent,
                        config.MaxSpeedChangePerUpdate);
                    _controlSensors.Add(sensor);
                    container.ControlSensors.Add(sensor);
                }

                // 创建状态传感器
                _maxTempSensor = new AITemperatureSensor("ai_max_temp", "AI - Max Temperature");
                container.TempSensors.Add(_maxTempSensor);

                _aiStatusSensor = new AITemperatureSensor("ai_status", "AI - Recommended Speed");
                container.TempSensors.Add(_aiStatusSensor);

                Log($"Registered {_controlSensors.Count} fan channel(s) and 2 status sensor(s).");

                // 如果设置窗口已创建，显示提示
                if (_settingsForm != null)
                {
                    Log("Settings form available. Use FanControl menu or tray icon to access.");
                }
            }
            catch (Exception ex)
            {
                Log($"Failed to load sensors: {ex.Message}");
            }
        }

        /// <summary>
        /// 每个更新周期（约 1Hz）调用。
        /// </summary>
        public void Update()
        {
            if (!_initialized || _configManager?.Config == null) return;
            if (!_configManager.Config.Enabled) return;

            try
            {
                var config = _configManager.Config;

                // 更新温度数据
                _tempCollector?.Update();

                // 更新系统负载
                _systemLoad?.Update();

                // 更新状态传感器
                if (_tempCollector != null && _maxTempSensor != null)
                    _maxTempSensor.Value = _tempCollector.MaxTemperature;

                // 更新控制传感器的平滑过渡
                foreach (var sensor in _controlSensors)
                    sensor.Update();

                // 检查定时任务
                if (_scheduleManager != null)
                {
                    var scheduledScene = _scheduleManager.Evaluate();
                    if (scheduledScene != null && _sceneManager != null)
                    {
                        _sceneManager.SwitchScene(scheduledScene);
                    }
                }

                // 如果曲线优化器正在运行，使用优化器的转速
                if (_curveOptimizer != null && _curveOptimizer.IsRunning && _tempCollector != null)
                {
                    var temperatures = _tempCollector.GetTemperaturesWithTrends();
                    var optimizerSpeeds = _curveOptimizer.Update(temperatures);
                    if (optimizerSpeeds != null)
                    {
                        ApplyRecommendations(optimizerSpeeds);
                        _currentSpeeds = new Dictionary<string, int>(optimizerSpeeds);
                        return; // 优化器运行时跳过 AI 查询
                    }
                }

                // 紧急安全保护检查
                if (_safetyGuard != null && _tempCollector != null)
                {
                    var temps = _tempCollector.GetTemperaturesWithTrends()
                        .Where(t => !t.Key.EndsWith("_trend"))
                        .ToDictionary(t => t.Key, t => t.Value);

                    var emergencySpeed = _safetyGuard.Evaluate(temps);
                    if (emergencySpeed.HasValue)
                    {
                        ApplyEmergencySpeeds(emergencySpeed.Value);

                        if (_webhookNotifier != null && _safetyGuard.IsEmergencyActive)
                        {
                            var maxTemp = temps.Values.DefaultIfEmpty(0).Max();
                            _ = _webhookNotifier.NotifyEmergencyMode(maxTemp, true);
                        }
                        return;
                    }
                }

                // 检查是否到达查询间隔
                if (_queryStopwatch != null &&
                    _queryStopwatch.Elapsed.TotalSeconds >= config.QueryIntervalSeconds)
                {
                    _queryStopwatch.Restart();

                    if (_currentAITask != null && !_currentAITask.IsCompleted)
                    {
                        LogFull("Previous AI request still pending, skipping.");
                        return;
                    }

                    _currentAITask = Task.Run(() => QueryAIAsync(), _cts?.Token ?? CancellationToken.None);
                }
            }
            catch (Exception ex)
            {
                Log($"Update error: {ex.Message}");
                _fileLogger?.Error("Update cycle error", ex);
            }
        }

        /// <summary>
        /// 异步查询 AI 获取风扇转速建议。
        /// </summary>
        private async Task QueryAIAsync()
        {
            if (_aiClient == null || _tempCollector == null || _cts == null) return;

            var sw = Stopwatch.StartNew();

            try
            {
                var config = _configManager!.Config;

                // 收集温度数据
                var temperatures = _tempCollector.GetTemperaturesWithTrends();

                if (temperatures.Count == 0)
                {
                    LogFull("No temperature data, using PID fallback.");
                    var fanIds = _controlSensors.Select(s => s.Id).ToList();
                    var pidSpeeds = _aiClient.GetPIDFallbackSpeeds(temperatures, fanIds);
                    ApplyRecommendations(pidSpeeds);
                    _currentSpeeds = new Dictionary<string, int>(pidSpeeds);
                    return;
                }

                // 过滤温度传感器白名单
                if (config.TemperatureSensorIds != null && config.TemperatureSensorIds.Count > 0)
                {
                    temperatures = temperatures
                        .Where(kvp => config.TemperatureSensorIds
                            .Any(id => kvp.Key.IndexOf(id, StringComparison.OrdinalIgnoreCase) >= 0) ||
                                      kvp.Key.EndsWith("_trend"))
                        .ToDictionary(kvp => kvp.Key, kvp => kvp.Value);
                }

                var fanIds2 = _controlSensors.Select(s => s.Id).ToList();
                var sceneName = _sceneManager?.CurrentSceneName ?? "balanced";

                // 尝试使用缓存
                if (config.EnableCache && _responseCache != null)
                {
                    if (_responseCache.TryGetCached(temperatures, out var cachedSpeeds) && cachedSpeeds != null)
                    {
                        sw.Stop();
                        ApplyRecommendations(cachedSpeeds);
                        _currentSpeeds = new Dictionary<string, int>(cachedSpeeds);
                        _perfMonitor?.Record(sw.ElapsedMilliseconds, true, cachedSpeeds, temperatures, sceneName, true);
                        return;
                    }
                }

                // 尝试使用学习模式的本地规则
                if (config.EnableLearning && _learningEngine != null)
                {
                    if (_learningEngine.TryGetLocalPrediction(temperatures, fanIds2, sceneName, out var localSpeeds) && localSpeeds != null)
                    {
                        sw.Stop();

                        if (_safetyGuard != null && _sceneManager != null)
                        {
                            var rawTemps = temperatures
                                .Where(t => !t.Key.EndsWith("_trend"))
                                .ToDictionary(t => t.Key, t => t.Value);
                            localSpeeds = _safetyGuard.ValidateSpeeds(
                                localSpeeds, rawTemps, _sceneManager.CurrentScene.TemperatureThresholds);
                        }

                        ApplyRecommendations(localSpeeds);
                        _currentSpeeds = new Dictionary<string, int>(localSpeeds);
                        _responseCache?.Update(temperatures, localSpeeds);
                        _perfMonitor?.Record(sw.ElapsedMilliseconds, true, localSpeeds, temperatures, sceneName, true);
                        return;
                    }
                }

                // 调用 AI
                var recommendations = await _aiClient.GetFanSpeedRecommendationAsync(
                    temperatures, fanIds2, _cts.Token);

                sw.Stop();

                // 安全校验
                if (_safetyGuard != null && _sceneManager != null)
                {
                    var rawTemps = temperatures
                        .Where(t => !t.Key.EndsWith("_trend"))
                        .ToDictionary(t => t.Key, t => t.Value);
                    recommendations = _safetyGuard.ValidateSpeeds(
                        recommendations, rawTemps, _sceneManager.CurrentScene.TemperatureThresholds);
                }

                // 应用场景限制
                if (_sceneManager != null)
                {
                    var scene = _sceneManager.CurrentScene;
                    foreach (var key in recommendations.Keys.ToList())
                    {
                        recommendations[key] = Math.Max(scene.MinFanSpeed,
                            Math.Min(scene.MaxFanSpeed, recommendations[key]));
                    }
                }

                // 应用推荐
                ApplyRecommendations(recommendations);
                _currentSpeeds = new Dictionary<string, int>(recommendations);

                // 更新缓存
                _responseCache?.Update(temperatures, recommendations);

                // 记录学习数据
                _learningEngine?.RecordAIDecision(temperatures, recommendations, sceneName);

                // 记录性能
                _perfMonitor?.Record(sw.ElapsedMilliseconds, true, recommendations, temperatures, sceneName, false);

                // 定期写入状态文件
                _statusWriteCounter++;
                if (_statusWriteCounter >= STATUS_WRITE_INTERVAL)
                {
                    _statusWriteCounter = 0;
                    _perfMonitor?.WriteStatusFile();
                    _usageTracker?.SaveLifetimeStats();
                }

                _consecutiveFailures = 0;
            }
            catch (OperationCanceledException)
            {
                // 正常取消
            }
            catch (Exception ex)
            {
                sw.Stop();
                _consecutiveFailures++;
                Log($"AI query failed ({_consecutiveFailures}/{MAX_CONSECUTIVE_FAILURES}): {ex.Message}");
                _fileLogger?.Error($"AI query failed (attempt {_consecutiveFailures})", ex);
                _perfMonitor?.Record(sw.ElapsedMilliseconds, false, sceneName: _sceneManager?.CurrentSceneName);

                if (_consecutiveFailures >= MAX_CONSECUTIVE_FAILURES)
                {
                    Log("Too many failures, switching to PID fallback mode.");
                    // 使用 PID 后备控制器代替固定 50%
                    if (_aiClient != null && _tempCollector != null)
                    {
                        var temps = _tempCollector.GetTemperaturesWithTrends();
                        var fanIds3 = _controlSensors.Select(s => s.Id).ToList();
                        var pidSpeeds = _aiClient.GetPIDFallbackSpeeds(temps, fanIds3);
                        ApplyRecommendations(pidSpeeds);
                        _currentSpeeds = new Dictionary<string, int>(pidSpeeds);
                    }
                    else
                    {
                        ApplyFallbackSpeeds();
                    }
                    _consecutiveFailures = 0;

                    if (_webhookNotifier != null)
                    {
                        _ = _webhookNotifier.NotifyAIFailure(ex.Message, MAX_CONSECUTIVE_FAILURES);
                    }
                }
            }
        }

        /// <summary>
        /// 将 AI 推荐的转速应用到控制传感器。
        /// </summary>
        private void ApplyRecommendations(Dictionary<string, int> recommendations)
        {
            foreach (var sensor in _controlSensors)
            {
                if (recommendations.TryGetValue(sensor.Id, out int speed))
                    sensor.SetAIRecommendedSpeed(speed);
            }

            if (_aiStatusSensor != null && recommendations.Count > 0)
                _aiStatusSensor.Value = (float)recommendations.Values.Average();
        }

        /// <summary>
        /// 应用紧急模式转速。
        /// </summary>
        private void ApplyEmergencySpeeds(int speed)
        {
            foreach (var sensor in _controlSensors)
                sensor.SetAIRecommendedSpeed(speed);

            if (_aiStatusSensor != null)
                _aiStatusSensor.Value = speed;
        }

        /// <summary>
        /// 应用后备转速。
        /// </summary>
        private void ApplyFallbackSpeeds()
        {
            var fallback = _configManager?.Config?.FallbackSpeedPercent ?? 50;
            foreach (var sensor in _controlSensors)
                sensor.SetAIRecommendedSpeed(fallback);

            if (_aiStatusSensor != null)
                _aiStatusSensor.Value = fallback;
        }

        /// <summary>
        /// 曲线优化完成回调。
        /// </summary>
        private void OnOptimizationComplete(List<CurvePoint> optimalCurve)
        {
            LogFull($"Curve optimization complete! {optimalCurve.Count} optimal points found.");

            // 导出到 CurveExporter
            if (_curveExporter != null)
            {
                var records = optimalCurve.Select(p => new LearningRecord
                {
                    Timestamp = p.MeasurementTime,
                    Temperatures = new Dictionary<string, float> { { "max", p.Temperature } },
                    Speeds = _controlSensors.ToDictionary(s => s.Id, s => p.SpeedPercent)
                }).ToList();

                var fanIds = _controlSensors.Select(s => s.Id).ToList();
                _curveExporter.ExportSummary(records, fanIds);
            }
        }

        /// <summary>
        /// 配置热重载回调。
        /// </summary>
        private void OnConfigReloaded()
        {
            try
            {
                var config = _configManager!.Reload();
                LogFull("Config reloaded, applying changes...");

                _sceneManager?.LoadFromConfig(config.CustomScenes);
                _scheduleManager?.LoadFromConfig(config.ScheduleRules);
                _fanMapping?.LoadFromConfig(config.FanMappings);

                if (_safetyGuard != null)
                {
                    _safetyGuard.CriticalTemperature = config.EmergencyCriticalTemp;
                    _safetyGuard.RecoveryTemperature = config.EmergencyRecoveryTemp;
                    _safetyGuard.EmergencyFanSpeed = config.EmergencyFanSpeed;
                }

                if (_responseCache != null)
                {
                    _responseCache.TemperatureThreshold = config.CacheTemperatureThreshold;
                    _responseCache.MaxCacheAgeSeconds = config.CacheMaxAgeSeconds;
                    _responseCache.Invalidate();
                }

                if (_usageTracker != null)
                {
                    _usageTracker.InputPricePer1KTokens = config.InputPricePer1KTokens;
                    _usageTracker.OutputPricePer1KTokens = config.OutputPricePer1KTokens;
                }

                if (_curveOptimizer != null)
                {
                    _curveOptimizer.Config = new OptimizationConfig
                    {
                        MinTestSpeed = config.OptimizerMinSpeed,
                        MaxTestSpeed = config.OptimizerMaxSpeed,
                        SpeedStepSize = config.OptimizerSpeedStep,
                        StabilizationTimeSeconds = config.OptimizerStabilizationTime,
                        MeasurementTimeSeconds = config.OptimizerMeasurementTime,
                        MaxTempRiseThreshold = config.OptimizerMaxTempRise
                    };
                }

                LogFull("Config changes applied successfully.");
            }
            catch (Exception ex)
            {
                Log($"Config reload failed: {ex.Message}");
            }
        }

        /// <summary>
        /// 初始化独立日志。
        /// </summary>
        private void InitializeFileLogger(AIConfig config)
        {
            if (!config.EnableFileLog) return;

            _fileLogger = new FileLogger(
                maxFileSizeMB: config.LogMaxSizeMB,
                maxLogFiles: config.LogMaxFiles)
            {
                ParentLogAction = msg => _logger.Log($"[AI Fan Control] {msg}"),
                EchoToParent = true
            };

            if (Enum.TryParse<FileLogger.LogLevel>(config.LogLevel, true, out var level))
            {
                _fileLogger.MinLevel = level;
            }

            _fileLogger.Info("File logger initialized.");
        }

        /// <summary>
        /// 初始化 Web 配置面板。
        /// </summary>
        private void InitializeWebPanel(AIConfig config)
        {
            _webPanel = new WebConfigPanel(LogFull)
            {
                Port = config.WebPanelPort,
                GetConfig = () => _configManager?.Config ?? new AIConfig(),
                SaveConfig = newConfig => _configManager?.SaveConfig(newConfig),
                GetPerformance = () => _perfMonitor?.GetSummary() ?? new PerformanceSummary(),
                GetSessionStats = () => _usageTracker?.CurrentSession ?? new UsageStats(),
                GetLifetimeStats = () => _usageTracker?.Lifetime ?? new UsageStats(),
                GetCurrentScene = () => _sceneManager?.CurrentSceneName ?? "unknown",
                SwitchScene = name => _sceneManager?.SwitchScene(name),
                GetTemperatures = () => _tempCollector?.GetTemperaturesWithTrends() ?? new Dictionary<string, float>(),
                GetEmergencyStatus = () => _safetyGuard?.IsEmergencyActive ?? false
            };
            _webPanel.Start();
        }

        /// <summary>
        /// 初始化设置窗口（在独立 STA 线程中创建 WinForms 窗口）。
        /// </summary>
        private void InitializeSettingsForm()
        {
            try
            {
                _settingsFormThread = new Thread(() =>
                {
                    try
                    {
                        _settingsForm = new SettingsForm
                        {
                            GetConfig = () => _configManager?.Config ?? new AIConfig(),
                            SaveConfig = config => _configManager?.SaveConfig(config),
                            GetTemperatures = () => _tempCollector?.GetTemperaturesWithTrends() ?? new Dictionary<string, float>(),
                            GetCurrentSpeeds = () => new Dictionary<string, int>(_currentSpeeds),
                            GetCurrentScene = () => _sceneManager?.CurrentSceneName ?? "unknown",
                            SwitchScene = name => _sceneManager?.SwitchScene(name),
                            GetPerformance = () => _perfMonitor?.GetSummary() ?? new PerformanceSummary(),
                            GetSessionStats = () => _usageTracker?.CurrentSession ?? new UsageStats(),
                            GetLifetimeStats = () => _usageTracker?.Lifetime ?? new UsageStats(),
                            GetEmergencyStatus = () => _safetyGuard?.IsEmergencyActive ?? false,
                            StartOptimization = () =>
                            {
                                var fanIds = _controlSensors.Select(s => s.Id).ToList();
                                _curveOptimizer?.Start(fanIds);
                            },
                            StopOptimization = () => _curveOptimizer?.Stop(),
                            IsOptimizationRunning = () => _curveOptimizer?.IsRunning ?? false,
                            GetOptimizationStatus = () => _curveOptimizer?.CurrentStatus ?? "Idle",
                            GetOptimizationProgress = () => _curveOptimizer?.Progress ?? 0,
                            GetRecentLogs = () =>
                            {
                                lock (_logLock)
                                {
                                    return new List<string>(_logBuffer);
                                }
                            }
                        };

                        // 窗口创建后隐藏，等待用户通过 FanControl 菜单打开
                        _settingsForm.Show();
                        _settingsForm.Hide();

                        // 启动消息循环
                        System.Windows.Forms.Application.Run();
                    }
                    catch (Exception ex)
                    {
                        LogFull($"Settings form thread error: {ex.Message}");
                    }
                });

                _settingsFormThread.SetApartmentState(ApartmentState.STA);
                _settingsFormThread.IsBackground = true;
                _settingsFormThread.Name = "AIPlugin_SettingsForm";
                _settingsFormThread.Start();

                LogFull("Settings form initialized on STA thread.");
            }
            catch (Exception ex)
            {
                LogFull($"Failed to initialize settings form: {ex.Message}");
            }
        }

        /// <summary>
        /// 显示设置窗口（可从外部调用）。
        /// </summary>
        public void ShowSettings()
        {
            if (_settingsForm != null && !_settingsForm.IsDisposed)
            {
                try
                {
                    _settingsForm.Invoke(new Action(() =>
                    {
                        _settingsForm.Show();
                        _settingsForm.BringToFront();
                    }));
                }
                catch (Exception ex)
                {
                    LogFull($"Failed to show settings form: {ex.Message}");
                }
            }
        }

        /// <summary>
        /// 导出学习曲线。
        /// </summary>
        public List<string> ExportLearnedCurves()
        {
            if (_learningEngine == null || _curveExporter == null)
                return new List<string>();

            var fanIds = _controlSensors.Select(s => s.Id).ToList();
            _learningEngine.AnalyzeAndLearn();
            _curveExporter.ExportSummary(new List<LearningRecord>(), fanIds);
            return new List<string> { _curveExporter.GetExportDirectory() };
        }

        /// <summary>
        /// 关闭插件，释放资源。
        /// </summary>
        public void Close()
        {
            try
            {
                Log("Shutting down AI Fan Control plugin...");

                _cts?.Cancel();

                // 停止曲线优化
                _curveOptimizer?.Stop();

                // 等待当前 AI 任务
                if (_currentAITask != null && !_currentAITask.IsCompleted)
                {
                    try { _currentAITask.Wait(TimeSpan.FromSeconds(5)); }
                    catch { }
                }

                // 关闭设置窗口
                if (_settingsForm != null && !_settingsForm.IsDisposed)
                {
                    try
                    {
                        _settingsForm.Invoke(new Action(() =>
                        {
                            _settingsForm.Close();
                            _settingsForm.Dispose();
                            System.Windows.Forms.Application.ExitThread();
                        }));
                    }
                    catch { }
                }

                // 保存学习数据和统计
                _learningEngine?.SaveRecords();
                _usageTracker?.SaveLifetimeStats();
                _perfMonitor?.WriteStatusFile();

                // 打印会话统计
                if (_usageTracker != null)
                {
                    Log(_usageTracker.GetSummary(false));
                    Log(_usageTracker.GetSummary(true));
                }

                if (_responseCache != null)
                {
                    Log($"Cache stats - Hit rate: {_responseCache.HitRate:F1}%, " +
                        $"Hits: {_responseCache.CacheHits}, Misses: {_responseCache.CacheMisses}");
                }

                // 释放资源
                _configWatcher?.Dispose();
                _webPanel?.Dispose();
                _webhookNotifier?.Dispose();
                _systemLoad?.Dispose();
                _aiClient?.Dispose();
                _fileLogger?.Dispose();
                _cts?.Dispose();

                _aiClient = null;
                _cts = null;
                _controlSensors.Clear();
                _maxTempSensor = null;
                _aiStatusSensor = null;
                _tempCollector?.Close();
                _tempCollector?.Clear();
                _queryStopwatch?.Stop();
                _initialized = false;

                Log("AI Fan Control plugin shut down successfully.");
            }
            catch (Exception ex)
            {
                Log($"Error during shutdown: {ex.Message}");
            }
        }

        /// <summary>
        /// 记录日志到 FanControl。
        /// </summary>
        private void Log(string message)
        {
            _logger.Log($"[AI Fan Control] {message}");
            AddToLogBuffer(message);
        }

        /// <summary>
        /// 记录日志到 FanControl 和独立日志文件。
        /// </summary>
        private void LogFull(string message)
        {
            _logger.Log($"[AI Fan Control] {message}");
            _fileLogger?.Info(message);
            AddToLogBuffer(message);
        }

        /// <summary>
        /// 添加日志到缓冲区（供 SettingsForm 读取）。
        /// </summary>
        private void AddToLogBuffer(string message)
        {
            lock (_logLock)
            {
                _logBuffer.Add($"[{DateTime.Now:HH:mm:ss}] {message}");
                while (_logBuffer.Count > MAX_LOG_BUFFER)
                    _logBuffer.RemoveAt(0);
            }
        }

        public void Dispose()
        {
            if (!_disposed)
            {
                Close();
                _disposed = true;
            }
        }
    }
}
