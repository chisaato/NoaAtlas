---
status: done
labels:
  - ready-for-agent
  - enhancement
atlas_key: "ATLAS-23"
blocked_by: []
---

# 移除 Workspace.Slug 数据库约束、模型与纯 GUID API 契约

## 目标

彻底移除 `Workspace.Slug` 及其全局唯一约束，将后端工作区标识与 `X-Workspace-Id` 解析收紧为纯 `Guid`（UUIDv7），消除多用户同名冲突与跨租户空间名探测面。详细背景见 [spec.md](../spec.md)。

## 改动范围

1. **领域模型与 DbContext**
   - `src/Noa.Atlas.Modules.Issues/Domain/Workspace.cs`：移除 `Slug` 属性。
   - `src/Noa.Atlas.Modules.Issues/Data/IssuesDbContext.cs`：移除 `Slug` 字段配置与 `HasIndex(x => x.Slug).IsUnique()`。
   - 新增 EF Core 迁移删除 `issues.workspaces.slug` 列及其唯一索引。
2. **启动初始化与用户开通**
   - `src/Noa.Atlas.Modules.Issues/Data/IssuesDbInitializer.cs`：移除按 `w.Slug == "default"` 查找与创建时写入 `Slug`。
   - `src/Noa.Atlas.Modules.Issues/Features/AuthAcl/UserProvisioningService.cs`：移除按 `w.Slug == "default"` 查找与写入 `Slug`。
   - `src/Noa.Atlas.Modules.Issues/Features/AuthAcl/AuthSessionController.cs`：移除 `CompleteSetupRequest.WorkspaceSlug`、`WorkspaceSlugRegex`、`DeriveWorkspaceSlug` 与 `workspace_slug_conflict` 逻辑。
3. **工作区 API 与上下文解析**
   - `src/Noa.Atlas.Modules.Issues/Features/Workspaces/WorkspacesController.cs`：
     - 移除 `CreateWorkspaceRequest.Slug`、`UpdateWorkspaceRequest.Slug`、`WorkspaceResponse.Slug`、`NormalizeSlug`、`SlugRegex`。
     - 将单资源路由收紧为 `{id:guid}`（`GET`、`PATCH`、`DELETE`、`GET members`、`PUT members/{principalId:guid}`、`DELETE members/{principalId:guid}`）。
     - 移除重名/Slug 冲突检查，`Workspace.Name` 允许任意重名。
   - `src/Noa.Atlas.Modules.Issues/Features/Workspaces/WorkspaceContextAccessor.cs`：
     - 将 `FindByIdOrSlugAsync` 收紧为仅接受 `Guid`。
     - 当 `X-Workspace-Id` 或 `?workspaceId=` 非空且非合法 GUID 时，返回显式非法标识结果，由调用方统一返回 `400 invalid_workspace_id`。
4. **测试**
   - 更新受影响后端集成测试，移除所有 `slug` / `idOrSlug` 断言。
   - 新增测试用例：不同用户创建同名 `Default Workspace` 均成功；同一用户可创建多个同名工作区；`X-Workspace-Id: default` 与 `?workspaceId=default` 返回 `400 invalid_workspace_id`；非 GUID 路由返回 `404`。

## 验收标准

- `src/` 下不再存在任何 `Workspace.Slug` / `idOrSlug` / `workspace_slug_conflict` 引用。
- `dotnet test` 中工作区、认证与 OOBE 相关集成测试全部通过。
