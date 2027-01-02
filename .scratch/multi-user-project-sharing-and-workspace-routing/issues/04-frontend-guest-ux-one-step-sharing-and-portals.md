---
status: ready-for-agent
labels:
  - ready-for-agent
  - enhancement
atlas_key: ATLAS-106
blocked_by:
  - ATLAS-105
---

# 04：前端 `Guest` 体验、一步共享 UI 与跨空间星标传送门

## 目标

完善 `Guest` 用户进入受限工作区后的界面体验（隐藏无权按钮、少项目自动展示），在项目权限与空间成员设置页接入“精确用户名/邮箱查找 + 一步共享”，并在左侧栏提供指向其他工作区已星标项目的显式路由传送门。

## 参考规格

- [ADR-0005](../../../docs/adr/0005-explicit-workspace-url-routing-and-guest-isolation.md)
- [../spec.md](../spec.md) §3（Slice 04）

## 范围与改动点

1. **`Guest` 界面裁剪与少项目自动展示**：
   - `frontend/app/components/WorkspaceSidebar.vue` 与 `w/[wsId]/projects/index.vue`：
     - 当 `activeWorkspace.myRole === 'Guest'` 时隐藏「新建项目」`+` 与「新建 Cycle」`+` 按钮；
     - 仅在当前用户具备项目 `Admin` 权限时显示项目设置齿轮入口；
     - 当 `Guest` 在当前工作区可见正式项目 `<= 3` 且尚未星标任何项目时，侧栏直接列出这些可见项目，避免首次进入空白侧栏。
2. **精确查找与一步共享 UI**：
   - `frontend/app/pages/w/[wsId]/settings/projects/[id]/access.vue`：
     - 新增按用户名/邮箱精确查找输入框（调用 `GET /api/principals/lookup`）；
     - 当目标用户不在当前工作区时展示清晰说明（将以 `Guest` 身份加入工作区，仅可见此项目），提供一键确认提交 `autoAddWorkspaceGuest: true`。
   - `frontend/app/pages/w/[wsId]/settings/workspace/members.vue`：
     - 同样接入精确查找（替代纯手贴 UUID）。
3. **侧栏跨空间星标传送门**（`WorkspaceSidebar.vue`、`frontend/app/api/projects` 或 `workspaces.ts`）：
   - 拉取 `GET /api/projects/starred`，过滤出 `workspaceId !== activeWorkspaceId` 的项目并在侧栏展示「共享给我的项目 / 跨空间星标」区块（附带所属工作区名称）；
   - 点击直接导航至 `/w/{p.workspaceId}/...` 并选中对应项目，保持路由与 Header 100% 一致。
4. **全仓验证**：
   - 补充前端权限裁剪与传送门渲染单测；
   - 运行 `just check` 完成全仓验收。

## 验收标准

- `Guest` 进入受限工作区后，侧栏无会触发 403 的新建入口，且能直接看到被共享的 `Noa Atlas` 项目。
- 项目所有者可通过用户名或邮箱查找到朋友并一步完成共享，朋友可在 `Noa Atlas` 内正常新建任务、评论及上传附件。
- 跨空间星标传送门可从个人工作区一键跳转至 `/w/{wsId}/...` 下的 `Noa Atlas`。
- `just check` 全绿通过。
