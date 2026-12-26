---
status: done
labels:
  - ready-for-agent
  - enhancement
atlas_key: "ATLAS-9"
blocked_by: []
---

# 统一设置外壳 SettingsShell 与账号设置接入

## 目标

建立仿 Linear 的统一 `/settings/*` 设置导航外壳与纯工具函数，并将现有 `/settings/account` 接入同一外壳。

## 改动范围

1. 新增 `frontend/app/utils/settingsNav.ts`：路由常量与生成函数、项目参数解析、工作区 Slug 校验、角色权限判断函数。
2. 新增 `frontend/app/components/SettingsShell.vue`：基于 `UDashboardGroup` / `UDashboardSidebar` / `UDashboardPanel` 的互斥设置侧栏布局，含返回工作台、工作区切换器、工作区/项目/个人/实例管理分组及移动端抽屉自动收起。
3. 新增 `frontend/app/pages/settings/index.vue`：重定向至 `/settings/workspace`。
4. 改造 `frontend/app/pages/settings/account.vue`：接入 `SettingsShell`，保留全部现有功能并将「退出登录」移入 `#actions` 插槽。

## 验收要点

- `/settings` 正确重定向到 `/settings/workspace`。
- `/settings/account` 展示统一设置侧栏且无双侧栏嵌套，移动端抽屉可开合且切路由自动关闭。
- `settingsNav.ts` 覆盖 Slug 校验、项目匹配与角色权限边界逻辑。
