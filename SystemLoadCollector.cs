using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace FanControl.AIPlugin
{
    /// <summary>
    /// 系统负载感知模块。
    /// 收集 CPU/GPU 使用率、内存使用率等信息，传给 AI 让决策更精准。
    /// </summary>
    public class SystemLoadCollector : IDisposable
    {
        private readonly Action<string>? _logAction;
        private PerformanceCounter? _cpuCounter;
        private bool _disposed;
        private float _lastCpuUsage;
        private DateTime _lastUpdate;

        /// <summary>CPU 使用率 (0-100)。</summary>
        public float CpuUsage { get; private set; }

        /// <summary>内存使用率 (0-100)。</summary>
        public float MemoryUsage { get; private set; }

        /// <summary>GPU 使用率 (0-100)，需要额外支持。</summary>
        public float GpuUsage { get; private set; }

        /// <summary>是否可用。</summary>
        public bool IsAvailable { get; private set; }

        public SystemLoadCollector(Action<string>? logAction = null)
        {
            _logAction = logAction;
            Initialize();
        }

        private void Initialize()
        {
            try
            {
                // 仅在 Windows 上使用 PerformanceCounter
                if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                {
                    _cpuCounter = new PerformanceCounter("Processor", "% Processor Time", "_Total");
                    _cpuCounter.NextValue(); // 首次调用初始化
                    IsAvailable = true;
                    _logAction?.Invoke("[SystemLoad] Performance counters initialized.");
                }
                else
                {
                    _logAction?.Invoke("[SystemLoad] Not running on Windows, limited functionality.");
                    IsAvailable = false;
                }
            }
            catch (Exception ex)
            {
                _logAction?.Invoke($"[SystemLoad] Init failed (non-critical): {ex.Message}");
                IsAvailable = false;
            }
        }

        /// <summary>
        /// 更新系统负载数据。
        /// </summary>
        public void Update()
        {
            try
            {
                // 限制更新频率（最少 1 秒间隔）
                if ((DateTime.Now - _lastUpdate).TotalSeconds < 1) return;
                _lastUpdate = DateTime.Now;

                // CPU 使用率
                if (_cpuCounter != null)
                {
                    try
                    {
                        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                            CpuUsage = _cpuCounter.NextValue();
                    }
                    catch
                    {
                        CpuUsage = _lastCpuUsage;
                    }
                    _lastCpuUsage = CpuUsage;
                }

                // 内存使用率
                UpdateMemoryUsage();

                // GPU 使用率（通过 WMI 或 NVML）
                UpdateGpuUsage();
            }
            catch (Exception ex)
            {
                _logAction?.Invoke($"[SystemLoad] Update failed: {ex.Message}");
            }
        }

        private void UpdateMemoryUsage()
        {
            try
            {
                if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                {
                    var memStatus = new MEMORYSTATUSEX();
                    memStatus.dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX));
                    if (GlobalMemoryStatusEx(ref memStatus))
                    {
                        MemoryUsage = memStatus.dwMemoryLoad;
                    }
                }
            }
            catch
            {
                // 非关键功能，忽略错误
            }
        }

        private void UpdateGpuUsage()
        {
            try
            {
                // 尝试通过 PerformanceCounter 获取 GPU 使用率
                // 注意：这在某些系统上可能不可用
                if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                {
                    using var gpuCounter = new PerformanceCounter(
                        "GPU Engine",
                        "Utilization Percentage",
                        "pid_0_luid_0x00000000_0x0000D4B1_phys_0_eng_0_engtype_3D");
                    GpuUsage = gpuCounter.NextValue();
                }
            }
            catch
            {
                // GPU 计数器不可用时不报错，保持上次值
            }
        }

        /// <summary>
        /// 获取系统负载摘要，用于发送给 AI。
        /// </summary>
        public Dictionary<string, float> GetLoadData()
        {
            var data = new Dictionary<string, float>();

            if (IsAvailable)
            {
                data["cpu_usage_percent"] = CpuUsage;
                data["memory_usage_percent"] = MemoryUsage;

                if (GpuUsage > 0)
                {
                    data["gpu_usage_percent"] = GpuUsage;
                }
            }

            return data;
        }

        /// <summary>
        /// 获取格式化的负载信息文本。
        /// </summary>
        public string GetLoadSummary(UserMessageTemplates templates)
        {
            if (!IsAvailable) return "";

            var sb = new System.Text.StringBuilder();
            sb.AppendLine(templates.SystemLoadHeader);
            sb.AppendLine($"  - {templates.CpuUsage}: {CpuUsage:F1}%");
            sb.AppendLine($"  - {templates.MemoryUsage}: {MemoryUsage:F1}%");

            if (GpuUsage > 0)
            {
                sb.AppendLine($"  - {templates.GpuUsage}: {GpuUsage:F1}%");
            }

            return sb.ToString();
        }

        // Windows API for memory status
        [StructLayout(LayoutKind.Sequential)]
        private struct MEMORYSTATUSEX
        {
            public uint dwLength;
            public uint dwMemoryLoad;
            public ulong ullTotalPhys;
            public ulong ullAvailPhys;
            public ulong ullTotalPageFile;
            public ulong ullAvailPageFile;
            public ulong ullTotalVirtual;
            public ulong ullAvailVirtual;
            public ulong ullAvailExtendedVirtual;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _cpuCounter?.Dispose();
        }
    }
}
