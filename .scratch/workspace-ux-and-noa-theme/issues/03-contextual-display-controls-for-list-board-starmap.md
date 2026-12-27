---
status: done
labels:
  - ready-for-agent
  - enhancement
atlas_key: "ATLAS-21"
blocked_by:
  - 01-task-default-updated-sort-and-sort-controls
  - 02-toolbar-cleanup-remove-quick-capture-and-linear-filters
---

# 显示设置按列表/看板/星图视图上下文下沉

## 改动范围

1. 从 `frontend/app/pages/index.vue` 顶栏移除全局「显示」`UPopover`。
2. 列表模式顶部就近提供「排序 + 升降序」（全端）及「分组 / 紧凑密度 / 重置」（桌面端）。
3. 看板模式顶部就近提供「泳道 / 列轴 / 排序 + 升降序 / 重置」。
4. 星图模式保持纯净画布，不渲染列表/看板专属设置或项目切换器。
