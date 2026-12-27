---
status: done
labels:
  - ready-for-agent
  - enhancement
atlas_key: "ATLAS-28"
blocked_by:
  - "ATLAS-25"
---

# 建立 userId+workspaceId 隔离的 IndexedDB 本地缓存层与 SWR 切页秒开

## 目标

基于纯 UUIDv7 `workspaceId` 建立客户端持久化缓存层（IndexedDB + 内存热层），实现工作台/详情/设置页切页秒开与后台 SWR 静默回源，并在登出或切号时彻底清理缓存。详细规格见 [spec.md](../spec.md)。

## 改动范围

1. **轻量 IndexedDB 存储层**
   - 新增 `frontend/app/utils/offlineDb.ts`（零外部重依赖，支持版本化 Schema 升级与测试环境内存适配器）。
   - Stores：`metadata`、`taskEntities`、`taskDetails`、`taskQueries`、`starMaps`、`pageStates`、`drafts`、`outbox`。
   - 所有记录严格按 `userId + workspaceId`（纯 UUIDv7）命名空间隔离。
   - `taskDetails` 实施 LRU 清理策略（上限 200 条或 14 天过期）。
2. **SWR 缓存 composable**
   - 新增 `frontend/app/composables/useAtlasCache.ts`，提供元数据、任务列表/星图、任务详情与实体快照的同步内存读取、异步 IndexedDB 水合与后台回源节流（3 秒内同键去重）。
   - 列表查询返回时自动将 `TaskItem` upsert 至 `taskEntities`，直接衔接切片 01 的详情秒开预览。
   - 监听 `online` 与 `visibilitychange` 自动触发活跃视图静默回刷。
3. **接入核心页面与安全清理**
   - `useAtlasWorkspace.ts`：优先从内存/IndexedDB 恢复元数据，后台静默 `refreshMetadata()`，消除切页重拉 8 接口闪烁。
   - `pages/index.vue` 与 `pages/tasks/[id].vue`：优先读缓存渲染再后台 SWR 更新，网络暂态失败时保留已缓存内容不白屏。
   - 在 `authClient.ts` / `useAtlasApi.ts` 的 `logout`、`logoutAll`、401 清空会话以及切换 `userId` 时全量清空本地缓存。
4. **测试**
   - 新增 Vitest 单元测试覆盖命名空间隔离、LRU 裁剪、3 秒回源节流、实体 upsert 与登出清理。

## 验收标准

- 从 `/` 切入 `/tasks/[id]` 再返回 `/` 可立即显示缓存内容，无空白与整屏闪烁。
- 不同用户或不同工作区缓存完全隔离，登出后 IndexedDB 业务数据被彻底清空。
- 断网冷打开已访问过的工作台与任务详情仍可正常浏览缓存内容。
