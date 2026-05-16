# SmarTest-100 ATE Monitor

> A WPF-based ATE upper-computer demo for **Online Monitoring** and **Offline Excel Analysis**.  
> 一个基于 WPF 的 ATE 上位机模拟项目，用于展示在线监控、三阶段测试、Bin 分类、日志记录、Excel 离线分析和系统配置能力。

![Online Dashboard](./Screenshots/01_OnlineDashboard.png)
![Test Flow & Bin Monitor](./Screenshots/02_TestFlowBinMonitor.png)
![Offline Analysis](./Screenshots/03_OfflineAnalysis.png)
![System Config](./Screenshots/04_SystemConfig.png)

---

## 1. Project Overview / 项目简介

SmarTest-100 ATE Monitor 是一个模拟半导体测试场景的上位机 Demo。项目最初从简单的“电流采集 + PASS/FAIL + 良率报警”开始，后续逐步扩展为一个包含三阶段测试流程、Bin 分类、Online 监控、Offline Excel 分析和系统配置的完整模拟系统。

本项目的核心目标不是替代真实 ATE 或真实测试程序，而是模拟测试现场中常见的上位机思路：

- Online 阶段关注实时状态、测试流程、报警拦截和设备/环境风险。
- Offline 阶段对整批测试数据做 Summary 分析，用 Excel 报表输出 Bin 分布、连续 Fail、Fail 明细和 Lot 建议。
- 将 **Lot Quality / 批次质量** 与 **Equipment Health / 设备健康** 区分开，避免把低良率批次直接误判为设备故障。

---

## 2. Tech Stack / 技术栈

| Category | Technology |
|---|---|
| UI Framework | WPF / C# |
| Runtime | .NET Windows Desktop |
| Excel Report | ClosedXML |
| SECS/GEM Simulation | Secs4Net + SwingSecsSimulator |
| Data Export | Excel `.xlsx`, CSV `.csv` |
| Config Storage | Local settings file under `%AppData%/SmarTestUI/` |

---

## 3. Key Features / 核心功能

### 3.1 Online Dashboard / 在线监控看板

- 设备状态显示：IDLE / RUNNING / PAUSED / ALARM / E-STOP
- 控制模式：OFFLINE / LOCAL / REMOTE
- HSMS 通讯状态显示
- Start / Pause / Stop / Reset / E-Stop 控制按钮
- Total / Pass / Fail / Yield / 近 100 片良率 / UPH / Health Score 等核心指标
- 良率趋势图，支持近 100、近 1000、近 10000、全部范围切换
- 趋势图 Y 轴自适应缩放，并显示当前窗口 High / Low
- 鼠标悬停趋势图时显示采样辅助线和对应良率
- 运行日志支持筛选和复制

### 3.2 Test Flow & Bin Monitor / 测试流程与 Bin 监控

- 展示三阶段测试流程：

```text
Open / Short Test
→ Electrical Parameter Test
→ Functional Test
→ Final Bin
```

- 显示当前 SN、当前阶段、最终 Bin、Suspect Type、Online Action
- 展示 Bin1 ~ Bin6 的 Count / Rate / Risk 状态
- 展示 Max Consecutive FAIL 与 Max Consecutive Bin2 / Bin3 / Bin4 / Bin6
- 展示 Contact / Parametric / Functional / Measurement Drift 风险状态

### 3.3 Offline Analysis / 离线分析

- 一键生成 Excel Offline Analysis Report
- 导出 Raw Data CSV
- 支持自定义导出目录
- 支持打开保存目录
- Excel 报表包含：
  - Summary
  - Bin Distribution
  - Consecutive Statistics
  - Fail Details
  - Raw Data
- 风险项在 Excel 中会高亮显示

### 3.4 System Config / 系统配置

- 支持配置 Recipe / Spec 参数
- 支持配置 Online Monitor Limit
- 支持配置 Offline Analysis Limit
- 支持配置导入与导出
- 支持恢复默认配置
- 支持中文 / English 界面切换

---

## 4. Test Flow / 三阶段测试流程

当前项目模拟每颗芯片按以下流程测试：

```text
1. Open / Short Test
2. Electrical Parameter Test
3. Functional Test
```

测试逻辑：

```text
Open / Short Fail
→ Bin3 Contact Fail
→ Electrical / Functional 跳过

Electrical Fail
→ Bin2 Parametric Fail
→ Functional 跳过

Functional Fail
→ Bin4 Functional Fail

三阶段全部通过
→ 根据电流值分为 Bin1 / Bin5 / Bin6
```

这样做的目的是让测试结果不仅仅是 PASS / FAIL，而是能体现失败发生在哪个测试阶段，以及更可能怀疑产品、接触、功能、测量还是环境问题。

---

## 5. Bin Definition / Bin 分类说明

| Bin | Name | Result | Meaning / 含义 |
|---:|---|---|---|
| Bin1 | Normal Pass | PASS | 电气参数位于正常稳定区间 |
| Bin2 | Parametric Fail | FAIL | 电气参数超出规格，例如电流超过 UCL |
| Bin3 | Contact Fail | FAIL | Open/Short 或接触类失败，优先怀疑探针、夹具、Socket、压合环境 |
| Bin4 | Functional Fail | FAIL | 功能测试失败，例如 IO、时序或客户定制功能项异常 |
| Bin5 | Strong Pass | PASS | 电流位于理想测量区间，属于强通过 |
| Bin6 | Marginal Pass | PASS | 产品仍通过，但电流偏离正常稳定区，用于观察测量漂移 |

当前默认电气区间示例：

```text
5.30 ~ 5.80 mA  → Bin5 Strong Pass
5.00 ~ 6.20 mA  → Bin1 Normal Pass
0.00 ~ 8.50 mA  → Bin6 Marginal Pass, if not in the normal/strong pass range
> 8.50 mA       → Bin2 Parametric Fail
```

---

## 6. Online Monitoring Logic / 在线监控逻辑

Online 阶段主要负责实时监控、预警和必要的拦截，不直接对整批产品质量做最终判定。

核心原则：

```text
疑似产品 / 批次问题
→ Online 阶段主要记录 log，交给 Offline Analysis 统计分析。

疑似环境 / 接触 / 测量系统问题
→ Online 阶段触发 Warning / Pause / Alarm。
```

典型规则示例：

| Signal | Online Action |
|---|---|
| 单颗 Bin2 Parametric Fail | LogOnly，后续 Offline 分析 |
| Bin2 明显增多或伴随测量异常 | Warning |
| Bin3 Contact Fail 集中出现 | Warning / Pause / Alarm |
| Bin6 Marginal Pass 比例升高 | Warning，提示测量漂移风险 |
| Health Score 明显下降且存在设备相关证据 | Pause |
| 严重电流越限 | Alarm / Stop |

---

## 7. Health Score Design / 健康分设计

项目中将 **Yield / 良率** 与 **Health Score / 设备健康分** 分开处理。

原因是：低良率批次不一定代表设备异常。例如在 Yield65_UAT 场景下，目标良率本身约为 65%，此时 Bin2 / Bin4 在目标比例内出现，不应该直接把设备健康分扣低。

Health Score 更关注设备相关信号：

- Bin3 Contact Fail 是否集中出现
- Bin6 Marginal Pass 是否异常升高
- 是否开启 Drift 注入
- DriftOffset 是否持续变大
- 是否出现严重电流越限

因此：

```text
Lot Quality 低
→ 进入 Offline Analysis 进行 Lot Review。

Equipment Health 低
→ Online 阶段触发 Warning / Pause / Alarm。
```

---

## 8. Offline Excel Analysis / 离线 Excel 分析

Offline Analysis 的目标是把原始测试数据整理成工程师更容易查看的 Summary。

Excel 报表包含以下 Sheet：

| Sheet | Description |
|---|---|
| Summary | 批次总览、Yield、Health、主要风险、Lot Recommendation |
| Bin Distribution | Bin1~Bin6 数量、比例、PASS/FAIL、Risk 状态 |
| Consecutive Statistics | 最大连续 Fail、最大连续 Bin2/Bin3/Bin4/Bin6 |
| Fail Details | Fail 芯片明细 |
| Raw Data | 每颗芯片的原始记录 |

Excel Summary 面向人工查看，CSV / Raw Data 更适合后续导入 Excel、Python、数据库或其他分析工具继续处理。

---

## 9. Log System / 日志系统

日志区支持按类型筛选：

```text
All Logs / 全部日志
Test Logs / 测试日志
Communication Logs / 通讯日志
Alarm Logs / 报警日志
```

同时支持：

```text
Ctrl + C 复制选中日志
Ctrl + A 全选日志
右键复制选中日志
右键复制全部日志
```

日志主要用于记录 Online 阶段的实时过程，而最终批次分析建议查看 Excel Offline Analysis。

---

## 10. System Config / 系统配置

系统配置页支持修改和保存以下参数：

### Recipe / Spec

- Recipe Name
- Current LCL
- Current UCL
- Target Yield

### Online Monitor Limit

- Contact Pause Count
- Contact Stop Count
- Bin6 Warning Rate
- Bin6 Window
- Health Warning
- Health Pause

### Offline Analysis Limit

- Bin2 Risk Rate
- Bin3 Risk Rate
- Bin4 Risk Rate
- Bin6 Risk Rate
- Max Consecutive Fail
- Lot Reject Yield

配置支持：

```text
应用当前配置
恢复默认配置
导入配置文件
保存当前配置为文件
```

默认配置保存在：

```text
%AppData%/SmarTestUI/settings.txt
```

---

## 11. SECS/GEM Simulation / SECS-GEM 模拟通讯

项目中包含基础 SECS/GEM 模拟通讯能力，可配合 SwingSecsSimulator 使用。

当前支持的模拟内容包括：

- HSMS 建立连接
- Host START / PAUSE / RESUME / STOP 指令
- Recipe 参数下发模拟
- Event Report 上报
- Alarm Report 上报

该部分用于展示上位机与 Host 之间的基本通信思路，不等同于完整生产级 SECS/GEM 实现。

---

## 12. Screenshots / 界面截图

请将截图放到 `Screenshots/` 文件夹中，并按以下名称保存：

```text
Screenshots/
├─ 01_OnlineDashboard.png
├─ 02_TestFlowBinMonitor.png
├─ 03_OfflineAnalysis.png
└─ 04_SystemConfig.png
```

Markdown 图片写法示例：

```markdown
![Online Dashboard](./Screenshots/01_OnlineDashboard.png)
```

在 GitHub 上打开 README 时，图片会自动显示。

---

## 13. How to Run / 运行方法

### 1. Clone or Download

```bash
git clone <your-repository-url>
```

或直接下载项目压缩包并解压。

### 2. Open in Visual Studio

使用 Visual Studio 打开 `.sln` 文件。

### 3. Restore NuGet Packages

确认已安装或恢复以下 NuGet 包：

```text
ClosedXML
Secs4Net
Microsoft.Extensions.Options
```

### 4. Build and Run

在 Visual Studio 中执行：

```text
生成 → 清理解决方案
生成 → 重新生成解决方案
F5 运行
```

### 5. Optional: HSMS Simulator

如需测试 HSMS / SECS-GEM 通讯，可先启动 SwingSecsSimulator，再点击程序中的“建立通讯”。

---

## 14. Project Structure / 项目结构

当前版本为了快速迭代和学习，核心逻辑主要集中在 WPF 主窗口代码中。

建议项目结构示例：

```text
SmarTestUI/
├─ MainWindow.xaml
├─ MainWindow.xaml.cs
├─ README.md
├─ Screenshots/
│  ├─ 01_OnlineDashboard.png
│  ├─ 02_TestFlowBinMonitor.png
│  ├─ 03_OfflineAnalysis.png
│  └─ 04_SystemConfig.png
├─ SampleReports/
│  └─ OfflineAnalysis_Sample.xlsx
└─ docs/
   ├─ BinDefinition.md
   ├─ OnlineMonitorRules.md
   ├─ OfflineReportDesign.md
   └─ ConfigGuide.md
```

后续如果继续工程化，可以将 `MainWindow.xaml.cs` 中的模型、测试模拟、Online Monitor、Excel 报表、配置管理等逻辑拆分到 `Models/` 和 `Services/` 中。

---

## 15. Version Summary / 版本摘要

| Version | Summary |
|---|---|
| v0.5.x | Excel Offline Analysis、日志复制、Yield65_UAT、基础 UI 修复 |
| v0.7.x | 三页 UI、Bin Monitor、趋势图交互、中英文切换、Health Score 优化 |
| v0.8.x | System Config、配置导入导出、配置持久化 |
| v1.0.0 | GitHub 展示整理版 |

---

## 16. Future Improvements / 后续扩展方向

后续可扩展方向包括：

- 多 Site 测试模拟
- 更完整的 SECS/GEM 消息流程
- 报警阈值按 Recipe / Product 自动切换
- 数据库存储历史批次
- 读取真实 datalog 进行 Offline Analysis
- 代码结构重构，将业务逻辑拆分到 Models / Services
- 与真实硬件或测试设备对接

---

## 17. Notes / 说明

本项目为学习和展示用途的 ATE 上位机模拟系统。项目中的测试数据、Bin 分布和报警逻辑均为模拟规则，用于展示 Online Monitoring 与 Offline Analysis 的设计思路，不代表真实量产测试程序。
