# M4 群组监视器 · 技术说明与第二轮复核单

2026-12-24 · 04 → 00 · `feature/m4-group-monitor` · [PR #5](https://github.com/pe-ter-hu/KNX-Simulator/pull/5) · 待验证。初始开发基线为 [M3 合并提交](https://github.com/pe-ter-hu/KNX-Simulator/commit/3a73a2f772f6de234f602d74eda76a80d25af200)。审查以 [架构](../../ARCHITECTURE.md)、[M1 已批准方案](../m1/M1_REVIEW.md) 和 [20 条原始样例](../m1/OFFLINE_CASES.csv) 为准。本文列出验证方法，实测结果、版本与限制分别见 [测试报告](../../TEST_REPORT.md)、[统一交接](../../PROJECT_STATUS.md) 和 [兼容性清单](../../COMPATIBILITY.md)。

## 第二轮复审入口

首轮基线及验收步骤保留。00 首轮有条件认可后，[c065289](https://github.com/pe-ter-hu/KNX-Simulator/commit/c06528996f7a994b879b6a767168f3df9080d386) 同步 main [d1e6b54](https://github.com/pe-ter-hu/KNX-Simulator/commit/d1e6b548d2294f4cbc499e19cb5c12b2c802c175) 的长期规划。00 已复核[修订产品 9dae849](https://github.com/pe-ter-hu/KNX-Simulator/commit/9dae8492e2500df89e61957e206f5919322ec85d)、[专项对照](CONFIRMATION_REVIEW.md)和[本轮 Windows 日志](https://github.com/pe-ter-hu/KNX-Simulator/actions/runs/51568265630/job/159380292117)，以本轮判据复核确认引用。按 [MON-02、MON-03、DIA-01](../../ETS5_PARITY.md) 记录软件证据，2026-12-26，用户批准 M4-01～12 软件阶段最终验收，关闭 M4-F01、M4-F02，认可 M4-S01～S04。保留 M3-D01、实物网关、ABB USB、Windows 11 目标机、独立物理禁发、持续负载、呈现延迟及八小时长稳待验项。

1. 两页记录，原 L11 → 总线 #12 仍为唯一。以 L11、L11、L12 重复输入，两个请求均应提示多个请求。交换为一请求多确认时也须拒绝。总线保留每条报文。
2. 固定字节与编号，遍历 TX、RX、Unknown。仅 TX 请求配 RX 确认允许确定引用。核对总线确认行自身字段，不能根据单帧推断设备动作。
3. 确认两页独立。停录或清除总线、循环覆盖旧请求、切换会话后，不能利用缺失证据重建引用。清除后切回群组无需输入新帧，选择保留且提示已更新。新边界后的新请求和确认仍能核对。
4. 执行下方命令。原 66 组加 26 组专项，共 92 组。Windows 实际窗口另行执行。旧版缺陷复现使用专项记录中的独立目录，避免污染待审分支。

## 任务和代码入口

| 编号 | 复核目标 | 实现与边界 |
|---|---|---|
| M4-01 | 组读、组写、组响应及坏帧 | 复用 [FrameDecoder](../../src/Knx.Core/FrameDecoder.cs) 和 Frame.IsGroup。链路格式和长短负载互斥检查也用于离线。损坏帧、确认和非组业务不生成群组记录 |
| M4-02 | DPT 编码、值域、位宽和回退 | [GroupDpt](../../src/Knx.Core/GroupDpt.cs) 与 [SendPolicy](../../src/Application/GroupCommand.cs) 共用写入规则。解码不修改捕获及 APDU |
| M4-03 | 关联名称、解释、手选与撤销 | [GroupIndex](../../src/Diagnostics/GroupIndex.cs)、[SampleInterpretation](../../src/Diagnostics/SampleInterpretation.cs)、[离线](../../src/Application/OfflineWorkspace.cs) 和 [在线](../../src/Application/OnlineWorkspace.cs) 工作区。只读内存查询，不打开工程文件 |
| M4-04 | 记录开关、暂停与覆盖 | [MonitorBuffer](../../src/Diagnostics/MonitorBuffer.cs)、[MonitorRecord](../../src/Diagnostics/MonitorRecord.cs)。每页独立，选择按捕获键恢复。筛选不占用追加锁执行字符串匹配 |
| M4-05 | 定位、时间差及证据 | [GroupLocator](../../src/Application/GroupLocator.cs)、[RowViewModel](../../src/Desktop/ViewModels/RowViewModel.cs)。检查会话、留存、丢弃区间和总线证据，不按时间相邻推定关系 |
| M4-06 | 全量与筛选导出 | [GroupSnapshot](../../src/Diagnostics/GroupSnapshot.cs) 在点击时截取留存记录和条件。目标为本地 CSV 或 JSON，后台保存并替换目标文件 |
| M4-07 | 桌面工具栏、详情与交互 | [MonitorView](../../src/Desktop/MonitorView.xaml)、[视图模型](../../src/Desktop/ViewModels/MonitorViewModel.cs) 和 [群组操作](../../src/Desktop/ViewModels/GroupActions.cs)。保留 13 列、独立筛选、两页虚拟化和原始字节复制 |
| M4-08 | 显式读写、预览、确认 | [GroupEditor](../../src/Desktop/ViewModels/GroupEditor.cs)、[启动装配](../../src/Desktop/App.xaml.cs)。读写各自校验和确认，默认否。路由源地址留空只收 |
| M4-09 | 旧会话、并发与中断 | [ShellViewModel](../../src/Desktop/ViewModels/ShellViewModel.cs) 按已生效会话绑定草稿。沿用 M3 适配器、单次许可、断开和释放，不自动补发 |
| M4-10 | 专项及原回归 | [无窗口测试](../../tests/M4.Tests/) 检查解析、独立性、关联与取消、文件及慢速消费者。原 M2、M3 无窗口项目不变 |
| M4-11 | Windows 实际窗口 | [GroupWindow](../../tests/M2.Windows/GroupWindow.cs) 与 [工作流](../../.github/workflows/m2-desktop.yml)。使用真实 WPF 控件、模拟端口和注入的确认及路径回调 |
| M4-12 | 交接 | 根目录进度、变更、测试、兼容性和使用说明。仅提交 00 首轮审查，不作验收或合并 |

## DPT 与索引

| DPT | 写入输入 | 组写 APDU 示例 | 接收解释 |
|---|---|---|---|
| 1.001 | 一位，0 或 1 | 开为 `00 81` | 关、开。嵌入值大于 1 拒绝按开关解释 |
| 5.001 | 一字节，0～100，允许小数 | 50% 为 `00 80 80` | 原值 × 100 ÷ 255，显示至一位小数。128 显示 50.2% |
| 5.010 | 一字节，0～255 整数 | 128 脉冲为 `00 80 80` | 无符号脉冲计数。与百分比共用字节格式，禁止按长度猜测 |

只实现 M1 样例出现的三个类型。计数含义按 M1 引用的 [KNX 数据点类型说明](https://support.knx.org/hc/de/article_attachments/15392631105682) 核对。百分比写入沿用 M3 的取整规则，正值中点向上。桌面使用十进制数字和小数点，最多 28 个字符，拒绝指数、千分位、负号及超长值。组读为 `00 00`，没有负载值。未知、冲突、缺失及位宽不符时保留 HEX 与原因，短值保留完整 APDU。

基线只有样例名称表、Sample.ProjectDpts、Sample.ManualDpt 和 SetSampleDpt 入口。沿用这些输入及接口，提取只读内存映射 GroupIndex，物理地址和组地址独立查表，候选以 + 分隔。ShellViewModel.Index 可在装配时传入快照，OnlineWorkspace 在创建时接收。没有索引时在线窗口只显示数值地址。样例名称不会带到在线会话。修订号、候选和名称跟随记录保留，索引来源仅限内存和样例。没有 ETS 导入、热切换或 M6 文件兼容结论。

群组页手选只作用于当前会话及目标地址，重新解释该会话的已有留存和后续输入。撤销后恢复本机该笔写入的编码类型或样例输入的原手选，再取明确索引。保留索引差异。总线页一直使用原解释。自动恢复切换会话时清空手选和发送草稿，旧行仍带原解释。清除仅重置本页留存、选择和页计数，保留本会话的地址解释设置。

本机 TX 只在 M3 的单笔发送期间匹配当前会话、新序号、请求方向、组写服务、目标和完整 APDU。适配器按既有约定在发送返回前交付 TX。无匹配时不推断类型。相同 HEX 的后续 RX 不继承本机写值类型。链路确认须在总线保留 TX 请求与后续 RX 确认，同会话、同非空关联号、目标与 APDU 一致，证据完整且双向唯一时才在群组详情引用，仍仅在总线成行。协议应答、链路确认、物理 ACK 和设备业务必须独立判断。没有证据时不认定设备动作或读写因果。

## 复测入口

首轮以[代码 c9b2095](https://github.com/pe-ter-hu/KNX-Simulator/commit/c9b2095c6ed0729d1f3aa3b5c1d416719911904f)复测。[首轮 Windows 作业](https://github.com/pe-ter-hu/KNX-Simulator/actions/runs/51511158689/job/159192644822)记录 16 个工程、三套无窗口测试和真实窗口行为。[窗口截图](https://github.com/pe-ter-hu/KNX-Simulator/actions/runs/51511158689/artifacts/17736154257)按工作流保留 14 天。交接提交仅改文档。

在仓库根目录使用 SDK 10.0.405。Windows x64 的最后一条启动实际窗口，自动化不打开真实设备。

```powershell
dotnet --version
dotnet build KNX-Simulator.slnx -c Release -warnaserror
dotnet run --project tests/M2.Tests -c Release --no-build
dotnet run --project tests/M3.Tests -c Release --no-build
dotnet run --project tests/M4.Tests -c Release --no-build
dotnet run --project tests/M2.Windows -c Release --no-build
```

### 无硬件复核

1. 载入带样例索引的 L。两页分别开始记录。输入至 L03，暂停群组，输入至 L09。群组画面 3 行、后台 9 条、总线 9 条。恢复后 9 行。送完 L16，群组 12 条、追加时异常 3 条，总线 16 条、异常 2 条。总接收 16，原 RX 15、历史 TX 1。启动和停止一页不改变另一页。
2. 在群组输入序号 7，定位 L07。未指定时为 HEX 80，候选 5.001+5.010。依次手选 5.001、5.010、撤销，分别显示 50.2%、128 脉冲、HEX 80。总线关键字 5.001 始终只命中 L05、L08、L09。L08 位宽不符，保留 00 81。手选只改当前解释，追加时异常计数保持不变。
3. 分别定位 11、12、14、15。L11 为历史请求，关联 REQ-01 可引用 L12。L12 和 L14 仅总线成行。L15 给出局部解析与长度不足，不能带入受限头。重连后默认查当前会话，旧会话用完整会话 GUID/序号。命中隐藏行会提示重置筛选，不改条件。暂停时先恢复。跨会话、跨时钟或在线逆序不显示负间隔。时间差基于本页上一条追加记录，不随筛选变化，离线取样例相对时间。
4. 筛选地址 1/2/3、组写、RX，预期 L03、L04、L16。导出筛选结果和全部留存分别为 3 条和 12 条。暂停时也截取点击当时后台留存及当前条件，排除已经覆盖的旧画面行。保存对话框打开后再收到的数据不改变快照。CSV 含 UTF-8 BOM 和表头，公式前缀加单引号。JSON 保留原文、过滤条件、计数及时间，精确核对应使用 JSON。失败或取消不清空缓存。同目录临时文件写完再替换，保存期间关闭窗口会等待当前导出结束。
5. 重载 L，L03 后停止，L08 后重开，群组仅 7 条。清除本页不影响会话接收或总线历史。R 模拟独占时群组不能记录或发送，退出不恢复真实连接。原 M2 回归覆盖 30,000 条直接追加，M4 另核对满缓存暂停再追加 500 条，不能据此判定持续性能。
6. 在 M4.Tests 中核验停滞输出流和界面通知两个独立场景。前者冻结后追加 512 条，后者挂起带筛选的视图通知后追加 256 条。检查两页、解析和丢弃，解除阻塞后检查文件以及可见行。界面按既有定时器合并刷新，完整匹配仍可能扫描万条。采样不含真实 T2。
7. 在 Windows 作业里核对 M4-Export、M4-Preview、M4-Response 三幅窗口图。模拟端口接收开关后手选并带入，写值 2 被拒、1 预览 00 81。取消零提交，确认后单次写和单次读。暂停期间收到一条链路确认和一条独立响应，核对 RX 3、TX 2、群组 4 条、总线 5 条。检查结束后按钮无命令、资源释放。

### 发送安全及保留项

只在用户另行选择的隔离测试环境进行实物复核。路由填写已分配且唯一的源物理地址，程序只校验格式，不能证明现场唯一。未选接口、离线、历史、模拟独占、未知能力、广播、旧会话及不支持的写值均应拒绝。手选、带入、改变地址或类型不发送，后两者清空旧写值。确认前核对已生效接口、会话、地址、DPT、数值和 APDU。取消、断开、确认期间改值及重复点击均不得自动送出。协议超时依 M3-D01 保留交付未知，不隐式重传。

真实网关、ABB USB、Windows 11 目标机三档缩放、键盘和剪贴板、原生确认及另存对话框、独立物理链路禁发、50 帧/秒持续十分钟的 30,000 帧与 T2/P95/P99、现场对照和八小时稳定性待验证。历史回放只验证来源门禁。未开展总线独占与回放开发、工程文件解析或发布。
