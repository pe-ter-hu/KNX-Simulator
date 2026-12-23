# KNX 工程、诊断与模拟工具（KNX-Simulator）

面向 KNX 研发测试人员和现场调试工程师的中文 Windows x64 桌面工具，目标为离线可用、模块化、可独立诊断和逐项验证。

## 当前状态

全新独立项目，立项草案 1.0。本分支的 [M1 技术方案](docs/m1/M1_REVIEW.md) 已按首轮意见修订 M1-F01 与 M1-F02，状态为待验证。请 00 项目总控在 [PR #2](https://github.com/pe-ter-hu/KNX-Simulator/pull/2) 进行第二轮复审。M2～M7 待开发，尚无软件实现、可执行程序或功能测试结论。未合并工作不计入 main 进度。

## 第一阶段范围

- Windows 桌面程序
- 独立 KNX 通信引擎（KNXnet/IP 隧道、路由、KNX USB，优先验证 ABB USB，支持离线输入）
- 群组监视器
- 总线监视器
- ETS5 未加密工程及产品文件的最小只读解析

首期不执行设备编程、物理地址下载、工程回写或自动反馈；MQTT、手机端和虚拟设备另行验收。ETS5 仅作为操作对照，兼容性以实测证据为准。

## 技术栈

按架构文档采用 C#、.NET LTS、WPF、MVVM；M1 建议锁定 SDK `10.0.405`，待确认。通信引擎可脱离界面单独测试，目标为 Windows x64 自包含单文件发布。

## 文档索引

| 文件 | 用途 |
|---|---|
| [ARCHITECTURE.md](ARCHITECTURE.md) | 唯一开发架构与计划依据（用户提供原文） |
| [AGENTS.md](AGENTS.md) | AI 开发规则及 GitHub 管理约束 |
| [M1 技术方案](docs/m1/M1_REVIEW.md) | 五项审查决定、两张静态布局图、[离线输入与预期](docs/m1/OFFLINE_CASES.csv)及验收方法 |
| [PROJECT_STATUS.md](PROJECT_STATUS.md) | 当前里程碑、任务及进度 |
| [CHANGELOG.md](CHANGELOG.md) | 版本与变更记录 |
| [TEST_REPORT.md](TEST_REPORT.md) | 离线验证与硬件实测记录 |
| [COMPATIBILITY.md](COMPATIBILITY.md) | 接口、设备及文件兼容性 |
| [CHAT_WORKFLOW.md](CHAT_WORKFLOW.md) | 多对话分工、启动指令及交接规范 |

## 开发入口

开始任何开发前，先读取 AGENTS.md 和上述文档，核对当前代码与分支，从 M1 开始。未经确认不得修改架构。GitHub 私有仓库是代码及开发文档的正式存储位置。不迁移旧项目内容。
