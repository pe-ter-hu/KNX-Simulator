# KNX 工程、诊断与模拟工具（KNX-Simulator）

面向 KNX 研发测试人员和现场调试工程师的中文 Windows x64 桌面工具，目标为离线可用、模块化、可独立诊断和逐项验证。

长期目标为本地可用的独立 KNX 工程软件，优先对标 ETS5。设备模拟、实物联动、MQTT、手机端、可视化逻辑和 AI 编程按阶段接入。M7 结束首期并自动衔接 M8。

当前处于首期 M4 送审阶段。按[长期开发计划](DEVELOPMENT_PLAN.md)在首期内按需审查兼容性，首期验收后连续推进工程编辑、设备编程和扩展。功能范围与软硬件证据见[对标明细](COMPATIBILITY.md)。

[长期总体架构](LONG_TERM_ARCHITECTURE.md) · [M1～M23 路线](DEVELOPMENT_ROADMAP.md) · [首期计划](docs/plans/PHASE_1.md) · [功能对标](ETS5_PARITY.md) · [风险与扩展边界](LONG_TERM_COMPATIBILITY.md)

## 交付基线与分支状态

当前进度见 [PROJECT_STATUS.md](PROJECT_STATUS.md)。[PR #5](https://github.com/pe-ter-hu/KNX-Simulator/pull/5) 已送审，M4 尚未验收。以下原有 M1～M3 说明按主线 3a73a2f 时点记录。

[M1 技术方案](docs/m1/M1_REVIEW.md) 已于 2026-12-23 通过最终验收。M1-01～M1-05 推荐方案全部获用户批准，M1-F01、M1-F02 正式关闭。M2 于 2026-12-24 通过离线桌面框架最终验收（[PR #3](https://github.com/pe-ter-hu/KNX-Simulator/pull/3)）。M2-F01、M2-F02 正式关闭，M2-S01～S04 全部认可。[PR #4](https://github.com/pe-ter-hu/KNX-Simulator/pull/4) 2026-12-24 用户批准 M3 软件实现与模拟验证范围的最终验收。M3-F01～F03 正式关闭，M3-S01～S04 全部认可。M3-D01 保留禁止隐式重传策略及协议符合性限制。真实 KNX 网关、ABB USB、Windows 11 目标机、独立物理禁发、持续负载、呈现延迟和稳定性均待验证。M4～M7 待开发。Windows 11 目标机人工验证（100%、125%、150% 缩放、键盘、剪贴板、原生确认框）、独立链路及硬件禁发、十分钟持续负载与呈现延迟仍待验证。尚未发布软件。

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

[离线验收步骤与测试命令](docs/m2/ACCEPTANCE.md)覆盖列显示、筛选、异常帧、计数以及独立性。内置样例没有真实发送通道。历史文件回放、导出与工程导入尚未开放。

## M3 分支的在线监视与验证

- 默认离线启动。选择 IP 隧道、IP 路由或 KNX USB，点「刷新接口」，选择网卡或设备。隧道填写网关 IPv4，路由核对组播组，默认 224.0.23.12，两者 UDP 端口默认 3671。确认连接后，在需要的页签开始记录。
- 桌面仅监视链路业务。连接、心跳、协议应答和 USB 能力查询仍由所选在线适配器处理。连接状态提示提供会话和协议计数。选中报文可查完整封装、偏移、捕获与解析时刻。断开保留记录，确认另开会话重置两页。
- 中断或恢复时，如果本页显示「记录已开启」，仍可点击「停止记录」。恢复后该页保持停止，另一页按自己的开关继续。接口重新就绪前不能重新开启记录。将鼠标停在连接状态上可查看最近一次结束的会话摘要。
- 主动结束隧道后，分别查看本地资源和网关通道的释放结果。若提示超时、通信异常或非零状态，网关释放情况仍待核实。业务请求等待 ACK 超时后不会自动重发。
- 在[复核单](docs/m3/ACCEPTANCE.md)查看自动化测试和独立 Windows 现场工具。现场工具只在显式确认后单次提交读写，不依赖 WPF。无真实网关或 ABB USB 兼容结论。当前范围及限制见[兼容性清单](COMPATIBILITY.md)。

## 工程结构

| 位置 | 作用 |
|---|---|
| [解决方案](KNX-Simulator.slnx)、[版本锁](global.json)、[公共属性](Directory.Build.props) | 桌面、逻辑和测试分开编译 |
| [核心契约和样例解析](src/Knx.Core/)、[离线输入](src/Adapters/Offline/) | 从合成输入保留捕获键、原始字节、会话及字段证据 |
| [隧道](src/Adapters/Tunneling/)、[路由](src/Adapters/Routing/)、[共享 IP](src/Adapters/Ip/) | UDP 链路隧道与指定网卡组播，协议应答和业务输入分账 |
| [USB 协议](src/Adapters/Usb/)、[Windows HID](src/Adapters/Usb.Windows/) | 读取能力并核验当前链路模式，单报告 cEMI，未实测设备不列为兼容 |
| [通信测试](tests/M3.Tests/)、[现场工具](tests/M3.Probe/) | 本机 UDP 回环、模拟 HID 及交互式现场收发验证 |
| [应用协调](src/Application/)、[诊断与记录](src/Diagnostics/) | 在线会话、发送校验、离线切换、记录、筛选、解释、分段计数与有界缓存 |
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
| [ARCHITECTURE.md](ARCHITECTURE.md) | 统一架构入口，含原文与第七章正式引用 |
| [AGENTS.md](AGENTS.md) | AI 开发规则及 GitHub 管理约束 |
| [M1 技术方案](docs/m1/M1_REVIEW.md) | 五项审查决定、两张静态布局图、[离线输入与预期](docs/m1/OFFLINE_CASES.csv)及验收方法 |
| [PROJECT_STATUS.md](PROJECT_STATUS.md) | 当前里程碑、任务及进度 |
| [CHANGELOG.md](CHANGELOG.md) | 版本与变更记录 |
| [TEST_REPORT.md](TEST_REPORT.md) | 离线验证与硬件实测记录 |
| [COMPATIBILITY.md](COMPATIBILITY.md) | 接口、设备及文件兼容性 |
| [CHAT_WORKFLOW.md](CHAT_WORKFLOW.md) | 多对话分工、启动指令及交接规范 |

## 开发入口

开始任何开发前，先读取 AGENTS.md 和上述文档，核对当前代码与分支，按已授权阶段和统一交接记录开展工作。未经确认不得修改架构。GitHub 私有仓库是代码及开发文档的正式存储位置。不迁移旧项目内容。
