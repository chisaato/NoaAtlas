# 授权体验精修、工作区切换防串态与可编辑权限总览矩阵（Spec）

本规格汇总 Phase 2 RBAC（`ATLAS-107`）上线后的三轮缺陷修复与体验精修迭代（commits `007ae6f`、`e0939d3`、`65d9d31`），补齐已拍板设计考量与验收边界。前置架构决策见 [ADR-0006](../../docs/adr/0006-template-rbac-declarative-attributes-and-authz-telemetry.md)。

## 1. 工作区切换防串态（`007ae6f`）

- **问题根因**：从有数据的个人工作区切换到空公共工作区时，`useWorkspaceMutations.ts` 在 `router.push` 后路由尚未同步便提前触发 `onWorkspaceSwitched -> loadWorkspaceData()`；`useAtlasWorkspace.ts` 在 setup 阶段将 `activeWorkspaceId` 直接设为 `routeWsId` 导致 `syncWorkspaceFromRoute` 跳过重置；`resetScopedViewState` 未清空旧的 `meta` 列表、`starMapView.rootTask` 与 `scopeId`，且feed/labels 查询缺少工作区归属门禁，引发跨空间 `403`。
- **方案设计**：
  - 新增纯函数守卫 `frontend/app/utils/workspaceScope.ts`（`normalizeWorkspaceId`、`isSameWorkspaceId`、`isWorkspaceMetaSynced`、`isScopeValidForWorkspace`、`canLoadWorkspaceFeed`）。
  - 在 `useAtlasWorkspace.ts` 中新增 `metaWorkspaceId`、`isMetaSyncedForActiveWorkspace` 与 `clearScopedWorkspaceState(nextWorkspaceId)`：写入新 `activeWorkspaceId` 前先置 `loaded = false` 并清空列表、作用域与星图焦点；`switchWorkspace` 返回 `Promise<boolean>`（是否已完成导航），避免路由同步前抢跑刷新。
  - 在 `useWorkspaceTaskFeed.ts` 中新增 `clearFeedState()`，将 `loadWorkspaceData`、`pollStarMapSnapshotOnce`、`triggerOverviewRefresh` 门控在 `canLoadWorkspaceFeed` / `hasValidStarMapScope` 之后。
  - 在 `pages/w/[wsId]/index.vue` 中监听 `routeWsId` 变化清理 feed 与搜索/JQL 状态，校验 `route.query.scope`/`scopeId`，并将持久化、筛选与搜索 watcher 门控在 `isMetaSyncedForActiveWorkspace`。

## 2. 项目「共享与授权」重构与 Grill Me Q1–Q8 决策（`e0939d3`）

- **背景反馈**：原项目授权页拆分为 5 个零散区块、顶部 `outline xs` 按钮显得拥挤且像可按压的窄徽章、过长徽章文案边框贴字；「细粒度权限」抽屉内的allow/deny分色徽章获得认可，但头部元信息过挤且包含 `Specific Wins` 内部术语。
- **已拍板决策（Q1–Q8）**：
  - **Q1**：将 5 个分散区块收敛为「访问策略」+「成员与授权」2 个核心区块 + 1 个统一「添加授权」弹窗。
  - **Q2 / Q5**：桌面高分屏下避免将「变更记录」「权限诊断」「添加授权」塞进顶栏右上角 `#actions`（鼠标移动距离过远），统一收拢到对应正文区块头部。
  - **Q3**：全局放宽 `frontend/app/app.config.ts` 中 Badge 内边距（`xs: px-2 py-0.5`、`sm: px-2.5 py-1`、`md: px-3 py-1`），收敛细边 `outline` 小按钮与过长徽章文案；`ProjectSettingsShell.vue` 顶栏「查看任务」改为 `size="sm" variant="ghost"`。
  - **Q4**：成员列表在显式 ACL 之外补全仅配置了个人覆盖的隐式工作区成员行（标记为 `工作区继承`），避免特例配置「失联」。
  - **Q6**：「访问策略」（`ProjectPermissionSchemeSection.vue`）合并项目可见性与权限方案选择器，提供显式「保存策略」与「重置」；项目常规设置页（`projects/[id]/index.vue`）改为只读摘要并链接至共享与授权页。
  - **Q7**：成员行保持紧凑单行化、纯中文角色名（`只读` / `协作` / `管理`）、低噪图标操作与行内二次确认移除。
  - **Q8**：新建 `ProjectGrantAccessModal.vue`（统一「工作区成员与组」/「外部用户」切换）；`ProjectMemberPermissionsDrawer.vue` 增加成员切换器（支持 `Human` / `Agent`）、行内元信息头部，并移除 `（Specific Wins）` 内部术语。

## 3. 成员查找统一、变更记录术语对齐与可编辑权限总览矩阵（`65d9d31`）

- **统一「添加成员」入口与 `@username` / UUID 查找修复**：
  - 原 `members.vue` 上半部分并存搜索框与独立 `Principal ID (UUID)` 表单，心智混乱；且输入 `@hy` 时后端仅按原串精确匹配 `Username`/`Email`（且限 `Human`）导致 `404`。
  - 后端 `AuthController.LookupPrincipal` 剥离单个前导 `@`（不破坏邮箱判断），同时支持精确 `Guid`（含 `Human` 与 `Agent`）查找；前端 `api/workspaces.ts` 同步剥离单个前导 `@`。
  - `members.vue` 合并为单输入查找+确认流（已存在成员提示在下方列表调整角色），角色下拉纯中文化（`访客` / `成员` / `管理员`）；`ProjectGrantAccessModal.vue` 同步更新外部用户查找提示文案。
- **术语统一为「变更记录」并下沉权限方案操作栏**：
  - 授权历史与诊断能力语义区分：将 `AuthzAuditSlideover.vue`、`access.vue`、`ProjectMemberPermissionsDrawer.vue` 中「审计日志 / 审计」统一为「变更记录」；将 `PermissionCatalog.cs` 中分类「权限与审计」→「权限管理」、标签「查看权限审计日志」→「查看授权变更记录」（保留权限键 `workspace.audit.view` 与 `/authz-audit` 路由，不破坏 OpenAPI 契约）。
  - `permissions.vue` 移除右上角 `#actions` 插槽，将「变更记录」与「新建方案」下沉至正文区头部工具栏。
- **双视角默认折叠与受限范围可编辑 XY「权限总览」矩阵**：
  - `PermissionRuleList.vue`（按主体配置）与新建的 `PermissionSchemeMatrix.vue`（权限总览）均通过 `seenCategories` 在加载时默认折叠全部分类，在输入搜索词或选择具体分类时自动展开（`isAutoExpanded`）。
  - 改良「角色能力总览」为「权限总览」并支持现场直接编辑：
    - 列固定为 `权限项`（`sticky left-0` 不透明背景防滚动透字）、`只读`（`Viewer`）、`协作`（`Member`）、`管理`（`Admin`）、`特例与用户组`；分组折叠行展示各角色允许/拒绝统计摘要（如 `允 3`、`允 2 · 拒 1`）。
    - 角色单元格支持点击循环切换（`默认 → 允许 → 拒绝`）。
    - 「特例与用户组」列通过 `UPopover` 弹层现场编辑任务创建者、任务负责人及工作区用户组规则。
  - `PermissionSchemeEditor.vue` 增加 `isDirty` 脏检查与「重置」按钮，「保存变更」仅在有改动时高亮可用；「设为工作区默认」改为 `variant="soft"`。

## 非目标

- 不引入 Jira 式无限横纵轴（所有用户/组 × 所有权限）大棋盘。
- 不修改 `workspace.audit.view` 权限键、`GET /api/workspaces/{workspaceId}/authz-audit` 路由或既有 OpenAPI 契约。
- 不放松 `ProjectVisibility.Private` 仅 Owner 可见的隐私硬护栏。
