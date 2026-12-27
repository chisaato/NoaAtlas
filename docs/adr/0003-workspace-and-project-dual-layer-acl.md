# 0003. Workspace 级与 Project 级双层权限模型

- **状态**：Accepted（其中 `workspaces.slug` 与实例级 `workspaces.is_default` 已被 [ADR-0004](./0004-workspace-uuid-identity-and-user-default-onboarding.md) 演进替代）
- **日期**：2026-12-24

## 背景（Context）

NoaAtlas 早期模型将协作权限完全下沉到 Project 级 ACL，虽避免了“拉人进空间就暴露全部私人项目”的问题，但缺少组织/团队级容器，导致以下能力缺少统一边界：

1. 团队成员池管理与空间级角色治理（如区分正式成员、管理员与外部访客）；
2. 跨项目 Cycle 的归属边界（避免所有实例用户混用同一全局命名空间）；
3. 空间级共享视图（`saved_views`）与空间级自定义工作流（`workflows`）的作用域隔离。

另一方面，若直接照搬传统平台“加入 Workspace 即对空间内一切可见”的单层模型，又会违背 NoaAtlas“个人杂事与工程协作共存于同一工作台”的产品底线——个人隐性速记本与 `Private` 项目将面临被同空间成员甚至管理员窥探的风险。

因此需要确立一套兼顾**组织边界清晰**与**个人隐私底线不可突破**的双层权限架构，并明确其数据建模、请求上下文传递与存量无损迁移方案。

## 决策（Decision）

1. **Workspace + Project 双层权限与隐私底线**
   - 引入 **Workspace** 作为组织/团队边界、成员池、跨项目 Cycle 容器、空间级共享视图与空间级自定义工作流的作用域。
   - 保留并强化 Project 级 `Visibility`（`Private` / `Shared` / `Workspace`）与 `acl_entries`（含 `ltree` 子树继承）作为细粒度访问边界。
   - **不可突破的隐私底线**：个人隐性速记本与 `Private` 项目**永远不对同 Workspace 其他成员曝光，包括 Workspace `Owner` 与 `Admin`**。
   - `Principal` / `User` 保持为实例级全局身份，单个 **Local User** 可同时加入多个 **Workspace**，无需按空间重复建号。

2. **独立关系表建模（不复用无物理外键的 `acl_entries`）**
   - 独立建立 `issues.workspaces`（含 `slug`、`is_default`）与 `issues.workspace_members`（复合主键 `(workspace_id, principal_id)`，枚举 `WorkspaceRole`: `Guest` / `Member` / `Admin` / `Owner`），通过数据库物理外键与唯一约束保障成员关系完整性，**不复用**无物理外键的通用 `acl_entries` 表。
   - 业务资源归属：
     - `projects`、`cycles`、`saved_views` 必填 `workspace_id`；
     - `saved_views` 新增 `scope`（`Personal` / `Workspace`），区分个人私有视图与空间共享视图；
     - `workflows.workspace_id` 可空：`NULL` 表示系统内置预设工作流，非空表示该 Workspace 的自定义工作流。

3. **双层权限矩阵与有效权限计算**
   - **第一层（Workspace 成员门槛）**：非目标 Workspace 成员对该空间内一切资源（项目、任务、Cycle、共享视图、自定义工作流）一律无权。将成员移出 Workspace 时，**必须在同一事务内级联清理**该成员在本空间内所有非 Owner 项目的 Project ACL，杜绝残留幽灵权限。
   - **第二层（Project `Visibility` × `WorkspaceRole` × Project ACL）**：
     - `Private`：仅项目 `OwnerPrincipalId` 可见；Workspace 角色不赋予任何基础权限（`Owner` / `Admin` 亦为 `None`）。
     - `Shared`：Workspace 角色不自动赋权（均为 `None`），仅依赖显式 `acl_entries` 与 `ltree` 子树继承授权。
     - `Workspace`：按成员在所属 Workspace 的 `WorkspaceRole` 赋予基础项目权限——`Owner` / `Admin` 默认 `Admin`，`Member` 默认 `Member`，`Guest` 默认 `None`（`Guest` 仅能看到被显式 Project ACL 授权的项目）。
   - **有效项目权限合成**：在通过 Workspace 成员门槛校验后，项目有效权限取三者最大值：
     `effectiveRole = max(ownerRole, workspaceBaseRole, projectAclRole)`。

   | `ProjectVisibility` | 项目 Owner | Workspace `Owner` / `Admin` | Workspace `Member` | Workspace `Guest` | 非 Workspace 成员 |
   | :--- | :--- | :--- | :--- | :--- | :--- |
   | **`Private`**（含个人隐性速记本） | 完整权限 | **无权访问** | **无权访问** | **无权访问** | **无权访问** |
   | **`Shared`** | 完整权限 | 仅显式 Project ACL / 子树继承 | 仅显式 Project ACL / 子树继承 | 仅显式 Project ACL / 子树继承 | **无权访问** |
   | **`Workspace`** | 完整权限 | 默认 `Admin` | 默认 `Member`（可被显式 ACL 提升） | 默认 `None`（仅显式 Project ACL） | **无权访问** |

4. **上下文传递与单资源直链解析**
   - **集合与创建类 API**：通过请求头 `X-Workspace-Id`（同时支持 UUID 或 `slug`）指定当前 Workspace；缺省时自动回退至当前用户的默认 Workspace（`is_default` 优先）。
   - **单资源直链（如 `/api/tasks/{idOrKey}`）**：不强制依赖前端先切换空间或携带目标空间 Header，由服务端根据资源本身反查所属 Workspace 并执行双层权限校验，保障跨空间直链分享、通知跳转与短 ID 访问体验。

5. **存量实例三段式无损迁移**
   - 针对存量数据库实例采用 **Expand → Backfill → Contract** 三段式迁移：
     1. **Expand**：新增 `issues.workspaces`、`issues.workspace_members` 表，以及各业务表可空的 `workspace_id` 与 `saved_views.scope` 列；
     2. **Backfill**：创建 `Default Workspace`（`is_default = true`），将存量用户归入成员表，并把既有 `projects`、`cycles`、`saved_views` 回填至该空间；
     3. **Contract**：将 `projects`、`cycles`、`saved_views` 的 `workspace_id` 收紧为 `NOT NULL` 并补齐外键与约束索引。

## 理由与权衡（Rationale / Trade-offs）

- **独立建表 `workspaces` / `workspace_members` 而非复用 `acl_entries`**：Workspace 成员是强一致的核心组织关系，承担空间角色校验、成员列表查询、唯一性约束与级联外键等职责；`acl_entries` 为多态无物理外键结构，更适合承载面向项目子树的细粒度授权。拆开建模略微增加了表数量与两层权限合成逻辑，但换来了清晰的约束与查询性能。
- **`Private` 项目对 Workspace `Owner` / `Admin` 依然不可见**：若空间管理员可查看全部 `Private` 项目，用户便不敢在同一工作台内维护个人隐性速记本，直接动摇产品核心体验。代价是空间管理员无法直接接管成员的 `Private` 项目（移出成员时会自动清理其在本空间非 Owner 项目的 ACL；Owner 项目的离职交接归属策略留待后续治理能力按需补充）。
- **用 `X-Workspace-Id` Header 而非全量 URL 前缀 `/workspaces/{slug}/...`**：保持既有 REST 路由与短 ID 直链（`/t/42`、`/api/tasks/{idOrKey}`）简洁稳定，且对 Web 统一认证客户端、Go CLI（`atlas`）与 MCP 工具均易于统一注入；代价是后端必须严格区分“集合/创建接口按 Header 解析空间”与“单资源直链按实体反查空间”两类路径。
- **三段式迁移而非一次性 `NOT NULL` 加列**：保证存量实例零数据丢失地平滑升级，规避已有记录因缺少默认归属导致迁移中断。

## 后果（Consequences）

- 后端所有集合查询、JQL 引擎、Cycle、Saved View、星图与 MCP 工具必须同时强制注入 Workspace 边界过滤与 Project 双层 ACL 过滤。
- 成员移出 Workspace 的业务路径必须绑定级联清理本空间非 Owner 项目 `acl_entries` 的事务操作。
- `workflows` 区分系统内置（`workspace_id IS NULL`）与空间自定义（`workspace_id IS NOT NULL`），查询与绑定工作流时须确保项目只能选用系统内置或所属 Workspace 的工作流。
- 前端（Nuxt 4）与 CLI（`atlas`）需支持 Workspace 切换与 `X-Workspace-Id` Header 注入（缺省回退默认空间），同时保持单资源直链无需预先切换空间即可访问（有权限时）。
