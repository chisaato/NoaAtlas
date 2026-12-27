# Issue Tracker：本地 Markdown + `atlas` CLI 双写适配（Option A）

NoaAtlas 采用**双写模式**推进 Dogfooding：

- **本地 `.scratch/<feature-slug>/`**：完整 Spec、已拍板决策、垂直切片 Ticket 与验收细节的权威存档。
- **线上 NoaAtlas（`atlas` CLI，默认项目 `ATLAS`）**：简洁的父子任务树、原生 DAG 阻塞/先后依赖边、状态流转与 `--agent-summary` 收口记录。

> **Conventions**
> - 默认项目前缀：`ATLAS`（必要时通过 `atlas get projects` 确认）。
> - 当前仓库无远端 Git Forge（无 PR / `git remote`），**PRs are NOT a request surface**；所有需求、分诊与实施追踪均通过本地 `.scratch/` 与 `atlas` CLI 完成。
> - 涉及 DAG / 关联类型 / 星图命令前，可运行 `atlas compat` 确认目标服务端能力版本。
> - 完整 Dogfooding 执行手册（Keyring 隔离、输出裁剪、以及 Breaking API 升级窗口/断网时的「不阻塞 / 不丢失」原则）见 [atlas-dogfooding](../../.agents/skills/atlas-dogfooding/SKILL.md)。
> - **Markdown 排版与换行规范**：通过 `atlas create --body`、`atlas comment`、`atlas patch` 写入内容时必须输出真实换行符与空行分段（列表逐行 `- `、代码块用三反引号围栏），禁止将多条要点粘成一整行；bash 中请使用 heredoc 或 `$'...\n\n...'`，不要传字面 `\n`。

## 目录布局（本地详版）

每个特性使用独立目录 `.scratch/<feature-slug>/`：

- `.scratch/<feature-slug>/README.md`：特性状态、已拍板结论、线上父/子任务 Key 映射表
- `.scratch/<feature-slug>/spec.md`：经确认的完整规格说明
- `.scratch/<feature-slug>/issues/<NN>-<slug>.md`：按依赖顺序编号的垂直切片 Ticket

每个 Ticket 顶部用 YAML frontmatter 标注 `status`、`labels`（取自 [triage-labels.md](./triage-labels.md)）、`atlas_key` 与前置依赖。

## When a skill says "publish to the issue tracker"

1. **先写本地详版**：
   - Spec 写入 `.scratch/<feature-slug>/spec.md`；
   - Ticket 按依赖顺序写入 `.scratch/<feature-slug>/issues/<NN>-<slug>.md`（依赖方排在被依赖方之后）。
2. **再写线上简明版（依赖顺序：先父任务，再前置阻塞任务，最后下游任务）**：
   ```bash
   # 创建父任务（Spec / Epic）
   atlas create "<Spec 标题>" -p ATLAS --priority Medium \
     --body "详细规格见 .scratch/<feature-slug>/spec.md"

   # 创建子任务并直接挂接父任务与阻塞边（被 ATLAS-10 阻塞）
   atlas create "<切片标题>" -p ATLAS --priority Medium \
     --parent ATLAS-1 --blocked-by ATLAS-10 \
     --body "详版见 .scratch/<feature-slug>/issues/02-xxx.md"
   ```
3. **回填映射**：把线上生成的 `ATLAS-N` Key 回写到 `.scratch/<feature-slug>/README.md` 与对应 Ticket 的 frontmatter。

## When a skill says "fetch the relevant ticket"

- 给定 `ATLAS-N` 时，同时读取线上状态与本地详版：
  ```bash
  atlas view ATLAS-N
  ```
  根据线上描述中的 `.scratch/<feature-slug>/...` 路径读取对应 `spec.md` 与 `issues/<NN>-<slug>.md`。
- 给定本地文件路径时，读取该文件并查其 `atlas_key`，用 `atlas view <KEY>` 核对最新状态、阻塞边与评论。

## Tracker Primitives（`atlas` CLI 命令映射）

| 能力 | 命令 |
| :--- | :--- |
| 查看单个任务（含父任务、关联边与评论） | `atlas view <KEY>` 或 `atlas get tasks <KEY> -o json` |
| 查询就绪任务（Frontier：未关闭且无未解决阻塞） | `atlas get tasks -p ATLAS --ready --limit 20 --fields key,title,state,priority,assignee,parent -o table` |
| 按 JQL 查询（含方向化关联） | `atlas query 'linkedIssues("ATLAS-12", "blocked_by") AND category != Closed' -p ATLAS --limit 20` |
| 查看依赖 DAG / 星图 | `atlas graph -p ATLAS` 或 `atlas graph --root <PARENT_KEY> -o dot` |
| 创建任务（支持父任务与阻塞边） | `atlas create "<title>" -p ATLAS --parent <PARENT> --blocks <B> --blocked-by <A> --body "..."` |
| 建立 / 移除关联边 | `atlas link <A> <B> -t blocks`（支持 `blocked_by` / `precedes` / `relates_to`）；`atlas unlink <A> <B> -t blocks` |
| 认领 / 取消认领 | `atlas assign <KEY> @<username>`；`atlas assign <KEY> none` |
| 流转状态 / 关闭任务 | `atlas mv <KEY> Active`；`atlas mv <KEY> Closed` |
| 追加评论 / Agent 收口摘要 | `atlas comment <KEY> --agent-summary "..."` |
| 检查服务端能力矩阵 | `atlas compat` |

## Wayfinding operations

处理范围模糊的大型探索型工作（`/wayfinder`）时：

- **Map 父任务**：在 `.scratch/<slug>/README.md` 维护探索地图，并在线上创建一个父任务（标题前缀 `[map]`），正文记录 Destination 与本地地图路径。
- **子决策 / 研究 / 原型 Ticket**：通过 `atlas create --parent <MAP_KEY> --blocked-by <PREREQ_KEY>` 创建，并用标题/frontmatter 标注角色（`wayfinder:research`、`wayfinder:prototype`、`wayfinder:grilling`、`wayfinder:task`）。
- **查看当前 Frontier**：
  ```bash
  atlas query 'parent = "<MAP_KEY>" AND isReady = true AND category != Closed AND assignee is EMPTY' \
    -p ATLAS --limit 20 --fields key,title,state,priority,blockers -o table
  atlas graph --root <MAP_KEY>
  ```
- **认领防冲突**：开始推进某个 Frontier 子任务前，先执行 `atlas assign <KEY> @<user>` 与 `atlas mv <KEY> Active`。
