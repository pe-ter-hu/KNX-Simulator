# 项目开发进度

更新时间：2026-12-23

- 项目状态：M1 技术架构与边界确认通过（[PR #2](https://github.com/pe-ter-hu/KNX-Simulator/pull/2)）。已授权 02 在独立分支实施 M2，现提交 [PR #3](https://github.com/pe-ter-hu/KNX-Simulator/pull/3) 审查。
- 规划版本：V2.0～V3.0；当前软件版本：未发布。
- 第一阶段：1/7 个里程碑通过（按节点计约 14.3%，仅计设计验收）。
- 下一步：由 00 审查 M2，按复核单补齐目标机证据。分支未合并，M3～M7 待开发。

## 第一阶段里程碑

| 节点 | 工作内容 | 验收依据 | 状态 |
|---|---|---|---|
| M1 | 固定技术版本、界面布局、报文字段、会话状态和测试样例 | 同一批离线样例明确两种视图预期记录 | 通过 |
| M2 | 桌面框架、工作区、接口选择、工具栏、详情和离线输入 | 无硬件验证暂停、恢复、停止、清除、筛选与列显示 | 待验证 |
| M3 | 隧道、路由、ABB USB、收发计数、时间戳和断连处理 | 每种接口独立给出收发、断开和恢复证据 | 待开发 |
| M4 | 群组读写响应、DPT、原始值、定位和导出 | 已知报文逐字段核对，暂停时接收计数仍增长 | 待开发 |
| M5 | 总线监视、能力识别、独占切换、原始帧、异常和回放 | 支持接口核对原始字节，其他接口明确限制 | 待开发 |
| M6 | 工程与产品文件只读解析及索引关联 | 正常、空工程、缺地址、冲突、损坏和加密场景核对 | 待开发 |
| M7 | Windows x64 集成、性能、现场对照、长时间运行与发布 | 候选 EXE、兼容清单、测试结果、限制和版本记录齐全 | 待开发 |

## 长期路线

| 规划版本 | 目标 | 状态 |
|---|---|---|
| V2.0 | 桌面框架、独立通信、群组监视器 | 待开发 |
| V2.1 | 总线监视器、记录、过滤、回放、统计及首期只读文件联动 | 待开发 |
| V2.2 | 工程管理、建筑、拓扑和组地址编辑 | 待开发 |
| V2.3 | ETS5 工程导入扩展 | 待开发 |
| V2.4 | 产品数据库管理 | 待开发 |
| V2.5 | 参数与通信对象 | 待开发 |
| V2.6 | 设备诊断、线路扫描、物理地址管理 | 待开发 |
| V2.7 | 应用程序与参数下载 | 待开发 |
| V2.8 | 设备模拟、自动反馈、MQTT、局域网手机端 | 待开发 |
| V2.9 | 自动化测试、数据库检查、报告 | 待开发 |
| V3.0 | KNX Secure、多厂家扩展 | 待开发 |

## M1 最终验收决定

2026-12-23，00 项目总控第二轮复审通过。M1-01～M1-05 推荐方案全部获用户批准，M1-F01、M1-F02 正式关闭。详见 [已批准方案](docs/m1/M1_REVIEW.md) 和 [静态核对记录](TEST_REPORT.md)。

- [x] M1-01　采用 .NET 10 LTS SDK 10.0.405，Windows 11 专业版 25H2 x64 首测。
- [x] M1-02　确认两种监视器界面布局及操作行为。
- [x] M1-03　固定统一报文模型、字段、会话状态和接口能力描述。
- [x] M1-04　确定离线样例和两种视图的期望记录。
- [x] M1-05　确定延迟测量方法及首轮验收目标。

## 当前限制与遗留事项

M2 在 `feature/m2-desktop` 的离线框架已构建并执行自动化验证。Windows 11 目标机显示、键盘、剪贴板和独立链路观察待核实。暂不声明性能、发布或硬件兼容。首测电脑、接口型号及固件待落实。具体技术方案、验收方法和交付边界以 [ARCHITECTURE.md](ARCHITECTURE.md) 为准。

## 多对话统一交接记录

工作流见 [CHAT_WORKFLOW.md](CHAT_WORKFLOW.md)。本节记录实际开发交付，不将文档准备视为软件功能完成。

| 日期 | 模块/阶段 | 已完成事项 | 修改文件 | 分支及对应提交 | 测试结果与证据 | 遗留问题/阻塞 | 下一步 |
|---|---|---|---|---|---|---|---|
| 2026-12-23 | 项目管理（非软件开发） | 建立多对话分工及交接规则 | CHAT_WORKFLOW.md | main / 本次多文件文档提交（以 GitHub 提交历史为准） | 软件测试未执行；仅文档变更 | ChatGPT 项目聊天需用户建立；M1 未开始 | 启动 M1 边界确认 |
| 2026-12-23 | 01 · M1-01～05 | 技术审查稿、两张静态图及 20 条样例 | docs/m1/ 与五份根文档 | `docs/m1-boundary-review` / [`a25200f`](https://github.com/pe-ter-hu/KNX-Simulator/commit/a25200f73603effaf246910fdd6f22ae6078d205)（方案提交，未合并） | [首稿资料核对](https://github.com/pe-ter-hu/KNX-Simulator/blob/e25c6012be02d978e82589dc8c3e1718337c9902/TEST_REPORT.md)，未执行软件测试 | 首轮有条件认可 | 修订 M1-F01 和 M1-F02 后复审 |
| 2026-12-23 | 01 · M1-F01、M1-F02 | 异常字段状态及离线独占模拟边界，提交第二轮复审 | M1_REVIEW.md、OFFLINE_CASES.csv、bus-view.svg 及五份根文档 | `docs/m1-boundary-review` / [`0303329`](https://github.com/pe-ter-hu/KNX-Simulator/commit/0303329d4c1436db80b9b8c2e220aa396f5eba2b)（技术修订，未合并） | [20 条静态核对与图示记录](TEST_REPORT.md)，未执行软件测试 | 00 复审与用户确认待完成 | 仅复审，M1 待验证 |
| 2026-12-23 | 00 · M1 最终验收 | 五项通过，两项关闭，核准交接 | README、进度、变更、测试、兼容及方案状态 | docs/m1-boundary-review / [PR #2](https://github.com/pe-ter-hu/KNX-Simulator/pull/2)，验收依据 `e77f242` | [静态复审](TEST_REPORT.md)，未运行软件 | 无设计阻塞，实机与性能待验证 | 等待单独授权，未启动 M2 |
| 2026-12-23 | 02 · M2 桌面 UI 框架 | 解决方案、双页交互、离线会话、自动化测试与人工复核单 | 根工程配置、src、tests、.github/workflows、docs/m2、五份管理文档 | feature/m2-desktop / [9593c32](https://github.com/pe-ter-hu/KNX-Simulator/commit/9593c32cea22eb96facdd6c6297b912f36efc422)，[PR #3](https://github.com/pe-ter-hu/KNX-Simulator/pull/3) 未合并 | [11 组离线测试及 WPF 回归](TEST_REPORT.md) | Windows 11 人工与独立链路证据待补 | 00 审查，待验证 |

### 2026-12-23 · 02 → 00 项目总控 · M2 技术审查申请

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
