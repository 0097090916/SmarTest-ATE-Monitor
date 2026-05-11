SmarTest-100 ATE 监控系统 (Semiconductor ATE Supervisory System)

📖 项目简介 (Project Overview)
本项目是一个专为半导体自动测试设备 (ATE) 研发的工业级上位机监控软件。系统基于 C# WPF 构建，深度集成 SEMI E30 (SECS/GEM) 通讯标准，旨在为晶圆/芯片的量产测试提供高可靠性的流控调度、实时良率监控 (SPC) 以及严格的设备状态互锁防呆机制。

✨ 核心特性 (Core Features)

🛡️ 工业级安全互锁 (Fail-Safe Interlock)
深度应用短路逻辑与卫语句 (Guard Clauses) 结合，实现急停触发、硬件报警与配方加载的多重准入校验，确保昂贵的测试探针与设备硬件在异常状态下免受误操作损坏。

📈 轻量级 SPC 预警引擎 (Lightweight SPC & Yield Monitor)
内置动态样本池，支持“屏蔽预热期”以过滤小样本波动。系统实时计算测试良率，并在触发“连续 3 次失效 (硬件级异常)”或“短窗口良率陡降 (Trend Drift)”时，实现毫秒级物理动作熔断拦截。

⚡ 异步无阻塞调度 (Asynchronous Non-blocking Scheduler)
底层自动连测循环采用 Task.Run 与 async/await 架构，结合底层 OS 级 ManualResetEventSlim 线程同步原语，实现零 CPU 空耗的测试挂起与恢复，彻底消除大批量连续测试下的 UI 假死 (UI Blocking) 问题。

🔌 SECS/GEM 标准协议闭环 (SEMI E30 Compliance)
基于 HSMS 协议建立稳定通讯层，打通 OFFLINE/LOCAL/REMOTE 状态机的严格权限管控。支持 Host 远程下发 Recipe (配方) 变更、指令互锁校验、以及 S6F11 / S5F1 数据事件的实时上报。

🛠️ 技术栈 (Tech Stack)

开发语言: C# 10.0 / .NET

UI 框架: Windows Presentation Foundation (WPF)

工业协议: SECS/GEM (基于 Secs4Net 协议栈)

并发控制: Task Parallel Library (TPL), 线程级同步原语

📷 界面预览 (Screenshots)

[开发者注：请在此处插入你的软件运行截图。建议包含：1. 正常自动连测时的仪表盘状态；2. 触发急停或 SPC 报警时的红色警示界面]

(示例图片路径，请根据实际上传的图片名替换)
[图片：SmarTest-100 主控台]
[图片：SPC 报警拦截与良率趋势]

💡 架构设计亮点 (Architecture Highlights)
本系统严格遵循 UI 线程与业务逻辑分离的原则。通过 Dispatcher.Invoke 实现跨线程的安全数据渲染与日志分发；状态机的精简设计规避了深层的分支嵌套，大幅提升了 ATE 现场控制的鲁棒性 (Robustness) 与快速失败 (Fail-Fast) 响应能力。# -
