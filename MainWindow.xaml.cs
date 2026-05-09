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
            // 在构造函数中初始化核心逻辑
            InitializeSecsGem();
        }

        #region SECS/GEM 初始化与自动回话逻辑

        private void InitializeSecsGem()
        {
            // 1. 初始化增强版 Logger，将 UI 日志方法传入
            var logger = new SimpleSecsLogger((msg, color) =>
                Dispatcher.Invoke(() => AppendLog(msg, color)));

            // 2. 配置 HSMS 参数 (适配 mkjeff 版 API)
            var optionsValue = new SecsGemOptions
            {
                IpAddress = "127.0.0.1",
                Port = 5000,
                IsActive = false, // Passive 模式，等待仿真器连接
                DeviceId = 0,
                T3 = 45000,
                T5 = 10000,
                T6 = 5000,
                T7 = 10000,
                T8 = 5000
            };

            var optionsWrapper = new OptionsWrapper<SecsGemOptions>(optionsValue);

            // 3. 创建连接器与核心接口
            _connector = new HsmsConnection(optionsWrapper, logger);
            _secsGem = new SecsGem(optionsWrapper, _connector, logger);

            // 4. 绑定连接状态事件 (适配 ConnectionChanged)
            _connector.ConnectionChanged += OnSecsConnectionChanged;

            // 5. 【核心功能】启动后台监听循环，处理主机发来的 S1F1
            RunMessageLoop();
        }

        private void RunMessageLoop()
        {
            // 使用 Task.Run 确保不阻塞 UI 线程
            Task.Run(async () =>
            {
                try
                {
                    if (_secsGem == null) return;

                    // 持续监听收到的 Primary Message
                    await foreach (var primaryMessage in _secsGem.GetPrimaryMessageAsync())
                    {
                        var msg = primaryMessage.PrimaryMessage;

                        // 识别 S1F1 (Are You There?)
                        if (msg.S == 1 && msg.F == 1)
                        {
                            // 立即回复 S1F2 (On Line)
                            // 这是一个符合 SEMI E5 标准的典型应答
                            await primaryMessage.TryReplyAsync(new SecsMessage(1, 2)
                            {
                                Name = "OnLineResponse"
                            });
                        }
                        // 如果有其他指令 (如 S1F13)，你以后可以继续在这里添加 else if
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

        #region UI 交互事件

        private void BtnConnect_Click(object sender, RoutedEventArgs e)
        {
            if (_connector == null) return;
            try
            {
                _cts?.Cancel();
                _cts = new CancellationTokenSource();
                LogNetwork("正在启动 5000 端口服务...");

                // 适配：mkjeff 版 Start 方法返回 void
                _connector.Start(_cts.Token);
            }
            catch (Exception ex)
            {
                LogFail($"启动失败: {ex.Message}");
            }
        }

        private async void BtnStartTest_Click(object sender, RoutedEventArgs e)
        {
            LogNormal(">>> 执行 ATE 测试序列...");
            await Task.Delay(800); // 模拟硬件测试耗时

            Random rnd = new Random();
            double val = rnd.NextDouble() * 10;
            string resultStr = val > 8.0 ? "FAIL" : "PASS";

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

            // ==========================================
            // 【新增且已修正】核心通讯逻辑：测试完成后上报 S6F11
            // ==========================================
            if (_secsGem != null)
            {
                try
                {
                    LogNetwork("正在上传测试数据至 Host (S6F11)...");

                    // 修正 1：使用对象初始化器适配当前版本 Secs4Net 的构造函数
                    var s6f11 = new SecsMessage(6, 11)
                    {
                        Name = "TestCompletedEvent",
                        SecsItem = Item.L(
                            Item.U4(0),    // DATAID = 0 (默认)
                            Item.U4(1001), // CEID = 1001 (自定义1001代表"测试完成")
                            Item.L(        // Reports 列表
                                Item.L(
                                    Item.U4(1), // RPTID = 1 (Report ID)
                                    Item.L(     // 具体的变量值列表 (V)
                                        Item.A($"{val:F2}"), // 变量1：漏电流具体数值 (ASCII 格式)
                                        Item.A(resultStr)    // 变量2：测试结果 PASS/FAIL (ASCII 格式)
                                    )
                                )
                            )
                        )
                    };

                    // 发送报文给 Host
                    await _secsGem.SendAsync(s6f11);
                }
                catch (Exception ex)
                {
                    // 修正 2：打印 ex.Message，消除警告
                    LogWarning($"数据上传未发送，原因: {ex.Message}");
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
            if (rtbLog == null) return;

            TextRange tr = new TextRange(rtbLog.Document.ContentEnd, rtbLog.Document.ContentEnd);
            tr.Text = $"[{DateTime.Now:HH:mm:ss}] {message}\r";
            tr.ApplyPropertyValue(TextElement.ForegroundProperty, color);
            rtbLog.ScrollToEnd();
        }

        private void UpdateStatusLed(SolidColorBrush color)
        {
            if (statusLed != null) statusLed.Fill = color;
        }

        // IOptions 兼容包装器
        public class OptionsWrapper<T> : IOptions<T> where T : class, new()
        {
            public T Value { get; }
            public OptionsWrapper(T value) => Value = value;
        }

        // 增强型日志记录器：具备向 UI 反馈的能力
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