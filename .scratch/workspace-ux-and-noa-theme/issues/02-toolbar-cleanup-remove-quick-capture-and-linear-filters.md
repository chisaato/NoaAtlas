---
status: done
labels:
  - ready-for-agent
  - enhancement
atlas_key: "ATLAS-19"
blocked_by: []
---

# 工作台工具栏瘦身、移除 QuickCaptureBar 与仿 Linear 过滤条

## 改动范围

1. 删除 `frontend/app/components/QuickCaptureBar.vue`。
2. 更新 `frontend/app/pages/index.vue`：移除 `QuickCaptureBar`，统一右上角 `+ 新建任务`（附 `C` 键提示）+ 全局 `C` 键快捷键，保留 `/?capture=1` 兼容。
3. 更新 `frontend/app/composables/useAtlasWorkspace.ts`：`QuickFilter` 调整为 `'all' | 'active' | 'open'`，新增独立 `readyOnly` 状态。
4. 移除第二栏工作流只读徽章，改为 `进行中 / 待处理 / 全部` 仿 Linear 胶囊条与新建视图入口；将 JQL 与 `readyOnly` 开关收纳进可折叠高级筛选面板。
