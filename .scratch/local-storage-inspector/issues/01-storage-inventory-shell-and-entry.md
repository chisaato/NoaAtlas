---
status: ready-for-agent
labels:
  - ready-for-agent
  - enhancement
atlas_key: ATLAS-98
blocked_by: []
---

# 01：本地存储盘点底座、`/storage` 独立侧栏壳与头像菜单入口

## 目标

建立纯前端本地存储盘点与安全分类底座，搭建独立于「账号与安全」的 `/storage/*` 二级侧栏壳，并在左下角头像下拉菜单与 `SyncQueueDrawer` 中打通入口，同时确保离线状态下打开该空间不会出现错误 toast。

## 参考规格

- [../spec.md](../spec.md) §2、§3、§4、§6

## 范围与改动点

1. **路由常量**（`frontend/app/utils/settingsNav.ts`）：
   - 新增 `STORAGE_PATH = '/storage'`、`STORAGE_CACHE_PATH = '/storage/cache'`、`STORAGE_INSPECTOR_PATH = '/storage/inspector'`。
2. **纯盘点与分类工具**（`frontend/app/utils/localStorageInspector.ts`）：
   - 常量与判定：定义 `PROTECTED_AUTH_KEY_PATTERNS`（硬匹配 `noa_atlas_refresh_token`、`noa_atlas_refresh_expires_at` 及 `/token|secret|password|auth/i`），暴露 `isProtectedAuthKey(key)`、`isNoaStorageKey(key)`、`classifyStorageKey(key)`、`estimateByteSize(value)`、`formatBytes(bytes)`。
   - 盘点函数 `collectStorageInventory(opts)`：
     - 读取 `navigator.storage?.estimate()` 与 `navigator.storage?.persisted()`（不支持时优雅降级）。
     - 盘点 IndexedDB `noa-atlas-offline` 全部 8 个 store，按 `(userId, workspaceId)` 划分「当前工作区」与「其他工作区」，产出各 store 条数、估算字节数、最新更新时间以及明细条目。
     - 盘点 `localStorage` 与 `sessionStorage` 中属于 NoaAtlas 的键；受保护认证键**绝不返回明文**，仅标记脱敏占位或排除计数。
     - 盘点 SW Cache Storage（`noa-atlas-shell-*`、`noa-atlas-sw-meta`、`noa-atlas-share-target-v1`）缓存名与条目数（无 Cache API 时降级）。
   - 跨工作区摘要：统计当前账号在**其他工作区**的 `outbox`、`drafts` 与只读缓存条数。
3. **Composable**（`frontend/app/composables/useLocalStorageInspector.ts`）：
   - 维护响应式 `inventory`、`loading`、`error`、`refreshInventory()`。
   - 提供安全清理操作：`clearReadonlyCache(opts)`（默认保护 `outbox`/`drafts`/认证/主题，可选清 `pageStates`）、`clearStoreEntries(store, scope)`、`deleteSingleEntry(...)`、`clearPwaShellCacheAndReload()`、`wipeAllLocalDataPreservingAuth()`（同步清内存缓存、IndexedDB、NoaAtlas 业务持久化键、Share Target 与 SW Shell 缓存，**严禁删除认证键**）。
4. **独立侧栏壳**（`frontend/app/components/LocalStorageShell.vue`）：
   - 复用 `ScopedSettingsLayout.vue`（`storage-key="noa-atlas-local-storage-v1"`，`back-to="/"`，`back-label="返回工作台"`）。
   - 分组：
     - `日常维护`：`同步与草稿`（`/storage`，`exact: true`，有 `totalAttentionCount` 时展示 badge）、`缓存与清理`（`/storage/cache`）。
     - `高级 / 开发者`：`开发者检视`（`/storage/inspector`）。
5. **入口联动**：
   - `frontend/app/components/WorkspaceSidebar.vue`：`accountMenuItems` 在「账号与安全」下方增加「本地缓存与同步」（`i-lucide-database`，`to: STORAGE_PATH`，待处理计数 > 0 时带提示文案/badge）；主工作台左侧栏**不做任何新增**。
   - `frontend/app/components/SyncQueueDrawer.vue`：头部增加「打开完整缓存与同步中心」按钮跳转 `/storage` 并关闭抽屉。
6. **离线元数据防误报**（`frontend/app/components/ScopedSettingsLayout.vue`）：
   - `ensureMetadata()` 先尝试 `await ws.hydrateCachedMetadata()`；若已离线或缓存命中后刷新因断网失败，不弹误导性错误 toast。
7. **单元测试**（`frontend/tests/local-storage-inspector.test.ts`）：
   - 覆盖 `isProtectedAuthKey`、认证键硬脱敏、字节估算、跨工作区统计汇总、安全清理保护边界（验证 `outbox`、`drafts`、`noa_atlas_refresh_token` 在清理后完好无损）。

## 验收标准

- 主工作台左侧栏无新增项；左下角头像菜单可直达 `/storage`。
- `/storage/*` 具备独立二级侧栏壳，桌面端可折叠、移动端为抽屉，左上角可返回工作台。
- `SyncQueueDrawer` 可一键跳转 `/storage`。
- 离线环境下访问 `ScopedSettingsLayout` 子页且有缓存元数据时不弹错误 toast。
- 单测、护栏与 `typecheck` 全部通过。
