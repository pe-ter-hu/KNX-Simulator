# 项目开发进度

## 2027-01-02 · 16｜M15 第一轮开发分支交接，待 00（二）独立正式技术审查

1. **状态**　开发中。[Draft PR #18](https://github.com/pe-ter-hu/KNX-Simulator/pull/18)，分支 `feature/m15-real-virtual-linkage`。main 基线 `884b226ae17dc95b9762c4c7e7eedf52782cb1e0`，最终代码 `6b98a27c82c75050d9dd5f66cbd3111804776bc1`。本次文档提交为统一交接，SHA 见 PR。未合并，未最终验收，未计入主线完成进度。
2. **范围**　[M15-01～15 自测与缺口](docs/m15/ACCEPTANCE.md)涵盖统一目录、组读写替身、只读快照、命令与状态分离、逐向授权、缓存时序、回环、事务及停机保护。新增联动库、桌面入口、专项、实窗与工作流步骤，代码阶段 32 个文件。[模型](docs/m15/MODEL.md)和[完整差异与证据](docs/m15/EVIDENCE.md)另列。
3. **验证**　Linux 与 Windows Release 各 24 工程、0 警告、0 错误、1999/1999。原 1876 全部保留，新增 123 组。45 条引用无环。M12/M13、M14、F06、M15 分别 404、289、105、123 行一致。[Windows 作业](https://github.com/pe-ter-hu/KNX-Simulator/actions/runs/53245143670/job/164889304784)实际 WPF 控件验证通过。修正首次回归的旧依赖数断言和后续复现的授权前缓存问题。
4. **保留项**　真实写端关闭。无现场操作、真实设备编程、Windows 11 目标机及实物验证。保留跨进程互斥、无请求号关联、静态对象角色、协议、长期负载及 M12-S01 等缺口。未发现本轮离线实现必须提前变更核心的新增 P0。可关闭联动窗口或以基线独立工作树退回，不触碰未决原件。
5. **下一步**　申请 00（二）核对[逐例结果](docs/m15/CASES.csv)和[原始证据](docs/m15/LOGS.zip)，独立重跑并裁定分项结果。未获用户独立验收和明确授权不得合并 main。未启动 M16。

以下保留主线交接与历史记录。

## 2027-01-02 · 00（二）正式结束 M14，交接 16｜M15 实物与虚拟联动

[PR #17](https://github.com/pe-ter-hu/KNX-Simulator/pull/17) 已合并。原 main 9e45bde，分支 feature/m14-virtual-devices，代码 55aa05f，交接 083e238，用户验收记录 701d799，合并 11263e89bc0123c473a8663e376e36484e9603a0。合并树与验收树完全一致。[主线复核](TEST_REPORT.md)通过，M14-01～15 软件阶段结束，F01～F06 全部关闭。S01、P1-03、P1-04 认可当前范围。保留所有软件与协议缺口、目标机及实物验证、M12-S01。必要时先停用虚拟扩展，代码回退另行评估合并提交的反向变更，不覆盖工程和配置。

本记录所在提交为 M15 第一轮交接基线。建议 feature/m15-real-virtual-linkage。仅开发离线软件及隔离替身验证，区分命令、发送、确认、反馈、模拟状态，双向逐向授权，验证去重、回环、停止、离线、编程和未决隔离。没有真实写入或编程授权。实物环境待验证，未启动 M16。V2.8 仍为规划版本。以下为历史记录。

## M14 最终验收记录

2027-01-02 · 00（二）确认用户已批准 M14-01～15 当前离线软件阶段最终验收及 PR #17 合并。F01～F06 全部关闭，S01、P1-03、P1-04 认可当前范围。保留所有未完成能力、协议缺口、目标机与硬件验证及 M12-S01 观察项。未授权真实设备写入或编程。 送审代码 55aa05f，交接 083e238。合并后由 00 独立复核，复核通过后交接 16｜M15。以下为历史记录。

## 2027-01-02 · 15｜M14 第三轮统一交接，正式申请 00（二）独立技术复审

**第二轮有条件认可。** 00 已按原范围关闭 M14-F01～F05，认可 S01、P1-03、P1-04 当前阶段成果。第三轮定向修订 M14-F06（P1），研发自测通过，待 00 独立裁定。仍在开发分支，未最终验收或合并，未启动 M15。V2.8 仍为规划版本。

| 项目 | 交接依据 |
|---|---|
| 仓库、分支、PR | [pe-ter-hu/KNX-Simulator](https://github.com/pe-ter-hu/KNX-Simulator) · [feature/m14-virtual-devices](https://github.com/pe-ter-hu/KNX-Simulator/tree/feature/m14-virtual-devices) · [原 Draft PR #17](https://github.com/pe-ter-hu/KNX-Simulator/pull/17) |
| 基线 | main 为 9e45bde5e4b9a611795943b21383f2fa56acccf2。第二轮代码 60b18cdfc1b64135660e620d5f55dc756fe39331。第二轮交接及第三轮开发起点 [f984d1111a9c2562b1bd6ffcaa9615d018ad09c7](https://github.com/pe-ter-hu/KNX-Simulator/commit/f984d1111a9c2562b1bd6ffcaa9615d018ad09c7) |
| 最终代码、统一交接 | [55aa05fd792884ed7f9ab9fc31f06c387cd29e63](https://github.com/pe-ter-hu/KNX-Simulator/commit/55aa05fd792884ed7f9ab9fc31f06c387cd29e63) · [本轮代码差异](https://github.com/pe-ter-hu/KNX-Simulator/compare/f984d1111a9c2562b1bd6ffcaa9615d018ad09c7...55aa05fd792884ed7f9ab9fc31f06c387cd29e63)。包含本节与 F06.csv 的纯文档提交为第三轮统一交接，完整提交号记录在原 PR 正文 |
| F06 修订 | [灯光模型](docs/m14/MODEL.md#灯光重复控制与亮度记忆)在取消过渡前按输出核对目标。同方向开关或同绝对目标保留原任务、截止点与关联。不同请求各有结果和反馈。记忆保留稳定亮度，真正改令、步进、停止和反向仍有效 |
| 共同输入 | [逐例数据](docs/m14/F06.csv)和[复核步骤](docs/m14/ROUND3.md)。A、B 终值从 27/48 到 48/48，纳入原截止点及恢复从 24/48 到 48/48。C 恢复 80%，D 原终点均到达。A～D 严格条件合计从 24/54 到 54/54，另有 51 组通过 |
| [M14-01～15](docs/m14/ACCEPTANCE.md) 及 [P1-03、P1-04](LONG_TERM_COMPATIBILITY.md) | 15 项软件自测通过，保留 12 类设备、原复现 13/13、灯光 8/8。原 19 工程 34 条内部引用不变。总计 22 工程 40 条引用无环，群组事件与 M5 捕获隔离，停用和异常保护保留 |
| [完整测试](TEST_REPORT.md) | Linux、Windows 各 22 工程 Release，0 警告、0 错误，1876/1876。M14 共 289 组含新增 105。M12、M13 原 404 行与 M14 全 289 行跨平台一致。M13-F03 各 8/8。离线未决的 6 份原件及时间不变，pending 1、verified 0。发送调用与 TX 为 0 |
| WPF | [作业 53212258418 / 164783631006](https://github.com/pe-ter-hu/KNX-Simulator/actions/runs/53212258418/job/164783631006) · [截图 18429733353](https://github.com/pe-ter-hu/KNX-Simulator/actions/runs/53212258418/artifacts/18429733353)。共 68 张含 M14 的 13 张。重复开关及三通道同目标实窗 5/5。M12-S01 原 5 秒断言保留 |
| 风险及回退 | 未验证 Windows 11 目标机、真实硬件、厂家行为、线路禁发与长期真实负载。停止并关闭扩展，保全 VirtualDevices。必要时隔离回退 f984d11 会重现 F06，核心可用已验 9e45bde。无工程迁移，不改写 Programming-Sim |
| 下一步 | 仅请 00｜项目总控与开发进度（二）按[复审申请](docs/m14/ACCEPTANCE.md)独立复审 M14-F06、核心保护和阶段验收条件 |

### 相对 f984d11 的 16 份文件

- 生产 1 份。`src/Simulation/Behavior.cs`。本轮未改通信路径、工程模型、依赖、配置存储、调度器和工作流。
- 测试 4 份。`tests/M14.Tests/LightReview.cs`、`tests/M14.Tests/LightBoundaries.cs`、`tests/M14.Tests/Program.cs`、`tests/M2.Windows/SimulationWindowTests.cs`。
- 文档和证据 11 份。`PROJECT_STATUS.md`、`README.md`、`CHANGELOG.md`、`TEST_REPORT.md`、`COMPATIBILITY.md`、`LONG_TERM_COMPATIBILITY.md`、`ETS5_PARITY.md`、`docs/m14/ACCEPTANCE.md`、`docs/m14/MODEL.md`、`docs/m14/ROUND3.md`、`docs/m14/F06.csv`。

## 2027-01-02 · 15｜M14 第二轮统一交接，申请 00（二）独立技术复审

**第一轮有条件认可，第二轮修订待复审。** F01～F05 均未自行关闭，S01 提请裁定。仍为开发分支，未验收、未合并、未启动 M15，V2.8 仍属规划。

| 项目 | 交接依据 |
|---|---|
| 仓库、分支、审查 | [pe-ter-hu/KNX-Simulator](https://github.com/pe-ter-hu/KNX-Simulator) · [feature/m14-virtual-devices](https://github.com/pe-ter-hu/KNX-Simulator/tree/feature/m14-virtual-devices) · [原 Draft PR #17](https://github.com/pe-ter-hu/KNX-Simulator/pull/17) |
| 基线 | main 为 9e45bde5e4b9a611795943b21383f2fa56acccf2。第一轮代码 2e220ae3c7b8f43847f3635875b2ba7e7e27b90f，第一轮交接及第二轮起点 647dd858b3d4793af2c8f6baba0bbc361518454e |
| 代码与交接 | [最终代码 60b18cdfc1b64135660e620d5f55dc756fe39331](https://github.com/pe-ter-hu/KNX-Simulator/commit/60b18cdfc1b64135660e620d5f55dc756fe39331) · [本轮代码差异](https://github.com/pe-ter-hu/KNX-Simulator/compare/647dd858b3d4793af2c8f6baba0bbc361518454e...60b18cdfc1b64135660e620d5f55dc756fe39331)。包含本节的纯文档提交为第二轮统一交接，完整提交号记录在原 PR 正文 |
| F01、F03 | 未加载保护、主备版本检查、无变化不写、空配置及恢复确认、异常原件另存、严格枚举。两窗口、Linux 双进程、并发与异常保护见[新旧对照及逐例](docs/m14/ROUND2.md) |
| F02、F04、F05 | 到期读取和累加，五类传感器与 10000 周期联动。一次性运行流核对已接收的直接父行及关联，历史清除和覆盖不破坏延迟反馈。终止时固化各通道当前值，清空排队任务 |
| S01 | 已加载配置支持确认后整体解除工程引用和相关组地址，保留独立组地址，允许手动重绑。已失效的磁盘文件仍需匹配原工程才能打开。见[操作说明](docs/m14/MODEL.md) |
| [M14-01～15](docs/m14/ACCEPTANCE.md) 和 [P1-03、P1-04](LONG_TERM_COMPATIBILITY.md) | 逐项自测通过，保留 12 类设备和照明双顺序 8/8。原 19 工程 34 条内部引用完整保留。22 工程 40 条引用无环。工程只读、真实捕获隔离、异常停用和发送隔离不变 |
| [编译与测试](TEST_REPORT.md) | Linux、Windows 各 22 工程 Release，0 警告、0 错误。各 1771/1771，原 1683 加 88。原 404 行、原 96 行及新增 88 行双端一致。M13-F03 各 8/8。五个原测试入口独立于模拟实现 |
| 实窗 | [Windows 作业 53138762551 / 164551503793](https://github.com/pe-ter-hu/KNX-Simulator/actions/runs/53138762551/job/164551503793) · [截图归档 18401103698](https://github.com/pe-ter-hu/KNX-Simulator/actions/runs/53138762551/artifacts/18401103698)。共 63 张，已查看 8 张 M14 截图。M12-S01 等待 995 ms，最大采样间隔 45 ms，保持原 5 秒断言 |
| M5、M12、M13 | 可写接口替身每端 500 条，双页各 500，发送调用与 TX 均为 0。离线未决测试 100 次虚拟控制后 6 份原件内容及时间不变，pending 1、verified 0。无真实授权、设备回读或写入，下载支持矩阵未变 |
| 未完成与风险 | 仅限纯模拟，未验证 Windows 11 目标机、真实硬件和长期高负载。单配置、无自动合并。非协作写入、断电及网络共享未保证，另存原件需留意占用。保留 M13 阻塞和 P1-05 既定边界 |
| 回退及下一步 | 停止并关闭模拟，保全 VirtualDevices。必要时使用已验 9e45bde。不得改写 Programming-Sim 或用第一轮版本保存有效配置。请 00｜项目总控与开发进度（二）按[复审路径](docs/m14/ACCEPTANCE.md)独立复核并裁定 |

### 相对 647dd85 的 31 份文件

- 生产代码 7 份。`src/Desktop/SimulationViewModel.cs`、`src/Desktop/SimulationWindow.xaml`、`src/Desktop/ViewModels/GroupEvents.cs`、`src/Events/BusinessEvent.cs`、`src/Events/EventStream.cs`、`src/Simulation/ConfigurationStore.cs`、`src/Simulation/Simulator.cs`。
- 自动化和实窗 13 份。`tests/M14.Tests/CompatibilityReview.cs`、`tests/M14.Tests/ConfigurationCases.cs`、`tests/M14.Tests/IsolationCases.cs`、`tests/M14.Tests/M14.Tests.csproj`、`tests/M14.Tests/OrchestrationCases.cs`、`tests/M14.Tests/PendingReview.cs`、`tests/M14.Tests/Program.cs`、`tests/M14.Tests/ReviewInputs.cs`、`tests/M14.Tests/StorageReview.cs`、`tests/M14.Tests/TimingReview.cs`、`tests/M14.Tests/TraceReview.cs`、`tests/M2.Windows/RevisionWindowTests.cs`、`tests/M2.Windows/SimulationWindowTests.cs`。
- 文档 11 份。`CHANGELOG.md`、`COMPATIBILITY.md`、`ETS5_PARITY.md`、`LONG_TERM_COMPATIBILITY.md`、`PROJECT_STATUS.md`、`README.md`、`TEST_REPORT.md`、`docs/m14/ACCEPTANCE.md`、`docs/m14/EVIDENCE.md`、`docs/m14/MODEL.md`、`docs/m14/ROUND2.md`。

本轮未改解决方案、工作流、核心通信路径、工程 v3 模型或编程实现。相对 main 的累计差异为 46 份文件。以下为历史记录。

## 2027-01-01 · 15｜M14 第一轮统一交接，申请 00（二）独立技术审查

**开发中，未合并。** 交接范围限本地纯模拟，V2.8 仍为规划。尚未获得阶段验收或合并授权，未启动 M15。本节之后为历史记录。

| 项目 | 交接依据 |
|---|---|
| 仓库、分支和审查 | [pe-ter-hu/KNX-Simulator](https://github.com/pe-ter-hu/KNX-Simulator) · [feature/m14-virtual-devices](https://github.com/pe-ter-hu/KNX-Simulator/tree/feature/m14-virtual-devices) · [Draft PR #17](https://github.com/pe-ter-hu/KNX-Simulator/pull/17) |
| 启动核查 | M13 合并 d9054979a62e757cd40f8a4012ac13c17639f004，归档仅改 11 份文档。main 与既有开发分支起点均为 9e45bde5e4b9a611795943b21383f2fa56acccf2。已对照仓库 AGENTS、架构、长期计划、对标及 M13 验收、差距、支持和阻塞记录 |
| 代码及交接 | [代码 2e220ae3c7b8f43847f3635875b2ba7e7e27b90f](https://github.com/pe-ter-hu/KNX-Simulator/commit/2e220ae3c7b8f43847f3635875b2ba7e7e27b90f)。包含本节的纯文档提交为统一交接，完整 SHA 写入 PR 正文。送审代码与文档分开核对 |
| [M14-01～15](docs/m14/ACCEPTANCE.md) | 12 类设备、对象身份、组地址及 DPT、主动输入、被动写、读响应、过渡、故障、周期上报、有限联动、群组页、独立保存与生命周期。逐项只报本轮自测，行为取值和操作见[模型说明](docs/m14/MODEL.md) |
| [P1-03、P1-04](LONG_TERM_COMPATIBILITY.md) | 来源、工程、虚拟身份、时间、质量、因果和关联独立可查。无捕获和接口确认。按需装配，只读工程投影、独立有界队列、异常停用。22 工程 40 引用无环，原 34 条内部引用无变化。未改核心通信、工程模型、诊断或编程实现 |
| [回归](TEST_REPORT.md) | 两端各 22 工程 Release，0 警告、0 错误。原 1587 + M14 新增 96 = 1683/1683。原 404 行一致，竞争各 8/8。五个原入口无模拟实现。未连接、离线链路及独占无 TX 增量。在线替身各 500 条，发送调用和 TX 均为 0 |
| 实窗 | [Windows 作业 53104244370 / 164443739629](https://github.com/pe-ter-hu/KNX-Simulator/actions/runs/53104244370/job/164443739629) · [截图归档 18387980897](https://github.com/pe-ter-hu/KNX-Simulator/actions/runs/53104244370/artifacts/18387980897)。首个作业控件名缺失，已修正并复跑。M12-S01 就绪等待 1024ms · 最大采样间隔 112ms，原 5 秒断言不变。逐例、摘要和 3 张 M14 截图信息见[证据](docs/m14/EVIDENCE.md) |
| 未完成与风险 | 单配置、模板 DPT、单对象一个组地址、独立线性过渡。高负载下界面响应、长期稳定性、Windows 11 目标机、断电恢复和真实硬件未验。保留 [M13 缺口](docs/m13/BLOCKERS.md)、[支持矩阵](docs/m13/SUPPORT_MATRIX.md)、T01～T03、H01～H12、A01～A08 和 P1-05 原范围 |
| 回退 | 停止并关闭模拟，保全 VirtualDevices 独立目录，必要时读取上次备份。代码回到已验基线 9e45bde，无 .knxwork v3 迁移。不可删除或重写 Programming-Sim 证据，不自动重发 |

### 相对 9e45bde 的全部 37 份文件

- 方案与作业 2 份，`.github/workflows/m2-desktop.yml`、`KNX-Simulator.slnx`。
- 桌面和群组页 9 份，`src/Desktop/Knx.Desktop.csproj`、`src/Desktop/MainWindow.xaml`、`src/Desktop/MainWindow.xaml.cs`、`src/Desktop/MonitorView.xaml`、`src/Desktop/SimulationViewModel.cs`、`src/Desktop/SimulationWindow.xaml`、`src/Desktop/SimulationWindow.xaml.cs`、`src/Desktop/ViewModels/GroupEvents.cs`、`src/Desktop/ViewModels/Knx.ViewModels.csproj`。
- 契约与模拟 8 份，`src/Events/BusinessEvent.cs`、`src/Events/Knx.Events.csproj`、`src/Simulation/Behavior.cs`、`src/Simulation/Configuration.cs`、`src/Simulation/ConfigurationStore.cs`、`src/Simulation/Devices.cs`、`src/Simulation/Knx.Simulation.csproj`、`src/Simulation/Simulator.cs`。
- 测试 8 份，`tests/M14.Tests/ConfigurationCases.cs`、`tests/M14.Tests/IsolationCases.cs`、`tests/M14.Tests/M14.Tests.csproj`、`tests/M14.Tests/OrchestrationCases.cs`、`tests/M14.Tests/Program.cs`、`tests/M2.Windows/Program.cs`、`tests/M2.Windows/SimulationWindowTests.cs`、`tests/M6.Tests/ConfigurationCases.cs`。
- 根目录 7 份，`README.md`、`CHANGELOG.md`、`TEST_REPORT.md`、`PROJECT_STATUS.md`、`COMPATIBILITY.md`、`LONG_TERM_COMPATIBILITY.md`、`ETS5_PARITY.md`。
- 专项 3 份，`docs/m14/ACCEPTANCE.md`、`docs/m14/EVIDENCE.md`、`docs/m14/MODEL.md`。

**唯一下一步**由 00｜项目总控与开发进度（二）独立审查 M14-01～15、P1-03、P1-04 及原核心保护。本次不申请合并或真实设备操作。

## 2027-01-01 · 00 总控（二）归档 M13 离线验收，交接 M14

用户批准当前离线软件范围并授权合并。[PR #16](https://github.com/pe-ter-hu/KNX-Simulator/pull/16) 已合并至 main。原分支 feature/m13-device-programming，主线基线 45956b4，第五轮基线 99c4f7f，代码 2a49192，统一交接 32ba173，合并提交 [d905497](https://github.com/pe-ter-hu/KNX-Simulator/commit/d9054979a62e757cd40f8a4012ac13c17639f004)。本次归档仅更新文档。以下历轮送审状态均作历史记录。

- [M13-01～14](docs/m13/ACCEPTANCE.md) 指定离线场景通过。F01～F06 全部关闭。A01～A08 限离线保护，P1-05 和 PROG-02、PROG-03 仍为部分实现。第五轮修改 21 个文件，生产改动限 ManagementDeadline、ProgrammingQueue、ProjectSession。工程 v3、适配器和真实发送路径不变。
- [主线复核](TEST_REPORT.md)及 [ETS5 核心专项复核](docs/m13/ETS5_GAPS.md)通过，允许纯模拟扩展。无新增阻碍离线开发的 P0。M12-S01 继续观察。七类协议及软件缺口、目标机 T01～T03、H01～H12 继续保留。无核准真实下载组合。回退须停用演练、保全同版输入和完整证据，按验收文档处理。
- 唯一下一步为 **15｜M14 虚拟设备**，以本次归档提交为基线，分支 feature/m14-virtual-devices。首次接入落实 P1-03 和 P1-04，纯模拟真实发送为零。禁止继承编程许可、访问驱动或改写工程，暂不接入 M15 实物联动。07、08 保持在 M23 后执行。

## 2027-01-01 · 14｜M13 第五轮统一交接，申请 00（二）独立正式技术复审

**F04、F06 均为 P0，保持开启。** 00 第四轮有条件认可，F01～F03 保持关闭，F05 按原缺陷范围关闭。本次仅提交离线软件复审。V2.7 仍为规划，M13 未最终验收、未合并。未启动 M14。

| 项目 | 交接依据 |
|---|---|
| 仓库、分支、审查 | [pe-ter-hu/KNX-Simulator](https://github.com/pe-ter-hu/KNX-Simulator) · [feature/m13-device-programming](https://github.com/pe-ter-hu/KNX-Simulator/tree/feature/m13-device-programming) · [原 Draft PR #16](https://github.com/pe-ter-hu/KNX-Simulator/pull/16) |
| 主线与开发起点 | main 45956b476cc0eb125ad640cd1f03fdf067c2513d，第四轮交接及第五轮开发基线 99c4f7f6bee6ceded22ec179a91b739009f9ca8b |
| 第五轮提交 | [最终代码 2a4919296cb29c4a74f7333f8de4e5f1c374e24a](https://github.com/pe-ter-hu/KNX-Simulator/commit/2a4919296cb29c4a74f7333f8de4e5f1c374e24a)。包含本节的纯文档提交为统一交接，完整 SHA 记录于原 PR 正文 |
| F04 | 旧普通时钟缺少末次许可后的可靠读数。缺稳定计数在预览拒绝，不自动换钟，不产生事务。默认系统时钟及受支持时钟沿用预览起点。详见[时钟准入及最后检查](docs/m13/PROTOCOL.md) |
| F06 | 旧交付末次主动取时可撤权或改变材料。现与归档共用有限次回调和最终核验，先验权和时限，再复查绑定文件，最后在会话锁内检查上下文、被动计数或系统时钟及取消，执行一次不覆盖移名。能证明未交付才作未交付处理，无法安全复位则保留未决 |
| 复现与证据 | [39 项共同输入及 M13-01～14 状态](docs/m13/ACCEPTANCE.md)。00 五项均在第四轮复现。新树普通时钟两项预览拒绝，受控时钟三项撤权均无交付。完整、仅参数、仅对象与关联和只读恢复均保留原件、未决与报告保护 |
| 双平台验证 | [测试报告](TEST_REPORT.md)。两端各 19 工程 Release，0 警告、0 错误，1548 + 39 = 1587/1587，365 + 39 行逐项相同。20×20、34 条引用无环、独立核心、9 包及 Test2 通过，M12-F01～F07 保持关闭 |
| Windows | [Windows 正式作业 53070506414 / 164336646881](https://github.com/pe-ter-hu/KNX-Simulator/actions/runs/53070506414/job/164336646881)首次运行通过，[截图归档 18374060294](https://github.com/pe-ter-hu/KNX-Simulator/actions/runs/53070506414/artifacts/18374060294) 共 55 张。M12-S01 就绪等待 953 ms，保留前轮失败与重跑证据，不改变 5 秒断言 |
| 复审重点 | 方案 A [A03、A04、A07](docs/m13/ASSESSMENT.md)。PROG-02 仍限清单，PROG-03 仍限本机事务。真实组合 [0](docs/m13/SUPPORT_MATRIX.md)。[七类协议、厂家与软件缺口](docs/m13/BLOCKERS.md)保留，应用装载、参数编码、表编译、在线独占、独立实物核验与恢复尚未实现 |
| 后续条件 | [T01～T03、H01～H12](docs/m13/HARDWARE.md) 未执行。无本轮架构变更审批需求。真实服务、正式路径、工程模型或依赖变更另审，实物接入与写入另行授权。M13 完成后仍由 00 组织 [ETS5 核心专项复核](docs/m13/ETS5_GAPS.md) |
| 风险与回退 | 可信计数、协作租约和本机会话是前提。未覆盖非协作替换、整体回退、断电和系统移名开始后的撤销。异常时停止演练，保全原输入、整个 Programming-Sim 与导出文件。运行回退至 main 45956b4，禁止用前四轮续办、删除未决或自动重发 |

### 相对 99c4f7f 的全部修改文件

- 应用层 3 份，含 `src/Application/ManagementDeadline.cs`、`src/Application/ProgrammingQueue.cs`、`src/Application/ProjectSession.cs`。
- 验证 4 份，含 `tests/M2.Windows/ProgrammingWindowTests.cs`、`tests/M6.Tests/Program.cs`、`tests/M6.Tests/ProgrammingBoundaryCases.cs`、新增 `tests/M6.Tests/ProgrammingCommitCases.cs`。
- 根目录 7 份，含 `PROJECT_STATUS.md`、`TEST_REPORT.md`、`CHANGELOG.md`、`README.md`、`COMPATIBILITY.md`、`LONG_TERM_COMPATIBILITY.md`、`ETS5_PARITY.md`。
- 专项 7 份，含 `docs/m13/ACCEPTANCE.md`、`docs/m13/ASSESSMENT.md`、`docs/m13/PROTOCOL.md`、`docs/m13/SUPPORT_MATRIX.md`、`docs/m13/BLOCKERS.md`、`docs/m13/HARDWARE.md`、`docs/m13/ETS5_GAPS.md`。

**唯一下一步**由 00｜项目总控与开发进度（二）独立复审 F04、F06 及其相邻保护。

## 2026-12-31 · 14｜M13 第四轮统一交接，申请 00（二）独立正式技术复审

**M13 开发中。** 00 按原范围关闭 F01、F02 及工程、会话变化的 F03。本轮 F04（P0）、F05（P1）待复审，未自行关闭。V2.7 属于规划。未获验收、合并、发布、实物操作或 M14 启动许可。

| 项目 | 本轮交接 |
|---|---|
| 仓库与分支 | [pe-ter-hu/KNX-Simulator](https://github.com/pe-ter-hu/KNX-Simulator) · [feature/m13-device-programming](https://github.com/pe-ter-hu/KNX-Simulator/tree/feature/m13-device-programming) · [原 Draft PR #16](https://github.com/pe-ter-hu/KNX-Simulator/pull/16)，保留历次审查 |
| 基线 | main 45956b476cc0eb125ad640cd1f03fdf067c2513d，第三轮统一交接及第四轮起点 a1844e476161303033edd306741cae0b51a2f7d2 |
| 提交 | [最终代码 e3ce71d92a050e7bd78be94f21dcf6755f248afb](https://github.com/pe-ter-hu/KNX-Simulator/commit/e3ce71d92a050e7bd78be94f21dcf6755f248afb)。包含本节的纯文档提交为统一交接，完整 SHA 见原 PR 正文 |
| 影响 | Application 中 ManagementDeadline、ProgrammingQueue、ProjectSession 三个文件。M6.Tests 三个文件含时钟夹具、入口、新增用例，M2.Windows 一份实窗测试。另更新根目录及 docs/m13 各七份文档。无新增工程、驱动、正式工程格式或核心依赖变化 |
| F04 | 第三轮末次许可调用可能越过主动采样。补许可后采样、采样后验权和可调计数的被动复核。默认系统时钟仍在锁内核验，60 秒不续期。同输入 2/8 → 8/8。详见[时序和约束](docs/m13/PROTOCOL.md) |
| F05 | 原归档后跟踪错误进入交付失败处理。现在以不覆盖移名成功为界，保留已结案结果，附加异常单列警告。同输入 2/4 → 4/4。[逐例结果](docs/m13/ACCEPTANCE.md)列出返回状态、未决、归档、重开及导出情况 |
| 回归 | [测试记录](TEST_REPORT.md)。两端各 19 工程零警告零错误，1518 + 30 = 1548/1548。保留原 335 行，另核 30 行。完整与只读各实等 60.5 秒，均保留未决。34 引用无环、独立核心、20×20、9 包和 Test2 通过 |
| Windows | [正式作业 52969831558 / 164006127073](https://github.com/pe-ter-hu/KNX-Simulator/actions/runs/52969831558/job/164006127073)，[截图归档 18332610671](https://github.com/pe-ter-hu/KNX-Simulator/actions/runs/52969831558/artifacts/18332610671)，含许可到期及成功警告导出。首个作业失败记录见测试报告。M12-S01 保留观察，原 5 秒断言未改 |
| 软件范围 | [M13-01～14](docs/m13/ACCEPTANCE.md)中 01～04、08、13 限离线，05～07 仅清单演练，09～12、14 提交本轮复审。PROG-02、PROG-03 与 [P1-05 A01～A08](docs/m13/ASSESSMENT.md)均部分实现。M12-F01～F07 保持关闭 |
| 阻塞 | [真实组合 0](docs/m13/SUPPORT_MATRIX.md)。[七类协议和厂家资料](docs/m13/BLOCKERS.md)仍缺。真实身份与独占、应用装载、参数编码、设备表编译、在线下载、独立实物核验和恢复均待补依据和软件。另列 [T01～T03、H01～H12](docs/m13/HARDWARE.md)现场责任 |
| 限制与回退 | 可在末次复核中跳变的自定义时钟须提供稳定计数。附加报告写不出时需在关闭前另存。非协作替换、掉电、整套回退或已开始的系统移名不受撤销保护。异常时停用演练并保全原输入、Programming-Sim 目录和导出文件。回退 main 45956b4，禁止用前三轮续办 |
| 决策与下一步 | 本轮无需核心架构审批，未来实物与正式通信路径变更须另审。唯一接收方为 00｜项目总控与开发进度（二）。请复核 F04、F05 及 A03、A04、A07。M13 完成后由 00 组织 [ETS5 核心差距专项复核](docs/m13/ETS5_GAPS.md) |

## 2026-12-31 · 14｜M13 第三轮统一交接，申请 00（二）独立正式技术复审

**F03 已定向修订，仍由 00 独立复审裁定。** 00 已按原缺陷范围关闭 M13-F01、F02。M12-F01～F07 保持关闭。M13 未最终验收，未计入 main。V2.7 属于规划。

| 项目 | 本轮交接 |
|---|---|
| 仓库与分支 | [pe-ter-hu/KNX-Simulator](https://github.com/pe-ter-hu/KNX-Simulator) · [feature/m13-device-programming](https://github.com/pe-ter-hu/KNX-Simulator/tree/feature/m13-device-programming) · [原 Draft PR #16](https://github.com/pe-ter-hu/KNX-Simulator/pull/16)，保留两轮复审历史 |
| 基线 | main 45956b476cc0eb125ad640cd1f03fdf067c2513d，第二轮交接及第三轮起点 57e0389243ff8ffd339f3fc187e608b9807db071 |
| 交付 | [最终代码 7d4bae2e013a036fb62c6d1d51b4d0becdf5b7c3](https://github.com/pe-ter-hu/KNX-Simulator/commit/7d4bae2e013a036fb62c6d1d51b4d0becdf5b7c3)。包含本节的后续纯文档提交为统一交接，完整 SHA 见 PR 正文 |
| 影响 | Application 八个文件涉及工程编辑、会话、离线工作区、计划、队列、日志与期限。另改三份测试代码和十四份文档。沿用 .knxwork v3、M12 管理事务与演练 v2。没有新增工程、依赖或发送通道 |
| F03 | [根因和 A01～A08](docs/m13/ASSESSMENT.md)。原末段检查漏掉工程变化和最后时钟内的会话变化。工程及工作区先登记变更，再在原会话锁内对原授权与[最终移名](docs/m13/PROTOCOL.md)排序。变更先行则保留未决和观察，禁止自动重放。归档先行则允许后续编辑 |
| 自测 | [完整回归](TEST_REPORT.md)及[逐例记录](docs/m13/ACCEPTANCE.md)。同输入 10/20 → 20/20。两端各保留 1469 组，新增 49 组，共 1518/1518。Release 各 19 工程零警告零错误。19 工程、34 引用无环，独立核心通过 |
| Windows | [作业 52885113540 / 163723171086](https://github.com/pe-ter-hu/KNX-Simulator/actions/runs/52885113540/job/163723171086)，含归档时重开和恢复取消，[实窗 51 张](https://github.com/pe-ter-hu/KNX-Simulator/actions/runs/52885113540/artifacts/18296741668)。M12-S01 保留原 5 秒断言，继续观察 |
| M13-01～14 | [逐项状态](docs/m13/ACCEPTANCE.md)。01～04 限工程、固定产品与替身预检，05～07 限清单，08～12 限离线预览、队列、报告和恢复核验，13～14 为矩阵、隔离及差距工作稿。补齐取消提示和未决导出验证。未识别出本轮还有可脱离正式依据单独放行的下载功能 |
| ETS5 | PROG-02、PROG-03 和 P1-05 均部分实现。真实组合 [0](docs/m13/SUPPORT_MATRIX.md)。稳定身份、应用装载、参数编码、对象与关联表编译、在线交付、独立设备核验及恢复缺软件和[规范、厂家依据](docs/m13/BLOCKERS.md)。七类缺口仍在。仅现场补证见 [T01～T03 和 M12 H01～H12](docs/m13/HARDWARE.md) |
| 风险与回退 | 仅保证协作会话内的排序。文件系统阻塞、不可中断的移名、非协作外部修改、掉电和全目录回退均有限制。异常时停用演练并保全原目录、工程和产品输入，退回 45956b4。禁止用前两轮旧程序续办 |
| 审批与下一步 | 本轮无新增架构审批。真实操作、正式通信契约及核心架构变更仍需另审。唯一接收方为 00｜项目总控与开发进度（二）。请复核 F03、A03、A04、A07 和原保护。M13 完成后由 00 组织 [ETS5 核心专项复核](docs/m13/ETS5_GAPS.md)。未授权合并或 M14 |

## 2026-12-31 · 14｜M13 第二轮统一交接，申请 00（二）独立正式技术复审

**M13 开发中。两项 P0 已定向修订，均待 00 复审。** V2.7 仍为规划。M13 未计入 main，未最终验收、未合并、未发布。

| 项目 | 本轮交接 |
|---|---|
| 仓库与分支 | [pe-ter-hu/KNX-Simulator](https://github.com/pe-ter-hu/KNX-Simulator) · [feature/m13-device-programming](https://github.com/pe-ter-hu/KNX-Simulator/tree/feature/m13-device-programming) · [原 Draft PR #16](https://github.com/pe-ter-hu/KNX-Simulator/pull/16)，原审查记录保留 |
| 主线与起点 | main 验收基线 [45956b476cc0eb125ad640cd1f03fdf067c2513d](https://github.com/pe-ter-hu/KNX-Simulator/commit/45956b476cc0eb125ad640cd1f03fdf067c2513d)，第二轮开发基线 [f954ccc5d6db15cafebb2f27794922a5a0ebc431](https://github.com/pe-ter-hu/KNX-Simulator/commit/f954ccc5d6db15cafebb2f27794922a5a0ebc431) |
| 代码与交接 | 最终代码 [a5b9f79685403d698c9c4e3a2a03b1d10d2e538b](https://github.com/pe-ter-hu/KNX-Simulator/commit/a5b9f79685403d698c9c4e3a2a03b1d10d2e538b)。包含本节的文档提交为统一交接，完整 SHA 见原 PR 正文 |
| F01 | 旧实现只检查现存文件。v2 以意图内链头和独立阶段记录交叉核验，绑定任务、会话、尝试、原件和历史。旧版保留隔离。只读核对不发布 |
| F02 | 旧实现外部许可回调晚于部分校验。现先完成回调，再持有材料读句柄复核，验证实际暂移的前态，不覆盖移名生效。失败按可否证明交付处理，参见[边界](docs/m13/PROTOCOL.md) |
| 实际影响 | [本轮代码差异](https://github.com/pe-ter-hu/KNX-Simulator/compare/f954ccc5d6db15cafebb2f27794922a5a0ebc431...a5b9f79685403d698c9c4e3a2a03b1d10d2e538b)含 5 个 Application 文件、1 个编程视图模型和 3 个测试文件。新增预检拒绝展示和导出。根目录、docs/m13 各 7 份文档。无新增工程或依赖，无正式工程格式和驱动改动 |
| M13-01～14 | [逐项状态和 60 例证据](docs/m13/ACCEPTANCE.md)。01～04 限手工工程与固定版本。05～07 为清单演练，真实下载受阻。08～12 为离线预览、队列、报告、证据及只读保护。13～14 为矩阵、隔离和差距工作稿 |
| 回归 | [Linux、Windows 各 1469/1469](TEST_REPORT.md)，Release 各 19 工程零警告零错误。保留 1409，新增 60。00 原 16 例从 5 例符合到 16 例符合，完整同输入 36 例从 13 例到 36 例。核心独立、34 引用无环、公开包 9/9、Test2 18/18 和 7/7 |
| Windows | [作业 52833412924 / 163548598309](https://github.com/pe-ter-hu/KNX-Simulator/actions/runs/52833412924/job/163548598309) · [49 张实窗截图](https://github.com/pe-ter-hu/KNX-Simulator/actions/runs/52833412924/artifacts/18276065354)，M13 7 张。M12-S01 保留观察，5 秒断言未调整 |
| 架构与差距 | [P1-05 方案 A 逐项复核](docs/m13/ASSESSMENT.md)，重点 A03、04、06、07。PROG-02、03 部分实现。[支持矩阵](docs/m13/SUPPORT_MATRIX.md)真实组合 0。M12-F01～F07 保持原状态 |
| 未完成 | [七类缺口与厂家资料](docs/m13/BLOCKERS.md)。真实身份、装载、编码、表编译、在线交付和设备恢复需补软件与依据。仅待现场验证的事项见 [T01～T03](docs/m13/HARDWARE.md) |
| 决策与回退 | 本轮无新增架构审批。真实接口、管理写入及核心改动仍需另审。跨机、掉电、非协作写入及整套材料一致回退无保证。停用队列并保全原目录和输入。可退至 main 45956b4，勿用第一轮程序续办 |
| 下一步 | 唯一接收方为 00｜项目总控与开发进度（二）。请按原 PR 审查条件复核两个 P0 和既有保护。M13 完成后再由 00 组织 [ETS5 核心差距专项复核](docs/m13/ETS5_GAPS.md)。不启动 M14 |

## 2026-12-30 · 14｜M13 第一轮统一交接，申请 00（二）独立正式技术审查

**开发中，V2.7 规划。** 主线验收范围仍为 M1～M6、M8～M12 各自限定的软件阶段。M13 仅在开发分支自测，未获阶段验收、合并或真实操作授权。

| 项目 | 交接内容 |
|---|---|
| 仓库、分支与 PR | [pe-ter-hu/KNX-Simulator](https://github.com/pe-ter-hu/KNX-Simulator) · [feature/m13-device-programming](https://github.com/pe-ter-hu/KNX-Simulator/tree/feature/m13-device-programming) · [Draft PR #16](https://github.com/pe-ter-hu/KNX-Simulator/pull/16)，目标 main |
| 基线与提交 | M12 合并 e89e6091d7c4225f133feda7442d0a1df3414f80，验收归档及开发基线 [45956b476cc0eb125ad640cd1f03fdf067c2513d](https://github.com/pe-ter-hu/KNX-Simulator/commit/45956b476cc0eb125ad640cd1f03fdf067c2513d)。最终代码 [e96fac3ff5556877db334bd1d8d6414c7ac2d555](https://github.com/pe-ter-hu/KNX-Simulator/commit/e96fac3ff5556877db334bd1d8d6414c7ac2d555)。含本节的文档提交为统一交接，完整 SHA 见 PR 正文 |
| 范围 | [M13-01～14 逐项状态](docs/m13/ACCEPTANCE.md)。01～04 限手工工程、固定引用、同版原包和唯一替身。05～07 仅清单演练，真实下载受阻。08～12 限离线范围、队列、执行、证据和恢复。13～14 提交矩阵和保护评估，专项复核尚未进行 |
| 实际修改 | [12 份程序与 5 份测试文件](https://github.com/pe-ter-hu/KNX-Simulator/compare/45956b476cc0eb125ad640cd1f03fdf067c2513d...e96fac3ff5556877db334bd1d8d6414c7ac2d555)。Application 复用管理许可、日志和会话，增加计划、队列、证据核查，读取已有工程摘要。Desktop 和 ViewModels 新增设备编程入口、授权及工作区。M2.Windows 和 M6.Tests 扩充实窗、自动化、样本复现。另有根目录和 docs/m13 各 7 份文档 |
| 编译、回归与实窗 | [测试报告](TEST_REPORT.md)。两平台各 19 工程 Release、0 警告、0 错误，原 1329 加新增 80，共 1409/1409。[Windows 作业 52752280630 / 163271967115](https://github.com/pe-ter-hu/KNX-Simulator/actions/runs/52752280630/job/163271967115) · [47 张 WPF 图](https://github.com/pe-ter-hu/KNX-Simulator/actions/runs/52752280630/artifacts/18241457261)。M12-S01 首次超时，原码重跑通过，保留观察 |
| 对标、方案与核心 | [PROG-02、PROG-03](ETS5_PARITY.md) 和 [P1-05 方案 A](docs/m13/ASSESSMENT.md) 部分实现。保持 .knxwork v3、19 工程及 34 条引用。无新增工程、适配器路径或反向依赖 |
| 兼容与缺口 | [支持矩阵](docs/m13/SUPPORT_MATRIX.md)核准实物组合 0。公开包逐份拒绝，本机合成包演练可复现。[七类协议缺口和厂家资料](docs/m13/BLOCKERS.md)阻塞在线目标确认、程序装载、字段和设备表编译、真实下载、独立核验及设备恢复 |
| 仅待实测与审批 | [目标机及硬件清单](docs/m13/HARDWARE.md)。Windows 11、异常退出及独立物理禁发观察待验。M12 H01～H12 原决定不变。本轮无需新增用户决策。真实接口、服务、隔离环境、恢复写和重大架构变化须另行审查批准 |
| 风险和回退 | 替身状态不能证明现场成功。交付后异常保留未知，证据损毁时停止并人工调查，不重发。停止演练，保全整个 Programming-Sim、固定库、原包和工程，退回 45956b4 软件，无工程迁移。软件回退不能恢复实物 |
| 唯一下一步 | 请 00｜项目总控与开发进度（二）以本提交及实际证据独立审查。保留 Draft，不合并。本轮[核心差距工作稿](docs/m13/ETS5_GAPS.md)待阶段完成时更新，00 组织专项对标复核后方可进入 M14 |

## 2026-12-30 · 00（二）｜M12 主线复核通过，软件阶段结束

原 main `fb49a2994d401de990fc8669f6486f764286c9f2`，分支 `feature/m12-device-diagnostics-addressing`，第八轮最终代码 `f0c6e02ffeeddcc1b0e5261564b650a644958f82`，统一交接 `922be4ce7f4a920d9bfd44d940946abab2263af8`。经用户授权，[PR #15](https://github.com/pe-ter-hu/KNX-Simulator/pull/15) 合并至 [main e89e609](https://github.com/pe-ter-hu/KNX-Simulator/commit/e89e6091d7c4225f133feda7442d0a1df3414f80)。合并树与交接树一致。

用户批准 M12-01～M12-12 当前软件范围验收，F01～F07 全部关闭。P1-05 方案 A 和 A01～A08 当前保护范围认可。DIA-04、PROG-01、P1-05 部分实现。七类协议和软件缺口继续登记，S01 保留观察，Windows 11 和 H01～H12 均待验证，按专项决定后移至 M23 后由 07 组织。 [验收与限制](docs/m12/ACCEPTANCE.md) · [主线复核](TEST_REPORT.md) · [未完成服务](docs/m12/BLOCKERS.md)。V2.6 未发布。

**下一步唯一入口为 14｜M13 设备编程。** 00 交接本次归档提交作为开发基线。可启动 PROG-02、PROG-03 的离线预检、只读支持矩阵和隔离事务演练。尚无已核准的实物下载组合。M13 正式设备下载受阻，须补齐逐服务依据及许可、稳定身份、型号及应用版本、传输确认、独立回读与恢复条件，并另获实物授权。不得用模拟、网关确认或被动观察代替目标核验。未授权改架构、写设备或编程。M13 后由 00 做 ETS5 核心复核，后续按 DEVELOPMENT_PLAN 执行。以下为历史记录。

## 2026-12-30 · 13｜M12 第八轮定向修订完成，待 00（二）独立正式技术复审

[原草稿 PR #15](https://github.com/pe-ter-hu/KNX-Simulator/pull/15) · `feature/m12-device-diagnostics-addressing` · main `fb49a2994d401de990fc8669f6486f764286c9f2` · 第七轮交接 `4b7b8064a5362f55718fef1bd7b12d363d4d63fd` · [最终代码 f0c6e02ffeeddcc1b0e5261564b650a644958f82](https://github.com/pe-ter-hu/KNX-Simulator/commit/f0c6e02ffeeddcc1b0e5261564b650a644958f82)。未合并，main 仍以 M11 为验收基线。

- 00 第七轮有条件认可。F01～F04、F05 原同键冲突和 F06 计数冲突保持关闭。本次针对 P0 F07，按元素持续核对 PID 71 反证、控制被动窗口收尾和最终版本发布。4 个应用层文件、1 个 WPF 界面文件及 4 个测试文件变动。[统一交接及回退](docs/m12/ACCEPTANCE.md)列出 13 份交接文档及实际影响。
- [同一输入](docs/m12/COMPARISON.md)从 12/48 到 48/48。Debian 13 和 [Windows Server 2025](https://github.com/pe-ter-hu/KNX-Simulator/actions/runs/52708134128/job/163123462188) 各 19 工程 Release 零警告、零错误，各 1329/1329。Windows 实窗导出和重开通过，[测试报告](TEST_REPORT.md)分列实窗、模拟及核心验证。S01 保留观察。
- DIA-04、PROG-01 和 P1-05 部分实现。七类正式服务仍有[规范和软件缺口](docs/m12/BLOCKERS.md)。Windows 11 和 H01～H12 按决定后移，未执行实物操作。未启动 M13。
- 唯一下一步由 00｜项目总控与开发进度（二）独立复核 F07、A04 及其他保护、M12-01～12 和 M13 依赖。冲突不得继续领取，结果与导出无成功版本，证据须可追溯。未最终验收或授权合并。

## 2026-12-30 · 13｜M12 第七轮待 00 独立复审

[草稿 PR #15](https://github.com/pe-ter-hu/KNX-Simulator/pull/15) · feature/m12-device-diagnostics-addressing · main fb49a2994d401de990fc8669f6486f764286c9f2 · 第六轮交接 9910cb6c5fa90a9fa252114460033874cc93f124 · 第七轮代码 79eab4c289c694d1cf2c7e3060956bc2bc39c12b。统一交接提交见原 PR 正文。

F01～F04 保持关闭。F05 跨步骤冲突、F06 对象表计数以及地址占用反证已修订，待 00 裁定。17 份源码与测试、13 份文档。Debian 13 与 Windows Server 2025 各 19 工程零警告零错误，各 1281/1281。M12-S01 继续观察。详见[统一交接](docs/m12/ACCEPTANCE.md)、[测试报告](TEST_REPORT.md)及[七类服务差距](docs/m12/BLOCKERS.md)。

DIA-04、PROG-01 部分实现。P1-05 保留方案 A 的保护，尚未完成真实管理服务。未申请最终验收、合并或启动 M13。实物验证按 00 专项安排留至 M23 后 07，须另行授权。

## 2026-12-30 · 13｜M12 第六轮独立技术审查与阻塞裁定申请

[原草稿 PR #15](https://github.com/pe-ter-hu/KNX-Simulator/pull/15) · feature/m12-device-diagnostics-addressing · main fb49a2994d401de990fc8669f6486f764286c9f2 · 第五轮交接 461da9445e8776a16a96780c38894e23cbca6e30 · 第六轮代码 f3d8524a5e56b2e1639b52344e53b29ff08623da。统一交接 SHA 见 PR 正文。

00 第五轮定向复审已通过，F01～F04 关闭。新增会话只读观察、隔离字节回环、PID 71 发现与 M12-S01 时序记录。变更 22 份源码与测试、12 份文档，Routing 文件和持久化格式不变。双平台各 19 工程、0 警告、0 错误、1085/1085。Windows 实窗通过。

[DIA-04、PROG-01 和 P1-05 的已实现部分](docs/m12/ACCEPTANCE.md)交 00 复核。[七类真实服务缺口](docs/m12/BLOCKERS.md)需先补证及开发，未开放真实主动管理。可停用回环并保留未决证据回退至第五轮。未批准验收或合并，不进入 M13、M7 或 08。

## 2026-12-30 · 13｜M12 第五轮独立正式技术复审申请

[原 PR #15](https://github.com/pe-ter-hu/KNX-Simulator/pull/15) · feature/m12-device-diagnostics-addressing · main fb49a2994d401de990fc8669f6486f764286c9f2 · 起点 b194701cd9a949c1f2a3324f3b0993d68135e568 · 最终代码 3bca58eed9ce6f0aa6c51b392511555aa3fd03a3。统一交接 SHA 见 PR 正文。

F03 修订接收序号跨阶段接续及回绕。F04 修订非目标设备关系和恢复证据。第四轮同例分别 13/30、14/42，本轮 30/30、42/42。两端各 19 工程 Release，0 警告、0 错误，各 1008/1008。原 M3-F02 实窗首次超时，同提交重跑通过，详见[测试记录](TEST_REPORT.md)。F01、F02 保持关闭。F03、F04 由 00 复审裁定。真实服务未启用，未合并、未最终验收，未启动后续模块。

## 2026-12-29 · M12 通用管理报文，申请 00 第四轮独立正式技术复审

[原 PR #15](https://github.com/pe-ter-hu/KNX-Simulator/pull/15) · feature/m12-device-diagnostics-addressing · main fb49a2994d401de990fc8669f6486f764286c9f2 · 本轮起点 5264cc4346f359bdffd5bbc835612c5d5340fc4e · 最终代码 8209aa75e25e7a872eb26bd2ab165b07da5ed8ce。统一交接提交见 PR 正文。

F01、F02 已由 00 关闭。A01～A08 上轮软件及模拟范围已认可。新增通用管理报文子集、接口封装、编号连接、离线工程核验和封闭样本地址事务。双平台各 19 工程零警告零错误，各 936/936，Windows WPF 实窗通过。DIA-04、PROG-01、P1-05 均有剩余差距。实物实时管理未实现且保持禁用。M23 后 M7 执行另行授权的实物清单。未验收、未合并，未启动后续模块。以下保留历次记录。

## 2026-12-29 · M12-F02 已修订，待 00 第三轮独立技术复审

[PR #15](https://github.com/pe-ter-hu/KNX-Simulator/pull/15) · feature/m12-device-diagnostics-addressing · 开发基线 b4f09835904c416211e703bd7d0e260066608961 · 最终代码 3bb98f2190e1b42d248358d2d512310e9a413dc7。交接完整 SHA 见 PR 正文。main 仍为 fb49a2994d401de990fc8669f6486f764286c9f2。

按 00 第二轮复审结论，M12-F01 已关闭。M12-F02 将首条应答决定结果改为逐请求收齐、一致性核对和跨步骤冲突保护。交付前拒绝，交付后保留未决，完全重复不增加写入。Debian 和 Windows 各 19 工程 Release 零警告零错误，原 728 加新增 49，各 777/777，Windows WPF 实窗通过。请 00 根据[对照与交接](docs/m12/ACCEPTANCE.md)和[测试报告](TEST_REPORT.md)独立复核。真实管理能力未开放，未合并、未最终验收，未启动 M13。以下为历次记录。

## 2026-12-29 · 13｜M12 第二轮独立正式技术复审申请

[草稿 PR #15](https://github.com/pe-ter-hu/KNX-Simulator/pull/15) · feature/m12-device-diagnostics-addressing · main 基线 fb49a2994d401de990fc8669f6486f764286c9f2。第一轮交接 aa0807ad02296aa8e20a5b2776777ce94135f3e4 后，00 在 ded268096dba7d27962c2d88c0bba0100f666b11 记录用户对 P1-05 方案 A 的批准。本轮最终代码 7824a2b160237caa7a6dd9671098a73ffb3abb8f。交接提交见 PR 正文。未合并，main 仍为 M11。

同例跨时限模拟写入从 1 次降至 0 次。B 保留独立演练。A 在现有通信路径加入逐服务能力、管理许可、应答关联、事务互斥、意图和恢复保护。工程改址单独手工预览确认。详见[逐项范围与回退](docs/m12/ACCEPTANCE.md)、[测试证据](TEST_REPORT.md)、[P1-05 评估及审批](docs/m12/ASSESSMENT.md)。

请 00 独立裁定 M12-F01 与 P1-05。DIA-04、PROG-01 仍有限制，实物管理禁用。逐接口协议、厂家及隔离实物验证待 00 在 M12 另行组织。未批准合并或最终验收，未启动 M13、M7 或 08。

## 2026-12-29 · M11 软件阶段正式结束

00 验收记录 487d4ad，PR #14 合并至 [main ac6623a](https://github.com/pe-ter-hu/KNX-Simulator/commit/ac6623a67d1c88b10f3c9997344d6b72b267c7ef)，与验收树文件差异为零。Debian 独立构建及 [Windows 主线作业](https://github.com/pe-ter-hu/KNX-Simulator/actions/runs/52412204951/job/162126781962) 均通过。Release 19 工程零警告零错误，双平台各 641/641，WPF 同窗验证通过。模拟输入与解析各 1000，发送、异常、丢弃均为零。Debian 另核公开产品 9/9、Test2 节点 18/18、来源关系 7/7，静态保留 1/7。

下一阶段由 13｜M12 设备诊断与地址负责 DIA-04、PROG-01，先核查 P1-05。未授权实物操作，不提前启动 M13、M7 或 08。M11 限制保留，未发布。
## 2026-12-29 · 00 独立复审及用户最终验收

[PR #14](https://github.com/pe-ter-hu/KNX-Simulator/pull/14) 基线 c6f3a3b，代码 a662ada，交接 4ef08cd。用户批准 M11-01～16 软件阶段验收和合并。M11-F01（含 A、B 和过期撤销）关闭。认可方案 A、A01～06、工程 v3、DEV-01/02 部分支持、DEV-03 版本保护及 P1-01/02/06/08 阶段成果。保留原兼容限制、ETS5 差距和待验证事项。

00 独立 Release 19 工程零警告零错误，641/641。相同专项 11/23 → 23/23，补测两份升级前撤销预览均被拒绝。Windows 复核作业 52410426052 及实窗证据。主线复核已通过。以下保留历次交接时状态。

更新时间：2026-12-29

## 2026-12-29 · 12 → 00｜M11 第二轮独立正式技术复审申请

- [PR #14](https://github.com/pe-ter-hu/KNX-Simulator/pull/14) 继续使用 `feature/m11-parameters-objects`。main 基线 `c6f3a3b40230350d1c653ac3b602db64391072bb`，第一轮交接 `143145ab76fae085aede2123cc400533b6883940`。00 第一轮有条件认可，M11-F01 修订代码 [a662adab54ebadcf0119d570ddd77d55532dec09](https://github.com/pe-ter-hu/KNX-Simulator/commit/a662adab54ebadcf0119d570ddd77d55532dec09)，待独立复审。
- 业务改动仅涉及 [ProjectEditor](src/Application/ProjectEditor.cs) 和 [ProjectImport](src/Application/ProjectImport.cs)，统一工程接管并拦截升级前遗留的撤销预览。测试增量为 M6.Tests 的 FormatCases、Program 和 M2.Windows 的 ParameterWindowTests。工程及产品格式、通信路径、依赖方向和审批文件不变。
- Debian 对照 11/23 → 23/23。双平台各 19 工程 Release 零警告零错误、641/641。[Windows 作业](https://github.com/pe-ter-hu/KNX-Simulator/actions/runs/52410426052/job/162120835164)含同窗导入、改名、另存、升级取消和确认。[回归证据](TEST_REPORT.md)及[复审清单、限制和回退](docs/m11/ACCEPTANCE.md)。
- 下一步由 00 独立复核 F01-A、B、过期撤销和 A01～A06。未合并、未最终验收。未启动 M12、M7 或 08。

## 2026-12-29 · 12 → 00｜M11 第一轮独立正式技术审查申请

- 分支 `feature/m11-parameters-objects`，基线 `c6f3a3b40230350d1c653ac3b602db64391072bb`。评估 70d61a1，[00 批准方案 A](docs/m11/ASSESSMENT.md) 0d1e589。首版 f21a6a9，[最终代码 424a42d4f516354778dbbc5bde920626eccc9ace](https://github.com/pe-ter-hu/KNX-Simulator/commit/424a42d4f516354778dbbc5bde920626eccc9ace)。统一交接提交和 PR 编号见此分支 PR 正文。未合并、未验收、未发布。
- [M11-01～16 逐项记录](docs/m11/ACCEPTANCE.md)。Projects 增加原包核验、参数解析、条件布局、实例记录、v3 存储和存档保护。Application 增加实例草稿、差异、确认、撤销和来源同步。Desktop/ViewModels 与 WPF 增加参数窗口、组址关联、清除与升级确认。M6.Tests 和 M2.Windows 增加自动化及实窗验证。代码与测试共 26 个文件，无工程依赖变化。
- [双平台证据](TEST_REPORT.md)各 618/618，9 个公开包按预期处理，Windows 实窗通过。DEV-01、DEV-02 部分支持，DEV-03 拒绝未证实迁移。待补同版 ETS5、发送角色、真实硬件、多厂家和复杂动态结构。回退需封存配套数据并使用升级前副本。
- 下一步仅由 00 独立审查。重点复核 A01～A06、旧凭据、错误继承、动态关联隔离、缺包和换版拒绝。后续阶段未启动。

## 2026-12-28 · 00｜M10 软件阶段最终验收通过

用户批准 M10-01～M10-14 软件阶段最终验收，M10-F01（含 A、B 及退役清单故障）、F02、F03 全部关闭。认可 PRD-02 部分支持、DEV-03 静态预检及 P1-01、P1-02、P1-08 当前阶段成果，授权合并 [PR #13](https://github.com/pe-ter-hu/KNX-Simulator/pull/13)。最终代码 999fe7004d1d08eef5029cdd3f7c7b3b502f05c7，统一交接 e22adc60f017142074035290913c6225861fd720。00 独立复核 Debian Release 19 工程零警告零错误，574/574 通过，Windows Server 2025 同提交作业及实窗证据核对通过。退役专项同例由 9/20 提升至 20/20。保留[限制和恢复要求](docs/m10/ACCEPTANCE.md)。合并及主线复核结果见原 PR，复核通过后交接 12｜M11 参数与通信对象。下文为历史记录。

## 2026-12-28 · 11 → 00 申请 M10 第四轮独立正式技术复审

[PR #13](https://github.com/pe-ter-hu/KNX-Simulator/pull/13) · `feature/m10-product-database` · main 基线 `21c299005f5fa55124ecaeb6f54246bd9465b9da`。第三轮代码 `2eb57804860a0d71670d54c9ade6a5314e11bddf`、交接 `4888ecfc1a9e1650efe248653322fd3201adb4ad`。第四轮代码 `999fe7004d1d08eef5029cdd3f7c7b3b502f05c7`，本节所在纯文档提交为统一交接，完整 SHA 见 PR 正文。

- 00 已确认原备注及撤销污染修复有效，已关闭 F01-B、F02、F03。本轮仅复审 [F01-A 退役写入故障](docs/m10/ACCEPTANCE.md)，申请确认 F01 整体关闭条件及软件阶段最终验收。分支待验证，未合并、未发布。
- Application 的 ProjectEditor、ProjectOrigins、ProjectImport 保护 ID 和来源历史。Projects/Products 的 ManualDeviceEvidence、ProductLibrary 校验本版清单与引用。Desktop/ViewModels 的 EngineeringViewModel、EngineeringImport 提供提示。M6.Tests 的 Program、RetirementCases 和 M2.Windows 的 EngineeringWindowTests 增加验证。7 个业务文件、3 个测试文件及 8 份文档。无依赖、工程 v2 或产品库格式改动。
- [双平台回归](TEST_REPORT.md)各 574/574，旧版同例 9/20，新版 20/20。旧试用凭据和记录不全时限制身份认定。回退时保留整套配套数据，停用分支返回主线。未启动 M11、M7 或 08。

## 2026-12-28 · 11 → 00 申请 M10 第三轮独立正式技术复审

[PR #13](https://github.com/pe-ter-hu/KNX-Simulator/pull/13) · `feature/m10-product-database` · main 基线 `21c299005f5fa55124ecaeb6f54246bd9465b9da`。第二轮代码 `86b988584d5f708ca0360d5146353da94873f29c`、交接 `5553404ee3af3cd7f734dc5691dcdd5324174679`。第三轮代码 `2eb57804860a0d71670d54c9ade6a5314e11bddf`，本节所在纯文档提交即统一交接，完整 SHA 见 PR 正文。

- 00 已关闭 M10-F02、F03，F01 原始问题修复有效。仅申请复审 [F01-A、F01-B](docs/m10/ACCEPTANCE.md) 及确认软件阶段最终验收条件。状态为待验证，未验收、未合并。V2.4 未发布。
- Application 的 ProjectEditor、ProjectOrigins、ProjectImport 同步来源历史和保存结果。Projects/Products 的 ManualDeviceEvidence、ProductLibrary 检查对应快照。M6.Tests 的 OriginHistory、Program 和 M2.Windows 的 EngineeringWindowTests 增加验证。共 5 个业务文件、3 个测试文件及 8 份文档。无生产工程引用或通信变更。
- [双平台回归](TEST_REPORT.md)各 554/554。旧版对照 8/19，新版 19/19。旧本机凭据不能排除撤销污染，限制无证据设备新增绑定和换绑。回退需隔离保存整套工程与本机数据，可停用分支返回主线。M11、M7、08 未启动。

## 2026-12-28 · 11 → 00 申请 M10 第二轮独立正式技术复审

[PR #13](https://github.com/pe-ter-hu/KNX-Simulator/pull/13) · `feature/m10-product-database` · main 基线 `21c299005f5fa55124ecaeb6f54246bd9465b9da`。首轮代码 `ff1e0a94aab529f624fa22e33096813f64b2ca0a`、交接 `13c8050e7736e3e4830119536416d85741d34c97`。首轮结论有条件认可。第二轮代码 `86b988584d5f708ca0360d5146353da94873f29c`，本节所在的纯文档提交为第二轮统一交接，完整 SHA 见 PR 正文。

- [三项修订与旧版对照](docs/m10/ACCEPTANCE.md) 涉及 Projects/Products 五个文件、Application/ProjectEditor 与 ProjectImport、Desktop/ProductWindow.xaml、M2.Windows 两个文件及 M6.Tests 五个文件，另有八份文档。无新增依赖，未改变 M8 v2、工程身份及通信路径。
- [回归与实窗](TEST_REPORT.md) 覆盖原 480 组和修订 55 组。PRD-02 部分支持。无本机手建记录且无来源关联的设备限制绑定，缺少证据的旧库须隔离保留并从原包重建。
- 回退须隔离保存两轮产品库、工程及原包，停用分支返回主线基线，避免旧程序写入新库。
- 分支状态为待验证，待 00 独立复审。未验收、未合并，V2.4 未发布。M11、M7 和 08 均未启动。

## 2026-12-28 · 11 → 00 申请 M10 第一轮独立正式技术审查

**分支待验证，未合并。** [pe-ter-hu/KNX-Simulator · PR #13](https://github.com/pe-ter-hu/KNX-Simulator/pull/13) · `feature/m10-product-database` → main。基线 `21c299005f5fa55124ecaeb6f54246bd9465b9da`，最终代码 `ff1e0a94aab529f624fa22e33096813f64b2ca0a`。本节所在纯文档提交即统一交接，完整 SHA 登记在 PR 正文。规划 V2.4 未发布。

| 项目 | 本轮提交情况 |
|---|---|
| 范围 | [M10-01～14 逐项实现和限制](docs/m10/ACCEPTANCE.md)。独立产品版本、目录检索、静态定义、预览、冲突报告、引用保护、备份恢复与 WPF 操作。PRD-02 部分支持 |
| 实现 | Projects 新增 Products 下 ProductPackage、ProductLibrary、ProductStore。EtsFile 提供厂家 XML 观察入口，Associations 共享引用判定。Desktop 在 EngineeringWindow、EngineeringViewModel 接入 ProductWindow 和 ProductViewModel |
| 影响 | M6.Tests 新增 ProductCases 与入口，M2.Windows 新增 ProductWindowTests 并接入 EngineeringWindowTests。15 个源码和测试文件，7 份根文档及本轮核对记录。M8 v2、M9 转换、监视器和通信路径未改，无新依赖 |
| 风险 | P1-01 固定版本保存在本机，跨机需携带库。P1-02 索引不切换。P1-08 写入前复检、确认、备份及失败保旧。动态编辑、设备编程不在本轮范围 |
| 验证 | [双平台测试](TEST_REPORT.md)各 480/480，另验 WPF 实窗及[样本矩阵](docs/m10/ACCEPTANCE.md)。Windows 11、真实多厂配套、硬件与断电待验证 |
| 回退 | 保留工程、原始资料和库备份，核对固定引用后恢复，停用本分支并返回主线基线 |
| 下一步 | 仅由 00 独立审查身份链、覆盖属性、换绑、内嵌冲突、恢复与实窗。未经用户验收及明确授权不合并。M11、M7 和 08 均未启动 |

## 2026-12-28 · 00｜M9 软件阶段最终验收通过

[PR #12](https://github.com/pe-ter-hu/KNX-Simulator/pull/12) · 用户批准 M9-01～M9-13 当前软件阶段验收，M9-F01～F05 全部关闭。认可 PRJ-06 部分支持及 P1-01、P1-02、P1-08 本阶段落实结果，授权合并。最终代码 81f093f33ee6bfc2dcf5556de3187425b16c3da4，统一交接 07b9f17a55466f5d0e6deb8f335808637ddc0ee4。保留[兼容性限制](COMPATIBILITY.md)及未验证项。合并结果和主线回归以原 PR 的 00 记录为准。主线复核通过后交接 11｜M10 产品数据库。下文保留历轮送审记录。

## 2026-12-28 · 10 → 00 申请 M9 第三轮独立正式技术复审

**待验证，未合并。** [pe-ter-hu/KNX-Simulator · PR #12](https://github.com/pe-ter-hu/KNX-Simulator/pull/12) · `feature/m9-project-import` → main。主线基线 `d1cdd70aa456c22600229bf1c0ede374d77fb3dc`，第二轮交接 `1e0419bdf32395018924caf06f931dca72112c7e`，第三轮代码 `81f093f33ee6bfc2dcf5556de3187425b16c3da4`。统一交接为本节所在的纯文档提交，完整 SHA 登记在 PR 正文。V2.3 未发布。

| 交接项 | 证据与边界 |
|---|---|
| 00 第二轮裁定 | F01、F02、F04、F05 已正式关闭。仅 F03 保持开启。本轮修订同定义下通信覆盖属性遗漏，申请 00 复审 |
| 文件 | src/Projects 下 EtsFile.cs、ObjectAttributes.cs、Associations.cs，tests/M6.Tests 下 Program.cs、ReferenceCases.cs。同步本文件、CHANGELOG、TEST_REPORT、COMPATIBILITY、ETS5_PARITY、LONG_TERM_COMPATIBILITY、docs/m9/ACCEPTANCE |
| 范围 | M6 保留只读证据，歧义对象不完整。M8 Match 拒绝歧义，M9 预览和报告列明差异且不落歧义关联。两个消费入口、v2 文件、通信和界面均未改动 |
| 实测 | [新旧六项对照](docs/m9/ACCEPTANCE.md)从 0/6 到 6/6。[双平台各 19 工程、424/424、Windows 实窗及模拟](TEST_REPORT.md)。公开 Test2 仍保留 18 节点、1/7 静态关联 |
| 限制和回退 | PRJ-06 部分支持。冲突矩阵为合成验证，更多版本和厂家、目标机、硬件与断电待验证。保留原件、报告和备份，怀疑旧版误配应另建副本核对。合并前停用分支回到 main |
| 下一步 | 由 00 独立裁定 F03 及后续验收安排。未经用户最终验收及明确授权不得合并，不启动 M10、M7 或 08 |

## 2026-12-28 · 10 → 00 申请 M9 第二轮独立正式技术复审

**待验证，未合并。** [PR #12](https://github.com/pe-ter-hu/KNX-Simulator/pull/12) · `feature/m9-project-import` → `main`。基线 `d1cdd70aa456c22600229bf1c0ede374d77fb3dc`，首轮交接 `8f50b9260efb880ed3884735d2ae4adab1a4a8fc`，第二轮代码 `f83a60dfbcbf89d97b1eaedd4932eee197a570d3`。第二轮统一交接为本节所在的纯文档提交，完整 SHA 登记在 PR 正文。V2.3 仅作规划。

| 交接项 | 本轮结果 |
|---|---|
| 00 首轮有条件认可 | [F01～F05 修订与新旧对照](docs/m9/ACCEPTANCE.md)涵盖来源作用域、应用版本证据、引用歧义、特殊标志和未保存关系。五项均待 00 独立裁定 |
| 影响范围 | src/Projects 下 SourceScope.cs、ImportEvidence.cs、Associations.cs、EtsFile.cs、EtsImport.cs，tests/M6.Tests 下 ImportRevision.cs 和 Program.cs。M6 共享解析遇到冲突保留原始来源并限制解析。M8 格式及通信路径不变 |
| 交接文档 | 本文件、CHANGELOG、TEST_REPORT、COMPATIBILITY、ETS5_PARITY、LONG_TERM_COMPATIBILITY 和 docs/m9/ACCEPTANCE。入口及操作流程未变，README 沿用 |
| 验证 | [双平台 19 工程 Release、各 364/364、实窗与模拟](TEST_REPORT.md)。单份公开 Test2 原始 XML 对照重开工程，18/18 节点，7 条关联中 1 条写入、6 条说明原因 |
| 风险与恢复 | PRJ-06 部分支持。多厂家、更多工程版本、目标机、真实硬件及断电待验证。保留原件、报告和有效备份，重新打开原工程或从备份恢复副本。合并前停用分支回到基线 |
| 下一步 | 仅申请 00 第二轮复审。用户最终验收与合并授权尚未取得，不启动 M10、M7 或 08 |

## 2026-12-28 · 10 → 00 申请 M9 第一轮独立正式技术审查

**待验证，未合并。** [pe-ter-hu/KNX-Simulator · PR #12](https://github.com/pe-ter-hu/KNX-Simulator/pull/12) · `feature/m9-project-import` → main。V2.3 为规划标识。main 基线 `d1cdd70aa456c22600229bf1c0ede374d77fb3dc`，最终代码 `f922e85fc4c2c34ac46fe6174e800a87afe61abf`。统一交接为本节所在文档提交，完整 SHA 在 PR 正文登记。

| 交接项 | 证据与边界 |
|---|---|
| M9-01～13、PRJ-06 | [逐项范围、身份、样本和回退](docs/m9/ACCEPTANCE.md)。独立新建，Test2 转 18 节点、静态关联 1/7，另 6 条逐项留证。未合并到已有工程，无新 DPT 能力 |
| 文件影响 | [变更清单](https://github.com/pe-ter-hu/KNX-Simulator/pull/12/files) · Projects 解析与转换、Application 草稿与独立提交、桌面和 ViewModel、合成与实窗测试及 8 份文档。模型、存储和通信路径不变 |
| 复核 | [P1-01、02、08 与 P1-06](LONG_TERM_COMPATIBILITY.md) · [19 工程、双平台各 286/286、进度条首轮失败与修复、实窗及模拟](TEST_REPORT.md) · [后续补证](COMPATIBILITY.md) |
| 下一步 | 请 00 独立复核同名同址、来源引用、未转换内容、失败保旧、备份恢复和双页历史。目标机、实物、多版本等保留。用户验收及明确合并授权前不合并，不启动 M10、M7 或 08 |

## 2026-12-28 · 00｜M8 软件阶段最终验收通过

[PR #11](https://github.com/pe-ter-hu/KNX-Simulator/pull/11) · 用户批准 M8-01～M8-12，关闭 F01～F05，认可 PRJ-02～05、PRJ-07、DEV-04 及 P1-01、P1-08 的 M8 范围，授权合并。最终代码 181f467314de80b1fc2d3158bd141722a30f5c1f，交接 ffadaef7a5a8985943f1c38803355c58612214b3。保留[兼容性限制](COMPATIBILITY.md)及未验证项。合并结果及主线复测以原 PR 的 00 记录为准。通过后由 00 交接 10｜M9 工程导入扩展。以下保留历史记录。

## 2026-12-27 · 09 → 00 申请 M8 第二轮独立正式技术复审

**分支待验证，未合并。** [原 PR #11](https://github.com/pe-ter-hu/KNX-Simulator/pull/11) · `feature/m8-project-management`。main 基线 `a6c7846f3436819de776e930141619ce707a4f0c`，首轮代码 d6ef181，首轮交接 1a4e064。V2.2 仅作规划标识。

| 项目 | 交接记录 |
|---|---|
| 第二轮提交 | [F01～F05 修订 c539932](https://github.com/pe-ter-hu/KNX-Simulator/commit/c5399324fa2ac54878e6731d4c37038dcfe27876)，[最终代码 181f467314de80b1fc2d3158bd141722a30f5c1f](https://github.com/pe-ter-hu/KNX-Simulator/commit/181f467314de80b1fc2d3158bd141722a30f5c1f)。本节所在文档提交为统一交接，SHA 见原 PR 正文 |
| 范围 | [5 份程序与 5 份测试文件](https://github.com/pe-ter-hu/KNX-Simulator/compare/1a4e06447746a64f2dc48cc64af29bec47ee862a...181f467314de80b1fc2d3158bd141722a30f5c1f)。工程校验和存储、应用编辑入口、WPF 显示与选择、M8 核心及实窗测试、M6 测试就绪等待。另更新七份中文文档 |
| 证据 | [两平台各 237/237，窗口、样本与超时记录](TEST_REPORT.md)。[逐项原因、方法与回退](docs/m8/ACCEPTANCE.md) · [六项对标](ETS5_PARITY.md) · [P1-01 和 P1-08](LONG_TERM_COMPATIBILITY.md) |
| 风险 | 仅限[已测范围](COMPATIBILITY.md)。编辑命令须取当前节点，旧实例需刷新。目标机、原生文件框、实物禁发、介质故障、大工程性能待验证 |
| 下一步 | 请 00 复核重复保存和备份保护、旧对象隔离、同名移动、UTF-16 与严格类型读取，并独立执行回归。F01～F05 待复审裁定。未授权合并，不启动 M9 |

## 2026-12-27 · 09 → 00 申请 M8 首轮独立技术审查

**分支待验证，未合并。** [仓库](https://github.com/pe-ter-hu/KNX-Simulator) · [PR #11](https://github.com/pe-ter-hu/KNX-Simulator/pull/11) · `feature/m8-project-management`。main 已验收范围保持 M1～M6。V2.2 仅作规划标识。

| 项目 | 交接内容 |
|---|---|
| 基线 | [a6c7846f3436819de776e930141619ce707a4f0c](https://github.com/pe-ter-hu/KNX-Simulator/commit/a6c7846f3436819de776e930141619ce707a4f0c)，PR #9 与 #10 均已合并 |
| 版本 | 实现 ced8e70，最终代码 [d6ef181bba00bc3a64d30e581132d6f05d90c872](https://github.com/pe-ter-hu/KNX-Simulator/commit/d6ef181bba00bc3a64d30e581132d6f05d90c872)。本节所在文档提交为统一交接，完整 SHA 登记在 PR #11 正文 |
| 实现 | M8-01～12 的操作、证据、风险与回退见[复核单](docs/m8/ACCEPTANCE.md)。PRJ-02～05、PRJ-07、DEV-04 见[对标表](ETS5_PARITY.md)。仅为本分支已测子集 |
| 影响 | [11 份程序与 5 份测试文件](https://github.com/pe-ter-hu/KNX-Simulator/compare/a6c7846f3436819de776e930141619ce707a4f0c...d6ef181bba00bc3a64d30e581132d6f05d90c872)。Projects 管模型与存储，Application 管变更、来源和索引，Desktop 与 ViewModels 管交互。M2.Windows、M6.Tests 增专项，模拟端口等待就绪。未改项目依赖、Knx.Core、Diagnostics、适配器和发送路径 |
| 证据 | [完整回归、Windows 实窗及未验项](TEST_REPORT.md)。测试与软件验收分开。保留 Windows 11、原生对话框、硬件、断电和规模验证 |
| 下一步 | 请 00 独立复核 P1-01 和 P1-08，重点另测同址隔离、旧草稿、关联换型、备份碰撞、失败保旧与双页历史。未发现阻塞此次送审的 P0。未经用户验收及授权不得合并，M9 等待 00 在合并和主线复核后交接 |

## 2026-12-27 · 00 调整开发顺序

[PR #9 主线复核](https://github.com/pe-ter-hu/KNX-Simulator/pull/9#issuecomment-8116542467)已完成，M6 合并提交 d722d2dfd19f51c0a3c112dd9625db21bfe1ad7c。原 07 启动指令暂停，保留已有成果。下一入口为 09｜M8 工程管理，以路线文档合并后的主线复核提交为启动基线。M6 在线测试就绪竞态继续跟踪，若影响当前回归立即处理。

M23 阶段验收、合并及主线复核通过后，07｜M7 做全系统集成测试，08 集中排查与修复，07 再做完整回归及发布验收。发现问题可在 07 与 08 间循环。全部发布条件满足并取得发布批准后，才正式打包并发布 Windows x64 EXE。

## 00 总控 · M6 软件阶段最终验收通过

2026-12-27，用户批准 M6-01～M6-12 软件阶段最终验收及 [PR #9](https://github.com/pe-ter-hu/KNX-Simulator/pull/9) 合并。关闭 M6-F01～F03，认可 M6-S01～S02。PRJ-01、PRD-01、OFF-05 仅在已验证软件范围内通过。

基线 6f94427，分支 feature/m6-ets-parser，最终代码 [e0572e6](https://github.com/pe-ter-hu/KNX-Simulator/commit/e0572e6ff1e6b11459750df5e4b1ba08bcc3a4d0)，交接 [413844b](https://github.com/pe-ter-hu/KNX-Simulator/commit/413844b5b23b3d1074eb7aec05e6c926da3a8dde)。[00 第二轮独立复审](https://github.com/pe-ter-hu/KNX-Simulator/pull/9#pullrequestreview-6520259898)通过。

P1-01 认可只读身份映射，M8 仍需验证可编辑工程的持久身份。P1-02 版本与切换保护通过。限已测文件与静态对象，配套多版本实样待补。中英文混合名称如“Password keypad面板”可能被拒绝导出。保留 v3 旧程序不可读、旧 v2 缺口及同会话清除观察、M3-D01 禁止隐式重传。Windows 11 目标机、原生选择框、实物网关及 ABB USB、独占与恢复、物理 ACK、反馈、独立禁发、真实负载、T2/P95/P99 和八小时长稳仍待验证。

仅更新验收及状态文档。19 工程、200/200 回归通过，合并提交与合并后复测另记于 PR #9。主线复核后直接交 09｜M8。以下交接申请按历史状态保留。

## 06 → 00 · M6 第二轮独立正式技术复审申请

[首轮审查](https://github.com/pe-ter-hu/KNX-Simulator/pull/9#pullrequestreview-6519848865)有条件认可。M6 在 `feature/m6-ets-parser` 待验证，主线 [6f94427](https://github.com/pe-ter-hu/KNX-Simulator/commit/6f94427d1e79318687f4dc595ba3c2d615dfabee) 仍为首期 5/7、长期 5/23。未变更核心契约或依赖方向。未合并，未启动 M7。

| 日期 | 模块/阶段 | 已完成事项 | 修改文件 | 分支及对应提交 | 测试结果与证据 | 遗留问题/阻塞 | 下一步 |
|---|---|---|---|---|---|---|---|
| 2026-12-27 | 06 · M6 修订，PRJ-01、PRD-01 待验证 | F01 错层保旧、F02 内嵌与外部版本冲突、F03 业务名称保存，S01 对象别名、S02 公开样本核对 | [7 份程序和 5 份测试文件](https://github.com/pe-ter-hu/KNX-Simulator/compare/12b8861868b2ffb3ef5b61fc9b80cc3b6ea60c98...e0572e6ff1e6b11459750df5e4b1ba08bcc3a4d0)，五份根文档、[验收单](docs/m6/ACCEPTANCE.md)和[第二轮材料](docs/m6/SECOND_REVIEW.md) | 原 PR #9，首轮 6a93732 / 12b8861，本轮代码 [e0572e6](https://github.com/pe-ter-hu/KNX-Simulator/commit/e0572e6ff1e6b11459750df5e4b1ba08bcc3a4d0)，本文所在提交统一交接，SHA 登记在 PR | [两平台各 200/200、三轮对照、两份实样与持续模拟](TEST_REPORT.md)，[Windows 实窗](https://github.com/pe-ter-hu/KNX-Simulator/actions/runs/52077070726/job/161024820072) | 仅覆盖所列结构、静态对象与标签词表，实物及长稳待验 | 请 00 在[原 PR #9](https://github.com/pe-ter-hu/KNX-Simulator/pull/9)独立复审 F01～F03、S01～S02 和 P1-01/02 |

## 06 → 00 · M6 第一轮独立正式技术审查申请（历史）

M6-01～12 已在 `feature/m6-ets-parser` 提交实现和验证材料，状态为待验证。基线 [6f94427](https://github.com/pe-ter-hu/KNX-Simulator/commit/6f94427d1e79318687f4dc595ba3c2d615dfabee)，代码 [6a93732](https://github.com/pe-ter-hu/KNX-Simulator/commit/6a9373204fe9bb3b276b166437468f559f692c3d)，本次文档提交为统一交接，完整 SHA 在 PR 正文登记。

[专项复核单](docs/m6/ACCEPTANCE.md)覆盖 PRJ-01、PRD-01 和 P1-01、P1-02。请 00 重点复核产品引用、同址切换、候选冲突、历史 v3 和取消竞态。未发现需要变更 KNX 核心契约或依赖方向的 P0。未合并，主线 5/7、长期 5/23 不变。未启动 M7。

## 00 总控 · M5 最终验收与 M6 交接（历史）

2026-12-27，用户批准 M5-01～M5-12 软件阶段最终验收及 [PR #8](https://github.com/pe-ter-hu/KNX-Simulator/pull/8) 合并。M5-F01～M5-F04 全部关闭，M5-S01～M5-S03 全部认可。验收依据为[第三轮正式复审](https://github.com/pe-ter-hu/KNX-Simulator/pull/8#pullrequestreview-6518725585)、[验收单](docs/m5/ACCEPTANCE.md)和[测试报告](TEST_REPORT.md)。保留 M3-D01 禁止隐式重传、M4 双向唯一关联及方向校验。旧 v2 无标记的连续前缀须结合原采集日志核验。同一会话清除前存在尾部缺口时，清除后的关联可能仍为证据不足，继续观察。

| 项目 | 记录 |
|---|---|
| 版本 | 原 main 7ab66e2，分支 `feature/m5-bus-monitor`，最终程序 [3ecd17a](https://github.com/pe-ter-hu/KNX-Simulator/commit/3ecd17ab5be2f4dff9ac61e9b23c505c5b5455f6)，统一交接 [03730c6](https://github.com/pe-ter-hu/KNX-Simulator/commit/03730c619229e115f3e700a001c1f625af0e1267) |
| 本次变更 | 仅更新 README、架构状态摘要、项目进度、变更、测试、兼容、对标及 M5 验收单。程序、测试与依赖不变 |
| 验收证据 | 17 工程 Release 零警告零错误，133/133，20 条样例 400 项断言及原始字节一致。Windows Server 2025 实窗证据与 600 秒模拟分列。合并提交及主线独立复测见 [PR #8](https://github.com/pe-ter-hu/KNX-Simulator/pull/8) 的 00 复核记录 |
| 待验证 | Windows 11 目标机、真实 KNX 网关、ABB USB、实物独占与恢复、物理 ACK 与设备反馈、独立物理禁发、真实持续负载、T2/P95/P99 及八小时长稳均待验证。 |
| 下一步 | 00 复核合并主线后交 06。M6 仅做未加密工程与产品文件只读解析和索引关联，落实 P1-01、P1-02，核实样本使用授权。M6 尚未启动 |

以下申请、审查与交接按当时状态保留。当前里程碑以上方 M6 申请及下方汇总表为准。

## 05 → 00 · M5 第三轮独立正式技术复审申请（历史）

| 日期 | 模块/阶段 | 已完成事项 | 修改文件 | 分支及对应提交 | 测试结果与证据 | 遗留问题/阻塞 | 下一步 |
|---|---|---|---|---|---|---|---|
| 2026-12-27 | M5，MON-04、DIA-02 待验证 | 修订 F02 队尾缺口和 F04 普通缓存会话隔离 | [4 个产品文件和 3 个测试文件](https://github.com/pe-ter-hu/KNX-Simulator/compare/d2f1c85406b9d2a11861442f5fe320fc6ec83da8...3ecd17ab5be2f4dff9ac61e9b23c505c5b5455f6)、六份根文档、[验收单](docs/m5/ACCEPTANCE.md)、第二轮记录及[第三轮复审材料](docs/m5/THIRD_REVIEW.md) | feature/m5-bus-monitor，main 7ab66e2，第二轮 5ae0dce / d2f1c85，本轮代码 [3ecd17a](https://github.com/pe-ter-hu/KNX-Simulator/commit/3ecd17ab5be2f4dff9ac61e9b23c505c5b5455f6) | [本地三轮对照、两平台各 133/133、600 秒模拟](TEST_REPORT.md)，[Windows 实窗](https://github.com/pe-ter-hu/KNX-Simulator/actions/runs/52036355041/job/160894608607) | 旧 v2 连续前缀无从追溯未标记的尾弃，实物、目标机和长稳仍待验 | 请 00 在[原 PR #8](https://github.com/pe-ter-hu/KNX-Simulator/pull/8)独立复审 F02、F04 |

[第二轮正式意见](https://github.com/pe-ter-hu/KNX-Simulator/pull/8#pullrequestreview-6518312578)已关闭 F01、F03，认可 S01～S03。保留 M3-D01、M4 双向唯一、方向校验及性能观察。本节所在提交为第三轮统一交接，完整提交号登记在 PR #8。未修改模块依赖，无新增需协调架构调整的 P0。未验收、未合并、未启动后续阶段。主线首期 4/7、长期 4/23。下列为历次交接，按各自时点保留。

## 05 → 00 · M5 第二轮独立正式技术复审申请

| 日期 | 模块/阶段 | 已完成事项 | 修改文件 | 分支及对应提交 | 测试结果与证据 | 遗留问题/阻塞 | 下一步 |
|---|---|---|---|---|---|---|---|
| 2026-12-27 | M5 修订，MON-04、DIA-02 待验证 | F01 停录、F02 缺口及重存、F03 撤销与导出来源，逐项处理 S01～S03 | [13 个产品及 3 个测试文件](https://github.com/pe-ter-hu/KNX-Simulator/compare/20120b75ec93d4e7fd42c60dc65dc19d4fe8ec19...5ae0dce6fa55bd691c579c7d476b543cda207bdd)、六份根文档、[验收单](docs/m5/ACCEPTANCE.md)和[复审记录](docs/m5/SECOND_REVIEW.md) | feature/m5-bus-monitor，main 7ab66e2，首轮代码 bc7e6ad、交接 20120b7，第二轮代码 [5ae0dce](https://github.com/pe-ter-hu/KNX-Simulator/commit/5ae0dce6fa55bd691c579c7d476b543cda207bdd) | [新旧版三轮对照、两平台各 119/119、600 秒模拟](TEST_REPORT.md)，[实际 WPF](https://github.com/pe-ter-hu/KNX-Simulator/actions/runs/52030793413/job/160876510948) | 旧文件保守读取，实际接口仅链路，目标机、实物、独立物理禁发及长稳待验 | 请 00 在[原 PR #8](https://github.com/pe-ter-hu/KNX-Simulator/pull/8)独立复审 |

本节所在的文档提交为第二轮统一交接，完整提交号记录在 PR #8。第一轮有条件认可，F01～F03 待总控复核。保留 M3-D01、M4 双向唯一及方向校验。无新增需调整架构的 P0。未验收、未合并，主线仍为首期 4/7、长期 4/23。以下为历次交接记录。

## 05 → 00 · M5 第一轮技术审查申请

| 日期 | 模块/阶段 | 已完成事项 | 修改文件 | 分支及对应提交 | 测试结果与证据 | 遗留问题/阻塞 | 下一步 |
|---|---|---|---|---|---|---|---|
| 2026-12-26 | M5-01～12，MON-04、DIA-02 | 能力门禁、独占恢复、分层诊断、快照与禁发回放 | [源码及测试差异](https://github.com/pe-ter-hu/KNX-Simulator/compare/7ab66e2...bc7e6adcba5fe077b141cfb08d8abe5ebb06b2cc)、六份根文档及[审查单](docs/m5/ACCEPTANCE.md) | feature/m5-bus-monitor，基线 7ab66e2，首次实现 [d5ad541](https://github.com/pe-ter-hu/KNX-Simulator/commit/d5ad541fa0b1cd6566c5d1506edeaf902efce806)，送审代码 [bc7e6ad](https://github.com/pe-ter-hu/KNX-Simulator/commit/bc7e6adcba5fe077b141cfb08d8abe5ebb06b2cc) | [本地报告](TEST_REPORT.md)及[Windows 作业](https://github.com/pe-ter-hu/KNX-Simulator/actions/runs/51933662005/job/160568172804)各 104/104，实际窗口另验通过 | 真实独占未开放，网关、ABB USB、独立物理禁发、目标机和完整性能待验证 | 请 00 独立审查，未合并、未验收 |

文档交接提交以[分支记录](https://github.com/pe-ter-hu/KNX-Simulator/commits/feature/m5-bus-monitor)与 PR 说明为准。保留 M3-D01。无新增需改动既定架构的 P0，无其他模块并行改核心文件的需要。请重点复核中断与失效回退、筛选快照不能确立唯一确认、历史 TX 禁发及切换文件。首期仍为 4/7，长期 4/23。

## 00 总控 · M4 验收与 M5 交接

2026-12-26，用户批准 M4-01～12 软件阶段最终验收，关闭 M4-F01、M4-F02，认可 M4-S01～S04。保留 M3-D01、实物网关、ABB USB、Windows 11 目标机、独立物理禁发、持续负载、呈现延迟及八小时长稳待验项。

[PR #7](https://github.com/pe-ter-hu/KNX-Simulator/pull/7) 长期规划补充已验收并合入 [cee7e94](https://github.com/pe-ter-hu/KNX-Simulator/commit/cee7e949be30dd5eb5143a36797987f15f68fe1e)。[PR #5](https://github.com/pe-ter-hu/KNX-Simulator/pull/5) 软件代码 9dae849，专项交接 846a26a。[测试证据](TEST_REPORT.md)与[兼容范围](COMPATIBILITY.md)分别记录。合并后以 PR #5 总控复核记录为准。下一节点为 05｜M5，按实际主线提交建立独立分支，保护 M4 群组解释、确认关联与发送边界，不提前启动 M6。

## 00 总控交接 · 长期计划补充送审（历史）

2026-12-24，基线 [main d1e6b54](https://github.com/pe-ter-hu/KNX-Simulator/commit/d1e6b548d2294f4cbc499e19cb5c12b2c802c175) 已合并 PR #6。独立文档分支 [docs/long-term-roadmap 提交记录](https://github.com/pe-ter-hu/KNX-Simulator/commits/docs/long-term-roadmap)。新增 [DEVELOPMENT_PLAN.md](DEVELOPMENT_PLAN.md)，更新 ARCHITECTURE、AGENTS、README、PROJECT_STATUS、COMPATIBILITY、TEST_REPORT、CHANGELOG。2026-12-26 沿用 PR #7，在 CHAT_WORKFLOW 明确唯一调度，补齐 M16 现场验收及跨阶段兼容检查。

- 审查结论为无新增架构 P0。主线 [采集队列](src/Knx.Core/Contracts/LinkStream.cs) 与[发送校验](src/Application/GroupCommand.cs) 支撑当前链路。M4 [GroupIndex](https://github.com/pe-ter-hu/KNX-Simulator/blob/9dae8492e2500df89e61957e206f5919322ec85d/src/Diagnostics/GroupIndex.cs) 按地址提供只读解释，不能承担持久设备身份。无需提前重构。
- [风险登记](LONG_TERM_COMPATIBILITY.md) 的 P1-01～08 继续有效。M6 先核对索引切换及身份映射，编辑、下载和多来源接入前分别核对变更校验、事务和故障隔离。P2-01～06 随对应功能实施。M3-D01 和硬件、性能限制保留。
- [复测记录](TEST_REPORT.md) 分列主线和 [M4 修订 9dae849](https://github.com/pe-ter-hu/KNX-Simulator/commit/9dae8492e2500df89e61957e206f5919322ec85d)。04 继续使用 PR #5，00 按最新提交独立复审。M4 最终验收、授权合并并复核主线后再交 05。当时交接安排已由本次调整取代，后续节点尚未启动。

## 主线验收与分支送审记录

- 项目状态：M1 通过；M2 离线桌面框架第二轮技术复审及用户最终验收通过（[PR #3](https://github.com/pe-ter-hu/KNX-Simulator/pull/3)）。M2-F01、M2-F02 正式关闭，M2-S01～S04 全部认可。
- 长期路线 V1.0 已批准，规划版本 V2.0～V3.4。M1～M23 中 6 项按范围验收，软件未发布。参见[阶段计划](DEVELOPMENT_ROADMAP.md)。
- 原首期范围：6/7 个里程碑通过（按节点计约 85.7%，不代表软件功能完成比例）。
- [PR #4](https://github.com/pe-ter-hu/KNX-Simulator/pull/4)：2026-12-24 用户批准 M3 软件实现与模拟验证范围的最终验收。M3-F01～F03 正式关闭，M3-S01～S04 全部认可。M3-D01 保留禁止隐式重传策略及协议符合性限制。
- 真实 KNX 网关、ABB USB、Windows 11 目标机、独立物理禁发、持续负载、呈现延迟和稳定性均待验证。
- M4 群组监视器、M5 总线监视器软件阶段通过。M6 软件阶段通过，M8～M23 待开发，M7 待 M23 后执行。

## 原首期里程碑（按编号列示）

| 节点 | 工作内容 | 验收依据 | 状态 |
|---|---|---|---|
| M1 | 固定技术版本、界面布局、报文字段、会话状态和测试样例 | 同一批离线样例明确两种视图预期记录 | 通过 |
| M2 | 桌面框架、工作区、接口选择、工具栏、详情和离线输入 | 无硬件验证暂停、恢复、停止、清除、筛选与列显示 | 通过 |
| M3 | 隧道、路由、ABB USB、收发计数、时间戳和断连处理 | 每种接口独立给出收发、断开和恢复证据 | 软件阶段通过，实机待验证 |
| M4 | 群组读写响应、DPT、原始值、定位和导出 | 已知报文逐字段核对，暂停时接收计数仍增长 | 软件阶段通过，实机及性能待验证 |
| M5 | 总线监视、能力识别、独占切换、原始帧、异常和回放 | 支持接口核对原始字节，其他接口明确限制 | 软件阶段通过，实机及专项性能待验证 |
| M6 | 工程与产品文件只读解析及索引关联 | 正常、空工程、缺地址、冲突、损坏和加密场景核对 | 软件阶段通过 |
| M7 | M23 后开展 Windows x64 集成、性能、现场对照、长时间运行与发布 | 候选 EXE、兼容清单、测试结果、限制和版本记录齐全 | 待开发 |

## 长期路线

| 规划版本 | 目标 | 状态 |
|---|---|---|
| V2.0 | 桌面框架、独立通信、群组监视器 | 软件阶段通过，未发布 |
| V2.1 | 总线监视器、记录、过滤、回放、统计及首期只读文件联动 | M5 软件阶段通过，M6 软件阶段通过，未发布 |
| V2.2 | 工程管理、建筑、拓扑和组地址编辑 | 待开发 |
| V2.3 | ETS5 工程导入扩展 | 待验证（PR #12 分支，未合并） |
| V2.4 | 产品数据库管理 | 分支待验证，主线未合并 |
| V2.5 | 参数与通信对象 | 待开发 |
| V2.6 | 设备诊断、线路扫描、物理地址管理 | 待开发 |
| V2.7 | 应用程序与参数下载 | 待开发 |
| V2.8 | 设备模拟、自动反馈、MQTT、局域网手机端 | 待开发 |
| V2.9 | 自动化测试、数据库检查、报告 | 待开发 |
| V3.0 | KNX Secure、多厂家扩展 | 待开发 |
| V3.1 | 可视化逻辑画布 M20 | 待开发 |
| V3.2 | 逻辑执行与调试 M21 | 待开发 |
| V3.3 | AI 中文工程助手 M22 | 待开发 |
| V3.4 | AI 自动编程 M23 | 待开发 |

### 2026-12-24 · 00 长期规划 V1.0 交接

用户批准长期规划，原交接安排已更新，保留阶段验收和合并确认。当时为首期 M4 分支待验证。M5～M23 未启动。里程碑数量不代表 ETS5 功能覆盖率。

文档分支 `docs/long-term-compatibility`，基线 [692b8c0](https://github.com/pe-ter-hu/KNX-Simulator/commit/692b8c084f7d4b231683e7d29e3bf87502ea6438)，[提交历史](https://github.com/pe-ter-hu/KNX-Simulator/commits/docs/long-term-compatibility)。新增总体架构、路线及首期计划，更新对标表、风险表和八份根管理文档。检查原文、链接、映射和 M4 交叉变更，不重跑产品测试。未验硬件、目标机、性能及协议差异保留。下一步由 00 核对文档 PR 后继续 PR #5 技术审查。

## M1 最终验收决定

2026-12-23，00 项目总控第二轮复审通过。M1-01～M1-05 推荐方案全部获用户批准，M1-F01、M1-F02 正式关闭。详见 [已批准方案](docs/m1/M1_REVIEW.md) 和 [静态核对记录](TEST_REPORT.md)。

- [x] M1-01　采用 .NET 10 LTS SDK 10.0.405，Windows 11 专业版 25H2 x64 首测。
- [x] M1-02　确认两种监视器界面布局及操作行为。
- [x] M1-03　固定统一报文模型、字段、会话状态和接口能力描述。
- [x] M1-04　确定离线样例和两种视图的期望记录。
- [x] M1-05　确定延迟测量方法及首轮验收目标。

## 当前限制与遗留事项

M2 已验收的离线框架已构建并执行自动化验证。Windows 11 目标机三档缩放、键盘、剪贴板、原生确认框和独立链路观察待核实。未变行可复用，列表更新仍可能随缓存长度增加而变慢。暂不声明性能、发布或硬件兼容。首测电脑、接口型号及固件待落实。具体技术方案、验收方法和交付边界以 [ARCHITECTURE.md](ARCHITECTURE.md) 为准。

## 多对话统一交接记录

工作流见 [CHAT_WORKFLOW.md](CHAT_WORKFLOW.md)。本节记录实际开发交付，不将文档准备视为软件功能完成。

| 日期 | 模块/阶段 | 已完成事项 | 修改文件 | 分支及对应提交 | 测试结果与证据 | 遗留问题/阻塞 | 下一步 |
|---|---|---|---|---|---|---|---|
| 2026-12-30 | 13 · M12 第五轮 | F03 序号与 F04 清单恢复 | [4 个代码及测试文件、11 份文档](docs/m12/ACCEPTANCE.md) | feature/m12-device-diagnostics-addressing · 3bca58eed9ce6f0aa6c51b392511555aa3fd03a3 · 本文提交交接 | [两端各 1008/1008，实窗重跑通过](TEST_REPORT.md) | 实物未执行，旧未决须人工处理，实窗偶发超时 | 00 独立技术复审 |
| 2026-12-29 | 13 · M12 第四轮 | 管理报文、离线核验、封闭样本改址 | [24 个代码测试文件与 11 份文档](docs/m12/ACCEPTANCE.md) | feature/m12-device-diagnostics-addressing · 8209aa75e25e7a872eb26bd2ab165b07da5ed8ce · 本文所在提交交接 | [两端各 936/936 及实窗](TEST_REPORT.md) | [实时服务与规范缺项](docs/m12/PROTOCOL.md) | 00 独立技术复审 |
| 2026-12-27 | 06 · M6-01～12 | ETS 只读、产品对象、工程切换、双页及历史 | [程序、解决方案、测试和 CI 共 28 个文件](https://github.com/pe-ter-hu/KNX-Simulator/compare/6f94427d1e79318687f4dc595ba3c2d615dfabee...6a9373204fe9bb3b276b166437468f559f692c3d)，六份根文档及[M6 复核单](docs/m6/ACCEPTANCE.md) | feature/m6-ets-parser · [6a93732](https://github.com/pe-ter-hu/KNX-Simulator/commit/6a9373204fe9bb3b276b166437468f559f692c3d)，本文所在提交统一交接 | [双平台各 175/175、实窗、样本与 600 秒模拟](TEST_REPORT.md) | 格式覆盖、历史版本、实物和性能限制见[兼容清单](COMPATIBILITY.md) | 仅申请 00 首轮独立技术审查 |
| 2026-12-23 | 项目管理（非软件开发） | 建立多对话分工及交接规则 | CHAT_WORKFLOW.md | main / 本次多文件文档提交（以 GitHub 提交历史为准） | 软件测试未执行；仅文档变更 | ChatGPT 项目聊天需用户建立；M1 未开始 | 启动 M1 边界确认 |
| 2026-12-23 | 01 · M1-01～05 | 技术审查稿、两张静态图及 20 条样例 | docs/m1/ 与五份根文档 | `docs/m1-boundary-review` / [`a25200f`](https://github.com/pe-ter-hu/KNX-Simulator/commit/a25200f73603effaf246910fdd6f22ae6078d205)（方案提交，未合并） | [首稿资料核对](https://github.com/pe-ter-hu/KNX-Simulator/blob/e25c6012be02d978e82589dc8c3e1718337c9902/TEST_REPORT.md)，未执行软件测试 | 首轮有条件认可 | 修订 M1-F01 和 M1-F02 后复审 |
| 2026-12-23 | 01 · M1-F01、M1-F02 | 异常字段状态及离线独占模拟边界，提交第二轮复审 | M1_REVIEW.md、OFFLINE_CASES.csv、bus-view.svg 及五份根文档 | `docs/m1-boundary-review` / [`0303329`](https://github.com/pe-ter-hu/KNX-Simulator/commit/0303329d4c1436db80b9b8c2e220aa396f5eba2b)（技术修订，未合并） | [20 条静态核对与图示记录](TEST_REPORT.md)，未执行软件测试 | 00 复审与用户确认待完成 | 仅复审，M1 待验证 |
| 2026-12-23 | 00 · M1 最终验收 | 五项通过，两项关闭，核准交接 | README、进度、变更、测试、兼容及方案状态 | docs/m1-boundary-review / [PR #2](https://github.com/pe-ter-hu/KNX-Simulator/pull/2)，验收依据 `e77f242` | [静态复审](TEST_REPORT.md)，未运行软件 | 无设计阻塞，实机与性能待验证 | 等待单独授权，未启动 M2 |
| 2026-12-23 | 02 · M2 桌面 UI 框架 | 解决方案、双页交互、离线会话、自动化测试与人工复核单 | 根工程配置、src、tests、.github/workflows、docs/m2、五份管理文档 | feature/m2-desktop / [9593c32](https://github.com/pe-ter-hu/KNX-Simulator/commit/9593c32cea22eb96facdd6c6297b912f36efc422)，[PR #3](https://github.com/pe-ter-hu/KNX-Simulator/pull/3) 未合并 | [11 组离线测试及 WPF 回归](TEST_REPORT.md) | Windows 11 人工与独立链路证据待补 | 00 审查，待验证 |
| 2026-12-23 | 02 · M2 第二轮复审 | 修订 F01、F02，落实 S01～S04 | src 8 文件，tests 3 文件，五份根文档及复核单 | feature/m2-desktop / [9d6bb4b](https://github.com/pe-ter-hu/KNX-Simulator/commit/9d6bb4bc8888c9cff7ad0df7da9a86760aced95f)，[PR #3](https://github.com/pe-ter-hu/KNX-Simulator/pull/3) 未合并 | [18 组与 Windows WPF 验证](https://github.com/pe-ter-hu/KNX-Simulator/actions/runs/51371555846) | Windows 11 人工、独立观测和持续负载未验 | 00 复审，M2 待验证 |
| 2026-12-24 | 00 · M2 最终验收 | F01、F02 关闭，S01～S04 认可 | 五份根文档、离线复核单 | [PR #3](https://github.com/pe-ter-hu/KNX-Simulator/pull/3)，验收依据 `a6c4d12`（代码 `9d6bb4b`） | [独立复测及 Windows 记录](TEST_REPORT.md)，18/18、400 项一致 | 目标机、独立链路、持续性能待验证 | 等待单独授权启动 M3 |
| 2026-12-24 | 03 · M3-01～09 | 通信核心、三种适配、会话与双页接入、自动化和现场验证工具 | 解决方案、src、tests、工作流、docs/m3 及五份根文档 | feature/m3-communication / [2db355f](https://github.com/pe-ter-hu/KNX-Simulator/commit/2db355f575739bf0203a158e6589869b11ab0c9f)，未合并 | [软件验证](TEST_REPORT.md) | 三类硬件、真实禁发、Windows 11 待验证 | 提交 00 技术审查 |
| 2026-12-24 | 03 · M3 第二轮技术复审 | 修订 F01～F03，保留 D01 策略，处理 S01～S04 | 核心、三种适配、应用、桌面、测试、现场工具、工作流及六份文档 | feature/m3-communication / [819f713](https://github.com/pe-ter-hu/KNX-Simulator/commit/819f71316672955ce730e28e2729e52bc41f09e7) / [PR #4](https://github.com/pe-ter-hu/KNX-Simulator/pull/4)，未合并 | [对照与复测](TEST_REPORT.md)，43/43，400 项一致，[Windows #8](https://github.com/pe-ter-hu/KNX-Simulator/actions/runs/51467665259) 通过 | 实机、目标机、独立禁发及性能待验证，D01 保留差异 | 请求 00 第二轮技术复审 |
| 2026-12-24 | 04 · M4-01～12 | 群组编解码、索引、独立记录、诊断、导出与显式读写 | [全部差异](https://github.com/pe-ter-hu/KNX-Simulator/pull/5/files)、[复核单](docs/m4/ACCEPTANCE.md) | `feature/m4-group-monitor`，代码 [c9b2095](https://github.com/pe-ter-hu/KNX-Simulator/commit/c9b2095c6ed0729d1f3aa3b5c1d416719911904f)，[PR #5](https://github.com/pe-ter-hu/KNX-Simulator/pull/5) 未合并 | [两地各 66/66](TEST_REPORT.md)，400 项一致，[实际 WPF](https://github.com/pe-ter-hu/KNX-Simulator/actions/runs/51511158689) | 仅样例及内存索引，实机、目标机、物理禁发和性能待验证 | 00 第一轮技术审查 |
| 2026-12-24 | 04 · M4 第二轮技术复审 | 修订 F01、F02，处理 S01～S04，保留首轮记录 | [代码与测试](https://github.com/pe-ter-hu/KNX-Simulator/compare/c06528996f7a994b879b6a767168f3df9080d386...9dae8492e2500df89e61957e206f5919322ec85d)、五份根文档及两份 M4 复核资料 | `feature/m4-group-monitor`，[9dae849](https://github.com/pe-ter-hu/KNX-Simulator/commit/9dae8492e2500df89e61957e206f5919322ec85d)，[PR #5](https://github.com/pe-ter-hu/KNX-Simulator/pull/5) 未合并 | [对照](docs/m4/CONFIRMATION_REVIEW.md) 旧 28/49、新 49/49，[Windows](https://github.com/pe-ter-hu/KNX-Simulator/actions/runs/51568265630) 和 Linux 各 92/92，400 项一致 | 同号覆盖或记录缺口保留待查，目标机、硬件、独立禁发和性能待验证 | 请求 00 第二轮正式复审 |

### 2026-12-24 · 04 → 00 · M4 第二轮正式技术复审申请

1. **状态与版本**　00 对首轮代码 [c9b2095](https://github.com/pe-ter-hu/KNX-Simulator/commit/c9b2095c6ed0729d1f3aa3b5c1d416719911904f)、交接 [dca3a3f](https://github.com/pe-ter-hu/KNX-Simulator/commit/dca3a3f33973f51fbae0f8c0b3fed43432e9cc3c) 有条件认可，要求修订后复审。主线 [d1e6b548d2294f4cbc499e19cb5c12b2c802c175](https://github.com/pe-ter-hu/KNX-Simulator/commit/d1e6b548d2294f4cbc499e19cb5c12b2c802c175) 的长期规划通过 [c06528996f7a994b879b6a767168f3df9080d386](https://github.com/pe-ter-hu/KNX-Simulator/commit/c06528996f7a994b879b6a767168f3df9080d386) 同步至原分支，保留原交接。[PR #5](https://github.com/pe-ter-hu/KNX-Simulator/pull/5) 修订代码 [9dae8492e2500df89e61957e206f5919322ec85d](https://github.com/pe-ter-hu/KNX-Simulator/commit/9dae8492e2500df89e61957e206f5919322ec85d)。本条随独立文档提交，交接 SHA 以 [PR 提交历史](https://github.com/pe-ter-hu/KNX-Simulator/pull/5/commits) 和说明为准。未计入主线验收进度，仍为首期 3/7、长期 3/23。
2. **必须修改**　[MonitorBuffer](src/Diagnostics/MonitorBuffer.cs) 从同一版总线留存双向检查。请求和确认竞争、方向未知或相反、同号请求证据已覆盖时，不判定确定关联。请求 TX、确认 RX，匹配唯一且原始证据完整才引用。正常 L11/L12 通过。两项均申请 00 核查，尚未正式关闭。
3. **改善事项**　S01 在 [GroupActions](src/Desktop/ViewModels/GroupActions.cs) 说明原因，ShellViewModel 切回时刷新。S02 锁外核对与单项复用，交替选择仍需扫描。S03 覆盖、跨会话、停录和清除等 9 组。S04 单列[原产品对照与复现](docs/m4/CONFIRMATION_REVIEW.md)。MonitorView.xaml 只为控件命名。两套入口分别加入[对照用例](tests/M4.Tests/ConfirmationReview.cs)及[实际窗口脚本](tests/M2.Windows/ConfirmationWindow.cs)。
4. **测试和资料**　Debian 13 x64 与 [Windows Server 2025](https://github.com/pe-ter-hu/KNX-Simulator/actions/runs/51568265630/job/159380292117)，SDK 10.0.405，Release 16 工程 0 警告、0 错误，每地 18 + 25 + 49 = 92 组全通过。20 条 400 项一致，窗口单列。更新 README.md、PROJECT_STATUS.md、CHANGELOG.md、TEST_REPORT.md、COMPATIBILITY.md、docs/m4/ACCEPTANCE.md、docs/m4/CONFIRMATION_REVIEW.md。详见[测试报告](TEST_REPORT.md)。
5. **依赖和下一步**　按 MON-02 核对归因，MON-03 与 DIA-01 保留回归。核心、适配器、引用方向、规划和 M1 已批准方案不变。无可靠关联号时不推定，M3-D01 继续保留。[实物、Windows 11、独立物理禁发和专项性能](COMPATIBILITY.md) 受环境限制未验证。请 00 独立复现并审查两项 F 和四项 S。当前仅申请复审，未经用户明确批准不合并，不启动 M5～M23。

### 2026-12-24 · 04 → 00 · M4 第一轮正式技术审查申请（历史记录）

**范围及状态。** 已从 main [M3 验收基线 3a73a2f772f6de234f602d74eda76a80d25af200](https://github.com/pe-ter-hu/KNX-Simulator/commit/3a73a2f772f6de234f602d74eda76a80d25af200) 建立 `feature/m4-group-monitor`。[PR #5](https://github.com/pe-ter-hu/KNX-Simulator/pull/5) 仅申请审查。main 计数仍为 3/7。任务、代码入口、复测步骤和限制见[技术说明与复核单](docs/m4/ACCEPTANCE.md)。

| 批次 | 提交 | 已完成事项和影响范围 |
|---|---|---|
| M4-01～03 | [7d0bc709112669d758f7c162348807f14c5f15d9](https://github.com/pe-ter-hu/KNX-Simulator/commit/7d0bc709112669d758f7c162348807f14c5f15d9) | 核心和应用层共用 DPT 编解码与长度检查。诊断层接入名称、候选、手选及撤销，保持会话及双页隔离 |
| M4-04～06 | [90da3f7b1deaec8edff69b4a7a619cd1ec738fab](https://github.com/pe-ter-hu/KNX-Simulator/commit/90da3f7b1deaec8edff69b4a7a619cd1ec738fab) | 诊断层分离追加和筛选，保留暂停与覆盖证据。应用层按捕获键定位。后台 CSV 与 JSON 快照 |
| M4-07～10 | [e54f81ee3e0072e49a3cb323c9f53d0f2ce620e4](https://github.com/pe-ter-hu/KNX-Simulator/commit/e54f81ee3e0072e49a3cb323c9f53d0f2ce620e4) | 桌面 MVVM 集成详情、时间差、带入、读写确认与导出。扩展实际窗口、解决方案和工作流，新增 M4.Tests |
| M4-10～11 最终代码 | [c9b2095c6ed0729d1f3aa3b5c1d416719911904f](https://github.com/pe-ter-hu/KNX-Simulator/commit/c9b2095c6ed0729d1f3aa3b5c1d416719911904f) | 修正相同字节的本机写入解释、过期提示，核验唯一确认与界面停滞时继续接收 |
| M4-12 统一交接 | 本文所在的[独立文档提交](https://github.com/pe-ter-hu/KNX-Simulator/pull/5/commits) | README.md、PROJECT_STATUS.md、CHANGELOG.md、TEST_REPORT.md、COMPATIBILITY.md 和 docs/m4/ACCEPTANCE.md。交接 SHA 见 PR 说明 |

**差异边界。** [29 份代码、测试和构建文件](https://github.com/pe-ter-hu/KNX-Simulator/compare/3a73a2f772f6de234f602d74eda76a80d25af200...c9b2095c6ed0729d1f3aa3b5c1d416719911904f)，另有 6 份文档。未改架构原文、M1 已批准方案及样例、适配器、通信契约、原 M2.Tests 或 M3.Tests。沿用 M3 在线路径、能力和资源释放，不新增通信核心。索引为只读内存快照，未实施 M6。历史来源仅核验拒绝发送。

**证据。** Debian 13 x64 干净构建与 [Windows Server 2025 作业](https://github.com/pe-ter-hu/KNX-Simulator/actions/runs/51511158689) 均使用 .NET SDK 10.0.405。Release 16 个工程 0 警告、0 错误。M2 18/18、M3 25/25、M4 23/23。20 条 400 项一致，WPF 窗口另验。已记录第三批加测 21/22 的失败、修订及[最终实测](TEST_REPORT.md)。实物网关、ABB USB、Windows 11、独立物理禁发、持续负载、T2 和八小时稳定性缺实测环境，保持待验证。

**请 00 重点复核。** 比较同字节本机 TX 与独立 RX 的解释，复测冲突手选和撤销不影响总线。检查暂停覆盖、停录、慢刷新与保存前后的快照一致性。核对旧会话、接口能力和确认后再校验，确认请求、协议应答、链路确认和设备业务不混淆。M3-D01 继续禁止隐式重传，超时交付未知。路由源地址唯一性及实机范围见[兼容清单](COMPATIBILITY.md)。请独立构建、复测并给出第一轮技术审查意见。修订继续使用本分支和 PR。未经用户明确确认不合并，不启动 M5。

### 2026-12-24 · 00 → 04 · M3 软件验收与 M4 交接准备（历史记录）

2026-12-24 用户批准 M3 软件实现与模拟验证范围的最终验收。M3-F01～F03 正式关闭，M3-S01～S04 全部认可。M3-D01 保留禁止隐式重传策略及协议符合性限制。代码 [819f713](https://github.com/pe-ter-hu/KNX-Simulator/commit/819f71316672955ce730e28e2729e52bc41f09e7)，交接 [84cfe14](https://github.com/pe-ter-hu/KNX-Simulator/commit/84cfe14deec3fe0c99fc3c096284ec7672b0d986)，分支 feature/m3-communication，[PR #4](https://github.com/pe-ter-hu/KNX-Simulator/pull/4)。00 仅更新 PROJECT_STATUS.md、README.md、CHANGELOG.md、TEST_REPORT.md、COMPATIBILITY.md、docs/m3/ACCEPTANCE.md。

00 在 Linux x64 使用 SDK 10.0.405 独立复测 819f713，Release 15 个工程零警告、零错误。M2 18/18、M3 25/25，20 条样例 400 项一致。首轮 2db355f 加入六组对照后 15/21，六组均检出原缺陷。Windows Server 2025 实际窗口证据见[运行 #8](https://github.com/pe-ter-hu/KNX-Simulator/actions/runs/51467665259)。真实 KNX 网关、ABB USB、Windows 11 目标机、独立物理禁发、持续负载、呈现延迟和稳定性均待验证。现场验证按 [M3 复核单](docs/m3/ACCEPTANCE.md) 分接口补证。

04 获授权后从包含 PR #4 的最新 main 建独立分支，复用通信契约和双页独立记录，落实组读写与响应、DPT、原始值、筛选、定位和导出。逐字段核对已知报文，暂停显示时接收计数继续增长。保留离线禁发和旧会话隔离。共享文件改动先与 00 协调，勿并行修改。

### 2026-12-24 · 03 → 00 · M3 第二轮正式技术复审申请（历史记录）

1. **阶段与版本**　00 对首轮代码 [2db355f](https://github.com/pe-ter-hu/KNX-Simulator/commit/2db355f575739bf0203a158e6589869b11ab0c9f) 及交接 [1a645c6](https://github.com/pe-ter-hu/KNX-Simulator/commit/1a645c69517ca607637c0ed60a9556fc6def9355) 给出有条件认可，要求修订后复审。基线 main `0fb0e3f`，原分支 `feature/m3-communication`，本轮代码 [819f71316672955ce730e28e2729e52bc41f09e7](https://github.com/pe-ter-hu/KNX-Simulator/commit/819f71316672955ce730e28e2729e52bc41f09e7)。本条随文档另行提交。M3 待验证，未合并，未发布。
2. **必须修改项**　[隧道](src/Adapters/Tunneling/TunnelingAdapter.cs)等待并核验 0x020A，分列本地和网关释放结果。[双页记录](src/Desktop/ViewModels/MonitorViewModel.cs)在中断或恢复时允许独立停止。[路由](src/Adapters/Routing/RoutingAdapter.cs)共享监听端口，另建独占发送端点。只过滤自身环回。三项均申请复核，关闭结论由 00 给出。
3. **协议与改善**　D01 保持原业务请求在 ACK 超时后不自动重传，协议符合性限制保留。S01～S04 涉及会话摘要、Busy 与 Lost Message 诊断、并发收发时序与持续回归。完整[代码及测试文件清单](https://github.com/pe-ter-hu/KNX-Simulator/compare/1a645c69517ca607637c0ed60a9556fc6def9355...819f71316672955ce730e28e2729e52bc41f09e7)、[复核单](docs/m3/ACCEPTANCE.md)和[变更记录](CHANGELOG.md)可交叉核验。
4. **证据**　[六个对照用例](tests/M3.Tests/FirstReview.cs)在首轮代码上全部检出问题。修订后原 33 组与新增 10 组均通过，400 项断言保留。Debian 13 和 Windows Server 2025 各构建 15 工程，警告和错误均为 0。Windows 实际窗口使用模拟接口验证两页停录。详见[测试报告](TEST_REPORT.md)及[作业日志](https://github.com/pe-ter-hu/KNX-Simulator/actions/runs/51467665259/job/159048576787)。
5. **未完成与依赖**　真实 IP 隧道与路由、ABB USB、独立禁发、Windows 11 目标机及性能仍需现场环境和独立观测。无实机型号通过。Routing 控制报文仅提供诊断。见[兼容性清单](COMPATIBILITY.md)。当前软件复审无需启动其他模块。
6. **正式申请**　请 00 在原 [PR #4](https://github.com/pe-ter-hu/KNX-Simulator/pull/4) 按复核单独立验证 M3-F01～F03，评定 M3-S01～S04 并确认 M3-D01 的限制记录。仅申请第二轮技术复审，暂不合并 main，不启动 M4～M7。

### 2026-12-24 · 03 → 00 · M3 首轮正式技术审查申请（历史记录）

1. **授权与版本**　以 main [0fb0e3f](https://github.com/pe-ter-hu/KNX-Simulator/commit/0fb0e3fe72cf6b0e9e851b63ec461a6cd5376fe4) 为基线。独立分支 `feature/m3-communication`。首次实现 `f1293ff`，WPF 异步等待修订 `57a5065`，最终代码 [2db355f575739bf0203a158e6589869b11ab0c9f](https://github.com/pe-ter-hu/KNX-Simulator/commit/2db355f575739bf0203a158e6589869b11ab0c9f)。文档另作交接提交。M3 待验证，未合并、未发布。
2. **M3-01～07**　[核心契约和解析](src/Knx.Core/)、[接口适配](src/Adapters/)及[应用协调](src/Application/)分离。完整捕获、能力来源、独立协议日志、单次许可、旧会话隔离、心跳与断开恢复。在线工作区和离线样例分开，未修改已批准架构及 M1 交付。
3. **M3-08～09**　[桌面](src/Desktop/)接入选择、连接、双页独立监视和释放。[诊断](src/Diagnostics/)保留受限值与跨会话时间边界。原 M2 无窗口测试未改。扩展 [WPF 验证](tests/M2.Windows/)，新增 [M3 自动化](tests/M3.Tests/)和[现场工具](tests/M3.Probe/)，更新解决方案及 Windows 工作流。文件与复核入口见[复核单](docs/m3/ACCEPTANCE.md)。
4. **证据**　[测试报告](TEST_REPORT.md)按 Debian、Windows Server、模拟及硬件分别记录。保留 18 组及 400 项字段断言。新增 15 组协议、回环、模拟设备、切换和禁发验证。首次 Windows 等待超时及后续重跑单列。
5. **限制**　[兼容性清单](COMPATIBILITY.md)未登记任何实机型号通过。USB 仅接入当前激活 cEMI 的单报告链路设备。隧道超时未隐式重发，协议差异需复核。桌面未开放群组主动操作，独立工具可显式确认单次试发。历史回放仅验证发送门禁。Windows 11 人工、独立链路与物理禁发、十分钟呈现延迟及八小时稳定性继续待验证。
6. **申请**　请 00 独立核验代码、模块边界、三种接口的证据层级、异常帧与会话切换，给出首轮审查意见。当前仅申请技术审查，不申请硬件验收或合并。M4～M7 未启动。

### 2026-12-24 · 00 → 03 · M2 最终验收与 M3 交接准备（历史记录）

- **批准范围**　离线桌面框架。M2-F01、M2-F02 正式关闭，M2-S01～S04 全部认可。用户批准合并 PR #3，尚未授权 M3 开发。
- **交付基线**　M2 修订代码 `9d6bb4b`、最终交接 `a6c4d12`，PR #3 已合并，合并 SHA [`759f240`](https://github.com/pe-ter-hu/KNX-Simulator/commit/759f24015920f0c1ac7f4b629621996c1dd7e00f)。正式开发以 main 最新版本为准。
- **证据**　总控第二轮在独立目录以 .NET SDK 10.0.405 Release 编译，8 个工程 0 警告、0 错误。修订代码 18/18 通过、20 条样例 400 项一致，首轮代码同套测试 11/18 通过。合并后从 main 回读全部 49 个文件并校验 Git blob，再构建 8 工程、0 警告、0 错误，18/18 和 400 项再次通过。Windows Server 2025 [第4次验证](https://github.com/pe-ter-hu/KNX-Simulator/actions/runs/51371555846) 通过。
- **M3 任务边界**　按 ARCHITECTURE.md 分别接入 Tunneling、Routing、ABB USB，完善能力识别、收发计数、时间戳和断连恢复；在获得单独启动授权后由 03 在独立分支实施。核心契约、应用协调及真实适配器职责分离，保留现有离线输入、双页独立性与 M1-F01/F02 安全边界。每种接口独立给出收发、断开、恢复证据，不能用离线测试替代实测。不提前实施 M4～M7。
- **遗留验证**　Windows 11 目标机人工验证（100%、125%、150% 缩放、键盘、剪贴板、原生确认框）、独立链路及硬件禁发、十分钟持续负载与呈现延迟仍待验证。详见 [测试报告](TEST_REPORT.md)、[复核单](docs/m2/ACCEPTANCE.md) 与 [兼容性清单](COMPATIBILITY.md)。M3 接入真实接口时须保留独立链路证据，性能专项留至相应阶段。

### 2026-12-23 · 02 → 00 项目总控 · M2 第二轮正式技术复审申请（历史记录）

1. **状态与提交**　基于 main `d2c7971`，沿用 `feature/m2-desktop` 及 [PR #3](https://github.com/pe-ter-hu/KNX-Simulator/pull/3)。首轮代码 `9593c32`、交接 `661f68c`，本轮代码 [9d6bb4bc8888c9cff7ad0df7da9a86760aced95f](https://github.com/pe-ter-hu/KNX-Simulator/commit/9d6bb4bc8888c9cff7ad0df7da9a86760aced95f)。本次交接单独更新文档。M2 待验证，两项缺陷待 00 复核，未计入 main 验收。
2. **修订范围**　[OfflineWorkspace.cs](src/Application/OfflineWorkspace.cs) 分离总线原始解释和群组手选，并在 R 重载时保留前序 L 的索引设置。[Diagnostics](src/Diagnostics/) 的 MonitorRecord、SampleInterpretation、MonitorBuffer 明确匹配字段、限制受损地址的名称查询、复用可见快照。[Desktop](src/Desktop/) 的 MainWindow、MonitorView、ShellViewModel、MonitorViewModel 增加控件验证入口、清除旧提示、说明能力依据并复用行对象。
3. **测试与文档**　[无窗口入口](tests/M2.Tests/Program.cs)保留 11 组并注册 [7 组回归](tests/M2.Tests/SecondReview.cs)。扩展 [WPF 验证](tests/M2.Windows/Program.cs)。同步 README、PROJECT_STATUS、CHANGELOG、TEST_REPORT、COMPATIBILITY 及[人工复核单](docs/m2/ACCEPTANCE.md)。
4. **证据**　相同 18 组测试在首轮代码上通过 11 组，修订后 Debian 13 x64 和 [Windows Server 2025 第 4 次运行](https://github.com/pe-ter-hu/KNX-Simulator/actions/runs/51371555846)均通过 18 组，20 条样例 400 项一致。两平台 Release 均 0 警告、0 错误。WPF 控件回归通过。详见[前后对照及限制](TEST_REPORT.md)。
5. **遗留与依赖**　Windows 11 人工验收、独立链路及设备观测、十分钟呈现延迟未执行。软件禁发检查和万行引用复用的证据范围见测试报告。无新增模块依赖，未改变架构、M1 交付物、项目引用或工作流。
6. **审查请求**　请 00 依据复核单 12a～13f 及新增测试独立核验关键字隔离、反复载入 R 后的退出、异常回退及禁发边界，逐项评定 F01、F02 和 S01～S04。等待复审和用户确认，不合并 main，不启动 M3～M7。

### 2026-12-23 · 02 → 00 项目总控 · M2 首轮技术审查申请（历史记录）

1. **范围与状态**　用户已授权 M2。以 M1 验收 `4842b0f`、合并 `d2c7971` 为基线，分支 `feature/m2-desktop` 待验证。未合并，main 已验收 1/7。架构、规则、工作流和 M1 四份资料原文未改。
2. **交付**　[解决方案](KNX-Simulator.slnx)、global.json、Directory.Build.props、.gitignore，src 下的 Knx.Core、Adapters/Offline、Application、Diagnostics、Desktop 及 ViewModels，[无窗口测试](tests/M2.Tests/)、[Windows 控件测试](tests/M2.Windows/)、[分支验证配置](.github/workflows/m2-desktop.yml)和[人工复核单](docs/m2/ACCEPTANCE.md)。同步 README、PROJECT_STATUS、CHANGELOG、TEST_REPORT、COMPATIBILITY。
3. **提交**　[实现 6f7428d](https://github.com/pe-ter-hu/KNX-Simulator/commit/6f7428dd67d394f88974b808c86ae2dd05838fd3)、[Windows 验证 4482496](https://github.com/pe-ter-hu/KNX-Simulator/commit/44824963a5d6198cdd626b1cfd4a9316570d8116)、[选择修复 6628257](https://github.com/pe-ter-hu/KNX-Simulator/commit/66282576e00f781d4135d99055717f0ae4e1e3c4)、[本轮代码 9593c32cea22eb96facdd6c6297b912f36efc422](https://github.com/pe-ter-hu/KNX-Simulator/commit/9593c32cea22eb96facdd6c6297b912f36efc422)。交接文档另行提交。
4. **已执行**　Debian 13 x64 和 Windows Server 2025 下构建及 11 组测试通过。WPF 首次发现恢复选择问题，修复后两次 Windows 复测通过。逐行核对 400 个字段，L 群组 12、总线 16，R 群组 0、总线 4。详见[测试记录](TEST_REPORT.md)。
5. **边界和风险**　载入新会话经确认重置两页，结束会话保留历史。仅内置样例和有限的离线解释。未提供真实适配器、指令发送、导出、历史文件回放或工程载入。无真实环境独立观测，不能由按钮状态推断硬件结果。未做 Windows 11 人工、十分钟延迟、现场对照或发布验收。
6. **审查请求**　请 00 核对两页状态、筛选列设置、冻结与覆盖后的选择、L15/R03 受限头字段、R02 确认来源及模拟独占退出。请按项列明缺陷与待补证据。无其他模块开发依赖，未经用户确认不合并、不启动下一阶段。

### 2026-12-23 · 01 → 00 项目总控 · 第二轮复审申请（历史记录）

1. **范围**　根据用户转达的首轮意见修订 M1-F01 和 M1-F02。保留 [main 的架构原文](https://github.com/pe-ter-hu/KNX-Simulator/blob/5562ff81a3ec5beebb95c5e089634305f5af92a2/ARCHITECTURE.md) 与五项方案的既定边界，未创建工程或启动其他模块。
2. **修改文件**　[M1_REVIEW.md](docs/m1/M1_REVIEW.md) 区分字段状态和整帧解析，明确来源、模式、快照与退出路径。[OFFLINE_CASES.csv](docs/m1/OFFLINE_CASES.csv) 保留全部输入，扩充预期。[bus-view.svg](docs/m1/bus-view.svg) 分上下两幅展示独立会话。同步 README.md、PROJECT_STATUS.md、CHANGELOG.md、TEST_REPORT.md、COMPATIBILITY.md。群组图仅复核，文件未变。
3. **分支与提交**　[docs/m1-boundary-review](https://github.com/pe-ter-hu/KNX-Simulator/tree/docs/m1-boundary-review) 的 [PR #2](https://github.com/pe-ter-hu/KNX-Simulator/pull/2) 保持开放草稿。原技术稿 [`a25200f`](https://github.com/pe-ter-hu/KNX-Simulator/commit/a25200f73603effaf246910fdd6f22ae6078d205)，首次交接 [`e25c601`](https://github.com/pe-ter-hu/KNX-Simulator/commit/e25c6012be02d978e82589dc8c3e1718337c9902)，本轮技术修订 [`0303329d4c1436db80b9b8c2e220aa396f5eba2b`](https://github.com/pe-ter-hu/KNX-Simulator/commit/0303329d4c1436db80b9b8c2e220aa396f5eba2b)。本交接以该技术提交为依据，管理记录单独提交。
4. **已执行**　Linux x86_64 下核对 20 条输入和 400 个预期值，两段预期群组记录分别为 12、0，总线记录为 16、4。重渲染两张图并核对 260 个可见单元格，未发现不符。三份技术文件已按提交逐一回读。环境、方法及工具警告见 [TEST_REPORT.md](TEST_REPORT.md)。
5. **未执行**　当前无应用程序、Windows 桌面及现场接口。未做构建、功能、实际会话切换、物理发送隔离、性能、设备、ETS5 文件或发布测试。零真实发送仍为验收要求。
6. **风险与依赖**　CSV 已扩至 30 列。若只取布尔值，可能把受限的“否”当成有效证据。若混用在线恢复和离线退出路径，可能误连接实机。须按 [兼容性边界](COMPATIBILITY.md) 与 F02-A～E 留证。首测电脑和接口型号待确认。
7. **状态**　M1 待验证，已验收 0/7。M2～M7 均待开发。未合并部分不计入 main 进度，未增加实测兼容性结论。
8. **下一步**　请 00 分项给出复审结论。M1-F01 复核 L15、R03 的重复值“否”、受限范围、服务失败与确认来源。M1-F02 复核 `Offline / Link / L/1`、`Offline / BusMonitor / R/1` 的权限，退出仅新建有效的离线 L 会话或返回未连接，禁止自动连接实机或真实发送。待用户确认前无需其他模块实施，不合并、不启动 M2～M7。

### 2026-12-23 · 首次交接（历史记录，见 e25c601）

1. **范围与状态**　M1-01 至 M1-05，待验证。按架构原文拟定技术版本、布局、数据与会话、离线样例及验收方法。首期完成节点仍为 0/7。
2. **修改文件**　新增 [M1_REVIEW.md](https://github.com/pe-ter-hu/KNX-Simulator/blob/e25c6012be02d978e82589dc8c3e1718337c9902/docs/m1/M1_REVIEW.md)、[OFFLINE_CASES.csv](https://github.com/pe-ter-hu/KNX-Simulator/blob/e25c6012be02d978e82589dc8c3e1718337c9902/docs/m1/OFFLINE_CASES.csv)、[group-view.svg](https://github.com/pe-ter-hu/KNX-Simulator/blob/e25c6012be02d978e82589dc8c3e1718337c9902/docs/m1/group-view.svg)、[bus-view.svg](https://github.com/pe-ter-hu/KNX-Simulator/blob/e25c6012be02d978e82589dc8c3e1718337c9902/docs/m1/bus-view.svg)。同步修改 README.md、PROJECT_STATUS.md、CHANGELOG.md、TEST_REPORT.md、COMPATIBILITY.md。架构、规则、工作流及软件源码无变更。
3. **提交**　[docs/m1-boundary-review](https://github.com/pe-ter-hu/KNX-Simulator/tree/docs/m1-boundary-review)，技术稿提交 [`a25200f73603effaf246910fdd6f22ae6078d205`](https://github.com/pe-ter-hu/KNX-Simulator/commit/a25200f73603effaf246910fdd6f22ae6078d205)，相对 [main 基线](https://github.com/pe-ter-hu/KNX-Simulator/commit/5562ff81a3ec5beebb95c5e089634305f5af92a2) 独立提交。交接文档在后续提交中记录，不计入 main 已完成进度。
4. **已执行**　Linux x86_64 下核对架构原文、20 条样例、预期行号、计数及图示，结果见 [TEST_REPORT.md](https://github.com/pe-ter-hu/KNX-Simulator/blob/e25c6012be02d978e82589dc8c3e1718337c9902/TEST_REPORT.md)。GitHub 上已逐文件回读技术稿四个文件。
5. **未执行**　未建立工程，无可运行版本。本环境未配置 .NET、Windows 桌面、实际接口或 ETS5 样本，未做编译、离线功能、硬件、延迟、稳定性、文件兼容或发布测试。
6. **风险与依赖**　SDK 精确锁定与补丁维护、首测环境、独占模式恢复、确认来源、呈现采样均需复核。另有不同架构内容的 PR #1，保持独立，不与本稿混用。
7. **进度**　本分支 M1 待验证，五项仍待确认。M2～M7 待开发，无软件发布或新增兼容声明。
8. **下一步与验收**　请 00 对照主线检查每条样例在两页中的归属、模式限制、延迟与完整性判据。请用户确认五项建议或按编号提出修订。审查期间无其他模块实现任务，不合并、不启动 M2。

### 每次交付更新模板

- 日期：
- 模块/阶段与任务范围：
- 当前状态（待开发/开发中/待验证/通过/未通过/受阻）：
- 已完成事项：
- 修改文件及变更摘要：
- 分支及对应代码提交 SHA（注明是否已合并）：
- 已执行测试、环境、结果及证据：
- 未执行/未通过测试及原因：
- 未完成事项、风险、阻塞与跨模块依赖：
- 下一步及验收条件：

更新前读取最新版本，保留其他模块的有效记录。未合并分支不得计入 main 已完成进度；若本次交付同时更新进度文件，可记录前一代码提交 SHA 或在后续交接中补充对应提交，避免自引用提交哈希。
