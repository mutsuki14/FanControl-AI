using Newtonsoft.Json;
using System;
using System.IO;
using System.Text;

namespace FanControl.AIPlugin
{
    /// <summary>
    /// 管理 AI 插件的配置文件读写。
    /// 支持配置热重载。
    /// </summary>
    public class ConfigManager
    {
        private const string CONFIG_FILE_NAME = "FanControl.AIPlugin.json";
        private readonly string _configPath;
        private readonly Action<string>? _logAction;

        public AIConfig Config { get; private set; }

        /// <summary>配置文件变更事件。</summary>
        public event Action? OnConfigReloaded;

        public ConfigManager(Action<string>? logAction = null)
        {
            _logAction = logAction;

            var baseDir = AppDomain.CurrentDomain.BaseDirectory;
            var configDir = Path.Combine(baseDir, "Configurations");

            if (!Directory.Exists(configDir))
                configDir = baseDir;

            _configPath = Path.Combine(configDir, CONFIG_FILE_NAME);
            Config = new AIConfig();
        }

        /// <summary>
        /// 加载配置文件。如果文件不存在，则创建默认配置文件。
        /// </summary>
        public AIConfig Load()
        {
            try
            {
                if (File.Exists(_configPath))
                {
                    var json = File.ReadAllText(_configPath);
                    var config = JsonConvert.DeserializeObject<AIConfig>(json);

                    if (config != null)
                    {
                        Config = config;
                        Config.ApplyPresetIfNeeded();
                        _logAction?.Invoke($"Config loaded: {_configPath}");
                        return Config;
                    }
                }

                _logAction?.Invoke($"Config not found, creating default: {_configPath}");
                Config = new AIConfig();
                SaveWithComments();
            }
            catch (Exception ex)
            {
                _logAction?.Invoke($"Failed to load config: {ex.Message}");
                Config = new AIConfig();
            }

            return Config;
        }

        /// <summary>
        /// 重新加载配置（用于热重载）。
        /// </summary>
        public AIConfig Reload()
        {
            var newConfig = Load();
            OnConfigReloaded?.Invoke();
            return newConfig;
        }

        /// <summary>
        /// 保存当前配置到文件。
        /// </summary>
        public void Save()
        {
            try
            {
                var dir = Path.GetDirectoryName(_configPath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);

                var json = JsonConvert.SerializeObject(Config, Formatting.Indented);
                File.WriteAllText(_configPath, json, Encoding.UTF8);
                _logAction?.Invoke($"Config saved: {_configPath}");
            }
            catch (Exception ex)
            {
                _logAction?.Invoke($"Failed to save config: {ex.Message}");
            }
        }

        /// <summary>
        /// 保存配置并更新配置对象。
        /// </summary>
        public void SaveConfig(AIConfig newConfig)
        {
            Config = newConfig;
            Config.ApplyPresetIfNeeded();
            Save();
            OnConfigReloaded?.Invoke();
        }

        /// <summary>
        /// 保存带有说明字段的默认配置文件。
        /// </summary>
        private void SaveWithComments()
        {
            try
            {
                var dir = Path.GetDirectoryName(_configPath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);

                var configWithHelp = new
                {
                    _说明 = "FanControl AI 插件配置文件。详细文档请参阅 README.md",
                    _预设列表 = "可用预设: openai, deepseek, qwen, zhipu, moonshot, ollama, lmstudio, siliconflow, groq",

                    // 基础配置
                    Config.Preset,
                    Config.ApiEndpoint,
                    Config.ApiKey,
                    Config.ModelName,
                    Config.QueryIntervalSeconds,
                    Config.RequestTimeoutSeconds,
                    Config.SystemPrompt,
                    Config.FallbackSpeedPercent,
                    Config.Enabled,
                    Config.EnableDebugLog,
                    Config.TemperatureSensorIds,
                    Config.MaxSpeedChangePerUpdate,
                    Config.FanChannels,
                    Config.MaxRetries,
                    Config.RetryBaseDelaySeconds,

                    // 场景模式
                    Config.DefaultScene,
                    Config.CustomScenes,

                    // 安全保护
                    Config.EmergencyCriticalTemp,
                    Config.EmergencyRecoveryTemp,
                    Config.EmergencyFanSpeed,
                    Config.EmergencyMinDuration,

                    // 多语言
                    Config.Language,

                    // 缓存
                    Config.EnableCache,
                    Config.CacheTemperatureThreshold,
                    Config.CacheMaxAgeSeconds,

                    // 风扇映射
                    Config.FanMappings,

                    // 负载感知
                    Config.EnableSystemLoad,

                    // 学习模式
                    Config.EnableLearning,
                    Config.LearningMinRecords,
                    Config.LearningConfidenceThreshold,

                    // 定时任务
                    Config.ScheduleRules,

                    // Webhook
                    Config.WebhookEnabled,
                    Config.WebhookUrl,
                    Config.WebhookType,
                    Config.WebhookMinInterval,

                    // Web 面板
                    Config.EnableWebPanel,
                    Config.WebPanelPort,

                    // 日志
                    Config.EnableFileLog,
                    Config.LogLevel,
                    Config.LogMaxSizeMB,
                    Config.LogMaxFiles,

                    // 用量统计
                    Config.InputPricePer1KTokens,
                    Config.OutputPricePer1KTokens,

                    // 曲线导出
                    Config.CurveExportDirectory,

                    // 曲线优化
                    Config.OptimizerMinSpeed,
                    Config.OptimizerMaxSpeed,
                    Config.OptimizerSpeedStep,
                    Config.OptimizerStabilizationTime,
                    Config.OptimizerMeasurementTime,
                    Config.OptimizerMaxTempRise,

                    // 设置窗口
                    Config.EnableSettingsForm
                };

                var json = JsonConvert.SerializeObject(configWithHelp, Formatting.Indented);
                File.WriteAllText(_configPath, json, Encoding.UTF8);
                _logAction?.Invoke($"Default config created: {_configPath}");
            }
            catch (Exception ex)
            {
                _logAction?.Invoke($"Failed to create default config: {ex.Message}");
                Save();
            }
        }

        /// <summary>
        /// 获取配置文件路径。
        /// </summary>
        public string GetConfigPath() => _configPath;
    }
}
