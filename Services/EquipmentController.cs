using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using SmarTestUI.Models;

namespace SmarTestUI.Services
{
    public class EquipmentController
    {
        private const int MaxLogLines = 500;
        private readonly Random _random = new Random();

        public EquipmentController()
        {
            CurrentRecipe = Recipe.CreateDefault();
            State = EquipmentState.Offline;
            CurrentControlMode = ControlMode.Offline;
            AddLog(LogLevel.System, "控制器已创建。当前状态 OFFLINE，请先建立通讯。");
        }

        public EquipmentState State { get; private set; }
        public ControlMode CurrentControlMode { get; private set; }
        public bool IsHsmsConnected { get; private set; }
        public Recipe CurrentRecipe { get; private set; }
        public TestResult? LastResult { get; private set; }

        public List<TestResult> Results { get; private set; } = new List<TestResult>();
        public List<AlarmRecord> Alarms { get; private set; } = new List<AlarmRecord>();
        public List<LogEntry> Logs { get; private set; } = new List<LogEntry>();

        public int TotalCount
        {
            get { return Results.Count; }
        }

        public int PassCount
        {
            get { return Results.Count(r => r.IsPass); }
        }

        public int FailCount
        {
            get { return Results.Count(r => !r.IsPass); }
        }

        public double YieldPercent
        {
            get
            {
                if (TotalCount == 0)
                {
                    return 0;
                }

                return PassCount * 100.0 / TotalCount;
            }
        }

        public double AverageCycleTimeMs
        {
            get
            {
                if (Results.Count == 0)
                {
                    return 0;
                }

                return Results.Average(r => r.CycleTimeMs);
            }
        }

        public double Uph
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

        public AlarmRecord? LatestActiveAlarm
        {
            get { return Alarms.LastOrDefault(a => !a.IsAcknowledged); }
        }

        public bool CanStart
        {
            get
            {
                bool hasControl = CurrentControlMode == ControlMode.Local || CurrentControlMode == ControlMode.Remote;
                return IsHsmsConnected && hasControl && (State == EquipmentState.Idle || State == EquipmentState.Paused);
            }
        }

        public bool CanPause
        {
            get { return State == EquipmentState.Running; }
        }

        public bool CanEStop
        {
            get { return State != EquipmentState.Offline && State != EquipmentState.EStop; }
        }

        public bool CanReset
        {
            get
            {
                bool hasActiveAlarm = Alarms.Any(a => !a.IsAcknowledged);
                return State == EquipmentState.Alarm || State == EquipmentState.EStop || (State == EquipmentState.Idle && hasActiveAlarm);
            }
        }

        public bool CanGenerateReport
        {
            get { return Results.Count > 0; }
        }

        public void AddLog(LogLevel level, string message)
        {
            Logs.Add(new LogEntry
            {
                Time = DateTime.Now,
                Level = level,
                Message = message
            });

            while (Logs.Count > MaxLogLines)
            {
                Logs.RemoveAt(0);
            }
        }

        public void ClearLogs()
        {
            Logs.Clear();
            AddLog(LogLevel.System, "日志已清空。");
        }

        public bool ConnectHsms()
        {
            if (IsHsmsConnected)
            {
                AddLog(LogLevel.Warn, "通讯已经建立，忽略重复连接请求。");
                return false;
            }

            IsHsmsConnected = true;
            State = EquipmentState.Idle;
            CurrentControlMode = ControlMode.Local;

            AddLog(LogLevel.Hsms, "HSMS 通讯已建立。控制权切换到 LOCAL。");
            AddLog(LogLevel.System, "设备进入 IDLE 状态，可以开始自动连测。");
            return true;
        }

        public bool SetControlMode(ControlMode requestedMode)
        {
            if (State == EquipmentState.Running || State == EquipmentState.Paused)
            {
                AddLog(LogLevel.Warn, "测试运行或暂停期间禁止切换控制权限。请先停止或复位设备。");
                return false;
            }

            if (requestedMode != ControlMode.Offline && !IsHsmsConnected)
            {
                AddLog(LogLevel.Warn, "通讯未建立，不能切换到 LOCAL 或 REMOTE。");
                return false;
            }

            if (requestedMode == ControlMode.Remote && (State == EquipmentState.Alarm || State == EquipmentState.EStop))
            {
                AddLog(LogLevel.Warn, "ALARM / E-STOP 状态下不能切换到 REMOTE。请先 RESET。");
                return false;
            }

            if (requestedMode == ControlMode.Offline)
            {
                CurrentControlMode = ControlMode.Offline;
                IsHsmsConnected = false;

                if (State != EquipmentState.EStop)
                {
                    State = EquipmentState.Offline;
                }

                AddLog(LogLevel.Hsms, "控制权切换到 OFFLINE，HSMS 通讯断开。");
                return true;
            }

            CurrentControlMode = requestedMode;

            if (State == EquipmentState.Offline)
            {
                State = EquipmentState.Idle;
            }

            AddLog(LogLevel.Hsms, "控制权切换到 " + requestedMode.ToString().ToUpperInvariant() + "。");
            return true;
        }

        public bool StartOrResume()
        {
            if (!CanStart)
            {
                AddLog(LogLevel.Warn, "当前状态不允许开始测试。请确认通讯、控制权、报警状态是否正常。");
                return false;
            }

            if (State == EquipmentState.Idle)
            {
                State = EquipmentState.Running;
                AddLog(LogLevel.System, "自动连测开始。");
            }
            else if (State == EquipmentState.Paused)
            {
                State = EquipmentState.Running;
                AddLog(LogLevel.System, "测试已从 PAUSED 恢复到 RUNNING。");
            }

            return true;
        }

        public bool Pause()
        {
            if (!CanPause)
            {
                AddLog(LogLevel.Warn, "只有 RUNNING 状态可以暂停。");
                return false;
            }

            State = EquipmentState.Paused;
            AddLog(LogLevel.System, "测试已暂停，设备进入 PAUSED 状态。");
            return true;
        }

        public bool EStop()
        {
            if (!CanEStop)
            {
                AddLog(LogLevel.Warn, "当前状态不允许触发软件急停。");
                return false;
            }

            State = EquipmentState.EStop;
            AddAlarm("E999", "软件急停被触发。需要确认安全状态后执行 RESET。", AlarmLevel.Critical);
            AddLog(LogLevel.Error, "软件急停触发，测试已立即停止。");
            return true;
        }

        public bool Reset()
        {
            if (!CanReset)
            {
                AddLog(LogLevel.Warn, "当前没有需要复位的 ALARM / E-STOP 状态。");
                return false;
            }

            foreach (AlarmRecord alarm in Alarms.Where(a => !a.IsAcknowledged))
            {
                alarm.IsAcknowledged = true;
            }

            State = IsHsmsConnected ? EquipmentState.Idle : EquipmentState.Offline;
            AddLog(LogLevel.System, "报警已确认，设备复位完成，当前状态：" + State.ToString().ToUpperInvariant() + "。");
            return true;
        }

        public TestResult? RunOneTestCycle()
        {
            if (State != EquipmentState.Running)
            {
                AddLog(LogLevel.Warn, "收到测试节拍，但设备不是 RUNNING 状态，已忽略。");
                return null;
            }

            int sequence = Results.Count + 1;
            double current = GenerateCurrentMa();
            double cycleTime = 650 + _random.NextDouble() * 700;
            string failReason = EvaluateFailReason(current);
            bool isPass = string.IsNullOrWhiteSpace(failReason);

            TestResult result = new TestResult
            {
                Sequence = sequence,
                Time = DateTime.Now,
                SerialNumber = "SN" + sequence.ToString("000000"),
                RecipeName = CurrentRecipe.Name,
                CurrentMa = current,
                CycleTimeMs = cycleTime,
                IsPass = isPass,
                FailReason = failReason
            };

            Results.Add(result);
            LastResult = result;

            if (isPass)
            {
                AddLog(LogLevel.Test, string.Format("{0} PASS, Current={1:F2} mA, Cycle={2:F0} ms。", result.SerialNumber, result.CurrentMa, result.CycleTimeMs));
            }
            else
            {
                AddLog(LogLevel.Test, string.Format("{0} FAIL, Current={1:F2} mA, Reason={2}。", result.SerialNumber, result.CurrentMa, result.FailReason));
                CheckFailureAlarm(result);
            }

            CheckYieldAlarm();
            return result;
        }

        private double GenerateCurrentMa()
        {
            int bucket = _random.Next(100);

            if (bucket < 90)
            {
                return 5.60 + _random.NextDouble() * 2.20;
            }

            if (bucket < 96)
            {
                return CurrentRecipe.CurrentUpperLimitMa + 0.05 + _random.NextDouble() * 0.80;
            }

            if (bucket < 99)
            {
                return CurrentRecipe.CurrentLowerLimitMa - 0.10 - _random.NextDouble() * 0.60;
            }

            return CurrentRecipe.CurrentUpperLimitMa + 1.30 + _random.NextDouble() * 0.80;
        }

        private string EvaluateFailReason(double currentMa)
        {
            if (currentMa > CurrentRecipe.CurrentUpperLimitMa)
            {
                return "CurrentOverUCL";
            }

            if (currentMa < CurrentRecipe.CurrentLowerLimitMa)
            {
                return "CurrentUnderLCL";
            }

            return string.Empty;
        }

        private void CheckFailureAlarm(TestResult result)
        {
            bool severeHighCurrent = result.CurrentMa > CurrentRecipe.CurrentUpperLimitMa + 1.20;
            bool severeLowCurrent = result.CurrentMa < CurrentRecipe.CurrentLowerLimitMa - 1.00;

            if (severeHighCurrent || severeLowCurrent)
            {
                State = EquipmentState.Alarm;
                AddAlarm("E101", "采集电流严重越限，设备进入 ALARM 状态。", AlarmLevel.Critical);
                AddLog(LogLevel.Error, "严重电流越限，自动连测已停止。请检查夹具、电源或待测品。");
                return;
            }

            List<TestResult> lastThree = Results.Skip(Math.Max(0, Results.Count - 3)).ToList();
            if (lastThree.Count == 3 && lastThree.All(r => !r.IsPass))
            {
                State = EquipmentState.Alarm;
                AddAlarm("E102", "连续 3 个产品测试失败，设备进入 ALARM 状态。", AlarmLevel.Critical);
                AddLog(LogLevel.Error, "连续 Fail 触发报警，自动连测已停止。");
            }
        }

        private void CheckYieldAlarm()
        {
            if (TotalCount < 10)
            {
                return;
            }

            bool hasActiveYieldAlarm = Alarms.Any(a => !a.IsAcknowledged && a.Code == "W201");
            if (!hasActiveYieldAlarm && YieldPercent < CurrentRecipe.WarningYieldPercent)
            {
                AddAlarm("W201", string.Format("当前良率 {0:F2}% 低于预警线 {1:F2}%。", YieldPercent, CurrentRecipe.WarningYieldPercent), AlarmLevel.Warning);
                AddLog(LogLevel.Warn, string.Format("良率预警：当前良率 {0:F2}%。", YieldPercent));
            }
        }

        private void AddAlarm(string code, string message, AlarmLevel level)
        {
            Alarms.Add(new AlarmRecord
            {
                Time = DateTime.Now,
                Code = code,
                Message = message,
                Level = level,
                IsAcknowledged = false
            });
        }

        public List<double> BuildYieldTrend(int maxPoints)
        {
            List<double> trend = new List<double>();
            int total = 0;
            int pass = 0;

            foreach (TestResult result in Results)
            {
                total++;
                if (result.IsPass)
                {
                    pass++;
                }

                trend.Add(pass * 100.0 / total);
            }

            if (trend.Count <= maxPoints)
            {
                return trend;
            }

            return trend.Skip(trend.Count - maxPoints).ToList();
        }

        public string BuildBadProductReport()
        {
            StringBuilder sb = new StringBuilder();
            List<TestResult> failItems = Results.Where(r => !r.IsPass).ToList();

            sb.AppendLine("SmarTest-100 不良品分析报表");
            sb.AppendLine("========================================");
            sb.AppendLine("生成时间: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("Recipe: " + CurrentRecipe.Name + " / Version: " + CurrentRecipe.Version);
            sb.AppendLine("电流规格: " + CurrentRecipe.CurrentLowerLimitMa.ToString("F2") + " mA ~ " + CurrentRecipe.CurrentUpperLimitMa.ToString("F2") + " mA");
            sb.AppendLine();

            sb.AppendLine("一、总览");
            sb.AppendLine("Total: " + TotalCount);
            sb.AppendLine("Pass : " + PassCount);
            sb.AppendLine("Fail : " + FailCount);
            sb.AppendLine("Yield: " + YieldPercent.ToString("F2") + " %");
            sb.AppendLine("平均 Cycle Time: " + AverageCycleTimeMs.ToString("F0") + " ms");
            sb.AppendLine("估算 UPH: " + Uph.ToString("F0"));
            sb.AppendLine();

            if (Results.Count > 0)
            {
                sb.AppendLine("二、电流统计");
                sb.AppendLine("最小电流: " + Results.Min(r => r.CurrentMa).ToString("F2") + " mA");
                sb.AppendLine("最大电流: " + Results.Max(r => r.CurrentMa).ToString("F2") + " mA");
                sb.AppendLine("平均电流: " + Results.Average(r => r.CurrentMa).ToString("F2") + " mA");
                sb.AppendLine();
            }

            sb.AppendLine("三、不良原因 Top List");
            if (failItems.Count == 0)
            {
                sb.AppendLine("暂无不良品。");
            }
            else
            {
                var failGroups = failItems
                    .GroupBy(r => r.FailReason)
                    .Select(g => new { Reason = g.Key, Count = g.Count(), Rate = g.Count() * 100.0 / failItems.Count })
                    .OrderByDescending(x => x.Count)
                    .ThenBy(x => x.Reason)
                    .ToList();

                foreach (var item in failGroups)
                {
                    sb.AppendLine(string.Format("{0,-18} Count={1}, Fail占比={2:F2}%", item.Reason, item.Count, item.Rate));
                }
            }

            sb.AppendLine();
            sb.AppendLine("四、最近 10 个不良明细");
            List<TestResult> recentFails = failItems.OrderByDescending(r => r.Time).Take(10).ToList();
            if (recentFails.Count == 0)
            {
                sb.AppendLine("暂无不良明细。");
            }
            else
            {
                foreach (TestResult item in recentFails)
                {
                    sb.AppendLine(string.Format("{0:HH:mm:ss} | {1} | {2:F2} mA | {3}", item.Time, item.SerialNumber, item.CurrentMa, item.FailReason));
                }
            }

            sb.AppendLine();
            sb.AppendLine("五、学习提示");
            sb.AppendLine("这份报表使用 LINQ 完成 Where、GroupBy、Select、OrderByDescending、Average、Min、Max 等统计操作。");

            return sb.ToString();
        }

        public string BuildCsv()
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("Sequence,Time,SerialNumber,RecipeName,CurrentMa,CycleTimeMs,Result,FailReason");

            foreach (TestResult r in Results)
            {
                sb.AppendLine(string.Format(
                    "{0},{1},{2},{3},{4:F3},{5:F0},{6},{7}",
                    r.Sequence,
                    r.Time.ToString("yyyy-MM-dd HH:mm:ss.fff"),
                    EscapeCsv(r.SerialNumber),
                    EscapeCsv(r.RecipeName),
                    r.CurrentMa,
                    r.CycleTimeMs,
                    r.ResultText,
                    EscapeCsv(r.FailReason)));
            }

            return sb.ToString();
        }

        private string EscapeCsv(string? value)
        {
            if (value == null)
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
    }
}