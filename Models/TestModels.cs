using System;

namespace SmarTestUI.Models
{
    /// <summary>
    /// 测试阶段。
    /// 一个芯片不是只测电流，真实 ATE 通常会有开短路、电气参数、功能测试等步骤。
    /// </summary>
    public enum TestStage
    {
        None = 0,

        /// <summary>
        /// 开短路 / 接触类测试。
        /// </summary>
        OpenShort = 1,

        /// <summary>
        /// 电气参数测试，例如电流、电压、漏电等。
        /// </summary>
        ElectricalParameter = 2,

        /// <summary>
        /// 功能测试，例如 IO、ADC、通信、客户定制功能等。
        /// </summary>
        Functional = 3
    }

    /// <summary>
    /// Bin 分类。
    /// 这里先按你目前讨论出的方向定义。
    /// </summary>
    public enum BinCode
    {
        /// <summary>
        /// 标准通过。
        /// </summary>
        NormalPass = 1,

        /// <summary>
        /// 电气参数 Fail，例如电流超过规格。
        /// </summary>
        ParametricFail = 2,

        /// <summary>
        /// 接触 / 开短路 Fail。Online 优先怀疑环境、夹具、探针。
        /// </summary>
        ContactFail = 3,

        /// <summary>
        /// 功能测试 Fail。
        /// </summary>
        FunctionalFail = 4,

        /// <summary>
        /// 强通过，读值在最理想区间。
        /// </summary>
        StrongPass = 5,

        /// <summary>
        /// 边缘通过。产品仍然通过，但读值偏离稳定区，适合做设备健康趋势观察。
        /// </summary>
        MarginalPass = 6
    }

    /// <summary>
    /// 当前异常更怀疑谁。
    /// Online 阶段不要轻易拍板芯片本体问题。
    /// </summary>
    public enum SuspectType
    {
        None = 0,

        /// <summary>
        /// 更像产品本身或产品批次问题。
        /// </summary>
        Product = 1,

        /// <summary>
        /// 更像测试环境问题。
        /// </summary>
        Environment = 2,

        /// <summary>
        /// 更像接触、夹具、探针问题。
        /// </summary>
        Contact = 3,

        /// <summary>
        /// 更像测量系统漂移或采样链路问题。
        /// </summary>
        Measurement = 4,

        /// <summary>
        /// 更像功能测试相关问题。
        /// </summary>
        Function = 5,

        /// <summary>
        /// 更像工艺 / 制程问题，通常放到 Offline 分析再判断。
        /// </summary>
        Process = 6
    }

    /// <summary>
    /// Online 监控动作。
    /// 怀疑芯片问题时，通常 LogOnly，不直接停机。
    /// 怀疑环境/接触/设备问题时，才考虑 Warning/Pause/Stop。
    /// </summary>
    public enum OnlineAction
    {
        LogOnly = 0,
        Warning = 1,
        Pause = 2,
        Stop = 3
    }

    /// <summary>
    /// Bin 判定结果。
    /// 这是一次测试步骤结束后，系统给出的分类结果。
    /// </summary>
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

    /// <summary>
    /// 单颗芯片测试记录。
    /// 后面 Offline 分析、CSV 导出、报表统计都会基于这个类。
    /// </summary>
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

        /// <summary>
        /// 累计良率，只用于总览，不再作为核心 Online 停机依据。
        /// </summary>
        public double CumulativeYield { get; set; }

        /// <summary>
        /// 滚动良率，后面用于 Offline 或趋势分析。
        /// </summary>
        public double RollingYield { get; set; }

        public double CycleTimeMs { get; set; }

        /// <summary>
        /// 设备健康分，先预留字段，下一批会真正接入。
        /// </summary>
        public double HealthScore { get; set; } = 100.0;

        public double DriftOffsetMa { get; set; }
        public string ErrorCode { get; set; } = "NONE";
    }
}