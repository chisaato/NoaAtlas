# 02 - 领域模型与 PostgreSQL 18 设计

数据库采用 **PostgreSQL 18**（启用 `ltree` 扩展与 `JSONB`），整体遵循「**UUID 主键作外键、三轴正交、Workspace + Project 双层权限隔离、WBS 与 DAG 分离**」原则。

---

## 1. 三轴正交模型

每一张任务（`tasks` / `issues`）在模型上只是三条正交轴的交点，彼此不构成死锁层级：

1. **空间轴（`projects` 树 — 项目套项目）**
   - 每个 `Project` 必填归属一个 `Workspace`（`workspace_id`），通过 `parent_id` + `path ltree` 支持空间内无限级项目/组件嵌套（例如 `Atlas -> Backend -> JqlEngine`）。
   - 支持 `is_implicit` 标记**隐性/轻量项目**（个人生活、开发速记等）及关联多个代码仓库（`repositories` N:M）。
2. **时间轴（Workspace 级 `cycles`）**
   - Cycle 为 **Workspace 级**跨项目一等公民（必填 `workspace_id`，与其他 Workspace 严格隔离），允许在当前 Workspace 内跨任意有权限的 `Project` 拉取任务排期。
3. **目标轴（`initiatives`）**
   - 横向跨越不同项目/组件聚合阶段性战役或里程碑（Phase 1 可选，Phase 2 完整落地）。

---

## 2. 内部主键与外部可读 ID（数字 ID + 可变更短 ID + 别名）

* **数据库内部铁律：所有表间外键全部引用内部 `UUID` 主键（`Guid.CreateVersion7()`）**，确保短 ID 或项目前缀变更时无需级联改表。
* **外部对人/网页/第三方完全隐藏 UUID**，提供两套零心智负担的可读寻址标识，任一均可直接拼入 URL（如 `/t/42` 或 `/t/ENG-42`）与 Markdown 自动超链接（`#42` / `ENG-42`）：
  1. **全局递增数字 ID（`tasks.number`，`BIGINT GENERATED ALWAYS AS IDENTITY`）**：全库唯一、极简短小（如 `#42`），特别适合网页 URL、GitHub/Commit 联动引用，以及**无需前缀的个人隐性项目**。
  2. **项目级短 ID（可选 `key_prefix` + `seq_num`，如 `ENG-42`）**：项目 `key_prefix` 可空（空则向最近带前缀祖先继承，隐性项目也可不设前缀仅用 `#42`）。任务跨项目迁移或修改前缀/编号时，旧短 ID 自动写入 `task_key_aliases(old_key, task_id, created_at)`，保证历史引用永久不 404。

---

## 3. 身份体系与双层权限隔离（Workspace + Project ACL）

同时满足“组织/团队协作边界”与“拉人进 Workspace 不曝光私人项目”两类诉求（完整决策与权衡见 [ADR-0003](../adr/0003-workspace-and-project-dual-layer-acl.md)）：

* **实例级全局身份（`principals`）**：`principals` 超类表统一 `USER` 与 `GROUP` 的 ID 引用；`users.kind` 显式区分 `Human` 与 `Agent`。`Principal` / `User` 仍为实例级全局身份，单用户可加入多个 `Workspace`。
* **第一层：独立建模的 Workspace 成员准入与角色（`issues.workspaces` + `issues.workspace_members`）**：
  - 独立建立 `issues.workspaces`（含 `slug`、`is_default`）与 `issues.workspace_members`（复合主键 `(workspace_id, principal_id)`，枚举 `WorkspaceRole`: `Guest` / `Member` / `Admin` / `Owner`），不复用无物理外键的 `acl_entries`。
  - `projects`、`cycles`、`saved_views` 必填 `workspace_id`（`Task` 通过所属 `Project` 派生归属）；`saved_views` 新增 `scope`（`Personal` / `Workspace`）；`workflows.workspace_id` 可空（`NULL` 为系统内置预设，非空为 Workspace 自定义）。
  - **Workspace 成员身份是访问空间内一切资源的前置门槛**，非成员一律无权；将成员移出 Workspace 时，级联清理该成员在本空间内所有非 Owner 项目的 Project ACL。
* **第二层：Project 级 `Visibility` 与细粒度 ACL（`acl_entries` + `ltree` 继承）**：
  - **`Private`**（默认，含所有个人隐性速记本）：仅项目 `OwnerPrincipalId` 可见，**永远不对同 Workspace 其他成员曝光（包括 Workspace `Owner` / `Admin`）**。
  - **`Shared`**：Workspace 角色不自动赋权，仅依赖显式 `acl_entries` 与 `ltree` 子树继承授权。
  - **`Workspace`**：对 Workspace `Owner` / `Admin` 默认 `Admin`，对 `Member` 默认 `Member`，对 `Guest` 默认 `None`（`Guest` 仅见显式授权的项目）。
  - **有效项目权限合成**：在满足 Workspace 成员门槛的前提下，取 `max(ownerRole, workspaceBaseRole, projectAclRole)`。
* **上下文传递、管理解耦与三段式无损迁移**：
  - 集合/创建类 API 通过 `X-Workspace-Id` Header（支持 UUID 或 `slug`）传递，缺省自动回退用户默认 Workspace；单资源直链（如 `/api/tasks/{idOrKey}`）由资源本身反查所属 Workspace 并校验双层权限。
  - `Instance Admin`（全局系统管理）、`Workspace Owner / Admin`（空间成员与协作治理）与 `Project Admin`（项目/子树治理）职责完全解耦。
  - 存量实例采用三段式无损迁移：**Expand**（新建表与可空列）→ **Backfill**（创建 `Default Workspace` 并回填存量成员与业务数据）→ **Contract**（收紧 `workspace_id` 为 `NOT NULL` 与外键约束）。
  - Workspace 级 Cycle、星图、JQL 搜索、共享视图与 MCP 查询**必须自动注入当前 Workspace 作用域与双层 ACL 过滤条件**。

---

## 4. 轻量三阶段生命周期、可复用工作流方案与独立完结原因

不强行灌输 Linear 的 5+1 方法论（避免强迫用户纠结 `Backlog` 与 `Unstarted`、`Canceled` 与 `Completed` 的概念边界），也不照搬 Jira 把“已取消/重复”伪装成多个“关闭态”让人困惑；同时**吸收 Jira“工作流方案可复用、各项目自由选配”的灵活性，并把初期复杂度压到最低**：

* **底层生命周期收敛为直观的三阶段（`state_category`）**：
  - `Open`（待办 / 未开始）
  - `Active`（进行中）
  - `Closed`（已结束）
* **可复用工作流模板（`workflows` + `projects.workflow_id` 继承）**：
  - 将状态集合与流转规则抽象为独立的 `workflows`（类似 Jira Workflow Scheme），`projects.workflow_id` 可空——留空则沿 `ltree` 自动继承最近祖先项目的工作流。
  - **混合作用域（`workflows.workspace_id` 可空）**：`workspace_id IS NULL` 表示系统内置预设工作流，跨所有 Workspace 只读复用；`workspace_id` 非空表示特定 Workspace 自定义的工作流，仅在该空间内可见与选用。
  - **Phase 1 零配置内置 3 套预设**（免去一期手撸复杂拖拽工作流编辑器的成本）：
    1. **极简二态（ToDo）**：`未完成 [Open]` ↔ `已完成 [Closed]`（个人隐性项目默认绑定）
    2. **标准三态（Simple）**：`待办 [Open]` ↔ `进行中 [Active]` ↔ `已结束 [Closed]`（通用/研发项目默认绑定）
    3. **研发多态（Engineering）**：`待办 [Open]` → `开发中 [Active]` → `评审中 [Active]` → `已结束 [Closed]`（按需选用）
  - **渐进式流转控制（`strict_transitions` 开关）**：工作流默认 `strict_transitions = false`（组内任意状态间可像 Linear 一样自由拖拽）；Phase 2 开放可视化工作流编辑器后，允许克隆/自定义状态、启用 `strict_transitions = true` 并挂载 `workflow_transitions` 边与 `guard_rules JSONB` 门禁，无需任何破坏性改表。
  - **跨工作流迁单自动兜底**：任务跨项目迁移且源/目标项目使用不同 `workflow_id` 时，按原状态的 `state_category`（`Open`/`Active`/`Closed`）自动映射到目标工作流的默认对应状态（或由用户手动指定）。
* **独立的完结原因枚举（`tasks.resolution`）**：
  - 状态只管流程进度，**为何结束**交由独立的枚举字段表达：`None` / `Completed` / `Canceled` / `NotPlanned` / `Duplicate`（个人杂事默认无需选择，关闭即视为完成），既保留灵活筛选维度，又不污染看板列结构。

---

## 5. WBS 与 DAG 星图依赖

* **层级拆解（WBS）**：`tasks.parent_task_id` 表达父子分解（大需求/想法 -> 可执行子任务）。
* **拓扑依赖（DAG 星图）**：`task_links(source_task_id, target_task_id, link_type)` 支持 `BLOCKS`、`RELATES_TO`、`DUPLICATES`。

---

## 6. 数据库落地三条硬约束

1. **原子发号防撞号**：严禁 `MAX(seq_num) + 1`，必须通过 `UPDATE projects SET seq_counter = seq_counter + 1 WHERE id = $1 RETURNING seq_counter` 借助行锁发号。
2. **`ltree` 合法字符**：`ltree` 节点仅允许 `[A-Za-z0-9_]`，写入 `UUID` 前必须去除 `-`（如 32 位十六进制）或采用 Base36/ULID 编码。
3. **`BLOCKS` 写入前防成环**：除表级 `CHECK (source_task_id <> target_task_id)` 外，写入 `BLOCKS` 边前必须执行递归 CTE（`WITH RECURSIVE`）校验 `target` 是否已可达 `source`，成环立即拒绝。

---

## 7. Phase 1 最小可行骨架表清单（对接当前 `Noa.Atlas.Modules.Issues`）

将当前仅有 `projects` + `issues`（`EnsureCreated`）的原型，通过 **EF Core Migrations** 演进为 Phase 1 核心表：

1. **身份、空间与权限**：`principals`、`users`（含 `kind: Human/Agent`）、`groups`、`group_members`、`api_tokens`、`workspaces`（`slug`、`is_default` 等）、`workspace_members`（复合主键 `(workspace_id, principal_id)`、`role: Guest/Member/Admin/Owner`）、`acl_entries`
2. **项目与速记**：`projects`（`workspace_id` 必填、`parent_id`、`path ltree`、`key_prefix`、`seq_counter`、`workflow_id`、`is_implicit`、`visibility: Private/Shared/Workspace`、`owner_principal_id`）
3. **工作流与任务**：`workflows`（含可空 `workspace_id` 以区分系统内置与空间自定义、`strict_transitions` 开关）、`workflow_states`（关联 `Open/Active/Closed` 三阶段与 `is_default`）、`tasks`（`number` 全局数字 ID、`namespace_project_id`、`seq_num`、`parent_task_id`、`state_id`、`resolution`、`title`、`description_md`、`priority`、`sort_order`、`assignee_principal_id`，Workspace 归属由 `Project` 派生）、`project_tasks`（多对多挂载）、`task_key_aliases`
4. **星图与周期**：`task_links`（`BLOCKS` / `RELATES_TO` / `DUPLICATES`）、`cycles`（`workspace_id` 必填）、`cycle_tasks`
5. **视图与审计**：`saved_views`（`workspace_id` 必填、`scope: Personal/Workspace`）、`task_activities`（不可变变更与 AI 追溯日志）
6. **后续扩展（Phase 2）**：`initiatives`、`repositories`、`domain_repositories`、`issue_git_links`、`workflow_transitions`、`labels`、`task_comments`
