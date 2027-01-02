---
status: done
labels:
  - ready-for-agent
  - enhancement
atlas_key: ATLAS-104
blocked_by:
  - ATLAS-103
---

# 02：精确用户查找、一步授权、跨空间短链与星标摘要

## 目标

补齐不依赖超管后台 UUID 的外部协作者查找与项目一步授权能力，修复跨工作区任务短链解析并在 `TaskDetailResponse` 暴露 `WorkspaceId`，同时提供跨空间星标项目摘要接口并同步 OpenAPI 契约与 Go CLI。

## 参考规格

- [ADR-0005](../../../docs/adr/0005-explicit-workspace-url-routing-and-guest-isolation.md)
- [../spec.md](../spec.md) §3（Slice 02）

## 范围与改动点

1. **精确用户查找接口**（`src/Noa.Atlas.Modules.Issues/Features/AuthAcl/AuthController.cs`）：
   - 新增 `GET /api/principals/lookup?q=<username_or_email>`；
   - 仅支持精确匹配（大小写不敏感）活跃人类用户的 `Username` 或 `Email`，返回 `{ principalId, username, displayName, kind }`；未命中返回 `404 principal_not_found`，严禁模糊搜索或列表枚举。
2. **项目一步授权**（`src/Noa.Atlas.Modules.Issues/Features/Projects/ProjectsController.cs`）：
   - 扩展 `UpsertAclRequest(Guid PrincipalId, AclRole Role, bool AutoAddWorkspaceGuest = false)`；
   - 当目标用户不在项目所属 Workspace 且 `AutoAddWorkspaceGuest == true` 时，校验操作者同时拥有目标 Workspace 的 `Admin/Owner` 角色与目标项目的 `AclRole.Admin` 角色，原子插入 `WorkspaceMember(Role = WorkspaceRole.Guest, IsDefault = false)` 并写入项目 `AclEntry`；权限不足返回 `403`。
3. **跨空间任务短链解析与 `WorkspaceId` 返回**（`TaskIdentifierResolver.cs`、`TaskContracts.cs`、`TaskQueryService.cs`、`TasksController.cs`）：
   - `TaskDetailResponse` 新增 `Guid WorkspaceId`；
   - `TaskIdentifierResolver.ResolveAsync` 在指定 `workspaceId` 未命中 `ShortKey` / `TaskKeyAlias` 时，跨工作区检索并按当前用户 `AclRole.Viewer` 权限过滤：唯一命中 1 条则返回；命中多条不同工作区同名短 ID 时返回明确歧义错误（`409 ambiguous_short_key`）而非静默串空间。
4. **跨空间星标项目摘要接口**（`ProjectStarsController.cs` 或 `ProjectsController.cs`）：
   - 新增 `GET /api/projects/starred`，扫描当前用户有权限的全部工作区，返回已星标项目列表（含 `Id, WorkspaceId, WorkspaceName, WorkspaceRole, Name, KeyPrefix, Visibility, TaskCount`）。
5. **契约与测试**：
   - 运行 `just sync-contract` 更新 `docs/api/openapi.json`、`frontend/app/types/api.gen.ts` 与 Go CLI 生成代码；
   - 补充后端集成测试与 Go CLI 测试（`dotnet test`、`cd cli && go test ./...`）。

## 验收标准

- 精确查找仅命中完整用户名/邮箱，模糊关键词返回 404。
- Workspace Admin/Owner 可在单次 `UpsertAcl` 中将外部用户以 `Guest` 身份拉入工作区并授予项目权限；普通项目 Admin 无权自动拉人入工作区（403）。
- 跨空间短 ID 唯一命中时可正常解析并返回 `WorkspaceId`，多工作区同名冲突返回 409。
- `just sync-contract` 后后端与 Go CLI 测试全部通过。
