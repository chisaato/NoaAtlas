# PWA 离线缓存、页面状态持久化、在线同步与移动端详情骨架屏重构

> **前置依赖**：需在 [workspace-id-only-and-user-default](../workspace-id-only-and-user-default/spec.md) 完成纯 UUIDv7 `workspaceId` 契约改造后再实施本特性的 IndexedDB 缓存键与离线队列（切片 01 详情骨架屏与切片 04 后端契约无此阻塞，可按依赖图并行）。

## 1. 背景与现场诊断

在移动端 PWA 与弱网/短期断线场景下的 dogfooding 体验中，存在 4 类明显短板：

1. **移动端任务详情骨架屏过小且塌缩**
   - `frontend/app/pages/tasks/[id].vue:417-421` 的加载态容器为 `p-8 max-w-4xl mx-auto space-y-4`，位于纵向 Flex `<UDashboardPanel>` 内且缺失 `w-full`，导致容器收缩到第一行 `<USkeleton class="h-6 w-40" />` 的固有宽度（仅 `160px`）并悬浮居中，也缺少顶部栏与属性区轮廓。
2. **页面切换卡顿与重复加载感**
   - `frontend/app/pages/index.vue:43-44` 的 `tasks`、`starMap` 仅存在组件局部 `ref`，切进任务详情再返回会销毁重挂载，重新走 `refreshMetadata()`（8 个接口）+ `listTasks()` 并闪骨架屏。
   - `frontend/app/pages/tasks/[id].vue:81-88` 串行等待 `getTask()` 与 `listTasks(linkCandidates)` 全部返回后才解除 `loading`。
3. **缺少页面状态与编辑草稿持久化**
   - 切来切去或手机 PWA 切后台被系统回收后，工作台的 `searchText`、`showJqlEditor`、筛选与滚动位置重置；`useTaskComposer.ts` 的草稿仅在内存且每次 `openComposer()` 清空；`TaskDetailView.vue` 的 `watch(() => props.task)` 会在后台刷新时直接覆盖未保存草稿。
4. **缺少离线数据缓存、离线写队列与路由分包预缓存**
   - `frontend/public/sw.js` 按安全约定绝不缓存 `/api/*`，当前无客户端业务数据缓存与离线写队列（但 `authClient.ts` 已具备断网保留 Refresh Token、`AuthTransientError` 不踢登的基础）。
   - 手写 `sw.js` 仅在运行时缓存访问过的 `/_nuxt/*` chunk，刚装完 PWA 断网点击未访问路由会出现加载失败。

## 2. 已拍板设计决策（Q1–Q10）

- **Q1（离线写入范围）**：聚焦高频任务写操作（新建任务、编辑标题/描述/状态/优先级/负责人/完结原因、列表勾选完成/看板拖拽改状态、发表评论、添加子任务）；附件图片上传、工作区/项目/ACL/成员/超管设置、任务删除、DAG 依赖连线与 JQL 语法校验在离线时明确禁用并提示「需联网操作」。
- **Q2（防重与冲突检测）**：允许后端最小化向后兼容增强——为创建任务/评论增补可选 `Idempotency-Key` 防重；单字段 PATCH 独立合并；仅对「标题 / Markdown 正文」基于可选 `ExpectedUpdatedAt` 返回 `409 Conflict`，交由用户裁决而不静默覆盖。
- **Q3（缓存策略）**：按需 Lazy SWR + 列表实体复用——按 `userId + workspaceId`（纯 UUIDv7）持久化访问过的元数据、任务列表/星图、任务详情（详情设 LRU 200 条 / 14 天清理）；列表返回的 `TaskItem` 同步 upsert 到实体缓存。
- **Q4（详情页切入过渡）**：从列表/看板点击未缓存完整详情的任务时，用列表实体缓存中的 `TaskItem` 秒开渲染顶部栏、编号、标题、正文与属性区，仅对子任务/依赖关联/动态评论区展示局部骨架；无任何缓存的冷启动深链展示全宽新版骨架屏。
- **Q5（后台回源时机）**：自动 SWR（3 秒内同键去重节流）+ `online` 与 `visibilitychange` 回刷；若用户正在编辑标题/描述/评论草稿则绝不覆盖用户输入。
- **Q6（页面状态分层持久化）**：
  - 跨重启持久（IndexedDB / `localStorage`，按 `userId + workspaceId` 隔离，登出清理）：工作台上下文与视图偏好（`scopeKind`/`scopeId`/`displayMode`/`groupBy`/`columnAxis`/`compactDensity`/`sortField`/`sortDir`/`quickFilter`/`readyOnly`/`activeViewId`/`appliedJql`）、新建任务草稿、按任务 ID 存的详情页草稿、设置页未保存表单草稿。
  - 会话内持久（内存 + `sessionStorage`）：工作台 `searchText`、`mobileSearchOpen`、`showJqlEditor`、`jqlInput`、各页面/视图滚动位置、`LiveMarkdownEditor` 编辑模式（`live`/`split`/`source`）。
- **Q7（新建任务草稿恢复）**：草稿非空时再次打开新建任务（无论是返回 `/tasks/new` 还是点「新建任务」/按 `C`）静默恢复，顶部展示轻量提示条「已恢复未提交草稿 · 清空重写」，仅在提交成功或点击清空时重置。
- **Q8（离线新建与冲突抽屉）**：离线新建使用临时 ID `local-<uuid>` 立即出现在列表/看板顶部（带 `待同步` 徽标，可进入详情继续编辑与加评论），同步成功后自动将临时 ID 与当前路由静默替换为真实 `ATLAS-xx`；升级 `app.vue` 顶部状态条并新增响应式同步队列 Slideover 抽屉，支持单条重试/放弃及 `409` 并排对比三选一（「覆盖云端 / 采用云端 / 复制本地」）。
- **Q9（SW 预缓存）**：构建流程生成静态资源清单 `precache-manifest.json`（仅含 `/_nuxt/*` 前端构建产物与图标，零用户数据），`sw.js` 后台预缓存并随版本清理旧缓存，仍严守绝不缓存 `/api/*` 与跨域响应。
- **Q10（执行节奏）**：先落盘双写建档供审阅，确认后再按依赖图推进编码。

## 3. 核心架构与模块设计

### 3.1 切片 01 — 详情骨架屏与列表数据秒开过渡

- 新增独立响应式骨架组件 `frontend/app/components/TaskDetailSkeleton.vue`，严格对齐 `TaskDetailView.vue` 的布局结构与尺寸：
  - 顶部栏：`h-12` + `pt-safe`，左侧返回与编号占位，右侧操作占位。
  - 主画布：`w-full max-w-5xl mx-auto px-4 py-5 sm:px-6 sm:py-8 lg:px-10 lg:py-10`，`flex flex-col lg:flex-row gap-8 lg:gap-12 xl:gap-16`。
  - 左侧：大标题条、正文多行段落条、子任务/关联/动态评论区块占位。
  - 右侧/移动端底部属性列：`w-full lg:w-64 shrink-0`，对齐状态/优先级/负责人/项目/短 ID 行高。
  - 无障碍与动效：外层容器设置 `aria-busy="true"` 与独立 `role="status"` 状态文本，遵守 `@media (prefers-reduced-motion: reduce)`。
- `pages/tasks/[id].vue` 解耦 `listTasks(linkCandidates)` 与详情首屏，详情就绪即解除 loading，关联候选后台异步补齐。
- 支持基于实体缓存的「预渲染预览态」：有 `TaskItem` 无完整 `TaskDetail` 时立即渲染核心阅读与属性区域，仅在子任务、关联、评论三块显示紧凑局部骨架；无缓存冷启动深链展示全宽 `TaskDetailSkeleton`。

### 3.2 切片 02 — 本地 IndexedDB 缓存层与 SWR

- 新增零依赖轻量 typed IndexedDB 封装 `frontend/app/utils/offlineDb.ts`（含版本化 Schema 升级与测试内存适配器）：
  - Object Stores：`metadata`、`taskEntities`、`taskDetails`、`taskQueries`、`starMaps`、`pageStates`、`drafts`、`outbox`。
  - 所有键以 `userId` + `workspaceId`（纯 UUIDv7）作为命名空间前缀隔离。
  - `taskDetails` 维护最近访问时间戳，超过 **200 条** 或 **14 天** 执行 LRU 自动裁剪。
- 封装 SWR 缓存 composable（如 `frontend/app/composables/useAtlasCache.ts`）：
  - 列表查询返回时自动 upsert 全部 `TaskItem` 到 `taskEntities`。
  - 切页优先读内存热缓存 / IndexedDB 渲染，随后发起后台静默回源（同一缓存键 3 秒内去重节流）。
  - 监听 `online` 与 `visibilitychange` 触发活跃页面静默回刷。
  - **隐私与安全**：`logout`、`logoutAll`、收到 `401` 清空会话或检测到登录 `userId` 变更时，全量清空当前及旧用户 IndexedDB 与相关本地状态缓存。

### 3.3 切片 03 — 分层页面状态与草稿持久化

- **跨重启持久层（IndexedDB / `localStorage`，按 `userId + workspaceId` 隔离）**：
  - `useAtlasWorkspace.ts` 持久化并恢复 `scopeKind`、`scopeId`、`displayMode`、`groupBy`、`columnAxis`、`compactDensity`、`sortField`、`sortDir`、`quickFilter`、`readyOnly`、`activeViewId`、`appliedJql`。
  - `useTaskComposer.ts` 持久化新建任务草稿；草稿非空时再次打开静默恢复并展示顶部轻量条「已恢复未提交草稿 · 清空重写」，仅在成功提交或点击清空时重置。
  - `TaskDetailView.vue` 按 `taskId` 持久化未保存的标题、描述、评论、子任务输入草稿，并维护字段级 `dirty` 集合；重构 `watch(() => props.task)`，SWR 新数据到达时**仅同步非 dirty 字段**，绝不冲刷编辑中的输入。
  - 设置页（工作区/项目设置）持久化未保存表单草稿。
- **会话内持久层（内存 + `sessionStorage`）**：
  - `pages/index.vue` 保存 `searchText`、`mobileSearchOpen`、`showJqlEditor`、`jqlInput`。
  - 工作台列表纵向、看板横/纵向及任务详情页纵向滚动位置在路由离开前记录，返回时待缓存渲染完成后恢复 `scrollTop` / `scrollLeft`。
  - `LiveMarkdownEditor.vue` 记忆编辑模式（`live`/`split`/`source`）。

### 3.4 切片 04 — 后端同步辅助契约（向后兼容）

- **轻量幂等防重（`issues.idempotency_records`）**：
  - 表结构：复合唯一键 `(principal_id, idempotency_key, endpoint)`、响应状态码、序列化响应体、创建时间（保留 24 小时，过期记录可按需清理）。
  - 在 `POST /api/tasks` 与 `POST /api/tasks/{idOrKey}/comments` 支持可选请求头 `Idempotency-Key`（长度校验，如 ≤ 128）：命中同键且未过期直接返回首次响应，避免弱网超时重试产生重复任务或评论。
- **标题/正文轻冲突检测**：
  - `UpdateTaskRequest` 新增可选 `DateTimeOffset? ExpectedUpdatedAt`。
  - 仅当本次请求修改 `Title` 或 `DescriptionMd`、同时提供了 `ExpectedUpdatedAt` 且服务端 `task.UpdatedAt > ExpectedUpdatedAt` 时，返回 `409 Conflict`，负载包含 `code: "task_content_conflict"`、服务端当前 `updatedAt`、`title`、`descriptionMd` 及完整快照。
  - 其余单字段更新（`StateId`、`Priority`、`AssigneePrincipalId`、`Resolution` 等）保持字段级 PATCH 直接合并。
- 执行 `just sync-contract` 同步 OpenAPI、前端类型与 Go CLI。

### 3.5 切片 05 — 离线写入队列（Outbox）、乐观更新与冲突解决抽屉

- **支持离线排队的操作**：
  - 新建任务（临时 ID `local-<uuid>`，立即插入对应列表/看板顶部并标 `待同步`，允许点进详情继续编辑与评论）；
  - 任务字段更新（标题/描述/状态/优先级/负责人/完结原因）；
  - 列表勾选完成、看板拖拽改状态；
  - 发表评论；
  - 添加子任务。
- **离线显式禁用操作**：附件图片上传、工作区/项目/ACL/成员/超管设置、任务删除、DAG 依赖连线、JQL 语法校验（UI 禁用并提示「需联网操作」）。
- **同步引擎（FIFO 回放与临时 ID 映射）**：
  - 断网或请求遇网络错误 / `AuthTransientError` 时入队 Outbox 并乐观更新 IndexedDB 实体与列表缓存。
  - 所有创建操作自动附带客户端生成的 UUID `Idempotency-Key`。
  - 恢复在线、`visibilitychange` 或用户手动点重试时，先调用 `authClient.ensureFreshSession()` 刷新会话，再按 FIFO 顺序回放队列。
  - 临时任务创建成功后记录 `tempId -> realId` 映射，自动改写后续队列中引用的 `taskId` / `parentTaskId`；若用户当前停留在 `/tasks/local-<uuid>`，静默 `router.replace` 到真实 `ATLAS-xx` 路由且不打断焦点。
- **状态条与同步队列抽屉**：
  - 升级 `frontend/app/app.vue` 顶部横幅，展示「离线中 · 待同步 N 条 / 正在同步 / N 条同步失败或冲突」，点击打开响应式 Slideover 抽屉。
  - 抽屉列出队列明细，支持单条重试、放弃；针对 `409 task_content_conflict`，并排展示「本地版本 vs 云端最新版本」，提供三选一：「覆盖云端（不带旧时间戳强制提交）/ 采用云端（放弃本地修改）/ 复制本地内容」。

### 3.6 切片 06 — Service Worker 构建期静态分包预缓存与离线导航韧性

- 在 Nuxt 构建流程中扫描最终输出目录内的 `/_nuxt/*.js`、`/_nuxt/*.css` 与 App Shell 图标，自动生成带构建哈希版本号的 `precache-manifest.json`（零用户业务数据）。
- 升级 `frontend/public/sw.js`：
  - `install` 阶段按清单后台预缓存核心前端分包；
  - `activate` 阶段清理旧版本缓存；
  - 导航请求离线回退 App Shell；
  - **严格安全底线**：绝不缓存任何 `/api/*` 或跨域接口响应。
- 前端路由层增加动态分包加载失败（chunk load error）的离线友好降级卡片与重试按钮。

## 4. 验收标准

1. 移动端与桌面端打开未缓存任务详情时，骨架屏与真实 `TaskDetailView` 等宽对齐、无 160px 塌缩；从列表点入已有实体缓存的任务可 0ms 渲染核心内容与属性。
2. 切进任务详情再返回 `/`、刷新页面或重启 PWA 后，工作台列表/看板立即由本地缓存渲染，无空白闪烁，且后台静默 SWR 更新。
3. 切页及重载后工作台筛选/视图偏好、滚动位置与未提交草稿（新建任务、详情编辑/评论、设置页）均完整保留，后台 SWR 不覆盖 dirty 草稿；登出/切号后缓存被彻底清理。
4. 断网状态下新建任务（带 `待同步` 徽标并可继续编辑）、改状态/字段、发表评论、添加子任务均即时生效；恢复联网后自动按序同步并静默替换临时 ID 路由；禁用项给出明确「需联网操作」提示。
5. 并发修改同一任务标题/正文后离线提交触发 `409`，队列抽屉可并排对比并完成三选一裁决；弱网重复提交创建任务/评论不产生重复记录。
6. 全新安装 PWA 后离线导航至未访问过的 `/tasks/new` 或 `/tasks/[id]` 路由壳可正常加载不白屏。
7. 后端 `dotnet test`、Go CLI `go test -race ./... && go build ./...`、前端 `bun run api:check && bun run test && bun run typecheck && bun run build` 全部通过。
