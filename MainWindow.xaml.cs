using System;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using Microsoft.Extensions.Options;
using Secs4Net;

namespace SmarTestUI
{
    public partial class MainWindow : Window
    {
        // 核心通讯组件
        private ISecsGem? _secsGem;
        private ISecsConnection? _connector;
        private CancellationTokenSource? _cts;

        // 业务统计
        private int _passCount = 0;
        private int _failCount = 0;

        public MainWindow()
        {
            InitializeComponent();
            InitializeSecsGem();
        }

        #region SECS/GEM 初始化与自动回话逻辑

        private void InitializeSecsGem()
        {
            var logger = new SimpleSecsLogger((msg, color) =>
                Dispatcher.Invoke(() => AppendLog(msg, color)));

            var optionsValue = new SecsGemOptions
            {
                IpAddress = "127.0.0.1",
                Port = 5000,
                IsActive = false,
                DeviceId = 0,
                T3 = 45000,
                T5 = 10000,
                T6 = 5000,
                T7 = 10000,
                T8 = 5000
            };

            var optionsWrapper = new OptionsWrapper<SecsGemOptions>(optionsValue);

            _connector = new HsmsConnection(optionsWrapper, logger);
            _secsGem = new SecsGem(optionsWrapper, _connector, logger);

            _connector.ConnectionChanged += OnSecsConnectionChanged;

            RunMessageLoop();
        }

        private void RunMessageLoop()
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    if (_secsGem == null) return;

                    await foreach (var primaryMessage in _secsGem.GetPrimaryMessageAsync())
                    {
                        var msg = primaryMessage.PrimaryMessage;

                        // 1. 处理 S1F1 (心跳查询)
                        if (msg.S == 1 && msg.F == 1)
                        {
                            await primaryMessage.TryReplyAsync(new SecsMessage(1, 2)
                            {
                                Name = "OnLineResponse"
                            });
                        }
                        // 2. 处理 S2F41 (Host 远程控制指令)
                        else if (msg.S == 2 && msg.F == 41)
                        {
                            if (msg.SecsItem != null)
                            {
                                string rcmd = "";
                                try
                                {
                                    // 【修复 2】直接尝试提取，避开不同版本库 Count/Length 属性不兼容的问题
                                    rcmd = msg.SecsItem.Items[0].GetString() ?? "";
                                }
                                catch
                                {
                                    // 提取失败（例如没有参数）直接忽略
                                }

                                if (!string.IsNullOrEmpty(rcmd))
                                {
                                    Dispatcher.Invoke(() => LogNetwork($"<-- 收到 Host 远程指令: [{rcmd}]"));

                                    // 立刻回复 S2F42 (告诉 Host：指令已收到并接受，HCACK = 0)
                                    var s2f42 = new SecsMessage(2, 42)
                                    {
                                        Name = "HostCommandAck",
                                        SecsItem = Item.L(
                                            Item.B(0), // HCACK = 0 (接受)
                                            Item.L()   // 参数列表为空
                                        )
                                    };
                                    await primaryMessage.TryReplyAsync(s2f42);

                                    // 如果指令是 START，则触发测试序列
                                    if (rcmd.ToUpper() == "START")
                                    {
                                        _ = RunTestSequenceAsync();
                                    }
                                }
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    Dispatcher.Invoke(() => LogFail($"消息循环异常: {ex.Message}"));
                }
            });
        }

        private void OnSecsConnectionChanged(object? sender, ConnectionState state)
        {
            Dispatcher.Invoke(() =>
            {
                switch (state)
                {
                    case ConnectionState.Connecting:
                        LogNetwork("HSMS 正在开启端口监听...");
                        UpdateStatusLed(Brushes.Gold);
                        break;
                    case ConnectionState.Selected:
                        LogNetwork("HSMS Selected (就绪)！");
                        UpdateStatusLed(Brushes.LimeGreen);
                        break;
                    default:
                        LogWarning($"状态变更: {state}");
                        UpdateStatusLed(Brushes.Gray);
                        break;
                }
            });
        }

        #endregion

        #region UI 交互与核心测试业务流

        private void BtnConnect_Click(object sender, RoutedEventArgs e)
        {
            if (_connector == null) return;
            try
            {
                _cts?.Cancel();
                _cts = new CancellationTokenSource();
                LogNetwork("正在启动 5000 端口服务...");

                // 【修复 1】恢复你原本正确的适配代码，移除 _ = 防止 void 返回值报错
                _connector.Start(_cts.Token);
            }
            catch (Exception ex)
            {
                LogFail($"启动失败: {ex.Message}");
            }
        }

        private async void BtnStartTest_Click(object sender, RoutedEventArgs e)
        {
            await RunTestSequenceAsync();
        }

        private async Task RunTestSequenceAsync()
        {
            Dispatcher.Invoke(() => LogNormal(">>> 执行 ATE 测试序列..."));
            await Task.Delay(800); // 模拟仪器测试耗时

            Random rnd = new Random();
            double val = rnd.NextDouble() * 10;
            string resultStr = val > 8.0 ? "FAIL" : "PASS";

            Dispatcher.Invoke(() =>
            {
                txtCurrent.Text = $"{val:F2} mA";
                if (val > 8.0)
                {
                    _failCount++;
                    LogFail($"判定: {resultStr} ({val:F2} mA)");
                }
                else
                {
                    _passCount++;
                    LogNormal($"判定: {resultStr} ({val:F2} mA)");
                }
                txtStats.Text = $"Pass: {_passCount} | Fail: {_failCount}";
            });

            // 测试完成，发送 S6F11 数据上报
            if (_secsGem != null && _connector?.State == ConnectionState.Selected)
            {
                try
                {
                    Dispatcher.Invoke(() => LogNetwork("正在上传测试数据至 Host (S6F11)..."));

                    var s6f11 = new SecsMessage(6, 11)
                    {
                        Name = "TestCompletedEvent",
                        SecsItem = Item.L(
                            Item.U4(0),
                            Item.U4(1001),
                            Item.L(
                                Item.L(
                                    Item.U4(1),
                                    Item.L(
                                        Item.A($"{val:F2}"),
                                        Item.A(resultStr)
                                    )
                                )
                            )
                        )
                    };
                    await _secsGem.SendAsync(s6f11);
                }
                catch (Exception ex)
                {
                    Dispatcher.Invoke(() => LogWarning($"数据上传未发送，原因: {ex.Message}"));
                }
            }
        }

        #endregion

        #region 日志与辅助类

        private void LogNormal(string msg) => AppendLog($"[INFO] {msg}", Brushes.LimeGreen);
        private void LogNetwork(string msg) => AppendLog($"[NET] {msg}", Brushes.Cyan);
        private void LogWarning(string msg) => AppendLog($"[WARN] {msg}", Brushes.Gold);
        private void LogFail(string msg) => AppendLog($"[FAIL] {msg}", Brushes.Red);

        private void AppendLog(string message, SolidColorBrush color)
        {
            if (!CheckAccess()) { Dispatcher.Invoke(() => AppendLog(message, color)); return; }

            if (rtbLog?.Document == null) return;

            TextRange tr = new TextRange(rtbLog.Document.ContentEnd, rtbLog.Document.ContentEnd);
            tr.Text = $"[{DateTime.Now:HH:mm:ss}] {message}\r";
            tr.ApplyPropertyValue(TextElement.ForegroundProperty, color);
            rtbLog.ScrollToEnd();
        }

        private void UpdateStatusLed(SolidColorBrush color)
        {
            if (statusLed != null) statusLed.Fill = color;
        }

        public class OptionsWrapper<T> : IOptions<T> where T : class, new()
        {
            public T Value { get; }
            public OptionsWrapper(T value) => Value = value;
        }

        public class SimpleSecsLogger : ISecsGemLogger
        {
            private readonly Action<string, SolidColorBrush> _logAction;
            public SimpleSecsLogger(Action<string, SolidColorBrush> logAction) => _logAction = logAction;

            public void MessageIn(SecsMessage m, int id)
                => _logAction($"<-- [RECV] S{m.S}F{m.F} (ID:{id})", Brushes.White);

            public void MessageOut(SecsMessage m, int id)
                => _logAction($"--> [SEND] S{m.S}F{m.F} (ID:{id})", Brushes.Gray);

            public void Info(string m) => _logAction($"[INFO] {m}", Brushes.LightGray);
            public void Warning(string m) => _logAction($"[WARN] {m}", Brushes.Gold);
            public void Error(string m, SecsMessage? rm = null, Exception? ex = null)
                => _logAction($"[ERR] {m}", Brushes.Red);
        }

        #endregion
    }
}