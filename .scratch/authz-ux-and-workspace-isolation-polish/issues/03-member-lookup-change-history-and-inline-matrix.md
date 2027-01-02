---
status: done
labels:
  - ready-for-agent
  - enhancement
atlas_key: ATLAS-115
depends_on:
  - 02-project-access-ui-grill-me-and-badges
---

# 03. 合并添加成员与 @用户名/UUID 查找、统一变更记录文案与可编辑权限总览矩阵

- **Commit**：`65d9d31`（`feat(authz): unify member lookup, rename audit to change history, and add inline permission matrix`）

## 关键改动

- **后端与契约**：
  - `src/Noa.Atlas.Modules.Issues/Features/AuthAcl/AuthController.cs`：`LookupPrincipal` 剥离单个前导 `@`（兼容邮箱），并支持精确 `Guid`（含 `Human` 与 `Agent`）查找。
  - `src/Noa.Atlas.Modules.Issues/Features/AuthAcl/Permissions/PermissionCatalog.cs`：分类「权限与审计」→「权限管理」，标签「查看权限审计日志」→「查看授权变更记录」（保留权限键 `workspace.audit.view` 不变）。
  - `tests/Noa.Atlas.IntegrationTests/GuestIsolationAndSharingTests.cs`：补充 `@INVITEE_USER`、UUID 与裸 `@` 查找用例。
- **前端**：
  - `frontend/app/api/workspaces.ts`：`lookupPrincipal` 同步剥离单个前导 `@`。
  - `frontend/app/pages/w/[wsId]/settings/workspace/members.vue`：移除拆分 UUID 表单，合并为单输入查找+添加流，纯中文角色选项；`frontend/app/components/ProjectGrantAccessModal.vue` 同步更新提示文案。
  - `frontend/app/components/AuthzAuditSlideover.vue`、`frontend/app/components/ProjectMemberPermissionsDrawer.vue`、`frontend/app/pages/w/[wsId]/settings/projects/[id]/access.vue`：统一「审计日志 / 审计」为「变更记录」。
  - `frontend/app/pages/w/[wsId]/settings/workspace/permissions.vue`：移除右上角 `#actions`，操作栏下沉至正文区头部。
  - `frontend/app/components/PermissionRuleList.vue`：通过 `seenCategories` 默认折叠全部分类，搜索/筛选时自动展开。
  - `frontend/app/components/PermissionSchemeMatrix.vue`（新增）与 `frontend/app/components/PermissionSchemeEditor.vue`：升级「权限总览」为固定 3 角色列（`只读` / `协作` / `管理`）可现场点击循环切换矩阵 +「特例与用户组」`UPopover` 弹层，默认折叠并展示分组计数摘要；增加 `isDirty` 脏检查与「重置」按钮。
  - `frontend/tests/permissions.test.ts`：补充 `#actions` 移除、`变更记录` 术语、统一 `memberQuery`、默认折叠与 `PermissionSchemeMatrix` 断言。

## 验证结果

- `./scripts/check-guardrails.sh`：通过。
- `dotnet test Noa.Atlas.slnx --logger "console;verbosity=minimal"`：`105/105` 通过。
- 前端：`bun run api:check` 零差异，Vitest `36/36`（`193` 项用例）通过，`nuxt typecheck` 与 `nuxt build` 通过。
- 全仓 `grep -rn "审计日志" src/ frontend/app/` 零残留。
- 已推送并滚动重启线上 API / Web，双端探针均正常返回（API config `200`、未认证 lookup `401`、Web `200`）。
