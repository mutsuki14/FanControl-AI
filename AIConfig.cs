using Newtonsoft.Json;
using System.Collections.Generic;

namespace FanControl.AIPlugin
{
    /// <summary>
    /// AI 大模型配置，用户可在 JSON 配置文件中自定义。
    /// </summary>
    public class AIConfig
    {
        /// <summary>
        /// 模型预设名称。设置后将自动填充 apiEndpoint 和 modelName。
        /// 可选值: "openai", "deepseek", "qwen", "zhipu", "moonshot",
        ///          "ollama", "lmstudio", "siliconflow", "groq"
        /// 留空或设为 "custom" 则使用下方手动配置的值。
        /// </summary>
        [JsonProperty("preset")]
        public string Preset { get; set; } = "";

        /// <summary>
        /// AI 模型的 API 端点地址。
        /// 示例: "https://api.openai.com/v1"、"https://api.deepseek.com"
        /// </summary>
        [JsonProperty("apiEndpoint")]
        public string ApiEndpoint { get; set; } = "https://api.openai.com/v1";

        /// <summary>
        /// API 密钥 (API Key)。
        /// 本地部署的模型（如 Ollama、LM Studio）可留空。
        /// </summary>
        [JsonProperty("apiKey")]
        public string ApiKey { get; set; } = "your-api-key-here";

        /// <summary>
        /// 模型名称。
        /// 示例: "gpt-4o-mini"、"deepseek-chat"、"qwen-turbo"
        /// </summary>
        [JsonProperty("modelName")]
        public string ModelName { get; set; } = "gpt-4o-mini";

        /// <summary>
        /// AI 查询间隔（秒）。为避免频繁调用 API 产生高额费用，
        /// 默认每 30 秒向 AI 请求一次风扇策略。
        /// </summary>
        [JsonProperty("queryIntervalSeconds")]
        public int QueryIntervalSeconds { get; set; } = 30;

        /// <summary>
        /// AI 请求超时时间（秒）。
        /// </summary>
        [JsonProperty("requestTimeoutSeconds")]
        public int RequestTimeoutSeconds { get; set; } = 15;

        /// <summary>
        /// 系统提示词，指导 AI 如何分析温度并给出风扇转速建议。
        /// 用户可自定义以适配不同的使用场景。
        /// </summary>
        [JsonProperty("systemPrompt")]
        public string SystemPrompt { get; set; } = @"你是一个专业的电脑散热管理 AI 助手。你的任务是根据当前的传感器温度数据，为每个风扇控制器推荐合适的风扇转速百分比（0-100）。

请遵循以下原则：
1. 温度低于 40°C 时，风扇应保持低速（20-30%）以降低噪音。
2. 温度在 40-60°C 时，风扇应适度运转（30-50%）。
3. 温度在 60-75°C 时，风扇应较高速运转（50-75%）。
4. 温度在 75-85°C 时，风扇应高速运转（75-90%）。
5. 温度超过 85°C 时，风扇应全速运转（90-100%）以保护硬件。
6. 考虑温度变化趋势（_trend 后缀的值），正值表示温度正在上升，负值表示正在下降。如果温度快速上升，应提前增加风扇转速。
7. CPU 风扇主要参考 CPU 温度，GPU 风扇主要参考 GPU 温度，机箱风扇参考整体温度。

你必须严格按照以下 JSON 格式返回结果，不要包含任何其他文字：
{""fans"": {""<fan_id>"": <speed_percentage>}}

其中 fan_id 是风扇控制器的标识符，speed_percentage 是 0 到 100 之间的整数。";

        /// <summary>
        /// 当 AI 不可用时使用的后备风扇转速百分比。
        /// </summary>
        [JsonProperty("fallbackSpeedPercent")]
        public int FallbackSpeedPercent { get; set; } = 50;

        /// <summary>
        /// 是否启用插件。设为 false 可临时禁用 AI 控制。
        /// </summary>
        [JsonProperty("enabled")]
        public bool Enabled { get; set; } = true;

        /// <summary>
        /// 是否在日志中记录 AI 的完整请求和响应（用于调试）。
        /// </summary>
        [JsonProperty("enableDebugLog")]
        public bool EnableDebugLog { get; set; } = false;

        /// <summary>
        /// 温度传感器 ID 白名单。留空则使用所有可用温度传感器。
        /// </summary>
        [JsonProperty("temperatureSensorIds")]
        public List<string> TemperatureSensorIds { get; set; } = new List<string>();

        /// <summary>
        /// AI 返回结果中风扇速度的最大变化幅度（每次更新）。
        /// 用于平滑风扇转速变化，避免突然加速或减速。0 表示不限制。
        /// </summary>
        [JsonProperty("maxSpeedChangePerUpdate")]
        public int MaxSpeedChangePerUpdate { get; set; } = 10;

        /// <summary>
        /// 自定义风扇控制通道列表。
        /// 留空则使用默认的 4 个通道（CPU、GPU、机箱1、机箱2）。
        /// </summary>
        [JsonProperty("fanChannels")]
        public List<FanChannelConfig> FanChannels { get; set; } = new List<FanChannelConfig>();

        /// <summary>
        /// AI 请求失败时的最大重试次数。
        /// </summary>
        [JsonProperty("maxRetries")]
        public int MaxRetries { get; set; } = 2;

        /// <summary>
        /// 重试的基础等待时间（秒）。实际等待时间会按指数退避增长。
        /// </summary>
        [JsonProperty("retryBaseDelaySeconds")]
        public int RetryBaseDelaySeconds { get; set; } = 3;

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
        /// <summary>
        /// 风扇通道唯一标识符。用于 AI 返回结果中的匹配。
        /// </summary>
        [JsonProperty("id")]
        public string Id { get; set; } = "";

        /// <summary>
        /// 风扇通道显示名称。显示在 FanControl 界面中。
        /// </summary>
        [JsonProperty("name")]
        public string Name { get; set; } = "";
    }
}
