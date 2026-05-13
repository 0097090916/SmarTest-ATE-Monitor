using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Shapes;
using Microsoft.Extensions.Options;
using Secs4Net;

namespace SmarTestUI
{
    // ==========================================
    // 工业级数据模具 (Class)：规避 NullReferenceException
    // ==========================================
    public class TestRecord
    {
        public DateTime TestTime { get; set; }
        public double CurrentVal { get; set; }
        public bool IsPass { get; set; }
        public double CumulativeYield { get; set; }
        public string ErrorCode { get; set; } = "NONE"; // 强制初始值，极其安全
    }

    public partial class MainWindow : Window
    {
        public enum ControlMode { OFFLINE, LOCAL, REMOTE }

        private ISecsGem? _secsGem;
        private ISecsConnection? _connector;
        private CancellationTokenSource? _cts;

        private ControlMode _currentMode = ControlMode.LOCAL;
        private string _activeRecipe = "DEFAULT_V1";
        private double _currentUcl = 8.50;

        private bool _isAutoRunning = false;
        private bool _isPaused = false;
        private bool _isFaulted = false;

        // 🚀 终极架构核心 1：唯一的生产闸机 (初始为红灯 false)
        private ManualResetEventSlim _workGate = new ManualResetEventSlim(false);

        // ⚡ 终极架构核心 2：物理运动切断器 (高压电击令牌，用于瞬间急停)
        private CancellationTokenSource _motionCts = new CancellationTokenSource();

        private int _passCount = 0, _failCount = 0;
        private int _consecutiveFailCount = 0;
        private bool _isAlarming = false;

        private List<TestRecord> _yieldHistory = new List<TestRecord>();

        private const int MinSampleForSpc = 50;
        private const int TrendCheckDistance = 10;
        private const double AngleDropThreshold = 2.0;

        public MainWindow()
        {
            InitializeComponent();
            InitializeSecsGem();
            UpdateUIByControlMode();

            // 👷 雇佣唯一的驻厂高级技工 (整个软件生命周期只执行一次 Task.Run)
            _ = Task.Run(async () => {
                while (true) // 只要软件开着，工人永远在车间
                {
                    try // ⚡ 给工人穿上防晕厥护甲
                    {
                        // 1. 安检门：红灯睡觉，绿灯放行
                        _workGate.Wait();

                        // 2. 物理互锁：如果报警了，工人自己拉下闸门并跳过本次
                        if (_isFaulted || _isAlarming)
                        {
                            _workGate.Reset();
                            continue;
                        }

                        // 3. 纯粹干活：传入令牌，受急停控制
                        await RunSingleTestLogicAsync(_motionCts.Token);

                        // 4. 流水线流转延时：同样传入令牌，受急停控制
                        await Task.Delay(800, _motionCts.Token);
                    }
                    catch (OperationCanceledException)
                    {
                        // ⚡ 被急停电晕了！动作被瞬间切断，跑到这里。
                        // 啥都不用做，下一圈循环会被 _workGate (红灯) 死死拦住。
                        Dispatcher.Invoke(() => LogWarning("[SYSTEM] 收到硬急停信号，物理执行动作已被瞬间切断！"));
                    }
                }
            });
        }

        #region 配方管理与重置核心
        private void ApplyRecipe(string name, double ucl)
        {
            _activeRecipe = name;
            _currentUcl = ucl;
            Dispatcher.Invoke(() => {
                txtRecipeName.Text = _activeRecipe;
                txtUcl.Text = $"上限: ≤ {_currentUcl:F2} mA";
                LogWarning($"[RECIPE] 已成功应用新配方: {name}, 判定门限调整为 {ucl:F2} mA");
                ResetCounters();
            });
        }

        private void ResetCounters()
        {
            _passCount = 0; _failCount = 0; _consecutiveFailCount = 0;
            _yieldHistory.Clear();
            Dispatcher.Invoke(() => {
                txtYield.Text = "0.00 %";
                txtStats.Text = "Pass: 0 | Fail: 0";
                DrawCurve();
            });
        }
        #endregion

        #region 控制权限管理
        private void CmbControlMode_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (cmbControlMode == null || !IsLoaded) return;
            var selectedStr = ((ComboBoxItem)cmbControlMode.SelectedItem).Content.ToString();
            if (Enum.TryParse(selectedStr, out ControlMode newMode))
            {
                _currentMode = newMode;
                LogWarning($"[SYSTEM] 机台控制权限切换为: {_currentMode}");
                UpdateUIByControlMode();
            }
        }

        private void UpdateUIByControlMode()
        {
            if (_isFaulted || _isAlarming) return;
            Dispatcher.Invoke(() => {
                BtnAutoRun.IsEnabled = (_currentMode == ControlMode.LOCAL);
            });
        }
        #endregion

        #region 自动连测流控 (UI 成为纯粹的业务与信号灯调度员)
        private void BtnAutoRun_Click(object sender, RoutedEventArgs e)
        {
            if (_isFaulted || _isAlarming) { LogFail("机台处于 FAULT/ALARM 状态，请先复位！"); return; }

            // ==========================================
            // 场景 A：结束批次 (LOT END)
            // ==========================================
            if (_isAutoRunning)
            {
                _isAutoRunning = false;

                // 🚦 核心控制：直接切断唯一闸机电源（红灯）
                _workGate.Reset();

                BtnAutoRun.Content = "自动连测";
                BtnAutoRun.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#28A745"));

                BtnPause.Content = "暂停测试";
                BtnPause.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#6C757D"));
                BtnPause.IsEnabled = false;

                txtState.Text = "IDLE";
                txtState.Foreground = Brushes.Gold;

                LogNormal(">>> [AUTO] 批次测试结束 (LOT END)。");
                if (_yieldHistory.Any()) LogNormal($"[数据保护] 自动在本地生成 {_yieldHistory.Count} 颗芯片测试报告副本。");
                return;
            }

            // ==========================================
            // 场景 B：启动新批次 (LOT START)
            // ==========================================
            ResetCounters();

            _isAutoRunning = true;
            _isPaused = false;

            BtnAutoRun.Content = "停止连测";
            BtnAutoRun.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#6C757D"));

            BtnPause.IsEnabled = (_currentMode == ControlMode.LOCAL);
            BtnPause.Content = "暂停测试";
            BtnPause.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#FFC107"));

            LogNormal(">>> [AUTO] 开启全新连测批次 (LOT START)...");

            // 🚦 核心控制：打开绿灯，一直在等候的工人开始干活！
            _workGate.Set();
        }

        private void BtnPause_Click(object sender, RoutedEventArgs e)
        {
            if (!_isAutoRunning) return;
            _isPaused = !_isPaused;
            if (_isPaused)
            {
                // 🚦 暂停：切断绿灯（红灯），工人干完手头这颗，会在下一圈的门口睡着 (软停止)
                _workGate.Reset();

                txtState.Text = "PAUSED"; txtState.Foreground = Brushes.Cyan;
                BtnPause.Content = "继续测试";
                BtnPause.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#17A2B8"));
                LogWarning("[SYSTEM] 循环已挂起 (PAUSED)。");
            }
            else
            {
                txtState.Text = "EXECUTING"; txtState.Foreground = Brushes.DarkOrange;
                BtnPause.Content = "暂停测试";
                BtnPause.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#FFC107"));
                LogNormal("[SYSTEM] 循环恢复 (EXECUTING)...");

                // 🚦 继续：直接打开绿灯，不管其他事情
                _workGate.Set();
            }
        }

        private void BtnEStop_Click(object sender, RoutedEventArgs e)
        {
            _isAutoRunning = false; _isFaulted = true; _isPaused = false;

            // 🚦 急停核心 1：切断闸机电源
            _workGate.Reset();
            // ⚡ 急停核心 2：瞬间引爆电击项圈！物理动作瞬间中断！
            _motionCts.Cancel();

            Dispatcher.Invoke(() => {
                txtState.Text = "EMG STOP"; txtState.Foreground = Brushes.Red;
                brdAlarm.Visibility = Visibility.Visible;
                txtAlarm.Text = "⚠ EMERGENCY STOP PRESSED\n所有物理动作已强制切断";
                BtnAutoRun.IsEnabled = false;
                BtnPause.IsEnabled = false;
                LogFail("[!!!] 急停动作触发！任务被瞬间中断。");
            });
            _ = SendAlarmAsync(911, "EMERGENCY STOP");
        }

        private void BtnReset_Click(object sender, RoutedEventArgs e)
        {
            _isAutoRunning = false;
            _isPaused = false;
            _isFaulted = false;
            _isAlarming = false;

            // 🚦 复位：保证是红灯
            _workGate.Reset();

            // ⚡ 电击项圈一旦引爆就烧毁了，复位时必须换发一个新的令牌生成器
            _motionCts.Dispose();
            _motionCts = new CancellationTokenSource();

            ResetCounters();

            Dispatcher.Invoke(() => {
                brdAlarm.Visibility = Visibility.Collapsed;
                txtState.Text = "IDLE"; txtState.Foreground = Brushes.Gold;

                BtnAutoRun.Content = "自动连测";
                BtnAutoRun.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#28A745"));

                BtnPause.Content = "暂停测试";
                BtnPause.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#6C757D"));
                BtnPause.IsEnabled = false;

                LogNormal("[SYSTEM] 机台已执行深度复位 (Full Reset)，所有状态归零。");
                UpdateUIByControlMode();
            });
        }
        #endregion

        #region LINQ 报表分析
        private void BtnAnalyze_Click(object sender, RoutedEventArgs e)
        {
            if (_yieldHistory.Count == 0)
            {
                LogWarning("当前没有测试数据可供分析！");
                return;
            }

            var badChips = _yieldHistory.Where(die => die.IsPass == false).ToList();

            LogWarning($"\n========== [SPC 瞬时大盘分析] ==========");
            LogWarning($"已为您扫描 {_yieldHistory.Count} 颗历史数据。");
            LogFail($"筛选出不良品共计: {badChips.Count} 颗");

            if (badChips.Any())
            {
                double maxCurrent = badChips.Max(die => die.CurrentVal);
                LogFail($"其中最严重的不合格漏电流高达: {maxCurrent:F2} mA");

                var dangerousChips = badChips.Where(die => die.ErrorCode == "ERR_HIGH_CURRENT").ToList();
                LogWarning($"触发 ERR_HIGH_CURRENT 的占比: {dangerousChips.Count} / {badChips.Count}");
            }
            LogWarning($"=======================================\n");
        }
        #endregion

        #region 核心测试与 SPC 逻辑
        // ⚡ 方法签名新增 CancellationToken
        private async Task RunSingleTestLogicAsync(CancellationToken token)
        {
            Dispatcher.Invoke(() => { txtState.Text = "EXECUTING"; txtState.Foreground = Brushes.DarkOrange; });

            // ⚡ 让测试前摇受急停控制
            await Task.Delay(500, token);

            Random rnd = new Random();
            double val = rnd.NextDouble() * 10;
            bool isPass = val <= _currentUcl;

            Dispatcher.Invoke(() => {
                txtCurrent.Text = $"{val:F2} mA";
                txtCurrent.Foreground = isPass ? Brushes.LimeGreen : Brushes.Red;
                if (isPass) { _passCount++; _consecutiveFailCount = 0; LogNormal($"判定: PASS ({val:F2} mA)"); }
                else { _failCount++; _consecutiveFailCount++; LogFail($"判定: FAIL ({val:F2} mA)"); }

                int total = _passCount + _failCount;
                double yield = ((double)_passCount / total) * 100;

                TestRecord newRecord = new TestRecord
                {
                    TestTime = DateTime.Now,
                    CurrentVal = val,
                    IsPass = isPass,
                    CumulativeYield = yield,
                    ErrorCode = isPass ? "NONE" : "ERR_HIGH_CURRENT"
                };
                _yieldHistory.Add(newRecord);

                txtYield.Text = $"{yield:F2} %";
                txtStats.Text = $"Pass: {_passCount} | Fail: {_failCount}";
                DrawCurve();

                if (!_isPaused && _isAutoRunning && !_isAlarming) { txtState.Text = "IDLE"; txtState.Foreground = Brushes.Gold; }

                if (!_isAlarming)
                {
                    if (_consecutiveFailCount >= 3) _ = TriggerSpcAlarmAsync(101, "HARDWARE_ERR: 连续 3 次失败", "#FF0000");
                    else if (total > MinSampleForSpc)
                    {
                        double pastYield = _yieldHistory[total - TrendCheckDistance - 1].CumulativeYield;
                        double dropAngle = pastYield - yield;
                        if (dropAngle > AngleDropThreshold) _ = TriggerSpcAlarmAsync(102, $"TREND_DRIFT: 良率陡降", "#FF8800");
                    }
                }
            });
            await SendEventReportAsync(val, isPass ? "PASS" : "FAIL");
        }

        private async Task TriggerSpcAlarmAsync(uint alid, string alarmText, string colorHex)
        {
            _isAlarming = true; _isAutoRunning = false;

            // 🚦 触发报警：立刻拉下总闸 (相当于软停止)
            _workGate.Reset();

            Dispatcher.Invoke(() => {
                brdAlarm.Visibility = Visibility.Visible;
                txtAlarm.Text = $"⚠ {alarmText}";
                BtnAutoRun.IsEnabled = false;
                BtnPause.IsEnabled = false;
                LogWarning($"[SPC 拦截] {alarmText}");
            });
            await SendAlarmAsync(alid, alarmText);
        }
        #endregion

        #region SECS/GEM 通讯实现
        private void InitializeSecsGem()
        {
            var logger = new SimpleSecsLogger((msg, color) => Dispatcher.Invoke(() => AppendLog(msg, color)));
            var options = new SecsGemOptions { IpAddress = "127.0.0.1", Port = 5000, IsActive = false, DeviceId = 0 };
            _connector = new HsmsConnection(new OptionsWrapper<SecsGemOptions>(options), logger);

            _connector.ConnectionChanged += (s, state) => Dispatcher.Invoke(() => {
                if (state == ConnectionState.Selected) statusLed.Fill = Brushes.LimeGreen;
                else if (state == ConnectionState.Connecting || state == ConnectionState.Retry) statusLed.Fill = Brushes.Gold;
                else statusLed.Fill = Brushes.Gray;
            });

            _secsGem = new SecsGem(new OptionsWrapper<SecsGemOptions>(options), _connector, logger);
            RunMessageLoop();
        }

        private void RunMessageLoop()
        {
            _ = Task.Run(async () => {
                if (_secsGem == null) return;
                try
                {
                    await foreach (var primary in _secsGem.GetPrimaryMessageAsync())
                    {
                        var m = primary.PrimaryMessage;
                        if (m.S == 1 && m.F == 1) await primary.TryReplyAsync(new SecsMessage(1, 2));

                        else if (m.S == 2 && m.F == 41)
                        {
                            string rcmd = m.SecsItem?.Items[0].GetString() ?? "UNKNOWN";
                            if (_currentMode != ControlMode.REMOTE)
                            {
                                Dispatcher.Invoke(() => LogWarning($"[权限拦截] 拒绝远程 [{rcmd}] 指令，当前非 REMOTE 模式。"));
                                await primary.TryReplyAsync(new SecsMessage(2, 42) { SecsItem = Item.L(Item.B(3), Item.L()) });
                                continue;
                            }

                            byte hcack = 0;
                            Action? actionToExecute = null;

                            if (rcmd.ToUpper() == "START")
                            {
                                if (!_isAutoRunning) actionToExecute = () => { Dispatcher.Invoke(() => BtnAutoRun_Click(this, new RoutedEventArgs())); };
                                else hcack = 3;
                            }
                            else if (rcmd.ToUpper() == "PAUSE")
                            {
                                if (_isAutoRunning && !_isPaused) actionToExecute = () => { Dispatcher.Invoke(() => BtnPause_Click(this, new RoutedEventArgs())); };
                                else hcack = 3;
                            }
                            else if (rcmd.ToUpper() == "RESUME")
                            {
                                if (_isAutoRunning && _isPaused) actionToExecute = () => { Dispatcher.Invoke(() => BtnPause_Click(this, new RoutedEventArgs())); };
                                else hcack = 3;
                            }
                            else if (rcmd.ToUpper() == "STOP")
                            {
                                if (_isAutoRunning) actionToExecute = () => { Dispatcher.Invoke(() => BtnAutoRun_Click(this, new RoutedEventArgs())); };
                                else hcack = 3;
                            }
                            else { hcack = 3; }

                            await primary.TryReplyAsync(new SecsMessage(2, 42) { SecsItem = Item.L(Item.B(hcack), Item.L()) });

                            if (hcack == 0 && actionToExecute != null) actionToExecute.Invoke();
                            else Dispatcher.Invoke(() => LogWarning($"[状态机互锁] 无法在当前状态执行 [{rcmd}] 指令。"));
                        }

                        else if (m.S == 7 && m.F == 3)
                        {
                            if (_currentMode != ControlMode.REMOTE)
                            {
                                await primary.TryReplyAsync(new SecsMessage(7, 4) { SecsItem = Item.B(1) });
                                continue;
                            }
                            var recipeName = m.SecsItem?.Items[0].GetString() ?? "UNKNOWN";
                            var thresholdStr = m.SecsItem?.Items[1].GetString() ?? "8.5";
                            await primary.TryReplyAsync(new SecsMessage(7, 4) { SecsItem = Item.B(0) });
                            ApplyRecipe(recipeName, double.Parse(thresholdStr));
                        }
                    }
                }
                catch (Exception ex)
                {
                    Dispatcher.Invoke(() => {
                        statusLed.Fill = Brushes.Red;
                        LogFail($"[系统崩溃拦截] SECS/GEM 监听线程遇到异常！错误: {ex.Message}");
                        LogWarning($"[Spooling] 外部网络已断开，机台进入离线保护。");

                        if (_isAutoRunning && !_isPaused)
                        {
                            LogFail("由于网络失联，已自动触发机台暂停保护！");
                            BtnPause_Click(this, new RoutedEventArgs());
                        }
                    });
                }
            });
        }

        private async Task SendEventReportAsync(double val, string res)
        {
            if (_currentMode == ControlMode.OFFLINE || _secsGem == null || _connector?.State != ConnectionState.Selected) return;
            var s6f11 = new SecsMessage(6, 11, replyExpected: false)
            {
                SecsItem = Item.L(Item.U4(0), Item.U4(1001), Item.L(Item.L(Item.U4(1), Item.L(Item.A($"{val:F2}"), Item.A(res), Item.A(_activeRecipe)))))
            };
            await _secsGem.SendAsync(s6f11);
        }

        private async Task SendAlarmAsync(uint alid, string text)
        {
            if (_currentMode == ControlMode.OFFLINE || _secsGem == null || _connector?.State != ConnectionState.Selected) return;
            var s5f1 = new SecsMessage(5, 1, replyExpected: true)
            {
                SecsItem = Item.L(Item.B(0x80), Item.U4(alid), Item.A(text))
            };
            await _secsGem.SendAsync(s5f1);
        }
        #endregion

        #region UI 工具方法
        private void ChartCanvas_SizeChanged(object sender, SizeChangedEventArgs e) => DrawCurve();
        private void BtnConnect_Click(object sender, RoutedEventArgs e) { _cts?.Cancel(); _cts = new CancellationTokenSource(); _connector?.Start(_cts.Token); }
        private void DrawCurve()
        {
            if (_yieldHistory.Count < 2 || ChartCanvas.ActualWidth == 0) return;
            double w = ChartCanvas.ActualWidth, h = ChartCanvas.ActualHeight;
            PointCollection pts = new PointCollection();

            for (int i = 0; i < _yieldHistory.Count; i++)
            {
                double x = (i / (double)(_yieldHistory.Count - 1)) * w;
                double y = h - (_yieldHistory[i].CumulativeYield / 100.0) * h;
                pts.Add(new Point(x, y));
            }
            YieldLine.Points = pts;
        }
        private void LogNormal(string m) => AppendLog($"[INFO] {m}", Brushes.LimeGreen);
        private void LogWarning(string m) => AppendLog($"[WARN] {m}", Brushes.Gold);
        private void LogFail(string m) => AppendLog($"[FAIL] {m}", Brushes.Red);
        private void AppendLog(string m, SolidColorBrush c)
        {
            if (rtbLog?.Document == null) return;
            TextRange tr = new TextRange(rtbLog.Document.ContentEnd, rtbLog.Document.ContentEnd);
            tr.Text = $"[{DateTime.Now:HH:mm:ss}] {m}\r"; tr.ApplyPropertyValue(TextElement.ForegroundProperty, c);
            rtbLog.ScrollToEnd();
        }
        public class OptionsWrapper<T> : IOptions<T> where T : class, new() { public T Value { get; } public OptionsWrapper(T value) => Value = value; }
        public class SimpleSecsLogger : ISecsGemLogger
        {
            private readonly Action<string, SolidColorBrush> _l; public SimpleSecsLogger(Action<string, SolidColorBrush> l) => _l = l;
            public void MessageIn(SecsMessage m, int id) => _l($"<-- [RECV] S{m.S}F{m.F}", Brushes.White);
            public void MessageOut(SecsMessage m, int id) => _l($"--> [SEND] S{m.S}F{m.F}", Brushes.Gray);
            public void Info(string m) => _l($"[NET] {m}", Brushes.LightGray); public void Warning(string m) => _l($"[WARN] {m}", Brushes.Gold);
            public void Error(string m, SecsMessage? rm = null, Exception? ex = null) => _l($"[ERR] {m}", Brushes.Red);
        }
        #endregion
    }
}