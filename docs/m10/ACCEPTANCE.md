# M10 产品数据库 · 首轮技术审查材料

[PR #13](https://github.com/pe-ter-hu/KNX-Simulator/pull/13) · feature/m10-product-database · 主线基线 21c299005f5fa55124ecaeb6f54246bd9465b9da · [送审代码 ff1e0a9](https://github.com/pe-ter-hu/KNX-Simulator/commit/ff1e0a94aab529f624fa22e33096813f64b2ca0a)。V2.4 仅为规划标识。PRD-02 部分支持，待 00 独立审查和用户验收。

## 实现与边界

| 编号 | 实际实现 | 核对重点 |
|---|---|---|
| 01 | Projects/Products 中的独立本机 JSON 快照，产品条目、共享应用静态字段、固定引用分开管理 | 复用 .NET 与 M8 快照写入方式。库文件 64 MiB、最多 2 万条、单包最多 5000 条映射。工程格式和依赖不变 |
| 02 | 工程管理 → 产品库 → 导入产品，后台读取、进度、取消、差异预览、确认和来源复核 | 与 M6 临时只读入口分开。预览和取消不入库，不改原包 |
| 03～04 | 保留厂家 ID、名称、目录路径、系列、产品名、型号、订货号、硬件名和版本。按厂家、分类、版本、状态筛选，支持中文、英文及 Unicode 检索 | 取来源声明，缺失显示未提供。多路径合并展示，不转换翻译资源 |
| 05～06 | 厂家、硬件及版本、产品、Hardware2Program、应用 ID 和数值版本共同组成键。ImportEvidence 核对原版本、应用号、长标识与映射声明 | 不按文件名或型号合并。多产品多应用需 CatalogItem 明确组合。不同版本须有可验证的应用和映射 ID，同 ID 内容不同拒绝 |
| 07 | 对象及引用原始属性、编号、功能文字、通信标志、DPT、位宽、直接参数及类型约束只读 | 不执行动态条件和模块，不编辑参数或编程。嵌套参数、模块等未支持结构限制绑定。不新增 DPT |
| 08 | 核对硬件属性、产品、映射、完整应用子树、Schema、厂家及目录证据。相同包和等价重打包不追加，冲突整包拒绝 | XML 属性排序后比较。未知子树保守保留在指纹中。附件、签名和翻译不作为定义。差异正文最多列 50 项字段 |
| 09 | 选择已保存工程设备与明确产品版本，核对差异后固定本机引用 | 工程 ID 与设备 ID 共同定位，登记产品键、定义指纹、型号和静态关联摘要。手建设备可由用户显式选择，不自动认定实物身份 |
| 10 | 新增版本保留旧版。预览显示受影响绑定数、对象、参数和属性变化。已固定版本禁止删除 | 换版限同厂、同硬件、同产品、同 Schema、无关联、静态字段相同且去除应用 ID 与版本后的应用子树一致。不能确认时保留旧版 |
| 11 | 首次写入、载入、手动备份、上版恢复、摘要与结构检查、合成目录版迁移、写入失败保护 | 健康库拒绝丢失或改变固定引用的备份。主库损坏时须人工核对全部备份引用 |
| 12 | WPF 和 MVVM 管理入口、产品详情、对象表、长属性换行与全文提示、差异及结果、绑定和备份恢复 | 实窗测试使用合成样本和注入的选取、确认回调。系统文件选择器及真人操作待核对 |
| 13～14 | EtsFile.ReadCore 观察同一批厂家 XML，沿用 ArchiveReader 路径、CRC、压缩比、尺寸、XML 限额、DTD、加密和命名空间检查 | 独立包限 11 和 20。无签名验证或完整 XSD 校验。Projects 不依赖通信驱动。M6 原入口、M8 编辑器、M9 转换和双页索引发布路径不变 |

### 来源与绑定

- 已有静态关联须提供原 .knxproj。按摘要、来源设备 ID 核对内嵌硬件、产品、映射和应用指纹，再经 Associations.Resolve 复核对象实例、组引用、版本、位宽及 DPT。工程内嵌资料优先，不跨版本拼接。外部映射缺少内嵌链时不能固定。带 ETS5 来源备注和型号但无有效关联的导入设备也暂不绑定。
- 沿用 SourceScope 与 ObjectAttributes.Differences。长短候选同时存在时核对定义、六项通信标志、继承、Priority、FunctionText、TextParameterRefId、ObjectSize、DatapointType、未知属性和命名空间。不能确认等价时拒绝。
- 改址与移动保留固定引用，型号或关联摘要变化提示失配。另存或恢复为新工程 ID 不继承绑定。直接复制相同 ID 的工程文件共享本机登记。跨机需另带产品库备份，单独工程文件没有绑定。产品库无法追踪其他机器或未登记副本。删除工程设备后库中旧登记仍可能阻止删版，未提供自动清理。

### 持久化与回退

- 检查预览归属、确认、工程上下文及来源变化，排他写锁下复核旧库摘要，临时文件刷盘、回读并检查结构和引用，再同目录原子替换。不晋升遗留临时文件。摘要只用于检错。合成 v1 目录首次更新前留存 .v1.bak，未知版本不加载。
- 本机目录为 `%LOCALAPPDATA%\KNX-Simulator\Products`。备份到新 .knxlib。恢复前保留整个目录，优先核对有效备份和设备固定版本。损坏时恢复可能回退绑定，必须核对预览，原损坏文件留作 .damaged，保留有效 .bak。主库不可读或超限时先离线保存并移走故障文件，再恢复。
- 库故障不改工程。回退代码保留原始资料、工程、库和备份，停用分支并返回基线。无需降级 M8 v2。严禁将产品包、备份、私有工程与敏感数据提交到仓库。

## 逐样本兼容矩阵

[thelsing/knx 固定提交](https://github.com/thelsing/knx/tree/980c047ad7fc5e27bf2fae95e48acde5d5e0b4fd/examples) 的 9 份演示包均为 M-00FA。按上游 GPL v3 许可本地核验，未上传原包或 XML。名称取产品 Text，独立型号字段及厂家名称未提供。硬件列为版本，应用列省略 M-00FA_A- 前缀。计数按定义 / 引用 / 直接参数 / 参数类型排列。绑定均为合成工程设备上的本地静态引用。所有样本均不支持参数编辑和设备编程。

| 文件 | 产品 / 订货号 | 硬件 | 应用 / 版本 | Schema | 静态计数 | 读取、识别、入库、绑定及冲突 |
|---|---|---|---|---|---|---|
| knx-demo-tp | Temperatursensor TP / IA4313 | 0 | ABCE-79-4DEB / 121 | 11 | 4/4/5/5 | 四项通过 |
| knx-demo-diy-tp | Temperatursensor TP / IA4313 | 0 | ABCE-79-4DEB / 121 | 11 | 4/4/5/5 | 四项通过，与 TP 同摘要，版本数 3 → 3 |
| knx-demo-ip | Temperatursensor / IA4312 | 0 | ABCD-78-D0EA / 120 | 11 | 4/4/5/5 | 四项通过 |
| knx-demo-rf | Temperatursensor RF / IA4313 | 0 | ABCE-79-BB60 / 121 | 11 | 4/4/5/5 | 独立库四项通过。与 TP 共用硬件和产品 ID 但定义冲突，共库拒绝 RF，保留 TP |
| knx-433 | KNX to 433mhz (DIO) / EC05 | 1 | 1074-0B-1A09 / 11 | 11 | 5/5/10/3 | 四项通过 |
| bme680 | BME680 BSEC / 0 | 0 | 0000-0A-C4E9 / 10 | 11 | 10/10/1/1 | 四项通过 |
| knx-pzem004t | PZEM004t / EC01 | 1 | 01B7-09-6954 / 9 | 11 | 9/9/5/5 | 四项通过 |
| knx-sonoffS20 | Schaltaktor / 123 | 10 | 0001-0B-5703 / 11 | 11 | 3/3/0/0 | 四项通过，未取得静态参数 |
| knx-h8i8o | H8I8O / H8I8O | 1 | 07E7-01-6236 / 1 | 14 | 不适用 | 原始 XML 对照表头。M6 拒绝该 Schema，M10 四项均未支持 |
| [XKNX Test2](../m6/ACCEPTANCE.md) | M-0002，JRA/S4.230.2.1 / 2CDG 110 121 R0011 | 1 | M-0002_A-A066-14-550B / 20 | 20 | 130/303/未测/未测 | 工程可读，内嵌产品可识别。M9 仅保留 1/7 静态关联。未作为独立包入库或配套绑定 |

混合库按 TP、433、BME680、DIY、IP、RF、H8I8O、PZEM、Sonoff 顺序测试。每次成功后选用新的合成工程设备，确认固定版本并重开库核对。得到 6 个版本、7 次绑定，RF 另用空库验证。未连接硬件，未将 Test2 拼接到演示包。

### SHA-256 来源摘要

| 样本 | 摘要 |
|---|---|
| knx-433.knxprod | 47248ae753ef25f02d8ef8ad23d734d793cfd22347f7ead7de27d25fb8be2128 |
| bme680.knxprod | d679e07ab4980c2ebc48d7271182b8dcb60c8a4a5a4f2c240c7adbf22e88c5e2 |
| knx-demo-ip.knxprod | 531caccdc6a3d80037cd9703280a882fcad0acf04d5774820bfa135f93fc8891 |
| knx-demo-rf.knxprod | 66dce03351d400a2b7d895e78db86a358a380468d2be1cb1469933d77142b0d0 |
| knx-demo-tp.knxprod | 1227c078c9b77cd4e254ed4f3088c011fc02acc69de3b3809b3e051d068c410f |
| knx-demo-diy-tp.knxprod | 1227c078c9b77cd4e254ed4f3088c011fc02acc69de3b3809b3e051d068c410f |
| knx-h8i8o.knxprod | 02c4a7f380e125c8f7746028b0839820e1dcdf52b76744746b0f9dadf5dfd3da |
| knx-pzem004t.knxprod | 0bdb8f3a8b8d66484a065a4098daeedc54cb7dd16929b3f247a97a4bd0ed2080 |
| knx-sonoffS20.knxprod | 678ea6b5b510a37613ee8d8237ea75207181a4e48d38d62ae9ce2976749cc31c |
| Test2 | 15cfd093017c8f258d78674b0f964195e96485b3daab555587b238bdb49ed8c5 |

## 合成矩阵与复核入口

| 厂家 / 来源 | 产品、订货号与硬件 | 应用及版本 | 结果和边界 |
|---|---|---|---|
| M-1、M-2，合成 /20 | P 客厅灯，Ax6，ORD8，H 版本 2 | HPAPP → APP 9 | 同名、同型号与同订货号按厂区分。M-1 同硬件增加 Q。H3 版本 3 的 P3 可共存 |
| M-1，合成 /20 | P，Ax6，ORD8，H 版本 2 | APP10 10、APP12 12、APP13 13、UN 14 | APP10 改引用拒绝升级，APP12 等价结构先取消再确认，APP13 改动态结构拒绝。UN 含模块，仅查看 |
| M-1，Fixture.ImportFile 工程及同源包 /20 | P，订货号开关，H 版本 2 | HP → APP 9 | 按来源摘要、设备、对象与组核对。错配拒绝，同源绑定通过 |
| M-0001，Fixture.Product /11 | M-0001_P，T1，M-0001_H 版本 3 | M-0001_HP → M-0001_A 7 | Windows 合成产品、设备、备份与实窗 |

合成 ZIP 临时生成，归档时间可变，按 [Fixture](../../tests/M6.Tests/Fixture.cs)、[ProductCases](../../tests/M6.Tests/ProductCases.cs) 与 [Windows 用例](../../tests/M2.Windows/ProductWindowTests.cs) 复核。不把合成 ID 认定为真实厂商。

| M10 用例 | 实际检查 |
|---|---|
| 1～6、52 | 预览和取消、原包字节、目录、Unicode、检索、属性顺序与等价去重 |
| 7～20 | 六项标志、优先级、文本、位宽、DPT、扩展与命名空间冲突、继承 |
| 21～32、53、56 | 版本、硬件归属和编码、悬空映射及定义、保护标志、类型约束、跨厂和多产品 |
| 33～40、47～48、54～55 | 过期上下文、引用保护、并发提交、改址移动、另存、内嵌冲突、同源绑定、升级取消、模块及动态差异 |
| 41～46、49～51 | 恢复、锁冲突、取消、源变化、路径截断和大包、筛选、双页历史、零隐式发送、依赖、空库、迁移及临时文件 |

[测试报告](../../TEST_REPORT.md) · [最终 Windows 作业](https://github.com/pe-ter-hu/KNX-Simulator/actions/runs/52207349872/job/161442834177)。在根目录按 [工作流](../../.github/workflows/m2-desktop.yml) 完整回归。专项可单独执行以下命令，变量使用上表已授权的本地样本路径。

```powershell
dotnet build KNX-Simulator.slnx -c Release -warnaserror
dotnet run --project tests/M6.Tests -c Release --no-build -- --m10
dotnet run --project tests/M6.Tests -c Release --no-build -- --verify-sample $sample
dotnet run --project tests/M6.Tests -c Release --no-build -- --m9-sample $test2
dotnet run --project tests/M6.Tests -c Release --no-build -- --m10-sample $product
```

--verify-sample 分别使用 Test2 和 TP。--m10-sample 逐份用独立临时库导入、重开和复查重复，Schema 14 为拒绝样本。混合库与合成设备固定另行核对，不计入 56 组。未验证真实多厂家配套、同产品多版本升级、Windows 11 目标机、突然断电和硬件。由 00 按授权资料组织后续补证。
