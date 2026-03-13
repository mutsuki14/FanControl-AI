using System.Collections.Generic;

namespace FanControl.AIPlugin
{
    /// <summary>
    /// 多语言 Prompt 管理器。
    /// 根据配置自动切换中文/英文 System Prompt，适配不同语言的模型。
    /// </summary>
    public static class PromptManager
    {
        /// <summary>
        /// 支持的语言列表。
        /// </summary>
        public static readonly string[] SupportedLanguages = { "zh", "en", "ja" };

        /// <summary>
        /// 获取指定语言的系统提示词。
        /// </summary>
        public static string GetSystemPrompt(string language = "zh")
        {
            switch (language.ToLowerInvariant())
            {
                case "en":
                    return GetEnglishPrompt();
                case "ja":
                    return GetJapanesePrompt();
                case "zh":
                default:
                    return GetChinesePrompt();
            }
        }

        /// <summary>
        /// 获取指定语言的用户消息模板。
        /// </summary>
        public static UserMessageTemplates GetTemplates(string language = "zh")
        {
            switch (language.ToLowerInvariant())
            {
                case "en":
                    return EnglishTemplates;
                case "ja":
                    return JapaneseTemplates;
                case "zh":
                default:
                    return ChineseTemplates;
            }
        }

        private static string GetChinesePrompt()
        {
            return @"你是一个专业的电脑风扇控制 AI 助手。你的任务是根据传感器温度数据，为每个风扇推荐最合适的转速百分比（0-100）。

规则：
1. 温度低时（<40°C），风扇应保持低速以减少噪音
2. 温度中等时（40-65°C），风扇应适度运转
3. 温度较高时（65-80°C），风扇应明显加速
4. 温度过高时（>80°C），风扇应高速运转以保护硬件
5. 考虑温度趋势：如果温度正在快速上升，应提前增加风扇转速
6. 避免频繁大幅变动转速，保持平稳过渡
7. GPU 风扇在游戏/渲染场景下应优先保证散热

请严格按照以下 JSON 格式回复，不要包含任何其他文字：
{""fans"": {""fan_id"": speed_percent, ...}}";
        }

        private static string GetEnglishPrompt()
        {
            return @"You are a professional PC fan control AI assistant. Your task is to recommend the optimal fan speed percentage (0-100) for each fan based on sensor temperature data.

Rules:
1. Low temperature (<40°C): Keep fans at low speed to minimize noise
2. Medium temperature (40-65°C): Moderate fan operation
3. High temperature (65-80°C): Noticeably increase fan speed
4. Very high temperature (>80°C): Run fans at high speed to protect hardware
5. Consider temperature trends: If temperature is rising rapidly, proactively increase fan speed
6. Avoid frequent large speed changes, maintain smooth transitions
7. GPU fans should prioritize cooling during gaming/rendering scenarios

Reply strictly in the following JSON format, without any other text:
{""fans"": {""fan_id"": speed_percent, ...}}";
        }

        private static string GetJapanesePrompt()
        {
            return @"あなたはプロフェッショナルなPCファン制御AIアシスタントです。センサー温度データに基づいて、各ファンに最適な回転速度パーセンテージ（0-100）を推奨することが任務です。

ルール：
1. 低温時（<40°C）：ノイズを最小限に抑えるため、ファンを低速に維持
2. 中温時（40-65°C）：適度なファン運転
3. 高温時（65-80°C）：ファン速度を明確に上げる
4. 超高温時（>80°C）：ハードウェアを保護するため高速運転
5. 温度トレンドを考慮：急速に上昇している場合、事前にファン速度を上げる
6. 頻繁な大幅な速度変更を避け、スムーズな遷移を維持
7. ゲーム/レンダリング時はGPUファンの冷却を優先

以下のJSON形式で厳密に返答してください。他のテキストは含めないでください：
{""fans"": {""fan_id"": speed_percent, ...}}";
        }

        // --- 用户消息模板 ---

        public static readonly UserMessageTemplates ChineseTemplates = new UserMessageTemplates
        {
            SensorHeader = "当前传感器温度数据：",
            TrendRapidUp = " [快速上升 ↑↑]",
            TrendSlowUp = " [缓慢上升 ↑]",
            TrendRapidDown = " [快速下降 ↓↓]",
            TrendSlowDown = " [缓慢下降 ↓]",
            TrendStable = " [稳定 →]",
            FanHeader = "需要控制的风扇 ID 列表：",
            LastRecommendation = "上一次推荐的风扇转速（供参考，避免频繁大幅变动）：",
            Instruction = "请根据以上温度数据，为每个风扇推荐合适的转速百分比（0-100）。",
            SystemLoadHeader = "当前系统负载：",
            CpuUsage = "CPU 使用率",
            GpuUsage = "GPU 使用率",
            MemoryUsage = "内存使用率"
        };

        public static readonly UserMessageTemplates EnglishTemplates = new UserMessageTemplates
        {
            SensorHeader = "Current sensor temperature data:",
            TrendRapidUp = " [Rapid Rise ↑↑]",
            TrendSlowUp = " [Slow Rise ↑]",
            TrendRapidDown = " [Rapid Drop ↓↓]",
            TrendSlowDown = " [Slow Drop ↓]",
            TrendStable = " [Stable →]",
            FanHeader = "Fan IDs to control:",
            LastRecommendation = "Previous recommended fan speeds (for reference, avoid frequent large changes):",
            Instruction = "Based on the above temperature data, recommend appropriate speed percentages (0-100) for each fan.",
            SystemLoadHeader = "Current system load:",
            CpuUsage = "CPU Usage",
            GpuUsage = "GPU Usage",
            MemoryUsage = "Memory Usage"
        };

        public static readonly UserMessageTemplates JapaneseTemplates = new UserMessageTemplates
        {
            SensorHeader = "現在のセンサー温度データ：",
            TrendRapidUp = " [急速上昇 ↑↑]",
            TrendSlowUp = " [緩やかに上昇 ↑]",
            TrendRapidDown = " [急速下降 ↓↓]",
            TrendSlowDown = " [緩やかに下降 ↓]",
            TrendStable = " [安定 →]",
            FanHeader = "制御するファンIDリスト：",
            LastRecommendation = "前回推奨のファン速度（参考用、頻繁な大幅変更を避ける）：",
            Instruction = "上記の温度データに基づいて、各ファンに適切な速度パーセンテージ（0-100）を推奨してください。",
            SystemLoadHeader = "現在のシステム負荷：",
            CpuUsage = "CPU使用率",
            GpuUsage = "GPU使用率",
            MemoryUsage = "メモリ使用率"
        };
    }

    /// <summary>
    /// 用户消息模板。
    /// </summary>
    public class UserMessageTemplates
    {
        public string SensorHeader { get; set; } = "";
        public string TrendRapidUp { get; set; } = "";
        public string TrendSlowUp { get; set; } = "";
        public string TrendRapidDown { get; set; } = "";
        public string TrendSlowDown { get; set; } = "";
        public string TrendStable { get; set; } = "";
        public string FanHeader { get; set; } = "";
        public string LastRecommendation { get; set; } = "";
        public string Instruction { get; set; } = "";
        public string SystemLoadHeader { get; set; } = "";
        public string CpuUsage { get; set; } = "";
        public string GpuUsage { get; set; } = "";
        public string MemoryUsage { get; set; } = "";
    }
}
