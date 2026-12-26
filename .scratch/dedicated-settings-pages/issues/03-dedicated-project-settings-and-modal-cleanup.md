---
status: done
labels:
  - ready-for-agent
  - enhancement
atlas_key: "ATLAS-11"
blocked_by:
  - 01-settings-shell-and-account-unification
---

# 项目设置总览/详情独立页与弹窗清理

## 目标

将原 `ProjectModal` 中的项目编辑与 ACL 授权管理迁移至 `/settings/projects` 与 `/settings/projects/[id]` 独立页面，更新侧栏跳转并清理三大业务页面的编辑弹窗冗余。

## 改动范围

1. 新增 `frontend/app/pages/settings/projects/index.vue`：正式项目树与隐性速记本分组列表，含可见范围、工作流、任务数摘要及新建项目按钮。
2. 新增 `frontend/app/pages/settings/projects/[id].vue`：支持按 UUID 或 `keyPrefix` 解析并规范化 URL；包含基本信息/前缀/工作流状态预览/可见范围说明/隐性标记表单，以及项目子树 ACL 授权列表（含行内改角色与移除）和添加授权表单。
3. 更新 `frontend/app/components/WorkspaceSidebar.vue`：工作区设置菜单改为 `to: '/settings/workspace'`，项目/速记本设置按钮改为 `:to="getProjectSettingsPath(proj.id)"`，移除 `manageWorkspace` 与 `openEditProject` emits。
4. 精简 `frontend/app/components/WorkspaceModal.vue` 与 `frontend/app/components/ProjectModal.vue` 为仅新建模式，并清理 `index.vue`、`tasks/[id].vue`、`tasks/new.vue` 中对应的编辑/管理弹窗逻辑。

## 验收要点

- 项目设置页支持按前缀打开并自动 replace 为规范 ID 路由，不存在时显示空态引导。
- 新增 ACL 自动触发 `refreshMetadata()`，使后端 `Private -> Shared` 状态变化即时反映到页面表单。
- 业务页面中不再出现 `mode="manage"`、`mode="edit"`、`openEditProject`、`openManageWorkspace`。
