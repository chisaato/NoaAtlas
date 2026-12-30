---
status: ready-for-agent
labels:
  - ready-for-agent
  - enhancement
atlas_key: ATLAS-99
blocked_by:
  - ATLAS-98
---

# 02：同步与草稿页（`/storage`）与两步式差异对比选择同步

## 目标

交付 `/storage` 默认落地页，集中呈现当前工作区网络/配额/跨工作区未同步提醒、Outbox 队列、本地未提交草稿与 Share Target 暂存，并实现零后端改动的两步式「检查差异（只读）→ 逐项选覆盖/保留/跳过 → 应用所选并同步」。

## 参考规格

- [../spec.md](../spec.md) §3、§4、§5、§6

## 前置依赖

- Ticket 01（`01-storage-inventory-shell-and-entry.md`）

## 范围与改动点

1. **纯差异引擎**（`frontend/app/utils/syncDiffEngine.ts`）：
   - 并发限流工具（上限 4），输入当前工作区的 `outbox` 条目、详情草稿（仅含 `dirtyFields` 非空项）、新建任务草稿及可注入的远端读取函数 `fetchTask(taskId)`。
   - 跳过对 `local-*` 临时 ID 的远端请求；不对只读缓存（如 `taskDetails` 200 条）发请求。
   - 输出统一 `SyncDiffItem[]`，支持 7 类状态：`safe_push`、`conflict`、`remote_missing`、`already_synced`、`depends_on_local`、`local_draft_only`、`fetch_error`。
   - 为更新项与详情草稿生成字段级对比列表（标题、正文、状态、优先级、评论/子任务摘要）。
   - 计算默认安全策略：安全 Outbox 项默认 `push`；冲突项默认 `unresolved`（强制用户拍板）；远端缺失或已一致默认 `use_server`/`discard`；详情草稿默认 `keep`（绝不擅自提交）。
2. **差异与选择性执行 Composable**（`frontend/app/composables/useLocalStorageSyncDiff.ts`）：
   - `runDiffCheck()`：只读拉取远端并生成差异项与用户策略表；若无 Outbox 且无草稿，返回短路径状态 `no_pending_changes`。
   - `setDecision(id, decision)` 与批量快捷操作（如「安全项全部推送」「全部暂留」）。
   - `applySelectedSync()`：按确定性顺序执行（Outbox FIFO → 详情草稿 → 新建草稿丢弃 → `ws.refreshMetadata({ force: true })` 与视图刷新），返回成功/采用云端/丢弃/跳过/失败汇总。
   - 复用现有 `useOfflineSync` 能力（重写临时 ID、乐观缓存回写、剥离 `expectedUpdatedAt` 覆盖云端）。
3. **差异对比卡片**（`frontend/app/components/SyncDiffEntryCard.vue`）：
   - 展示条目类型、状态徽章、任务标题/Key、字段级并排对比（本地修改 vs 云端最新）与策略单选控件。
   - 移动端自动纵向堆叠，桌面端双栏并排；文本保持清晰可读与折行保护。
4. **同步与草稿页**（`frontend/app/pages/storage/index.vue`）：
   - 使用 `LocalStorageShell` 渲染，保持页面聚焦、**不放置原始 JSON 与危险重置区**。
   - 顶部紧凑状态条：在线/离线、存储占用/配额、持久化保护状态、当前工作区名，主操作按钮「检查差异」（离线时禁用并说明原因）与短路径「刷新云端缓存」。
   - 跨工作区提醒横幅：当其他工作区存在未同步队列或草稿时列出工作区名与条数，提示用户切换核对。
   - 未同步与草稿清单：Outbox 条目、任务详情草稿（跳转编辑 / 单条丢弃）、新建任务草稿（跳转 `/tasks/new` / 丢弃）、Share Target 暂存文件（条数与清理）。
   - 差异审查与执行区：触发「检查差异」后渲染 `SyncDiffEntryCard` 列表与底部「应用所选并同步」执行条；若有未拍板的冲突项，明确提示并阻断误提交该项。
5. **单元测试**（`frontend/tests/sync-diff-engine.test.ts`）：
   - 验证并发限流 <= 4、7 类状态判断、404/403 归为 `remote_missing`、同内容归为 `already_synced`、`local-*` 零远端请求、默认策略安全性（草稿默认 `keep`、冲突项不默认覆盖）。

## 验收标准

- 本地无 Outbox 与草稿时点击检查走短路径反馈，并可直接刷新云端缓存。
- 存在 Outbox 冲突或详情草稿时，可并排看到差异，默认不会擅自提交草稿或覆盖冲突。
- 选择「推送覆盖 / 采用云端 / 丢弃 / 跳过」后按依赖序正确执行并给出汇总。
- 其他工作区存在未同步项或草稿时页面顶部可见提醒。
- 单测、护栏与 `typecheck` 全部通过。
