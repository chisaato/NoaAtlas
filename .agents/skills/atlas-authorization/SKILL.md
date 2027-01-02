---
name: atlas-authorization
description: >-
  NoaAtlas 授权与 RBAC 开发规范。在以下场景必须激活：
  (1) 新增或修改任何 API Controller Action 的鉴权边界；
  (2) 新增权限键（Permission Key）、修改权限方案模板（PermissionScheme）或用户组授权；
  (3) 调整 Project / Task / Attachment / Workspace 级可见性或行级过滤逻辑；
  (4) 在前端添加或修改基于权限的按钮、菜单、设置入口或能力判定；
  (5) 排查“为什么某用户有/无某项权限”、查看权限 Trace 或审计日志。
---

# NoaAtlas 授权与 RBAC 规范

架构依据：[ADR-0006](../../../docs/adr/0006-template-rbac-declarative-attributes-and-authz-telemetry.md)。本 skill 是新增权限、接口鉴权与前端能力判定的唯一操作清单。

## 核心规则：三层「就近覆盖（Specific Wins）」

后端单源引擎为 `IPermissionEvaluator`（`src/Noa.Atlas.Modules.Issues/Features/AuthAcl/Permissions/PermissionEvaluator.cs`）。任何项目/任务级权限严格按以下顺序判定：

1. **Gate 0 — 工作区成员门槛**：非目标 `Workspace` 成员一律 `Deny`（`NotWorkspaceMember`）。
2. **Layer 0 — `Private` 隐私硬护栏（不可突破）**：`ProjectVisibility.Private` 仅项目 `OwnerPrincipalId` 可访问（`PrivateProjectGuard`）。**禁止**让任何权限方案、用户组或个人特例绕过此护栏。
3. **Owner 超权**：项目 `OwnerPrincipalId` 恒为允许（`ProjectOwner`）。
4. **Layer 2 — 个人显式覆盖（Specific Wins）**：`(projectId, userPrincipalId, permissionKey)` 存在 `ProjectPermissionOverride` 时，`Allow` 或 `Deny` **直接覆盖** Layer 1 的模板与用户组结果。
5. **Layer 1 — 项目生效 `PermissionScheme` 基线**（解析：`project.PermissionSchemeId` → 最近 `ltree` 祖先 → `workspace.DefaultPermissionSchemeId` → 系统内置 `standard`）：
   - 同一层内优先级：`Group Deny > Group Allow > TaskActor Deny > TaskActor Allow > ProjectRole Deny > ProjectRole Allow > Default Deny`。
   - 仅对项目参与者生效（`Workspace` 可见性下的非 `Guest` 成员，或直接/祖先 `AclEntry` 命中）。

## SOP 1：新增一个 API Controller Action

**必须**在每个 `[ApiController]` 的 public HTTP Action 上标注下列特性之一（否则 `ControllerAuthorizationGuardrailTests` 直接失败）：

- `[RequireWorkspacePermission(AtlasPermissions.Xxx, source, routeParam)]` — 校验工作区级权限（默认读取 `X-Workspace-Id` / `?workspaceId=` / 用户默认空间）。
- `[RequireProjectPermission(AtlasPermissions.Xxx, source, paramName, allowNull)]` — 校验项目级权限（支持 `RouteId` / `RouteProjectId` / `BodyProjectId` / `QueryProjectId`）。
- `[RequireTaskPermission(AtlasPermissions.Xxx, routeParam)]` — 解析 `idOrKey`（自动处理 `409 ambiguous_short_key` 与 `404 task_not_found`），并同时评估主项目与挂载项目（`ProjectTasks`）及 `TaskActorContext(Creator, Assignee)`。
- `[RequireInstanceAdmin]` — 实例级超管接口。
- `[AllowAuthenticatedSelf]` — 仅用于：
  1. 当前用户自作用域接口（`/api/me`、`/api/tokens`、星标列表等）；
  2. 列表/搜索/附件等需要按行级或动态字段解析资源的接口——此类方法**必须**在方法体内显式调用 `IPermissionEvaluator.GetProjectsWithPermissionAsync(...)` / `EvaluateProjectAsync(...)` / `EvaluateTaskAsync(...)`。
- `[AllowAnonymous]` — 仅限公开登录、注册、健康检查与元数据端点。

Action 内部如需复用 filter 解析好的上下文，通过 `HttpContext.GetAuthorizedContext()`（`AuthorizedRequestContext`）获取，避免重复查库。

## SOP 2：新增一个权限键（Permission Key）

严格按顺序同步以下 5 处，禁止只加字符串常量：

1. 在 `src/Noa.Atlas.Abstractions/Domain/AtlasPermissions.cs` 新增常量（命名 `<domain>.<action>`，如 `cycle.archive`）。
2. 在 `src/Noa.Atlas.Modules.Issues/Features/AuthAcl/Permissions/PermissionCatalog.cs` 注册 `PermissionDefinition`（声明 `Scope`、`Category`、`CategoryLabel`、`Label`、`Description`、`RiskLevel` 与默认角色映射）。
3. 同步 `IssuesDbInitializer.cs` 内置方案（`standard` 与 `external-feedback`）的幂等规则播种（确保系统预设对存量实例也能补齐新键）。
4. 在对应 Controller Action 上挂载新权限键的 `[Require*Permission]` 特性，并在写入管理操作时调用 `AuthzAuditWriter.RecordAsync(...)`。
5. 执行 `just sync-contract && just check` 更新 OpenAPI 与前后端生成类型。

## SOP 3：前端能力判定

- 优先使用 `usePermissions()` 读取后端下发的 `workspace.myPermissions` / `project.myPermissions`：
  - `hasWorkspacePermission(ws, 'workspace.schemes.manage')`
  - `hasProjectPermission(project, 'task.create')`
- **禁止**在新增界面中凭裸 `workspace.myRole === 'Guest'` 或 `projectRole === 'Viewer'` 代替权限键做功能显隐判断（仅限纯角色文案标签或工作区层级管理 UI）。
- 前端 UI 仅作体验隐藏，安全边界始终由后端 `PermissionAuthorizationFilter` 与 `IPermissionEvaluator` 守卫。

## 明令禁止的反模式

- **禁止**在 Controller 中新增裸 `if (wsRole == WorkspaceRole.Guest)` / `if (wsRole < WorkspaceRole.Admin)`（会被 `scripts/check-guardrails.sh` 拦截；仅 `WorkspacesController.cs`、`AuthController.cs`、`CyclesController.cs` 白名单保留领域规则）。
- **禁止**新增 `WorkspaceAdminGuard` 调用（旧接口逐步迁移到 `[RequireWorkspacePermission]`）。
- **禁止**编写绕过 `ProjectVisibility.Private` 硬护栏的逻辑。
- **禁止**为权限编辑界面构造 Jira 式“横轴权限 × 纵轴组/用户大棋盘”——保持主体优先（Subject-First）模板编辑器 + 单人特例/诊断抽屉（`USlideover`）。

## 验证与遥测检查清单

- 运行 `dotnet test --filter ControllerAuthorizationGuardrailTests` 确认无未标注接口。
- 涉及新权限键或规则变更时，在 `PermissionSchemesAndOverridesTests` 补齐：
  - 正向允许与反向 `403` 用例；
  - 个人覆盖 `Allow` 盖过组 `Deny`、`Deny` 盖过 `Member Allow`（若适用）；
  - `Private` 项目对非 Owner 管理员不可突破用例；
  - `ExplainProjectPermissionsAsync` 诊断结果与 `AuthzAuditEvent` 记录断言。
- 指标排查：监听 `System.Diagnostics.Metrics.Meter("Noa.Atlas.Authz")` 的 `atlas.authz.decisions`（按 `permission` / `decision` / `source` / `scope`）与 `atlas.authz.evaluation.duration`。
- 诊断排查：调用 `GET /api/projects/{projectId}/permissions/explain?principalId={principalId}` 查看逐项继承来源与覆盖原因。
