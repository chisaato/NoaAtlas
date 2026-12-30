---
status: ready-for-agent
labels:
  - ready-for-agent
  - enhancement
atlas_key: ATLAS-100
blocked_by:
  - ATLAS-98
---

# 03：日常缓存管理与安全分级清理页（`/storage/cache`）

## 目标

交付 `/storage/cache` 页面，让用户直观查看本地各只读缓存桶的条数、估算体积、容量上限与更新时间，抽查已缓存任务详情，并安全地执行「清除只读缓存」或分桶清理（含 PWA 静态资源缓存重置），绝不误删登录态、未同步队列与草稿。

## 参考规格

- [../spec.md](../spec.md) §2、§3、§4、§6

## 前置依赖

- Ticket 01（`01-storage-inventory-shell-and-entry.md`）

## 范围与改动点

1. **缓存与清理页**（`frontend/app/pages/storage/cache.vue`）：
   - 使用 `LocalStorageShell` 渲染，聚焦日常只读缓存管理，**不放置原始 JSON 浏览器与危险全清重置**。
   - **存储概览与安全主操作**：
     - 展示浏览器配额/占用（`storage.estimate()`）、持久化状态（`persisted`）与当前只读缓存总条数/估算体积。
     - 显眼的主按钮「清除只读缓存」（默认仅清理当前工作区的 `metadata`、`taskEntities`、`taskDetails`、`taskQueries`、`starMaps` 与内存缓存，提供勾选开关「同时重置列表筛选/滚动等界面临时状态」）。
     - 清晰列出受保护数据提示：登录凭据、未同步写入队列、未提交草稿、Share Target 与主题偏好不会被清除。
   - **分桶缓存卡片列表**：
     - 工作区元数据（`metadata`）
     - 任务列表查询缓存（`taskQueries`）与实体缓存（`taskEntities`）
     - 任务详情缓存（`taskDetails`）：明确显示 `N / 200` 上限与 14 天 TTL；支持**展开抽查已缓存任务列表**（按标题/Key 搜索、显示最后访问时间与估算体积、一键跳转 `/tasks/[key]`、单条移除）
     - 星图缓存（`starMaps`）
     - 界面会话状态（`pageStates` + 持久化 `localStorage` 筛选/滚动/最近路由）
     - PWA 静态资源缓存（`noa-atlas-shell-*`、`noa-atlas-sw-meta`）：提供「清除 PWA 静态缓存并刷新页面」按钮，附简洁确认提示。
     - 每个桶均支持单独清空并在操作后自动刷新盘点结果与 toast 反馈。
   - **跨工作区只读缓存汇总**：
     - 若检测到当前账号在其他工作区也有只读缓存，展示条数/体积并提供「一并清除其他工作区只读缓存」（同样严格保留其他工作区的草稿与 Outbox）。
2. **补充测试**（扩展 `frontend/tests/local-storage-inspector.test.ts` 或新增小测试）：
   - 验证「清除当前工作区只读缓存」与「清除全部工作区只读缓存」均不影响任意工作区的 `outbox`、`drafts`、认证键与主题偏好。
   - 验证 `taskDetails` 单条移除不会误删同任务的未提交草稿或 Outbox 项。

## 验收标准

- 用户可一眼看清每个缓存桶的条数、估算体积、上限（`taskDetails` 为 `N/200`）与更新时间。
- 可展开检索并跳转/单删已缓存任务详情。
- 点击「清除只读缓存」后登录态、草稿、未同步队列与主题偏好 100% 完好；在线状态下可正常重建缓存。
- 可独立清除 PWA 静态资源缓存并刷新页面，不影响 IndexedDB 数据。
- 页面职责干净，不包含开发者 JSON 检视与危险重置。
- 单测、护栏与 `typecheck` 全部通过。
