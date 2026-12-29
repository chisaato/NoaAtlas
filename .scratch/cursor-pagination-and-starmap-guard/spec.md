# Keyset 游标分页与星图/看板防爆（Spec）

> 状态：`done`
> 线上任务：`ATLAS-42`（Epic）→ `ATLAS-44`、`ATLAS-45` → `ATLAS-46` → `ATLAS-47`

## 1. 背景与问题
1. 当前 `GET /api/tasks`（含 JQL 查询）全量返回 `IReadOnlyList<TaskListItemResponse>`，无分页、无上限，任务上量后数据库扫描、网络传输与前端 IndexedDB 缓存都会膨胀。
2. `TaskDetailResponse` 动态流硬编码 `.OrderByDescending(a => a.CreatedAt).Take(50)`，超过 50 条后无法查看更早记录。
3. 看板视图若把全部历史 `Closed` 任务一次拉满，归档列会被数千条历史记录撑爆。
4. `GET /api/starmap`（`StarMapController.GetConstellation`）一次性返回范围内全部 `Nodes` 与 `Edges`，缺乏节点数硬上限、已关闭节点过滤与子图聚焦截断机制，大项目星图易刷爆后端与前端画布。

## 2. 已拍板设计（Grilling 结论）
- **统一分页信封**：`GET /api/tasks` 直接升级为统一 Keyset 游标分页信封 `{ items, nextCursor, hasMore, totalCount? }`，同步更新 OpenAPI、前端与 Go CLI。
- **全视图防爆覆盖**：覆盖 **列表视图**、**看板视图**、**任务详情动态流** 以及 **星图（StarMap）** 四大场景。

## 3. 详细技术规格

### 3.1 后端任务列表 Keyset 游标分页（`GET /api/tasks`）
- **查询参数**：
  - `limit?: int`（默认 `50`，硬上限 `100`，非法值裁剪或返回 400）
  - `cursor?: string`（不透明 Base64Url 游标，编码当前排序键值 + `Id`）
  - `sortBy?: 'updatedAt' | 'createdAt' | 'priority' | 'displayKey'`（默认 `updatedAt`）
  - `sortDir?: 'desc' | 'asc'`（默认 `desc`）
  - `includeTotal?: bool`（默认首页 `cursor == null` 时返回 `totalCount`，翻页默认跳过 `COUNT(*)`）
- **响应契约** `PagedResponse<T>`：
  ```json
  {
    "items": [],
    "nextCursor": "eyJ2Ijoi...",
    "hasMore": true,
    "totalCount": 342
  }
  ```
- **数据库索引**：为高频组合补齐复合索引（如 `(workspace_id, updated_at DESC, id DESC)`、`(workspace_id, state_category, updated_at DESC, id DESC)`），保证 Keyset 分页走索引定位。

### 3.2 任务详情动态流分页（`GET /api/tasks/{idOrKey}/activities`）
- `GET /api/tasks/{idOrKey}` 默认返回最新 `30` 条动态，并附带 `activitiesHasMore` 与 `activitiesNextCursor`。
- 新增 `GET /api/tasks/{idOrKey}/activities?cursor=...&limit=30` 返回 `PagedResponse<TaskActivityResponse>`，前端在时间线末尾提供「加载更早动态」按钮。

### 3.3 星图（StarMap）防爆与聚焦策略（`GET /api/starmap`）
- **新增查询参数**：
  - `includeClosed?: bool`（默认 `false`，聚焦未关闭活跃拓扑；开启时可含近期已关闭或显式指定）
  - `maxNodes?: int`（默认 `150`，硬上限 `300`）
  - `maxDepth?: int`（指定 `rootTask` 聚焦模式时限制 BFS 跳数，默认 `3`，上限 `6`）
- **截断策略与响应元数据**：
  - `StarMapConstellationResponse` 扩展字段：`totalNodeCount`、`truncated`、`omittedClosedCount`、`appliedMaxNodes`。
  - 超出 `maxNodes` 时按优先级保留：当前聚焦根节点及其直连依赖 > 处于阻塞链/活跃态任务 > 最近更新任务；前端画布顶部展示克制提示条（如「已聚焦前 150 个活跃节点，已省略 480 个已关闭任务 · 切换显示 / 按 Cycle 缩小范围」）。

### 3.4 前端视图与 IndexedDB 缓存适配
- **列表视图**：优先秒开 IndexedDB 首页缓存，滚动触底（`IntersectionObserver`）自动拉取下一页追加；IndexedDB 单查询键最多缓存前 `200` 条，超出走纯在线分页。
- **看板视图**：
  - 未关闭列（`Open` / `Active`）默认加载前 50 条；
  - `Closed`（已结束）列默认单独拉取最新 `30` 条，列底部提供「加载更多」按列分页，防止历史归档撑爆看板。
- **星图视图**：默认 `includeClosed=false` 渲染，提供「显示已关闭」开关与截断提示条（支持一键按当前 Cycle 或根任务收敛）。
- **动态流**：`TaskActivityFeed.vue` 支持「加载更早动态」并保持滚动位置稳定。

### 3.5 OpenAPI 契约与 Go CLI（`atlas`）适配
- 执行 `just sync-contract` 同步 `docs/api/openapi.json`、前端 `api.gen.ts` 与 Go CLI 生成代码。
- `atlas get tasks` / `atlas query` 适配分页信封，保留 `--limit`，新增 `--cursor` 与 `--all`（显式翻页拉取全量，防默认爆库）；`atlas graph` 同步适配 `--include-closed`、`--max-nodes` 与截断提示。

## 4. 切片拆解（严格依赖顺序）
1. **Slice 1**：后端任务列表与详情动态流 Keyset 游标分页 + 复合索引迁移
2. **Slice 2**：后端星图防爆保护（`includeClosed`、`maxNodes`、`maxDepth` 与截断元数据）
3. **Slice 3**：同步 OpenAPI 契约与 Go CLI 分页/星图防爆适配
4. **Slice 4**：前端列表无限滚动、看板分列加载、星图防爆提示、动态流加载更多与缓存上限控制
