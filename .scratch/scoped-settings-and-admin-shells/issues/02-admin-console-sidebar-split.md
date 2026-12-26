---
status: done
labels:
  - ready-for-agent
  - enhancement
atlas_key: "ATLAS-14"
blocked_by:
  - 01-scoped-settings-layout-and-nav
---

# 超管后台拆分为左栏右内容多页架构

## 目标

将原本单页堆叠的 `/admin` 超管后台改造为左栏导航 + 右侧内容结构，并拆分为 4 个独立子页面。

## 改动范围

1. 新增 `frontend/app/components/AdminSettingsShell.vue`：基于 `ScopedSettingsLayout`（`contentMaxWidth="5xl"`），集中管理超管权限校验与 403 提示，左侧仅显示实例级管理导航。
2. 重构 `frontend/app/pages/admin/index.vue`：仅承载「认证与注册策略」（本地注册、OIDC 建号与 Provider 细粒度策略）。
3. 新增 `frontend/app/pages/admin/users.vue`：承载用户创建与用户管理表。
4. 新增 `frontend/app/pages/admin/invites.vue`：承载邀请码生成与作废管理。
5. 新增 `frontend/app/pages/admin/link-types.vue`：承载 `AdminLinkTypesSection.vue`。

## 验收要点

- 四个 `/admin/*` 页面均有清晰侧栏激活态，不再整页堆叠。
- 非超管访问任一页面均展示统一的拒绝访问视图。
