using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
#if NET5_0_OR_GREATER
using System.Runtime.Versioning;
#endif

namespace FanControl.AIPlugin
{
    /// <summary>
    /// FanControl AI 插件设置窗口。
    /// 
    /// 在 FanControl 内部显示一个 WinForms 对话框，提供：
    ///  - AI 模型配置（预设选择、API Key、端点、模型名称）
    ///  - 场景模式切换
    ///  - 实时状态监控（温度、转速、AI 状态）
    ///  - 曲线优化控制
    ///  - API 用量统计
    ///  - 日志查看
    /// </summary>
#if NET5_0_OR_GREATER
    [SupportedOSPlatform("windows")]
#endif
    public class SettingsForm : Form
    {
        // 数据源回调
        public Func<AIConfig>? GetConfig;
        public Action<AIConfig>? SaveConfig;
        public Func<Dictionary<string, float>>? GetTemperatures;
        public Func<Dictionary<string, int>>? GetCurrentSpeeds;
        public Func<string>? GetCurrentScene;
        public Action<string>? SwitchScene;
        public Func<PerformanceSummary>? GetPerformance;
        public Func<UsageStats>? GetSessionStats;
        public Func<UsageStats>? GetLifetimeStats;
        public Func<bool>? GetEmergencyStatus;
        public Action? StartOptimization;
        public Action? StopOptimization;
        public Func<bool>? IsOptimizationRunning;
        public Func<string>? GetOptimizationStatus;
        public Func<float>? GetOptimizationProgress;
        public Func<List<string>>? GetRecentLogs;

        // UI 控件
        private TabControl _tabControl = null!;
        private Timer _refreshTimer = null!;

        // 状态页控件
        private Label _lblModelInfo = null!;
        private Label _lblSceneInfo = null!;
        private Label _lblEmergencyStatus = null!;
        private ListView _lvTemperatures = null!;
        private ListView _lvFanSpeeds = null!;
        private Label _lblAIStatus = null!;

        // 配置页控件
        private ComboBox _cboPreset = null!;
        private TextBox _txtApiEndpoint = null!;
        private TextBox _txtApiKey = null!;
        private TextBox _txtModelName = null!;
        private NumericUpDown _nudQueryInterval = null!;
#pragma warning disable CS0414
        private NumericUpDown _nudMaxTokens = null!;
#pragma warning restore CS0414
        private CheckBox _chkEnableCache = null!;
        private CheckBox _chkEnableLearning = null!;
        private CheckBox _chkEnableSystemLoad = null!;
        private ComboBox _cboLanguage = null!;

        // 场景页控件
        private ComboBox _cboScene = null!;
        private Label _lblSceneDescription = null!;

        // 优化页控件
        private Button _btnStartOptimization = null!;
        private Button _btnStopOptimization = null!;
        private ProgressBar _prgOptimization = null!;
        private Label _lblOptimizationStatus = null!;
        private TextBox _txtOptimizationLog = null!;

        // 统计页控件
        private Label _lblSessionCalls = null!;
        private Label _lblSessionTokens = null!;
        private Label _lblSessionCost = null!;
        private Label _lblLifetimeCalls = null!;
        private Label _lblLifetimeTokens = null!;
        private Label _lblLifetimeCost = null!;
        private Label _lblCacheHitRate = null!;
        private Label _lblAvgResponseTime = null!;

        // 日志页控件
        private TextBox _txtLogs = null!;

        public SettingsForm()
        {
            InitializeComponents();
        }

        private void InitializeComponents()
        {
            // 窗口基本设置
            Text = "AI Fan Control - Settings";
            Size = new Size(700, 550);
            MinimumSize = new Size(600, 450);
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.Sizable;
            MaximizeBox = true;
            MinimizeBox = true;
            ShowInTaskbar = false;
            Icon = SystemIcons.Application;

            // Tab 控件
            _tabControl = new TabControl
            {
                Dock = DockStyle.Fill,
                Font = new Font("Segoe UI", 9f)
            };

            // 创建各 Tab 页
            _tabControl.TabPages.Add(CreateStatusTab());
            _tabControl.TabPages.Add(CreateConfigTab());
            _tabControl.TabPages.Add(CreateSceneTab());
            _tabControl.TabPages.Add(CreateOptimizationTab());
            _tabControl.TabPages.Add(CreateStatsTab());
            _tabControl.TabPages.Add(CreateLogTab());

            Controls.Add(_tabControl);

            // 定时刷新
            _refreshTimer = new Timer { Interval = 1000 };
            _refreshTimer.Tick += (s, e) => RefreshData();

            Load += (s, e) =>
            {
                LoadConfigToUI();
                _refreshTimer.Start();
            };

            FormClosing += (s, e) =>
            {
                _refreshTimer.Stop();
                e.Cancel = true;
                Hide();
            };
        }

        #region Tab 页创建

        private TabPage CreateStatusTab()
        {
            var tab = new TabPage("Status");
            var panel = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 5,
                Padding = new Padding(10)
            };
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));

            // 模型信息
            _lblModelInfo = new Label { AutoSize = true, Font = new Font("Segoe UI", 9f, FontStyle.Bold) };
            panel.Controls.Add(CreateGroupBox("Model", _lblModelInfo), 0, 0);

            // 场景信息
            _lblSceneInfo = new Label { AutoSize = true, Font = new Font("Segoe UI", 9f, FontStyle.Bold) };
            panel.Controls.Add(CreateGroupBox("Scene", _lblSceneInfo), 1, 0);

            // 紧急状态
            _lblEmergencyStatus = new Label { AutoSize = true, ForeColor = Color.Green, Font = new Font("Segoe UI", 9f, FontStyle.Bold) };
            _lblAIStatus = new Label { AutoSize = true };
            var statusPanel = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true };
            statusPanel.Controls.Add(_lblEmergencyStatus);
            statusPanel.Controls.Add(_lblAIStatus);
            panel.Controls.Add(CreateGroupBox("Status", statusPanel), 0, 1);
            panel.SetColumnSpan(panel.Controls[panel.Controls.Count - 1], 2);

            // 温度列表
            _lvTemperatures = new ListView
            {
                View = View.Details,
                FullRowSelect = true,
                GridLines = true,
                Dock = DockStyle.Fill,
                Height = 150
            };
            _lvTemperatures.Columns.Add("Sensor", 200);
            _lvTemperatures.Columns.Add("Temperature", 100);
            _lvTemperatures.Columns.Add("Trend", 80);
            panel.Controls.Add(CreateGroupBox("Temperatures", _lvTemperatures), 0, 2);

            // 风扇转速列表
            _lvFanSpeeds = new ListView
            {
                View = View.Details,
                FullRowSelect = true,
                GridLines = true,
                Dock = DockStyle.Fill,
                Height = 150
            };
            _lvFanSpeeds.Columns.Add("Fan", 200);
            _lvFanSpeeds.Columns.Add("Speed", 100);
            panel.Controls.Add(CreateGroupBox("Fan Speeds", _lvFanSpeeds), 1, 2);

            tab.Controls.Add(panel);
            return tab;
        }

        private TabPage CreateConfigTab()
        {
            var tab = new TabPage("Config");
            var panel = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.TopDown,
                AutoScroll = true,
                Padding = new Padding(10),
                WrapContents = false
            };

            // 预设选择
            _cboPreset = new ComboBox { Width = 250, DropDownStyle = ComboBoxStyle.DropDownList };
            _cboPreset.Items.AddRange(new object[] {
                "custom", "openai", "deepseek", "qwen", "zhipu",
                "moonshot", "ollama", "lmstudio", "siliconflow", "groq"
            });
            _cboPreset.SelectedIndexChanged += (s, e) => OnPresetChanged();
            panel.Controls.Add(CreateLabeledControl("Preset:", _cboPreset));

            // API 端点
            _txtApiEndpoint = new TextBox { Width = 400 };
            panel.Controls.Add(CreateLabeledControl("API Endpoint:", _txtApiEndpoint));

            // API Key
            _txtApiKey = new TextBox { Width = 400, UseSystemPasswordChar = true };
            panel.Controls.Add(CreateLabeledControl("API Key:", _txtApiKey));

            // 模型名称
            _txtModelName = new TextBox { Width = 250 };
            panel.Controls.Add(CreateLabeledControl("Model Name:", _txtModelName));

            // 查询间隔
            _nudQueryInterval = new NumericUpDown { Minimum = 5, Maximum = 300, Value = 30, Width = 100 };
            panel.Controls.Add(CreateLabeledControl("Query Interval (s):", _nudQueryInterval));

            // 语言
            _cboLanguage = new ComboBox { Width = 150, DropDownStyle = ComboBoxStyle.DropDownList };
            _cboLanguage.Items.AddRange(new object[] { "zh", "en", "ja" });
            panel.Controls.Add(CreateLabeledControl("Language:", _cboLanguage));

            // 开关选项
            _chkEnableCache = new CheckBox { Text = "Enable Response Cache", AutoSize = true };
            _chkEnableLearning = new CheckBox { Text = "Enable Learning Mode", AutoSize = true };
            _chkEnableSystemLoad = new CheckBox { Text = "Enable System Load Sensing", AutoSize = true };
            panel.Controls.Add(_chkEnableCache);
            panel.Controls.Add(_chkEnableLearning);
            panel.Controls.Add(_chkEnableSystemLoad);

            // 保存按钮
            var btnSave = new Button
            {
                Text = "Save Configuration",
                Width = 150,
                Height = 35,
                BackColor = Color.FromArgb(0, 120, 215),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat
            };
            btnSave.Click += (s, e) => SaveConfigFromUI();
            panel.Controls.Add(btnSave);

            tab.Controls.Add(panel);
            return tab;
        }

        private TabPage CreateSceneTab()
        {
            var tab = new TabPage("Scene");
            var panel = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.TopDown,
                Padding = new Padding(10),
                WrapContents = false
            };

            _cboScene = new ComboBox { Width = 200, DropDownStyle = ComboBoxStyle.DropDownList };
            _cboScene.Items.AddRange(new object[] { "silent", "balanced", "performance", "gaming" });
            panel.Controls.Add(CreateLabeledControl("Current Scene:", _cboScene));

            _lblSceneDescription = new Label { AutoSize = true, MaximumSize = new Size(500, 0) };
            panel.Controls.Add(_lblSceneDescription);

            var btnApplyScene = new Button
            {
                Text = "Apply Scene",
                Width = 120,
                Height = 30,
                BackColor = Color.FromArgb(0, 120, 215),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat
            };
            btnApplyScene.Click += (s, e) =>
            {
                var scene = _cboScene.SelectedItem?.ToString();
                if (!string.IsNullOrEmpty(scene))
                {
                    SwitchScene?.Invoke(scene!);
                    _lblSceneDescription.Text = $"Scene switched to: {scene}";
                }
            };
            panel.Controls.Add(btnApplyScene);

            tab.Controls.Add(panel);
            return tab;
        }

        private TabPage CreateOptimizationTab()
        {
            var tab = new TabPage("Curve Optimizer");
            var panel = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.TopDown,
                Padding = new Padding(10),
                WrapContents = false
            };

            panel.Controls.Add(new Label
            {
                Text = "Curve Optimizer automatically finds the lowest fan speed\n" +
                       "that keeps temperatures stable at each temperature point.",
                AutoSize = true,
                Margin = new Padding(0, 0, 0, 10)
            });

            var btnPanel = new FlowLayoutPanel { FlowDirection = FlowDirection.LeftToRight, AutoSize = true };

            _btnStartOptimization = new Button
            {
                Text = "Start Optimization",
                Width = 140,
                Height = 35,
                BackColor = Color.FromArgb(0, 153, 51),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat
            };
            _btnStartOptimization.Click += (s, e) => StartOptimization?.Invoke();

            _btnStopOptimization = new Button
            {
                Text = "Stop",
                Width = 80,
                Height = 35,
                BackColor = Color.FromArgb(204, 0, 0),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Enabled = false
            };
            _btnStopOptimization.Click += (s, e) => StopOptimization?.Invoke();

            btnPanel.Controls.Add(_btnStartOptimization);
            btnPanel.Controls.Add(_btnStopOptimization);
            panel.Controls.Add(btnPanel);

            _prgOptimization = new ProgressBar { Width = 500, Height = 25 };
            panel.Controls.Add(_prgOptimization);

            _lblOptimizationStatus = new Label { AutoSize = true, Text = "Status: Idle" };
            panel.Controls.Add(_lblOptimizationStatus);

            _txtOptimizationLog = new TextBox
            {
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                Width = 600,
                Height = 200,
                Font = new Font("Consolas", 8.5f)
            };
            panel.Controls.Add(_txtOptimizationLog);

            tab.Controls.Add(panel);
            return tab;
        }

        private TabPage CreateStatsTab()
        {
            var tab = new TabPage("Statistics");
            var panel = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 5,
                Padding = new Padding(10)
            };
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));

            // 会话统计
            var sessionPanel = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true };
            _lblSessionCalls = new Label { AutoSize = true };
            _lblSessionTokens = new Label { AutoSize = true };
            _lblSessionCost = new Label { AutoSize = true };
            sessionPanel.Controls.Add(_lblSessionCalls);
            sessionPanel.Controls.Add(_lblSessionTokens);
            sessionPanel.Controls.Add(_lblSessionCost);
            panel.Controls.Add(CreateGroupBox("Session Stats", sessionPanel), 0, 0);

            // 累计统计
            var lifetimePanel = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true };
            _lblLifetimeCalls = new Label { AutoSize = true };
            _lblLifetimeTokens = new Label { AutoSize = true };
            _lblLifetimeCost = new Label { AutoSize = true };
            lifetimePanel.Controls.Add(_lblLifetimeCalls);
            lifetimePanel.Controls.Add(_lblLifetimeTokens);
            lifetimePanel.Controls.Add(_lblLifetimeCost);
            panel.Controls.Add(CreateGroupBox("Lifetime Stats", lifetimePanel), 1, 0);

            // 性能统计
            var perfPanel = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true };
            _lblCacheHitRate = new Label { AutoSize = true };
            _lblAvgResponseTime = new Label { AutoSize = true };
            perfPanel.Controls.Add(_lblCacheHitRate);
            perfPanel.Controls.Add(_lblAvgResponseTime);
            panel.Controls.Add(CreateGroupBox("Performance", perfPanel), 0, 1);
            panel.SetColumnSpan(panel.Controls[panel.Controls.Count - 1], 2);

            tab.Controls.Add(panel);
            return tab;
        }

        private TabPage CreateLogTab()
        {
            var tab = new TabPage("Logs");
            _txtLogs = new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Both,
                Font = new Font("Consolas", 8.5f),
                WordWrap = false
            };
            tab.Controls.Add(_txtLogs);
            return tab;
        }

        #endregion

        #region 辅助方法

        private GroupBox CreateGroupBox(string title, Control content)
        {
            var gb = new GroupBox
            {
                Text = title,
                Dock = DockStyle.Fill,
                Padding = new Padding(5),
                Font = new Font("Segoe UI", 9f)
            };
            content.Dock = DockStyle.Fill;
            gb.Controls.Add(content);
            return gb;
        }

        private Panel CreateLabeledControl(string labelText, Control control)
        {
            var panel = new FlowLayoutPanel
            {
                FlowDirection = FlowDirection.LeftToRight,
                AutoSize = true,
                Margin = new Padding(0, 3, 0, 3)
            };
            panel.Controls.Add(new Label
            {
                Text = labelText,
                AutoSize = true,
                TextAlign = ContentAlignment.MiddleLeft,
                Margin = new Padding(0, 5, 5, 0)
            });
            panel.Controls.Add(control);
            return panel;
        }

        #endregion

        #region 数据刷新

        private void RefreshData()
        {
            try
            {
                // 状态页
                RefreshStatusTab();

                // 优化页
                RefreshOptimizationTab();

                // 统计页
                RefreshStatsTab();

                // 日志页（仅在日志 Tab 激活时刷新）
                if (_tabControl.SelectedTab?.Text == "Logs")
                {
                    RefreshLogTab();
                }
            }
            catch
            {
                // 忽略刷新错误
            }
        }

        private void RefreshStatusTab()
        {
            var config = GetConfig?.Invoke();
            if (config != null)
            {
                _lblModelInfo.Text = $"{config.ModelName}\n{config.ApiEndpoint}";
            }

            var scene = GetCurrentScene?.Invoke();
            _lblSceneInfo.Text = scene ?? "Unknown";

            var emergency = GetEmergencyStatus?.Invoke() ?? false;
            _lblEmergencyStatus.Text = emergency ? "EMERGENCY MODE" : "Normal";
            _lblEmergencyStatus.ForeColor = emergency ? Color.Red : Color.Green;

            // 温度列表
            var temps = GetTemperatures?.Invoke();
            if (temps != null)
            {
                _lvTemperatures.BeginUpdate();
                _lvTemperatures.Items.Clear();
                foreach (var kvp in temps.Where(t => !t.Key.EndsWith("_trend")).OrderBy(t => t.Key))
                {
                    var item = new ListViewItem(kvp.Key);
                    item.SubItems.Add($"{kvp.Value:F1}°C");

                    // 趋势
                    var trendKey = kvp.Key + "_trend";
                    if (temps.TryGetValue(trendKey, out float trend))
                    {
                        string trendStr;
                        if (trend > 1.0f) trendStr = "Rising Fast";
                        else if (trend > 0.3f) trendStr = "Rising";
                        else if (trend < -1.0f) trendStr = "Falling Fast";
                        else if (trend < -0.3f) trendStr = "Falling";
                        else trendStr = "Stable";
                        item.SubItems.Add(trendStr);
                    }
                    else
                    {
                        item.SubItems.Add("-");
                    }

                    // 颜色标记
                    if (kvp.Value >= 90) item.BackColor = Color.FromArgb(255, 200, 200);
                    else if (kvp.Value >= 75) item.BackColor = Color.FromArgb(255, 240, 200);

                    _lvTemperatures.Items.Add(item);
                }
                _lvTemperatures.EndUpdate();
            }

            // 风扇转速列表
            var speeds = GetCurrentSpeeds?.Invoke();
            if (speeds != null)
            {
                _lvFanSpeeds.BeginUpdate();
                _lvFanSpeeds.Items.Clear();
                foreach (var kvp in speeds.OrderBy(s => s.Key))
                {
                    var item = new ListViewItem(kvp.Key);
                    item.SubItems.Add($"{kvp.Value}%");
                    _lvFanSpeeds.Items.Add(item);
                }
                _lvFanSpeeds.EndUpdate();
            }
        }

        private void RefreshOptimizationTab()
        {
            var isRunning = IsOptimizationRunning?.Invoke() ?? false;
            _btnStartOptimization.Enabled = !isRunning;
            _btnStopOptimization.Enabled = isRunning;

            if (isRunning)
            {
                var progress = GetOptimizationProgress?.Invoke() ?? 0;
                _prgOptimization.Value = Math.Min(100, (int)progress);
                _lblOptimizationStatus.Text = GetOptimizationStatus?.Invoke() ?? "Running...";
            }
        }

        private void RefreshStatsTab()
        {
            var session = GetSessionStats?.Invoke();
            if (session != null)
            {
                _lblSessionCalls.Text = $"Calls: {session.TotalCalls} (Success: {session.SuccessfulCalls})";
                _lblSessionTokens.Text = $"Tokens: {session.TotalInputTokens} in / {session.TotalOutputTokens} out";
                _lblSessionCost.Text = $"Avg Response: {session.AverageResponseTimeMs:F0}ms";
            }

            var lifetime = GetLifetimeStats?.Invoke();
            if (lifetime != null)
            {
                _lblLifetimeCalls.Text = $"Calls: {lifetime.TotalCalls} (Success: {lifetime.SuccessfulCalls})";
                _lblLifetimeTokens.Text = $"Tokens: {lifetime.TotalInputTokens} in / {lifetime.TotalOutputTokens} out";
                _lblLifetimeCost.Text = $"Success Rate: {lifetime.SuccessRate:F1}%";
            }

            var perf = GetPerformance?.Invoke();
            if (perf != null)
            {
                var cacheRate = perf.TotalQueries > 0 ? (double)perf.CacheHitQueries / perf.TotalQueries * 100 : 0;
                _lblCacheHitRate.Text = $"Cache Hit Rate: {cacheRate:F1}%";
                _lblAvgResponseTime.Text = $"Avg Response Time: {perf.AverageResponseTimeMs:F0}ms";
            }
        }

        private void RefreshLogTab()
        {
            var logs = GetRecentLogs?.Invoke();
            if (logs != null && logs.Count > 0)
            {
                var logText = string.Join("\n", logs);
                if (_txtLogs.Text != logText)
                {
                    _txtLogs.Text = logText;
                    _txtLogs.SelectionStart = _txtLogs.TextLength;
                    _txtLogs.ScrollToCaret();
                }
            }
        }

        #endregion

        #region 配置加载/保存

        private void LoadConfigToUI()
        {
            var config = GetConfig?.Invoke();
            if (config == null) return;

            _cboPreset.SelectedItem = string.IsNullOrWhiteSpace(config.Preset) ? "custom" : config.Preset;
            _txtApiEndpoint.Text = config.ApiEndpoint;
            _txtApiKey.Text = config.ApiKey;
            _txtModelName.Text = config.ModelName;
            _nudQueryInterval.Value = Math.Max(5, Math.Min(300, config.QueryIntervalSeconds));
            _cboLanguage.SelectedItem = config.Language ?? "zh";
            _chkEnableCache.Checked = config.EnableCache;
            _chkEnableLearning.Checked = config.EnableLearning;
            _chkEnableSystemLoad.Checked = config.EnableSystemLoad;
        }

        private void SaveConfigFromUI()
        {
            try
            {
                var config = GetConfig?.Invoke() ?? new AIConfig();

                config.Preset = _cboPreset.SelectedItem?.ToString() ?? "custom";
                config.ApiEndpoint = _txtApiEndpoint.Text;
                config.ApiKey = _txtApiKey.Text;
                config.ModelName = _txtModelName.Text;
                config.QueryIntervalSeconds = (int)_nudQueryInterval.Value;
                config.Language = _cboLanguage.SelectedItem?.ToString() ?? "zh";
                config.EnableCache = _chkEnableCache.Checked;
                config.EnableLearning = _chkEnableLearning.Checked;
                config.EnableSystemLoad = _chkEnableSystemLoad.Checked;

                SaveConfig?.Invoke(config);

                MessageBox.Show(
                    "Configuration saved successfully!\nSome changes may require restarting FanControl.",
                    "AI Fan Control",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    $"Failed to save configuration:\n{ex.Message}",
                    "Error",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
            }
        }

        private void OnPresetChanged()
        {
            var preset = _cboPreset.SelectedItem?.ToString();
            if (string.IsNullOrEmpty(preset) || preset == "custom") return;

            var presetInfo = ModelPresets.GetPreset(preset!);
            if (presetInfo != null)
            {
                _txtApiEndpoint.Text = presetInfo.ApiEndpoint;
                _txtModelName.Text = presetInfo.DefaultModel;
                if (!presetInfo.RequiresApiKey)
                {
                    _txtApiKey.Text = "";
                }
            }
        }

        #endregion

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _refreshTimer?.Stop();
                _refreshTimer?.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
