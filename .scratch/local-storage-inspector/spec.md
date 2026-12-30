# 本地缓存与同步检查中心（`/storage`）规格说明

> 状态：已拍板（待实施）
> 目标：为用户与开发者提供低频、独立、离线可用的本地缓存检查、差异选择同步、安全分级清理、原始存储检视与脱敏快照导入导出能力。

## 1. 背景与目标

`ATLAS-96` 加强了移动端 PWA 的数据与草稿持久化，客户端现已持有：
- IndexedDB（`noa-atlas-offline`，v1，共 8 个 object store：`metadata`、`taskEntities`、`taskDetails`、`taskQueries`、`starMaps`、`pageStates`、`drafts`、`outbox`）
- `localStorage` / `sessionStorage` 中的工作区上下文、持久化筛选/滚动/路由、草稿回退与主题/预览偏好
- Service Worker Cache Storage（`noa-atlas-shell-*`、`noa-atlas-sw-meta`、`noa-atlas-share-target-v1`）

此前缺少用户主动查看「本地存了什么、哪些尚未同步、如何安全清理或强制核对同步」的入口，也缺少跨设备迁移未提交内容或排查移动端异常时的脱敏导出/导入工具。

### 本次目标
1. 从左下角头像下拉菜单进入独立的 `/storage/*` 二级侧栏空间（绝不进入主工作台左侧栏）。
2. 将日常「同步与草稿」、日常「缓存与清理」与高级「开发者检视」物理拆分为 3 个独立子页，避免单页纵向堆砌。
3. 提供两步式「检查差异 → 逐项选覆盖/保留/跳过 → 执行同步」（零后端改动）。
4. 提供安全分级的清理能力：默认清理严格保护认证凭据、未同步队列与未提交草稿；彻底重置隔离于开发者页底部危险区。
5. 提供跨工作区未同步项与草稿提醒，防止切换工作区后遗漏本地改动。
6. 提供脱敏原始存储浏览器与 `schemaVersion: 1` 快照导入导出，硬隔离认证凭据。

### 非目标
- 不新增任何后端 API 或数据库表；差异对比与选择性同步全部基于现有 `GET /api/tasks/{id}`、写入接口与 Outbox 完成。
- 不替换现有底部离线悬浮条与应急 `SyncQueueDrawer`；保留其轻量入口并增加跳转到 `/storage` 的直达链接。
- 不把开发者原始 JSON 检视与日常同步/清理混在同一个页面中。
- 不在本地检视、导出、导入或任何清理路径中读取明文暴露或误删认证凭据。

## 2. 已拍板决策清单（GrillMe Q1–Q9）

| 编号 | 决策主题 | 结论 |
| --- | --- | --- |
| Q1 | 入口与载体形态 | 独立页面 `/storage/*`（不进主工作台左侧栏），左下角头像菜单直达；保留 `SyncQueueDrawer` 应急并互通。 |
| Q2 | 检查粒度 | 概览 + 未同步队列/草稿可操作列表 + 只读缓存可展开抽查；原始 JSON 与导入导出单独拆分至开发者页。 |
| Q3 | 强制同步语义 | 升级为两步式差异选择同步：先只读拉取云端最新版计算差异，再由用户逐项选择覆盖/保留/跳过后执行。 |
| Q4 | 清理安全分级 | 默认突出「清除只读缓存」（保留登录态、Outbox、草稿、Share Target、主题）；支持分桶单清与 PWA 静态缓存重置；彻底清空隔离于危险区并二次确认。 |
| Q5 | 多工作区范围 | 明细聚焦当前工作区，同时扫描当前账号全部工作区的 `outbox`、`drafts` 与只读缓存并给出提醒/汇总清理。 |
| Q6 | 路由归属 | 采用独立 `/storage/*` 路由（与 `/settings/account/*`、`/admin/*` 对称），复用 `ScopedSettingsLayout.vue`。 |
| Q7 | 差异对比范围 | 仅针对当前工作区的 `outbox` 与含 dirty 字段的详情草稿并发限流（<= 4）拉取远端对比；新建草稿标记仅本地；无改动时走短路径刷新。 |
| Q8 | 导入导出边界 | 脱敏 JSON 快照（`schemaVersion: 1`），默认包含 `outbox` + `drafts` + `pageStates`，可选只读缓存；默认安全合并导入并支持命名空间重映射；严禁触碰认证凭据。 |
| Q9 | 页面拆分 | 独立 `LocalStorageShell.vue` 二级侧栏壳，分为日常维护组（`/storage`、`/storage/cache`）与高级 / 开发者组（`/storage/inspector`）。 |

## 3. 信息架构与导航设计

### 入口与互通
- `frontend/app/components/WorkspaceSidebar.vue`（`accountMenuItems`）：在「账号与安全」下方新增「本地缓存与同步」，图标 `i-lucide-database`，存在 `outbox` 待同步/失败/冲突时显示计数提示。
- `frontend/app/components/SyncQueueDrawer.vue`：头部增加「打开完整缓存与同步中心」直链至 `/storage`（点击时同步关闭抽屉）。
- 主工作台左侧栏保持干净，不添加任何本地存储导航项。

### 二级侧栏壳：`LocalStorageShell.vue`
复用 `ScopedSettingsLayout.vue`（`storage-key="noa-atlas-local-storage-v1"`，左上角固定 `← 返回工作台`，桌面端可折叠，移动端自动抽屉）：
- 分组一：**日常维护**
  - `同步与草稿` → `/storage`（默认落地页，`exact: true`，存在待处理项时展示 badge）
  - `缓存与清理` → `/storage/cache`
- 分组二：**高级 / 开发者**
  - `开发者检视` → `/storage/inspector`

### 离线可用保障
- `frontend/public/sw.js` 通过 `precache-manifest.json` 自动预缓存 `/storage/*` 路由分包，离线状态下可直达。
- `ScopedSettingsLayout.vue` 的 `ensureMetadata()` 调整为先调用 `ws.hydrateCachedMetadata()`，离线且缓存命中时不弹错误 toast。

## 4. 模块拆分蓝图（遵守单文件 <= 800 行护栏）

| 层级 | 文件路径 | 职责 |
| --- | --- | --- |
| 纯工具 | `frontend/app/utils/localStorageInspector.ts` | 盘点 IndexedDB 8 store、`localStorage`/`sessionStorage`（白名单 + 认证键硬脱敏）、SW Cache、`storage.estimate()`/`persisted()` 与跨工作区汇总；提供字节估算与安全分类判定。 |
| 状态层 | `frontend/app/composables/useLocalStorageInspector.ts` | 封装盘点刷新、跨工作区摘要、安全清除只读缓存、分桶清理、单条删除、PWA 静态缓存清理与危险区彻底清空。 |
| 布局壳 | `frontend/app/components/LocalStorageShell.vue` | 独立二级侧栏壳与待同步计数 badge。 |
| 路由常量 | `frontend/app/utils/settingsNav.ts` | 增加 `STORAGE_PATH`、`STORAGE_CACHE_PATH`、`STORAGE_INSPECTOR_PATH`。 |
| 纯工具 | `frontend/app/utils/syncDiffEngine.ts` | 并发限流（上限 4）调用拉取器计算 Outbox + 详情草稿与远端的字段级差异，产出 7 类状态与默认安全策略。 |
| 状态层 | `frontend/app/composables/useLocalStorageSyncDiff.ts` | 串联「检查差异（只读）」与「应用所选并同步」两步执行器（依赖顺序执行 + 结果汇总 + 强刷元数据/缓存）。 |
| UI 组件 | `frontend/app/components/SyncDiffEntryCard.vue` | 单个差异条目的状态徽章、字段级并排对比与三态策略选择器。 |
| 页面 | `frontend/app/pages/storage/index.vue` | `/storage`：顶部状态条、跨工作区提醒、未同步队列与草稿清单、两步式差异同步、Share Target 暂存。 |
| 页面 | `frontend/app/pages/storage/cache.vue` | `/storage/cache`：只读缓存概览、一键清除只读缓存、分桶单清（含 PWA 静态缓存重置）、`taskDetails` 展开检索/跳转/单删、跨工作区只读缓存汇总。 |
| 纯工具 | `frontend/app/utils/storageSnapshot.ts` | `schemaVersion: 1` 脱敏快照构建、校验、认证键剥离、命名空间重映射与安全合并/覆盖导入。 |
| 页面 | `frontend/app/pages/storage/inspector.vue` | `/storage/inspector`：原始存储分类浏览器（搜索/只读 JSON/复制/单条清理）、快照导出/预检导入、底部危险区「彻底清空本地数据」。 |

## 5. 差异选择同步（Diff-then-Sync）详述

### 检查范围与并发控制
- 点击「检查差异（只读）」时，仅扫描当前工作区的：
  1. `outbox` 中的全部条目（`createTask`、`updateTask`、`addComment`、`addSubtask`）
  2. `drafts` 中含 `dirtyFields` 的任务详情草稿
  3. `drafts` 中的新建任务草稿（不发远端请求，直接标为 `local_draft_only`）
- 对 `local-*` 临时 ID 或依赖未同步临时任务的条目不发远端请求，分别标为 `safe_push` / `depends_on_local`。
- 对其余涉及已有任务 ID 的条目，去重后以并发上限 **4** 调用现有 `GET /api/tasks/{id}` 拉取云端最新版。
- 若当前工作区既无 Outbox 也无未提交草稿，短路径提示「当前无未同步改动」，直接提供一键「刷新云端缓存」。

### 7 类差异状态与默认策略
| 状态 | 含义 | Outbox 更新默认策略 | 详情草稿默认策略 |
| --- | --- | --- | --- |
| `safe_push` | 无冲突，可安全推送 | 推送覆盖云端 | 暂留草稿 |
| `conflict` | 云端已变更，存在标题/正文/字段冲突 | 强制未决（需用户显式拍板） | 暂留草稿 |
| `remote_missing` | 云端返回 404/403 | 建议放弃本地 | 建议丢弃草稿 |
| `already_synced` | 与云端字段一致 | 建议放弃本地 | 建议丢弃草稿 |
| `depends_on_local` | 依赖尚未同步的前序 `local-*` 创建任务 | 跳过（待前序同步） | — |
| `local_draft_only` | 仅本地新建草稿（无对应远端任务） | — | 暂留草稿 |
| `fetch_error` | 拉取远端失败（网络/鉴权/5xx） | 跳过 | 暂留草稿 |

可选策略：
- Outbox 更新：`push`（推送覆盖云端）/ `use_server`（放弃本地、采用云端）/ `skip`（跳过）
- Outbox 新建/评论/子任务：`push`（推送到云端）/ `discard`（丢弃本地）/ `skip`（跳过）
- 详情草稿：`keep`（暂留草稿，默认，绝不擅自提交）/ `push`（直接提交覆盖云端）/ `discard`（丢弃草稿、采用云端）
- 新建任务草稿：`keep`（暂留草稿，附「前往新建页编辑」直链）/ `discard`（丢弃）

### 应用执行顺序
点击「应用所选并同步」后按以下确定性顺序执行：
1. Outbox 项按 FIFO 处理（`createTask` → `updateTask` / `addComment` / `addSubtask`，跳过未解除依赖项）；选 `push` 的冲突更新会剥离 `expectedUpdatedAt` 后覆盖云端；选 `use_server` / `discard` 则移除队列项并在存在云端快照时回写本地缓存。
2. 详情草稿按用户选择执行：选 `push` 提交修改并清草稿；选 `discard` 清草稿并回写云端缓存；选 `keep` 原样保留。
3. 新建任务草稿若选 `discard` 则清除。
4. 在线状态下调用 `ws.refreshMetadata({ force: true })` 并触发当前活动视图刷新，最后汇总「已推送 / 已采用云端 / 已丢弃 / 已跳过 / 失败」计数并重新盘点存储统计。

## 6. 安全与隐私硬边界

以下规则必须在纯工具层（`localStorageInspector.ts` 与 `storageSnapshot.ts`）强制执行，不能只靠 UI 隐藏：
1. **认证键硬屏蔽/脱敏**：`noa_atlas_refresh_token`、`noa_atlas_refresh_expires_at` 以及任何匹配 `/token|secret|password|auth/i` 的键（如 `noa-atlas-auth-*` 等）：
   - 原始检视页不展示明文（仅显示 `[已屏蔽：认证凭据]` 或从浏览器列表中过滤并单独注明受保护）；
   - 导出快照时绝不包含；
   - 导入快照时防御性剥离；
   - 所有清理动作（包括危险区「彻底清空本地数据」）绝不删除认证凭据，确保用户不会意外掉线。
2. **保护边界**：
   - 「清除只读缓存」只清 `metadata`、`taskEntities`、`taskDetails`、`taskQueries`、`starMaps` 及内存缓存（可勾选附带清理界面临时状态 `pageStates` / 滚动 / 筛选），严格保留 `outbox`、`drafts`、`noa-atlas-share-target-v1`、`nuxt-color-mode`、`noa_atlas_theme_accent` 等偏好与认证凭据。
   - 「清除 PWA 静态缓存并刷新」仅删除 `noa-atlas-shell-*` 与 `noa-atlas-sw-meta` 后触发刷新，不动 IndexedDB 与 `localStorage`。
   - 「彻底清空本地数据」位于 `/storage/inspector` 底部危险区，清理范围含 `outbox`、`drafts`、只读缓存、`pageStates`、Share Target 与 PWA 静态缓存（仍保留登录凭据），存在跨工作区未同步项或草稿时必须弹窗逐项列出影响条数并二次确认。

## 7. 快照格式（`schemaVersion: 1`）

```ts
export interface AtlasStorageSnapshotV1 {
  schemaVersion: 1
  exportedAt: string
  sourceUserId: string | null
  sourceWorkspaceId: string | null
  scope: 'current_workspace' | 'all_workspaces'
  includedSections: Array<'outbox' | 'drafts' | 'pageStates' | 'readonlyCache'>
  records: {
    indexedDb: Partial<Record<OfflineStoreName, OfflineRecord[]>>
    localStorage: Record<string, string>
    sessionStorage: Record<string, string>
  }
}
```

导入流程：
1. 解析并校验 JSON 与 `schemaVersion === 1`，强制剥离任何认证键。
2. 展示预检摘要：导出时间、来源账号/工作区是否与当前匹配、各分类条数。
3. 若来源账号或工作区不匹配，给出警示并默认提供「重映射到当前账号/工作区」开关。
4. 默认**安全合并模式**（冲突 key 默认跳过，可勾选覆盖）；可选勾选是否同时导入只读缓存。
5. 导入完成后提示「前往同步与草稿页检查差异」。

## 8. 测试与验收标准

- **单元测试（Vitest）**：
  - `local-storage-inspector.test.ts`：字节估算、认证键硬脱敏、跨工作区 `outbox`/`drafts`/只读缓存统计、安全清理不损及草稿/Outbox/认证凭据。
  - `sync-diff-engine.test.ts`：并发上限 4、7 类状态分类（含 404/403、字段一致、冲突、依赖 `local-*`、新建草稿、网络失败）、字段 diff、默认安全策略、依赖序执行。
  - `storage-snapshot.test.ts`：导出排除认证键、导入剥离污染键、Schema 版本校验、合并跳过/覆盖语义、命名空间重映射。
- **工程护栏与构建校验**：
  - `just guardrails`（所有新增/修改源码单文件 <= 800 行）。
  - `cd frontend && bun run api:check && bun run test && bun run typecheck && bun run build`。
- **真机 / 手工验收清单**：
  - 头像菜单进入 `/storage`，主工作台左侧栏无新增项。
  - 离线状态下打开 `/storage`、`/storage/cache`、`/storage/inspector` 均可渲染且不报误导性错误。
  - 制造 Outbox 冲突与详情草稿后，「检查差异」能并排展示差异并按所选策略执行。
  - 执行「清除只读缓存」后草稿与 Outbox 完整保留。
  - 导出快照中搜索 `refresh_token` 为 0 命中；导入后可安全合并并跳转检查差异。
