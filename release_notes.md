# FanControl.AIPlugin v2.0.0

AI 智能风扇控制插件 —— 让 AI 大模型为你的电脑智能调控风扇转速。

## 新功能

- **场景模式系统**：静音/均衡/性能/游戏/自定义，一键切换控制策略
- **紧急安全保护**：超温自动全速运转，绕过 AI 直接保护硬件
- **配置热重载**：修改配置文件后自动生效，无需重启 FanControl
- **独立日志文件**：支持日志轮转，便于排查问题
- **API 用量统计**：记录调用次数、Token 消耗、费用估算
- **AI 响应缓存**：温度变化小时复用缓存，减少 API 调用
- **性能监控仪表盘**：记录响应时间、成功率等统计数据
- **多语言 Prompt**：支持中文/英文/日文系统提示词
- **温度-风扇映射**：指定哪些温度传感器影响哪些风扇
- **系统负载感知**：采集 CPU/GPU/内存使用率辅助 AI 决策
- **学习模式**：积累数据后生成本地规则，减少 API 依赖
- **定时任务**：按时间段自动切换场景
- **Webhook 通知**：温度异常/AI 故障时发送告警（支持企业微信/钉钉/Telegram/Discord/Slack）
- **Web 配置面板**：本地浏览器图形化管理界面
- **风扇曲线导出**：将 AI 历史推荐数据导出为 CSV 和 FanControl Graph 格式

## 支持的 AI 模型

内置 9 种预设：OpenAI、DeepSeek、通义千问、智谱 AI、Moonshot、SiliconFlow、Groq、Ollama（本地）、LM Studio（本地）。

也支持任何兼容 OpenAI Chat Completions API 格式的自定义模型。

## 安装

1. 根据你的 FanControl 版本下载对应的 zip 文件
2. 解压后将所有 `.dll` 文件复制到 FanControl 的 `Plugins` 文件夹
3. 右键 `FanControl.AIPlugin.dll` → 属性 → 勾选"解除锁定"
4. 编辑 `FanControl.AIPlugin.json` 配置你的 AI 模型信息
5. 启动 FanControl

## 下载

| 文件 | 适用版本 |
|------|----------|
| `FanControl.AIPlugin_v2.0.0_net48.zip` | FanControl .NET 4.8 版本 |
| `FanControl.AIPlugin_v2.0.0_net8.zip` | FanControl .NET 8.0 / 10.0 版本 |

## 最简配置

```json
{
  "preset": "deepseek",
  "apiKey": "sk-your-api-key"
}
```

详细配置说明请参阅 [README.md](https://github.com/mutsuki14/FanControl-AI/blob/main/README.md)。
