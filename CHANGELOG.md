# 版本更新记录

## 2026-12-29 · M12 第二轮（V2.6 规划，未合并、未发布）

- 修订 M12-F01。确认、重识别、意图刷盘及最终领取共用单调时限，到界拒绝。已交付的未知结果保留未决，禁止自动重发。
- 经批准扩展逐服务能力、管理专用许可、同一接收队列、跨步骤互斥与重启保护。保留 B。A 仅有测试适配器，实物管理全部禁用。
- 诊断窗口新增独立工程地址草稿、预览和确认。工程撤销不发送。详见[第二轮交接](docs/m12/ACCEPTANCE.md)。

## 2026-12-29 · M12 本机模拟阶段（V2.6 规划，未合并、未发布）

新增工程设备诊断窗口、模拟范围扫描、编程目标和地址冲突检查、一次确认、模拟写入回读、未决意图保护、报告及 35 组专项。真实管理服务全部禁用，工程与产品格式不变。见[专项评估](docs/m12/ASSESSMENT.md)。

## 2026-12-29 · M11-F01 复审通过，用户已批准 M11 软件阶段最终验收及 PR #14 合并

- 修复同一编辑器从 v3 导入独立 v2 后，普通编辑无法保存或另存为未经确认的空 v3。已升级工程拒绝套用升级前的 v2 撤销预览。
- 新增 23 组[格式切换与落盘对照](docs/m11/ACCEPTANCE.md)和 WPF 同窗验证。未变更工程或产品库格式，未合并。

## 2026-12-29 · M11 参数与通信对象，首轮记录

- 核验同版产品原包，支持声明范围内的参数分组、原值编辑、默认恢复、条件显隐、对象启停、标志覆盖及手工多关联。新增 WPF 草稿预览，失效关联保留停用。
- 首次保存配置须明确确认升级至 .knxwork v3，原 v2 和配套资料单独存档。产品库、.knxlib 和导入证据语义不变。[审批](docs/m11/ASSESSMENT.md)及[限制与回退](docs/m11/ACCEPTANCE.md)。V2.5 为规划标识。

## 2026-12-28 · 00｜M10 软件阶段最终验收通过

用户批准 M10-01～M10-14 软件阶段最终验收，M10-F01（含 A、B 及退役清单故障）、F02、F03 全部关闭。认可 PRD-02 部分支持、DEV-03 静态预检及 P1-01、P1-02、P1-08 当前阶段成果，授权合并 [PR #13](https://github.com/pe-ter-hu/KNX-Simulator/pull/13)。本机产品目录、版本固定、冲突预检、备份及退役历史保护纳入本阶段。V2.4 仅为规划标识，未发布。

## 2026-12-28 · M10 第四轮退役记录修订，分支待复审

- F01-A 退役清单按工程快照检查。写入受阻时提示重试，重开后不能把未知历史认作空清单。查询、预览和确认分别核对手建来源，防止旧固定引用转移。
- 新增 [20 组同例对照及实窗故障路径](docs/m10/ACCEPTANCE.md)。F01-B、F02、F03 维持关闭。

## 2026-12-28 · M10 第三轮 F01 定向修订，分支待复审

- F01-A 拒绝复用本工程已用设备标识。撤销新增不会把手建资格留给恢复的导入设备。
- F01-B 撤销同步还原手建集合，工程成功保存后刷新凭据，覆盖空集合和上版恢复。
- 00 已关闭 F02、F03。保留原 535 组，新增 [19 组新旧对照及实窗验证](docs/m10/ACCEPTANCE.md)。第二轮旧凭据不能直接作为新绑定依据。

## 2026-12-28 · M10 第二轮修订，分支待复审

- F01 改用已保存的本机手建记录或可复核的原工程关联，消除备注和型号修改引起的误绑定。
- F02 换版核对硬件映射、介质、程序引用和未建模结构，拒绝时保留原绑定。
- F03 从静态字段复算应用摘要和定义指纹，阻止异常备份覆盖及同键冲突。首轮非空库缺少新证据，升级前请阅读[旧库处理及回退](docs/m10/ACCEPTANCE.md)。

## 2026-12-28 · M10 产品数据库，分支待审

[PR #13](https://github.com/pe-ter-hu/KNX-Simulator/pull/13) 增加本机厂家目录、Unicode 检索、静态对象与参数资料、产品预览、版本冲突保护、固定工程引用、备份恢复和桌面入口。沿用 M6 归档边界及 M9 应用和引用证据。V2.4 未发布，未合并至主线。详见[证据与限制](docs/m10/ACCEPTANCE.md)。

## 2026-12-28 · 00｜M9 软件阶段最终验收通过

[PR #12](https://github.com/pe-ter-hu/KNX-Simulator/pull/12) · M9 工程导入扩展通过软件阶段验收，F01～F05 关闭。PRJ-06 部分支持，V2.3 仅作规划标识，未发布。

## 2026-12-28 · M9 第三轮定向修订（PR #12，未合并、未发布）

- 修正 F03 同定义长短引用的通信覆盖属性比较。保留来源证据，报告列出双方原值和冲突原因。M6 标记不完整，M8 拒绝匹配，M9 跳过歧义关联。合法完整、唯一和等价引用仍可转换。
- [六项对照和 60 组专项](docs/m9/ACCEPTANCE.md)覆盖标志、继承、其他属性与混合场景。既有工程不会自动改写。

## 2026-12-28 · M9 第二轮修订（PR #12，未合并、未发布）

- 阻止跨安装和跨工程引用。静态关联须有一致的应用版本证据。M6 与 M9 同时核对短引用和合法展开，存在多个不一致候选时列出冲突。
- 非法或矛盾的接口、耦合器标志不再按普通设备导入。预览与保存报告逐项说明跳过的设备位置、线路、产品、应用和对象关系。去重后的关联与位置分别计数。
- [五项新旧对照](docs/m9/ACCEPTANCE.md)和[新增 78 组测试](TEST_REPORT.md)已提交复审。沿用 M8 v2 格式。

## 2026-12-28 · M9 工程导入扩展送审（V2.3 规划，未合并、未发布）

- 工程管理增加 ETS 预览、取消、来源到本地身份对照、冲突提示和确认新建。保留独立差异记录和 M8 文件格式。只读入口、驱动及发送路径不变。
- 修复 Windows 进度条默认回写只读属性的问题，补充未知构建提示、错层位置和非三级范围检查。[首轮交接](docs/m9/ACCEPTANCE.md)及[测试结果](TEST_REPORT.md)。

## 2026-12-28 · 00｜M8 软件阶段最终验收通过

[PR #11](https://github.com/pe-ter-hu/KNX-Simulator/pull/11) · 工程管理软件阶段验收通过，F01～F05 关闭。V2.2 为规划标识，未正式发布。

## 2026-12-27 · M8 第二轮送审，未合并、未发布

- F01 重复保存保留有效备份，继续检查外部修改及迁移备份。F02 校验编辑来源并拒绝过期节点。F03 同名位置、上级、预览和引用显示稳定标识。
- F04 拒绝孤立 UTF-16 代理项。F05 v1、v2 仅接受正式对象类型名。新增[缺陷对照及边界用例](tests/M6.Tests/EngineeringRevision.cs)、同名移动实窗操作，补齐 M6 异常测试的双页就绪检查。

## 2026-12-27 · M8 分支送审，未合并、未发布

- 本地工程支持建筑、空间、拓扑、设备、三级组地址和工程信息编辑。改址与换房保留实例 ID，删除、换型及引用冲突先检查。变更预览确认后可撤销。
- 引入版本化 .knxwork、同目录安全替换、上版备份、恢复副本及合成旧格式迁移。拒绝覆盖外部改动、无关备份或非法数据。
- 增加 WPF 工程管理窗口和 M6 只读来源核对。双页索引随工程切换，历史冻结。修正模拟测试在会话就绪前开始记录的竞态，只改测试等待条件。[复测与回退](docs/m8/ACCEPTANCE.md)。

## 2026-12-27 · 调整执行顺序（仅文档，未发布）

M6 最终验收、授权合并及主线复核通过后，00 直接交接 09｜M8 工程管理。M8～M23 依次开发和验收，M13 后保留 ETS5 核心专项复核。M23 阶段验收、合并及主线复核通过后，07｜M7 做全系统集成测试，08 集中排查与修复，07 再做完整回归及发布验收。发现问题可在 07 与 08 间循环。全部发布条件满足并取得发布批准后，才正式打包并发布 Windows x64 EXE。保留原规划版本及全部验收要求。下方旧交接安排仅记当时决策，现行规则见[长期路线](DEVELOPMENT_ROADMAP.md)。

## 2026-12-27 · M6 软件阶段最终验收（未发布）

2026-12-27，用户批准 M6-01～M6-12 软件阶段最终验收及 [PR #9](https://github.com/pe-ter-hu/KNX-Simulator/pull/9) 合并。关闭 M6-F01～F03，认可 M6-S01～S02。PRJ-01、PRD-01、OFF-05 仅在已验证软件范围内通过。 基线 6f94427，分支 feature/m6-ets-parser，最终代码 [e0572e6](https://github.com/pe-ter-hu/KNX-Simulator/commit/e0572e6ff1e6b11459750df5e4b1ba08bcc3a4d0)，交接 [413844b](https://github.com/pe-ter-hu/KNX-Simulator/commit/413844b5b23b3d1074eb7aec05e6c926da3a8dde)。[00 第二轮独立复审](https://github.com/pe-ter-hu/KNX-Simulator/pull/9#pullrequestreview-6520259898)通过。

## 2026-12-27 · M6 第二轮技术复审申请（未合并）

- [e0572e6](https://github.com/pe-ter-hu/KNX-Simulator/commit/e0572e6ff1e6b11459750df5e4b1ba08bcc3a4d0) 校验工程信息唯一性和安装路径。设备内长短对象引用缺少独立身份时拒绝歧义。
- 独立产品补充关联前核对已有应用版本和静态对象。冲突保留原值、候选、来源及提示，手选撤销恢复捕获时的判断。
- 区分“密码键盘”等业务名称和凭据标记。导出疑似敏感内容时提示字段并保护已有文件，历史格式不变。
- 增加 25 组回归、实窗检查和可选公开样本摘要与字段核验。[第二轮材料](docs/m6/SECOND_REVIEW.md)记录三轮对照与待验边界。

## 2026-12-27 · M6 首轮技术审查申请（未合并）

- [6a93732](https://github.com/pe-ter-hu/KNX-Simulator/commit/6a9373204fe9bb3b276b166437468f559f692c3d) 增加工程与产品文件的受限只读加载、实例与定义分离、组地址和物理地址查询、对象及 DPT 来源。按 P1-01、P1-02 保留身份、版本和切换边界。未改 Knx.Core、适配器或发送策略。
- WPF 增加导入、进度、取消、卸载及错误提示。群组导出增加五项工程字段，总线含工程注释时写 v3，继续读取 v1/v2。回退与数据保护见[M6 复核单](docs/m6/ACCEPTANCE.md)。
- 解决方案增加 Knx.Projects 与 M6.Tests，纳入 42 组专项及 Windows 实窗检查。两份公开样本仅本地只读核对，分开记录[测试证据](TEST_REPORT.md)。

## 2026-12-27 · M5 软件阶段最终验收通过（未发布）

2026-12-27，用户批准 M5-01～M5-12 软件阶段最终验收及 [PR #8](https://github.com/pe-ter-hu/KNX-Simulator/pull/8) 合并。M5-F01～M5-F04 全部关闭，M5-S01～M5-S03 全部认可。最终程序 [3ecd17a](https://github.com/pe-ter-hu/KNX-Simulator/commit/3ecd17ab5be2f4dff9ac61e9b23c505c5b5455f6)，专项交接 [03730c6](https://github.com/pe-ter-hu/KNX-Simulator/commit/03730c619229e115f3e700a001c1f625af0e1267)。[第三轮正式复审](https://github.com/pe-ter-hu/KNX-Simulator/pull/8#pullrequestreview-6518725585)通过。保留 M3-D01 禁止隐式重传、M4 双向唯一关联及方向校验。旧 v2 无标记的连续前缀须结合原采集日志核验。同一会话清除前存在尾部缺口时，清除后的关联可能仍为证据不足，继续观察。软硬件边界见[兼容性清单](COMPATIBILITY.md)。

## 2026-12-27 · M5 第三轮修订（送审时记录）

- [3ecd17a](https://github.com/pe-ter-hu/KNX-Simulator/commit/3ecd17ab5be2f4dff9ac61e9b23c505c5b5455f6) 修订 F02。已知队列丢弃使受影响的关联失效，当前页面提示缺口，保存、断开后导出和重存保留部分标志。未改变 v2 布局。[旧文件判定限制](COMPATIBILITY.md)。
- 修订 F04。普通总线缓存按留存会话隔离缺口。同接口重连与更换接口后，完整的新会话可独立判定。未清除旧记录，未放松原有双向唯一和方向检查。
- 新增 14 组回归及实际 WPF 尾弃验证。[对照记录](docs/m5/THIRD_REVIEW.md)及[最终代码测试](TEST_REPORT.md)。保留 M3-D01、既有适配器能力和硬件待验证项。

## 2026-12-27 · M5 第二轮修订（待验证，未发布）

- F01 在释放和恢复期间保留两页最新记录意图，独占临时暂停群组分发。
- F02 修正历史截尾、漏录和多次保存后误判唯一关联。新写入 `.knxbus` v2，保守读取 v1。单帧证据仍可查看。
- F03 修正撤销手选后的来源及回放群组 CSV/JSON 原始序号。S01 按原会话和目标隔离手选，S02 补充未知方向、受限状态和缺口提示。
- [5ae0dce](https://github.com/pe-ter-hu/KNX-Simulator/commit/5ae0dce6fa55bd691c579c7d476b543cda207bdd) 新增 15 组回归与 Windows 实窗步骤。[原版对照](docs/m5/SECOND_REVIEW.md)和 [S03 模拟负载记录](TEST_REPORT.md)供独立复核。保留 M3-D01 与 M4 双向唯一及方向校验。

## 2026-12-26 · M5 总线诊断（待验证，未发布）

- 复用在线维护循环，增加独占确认、失败回退和重开校验。三个实际适配器仍限链路。补充 TP1 短确认、异常统计、诊断筛选、列与定位。
- 增加总线 v1 全量或筛选留存、校验导入与离线回放。[bc7e6ad](https://github.com/pe-ter-hu/KNX-Simulator/commit/bc7e6adcba5fe077b141cfb08d8abe5ebb06b2cc) 保留筛选缺口及样例索引范围，显式筛选后重存保留该限制。首轮审查另发现未完整回放等路径仍会误判，见上方 F02。补充 12 组测试、WPF 窗口脚本及 Windows 工作流。
- M1 样例、M3 发送授权及隐式重传限制、M4 群组导出格式和原 92 组测试保留。见[审查步骤](docs/m5/ACCEPTANCE.md)。

## 2026-12-26 — 长期计划补充及 M4 软件阶段验收

PR #7 已合入 cee7e94。2026-12-26，用户批准 M4-01～12 软件阶段最终验收，关闭 M4-F01、M4-F02，认可 M4-S01～S04。保留 M3-D01、实物网关、ABB USB、Windows 11 目标机、独立物理禁发、持续负载、呈现延迟及八小时长稳待验项。 同步对标证据，未发布软件。

## 2026-12-24 — M4 第二轮技术复审（待验证，未发布）

- [PR #5](https://github.com/pe-ter-hu/KNX-Simulator/pull/5) 首轮有条件认可。[c065289](https://github.com/pe-ter-hu/KNX-Simulator/commit/c06528996f7a994b879b6a767168f3df9080d386) 仅在原开发分支同步 main 的长期规划 [d1e6b54](https://github.com/pe-ter-hu/KNX-Simulator/commit/d1e6b548d2294f4cbc499e19cb5c12b2c802c175)，保留首轮交接。架构、模块依赖、通信契约及 M1 样例未改。
- [9dae849](https://github.com/pe-ter-hu/KNX-Simulator/commit/9dae8492e2500df89e61957e206f5919322ec85d) 修订 M4-F01、F02。总线留存双向检查候选，要求请求 TX、确认 RX。重复帧、原始方向、编号和确认自身状态保留。歧义、证据缺口、未知或矛盾方向均不建立确定关联。
- M4-S01～S04 分列诊断原因，切回群组时刷新提示。锁外核对有界快照，复用最近一次同版本查询。新增 26 组无窗口回归及独立窗口脚本，保留原 66 组。两地各 92/92，详见[实测及开销](docs/m4/CONFIRMATION_REVIEW.md)。仅申请复审，关闭和验收结论待 00 与用户确认。

## 2026-12-24 — 长期规划 V1.0（仅文档，无产品发布）

- 正式引用总体架构、阶段路线和首期实施计划。保留 M1～M7 全部原要求，记录当时的交接规则（已由 2026-12-27 调整取代）及 M8～M23 依赖和验收。
- 更新 ETS5 对标、兼容风险映射、协作与验证规则。未改变产品实现、自动化测试或 M4 验收状态。

## 2026-12-24 — 总体架构与三阶段计划补充（文档送审）

- 保留立项原文和 PR #6 的 M1～M23 路线。新增[长期开发计划](DEVELOPMENT_PLAN.md)，记录当时的按需复核与交接规则（顺序已更新）。
- 补齐工程、事件与扩展边界、核心变更审批、逐项对标证据及故障和回退测试。只更新文档，未改变产品、技术栈或 M4 验收结论。

- 2026-12-26 复用 PR #7，补充主机直发 TP 的 MQTT 验收、五类状态区分、画布数据转换、持续兼容审查和 00 唯一调度。与 PR #5 分开记录交接。

软件版本按 [ARCHITECTURE.md](ARCHITECTURE.md) 的规划节点管理；规划版本不代表实际发行版本。

## 2026-12-24 — M4 群组监视器第一轮送审（待验证，未发布）

[PR #5](https://github.com/pe-ter-hu/KNX-Simulator/pull/5) 从 [M3 验收基线](https://github.com/pe-ter-hu/KNX-Simulator/commit/3a73a2f772f6de234f602d74eda76a80d25af200) 开发。变更仅在 `feature/m4-group-monitor`。复测步骤见[复核单](docs/m4/ACCEPTANCE.md)。

- [M4-01～03](https://github.com/pe-ter-hu/KNX-Simulator/commit/7d0bc709112669d758f7c162348807f14c5f15d9) 校验三类组业务及负载。统一 1.001、5.001、5.010 编解码，按会话隔离手选并保留原始解释，沿用只读索引输入。
- [M4-04～06](https://github.com/pe-ter-hu/KNX-Simulator/commit/90da3f7b1deaec8edff69b4a7a619cd1ec738fab) 将筛选匹配移出记录追加锁。增加序号定位、时间差、丢弃诊断、全部留存和筛选快照导出。CSV、JSON 输出在后台执行。
- [M4-07～10](https://github.com/pe-ter-hu/KNX-Simulator/commit/e54f81ee3e0072e49a3cb323c9f53d0f2ce620e4) 接入 WPF 群组详情、参数带入、读写预览、二次确认和会话复核。加入 M4 无窗口工程与实际窗口验证。复用通信引擎，保留 M3-D01。
- [M4-10～11](https://github.com/pe-ter-hu/KNX-Simulator/commit/c9b2095c6ed0729d1f3aa3b5c1d416719911904f) 修正无工程时本机写入丢失 DPT 的情况。相同 APDU 可来自不同类型，按单笔请求保留。仅引用唯一匹配的链路确认，重置过期界面提示，补测慢速界面及会话隔离。
- M4-12 在[统一交接](PROJECT_STATUS.md)登记首轮申请。两平台均通过 66 组自动化，Windows 实际窗口单列。实物接口、目标机、物理禁发和专项性能无验收结论。

## 2026-12-24 — M3 软件阶段验收（未发布）

[PR #4](https://github.com/pe-ter-hu/KNX-Simulator/pull/4) 2026-12-24 用户批准 M3 软件实现与模拟验证范围的最终验收。M3-F01～F03 正式关闭，M3-S01～S04 全部认可。M3-D01 保留禁止隐式重传策略及协议符合性限制。真实 KNX 网关、ABB USB、Windows 11 目标机、独立物理禁发、持续负载、呈现延迟和稳定性均待验证。仅准备 M4 交接。

## 2026-12-24 — M3 第二轮技术复审（历史记录）

[首轮交接](https://github.com/pe-ter-hu/KNX-Simulator/commit/1a645c69517ca607637c0ed60a9556fc6def9355) 后，00 对 [PR #4](https://github.com/pe-ter-hu/KNX-Simulator/pull/4) 给出有条件认可。[本轮代码 819f713](https://github.com/pe-ter-hu/KNX-Simulator/commit/819f71316672955ce730e28e2729e52bc41f09e7) 继续使用 `feature/m3-communication`。

- M3-F01 主动断开后在 1 秒总期限内校验断开响应。区分本地资源释放、对端发起、网关确认、非零状态、超时与通信异常。
- M3-F02 中断及恢复期间，两页分别保留已开启的记录意图并允许停止。恢复后仅继续仍开启且接口能力允许的记录。
- M3-F03 分离 Routing 共享监听端口和独占发送端口。同机其他程序以相同地址、端口或相同内容发送的合法指示仍可记录。
- M3-D01 维持 ACK 超时停止该通道、交付未知、原业务请求不重传的策略。与同序号重传流程的差异继续保留，未经用户批准不调整。
- M3-S01～S04 保留最近八个已结束会话的摘要，识别 Busy 与 Lost Message 诊断，统一并发收发的取时和编号，解除 Windows 回归对指定分支名的依赖。
- 增加 10 组测试并扩展实际 WPF 窗口检查。原 33 组和 400 项字段断言保留。见[修订前后对照](TEST_REPORT.md)及[复核单](docs/m3/ACCEPTANCE.md)。

## 2026-12-24 — M3 独立通信引擎首轮送审（分支待验证，未发布）

- `feature/m3-communication` 从 `0fb0e3f` 开发。[首轮代码](https://github.com/pe-ter-hu/KNX-Simulator/commit/f1293ff5eed941a7a85a6fed6fd8dbc3ce5531f9)加入 Tunneling、Routing、USB 及 Windows HID、统一校验、在线工作区与双监视器接入。离线输入隔离，原 M2 测试和 M1 样例保留。
- [异步修订](https://github.com/pe-ter-hu/KNX-Simulator/commit/57a50651fdd44c963ea86807e3888485f376dec1)修正 Windows 窗口验证中阻塞等待的问题。关闭窗口时等待释放，不在界面线程同步等待在线任务。
- [最终代码](https://github.com/pe-ter-hu/KNX-Simulator/commit/2db355f575739bf0203a158e6589869b11ab0c9f)在隧道应答前保留收到的原始交付，拒绝失效隧道及 USB 的后续发送，增加原端口回收及离线切换测试。
- 解决方案共 15 个工程。新增无 WPF 的自动化与交互式现场工具。Windows 自动化不执行真实硬件试发。实测边界详见[测试报告](TEST_REPORT.md)与[复核单](docs/m3/ACCEPTANCE.md)。M4～M7 未启动。

## 2026-12-24 — M2 最终验收（未发布）

- 00 第二轮复审通过，用户批准当前离线桌面框架范围及 [PR #3](https://github.com/pe-ter-hu/KNX-Simulator/pull/3) 合并。M2-F01、M2-F02 正式关闭，M2-S01～S04 全部认可。
- 总控独立复测 8 个工程 Release 编译 0 警告、0 错误，18 组通过、400 项字段一致。Windows 第4次验证成功，目标机、独立链路与性能验证仍待执行。
- 保留原架构、M1 原始交付与测试历史，M3 交接准备完成但未启动。

## 2026-12-23 — M2 首轮意见修订，申请第二轮复审（未发布）

- [PR #3](https://github.com/pe-ter-hu/KNX-Simulator/pull/3) 在 `feature/m2-desktop` 由首轮交接 `661f68c` 继续修订，代码 [9d6bb4b](https://github.com/pe-ter-hu/KNX-Simulator/commit/9d6bb4bc8888c9cff7ad0df7da9a86760aced95f)。M2 待验证。
- **M2-F01**　分离总线样例解释和群组手选覆盖。关键字提示和[复核单](docs/m2/ACCEPTANCE.md)明确检索字段。勾选索引时，手选前后及撤销后的总线 `5.001` 查询始终只返回 L05、L08、L09。
- **M2-F02**　首次从 L 进入 R 时保存 L 的索引设置。重复载入 R 仍可退出到新的 L。取消保留原状态，结束会话清除恢复配置，直接 R 或前序 L 失效则退出到未连接。
- **M2-S01～S04**　重选时清除过期提示，受限地址只供数值查询，补充[能力证据及限制](COMPATIBILITY.md)。复用未变的可见快照及行视图模型，内容变化时仍需扫描和更新列表。
- 保留原 11 组和 400 项断言，新增 7 组独立回归，扩展实际窗口验证。[Windows 第 4 次运行](https://github.com/pe-ter-hu/KNX-Simulator/actions/runs/51371555846)通过。Windows 11 人工、独立链路与持续负载验证待补，详见[测试报告](TEST_REPORT.md)。

## 2026-12-23 — M2 桌面框架首轮送审（历史记录，未发布）

- [PR #3](https://github.com/pe-ter-hu/KNX-Simulator/pull/3) 在 `feature/m2-desktop` 建立 C# 14、SDK 10.0.405、WPF、MVVM 解决方案。应用协调、核心契约、离线适配、诊断、桌面及测试分开构建。
- 新增中文工作区、独立双页记录和暂停快照、环形缓存、组合筛选、列显隐、拖动调宽、详情、原始 HEX 和分项计数。离线 L 和模拟独占 R 按输入字段及实收字节分发。正向与变异用例分开验证，预期列仅供测试。
- 修复首轮 Windows 自动化发现的恢复后丢失选择问题。按捕获键恢复选中行，切页保留选择，记录覆盖则清除并提示。调整窄窗口的工具栏和渲染底色。
- 增加两套自动化测试、分支 Windows 验证、[人工复核单](docs/m2/ACCEPTANCE.md)及[测试记录](TEST_REPORT.md)。首轮代码 `9593c32` 的构建、11 组无窗口测试和 WPF 自动化通过。Windows 11 目标机及独立链路证据待补。
- M2 待验证。未修改 ARCHITECTURE.md 与 M1 原始交付物，未启动 M3～M7，未合并 main。

## 2026-12-23 — M1 最终验收（未发布）

- 00 复审通过 [PR #2](https://github.com/pe-ter-hu/KNX-Simulator/pull/2) 的 `e77f242`。M1-01～M1-05 推荐方案全部获用户批准，M1-F01、M1-F02 正式关闭。
- 核准 20 条样例、两张布局图及验收口径。架构原文未改，尚无软件或硬件测试结果。M2 未启动。

## 2026-12-23 — M1 首轮意见修订，提交第二轮复审（未发布）

- [PR #2](https://github.com/pe-ter-hu/KNX-Simulator/pull/2) 沿用 `docs/m1-boundary-review`。首稿 [`a25200f`](https://github.com/pe-ter-hu/KNX-Simulator/commit/a25200f73603effaf246910fdd6f22ae6078d205)、首次交接 [`e25c601`](https://github.com/pe-ter-hu/KNX-Simulator/commit/e25c6012be02d978e82589dc8c3e1718337c9902)，本轮技术修订 [`0303329`](https://github.com/pe-ter-hu/KNX-Simulator/commit/0303329d4c1436db80b9b8c2e220aa396f5eba2b)。M1 待验证，五项决定仍待确认。
- **M1-F01**　[技术方案](docs/m1/M1_REVIEW.md) 区分整帧解析范围和各字段状态。L15、R03 保留重复值“否”和受限头字段，服务解析失败。链路确认、物理 ACK 分列，R02 单独记为短确认。
- **M1-F02**　L、R 来源均为 Offline，分别使用 Link 和 BusMonitor。R 只模拟视图独占。退出只返回有效的离线 L 或未连接，不自动连接真实接口。离线与历史回放均无物理发送通道。新增 F02-A～E 的操作限制与验收预期。
- [样例表](docs/m1/OFFLINE_CASES.csv) 保留 20 条输入，末尾新增 10 列断言。按列名读取，首稿按固定 20 列读取的核对工具需适配 30 列。[总线图](docs/m1/bus-view.svg) 分别展示 L15 与 R03。[群组图](docs/m1/group-view.svg) 仅重新渲染核对，文件未改。
- 同步项目入口、进度交接、[测试记录](TEST_REPORT.md) 和[兼容性边界](COMPATIBILITY.md)。本轮仅静态复核。未修改架构原文，未合并 main，未启动后续模块。

## 2026-12-23 — M1 技术方案提请审查（未发布）

- `docs/m1-boundary-review` 分支的 [`a25200f`](https://github.com/pe-ter-hu/KNX-Simulator/commit/a25200f73603effaf246910fdd6f22ae6078d205) 新增 [M1-01～M1-05 审查稿](https://github.com/pe-ter-hu/KNX-Simulator/blob/a25200f73603effaf246910fdd6f22ae6078d205/docs/m1/M1_REVIEW.md)、两幅静态布局图和 [20 条离线样例及预期](https://github.com/pe-ter-hu/KNX-Simulator/blob/a25200f73603effaf246910fdd6f22ae6078d205/docs/m1/OFFLINE_CASES.csv)。
- 建议使用 .NET 10 LTS SDK 10.0.405、Windows 11 专业版 25H2 x64 首测。列出两页操作、报文字段、会话、能力、确认层级和覆盖计数。保留既定的首轮延迟与完整性目标。
- 同步更新 README.md、PROJECT_STATUS.md、TEST_REPORT.md 与 COMPATIBILITY.md。只核对设计资料，尚无功能测试或硬件实测结论。M1 待验证，未实施 M2～M7，未改架构原文。

## 2026-12-23 — 多对话开发工作流初始化（非软件发布）

- 新增 CHAT_WORKFLOW.md，定义总控及模块对话分工、启动指令、交接格式和并行修改约束。
- 更新 README.md 文档索引及 AGENTS.md，纳入多对话协作规则。
- 更新 PROJECT_STATUS.md，建立统一交接记录及每次交付更新模板。
- 未修改软件源码，未执行软件构建或功能测试。

## 2026-12-23 — 立项文档初始化（非软件发布）

- 修改 README.md，建立统一项目入口及文档索引。
- 原样保存用户提供的开发架构与计划至 ARCHITECTURE.md。
- 建立 AGENTS.md、PROJECT_STATUS.md、CHANGELOG.md、TEST_REPORT.md、COMPATIBILITY.md。
- 保留原 .gitignore，不迁移旧代码、不生成软件源码。
- M1～M7 及长期规划功能初始化为待开发。
- 未进行软件编译、离线功能验证或硬件实测，未发布 EXE。

后续每次交付记录日期、实际软件版本或提交、变更内容、受影响模块、测试结果及已知限制。
