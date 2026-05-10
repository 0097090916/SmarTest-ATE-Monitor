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
    public partial class MainWindow : Window
    {
        public enum ControlMode { OFFLINE, LOCAL, REMOTE }

        private ISecsGem? _secsGem;
        private ISecsConnection? _connector;
        private CancellationTokenSource? _cts;

        // --- 状态机与配方变量 ---
        private ControlMode _currentMode = ControlMode.LOCAL;
        private string _activeRecipe = "DEFAULT_V1";
        private double _currentUcl = 8.50;

        private bool _isAutoRunning = false;
        private bool _isPaused = false;
        private bool _isFaulted = false;
        private ManualResetEventSlim _pauseEvent = new ManualResetEventSlim(true);

        // --- SPC 与统计变量 ---
        private int _passCount = 0, _failCount = 0;
        private int _consecutiveFailCount = 0;
        private bool _isAlarming = false;
        private List<double> _yieldHistory = new List<double>();
        private const int MinSampleForSpc = 50;
        private const int TrendCheckDistance = 10;
        private const double AngleDropThreshold = 2.0;

        public MainWindow()
        {
            InitializeComponent();
            InitializeSecsGem();
            UpdateUIByControlMode();
        }

        #region 配方管理逻辑 (Recipe Management)

        private void ApplyRecipe(string name, double ucl)
        {
            _activeRecipe = name;
            _currentUcl = ucl;

            Dispatcher.Invoke(() => {
                txtRecipeName.Text = _activeRecipe;
                txtUcl.Text = $"上限: ≤ {_currentUcl:F2} mA";
                LogWarning($"[RECIPE] 已成功应用新配方: {name}, 判定门限调整为 {ucl:F2} mA");

                // 切换配方重置统计
                _passCount = 0; _failCount = 0; _consecutiveFailCount = 0;
                _yieldHistory.Clear();
                txtYield.Text = "0.00 %";
                txtStats.Text = "Pass: 0 | Fail: 0";
                DrawCurve();
            });
        }

        #endregion

        #region 控制权限与状态管理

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
                BtnPause.IsEnabled = (_currentMode == ControlMode.LOCAL && _isAutoRunning);
            });
        }

        #endregion

        #region 自动连测流控

        private void BtnAutoRun_Click(object sender, RoutedEventArgs e)
        {
            if (_isFaulted || _isAlarming) { LogFail("机台处于 FAULT/ALARM 状态，请先复位！"); return; }

            if (_isAutoRunning)
            {
                _isAutoRunning = false;
                BtnAutoRun.Content = "自动连测";
                BtnAutoRun.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#28A745"));
                LogNormal(">>> [AUTO] 收到停止指令，等待当前测试完成后退出...");
                return;
            }

            _isAutoRunning = true; _isPaused = false; _pauseEvent.Set();
            BtnAutoRun.Content = "停止连测";
            BtnAutoRun.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#6C757D"));
            BtnPause.IsEnabled = true;

            LogNormal(">>> [AUTO] 开启自动连测模式...");

            _ = Task.Run(async () => {
                while (_isAutoRunning)
                {
                    _pauseEvent.Wait();
                    await RunSingleTestLogicAsync();
                    await Task.Delay(800);
                }
                if (!_isFaulted && !_isAlarming) Dispatcher.Invoke(() => { txtState.Text = "IDLE"; txtState.Foreground = Brushes.Gold; LogNormal("[SYSTEM] 自动测试已完全停止。"); });
            });
        }

        private void BtnPause_Click(object sender, RoutedEventArgs e)
        {
            if (!_isAutoRunning) return;
            _isPaused = !_isPaused;
            if (_isPaused)
            {
                _pauseEvent.Reset();
                txtState.Text = "PAUSED"; txtState.Foreground = Brushes.Cyan;
                BtnPause.Content = "继续测试";
                LogWarning("[SYSTEM] 循环已挂起 (PAUSED)。");
            }
            else
            {
                _pauseEvent.Set();
                BtnPause.Content = "暂停测试";
                LogNormal("[SYSTEM] 测试继续...");
            }
        }

        private void BtnEStop_Click(object sender, RoutedEventArgs e)
        {
            _isAutoRunning = false; _isFaulted = true; _pauseEvent.Set();
            Dispatcher.Invoke(() => {
                txtState.Text = "EMG STOP"; txtState.Foreground = Brushes.Red;
                brdAlarm.Visibility = Visibility.Visible;
                txtAlarm.Text = "⚠ EMERGENCY STOP PRESSED\n所有执行动作已强制终止";
                BtnAutoRun.IsEnabled = false;
                BtnAutoRun.Content = "自动连测";
                BtnAutoRun.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#28A745"));
                LogFail("[!!!] 急停被按下！强制断开测试循环...");
            });
            _ = SendAlarmAsync(911, "EMERGENCY STOP");
        }

        private void BtnReset_Click(object sender, RoutedEventArgs e)
        {
            _isFaulted = false; _isAlarming = false; _consecutiveFailCount = 0;
            brdAlarm.Visibility = Visibility.Collapsed;
            txtState.Text = "IDLE"; txtState.Foreground = Brushes.Gold;
            LogNormal("[SYSTEM] 故障已复位，机台进入就绪状态。");
            UpdateUIByControlMode();
        }

        #endregion

        #region 核心测试业务与 SPC 逻辑

        private async Task RunSingleTestLogicAsync()
        {
            Dispatcher.Invoke(() => { txtState.Text = "EXECUTING"; txtState.Foreground = Brushes.DarkOrange; });
            await Task.Delay(500);

            Random rnd = new Random();
            double val = rnd.NextDouble() * 10;
            bool isPass = val <= _currentUcl;

            Dispatcher.Invoke(() => {
                txtCurrent.Text = $"{val:F2} mA";
                txtCurrent.Foreground = isPass ? Brushes.LimeGreen : Brushes.Red;

                // 【已恢复】核心日志输出与 SPC 计数
                if (isPass)
                {
                    _passCount++;
                    _consecutiveFailCount = 0;
                    LogNormal($"判定: PASS ({val:F2} mA)");
                }
                else
                {
                    _failCount++;
                    _consecutiveFailCount++;
                    LogFail($"判定: FAIL ({val:F2} mA)");
                }

                int total = _passCount + _failCount;
                double yield = ((double)_passCount / total) * 100;
                _yieldHistory.Add(yield);
                txtYield.Text = $"{yield:F2} %";
                txtStats.Text = $"Pass: {_passCount} | Fail: {_failCount}";
                DrawCurve();

                if (!_isPaused && _isAutoRunning && !_isAlarming) { txtState.Text = "IDLE"; txtState.Foreground = Brushes.Gold; }

                // 【已恢复】双重 SPC 拦截法则
                if (!_isAlarming)
                {
                    if (_consecutiveFailCount >= 3)
                    {
                        _ = TriggerSpcAlarmAsync(101, "HARDWARE_ERR: 连续 3 次失败", "#FF0000");
                    }
                    else if (total > MinSampleForSpc)
                    {
                        double pastYield = _yieldHistory[total - TrendCheckDistance - 1];
                        double dropAngle = pastYield - yield;
                        if (dropAngle > AngleDropThreshold)
                        {
                            _ = TriggerSpcAlarmAsync(102, $"TREND_DRIFT: 良率陡降 (跌幅 {dropAngle:F1}%)", "#FF8800");
                        }
                    }
                }
            });

            await SendEventReportAsync(val, isPass ? "PASS" : "FAIL");
        }

        // SPC 触发专门的处理方法
        private async Task TriggerSpcAlarmAsync(uint alid, string alarmText, string colorHex)
        {
            _isAlarming = true;
            _isAutoRunning = false; // SPC 报警自动停机

            Dispatcher.Invoke(() => {
                brdAlarm.Visibility = Visibility.Visible;
                txtAlarm.Text = $"⚠ {alarmText}";
                txtAlarm.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(colorHex));

                BtnAutoRun.Content = "自动连测";
                BtnAutoRun.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#28A745"));
                BtnAutoRun.IsEnabled = false; // 锁死直到复位

                LogWarning($"[SPC 拦截] 触发规则 {alid}: {alarmText}");
            });

            await SendAlarmAsync(alid, alarmText);
        }

        #endregion

        #region SECS/GEM 消息循环与配方指令解析

        private void InitializeSecsGem()
        {
            var logger = new SimpleSecsLogger((msg, color) => Dispatcher.Invoke(() => AppendLog(msg, color)));
            var options = new SecsGemOptions { IpAddress = "127.0.0.1", Port = 5000, IsActive = false, DeviceId = 0 };
            _connector = new HsmsConnection(new OptionsWrapper<SecsGemOptions>(options), logger);
            _secsGem = new SecsGem(new OptionsWrapper<SecsGemOptions>(options), _connector, logger);
            _connector.ConnectionChanged += (s, state) => Dispatcher.Invoke(() => statusLed.Fill = state == ConnectionState.Selected ? Brushes.LimeGreen : Brushes.Gray);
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

                        if (m.S == 1 && m.F == 1) await primary.TryReplyAsync(new SecsMessage(1, 2) { Name = "OnLineResponse" });

                        // S2F41: 远程指令 (START/STOP)
                        else if (m.S == 2 && m.F == 41)
                        {
                            string rcmd = m.SecsItem?.Items[0].GetString() ?? "UNKNOWN";

                            // 【权限校验恢复】如果不是 REMOTE，直接拒绝
                            if (_currentMode != ControlMode.REMOTE)
                            {
                                Dispatcher.Invoke(() => LogWarning($"[权限拦截] 收到远程 [{rcmd}]，但当前为 {_currentMode} 模式，指令被拒绝！"));
                                await primary.TryReplyAsync(new SecsMessage(2, 42) { Name = "HostCommandAck", SecsItem = Item.L(Item.B(3), Item.L()) });
                                continue;
                            }

                            await primary.TryReplyAsync(new SecsMessage(2, 42) { Name = "HostCommandAck", SecsItem = Item.L(Item.B(0), Item.L()) });

                            if (rcmd.ToUpper() == "START" && !_isAutoRunning) Dispatcher.Invoke(() => BtnAutoRun_Click(this, new RoutedEventArgs()));
                            if (rcmd.ToUpper() == "STOP" && _isAutoRunning) Dispatcher.Invoke(() => BtnAutoRun_Click(this, new RoutedEventArgs()));
                        }

                        // S7F3: 配方下载指令
                        else if (m.S == 7 && m.F == 3)
                        {
                            if (_currentMode != ControlMode.REMOTE)
                            {
                                Dispatcher.Invoke(() => LogWarning($"[权限拦截] 拒绝下载新配方，机台当前不处于 REMOTE 模式！"));
                                await primary.TryReplyAsync(new SecsMessage(7, 4) { SecsItem = Item.B(1) });
                                continue;
                            }

                            try
                            {
                                var recipeName = m.SecsItem?.Items[0].GetString() ?? "UNKNOWN";
                                var thresholdStr = m.SecsItem?.Items[1].GetString() ?? "8.5";
                                double newUcl = double.Parse(thresholdStr);

                                await primary.TryReplyAsync(new SecsMessage(7, 4) { SecsItem = Item.B(0) });
                                ApplyRecipe(recipeName, newUcl);
                            }
                            catch
                            {
                                await primary.TryReplyAsync(new SecsMessage(7, 4) { SecsItem = Item.B(1) });
                            }
                        }
                    }
                }
                catch (Exception ex) { Dispatcher.Invoke(() => LogFail($"通讯异常: {ex.Message}")); }
            });
        }

        private async Task SendEventReportAsync(double val, string res)
        {
            if (_currentMode == ControlMode.OFFLINE || _secsGem == null || _connector?.State != ConnectionState.Selected) return;
            var s6f11 = new SecsMessage(6, 11, replyExpected: false)
            {
                Name = "TestCompletedEvent",
                SecsItem = Item.L(Item.U4(0), Item.U4(1001),
                    Item.L(Item.L(Item.U4(1), Item.L(Item.A($"{val:F2}"), Item.A(res), Item.A(_activeRecipe)))))
            };
            await _secsGem.SendAsync(s6f11);
        }

        private async Task SendAlarmAsync(uint alid, string text)
        {
            if (_currentMode == ControlMode.OFFLINE || _secsGem == null || _connector?.State != ConnectionState.Selected) return;
            var s5f1 = new SecsMessage(5, 1, replyExpected: true)
            {
                Name = "AlarmReport",
                SecsItem = Item.L(Item.B(0x80), Item.U4(alid), Item.A(text))
            };
            await _secsGem.SendAsync(s5f1);
        }

        #endregion

        #region 绘图与日志基础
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
                double yVal = _yieldHistory[i];
                if (yVal < 0) yVal = 0; if (yVal > 100) yVal = 100;
                double y = h - (yVal / 100.0) * h;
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