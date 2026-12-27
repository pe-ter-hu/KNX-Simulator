# M5 总线监视器 · 软件阶段最终验收

2026-12-27，用户批准 M5-01～M5-12 软件阶段最终验收及 [PR #8](https://github.com/pe-ter-hu/KNX-Simulator/pull/8) 合并。M5-F01～M5-F04 全部关闭，M5-S01～M5-S03 全部认可。最终程序 [3ecd17a](https://github.com/pe-ter-hu/KNX-Simulator/commit/3ecd17ab5be2f4dff9ac61e9b23c505c5b5455f6)，统一交接 [03730c6](https://github.com/pe-ter-hu/KNX-Simulator/commit/03730c619229e115f3e700a001c1f625af0e1267)。[第三轮正式复审](https://github.com/pe-ter-hu/KNX-Simulator/pull/8#pullrequestreview-6518725585)通过，无新增必须修改项，无须调整长期架构。合并结果及主线复测见 [PR #8](https://github.com/pe-ter-hu/KNX-Simulator/pull/8) 的总控记录。

- M5-F01 独占停录意图、F02 队尾丢弃与历史缺口、F03 DPT 来源与群组导出、F04 普通缓存会话隔离均已复核。S01 跨原会话手选、S02 诊断提示、S03 模拟性能均认可，交替查询性能继续观察。
- 保留 M3-D01 禁止隐式重传、M4 双向唯一关联及方向校验。旧 v2 无标记的连续前缀须结合原采集日志核验。同一会话清除前存在尾部缺口时，清除后的关联可能仍为证据不足，继续观察。详见[兼容限制](../../COMPATIBILITY.md)。
- Windows 11 目标机、真实 KNX 网关、ABB USB、实物独占与恢复、物理 ACK 与设备反馈、独立物理禁发、真实持续负载、T2/P95/P99 及八小时长稳均待验证。软件及模拟证据见[测试报告](../../TEST_REPORT.md)。

## 05 送审依据（历史）

05 → 00，2026-12-27。基线 [main 7ab66e2](https://github.com/pe-ter-hu/KNX-Simulator/commit/7ab66e2358ac923cbb87b8e13093ef625cccb46b)，分支 `feature/m5-bus-monitor`。对应 MON-04、DIA-02。阶段待验证，未合并。以 [M1 批准方案](../m1/M1_REVIEW.md)、[样例](../m1/OFFLINE_CASES.csv)、[M4 复审](../m4/CONFIRMATION_REVIEW.md)为判据。

## 第三轮复审核对结果（00）

[00 第二轮复审](https://github.com/pe-ter-hu/KNX-Simulator/pull/8#pullrequestreview-6518312578)已关闭 F01、F03，认可 S01～S03。00 已以 [3ecd17a](https://github.com/pe-ter-hu/KNX-Simulator/commit/3ecd17ab5be2f4dff9ac61e9b23c505c5b5455f6) 完成以下复审。见[第三轮复审材料](THIRD_REVIEW.md)及[测试报告](../../TEST_REPORT.md)。

- [x] F02 在容量 2 和 64 的离线队列对调肯否次序。最后一帧丢弃后，当前群组不引用唯一确认。单帧仍保留，断开保存、重开及三次重存均可见缺口。
- [x] F02 模拟在线队列容量 2 和 2,048。核对入队丢弃与归档计数，检查消费者排空前、断开后和首次关联查询后截取的快照。正常 QP/QN 仍唯一，QPN/QNP 仍为多个确认。
- [x] F04 在普通缓存里漏录 A 后改用同接口或异接口的会话 B，容量 2 和 10,000 各验。留存的 A 不能误认唯一，B 的完整对保持唯一。A 全覆盖后不能污染 B。
- [x] 复跑原 119 组和新增 14 组、Windows 实窗及 600 秒模拟。分别记录计数、迟到与待验证事项。确认 M3-D01 和 M4 双向唯一及方向校验保留。

## 第二轮复审入口（历史）

第一轮结论为有条件认可。请 00 以 [5ae0dce](https://github.com/pe-ter-hu/KNX-Simulator/commit/5ae0dce6fa55bd691c579c7d476b543cda207bdd) 独立复核。原送审对照、16 种留存组合、三轮重存、方向矩阵及建议项处理详见[第二轮复审记录](SECOND_REVIEW.md)。以下为当时的送审范围，结论见上方第二轮正式复审。

- [x] F01 在模拟旧接口释放阻塞期间分别停录，核对独占退出、回退、恢复失败、拔插、旧回调和手动重启。
- [x] F02 对调肯否顺序，前两行或只漏中间一行均不能唯一关联。分别核对当前页面和重开文件。完整源仍区分唯一与歧义。
- [x] F03 L01/L05 撤销后恢复样例索引。在线历史群组 CSV/JSON 保留原捕获序号，样例专有时间为空，筛选后当前 1 对应原 3。
- [x] S01～S03 核查跨会话手选、可见模式与字段可信度、最终代码的 600 秒模拟负载和未验证边界。

## M5-01 代码审查与差距

| 基线实况 | 本轮处理 | 可复核入口 |
|---|---|---|
| M2 已有 L/R 确认与退出、双页、默认停录、列控制、暂停冻结和独立环形缓存 | 沿用原操作和 11 列布局，加入可选诊断列、筛选、分类、定位和保存 | [监视器](../../src/Desktop/ViewModels/MonitorViewModel.cs)、[诊断](../../src/Desktop/ViewModels/BusDiagnostics.cs) |
| M3 已有能力快照、独立协议日志、有界队列和单次授权，在线流固定为链路 | 保留同一消费者及发送门禁。内部构造允许指定已核验的模式，默认仍为链路。独占切换只使用原维护循环 | [协调](../../src/Application/OnlineWorkspace.cs)、[专用入口](../../src/Application/ExclusiveMonitor.cs) |
| 解析已保留原字节、偏移、损坏原因和受限值，只识别短 ACK | 识别 TP1 标准帧和独立短确认，未知短码保留为异常。协议、解析、链路否定、物理非肯定分账 | [解析器](../../src/Knx.Core/FrameDecoder.cs)、[记录](../../src/Diagnostics/MonitorRecord.cs) |
| M4 有群组导出和双向唯一检查，缺少总线历史格式与播放时钟 | 群组格式不变。新增总线不可变快照、受限导入、独立只读回放和筛选证据保护 | [文件](../../src/Diagnostics/BusSnapshot.cs)、[播放](../../src/Application/ReplayWorkspace.cs)、[缓存](../../src/Diagnostics/MonitorBuffer.cs) |

## M5-02～06 能力、切换与证据

1. Tunneling、Routing 与当前 USB 均为链路视图。窗口只展示已识别能力，悬停视图标题查看快照。现有适配器未实现专用独占入口，不能通过切页或文件声明启动。USB 仍要求已激活 cEMI、总线连通和链路模式。
2. 在模拟提供方核实链路、原始帧及恢复均支持。确认后再核会话与在途发送，撤销发送入口，排空旧队列、取消接收、释放接口，复核同一接口的独占、只听、不可并行和恢复能力。独占时不分发群组。取消保持原状，进入失败尝试恢复，释放或恢复失败停在故障。拔插只重试当前模式，重开生成新会话。退出按两页最新有效操作和恢复后能力决定记录开关，切换中已接受的停录持续有效，空档不补录。真实设备将来须在打开前验证身份，在释放时复原硬件并上报失败。
3. L 两页记录，预期群组 12、总线 16。L11 是历史 TX，L12 链路肯定，L13 独立业务行，L14 链路否定，L15 长度不足。单次发送结果见群组页，隧道应答与接口错误见会话诊断，均不能证明实际设备动作。链路行不补 TP1 ACK。保留 M3-D01 和 M4-F01/F02。
4. R 取消切换后仍处于 L。确认进入模拟独占后群组停用。输入四条，核对 R02 独立 ACK、R03 尾字节 3A 与计算 3B、R04 重复。L15、R03 可提取的值保留受限标记，未提供、不适用、解析失败单列。退出只回到新的有效 L 或未连接。无实物授权。
5. 在 L 按地址 1/2/3、RX、重复「是」和 L_Data.ind 查询，仅 L04。重置后只看异常应见 L14、L15。按当前序号或会话 GUID/序号定位。暂停显示后继续输入，恢复核对新增与覆盖。记录开关、覆盖、筛选、入队丢弃、协议异常分别核对。每页自清除以来累计追加等于留存加覆盖，直接分发无第二级队列。群组手选后总线关键字 5.001 仍应只命中 L05、L08、L09。

## M5-07～09 文件与回放

- 点击保存时截取全部后台留存或当时的筛选条件与留存集，暂停不取冻结画面。序列化和筛选在锁外，写同目录临时文件，成功后替换。空集拒绝保存。取消、失败不清空缓存或覆盖旧文件。打开前确认结束在线连接并取消恢复，清理失败停止。导入失败保留记录，已经释放的接口不自动重连。
- 本地 `.knxbus` 写 v2，读 v1 和 v2。v1 保留单帧证据，因不能排除旧版截尾，不据此认定唯一关联。以小端写入 6 字节 ASCII KNXBUS、Int32 版本、Int64 UTC ticks、Int32 条数，每条为 Int32 长度与 UTF-8 JSON，末尾附前述内容的 32 字节 SHA-256。限 1～10,000 条、每块 64 KiB、原始交付每条至多 4096 字节、全文件 64 MiB。开发过程中的临时文件无跨提交兼容保证。拒绝损坏、未知版本、非法切片、逆序捕获或不一致会话。校验只检出损坏，不能认证来源。
- 每条保存原 Capture、能力、时间与时钟、原方向、原始字节及解码切片、T1、原间隔、候选 DPT、样例索引与范围不完整标志 Partial。按原证据重新解析，保留路由 TX 语义。不含连接配置、写入草稿、筛选词、口令或密钥配置。拒绝疑似敏感元数据。文件未加密，原始报文、接口标识和地址按现场资料保护。仅记录业务帧，协议控制日志与操作结果仍属会话诊断。
- 打开历史后先开启所需页面记录，再开始。按原顺序与间隔调度，支持 0.25、1、4、16 倍，每次最多推进 256 条。暂停回放冻结输入，暂停显示只冻结该页。原始或混合模式文件仅总线可记录。历史会话为 Replay，接收包含原 TX，物理发送无入口。读完、停止均回到离线就绪。重放、换文件重置解释和会话。转在线须结束后显式选择并连接。
- 回放序号与原始序号分开，详情可查两者。v2 使用原有条目布局，Partial 扩展为保存当时已知的不完整范围。从 3ecd17a 起，已知入队尾弃也写入 Partial。筛选、未播完、漏录、清除或覆盖导致留存不全时，即使剩下连续前缀也不能作唯一确认依据。再次保存仍保留限制。复现时输入一请求和两确认，筛掉链路否定后再保存，剩余链路肯定仍只表示该行自身状态。

- 旧 v2 连续前缀若未标记末尾丢弃，无法仅凭文件恢复这一事实，重存也不能消除此限制。请核对当时的丢弃记录。既有 v1 和已知不完整 v2 的保守判定不变。详见[兼容清单](../../COMPATIBILITY.md)。

## M5-10～12 复测与回退

在仓库根目录使用 SDK 10.0.405。Windows 实际窗口使用桌面会话，截图见 Actions 的 m2-wpf-views。十分钟软件持续输入需单独运行。

```powershell
dotnet build KNX-Simulator.slnx -c Release -warnaserror
dotnet run --project tests/M2.Tests -c Release --no-build
dotnet run --project tests/M3.Tests -c Release --no-build
dotnet run --project tests/M4.Tests -c Release --no-build
dotnet run --project tests/M5.Tests -c Release --no-build
dotnet run --project tests/M5.Tests -c Release --no-build -- --review
dotnet run --project tests/M5.Tests -c Release --no-build -- --input-loss
dotnet run --project tests/M2.Windows -c Release --no-build
dotnet run --project tests/M5.Tests -c Release --no-build -- --soak
```

实测见[测试报告](../../TEST_REPORT.md)。请 00 独立复测以上各项，重点核对未知能力、失败释放、迟到回调、双向唯一、筛选缺口、停止回放后禁发。保留 Windows 11 目标机、真实网关、ABB USB、独立物理链路观察、T2 和八小时长稳。未合并时停用分支即可回到已验收主线。若后续获准合并，出现回归由 00 在独立分支撤销对应合并并复跑主线基线。保留原始历史文件。首轮程序无法读取 v2，不得通过修改版本号降级。仅需撤回本轮时，在独立分支按交接、代码逆序撤销并复测。回退到 d2f1c85 会重新引入本轮两个缺陷，不作为验收版本。
