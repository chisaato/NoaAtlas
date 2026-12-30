---
status: ready-for-agent
labels:
  - ready-for-agent
  - enhancement
atlas_key: ATLAS-101
blocked_by:
  - ATLAS-98
---

# 04：开发者原始检视、脱敏快照导入导出与危险区重置（`/storage/inspector`）

## 目标

交付与日常页彻底分离的 `/storage/inspector` 开发者页面，提供按存储桶浏览原始 JSON（硬屏蔽认证凭据）、脱敏 `schemaVersion: 1` 快照导出与预检合并导入，以及底部独立危险区「彻底清空本地数据」（跨工作区影响确认，仍保留登录凭据）。

## 参考规格

- [../spec.md](../spec.md) §2、§3、§4、§6、§7

## 前置依赖

- Ticket 01（`01-storage-inventory-shell-and-entry.md`）

## 范围与改动点

1. **脱敏快照纯工具**（`frontend/app/utils/storageSnapshot.ts`）：
   - 定义 `AtlasStorageSnapshotV1` 与 `SNAPSHOT_SCHEMA_VERSION = 1`。
   - `buildStorageSnapshot(opts)`：
     - 支持 `scope: 'current_workspace' | 'all_workspaces'` 与 `includedSections`（默认 `['outbox', 'drafts', 'pageStates']`，可选 `'readonlyCache'`）。
     - 导出前强制经过 `isProtectedAuthKey` 过滤，严禁写入任何认证凭据。
   - `inspectStorageSnapshot(rawJson, currentNamespace)`：
     - 校验 JSON 语法、结构与 `schemaVersion === 1`。
     - 防御性剥离任何携带认证特征键的条目并记录 `strippedProtectedKeysCount`。
     - 计算是否来源账号/工作区不匹配及各分类待导入条数。
   - `applyStorageSnapshotImport(parsed, opts)`：
     - 支持 `mode: 'merge_skip' | 'merge_overwrite'`（默认 `merge_skip`）。
     - 支持 `remapToCurrentNamespace`（来源工作区/账号不同时将 IndexedDB 记录的 `userId`/`workspaceId`/`key` 前缀及业务 `localStorage` 键重映射到当前命名空间）。
     - 支持 `includeReadonlyCache`（默认关闭）。
     - 同样硬拒任何认证键写入，绝不覆盖登录态。
2. **开发者检视页**（`frontend/app/pages/storage/inspector.vue`）：
   - 使用 `LocalStorageShell` 渲染（侧栏位于「高级 / 开发者」分组）。
   - **原始存储浏览器**：
     - 分类切换（IndexedDB 8 个 store、`localStorage`、`sessionStorage`、SW Cache Storage）+ 关键词搜索。
     - 列表展示 key、所属工作区标记、估算体积与更新时间；受保护认证键只显示 `[已屏蔽：认证凭据]` 提示，不提供预览与复制。
     - 选中普通条目后在只读代码面板展示格式化 JSON，提供「复制 JSON」与「删除此条」（删除 `outbox`/`drafts` 单条前需确认）。
   - **快照导出与导入卡片**：
     - 导出：选择范围（当前工作区 / 全部工作区）与内容勾选（默认未同步队列 + 草稿 + 界面状态，可选只读缓存），点击下载 `noa-atlas-storage-snapshot-<timestamp>.json`，显式注明已自动排除认证凭据。
     - 导入：选择 `.json` 文件后先展示**预检摘要**（版本、时间、来源匹配警示、各分类条数、已剥离危险键数），提供「重映射到当前工作区」「冲突策略（跳过/覆盖）」「同时导入只读缓存」开关，确认后执行并提示「前往同步与草稿页检查差异」。
   - **底部危险区**：
     - 「彻底清空本地数据」按钮（视觉明确警示），弹出二次确认框；若当前或任何其他工作区存在 `outbox` 或 `drafts`，弹窗逐项列出受影响条数（明确说明保留登录凭据），用户确认后调用 `wipeAllLocalDataPreservingAuth()` 并刷新盘点。
3. **单元测试**（`frontend/tests/storage-snapshot.test.ts`）：
   - 验证导出快照绝不包含 `noa_atlas_refresh_token`、`noa_atlas_refresh_expires_at` 及匹配 `/token|secret|password|auth/i` 的键。
   - 验证导入遇到非法 JSON、错误 `schemaVersion` 时返回明确错误。
   - 验证导入被人工注入认证键的快照时会剥离且记录计数。
   - 验证 `merge_skip` vs `merge_overwrite` 与 `remapToCurrentNamespace` 行为正确。

## 验收标准

- 开发者原始检视完全独立于 `/storage` 与 `/storage/cache`。
- 所有认证凭据在浏览、复制、导出、导入与危险清空全链路中严格受保护。
- 导出快照可被同一或另一工作区安全预检导入并重映射，默认不覆盖已有项。
- 危险区彻底清空前会准确列出跨工作区未同步项/草稿条数，完成后登录态仍有效。
- 单测、护栏与 `typecheck` 全部通过。
