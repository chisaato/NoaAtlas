---
status: done
labels:
  - ready-for-agent
  - enhancement
atlas_key: "ATLAS-10"
blocked_by:
  - 01-settings-shell-and-account-unification
---

# 工作区常规与成员管理独立设置页

## 目标

将原 `WorkspaceModal` 中的工作区管理、成员与角色管理、删除工作区能力迁移至独立的 `/settings/workspace` 与 `/settings/workspace/members` 页面。

## 改动范围

1. 新增 `frontend/app/pages/settings/workspace/index.vue`：工作区概览条、名称/Slug/描述表单（Slug 失焦与提交校验、输入清除错误、脏态重置/保存）、只读角色提示、Owner 删除非默认工作区二次确认区与移动端快捷子导航。
2. 新增 `frontend/app/pages/settings/workspace/members.vue`：已知成员下拉 + UUID 手动输入添加成员、成员搜索过滤（`<search>`）、角色即时修改、行内二次确认移出成员与移动端快捷子导航。

## 验收要点

- 常规信息支持脏态检测、重置与保存，无权限角色仅可查看。
- 仅 Owner 且非默认工作区可见删除区域，删除后清空工作区上下文并回到 `/`。
- 成员列表支持搜索、按当前角色约束分配角色，行内移出具备二次确认。
