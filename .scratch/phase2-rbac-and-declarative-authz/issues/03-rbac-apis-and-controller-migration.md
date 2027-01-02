# 03. RBAC 管理 API 与存量 Controller 全量迁移

- **线上 Key**：`ATLAS-110`
- **状态**：`done`

## 验收要点

- 实现权限目录、权限方案 CRUD/克隆/设默认、工作区用户组 CRUD/成员、项目绑定方案/个人覆盖 CRUD/Explain Trace/审计日志 API。
- 为 `WorkspaceResponse`、`ProjectResponse`、`TaskDetailResponse` 补齐 `myPermissions` 能力键，支持 `UpsertAcl` 绑定工作区用户组。
- 将全部存量 18 个 Controller 迁移至声明式鉴权特性并通过 `PermissionSchemesAndOverridesTests` 与全仓 105/105 集成测试。
