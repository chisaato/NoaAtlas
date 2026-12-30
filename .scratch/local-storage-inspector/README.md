# local-storage-inspector

NoaAtlas 本地缓存与同步检查中心（`/storage/*`）：通过左下角头像菜单进入的独立二级侧栏空间，提供差异选择同步、安全分级清理、跨工作区提醒、原始存储检视与脱敏快照导入导出。

- 完整规格：[spec.md](./spec.md)
- 线上父任务：`ATLAS-97`（本地缓存与同步检查中心（`/storage`））

## 已拍板关键决策（GrillMe Q1–Q9）

1. **入口与布局**：头像下拉菜单直达，**不进主工作台左侧栏**；采用独立二级侧栏壳 `LocalStorageShell.vue`（复用 `ScopedSettingsLayout.vue`），保留 `SyncQueueDrawer.vue` 应急并互通。
2. **3 页物理隔离**：日常维护组包含 `/storage`（同步与草稿）和 `/storage/cache`（缓存与清理）；高级 / 开发者组包含 `/storage/inspector`（开发者检视、快照导入导出、危险区彻底重置）。
3. **两步式差异同步（零后端改动）**：仅对 Outbox 与含 dirty 字段的详情草稿并发限流（<= 4）拉取远端最新版对比，由用户逐项选择覆盖/保留/跳过后执行（草稿默认 `keep`，冲突项强制显式拍板）。
4. **安全与隐私硬边界**：默认清理仅清除只读缓存；认证凭据（`noa_atlas_refresh_token` 等）在检视、复制、导出、导入与危险清空全链路中硬屏蔽/保留。
5. **跨工作区防遗漏**：明细聚焦当前工作区，同时扫描当前账号全部工作区的 `outbox`、`drafts` 与只读缓存并给出提醒或汇总清理。

## Tickets 与线上映射

| 编号 | Ticket 文件 | 线上 Key | 前置阻塞 | 状态 |
| --- | --- | --- | --- | --- |
| Epic | [spec.md](./spec.md) | `ATLAS-97` | - | 进行中（待部署验收） |
| 01 | [01-storage-inventory-shell-and-entry.md](./issues/01-storage-inventory-shell-and-entry.md) | `ATLAS-98` | - | 已关闭 |
| 02 | [02-sync-diff-and-selective-apply.md](./issues/02-sync-diff-and-selective-apply.md) | `ATLAS-99` | `ATLAS-98` | 进行中（待部署验收） |
| 03 | [03-cache-management-and-safe-cleanup.md](./issues/03-cache-management-and-safe-cleanup.md) | `ATLAS-100` | `ATLAS-98` | 进行中（待部署验收） |
| 04 | [04-developer-inspector-and-snapshot-io.md](./issues/04-developer-inspector-and-snapshot-io.md) | `ATLAS-101` | `ATLAS-98` | 进行中（待部署验收） |

## 依赖拓扑

```text
ATLAS-97 (Epic)
├── ATLAS-98 (01: 盘点底座、/storage 独立侧栏壳与入口)
├── ATLAS-99 (02: 同步与草稿 + 两步差异同步)     [blocked_by: ATLAS-98]
├── ATLAS-100 (03: 缓存管理与安全分级清理)       [blocked_by: ATLAS-98]
└── ATLAS-101 (04: 开发者检视 + 脱敏快照导入导出) [blocked_by: ATLAS-98]
```
