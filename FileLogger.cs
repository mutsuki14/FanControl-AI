using System;
using System.IO;
using System.Text;

namespace FanControl.AIPlugin
{
    /// <summary>
    /// 独立日志文件系统。
    /// 将插件日志写入独立的 .log 文件，支持日志轮转和大小限制。
    /// </summary>
    public class FileLogger : IDisposable
    {
        private readonly string _logDirectory;
        private readonly string _logFilePrefix;
        private readonly long _maxFileSizeBytes;
        private readonly int _maxLogFiles;
        private StreamWriter? _writer;
        private string? _currentLogFile;
        private long _currentFileSize;
        private readonly object _lock = new object();
        private bool _disposed;

        /// <summary>日志级别。</summary>
        public enum LogLevel
        {
            Debug = 0,
            Info = 1,
            Warning = 2,
            Error = 3
        }

        /// <summary>当前日志级别，低于此级别的日志不会写入。</summary>
        public LogLevel MinLevel { get; set; } = LogLevel.Info;

        /// <summary>是否同时输出到控制台/FanControl 日志。</summary>
        public bool EchoToParent { get; set; } = true;

        /// <summary>父级日志回调。</summary>
        public Action<string>? ParentLogAction { get; set; }

        public FileLogger(
            string logDirectory = "",
            string logFilePrefix = "FanControl.AIPlugin",
            long maxFileSizeMB = 10,
            int maxLogFiles = 5)
        {
            _logDirectory = string.IsNullOrEmpty(logDirectory)
                ? Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Logs")
                : logDirectory;
            _logFilePrefix = logFilePrefix;
            _maxFileSizeBytes = maxFileSizeMB * 1024 * 1024;
            _maxLogFiles = maxLogFiles;

            Initialize();
        }

        private void Initialize()
        {
            try
            {
                if (!Directory.Exists(_logDirectory))
                {
                    Directory.CreateDirectory(_logDirectory);
                }

                RotateIfNeeded();
                OpenNewLogFile();
            }
            catch (Exception ex)
            {
                ParentLogAction?.Invoke($"[FileLogger] Init failed: {ex.Message}");
            }
        }

        /// <summary>
        /// 写入日志。
        /// </summary>
        public void Log(LogLevel level, string message)
        {
            if (level < MinLevel) return;

            var timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff");
            var levelStr = level.ToString().ToUpper().PadRight(7);
            var logLine = $"[{timestamp}] [{levelStr}] {message}";

            // 输出到父级日志
            if (EchoToParent && ParentLogAction != null)
            {
                ParentLogAction(message);
            }

            // 写入文件
            lock (_lock)
            {
                try
                {
                    if (_writer == null) return;

                    _writer.WriteLine(logLine);
                    _writer.Flush();
                    _currentFileSize += Encoding.UTF8.GetByteCount(logLine) + 2;

                    // 检查是否需要轮转
                    if (_currentFileSize >= _maxFileSizeBytes)
                    {
                        RotateIfNeeded();
                        OpenNewLogFile();
                    }
                }
                catch
                {
                    // 日志写入失败不应影响主程序
                }
            }
        }

        public void Debug(string message) => Log(LogLevel.Debug, message);
        public void Info(string message) => Log(LogLevel.Info, message);
        public void Warning(string message) => Log(LogLevel.Warning, message);
        public void Error(string message) => Log(LogLevel.Error, message);
        public void Error(string message, Exception ex) =>
            Log(LogLevel.Error, $"{message}: {ex.Message}\n{ex.StackTrace}");

        private void OpenNewLogFile()
        {
            lock (_lock)
            {
                _writer?.Dispose();
                _currentLogFile = Path.Combine(
                    _logDirectory,
                    $"{_logFilePrefix}_{DateTime.Now:yyyyMMdd_HHmmss}.log");
                _writer = new StreamWriter(_currentLogFile, true, Encoding.UTF8)
                {
                    AutoFlush = false
                };
                _currentFileSize = 0;
            }
        }

        private void RotateIfNeeded()
        {
            try
            {
                var logFiles = Directory.GetFiles(_logDirectory, $"{_logFilePrefix}_*.log");
                Array.Sort(logFiles);

                // 删除超出数量限制的旧日志
                while (logFiles.Length >= _maxLogFiles)
                {
                    try
                    {
                        File.Delete(logFiles[0]);
                        logFiles = Directory.GetFiles(_logDirectory, $"{_logFilePrefix}_*.log");
                        Array.Sort(logFiles);
                    }
                    catch
                    {
                        break;
                    }
                }
            }
            catch
            {
                // 轮转失败不应影响主程序
            }
        }

        /// <summary>
        /// 获取当前日志文件路径。
        /// </summary>
        public string? GetCurrentLogPath() => _currentLogFile;

        /// <summary>
        /// 获取日志目录路径。
        /// </summary>
        public string GetLogDirectory() => _logDirectory;

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            lock (_lock)
            {
                _writer?.Flush();
                _writer?.Dispose();
                _writer = null;
            }
        }
    }
}
