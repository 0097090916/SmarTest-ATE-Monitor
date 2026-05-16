using System;

namespace SmarTestUI.Models
{
    public enum EquipmentState
    {
        Offline,
        Idle,
        Running,
        Paused,
        Alarm,
        EStop
    }

    public enum ControlMode
    {
        Offline,
        Local,
        Remote
    }

    public enum LogLevel
    {
        System,
        Info,
        Hsms,
        Test,
        Warn,
        Error
    }

    public enum AlarmLevel
    {
        Warning,
        Critical
    }

    public class Recipe
    {
        public string Name { get; set; } = "DEFAULT_V2";
        public string Version { get; set; } = "2.0.0";
        public string Checksum { get; set; } = "SIM-ATE-2026";
        public double CurrentLowerLimitMa { get; set; } = 4.80;
        public double CurrentUpperLimitMa { get; set; } = 8.50;
        public double TargetYieldPercent { get; set; } = 98.00;
        public double WarningYieldPercent { get; set; } = 95.00;
        public double AlarmYieldPercent { get; set; } = 90.00;
        public int TestIntervalMs { get; set; } = 900;

        public static Recipe CreateDefault()
        {
            return new Recipe();
        }
    }

    public class TestResult
    {
        public int Sequence { get; set; }
        public DateTime Time { get; set; }
        public string SerialNumber { get; set; } = string.Empty;
        public string RecipeName { get; set; } = string.Empty;
        public double CurrentMa { get; set; }
        public double CycleTimeMs { get; set; }
        public bool IsPass { get; set; }
        public string FailReason { get; set; } = string.Empty;

        public string ResultText
        {
            get { return IsPass ? "PASS" : "FAIL"; }
        }
    }

    public class AlarmRecord
    {
        public DateTime Time { get; set; }
        public string Code { get; set; } = string.Empty;
        public string Message { get; set; } = string.Empty;
        public AlarmLevel Level { get; set; }
        public bool IsAcknowledged { get; set; }

        public string LevelText
        {
            get { return Level == AlarmLevel.Critical ? "CRITICAL" : "WARNING"; }
        }
    }

    public class LogEntry
    {
        public DateTime Time { get; set; }
        public LogLevel Level { get; set; }
        public string Message { get; set; } = string.Empty;

        public override string ToString()
        {
            return string.Format("[{0:yyyy-MM-dd HH:mm:ss.fff}] [{1}] {2}", Time, Level.ToString().ToUpperInvariant(), Message);
        }
    }
}
