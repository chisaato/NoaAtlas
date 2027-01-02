# 01. RBAC 领域模型、PermissionCatalog 与 EF Core 迁移

- **线上 Key**：`ATLAS-108`
- **状态**：`done`

## 验收要点

- 新增 `PermissionScope`、`PermissionSubjectType`、`PermissionEffect`、`PermissionRiskLevel`、`PermissionDecisionSource` 枚举。
- 新增 `AtlasPermissions` 与 `PermissionCatalog`（14 Workspace + 16 Project 权限）。
- 新增 `PermissionScheme`、`PermissionSchemeRule`、`ProjectPermissionOverride`、`AuthzAuditEvent` 实体并扩展 `GroupProfile`/`Workspace`/`Project`。
- 幂等播种系统预设 `standard` 与 `external-feedback`。
- 生成增量安全迁移 `20270102003256_AddPermissionSchemesAndAuthzAudit`（`dotnet ef migrations has-pending-model-changes` 通过）。
- 实现 `IPermissionEvaluator` / `PermissionEvaluator` 并让 `ProjectAccessService` 委托至单源引擎。
