# 独立功能的 Spec Kit 工作流

用户直接描述想改的行为，主 Agent 按[功能入口](.agents/skills/kanhai-feature/SKILL.md)组织工作。无需逐条发 Spec Kit 命令。不要在独立需求上直接运行上游生成、规划或实施技能。生成技能可能直接重写 `.specify/feature.json`，实施技能可能按默认指针误入 005。

## 怎么提出需求

- 改进示例。「给战绩加一个按武将别名查找的筛选框，清空后恢复原来的排序。」
- 修复示例。「修复战绩切换存档后还显示上一局摘要的问题，补上明细加载失败的回归。」
- 新页面示例。「增加一个只读的资源对比页，离开再回来保留所选两座城市，不要写入游戏。」

前两者可在已有 F03 下分别立项。小改进聚焦已有入口、受影响行为和相邻回归。修复写清触发条件、正确结果和原错误证据。独立模块还要查重、分配空闲编号、确认跨层装配和生命周期。F13 只作示例，不预留编号，不创建实际页面。既有 12 项登记表、路由或脚本若需扩展，须单独纳入该需求的范围和验证。

用户说「继续战绩别名筛选」或「继续 record-alias」即可。主 Agent 先列出独立目录，按标题、编号和已交接证据定位。多个匹配无法区分时才请用户指定。一个 F 号下可有多项需求，跨需求引用始终带 slug，例如 `record-alias/FR-F03-001`。不得借用另一个目录的同名任务或签字。

## Agent 操作

在工具目录用项目 Python 运行。以下仅示范内部操作，示例不自动执行。

```powershell
python -B scripts/feature_flow.py status
python -B scripts/feature_flow.py new record-alias --feature F03 --title "按武将别名查找战绩" --kind enhance
python -B scripts/feature_flow.py status record-alias
# 填写规格、方案、任务与分析后
python -B scripts/feature_flow.py check record-alias
python -B scripts/feature_flow.py preview record-alias
```

类型为 `enhance`、`fix`、`module`。slug 用小写字母开头，可含数字和单连字符，最长 64 位。新建只写 `specs/features/<slug>/`，已有目录只接续。保留五份文档首行和字段标签，替换所有待填内容。先明确可观察结果、失败和撤销，再规划职责、文件、兼容和风险。新增模块还要填写模块注册项，见入口清单。

|文件|填写及追加格式|
|---|---|
|spec.md|每条需求一行 `- FR-F03-001：行为`，验收例用 `- TC-F03-001 FR-F03-001：条件、操作、可观察结果`。正向、异常和边界按需分别追加 TC。|
|plan.md|每条需求一行 `- FR-F03-001：方案`。每个受影响文件一行 `- 路径：src/Modules/Records/RecordViewModel.cs`，用工具内正斜线相对路径。无需将外部来源伪装成本地文件，在风险栏登记并人工审查。|
|tasks.md|保留三方职责，格式为 `- [ ] T001 FR-F03-001 TC-F03-001 任务：方法与预期`。从 T001 连续追加，不删除、重排或复用编号。按同版证据勾选。|
|analysis.md|逐个验收例记录 `- FR-F03-001 TC-F03-001：覆盖、风险、缺口及处理`。主 Agent 人工核对需求、权限、方案与实际测试语义。|
|verification.md|滚动记录批次、证据路径、版本、未完成项、阻塞和下一步。保留历史结论，按[三方交接](Rules/independent-agents.md)复核同版证据。|

`check` 调用真实 PowerShell 7 前置检查，显式指定需求目录且禁止持久化。它只核对结构、必填项和编号关联，不能证明需求正确、测试通过或授权有效。`preview` 只调用现有增量脚本的 `--plan`，不会运行构建、窗口或测试。未创建的文件、未登记路由、工程文件或其他不能自动选测的项要人工列出消费者、风险和测试，待文件就绪后重试。不能删掉未知路径以求预览成功。按[测试规则](Rules/testing.md)另行执行具体检查，保留 PENDING UI。

## 本地环境

公开仓库不附带上游工具和历史规格。创建需求和预览路径可使用 Python 3；执行 check 还需要 PowerShell 7 和与 [Spec Kit v1.5.0](https://github.com/github/spec-kit/releases/tag/v1.5.0) 兼容的 .specify/scripts/powershell/check-prerequisites.ps1 及其依赖。缺少时检查不会通过。新增需求文件默认不进入 Git，按实际公开范围逐项登记。
