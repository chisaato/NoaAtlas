# Issue Tracker：本地 Markdown

NoaAtlas 当前没有远端 Git 托管仓库（无 `git remote`），规格（Spec）、任务（Ticket）与设计讨论产物统一存放在仓库内的本地 Markdown 文件中。

## 目录布局

每个特性使用独立目录 `.scratch/<feature-slug>/`：

- `.scratch/<feature-slug>/README.md`：特性当前状态、已拍板结论与待确认问题索引
- `.scratch/<feature-slug>/spec.md`：经确认的完整规格说明
- `.scratch/<feature-slug>/issues/<NN>-<slug>.md`：按顺序编号的垂直切片 Ticket

已完成的特性：`.scratch/auth-oidc/`。
当前进行中的特性：`.scratch/openapi-go-cli/`。

## 命名与引用约定

- Ticket 文件使用两位序号前缀（`01-`, `02-`, ...），按依赖顺序排列。
- 每个 Ticket 顶部用 YAML frontmatter 或简短元信息标明状态、标签（取自 [triage-labels.md](./triage-labels.md)）和前置依赖。
- 引用领域术语时使用 [GLOSSARY.md](../../GLOSSARY.md) 中的规范词；涉及已拍板的架构权衡时链接到 `docs/adr/` 下的对应记录。
- 实施或评审时如发现新阻塞问题或范围变更，优先更新对应 `.scratch/<feature-slug>/` 文档，不另开散落文件。

## 本地与线上双写跟踪

- 本地 `.scratch/<feature-slug>/` 继续作为完整 Spec 与详细垂直切片 Ticket（`.scratch/<feature-slug>/issues/<NN>-<slug>.md`）的权威存档。
- 同时使用本机已登录生产实例的 `atlas` CLI（项目 `ATLAS` / `NoaAtlas`）同步维护线上需求与 Ticket：开 Ticket 时在本地写详版，在线上创建简明版（包含标题、简明目标/验收要点及本地文档路径引用）。
- 状态变更（开始实施 / 已完成 / 阻塞）时，同步更新本地 Markdown 与线上任务状态。
- 面向 Agent 的端到端执行流程（查询裁剪、创建与父子关联、`--agent-summary` 收口及 CLI/Keyring 约束）见 [atlas-dogfooding](../../.agents/skills/atlas-dogfooding/SKILL.md)。
