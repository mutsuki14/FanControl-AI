// ============================================================================
// FanControl.Plugins 接口存根 (Stub Interfaces)
// ============================================================================
// 这些接口定义来自 FanControl 的 FanControl.Plugins.dll。
// 仅用于在没有 FanControl 安装的开发环境中进行编译验证。
//
// 正式编译时，请使用 FanControl 安装目录中的 FanControl.Plugins.dll，
// 并将其放入项目的 Dlls 文件夹中。
//
// 启用方式：
//   1. 在 .csproj 中取消注释 Stubs 编译条件
//   2. 或者直接将此文件包含在项目中（同时移除对 FanControl.Plugins.dll 的引用）
//
// 注意：此文件不应在正式发布版本中使用！
// ============================================================================

#if USE_STUBS

using System.Collections.Generic;

namespace FanControl.Plugins
{
    /// <summary>
    /// FanControl 插件接口 (v1)。
    /// </summary>
    public interface IPlugin
    {
        string Name { get; }
        void Initialize();
        void Load(IPluginSensorsContainer container);
        void Close();
    }

    /// <summary>
    /// FanControl 插件接口 (v2)，增加了 Update 方法。
    /// </summary>
    public interface IPlugin2 : IPlugin
    {
        void Update();
    }

    /// <summary>
    /// 插件传感器容器，用于向 FanControl 注册传感器。
    /// </summary>
    public interface IPluginSensorsContainer
    {
        List<IPluginSensor> TempSensors { get; }
        List<IPluginSensor> FanSensors { get; }
        List<IPluginControlSensor> ControlSensors { get; }
    }

    /// <summary>
    /// 插件传感器接口。
    /// </summary>
    public interface IPluginSensor
    {
        string Id { get; }
        string Name { get; }
        float? Value { get; set; }
        void Update();
    }

    /// <summary>
    /// 插件控制传感器接口（可设置值）。
    /// </summary>
    public interface IPluginControlSensor : IPluginSensor
    {
        void Set(float val);
        void Reset();
    }

    /// <summary>
    /// 插件日志记录器。
    /// </summary>
    public interface IPluginLogger
    {
        void Log(string message);
    }

    /// <summary>
    /// 插件对话框。
    /// </summary>
    public interface IPluginDialog
    {
        void ShowMessageDialog(string message);
    }
}

#endif
