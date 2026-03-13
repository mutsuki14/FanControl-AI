using FanControl.Plugins;

namespace FanControl.AIPlugin
{
    /// <summary>
    /// AI 控制传感器。FanControl 通过此传感器向风扇发送 AI 推荐的转速值。
    /// 每个 AIControlSensor 对应一个可控制的风扇通道。
    /// </summary>
    public class AIControlSensor : IPluginControlSensor
    {
        private float? _currentValue;
        private float _targetValue;
        private bool _isActive;
        private readonly int _maxChangePerUpdate;

        /// <summary>
        /// 传感器唯一标识符。
        /// </summary>
        public string Id { get; }

        /// <summary>
        /// 传感器显示名称。
        /// </summary>
        public string Name { get; }

        /// <summary>
        /// 当前传感器值（风扇转速百分比 0-100）。
        /// </summary>
        public float? Value
        {
            get => _currentValue;
            set => _currentValue = value;
        }

        public AIControlSensor(string id, string name, int fallbackSpeed, int maxChangePerUpdate)
        {
            Id = id;
            Name = name;
            _currentValue = fallbackSpeed;
            _targetValue = fallbackSpeed;
            _maxChangePerUpdate = maxChangePerUpdate;
            _isActive = false;
        }

        /// <summary>
        /// FanControl 每个更新周期调用此方法。
        /// 实现平滑过渡：逐步将当前值调整到目标值。
        /// </summary>
        public void Update()
        {
            if (!_isActive) return;

            if (_maxChangePerUpdate > 0 && _currentValue.HasValue)
            {
                var current = _currentValue.Value;
                var diff = _targetValue - current;

                if (System.Math.Abs(diff) <= _maxChangePerUpdate)
                {
                    _currentValue = _targetValue;
                }
                else
                {
                    _currentValue = current + System.Math.Sign(diff) * _maxChangePerUpdate;
                }
            }
            else
            {
                _currentValue = _targetValue;
            }
        }

        /// <summary>
        /// FanControl 调用此方法设置风扇转速。
        /// </summary>
        /// <param name="val">目标转速百分比 (0-100)</param>
        public void Set(float val)
        {
            _isActive = true;
            _targetValue = System.Math.Max(0, System.Math.Min(100, val));
        }

        /// <summary>
        /// FanControl 调用此方法重置风扇到默认状态。
        /// </summary>
        public void Reset()
        {
            _isActive = false;
        }

        /// <summary>
        /// 由 AI 引擎设置推荐的风扇转速。
        /// </summary>
        /// <param name="speedPercent">AI 推荐的转速百分比 (0-100)</param>
        public void SetAIRecommendedSpeed(int speedPercent)
        {
            _targetValue = System.Math.Max(0, System.Math.Min(100, speedPercent));

            if (!_isActive)
            {
                // 如果控制未激活，直接更新当前值
                _currentValue = _targetValue;
            }
        }

        /// <summary>
        /// 获取当前是否处于活动控制状态。
        /// </summary>
        public bool IsActive => _isActive;
    }
}
