# FanControl.AIPlugin

一个为 [FanControl](https://github.com/Rem0o/FanControl.Releases) 开发的 **AI 智能风扇控制插件**。通过接入大语言模型（LLM），让 AI 根据您电脑的实时温度数据，智能推荐并控制风扇转速。

## 功能特点

- **AI 智能控制**：将温度数据发送给大模型，由 AI 决定最佳散热策略
- **广泛兼容**：支持任何兼容 OpenAI API 格式的大模型
- **多模型预设**：内置 OpenAI、DeepSeek、通义千问、智谱、Moonshot、Ollama 等预设，一键配置
- **本地模型支持**：支持 Ollama、LM Studio 等本地部署方案，无需 API Key，完全免费
- **高度自定义**：可完全自定义系统提示词（System Prompt），打造专属散热逻辑
- **自定义风扇通道**：可配置任意数量的风扇控制通道
- **温度趋势分析**：自动检测温度变化趋势，提前调整风扇转速
- **平滑过渡**：内置转速平滑变化机制，避免风扇忽快忽慢
- **指数退避重试**：API 请求失败时自动重试，间隔逐步增大
- **安全后备**：当 AI 不可用时，自动切换到安全的后备转速

## 支持的 AI 模型

| 预设名称 | 服务商 | 推荐模型 | 是否需要 API Key |
|----------|--------|----------|:----------------:|
| `openai` | OpenAI | gpt-4o-mini | 是 |
| `deepseek` | DeepSeek | deepseek-chat | 是 |
| `qwen` | 阿里云通义千问 | qwen-turbo | 是 |
| `zhipu` | 智谱 AI | glm-4-flash | 是 |
| `moonshot` | 月之暗面 Kimi | moonshot-v1-8k | 是 |
| `siliconflow` | 硅基流动 | Qwen/Qwen2.5-7B-Instruct | 是 |
| `groq` | Groq | llama-3.1-8b-instant | 是 |
| `ollama` | Ollama (本地) | llama3 | **否** |
| `lmstudio` | LM Studio (本地) | local-model | **否** |

您也可以不使用预设，手动填写任何兼容 OpenAI API 格式的端点地址。

## 安装说明

1. 从 [Releases](../../releases) 页面下载最新版本的压缩包。
2. 将 `FanControl.AIPlugin.dll` 和 `Newtonsoft.Json.dll` 放入 FanControl 安装目录下的 `Plugins` 文件夹中。
3. **重要**：右键点击 `FanControl.AIPlugin.dll`，选择"属性"，如果底部有"解除锁定"复选框，请勾选并点击确定。
4. 启动 FanControl。

## 配置指南

### 快速配置（使用预设）

首次启动后，在 FanControl 的 `Configurations` 目录下会自动生成 `FanControl.AIPlugin.json`。

**最简配置示例（以 DeepSeek 为例）：**

```json
{
  "preset": "deepseek",
  "apiKey": "sk-your-deepseek-api-key",
  "enabled": true
}
```

**使用本地 Ollama（完全免费，无需 API Key）：**

```json
{
  "preset": "ollama",
  "modelName": "llama3",
  "enabled": true
}
```

### 完整配置

```json
{
  "preset": "",
  "apiEndpoint": "https://api.openai.com/v1",
  "apiKey": "sk-your-api-key",
  "modelName": "gpt-4o-mini",
  "queryIntervalSeconds": 30,
  "requestTimeoutSeconds": 15,
  "maxRetries": 2,
  "retryBaseDelaySeconds": 3,
  "systemPrompt": "你是一个专业的电脑散热管理 AI 助手...",
  "fallbackSpeedPercent": 50,
  "enabled": true,
  "enableDebugLog": false,
  "temperatureSensorIds": [],
  "maxSpeedChangePerUpdate": 10,
  "fanChannels": []
}
```

### 配置项说明

| 配置项 | 类型 | 默认值 | 说明 |
|--------|------|--------|------|
| `preset` | string | `""` | 模型预设名称，设置后自动填充端点和模型名 |
| `apiEndpoint` | string | `https://api.openai.com/v1` | API 基础地址 |
| `apiKey` | string | - | API 密钥 |
| `modelName` | string | `gpt-4o-mini` | 模型名称 |
| `queryIntervalSeconds` | int | `30` | AI 查询间隔（秒），建议不低于 15 秒 |
| `requestTimeoutSeconds` | int | `15` | 请求超时时间（秒） |
| `maxRetries` | int | `2` | 请求失败时的最大重试次数 |
| `retryBaseDelaySeconds` | int | `3` | 重试基础等待时间，按指数退避增长 |
| `systemPrompt` | string | (内置) | 系统提示词，指导 AI 如何控制风扇 |
| `fallbackSpeedPercent` | int | `50` | AI 不可用时的后备风扇转速 |
| `enabled` | bool | `true` | 是否启用插件 |
| `enableDebugLog` | bool | `false` | 是否记录详细的 AI 请求/响应日志 |
| `temperatureSensorIds` | array | `[]` | 温度传感器白名单，留空则使用全部 |
| `maxSpeedChangePerUpdate` | int | `10` | 每次更新的最大转速变化量 |
| `fanChannels` | array | `[]` | 自定义风扇通道，留空则使用默认 4 通道 |

### 自定义风扇通道

默认提供 4 个控制通道（CPU、GPU、机箱 1、机箱 2）。如需自定义：

```json
{
  "fanChannels": [
    { "id": "cpu_fan", "name": "CPU Fan" },
    { "id": "gpu_fan", "name": "GPU Fan" },
    { "id": "top_fan_1", "name": "Top Exhaust 1" },
    { "id": "top_fan_2", "name": "Top Exhaust 2" },
    { "id": "front_fan_1", "name": "Front Intake 1" },
    { "id": "front_fan_2", "name": "Front Intake 2" },
    { "id": "rear_fan", "name": "Rear Exhaust" }
  ]
}
```

**修改配置后，请重启 FanControl 使其生效。**

## 在 FanControl 中使用

1. 在 FanControl 的 **Controls** 面板中，您会看到新增了以 "AI -" 开头的控制卡片。
2. 将这些 AI 控制卡片与您实际的物理风扇进行配对。
3. 在 **Sensors** 面板中，可以看到：
   - **AI - Max Temperature**：当前检测到的最高温度
   - **AI - Recommended Speed**：AI 推荐的平均转速

## 工作原理

```
温度传感器数据 → 温度收集器（含趋势分析）
                     ↓
              构建 AI 请求消息
                     ↓
         发送到 AI 大模型 API ←→ 指数退避重试
                     ↓
           解析 AI 返回的 JSON
                     ↓
        平滑过渡应用到风扇控制器
```

1. 插件每隔 N 秒（默认 30 秒）收集一次温度传感器数据。
2. 将温度数据（含变化趋势）发送给 AI 大模型。
3. AI 分析温度状况，返回每个风扇的推荐转速。
4. 插件通过平滑过渡机制逐步调整风扇转速，避免突变。
5. 如果 AI 请求失败，自动重试；连续失败则切换到后备转速。

## 编译源码

### 正式编译（需要 FanControl.Plugins.dll）

1. 克隆此仓库
2. 从 FanControl 安装目录复制 `FanControl.Plugins.dll` 到项目的 `Dlls` 文件夹
3. 编译：`dotnet build -c Release`

### 存根编译（无需 FanControl，仅用于验证代码）

```bash
dotnet build FanControl.AIPlugin.csproj -c Stub --framework net8.0-windows
```

## 常见问题

**Q: AI 调用会产生费用吗？**

A: 取决于您使用的模型。使用 Ollama 等本地模型完全免费。使用云端 API 会产生少量费用，默认 30 秒查询一次，每次请求的 token 消耗很小。以 DeepSeek 为例，每天约消耗不到 0.1 元。

**Q: AI 响应太慢怎么办？**

A: 可以尝试：(1) 使用更快的模型如 `deepseek-chat`、`gpt-4o-mini`；(2) 使用本地 Ollama；(3) 使用 Groq 的超高速推理 API；(4) 增大 `queryIntervalSeconds` 减少请求频率。

**Q: 网络断开时风扇会停转吗？**

A: 不会。AI 请求失败时会自动使用 `fallbackSpeedPercent` 设定的后备转速（默认 50%），确保硬件安全。

**Q: 如何查看 AI 的决策过程？**

A: 将配置中的 `enableDebugLog` 设为 `true`，然后在 FanControl 的日志中查看完整的 AI 请求和响应内容。

## 许可证

[MIT License](LICENSE)
