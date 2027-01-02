# 0005. 显式 Workspace URL 路由、Guest 最小权限隔离与单项目一步授权

- **状态**：Accepted
- **日期**：2027-01-02
- **演进关系**：延续并补充 [ADR-0003](./0003-workspace-and-project-dual-layer-acl.md)（Dual-Layer ACL）与 [ADR-0004](./0004-workspace-uuid-identity-and-user-default-onboarding.md)（Workspace 纯 UUIDv7 标识）。

## 背景（Context）

NoaAtlas 在早期已落地基于 `Workspace` 与 `Project` 的双层访问控制模型（[ADR-0003](./0003-workspace-and-project-dual-layer-acl.md)），并为每位新用户默认开通独立的个人工作区。随着多用户真实协作场景出现（例如：将个人主工作区中的单个项目 `Noa Atlas` 共享给外部协作者参与提单、评论与上传附件，同时严格保护同一工作区下的其他 `Private` / `Shared` / `Workspace` 项目），现有实现暴露出三类结构性问题：

1. **隐式全局 Header 状态导致的多 Tab Race 与跨空间串线**：
   前端仅通过全局单例 `localStorage('noa_atlas_workspace_id')` 维护 `activeWorkspaceId`，并由请求传输层自动注入 `X-Workspace-Id`。多浏览器标签页分别打开不同工作区时，任意标签页的切换会覆盖共享状态，导致另一标签页后续请求或刷新静默落入错误工作区；同时跨工作区分享任务链接（如 `/tasks/ATLAS-42`）在访问者当前工作区不匹配时会直接返回 `404`，或因仅靠 `/tasks/#42` 命中却未切换上下文而触发元数据错乱与刷新失效。
2. **`WorkspaceRole.Guest` 存在空间级元数据泄露与越权缺口**：
   虽然 `ProjectAccessService` 已将 `Guest` 严格限制为仅能访问显式授权项目，但工作区外围接口仍存在信息泄露（如 `ProjectCount` 计入私有项目总数、`GET /api/principals` 与 `GET /api/workspaces/{id}/members` 向 `Guest` 返回全空间成员通讯录、`GET /api/cycles` 暴露全部周期名称与目标、`TaskDetailResponse` 的 `Children` / `MountedProjectIds` / `CycleIds` 未按可见项目过滤），且 `POST /api/projects` 在传入 `parentId` 时未校验 `WorkspaceRole >= Member`，导致 `Guest` 持有项目 `Member` 时可创建子项目。
3. **跨工作区单项目授权动线割裂**：
   现有前端成员选择器仅列出当前工作区已有成员，无法按用户名或邮箱查找实例内其他用户；授权外部用户协作单个项目必须拆成“先到工作区成员页手动粘贴 Principal UUID 加为 `Guest`，再到项目权限页添加 `AclEntry`”两步操作，摩擦极高。

## 决策（Decision）

1. **保持两层容器模型，不引入 Subgroup**
   - 明确以 **`Workspace`（项目组 / 硬隔离边界）→ `Project`（含 `ltree` 子项目树作为伪子组）** 作为唯一项目容器层级，不额外引入 GitLab 式的独立 Subgroup 概念。
   - `PrincipalType.Group`（用户组）作为独立授权主体保留在领域模型中，其管理 API 与 UI 留待 Phase 2 补齐。

2. **`WorkspaceRole.Guest` 严格对齐 GitLab Minimal Access**
   - `Guest` 作为单项目最小权限协作者门槛，仅可见显式 `AclEntry` 授权的项目及其 `ltree` 子树。
   - 收紧空间级元数据隔离：
     - `WorkspaceResponse.ProjectCount` 仅统计当前访问者可见的项目数量；
     - `GET /api/workspaces/{id}/members` 仅允许 `WorkspaceRole >= Member` 访问；
     - `GET /api/principals` 当访问者为 `Guest` 时仅返回与其共享至少一个可见项目的协作者（以及其本人），不暴露全空间成员池；
     - `GET /api/cycles` 对 `Guest` 仅返回包含其可见任务的 Cycle；
     - `TaskDetailResponse` 中的 `Children`、`MountedProjectIds`、`CycleIds` 统一按访问者 `accessibleProjectIds` 过滤。
   - **Phase 1 禁止 `Guest` 创建任何项目或子项目**：`POST /api/projects` 无论是否指定 `parentId`，均要求 `WorkspaceRole >= Member`（子项目细分授权待隔离底座稳定后在后续阶段开放）。

3. **确定性授权动线：精确查找 + 项目页一步授权（Phase 1 不做邀请链接）**
   - 新增精确用户名/邮箱查找接口（仅支持精确匹配，禁止模糊枚举实例用户）。
   - 项目 `UpsertAcl` 支持由同时具备目标项目 `AclRole.Admin` 与所属工作区 `WorkspaceRole >= Admin` 的操作者，在单次请求中通过 `autoAddWorkspaceGuest: true` 为外部用户原子补挂 `WorkspaceRole.Guest` 并写入项目 `AclEntry`。
   - Phase 1 不引入基于令牌的邀请链接状态机，避免过早承担额外状态流转复杂度。

4. **前端采用显式 `/w/{wsId}/...` URL 路由，后端保留 `X-Workspace-Id` Header 协议**
   - 前端将 12 个工作区作用域页面迁入 `/w/[wsId]/...`（延续 [ADR-0004](./0004-workspace-uuid-identity-and-user-default-onboarding.md) 使用不可变 UUIDv7，`Workspace` 重命名永不破链）。
   - 前端请求的 `X-Workspace-Id` Header 与本地缓存命名空间（IndexedDB / 页面状态）直接绑定当前路由上下文 `route.params.wsId`，切断对全局可变 `localStorage` 的读写竞态；`localStorage` 降级为仅记录访问根路径 `/` 时的默认工作区跳转偏好。
   - 保留 `/`、`/projects`、`/tasks/[id]` 等无工作区前缀路径作为兼容重定向入口（其中 `/api/tasks/{idOrKey}` 在当前空间未命中 `ShortKey` 时，若在当前用户有权限的全部工作区中唯一命中则回退解析，并返回 `WorkspaceId` 供前端自动跳转到 `/w/{wsId}/tasks/{key}`）。
   - 后端集合/创建 REST API 与 Go CLI 继续沿用 `X-Workspace-Id` / `?workspaceId=` 协议，不引入破坏性的 `/api/workspaces/{wsId}/...` 全量路径重构。

## 理由与权衡（Rationale / Trade-offs）

- **为何仅改前端 URL 而不重构后端 API 路径**：多 Tab 竞态、书签失效与跨空间收藏串线的根因在前端以全局可变状态隐式注入 `X-Workspace-Id`；后端 API 围绕 `X-Workspace-Id` 已建立完整 OpenAPI 契约与 Go CLI（`oapi-codegen`）生成链路，前端路由显式化即可 100% 解决浏览器端隔离问题，同时避免 CLI 与后端接口做无收益的破坏性大拆。
- **为何跨空间收藏采用“显式路由传送门”而非在当前侧栏混入外部项目并临时改 Header**：若 UI 显示处于工作区 A 而暗地对外部项目发工作区 B 的 Header，会导致新建任务、工作流、标签池与离线缓存分桶错位。通过显式 `/w/{targetWsId}/...` 跳转，任何时刻当前界面、URL、Header 与缓存桶保持 100% 一致。
- **为何不做模糊用户搜索与邀请链接**：在多租户共享实例中，模糊用户搜索会造成全站账号枚举面；邀请链接引入过期、吊销、重复核销等状态机复杂度，Phase 1 通过精确用户名/邮箱查找即可满足受控协作需求。

## 明确暂缓范围（Deferred Scope）

- `PrincipalType.Group` 用户组的创建、成员维护与批量授权 UI/API（Phase 2）。
- 基于令牌的 Workspace / Project 分享邀请链接与接受流程（Phase 2）。
- `WorkspaceRole.Guest` 在已授权父项目下创建子项目的细分权限开关（Phase 2）。
- 后端全量接口的 `/api/workspaces/{wsId}/...` 路径化别名。

## 后果（Consequences）

- 多用户可在同一实例安全共享单个项目，同时保证个人 `Private` 项目及工作区其他成员、周期与项目数量不向 `Guest` 泄露。
- 浏览器多标签页可同时打开不同工作区而互不干扰，跨工作区任务直链与收藏传送门具备确定性跳转行为，不再因 Header 错位导致 `404` 或脏缓存。
- 前端路由从根路径迁往 `/w/[wsId]/...`，需保留旧路径重定向兜底并在 `TaskDetailResponse` 新增 `WorkspaceId` 字段，同步执行 `just sync-contract` 更新 OpenAPI 与 Go CLI 类型。
