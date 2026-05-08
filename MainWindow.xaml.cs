using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Documents; // 给 RichTextBox 使用的必备命名空间
using System.Windows.Media;

namespace SmarTestUI
{
    // --- 1. 定义设备状态枚举 (FSM) ---
    public enum EquipmentState
    {
        Idle,       // 空闲
        Setup,      // 准备中
        Ready,      // 就绪
        Testing,    // 测试中
        Alarm       // 报警锁死
    }

    /// <summary>
    /// MainWindow.xaml 的交互逻辑
    /// </summary>
    public partial class MainWindow : Window
    {
        // 系统核心状态变量
        private EquipmentState _currentState = EquipmentState.Idle;
        private int _passCount = 0;
        private int _failCount = 0;
        private Random _random = new Random(); // 用于模拟硬件随机电流

        public MainWindow()
        {
            InitializeComponent();
            ChangeState(EquipmentState.Idle);
            Log("[系统] UI 界面初始化成功。等待硬件连接...");
        }

        // --- 核心辅助方法 1：UI 日志输出系统 (智能多色版) ---
        private void Log(string message)
        {
            // 确保我们在 UI 线程上操作
            if (!CheckAccess())
            {
                Dispatcher.Invoke(() => Log(message));
                return;
            }

            var p = new Paragraph();

            // 时间戳部分 (灰色)
            var timeRun = new Run($"[{DateTime.Now:HH:mm:ss}] ") { Foreground = Brushes.Gray };
            p.Inlines.Add(timeRun);

            // 消息主体部分
            var msgRun = new Run(message);

            // 智能颜色判定
            if (message.Contains("(FAIL)"))
            {
                msgRun.Foreground = Brushes.Red; // 不合格显示红色
            }
            else if (message.Contains("[警告]") || message.Contains("[致命异常]"))
            {
                msgRun.Foreground = Brushes.Gold; // 警告显示金色
            }
            else
            {
                // 默认荧光绿
                msgRun.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#4AF626"));
            }

            p.Inlines.Add(msgRun);

            // 追加到富文本框并滚动到底部
            txtLogRich.Document.Blocks.Add(p);
            txtLogRich.ScrollToEnd();
        }

        // --- 核心辅助方法 2：状态机切换与 UI 变色 (就是你刚才不小心删掉的这个！) ---
        private void ChangeState(EquipmentState newState)
        {
            _currentState = newState;
            txtState.Text = newState.ToString().ToUpper();

            // 根据不同的工业状态，切换指示灯颜色
            switch (newState)
            {
                case EquipmentState.Idle:
                    txtState.Foreground = Brushes.Gray;
                    break;
                case EquipmentState.Setup:
                    txtState.Foreground = Brushes.Gold;
                    break;
                case EquipmentState.Ready:
                    txtState.Foreground = Brushes.LimeGreen;
                    break;
                case EquipmentState.Testing:
                    txtState.Foreground = Brushes.Cyan;
                    break;
                case EquipmentState.Alarm:
                    txtState.Foreground = Brushes.Red;
                    break;
            }

            // 只有当状态真正发生改变时，才不带颜色地记录一下状态流转
            if (newState != EquipmentState.Idle)
            {
                Log($"[状态流转] ===> {newState}");
            }
        }

        // --- 按钮事件 1：初始化设备 ---
        private async void BtnInit_Click(object sender, RoutedEventArgs e)
        {
            if (_currentState != EquipmentState.Idle && _currentState != EquipmentState.Alarm)
            {
                Log("[警告] 设备当前不在 Idle 状态，无法重复初始化！");
                return;
            }

            btnInit.IsEnabled = false;
            Log("正在加载测试配方，初始化虚拟仪器...");
            ChangeState(EquipmentState.Setup);

            await Task.Delay(1500);

            Log("设备初始化完成，通讯握手成功。");
            ChangeState(EquipmentState.Ready);
            btnInit.IsEnabled = true;
        }

        // --- 按钮事件 2：启动测试 (核心业务逻辑) ---
        private async void BtnStart_Click(object sender, RoutedEventArgs e)
        {
            if (_currentState != EquipmentState.Ready)
            {
                MessageBox.Show("设备尚未就绪，请先点击初始化！", "操作被拒绝", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            btnStart.IsEnabled = false;
            ChangeState(EquipmentState.Testing);
            txtCurrent.Foreground = Brushes.White;
            txtCurrent.Text = "Testing...";

            try
            {
                Log("[硬件] 驱动继电器闭合，施加测试电压...");
                await Task.Delay(500);

                Log("[硬件] 正在通过虚拟 ADC 采集漏电流信号...");
                await Task.Delay(800);
                double current = _random.NextDouble() * 10;

                Log("[硬件] 采集完毕，切断测试电源。");
                await Task.Delay(300);

                // --- 核心良率分选 (Binning) 逻辑 ---
                txtCurrent.Text = $"{current:F2} mA";
                if (current <= 5.0)
                {
                    Log($"[系统研判] 测试通过 (PASS). 漏电流合格.");
                    txtCurrent.Foreground = Brushes.LimeGreen;
                    _passCount++;
                }
                else
                {
                    Log($"[系统研判] 测试失败 (FAIL). 漏电流超标!");
                    txtCurrent.Foreground = Brushes.Red;
                    _failCount++;
                }

                txtStats.Text = $"Pass: {_passCount} | Fail: {_failCount}";
                ChangeState(EquipmentState.Ready);
            }
            catch (Exception ex)
            {
                ChangeState(EquipmentState.Alarm);
                Log($"[致命异常] {ex.Message}");
                MessageBox.Show("发生严重硬件故障，设备已锁死！", "FATAL ERROR", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                btnStart.IsEnabled = true;
            }
        }
    }
}