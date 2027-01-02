# 04. 反棋盘式可扩展前端权限 UI 与用户组管理

- **线上 Key**：`ATLAS-111`
- **状态**：`done`

## 验收要点

- 新增 `frontend/app/api/permissions.ts`、`usePermissions.ts` 与 `/w/[wsId]/settings/workspace/permissions` 路由（含旧路径重定向）。
- 实现主体优先 `PermissionSchemeEditor.vue` 与可搜索/筛选/分组折叠 `PermissionRuleList.vue`（含只读角色对比总览与 `AuthzAuditSlideover.vue`）。
- 实现 `WorkspaceGroupsSection.vue` 并集成至工作区成员页。
- 升级项目 `access.vue`（`ProjectPermissionSchemeSection.vue` 方案绑定 + 用户组授权 + `ProjectMemberPermissionsDrawer.vue` 单人覆盖与 Trace 诊断抽屉）。
- 遵循 `CODING_STANDARDS.md` 扁平分节、中文字号 `>= 12px` 与移动端防溢出要求（Vitest 35/35、188 tests、typecheck 与 build 全过）。
