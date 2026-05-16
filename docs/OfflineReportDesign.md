# OfflineReportDesign.md

# SmarTest-100 Offline Excel Report 设计说明

本文档用于说明 SmarTest-100 ATE Monitor 项目中的 Offline Excel Analysis 设计。

Offline Analysis 的目标是把测试过程中产生的原始数据整理成测试工程师更容易查看的 Summary，而不是让使用者只面对大量运行日志。

---

## 1. 为什么需要 Offline Analysis

Online 阶段主要处理实时监控：

```text
设备是否继续运行
是否 Warning
是否 Pause
是否 Alarm
```

但很多问题不能在单颗芯片测试时立即下结论，例如：

```text
某类 Bin 是否异常偏高
某个 Fail 是否连续集中
整批 Lot 良率是否异常
产品问题还是环境问题
```

这些更适合在一批数据完成后，通过 Offline Summary 进行分析。

---

## 2. 为什么使用 Excel

Excel 是测试现场常见的数据查看和交付格式。

本项目选择导出 Excel，是因为它适合：

```text
表格化查看
筛选和排序
风险项高亮
人工复核
保存测试批次记录
与其他数据工具衔接
```

相比 MessageBox 或 TXT，Excel 更适合承载 Offline Analysis Summary。

---

## 3. Excel 报表结构

当前 Excel 报表包含以下工作表：

```text
Summary
Bin Distribution
Consecutive Statistics
Fail Details
Raw Data
```

---

## 4. Summary 工作表

Summary 是整份报表的首页，用于快速查看 Lot 级结论。

包含内容：

```text
Recipe
Start Time
End Time
Total
Pass
Fail
Yield
Target Yield
Fail Rate
Health Score
Main Recommendation
Main Risk Summary
```

这一页面向人工查看，帮助测试人员快速判断当前 Lot 是否需要关注。

---

## 5. Bin Distribution 工作表

Bin Distribution 统计 Bin1 到 Bin6 的数量和比例。

示例：

| Bin | Name | Result | Count | Rate | Risk |
|---:|---|---|---:|---:|---|
| 1 | Normal Pass | PASS | 350 | 35.0% | OK |
| 2 | Parametric Fail | FAIL | 220 | 22.0% | REVIEW |
| 3 | Contact Fail | FAIL | 30 | 3.0% | OK |
| 4 | Functional Fail | FAIL | 100 | 10.0% | REVIEW |
| 5 | Strong Pass | PASS | 250 | 25.0% | OK |
| 6 | Marginal Pass | PASS | 50 | 5.0% | OK |

风险项会根据配置阈值进行高亮。

---

## 6. Consecutive Statistics 工作表

该工作表用于统计连续异常。

包含：

```text
Max Consecutive FAIL
Max Consecutive Bin2
Max Consecutive Bin3
Max Consecutive Bin4
Max Consecutive Bin6
```

最大连续 Fail 是测试现场常用的一个观察指标。它可以帮助判断异常是否集中发生，而不是随机分散。

例如：

```text
整体 Fail Rate 不高
但连续 8 颗 Fail
```

这种情况仍然值得关注。

---

## 7. Fail Details 工作表

Fail Details 记录失败样本明细。

包含字段：

```text
Sequence
Time
Stage
BinCode
BinName
CurrentMa
HealthScore
ErrorCode
OnlineAction
StageDetail
```

这一页适合工程师追查最近或全部 Fail 样本。

---

## 8. Raw Data 工作表

Raw Data 保存所有测试记录，包括 PASS 和 FAIL。

包含字段：

```text
Sequence
Time
Recipe
Stage
BinCode
BinName
SuspectType
OnlineAction
CurrentMa
CycleTimeMs
Result
ErrorCode
CumulativeYield
RollingYield
HealthScore
DriftOffsetMa
StageDetail
```

Raw Data 的作用是保留原始明细，便于后续：

```text
筛选
二次分析
导入 Python
导入数据库
导入 Excel PowerQuery
与其他测试数据合并
```

---

## 9. Excel 与 CSV 的区别

### Excel Summary

Excel 是给人看的分析报表。

重点是：

```text
Summary
风险高亮
Bin 分布
连续 Fail
Lot Recommendation
```

### CSV Raw Data

CSV 更像机器可读的原始数据导出。

适合：

```text
开发者
数据分析
数据库导入
脚本处理
长期数据汇总
```

因此：

```text
Excel = 看结论
CSV = 拿数据继续处理
```

---

## 10. Lot Recommendation 设计

Offline Recommendation 根据多个指标综合判断。

典型输出包括：

```text
PASS
LOW YIELD REVIEW
ENVIRONMENT CHECK
PARAMETRIC REVIEW
FUNCTIONAL REVIEW
MEASUREMENT DRIFT REVIEW
LOT REJECT CANDIDATE
```

示例逻辑：

```text
Yield 低于低良率阈值:
    LOW YIELD REVIEW

Bin3 ContactFail 偏高:
    ENVIRONMENT CHECK

Bin2 ParametricFail 偏高:
    PARAMETRIC REVIEW

Bin4 FunctionalFail 偏高:
    FUNCTIONAL REVIEW

Bin6 MarginalPass 偏高:
    MEASUREMENT DRIFT REVIEW

Yield 极低:
    LOT REJECT CANDIDATE
```

---

## 11. 风险高亮设计

Excel 中对需要关注的项目进行高亮。

例如：

```text
Bin2 Rate 超过阈值
Bin3 Rate 超过阈值
Bin4 Rate 超过阈值
Bin6 Rate 超过阈值
Max Consecutive Fail 超过阈值
Yield 低于 Lot Reject Limit
```

高亮的目的不是替代工程师判断，而是帮助工程师快速定位需要复核的区域。

---

## 12. Offline Analysis 与 Online Log 的关系

Online Log 是原始运行记录。

Offline Excel 是分析结果。

二者关系如下：

```text
Online Log:
    记录发生了什么

Offline Excel:
    总结这些记录说明了什么
```

因此项目中保留运行日志，同时增加 Excel Summary。  
这符合测试现场中“原始数据 + Summary 分析”的常见工作方式。

---

## 13. 设计原则

```text
1. 不把全部信息塞到弹窗里。
2. Summary 面向人，Raw Data 面向后续处理。
3. 风险项要高亮，便于快速定位。
4. 保留所有原始样本，方便复查。
5. Recommendation 只作为辅助判断，不替代工程师结论。
```

---

## 14. 总结

Offline Excel Analysis 是本项目展示价值最高的部分之一。

它把原始测试数据整理成：

```text
Lot Summary
Bin Distribution
Consecutive Statistics
Fail Details
Raw Data
Recommendation
```

让系统不只是“能测”，而是能够对整批测试结果进行结构化分析。
