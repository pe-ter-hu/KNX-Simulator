# M4 第二轮复审 · 请求与链路确认

2026-12-24 · 04 → 00 · [PR #5](https://github.com/pe-ter-hu/KNX-Simulator/pull/5) · 待验证。首轮有条件认可。本次只处理 M4-F01、M4-F02 及 M4-S01～S04。依据为 [M1 的方向和分发规则](../m1/M1_REVIEW.md)、[长期总体架构第 4、9 节](../../LONG_TERM_ARCHITECTURE.md) 与 [MON-02](../../ETS5_PARITY.md)。[MON-03、DIA-01 原验证](../../TEST_REPORT.md)继续回归。未做 ETS5 实机对标。

## 可复现对照

首轮产品 [c9b2095](https://github.com/pe-ter-hu/KNX-Simulator/commit/c9b2095c6ed0729d1f3aa3b5c1d416719911904f)，原交接 [dca3a3f](https://github.com/pe-ter-hu/KNX-Simulator/commit/dca3a3f33973f51fbae0f8c0b3fed43432e9cc3c)。本次主线 [d1e6b54](https://github.com/pe-ter-hu/KNX-Simulator/commit/d1e6b548d2294f4cbc499e19cb5c12b2c802c175) 只变更 13 份规划和管理文档，经 [c065289](https://github.com/pe-ter-hu/KNX-Simulator/commit/c06528996f7a994b879b6a767168f3df9080d386) 同步至原开发分支。修订代码 [9dae8492e2500df89e61957e206f5919322ec85d](https://github.com/pe-ter-hu/KNX-Simulator/commit/9dae8492e2500df89e61957e206f5919322ec85d)。本轮 [8 份文件差异](https://github.com/pe-ter-hu/KNX-Simulator/compare/c06528996f7a994b879b6a767168f3df9080d386...9dae8492e2500df89e61957e206f5919322ec85d) 包含 4 份产品文件和 4 份测试文件。通信、编解码、样例、工程引用及工作流未改。

在仓库根目录使用 Git 和 SDK 10.0.405。下列 PowerShell 命令把两个版本分别导出到新的临时目录。旧目录仅覆盖无窗口测试入口并加入同一份用例，预期旧版测试进程退出 1。两份产品代码保持各自提交的内容。

```powershell
$old = 'c9b2095c6ed0729d1f3aa3b5c1d416719911904f'
$fix = '9dae8492e2500df89e61957e206f5919322ec85d'
$path = Join-Path ([IO.Path]::GetTempPath()) ([guid]::NewGuid().ToString())
New-Item -ItemType Directory -Path $path | Out-Null
foreach ($rev in @($old, $fix)) {
    $zip = Join-Path $path "$rev.zip"
    git archive --format=zip -o $zip $rev
    Expand-Archive -LiteralPath $zip -DestinationPath (Join-Path $path $rev)
}
foreach ($name in 'Program.cs', 'ConfirmationReview.cs') {
    Copy-Item "$path/$fix/tests/M4.Tests/$name" "$path/$old/tests/M4.Tests/$name" -Force
}
foreach ($rev in @($old, $fix)) {
    Push-Location "$path/$rev"
    try {
        dotnet build tests/M4.Tests -c Release -warnaserror
        if ($LASTEXITCODE -ne 0) { throw "构建失败 $rev" }
        dotnet run --project tests/M4.Tests -c Release --no-build
        Write-Output "$rev 退出码 $LASTEXITCODE"
    } finally { Pop-Location }
}
```

实际 Linux 对照使用 `git archive` 导出，原 89 个文件逐个比对，只有 [Program.cs](../../tests/M4.Tests/Program.cs) 多一行注册。另加入 [ConfirmationReview.cs](../../tests/M4.Tests/ConfirmationReview.cs)。两目录中这两个文件的 Git 对象分别为 `3d8d24cd6fa2b834dc4d567e4a6448e38918d50a` 和 `969d40535dd7d05801bd0cfe96730f74fc52d9cc`。Windows 单独执行修订产品的[控件脚本](../../tests/M2.Windows/ConfirmationWindow.cs)。上方复现命令不执行实际设备通信。

| 无窗口测试 | 原产品通过 | 修订产品通过 | 检查内容 |
|---|---:|---:|---|
| M4 首轮 | 23/23 | 23/23 | 含原始 L11 → L12 及多确认拒绝 |
| F01 | 2/5 | 5/5 | 双请求、双向候选、重复肯定与否定、条件偏差、空白编号 |
| F02 | 2/10 | 10/10 | TX、RX、Unknown 的九种组合及有效确认混入方向异常 |
| S01 | 0/1 | 1/1 | 不同未关联原因 |
| S02 | 1/1 | 1/1 | 万条留存上重复及交替查询，追加后失效 |
| S03 | 0/9 | 9/9 | 覆盖、清除、停录、会话、接口、字段可信度、界面更新 |
| M4 合计 | 28/49 | 49/49 | 新增 26 组中 5 组旧版已通过，21 组检出差异，含提示与边界 |

### F01 · 双向唯一

直接取 [L11、L12](../m1/OFFLINE_CASES.csv) 的字节和 `REQ-01`。输入 L11、L11、L12，捕获序号依次为 1、2、3。原版两条详情都显示「关联 REQ-01 → 总线 #3 · 链路肯定」。修订后两条均提示「多个请求」，群组 2 行，总线 3 行。确认帧本身仍为链路肯定。反过来，多个后续确认也拒绝归因。原始 L 会话保持 L11 引用总线 #12。输入同号不同目标、不同 APDU、先到的确认或确认后的新请求，不以相邻时间回填。

[MonitorBuffer](../../src/Diagnostics/MonitorBuffer.cs) 从未筛选的总线留存取同一版本快照。要求组请求本身、总线留存的对应请求及确认均可核验。核对会话与接口、原始捕获序号、非空白关联号、组目标、完整 APDU、方向、帧状态及确认字段。按捕获顺序统计所选请求之后的确认，以及唯一确认之前的竞争请求。即使群组停录漏掉了一个请求，总线仍可指出歧义。优先保留原始记录，筛选、冻结和手选不能移除候选。

### F02 · 明确方向

只替换样例输入的方向。九组中总线确认行均保持原始字节、编号和自身的肯定字段。下表为**请求详情能否引用该确认**。每格为首轮 / 修订。

| 请求方向 | 确认 RX | 确认 TX | 确认 Unknown |
|---|---|---|---|
| TX | 是 / 是 | 是 / 否 | 是 / 否 |
| RX | 是 / 否 | 是 / 否 | 是 / 否 |
| Unknown | 是 / 否 | 是 / 否 | 是 / 否 |

请求必须 TX，确认必须 RX。匹配集合内出现矛盾方向时不挑选看似合理的一条。受限值、空确认值、无编号或缺少端点不可形成确定关联。链路肯定或否定只描述该确认，没有设备状态结论。M3 在线接口没有提供关联号时仍显示证据不足，不推断或新造编号。

### S01、S03 · 界面和留存边界

- [群组详情](../../src/Desktop/ViewModels/GroupActions.cs) 分开提示未确认、多个请求、多个确认、方向异常、缺编号、请求未留存和证据不足。[切回群组页](../../src/Desktop/ViewModels/ShellViewModel.cs) 重新通知该字段，离线清空总线后无需等待下一条输入。选择和群组计数保留。
- 同一会话按捕获序号从 1 起核对。总线清除后仅以清除时的末序号为新边界，不沿用旧帧。旧请求不能认领迟来的确认。若请求到确认所需的记录范围不连续，或覆盖使同号请求证据缺失，宁可保留待查。清除或新会话会建立新的证据范围，清除前应先导出需要保留的记录。
- 循环覆盖仅为队首所在会话保留已覆盖的请求关联号和序号边界，不留被移出报文的副本。关联号集合最多为页容量，超过上限或已知缺口时采取保守判定。不同编号正常留存的完整对仍可关联。重连的新会话独立。
- [Windows 窗口作业](https://github.com/pe-ter-hu/KNX-Simulator/actions/runs/51568265630/job/159380292117) 在实际 WPF 控件中核对正常引用、双请求歧义、未知方向、确认字段及清除后提示。检查日志中的「M4 WPF 双向唯一」记录。保留首轮窗口与原有 66 组测试。

### S02 · 查询开销

万条总线记录中放入两对不同编号的请求与确认。预热 32 次后，先固定一条请求连续核对 256 次，再交替选择两个请求共 256 次。Debian 13 x64、SDK 10.0.405、Release，同一机器交替运行两个版本各五次，每次重新启动测试进程。五轮 M4 结果均为旧版 28/49、修订版 49/49。以下为整批经过时间，单位 ms。

| 场景 | 旧版中位数 | 修订版中位数 | 修订版最小～最大 |
|---|---:|---:|---:|
| 固定请求 | 32.134 | 0.022 | 0.019～0.033 |
| 交替请求 | 32.512 | 35.552 | 30.384～100.081 |

旧版每次在追加锁内扫描。现仅在锁内取有界引用快照、核对版本与缓存最近一次查询。候选核对移至锁外，临时数组归还前清空。追加、清除、覆盖和筛选变更会失效缓存。扫描时版本变化保留待查。固定选择受益明显，交替选择仍为线性扫描，实测中位数增加且有波动。未建立全量关联索引。此项不测锁等待分布、持续输入、界面呈现或真实链路性能，不能据此判定 OFF-03 达标。

## 交接

[完整测试报告](../../TEST_REPORT.md) · [兼容范围](../../COMPATIBILITY.md) · [多对话统一交接](../../PROJECT_STATUS.md)。M3-D01 继续禁止隐式重传。实物网关、ABB USB、Windows 11、独立链路禁发、持续负载及八小时稳定性待验证。仅申请 00 第二轮复审，未验收或合并。
