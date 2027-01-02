---
status: ready-for-agent
labels:
  - ready-for-agent
  - enhancement
atlas_key: ATLAS-105
blocked_by:
  - ATLAS-104
---

# 03：前端显式 `/w/[wsId]/...` URL 路由与状态隔离

## 目标

将前端工作区作用域页面迁入 `/w/[wsId]/...` 显式路径，使请求头 `X-Workspace-Id` 与本地缓存命名空间由当前路由参数驱动，彻底消除多 Tab 共享 `localStorage` 引发的 Header Race 与跨空间链接刷新 `404`。

## 参考规格

- [ADR-0005](../../../docs/adr/0005-explicit-workspace-url-routing-and-guest-isolation.md)
- [../spec.md](../spec.md) §3（Slice 03）

## 范围与改动点

1. **工作区页面迁入 `frontend/app/pages/w/[wsId]/...`**：
   - 迁移工作区主页、项目目录（`projects/index.vue`）、任务详情与新建（`tasks/[id].vue`、`tasks/new.vue`）、工作区设置（`settings/workspace/*`）及项目设置（`settings/projects/*`）。
2. **无工作区前缀旧路径兼容重定向**：
   - `/`：根据 `localStorage` 偏好或默认工作区重定向至 `/w/{wsId}`；
   - `/tasks/[id]`：调用 `api.getTask(id)` 获取 `workspaceId` 与规范 Key 后重定向至 `/w/{workspaceId}/tasks/{key}`；
   - `/projects`、`/tasks/new`、`/settings/workspace/*`、`/settings/projects/*`：重定向至当前偏好工作区的对应 `/w/[wsId]/...` 路径。
3. **路由驱动上下文改造**：
   - `frontend/app/composables/useAtlasApi.ts`、`useAtlasWorkspace.ts`、`useAtlasCache.ts`、`useOfflineSync.ts`：
     - 解析当前激活工作区优先使用当前路由 `route.params.wsId`，请求注入 `X-Workspace-Id` 绑定路由所属工作区，避免多 Tab 相互覆盖；
     - `localStorage('noa_atlas_workspace_id')` 仅作为访问 `/` 根路径时的默认落地偏好；
     - 切换工作区改为路由跳转到 `/w/{targetWsId}`。
   - 更新 `frontend/app/utils/settingsNav.ts` 与所有内部导航路径生成逻辑（`WorkspaceSidebar.vue`、`ScopedSettingsLayout.vue`、任务卡片/详情跳转等）。
4. **单元测试**：
   - 在 `frontend/tests/` 补充路由导航构造、工作区上下文绑定与缓存命名空间隔离单测。

## 验收标准

- 两个浏览器标签页分别打开不同 `/w/{wsId}/...` 工作区时，互不覆盖请求头与缓存数据。
- 从个人工作区直接打开他人发来的 `/tasks/ATLAS-42` 或 `/tasks/#42`，自动重定向至 `/w/{targetWsId}/tasks/ATLAS-42`，刷新不 404 且元数据（标签/工作流/负责人）正确加载。
- 前端 `vitest`、`typecheck` 与 `build` 全部通过。
