---
status: done
labels:
  - ready-for-agent
  - enhancement
atlas_key: "ATLAS-24"
blocked_by:
  - "ATLAS-23"
---

# 默认工作区演进为用户级默认并新增实例新用户归属策略

## 目标

将实例级全局唯一的 `Workspace.IsDefault` 演进为用户级 `WorkspaceMember.IsDefault`，并在 `InstanceSettings` 中新增可配置的新用户工作区归属策略，同时支持单团队自托管与多租户共享模式。详细背景见 [spec.md](../spec.md)。

## 改动范围

1. **领域模型与 DbContext**
   - `src/Noa.Atlas.Modules.Issues/Domain/Workspace.cs`：移除 `Workspace.IsDefault`，新增 `WorkspaceMember.IsDefault`。
   - `src/Noa.Atlas.Modules.Issues/Domain/InstanceSettings.cs`（实际路径以源码为准）：新增 `WorkspaceOnboardingMode` 枚举（`SharedDefaultWorkspace` / `PersonalWorkspacePerUser`）与可空 `Guid? DefaultSharedWorkspaceId`。
   - `src/Noa.Atlas.Modules.Issues/Data/IssuesDbContext.cs`：
     - 移除 `Workspace.IsDefault` 配置与索引 `ix_workspaces_is_default`。
     - 为 `WorkspaceMember` 增加 `is_default`（默认 `false`）及按 `principal_id` 的部分唯一索引 `ix_workspace_members_principal_default`（`is_default = true`）。
     - 配置 `InstanceSettings.WorkspaceOnboardingMode`（字符串枚举，默认 `SharedDefaultWorkspace`）及 `DefaultSharedWorkspaceId` 外键（`ON DELETE SET NULL`）。
2. **存量无损迁移（Expand → Backfill → Contract）**
   - Expand 新增 `workspace_members.is_default`、`instance_settings.workspace_onboarding_mode`、`instance_settings.default_shared_workspace_id`。
   - Backfill 将原 `workspaces.is_default = true`（或最早创建工作区）写入 `instance_settings.default_shared_workspace_id`，并为该空间成员与仅属于单个空间的成员回填 `workspace_members.is_default = true`（确保每个 `principal_id` 至多一条 `true`）。
   - Contract 删除 `workspaces.is_default` 列及唯一索引。
3. **业务逻辑与 API**
   - `WorkspaceContextAccessor.ResolveCurrentWorkspaceResultAsync`：缺省空间回退改为优先当前用户 `WorkspaceMember.IsDefault == true`，再回退 `EarliestJoinedAt`。
   - `WorkspacesController`：`List` / `Get` / `Create` / `Update` 中的 `WorkspaceResponse.IsDefault` 改为返回当前用户成员记录上的 `IsDefault`；新增 `PUT /api/workspaces/{id:guid}/default`（仅成员可调用，事务内切换当前用户的默认空间）；删除或移出成员涉及默认空间时自动保持状态一致。
   - `UserProvisioningService.CreateHumanUserAsync`：
     - 读取 `InstanceSettings.WorkspaceOnboardingMode`：
       - `SharedDefaultWorkspace`：加入 `DefaultSharedWorkspaceId`（为空则回退首个可用共享空间或创建默认空间），新成员设 `IsDefault = true`；
       - `PersonalWorkspacePerUser`：为新用户创建独立个人工作区（`Owner` 为本人，不与其他用户共享）及默认私有速记本，并设 `IsDefault = true`。
   - `AuthSessionController` / OOBE setup：初始化首个实例管理员与默认工作区时，同步写入 `instance_settings.default_shared_workspace_id` 与管理员成员 `is_default = true`。
   - 超管设置控制器（`AdminController`）：在 `GET/PATCH /api/admin/settings` 中暴露并校验 `workspaceOnboardingMode` 与 `defaultSharedWorkspaceId`。
4. **测试**
   - 新增存量回填验证测试。
   - 新增用户 A / 用户 B 分别设置不同默认工作区的缺省解析测试。
   - 新增 `SharedDefaultWorkspace` 与 `PersonalWorkspacePerUser` 两种新用户注册模式集成测试（验证个人模式下互不可见且名称可重复）。
   - 新增非成员调用 `PUT /api/workspaces/{id}/default` 返回 `403`、超管更新非法 `defaultSharedWorkspaceId` 返回 `400` 测试。

## 验收标准

- `issues.workspaces` 表不再包含 `is_default` 列；`issues.workspace_members` 按 `principal_id` 至多存在一条 `is_default = true`。
- 两种新用户工作区归属策略与用户级默认切换均通过集成测试覆盖。
