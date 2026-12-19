---
name: kanhai-feature
description: 栗子看海独立功能的自然语言入口。新增页面或模块、改进已有功能、修复缺陷、继续指定需求或查询其状态。
---

1. 读根及工具 AGENTS.md、[使用说明](../../../SPEC-KIT.md)、[三方交接](../../../Rules/independent-agents.md)。先区分独立需求和 004–010 已登记的重构任务。独立需求不用默认指针，不调用会生成、改写或默认实施其他目录的上游技能。
2. 主 Agent 执行 `python -B scripts/feature_flow.py status`，按用户描述定位现有 slug。已存在的从 `status <slug>` 及 verification.md 继续。新需求据实确定 F 编号、标题和类型，由主 Agent 自行调用 new。只在有歧义、缺授权或关键产品取舍时询问。每次读写、分派、检查都明确传入 `specs/features/<slug>/`。
3. 按 Spec Kit 的需求、澄清、方案、任务和一致性分析步骤填写四份文档。先查实际行为与受影响消费者。默认复用桌面宿主、Application、Infrastructure、Contracts、Domain，按职责选用。新模块核对编号冲突、页面注册和导航、装配入口、加载、重入、切换与关闭、权限与回退、选测路由、架构与来源索引、手册与行为台账。仅在需求确有独立编译边界时说明理由并更新依赖检查。不自动引入插件加载器或执行发布。
4. 执行 `check <slug>` 和 `preview <slug>`，主 Agent 人工检查范围与覆盖。疑难路由人工补足，保留风险及理由。指向当前目录的任务直接按[执行流程](../../../Rules/agent-workflow.md)推进，禁止在默认功能上运行裸 implement。
5. 在本目录 `runs/<批次>/` 留存范围、快照索引、TE 基线或红例、开发自检、冻结清单、独立审查和验收记录。各角色复用同一 slug 和冻结版本。主 Agent 逐项核实双签后更新 tasks.md 与 verification.md，分列模拟、窗口、实机和未测风险。受阻时记录原因、解锁条件并继续可做事项。交接不自动签字，不更新 005 指针或其他需求的进度。
