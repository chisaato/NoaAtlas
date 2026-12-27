---
status: done
labels:
  - ready-for-agent
  - enhancement
atlas_key: "ATLAS-18"
blocked_by: []
---

# 任务默认按最近更新排序与多维排序能力

## 改动范围

1. 修改 `src/Noa.Atlas.Modules.Issues/Features/Tasks/TasksController.cs`：默认排序改为 `UpdatedAt DESC, CreatedAt DESC`。
2. 新增 `frontend/app/utils/taskSorting.ts`：定义排序字段、方向与纯函数 `sortTasks`。
3. 扩展 `frontend/app/composables/useAtlasWorkspace.ts`：新增并持久化 `sortField` / `sortDir`。
4. 更新 `frontend/app/pages/index.vue` 与 `frontend/app/components/TaskListView.vue` 空态文案。
