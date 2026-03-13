using Newtonsoft.Json;
using System;
using System.IO;
using System.Text;

namespace FanControl.AIPlugin
{
    /// <summary>
    /// 管理 AI 插件的配置文件读写。
    /// 配置文件位于 FanControl 的 Configurations 目录下。
    /// </summary>
    public class ConfigManager
    {
        private const string CONFIG_FILE_NAME = "FanControl.AIPlugin.json";
        private readonly string _configPath;
        private readonly Action<string>? _logAction;

        public AIConfig Config { get; private set; }

        public ConfigManager(Action<string>? logAction = null)
        {
            _logAction = logAction;

            // FanControl 的配置目录通常与可执行文件同级的 Configurations 文件夹
            var baseDir = AppDomain.CurrentDomain.BaseDirectory;
            var configDir = Path.Combine(baseDir, "Configurations");

            if (!Directory.Exists(configDir))
            {
                configDir = baseDir;
            }

            _configPath = Path.Combine(configDir, CONFIG_FILE_NAME);
            Config = new AIConfig();
        }

        /// <summary>
        /// 加载配置文件。如果文件不存在，则创建带有详细注释的默认配置文件。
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
                        // 如果设置了预设，应用预设配置
                        Config.ApplyPresetIfNeeded();
                        _logAction?.Invoke($"[AIPlugin] 配置文件已加载: {_configPath}");
                        return Config;
                    }
                }

                // 配置文件不存在或解析失败，创建默认配置
                _logAction?.Invoke($"[AIPlugin] 配置文件未找到，正在创建默认配置: {_configPath}");
                Config = new AIConfig();
                SaveWithComments();
            }
            catch (Exception ex)
            {
                _logAction?.Invoke($"[AIPlugin] 加载配置文件失败: {ex.Message}");
                Config = new AIConfig();
            }

            return Config;
        }

        /// <summary>
        /// 将当前配置保存到文件。
        /// </summary>
        public void Save()
        {
            try
            {
                var dir = Path.GetDirectoryName(_configPath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                var json = JsonConvert.SerializeObject(Config, Formatting.Indented);
                File.WriteAllText(_configPath, json, Encoding.UTF8);
                _logAction?.Invoke($"[AIPlugin] 配置文件已保存: {_configPath}");
            }
            catch (Exception ex)
            {
                _logAction?.Invoke($"[AIPlugin] 保存配置文件失败: {ex.Message}");
            }
        }

        /// <summary>
        /// 保存配置文件，并在文件头部添加使用说明注释。
        /// JSON 不支持注释，因此通过在配置中添加 _comment 字段来实现。
        /// </summary>
        private void SaveWithComments()
        {
            try
            {
                var dir = Path.GetDirectoryName(_configPath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                // 创建一个带有说明字段的配置对象
                var configWithHelp = new
                {
                    _说明 = "FanControl AI 插件配置文件。详细文档请参阅 README.md",
                    _预设列表 = "可用预设: openai, deepseek, qwen, zhipu, moonshot, ollama, lmstudio, siliconflow, groq",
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
                    Config.RetryBaseDelaySeconds
                };

                var json = JsonConvert.SerializeObject(configWithHelp, Formatting.Indented);
                File.WriteAllText(_configPath, json, Encoding.UTF8);
                _logAction?.Invoke($"[AIPlugin] 默认配置文件已创建: {_configPath}");
            }
            catch (Exception ex)
            {
                _logAction?.Invoke($"[AIPlugin] 创建默认配置文件失败: {ex.Message}");
                // 回退到普通保存
                Save();
            }
        }

        /// <summary>
        /// 获取配置文件路径。
        /// </summary>
        public string GetConfigPath() => _configPath;
    }
}
