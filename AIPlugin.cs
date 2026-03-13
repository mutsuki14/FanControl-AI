using FanControl.Plugins;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace FanControl.AIPlugin
{
    /// <summary>
    /// FanControl AI 插件主类。
    /// 实现 IPlugin2 接口，通过 AI 大模型智能控制风扇转速。
    /// 
    /// 功能特性：
    /// - 支持 OpenAI 兼容 API（OpenAI、DeepSeek、通义千问、Ollama 等）
    /// - 内置多种模型预设，快速切换不同 AI 服务
    /// - 用户可自定义模型名称、API Key 和端点地址
    /// - 支持自定义风扇控制通道
    /// - 智能温度分析与风扇转速推荐（含趋势分析）
    /// - 平滑过渡，避免风扇转速突变
    /// - 指数退避重试机制
    /// - 后备策略，AI 不可用时自动切换
    /// - 可配置的查询间隔，控制 API 调用频率
    /// </summary>
    public class AIPlugin : IPlugin2, IDisposable
    {
        private readonly IPluginLogger _logger;
        private readonly IPluginDialog _dialog;

        private ConfigManager? _configManager;
        private AIClient? _aiClient;
        private TemperatureCollector? _tempCollector;

        private readonly List<AIControlSensor> _controlSensors;
        private AITemperatureSensor? _maxTempSensor;
        private AITemperatureSensor? _aiStatusSensor;

        private Stopwatch? _queryStopwatch;
        private CancellationTokenSource? _cts;
        private Task? _currentAITask;
        private bool _disposed;
        private bool _initialized;
        private int _consecutiveFailures;
        private const int MAX_CONSECUTIVE_FAILURES = 5;

        // 默认风扇通道（当用户未自定义时使用）
        private static readonly (string Id, string Name)[] DefaultFanChannels = new[]
        {
            ("ai_fan_cpu", "AI - CPU Fan"),
            ("ai_fan_gpu", "AI - GPU Fan"),
            ("ai_fan_case1", "AI - Case Fan 1"),
            ("ai_fan_case2", "AI - Case Fan 2")
        };

        /// <summary>
        /// 插件名称，显示在 FanControl 界面中。
        /// </summary>
        public string Name => "AI Fan Control";

        /// <summary>
        /// 构造函数。FanControl 通过反射创建插件实例时，
        /// 会自动注入 IPluginLogger 和 IPluginDialog。
        /// </summary>
        public AIPlugin(IPluginLogger logger, IPluginDialog dialog)
        {
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
            _dialog = dialog ?? throw new ArgumentNullException(nameof(dialog));
            _controlSensors = new List<AIControlSensor>();
        }

        /// <summary>
        /// 插件初始化。加载配置文件，创建 AI 客户端。
        /// </summary>
        public void Initialize()
        {
            try
            {
                Log("Initializing AI Fan Control plugin...");

                // 加载配置
                _configManager = new ConfigManager(Log);
                var config = _configManager.Load();

                if (!config.Enabled)
                {
                    Log("AI plugin is disabled in configuration.");
                    return;
                }

                // 检查是否使用了预设
                if (!string.IsNullOrWhiteSpace(config.Preset) &&
                    config.Preset.ToLowerInvariant() != "custom")
                {
                    var preset = ModelPresets.GetPreset(config.Preset);
                    if (preset != null)
                    {
                        Log($"Using model preset: {preset.Name} ({preset.Description})");
                    }
                    else
                    {
                        Log($"Warning: Unknown preset '{config.Preset}', using manual configuration.");
                    }
                }

                // 验证配置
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
                        $"Please configure your AI model information.\n" +
                        $"Config file location:\n{configPath}\n\n" +
                        $"Required settings:\n" +
                        $"- preset: Quick setup (e.g. \"deepseek\", \"openai\", \"ollama\")\n" +
                        $"  OR manually set:\n" +
                        $"- apiEndpoint: AI model API endpoint URL\n" +
                        $"- apiKey: Your API key\n" +
                        $"- modelName: Model name\n\n" +
                        $"Available presets: openai, deepseek, qwen, zhipu,\n" +
                        $"  moonshot, ollama, lmstudio, siliconflow, groq\n\n" +
                        $"Restart FanControl after configuration.");
                }

                // 创建 AI 客户端
                _aiClient = new AIClient(config, Log);

                // 创建温度收集器
                _tempCollector = new TemperatureCollector(Log);

                // 初始化计时器
                _queryStopwatch = Stopwatch.StartNew();
                _cts = new CancellationTokenSource();
                _consecutiveFailures = 0;
                _initialized = true;

                Log($"AI Fan Control plugin initialized successfully.");
                Log($"  Model: {config.ModelName}");
                Log($"  Endpoint: {config.ApiEndpoint}");
                Log($"  Query interval: {config.QueryIntervalSeconds}s");
                Log($"  Max retries: {config.MaxRetries}");
                Log($"  Fallback speed: {config.FallbackSpeedPercent}%");
            }
            catch (Exception ex)
            {
                Log($"Initialization failed: {ex.Message}");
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

                // 确定风扇通道：优先使用用户自定义，否则使用默认
                var channels = new List<(string Id, string Name)>();

                if (config.FanChannels != null && config.FanChannels.Count > 0)
                {
                    foreach (var ch in config.FanChannels)
                    {
                        if (!string.IsNullOrWhiteSpace(ch.Id) && !string.IsNullOrWhiteSpace(ch.Name))
                        {
                            channels.Add((ch.Id, ch.Name));
                        }
                    }
                    Log($"Using {channels.Count} custom fan channel(s) from configuration.");
                }

                if (channels.Count == 0)
                {
                    channels.AddRange(DefaultFanChannels);
                    Log($"Using {channels.Count} default fan channel(s).");
                }

                // 创建 AI 控制传感器
                foreach (var (id, name) in channels)
                {
                    var sensor = new AIControlSensor(
                        id, name,
                        config.FallbackSpeedPercent,
                        config.MaxSpeedChangePerUpdate);
                    _controlSensors.Add(sensor);
                    container.ControlSensors.Add(sensor);
                }

                // 创建 AI 状态虚拟温度传感器
                _maxTempSensor = new AITemperatureSensor(
                    "ai_max_temp", "AI - Max Temperature");
                container.TempSensors.Add(_maxTempSensor);

                _aiStatusSensor = new AITemperatureSensor(
                    "ai_status", "AI - Recommended Speed");
                container.TempSensors.Add(_aiStatusSensor);

                Log($"Registered {_controlSensors.Count} AI fan control channel(s) and 2 status sensor(s).");
            }
            catch (Exception ex)
            {
                Log($"Failed to load sensors: {ex.Message}");
            }
        }

        /// <summary>
        /// 每个更新周期（约 1Hz）调用。
        /// 按配置的间隔向 AI 发送查询请求。
        /// </summary>
        public void Update()
        {
            if (!_initialized || _configManager?.Config == null) return;
            if (!_configManager.Config.Enabled) return;

            try
            {
                var config = _configManager.Config;

                // 更新温度数据
                _tempCollector?.UpdateFromSensorFiles();

                // 更新状态传感器
                if (_tempCollector != null && _maxTempSensor != null)
                {
                    _maxTempSensor.Value = _tempCollector.MaxTemperature;
                }

                // 更新所有控制传感器的平滑过渡
                foreach (var sensor in _controlSensors)
                {
                    sensor.Update();
                }

                // 检查是否到达查询间隔
                if (_queryStopwatch != null &&
                    _queryStopwatch.Elapsed.TotalSeconds >= config.QueryIntervalSeconds)
                {
                    _queryStopwatch.Restart();

                    // 如果上一次 AI 请求尚未完成，跳过本次
                    if (_currentAITask != null && !_currentAITask.IsCompleted)
                    {
                        Log("Previous AI request still pending, skipping this cycle.");
                        return;
                    }

                    // 异步发送 AI 查询（fire-and-forget，但捕获异常）
                    _currentAITask = Task.Run(() => QueryAIAsync(), _cts?.Token ?? CancellationToken.None);
                }
            }
            catch (Exception ex)
            {
                Log($"Update cycle error: {ex.Message}");
            }
        }

        /// <summary>
        /// 异步查询 AI 获取风扇转速建议。
        /// </summary>
        private async Task QueryAIAsync()
        {
            if (_aiClient == null || _tempCollector == null || _cts == null) return;

            try
            {
                var config = _configManager!.Config;

                // 收集温度数据（包含趋势信息）
                var temperatures = _tempCollector.GetTemperaturesWithTrends();

                // 如果没有温度数据，使用后备策略
                if (temperatures.Count == 0)
                {
                    Log("No temperature sensor data detected, using fallback speed.");
                    ApplyFallbackSpeeds();
                    return;
                }

                // 过滤温度传感器（如果配置了白名单）
                if (config.TemperatureSensorIds != null && config.TemperatureSensorIds.Count > 0)
                {
                    temperatures = temperatures
                        .Where(kvp => config.TemperatureSensorIds.Contains(kvp.Key) ||
                                      kvp.Key.EndsWith("_trend"))
                        .ToDictionary(kvp => kvp.Key, kvp => kvp.Value);
                }

                // 获取风扇 ID 列表
                var fanIds = _controlSensors.Select(s => s.Id).ToList();

                // 调用 AI（内置重试机制）
                var recommendations = await _aiClient.GetFanSpeedRecommendationAsync(
                    temperatures, fanIds, _cts.Token);

                // 应用 AI 推荐的转速
                ApplyRecommendations(recommendations);

                _consecutiveFailures = 0;
            }
            catch (OperationCanceledException)
            {
                // 取消操作，正常退出
            }
            catch (Exception ex)
            {
                _consecutiveFailures++;
                Log($"AI query failed ({_consecutiveFailures}/{MAX_CONSECUTIVE_FAILURES}): {ex.Message}");

                if (_consecutiveFailures >= MAX_CONSECUTIVE_FAILURES)
                {
                    Log("Too many consecutive failures, switching to fallback mode.");
                    ApplyFallbackSpeeds();
                    // 重置计数器，之后会继续尝试
                    _consecutiveFailures = 0;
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
                {
                    sensor.SetAIRecommendedSpeed(speed);
                }
            }

            // 更新 AI 状态传感器（显示平均推荐转速）
            if (_aiStatusSensor != null && recommendations.Count > 0)
            {
                _aiStatusSensor.Value = (float)recommendations.Values.Average();
            }
        }

        /// <summary>
        /// 应用后备转速。
        /// </summary>
        private void ApplyFallbackSpeeds()
        {
            var fallback = _configManager?.Config?.FallbackSpeedPercent ?? 50;
            foreach (var sensor in _controlSensors)
            {
                sensor.SetAIRecommendedSpeed(fallback);
            }

            if (_aiStatusSensor != null)
            {
                _aiStatusSensor.Value = fallback;
            }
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

                // 等待当前 AI 任务完成
                if (_currentAITask != null && !_currentAITask.IsCompleted)
                {
                    try
                    {
                        _currentAITask.Wait(TimeSpan.FromSeconds(5));
                    }
                    catch
                    {
                        // 忽略等待超时
                    }
                }

                _aiClient?.Dispose();
                _aiClient = null;

                _cts?.Dispose();
                _cts = null;

                _controlSensors.Clear();
                _maxTempSensor = null;
                _aiStatusSensor = null;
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
        /// 记录日志。
        /// </summary>
        private void Log(string message)
        {
            _logger.Log($"[AI Fan Control] {message}");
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
