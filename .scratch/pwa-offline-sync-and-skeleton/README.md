# pwa-offline-sync-and-skeleton 特性进度

- **状态标签**：`done`（分诊标签：`ready-for-agent`, `enhancement`）
- **关联线上任务**：父任务 `ATLAS-26`（被 `ATLAS-22` 阻塞；子任务 `ATLAS-27` ~ `ATLAS-32`）
- **完整规格**：[spec.md](./spec.md)
- **前置依赖特性**：[workspace-id-only-and-user-default](../workspace-id-only-and-user-default/README.md)（纯 UUIDv7 `workspaceId` 契约）

## 已拍板决策汇总（Q1–Q10）

1. **Q1（离线写入范围）**：聚焦高频任务写操作（新建、字段编辑、勾选/拖拽改状态、评论、子任务）；附件上传、设置/权限/超管、删除、DAG 连线、JQL 校验离线禁用并提示「需联网操作」。
2. **Q2（防重与冲突检测）**：后端最小向后兼容增强——创建任务/评论支持 `Idempotency-Key`；单字段 PATCH 独立合并；仅标题/正文基于 `ExpectedUpdatedAt` 检测 `409` 冲突。
3. **Q3（缓存策略）**：按需 Lazy SWR + 列表实体复用，按 `userId + workspaceId` 隔离持久化（详情 LRU 200 条 / 14 天清理）。
4. **Q4（详情秒开与骨架屏）**：命中列表 `TaskItem` 缓存时 0ms 渲染核心内容与属性、仅对子任务/关联/评论展示局部骨架；冷启动深链展示与真实布局等宽的全宽 `TaskDetailSkeleton`。
5. **Q5（后台回源与草稿保护）**：自动 SWR（3s 去重节流）+ `online` / `visibilitychange` 回刷，绝不覆盖编辑中的草稿。
6. **Q6（分层页面状态持久化）**：跨重启持久化工作台上下文/视图偏好与未提交草稿；会话内持久化搜索词、JQL 展开态、滚动位置与编辑器模式。
7. **Q7（新建任务草稿恢复）**：非空草稿静默恢复并展示「已恢复未提交草稿 · 清空重写」。
8. **Q8（离线新建与冲突抽屉）**：临时 ID `local-<uuid>` 立即入列可继续编辑与评论，联网自动替换真实 Key 与路由；顶部状态条点击展开 Slideover 同步队列抽屉处理重试与 `409` 并排对比。
9. **Q9（SW 预缓存）**：构建期生成 `precache-manifest.json` 预缓存核心 `/_nuxt/*` 与图标，严守绝不缓存 `/api/*`。
10. **Q10（执行节奏）**：先落盘双写建档审阅，确认后再按依赖图开工。

## 垂直切片任务与依赖

| 序号 | Ticket | 线上 Key | Blocked by | 状态 |
| :--- | :--- | :--- | :--- | :--- |
| 01 | [重构任务详情响应式骨架屏并支持列表缓存秒开过渡](./issues/01-task-detail-skeleton-and-instant-preview.md) | `ATLAS-27` | None | `done` |
| 02 | [建立 userId+workspaceId 隔离的 IndexedDB 本地缓存层与 SWR 切页秒开](./issues/02-local-indexeddb-cache-and-swr.md) | `ATLAS-28` | `workspace-id-only-and-user-default` / 03 (`ATLAS-25`) | `done` |
| 03 | [实现分层页面状态与未提交草稿持久化（防切页/杀后台丢失与 SWR 冲刷）](./issues/03-page-state-and-draft-persistence.md) | `ATLAS-29` | 02 (`ATLAS-28`) | `done` |
| 04 | [后端增补 Idempotency-Key 防重与标题/正文 ExpectedUpdatedAt 409 冲突检测契约](./issues/04-backend-idempotency-and-conflict-contract.md) | `ATLAS-30` | None | `done` |
| 05 | [实现离线写入队列（Outbox）、乐观更新、上线自动同步与冲突解决抽屉](./issues/05-offline-mutation-outbox-sync-and-conflict-drawer.md) | `ATLAS-31` | 02 (`ATLAS-28`), 03 (`ATLAS-29`), 04 (`ATLAS-30`) | `done` |
| 06 | [增强 Service Worker 构建期静态分包预缓存与离线导航韧性](./issues/06-service-worker-precache-and-offline-shell.md) | `ATLAS-32` | 02 (`ATLAS-28`) | `done` |
