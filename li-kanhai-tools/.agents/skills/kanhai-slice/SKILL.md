---
name: kanhai-slice
description: 栗子看海 2.0 按模块批次执行、增量验证和阶段验收。
---

先分流。新增、改进、修复及已指定的独立需求先读 [kanhai-feature](../kanhai-feature/SKILL.md)，按明确 slug 继续，不进入下方默认指针步骤。以下仅用于已登记的重构路线。

1. 按 AGENTS.md 和 Rules/harness.md，先看当前指针及进度末条。相同上下文只补读变更的规则和对应 F/FR/TC 段。合并同模块任务，记录范围、风险、恢复点和验证级别。
2. 按 Rules/independent-agents.md 独立委派三人。TE 先取基线或红例，Developer 连续实现并交简短差异，主 Agent 冻结，CR 审查通过后 TE 正式测试。
3. 按 Rules/testing.md 选择新增、受影响及高风险专项。失败仅重审变更并复跑失败和影响范围，保留旧证据。仅双通过的范围可勾选。用一行记录版本、结论、缺口、下一步。
4. 继续下一批。阶段结束统一执行全量验收，证据齐全才推进阶段。
