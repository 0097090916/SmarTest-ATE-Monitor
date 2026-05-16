using System;
using System.Collections.Generic;
using System.IO;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Input;
using Microsoft.Win32;
using ClosedXML.Excel;
using Microsoft.Extensions.Options;
using Secs4Net;
using IOPath = System.IO.Path;

namespace SmarTestUI
{
    public enum TestStage
    {
        None = 0,
        OpenShort = 1,
        ElectricalParameter = 2,
        Functional = 3
    }

    public enum BinCode
    {
        NormalPass = 1,
        ParametricFail = 2,
        ContactFail = 3,
        FunctionalFail = 4,
        StrongPass = 5,
        MarginalPass = 6
    }

    public enum SuspectType
    {
        None = 0,
        Product = 1,
        Environment = 2,
        Contact = 3,
        Measurement = 4,
        Function = 5,
        Process = 6
    }

    public enum OnlineAction
    {
        LogOnly = 0,
        Warning = 1,
        Pause = 2,
        Stop = 3
    }

    public class BinDecision
    {
        public TestStage Stage { get; set; } = TestStage.None;
        public BinCode BinCode { get; set; } = BinCode.NormalPass;
        public string BinName { get; set; } = string.Empty;
        public bool IsPass { get; set; }
        public SuspectType SuspectType { get; set; } = SuspectType.None;
        public OnlineAction OnlineAction { get; set; } = OnlineAction.LogOnly;
        public string ErrorCode { get; set; } = "NONE";
        public string Message { get; set; } = string.Empty;
    }

    public class TestRecord
    {
        public int Sequence { get; set; }
        public DateTime TestTime { get; set; }

        public TestStage Stage { get; set; } = TestStage.None;
        public BinCode BinCode { get; set; } = BinCode.NormalPass;
        public string BinName { get; set; } = string.Empty;

        public SuspectType SuspectType { get; set; } = SuspectType.None;
        public OnlineAction OnlineAction { get; set; } = OnlineAction.LogOnly;

        public double CurrentVal { get; set; }
        public bool IsPass { get; set; }

        public double CumulativeYield { get; set; }
        public double RollingYield { get; set; }

        public double CycleTimeMs { get; set; }

        public double HealthScore { get; set; } = 100.0;
        public double DriftOffsetMa { get; set; }

        public string ErrorCode { get; set; } = "NONE";
        public string StageDetail { get; set; } = string.Empty;
    }

    public partial class MainWindow : Window
    {
        public enum ControlMode
        {
            OFFLINE,
            LOCAL,
            REMOTE
        }

        private ISecsGem? _secsGem;
        private ISecsConnection? _connector;
        private CancellationTokenSource? _connectionCts;

        private readonly CancellationTokenSource _appCts = new CancellationTokenSource();
        private readonly ManualResetEventSlim _workGate = new ManualResetEventSlim(false);
        private CancellationTokenSource _motionCts = new CancellationTokenSource();

        private readonly Random _random = new Random();

        private ControlMode _currentMode = ControlMode.LOCAL;

        private string _activeRecipe = "DEFAULT_V1";
        private double _currentLcl = 0.00;
        private double _currentUcl = 8.50;

        private bool _isAutoRunning;
        private bool _isPaused;
        private bool _isFaulted;
        private bool _isAlarming;
        private bool _isHsmsSelected;

        private bool _isDriftEnabled;
        private double _driftOffsetMa;

        private double _currentHealthScore = 100.0;

        private bool _healthWarningRaised;
        private bool _bin6WarningRaised;
        private bool _parametricWarningRaised;
        private bool _functionalWarningRaised;

        private int _consecutiveContactFailCount;
        private int _consecutiveParametricFailCount;
        private int _consecutiveFunctionalFailCount;

        private int _passCount;
        private int _failCount;
        private int _consecutiveFailCount;
        private double _lastCurrent;
        private string _lastResult = "--";
        private double _lastCycleTimeMs;

        private readonly List<TestRecord> _yieldHistory = new List<TestRecord>();

        private enum LogViewFilter
        {
            All,
            Test,
            Hsms,
            Alarm
        }

        private enum ChartRangeMode
        {
            Last100,
            Last1000,
            Last10000,
            All
        }

        private enum AppLanguage
        {
            Chinese,
            English
        }

        private class UiLogEntry
        {
            public string Text { get; set; } = string.Empty;
            public Brush Brush { get; set; } = Brushes.White;
            public LogViewFilter Category { get; set; } = LogViewFilter.All;
        }

        private readonly List<UiLogEntry> _uiLogs = new List<UiLogEntry>();
        private LogViewFilter _currentLogFilter = LogViewFilter.All;
        private ChartRangeMode _chartRangeMode = ChartRangeMode.Last100;
        private AppLanguage _currentLanguage = AppLanguage.Chinese;
        private string _lastReportPath = string.Empty;
        private string _reportOutputFolder = string.Empty;
        private bool _isUiInitialized;

        private readonly List<Point> _visibleChartPoints = new List<Point>();
        private readonly List<double> _visibleChartValues = new List<double>();
        private double _chartLeft;
        private double _chartTop;
        private double _chartWidth;
        private double _chartHeight;
        private double _chartMinY;
        private double _chartMaxY;

        private readonly string _settingsFolder = IOPath.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "SmarTestUI");

        private readonly string _settingsFile = IOPath.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "SmarTestUI",
            "settings.txt");

        private const int MaxLogLines = 500;

        private const int RollingYieldWindow = 30;
        private const int TrendSlopePointCount = 20;

        private const double DriftStepMa = 0.025;
        private const double MaxDriftOffsetMa = 2.8;

        private double _healthScoreWarningThreshold = 90.0;
        private double _healthScorePauseThreshold = 75.0;

        private int _contactFailPauseCount = 5;
        private int _contactFailStopCount = 8;

        private int _functionalFailWarningCount = 3;
        private int _parametricFailWarningCount = 3;

        private int _bin6RatioWindow = 30;
        private double _bin6RatioWarningThreshold = 45.0;

        private const int HealthBaselineWindow = 100;
        private const double ContactHealthTolerancePercent = 4.0;
        private const double MarginalHealthTolerancePercent = 6.0;

        private const string SimulationModeName = "Yield_UAT";
        private double _targetYieldPercent = 65.0;

        private double _bin2RiskRate = 30.0;
        private double _bin3RiskRate = 5.0;
        private double _bin4RiskRate = 10.0;
        private double _bin6RiskRate = 45.0;
        private int _maxConsecutiveFailLimit = 8;
        private double _lotRejectYieldLimit = 30.0;

        public MainWindow()
        {
            InitializeComponent();
            _isUiInitialized = true;
            ConfigureCopyableLog();
            ConfigureLogFilterButtons();
            ConfigureChartRangeButtons();
            ConfigureFooterDisplay();
            LoadAppSettings();
            PopulateConfigPanel();
            ApplyConfigToHeader();
            ApplyLanguage();

            InitializeSecsGem();
            ResetCounters();
            UpdateStateText("IDLE", Brushes.Gold, "设备空闲。LOCAL 可手动开始；REMOTE 等待 Host 指令。");
            UpdateButtons();
            RefreshMetrics();
            RefreshFooter();

            StartWorkerLoop();
        }

        private void StartWorkerLoop()
        {
            _ = Task.Run(async () =>
            {
                while (!_appCts.IsCancellationRequested)
                {
                    try
                    {
                        _workGate.Wait(_appCts.Token);

                        if (_appCts.IsCancellationRequested)
                        {
                            break;
                        }

                        if (!_isAutoRunning || _isPaused || _isFaulted || _isAlarming)
                        {
                            _workGate.Reset();
                            continue;
                        }

                        await RunSingleTestLogicAsync(_motionCts.Token);
                        await Task.Delay(800, _motionCts.Token);
                    }
                    catch (OperationCanceledException)
                    {
                        if (!_appCts.IsCancellationRequested)
                        {
                            AppendLog("[SYSTEM] 动作令牌已取消，当前测试循环被中断。", Brushes.Gold);
                        }
                    }
                    catch (Exception ex)
                    {
                        AppendLog("[ERROR] 自动测试线程异常：" + ex.Message, Brushes.Red);
                    }
                }
            });
        }

        #region Button Events

        private void BtnConnect_Click(object sender, RoutedEventArgs e)
        {
            if (_connector == null)
            {
                AppendLog("[HSMS] 连接器尚未初始化。", Brushes.Red);
                return;
            }

            if (_isHsmsSelected)
            {
                AppendLog("[HSMS] 当前已经处于 Selected/Connected 状态。", Brushes.Gold);
                return;
            }

            try
            {
                _connectionCts?.Cancel();
                _connectionCts = new CancellationTokenSource();

                AppendLog("[HSMS] 正在尝试连接 127.0.0.1:5000。请确认 SwingSecsSimulator 已启动。", Brushes.Gold);
                TxtHsmsStatus.Text = "Connecting";
                TxtHsmsStatus.Foreground = Brushes.Gold;
                statusLed.Fill = Brushes.Gold;

                _connector.Start(_connectionCts.Token);
            }
            catch (Exception ex)
            {
                AppendLog("[HSMS] 建立通讯失败：" + ex.Message, Brushes.Red);
                TxtHsmsStatus.Text = "Error";
                TxtHsmsStatus.Foreground = Brushes.Red;
                statusLed.Fill = Brushes.Red;
            }
        }

        private void BtnAutoRun_Click(object sender, RoutedEventArgs e)
        {
            StartLot("LOCAL");
        }

        private void BtnStop_Click(object sender, RoutedEventArgs e)
        {
            StopLot("LOCAL");
        }

        private void BtnPause_Click(object sender, RoutedEventArgs e)
        {
            TogglePause("LOCAL");
        }

        private void BtnDrift_Click(object sender, RoutedEventArgs e)
        {
            _isDriftEnabled = !_isDriftEnabled;

            if (_isDriftEnabled)
            {
                AppendLog("[DRIFT] 已开启测量漂移注入。电气参数会缓慢向 UCL 方向漂移，用于测试 Bin6 / Bin2。", Brushes.MediumPurple);
            }
            else
            {
                AppendLog("[DRIFT] 已关闭测量漂移注入。当前累计漂移量：" + _driftOffsetMa.ToString("F2") + " mA。", Brushes.MediumPurple);
            }

            UpdateButtons();
            RefreshFooter();
        }

        private void BtnEStop_Click(object sender, RoutedEventArgs e)
        {
            TriggerEStop("LOCAL");
        }

        private void BtnReset_Click(object sender, RoutedEventArgs e)
        {
            ResetFault("LOCAL");
        }

        private void BtnAnalyze_Click(object sender, RoutedEventArgs e)
        {
            if (_yieldHistory.Count == 0)
            {
                AppendLog("[REPORT] 当前没有测试数据可供分析。", Brushes.Gold);
                return;
            }

            try
            {
                string path = SaveOfflineAnalysisExcel();
                _lastReportPath = path;
                string summary = BuildOfflinePopupSummary(path);

                RefreshOfflineAnalysisPanel();

                AppendLog("[REPORT] Excel Offline Analysis Report 已保存：" + path, Brushes.LightGreen);

                MessageBox.Show(
                    summary,
                    "Excel Offline Analysis Report",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                AppendLog("[REPORT] Excel 报表生成失败：" + ex.Message, Brushes.Red);
                MessageBox.Show(
                    "Excel 报表生成失败：" + Environment.NewLine + ex.Message,
                    "Excel Offline Analysis Report",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }

        private void BtnExportCsv_Click(object sender, RoutedEventArgs e)
        {
            if (_yieldHistory.Count == 0)
            {
                AppendLog("[CSV] 当前没有测试数据可导出。", Brushes.Gold);
                return;
            }

            string csv = BuildCsv();
            string path = SaveTextFile(csv, "TestResults", ".csv");

            AppendLog("[CSV] 测试数据已导出：" + path, Brushes.LightGreen);

            MessageBox.Show(
                T("CSV 已导出：", "CSV exported:") + Environment.NewLine + path,
                T("导出完成", "Export Complete"),
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }

        private void BtnResetReportFolder_Click(object sender, RoutedEventArgs e)
        {
            _reportOutputFolder = GetDefaultReportFolder();

            if (TxtReportFolder != null)
            {
                TxtReportFolder.Text = _reportOutputFolder;
            }

            SaveAppSettings();
            AppendLog("[SYSTEM] 报表保存目录已恢复默认：" + _reportOutputFolder, Brushes.LightGray);
        }

        private void BtnBrowseReportFolder_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                OpenFolderDialog dialog = new OpenFolderDialog
                {
                    Title = IsChinese ? "选择 Excel / CSV 保存目录" : "Select Excel / CSV export folder",
                    InitialDirectory = GetReportOutputFolder()
                };

                if (dialog.ShowDialog(this) == true)
                {
                    _reportOutputFolder = dialog.FolderName;

                    if (TxtReportFolder != null)
                    {
                        TxtReportFolder.Text = _reportOutputFolder;
                    }

                    SaveAppSettings();
                    AppendLog("[SYSTEM] 报表保存目录已设置为：" + _reportOutputFolder, Brushes.LightGray);
                }
            }
            catch (Exception ex)
            {
                AppendLog("[SYSTEM] 选择保存目录失败：" + ex.Message, Brushes.Gold);
                MessageBox.Show(
                    T("选择保存目录失败：", "Failed to select export folder:") + Environment.NewLine + ex.Message,
                    T("导出目录", "Export Folder"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
        }


        private void BtnOpenReportFolder_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                string folder = GetReportOutputFolder();

                ProcessStartInfo psi = new ProcessStartInfo
                {
                    FileName = folder,
                    UseShellExecute = true
                };

                Process.Start(psi);
                AppendLog("[SYSTEM] 已打开报表保存目录：" + folder, Brushes.LightGray);
            }
            catch (Exception ex)
            {
                AppendLog("[SYSTEM] 打开保存目录失败：" + ex.Message, Brushes.Gold);
                MessageBox.Show(
                    T("打开保存目录失败：", "Failed to open export folder:") + Environment.NewLine + ex.Message,
                    T("导出目录", "Export Folder"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
        }

        private void BtnClearLog_Click(object sender, RoutedEventArgs e)
        {
            _uiLogs.Clear();
            LogListBox.Items.Clear();
            AppendLog("[SYSTEM] 日志已清空。", Brushes.White);
        }

        private void CmbControlMode_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!IsLoaded || cmbControlMode.SelectedItem == null)
            {
                return;
            }

            ComboBoxItem? item = cmbControlMode.SelectedItem as ComboBoxItem;
            string selectedText = item?.Content?.ToString() ?? "OFFLINE";

            if (Enum.TryParse(selectedText, out ControlMode mode))
            {
                _currentMode = mode;
                AppendLog("[SYSTEM] 控制权限切换为：" + _currentMode, Brushes.Gold);
                UpdateButtons();
                RefreshFooter();
            }
        }


        private void CmbLanguage_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_isUiInitialized || cmbLanguage == null)
            {
                return;
            }

            _currentLanguage = cmbLanguage.SelectedIndex == 1 ? AppLanguage.English : AppLanguage.Chinese;
            ApplyLanguage();
        }

        private void ChartCanvas_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            DrawCurve();
        }

        #endregion

        #region Local State Machine

        private bool CanStartLot()
        {
            if (_currentMode == ControlMode.OFFLINE)
            {
                AppendLog("[STATE] OFFLINE 模式不允许开始测试。", Brushes.Gold);
                return false;
            }

            if (_currentMode == ControlMode.REMOTE)
            {
                AppendLog("[STATE] 当前是 REMOTE，本地 START 按钮被锁定，请由 Host 下发 S2F41 START。", Brushes.Gold);
                return false;
            }

            if (_isFaulted || _isAlarming)
            {
                AppendLog("[STATE] 当前存在 ALARM / E-STOP，请先 RESET。", Brushes.Red);
                return false;
            }

            if (_isAutoRunning)
            {
                AppendLog("[STATE] 当前已经在运行中。", Brushes.Gold);
                return false;
            }

            return true;
        }

        private void StartLot(string source)
        {
            if (source == "LOCAL" && !CanStartLot())
            {
                UpdateButtons();
                return;
            }

            if (source == "HOST")
            {
                if (_currentMode != ControlMode.REMOTE)
                {
                    AppendLog("[REMOTE] 拒绝 START：当前不是 REMOTE 模式。", Brushes.Gold);
                    return;
                }

                if (_isFaulted || _isAlarming || _isAutoRunning)
                {
                    AppendLog("[REMOTE] 拒绝 START：当前状态不允许启动。", Brushes.Gold);
                    return;
                }
            }

            ResetCounters();

            _isAutoRunning = true;
            _isPaused = false;
            _isFaulted = false;
            _isAlarming = false;

            brdAlarm.Visibility = Visibility.Collapsed;

            UpdateStateText("RUNNING", Brushes.LimeGreen, "设备正在自动连测。流程：Open/Short → Electrical → Functional。");
            AppendLog(">>> [AUTO] 连测批次开始，数据重新计数。Source=" + source, Brushes.LimeGreen);

            _workGate.Set();

            UpdateButtons();
            RefreshMetrics();
            RefreshFooter();
        }

        private void StopLot(string source)
        {
            if (source == "LOCAL" && _currentMode == ControlMode.REMOTE)
            {
                AppendLog("[STATE] 当前是 REMOTE，本地 STOP 按钮被锁定，请由 Host 下发 S2F41 STOP。", Brushes.Gold);
                return;
            }

            if (!_isAutoRunning && !_isPaused)
            {
                AppendLog("[STATE] 当前没有正在运行或暂停的批次。", Brushes.Gold);
                return;
            }

            _isAutoRunning = false;
            _isPaused = false;

            _workGate.Reset();

            ClearNonFatalWarningBanner();

            UpdateStateText("IDLE", Brushes.Gold, "批次已正常结束。数据已保留，可以生成报表或导出 CSV。");
            AppendLog(">>> [AUTO] 批次测试结束 STOP。Source=" + source, Brushes.White);

            UpdateButtons();
            RefreshMetrics();
            RefreshFooter();
        }

        private void TogglePause(string source)
        {
            if (source == "LOCAL" && _currentMode == ControlMode.REMOTE)
            {
                AppendLog("[STATE] 当前是 REMOTE，本地 PAUSE/RESUME 按钮被锁定，请由 Host 控制。", Brushes.Gold);
                return;
            }

            if (!_isAutoRunning)
            {
                AppendLog("[STATE] 当前没有正在运行的批次，不能暂停。", Brushes.Gold);
                return;
            }

            if (_isFaulted || _isAlarming)
            {
                AppendLog("[STATE] 报警状态下不能暂停/继续，请先 RESET。", Brushes.Red);
                return;
            }

            _isPaused = !_isPaused;

            if (_isPaused)
            {
                _workGate.Reset();
                UpdateStateText("PAUSED", Brushes.Cyan, "测试已挂起。可以继续测试，也可以正常 STOP。");
                AppendLog("[SYSTEM] 循环已挂起 PAUSED。Source=" + source, Brushes.Gold);
            }
            else
            {
                UpdateStateText("RUNNING", Brushes.LimeGreen, "测试已从 PAUSED 恢复到 RUNNING。");
                AppendLog("[SYSTEM] 循环恢复 RESUME。Source=" + source, Brushes.LimeGreen);
                _workGate.Set();
            }

            UpdateButtons();
            RefreshFooter();
        }

        private void TriggerEStop(string source)
        {
            if (_isFaulted)
            {
                AppendLog("[E-STOP] 当前已经处于 E-STOP 状态。", Brushes.Gold);
                return;
            }

            _isAutoRunning = false;
            _isPaused = false;
            _isFaulted = true;

            _workGate.Reset();
            _motionCts.Cancel();

            brdAlarm.Visibility = Visibility.Visible;
            txtAlarm.Text = "E999 / EMERGENCY STOP" + Environment.NewLine + "软件急停已触发，动作令牌已取消。";

            UpdateStateText("E-STOP", Brushes.Red, "软件急停已触发。确认安全后执行 RESET。");
            AppendLog("[E-STOP] 软件急停触发。Source=" + source, Brushes.Red);

            _ = SendAlarmAsync(999, "EMERGENCY STOP");

            UpdateButtons();
            RefreshFooter();
        }

        private void ResetFault(string source)
        {
            if (!_isFaulted && !_isAlarming)
            {
                AppendLog("[RESET] 当前没有 ALARM / E-STOP 需要复位。", Brushes.Gold);
                return;
            }

            _isFaulted = false;
            _isAlarming = false;
            _isAutoRunning = false;
            _isPaused = false;
            _consecutiveFailCount = 0;

            _workGate.Reset();

            _motionCts.Dispose();
            _motionCts = new CancellationTokenSource();

            brdAlarm.Visibility = Visibility.Collapsed;

            UpdateStateText("IDLE", Brushes.Gold, "报警/急停已复位。数据保留，可以导出，也可以开始新批次。");
            AppendLog("[RESET] 故障复位完成。Source=" + source, Brushes.White);

            UpdateButtons();
            RefreshMetrics();
            RefreshFooter();
        }

        #endregion

        #region Test Logic And Online Monitor

        private async Task RunSingleTestLogicAsync(CancellationToken token)
        {
            DateTime start = DateTime.Now;
            int nextSequence = 0;

            Dispatcher.Invoke(() =>
            {
                nextSequence = TotalCount + 1;
                UpdateStateText("RUNNING", Brushes.LimeGreen, "当前步骤：1/3 Open / Short Test。");
            });

            BinCode plannedBin = ChooseTargetBinCode();

            await Task.Delay(180, token);

            BinDecision openShortDecision = SimulateOpenShortTest(plannedBin);

            if (!openShortDecision.IsPass)
            {
                DateTime end = DateTime.Now;
                double cycleMs = (end - start).TotalMilliseconds;

                await FinishChipAsync(
                    sequence: nextSequence,
                    currentMa: 0,
                    decision: openShortDecision,
                    cycleMs: cycleMs,
                    stageDetail: "Open/Short=FAIL; Electrical=SKIP; Functional=SKIP");

                return;
            }

            Dispatcher.Invoke(() =>
            {
                UpdateStateText("RUNNING", Brushes.LimeGreen, "当前步骤：2/3 Electrical Parameter Test。");
            });

            await Task.Delay(260, token);

            double current = GenerateCurrent(plannedBin);
            BinDecision electricalDecision = ClassifyElectricalBin(current);

            if (!electricalDecision.IsPass)
            {
                DateTime end = DateTime.Now;
                double cycleMs = (end - start).TotalMilliseconds;

                await FinishChipAsync(
                    sequence: nextSequence,
                    currentMa: current,
                    decision: electricalDecision,
                    cycleMs: cycleMs,
                    stageDetail: "Open/Short=PASS; Electrical=FAIL; Functional=SKIP");

                return;
            }

            Dispatcher.Invoke(() =>
            {
                UpdateStateText("RUNNING", Brushes.LimeGreen, "当前步骤：3/3 Functional Test。");
            });

            await Task.Delay(220, token);

            BinDecision functionalDecision = SimulateFunctionalTest(plannedBin);

            if (!functionalDecision.IsPass)
            {
                DateTime end = DateTime.Now;
                double cycleMs = (end - start).TotalMilliseconds;

                await FinishChipAsync(
                    sequence: nextSequence,
                    currentMa: current,
                    decision: functionalDecision,
                    cycleMs: cycleMs,
                    stageDetail: "Open/Short=PASS; Electrical=PASS; Functional=FAIL");

                return;
            }

            DateTime finalEnd = DateTime.Now;
            double finalCycleMs = (finalEnd - start).TotalMilliseconds;

            await FinishChipAsync(
                sequence: nextSequence,
                currentMa: current,
                decision: electricalDecision,
                cycleMs: finalCycleMs,
                stageDetail: "Open/Short=PASS; Electrical=PASS; Functional=PASS");
        }

        private BinCode ChooseTargetBinCode()
        {
            int nextTotal = _yieldHistory.Count + 1;

            double bestScore = double.MinValue;
            BinCode selected = BinCode.NormalPass;

            foreach ((BinCode bin, double targetRate) in GetTargetBinRates())
            {
                int actual = _yieldHistory.Count(x => x.BinCode == bin);
                double expected = targetRate * nextTotal;

                // expected - actual 越大，说明这个 Bin 当前越缺。
                // 加一点极小随机值，避免完全固定模式，但目标比例仍然稳定。
                double score = expected - actual + _random.NextDouble() * 0.03;

                if (score > bestScore)
                {
                    bestScore = score;
                    selected = bin;
                }
            }

            return selected;
        }

        private async Task FinishChipAsync(int sequence, double currentMa, BinDecision decision, double cycleMs, string stageDetail)
        {
            bool isPass = decision.IsPass;

            Dispatcher.Invoke(() =>
            {
                if (isPass)
                {
                    _passCount++;
                    _consecutiveFailCount = 0;
                    _lastResult = "PASS";
                }
                else
                {
                    _failCount++;
                    _consecutiveFailCount++;
                    _lastResult = "FAIL";
                }

                _lastCurrent = currentMa;
                _lastCycleTimeMs = cycleMs;

                int total = TotalCount;
                double cumulativeYield = total == 0 ? 0 : _passCount * 100.0 / total;
                double rollingYield = CalculateLatestRollingYield();

                TestRecord record = new TestRecord
                {
                    Sequence = total,
                    TestTime = DateTime.Now,

                    Stage = decision.Stage,
                    BinCode = decision.BinCode,
                    BinName = decision.BinName,
                    SuspectType = decision.SuspectType,
                    OnlineAction = decision.OnlineAction,

                    CurrentVal = currentMa,
                    IsPass = isPass,
                    CumulativeYield = cumulativeYield,
                    RollingYield = rollingYield,
                    CycleTimeMs = cycleMs,
                    HealthScore = _currentHealthScore,
                    DriftOffsetMa = _driftOffsetMa,
                    ErrorCode = decision.ErrorCode,
                    StageDetail = stageDetail
                };

                _yieldHistory.Add(record);

                UpdateConsecutiveBinCounters(record);
                UpdateHealthScoreFromRecord(record);

                OnlineAction finalAction = CheckOnlineMonitor(record);
                record.OnlineAction = finalAction;

                Brush logBrush = GetBinBrush(decision);

                AppendLog(
                    $"[TEST] SN{sequence:000000} | Stage={record.Stage} | Bin={(int)record.BinCode} {record.BinName} | Result={(record.IsPass ? "PASS" : "FAIL")} | Current={currentMa:F2} mA | Health={record.HealthScore:F1} | Suspect={record.SuspectType} | Action={record.OnlineAction} | {stageDetail}",
                    logBrush);

                RefreshMetrics();
                RefreshWorkflowAndBinMonitor();
                RefreshOfflineAnalysisPanel();
                DrawCurve();
                RefreshFooter();
            });

            await SendEventReportAsync(currentMa, isPass ? "PASS" : "FAIL");
        }

        private BinDecision SimulateOpenShortTest(BinCode plannedBin)
        {
            if (plannedBin == BinCode.ContactFail)
            {
                return new BinDecision
                {
                    Stage = TestStage.OpenShort,
                    BinCode = BinCode.ContactFail,
                    BinName = "Contact Fail",
                    IsPass = false,
                    SuspectType = SuspectType.Contact,
                    OnlineAction = OnlineAction.Warning,
                    ErrorCode = "ERR_OPEN_SHORT_CONTACT",
                    Message = "Open/Short 测试失败，优先怀疑探针、夹具、Socket 或接触环境。"
                };
            }

            return new BinDecision
            {
                Stage = TestStage.OpenShort,
                BinCode = BinCode.NormalPass,
                BinName = "OpenShort Pass",
                IsPass = true,
                SuspectType = SuspectType.None,
                OnlineAction = OnlineAction.LogOnly,
                ErrorCode = "NONE",
                Message = "Open/Short 测试通过。"
            };
        }

        private BinDecision ClassifyElectricalBin(double currentMa)
        {
            const double strongLow = 5.30;
            const double strongHigh = 5.80;

            const double normalLow = 5.00;
            const double normalHigh = 6.20;

            if (currentMa >= strongLow && currentMa <= strongHigh)
            {
                return new BinDecision
                {
                    Stage = TestStage.ElectricalParameter,
                    BinCode = BinCode.StrongPass,
                    BinName = "Strong Pass",
                    IsPass = true,
                    SuspectType = SuspectType.None,
                    OnlineAction = OnlineAction.LogOnly,
                    ErrorCode = "NONE",
                    Message = "电流位于理想测量区间。"
                };
            }

            if (currentMa >= normalLow && currentMa <= normalHigh)
            {
                return new BinDecision
                {
                    Stage = TestStage.ElectricalParameter,
                    BinCode = BinCode.NormalPass,
                    BinName = "Normal Pass",
                    IsPass = true,
                    SuspectType = SuspectType.None,
                    OnlineAction = OnlineAction.LogOnly,
                    ErrorCode = "NONE",
                    Message = "电流位于正常稳定区间。"
                };
            }

            if (currentMa >= _currentLcl && currentMa <= _currentUcl)
            {
                return new BinDecision
                {
                    Stage = TestStage.ElectricalParameter,
                    BinCode = BinCode.MarginalPass,
                    BinName = "Marginal Pass",
                    IsPass = true,
                    SuspectType = SuspectType.Measurement,
                    OnlineAction = OnlineAction.LogOnly,
                    ErrorCode = "MARGINAL_PASS",
                    Message = "产品通过，但电流偏离正常稳定区，进入设备健康趋势观察。"
                };
            }

            return new BinDecision
            {
                Stage = TestStage.ElectricalParameter,
                BinCode = BinCode.ParametricFail,
                BinName = "Parametric Fail",
                IsPass = false,
                SuspectType = SuspectType.Product,
                OnlineAction = OnlineAction.LogOnly,
                ErrorCode = currentMa > _currentUcl ? "ERR_HIGH_CURRENT" : "ERR_LOW_CURRENT",
                Message = "电气参数超出产品规格。Online 阶段先记录，不直接判定设备异常。"
            };
        }

        private BinDecision SimulateFunctionalTest(BinCode plannedBin)
        {
            if (plannedBin == BinCode.FunctionalFail)
            {
                return new BinDecision
                {
                    Stage = TestStage.Functional,
                    BinCode = BinCode.FunctionalFail,
                    BinName = "Functional Fail",
                    IsPass = false,
                    SuspectType = SuspectType.Function,
                    OnlineAction = OnlineAction.LogOnly,
                    ErrorCode = "ERR_FUNCTION_IO",
                    Message = "功能测试失败。Online 阶段先记录，后续 Offline 分析功能失败分布。"
                };
            }

            return new BinDecision
            {
                Stage = TestStage.Functional,
                BinCode = BinCode.NormalPass,
                BinName = "Function Pass",
                IsPass = true,
                SuspectType = SuspectType.None,
                OnlineAction = OnlineAction.LogOnly,
                ErrorCode = "NONE",
                Message = "功能测试通过。"
            };
        }

        private double GenerateCurrent(BinCode plannedBin)
        {
            double driftOffset = 0;

            if (_isDriftEnabled)
            {
                _driftOffsetMa = Math.Min(MaxDriftOffsetMa, _driftOffsetMa + DriftStepMa);
                driftOffset = _driftOffsetMa;
            }

            if (plannedBin == BinCode.ParametricFail)
            {
                // 普通参数 Fail：超过 UCL 一点点。
                // 漂移开启时只叠加有限偏移，避免每次都直接变成 E101 严重越限。
                return _currentUcl + 0.03 + _random.NextDouble() * 0.35 + Math.Min(driftOffset, 0.70);
            }

            double baseCurrent;

            if (plannedBin == BinCode.StrongPass)
            {
                baseCurrent = 5.30 + _random.NextDouble() * 0.50;
            }
            else if (plannedBin == BinCode.NormalPass || plannedBin == BinCode.FunctionalFail)
            {
                baseCurrent = 5.00 + _random.NextDouble() * 1.20;
            }
            else if (plannedBin == BinCode.MarginalPass)
            {
                baseCurrent = 6.20 + _random.NextDouble() * Math.Max(0.10, _currentUcl - 6.20 - 0.05);
            }
            else
            {
                baseCurrent = 5.10 + _random.NextDouble() * 0.90;
            }

            return baseCurrent + driftOffset;
        }

        private Brush GetBinBrush(BinDecision decision)
        {
            if (decision.BinCode == BinCode.ContactFail)
            {
                return Brushes.OrangeRed;
            }

            if (decision.BinCode == BinCode.FunctionalFail)
            {
                return Brushes.DeepPink;
            }

            if (decision.BinCode == BinCode.ParametricFail)
            {
                return Brushes.Red;
            }

            if (decision.BinCode == BinCode.MarginalPass)
            {
                return Brushes.Gold;
            }

            if (decision.BinCode == BinCode.StrongPass)
            {
                return Brushes.LightGreen;
            }

            return decision.IsPass ? Brushes.LimeGreen : Brushes.Red;
        }

        private void UpdateConsecutiveBinCounters(TestRecord record)
        {
            if (record.BinCode == BinCode.ContactFail)
            {
                _consecutiveContactFailCount++;
            }
            else
            {
                _consecutiveContactFailCount = 0;
            }

            if (record.BinCode == BinCode.ParametricFail)
            {
                _consecutiveParametricFailCount++;
            }
            else
            {
                _consecutiveParametricFailCount = 0;
            }

            if (record.BinCode == BinCode.FunctionalFail)
            {
                _consecutiveFunctionalFailCount++;
            }
            else
            {
                _consecutiveFunctionalFailCount = 0;
            }
        }

        private void UpdateHealthScoreFromRecord(TestRecord record)
        {
            // v0.7.4.1: Health Score 不再按单颗 PASS/FAIL 线性扣分。
            // 当前 Yield65_UAT 模式本来就允许约 35% FAIL，Bin2/Bin4 在目标比例内出现时属于批次质量信息，
            // 不应该把设备健康分拖低。健康分改为基于“设备相关信号”计算：Contact、Bin6/Drift、连续异常、严重越限。
            double targetHealth = CalculateEquipmentHealthTarget();

            double alpha = targetHealth < _currentHealthScore ? 0.18 : 0.08;
            _currentHealthScore = Math.Max(0, Math.Min(100, _currentHealthScore * (1.0 - alpha) + targetHealth * alpha));
            record.HealthScore = _currentHealthScore;
        }

        private double CalculateEquipmentHealthTarget()
        {
            if (_yieldHistory.Count == 0)
            {
                return 100.0;
            }

            List<TestRecord> recent = GetRecentHealthWindow();
            int sampleCount = recent.Count;

            if (sampleCount == 0)
            {
                return 100.0;
            }

            double health = 100.0;

            double expectedBin3 = GetTargetBinPercent(BinCode.ContactFail);
            double expectedBin6 = GetTargetBinPercent(BinCode.MarginalPass);

            double bin3Rate = GetBinRateInRecords(recent, BinCode.ContactFail);
            double bin6Rate = GetBinRateInRecords(recent, BinCode.MarginalPass);

            int maxRecentBin3 = CalculateMaxConsecutiveBinInRecords(recent, BinCode.ContactFail);
            int maxRecentBin6 = CalculateMaxConsecutiveBinInRecords(recent, BinCode.MarginalPass);

            // 样本很少时，不根据比例大幅扣分，避免刚启动时被随机波动误伤。
            if (sampleCount >= 30)
            {
                double contactExcess = Math.Max(0, bin3Rate - expectedBin3 - ContactHealthTolerancePercent);
                health -= contactExcess * 2.6;

                double marginalTolerance = _isDriftEnabled ? 3.0 : MarginalHealthTolerancePercent;
                double marginalExcess = Math.Max(0, bin6Rate - expectedBin6 - marginalTolerance);
                health -= marginalExcess * (_isDriftEnabled ? 2.2 : 1.3);
            }

            if (maxRecentBin3 >= 3)
            {
                health -= (maxRecentBin3 - 2) * 6.0;
            }

            if (maxRecentBin6 >= 6)
            {
                health -= (maxRecentBin6 - 5) * 2.5;
            }

            if (_isDriftEnabled || _driftOffsetMa > 0.10)
            {
                double offsetRatio = Math.Max(0, Math.Min(1, _driftOffsetMa / MaxDriftOffsetMa));
                health -= offsetRatio * 30.0;
            }

            // 严重越限不靠健康分慢慢扣，而是仍然由 E101 直接处理。
            return Math.Max(0, Math.Min(100, health));
        }

        private List<TestRecord> GetRecentHealthWindow()
        {
            int take = Math.Min(HealthBaselineWindow, _yieldHistory.Count);
            return _yieldHistory.Skip(Math.Max(0, _yieldHistory.Count - take)).ToList();
        }

        private double GetTargetBinPercent(BinCode binCode)
        {
            foreach ((BinCode bin, double targetRate) in GetTargetBinRates())
            {
                if (bin == binCode)
                {
                    return targetRate * 100.0;
                }
            }

            return 0.0;
        }

        private double GetBinRateInRecords(List<TestRecord> records, BinCode binCode)
        {
            if (records.Count == 0)
            {
                return 0;
            }

            int count = records.Count(x => x.BinCode == binCode);
            return count * 100.0 / records.Count;
        }

        private int CalculateMaxConsecutiveBinInRecords(List<TestRecord> records, BinCode binCode)
        {
            int max = 0;
            int current = 0;

            foreach (TestRecord record in records.OrderBy(x => x.Sequence))
            {
                if (record.BinCode == binCode)
                {
                    current++;
                    max = Math.Max(max, current);
                }
                else
                {
                    current = 0;
                }
            }

            return max;
        }

        private double CalculateMarginalPenalty(double currentMa)
        {
            const double normalHigh = 6.20;

            if (currentMa <= normalHigh)
            {
                return 0;
            }

            double denominator = _currentUcl - normalHigh;

            if (denominator <= 0.001)
            {
                return 0.10;
            }

            double d = (currentMa - normalHigh) / denominator;
            d = Math.Max(0, Math.Min(1, d));

            double k = 3.0;
            double normalized = (Math.Exp(k * d) - 1.0) / (Math.Exp(k) - 1.0);

            return 0.08 + 1.12 * normalized;
        }

        private OnlineAction CheckOnlineMonitor(TestRecord record)
        {
            if (_isAlarming || _isFaulted)
            {
                return OnlineAction.Stop;
            }

            bool severeHigh = record.BinCode == BinCode.ParametricFail && record.CurrentVal > _currentUcl + 1.80;
            bool severeLow = record.BinCode == BinCode.ParametricFail && record.CurrentVal < _currentLcl - 1.00;

            if (severeHigh || severeLow)
            {
                _ = TriggerSpcAlarmAsync(
                    101,
                    "E101 / 严重电流越限，设备进入 ALARM。请检查电源、夹具或测量回路。",
                    Brushes.Red);

                return OnlineAction.Stop;
            }

            if (record.BinCode == BinCode.ContactFail)
            {
                if (_consecutiveContactFailCount >= _contactFailStopCount)
                {
                    _ = TriggerSpcAlarmAsync(
                        301,
                        $"E301 / 连续 {_consecutiveContactFailCount} 次 Contact Fail，设备进入 ALARM。请检查探针、夹具、Socket、压合或开短路测试环境。",
                        Brushes.OrangeRed);

                    return OnlineAction.Stop;
                }

                if (_consecutiveContactFailCount >= _contactFailPauseCount)
                {
                    PauseForOnlineCheck(
                        $"P301 / 连续 {_consecutiveContactFailCount} 次 Contact Fail，测试已暂停。优先怀疑探针、夹具、Socket 或接触环境。");

                    return OnlineAction.Pause;
                }

                RaiseOnlineWarning(
                    "W301 / Contact Fail 预警：Open/Short 测试失败。Online 阶段优先怀疑环境、夹具、探针或接触问题，暂不判定芯片本体问题。",
                    Brushes.Orange);

                return OnlineAction.Warning;
            }

            if (record.BinCode == BinCode.ParametricFail)
            {
                if (_currentHealthScore >= _healthScoreWarningThreshold && _consecutiveParametricFailCount < _parametricFailWarningCount)
                {
                    AppendLog(
                        "[QUALITY LOG] Bin2 Parametric Fail：健康分正常，Online 阶段只记录，后续 Offline 分析是否为产品/批次问题。",
                        Brushes.DeepPink);

                    return OnlineAction.LogOnly;
                }

                if (!_parametricWarningRaised)
                {
                    _parametricWarningRaised = true;

                    RaiseOnlineWarning(
                        $"W202 / Parametric Fail 增多或健康分下降。Health={_currentHealthScore:F1}，连续 Bin2={_consecutiveParametricFailCount}。请关注测量系统或产品批次。",
                        Brushes.Gold);
                }
                else
                {
                    AppendLog(
                        $"[ONLINE WARNING] Bin2 Parametric Fail 持续出现。Health={_currentHealthScore:F1}，连续 Bin2={_consecutiveParametricFailCount}。",
                        Brushes.Gold);
                }

                return OnlineAction.Warning;
            }

            if (record.BinCode == BinCode.FunctionalFail)
            {
                if (_consecutiveFunctionalFailCount >= _functionalFailWarningCount)
                {
                    if (!_functionalWarningRaised)
                    {
                        _functionalWarningRaised = true;

                        RaiseOnlineWarning(
                            $"W401 / 连续 {_consecutiveFunctionalFailCount} 次 Functional Fail。Online 阶段先预警，建议检查功能测试输入输出、时序、测试程序或客户定制项。",
                            Brushes.DeepPink);
                    }
                    else
                    {
                        AppendLog(
                            $"[ONLINE WARNING] Bin4 Functional Fail 持续出现。连续 Bin4={_consecutiveFunctionalFailCount}。",
                            Brushes.DeepPink);
                    }

                    return OnlineAction.Warning;
                }

                AppendLog(
                    "[QUALITY LOG] Bin4 Functional Fail：Online 阶段只记录，后续 Offline 分析功能失败分布。",
                    Brushes.DeepPink);

                return OnlineAction.LogOnly;
            }

            if (record.BinCode == BinCode.MarginalPass)
            {
                double bin6Rate = GetRecentBinRate(BinCode.MarginalPass, _bin6RatioWindow);

                if (!_bin6WarningRaised && _yieldHistory.Count >= _bin6RatioWindow && bin6Rate >= _bin6RatioWarningThreshold)
                {
                    _bin6WarningRaised = true;

                    RaiseOnlineWarning(
                        $"W201 / Marginal Pass 比例升高：最近 {_bin6RatioWindow} 片 Bin6 占比 {bin6Rate:F1}%。产品仍然 PASS，但测量值偏离稳定区，建议关注测量漂移。",
                        Brushes.Gold);

                    return OnlineAction.Warning;
                }
            }

            bool healthEvidence = HasEquipmentHealthEvidence();

            if (!_healthWarningRaised && _currentHealthScore <= _healthScoreWarningThreshold && healthEvidence)
            {
                _healthWarningRaised = true;

                RaiseOnlineWarning(
                    $"W203 / 设备测量健康分下降：Health={_currentHealthScore:F1}。设备继续运行，请结合 Drift、Bin6 比例和接触类异常判断是否为测量环境问题。",
                    Brushes.Gold);

                return OnlineAction.Warning;
            }

            if (_currentHealthScore <= _healthScorePauseThreshold)
            {
                if (healthEvidence)
                {
                    PauseForOnlineCheck(
                        $"P203 / 设备测量健康分过低且存在设备/测量异常证据：Health={_currentHealthScore:F1}。测试已暂停，请检查夹具、探针、电源、采样链路或测试环境。");

                    return OnlineAction.Pause;
                }

                AppendLog(
                    $"[QUALITY LOG] Health={_currentHealthScore:F1} 偏低，但未检测到 Contact/Drift/Bin6 集中异常，本次只记录不暂停。",
                    Brushes.Gold);

                return OnlineAction.LogOnly;
            }

            return record.OnlineAction;
        }

        private bool HasEquipmentHealthEvidence()
        {
            if (_isDriftEnabled || _driftOffsetMa > 0.10)
            {
                return true;
            }

            List<TestRecord> recent = GetRecentHealthWindow();
            if (recent.Count == 0)
            {
                return false;
            }

            double bin3Rate = GetBinRateInRecords(recent, BinCode.ContactFail);
            double bin6Rate = GetBinRateInRecords(recent, BinCode.MarginalPass);
            int maxRecentBin3 = CalculateMaxConsecutiveBinInRecords(recent, BinCode.ContactFail);
            int maxRecentBin6 = CalculateMaxConsecutiveBinInRecords(recent, BinCode.MarginalPass);

            double expectedBin3 = GetTargetBinPercent(BinCode.ContactFail);
            double expectedBin6 = GetTargetBinPercent(BinCode.MarginalPass);

            return bin3Rate >= expectedBin3 + ContactHealthTolerancePercent
                || bin6Rate >= expectedBin6 + MarginalHealthTolerancePercent
                || maxRecentBin3 >= 3
                || maxRecentBin6 >= 6;
        }

        private double GetRecentBinRate(BinCode binCode, int windowSize)
        {
            if (_yieldHistory.Count == 0)
            {
                return 0;
            }

            List<TestRecord> recent = _yieldHistory
                .Skip(Math.Max(0, _yieldHistory.Count - windowSize))
                .ToList();

            if (recent.Count == 0)
            {
                return 0;
            }

            int count = recent.Count(x => x.BinCode == binCode);
            return count * 100.0 / recent.Count;
        }

        private void RaiseOnlineWarning(string message, Brush brush)
        {
            brdAlarm.Visibility = Visibility.Visible;
            txtAlarm.Text = message;

            AppendLog("[ONLINE WARNING] " + message, brush);

            _ = SendAlarmAsync(201, message);
        }

        private void PauseForOnlineCheck(string message)
        {
            if (_isAlarming || _isFaulted)
            {
                return;
            }

            _isPaused = true;
            _workGate.Reset();

            brdAlarm.Visibility = Visibility.Visible;
            txtAlarm.Text = message;

            UpdateStateText("PAUSED", Brushes.Cyan, "Online Monitor 暂停测试，等待工程师确认。");

            AppendLog("[ONLINE PAUSE] " + message, Brushes.Gold);

            UpdateButtons();
            RefreshFooter();

            _ = SendAlarmAsync(203, message);
        }

        private List<double> BuildRollingYieldSeries(int windowSize, int maxPoints)
        {
            List<double> series = new List<double>();

            if (_yieldHistory.Count < windowSize)
            {
                return series;
            }

            int firstEndIndex = windowSize - 1;
            int lastEndIndex = _yieldHistory.Count - 1;

            for (int endIndex = firstEndIndex; endIndex <= lastEndIndex; endIndex++)
            {
                int startIndex = endIndex - windowSize + 1;

                List<TestRecord> window = _yieldHistory
                    .Skip(startIndex)
                    .Take(windowSize)
                    .ToList();

                int pass = window.Count(x => x.IsPass);
                double windowYield = pass * 100.0 / window.Count;

                series.Add(windowYield);
            }

            if (series.Count <= maxPoints)
            {
                return series;
            }

            return series.Skip(series.Count - maxPoints).ToList();
        }

        private double GetLatestRollingYieldForDisplay(int windowSize)
        {
            if (_yieldHistory.Count == 0)
            {
                return 0;
            }

            List<TestRecord> recent = _yieldHistory
                .Skip(Math.Max(0, _yieldHistory.Count - windowSize))
                .ToList();

            if (recent.Count == 0)
            {
                return 0;
            }

            return recent.Count(x => x.IsPass) * 100.0 / recent.Count;
        }

        private double CalculateLatestRollingYield()
        {
            if (_yieldHistory.Count == 0)
            {
                return 0;
            }

            int count = Math.Min(RollingYieldWindow - 1, _yieldHistory.Count);

            List<TestRecord> recent = _yieldHistory
                .Skip(Math.Max(0, _yieldHistory.Count - count))
                .ToList();

            int total = recent.Count + 1;
            int pass = recent.Count(x => x.IsPass);

            if (_lastResult == "PASS")
            {
                pass++;
            }

            if (total == 0)
            {
                return 0;
            }

            return pass * 100.0 / total;
        }

        private double CalculateLinearSlope(List<double> values)
        {
            if (values == null || values.Count < 2)
            {
                return 0;
            }

            int n = values.Count;

            double sumX = 0;
            double sumY = 0;
            double sumXY = 0;
            double sumXX = 0;

            for (int i = 0; i < n; i++)
            {
                double x = i;
                double y = values[i];

                sumX += x;
                sumY += y;
                sumXY += x * y;
                sumXX += x * x;
            }

            double denominator = n * sumXX - sumX * sumX;

            if (Math.Abs(denominator) < 0.000001)
            {
                return 0;
            }

            return (n * sumXY - sumX * sumY) / denominator;
        }

        private async Task TriggerSpcAlarmAsync(uint alid, string alarmText, Brush color)
        {
            _isAlarming = true;
            _isAutoRunning = false;
            _isPaused = false;

            _workGate.Reset();

            Action updateUi = () =>
            {
                brdAlarm.Visibility = Visibility.Visible;
                txtAlarm.Text = alarmText;
                UpdateStateText("ALARM", Brushes.Red, "设备报警。请确认原因后执行 RESET。");
                AppendLog("[ALARM] " + alarmText, color);
                UpdateButtons();
                RefreshFooter();
            };

            if (Dispatcher.CheckAccess())
            {
                updateUi();
            }
            else
            {
                Dispatcher.Invoke(updateUi);
            }

            await SendAlarmAsync(alid, alarmText);
        }

        #endregion

        #region SECS/GEM

        private void InitializeSecsGem()
        {
            try
            {
                var logger = new SimpleSecsLogger((msg, brush) =>
                {
                    AppendLog(msg, brush);
                });

                var options = new SecsGemOptions
                {
                    IpAddress = "127.0.0.1",
                    Port = 5000,
                    IsActive = false,
                    DeviceId = 0
                };

                _connector = new HsmsConnection(new OptionsWrapper<SecsGemOptions>(options), logger);

                _connector.ConnectionChanged += (s, state) =>
                {
                    Dispatcher.Invoke(() =>
                    {
                        if (state == ConnectionState.Selected)
                        {
                            _isHsmsSelected = true;
                            statusLed.Fill = Brushes.LimeGreen;
                            TxtHsmsStatus.Text = "Connected";
                            TxtHsmsStatus.Foreground = Brushes.LimeGreen;
                            AppendLog("[HSMS] ConnectionState = Selected，通讯已真正建立。", Brushes.LimeGreen);
                        }
                        else if (state == ConnectionState.Connecting || state == ConnectionState.Retry)
                        {
                            _isHsmsSelected = false;
                            statusLed.Fill = Brushes.Gold;
                            TxtHsmsStatus.Text = state.ToString();
                            TxtHsmsStatus.Foreground = Brushes.Gold;
                            AppendLog("[HSMS] ConnectionState = " + state, Brushes.Gold);
                        }
                        else
                        {
                            _isHsmsSelected = false;
                            statusLed.Fill = Brushes.Gray;
                            TxtHsmsStatus.Text = "Disconnected";
                            TxtHsmsStatus.Foreground = Brushes.Gray;
                            AppendLog("[HSMS] ConnectionState = " + state, Brushes.Gray);
                        }

                        UpdateButtons();
                        RefreshFooter();
                    });
                };

                _secsGem = new SecsGem(new OptionsWrapper<SecsGemOptions>(options), _connector, logger);

                RunMessageLoop();

                AppendLog("[SYSTEM] SECS/GEM 初始化完成。点击“建立通讯”后才会尝试连接。", Brushes.White);
            }
            catch (Exception ex)
            {
                AppendLog("[SYSTEM] SECS/GEM 初始化失败：" + ex.Message, Brushes.Red);
            }
        }

        private void RunMessageLoop()
        {
            _ = Task.Run(async () =>
            {
                if (_secsGem == null)
                {
                    return;
                }

                try
                {
                    await foreach (var primary in _secsGem.GetPrimaryMessageAsync())
                    {
                        var m = primary.PrimaryMessage;

                        if (m.S == 1 && m.F == 1)
                        {
                            await primary.TryReplyAsync(new SecsMessage(1, 2));
                        }
                        else if (m.S == 2 && m.F == 41)
                        {
                            string rcmd = m.SecsItem?.Items[0].GetString() ?? "UNKNOWN";
                            string upper = rcmd.ToUpperInvariant();

                            if (_currentMode != ControlMode.REMOTE)
                            {
                                Dispatcher.Invoke(() =>
                                {
                                    AppendLog("[REMOTE] 拒绝 Host 指令 " + upper + "：当前不是 REMOTE 模式。", Brushes.Gold);
                                });

                                await primary.TryReplyAsync(new SecsMessage(2, 42)
                                {
                                    SecsItem = Item.L(Item.B(3), Item.L())
                                });

                                continue;
                            }

                            byte hcack = 0;
                            Action? actionToExecute = null;

                            if (upper == "START")
                            {
                                if (!_isAutoRunning && !_isFaulted && !_isAlarming)
                                {
                                    actionToExecute = () => StartLot("HOST");
                                }
                                else
                                {
                                    hcack = 3;
                                }
                            }
                            else if (upper == "PAUSE")
                            {
                                if (_isAutoRunning && !_isPaused)
                                {
                                    actionToExecute = () => TogglePause("HOST");
                                }
                                else
                                {
                                    hcack = 3;
                                }
                            }
                            else if (upper == "RESUME")
                            {
                                if (_isAutoRunning && _isPaused)
                                {
                                    actionToExecute = () => TogglePause("HOST");
                                }
                                else
                                {
                                    hcack = 3;
                                }
                            }
                            else if (upper == "STOP")
                            {
                                if (_isAutoRunning || _isPaused)
                                {
                                    actionToExecute = () => StopLot("HOST");
                                }
                                else
                                {
                                    hcack = 3;
                                }
                            }
                            else
                            {
                                hcack = 3;
                            }

                            await primary.TryReplyAsync(new SecsMessage(2, 42)
                            {
                                SecsItem = Item.L(Item.B(hcack), Item.L())
                            });

                            if (hcack == 0 && actionToExecute != null)
                            {
                                Dispatcher.Invoke(actionToExecute);
                            }
                            else
                            {
                                Dispatcher.Invoke(() =>
                                {
                                    AppendLog("[REMOTE] 当前状态无法执行 Host 指令：" + upper, Brushes.Gold);
                                });
                            }
                        }
                        else if (m.S == 7 && m.F == 3)
                        {
                            if (_currentMode != ControlMode.REMOTE)
                            {
                                Dispatcher.Invoke(() =>
                                {
                                    AppendLog("[RECIPE] 拒绝 S7F3：当前不是 REMOTE 模式。", Brushes.Gold);
                                });

                                await primary.TryReplyAsync(new SecsMessage(7, 4)
                                {
                                    SecsItem = Item.B(1)
                                });

                                continue;
                            }

                            string recipeName = m.SecsItem?.Items[0].GetString() ?? "UNKNOWN";
                            string thresholdStr = m.SecsItem?.Items[1].GetString() ?? "8.5";

                            if (!double.TryParse(thresholdStr, out double newUcl))
                            {
                                newUcl = 8.5;
                            }

                            await primary.TryReplyAsync(new SecsMessage(7, 4)
                            {
                                SecsItem = Item.B(0)
                            });

                            Dispatcher.Invoke(() =>
                            {
                                ApplyRecipe(recipeName, newUcl);
                            });
                        }
                    }
                }
                catch (Exception ex)
                {
                    Dispatcher.Invoke(() =>
                    {
                        statusLed.Fill = Brushes.Red;
                        TxtHsmsStatus.Text = "Error";
                        TxtHsmsStatus.Foreground = Brushes.Red;

                        AppendLog("[HSMS] SECS/GEM 监听异常：" + ex.Message, Brushes.Red);

                        if (_isAutoRunning && !_isPaused)
                        {
                            AppendLog("[HSMS] 网络异常，自动执行暂停保护。", Brushes.Gold);
                            TogglePause("SYSTEM");
                        }
                    });
                }
            });
        }

        private async Task SendEventReportAsync(double val, string result)
        {
            if (_currentMode == ControlMode.OFFLINE || _secsGem == null || _connector?.State != ConnectionState.Selected)
            {
                return;
            }

            var s6f11 = new SecsMessage(6, 11, replyExpected: false)
            {
                SecsItem = Item.L(
                    Item.U4(0),
                    Item.U4(1001),
                    Item.L(
                        Item.L(
                            Item.U4(1),
                            Item.L(
                                Item.A($"{val:F2}"),
                                Item.A(result),
                                Item.A(_activeRecipe)))))
            };

            await _secsGem.SendAsync(s6f11);
        }

        private async Task SendAlarmAsync(uint alid, string text)
        {
            if (_currentMode == ControlMode.OFFLINE || _secsGem == null || _connector?.State != ConnectionState.Selected)
            {
                return;
            }

            var s5f1 = new SecsMessage(5, 1, replyExpected: true)
            {
                SecsItem = Item.L(
                    Item.B(0x80),
                    Item.U4(alid),
                    Item.A(text))
            };

            await _secsGem.SendAsync(s5f1);
        }

        #endregion

        #region Recipe And Excel Report

        private void ApplyRecipe(string name, double ucl)
        {
            _activeRecipe = name;
            _currentUcl = ucl;

            txtRecipeName.Text = _activeRecipe;
            txtRecipeInfo.Text = "Recipe from Host S7F3";
            txtUcl.Text = $"Current Spec: {_currentLcl:F2} ~ {_currentUcl:F2} mA";

            AppendLog($"[RECIPE] 应用新配方：{name}，UCL={ucl:F2} mA。", Brushes.LightGreen);

            ResetCounters();
            RefreshMetrics();
            RefreshWorkflowAndBinMonitor();
            RefreshOfflineAnalysisPanel();
            DrawCurve();
            RefreshFooter();
        }

        private int CalculateMaxConsecutiveFail()
        {
            int max = 0;
            int current = 0;

            foreach (TestRecord record in _yieldHistory.OrderBy(x => x.Sequence))
            {
                if (!record.IsPass)
                {
                    current++;
                    max = Math.Max(max, current);
                }
                else
                {
                    current = 0;
                }
            }

            return max;
        }

        private int CalculateMaxConsecutiveBin(BinCode binCode)
        {
            int max = 0;
            int current = 0;

            foreach (TestRecord record in _yieldHistory.OrderBy(x => x.Sequence))
            {
                if (record.BinCode == binCode)
                {
                    current++;
                    max = Math.Max(max, current);
                }
                else
                {
                    current = 0;
                }
            }

            return max;
        }

        private int CountBin(BinCode binCode)
        {
            return _yieldHistory.Count(x => x.BinCode == binCode);
        }

        private double GetBinRateForReport(BinCode binCode)
        {
            if (_yieldHistory.Count == 0)
            {
                return 0;
            }

            return CountBin(binCode) * 100.0 / _yieldHistory.Count;
        }

        private bool IsBinRisk(BinCode bin, double rate)
        {
            return
                (bin == BinCode.ParametricFail && rate >= _bin2RiskRate) ||
                (bin == BinCode.ContactFail && rate >= _bin3RiskRate) ||
                (bin == BinCode.FunctionalFail && rate >= 15) ||
                (bin == BinCode.MarginalPass && rate >= _bin6RiskRate);
        }

        private string BuildOfflineRecommendation()
        {
            if (_yieldHistory.Count == 0)
            {
                return "NO DATA";
            }

            double bin2Rate = GetBinRateForReport(BinCode.ParametricFail);
            double bin3Rate = GetBinRateForReport(BinCode.ContactFail);
            double bin4Rate = GetBinRateForReport(BinCode.FunctionalFail);
            double bin6Rate = GetBinRateForReport(BinCode.MarginalPass);

            int maxFail = CalculateMaxConsecutiveFail();
            int maxBin2 = CalculateMaxConsecutiveBin(BinCode.ParametricFail);
            int maxBin3 = CalculateMaxConsecutiveBin(BinCode.ContactFail);
            int maxBin4 = CalculateMaxConsecutiveBin(BinCode.FunctionalFail);
            int maxBin6 = CalculateMaxConsecutiveBin(BinCode.MarginalPass);

            double minHealth = _yieldHistory.Min(x => x.HealthScore);

            if (YieldPercent < _lotRejectYieldLimit)
            {
                return "LOT REJECT CANDIDATE / 整批良率低于 30%，整批可靠性存疑，建议 Lot Hold、复测并由工程/质量确认。";
            }

            if (bin3Rate >= _bin3RiskRate || maxBin3 >= _contactFailStopCount)
            {
                return "ENVIRONMENT CHECK / Contact Fail 偏高或连续出现，优先检查探针、夹具、Socket、压合和开短路测试环境。";
            }

            if (bin6Rate >= _bin6RiskRate || minHealth <= _healthScorePauseThreshold || maxBin6 >= _maxConsecutiveFailLimit)
            {
                return "MEASUREMENT DRIFT REVIEW / Bin6 比例偏高或健康分下降，建议检查电源、采样链路、校准状态和测量稳定性。";
            }

            if (bin2Rate >= _bin2RiskRate || maxBin2 >= _maxConsecutiveFailLimit)
            {
                return "PARAMETRIC REVIEW / 电气参数 Fail 偏高，建议结合 Golden Sample、复测和历史数据判断是产品参数问题还是测量环境问题。";
            }

            if (bin4Rate >= 15 || maxBin4 >= 8)
            {
                return "FUNCTIONAL REVIEW / 功能 Fail 偏高，建议检查功能测试项、输入输出、时序、测试程序和客户定制需求。";
            }

            if (YieldPercent < 70)
            {
                return "LOW YIELD REVIEW / 当前良率低于 70%，建议结合 Bin Distribution 和连续异常统计定位主要 Fail 类型。";
            }

            if (maxFail >= _maxConsecutiveFailLimit)
            {
                return "REVIEW / 最大连续 Fail 数偏高，建议查看连续异常发生区间和对应 Bin 分布。";
            }

            if (YieldPercent >= 95)
            {
                return "PASS / 未发现明显批次风险。";
            }

            return "REVIEW / 存在一定异常项，建议测试工程师结合 Bin 分布和连续异常统计复核。";
        }

        private string SaveOfflineAnalysisExcel()
        {
            string folder = GetReportOutputFolder();
            string fileName = "OfflineAnalysis_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".xlsx";
            string path = IOPath.Combine(folder, fileName);

            using (XLWorkbook workbook = new XLWorkbook())
            {
                BuildSummarySheet(workbook);
                BuildBinDistributionSheet(workbook);
                BuildConsecutiveStatisticsSheet(workbook);
                BuildFailDetailsSheet(workbook);
                BuildRawDataSheet(workbook);

                workbook.SaveAs(path);
            }

            return path;
        }

        private void ApplySheetBaseStyle(IXLWorksheet ws)
        {
            ws.Style.Font.FontName = "SimHei";
            ws.Style.Font.FontSize = 11;
        }

        private void StyleTitle(IXLRange range)
        {
            range.Merge();
            range.Style.Font.Bold = true;
            range.Style.Font.FontSize = 16;
            range.Style.Font.FontName = "SimHei";
            range.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
            range.Style.Fill.BackgroundColor = XLColor.FromHtml("#1F4E79");
            range.Style.Font.FontColor = XLColor.White;
        }

        private void StyleHeader(IXLRange range)
        {
            range.Style.Font.Bold = true;
            range.Style.Font.FontName = "SimHei";
            range.Style.Fill.BackgroundColor = XLColor.FromHtml("#D9EAF7");
            range.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
            range.Style.Border.InsideBorder = XLBorderStyleValues.Thin;
        }

        private void StyleRiskRow(IXLRange range)
        {
            range.Style.Font.Bold = true;
            range.Style.Font.FontName = "SimHei";
            range.Style.Font.FontColor = XLColor.DarkRed;
            range.Style.Fill.BackgroundColor = XLColor.FromHtml("#F4CCCC");
        }

        private void StyleWarningRow(IXLRange range)
        {
            range.Style.Font.Bold = true;
            range.Style.Font.FontName = "SimHei";
            range.Style.Fill.BackgroundColor = XLColor.FromHtml("#FFF2CC");
        }

        private void BuildSummarySheet(XLWorkbook workbook)
        {
            IXLWorksheet ws = workbook.Worksheets.Add("Summary");
            ApplySheetBaseStyle(ws);

            int row = 1;
            StyleTitle(ws.Range(row, 1, row, 5));
            ws.Cell(row, 1).Value = "SmarTest-100 Offline Analysis Summary";
            row += 2;

            DateTime startTime = _yieldHistory.Min(x => x.TestTime);
            DateTime endTime = _yieldHistory.Max(x => x.TestTime);
            double minHealth = _yieldHistory.Min(x => x.HealthScore);
            double avgHealth = _yieldHistory.Average(x => x.HealthScore);
            string recommendation = BuildOfflineRecommendation();

            ws.Cell(row, 1).Value = "Lot Summary";
            ws.Range(row, 1, row, 2).Style.Font.Bold = true;
            ws.Range(row, 1, row, 2).Style.Fill.BackgroundColor = XLColor.FromHtml("#D9EAD3");
            row++;

            AddKeyValue(ws, row++, "Recipe", _activeRecipe);
            AddKeyValue(ws, row++, "Simulation Mode", SimulationModeName);
            AddKeyValue(ws, row++, "Target Yield", _targetYieldPercent.ToString("F2") + " %");
            AddKeyValue(ws, row++, "Target Fail Rate", (100.0 - _targetYieldPercent).ToString("F2") + " %");
            AddKeyValue(ws, row++, "Start Time", startTime.ToString("yyyy-MM-dd HH:mm:ss"));
            AddKeyValue(ws, row++, "End Time", endTime.ToString("yyyy-MM-dd HH:mm:ss"));
            AddKeyValue(ws, row++, "Total", TotalCount);
            AddKeyValue(ws, row++, "Pass", _passCount);
            AddKeyValue(ws, row++, "Fail", _failCount);
            AddKeyValue(ws, row++, "Yield", YieldPercent.ToString("F2") + " %");
            AddKeyValue(ws, row++, "Fail Rate", (100.0 - YieldPercent).ToString("F2") + " %");
            AddKeyValue(ws, row++, "Current Spec", $"{_currentLcl:F2} ~ {_currentUcl:F2} mA");
            AddKeyValue(ws, row++, "Health Min", minHealth.ToString("F1"));
            AddKeyValue(ws, row++, "Health Avg", avgHealth.ToString("F1"));
            AddKeyValue(ws, row++, "Health Final", _currentHealthScore.ToString("F1"));

            if (YieldPercent < _lotRejectYieldLimit)
            {
                StyleRiskRow(ws.Range(row - 6, 1, row - 6, 2));
            }
            else if (YieldPercent < 70)
            {
                StyleWarningRow(ws.Range(row - 6, 1, row - 6, 2));
            }

            row++;

            ws.Cell(row, 1).Value = "Offline Recommendation";
            ws.Cell(row, 2).Value = recommendation;
            ws.Range(row, 1, row, 2).Style.Font.Bold = true;
            ws.Range(row, 1, row, 2).Style.Font.FontName = "SimHei";
            ws.Range(row, 1, row, 2).Style.Fill.BackgroundColor = recommendation.Contains("PASS")
                ? XLColor.FromHtml("#D9EAD3")
                : XLColor.FromHtml("#FFF2CC");
            ws.Range(row, 1, row, 2).Style.Alignment.WrapText = true;
            row += 2;

            ws.Cell(row, 1).Value = "Main Risk Summary";
            ws.Range(row, 1, row, 4).Style.Font.Bold = true;
            ws.Range(row, 1, row, 4).Style.Fill.BackgroundColor = XLColor.FromHtml("#D9EAF7");
            row++;

            ws.Cell(row, 1).Value = "Risk Item";
            ws.Cell(row, 2).Value = "Value";
            ws.Cell(row, 3).Value = "Limit";
            ws.Cell(row, 4).Value = "Status";
            StyleHeader(ws.Range(row, 1, row, 4));
            row++;

            row = AddRiskLine(ws, row, "Contact Risk", $"{GetBinRateForReport(BinCode.ContactFail):F2}% / Max={CalculateMaxConsecutiveBin(BinCode.ContactFail)}", $"Bin3 >= {_bin3RiskRate:F1}% or MaxBin3 >= {_contactFailStopCount}", GetBinRateForReport(BinCode.ContactFail) >= _bin3RiskRate || CalculateMaxConsecutiveBin(BinCode.ContactFail) >= _contactFailStopCount);
            row = AddRiskLine(ws, row, "Parametric Risk", $"{GetBinRateForReport(BinCode.ParametricFail):F2}% / Max={CalculateMaxConsecutiveBin(BinCode.ParametricFail)}", $"Bin2 >= {_bin2RiskRate:F1}% or MaxBin2 >= {_maxConsecutiveFailLimit}", GetBinRateForReport(BinCode.ParametricFail) >= _bin2RiskRate || CalculateMaxConsecutiveBin(BinCode.ParametricFail) >= _maxConsecutiveFailLimit);
            row = AddRiskLine(ws, row, "Functional Risk", $"{GetBinRateForReport(BinCode.FunctionalFail):F2}% / Max={CalculateMaxConsecutiveBin(BinCode.FunctionalFail)}", "Bin4 >= 15% or MaxBin4 >= 8", GetBinRateForReport(BinCode.FunctionalFail) >= 15 || CalculateMaxConsecutiveBin(BinCode.FunctionalFail) >= 8);
            row = AddRiskLine(ws, row, "Measurement Drift", $"{GetBinRateForReport(BinCode.MarginalPass):F2}% / Max={CalculateMaxConsecutiveBin(BinCode.MarginalPass)} / MinHealth={minHealth:F1}", $"Bin6 >= {_bin6RiskRate:F1}% or MaxBin6 >= {_maxConsecutiveFailLimit} or MinHealth <= {_healthScorePauseThreshold:F0}", GetBinRateForReport(BinCode.MarginalPass) >= _bin6RiskRate || CalculateMaxConsecutiveBin(BinCode.MarginalPass) >= _maxConsecutiveFailLimit || minHealth <= _healthScorePauseThreshold);
            row = AddRiskLine(ws, row, "Low Yield Review", $"{YieldPercent:F2}%", "Yield < 70%", YieldPercent < 70);
            row = AddRiskLine(ws, row, "Lot Reject Candidate", $"{YieldPercent:F2}%", $"Yield < {_lotRejectYieldLimit:F1}%", YieldPercent < _lotRejectYieldLimit);

            ws.Columns().AdjustToContents();
            ws.Column(2).Width = Math.Min(ws.Column(2).Width, 85);
            ws.SheetView.FreezeRows(1);
        }

        private void AddKeyValue(IXLWorksheet ws, int row, string key, object value)
        {
            ws.Cell(row, 1).Value = key;
            ws.Cell(row, 2).Value = value.ToString();
            ws.Cell(row, 1).Style.Font.Bold = true;
        }

        private int AddRiskLine(IXLWorksheet ws, int row, string item, string value, string limit, bool isRisk)
        {
            ws.Cell(row, 1).Value = item;
            ws.Cell(row, 2).Value = value;
            ws.Cell(row, 3).Value = limit;
            ws.Cell(row, 4).Value = isRisk ? "RISK" : "OK";

            if (isRisk)
            {
                StyleRiskRow(ws.Range(row, 1, row, 4));
            }

            ws.Range(row, 1, row, 4).Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
            return row + 1;
        }

        private void BuildBinDistributionSheet(XLWorkbook workbook)
        {
            IXLWorksheet ws = workbook.Worksheets.Add("Bin Distribution");
            ApplySheetBaseStyle(ws);

            int row = 1;
            StyleTitle(ws.Range(row, 1, row, 6));
            ws.Cell(row, 1).Value = "Bin Distribution";
            row += 2;

            ws.Cell(row, 1).Value = "Bin Code";
            ws.Cell(row, 2).Value = "Bin Name";
            ws.Cell(row, 3).Value = "Pass/Fail";
            ws.Cell(row, 4).Value = "Count";
            ws.Cell(row, 5).Value = "Rate";
            ws.Cell(row, 6).Value = "Risk";
            StyleHeader(ws.Range(row, 1, row, 6));
            row++;

            foreach (BinCode bin in Enum.GetValues(typeof(BinCode)).Cast<BinCode>().OrderBy(x => (int)x))
            {
                int count = CountBin(bin);
                double rate = GetBinRateForReport(bin);
                bool risk = IsBinRisk(bin, rate);
                string result = (bin == BinCode.NormalPass || bin == BinCode.StrongPass || bin == BinCode.MarginalPass) ? "PASS" : "FAIL";

                ws.Cell(row, 1).Value = (int)bin;
                ws.Cell(row, 2).Value = bin.ToString();
                ws.Cell(row, 3).Value = result;
                ws.Cell(row, 4).Value = count;
                ws.Cell(row, 5).Value = rate / 100.0;
                ws.Cell(row, 5).Style.NumberFormat.Format = "0.00%";
                ws.Cell(row, 6).Value = risk ? "RISK" : "OK";

                if (risk)
                {
                    StyleRiskRow(ws.Range(row, 1, row, 6));
                }

                row++;
            }

            ws.Range(3, 1, row - 1, 6).Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
            ws.Range(3, 1, row - 1, 6).Style.Border.InsideBorder = XLBorderStyleValues.Thin;
            ws.Columns().AdjustToContents();
            ws.SheetView.FreezeRows(3);
        }

        private void BuildConsecutiveStatisticsSheet(XLWorkbook workbook)
        {
            IXLWorksheet ws = workbook.Worksheets.Add("Consecutive Statistics");
            ApplySheetBaseStyle(ws);

            int row = 1;
            StyleTitle(ws.Range(row, 1, row, 4));
            ws.Cell(row, 1).Value = "Consecutive Statistics";
            row += 2;

            ws.Cell(row, 1).Value = "Metric";
            ws.Cell(row, 2).Value = "Value";
            ws.Cell(row, 3).Value = "Limit";
            ws.Cell(row, 4).Value = "Status";
            StyleHeader(ws.Range(row, 1, row, 4));
            row++;

            row = AddConsecutiveLine(ws, row, "Max Consecutive FAIL", CalculateMaxConsecutiveFail(), 8);
            row = AddConsecutiveLine(ws, row, "Max Consecutive Bin2 ParametricFail", CalculateMaxConsecutiveBin(BinCode.ParametricFail), 8);
            row = AddConsecutiveLine(ws, row, "Max Consecutive Bin3 ContactFail", CalculateMaxConsecutiveBin(BinCode.ContactFail), _contactFailStopCount);
            row = AddConsecutiveLine(ws, row, "Max Consecutive Bin4 FunctionalFail", CalculateMaxConsecutiveBin(BinCode.FunctionalFail), 8);
            row = AddConsecutiveLine(ws, row, "Max Consecutive Bin6 MarginalPass", CalculateMaxConsecutiveBin(BinCode.MarginalPass), 8);

            ws.Columns().AdjustToContents();
            ws.SheetView.FreezeRows(3);
        }

        private int AddConsecutiveLine(IXLWorksheet ws, int row, string metric, int value, int limit)
        {
            bool risk = value >= limit;

            ws.Cell(row, 1).Value = metric;
            ws.Cell(row, 2).Value = value;
            ws.Cell(row, 3).Value = ">=" + limit;
            ws.Cell(row, 4).Value = risk ? "RISK" : "OK";

            if (risk)
            {
                StyleRiskRow(ws.Range(row, 1, row, 4));
            }

            ws.Range(row, 1, row, 4).Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
            return row + 1;
        }

        private void BuildFailDetailsSheet(XLWorkbook workbook)
        {
            IXLWorksheet ws = workbook.Worksheets.Add("Fail Details");
            ApplySheetBaseStyle(ws);

            int row = 1;
            StyleTitle(ws.Range(row, 1, row, 10));
            ws.Cell(row, 1).Value = "Fail Details";
            row += 2;

            string[] headers = { "Sequence", "Time", "Stage", "BinCode", "BinName", "CurrentMa", "HealthScore", "ErrorCode", "OnlineAction", "StageDetail" };

            for (int i = 0; i < headers.Length; i++)
            {
                ws.Cell(row, i + 1).Value = headers[i];
            }

            StyleHeader(ws.Range(row, 1, row, headers.Length));
            row++;

            foreach (TestRecord r in _yieldHistory.Where(x => !x.IsPass).OrderBy(x => x.Sequence))
            {
                ws.Cell(row, 1).Value = r.Sequence;
                ws.Cell(row, 2).Value = r.TestTime.ToString("yyyy-MM-dd HH:mm:ss.fff");
                ws.Cell(row, 3).Value = r.Stage.ToString();
                ws.Cell(row, 4).Value = (int)r.BinCode;
                ws.Cell(row, 5).Value = r.BinName;
                ws.Cell(row, 6).Value = r.CurrentVal;
                ws.Cell(row, 7).Value = r.HealthScore;
                ws.Cell(row, 8).Value = r.ErrorCode;
                ws.Cell(row, 9).Value = r.OnlineAction.ToString();
                ws.Cell(row, 10).Value = r.StageDetail;

                if (r.BinCode == BinCode.ContactFail)
                {
                    StyleWarningRow(ws.Range(row, 1, row, headers.Length));
                }
                else if (r.BinCode == BinCode.ParametricFail || r.BinCode == BinCode.FunctionalFail)
                {
                    ws.Range(row, 1, row, headers.Length).Style.Font.FontColor = XLColor.DarkRed;
                }

                row++;
            }

            ws.Range(3, 1, Math.Max(3, row - 1), headers.Length).Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
            ws.Range(3, 1, Math.Max(3, row - 1), headers.Length).SetAutoFilter();
            ws.Columns().AdjustToContents();
            ws.SheetView.FreezeRows(3);
        }

        private void BuildRawDataSheet(XLWorkbook workbook)
        {
            IXLWorksheet ws = workbook.Worksheets.Add("Raw Data");
            ApplySheetBaseStyle(ws);

            int row = 1;
            StyleTitle(ws.Range(row, 1, row, 17));
            ws.Cell(row, 1).Value = "Raw Test Data";
            row += 2;

            string[] headers =
            {
                "Sequence", "Time", "Recipe", "Stage", "BinCode", "BinName",
                "SuspectType", "OnlineAction", "CurrentMa", "CycleTimeMs",
                "Result", "ErrorCode", "CumulativeYield", "RollingYield",
                "HealthScore", "DriftOffsetMa", "StageDetail"
            };

            for (int i = 0; i < headers.Length; i++)
            {
                ws.Cell(row, i + 1).Value = headers[i];
            }

            StyleHeader(ws.Range(row, 1, row, headers.Length));
            row++;

            foreach (TestRecord r in _yieldHistory.OrderBy(x => x.Sequence))
            {
                ws.Cell(row, 1).Value = r.Sequence;
                ws.Cell(row, 2).Value = r.TestTime.ToString("yyyy-MM-dd HH:mm:ss.fff");
                ws.Cell(row, 3).Value = _activeRecipe;
                ws.Cell(row, 4).Value = r.Stage.ToString();
                ws.Cell(row, 5).Value = (int)r.BinCode;
                ws.Cell(row, 6).Value = r.BinName;
                ws.Cell(row, 7).Value = r.SuspectType.ToString();
                ws.Cell(row, 8).Value = r.OnlineAction.ToString();
                ws.Cell(row, 9).Value = r.CurrentVal;
                ws.Cell(row, 10).Value = r.CycleTimeMs;
                ws.Cell(row, 11).Value = r.IsPass ? "PASS" : "FAIL";
                ws.Cell(row, 12).Value = r.ErrorCode;
                ws.Cell(row, 13).Value = r.CumulativeYield / 100.0;
                ws.Cell(row, 13).Style.NumberFormat.Format = "0.00%";
                ws.Cell(row, 14).Value = r.RollingYield / 100.0;
                ws.Cell(row, 14).Style.NumberFormat.Format = "0.00%";
                ws.Cell(row, 15).Value = r.HealthScore;
                ws.Cell(row, 16).Value = r.DriftOffsetMa;
                ws.Cell(row, 17).Value = r.StageDetail;

                if (!r.IsPass)
                {
                    ws.Range(row, 1, row, headers.Length).Style.Font.FontColor = XLColor.DarkRed;
                }

                row++;
            }

            ws.Range(3, 1, Math.Max(3, row - 1), headers.Length).SetAutoFilter();
            ws.Range(3, 1, Math.Max(3, row - 1), headers.Length).Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
            ws.Columns().AdjustToContents();
            ws.SheetView.FreezeRows(3);
        }

        private string BuildOfflinePopupSummary(string path)
        {
            string recommendation = BuildOfflineRecommendation();

            StringBuilder sb = new StringBuilder();
            sb.AppendLine("Excel Offline Analysis Report 已生成。");
            sb.AppendLine();
            sb.AppendLine("Simulation Mode: " + SimulationModeName);
            sb.AppendLine("Target Yield: " + _targetYieldPercent.ToString("F2") + " %");
            sb.AppendLine();
            sb.AppendLine("Total: " + TotalCount);
            sb.AppendLine("Pass : " + _passCount);
            sb.AppendLine("Fail : " + _failCount);
            sb.AppendLine("Yield: " + YieldPercent.ToString("F2") + " %");
            sb.AppendLine("Fail Rate: " + (100.0 - YieldPercent).ToString("F2") + " %");
            sb.AppendLine();
            sb.AppendLine("Max Consecutive FAIL: " + CalculateMaxConsecutiveFail());
            sb.AppendLine("Max Consecutive Bin2: " + CalculateMaxConsecutiveBin(BinCode.ParametricFail));
            sb.AppendLine("Max Consecutive Bin3: " + CalculateMaxConsecutiveBin(BinCode.ContactFail));
            sb.AppendLine("Max Consecutive Bin4: " + CalculateMaxConsecutiveBin(BinCode.FunctionalFail));
            sb.AppendLine();
            sb.AppendLine("Recommendation:");
            sb.AppendLine(recommendation);
            sb.AppendLine();
            sb.AppendLine("保存路径:");
            sb.AppendLine(path);

            return sb.ToString();
        }

        private string BuildCsv()
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("Sequence,Time,Recipe,Stage,BinCode,BinName,SuspectType,OnlineAction,CurrentMa,CycleTimeMs,Result,ErrorCode,CumulativeYield,RollingYield,HealthScore,DriftOffsetMa,StageDetail");

            foreach (TestRecord r in _yieldHistory)
            {
                sb.AppendLine(string.Format(
                    "{0},{1},{2},{3},{4},{5},{6},{7},{8:F3},{9:F0},{10},{11},{12:F2},{13:F2},{14:F1},{15:F3},{16}",
                    r.Sequence,
                    r.TestTime.ToString("yyyy-MM-dd HH:mm:ss.fff"),
                    EscapeCsv(_activeRecipe),
                    r.Stage,
                    (int)r.BinCode,
                    EscapeCsv(r.BinName),
                    r.SuspectType,
                    r.OnlineAction,
                    r.CurrentVal,
                    r.CycleTimeMs,
                    r.IsPass ? "PASS" : "FAIL",
                    EscapeCsv(r.ErrorCode),
                    r.CumulativeYield,
                    r.RollingYield,
                    r.HealthScore,
                    r.DriftOffsetMa,
                    EscapeCsv(r.StageDetail)));
            }

            return sb.ToString();
        }

        private string EscapeCsv(string? value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return string.Empty;
            }

            bool needQuote = value.Contains(",") || value.Contains("\"") || value.Contains("\r") || value.Contains("\n");

            if (!needQuote)
            {
                return value;
            }

            return "\"" + value.Replace("\"", "\"\"") + "\"";
        }

        private string GetDefaultReportFolder()
        {
            return IOPath.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                "SmarTestReports");
        }

        private string GetReportOutputFolder()
        {
            string folder = _reportOutputFolder;

            if (TxtReportFolder != null)
            {
                string uiFolder = TxtReportFolder.Text?.Trim() ?? string.Empty;

                if (!string.IsNullOrWhiteSpace(uiFolder))
                {
                    folder = uiFolder;
                }
            }

            if (string.IsNullOrWhiteSpace(folder))
            {
                folder = GetDefaultReportFolder();
            }

            folder = Environment.ExpandEnvironmentVariables(folder);
            Directory.CreateDirectory(folder);
            _reportOutputFolder = folder;

            if (TxtReportFolder != null && TxtReportFolder.Text != folder)
            {
                TxtReportFolder.Text = folder;
            }

            SaveAppSettings();
            return folder;
        }

        private string SaveTextFile(string content, string prefix, string extension)
        {
            string folder = GetReportOutputFolder();
            string fileName = prefix + "_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + extension;
            string path = IOPath.Combine(folder, fileName);

            File.WriteAllText(path, content, new UTF8Encoding(true));
            return path;
        }



        private List<(BinCode Bin, double TargetRate)> GetTargetBinRates()
        {
            double yield = Math.Max(1.0, Math.Min(99.0, _targetYieldPercent));
            double fail = 100.0 - yield;

            double passScale = yield / 65.0;
            double failScale = fail / 35.0;

            return new List<(BinCode Bin, double TargetRate)>
            {
                (BinCode.NormalPass, 0.35 * passScale),
                (BinCode.StrongPass, 0.25 * passScale),
                (BinCode.MarginalPass, 0.05 * passScale),
                (BinCode.ParametricFail, 0.22 * failScale),
                (BinCode.FunctionalFail, 0.10 * failScale),
                (BinCode.ContactFail, 0.03 * failScale)
            };
        }

        private void LoadAppSettings()
        {
            ResetConfigToDefaults(updateUi: false);

            try
            {
                if (!File.Exists(_settingsFile))
                {
                    _reportOutputFolder = GetDefaultReportFolder();
                    return;
                }

                string[] lines = File.ReadAllLines(_settingsFile, Encoding.UTF8);

                // Legacy v0.7.x settings file only stored the export folder as plain text.
                if (lines.Length == 1 && !lines[0].Contains("="))
                {
                    string legacyFolder = lines[0].Trim();
                    _reportOutputFolder = string.IsNullOrWhiteSpace(legacyFolder)
                        ? GetDefaultReportFolder()
                        : Environment.ExpandEnvironmentVariables(legacyFolder);
                    return;
                }

                Dictionary<string, string> map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (string raw in lines)
                {
                    string line = raw.Trim();
                    if (line.Length == 0 || line.StartsWith("#") || !line.Contains("="))
                    {
                        continue;
                    }

                    int index = line.IndexOf('=');
                    string key = line.Substring(0, index).Trim();
                    string value = line.Substring(index + 1).Trim();
                    map[key] = value;
                }

                _reportOutputFolder = GetString(map, "ExportFolder", GetDefaultReportFolder());
                _activeRecipe = GetString(map, "RecipeName", _activeRecipe);
                _currentLcl = GetDouble(map, "CurrentLcl", _currentLcl);
                _currentUcl = GetDouble(map, "CurrentUcl", _currentUcl);
                _targetYieldPercent = GetDouble(map, "TargetYield", _targetYieldPercent);
                _contactFailPauseCount = GetInt(map, "ContactPauseCount", _contactFailPauseCount);
                _contactFailStopCount = GetInt(map, "ContactStopCount", _contactFailStopCount);
                _bin6RatioWarningThreshold = GetDouble(map, "Bin6WarningRate", _bin6RatioWarningThreshold);
                _bin6RatioWindow = GetInt(map, "Bin6Window", _bin6RatioWindow);
                _healthScoreWarningThreshold = GetDouble(map, "HealthWarning", _healthScoreWarningThreshold);
                _healthScorePauseThreshold = GetDouble(map, "HealthPause", _healthScorePauseThreshold);
                _bin2RiskRate = GetDouble(map, "Bin2RiskRate", _bin2RiskRate);
                _bin3RiskRate = GetDouble(map, "Bin3RiskRate", _bin3RiskRate);
                _bin4RiskRate = GetDouble(map, "Bin4RiskRate", _bin4RiskRate);
                _bin6RiskRate = GetDouble(map, "Bin6RiskRate", _bin6RiskRate);
                _maxConsecutiveFailLimit = GetInt(map, "MaxConsecutiveFailLimit", _maxConsecutiveFailLimit);
                _lotRejectYieldLimit = GetDouble(map, "LotRejectYield", _lotRejectYieldLimit);
            }
            catch
            {
                _reportOutputFolder = GetDefaultReportFolder();
            }

            ClampConfigValues();
        }

        private string GetString(Dictionary<string, string> map, string key, string fallback)
        {
            return map.TryGetValue(key, out string? value) && !string.IsNullOrWhiteSpace(value) ? value : fallback;
        }

        private double GetDouble(Dictionary<string, string> map, string key, double fallback)
        {
            if (map.TryGetValue(key, out string? value) && double.TryParse(value, out double result))
            {
                return result;
            }
            return fallback;
        }

        private int GetInt(Dictionary<string, string> map, string key, int fallback)
        {
            if (map.TryGetValue(key, out string? value) && int.TryParse(value, out int result))
            {
                return result;
            }
            return fallback;
        }

        private string BuildSettingsContent()
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("# SmarTestUI user settings");
            sb.AppendLine("ExportFolder=" + (_reportOutputFolder ?? string.Empty));
            sb.AppendLine("RecipeName=" + _activeRecipe);
            sb.AppendLine("CurrentLcl=" + _currentLcl.ToString("F3"));
            sb.AppendLine("CurrentUcl=" + _currentUcl.ToString("F3"));
            sb.AppendLine("TargetYield=" + _targetYieldPercent.ToString("F2"));
            sb.AppendLine("ContactPauseCount=" + _contactFailPauseCount);
            sb.AppendLine("ContactStopCount=" + _contactFailStopCount);
            sb.AppendLine("Bin6WarningRate=" + _bin6RatioWarningThreshold.ToString("F2"));
            sb.AppendLine("Bin6Window=" + _bin6RatioWindow);
            sb.AppendLine("HealthWarning=" + _healthScoreWarningThreshold.ToString("F2"));
            sb.AppendLine("HealthPause=" + _healthScorePauseThreshold.ToString("F2"));
            sb.AppendLine("Bin2RiskRate=" + _bin2RiskRate.ToString("F2"));
            sb.AppendLine("Bin3RiskRate=" + _bin3RiskRate.ToString("F2"));
            sb.AppendLine("Bin4RiskRate=" + _bin4RiskRate.ToString("F2"));
            sb.AppendLine("Bin6RiskRate=" + _bin6RiskRate.ToString("F2"));
            sb.AppendLine("MaxConsecutiveFailLimit=" + _maxConsecutiveFailLimit);
            sb.AppendLine("LotRejectYield=" + _lotRejectYieldLimit.ToString("F2"));
            return sb.ToString();
        }

        private void SaveAppSettings()
        {
            try
            {
                Directory.CreateDirectory(_settingsFolder);
                File.WriteAllText(_settingsFile, BuildSettingsContent(), Encoding.UTF8);
            }
            catch
            {
            }
        }

        private bool ApplySettingsFromFile(string path, out string error)
        {
            error = string.Empty;

            try
            {
                if (!File.Exists(path))
                {
                    error = T("配置文件不存在。", "Config file does not exist.");
                    return false;
                }

                string[] lines = File.ReadAllLines(path, Encoding.UTF8);

                if (lines.Length == 1 && !lines[0].Contains("="))
                {
                    string legacyFolder = lines[0].Trim();
                    _reportOutputFolder = string.IsNullOrWhiteSpace(legacyFolder)
                        ? GetDefaultReportFolder()
                        : Environment.ExpandEnvironmentVariables(legacyFolder);
                    ClampConfigValues();
                    return true;
                }

                Dictionary<string, string> map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (string raw in lines)
                {
                    string line = raw.Trim();
                    if (line.Length == 0 || line.StartsWith("#") || !line.Contains("="))
                    {
                        continue;
                    }

                    int index = line.IndexOf('=');
                    string key = line.Substring(0, index).Trim();
                    string value = line.Substring(index + 1).Trim();
                    map[key] = value;
                }

                _reportOutputFolder = GetString(map, "ExportFolder", _reportOutputFolder);
                _activeRecipe = GetString(map, "RecipeName", _activeRecipe);
                _currentLcl = GetDouble(map, "CurrentLcl", _currentLcl);
                _currentUcl = GetDouble(map, "CurrentUcl", _currentUcl);
                _targetYieldPercent = GetDouble(map, "TargetYield", _targetYieldPercent);
                _contactFailPauseCount = GetInt(map, "ContactPauseCount", _contactFailPauseCount);
                _contactFailStopCount = GetInt(map, "ContactStopCount", _contactFailStopCount);
                _bin6RatioWarningThreshold = GetDouble(map, "Bin6WarningRate", _bin6RatioWarningThreshold);
                _bin6RatioWindow = GetInt(map, "Bin6Window", _bin6RatioWindow);
                _healthScoreWarningThreshold = GetDouble(map, "HealthWarning", _healthScoreWarningThreshold);
                _healthScorePauseThreshold = GetDouble(map, "HealthPause", _healthScorePauseThreshold);
                _bin2RiskRate = GetDouble(map, "Bin2RiskRate", _bin2RiskRate);
                _bin3RiskRate = GetDouble(map, "Bin3RiskRate", _bin3RiskRate);
                _bin4RiskRate = GetDouble(map, "Bin4RiskRate", _bin4RiskRate);
                _bin6RiskRate = GetDouble(map, "Bin6RiskRate", _bin6RiskRate);
                _maxConsecutiveFailLimit = GetInt(map, "MaxConsecutiveFailLimit", _maxConsecutiveFailLimit);
                _lotRejectYieldLimit = GetDouble(map, "LotRejectYield", _lotRejectYieldLimit);

                ClampConfigValues();
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        private void ResetConfigToDefaults(bool updateUi)
        {
            _reportOutputFolder = GetDefaultReportFolder();
            _activeRecipe = "DEFAULT_V1";
            _currentLcl = 0.00;
            _currentUcl = 8.50;
            _targetYieldPercent = 65.0;
            _contactFailPauseCount = 5;
            _contactFailStopCount = 8;
            _bin6RatioWarningThreshold = 45.0;
            _bin6RatioWindow = 30;
            _healthScoreWarningThreshold = 90.0;
            _healthScorePauseThreshold = 75.0;
            _bin2RiskRate = 30.0;
            _bin3RiskRate = 5.0;
            _bin4RiskRate = 10.0;
            _bin6RiskRate = 45.0;
            _maxConsecutiveFailLimit = 8;
            _lotRejectYieldLimit = 30.0;

            if (updateUi)
            {
                PopulateConfigPanel();
                ApplyConfigToHeader();
                RefreshMetrics();
                RefreshWorkflowAndBinMonitor();
                RefreshFooter();
                DrawCurve();
            }
        }

        private void ClampConfigValues()
        {
            _targetYieldPercent = Math.Max(1.0, Math.Min(99.0, _targetYieldPercent));
            _currentUcl = Math.Max(_currentLcl + 0.1, _currentUcl);
            _contactFailPauseCount = Math.Max(1, _contactFailPauseCount);
            _contactFailStopCount = Math.Max(_contactFailPauseCount, _contactFailStopCount);
            _bin6RatioWindow = Math.Max(5, _bin6RatioWindow);
            _bin6RatioWarningThreshold = Math.Max(0, Math.Min(100, _bin6RatioWarningThreshold));
            _healthScoreWarningThreshold = Math.Max(0, Math.Min(100, _healthScoreWarningThreshold));
            _healthScorePauseThreshold = Math.Max(0, Math.Min(_healthScoreWarningThreshold, _healthScorePauseThreshold));
            _bin2RiskRate = Math.Max(0, Math.Min(100, _bin2RiskRate));
            _bin3RiskRate = Math.Max(0, Math.Min(100, _bin3RiskRate));
            _bin4RiskRate = Math.Max(0, Math.Min(100, _bin4RiskRate));
            _bin6RiskRate = Math.Max(0, Math.Min(100, _bin6RiskRate));
            _maxConsecutiveFailLimit = Math.Max(1, _maxConsecutiveFailLimit);
            _lotRejectYieldLimit = Math.Max(0, Math.Min(100, _lotRejectYieldLimit));
        }

        private void PopulateConfigPanel()
        {
            if (TxtReportFolder != null) TxtReportFolder.Text = _reportOutputFolder;
            if (TxtCfgRecipeName != null) TxtCfgRecipeName.Text = _activeRecipe;
            if (TxtCfgCurrentLcl != null) TxtCfgCurrentLcl.Text = _currentLcl.ToString("F2");
            if (TxtCfgCurrentUcl != null) TxtCfgCurrentUcl.Text = _currentUcl.ToString("F2");
            if (TxtCfgTargetYield != null) TxtCfgTargetYield.Text = _targetYieldPercent.ToString("F2");
            if (TxtCfgContactPause != null) TxtCfgContactPause.Text = _contactFailPauseCount.ToString();
            if (TxtCfgContactStop != null) TxtCfgContactStop.Text = _contactFailStopCount.ToString();
            if (TxtCfgBin6Warning != null) TxtCfgBin6Warning.Text = _bin6RatioWarningThreshold.ToString("F2");
            if (TxtCfgBin6Window != null) TxtCfgBin6Window.Text = _bin6RatioWindow.ToString();
            if (TxtCfgHealthWarning != null) TxtCfgHealthWarning.Text = _healthScoreWarningThreshold.ToString("F2");
            if (TxtCfgHealthPause != null) TxtCfgHealthPause.Text = _healthScorePauseThreshold.ToString("F2");
            if (TxtCfgBin2Risk != null) TxtCfgBin2Risk.Text = _bin2RiskRate.ToString("F2");
            if (TxtCfgBin3Risk != null) TxtCfgBin3Risk.Text = _bin3RiskRate.ToString("F2");
            if (TxtCfgBin4Risk != null) TxtCfgBin4Risk.Text = _bin4RiskRate.ToString("F2");
            if (TxtCfgBin6Risk != null) TxtCfgBin6Risk.Text = _bin6RiskRate.ToString("F2");
            if (TxtCfgMaxFailLimit != null) TxtCfgMaxFailLimit.Text = _maxConsecutiveFailLimit.ToString();
            if (TxtCfgLotRejectYield != null) TxtCfgLotRejectYield.Text = _lotRejectYieldLimit.ToString("F2");
            RefreshConfigSummary();
        }

        private bool TryReadConfigPanel(out string error)
        {
            error = string.Empty;
            try
            {
                _activeRecipe = TxtCfgRecipeName?.Text?.Trim() ?? _activeRecipe;
                if (string.IsNullOrWhiteSpace(_activeRecipe)) _activeRecipe = "DEFAULT_V1";
                _currentLcl = ReadDoubleBox(TxtCfgCurrentLcl, "Current LCL");
                _currentUcl = ReadDoubleBox(TxtCfgCurrentUcl, "Current UCL");
                _targetYieldPercent = ReadDoubleBox(TxtCfgTargetYield, "Target Yield");
                _contactFailPauseCount = ReadIntBox(TxtCfgContactPause, "Contact Pause Count");
                _contactFailStopCount = ReadIntBox(TxtCfgContactStop, "Contact Stop Count");
                _bin6RatioWarningThreshold = ReadDoubleBox(TxtCfgBin6Warning, "Bin6 Warning Rate");
                _bin6RatioWindow = ReadIntBox(TxtCfgBin6Window, "Bin6 Window");
                _healthScoreWarningThreshold = ReadDoubleBox(TxtCfgHealthWarning, "Health Warning");
                _healthScorePauseThreshold = ReadDoubleBox(TxtCfgHealthPause, "Health Pause");
                _bin2RiskRate = ReadDoubleBox(TxtCfgBin2Risk, "Bin2 Risk Rate");
                _bin3RiskRate = ReadDoubleBox(TxtCfgBin3Risk, "Bin3 Risk Rate");
                _bin4RiskRate = ReadDoubleBox(TxtCfgBin4Risk, "Bin4 Risk Rate");
                _bin6RiskRate = ReadDoubleBox(TxtCfgBin6Risk, "Bin6 Risk Rate");
                _maxConsecutiveFailLimit = ReadIntBox(TxtCfgMaxFailLimit, "Max Consecutive Fail");
                _lotRejectYieldLimit = ReadDoubleBox(TxtCfgLotRejectYield, "Lot Reject Yield");
                if (TxtReportFolder != null && !string.IsNullOrWhiteSpace(TxtReportFolder.Text))
                {
                    _reportOutputFolder = TxtReportFolder.Text.Trim();
                }
                ClampConfigValues();
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        private double ReadDoubleBox(TextBox? box, string name)
        {
            if (box == null || !double.TryParse(box.Text, out double value))
            {
                throw new InvalidOperationException(name + " 必须是数字。 / must be numeric.");
            }
            return value;
        }

        private int ReadIntBox(TextBox? box, string name)
        {
            if (box == null || !int.TryParse(box.Text, out int value))
            {
                throw new InvalidOperationException(name + " 必须是整数。 / must be an integer.");
            }
            return value;
        }

        private void ApplyConfigToHeader()
        {
            if (txtRecipeName != null) txtRecipeName.Text = _activeRecipe;
            if (txtRecipeInfo != null) txtRecipeInfo.Text = IsChinese
                ? $"目标良率 {_targetYieldPercent:F2}% / 离线 Excel 分析"
                : $"Target Yield {_targetYieldPercent:F2}% / Offline Excel Analysis";
            if (txtUcl != null) txtUcl.Text = IsChinese
                ? $"电流规格: {_currentLcl:F2} ~ {_currentUcl:F2} mA"
                : $"Current Spec: {_currentLcl:F2} ~ {_currentUcl:F2} mA";
        }

        private void RefreshConfigSummary()
        {
            if (TxtConfigSummary == null) return;

            if (IsChinese)
            {
                TxtConfigSummary.Text =
                    $"配方={_activeRecipe}\n" +
                    $"目标良率={_targetYieldPercent:F2}% | 目标失败率={100.0 - _targetYieldPercent:F2}%\n" +
                    $"电流规格={_currentLcl:F2}~{_currentUcl:F2} mA\n" +
                    $"接触失败 暂停/停机={_contactFailPauseCount}/{_contactFailStopCount}\n" +
                    $"Bin2/Bin3/Bin4/Bin6 风险比例={_bin2RiskRate:F1}%/{_bin3RiskRate:F1}%/{_bin4RiskRate:F1}%/{_bin6RiskRate:F1}%\n" +
                    $"健康分 预警/暂停={_healthScoreWarningThreshold:F1}/{_healthScorePauseThreshold:F1}\n" +
                    $"导出目录={_reportOutputFolder}";
            }
            else
            {
                TxtConfigSummary.Text =
                    $"Recipe={_activeRecipe}\n" +
                    $"TargetYield={_targetYieldPercent:F2}% | TargetFail={100.0 - _targetYieldPercent:F2}%\n" +
                    $"CurrentSpec={_currentLcl:F2}~{_currentUcl:F2} mA\n" +
                    $"Contact Pause/Stop={_contactFailPauseCount}/{_contactFailStopCount}\n" +
                    $"Bin2/Bin3/Bin4/Bin6 Risk={_bin2RiskRate:F1}%/{_bin3RiskRate:F1}%/{_bin4RiskRate:F1}%/{_bin6RiskRate:F1}%\n" +
                    $"Health Warning/Pause={_healthScoreWarningThreshold:F1}/{_healthScorePauseThreshold:F1}\n" +
                    $"ExportFolder={_reportOutputFolder}";
            }
        }

        private void BtnSaveConfig_Click(object sender, RoutedEventArgs e)
        {
            if (!TryReadConfigPanel(out string error))
            {
                MessageBox.Show(error, "Config", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            PopulateConfigPanel();
            ApplyConfigToHeader();
            SaveAppSettings();
            RefreshMetrics();
            RefreshWorkflowAndBinMonitor();
            RefreshFooter();
            DrawCurve();
            AppendLog("[CONFIG] 配置已应用。", Brushes.LightGreen);
        }

        private void BtnRestoreDefaultConfig_Click(object sender, RoutedEventArgs e)
        {
            ResetConfigToDefaults(updateUi: true);
            SaveAppSettings();
            AppendLog("[CONFIG] 已恢复默认配置。", Brushes.Gold);
        }

        private void BtnImportConfig_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                OpenFileDialog dialog = new OpenFileDialog
                {
                    Title = T("导入配置文件", "Import config file"),
                    Filter = "SmarTest Settings (*.txt;*.cfg)|*.txt;*.cfg|All files (*.*)|*.*",
                    InitialDirectory = Directory.Exists(GetReportOutputFolder()) ? GetReportOutputFolder() : GetDefaultReportFolder()
                };

                if (dialog.ShowDialog(this) == true)
                {
                    if (!ApplySettingsFromFile(dialog.FileName, out string error))
                    {
                        MessageBox.Show(error, T("导入配置", "Import Config"), MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }

                    PopulateConfigPanel();
                    ApplyConfigToHeader();
                    SaveAppSettings();
                    RefreshMetrics();
                    RefreshWorkflowAndBinMonitor();
                    RefreshFooter();
                    DrawCurve();
                    AppendLog("[CONFIG] 已导入配置文件：" + dialog.FileName, Brushes.LightGreen);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, T("导入配置", "Import Config"), MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void BtnExportConfig_Click(object sender, RoutedEventArgs e)
        {
            if (!TryReadConfigPanel(out string error))
            {
                MessageBox.Show(error, T("配置", "Config"), MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            try
            {
                SaveFileDialog dialog = new SaveFileDialog
                {
                    Title = T("保存当前配置为文件", "Save current config as file"),
                    Filter = "SmarTest Settings (*.txt)|*.txt|All files (*.*)|*.*",
                    FileName = "SmarTestUI_settings_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".txt",
                    InitialDirectory = Directory.Exists(GetReportOutputFolder()) ? GetReportOutputFolder() : GetDefaultReportFolder()
                };

                if (dialog.ShowDialog(this) == true)
                {
                    File.WriteAllText(dialog.FileName, BuildSettingsContent(), Encoding.UTF8);
                    SaveAppSettings();
                    AppendLog("[CONFIG] 当前配置已另存为文件：" + dialog.FileName, Brushes.LightGreen);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, T("保存配置", "Save Config"), MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }


        #endregion

        #region UI Refresh

        private int TotalCount
        {
            get { return _passCount + _failCount; }
        }

        private double YieldPercent
        {
            get
            {
                if (TotalCount == 0)
                {
                    return 0;
                }

                return _passCount * 100.0 / TotalCount;
            }
        }

        private double AverageCycleTimeMs
        {
            get
            {
                if (_yieldHistory.Count == 0)
                {
                    return 0;
                }

                return _yieldHistory.Average(x => x.CycleTimeMs);
            }
        }

        private double Uph
        {
            get
            {
                if (AverageCycleTimeMs <= 0)
                {
                    return 0;
                }

                return 3600000.0 / AverageCycleTimeMs;
            }
        }

        private void ResetCounters()
        {
            _passCount = 0;
            _failCount = 0;
            _consecutiveFailCount = 0;
            _lastCurrent = 0;
            _lastResult = "--";
            _lastCycleTimeMs = 0;
            _yieldHistory.Clear();

            _isDriftEnabled = false;
            _driftOffsetMa = 0;
            _currentHealthScore = 100.0;
            _healthWarningRaised = false;
            _bin6WarningRaised = false;
            _parametricWarningRaised = false;
            _functionalWarningRaised = false;

            _consecutiveContactFailCount = 0;
            _consecutiveParametricFailCount = 0;
            _consecutiveFunctionalFailCount = 0;

            RefreshMetrics();
            RefreshWorkflowAndBinMonitor();
            RefreshOfflineAnalysisPanel();
            DrawCurve();
            RefreshFooter();
        }

        private void RefreshMetrics()
        {
            TxtTotal.Text = TotalCount.ToString();
            TxtPass.Text = _passCount.ToString();
            TxtFail.Text = _failCount.ToString();

            TxtYield.Text = YieldPercent.ToString("F2") + " %";
            double rolling100 = GetLatestRollingYieldForDisplay(100);
            TxtRolling100Yield.Text = rolling100 <= 0 ? "--" : rolling100.ToString("F2") + " %";
            TxtHealthScore.Text = _currentHealthScore.ToString("F1");

            if (TotalCount == 0)
            {
                TxtYield.Foreground = Brushes.Gold;
            }
            else if (YieldPercent >= 98)
            {
                TxtYield.Foreground = Brushes.LimeGreen;
            }
            else if (YieldPercent >= 95)
            {
                TxtYield.Foreground = Brushes.Gold;
            }
            else
            {
                TxtYield.Foreground = Brushes.Red;
            }

            txtCurrent.Text = _lastCurrent.ToString("F2") + " mA";
            txtCurrent.Foreground = _lastResult == "FAIL" ? Brushes.Red : Brushes.White;

            TxtLastResult.Text = _lastResult;
            TxtLastResult.Foreground = _lastResult == "PASS" ? Brushes.LimeGreen :
                                       _lastResult == "FAIL" ? Brushes.Red : Brushes.White;

            TxtCycleTime.Text = AverageCycleTimeMs.ToString("F0") + " ms";
            TxtCycleTime.Foreground = Brushes.White;
            TxtUph.Text = Uph.ToString("F0");
            TxtUph.Foreground = Brushes.White;
        }

        private void UpdateButtons()
        {
            bool local = _currentMode == ControlMode.LOCAL;

            BtnConnect.IsEnabled = !_isHsmsSelected;
            BtnAutoRun.IsEnabled = local && !_isAutoRunning && !_isFaulted && !_isAlarming;
            BtnStop.IsEnabled = local && (_isAutoRunning || _isPaused);
            BtnPause.IsEnabled = local && _isAutoRunning && !_isFaulted && !_isAlarming;

            BtnDrift.IsEnabled = _isAutoRunning && !_isFaulted && !_isAlarming;

            BtnEStop.IsEnabled = !_isFaulted;
            BtnReset.IsEnabled = _isFaulted || _isAlarming;
            BtnAnalyze.IsEnabled = _yieldHistory.Count > 0;
            BtnExportCsv.IsEnabled = _yieldHistory.Count > 0;

            BtnPause.Content = _isPaused ? T("继续测试 RESUME", "RESUME TEST") : T("暂停测试 PAUSE", "PAUSE TEST");
            BtnPause.Background = _isPaused ? Brushes.DeepSkyBlue : Brushes.Gold;
            BtnPause.Foreground = _isPaused ? Brushes.White : Brushes.Black;

            BtnDrift.Content = _isDriftEnabled
                ? string.Format(T("停止趋势偏移 DRIFT ({0:F2} mA)", "STOP DRIFT ({0:F2} mA)"), _driftOffsetMa)
                : T("注入趋势偏移 DRIFT", "INJECT DRIFT");

            BtnDrift.Background = _isDriftEnabled
                ? Brushes.OrangeRed
                : new SolidColorBrush((Color)ColorConverter.ConvertFromString("#7B61FF"));
        }

        private void UpdateStateText(string state, Brush brush, string description)
        {
            txtState.Text = state;
            txtState.Foreground = brush;
            txtStateDescription.Text = description;
        }

        private void ClearNonFatalWarningBanner()
        {
            if (_isAlarming || _isFaulted)
            {
                return;
            }

            brdAlarm.Visibility = Visibility.Collapsed;
            txtAlarm.Text = string.Empty;
        }

        private void RefreshWorkflowAndBinMonitor()
        {
            TxtBin1Summary.Text = FormatBinSummary(BinCode.NormalPass);
            TxtBin2Summary.Text = FormatBinSummary(BinCode.ParametricFail);
            TxtBin3Summary.Text = FormatBinSummary(BinCode.ContactFail);
            TxtBin4Summary.Text = FormatBinSummary(BinCode.FunctionalFail);
            TxtBin5Summary.Text = FormatBinSummary(BinCode.StrongPass);
            TxtBin6Summary.Text = FormatBinSummary(BinCode.MarginalPass);

            int maxFail = CalculateMaxConsecutiveFail();
            int maxBin2 = CalculateMaxConsecutiveBin(BinCode.ParametricFail);
            int maxBin3 = CalculateMaxConsecutiveBin(BinCode.ContactFail);
            int maxBin4 = CalculateMaxConsecutiveBin(BinCode.FunctionalFail);
            int maxBin6 = CalculateMaxConsecutiveBin(BinCode.MarginalPass);

            TxtRiskMaxFail.Text = maxFail.ToString();
            TxtRiskMaxBins.Text = $"B2={maxBin2} | B3={maxBin3} | B4={maxBin4} | B6={maxBin6}";

            SetRiskText(TxtRiskContact,
                GetBinRateForReport(BinCode.ContactFail) >= _bin3RiskRate || maxBin3 >= _contactFailStopCount,
                $"Bin3={GetBinRateForReport(BinCode.ContactFail):F2}% | MaxBin3={maxBin3} | Limit: {_bin3RiskRate:F1}% or Max>={_contactFailStopCount}");

            SetRiskText(TxtRiskParametric,
                GetBinRateForReport(BinCode.ParametricFail) >= _bin2RiskRate || maxBin2 >= _maxConsecutiveFailLimit,
                $"Bin2={GetBinRateForReport(BinCode.ParametricFail):F2}% | MaxBin2={maxBin2} | Limit: {_bin2RiskRate:F1}% or Max>={_maxConsecutiveFailLimit}");

            SetRiskText(TxtRiskFunctional,
                GetBinRateForReport(BinCode.FunctionalFail) >= _bin4RiskRate || maxBin4 >= 5,
                $"Bin4={GetBinRateForReport(BinCode.FunctionalFail):F2}% | MaxBin4={maxBin4} | Limit: {_bin4RiskRate:F1}% or Max>=5");

            double minHealth = _yieldHistory.Count == 0 ? _currentHealthScore : _yieldHistory.Min(x => x.HealthScore);
            SetRiskText(TxtRiskDrift,
                GetBinRateForReport(BinCode.MarginalPass) >= _bin6RiskRate || maxBin6 >= _maxConsecutiveFailLimit || minHealth <= _healthScorePauseThreshold,
                $"Bin6={GetBinRateForReport(BinCode.MarginalPass):F2}% | MaxBin6={maxBin6} | MinHealth={minHealth:F1}");

            if (_yieldHistory.Count == 0)
            {
                TxtFlowSN.Text = "SN------";
                TxtFlowCurrentStage.Text = "Stage: --";
                TxtFlowOpenShort.Text = "Open/Short: --";
                TxtFlowElectrical.Text = "Electrical: --";
                TxtFlowFunctional.Text = "Functional: --";
                TxtFlowFinalBin.Text = "Bin --";
                TxtFlowSuspect.Text = "Suspect: --";
                TxtFlowAction.Text = "Action: --";
                TxtFlowStageDetail.Text = "StageDetail: --";
                return;
            }

            TestRecord last = _yieldHistory[_yieldHistory.Count - 1];
            TxtFlowSN.Text = "SN" + last.Sequence.ToString("000000");
            TxtFlowCurrentStage.Text = "Stage: " + last.Stage;
            TxtFlowFinalBin.Text = $"Bin {(int)last.BinCode} {last.BinName}";
            TxtFlowSuspect.Text = "Suspect: " + last.SuspectType;
            TxtFlowAction.Text = "Action: " + last.OnlineAction;
            TxtFlowStageDetail.Text = "StageDetail: " + last.StageDetail;

            TxtFlowOpenShort.Text = "Open/Short: " + ExtractStageResult(last.StageDetail, "Open/Short");
            TxtFlowElectrical.Text = "Electrical: " + ExtractStageResult(last.StageDetail, "Electrical");
            TxtFlowFunctional.Text = "Functional: " + ExtractStageResult(last.StageDetail, "Functional");

            Brush flowBrush = last.IsPass ? Brushes.LimeGreen : GetBinBrush(new BinDecision { BinCode = last.BinCode, IsPass = last.IsPass });
            TxtFlowFinalBin.Foreground = flowBrush;
            TxtFlowAction.Foreground = last.OnlineAction == OnlineAction.LogOnly ? Brushes.LightGray : Brushes.Gold;
        }

        private string FormatBinSummary(BinCode bin)
        {
            return $"{CountBin(bin)} / {GetBinRateForReport(bin):F2}%";
        }

        private string ExtractStageResult(string detail, string key)
        {
            if (string.IsNullOrWhiteSpace(detail))
            {
                return "--";
            }

            string[] parts = detail.Split(';');
            foreach (string part in parts)
            {
                string trimmed = part.Trim();
                if (trimmed.StartsWith(key + "=", StringComparison.OrdinalIgnoreCase))
                {
                    return trimmed.Substring(key.Length + 1);
                }
            }

            return "--";
        }

        private void SetRiskText(TextBlock target, bool isRisk, string text)
        {
            target.Text = isRisk ? "RISK | " + text : "OK | " + text;
            target.Foreground = isRisk ? Brushes.OrangeRed : Brushes.LightGreen;
        }

        private void RefreshOfflineAnalysisPanel()
        {
            TxtOfflineTotal.Text = TotalCount.ToString();
            TxtOfflineYield.Text = YieldPercent.ToString("F2") + "%";
            TxtOfflineMaxFail.Text = CalculateMaxConsecutiveFail().ToString();

            string recommendation = _yieldHistory.Count == 0 ? T("NO DATA", "NO DATA") : BuildOfflineRecommendation();
            TxtOfflineDecision.Text = GetShortDecision(recommendation);
            TxtOfflineDecision.Foreground = Brushes.White;
            TxtOfflineRecommendation.Text = recommendation;

            TxtLastReportPath.Text = string.IsNullOrWhiteSpace(_lastReportPath)
                ? T("尚未生成报表", "No report generated")
                : _lastReportPath;
        }

        private string GetShortDecision(string recommendation)
        {
            if (string.IsNullOrWhiteSpace(recommendation))
            {
                return "NO DATA";
            }

            int slashIndex = recommendation.IndexOf('/');
            if (slashIndex > 0)
            {
                return recommendation.Substring(0, slashIndex).Trim();
            }

            return recommendation.Length > 24 ? recommendation.Substring(0, 24) + "..." : recommendation;
        }


        private bool IsChinese
        {
            get { return _currentLanguage == AppLanguage.Chinese; }
        }

        private string T(string chinese, string english)
        {
            return IsChinese ? chinese : english;
        }

        private void ApplyLanguage()
        {
            Title = IsChinese
                ? "SmarTest-100 ATE 监控系统 v0.8.1 - 配置导入导出"
                : "SmarTest-100 ATE Monitor v0.8.1 - Config Import Export";

            ApplyLanguageRecursive(this);
            UpdateButtons();
            RefreshMetrics();
            RefreshWorkflowAndBinMonitor();
            RefreshOfflineAnalysisPanel();
            RefreshFooter();
            UpdateChartRangeHint(0, 0, 0);
            SetLogFilter(_currentLogFilter);
            DrawCurve();
        }

        private void ApplyLanguageRecursive(DependencyObject root)
        {
            if (root is FrameworkElement fe && fe.Tag is string tag && tag.Contains("|"))
            {
                string[] parts = tag.Split(new[] { '|' }, 2);
                string value = T(parts[0], parts.Length > 1 ? parts[1] : parts[0]);

                if (root is TextBlock tb)
                {
                    tb.Text = value;
                }
                else if (root is HeaderedContentControl hcc)
                {
                    hcc.Header = value;
                }
                else if (root is ContentControl cc)
                {
                    cc.Content = value;
                }
            }

            foreach (object child in LogicalTreeHelper.GetChildren(root))
            {
                if (child is DependencyObject dep)
                {
                    ApplyLanguageRecursive(dep);
                }
            }
        }

        private string GetLogFilterTitle(LogViewFilter filter)
        {
            if (filter == LogViewFilter.Test)
            {
                return T("测试日志", "Test Logs");
            }

            if (filter == LogViewFilter.Hsms)
            {
                return T("通讯日志", "HSMS Logs");
            }

            if (filter == LogViewFilter.Alarm)
            {
                return T("报警日志", "Alarm Logs");
            }

            return T("全部日志", "All Logs");
        }

        private void ConfigureFooterDisplay()
        {
            if (TxtFooter == null)
            {
                return;
            }

            TxtFooter.TextTrimming = TextTrimming.CharacterEllipsis;
            TxtFooter.TextWrapping = TextWrapping.NoWrap;
            TxtFooter.ToolTip = "Ready";

            if (TxtFooter.Parent is DockPanel footerPanel)
            {
                DockPanel.SetDock(TxtFooter, Dock.Left);
                TxtFooter.Margin = new Thickness(0, 0, 12, 0);

                foreach (TextBlock item in footerPanel.Children.OfType<TextBlock>())
                {
                    item.TextTrimming = TextTrimming.CharacterEllipsis;
                    item.TextWrapping = TextWrapping.NoWrap;
                }
            }
        }

        private void RefreshFooter()
        {
            string hsms = _isHsmsSelected ? "SELECTED" : "NOT SELECTED";
            string drift = _isDriftEnabled ? $"ON({_driftOffsetMa:F2}mA)" : "OFF";

            List<double> rolling = BuildRollingYieldSeries(RollingYieldWindow, TrendSlopePointCount);
            string rollingText = rolling.Count > 0 ? rolling.Last().ToString("F2") + "%" : "--";

            string latestBin = "--";
            string latestStage = "--";
            if (_yieldHistory.Count > 0)
            {
                TestRecord last = _yieldHistory[_yieldHistory.Count - 1];
                latestBin = ((int)last.BinCode).ToString() + " " + last.BinName;
                latestStage = last.Stage.ToString();
            }

            string shortText = string.Format(
                IsChinese
                    ? "状态={0} | 模式={1} | 总数={2} | 良率={3:F2}% | 健康分={4:F1} | 最近Bin={5}"
                    : "State={0} | Mode={1} | Total={2} | Yield={3:F2}% | Health={4:F1} | LastBin={5}",
                txtState.Text,
                SimulationModeName,
                TotalCount,
                YieldPercent,
                _currentHealthScore,
                latestBin);

            string detailText = string.Format(
                IsChinese
                    ? "状态={0} | 模式={1} | 目标良率={2:F0}% | 控制权={3} | HSMS={4} | Drift={5} | 健康分={6:F1} | 总数={7} | 通过={8} | 失败={9} | 累计良率={10:F2}% | 滚动良率={11} | 阶段={12} | 最近Bin={13}"
                    : "State={0} | Mode={1} | TargetYield={2:F0}% | Control={3} | HSMS={4} | Drift={5} | Health={6:F1} | Total={7} | Pass={8} | Fail={9} | CumYield={10:F2}% | RollingYield={11} | Stage={12} | LastBin={13}",
                txtState.Text,
                SimulationModeName,
                _targetYieldPercent,
                _currentMode,
                hsms,
                drift,
                _currentHealthScore,
                TotalCount,
                _passCount,
                _failCount,
                YieldPercent,
                rollingText,
                latestStage,
                latestBin);

            TxtFooter.Text = shortText;
            TxtFooter.ToolTip = detailText;
        }

        private void DrawCurve()
        {
            if (ChartCanvas == null || YieldLine == null)
            {
                return;
            }

            _visibleChartPoints.Clear();
            _visibleChartValues.Clear();
            YieldLine.Points.Clear();

            ChartCanvas.Children.Clear();

            double width = ChartCanvas.ActualWidth;
            double height = ChartCanvas.ActualHeight;

            if (width < 100 || height < 80)
            {
                ChartCanvas.Children.Add(YieldLine);
                return;
            }

            int maxPoints = GetChartMaxPoints();
            List<double> rollingPoints = BuildRollingYieldSeries(RollingYieldWindow, maxPoints);

            if (rollingPoints.Count < 2)
            {
                ChartCanvas.Children.Add(YieldLine);
                AddChartText(T("等待滚动窗口数据...", "Waiting for rolling-window data..."), 20, 20, Brushes.Gray, 13);
                UpdateChartRangeHint(0, 0, rollingPoints.Count);
                return;
            }

            double actualMin = rollingPoints.Min();
            double actualMax = rollingPoints.Max();

            // Y 轴只根据当前显示窗口内的滚动良率自动缩放。
            // 目标线只在落入当前区间时显示，不再强行拉大 Y 轴范围。
            double dataMin = actualMin;
            double dataMax = actualMax;

            double span = Math.Max(2.0, dataMax - dataMin);
            double padding = Math.Max(1.0, span * 0.22);

            double minY = Math.Max(0, Math.Floor(dataMin - padding));
            double maxY = Math.Min(100, Math.Ceiling(dataMax + padding));

            if (maxY - minY < 6)
            {
                double mid = (maxY + minY) / 2.0;
                minY = Math.Max(0, Math.Floor(mid - 3));
                maxY = Math.Min(100, Math.Ceiling(mid + 3));
            }

            double left = 54;
            double right = 22;
            double top = 22;
            double bottom = 34;

            double chartWidth = width - left - right;
            double chartHeight = height - top - bottom;

            _chartLeft = left;
            _chartTop = top;
            _chartWidth = chartWidth;
            _chartHeight = chartHeight;
            _chartMinY = minY;
            _chartMaxY = maxY;

            DrawAdaptiveGuideLine(_targetYieldPercent, $"UAT Target {_targetYieldPercent:F0}%", Brushes.White, minY, maxY, top, chartHeight, left, chartWidth);
            DrawExtremaGuideLine(actualMax, $"High {actualMax:F2}%", Brushes.DeepSkyBlue, minY, maxY, top, chartHeight, left, chartWidth);

            if (Math.Abs(actualMax - actualMin) > 0.01)
            {
                DrawExtremaGuideLine(actualMin, $"Low {actualMin:F2}%", Brushes.Gold, minY, maxY, top, chartHeight, left, chartWidth);
            }

            for (int i = 0; i < rollingPoints.Count; i++)
            {
                double x = rollingPoints.Count == 1 ? left : left + i * chartWidth / (rollingPoints.Count - 1);
                double y = MapYieldToY(rollingPoints[i], minY, maxY, top, chartHeight);
                Point point = new Point(x, y);
                YieldLine.Points.Add(point);
                _visibleChartPoints.Add(point);
                _visibleChartValues.Add(rollingPoints[i]);
            }

            ChartCanvas.Children.Add(YieldLine);

            if (YieldLine.Points.Count > 0)
            {
                Point last = YieldLine.Points[YieldLine.Points.Count - 1];

                Ellipse dot = new Ellipse
                {
                    Width = 8,
                    Height = 8,
                    Fill = rollingPoints.Last() >= _targetYieldPercent ? Brushes.LimeGreen : Brushes.Red,
                    Stroke = Brushes.White,
                    StrokeThickness = 1
                };

                Canvas.SetLeft(dot, last.X - 4);
                Canvas.SetTop(dot, last.Y - 4);
                ChartCanvas.Children.Add(dot);
            }

            double latestRollingYield = rollingPoints.Last();

            AddChartText(
                IsChinese
                    ? $"Mode {SimulationModeName} | {GetChartRangeTitle()} | 当前窗口 {latestRollingYield:F2}% | High {actualMax:F2}% / Low {actualMin:F2}% | Health {_currentHealthScore:F1}"
                    : $"Mode {SimulationModeName} | {GetChartRangeTitle()} | Window {latestRollingYield:F2}% | High {actualMax:F2}% / Low {actualMin:F2}% | Health {_currentHealthScore:F1}",
                Math.Max(60, width - 760),
                10,
                Brushes.White,
                13);

            UpdateChartRangeHint(minY, maxY, rollingPoints.Count);
        }

        private void DrawAdaptiveGuideLine(double yield, string label, Brush brush, double minY, double maxY, double top, double chartHeight, double left, double chartWidth)
        {
            if (yield < minY || yield > maxY)
            {
                return;
            }

            double y = MapYieldToY(yield, minY, maxY, top, chartHeight);

            Line line = new Line
            {
                X1 = left,
                X2 = left + chartWidth,
                Y1 = y,
                Y2 = y,
                Stroke = brush,
                StrokeThickness = 1,
                Opacity = 0.65,
                StrokeDashArray = new DoubleCollection { 4, 4 }
            };

            ChartCanvas.Children.Add(line);
            AddChartText(label, 8, y - 9, brush, 11);
        }

        private void DrawExtremaGuideLine(double yield, string label, Brush brush, double minY, double maxY, double top, double chartHeight, double left, double chartWidth)
        {
            if (yield < minY || yield > maxY)
            {
                return;
            }

            double y = MapYieldToY(yield, minY, maxY, top, chartHeight);

            Line line = new Line
            {
                X1 = left,
                X2 = left + chartWidth,
                Y1 = y,
                Y2 = y,
                Stroke = brush,
                StrokeThickness = 1,
                Opacity = 0.90,
                StrokeDashArray = new DoubleCollection { 2, 4 }
            };

            ChartCanvas.Children.Add(line);
            AddChartText(label, 8, y - 9, brush, 11);
        }

        private void ChartCanvas_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
        {
            if (ChartCanvas == null || _visibleChartPoints.Count == 0)
            {
                return;
            }

            Point mouse = e.GetPosition(ChartCanvas);

            if (mouse.X < _chartLeft || mouse.X > _chartLeft + _chartWidth || mouse.Y < _chartTop - 12 || mouse.Y > _chartTop + _chartHeight + 12)
            {
                ClearChartHover();
                return;
            }

            int nearestIndex = 0;
            double nearestDistance = double.MaxValue;

            for (int i = 0; i < _visibleChartPoints.Count; i++)
            {
                double d = Math.Abs(_visibleChartPoints[i].X - mouse.X);
                if (d < nearestDistance)
                {
                    nearestDistance = d;
                    nearestIndex = i;
                }
            }

            DrawChartHover(nearestIndex);
        }

        private void ChartCanvas_MouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
        {
            ClearChartHover();
        }

        private void DrawChartHover(int index)
        {
            if (ChartCanvas == null || index < 0 || index >= _visibleChartPoints.Count || index >= _visibleChartValues.Count)
            {
                return;
            }

            ClearChartHover();

            Point p = _visibleChartPoints[index];
            double value = _visibleChartValues[index];
            Brush hoverBrush = Brushes.Orange;

            Line vertical = new Line
            {
                X1 = p.X,
                X2 = p.X,
                Y1 = _chartTop,
                Y2 = _chartTop + _chartHeight,
                Stroke = hoverBrush,
                StrokeThickness = 1,
                Opacity = 0.85,
                StrokeDashArray = new DoubleCollection { 3, 3 },
                Tag = "ChartHover"
            };

            Line horizontal = new Line
            {
                X1 = _chartLeft,
                X2 = p.X,
                Y1 = p.Y,
                Y2 = p.Y,
                Stroke = hoverBrush,
                StrokeThickness = 1,
                Opacity = 0.85,
                StrokeDashArray = new DoubleCollection { 3, 3 },
                Tag = "ChartHover"
            };

            Ellipse dot = new Ellipse
            {
                Width = 9,
                Height = 9,
                Fill = hoverBrush,
                Stroke = Brushes.White,
                StrokeThickness = 1,
                Tag = "ChartHover"
            };

            Canvas.SetLeft(dot, p.X - 4.5);
            Canvas.SetTop(dot, p.Y - 4.5);

            TextBlock yLabel = new TextBlock
            {
                Text = value.ToString("F2") + "%",
                Foreground = hoverBrush,
                FontSize = 12,
                FontWeight = FontWeights.Bold,
                Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#101216")),
                Padding = new Thickness(3, 1, 3, 1),
                Tag = "ChartHover"
            };

            Canvas.SetLeft(yLabel, 6);
            Canvas.SetTop(yLabel, p.Y - 11);

            string pointText = IsChinese
                ? $"点 {index + 1}/{_visibleChartValues.Count}  良率 {value:F2}%"
                : $"Point {index + 1}/{_visibleChartValues.Count}  Yield {value:F2}%";

            TextBlock pointLabel = new TextBlock
            {
                Text = pointText,
                Foreground = hoverBrush,
                FontSize = 12,
                FontWeight = FontWeights.Bold,
                Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#101216")),
                Padding = new Thickness(4, 2, 4, 2),
                Tag = "ChartHover"
            };

            double labelX = Math.Min(p.X + 10, _chartLeft + _chartWidth - 210);
            double labelY = Math.Max(_chartTop + 4, p.Y - 26);
            Canvas.SetLeft(pointLabel, labelX);
            Canvas.SetTop(pointLabel, labelY);

            ChartCanvas.Children.Add(vertical);
            ChartCanvas.Children.Add(horizontal);
            ChartCanvas.Children.Add(dot);
            ChartCanvas.Children.Add(yLabel);
            ChartCanvas.Children.Add(pointLabel);
        }

        private void ClearChartHover()
        {
            if (ChartCanvas == null)
            {
                return;
            }

            for (int i = ChartCanvas.Children.Count - 1; i >= 0; i--)
            {
                if (ChartCanvas.Children[i] is FrameworkElement element && element.Tag as string == "ChartHover")
                {
                    ChartCanvas.Children.RemoveAt(i);
                }
            }
        }

        private double MapYieldToY(double yield, double minY, double maxY, double top, double chartHeight)
        {
            if (maxY - minY < 0.0001)
            {
                return top + chartHeight / 2.0;
            }

            double value = Math.Max(minY, Math.Min(maxY, yield));
            double ratio = (value - minY) / (maxY - minY);

            return top + chartHeight - ratio * chartHeight;
        }

        private int GetChartMaxPoints()
        {
            if (_chartRangeMode == ChartRangeMode.Last100)
            {
                return 100;
            }

            if (_chartRangeMode == ChartRangeMode.Last1000)
            {
                return 1000;
            }

            if (_chartRangeMode == ChartRangeMode.Last10000)
            {
                return 10000;
            }

            return int.MaxValue;
        }

        private string GetChartRangeTitle()
        {
            if (_chartRangeMode == ChartRangeMode.Last100)
            {
                return T("近100片", "Last 100");
            }

            if (_chartRangeMode == ChartRangeMode.Last1000)
            {
                return T("近1000片", "Last 1000");
            }

            if (_chartRangeMode == ChartRangeMode.Last10000)
            {
                return T("近10000片", "Last 10000");
            }

            return T("全部", "All");
        }

        private void UpdateChartRangeHint(double minY, double maxY, int visiblePoints)
        {
            if (TxtChartRangeHint == null)
            {
                return;
            }

            if (visiblePoints <= 0)
            {
                TxtChartRangeHint.Text = GetChartRangeTitle() + " | " + T("Y轴自适应", "Y Auto");
                return;
            }

            TxtChartRangeHint.Text = IsChinese ? $"{GetChartRangeTitle()} | 点数={visiblePoints} | Y={minY:F0}~{maxY:F0}%" : $"{GetChartRangeTitle()} | Points={visiblePoints} | Y={minY:F0}~{maxY:F0}%";
        }

        private void ConfigureChartRangeButtons()
        {
            SetChartRangeMode(ChartRangeMode.Last100);
        }

        private void SetChartRangeMode(ChartRangeMode mode)
        {
            _chartRangeMode = mode;

            HighlightChartButton(BtnChartLast100, mode == ChartRangeMode.Last100);
            HighlightChartButton(BtnChartLast1000, mode == ChartRangeMode.Last1000);
            HighlightChartButton(BtnChartLast10000, mode == ChartRangeMode.Last10000);
            HighlightChartButton(BtnChartAll, mode == ChartRangeMode.All);

            DrawCurve();
        }

        private void HighlightChartButton(Button? button, bool selected)
        {
            if (button == null)
            {
                return;
            }

            button.Background = selected
                ? new SolidColorBrush((Color)ColorConverter.ConvertFromString("#17A2B8"))
                : new SolidColorBrush((Color)ColorConverter.ConvertFromString("#2B303A"));
        }

        private void BtnChartLast100_Click(object sender, RoutedEventArgs e)
        {
            SetChartRangeMode(ChartRangeMode.Last100);
        }

        private void BtnChartLast1000_Click(object sender, RoutedEventArgs e)
        {
            SetChartRangeMode(ChartRangeMode.Last1000);
        }

        private void BtnChartLast10000_Click(object sender, RoutedEventArgs e)
        {
            SetChartRangeMode(ChartRangeMode.Last10000);
        }

        private void BtnChartAll_Click(object sender, RoutedEventArgs e)
        {
            SetChartRangeMode(ChartRangeMode.All);
        }

        private void AddChartText(string text, double x, double y, Brush brush, double fontSize)
        {
            TextBlock tb = new TextBlock
            {
                Text = text,
                Foreground = brush,
                FontSize = fontSize,
                FontWeight = FontWeights.Bold
            };

            Canvas.SetLeft(tb, x);
            Canvas.SetTop(tb, y);
            ChartCanvas.Children.Add(tb);
        }

        private void ConfigureLogFilterButtons()
        {
            SetLogFilter(LogViewFilter.All);
        }

        private void BtnLogAll_Click(object sender, RoutedEventArgs e)
        {
            SetLogFilter(LogViewFilter.All);
        }

        private void BtnLogTest_Click(object sender, RoutedEventArgs e)
        {
            SetLogFilter(LogViewFilter.Test);
        }

        private void BtnLogHsms_Click(object sender, RoutedEventArgs e)
        {
            SetLogFilter(LogViewFilter.Hsms);
        }

        private void BtnLogAlarm_Click(object sender, RoutedEventArgs e)
        {
            SetLogFilter(LogViewFilter.Alarm);
        }

        private void SetLogFilter(LogViewFilter filter)
        {
            _currentLogFilter = filter;
            if (TxtLogFilterHint != null)
            {
                TxtLogFilterHint.Text = GetLogFilterTitle(filter);
            }

            SetLogFilterButtonStyle(BtnLogAll, filter == LogViewFilter.All);
            SetLogFilterButtonStyle(BtnLogTest, filter == LogViewFilter.Test);
            SetLogFilterButtonStyle(BtnLogHsms, filter == LogViewFilter.Hsms);
            SetLogFilterButtonStyle(BtnLogAlarm, filter == LogViewFilter.Alarm);

            RenderLogView(true);
        }

        private void SetLogFilterButtonStyle(Button button, bool active)
        {
            if (button == null)
            {
                return;
            }

            button.Background = active
                ? new SolidColorBrush((Color)ColorConverter.ConvertFromString("#4EB9E6"))
                : new SolidColorBrush((Color)ColorConverter.ConvertFromString("#2B303A"));

            button.Foreground = active ? Brushes.Black : Brushes.White;
        }

        private bool IsLogVisible(UiLogEntry entry)
        {
            return _currentLogFilter == LogViewFilter.All || entry.Category == _currentLogFilter;
        }

        private LogViewFilter InferLogCategory(string message)
        {
            string upper = message.ToUpperInvariant();

            if (upper.Contains("[TEST]") || upper.Contains("[QUALITY LOG]"))
            {
                return LogViewFilter.Test;
            }

            if (upper.Contains("[HSMS]") || upper.Contains("[REMOTE]") || upper.Contains("[RECIPE]") ||
                upper.Contains("[NET]") || upper.Contains("[RECV]") || upper.Contains("[SEND]"))
            {
                return LogViewFilter.Hsms;
            }

            if (upper.Contains("[ALARM]") || upper.Contains("[ONLINE WARNING]") || upper.Contains("[ONLINE PAUSE]") ||
                upper.Contains("[E-STOP]") || upper.Contains("[ERROR]") || upper.Contains("[ERR]"))
            {
                return LogViewFilter.Alarm;
            }

            return LogViewFilter.All;
        }

        private void RenderLogView(bool scrollToEnd)
        {
            if (LogListBox == null)
            {
                return;
            }

            LogListBox.Items.Clear();

            foreach (UiLogEntry entry in _uiLogs.Where(IsLogVisible))
            {
                LogListBox.Items.Add(CreateLogTextBlock(entry));
            }

            if (scrollToEnd && LogListBox.Items.Count > 0)
            {
                LogListBox.ScrollIntoView(LogListBox.Items[LogListBox.Items.Count - 1]);
            }
        }

        private TextBlock CreateLogTextBlock(UiLogEntry entry)
        {
            return new TextBlock
            {
                Text = entry.Text,
                Foreground = entry.Brush,
                FontFamily = new FontFamily("Consolas"),
                FontSize = 13,
                TextWrapping = TextWrapping.NoWrap,
                Margin = new Thickness(2, 1, 2, 1)
            };
        }

        private void ConfigureCopyableLog()
        {
            if (LogListBox == null)
            {
                return;
            }

            // 允许一次选择多行日志。用户可以：
            // 1. 鼠标选中一行或多行后 Ctrl+C
            // 2. Ctrl+A 全选日志
            // 3. 右键菜单复制选中日志或全部日志
            LogListBox.SelectionMode = SelectionMode.Extended;
            LogListBox.KeyDown += LogListBox_KeyDown;

            ContextMenu menu = new ContextMenu();

            MenuItem copySelectedItem = new MenuItem
            {
                Header = "复制选中日志"
            };
            copySelectedItem.Click += (s, e) => CopySelectedLogsToClipboard();

            MenuItem copyAllItem = new MenuItem
            {
                Header = "复制全部日志"
            };
            copyAllItem.Click += (s, e) => CopyAllLogsToClipboard();

            menu.Items.Add(copySelectedItem);
            menu.Items.Add(copyAllItem);

            LogListBox.ContextMenu = menu;
        }

        private void LogListBox_KeyDown(object sender, KeyEventArgs e)
        {
            if ((Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control && e.Key == Key.C)
            {
                CopySelectedLogsToClipboard();
                e.Handled = true;
                return;
            }

            if ((Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control && e.Key == Key.A)
            {
                LogListBox.SelectAll();
                e.Handled = true;
            }
        }

        private void CopySelectedLogsToClipboard()
        {
            if (LogListBox.SelectedItems.Count == 0)
            {
                AppendLog("[SYSTEM] 未选中日志。请先点击日志行，或按 Ctrl+A 全选后再复制。", Brushes.Gold);
                return;
            }

            List<string> lines = LogListBox.SelectedItems
                .Cast<object>()
                .Select(GetLogItemText)
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .ToList();

            if (lines.Count == 0)
            {
                AppendLog("[SYSTEM] 没有可复制的日志内容。", Brushes.Gold);
                return;
            }

            Clipboard.SetText(string.Join(Environment.NewLine, lines));
            AppendLog($"[SYSTEM] 已复制 {lines.Count} 行选中日志到剪贴板。", Brushes.LightGreen);
        }

        private void CopyAllLogsToClipboard()
        {
            List<string> lines = LogListBox.Items
                .Cast<object>()
                .Select(GetLogItemText)
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .ToList();

            if (lines.Count == 0)
            {
                AppendLog("[SYSTEM] 当前没有可复制的日志。", Brushes.Gold);
                return;
            }

            Clipboard.SetText(string.Join(Environment.NewLine, lines));
            AppendLog($"[SYSTEM] 已复制全部 {lines.Count} 行日志到剪贴板。", Brushes.LightGreen);
        }

        private string GetLogItemText(object item)
        {
            if (item is TextBlock tb)
            {
                return tb.Text;
            }

            return item?.ToString() ?? string.Empty;
        }

        private void AppendLog(string message, Brush brush)
        {
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.Invoke(() => AppendLog(message, brush));
                return;
            }

            UiLogEntry entry = new UiLogEntry
            {
                Text = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] {message}",
                Brush = brush,
                Category = InferLogCategory(message)
            };

            _uiLogs.Add(entry);

            while (_uiLogs.Count > MaxLogLines)
            {
                _uiLogs.RemoveAt(0);
            }

            RenderLogView(true);
        }

        #endregion

        #region Helper Classes

        public class OptionsWrapper<T> : IOptions<T> where T : class, new()
        {
            public OptionsWrapper(T value)
            {
                Value = value;
            }

            public T Value { get; }
        }

        public class SimpleSecsLogger : ISecsGemLogger
        {
            private readonly Action<string, Brush> _log;

            public SimpleSecsLogger(Action<string, Brush> log)
            {
                _log = log;
            }

            public void MessageIn(SecsMessage message, int id)
            {
                _log($"<-- [RECV] S{message.S}F{message.F}", Brushes.White);
            }

            public void MessageOut(SecsMessage message, int id)
            {
                _log($"--> [SEND] S{message.S}F{message.F}", Brushes.Gray);
            }

            public void Info(string message)
            {
                _log("[NET] " + message, Brushes.LightGray);
            }

            public void Warning(string message)
            {
                _log("[WARN] " + message, Brushes.Gold);
            }

            public void Error(string message, SecsMessage? rm = null, Exception? ex = null)
            {
                string text = ex == null ? message : message + " | " + ex.Message;
                _log("[ERR] " + text, Brushes.Red);
            }
        }

        protected override void OnClosed(EventArgs e)
        {
            try
            {
                _appCts.Cancel();
                _connectionCts?.Cancel();
                _motionCts.Cancel();

                _workGate.Set();

                _connectionCts?.Dispose();
                _motionCts.Dispose();
                _appCts.Dispose();
                _workGate.Dispose();
            }
            catch
            {
            }

            base.OnClosed(e);
        }

        #endregion
    }
}
