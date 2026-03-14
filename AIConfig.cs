using Newtonsoft.Json;
using System.Collections.Generic;

namespace FanControl.AIPlugin
{
    /// <summary>
    /// AI 大模型配置，用户可在 JSON 配置文件中自定义。
    /// </summary>
    public class AIConfig
    {
        // ========== 基础 AI 模型配置 ==========

        /// <summary>
        /// 模型预设名称。设置后将自动填充 apiEndpoint 和 modelName。
        /// 可选值: "openai", "deepseek", "qwen", "zhipu", "moonshot",
        ///          "ollama", "lmstudio", "siliconflow", "groq"
        /// 留空或设为 "custom" 则使用下方手动配置的值。
        /// </summary>
        [JsonProperty("preset")]
        public string Preset { get; set; } = "";

        /// <summary>AI 模型的 API 端点地址。</summary>
        [JsonProperty("apiEndpoint")]
        public string ApiEndpoint { get; set; } = "https://api.openai.com/v1";

        /// <summary>API 密钥。本地模型（Ollama、LM Studio）可留空。</summary>
        [JsonProperty("apiKey")]
        public string ApiKey { get; set; } = "your-api-key-here";

        /// <summary>模型名称。</summary>
        [JsonProperty("modelName")]
        public string ModelName { get; set; } = "gpt-4o-mini";

        /// <summary>AI 查询间隔（秒）。</summary>
        [JsonProperty("queryIntervalSeconds")]
        public int QueryIntervalSeconds { get; set; } = 30;

        /// <summary>AI 请求超时时间（秒）。</summary>
        [JsonProperty("requestTimeoutSeconds")]
        public int RequestTimeoutSeconds { get; set; } = 15;

        /// <summary>系统提示词（留空则使用多语言 Prompt 管理器自动生成）。</summary>
        [JsonProperty("systemPrompt")]
        public string SystemPrompt { get; set; } = "";

        /// <summary>当 AI 不可用时使用的后备风扇转速百分比。</summary>
        [JsonProperty("fallbackSpeedPercent")]
        public int FallbackSpeedPercent { get; set; } = 50;

        /// <summary>是否启用插件。</summary>
        [JsonProperty("enabled")]
        public bool Enabled { get; set; } = true;

        /// <summary>是否在日志中记录 AI 的完整请求和响应。</summary>
        [JsonProperty("enableDebugLog")]
        public bool EnableDebugLog { get; set; } = false;

        /// <summary>温度传感器 ID 白名单。留空则使用所有可用温度传感器。</summary>
        [JsonProperty("temperatureSensorIds")]
        public List<string> TemperatureSensorIds { get; set; } = new List<string>();

        /// <summary>风扇速度最大变化幅度（每次更新）。0 表示不限制。</summary>
        [JsonProperty("maxSpeedChangePerUpdate")]
        public int MaxSpeedChangePerUpdate { get; set; } = 10;

        /// <summary>自定义风扇控制通道列表。留空则使用默认 4 个通道。</summary>
        [JsonProperty("fanChannels")]
        public List<FanChannelConfig> FanChannels { get; set; } = new List<FanChannelConfig>();

        /// <summary>AI 请求失败时的最大重试次数。</summary>
        [JsonProperty("maxRetries")]
        public int MaxRetries { get; set; } = 2;

        /// <summary>重试的基础等待时间（秒）。</summary>
        [JsonProperty("retryBaseDelaySeconds")]
        public int RetryBaseDelaySeconds { get; set; } = 3;

        // ========== 场景模式 ==========

        /// <summary>默认场景名称（silent/balanced/performance/gaming/custom）。</summary>
        [JsonProperty("defaultScene")]
        public string DefaultScene { get; set; } = "balanced";

        /// <summary>自定义场景列表。</summary>
        [JsonProperty("customScenes")]
        public List<SceneProfile>? CustomScenes { get; set; }

        // ========== 紧急安全保护 ==========

        /// <summary>触发紧急模式的温度阈值（°C）。</summary>
        [JsonProperty("emergencyCriticalTemp")]
        public int EmergencyCriticalTemp { get; set; } = 95;

        /// <summary>退出紧急模式的温度阈值（°C）。</summary>
        [JsonProperty("emergencyRecoveryTemp")]
        public int EmergencyRecoveryTemp { get; set; } = 80;

        /// <summary>紧急模式下的强制风扇转速。</summary>
        [JsonProperty("emergencyFanSpeed")]
        public int EmergencyFanSpeed { get; set; } = 100;

        /// <summary>紧急模式最短持续时间（秒）。</summary>
        [JsonProperty("emergencyMinDuration")]
        public int EmergencyMinDuration { get; set; } = 30;

        // ========== 多语言 ==========

        /// <summary>Prompt 语言（zh/en/ja）。</summary>
        [JsonProperty("language")]
        public string Language { get; set; } = "zh";

        // ========== AI 响应缓存 ==========

        /// <summary>是否启用 AI 响应缓存。</summary>
        [JsonProperty("enableCache")]
        public bool EnableCache { get; set; } = true;

        /// <summary>缓存温度变化阈值（°C），低于此值时使用缓存。</summary>
        [JsonProperty("cacheTemperatureThreshold")]
        public float CacheTemperatureThreshold { get; set; } = 2.0f;

        /// <summary>缓存最大有效时间（秒）。</summary>
        [JsonProperty("cacheMaxAgeSeconds")]
        public int CacheMaxAgeSeconds { get; set; } = 120;

        // ========== 温度-风扇映射 ==========

        /// <summary>温度传感器与风扇的映射规则。</summary>
        [JsonProperty("fanMappings")]
        public List<FanMappingRule>? FanMappings { get; set; }

        // ========== 负载感知 ==========

        /// <summary>是否启用系统负载感知。</summary>
        [JsonProperty("enableSystemLoad")]
        public bool EnableSystemLoad { get; set; } = true;

        // ========== 学习模式 ==========

        /// <summary>是否启用学习模式。</summary>
        [JsonProperty("enableLearning")]
        public bool EnableLearning { get; set; } = true;

        /// <summary>学习模式最少需要的记录数。</summary>
        [JsonProperty("learningMinRecords")]
        public int LearningMinRecords { get; set; } = 50;

        /// <summary>学习置信度阈值（0-1）。</summary>
        [JsonProperty("learningConfidenceThreshold")]
        public float LearningConfidenceThreshold { get; set; } = 0.8f;

        // ========== 定时任务 ==========

        /// <summary>定时场景切换规则。</summary>
        [JsonProperty("scheduleRules")]
        public List<ScheduleRule>? ScheduleRules { get; set; }

        // ========== Webhook 通知 ==========

        /// <summary>是否启用 Webhook 通知。</summary>
        [JsonProperty("webhookEnabled")]
        public bool WebhookEnabled { get; set; } = false;

        /// <summary>Webhook URL。</summary>
        [JsonProperty("webhookUrl")]
        public string WebhookUrl { get; set; } = "";

        /// <summary>Webhook 类型（Generic/WeCom/DingTalk/Telegram/Discord/Slack）。</summary>
        [JsonProperty("webhookType")]
        public string WebhookType { get; set; } = "Generic";

        /// <summary>Webhook 最小通知间隔（秒）。</summary>
        [JsonProperty("webhookMinInterval")]
        public int WebhookMinInterval { get; set; } = 300;

        // ========== Web 配置面板 ==========

        /// <summary>是否启用 Web 配置面板。</summary>
        [JsonProperty("enableWebPanel")]
        public bool EnableWebPanel { get; set; } = false;

        /// <summary>Web 配置面板端口。</summary>
        [JsonProperty("webPanelPort")]
        public int WebPanelPort { get; set; } = 24680;

        // ========== 独立日志 ==========

        /// <summary>是否启用独立日志文件。</summary>
        [JsonProperty("enableFileLog")]
        public bool EnableFileLog { get; set; } = true;

        /// <summary>日志级别（Debug/Info/Warning/Error）。</summary>
        [JsonProperty("logLevel")]
        public string LogLevel { get; set; } = "Info";

        /// <summary>单个日志文件最大大小（MB）。</summary>
        [JsonProperty("logMaxSizeMB")]
        public int LogMaxSizeMB { get; set; } = 10;

        /// <summary>最大日志文件数量。</summary>
        [JsonProperty("logMaxFiles")]
        public int LogMaxFiles { get; set; } = 5;

        // ========== API 用量统计 ==========

        /// <summary>每千 Token 的输入价格（美元），用于费用估算。</summary>
        [JsonProperty("inputPricePer1KTokens")]
        public double InputPricePer1KTokens { get; set; } = 0.0;

        /// <summary>每千 Token 的输出价格（美元），用于费用估算。</summary>
        [JsonProperty("outputPricePer1KTokens")]
        public double OutputPricePer1KTokens { get; set; } = 0.0;

        // ========== 曲线导出 ==========

        /// <summary>曲线导出目录（留空使用默认目录）。</summary>
        [JsonProperty("curveExportDirectory")]
        public string CurveExportDirectory { get; set; } = "";

        // ========== 曲线优化 ==========

        /// <summary>曲线优化测试最低转速（%）。</summary>
        [JsonProperty("optimizerMinSpeed")]
        public int OptimizerMinSpeed { get; set; } = 20;

        /// <summary>曲线优化测试最高转速（%）。</summary>
        [JsonProperty("optimizerMaxSpeed")]
        public int OptimizerMaxSpeed { get; set; } = 100;

        /// <summary>曲线优化转速步进（%）。</summary>
        [JsonProperty("optimizerSpeedStep")]
        public int OptimizerSpeedStep { get; set; } = 5;

        /// <summary>曲线优化每步稳定等待时间（秒）。</summary>
        [JsonProperty("optimizerStabilizationTime")]
        public int OptimizerStabilizationTime { get; set; } = 30;

        /// <summary>曲线优化每步测量时间（秒）。</summary>
        [JsonProperty("optimizerMeasurementTime")]
        public int OptimizerMeasurementTime { get; set; } = 60;

        /// <summary>曲线优化最大允许温度上升（°C）。</summary>
        [JsonProperty("optimizerMaxTempRise")]
        public float OptimizerMaxTempRise { get; set; } = 5.0f;

        // ========== 设置窗口 ==========

        /// <summary>是否启用设置窗口（在 FanControl 中显示设置按钮）。</summary>
        [JsonProperty("enableSettingsForm")]
        public bool EnableSettingsForm { get; set; } = true;

        /// <summary>
        /// 应用预设配置（如果设置了 preset 字段）。
        /// </summary>
        public void ApplyPresetIfNeeded()
        {
            if (!string.IsNullOrWhiteSpace(Preset) &&
                Preset.ToLowerInvariant() != "custom")
            {
                ModelPresets.ApplyPreset(this, Preset);
            }
        }
    }

    /// <summary>
    /// 风扇通道配置。
    /// </summary>
    public class FanChannelConfig
    {
        /// <summary>风扇通道唯一标识符。</summary>
        [JsonProperty("id")]
        public string Id { get; set; } = "";

        /// <summary>风扇通道显示名称。</summary>
        [JsonProperty("name")]
        public string Name { get; set; } = "";
    }
}
