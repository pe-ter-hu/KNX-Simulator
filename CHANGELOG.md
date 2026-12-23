# 版本更新记录

软件版本按 [ARCHITECTURE.md](ARCHITECTURE.md) 的规划节点管理；规划版本不代表实际发行版本。

## 2026-12-23 — M1 技术方案提请审查（未发布）

- `docs/m1-boundary-review` 分支的 [`a25200f`](https://github.com/pe-ter-hu/KNX-Simulator/commit/a25200f73603effaf246910fdd6f22ae6078d205) 新增 [M1-01～M1-05 审查稿](docs/m1/M1_REVIEW.md)、两幅静态布局图和 [20 条离线样例及预期](docs/m1/OFFLINE_CASES.csv)。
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
