# OnlineMonitorRules.md

# SmarTest-100 Online Monitor 规则说明

本文档用于说明 SmarTest-100 ATE Monitor 项目中的 Online Monitoring 逻辑。

Online Monitor 的目标不是在运行中直接拍板所有产品问题，而是在测试过程中及时识别可能影响设备、夹具、探针、Socket、测量系统和测试环境的风险，并根据风险等级执行：

```text
LogOnly
Warning
Pause
Alarm / Stop
```

---

## 1. Online 与 Offline 的职责区分

### Online Monitoring

Online 阶段关注的是：

```text
设备是否可以继续安全运行
是否出现环境或接触问题
是否出现测量漂移
是否需要工程师介入
```

Online 不应该因为单颗芯片失败就立即判断整批产品有问题。

### Offline Analysis

Offline 阶段关注的是：

```text
整批 Lot 的良率
Bin 分布
最大连续 Fail
Fail 原因统计
Lot Recommendation
```

因此，产品或批次质量相关的问题更多进入 Excel Summary，由测试工程师在测完后结合数据分析。

---

## 2. Online Action 定义

| Action | 含义 | 说明 |
|---|---|---|
| LogOnly | 只记录 | 不打断测试流程 |
| Warning | 预警 | 提醒关注，但设备继续运行 |
| Pause | 暂停 | 测试挂起，等待工程师确认 |
| Stop / Alarm | 停机报警 | 设备进入报警状态，需要 Reset |

---

## 3. Bin2 Parametric Fail 处理规则

Bin2 表示电气参数失败，例如电流超出规格。

在当前项目中，Bin2 通常更偏向：

```text
产品参数问题
批次质量问题
工艺波动
```

因此单个或目标比例内的 Bin2 不应该直接导致设备停机。

典型处理：

```text
Bin2 在正常目标比例内:
    OnlineAction = LogOnly

Bin2 连续出现或伴随 Health 下降:
    OnlineAction = Warning

严重电流越限:
    OnlineAction = Alarm / Stop
```

---

## 4. Bin3 Contact Fail 处理规则

Bin3 表示 Open / Short 或接触类失败。

这类异常在 Online 阶段非常重要，因为它更可能代表：

```text
探针异常
夹具异常
Socket 接触不良
压合问题
开短路测试环境异常
```

典型处理：

```text
单次 Bin3:
    Warning

连续 Bin3 达到暂停阈值:
    Pause

连续 Bin3 达到停机阈值:
    Alarm / Stop
```

配置页中可以调整：

```text
Contact Pause Count
Contact Stop Count
```

---

## 5. Bin4 Functional Fail 处理规则

Bin4 表示功能测试失败。

它可能由以下原因导致：

```text
芯片功能异常
测试程序异常
输入输出条件异常
时序异常
客户定制功能项失败
```

在 Online 阶段，Bin4 通常不直接停机，而是记录并进入 Offline Analysis。

典型处理：

```text
偶发 Bin4:
    LogOnly

连续 Bin4 或占比明显升高:
    Warning

最终判断:
    进入 Offline Excel Summary 分析
```

---

## 6. Bin6 Marginal Pass 处理规则

Bin6 表示边缘通过。

它不是 Fail，但它非常适合用来观察测量系统趋势。

如果最近窗口内 Bin6 比例升高，可能说明：

```text
测量均值逐渐偏移
电源或采样链路存在漂移
夹具或探针状态变差
设备稳定性下降
```

典型处理：

```text
Bin6 偶发:
    LogOnly

Bin6 比例超过阈值:
    Warning

Bin6 集中升高且 Health 下降:
    Pause
```

配置页中可以调整：

```text
Bin6 Warning Rate
Bin6 Window
```

---

## 7. Health Score 处理规则

Health Score 表示设备或测量系统健康程度。它不等同于 Yield。

项目中将：

```text
Lot Quality / 批次质量
Equipment Health / 设备健康
```

分开处理。

例如在 Yield65_UAT 场景下，目标良率本来约为 65%。此时 Bin2 / Bin4 在目标比例内出现，不应直接说明设备异常。

Health Score 更关注：

```text
Bin3 ContactFail 是否集中出现
Bin6 MarginalPass 是否异常升高
DriftOffset 是否持续变大
是否开启 Drift 注入
是否出现严重电流越限
```

---

## 8. Health Score 与暂停逻辑

典型规则：

```text
Health Score 正常:
    设备继续运行

Health Score 低于 Warning 阈值:
    Warning

Health Score 低于 Pause 阈值，并且存在设备/测量异常证据:
    Pause
```

重要原则：

```text
低良率不等于设备坏。
只有当低健康分伴随 Contact / Drift / Measurement 证据时，才触发 Online Pause。
```

---

## 9. 严重电流越限

严重电流越限属于高风险异常。

例如：

```text
Current > UCL + SevereLimit
Current < LCL - SevereLimit
```

这种情况不再只作为普通 Bin2，而是直接触发：

```text
Alarm / Stop
```

原因是严重越限可能代表：

```text
电源异常
夹具异常
测量回路异常
待测品异常
```

---

## 10. Online Monitor 典型规则表

| Signal | Online Action | 说明 |
|---|---|---|
| 单颗 Bin2 Parametric Fail | LogOnly | 后续 Offline 分析 |
| Bin2 明显增多 | Warning | 关注产品或批次风险 |
| Bin3 Contact Fail | Warning / Pause / Alarm | 优先怀疑接触、夹具、探针 |
| Bin4 Functional Fail | LogOnly / Warning | 后续 Offline 分析功能失败分布 |
| Bin6 Marginal Pass 比例升高 | Warning | 提示测量漂移风险 |
| Health Score 低且有设备异常证据 | Pause | 等待工程师确认 |
| 严重电流越限 | Alarm / Stop | 需要 Reset |

---

## 11. 设计原则

```text
1. Online 阶段不轻易拍板芯片本体问题。
2. Contact / Drift / Measurement 相关信号优先作为设备风险。
3. 产品或批次质量问题进入 Offline Analysis。
4. Warning 不等于停机，Pause 用于等待工程师确认。
5. Alarm / Stop 只用于严重或连续异常。
```

---

## 12. 总结

Online Monitor 让系统具备了实时风险识别能力。它不是简单地看到 Fail 就停机，而是根据：

```text
Bin 类型
连续异常
健康分
测量漂移
严重越限
```

综合判断是否只记录、预警、暂停或停机。
