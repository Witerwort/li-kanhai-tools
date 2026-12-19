# 栗子看海工具开发约定

适用于 本仓库 及子目录。主程序是 Windows 桌面应用，当前入口为 src/LiKanhaiTools.csproj、src/App.xaml.cs、src/Presentation/Shell/MainWindow.xaml.cs。业务覆盖主程序设置、直播互动、战绩监控、剧本编辑和当前战局。面向用户用简体中文。遵守当前用户授权范围和上级工作区约束。

公开检出不含历史规格、验收记录、打包脚本和本地 Spec Kit。涉及私有资料的流程须补齐相应输入，缺项记录为待验。新增源文件须同步登记 .gitignore 白名单。

## 独立需求入口

收到新增功能、独立模块、行为改进、缺陷修复或继续某项需求时，先按 [kanhai-feature](.agents/skills/kanhai-feature/SKILL.md) 和 [Spec Kit 说明](SPEC-KIT.md) 分流。打开工作区根目录时也直接读此入口。用户给出自然语言即可，主 Agent 负责定位、规格和交接。独立需求明确指定 specs/features/<slug>/，不得直接调用会重置 feature.json 的上游生成技能，也不得让上游实施步骤按默认指针回到 005。旧路线中已经登记的重构事项继续在原规格中办理。

## 开工前

1. 首次读 [技术与权限](Rules/always-on.md)、[工作流程](Rules/agent-workflow.md)、[代码风格](Rules/code-style.md)、[测试规则](Rules/testing.md) 及 项目原则（私有资料 .specify/memory/constitution.md）。同会话复用已读约束，后续只补变更及相关章节。
2. 在 [功能手册](docs/features.md) 定位 F 编号，查看 [源码归属](docs/compiled-sources.md) 和对应规格。功能基线见 001（私有资料 specs/001-modular-architecture/spec.md），当前架构见 003（私有资料 specs/003-desktop-architecture/spec.md），前期分层和缺陷回归见 002（私有资料 specs/002-feature-boundaries/spec.md）。已有规格和实际行为矛盾时先记录差异并澄清预期。
3. 使用 Spec Kit 的需求、方案、任务和一致性分析步骤。当前项目没有依赖 Git 才能工作的假设。不要自动提交、发布、重建仓库或覆盖他人未完成的修改。

## 必须遵守

- 需求与验收示例先于实现。行为修改先写会失败的自动化测试，确认失败原因正确，最小实现转绿，再重构。纯文档改动核对链接与事实。无法自动化的界面或实机行为给出可复现步骤并记录缺口。
- 视图仅负责交互、输入快照、绑定、提示与生命周期。新增业务判断放 src/Modules 下对应模块，纯规则不得依赖 WPF、磁盘、进程和网络。禁止通过复制第二套实现解决同类需求。
- 文件、战绩和实时战局分开授权。默认只读。未获具体授权，禁止直接改正式游戏、真实存档或个人数据，禁止运行部署、清理和线上发布脚本。测试用隔离输入。配置未知字段需保留，损坏配置不得静默重建覆盖。
- 以 C# 可空检查和现有项目命名为准。保留 XAML 事件契约、测试引用及原有公开入口。不得在 UI 线程等待长任务或在后台读控件。禁止用禁用测试、吞异常或移除校验让构建通过。
- 日常和模块按 Rules/testing.md 增量选测，默认不开窗口。界面测试须明确指定单例，其他列为待验。阶段结束统一核销完整验收，同版已有有效证据的窗口不重复启动。通过后在对应规格目录记录环境、执行命令、通过和未通过项。禁止把构建成功当作实机验收或发布许可。
- 影响按钮、字段、筛选、排序、写入或提示的变更同步更新手册和索引。改模块边界同时更新架构与检查。每次结束说明改动范围、行为差异、未测风险和是否已交付安装。

## 目录和修改范围

按 [目录职责](README.md) 找到对应页面、用例和适配器。禁止向根目录追加页面或服务、从底层调用视图、在测试替身和页面复制业务规则或借移动文件绕过检查。移动公共文件先核对外部引用，迁移时验证直接及间接消费者和索引，阶段结束执行 scripts/Test-Consumers.ps1。凡发现可复现的历史问题，补充最小回归测试，把约束写入对应 Rules 文件，记录已测及待测范围。

## 2.0 重构入口

涉及 004–010 时先读总纲（私有资料 docs/roadmap-2.0.md）、[工程工作流](Rules/harness.md)与当前进度（私有资料 .specify/memory/roadmap.md）。003 是迁移基线，004 当前工程图见 docs/architecture.md。单任务执行用 $kanhai-slice，证据审查用 $kanhai-review。

## 独立开发、审查与测试

每个模块批次按 [三方交接](Rules/independent-agents.md) 实际委派并复用三个不同的 Developer、[CR](.harness/agents/code-reviewer.md)、[TE](.harness/agents/test-engineer.md) 子 Agent。主 Agent 只负责规格、调度、证据核对与进度。以下分工优先于旧流程中的单人执行表述。
