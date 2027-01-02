# 多用户单项目共享、Guest 最小权限隔离与显式 Workspace URL 路由（Phase 1）

> 架构决策依据：[docs/adr/0005-explicit-workspace-url-routing-and-guest-isolation.md](../../docs/adr/0005-explicit-workspace-url-routing-and-guest-isolation.md)

## 1. 背景与核心 User Story

服务器新增真实协作者后，核心诉求如下：
1. **单项目最小权限共享**：将所有者主工作区中的 `Noa Atlas` 项目共享给外部协作者（朋友），使其能够查看项目任务、新建/编辑任务、发表评论并**上传/预览/下载附件**；同时严格隔离主工作区下的其他 `Private` / `Shared` / `Workspace` 项目，且不泄露空间成员通讯录、项目总数、无关 Cycle 等元数据。
2. **多工作区并行体验无串线**：每位用户注册时已默认拥有个人工作区（可作为完整功能的个人沙盒），同时可通过另开共享工作区进行团队体验；无论在个人空间还是受邀空间之间切换、多标签页并行打开或直接点击他人发来的任务链接（`/tasks/ATLAS-42` 或 `/tasks/#42`），均不会发生多 Tab Header Race、上下文错乱或刷新 `404`。
3. **低摩擦授权动线**：无需去超管后台抄写 Principal UUID，也无需“先加空间访客、再进项目授权”两头跑；在项目权限页通过精确用户名/邮箱查找到对方即可一步完成共享。

## 2. 权限模型与不变量（对齐 GitLab Minimal Access）

沿用 [ADR-0003](../../docs/adr/0003-workspace-and-project-dual-layer-acl.md) 的 Dual-Layer ACL 与 [ADR-0005](../../docs/adr/0005-explicit-workspace-url-routing-and-guest-isolation.md) 的收紧规则：

| 维度 | `WorkspaceRole.Guest` | `WorkspaceRole.Member` | `WorkspaceRole.Admin / Owner` |
| :--- | :--- | :--- | :--- |
| **`Private` 项目** | 仅 Owner 本人可访问 | 仅 Owner 本人可访问 | 仅 Owner 本人可访问 |
| **`Shared` 项目** | 仅显式 ACL（含子树继承） | 仅显式 ACL（含子树继承） | 仅显式 ACL（含子树继承） |
| **`Workspace` 项目** | `None`（仅显式 ACL） | `AclRole.Member` | `AclRole.Admin` |
| **创建顶层/子项目** | **禁止（403）** | 允许（子项目需父项目 `Member`） | 允许 |
| **查看空间 `ProjectCount`** | 仅统计自身可见项目数 | 仅统计自身可见项目数 | 仅统计自身可见项目数 |
| **查看空间成员列表** | **禁止 `GET /api/workspaces/{id}/members`（403）** | 允许 | 允许（可管理成员） |
| **`GET /api/principals`** | 仅返回共享了至少一个可见项目的协作者（含自身） | 返回工作区成员池 | 返回工作区成员池 |
| **`GET /api/cycles`** | 仅返回包含至少一条可见任务的 Cycle | 返回全部 Cycle（任务计数按可见范围） | 返回全部 Cycle |
| **`TaskDetailResponse`** | `Children`/`MountedProjectIds`/`CycleIds` 按可见项目过滤 | 同左 | 同左 |
| **项目任务/附件** | 获授 `AclRole.Member` 后可新建/编辑/评论/上传下载附件 | 按项目有效角色 | 按项目有效角色 |

## 3. 垂直切片设计

### Slice 01：后端 `Guest` 隐私隔离与权限收紧

1. **工作区可见项目计数收敛**（`src/Noa.Atlas.Modules.Issues/Features/Workspaces/WorkspacesController.cs`）：
   - `BuildWorkspaceResponseAsync` 中 `ProjectCount` 不再统计 `w.Projects.Count`，改为通过 `ProjectAccessService.GetAccessibleProjectIdsAsync(principalId, AclRole.Viewer, workspaceId, ct)` 统计当前用户可见项目数量（`List` 端点可批量一次算出避免 N+1）。
2. **工作区成员接口与协作者池收敛**：
   - `WorkspacesController.ListMembers`（`GET /api/workspaces/{id}/members`）：最低权限从 `WorkspaceRole.Guest` 提升至 `WorkspaceRole.Member`（`Guest` 返回 `403`）。
   - `AuthController.ListPrincipals`（`GET /api/principals`）：当当前用户在活跃工作区角色为 `WorkspaceRole.Guest` 时，仅返回与当前用户共享至少一个可见项目（即双方均为所属工作区成员且对该项目有效权限 `>= AclRole.Viewer`）的 `Principal`（含本人），禁止返回全空间成员通讯录。
3. **周期列表过滤**（`src/Noa.Atlas.Modules.Issues/Features/Cycles/CyclesController.cs`）：
   - `List` 端点：当 `wsResult.Role == WorkspaceRole.Guest` 时，仅返回至少包含一条对当前用户可见任务（`TaskCount > 0`）的 Cycle；空 Cycle 或仅含不可见任务的 Cycle 一律隐藏。
4. **任务详情边缘泄露修复**（`src/Noa.Atlas.Modules.Issues/Features/Tasks/TaskQueryService.cs`）：
   - `BuildDetailResponseAsync` 中：
     - `Children` 仅保留用户具有 `AclRole.Viewer` 权限的子任务（主项目或挂载项目在 `accessibleProjectIds` 中）；`ChildTotal` / `ChildDone` 与可见 `Children` 保持一致（或按可见子任务计算）。
     - `MountedProjectIds` 仅保留在 `accessibleProjectIds` 内的项目 ID。
     - `CycleIds`：若当前用户在工作区为 `Guest` 且任务本身可见，仅保留关联任务可见的 Cycle（任务本身已通过可见性校验，但需确保不因额外挂载泄露非本空间或无权关联）。
5. **禁止 `Guest` 创建项目与子项目**（`src/Noa.Atlas.Modules.Issues/Features/Projects/ProjectsController.cs`）：
   - `Create` 端点：在检查 `parentId` 之前先校验 `wsResult.Role >= WorkspaceRole.Member`，`Guest` 创建顶层或子项目一律返回 `403`。
6. **附件上传/下载行为验证**：
   - 补齐集成测试验证：`Guest` + 目标项目 `AclRole.Member` 可以对项目和项目内任务上传/预览/下载附件、创建/编辑/评论任务，且无法读取同空间 `Private` / 未授权 `Workspace` / 未授权 `Shared` 项目及其任务、成员名单、空 Cycle 与私有子任务。

### Slice 02：精确用户查找、一步授权、跨空间短链与星标摘要

1. **精确用户查找接口**（`src/Noa.Atlas.Modules.Issues/Features/AuthAcl/AuthController.cs`）：
   - 新增 `GET /api/principals/lookup?q=<username_or_email>`（需已登录）。
   - 仅当 `q`（Trim 后）**精确匹配**（大小写不敏感）某位活跃人类用户的 `Username` 或 `Email` 时，返回脱敏摘要 `{ principalId, username, displayName, kind }`（不返回敏感字段；若要保护邮箱隐私，可仅返回 `principalId, username, displayName, kind`）；未命中或为空返回 `404 principal_not_found`。
   - **安全约束**：严禁支持模糊匹配/前缀搜索/分页列出全站用户，防止账号枚举。
2. **项目一步授权**（`src/Noa.Atlas.Modules.Issues/Features/Projects/ProjectsController.cs`）：
   - 扩展 `UpsertAclRequest(Guid PrincipalId, AclRole Role, bool AutoAddWorkspaceGuest = false)`。
   - 当目标 `PrincipalId` 尚不属于项目所属 Workspace 时：
     - 若 `AutoAddWorkspaceGuest == false`，保持现有 `400 principal_not_in_workspace` 行为。
     - 若 `AutoAddWorkspaceGuest == true`：校验操作者同时具备该 Workspace 的 `WorkspaceRole >= WorkspaceRole.Admin`（且项目 `AclRole.Admin`）；满足条件时在同一事务内先插入 `WorkspaceMember { WorkspaceId, PrincipalId, Role = WorkspaceRole.Guest, IsDefault = false }`，再写入/更新项目 `AclEntry`。若操作者不是 Workspace Admin/Owner，返回 `403`。
   - 若项目当前 `Visibility == ProjectVisibility.Private`，沿用现有规则自动转为 `ProjectVisibility.Shared`。
3. **跨空间任务短链解析与 `WorkspaceId` 返回**（`TaskIdentifierResolver.cs`、`TaskContracts.cs`、`TaskQueryService.cs`）：
   - `TaskDetailResponse` 新增 `Guid WorkspaceId` 字段。
   - `TaskIdentifierResolver.ResolveAsync(string idOrKey, Guid? workspaceId, CancellationToken ct)`：
     - 当 `workspaceId.HasValue` 且按 `ShortKey` 或 `TaskKeyAlias` 在当前工作区未命中时，回退在全局匹配 `ShortKey`（以及 `TaskKeyAlias`）；
     - 过滤出当前用户对所属任务拥有 `AclRole.Viewer` 权限的候选任务：若**唯一命中 1 条**则返回该任务；若命中 0 条返回 `null`；若跨多个可见工作区命中同名短 ID，优先报错或返回歧义提示（避免静默返回错误工作区的任务；可抛出/返回明确语义或在控制器层返回 `409 ambiguous_short_key`）。
4. **跨空间星标项目摘要接口**（`src/Noa.Atlas.Modules.Issues/Features/Projects/ProjectsController.cs` 或 `ProjectStarsController.cs`）：
   - 新增 `GET /api/projects/starred`，不依赖 `X-Workspace-Id`（扫描当前用户全部有权的 `Workspace`），返回用户已星标且仍有 `AclRole.Viewer` 权限的项目摘要列表（`Id, WorkspaceId, WorkspaceName, WorkspaceRole, Name, KeyPrefix, Visibility, TaskCount`），供前端侧栏跨空间传送门渲染。
5. **契约同步**：
   - 运行 `just sync-contract` 更新 `docs/api/openapi.json`、`frontend/app/types/api.gen.ts` 与 Go CLI 生成代码，确保 Go CLI 测试通过。

### Slice 03：前端显式 `/w/[wsId]/...` URL 路由与状态隔离

1. **路由迁移**（`frontend/app/pages/w/[wsId]/...`）：
   将以下 12 个工作区作用域页面迁入 `frontend/app/pages/w/[wsId]/`：
   - `index.vue` -> `/w/[wsId]/`
   - `projects/index.vue` -> `/w/[wsId]/projects`
   - `tasks/[id].vue` -> `/w/[wsId]/tasks/[id]`
   - `tasks/new.vue` -> `/w/[wsId]/tasks/new`
   - `settings/workspace/index.vue` -> `/w/[wsId]/settings/workspace`
   - `settings/workspace/members.vue` -> `/w/[wsId]/settings/workspace/members`
   - `settings/workspace/labels.vue` -> `/w/[wsId]/settings/workspace/labels`
   - `settings/workspace/workflows.vue` -> `/w/[wsId]/settings/workspace/workflows`
   - `settings/projects/index.vue` -> `/w/[wsId]/settings/projects`
   - `settings/projects/[id]/index.vue` -> `/w/[wsId]/settings/projects/[id]`
   - `settings/projects/[id]/access.vue` -> `/w/[wsId]/settings/projects/[id]/access`
   - `settings/projects/[id]/labels.vue` -> `/w/[wsId]/settings/projects/[id]/labels`
   - `settings/projects/[id]/workflow.vue` -> `/w/[wsId]/settings/projects/[id]/workflow`
   （注：请以实际文件为准，共 13 个文件涵盖 12 个工作区业务视图 + settings/projects 索引页）
2. **兼容重定向页**：
   - `/`：拉取工作区列表后，按 `localStorage('noa_atlas_workspace_id')`（若仍在可见列表内）或 `isDefault` 工作区自动 `navigateTo('/w/' + wsId, { replace: true })`。
   - `/tasks/[id]`：请求 `GET /api/tasks/{id}` 解析出 `detail.workspaceId`，重定向到 `/w/${detail.workspaceId}/tasks/${canonicalKey}`；若 404/403/409 显示清晰提示。
   - `/projects`、`/tasks/new`、`/settings/workspace/*`、`/settings/projects/*`：重定向到当前偏好工作区的对应 `/w/[wsId]/...` 路径。
3. **路由驱动上下文，切断全局 `localStorage` 竞态**：
   - `useAtlasApi.ts` / `useAtlasWorkspace.ts` / `useAtlasCache.ts` / `useOfflineSync.ts`：
     - `activeWorkspaceId` 优先由当前路由 `route.params.wsId` 决定（不再在多 Tab 间通过共享 `useState` / `localStorage` 互相覆盖）；
     - 切换工作区动作变为 `router.push('/w/' + targetWsId)`；
     - 写入 `localStorage('noa_atlas_workspace_id')` 仅作为访问 `/` 时的默认记忆。
   - 更新 `frontend/app/utils/settingsNav.ts`、各组件内的跳转链接（如 `WorkspaceSidebar.vue`、`ScopedSettingsLayout.vue`、任务列表跳转）为基于当前 `wsId` 的路由生成函数。
4. **单测验证**：补齐路由生成、跨空间链接跳转与缓存命名空间隔离的 Vitest 单元测试。

### Slice 04：前端 `Guest` 体验、一步共享 UI 与跨空间星标传送门

1. **`Guest` 界面裁剪与少项目自动展示**（`WorkspaceSidebar.vue`、`w/[wsId]/projects/index.vue`）：
   - 当 `activeWorkspace.myRole === 'Guest'` 时：
     - 隐藏侧栏 `Projects` 旁的 `+`（新建项目）按钮与项目目录页的「新建项目」按钮；
     - 隐藏 `Cycles` 旁的 `+`（新建 Cycle）按钮；
     - 仅在用户具备项目 `AclRole.Admin`（或空间 `Admin/Owner`）时展示项目设置齿轮图标（可由 `ProjectItem.myRole` 或权限辅助函数判定）；
     - 若当前工作区为 `Guest` 视角且可见正式项目总数 `<= 3`（且未手动星标任何项目），侧栏直接展示这些可见项目，免去首次进入还要去项目目录手动星标的操作。
2. **精确查找与一步共享 UI**：
   - `w/[wsId]/settings/projects/[id]/access.vue`：
     - 新增「按用户名或邮箱查找外部用户」输入框（调用 `GET /api/principals/lookup`）；
     - 若查到的用户不在当前工作区，显示明确提示（“该用户尚未加入当前工作区，授予项目权限将同时以「访客」身份加入工作区，仅可见此项目”）并提供「确认添加并授予」按钮（提交 `autoAddWorkspaceGuest: true`）。
   - `w/[wsId]/settings/workspace/members.vue`：
     - 同样接入 `GET /api/principals/lookup`（仅 `Admin/Owner` 可见），替代纯靠手贴 UUID 的添加流程，仍保留 UUID 兜底输入。
3. **侧栏“跨空间星标”传送门**（`WorkspaceSidebar.vue`）：
   - 调用 `GET /api/projects/starred`，当存在所属工作区 `!= activeWorkspaceId` 的已星标项目时，在侧栏展示「共享给我的项目 / 跨空间星标」分组，每项附带所属工作区名称/访客标识。
   - 点击直接通过 `<NuxtLink :to="/w/${p.workspaceId}?scope=project&scopeId=${p.id}">`（或对应工作台路由）显式跳转到目标 `/w/{wsId}/...` 沙箱，零 Header 串线。
4. **全仓验证**：运行 `just check` 确认后端测试、前端单测/typecheck/build 与 Go CLI 测试全绿。

## 4. 明确暂缓项（Phase 2）

- `PrincipalType.Group` 用户组管理 API 与 UI
- 基于令牌的 Workspace / Project 邀请链接状态机
- `WorkspaceRole.Guest` 在已授权父项目下创建子项目的细分权限
