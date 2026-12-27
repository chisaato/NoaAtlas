# Workspace 去 Slug 与用户级默认空间演进（Breaking Change）

## 1. 背景与问题

在多用户、多租户共享实例以及未来多实例演进场景下，当前 `Workspace` 标识与默认空间模型存在两个核心冲突点：

1. **全局唯一 `Workspace.Slug` 导致重名冲突与跨租户枚举泄露**
   - `issues.workspaces.slug` 当前为实例级全局唯一索引（`src/Noa.Atlas.Modules.Issues/Data/IssuesDbContext.cs:277`）。用户 A 创建 `"Default"` 或 `"Work"` 后，用户 B 无法使用同名 Slug，会直接触发 `409 workspace_slug_conflict`。
   - `WorkspaceContextAccessor`（`src/Noa.Atlas.Modules.Issues/Features/Workspaces/WorkspaceContextAccessor.cs:55-69`）按 `idOrSlug` 查询并返回 `404` / `403` 差异，结合 `409` 可被用来探测其他租户已占用的空间名。
   - [ADR-0003](../../docs/adr/0003-workspace-and-project-dual-layer-acl.md) 已明确不把 Workspace 放进网页 URL 路径前缀，而是通过 `X-Workspace-Id` Header 传递。因此全局 Slug 未提供品牌 URL 收益，却引入了抢注冲突与信息泄露风险。
2. **全局唯一 `Workspace.IsDefault` 无法支持多租户独立空间**
   - `issues.workspaces.is_default` 当前为实例级全局唯一过滤索引（`IssuesDbContext.cs:278`）。
   - `UserProvisioningService.CreateHumanUserAsync`（`src/Noa.Atlas.Modules.Issues/Features/AuthAcl/UserProvisioningService.cs:49-104`）会把所有新用户自动加入同一个 `Default Workspace`。在单团队自托管模式下合理，但在多租户共享实例中会把互不相识的用户混入同一空间。

## 2. 已拍板设计决策

- **Q11**：移除 `Workspace.Slug` 后，所有后端 API、请求头 `X-Workspace-Id`、前端缓存键与 CLI 配置统一使用不可变 **`Workspace.Id`（UUIDv7）**，不额外引入第二套短随机 ID 字段。
- **Q12**：本改造作为独立 Breaking Change Spec + ADR 建档，**优先于** PWA 离线缓存与页面持久化（`.scratch/pwa-offline-sync-and-skeleton/`）实施，避免 IndexedDB 缓存键、离线写队列与页面状态二次迁移返工。
- **Q13**：采用最小干净闭环——彻底移除 `Workspace.Slug`，同时将“默认空间”从实例级唯一演进为用户级默认 + 实例新用户归属策略；暂不动 `Project.KeyPrefix` / `TaskItem.ShortKey` 的全局唯一约束。

## 3. 目标架构设计

### 3.1 纯不可变 UUIDv7 标识

- **领域与数据库**：移除 `Workspace.Slug` 属性、`slug` 列及唯一索引 `ix_workspaces_slug`。`Workspace.Name` 纯作人类可读展示，允许不同用户乃至同一用户重复命名（如多人均命名为 `Default Workspace`）。
- **API 契约与错误语义**：
  - `WorkspacesController` 全部单资源路由收紧为 `/api/workspaces/{id:guid}` 与 `/api/workspaces/{id:guid}/members`（不再接收 `idOrSlug`）。
  - `CreateWorkspaceRequest` 与 `UpdateWorkspaceRequest`、`WorkspaceResponse`、`CompleteSetupRequest` 移除 `Slug` / `WorkspaceSlug` 字段；移除 `NormalizeSlug`、`SlugRegex`、`DeriveWorkspaceSlug`。
  - `WorkspaceContextAccessor` 的 `X-Workspace-Id` Header 与 `?workspaceId=` 查询参数**仅解析 `Guid`**；传入非合法 GUID 时直接返回 `400 invalid_workspace_id`，避免跨租户空间名探测。
  - 若请求头传入合法 GUID 但空间不存在，统一按现有鉴权语义处理（不暴露其他租户空间元信息）。
- **多实例语义**：跨实例场景下唯一标识为 `(instance_origin, workspace_id)`；由于 `UUIDv7` 本身全局唯一，未来导入导出或跨实例迁移不会产生 ID 碰撞。

### 3.2 默认空间用户化与实例新用户归属策略

- **用户级默认空间（`issues.workspace_members.is_default`）**：
  - 在 `issues.workspace_members` 新增布尔列 `is_default`（默认 `false`），按 `principal_id` 维度建立部分唯一索引 `ix_workspace_members_principal_default`（过滤条件 `is_default = true`）。
  - 新增设置默认工作区接口（建议 `PUT /api/workspaces/{id:guid}/default`）：校验当前用户是目标工作区成员，在同一事务内将该用户其他成员记录的 `is_default` 置为 `false`、目标记录置为 `true`。
  - `WorkspaceResponse` 返回当前用户视角下的 `IsDefault`（来自该用户的 `WorkspaceMember.IsDefault`），而非实例全局字段。
  - `WorkspaceContextAccessor.ResolveCurrentWorkspaceResultAsync` 未显式携带 `X-Workspace-Id` 时，改为优先取当前用户 `WorkspaceMember.IsDefault == true` 的工作区，若无则回退至 `EarliestJoinedAt` 最早加入的工作区。
- **实例新用户归属策略（`issues.instance_settings`）**：
  - 新增枚举 `WorkspaceOnboardingMode`（存储为字符串）：
    - `SharedDefaultWorkspace`（默认值，平滑兼容既有单团队自托管实例）：新用户注册后自动加入 `DefaultSharedWorkspaceId` 指向的共享工作区（若为空则回退首个可用共享空间/创建默认空间），并设为其默认工作区。
    - `PersonalWorkspacePerUser`（多租户共享模式）：新用户注册后自动为其创建专属个人工作区（可命名为 `Default Workspace` 或 `<displayName> 的工作区`，`Owner` 为本人，名称互不冲突）及默认私有速记本，并设为该用户的默认工作区。
  - 新增可空外键列 `default_shared_workspace_id`（指向 `issues.workspaces(id)`，`ON DELETE SET NULL`）。
  - 在超管设置 API（`GET/PATCH /api/admin/settings`）暴露 `workspaceOnboardingMode` 与 `defaultSharedWorkspaceId`（更新时校验目标工作区存在）。
- **存量数据库无损迁移（Expand → Backfill → Contract）**：
  1. **Expand**：新增 `workspace_members.is_default`、`instance_settings.workspace_onboarding_mode`（默认 `'SharedDefaultWorkspace'`）、`instance_settings.default_shared_workspace_id`（可空）。
  2. **Backfill**：找到原 `workspaces.is_default = true` 的工作区（若无则取最早创建的工作区），将其 ID 回填至 `instance_settings.default_shared_workspace_id`，并为该工作区下尚无默认标记的成员将 `workspace_members.is_default` 置为 `true`；其余仅属于单个工作区的成员亦将其唯一成员记录置为 `is_default = true`。
  3. **Contract**：删除 `workspaces.slug` 列及索引 `ix_workspaces_slug`，删除 `workspaces.is_default` 列及索引 `ix_workspaces_is_default`，补齐 `ix_workspace_members_principal_default` 与外键约束。

### 3.3 契约同步、Go CLI、前端与 ADR

- **契约同步**：执行 `just sync-contract`，同步更新 `docs/api/openapi.json`、`frontend/app/types/api.gen.ts` 与 `cli/internal/api/client.gen.go`。
- **Go CLI（`cli/`）**：
  - `atlas workspace create` 移除 `--slug` 标志及请求体字段。
  - `atlas workspace list` 移除 `SLUG` 列，输出精简为 `ID / NAME / ROLE / DEFAULT / MEMBERS / PROJECTS`。
  - `atlas workspace use <id-or-name>`：在**客户端侧**拉取当前用户可见工作区列表，若参数为合法 UUID 则按 ID 精确匹配；否则按 `Name`（大小写不敏感）匹配——唯一命中时将对应 UUID 写入 profile 的 `default_workspace`，同名多条命中时列出候选 `ID` 与角色提示用户指定 ID，未命中则报错。
  - 新增 `atlas workspace set-default <id-or-name>` 调用后端用户级默认工作区接口（同样支持客户端侧名称解析到 UUID）。
  - 更新 `--workspace` 帮助文案与 `cli/internal/i18n/locales/{en,zh-CN}.yaml`；本机重编译安装 `atlas` 二进制。
- **前端（`frontend/`）**：
  - `WorkspaceModal.vue`、`pages/settings/workspace/index.vue`、`pages/setup.vue`、`utils/workspaceValidation.ts`（及对应单测）移除 Slug 输入、自动生成建议与校验逻辑。
  - `useAtlasApi.ts` 更新工作区方法签名与参数类型，新增 `setDefaultWorkspace(id)`。
  - 工作区切换器与 `pages/settings/workspace/index.vue` 支持将某空间设为“我的默认工作区”。
  - 超管后台 `pages/admin/index.vue` 新增「新用户工作区策略」配置（切换 `共享默认工作区` / `每人独立个人工作区`，共享模式下可选择默认加入的目标工作区）。
- **架构文档**：
  - 新增 `docs/adr/0004-workspace-uuid-identity-and-user-default-onboarding.md`，记录去 Slug、纯 UUID 标识、用户级默认空间与多租户新用户归属策略。
  - 在 `docs/adr/0003-workspace-and-project-dual-layer-acl.md` 补充交叉引用，说明 `slug` 与实例级 `is_default` 已被 ADR-0004 演进替代。

## 4. 明确非目标（Out of Scope）

- 暂不修改 `Project.KeyPrefix`、`TaskItem.ShortKey`、`TaskKeyAlias.OldKey` 的全局唯一约束及 `/tasks/{shortKey}` 直链解析语义（留待后续独立多租户短 ID 演进）。
- 不引入工作区 URL 路径前缀（继续沿用 ADR-0003 的 `X-Workspace-Id` Header 模式）。
- 不在本特性中实现 PWA IndexedDB 缓存或离线写队列。

## 5. 切片划分

1. `01-remove-workspace-slug-db-and-api.md`：移除 `Workspace.Slug` 数据库约束、模型与纯 GUID API 契约。
2. `02-user-default-workspace-and-onboarding-policy.md`：默认工作区演进为用户级默认并新增实例新用户归属策略。
3. `03-sync-contract-cli-frontend-and-adr.md`：同步 OpenAPI 契约、改造 Go CLI 与前端工作区/超管页并补齐 ADR-0004。

## 6. 验收标准

1. 两位不同用户（或同一用户）可成功创建完全同名（如均叫 `Default Workspace`）的工作区，不触发 409。
2. `/api/workspaces/{non-guid}` 返回 `404` / 路由不匹配；`X-Workspace-Id: default` 或 `?workspaceId=default` 返回 `400 invalid_workspace_id`。
3. 存量数据库执行迁移后，原 `workspaces.is_default = true` 的工作区正确回填至 `instance_settings.default_shared_workspace_id` 与对应成员的 `workspace_members.is_default`，无数据丢失。
4. 用户 A 与用户 B 可各自独立设置不同的默认工作区，未携带 `X-Workspace-Id` 时分别解析到各自默认工作区。
5. `SharedDefaultWorkspace` 模式下新用户自动加入配置的共享空间；`PersonalWorkspacePerUser` 模式下新用户自动获得独立个人空间与默认速记本且互不可见。
6. `just sync-contract`、`just check`、`cd cli && go test -race ./... && go build ./...`、`cd frontend && bun run api:check && bun run test && bun run typecheck && bun run build` 全部通过。
7. `docs/adr/0004-workspace-uuid-identity-and-user-default-onboarding.md` 已落盘并与 ADR-0003 互相引用。
