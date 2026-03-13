using FanControl.Plugins;

namespace FanControl.AIPlugin
{
    /// <summary>
    /// AI 虚拟温度传感器。
    /// 用于在 FanControl 界面中显示 AI 的状态信息，
    /// 例如 AI 推荐的综合"热度指数"或最高温度。
    /// 这样用户可以在 FanControl 中直接看到 AI 的判断依据。
    /// </summary>
    public class AITemperatureSensor : IPluginSensor
    {
        /// <summary>
        /// 传感器唯一标识符。
        /// </summary>
        public string Id { get; }

        /// <summary>
        /// 传感器显示名称。
        /// </summary>
        public string Name { get; }

        /// <summary>
        /// 当前传感器值。
        /// </summary>
        public float? Value { get; set; }

        public AITemperatureSensor(string id, string name)
        {
            Id = id;
            Name = name;
            Value = null;
        }

        /// <summary>
        /// FanControl 每个更新周期调用此方法。
        /// 值由外部 AIPlugin 主类在 Update() 中统一设置。
        /// </summary>
        public void Update()
        {
            // 值由 AIPlugin.Update() 统一管理
        }
    }
}
