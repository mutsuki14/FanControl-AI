# FanControl.AIPlugin - AI 智能风扇控制插件

<p align="center">
  <strong>让 AI 大模型为你的电脑智能调控风扇转速</strong>
</p>

---

## 简介

**FanControl.AIPlugin** 是 [FanControl](https://getfancontrol.com/) 的第三方插件，通过接入 AI 大模型（OpenAI、DeepSeek、通义千问、Ollama 等），实现基于温度数据、系统负载和使用场景的智能风扇转速控制。

AI 会综合分析当前温度、温度变化趋势、CPU/GPU 负载等信息，为每个风扇通道推荐最佳转速，在散热性能和噪音控制之间取得最佳平衡。

## 核心特性

| 编号 | 功能 | 说明 |
|:----:|------|------|
| 1 | 多模型支持 | 9 种预设 + 自定义模型，兼容所有 OpenAI API 格式 |
| 2 | 场景模式 | 静音/均衡/性能/游戏/自定义，一键切换控制策略 |
| 3 | 紧急安全保护 | 超温自动全速运转，绕过 AI 直接保护硬件 |
| 4 | 配置热重载 | 修改配置文件后自动生效，无需重启 FanControl |
| 5 | 独立日志 | 支持日志轮转，便于排查问题 |
| 6 | API 用量统计 | 记录调用次数、Token 消耗、费用估算 |
| 7 | AI 响应缓存 | 温度变化小时复用缓存，减少 API 调用 |
| 8 | 性能监控 | 记录响应时间、成功率等统计数据 |
| 9 | 多语言 Prompt | 支持中文/英文/日文系统提示词 |
| 10 | 温度-风扇映射 | 指定哪些温度传感器影响哪些风扇 |
| 11 | 系统负载感知 | 采集 CPU/GPU/内存使用率辅助 AI 决策 |
| 12 | 学习模式 | 积累数据后生成本地规则，减少 API 依赖 |
| 13 | 定时任务 | 按时间段自动切换场景（如白天静音、晚上游戏） |
| 14 | Webhook 通知 | 温度异常/AI 故障时发送告警（支持企业微信/钉钉/Telegram/Discord/Slack） |
| 15 | Web 配置面板 | 本地浏览器图形化管理界面 |
| 16 | 风扇曲线导出 | 将 AI 历史推荐数据导出为 CSV 和 FanControl Graph 格式 |

## 安装

### 前置要求

- [FanControl](https://getfancontrol.com/) v200 或更高版本
- Windows 10/11
- .NET Framework 4.8 或 .NET 8.0 Runtime

### 安装步骤

1. 从 [Releases](https://github.com/mutsuki14/FanControl-AI/releases) 下载最新版本的 `FanControl.AIPlugin.dll`
2. 将 `FanControl.AIPlugin.dll` 复制到 FanControl 安装目录下的 `Plugins` 文件夹
3. 启动 FanControl，插件会自动生成配置文件 `Plugins/FanControl.AIPlugin.json`
4. 编辑配置文件，填入你的 AI 模型信息
5. 重启 FanControl 使配置生效

### 从源码编译

```bash
# 克隆仓库
git clone https://github.com/mutsuki14/FanControl-AI.git
cd FanControl-AI

# 正式编译（需要 FanControl.Plugins.dll）
# 将 FanControl 安装目录中的 FanControl.Plugins.dll 复制到 Dlls/ 文件夹
mkdir Dlls
cp "C:\Program Files\FanControl\FanControl.Plugins.dll" Dlls/
dotnet build -c Release

# 存根编译（仅用于验证代码，无需 FanControl）
dotnet build -c Stub
```

## 快速开始

### 使用预设（推荐）

编辑 `Plugins/FanControl.AIPlugin.json`：

```json
{
  "preset": "deepseek",
  "apiKey": "sk-your-deepseek-api-key"
}
```

只需两行配置即可开始使用！预设会自动填充端点地址和模型名称。

### 可用预设

| 预设名称 | 服务商 | 端点地址 | 默认模型 | 需要 API Key |
|----------|--------|----------|----------|:------------:|
| `openai` | OpenAI | `https://api.openai.com/v1` | gpt-4o-mini | 是 |
| `deepseek` | DeepSeek | `https://api.deepseek.com/v1` | deepseek-chat | 是 |
| `qwen` | 通义千问 | `https://dashscope.aliyuncs.com/compatible-mode/v1` | qwen-turbo | 是 |
| `zhipu` | 智谱 AI | `https://open.bigmodel.cn/api/paas/v4` | glm-4-flash | 是 |
| `moonshot` | Moonshot | `https://api.moonshot.cn/v1` | moonshot-v1-8k | 是 |
| `siliconflow` | SiliconFlow | `https://api.siliconflow.cn/v1` | Qwen/Qwen2.5-7B-Instruct | 是 |
| `groq` | Groq | `https://api.groq.com/openai/v1` | llama-3.1-8b-instant | 是 |
| `ollama` | Ollama (本地) | `http://localhost:11434` | llama3.1 | 否 |
| `lmstudio` | LM Studio (本地) | `http://localhost:1234` | default | 否 |

### 自定义模型

```json
{
  "preset": "custom",
  "apiEndpoint": "https://your-api-endpoint.com/v1",
  "apiKey": "your-api-key",
  "modelName": "your-model-name"
}
```

## 功能详解

### 1. 场景模式系统

内置 5 种场景，每种场景有不同的噪音/性能优先级和温度阈值：

| 场景 | 噪音优先级 | 性能优先级 | 风扇范围 | 适用场景 |
|------|:----------:|:----------:|:--------:|----------|
| `silent` | 9 | 3 | 15-60% | 办公、阅读 |
| `balanced` | 5 | 5 | 20-85% | 日常使用 |
| `performance` | 3 | 8 | 30-95% | 高负载工作 |
| `gaming` | 2 | 9 | 35-100% | 游戏 |
| `custom` | 自定义 | 自定义 | 0-100% | 用户自定义 |

你还可以在配置文件中添加自定义场景：

```json
{
  "customScenes": [
    {
      "name": "rendering",
      "displayName": "Rendering Mode",
      "description": "3D 渲染场景，全力散热",
      "noisePriority": 1,
      "performancePriority": 10,
      "minFanSpeed": 50,
      "maxFanSpeed": 100,
      "temperatureThresholds": { "low": 30, "medium": 45, "high": 60, "critical": 75 }
    }
  ]
}
```

### 2. 紧急安全保护

当任何温度传感器超过临界温度（默认 95 度）时，插件会立即绕过 AI，强制所有风扇全速运转，直到温度降至恢复阈值（默认 80 度）以下。

```json
{
  "emergencyCriticalTemp": 95,
  "emergencyRecoveryTemp": 80,
  "emergencyFanSpeed": 100,
  "emergencyMinDuration": 30
}
```

### 3. 配置热重载

修改配置文件后自动检测并重新加载，无需重启 FanControl。支持热更新的配置项包括：场景、定时任务、风扇映射、安全阈值、缓存参数等。

### 4. 独立日志文件

日志文件位于 `Plugins/FanControl.AIPlugin.log`，支持按大小自动轮转。

```json
{
  "enableFileLog": true,
  "logLevel": "Info",
  "logMaxSizeMB": 10,
  "logMaxFiles": 5
}
```

日志级别：`Debug` > `Info` > `Warning` > `Error`

### 5. API 用量统计

自动记录 API 调用次数、Token 消耗和费用估算。统计数据保存在 `Plugins/FanControl.AIPlugin.usage.json`。

```json
{
  "inputPricePer1KTokens": 0.001,
  "outputPricePer1KTokens": 0.002
}
```

### 6. AI 响应缓存

当温度变化幅度小于阈值时，直接复用上次 AI 的推荐结果，有效减少 API 调用次数和费用。

```json
{
  "enableCache": true,
  "cacheTemperatureThreshold": 2.0,
  "cacheMaxAgeSeconds": 120
}
```

### 7. 性能监控仪表盘

自动记录 AI 响应时间、成功率、平均推荐转速等统计数据，写入 `Plugins/FanControl.AIPlugin.status.json`。

### 8. 多语言 Prompt

支持中文（zh）、英文（en）、日文（ja）三种语言的系统提示词。AI 将使用对应语言理解和响应。

```json
{
  "language": "zh"
}
```

### 9. 温度-风扇映射

精确指定哪些温度传感器影响哪些风扇，让 AI 做出更有针对性的决策：

```json
{
  "fanMappings": [
    {
      "fanId": "ai_fan_cpu",
      "sensorIds": ["CPU"],
      "priority": 8,
      "description": "CPU 风扇仅受 CPU 温度影响"
    },
    {
      "fanId": "ai_fan_gpu",
      "sensorIds": ["GPU"],
      "priority": 9,
      "description": "GPU 风扇仅受 GPU 温度影响"
    }
  ]
}
```

### 10. 系统负载感知

采集 CPU 使用率、GPU 使用率、内存使用率等系统负载数据，一并传递给 AI 辅助决策。例如 CPU 使用率很高但温度还未升高时，AI 可以提前增加风扇转速。

```json
{
  "enableSystemLoad": true
}
```

### 11. 学习模式

插件会记录每次 AI 的温度-转速决策数据。积累足够样本后（默认 50 条），自动分析生成本地规则。当本地规则的置信度足够高时，可以直接使用本地规则而无需调用 AI API，大幅降低延迟和费用。

```json
{
  "enableLearning": true,
  "learningMinRecords": 50,
  "learningConfidenceThreshold": 0.8
}
```

### 12. 定时任务

按时间段和星期自动切换场景：

```json
{
  "scheduleRules": [
    {
      "name": "Office Hours",
      "enabled": true,
      "startTime": "09:00",
      "endTime": "18:00",
      "daysOfWeek": [1, 2, 3, 4, 5],
      "sceneName": "silent",
      "priority": 1
    },
    {
      "name": "Gaming Night",
      "enabled": true,
      "startTime": "20:00",
      "endTime": "23:59",
      "daysOfWeek": [5, 6],
      "sceneName": "gaming",
      "priority": 2
    }
  ]
}
```

`daysOfWeek` 中 0 = 周日，1 = 周一，...，6 = 周六。

### 13. Webhook 通知

温度异常或 AI 连续故障时，通过 Webhook 发送告警通知。支持多种平台：

| 类型 | 平台 |
|------|------|
| `Generic` | 通用 HTTP POST |
| `WeCom` | 企业微信机器人 |
| `DingTalk` | 钉钉机器人 |
| `Telegram` | Telegram Bot |
| `Discord` | Discord Webhook |
| `Slack` | Slack Incoming Webhook |

```json
{
  "webhookEnabled": true,
  "webhookUrl": "https://qyapi.weixin.qq.com/cgi-bin/webhook/send?key=xxx",
  "webhookType": "WeCom",
  "webhookMinInterval": 300
}
```

### 14. Web 配置面板

启用后可在浏览器中访问本地管理界面，查看实时状态、切换场景、修改配置。

```json
{
  "enableWebPanel": true,
  "webPanelPort": 24680
}
```

启用后访问 `http://localhost:24680/` 即可打开面板。

### 15. 风扇曲线导出

将 AI 的历史推荐数据导出为 CSV 文件和 FanControl 兼容的 Graph 曲线格式，供用户在脱离 AI 后继续使用。

```json
{
  "curveExportDirectory": "C:\\FanCurves"
}
```

留空则使用默认目录 `Plugins/FanCurveExport/`。

## 完整配置参考

请参考项目中的 `FanControl.AIPlugin.example.json` 文件，其中包含所有配置项及注释说明。

### 基础配置项

| 配置项 | 类型 | 默认值 | 说明 |
|--------|------|--------|------|
| `preset` | string | `""` | 模型预设名称 |
| `apiEndpoint` | string | `https://api.openai.com/v1` | API 端点地址 |
| `apiKey` | string | - | API 密钥 |
| `modelName` | string | `gpt-4o-mini` | 模型名称 |
| `queryIntervalSeconds` | int | `30` | AI 查询间隔（秒） |
| `requestTimeoutSeconds` | int | `15` | 请求超时时间（秒） |
| `systemPrompt` | string | `""` | 自定义系统提示词（留空使用自动生成） |
| `fallbackSpeedPercent` | int | `50` | 后备风扇转速 |
| `enabled` | bool | `true` | 是否启用插件 |
| `enableDebugLog` | bool | `false` | 是否记录详细日志 |
| `maxRetries` | int | `2` | 最大重试次数 |
| `maxSpeedChangePerUpdate` | int | `10` | 每次更新最大转速变化量 |

## 工作原理

```
温度传感器 ──┐
              ├─→ 温度收集器 ──┐
系统负载 ────┘                 │
                                ├─→ AI 大模型 ──→ 转速推荐 ──→ 安全校验 ──→ 平滑过渡 ──→ 风扇控制
场景模式 ──────────────────────┘       ↑                          ↑
                                       │                          │
                                  响应缓存/学习引擎          紧急安全保护
```

1. **数据采集**：收集温度传感器数据和系统负载信息
2. **缓存检查**：如果温度变化很小，直接使用缓存结果
3. **学习检查**：如果本地规则置信度足够，使用本地预测
4. **AI 查询**：将数据发送给 AI 大模型，获取转速建议
5. **安全校验**：确保推荐值在安全范围内
6. **平滑过渡**：避免风扇转速突变，逐步调整到目标值
7. **紧急保护**：温度超过临界值时，绕过所有逻辑直接全速

## 项目结构

```
FanControl.AIPlugin/
├── AIPlugin.cs              # 主插件类（IPlugin2 接口实现）
├── AIClient.cs              # AI 大模型客户端
├── AIConfig.cs              # 配置模型
├── ConfigManager.cs         # 配置文件管理
├── ModelPresets.cs           # 模型预设（9 种）
├── TemperatureCollector.cs   # 温度数据收集
├── AIControlSensor.cs        # 风扇控制传感器
├── AITemperatureSensor.cs    # 状态虚拟传感器
├── SceneManager.cs           # 场景模式管理
├── SafetyGuard.cs            # 紧急安全保护
├── ConfigWatcher.cs          # 配置热重载
├── FileLogger.cs             # 独立日志系统
├── UsageTracker.cs           # API 用量统计
├── ResponseCache.cs          # AI 响应缓存
├── PerformanceMonitor.cs     # 性能监控
├── PromptManager.cs          # 多语言 Prompt
├── FanMapping.cs             # 温度-风扇映射
├── SystemLoadCollector.cs    # 系统负载感知
├── LearningEngine.cs         # 学习模式引擎
├── ScheduleManager.cs        # 定时任务调度
├── WebhookNotifier.cs        # Webhook 通知
├── WebConfigPanel.cs         # Web 配置面板
├── CurveExporter.cs          # 风扇曲线导出
├── Stubs/                    # 编译验证用接口存根
├── FanControl.AIPlugin.csproj
├── FanControl.AIPlugin.example.json
├── LICENSE
└── README.md
```

## 在 FanControl 中使用

1. 在 FanControl 的 **Controls** 面板中，您会看到新增了以 "AI -" 开头的控制卡片
2. 将这些 AI 控制卡片与您实际的物理风扇进行配对
3. 在 **Sensors** 面板中，可以看到：
   - **AI - Max Temperature**：当前检测到的最高温度
   - **AI - Recommended Speed**：AI 推荐的平均转速

## 常见问题

**Q: 支持哪些 AI 模型？**

A: 支持所有兼容 OpenAI Chat Completions API 格式的模型，包括 OpenAI GPT 系列、DeepSeek、通义千问、智谱 GLM、Moonshot、Groq、以及通过 Ollama/LM Studio 运行的本地模型。

**Q: 使用本地模型需要付费吗？**

A: 不需要。选择 `ollama` 或 `lmstudio` 预设，在本地运行模型即可完全免费使用。

**Q: AI 不可用时风扇会怎样？**

A: 插件有多层保护机制：(1) 响应缓存可在短时间内提供历史结果；(2) 学习模式可使用本地规则；(3) 连续失败后自动切换到后备转速；(4) 紧急安全保护始终生效。

**Q: API 费用大约是多少？**

A: 以 DeepSeek 为例，默认 30 秒查询一次，每次约消耗 500-800 tokens，每天约 2880 次查询，费用约 0.5-1 元人民币。启用缓存和学习模式后可大幅降低。

**Q: 如何减少 API 调用次数？**

A: (1) 增大 `queryIntervalSeconds`（如 60 秒）；(2) 启用 `enableCache` 并增大 `cacheTemperatureThreshold`；(3) 启用 `enableLearning` 让插件逐步学习本地规则。

**Q: 如何查看 AI 的决策过程？**

A: 将配置中的 `enableDebugLog` 设为 `true`，然后在 FanControl 的日志或独立日志文件中查看完整的 AI 请求和响应内容。

## 许可证

本项目采用 [MIT License](LICENSE) 开源。

## 致谢

- [FanControl](https://getfancontrol.com/) - 优秀的开源风扇控制软件
- [FanControl.Plugins](https://github.com/Rem0o/FanControl.Releases/wiki/Plugins) - 插件系统文档
