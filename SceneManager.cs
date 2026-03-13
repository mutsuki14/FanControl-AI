using Newtonsoft.Json;
using System;
using System.Collections.Generic;

namespace FanControl.AIPlugin
{
    /// <summary>
    /// 场景/模式管理器。
    /// 支持静音、均衡、性能、游戏等预设场景，每个场景有独立的控制策略。
    /// </summary>
    public class SceneManager
    {
        private readonly Action<string>? _logAction;
        private readonly Dictionary<string, SceneProfile> _scenes;

        public string CurrentSceneName { get; private set; } = "balanced";
        public SceneProfile CurrentScene => _scenes.ContainsKey(CurrentSceneName)
            ? _scenes[CurrentSceneName]
            : _scenes["balanced"];

        public IReadOnlyDictionary<string, SceneProfile> AllScenes => _scenes;

        public SceneManager(Action<string>? logAction = null)
        {
            _logAction = logAction;
            _scenes = CreateDefaultScenes();
        }

        /// <summary>
        /// 切换到指定场景。
        /// </summary>
        public bool SwitchScene(string sceneName)
        {
            var key = sceneName.ToLowerInvariant();
            if (!_scenes.ContainsKey(key))
            {
                _logAction?.Invoke($"[SceneManager] Unknown scene: {sceneName}");
                return false;
            }

            CurrentSceneName = key;
            _logAction?.Invoke($"[SceneManager] Switched to scene: {_scenes[key].DisplayName}");
            return true;
        }

        /// <summary>
        /// 添加或更新自定义场景。
        /// </summary>
        public void AddOrUpdateScene(string name, SceneProfile profile)
        {
            _scenes[name.ToLowerInvariant()] = profile;
        }

        /// <summary>
        /// 从配置中加载自定义场景。
        /// </summary>
        public void LoadFromConfig(List<SceneProfile>? customScenes)
        {
            if (customScenes == null) return;

            foreach (var scene in customScenes)
            {
                if (!string.IsNullOrWhiteSpace(scene.Name))
                {
                    _scenes[scene.Name.ToLowerInvariant()] = scene;
                    _logAction?.Invoke($"[SceneManager] Loaded custom scene: {scene.DisplayName}");
                }
            }
        }

        /// <summary>
        /// 获取当前场景的系统提示词附加内容。
        /// </summary>
        public string GetScenePromptSuffix()
        {
            var scene = CurrentScene;
            return $"\n\n当前运行模式: {scene.DisplayName}\n" +
                   $"模式说明: {scene.Description}\n" +
                   $"噪音优先级: {scene.NoisePriority}/10 (越高越安静)\n" +
                   $"性能优先级: {scene.PerformancePriority}/10 (越高越注重散热)\n" +
                   $"最低风扇转速: {scene.MinFanSpeed}%\n" +
                   $"最高风扇转速: {scene.MaxFanSpeed}%";
        }

        private static Dictionary<string, SceneProfile> CreateDefaultScenes()
        {
            return new Dictionary<string, SceneProfile>
            {
                ["silent"] = new SceneProfile
                {
                    Name = "silent",
                    DisplayName = "Silent Mode",
                    Description = "最大限度降低噪音，适合办公、阅读等轻负载场景。风扇尽量保持低速，允许温度略高。",
                    NoisePriority = 9,
                    PerformancePriority = 3,
                    MinFanSpeed = 15,
                    MaxFanSpeed = 60,
                    TemperatureThresholds = new TemperatureThresholds
                    {
                        Low = 50, Medium = 65, High = 80, Critical = 90
                    }
                },
                ["balanced"] = new SceneProfile
                {
                    Name = "balanced",
                    DisplayName = "Balanced Mode",
                    Description = "平衡噪音与散热，适合日常使用。在温度和噪音之间取得最佳平衡。",
                    NoisePriority = 5,
                    PerformancePriority = 5,
                    MinFanSpeed = 20,
                    MaxFanSpeed = 85,
                    TemperatureThresholds = new TemperatureThresholds
                    {
                        Low = 40, Medium = 60, High = 75, Critical = 85
                    }
                },
                ["performance"] = new SceneProfile
                {
                    Name = "performance",
                    DisplayName = "Performance Mode",
                    Description = "优先保证散热性能，适合高负载工作、渲染等场景。风扇积极响应温度变化。",
                    NoisePriority = 3,
                    PerformancePriority = 8,
                    MinFanSpeed = 30,
                    MaxFanSpeed = 95,
                    TemperatureThresholds = new TemperatureThresholds
                    {
                        Low = 35, Medium = 50, High = 65, Critical = 80
                    }
                },
                ["gaming"] = new SceneProfile
                {
                    Name = "gaming",
                    DisplayName = "Gaming Mode",
                    Description = "针对游戏场景优化，GPU 散热优先，允许较高风扇转速以确保帧率稳定。",
                    NoisePriority = 2,
                    PerformancePriority = 9,
                    MinFanSpeed = 35,
                    MaxFanSpeed = 100,
                    TemperatureThresholds = new TemperatureThresholds
                    {
                        Low = 35, Medium = 50, High = 65, Critical = 80
                    }
                },
                ["custom"] = new SceneProfile
                {
                    Name = "custom",
                    DisplayName = "Custom Mode",
                    Description = "用户自定义模式，所有参数均可在配置文件中调整。",
                    NoisePriority = 5,
                    PerformancePriority = 5,
                    MinFanSpeed = 0,
                    MaxFanSpeed = 100,
                    TemperatureThresholds = new TemperatureThresholds
                    {
                        Low = 40, Medium = 60, High = 75, Critical = 85
                    }
                }
            };
        }
    }

    /// <summary>
    /// 场景配置。
    /// </summary>
    public class SceneProfile
    {
        [JsonProperty("name")]
        public string Name { get; set; } = "";

        [JsonProperty("displayName")]
        public string DisplayName { get; set; } = "";

        [JsonProperty("description")]
        public string Description { get; set; } = "";

        /// <summary>噪音优先级 (1-10)，越高越安静。</summary>
        [JsonProperty("noisePriority")]
        public int NoisePriority { get; set; } = 5;

        /// <summary>性能优先级 (1-10)，越高越注重散热。</summary>
        [JsonProperty("performancePriority")]
        public int PerformancePriority { get; set; } = 5;

        /// <summary>最低风扇转速百分比。</summary>
        [JsonProperty("minFanSpeed")]
        public int MinFanSpeed { get; set; } = 20;

        /// <summary>最高风扇转速百分比。</summary>
        [JsonProperty("maxFanSpeed")]
        public int MaxFanSpeed { get; set; } = 100;

        /// <summary>温度阈值。</summary>
        [JsonProperty("temperatureThresholds")]
        public TemperatureThresholds TemperatureThresholds { get; set; } = new TemperatureThresholds();
    }

    /// <summary>
    /// 温度阈值配置。
    /// </summary>
    public class TemperatureThresholds
    {
        [JsonProperty("low")]
        public int Low { get; set; } = 40;

        [JsonProperty("medium")]
        public int Medium { get; set; } = 60;

        [JsonProperty("high")]
        public int High { get; set; } = 75;

        [JsonProperty("critical")]
        public int Critical { get; set; } = 85;
    }
}
