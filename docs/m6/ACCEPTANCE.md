# M6 工程与产品只读解析 · 软件阶段最终验收

## 00 总控 · M6 软件阶段最终验收通过

2026-12-27，用户批准 M6-01～M6-12 软件阶段最终验收及 [PR #9](https://github.com/pe-ter-hu/KNX-Simulator/pull/9) 合并。关闭 M6-F01～F03，认可 M6-S01～S02。PRJ-01、PRD-01、OFF-05 仅在已验证软件范围内通过。

基线 6f94427，分支 feature/m6-ets-parser，最终代码 [e0572e6](https://github.com/pe-ter-hu/KNX-Simulator/commit/e0572e6ff1e6b11459750df5e4b1ba08bcc3a4d0)，交接 [413844b](https://github.com/pe-ter-hu/KNX-Simulator/commit/413844b5b23b3d1074eb7aec05e6c926da3a8dde)。[00 第二轮独立复审](https://github.com/pe-ter-hu/KNX-Simulator/pull/9#pullrequestreview-6520259898)通过。

P1-01 认可只读身份映射，M8 仍需验证可编辑工程的持久身份。P1-02 版本与切换保护通过。限已测文件与静态对象，配套多版本实样待补。中英文混合名称如“Password keypad面板”可能被拒绝导出。保留 v3 旧程序不可读、旧 v2 缺口及同会话清除观察、M3-D01 禁止隐式重传。Windows 11 目标机、原生选择框、实物网关及 ABB USB、独占与恢复、物理 ACK、反馈、独立禁发、真实负载、T2/P95/P99 和八小时长稳仍待验证。

## 第二轮送审记录（历史）

2026-12-27，[首轮审查](https://github.com/pe-ter-hu/KNX-Simulator/pull/9#pullrequestreview-6519848865)有条件认可。[修订代码 e0572e6](https://github.com/pe-ter-hu/KNX-Simulator/commit/e0572e6ff1e6b11459750df5e4b1ba08bcc3a4d0) 和[第二轮记录](SECOND_REVIEW.md)提请 00 复审。19 工程零警告零错误，原 175 组及新增 25 组全部通过，公开样本核对、Windows 实窗及持续输入分列。M6 待验证，未合并。

首轮基线记录如下。分支 `feature/m6-ets-parser`，起点 [6f94427](https://github.com/pe-ter-hu/KNX-Simulator/commit/6f94427d1e79318687f4dc595ba3c2d615dfabee)，[程序及测试 6a93732](https://github.com/pe-ter-hu/KNX-Simulator/commit/6a9373204fe9bb3b276b166437468f559f692c3d)。PRJ-01、PRD-01、OFF-05 待验证。尚未验收，未合并。

## 样本、授权和判定边界

主线及其 Git 历史没有这两种文件。以下为公开项目自带的测试工程和示例产品，按各自项目公开许可用于本地互操作核验。未复制上游实现，未提交原包、厂家 XML、解包目录、客户资料、连接配置或凭据。仓库中的[合成器](../../tests/M6.Tests/Fixture.cs)只在测试临时目录内自建最小 ZIP 数据。结构对照 [KNX Association 的 ETS 5.7 工程说明](https://support.knx.org/hc/en-us/articles/360020697760-Project-schema-description)，未引入外部解析依赖或在线查询。

| 来源 | 格式与标识 | 实际结果 |
|---|---|---|
| [XKNX 测试工程](https://github.com/XKNX/xknxproject/blob/981d428f827ff41f761bc42bc6ccb9ff3d2170a2/test/resources/xknx_test_project_no_password.knxproj) · [GPL v2 许可文件](https://github.com/XKNX/xknxproject/blob/981d428f827ff41f761bc42bc6ccb9ff3d2170a2/LICENSE) | ETS5 5.7.1428.39779，命名空间 20，SHA-256 `15cfd093017c8f258d78674b0f964195e96485b3daab555587b238bdb49ed8c5` | 单安装、三级组址。设备 1，物理地址 1.1.1，设备名称为空。组地址 7，实例引用 7，解析 7，关联 7。内嵌产品 1、应用 1、对象定义 130、引用 303 |
| [thelsing/knx 演示产品](https://github.com/thelsing/knx/blob/980c047ad7fc5e27bf2fae95e48acde5d5e0b4fd/examples/knx-demo/knx-demo-tp.knxprod) · [GPL v3 许可文件](https://github.com/thelsing/knx/blob/980c047ad7fc5e27bf2fae95e48acde5d5e0b4fd/LICENSE) | KNX MT 5.1.255.16695，命名空间 11，SHA-256 `1227c078c9b77cd4e254ed4f3088c011fc02acc69de3b3809b3e051d068c410f` | 独立产品 1，应用 1，静态对象定义和引用各 4。硬件版本 0，应用版本 121。没有生成工程实例 |

独立使用 Python 标准库直接读 ZIP/XML，核对上述 Git 文件对象、源文件摘要、工程名、设备 ID 与地址、组地址名称与数值、实例引用、关联、产品名称与订货号、硬件和应用版本、对象号、大小、引用和 DPT。三级组址 2/0/6 为 1.001，1/0/3、1/0/2、1/0/0 为 1.008，另三处未指定。1.008 只列候选，不增加解码器。两份样本相互独立，不把它们当成同一安装的配套产品。只有这两份输入的字段核对结果，未在 ETS 中重导入或完成全版本兼容验证。

## M6-01～07 · 数据来源和异常

| 项目 | 读取或关联规则 | 限制 |
|---|---|---|
| 容器与来源 | [ArchiveReader](../../src/Projects/ArchiveReader.cs) 只读文件流，核验实际展开长度与 CRC。按扩展名、目录、根节点和命名空间联合判断。保留源文件名、SHA-256、CreatedBy、ToolVersion、命名空间 | 工程仅 `http://knx.org/xml/project/20`，独立产品允许 11 或 20。20 的独立产品尚缺实样。无签名验证或完整 XSD 校验 |
| 工程 | [EtsFile](../../src/Projects/EtsFile.cs) 读取 `P-*/project.xml` 的 Project.Id、ProjectInformation.Name、GroupAddressStyle，以及同目录数字文件的 Installation | 单工程单安装，ProjectInformation 必须唯一。空安装合法。Topology、GroupAddresses 若存在则必须直接位于 Installation 下。已支持路径错层时拒绝并保旧。缺失必要文件、工程 ID 不一致、重复 ID 或不支持的版本拒绝 |
| 设备 | Area、Line、DeviceInstance 的 Address 分别检查 4、4、8 位。保留实例 ID、名称、ProductRefId、Hardware2ProgramRefId | 地址只用于索引。名称缺失保留地址，重复地址不选择设备，未定位设备保留身份并提示 |
| 组地址 | GroupRange 层级、GroupAddress.Id、Name、Address、DatapointType。16 位数值作为查询键。三级 5/3/8，二级 5/11，自由式显示十进制 | 表格保留原 KNX 地址，详情及群组导出另列工程表示。重名允许，同址不覆盖，冲突显示原值 |
| 产品 | `M-*/Hardware.xml` 的厂家 RefId、Hardware.Id、VersionNumber、Product.Id、Text、OrderNumber。Hardware2Program 指向 ApplicationProgram，保留应用 ID、名称、版本和静态 ComObject、ComObjectRef | 不执行动态参数、脚本或模块展开。独立产品最多保留一份，重新加载替换，缺关键结构拒绝，静态信息不完整给出提示 |
| 对象 | [Associations](../../src/Projects/Associations.cs) 在工程和设备上下文内优先以对象实例 Id 定位，缺失时取设备内局部对象引用并保留原始 RefId，长短别名并存须有不同显式 Id，按应用作用域还原缩写。Links 保留原值并按安装前缀解析，可多对多 | 优先使用内嵌定义，不从另一版本拼接残缺的硬件链。独立产品回退前校验同 ID 内嵌应用版本及对象定义，冲突保留候选与 HEX。定义缺失时保留原始对象引用和告警，不猜测设备或 DPT |
| 候选 | 组地址显式类型与关联对象的有效类型并列。对象按实例、对象引用、基础定义顺序取非空声明。保留来源与 ObjectSize | 仅 DPST 数字子型规范化。沿用 1.001、5.001、5.010 解码。缺失、歧义、未支持、位宽不符或证据不足时显示 HEX 和原因。组读无值 |

### 资源及保护边界

- 32 MiB 输入、1024 项、单项 16 MiB、总展开 48 MiB。每项展开上限还受压缩大小的 250 倍限制，最小阈值 64 KiB。拒绝异常路径、重复条目、嵌套 ZIP、加密条目和受保护的工程。全程不落盘展开，不请求密码。
- 仅解析 P- 和 M- 目录直属 XML。主数据、签名和附件不作为工程定义。禁止 DTD 和外部解析器。深度上限 64，每节点最多 128 个属性，节点及属性累计 80 万，单对象 Links 最多 65536 字符，总关联最多 10 万。超限报错，保留旧版。
- 仅校验本期读取所需的结构。未映射字段不进入模型。多安装、复杂模块、旧版工程、跨文件混合命名空间等不在通过范围。摘要用于标记来源，不能证明厂家真实性。

## M6-08～11 · 发布和历史语义

1. [ProjectSession](../../src/Application/ProjectSession.cs) 在后台读取、解析和投影。每次请求取消旧任务，以递增代次挡住迟到结果。成功后一次发布不可变快照。失败、取消、卸载均不能让过期任务覆盖后续版本。设备和对象的引用键始终带工程上下文，工程代次单独标识。索引版本包含工程 ID、工程及可选产品摘要前缀和本次加载序号。未建立跨编辑持久化仓库。
2. [在线工作区](../../src/Application/OnlineWorkspace.cs) 复用原分发锁，按切换时取得的队列长度排空旧输入，再替换索引。链路接收和协议确认不参与文件操作。离线每帧选一次索引，工程优先，卸载后恢复载入时的样例设置。历史始终使用文件证据。切换不建会话、不改变记录意图、不执行命令。
3. [解释快照](../../src/Diagnostics/SampleInterpretation.cs) 冻结来源、候选和问题。群组手选按现有会话及目标生效，撤销逐行恢复本机写入类型、输入原手选或当时明确的索引。总线独立。受限地址不补名，物理确认、方向、原字节、时钟和缺口标志不由工程产生。
4. 群组 CSV/JSON 保留原字段，追加工程名称、工程组址、关联对象、候选来源和索引异常。总线无工程记录仍写 v2，含工程记录写 v3，按行保留版本、名称、关联摘要和候选。对象摘要展示前四项、最多约 480 字符，完整关联在内存模型。v3 仍校验完整性、长度及敏感标记，不保存工程文件、口令或发送配置。导出含现场信息，应妥善保管。
5. 新程序读 v1/v2/v3。v1 按不完整处理。旧 v2 无缺口标记的连续前缀无法追溯尾弃，须另查原计数。保留同会话清除边界观察、M3-D01、M4 双向唯一及方向校验、M5 独占恢复、缓存隔离与历史 TX 禁发。回退使用主线基线，旧程序不能打开 v3，须保留原文件及相应读取版本。

## M6-12 · 复测入口

在仓库根目录使用 global.json 锁定的 SDK。以下操作使用合成输入和模拟链路，Windows 实窗另列。

```powershell
dotnet build KNX-Simulator.slnx -c Release -warnaserror
foreach ($n in 2..6) { dotnet run --project "tests/M$n.Tests" -c Release --no-build }
dotnet run --project tests/M2.Windows -c Release --no-build
dotnet run --project tests/M6.Tests -c Release --no-build -- --soak
```

使用 `--sample` 替代 `--soak` 并附本地授权样本路径，可逐份检查摘要、数量、地址及候选。不要向仓库提交文件或含现场信息的日志。控制台程序不访问真实 KNX 接口。

仅对本页两份指定样本，用 `--verify-sample` 替代 `--sample` 自动核对 SHA-256 和预期字段。用 `--review-probes` 单跑 11 组复现。业务标签允许“密码键盘”等限定词组，凭据标记仍拒绝。复核时按[第二轮记录](SECOND_REVIEW.md)验证混合历史回读、重复重存及原文件保护。

### 首轮历史证据

| 复核范围 | 证据 |
|---|---|
| 无工程、A/B 同址、撤销、卸载、重开、历史及导出 | [专项 1～13](../../tests/M6.Tests/Cases.cs) |
| 空工程、无组址、二级与自由地址、重名、冲突、缺引用、位宽 | 专项 14～23 |
| 损坏、截断、保护、版本、XML、压缩和路径 | 专项 24～36 |
| 取消、较早任务构建完后迟到、卸载和连续加载 | 专项 37～41，使用发布前同步屏障 |
| 在线切换 B、计数、禁发 | [专项 42 和单列的持续模拟](../../tests/M6.Tests/Online.cs) |
| 实窗绑定与加载失败 | [WPF 测试代码](../../tests/M2.Windows/ProjectWindow.cs)，[GitHub 作业](https://github.com/pe-ter-hu/KNX-Simulator/actions/runs/52047111931/job/160929229589) |

详见[测试报告](../../TEST_REPORT.md)及[兼容清单](../../COMPATIBILITY.md)。待补充获授权的真实二级和自由组址工程、空工程与大工程、不同厂家及同产品多版本、独立命名空间 20 产品、工程配套独立产品、真实保护文件拒绝用例。Windows 11 目标机、原生选择框和真实接口、独立物理禁发、现场负载、呈现延迟及长稳继续待验证。本表为首轮送审记录，当前复审状态见页首。
