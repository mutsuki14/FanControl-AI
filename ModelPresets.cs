using System.Collections.Generic;

namespace FanControl.AIPlugin
{
    /// <summary>
    /// 常见 AI 大模型的预设配置。
    /// 用户可以在配置文件中通过 "preset" 字段快速选择预设，
    /// 也可以手动填写 apiEndpoint / apiKey / modelName 进行自定义。
    /// </summary>
    public static class ModelPresets
    {
        /// <summary>
        /// 所有可用的模型预设。
        /// </summary>
        public static readonly Dictionary<string, ModelPresetInfo> All = new Dictionary<string, ModelPresetInfo>
        {
            ["openai"] = new ModelPresetInfo
            {
                Name = "OpenAI",
                ApiEndpoint = "https://api.openai.com/v1",
                DefaultModel = "gpt-4o-mini",
                Description = "OpenAI 官方 API，支持 GPT-4o、GPT-4o-mini 等模型",
                AvailableModels = new[] { "gpt-4o", "gpt-4o-mini", "gpt-4-turbo", "gpt-3.5-turbo" }
            },

            ["deepseek"] = new ModelPresetInfo
            {
                Name = "DeepSeek",
                ApiEndpoint = "https://api.deepseek.com",
                DefaultModel = "deepseek-chat",
                Description = "DeepSeek 官方 API，性价比极高的国产大模型",
                AvailableModels = new[] { "deepseek-chat", "deepseek-reasoner" }
            },

            ["qwen"] = new ModelPresetInfo
            {
                Name = "通义千问 (Qwen)",
                ApiEndpoint = "https://dashscope.aliyuncs.com/compatible-mode/v1",
                DefaultModel = "qwen-turbo",
                Description = "阿里云通义千问，通过 DashScope 兼容 OpenAI 格式",
                AvailableModels = new[] { "qwen-turbo", "qwen-plus", "qwen-max", "qwen-long" }
            },

            ["zhipu"] = new ModelPresetInfo
            {
                Name = "智谱 AI (GLM)",
                ApiEndpoint = "https://open.bigmodel.cn/api/paas/v4",
                DefaultModel = "glm-4-flash",
                Description = "智谱 AI 的 GLM 系列模型",
                AvailableModels = new[] { "glm-4", "glm-4-flash", "glm-4-air", "glm-4-long" }
            },

            ["moonshot"] = new ModelPresetInfo
            {
                Name = "Moonshot (Kimi)",
                ApiEndpoint = "https://api.moonshot.cn/v1",
                DefaultModel = "moonshot-v1-8k",
                Description = "月之暗面 Kimi 大模型",
                AvailableModels = new[] { "moonshot-v1-8k", "moonshot-v1-32k", "moonshot-v1-128k" }
            },

            ["ollama"] = new ModelPresetInfo
            {
                Name = "Ollama (本地部署)",
                ApiEndpoint = "http://localhost:11434/v1",
                DefaultModel = "llama3",
                Description = "Ollama 本地部署，无需 API Key，完全免费",
                AvailableModels = new[] { "llama3", "llama3.1", "qwen2", "gemma2", "mistral", "phi3" },
                RequiresApiKey = false
            },

            ["lmstudio"] = new ModelPresetInfo
            {
                Name = "LM Studio (本地部署)",
                ApiEndpoint = "http://localhost:1234/v1",
                DefaultModel = "local-model",
                Description = "LM Studio 本地部署，无需 API Key，完全免费",
                AvailableModels = new[] { "local-model" },
                RequiresApiKey = false
            },

            ["siliconflow"] = new ModelPresetInfo
            {
                Name = "SiliconFlow (硅基流动)",
                ApiEndpoint = "https://api.siliconflow.cn/v1",
                DefaultModel = "Qwen/Qwen2.5-7B-Instruct",
                Description = "硅基流动 API，提供多种开源模型的云端推理服务",
                AvailableModels = new[] { "Qwen/Qwen2.5-7B-Instruct", "deepseek-ai/DeepSeek-V2.5", "THUDM/glm-4-9b-chat" }
            },

            ["groq"] = new ModelPresetInfo
            {
                Name = "Groq",
                ApiEndpoint = "https://api.groq.com/openai/v1",
                DefaultModel = "llama-3.1-8b-instant",
                Description = "Groq 超高速推理 API，延迟极低",
                AvailableModels = new[] { "llama-3.1-8b-instant", "llama-3.1-70b-versatile", "mixtral-8x7b-32768" }
            }
        };

        /// <summary>
        /// 根据预设名称获取预设信息。
        /// </summary>
        public static ModelPresetInfo? GetPreset(string presetName)
        {
            if (string.IsNullOrWhiteSpace(presetName)) return null;

            return All.TryGetValue(presetName.ToLowerInvariant(), out var preset) ? preset : null;
        }

        /// <summary>
        /// 将预设应用到配置中（仅覆盖端点和模型名称，不覆盖 API Key）。
        /// </summary>
        public static void ApplyPreset(AIConfig config, string presetName)
        {
            var preset = GetPreset(presetName);
            if (preset == null) return;

            config.ApiEndpoint = preset.ApiEndpoint;
            config.ModelName = preset.DefaultModel;
        }
    }

    /// <summary>
    /// 模型预设信息。
    /// </summary>
    public class ModelPresetInfo
    {
        public string Name { get; set; } = "";
        public string ApiEndpoint { get; set; } = "";
        public string DefaultModel { get; set; } = "";
        public string Description { get; set; } = "";
        public string[] AvailableModels { get; set; } = System.Array.Empty<string>();
        public bool RequiresApiKey { get; set; } = true;
    }
}
