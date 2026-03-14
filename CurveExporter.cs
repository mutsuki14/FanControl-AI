using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace FanControl.AIPlugin
{
    /// <summary>
    /// 风扇曲线导出模块。
    /// 将 AI 的历史推荐数据导出为 FanControl 原生的 Graph 曲线格式，
    /// 以及 CSV 数据文件，供用户脱离 AI 使用。
    /// </summary>
    public class CurveExporter
    {
        private readonly Action<string>? _logAction;
        private readonly string _exportDirectory;

        public CurveExporter(Action<string>? logAction = null, string exportDirectory = "")
        {
            _logAction = logAction;
            _exportDirectory = string.IsNullOrEmpty(exportDirectory)
                ? Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Plugins", "AIExports")
                : exportDirectory;
        }

        /// <summary>
        /// 从学习引擎数据导出风扇曲线。
        /// </summary>
        public List<string> ExportFromLearningData(
            List<LearningRecord> records,
            List<string> fanIds)
        {
            var exportedFiles = new List<string>();

            if (records == null || records.Count == 0)
            {
                _logAction?.Invoke("[CurveExport] No data to export.");
                return exportedFiles;
            }

            try
            {
                if (!Directory.Exists(_exportDirectory))
                {
                    Directory.CreateDirectory(_exportDirectory);
                }

                var sceneGroups = records.GroupBy(r => r.SceneName);

                foreach (var sceneGroup in sceneGroups)
                {
                    var sceneName = sceneGroup.Key;

                    foreach (var fanId in fanIds)
                    {
                        var dataPoints = new List<ExportCurvePoint>();

                        foreach (var record in sceneGroup)
                        {
                            if (!record.Speeds.ContainsKey(fanId)) continue;

                            var maxTemp = record.Temperatures.Values.DefaultIfEmpty(0).Max();
                            dataPoints.Add(new ExportCurvePoint
                            {
                                Temperature = maxTemp,
                                Speed = record.Speeds[fanId]
                            });
                        }

                        if (dataPoints.Count < 3) continue;

                        var curve = GenerateSmoothedCurve(dataPoints);

                        var csvPath = ExportCsv(curve, fanId, sceneName);
                        if (csvPath != null) exportedFiles.Add(csvPath);

                        var graphPath = ExportFanControlGraph(curve, fanId, sceneName);
                        if (graphPath != null) exportedFiles.Add(graphPath);
                    }
                }

                _logAction?.Invoke($"[CurveExport] Exported {exportedFiles.Count} files to {_exportDirectory}");
            }
            catch (Exception ex)
            {
                _logAction?.Invoke($"[CurveExport] Export failed: {ex.Message}");
            }

            return exportedFiles;
        }

        /// <summary>
        /// 从曲线优化器的结果导出。
        /// </summary>
        public List<string> ExportFromOptimizationData(
            List<CurvePoint> optimizationPoints,
            List<string> fanIds,
            string sceneName = "optimized")
        {
            var exportedFiles = new List<string>();

            if (optimizationPoints == null || optimizationPoints.Count == 0)
            {
                _logAction?.Invoke("[CurveExport] No optimization data to export.");
                return exportedFiles;
            }

            try
            {
                if (!Directory.Exists(_exportDirectory))
                {
                    Directory.CreateDirectory(_exportDirectory);
                }

                foreach (var fanId in fanIds)
                {
                    var dataPoints = optimizationPoints.Select(p => new ExportCurvePoint
                    {
                        Temperature = p.Temperature,
                        Speed = p.SpeedPercent
                    }).ToList();

                    var curve = GenerateSmoothedCurve(dataPoints);

                    var csvPath = ExportCsv(curve, fanId, sceneName);
                    if (csvPath != null) exportedFiles.Add(csvPath);

                    var graphPath = ExportFanControlGraph(curve, fanId, sceneName);
                    if (graphPath != null) exportedFiles.Add(graphPath);
                }

                _logAction?.Invoke($"[CurveExport] Exported {exportedFiles.Count} optimization files to {_exportDirectory}");
            }
            catch (Exception ex)
            {
                _logAction?.Invoke($"[CurveExport] Optimization export failed: {ex.Message}");
            }

            return exportedFiles;
        }

        /// <summary>
        /// 生成平滑曲线（按 5°C 区间取平均值）。
        /// </summary>
        private List<ExportCurvePoint> GenerateSmoothedCurve(List<ExportCurvePoint> rawPoints)
        {
            var buckets = rawPoints
                .GroupBy(p => ((int)p.Temperature / 5) * 5)
                .OrderBy(g => g.Key)
                .Select(g => new ExportCurvePoint
                {
                    Temperature = g.Key,
                    Speed = (int)Math.Round(g.Average(p => p.Speed))
                })
                .ToList();

            // 确保曲线单调递增
            for (int i = 1; i < buckets.Count; i++)
            {
                if (buckets[i].Speed < buckets[i - 1].Speed)
                {
                    buckets[i].Speed = buckets[i - 1].Speed;
                }
            }

            // 确保起止点
            if (buckets.Count > 0)
            {
                if (buckets[0].Temperature > 20)
                {
                    buckets.Insert(0, new ExportCurvePoint
                    {
                        Temperature = 20,
                        Speed = Math.Max(0, buckets[0].Speed - 10)
                    });
                }

                if (buckets.Last().Temperature < 90)
                {
                    buckets.Add(new ExportCurvePoint
                    {
                        Temperature = 90,
                        Speed = Math.Min(100, buckets.Last().Speed + 10)
                    });
                }
            }

            return buckets;
        }

        /// <summary>
        /// 导出为 CSV 格式。
        /// </summary>
        private string? ExportCsv(List<ExportCurvePoint> curve, string fanId, string sceneName)
        {
            try
            {
                var safeFanId = SanitizeFileName(fanId);
                var safeScene = SanitizeFileName(sceneName);
                var fileName = $"curve_{safeScene}_{safeFanId}_{DateTime.Now:yyyyMMdd}.csv";
                var filePath = Path.Combine(_exportDirectory, fileName);

                var sb = new StringBuilder();
                sb.AppendLine("Temperature_C,Speed_Percent");

                foreach (var point in curve)
                {
                    sb.AppendLine($"{point.Temperature},{point.Speed}");
                }

                File.WriteAllText(filePath, sb.ToString());
                return filePath;
            }
            catch (Exception ex)
            {
                _logAction?.Invoke($"[CurveExport] CSV export failed: {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// 导出为 FanControl Graph 曲线 JSON 格式。
        /// </summary>
        private string? ExportFanControlGraph(List<ExportCurvePoint> curve, string fanId, string sceneName)
        {
            try
            {
                var safeFanId = SanitizeFileName(fanId);
                var safeScene = SanitizeFileName(sceneName);
                var fileName = $"graph_{safeScene}_{safeFanId}_{DateTime.Now:yyyyMMdd}.json";
                var filePath = Path.Combine(_exportDirectory, fileName);

                var graphData = new
                {
                    description = $"AI-generated fan curve for {fanId} in {sceneName} mode",
                    generatedAt = DateTime.Now.ToString("o"),
                    source = "FanControl.AIPlugin",
                    fanId,
                    sceneName,
                    points = curve.Select(p => new
                    {
                        temperature = p.Temperature,
                        speed = p.Speed
                    }).ToArray(),
                    instructions = new
                    {
                        step1 = "Open FanControl and create a new Graph fan curve",
                        step2 = "Select the appropriate temperature source",
                        step3 = "Add the following temperature-speed points to the graph",
                        step4 = "Adjust as needed for your specific hardware"
                    }
                };

                var json = JsonConvert.SerializeObject(graphData, Formatting.Indented);
                File.WriteAllText(filePath, json);
                return filePath;
            }
            catch (Exception ex)
            {
                _logAction?.Invoke($"[CurveExport] Graph export failed: {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// 导出所有场景的曲线摘要。
        /// </summary>
        public string? ExportSummary(List<LearningRecord> records, List<string> fanIds)
        {
            try
            {
                if (!Directory.Exists(_exportDirectory))
                {
                    Directory.CreateDirectory(_exportDirectory);
                }

                var sb = new StringBuilder();
                sb.AppendLine("# FanControl AI - Learned Fan Curves Summary");
                sb.AppendLine($"Generated: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
                sb.AppendLine($"Total data points: {records.Count}");
                sb.AppendLine();

                var sceneGroups = records.GroupBy(r => r.SceneName);

                foreach (var sceneGroup in sceneGroups)
                {
                    sb.AppendLine($"## Scene: {sceneGroup.Key}");
                    sb.AppendLine($"Data points: {sceneGroup.Count()}");
                    sb.AppendLine();
                    sb.AppendLine("| Temperature Range | " + string.Join(" | ", fanIds) + " |");
                    sb.AppendLine("|" + string.Join("|", Enumerable.Repeat("---", fanIds.Count + 1)) + "|");

                    var tempBuckets = sceneGroup
                        .GroupBy(r => ((int)r.Temperatures.Values.DefaultIfEmpty(0).Max() / 10) * 10)
                        .OrderBy(g => g.Key);

                    foreach (var bucket in tempBuckets)
                    {
                        var row = $"| {bucket.Key}-{bucket.Key + 10}°C |";
                        foreach (var fanId in fanIds)
                        {
                            var speeds = bucket
                                .Where(r => r.Speeds.ContainsKey(fanId))
                                .Select(r => r.Speeds[fanId])
                                .ToList();

                            row += speeds.Count > 0
                                ? $" {(int)speeds.Average()}% |"
                                : " N/A |";
                        }
                        sb.AppendLine(row);
                    }

                    sb.AppendLine();
                }

                var summaryPath = Path.Combine(_exportDirectory, $"summary_{DateTime.Now:yyyyMMdd}.md");
                File.WriteAllText(summaryPath, sb.ToString());
                return summaryPath;
            }
            catch (Exception ex)
            {
                _logAction?.Invoke($"[CurveExport] Summary export failed: {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// 获取导出目录路径。
        /// </summary>
        public string GetExportDirectory() => _exportDirectory;

        private static string SanitizeFileName(string name)
        {
            foreach (var c in Path.GetInvalidFileNameChars())
            {
                name = name.Replace(c, '_');
            }
            return name;
        }
    }

    /// <summary>
    /// 导出用曲线数据点（CurveExporter 内部使用）。
    /// </summary>
    public class ExportCurvePoint
    {
        public float Temperature { get; set; }
        public int Speed { get; set; }
    }
}
