using System;
using System.IO;
using System.Threading;

namespace FanControl.AIPlugin
{
    /// <summary>
    /// 配置文件热重载监控器。
    /// 监控配置文件变化，自动重新加载，无需重启 FanControl。
    /// </summary>
    public class ConfigWatcher : IDisposable
    {
        private FileSystemWatcher? _watcher;
        private readonly string _configPath;
        private readonly Action<string>? _logAction;
        private readonly Action _onConfigChanged;
        private Timer? _debounceTimer;
        private readonly int _debounceMs;
        private bool _disposed;

        /// <summary>最后一次成功重载的时间。</summary>
        public DateTime? LastReloadTime { get; private set; }

        /// <summary>重载次数。</summary>
        public int ReloadCount { get; private set; }

        public ConfigWatcher(
            string configPath,
            Action onConfigChanged,
            Action<string>? logAction = null,
            int debounceMs = 2000)
        {
            _configPath = configPath ?? throw new ArgumentNullException(nameof(configPath));
            _onConfigChanged = onConfigChanged ?? throw new ArgumentNullException(nameof(onConfigChanged));
            _logAction = logAction;
            _debounceMs = debounceMs;
        }

        /// <summary>
        /// 开始监控配置文件。
        /// </summary>
        public void Start()
        {
            try
            {
                var directory = Path.GetDirectoryName(_configPath);
                var fileName = Path.GetFileName(_configPath);

                if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
                {
                    _logAction?.Invoke($"[ConfigWatcher] Config directory not found: {directory}");
                    return;
                }

                _watcher = new FileSystemWatcher(directory, fileName)
                {
                    NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size,
                    EnableRaisingEvents = true
                };

                _watcher.Changed += OnFileChanged;
                _logAction?.Invoke($"[ConfigWatcher] Watching config file: {_configPath}");
            }
            catch (Exception ex)
            {
                _logAction?.Invoke($"[ConfigWatcher] Failed to start: {ex.Message}");
            }
        }

        private void OnFileChanged(object sender, FileSystemEventArgs e)
        {
            // 使用防抖机制，避免文件保存时触发多次
            _debounceTimer?.Dispose();
            _debounceTimer = new Timer(
                _ => ExecuteReload(),
                null,
                _debounceMs,
                Timeout.Infinite);
        }

        private void ExecuteReload()
        {
            try
            {
                _logAction?.Invoke("[ConfigWatcher] Config file changed, reloading...");
                _onConfigChanged();
                LastReloadTime = DateTime.Now;
                ReloadCount++;
                _logAction?.Invoke($"[ConfigWatcher] Config reloaded successfully (total: {ReloadCount}).");
            }
            catch (Exception ex)
            {
                _logAction?.Invoke($"[ConfigWatcher] Reload failed: {ex.Message}");
            }
        }

        /// <summary>
        /// 停止监控。
        /// </summary>
        public void Stop()
        {
            if (_watcher != null)
            {
                _watcher.EnableRaisingEvents = false;
                _watcher.Changed -= OnFileChanged;
            }
            _debounceTimer?.Dispose();
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Stop();
            _watcher?.Dispose();
            _debounceTimer?.Dispose();
        }
    }
}
