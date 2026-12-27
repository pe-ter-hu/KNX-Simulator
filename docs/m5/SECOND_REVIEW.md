# M5 第二轮复审记录

05 提交给 00 项目总控，2026-12-27。依据 [第一轮审查](https://github.com/pe-ter-hu/KNX-Simulator/pull/8#pullrequestreview-6513874066)和[补充审查](https://github.com/pe-ter-hu/KNX-Simulator/pull/8#pullrequestreview-6515980801)，以补充要求为准。结论待 00 独立复核。原交接 20120b7 到[本轮代码 5ae0dce](https://github.com/pe-ter-hu/KNX-Simulator/compare/20120b75ec93d4e7fd42c60dc65dc19d4fe8ec19...5ae0dce6fa55bd691c579c7d476b543cda207bdd)改动 13 个产品文件、3 个测试文件。未改变模块依赖、协议发送授权和适配器能力。

第二轮[正式结论](https://github.com/pe-ter-hu/KNX-Simulator/pull/8#pullrequestreview-6518312578)为有条件认可。F01、F03 关闭，S01～S03 认可。F02 的队列尾弃与新增 F04 见[第三轮修订](THIRD_REVIEW.md)。本页的命令和校验值按第二轮检出目录 d2f1c85 复现。

## 如何重做新旧对照

在本轮仓库根目录以 Bash 和 SDK 10.0.405 执行。仅向临时检出目录复制相同的[入口和模拟提供方](../../tests/M5.Tests/Program.cs)及[新增断言](../../tests/M5.Tests/Revision.cs)，不替换旧版产品代码。请在独立目录运行，保留失败输出供审查。

```bash
old=$(mktemp -d)
git worktree add --detach "$old" bc7e6adcba5fe077b141cfb08d8abe5ebb06b2cc
cp tests/M5.Tests/{Program,Revision}.cs "$old/tests/M5.Tests/"
git -C "$old" diff --exit-code HEAD -- src
for f in Program.cs Revision.cs; do cmp "tests/M5.Tests/$f" "$old/tests/M5.Tests/$f" || exit 1; done
for dir in "$old" .; do
  dotnet build "$dir/tests/M5.Tests" -c Release -warnaserror || exit 1
  for run in 1 2 3; do
    rc=0
    dotnet "$dir/tests/M5.Tests/bin/Release/net10.0/M5.Tests.dll" --review || rc=$?
    echo "$dir run=$run exit=$rc"
  done
done
```

两端逐字节相同的测试文件 SHA-256 为 Program.cs `f7f470063dbcdd03a102235d2b2b6f91a1779d9f8bd5e31b9b08dd9839693fa6`、Revision.cs `cfeeadda7d671898a8f8b014113f4683c3e2b59d4afa7ed3e80e0129ae7fec93`。三次单独启动结果一致。以下按每批通过组数列示。旧版均退出 1，修订版均退出 0。重复执行不累计组数。

| 专项 | bc7e6ad | 5ae0dce | 旧版可观察现象 |
|---|---:|---:|---|
| F01 停录 | 1/4 | 4/4 | 正常退出、失败回退、拔插后三条路径均恢复了已停的群组，群组/总线 1/1 |
| F02 完整性 | 1/6 | 6/6 | 三种截尾路径当前与三轮另存均误报唯一，另有矩阵和清除边界失败 |
| F03 来源 | 0/3 | 3/3 | 两行撤销来源均变成工程索引，在线原序号与相对毫秒全为 0 |
| S01 跨会话手选 | 0/1 | 1/1 | 第二个会话同址也被重解释 |
| S02 模式与提示 | 0/1 | 1/1 | 在线独占空页仍显示等待链路报文 |
| 合计 | 2/15 | 15/15 | 原本通过的停总线与故障对照、完整关联与暂停显示对照继续通过 |

## M5-F01　停录意图

在[独占切换](../../src/Application/ExclusiveMonitor.cs)时阻塞模拟旧适配器的释放，等待当前会话清空。通过可执行的页面命令停止一页，再释放栅栏。原版在进入前记住旧开关，退出时覆盖用户操作。[修订版](../../src/Application/OnlineWorkspace.cs)在原分发锁内分别记住两页最后接受的意图，独占只暂停群组分发，恢复时复核链路能力。仍由单一维护循环切换。

核对正常退出、进入失败后恢复和模拟拔插。注入旧回调及新 RX，只有后者计数，停群组得 0/1，停总线得 1/0。旧切换、旧发送均拒绝，发送调用为 0。手动重启后再输入，两页均正常追加。恢复失败应进入故障、两页关闭。

## M5-F02　确认和留存范围

用同号、同目标、同 APDU 的 TX 请求 Q、RX 肯定 P、RX 否定 N，间隔 100 ms。X 为无关帧。QPNX 和 QNPX 各固定留 Q，对后三条逐条开关总线记录。每组在第 2 条查询一次，推进到文件末尾，再查当前、群组详情和重开文件，逐行核对 HEX。

| 留存 | 原版当前 / 重开 | 修订后预期 |
|---|---|---|
| 1、2 | 唯一 / 唯一 | 两边均不得唯一 |
| 1、2、4 | 唯一 / 证据不足 | 两边均不得唯一 |
| 1、2、3 或全部 | 多个确认 / 多个确认 | 保持多个确认 |
| 其余含 Q 的组合 | 没有唯一关联 | 继续拒绝唯一关联 |

- QPN 只播放前两条后停止，或关闭总线记录后推进到末尾，或暂停回放截取快照再继续到完全读完。三条路径的两行快照各连续重开、另存三轮，每轮均为证据不足。P 行仍显示链路肯定，继续读完的原播放显示多个确认。
- [总线缓存](../../src/Diagnostics/MonitorBuffer.cs)同时核对预期条数、漏录、原会话和首次命中之后的缺号。记录缺失时使已缓存的查询失效。保存时在同一锁内冻结范围与行集，锁外写文件。筛选、覆盖和已知缺口向后传递。v2 整份快照采用保守标志，部分留存可能限制同文件中其他原会话的关联。原始帧不受影响。
- [导入](../../src/Diagnostics/BusSnapshot.cs)将 v1、已有部分标记、原会话首序号非 1 或中间缺号视为证据不完整。v1 即使条目连续也不能排除旧版截尾，另存 v2 不提升可信度。v2 记录的是保存时已知的留存范围，无法证明物理总线从未漏帧。
- 正常 v2 对照覆盖 TX/RX/未知方向九格。只有 TX 请求与 RX 确认可唯一。暂停显示不影响记录，QP、QQP、QPNX 在后台收齐和三轮重开后分别为唯一关联、多个请求、多个确认。另测清除、容量 2 的覆盖、v1 兼容和原有筛选另存用例。

## M5-F03　群组解释和导出

1. L 带样例索引保存并回放。选择 L01、L05，手选 5.010 后撤销。用[原捕获来源](../../src/Diagnostics/SampleInterpretation.cs)重算解释，核对候选、值、DPT、版本、总线原解释和群组 CSV、JSON。两行来源均回到样例索引，L05 恢复 5.001。
2. 模拟在线输入 3 条组写，总线保存后断开，再打开回放。[群组导出](../../src/Diagnostics/GroupSnapshot.cs)保留当前序号和 Replay 来源。原序号取原捕获 1、2、3，在线不适用的原相对毫秒为空。仅保留原第 3 条时，当前为 1、原为 3。直接在线及离线样例导出保留原字段约定。

## 建议项处理

- S01 已按原会话（含接口身份）和目标地址隔离[历史手选](../../src/Application/ReplayWorkspace.cs)。覆盖现有行和后续输入，重放、换文件仍重置。
- S02 已区分原始模式空页、历史进度与缺口、未知方向，以及重复标志的受限与未提供状态。L15 不进入可信的「否」。DispatchInfo 仅在群组布局显示，按补充审查保留。
- S03 最终代码的持续负载与实际窗口证据见[测试报告](../../TEST_REPORT.md)。M4 缓存只复用上一次相同请求，交替查询仍可能线性扫描。保留性能观察项，不新增第二套索引。

完整回归命令、限制与回退见[验收单](ACCEPTANCE.md)。保留 M3-D01 禁止隐式重传，链路确认不代表设备已执行。
