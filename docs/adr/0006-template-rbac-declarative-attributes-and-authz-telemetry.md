# 0006. 模板优先 RBAC、声明式鉴权特性与权限遥测审计

- **状态**：Accepted
- **日期**：2027-01-02

## 背景（Context）

Phase 1（[ADR-0005](./0005-explicit-workspace-url-routing-and-guest-isolation.md)）解决了 `Guest` 隐私隔离、一步拉入外部用户与前端 `/w/[wsId]/...` 显式路由，但授权判定仍然存在四项长期隐患：

1. **规则散落**：各 Controller 动作内散布 130+ 处手工 `if (ws.Role == ...)` / `HasProjectAccessAsync(...)` 调用，容易遗漏鉴权边界或出现状态码/防探测语义不一致。
2. **权限粒度粗糙**：仅靠 `Viewer` / `Member` / `Admin` 三档固定角色，无法表达“外部访客只允许评论与上传附件、禁止创建/删除任务”或“任务创建者仅可编辑自己创建的任务”等常见协作策略。
3. **缺少用户组与特例覆盖**：项目无法按用户组（`Group`）复用权限规则，也无法在不动整个模板的前提下给单个用户放行或收回某一项权限。
4. **缺少可观测性与防回归机制**：权限拒绝原因难以诊断（无法回答“他为什么有/无这项权限”），缺乏指标、审计事件与自动化的新接口鉴权覆盖测试。

## 决策（Decision）

### 1. 三层「就近覆盖（Specific Wins）」权限模型

拒绝云平台 IAM 式的多层全局显式 Deny 叠加（心智负担重且特例放行失效），采用直观可解释的三层判定顺序：

1. **Gate 0 — 工作区成员门槛**：非目标 `Workspace` 成员对空间内一切资源一律 `Deny`（`NotWorkspaceMember`）。
2. **Layer 0 — `Private` 隐私硬护栏（不可突破）**：`ProjectVisibility.Private` 项目永远仅 `OwnerPrincipalId` 可访问（`PrivateProjectGuard`）；任何权限方案、用户组或个人特例均不可绕过。
3. **Owner 超权**：项目 `OwnerPrincipalId` 对自己拥有的项目恒为允许（`ProjectOwner`）。
4. **Layer 2 — 项目级个人显式覆盖（Specific Wins）**：存在针对 `(projectId, userPrincipalId, permissionKey)` 的 `ProjectPermissionOverride`（`Allow` 或 `Deny`）时，**直接覆盖** Layer 1 的模板与用户组继承结果（`UserOverrideAllow` / `UserOverrideDeny`）。
   - 注意：个人显式覆盖不可用于绕过 `Private` 硬护栏或工作区成员门槛。
   - 若用户未获项目参与资格（例如 `Shared` 项目无 ACL、或 `Guest` 在 `Workspace` 项目上无 ACL），仅凭个人 `Allow` 覆盖亦不自动突破参与门槛，除非存在显式 ACL 或 `Workspace` 可见性基线（`Workspace` 可见性对非 `Guest` 成员提供基线角色）。
5. **Layer 1 — 项目生效的权限方案模板（`PermissionScheme`）**：
   - 解析顺序：`project.PermissionSchemeId` → 最近 `ltree` 祖先项目 → `workspace.DefaultPermissionSchemeId` → 系统内置 `standard` 方案。
   - 仅当主体是项目参与者（`Workspace` 可见性下的非 `Guest` 成员，或直接/祖先 `AclEntry` 命中的用户或用户组）时生效。
   - 同一层内优先级：**`Group Deny > Group Allow > TaskActor Deny > TaskActor Allow > ProjectRole Deny > ProjectRole Allow > Default Deny`**。
   - 同一项目下多组并存时，组内出现显式 `Deny` 优先于另一组的 `Allow`；而一旦设置了 Layer 2 个人覆盖，则直接盖过全部 Layer 1 结果。

Workspace 级权限由 `WorkspaceRole` 与 `PermissionCatalog.GetWorkspaceRolePermissions(role)` 单一权威映射判定（`WorkspaceRoleAllow` / `WorkspaceRoleDeny`）。

### 2. 单源权限目录（`AtlasPermissions` + `PermissionCatalog`）

- 在 `src/Noa.Atlas.Abstractions/Domain/AtlasPermissions.cs` 定义 14 个工作区权限键与 16 个项目权限键，在 `PermissionCatalog.cs` 统一维护分组、中文标签、说明、风险等级与内置方案默认映射。
- 通过 `GET /api/permissions/catalog` 对前端与 CLI 暴露，前端 UI 与后端校验共享同一份元数据。
- 系统内置两套不可变预设方案（`WorkspaceId = null`, `IsSystem = true`）：
  - `standard`（标准团队方案，默认）：与既有 `Viewer` / `Member` / `Admin` 行为 100% 等价。
  - `external-feedback`（外部反馈受限方案）：`Viewer` 可浏览、评论与上传附件（`task.comment`、`attachment.upload`）；`Member` 可创建/编辑/关联任务，但无删除任务、删除附件、挂载或刷新星图权限；`TaskActor:Creator` 可编辑自己创建的任务。

### 3. 工作区用户组（`GroupProfile` 扩展）与离职级联清理

- 复用现有 `Principal(Type=Group)`、`GroupProfile`、`GroupMember` 与 `AclEntry` 模型，在 `GroupProfile` 补充 `WorkspaceId`、`Description`、`CreatedAt`。
- 项目 ACL 与权限方案规则均支持直接引用本工作区的用户组。
- 将成员移出工作区时，**在同一事务内**级联清理：
  - 该成员在本工作区非 Owner 项目的 `AclEntry`；
  - 该成员在本工作区所有用户组中的 `GroupMember`；
  - 该成员在本工作区所有项目上的 `ProjectPermissionOverride`。

### 4. 声明式 C# 特性 + 全局 Filter + 覆盖率护栏

- 新增声明式特性：
  - `[RequireWorkspacePermission(permission, source, routeParam)]`
  - `[RequireProjectPermission(permission, source, paramName, allowNull)]`
  - `[RequireTaskPermission(permission, routeParam)]`
  - `[RequireInstanceAdmin]`
  - `[AllowAuthenticatedSelf]`（仅用于自作用域查询、或需按行级过滤的列表/复合接口，必须在方法内调用 `IPermissionEvaluator`）
- 全局 `PermissionAuthorizationFilter` 在 `ApiSecurityConvention` 注册，统一执行判定并将已解析的上下文写入 `HttpContext.Items`（`AuthorizedRequestContext`）。
- 配套自动化反射测试 `ControllerAuthorizationGuardrailTests` 强制保证新增 API Action 必须携带声明式鉴权特性且禁止绕开声明式边界（`scripts/check-guardrails.sh` 负责文件行数上限与 C# `partial class` 规范护栏）。

### 5. 内置遥测与审计

- 指标与追踪：`System.Diagnostics.Metrics.Meter("Noa.Atlas.Authz")` 记录 `atlas.authz.decisions`（标签：`permission` / `decision` / `source` / `scope`）与 `atlas.authz.evaluation.duration`（ms）；`ActivitySource("Noa.Atlas.Authz")` 发出评估 span。
- 拒绝日志：所有拒绝决策输出结构化 Warning 日志（不含密钥/Token）。
- 变更审计：新增 `issues.authz_audit_events` 记录权限方案、用户组、项目 ACL 与个人特例变更，并通过 `GET /api/workspaces/{workspaceId}/authz-audit` 供拥有 `workspace.audit.view` 的管理者查阅。

### 6. 反棋盘式、可扩展前端权限 UI

- 拒绝 Jira 式“横轴权限 × 纵轴组/用户大棋盘”。
- 拆分为两张专注视图：
  - **工作区设置 → 权限方案**：左侧方案列表 + 右侧「主体优先（Subject-First）」规则编辑器（按角色 / 任务参与角色 / 用户组切换）与固定 3 角色列（`只读` / `协作` / `管理`）可现场编辑的「权限总览」矩阵（特例与用户组通过 `UPopover` 弹层现场配置），双视角默认折叠分类并配备实时搜索与筛选，仍避免无限横纵用户/组大棋盘；授权历史入口与文案统一称「变更记录」（底层权限键 `workspace.audit.view` 与 `/authz-audit` 路由保持不变）。
  - **项目设置 → 共享与授权**：顶部选择绑定的权限方案模板；协作者列表支持用户与用户组；点击单人打开 `USlideover` 抽屉展示继承来源 Trace 与个人三态覆盖（继承 / 强制允许 / 强制拒绝）。
- 后端在 `WorkspaceResponse` 与 `ProjectResponse` 中下发 `MyPermissions` 能力列表，前端逐步通过 `usePermissions` 判定交互权限，不再散落裸角色硬编码。

## 后果（Consequences）

- 新增 API 必须按 [.agents/skills/atlas-authorization/SKILL.md](../../.agents/skills/atlas-authorization/SKILL.md) 声明权限特性并同步契约，否则会被测试护栏直接拦截。
- 项目级 `project.view`、`task.create`、`task.edit`、`task.comment`、`attachment.upload` 等细粒度授权成为全局单源真相，`ProjectAccessService` 仅作为向后兼容薄门面委托给 `IPermissionEvaluator`。
- 存量数据库通过纯增量 nullable 列与新表迁移无损升级，默认绑定 `standard` 方案保持 100% 既有行为兼容。
