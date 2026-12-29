# 星图双模式重构：单任务实时上下游可视化 vs 非实时缓存时间窗口全览图（Spec）

> 状态：`done`（`ATLAS-70` 已完成三端实现与验证）
> 关联领域：StarMap / Task Detail / Caching

## 1. 产品定位与核心洞察

星图（StarMap）应清晰拆分为**两个职责完全不同的模式**：

1. **高频核心 · 单任务上下游关联图（Focus Mode）**：
   - 从任意任务详情页一键打开（如详情页工具栏/关联区的「查看关联星图」），或从星图聚焦某个任务；
   - **实时查询、轻量极速**：以目标任务为圆心，双向遍历其**上游父任务（`ParentTaskId` 向上）+ 下游子任务（向下）+ 上游/下游 `TaskLink`（`Blocks` / `RelatesTo` 等）**，默认 `maxDepth = 2`（可切换 `1 / 2 / 3` 跳），把单个 Issue 的来龙去脉毫秒级看透。
2. **低频保护 · 工作区/项目全览图（Overview Mode）**：
   - 保留工作区/项目级全局图谱入口，但定位为**非实时快照 + 有界时间窗口**，避免随着 Issue 数量增长，误点全览图瞬间打穿数据库或压垮浏览器：
   - **服务端短期缓存快照**：按 `(workspaceId, projectId, cycleId, windowDays, includeClosed, maxNodes)` 缓存结果（如 `IMemoryCache`，默认 TTL `120s`），响应携带 `isCached`、`cachedAt`；前端展示「快照生成于 X 分钟前」与带冷却节流（如 15s）的「刷新快照」按钮（`forceRefresh=true`）；
   - **时间/活跃范围窗口（`windowDays`）**：全览图默认只纳入**未关闭的活跃任务 + 最近 `30` 天内更新/关闭的任务**（可选 `7天 / 30天 / 90天 / 仅活跃`），过老的历史任务默认不进全览图，防止图谱无限膨胀。

---

## 2. 后端契约设计（`GET /api/starmap` 向后兼容演进）

- 现有 `GET /api/starmap` 保持向后兼容，新增查询参数：
  - `mode?: 'focus' | 'overview'`（未传时自动推断：有 `rootTask` 则 `focus`，否则 `overview`）；
  - `maxFanoutPerNode?: number`（仅 `focus` 生效，单节点单方向并行展开上限，默认 `12`，范围 `1..30`，防止单个 Hub 节点扇出撑爆画布）；
  - `windowDays?: number`（仅 `overview` 生效，默认 `30`，允许 `0` 表示仅未关闭活跃任务，或 `7 / 30 / 90 / 365`）；
  - `forceRefresh?: boolean`（仅 `overview` 生效，带每用户/工作区短冷却防刷，绕过缓存重算并更新缓存）。
- `StarMapResponse` 向后兼容新增字段：
  - `mode: 'focus' | 'overview'`
  - `isCached: boolean`
  - `cachedAt: DateTimeOffset`
  - `windowDays?: int`
  - `maxFanoutPerNode?: int`
  - `omittedFanoutCount: int`
- **Focus 模式遍历规则**：
  - 实时查询（不走缓存），以 `rootTask` 为中心同时双向展开：
    - 向上沿 `ParentTaskId` 溯源至根/深度上限；
    - 向下沿子任务展开；
    - 双向沿 `TaskLink`（`SourceTaskId <-> TargetTaskId`）展开上下游阻塞与关联；
  - **深度 + 扇出广度双约束**：每跳受 `maxDepth`（默认 `2`，上限 `4`）限制，每个节点在「上游/下游/子任务」各方向最多取前 `maxFanoutPerNode` 个候选节点（优先未关闭、高优先级、最近更新），超出部分折叠并累计至 `omittedFanoutCount` 与 `truncated = true`；
  - 严格不受 `windowDays` 限制（哪怕某个上游阻塞任务很老，单任务溯源也必须完整看见）。

---

## 3. 前端体验设计

1. **任务详情页高频入口**：
   - 在 [TaskDetailView.vue](file:///data/SourceCode/NoaAtlas/frontend/app/components/TaskDetailView.vue)（顶部工具栏或关联区标题旁）新增醒目轻按钮「关联星图」，点击直接进入该任务的 **Focus 模式星图**（支持深度 `1 / 2 / 3 跳` 切换、点击任意节点二次聚焦或跳转任务详情）。
2. **全览图（Overview 模式）防护 UI**：
   - 顶栏清晰标识当前为「全览快照（默认近 30 天 + 活跃任务）」，提供时间窗口选择器（`仅活跃 / 近 7 天 / 近 30 天 / 近 90 天`）；
   - 显示「快照时间 · 刚刚 / 1 分钟前」与「刷新快照」按钮（带节流防连点）；
   - 截断提示条支持一键收敛到「仅活跃」或「近 7 天」或当前 Cycle（直接重新请求服务端收敛子图）。
