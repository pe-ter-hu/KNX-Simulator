# KNX 工程、诊断与模拟工具（KNX-Simulator）

面向 KNX 研发测试人员和现场调试工程师的中文 Windows x64 桌面工具，目标为离线可用、模块化、可独立诊断和逐项验证。

## 当前状态

[M1 技术方案](docs/m1/M1_REVIEW.md) 已于 2026-12-23 通过最终验收。M1-01～M1-05 推荐方案全部获用户批准，M1-F01、M1-F02 正式关闭。M2 于 2026-12-24 通过离线桌面框架最终验收（[PR #3](https://github.com/pe-ter-hu/KNX-Simulator/pull/3)）。M2-F01、M2-F02 正式关闭，M2-S01～S04 全部认可。M3～M7 待开发，等待用户单独授权启动 M3。Windows 11 目标机人工验证（100%、125%、150% 缩放、键盘、剪贴板、原生确认框）、独立链路及硬件禁发、十分钟持续负载与呈现延迟仍待验证。尚未发布软件。

## 运行桌面框架

Windows x64 安装 .NET SDK `10.0.405` 后，在仓库根目录执行以下命令。版本不符时请安装锁定的 SDK。

```powershell
dotnet --version
dotnet build KNX-Simulator.slnx -c Release -warnaserror
dotnet run --project src/Desktop -c Release --no-build
```

1. 选择“离线 L · 链路”，勾选样例索引，点击“载入会话”。两页初始均停止记录。
2. 在群组和总线页各点一次“开始记录”。回到群组页，点击三次“输入一条”，选中 L02，暂停显示。
3. 点击“输入剩余”。群组画面仍为 3 行，后台留存 12 行，总线页 16 行。恢复后核对原选中行。接收数为两页共享的 16 条。
4. 核对完 L 后再载入 R。确认模拟独占会开启空的新会话，只有总线页能记录。该页开始记录后点“输入剩余”，应看到 4 行。即使再次载入 R，退出模拟时仍按进入独占前的索引设置新建空的 L。直接进入 R 或前序 L 失效时返回未连接。

在总线页输入关键字 `5.001`。启用样例索引并输入完整 L 后，应仅有 L05、L08、L09。群组页手选或撤销 DPT 不会改变总线结果。关闭索引后重新载入并录完 L，仅 L09 自带此 DPT。

[离线验收步骤与测试命令](docs/m2/ACCEPTANCE.md)覆盖列显示、筛选、异常帧、计数以及独立性。仅内置合成样例可用。真实网络、USB、读写、导出、历史文件回放、工程导入均未开放。

## 工程结构

| 位置 | M2 作用 |
|---|---|
| [解决方案](KNX-Simulator.slnx)、[版本锁](global.json)、[公共属性](Directory.Build.props) | 桌面、逻辑和测试分开编译 |
| [核心契约和样例解析](src/Knx.Core/)、[离线输入](src/Adapters/Offline/) | 从合成输入保留捕获键、原始字节、会话及字段证据 |
| [应用协调](src/Application/)、[诊断与记录](src/Diagnostics/) | 离线切换、记录、筛选、解释、分段计数与有界缓存 |
| [WPF 窗口](src/Desktop/)、[视图模型](src/Desktop/ViewModels/) | 窗口只处理交互与显示，视图模型可以脱离 WPF 验证 |
| [无窗口测试](tests/M2.Tests/)、[Windows 控件测试](tests/M2.Windows/) | 分别验证处理结果和实际控件行为 |

## 第一阶段范围

- Windows 桌面程序
- 独立 KNX 通信引擎（KNXnet/IP 隧道、路由、KNX USB，优先验证 ABB USB，支持离线输入）
- 群组监视器
- 总线监视器
- ETS5 未加密工程及产品文件的最小只读解析

首期不执行设备编程、物理地址下载、工程回写或自动反馈；MQTT、手机端和虚拟设备另行验收。ETS5 仅作为操作对照，兼容性以实测证据为准。

## 技术栈

按架构文档采用 C#、.NET LTS、WPF、MVVM；M1 确定采用 .NET 10 LTS SDK `10.0.405`。通信引擎可脱离界面单独测试，目标为 Windows x64 自包含单文件发布。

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

开始任何开发前，先读取 AGENTS.md 和上述文档，核对当前代码与分支，按已授权阶段和统一交接记录开展工作。未经确认不得修改架构。GitHub 私有仓库是代码及开发文档的正式存储位置。不迁移旧项目内容。
