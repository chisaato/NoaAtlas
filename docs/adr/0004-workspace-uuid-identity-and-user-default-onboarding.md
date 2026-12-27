# 0004. Workspace 纯 UUIDv7 标识、用户级默认空间与多租户新用户归属策略

- **状态**：Accepted
- **日期**：2026-12-27
- **演进关系**：替代 [ADR-0003](./0003-workspace-and-project-dual-layer-acl.md) 中 `workspaces.slug` 全局唯一标识与实例级 `workspaces.is_default` 约定。

## 背景（Context）

在多用户、多租户共享实例与多实例演进场景下，[ADR-0003](./0003-workspace-and-project-dual-layer-acl.md) 早期采用的 `workspaces.slug`（全局唯一）与 `workspaces.is_default`（实例级全局唯一）暴露出两类结构性问题：

1. **命名冲突与跨租户枚举泄露**：用户 A 创建名为 `Default` 或 `Work` 的工作区后，用户 B 无法使用相同 Slug，会触发 `409 workspace_slug_conflict`；同时 `X-Workspace-Id` / `/api/workspaces/{idOrSlug}` 接受 Slug 并区分 `404` 与 `403`，构成跨租户空间名探测面。且 NoaAtlas 并不把 Workspace 放入前端 URL 路径前缀，全局 Slug 未提供品牌 URL 收益。
2. **实例级唯一默认空间阻碍多租户独立空间**：新用户开通逻辑将所有用户自动塞入唯一的 `Default Workspace`，适合单团队自托管模式，却无法支持多租户共享实例中每位用户拥有彼此隔离的默认个人空间；同时用户 A 与用户 B 无法各自选择不同的默认工作区。

## 决策（Decision）

1. **彻底移除 `Workspace.Slug`，统一采用不可变 UUIDv7**
   - 删除 `issues.workspaces.slug` 列及全局唯一索引 `ix_workspaces_slug`。`Workspace.Name` 仅作为人类可读展示名，允许跨用户甚至同用户重复命名（如多个 `Default Workspace`）。
   - 所有后端单资源工作区路由收紧为 `/api/workspaces/{id:guid}`；`X-Workspace-Id` Header 与 `?workspaceId=` 查询参数仅解析合法 `Guid`，传入非 UUID 字符串直接返回 `400 invalid_workspace_id`。
   - 前端 IndexedDB / 本地缓存键、离线写队列及 Go CLI 的 `default_workspace` 统一使用不可变 `Workspace.Id`（UUIDv7）；`atlas workspace use <id-or-name>` 与 `atlas workspace set-default <id-or-name>` 在**客户端侧**拉取当前用户可见列表解析名称，同名命中多条时返回候选 UUID 列表要求精确指定。

2. **将默认空间从实例级演进为用户级（`WorkspaceMember.IsDefault`）**
   - 删除 `issues.workspaces.is_default` 列及索引 `ix_workspaces_is_default`。
   - 在 `issues.workspace_members` 新增 `is_default`（默认 `false`）及按 `principal_id` 的部分唯一索引 `ix_workspace_members_principal_default`（过滤条件 `is_default = true`）。
   - 新增 `PUT /api/workspaces/{id:guid}/default` 供用户独立设置个人默认工作区；未携带 `X-Workspace-Id` 时优先回退至当前用户的 `WorkspaceMember.IsDefault == true`，否则回退至最早加入的工作区。
   - `WorkspaceResponse.isDefault` 语义改为“是否为当前登录用户的个人默认工作区”。

3. **在 `InstanceSettings` 中新增可配置的新用户工作区归属策略**
   - 新增 `WorkspaceOnboardingMode` 枚举（`SharedDefaultWorkspace` / `PersonalWorkspacePerUser`）与可空外键 `default_shared_workspace_id`（`ON DELETE SET NULL`）。
   - **`SharedDefaultWorkspace`**（默认，兼容既有单团队自托管）：新用户自动加入 `DefaultSharedWorkspaceId` 指向的共享空间并设为该用户的默认空间。
   - **`PersonalWorkspacePerUser`**（多租户共享模式）：新用户注册后自动获得独立个人空间（`Owner` 为本人，名称可与其他用户重复）及默认私有速记本，彼此不可见。
   - 通过超管后台 `GET/PATCH /api/admin/settings` 动态调整，并通过 Expand → Backfill → Contract 迁移无损平滑升级存量实例。

## 明确暂缓范围（Deferred Scope）

- `Project.KeyPrefix`、`TaskItem.ShortKey` 与 `TaskKeyAlias.OldKey` 的全局唯一约束及 `/tasks/{shortKey}` 直链解析暂保持不变，留待后续独立的多租户短 ID 演进 ADR 评估处理。

## 后果（Consequences）

- 多用户与同用户均可自由创建同名工作区，不再产生 `409` Slug 冲突或跨租户空间名探测面。
- 客户端与 CLI 均建立在不可变 UUIDv7 标识之上，后续 PWA IndexedDB 缓存、页面状态持久化与离线同步队列无需因工作区重命名而迁移键空间。
- 这是一次 API 契约 Breaking Change（移除 `slug` 字段、收紧 `{id:guid}` 路径参数），所有下游客户端需按 `docs/api/openapi.json` 重新生成并升级。
