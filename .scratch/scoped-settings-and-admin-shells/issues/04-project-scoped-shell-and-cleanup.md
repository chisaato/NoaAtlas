---
status: done
labels:
  - ready-for-agent
  - enhancement
atlas_key: "ATLAS-16"
blocked_by:
  - 01-scoped-settings-layout-and-nav
---

# 单项目独立设置界面、继承覆写语义与旧外壳清理

## 目标

为单个 Project 建立专属设置外壳与子页，体现所属工作区上下文与「继承默认 / 项目覆写」状态，并清理旧版四合一 `SettingsShell.vue`。

## 改动范围

1. 新增 `frontend/app/components/ProjectSettingsShell.vue`：侧栏头部展示当前项目名、前缀/类型徽章与所属工作区标识，导航仅包含当前项目项（`常规与工作流`、`共享与授权`）；支持项目加载态与未找到空态。
2. 将 `frontend/app/pages/settings/projects/[id].vue` 拆分为 `frontend/app/pages/settings/projects/[id]/index.vue`（常规信息、短前缀与工作流方案，显式展示「继承默认」与「项目覆写」徽章）和 `frontend/app/pages/settings/projects/[id]/access.vue`（可见范围摘要 + 项目子树 ACL 管理）。
3. 更新 `frontend/app/pages/settings/projects/index.vue`：自动重定向到当前活动项目或首个项目设置页（无项目时展示友好空态）。
4. 删除旧版 `frontend/app/components/SettingsShell.vue`，更新 `frontend/tests/settings-pages.test.ts` 覆盖 4 套作用域隔离守卫与新路由辅助函数。

## 验收要点

- 点开任一项目的设置图标后，侧栏仅呈现该项目自身设置项，不混入其他项目、工作区设置或账号设置。
- 工作流与短前缀区域清晰体现「继承默认」与「项目覆写」状态。
- 旧版 `SettingsShell.vue` 已移除，`just check` 与 `bun run build` 通过。
