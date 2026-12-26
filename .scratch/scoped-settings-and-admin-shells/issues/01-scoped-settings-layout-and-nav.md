---
status: done
labels:
  - ready-for-agent
  - enhancement
atlas_key: "ATLAS-13"
blocked_by: []
---

# 通用 ScopedSettingsLayout 底座与路由工具扩展

## 目标

抽离无业务耦合的左栏右内容布局底座 `ScopedSettingsLayout.vue`，并在 `settingsNav.ts` 中补充超管后台、账号子页、单项目子页的路由常量与生成函数。

## 改动范围

1. 扩展 `frontend/app/utils/settingsNav.ts`：新增 `/admin` 系列路径常量、`/settings/account/*` 路径常量、`getProjectAccessSettingsPath(projectId)` 及项目继承/覆写状态判断辅助函数。
2. 新增 `frontend/app/components/ScopedSettingsLayout.vue`：封装 `UDashboardGroup` / `UDashboardSidebar` / `UDashboardPanel`、移动端抽屉自动关闭、移动端横向子导航条、安全区适配与元数据加载守卫。

## 验收要点

- `ScopedSettingsLayout` 支持自定义 `storageKey`、侧栏身份插槽、导航分组、主内容宽度（`3xl`/`4xl`/`5xl`）与顶部操作插槽。
- 路由常量与辅助函数可在单测中独立验证。
