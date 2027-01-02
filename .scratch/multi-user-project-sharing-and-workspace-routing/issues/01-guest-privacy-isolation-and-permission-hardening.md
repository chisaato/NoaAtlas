---
status: done
labels:
  - ready-for-agent
  - enhancement
atlas_key: ATLAS-103
blocked_by: []
---

# 01：后端 `Guest` 隐私隔离与权限收紧

## 目标

将 `WorkspaceRole.Guest` 的服务端权限边界严格收敛为 GitLab `Minimal Access` 语义：消除空间级元数据泄露（项目总数、成员通讯录、空周期、任务详情私有子任务/挂载项目），并禁止 `Guest` 在 Phase 1 创建顶层项目或子项目。

## 参考规格

- [ADR-0005](../../../docs/adr/0005-explicit-workspace-url-routing-and-guest-isolation.md)
- [../spec.md](../spec.md) §2、§3（Slice 01）

## 范围与改动点

1. **`WorkspacesController` 可见项目计数**（`src/Noa.Atlas.Modules.Issues/Features/Workspaces/WorkspacesController.cs`）：
   - `BuildWorkspaceResponseAsync`（及 `List` 批量查询）中的 `ProjectCount` 改为基于 `ProjectAccessService.GetAccessibleProjectIdsAsync` 统计当前用户可见项目数量，不暴露私有/未授权项目总数。
2. **`WorkspacesController.ListMembers` 权限收紧**：
   - `GET /api/workspaces/{id}/members` 要求最低角色 `WorkspaceRole.Member`；`Guest` 调用返回 `403`。
3. **`AuthController.ListPrincipals` 协作者池收敛**（`src/Noa.Atlas.Modules.Issues/Features/AuthAcl/AuthController.cs`）：
   - 当当前用户在目标工作区角色为 `WorkspaceRole.Guest` 时，仅返回与其共享至少一个可见项目（双方均为该工作区成员且对该项目有效权限 `>= AclRole.Viewer`）的 `Principal`（含本人），禁止返回全空间成员列表。
4. **`CyclesController.List` 周期过滤**（`src/Noa.Atlas.Modules.Issues/Features/Cycles/CyclesController.cs`）：
   - 当 `wsResult.Role == WorkspaceRole.Guest` 时，仅返回包含至少一条当前用户可见任务的 Cycle（`TaskCount > 0`），隐藏空周期及仅含不可见任务的周期。
5. **`TaskQueryService.BuildDetailResponseAsync` 详情边缘过滤**（`src/Noa.Atlas.Modules.Issues/Features/Tasks/TaskQueryService.cs`）：
   - `Children` 仅保留当前用户对主项目或挂载项目具有 `AclRole.Viewer` 权限的子任务，同步修正 `ChildTotal` / `ChildDone`；
   - `MountedProjectIds` 仅保留在 `accessibleProjectIds` 内的项目 ID；
   - 确保 `CycleIds` 不泄露无权范围数据。
6. **`ProjectsController.Create` 禁止 `Guest` 建项目与子项目**（`src/Noa.Atlas.Modules.Issues/Features/Projects/ProjectsController.cs`）：
   - 无论是否传 `ParentId`，均要求 `wsResult.Role >= WorkspaceRole.Member`；`Guest` 调用返回 `403`。
7. **集成测试**（`tests/`）：
   - 覆盖 `Guest` 被授予单项目 `AclRole.Member` 后的正向能力（读取项目/任务、新建/编辑任务、发表评论、上传/预览/下载附件）以及全部负向隔离（私有项目不可见、`ProjectCount` 脱敏、`ListMembers` 403、`ListPrincipals` 仅见共享协作者、空 Cycle 隐藏、私有子任务/挂载隐藏、禁止建子项目 403）。

## 验收标准

- 所有新增与既有后端集成测试通过（`dotnet test` 全绿）。
- `Guest` 在受限工作区内仅能感知被授权项目的存在与相关协作者，且能完整执行任务与附件上传协作。
