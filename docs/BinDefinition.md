# BinDefinition.md

# SmarTest-100 Bin 分类说明

本文档用于说明 SmarTest-100 ATE Monitor 项目中的 Bin 分类设计。项目当前模拟的是一个三阶段测试流程：

```text
Open / Short Test
→ Electrical Parameter Test
→ Functional Test
→ Final Bin Classification
```

每颗芯片测试结束后，系统会根据测试阶段结果分配一个最终 Bin。Bin 的作用不是简单标记 PASS / FAIL，而是帮助测试人员区分不同类型的异常来源，便于 Online 监控和 Offline 分析。

---

## 1. Bin 总览

| Bin | 名称 | 结果 | 主要含义 | 主要用途 |
|---:|---|---|---|---|
| Bin1 | Normal Pass | PASS | 正常通过 | 记录正常测试结果 |
| Bin2 | Parametric Fail | FAIL | 电气参数超规格 | Offline 分析产品/批次参数问题 |
| Bin3 | Contact Fail | FAIL | Open/Short 或接触失败 | Online 优先怀疑夹具、探针、Socket、压合等环境问题 |
| Bin4 | Functional Fail | FAIL | 功能测试失败 | Offline 分析功能项、输入输出、时序或测试程序问题 |
| Bin5 | Strong Pass | PASS | 理想区间通过 | 表示测试结果稳定、质量较好 |
| Bin6 | Marginal Pass | PASS | 边缘通过 | 用于观察测量漂移或设备稳定性趋势 |

---

## 2. 三阶段流程与 Bin 对应关系

### 2.1 Open / Short Test

Open / Short 是测试流程的第一步，主要用于发现开短路、接触异常、Socket 接触不良、探针压合异常等问题。

如果 Open / Short 阶段失败：

```text
Open/Short = FAIL
Electrical = SKIP
Functional = SKIP
Final Bin = Bin3 Contact Fail
```

此类问题在 Online 阶段优先怀疑测试环境或接触问题，而不是直接判定芯片本体问题。

### 2.2 Electrical Parameter Test

Electrical Parameter 是第二阶段，用于模拟电气参数测试，例如电流值是否落在规格范围内。

当前项目中电流规格大致分为：

| 电流范围 | Bin | 说明 |
|---|---|---|
| 理想稳定区间 | Bin5 Strong Pass | 测量结果非常稳定 |
| 正常稳定区间 | Bin1 Normal Pass | 正常通过 |
| 产品规格内但偏离稳定区 | Bin6 Marginal Pass | 边缘通过，观察漂移风险 |
| 超出 LCL / UCL | Bin2 Parametric Fail | 电气参数失败 |

Bin2 更多代表产品参数或批次质量问题，Online 阶段通常只记录，不直接停机。除非出现严重越限或同时伴随测量漂移证据，才会升级为设备风险。

### 2.3 Functional Test

Functional 是第三阶段，用于模拟客户定制功能、输入输出逻辑、时序或功能模块测试。

如果功能测试失败：

```text
Open/Short = PASS
Electrical = PASS
Functional = FAIL
Final Bin = Bin4 Functional Fail
```

Bin4 在 Online 阶段一般先记录，后续在 Offline Excel 中分析功能失败分布。

---

## 3. PASS Bin 说明

### Bin1 Normal Pass

Bin1 表示测试通过，测量值位于正常稳定区间。

```text
Result = PASS
SuspectType = None
OnlineAction = LogOnly
```

### Bin5 Strong Pass

Bin5 表示测试值落在更理想的稳定区间，属于质量较好的 PASS。

```text
Result = PASS
Current value close to ideal measurement range
Health Score 可轻微正向修正
```

### Bin6 Marginal Pass

Bin6 是非常重要的边缘通过 Bin。

它表示：

```text
芯片当前仍然 PASS
但测量值已经偏离正常稳定区
可能提示测量系统、夹具、电源或采样链路存在漂移趋势
```

Bin6 不是 Fail，但如果 Bin6 在滚动窗口中比例明显升高，Online Monitor 会认为可能存在测量漂移风险。

---

## 4. FAIL Bin 说明

### Bin2 Parametric Fail

Bin2 表示电气参数超出规格，例如电流超过 UCL 或低于 LCL。

当前项目中，Bin2 在目标比例内出现时，主要作为批次质量信息进入 Offline 分析。它不应该直接拉低设备 Health Score。

典型处理：

```text
Online: LogOnly 或 Warning
Offline: 统计 Bin2 Rate、最大连续 Bin2、Fail 明细
```

### Bin3 Contact Fail

Bin3 表示 Open / Short 或接触类失败。

此类异常更偏向：

```text
探针
夹具
Socket
压合
接触环境
开短路测试环境
```

因此 Bin3 是 Online Monitor 中最重要的设备/环境风险信号之一。

典型处理：

```text
单次 Bin3: Warning
连续 Bin3: Pause / Alarm
Offline: 统计 Bin3 Rate 和最大连续 Bin3
```

### Bin4 Functional Fail

Bin4 表示功能测试失败。

它可能与以下因素有关：

```text
芯片功能异常
测试程序
输入输出条件
时序
客户定制测试项
```

Online 阶段一般先记录，不立即停机。Offline 阶段通过 Excel Summary 分析 Bin4 占比和连续异常情况。

---

## 5. Bin 分类在 Online / Offline 中的不同作用

### Online 视角

Online 更关注：

```text
设备是否应该继续运行
是否需要 Warning
是否需要 Pause
是否需要 Alarm / Stop
```

因此 Online 对 Bin3、Bin6、严重电流越限更敏感。

### Offline 视角

Offline 更关注：

```text
整批 Lot 数据分布
Bin 分布
最大连续 Fail
Fail 明细
批次质量风险
Lot Recommendation
```

因此 Bin2、Bin4、整体良率、最大连续 Fail 会更多进入 Excel Summary 分析。

---

## 6. 设计原则

```text
1. 不只记录 PASS / FAIL，而是记录失败类型。
2. Online 阶段优先识别设备、夹具、探针、测量系统风险。
3. 产品或批次质量问题更多交给 Offline Analysis。
4. Health Score 不直接等同于 Yield。
5. Bin6 作为测量漂移的早期观察信号。
```

---

## 7. 总结

Bin 分类是本项目的核心之一。它让系统从简单的 PASS / FAIL 判断升级为：

```text
测试阶段识别
→ Bin 分类
→ 风险归因
→ Online Action
→ Offline Excel Analysis
```

这也是 SmarTest-100 从简单测试界面升级为 ATE Online Monitoring + Offline Analysis Demo 的关键。
