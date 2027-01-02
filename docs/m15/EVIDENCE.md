# M15 第一轮开发自测证据

2027-01-02 · 16｜M15 实物与虚拟设备联动 · [Draft PR #18](https://github.com/pe-ter-hu/KNX-Simulator/pull/18) · [审查范围和待验证项](ACCEPTANCE.md) · [运行模型](MODEL.md)

- [正式基线 884b226](https://github.com/pe-ter-hu/KNX-Simulator/commit/884b226ae17dc95b9762c4c7e7eedf52782cb1e0) 与 GitHub main 核对一致。原 PR #17 已合并。分支为 `feature/m15-real-virtual-linkage`。
- [送审代码 6b98a27c82c75050d9dd5f66cbd3111804776bc1](https://github.com/pe-ter-hu/KNX-Simulator/commit/6b98a27c82c75050d9dd5f66cbd3111804776bc1) · [源码差异](https://github.com/pe-ter-hu/KNX-Simulator/compare/884b226ae17dc95b9762c4c7e7eedf52782cb1e0...6b98a27c82c75050d9dd5f66cbd3111804776bc1) · [Windows 正式作业 53245143670 / 164889304784](https://github.com/pe-ter-hu/KNX-Simulator/actions/runs/53245143670/job/164889304784)。交接提交仅含文档和证据，完整 SHA 写在 PR 正文。
- [CASES.csv](CASES.csv) 是按顺序导出的逐例输入、期望、实际、计数、拒绝原因和追踪摘要。[LOGS.zip](LOGS.zip) 按提交分目录存放 Linux 原始编译和各入口输出、Windows 原始编译至全部测试步骤（保留托管时间戳）及送审代码的 M15 实窗截图。作业初始化、凭据设置和清理段仅在原 Actions 作业中。压缩包内有 SHA256SUMS.txt。内容仅含本轮离线、合成及替身验证。
- LOGS.zip 的 SHA-256 为 `c394e155894d330dcecc654bcc724875a2736af8d1be4f79bd434fb73c964369`。CASES.csv 的 SHA-256 为 `0fc79143eb6bd83294b7ee89617f03c9b06a490ce008181e9373970ea8888a33`。

## Release 与完整回归

SDK 10.0.405。Linux 为 Debian 13 x64，Windows 为 GitHub 托管 Server 2025 x64。各测试程序独立运行，实窗只在 Windows 执行。未接现场设备。

| 环境 | 工程 / 引用 | 警告 / 错误 | 截至 M13 | M14 | M15 | 不重复合计 | M13-F03 归档先 / 变更先 |
|---|---|---|---|---|---|---|---|
| Linux 基线 884b226 | 22 / 40 | 0 / 0 | 1587/1587 | 289/289 | 无 | 1876/1876 | 1 / 7 |
| Linux 6b98a27 | 24 / 45 | 0 / 0 | 1587/1587 | 289/289 | 123/123 | 1999/1999 | 0 / 8 |
| Windows 6b98a27 | 24 / 45 | 0 / 0 | 1587/1587 | 289/289 | 123/123 | 1999/1999 | 0 / 8 |

原有 1329 组加 M13 的 80、60、49、30、39 组共 1587 组，M14 的 96、88、105 组合计 289 组。F03 竞争 8 次在第 49 项内，反序、重发、实发、污染均为 0。Windows M12-S01 就绪等待 995 ms、最大采样间隔 47 ms，未调整 [5 秒断言](../../tests/M2.Windows/Program.cs)，保留观察项。原 1876 的入口及专项均保留。窗口、截图、逐行对照、追踪明细和中途重跑不重复计入。

在仓库根目录运行下列命令。Windows 按原工作流先运行 M2.Tests 再运行 M2.Windows，随后依次运行其余入口。Linux 构建另加 `-m:1 -p:EnableWindowsTargeting=true`，跳过 M2.Windows。

```sh
dotnet build KNX-Simulator.slnx -c Release -warnaserror
dotnet run --project tests/M2.Tests -c Release --no-build
dotnet run --project tests/M2.Windows -c Release --no-build
dotnet run --project tests/M3.Tests -c Release --no-build
dotnet run --project tests/M4.Tests -c Release --no-build
dotnet run --project tests/M5.Tests -c Release --no-build
dotnet run --project tests/M6.Tests -c Release --no-build
dotnet run --project tests/M14.Tests -c Release --no-build
dotnet run --project tests/M15.Tests -c Release --no-build
```

## 逐行一致性

按入口顺序提取指定前缀，移除 Windows 作业前置时间戳及行末 CR，保留原始字段和顺序，UTF-8、LF、末尾换行。不按排序或同值去重。原模块与本轮独立 Linux 基线比较。M15 由两端直接比较，用例名称不重复，逐例核对预期与实际。各对照逐行差异均为 0，M15 前 113 行与上一次双平台作业一致。

| 内容 | 前缀 | 行数 | SHA-256 |
|---|---|---:|---|
| M12 / M13 | 下方命令 | 404 | `27da83911edfb200b88d95bff5748a717c5b8572c90a3bdee96c63508540ae7b` |
| 原 M14 | M14 | 289 | `656502458890ee9965c892a6dd7eb874a5012ba77f2c4afbf4a68098c3f36e77` |
| M14-F06 | 灯光复核 | 105 | `30be791c130a5ebc8c7053c467a3f63ebbd93c5d9b14b7f6a0ff77bd92c49003` |
| 原 M14 复核行 | 复核 | 13 | `1ca614249572ac1e2d94fc1fb705d9ac19cbe3c1b10f81777e0ba4e58f306f5a` |
| 新 M15 | M15 | 123 | `c2a47d029449c9324f7c140a2fa4f7f0c88aae1b14bf0dda7e798f9fa3f4175c` |

M12 的 147 行和 M13 的 257 行合计 404 行。竞争顺序另列。下列命令在空目录解压后执行，可同时重建对照、校验原日志和检查跨平台差异。

```sh
set -eu
sha256sum -c SHA256SUMS.txt
for d in 884b226 6b98a27
do
  cat "$d/Linux/M3.log" "$d/Linux/M6.log" "$d/Linux/M14.log" > "$d.txt"
done
cat 6b98a27/Linux/M15.log >> 6b98a27.txt
sed -E 's/^[0-9]{4}-[0-9]{2}-[0-9]{2}T[^ ]+Z //' 6b98a27/Windows/164889304784.log | tr -d '\r' > win.txt
for d in 884b226 6b98a27 win
do
  grep -E '^(F05[|]|F06[|]|占用[|]|目录[|]|M13 通过 |编程对照[|]|归档[|]|结案[|]|生效[|])' "$d.txt" > "$d.404"
  grep '^M14|' "$d.txt" > "$d.289"
  grep '^灯光复核|' "$d.txt" > "$d.105"
  grep '^复核|' "$d.txt" > "$d.13"
  if [ "$d" != 884b226 ]; then grep '^M15|' "$d.txt" > "$d.123"; fi
done
for n in 404 289 105 13
do
  cmp "884b226.$n" "6b98a27.$n"
  cmp "6b98a27.$n" "win.$n"
done
cmp 6b98a27.123 win.123
wc -l win.[0-9]*
sha256sum win.[0-9]*
```

## 共同输入与发送证据

[入口与逐例记录方式](../../tests/M15.Tests/Program.cs) · [合成工程和虚拟端点](../../tests/M15.Tests/Inputs.cs) · [授权及交付](../../tests/M15.Tests/Forwarding.cs) · [隔离及引用](../../tests/M15.Tests/Boundaries.cs) · [编程保护](../../tests/M15.Tests/Journal.cs) · [运行边界](../../tests/M15.Tests/ExtraGuards.cs) · [跨时刻与闭环](../../tests/M15.Tests/Continuity.cs)

- **A 命令与反馈**　002～023。80 入队时入口 0，发送后替身 TX 1、状态未知。收到 0x66 后目标 80、替身 40、实际空。20 收到协议确认仍保留 40。旧 80 的回指被拦截。失败写入时累计入口 3、TX 2，后续独立开反馈有效。同组 1.1.1 和 1.1.2 分别保留关和开。读期间组写不结束等待，3 秒届满无重发。
- **B 回环**　024～035、114～115。实物替身到虚拟后两条返回路径均被拦截，明确回指的虚拟到实物再返回只观测。两次独立同值控制各交付两路。周期与多级交叉 4 轮，替身 TX 8、回环拦截 4、待交付 0。另用 A→虚灯 B→虚开关 C→A 验证 149 ms 尚未执行、150 ms 同关联到达 C，返回 A 的入口和 TX 仍为 0。再注入 128 次独立同值，累计 129 个关联、129 次拦截，无积压。
- **C 授权及切换**　036～048 分别在延时队列或让出执行权后改变条件。撤权、停用、删除、修订、断连、事务、上下线、过期、模式切换均为入口 0、TX 0、待交付 0。交付间隙撤权、停止、启动编程、取消各取消 1 项。103～113 补充外部文件改变、初始离线、取消、事务目录、过渡、标志和静态身份。116～123 在同一毫秒区分授权前后及离线期缓存，核对新观测、迟到、旧目标回指和快照异常。
- **D 正式业务入口**　049 在纯模拟中实际执行虚拟控制，再提交已确认的工程写、读、映射授权和替身注入，后四项分别被拒。累计检查 8、拒绝 4、待交付 0。由 [IsolatedLine](../../src/Linkage/IsolatedLine.cs) 独立记录进入核心发送函数、授权帧领取和核心流 TX，分别为 0、0、0。003 和 007 证实三个计数器在实际调用与替身拒发时可变化。零发送结论限软件与内存替身，无物理测量。
- **E 连续灯光**　052～060、110 及 M14 原专项。亮度分别与色温、RGB 交换顺序，间隔 100 ms，1000 ms 时重复提交，2000 和 2100 ms 检查原终点和 4 个独立关联。反向恢复 80，相对步进停止在 55，替身为 40，实际空。500 ms 延迟内撤权再授权无发送。过渡一半停机后值 40，无待调度或 TX。
- **F 生命周期**　061～079、100～109、120。2000 个交替值，容量 3 的停读订阅者损失 1997 条，正常消费者收到 2000 条。异常订阅独立关闭。第 257 个动作被拒，停止取消 256 项。30 天虚拟时钟、周期过载、20 次启停及独立 M14 验证。合成只读会话核查已有历史、旧实例、TX、捕获序号、回放与断连，M15 停止后原两页各保留 6 条。原 M13 离线事务确认后断线产生 1 份未决，联动停机。只读恢复预览前后含工程在内 6 件材料的字节和修改时间不变。

CSV 的检查、拒绝、入口、领取和 TX 为该运行实例至当前检查点的累计数。空白表示该项没有传入运行实例，不能当作零。最近原因可能沿用上一条拦截。每个带实例的用例保留末 8 项序号、阶段、父号摘要，原始日志另列末 6 项可用明细。每端 498 行以 `M15追踪|` 开头，包含运行、关联、设备、对象、来源、时间、原始值和结果。运行标识、临时身份和绝对时刻不同，明细不纳入固定摘要。高频场景按计数和抽样留证，不宣称全量永久事件存档。

## Windows 实窗和截图

[实际 WPF 控件验证](../../tests/M2.Windows/LinkageWindowTests.cs)先打开并关闭主窗入口，再用同一主窗、临时配置和合成工程构造实际联动窗口。通过控件提交、切换模式、保存、授权、撤权、注入、观察群组页，再触发事务、重启、停止和关闭。确认回调固定同意，部分选择由绑定对象设置。未验证人工键鼠、系统确认框、Windows 11 目标机、物理链路和强制退出。图像为 WPF 内容渲染。

[原归档 18443729675](https://github.com/pe-ter-hu/KNX-Simulator/actions/runs/53245143670/artifacts/18443729675) 绑定 6b98a27，72 张 PNG，其中 M13 和 M14 各 13 张，M15 共 4 张。已下载核对全部条目 CRC 和 ZIP SHA-256 `cbfbc77e801e1154856f89d4f276f84302f09602d70223da958c0008fc62648b`，逐张核查 M15。原归档保留 14 天。4 张原图同步保存在 LOGS.zip 的 6b98a27/Windows 下。

| 文件 | 画面核查 | SHA-256 |
|---|---|---|
| M15-Pure.png | 纯模拟，检查 2、拒绝 1、入口及 TX 为 0 | `ee68c79324541e810c56689fafeac07112a34f0e7ba6a2d84c115afcf95c47b3` |
| M15-Authorized.png | 仅选中方向本次运行授权，入口与替身 TX 各 1、实际空 | `ca8cc3a82b6693257d60be1a315b2b942ac23397c20fba9b062e30b132c82d2f` |
| M15-Feedback.png | 目标 80、实际空、替身 40、有差异，替身 TX 2，捕获引用空 | `2f6264b195f2a281b0d4426d3579da42e5fdb5035733bd361f3094330bf4f3fd` |
| M15-Group.png | 业务事件分区内含操作、撤权、替身反馈。原捕获表空，RX / TX 为 0 / 0 | `4cf7a38c1be2dad5a22f0ec25439ed503aae35a44c9514cc30764f32bf8b60e8` |

## 失败与修订记录

1. [e88ac62 首次 Windows 作业](https://github.com/pe-ter-hu/KNX-Simulator/actions/runs/53243141039/job/164882857423) 和初次 Linux 完整回归在 M6.Tests 的 M11 第 44 项遇到旧工程总数断言 22 / 40。Windows 继续执行的 M14 和当时 102 项不构成整套回归通过。
2. [23e45d4 修订作业](https://github.com/pe-ter-hu/KNX-Simulator/actions/runs/53243265875/job/164883265167) 保留原 19 / 34 与 22 / 40 子图，增加新边、方向及 24 / 45 检查，Windows 全部步骤成功。
3. [9362ea3 作业](https://github.com/pe-ter-hu/KNX-Simulator/actions/runs/53243770282/job/164884869535) 补运行期间映射变化、离线恢复、取消和程序未决。双平台各 1989/1989，当时 M15 为 113 项。
4. 增加三设备与同毫秒输入时，开发中先修正测试的方向枚举歧义，测试目录也改为独立子目录，避免误用 M13 已保留未决的测试目录。在 9362ea3 加载新测试后，Linux 116 复现授权前已缓存的报文会多排 1 项虚拟动作，预期 1/0/0，实际 1/1/0。参见 9362ea3/Linux/PreFix-116.log。该临时验证没有真实发送，未计入成功数。
5. 6b98a27 在授权、恢复时取得当前会话最大捕获序号，结合时间和事件号，阻断旧缓存、迟到输入及离线前请求的回指，快照不可核实时停止。最终 116 观察序号 1，待交付 0，入口 0。117 同毫秒序号 2 正常联动，118 离线期间的序号 3 未污染，119 重新授权后序号 4 生效。新代码完整回归详见上表。

## 依赖与源码差异清单

对两个提交的 KNX-Simulator.slnx 和每个工程的 ProjectReference 解析相对路径、校验目标在解内，并逐轮移除依赖已满足的节点。原 22 个工程、40 条边均在。增加 2 个工程、5 条边，24 个节点全部可移除，无环。Linux 的 M2.Tests、M3.Tests、M4.Tests、M5.Tests、M6.Tests、M14.Tests 的程序目录与依赖清单中均无 Knx.Linkage。原核心及 M14 无须装载联动实现即可执行回归。

| 新引用方 | 目标 | 目的 |
|---|---|---|
| Knx.Desktop | Knx.Linkage | 宿主装配窗口和事务边界 |
| Knx.Linkage | Knx.Application、Knx.Simulation | 组操作正式接口和 M14 模拟契约 |
| M15.Tests | Knx.Linkage、Knx.Offline | 独立专项与 M13 离线夹具 |

M2.Windows 仅链接测试输入源码。未修改 KNX 核心、通信驱动、工程模型、原 M12/M13 服务、M14 模拟和事件实现。没有新增第三方包、工程格式升级或核心反向依赖。下表按路径列出代码阶段 32 个文件，共增加 2542 行、删除 4 行。

| 位置 | 文件 | 作用 |
|---|---|---|
| 根目录及工作流 | KNX-Simulator.slnx、.github/workflows/m2-desktop.yml | 纳入两个工程和完整专项 |
| src/Desktop | Knx.Desktop.csproj、MainWindow.xaml、MainWindow.xaml.cs、EngineeringWindow.xaml.cs、MonitorView.xaml、ViewModels/LinkageContext.cs | 桌面入口、会话只读、事务保护、群组分区和关闭 |
| src/Desktop | LinkageWindow.xaml、LinkageWindow.xaml.cs、LinkageViewModel.cs | 窗口、绑定、配置和运行控制 |
| src/Linkage | Knx.Linkage.csproj、Catalog.cs、Timeline.cs、Boundary.cs、MappingDocument.cs | 工程快照、状态事件、许可边界、配置持久化 |
| src/Linkage | LinkageRun.cs、Delivery.cs、Reception.cs、IsolatedLine.cs | 运行、排队交付、接收及隔离接口 |
| tests/M15.Tests | M15.Tests.csproj、Program.cs、Inputs.cs、Forwarding.cs、Boundaries.cs、Journal.cs、ExtraGuards.cs、Continuity.cs | 123 组唯一用例及追踪 |
| tests/M2.Windows | M2.Windows.csproj、Program.cs、LinkageWindowTests.cs | 实窗与截图 |
| tests/M6.Tests | ConfigurationCases.cs | 扩充依赖图检查，既有子图分别校验 |

交接另更新 PROJECT_STATUS.md、TEST_REPORT.md、CHANGELOG.md、README.md、COMPATIBILITY.md、LONG_TERM_COMPATIBILITY.md、ETS5_PARITY.md，新增本目录 ACCEPTANCE.md、MODEL.md、EVIDENCE.md、CASES.csv、LOGS.zip。回退与剩余软件缺口见[分项记录](ACCEPTANCE.md)。
