# ConfigGuide.md

# SmarTest-100 系统配置说明

本文档用于说明 SmarTest-100 ATE Monitor 项目中 System Config 页面各项参数的含义。

配置区的目的不是做一个复杂的工厂配置中心，而是把当前项目中最关键的测试规格、Online 阈值、Offline 分析阈值暴露出来，避免所有规则都写死在代码中。

---

## 1. 配置文件位置

程序默认会把配置保存到：

```text
%AppData%\SmarTestUI\settings.txt
```

用户也可以在界面中：

```text
导入配置文件
保存当前配置为文件
恢复默认配置
应用配置
```

配置文件是普通文本格式，便于查看和备份。

---

## 2. Recipe / Spec 参数

### Recipe Name

表示当前测试配方名称。

示例：

```text
DEFAULT_V1
```

它用于标记当前批次采用的测试配方。

### Current LCL mA

电流下限规格。

如果 Electrical Parameter 阶段测得电流低于该值，则可能进入：

```text
Bin2 Parametric Fail
```

### Current UCL mA

电流上限规格。

如果 Electrical Parameter 阶段测得电流高于该值，则可能进入：

```text
Bin2 Parametric Fail
```

### Target Yield %

目标良率。

在当前模拟项目中，Target Yield 会影响目标 Bin 分布。例如 Target Yield = 65%，表示当前 UAT 场景下模拟批次期望大约 65% PASS。

注意：

```text
Target Yield 不等于 Health Score。
```

低目标良率可以代表低良率批次或 UAT 场景，不应该直接说明设备健康异常。

---

## 3. Online Monitor Limit

Online Monitor Limit 用于决定运行过程中是否 Warning、Pause 或 Alarm。

### Contact Pause Count

连续 Contact Fail 达到该数量后，设备进入 Pause。

Contact Fail 通常对应：

```text
Open/Short 失败
探针接触异常
夹具异常
Socket 问题
压合问题
```

### Contact Stop Count

连续 Contact Fail 达到该数量后，设备进入 Alarm / Stop。

该值应高于 Contact Pause Count。

示例：

```text
Contact Pause Count = 5
Contact Stop Count = 8
```

表示连续 5 次接触失败先暂停，连续 8 次则停机报警。

### Bin6 Warning Rate %

Bin6 Marginal Pass 在滚动窗口中的占比超过该值时，触发 Warning。

Bin6 是边缘通过，表示：

```text
芯片仍然 PASS
但电气参数偏离稳定区
可能存在测量漂移或设备稳定性风险
```

### Bin6 Window

用于计算 Bin6 占比的滚动窗口大小。

示例：

```text
Bin6 Window = 30
```

表示统计最近 30 颗芯片中 Bin6 的比例。

### Health Warning

设备健康分低于该值时，触发 Warning。

示例：

```text
Health Warning = 90
```

### Health Pause

设备健康分低于该值，并且存在设备/测量异常证据时，触发 Pause。

示例：

```text
Health Pause = 75
```

注意：Health Pause 不应该只因为低良率触发，而应结合 Contact、Bin6、Drift 等设备相关信号判断。

---

## 4. Offline Analysis Limit

Offline Analysis Limit 用于 Excel Summary 中的风险判断。

### Bin2 Risk Rate %

Bin2 Parametric Fail 占比超过该值时，在 Offline Report 中标记为 Parametric Risk。

Bin2 更偏向：

```text
产品参数问题
批次质量问题
工艺波动
```

### Bin3 Risk Rate %

Bin3 Contact Fail 占比超过该值时，在 Offline Report 中标记为 Contact / Environment Risk。

Bin3 更偏向：

```text
探针
夹具
Socket
压合
接触环境
```

### Bin4 Risk Rate %

Bin4 Functional Fail 占比超过该值时，在 Offline Report 中标记为 Functional Risk。

Bin4 可能与以下因素有关：

```text
功能项失败
输入输出异常
时序问题
测试程序问题
客户定制测试项
```

### Bin6 Risk Rate %

Bin6 Marginal Pass 占比超过该值时，在 Offline Report 中标记为 Measurement Drift Risk。

### Max Consecutive Fail

最大连续 Fail 超过该值时，在 Offline Report 中标记为风险项。

最大连续 Fail 能帮助工程师判断异常是否集中发生。

### Lot Reject Yield %

当整批 Yield 低于该值时，Offline Recommendation 可能给出：

```text
LOT REJECT CANDIDATE
```

表示整批可靠性需要重点复核。

---

## 5. Export Folder

Export Folder 表示 Excel 报表和 CSV 文件保存目录。

支持：

```text
手动输入路径
选择目录
恢复默认目录
打开保存目录
```

程序会记住上一次设置的导出目录。

---

## 6. 导入配置文件

导入配置文件用于加载已有参数。

适合场景：

```text
切换不同产品规格
切换不同 UAT 场景
保存多套测试策略
在不同电脑之间迁移配置
```

---

## 7. 保存当前配置为文件

该功能会把当前界面上的配置保存成独立文件。

适合：

```text
备份当前配置
发给别人复现同样测试条件
保留某次测试参数
GitHub 示例配置
```

---

## 8. 应用配置

点击“应用”后，程序会：

```text
读取界面参数
更新当前运行逻辑
保存到默认 settings.txt
刷新配置摘要
```

应用配置后，新的参数会影响后续测试和报表判断。

---

## 9. 恢复默认配置

恢复默认配置会把参数恢复到项目默认值。

典型默认值：

```text
RecipeName = DEFAULT_V1
CurrentLCL = 0.00
CurrentUCL = 8.50
TargetYield = 65.00
ContactPauseCount = 5
ContactStopCount = 8
Bin6WarningRate = 45.00
HealthWarning = 90.00
HealthPause = 75.00
```

---

## 10. 配置区设计原则

```text
1. 只暴露核心参数，不做过度复杂配置。
2. Online Limit 和 Offline Limit 分开。
3. Recipe / Spec 参数可调整。
4. 配置可保存、导入、导出。
5. 让项目从写死规则的 Demo 升级为可配置系统。
```

---

## 11. 总结

System Config 页面让 SmarTest-100 具备了基本参数化能力。

它让测试规格、报警阈值、离线分析阈值和导出路径从代码中抽离出来，便于根据不同产品、批次或演示场景进行调整。
