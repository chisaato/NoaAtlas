# NoaAtlas Coding Standards

> 供代码审查（`/code-review`）使用的跨模块非机械判断规则。可由编译器、linter 或测试自动拦截的规则交给 `just check` 与测试，不在此重复。

## 后端（.NET 10 / OrchardCore）

- **强类型契约**：所有 API Controller Action 必须声明强类型 Request/Response DTO、`[EndpointName(...)]` 与 `[ProducesResponseType]`；错误响应统一使用 `ApiErrorResponse(Code, Error)`，禁止返回匿名错误对象或导致空 schema 的 `object`/`any`。
- **薄 HTTP Adapter，深领域模块**：Controller 仅负责路由、参数绑定与 HTTP 响应映射；复杂聚合读模型、多步事务与协议状态机下沉到独立深模块（如 `TaskQueryService`、`OidcAuthFlowService`），供 Controller、MCP 与测试复用同一 Seam。
- **契约同步**：任何 API 路由、参数、DTO 或枚举变更后，必须执行 `just sync-contract` 更新 `docs/api/openapi.json` 及下游生成客户端；并行分支合并引发契约文件冲突时，先合并 `cli/internal/api/oapi-codegen.yaml` 再执行 `just sync-contract`。
- **认证与会话安全**：遵循 [ADR-0001](./docs/adr/0001-dual-token-bearer-auth-and-explicit-oidc-linking.md)。严禁隐式邮箱自动绑定、严禁生产环境兜底默认用户；一次性交换码与授权状态必须在数据库内通过行锁原子单次消费。
- **声明式授权与 RBAC**：遵循 [ADR-0006](./docs/adr/0006-template-rbac-declarative-attributes-and-authz-telemetry.md) 与 [.agents/skills/atlas-authorization/SKILL.md](./.agents/skills/atlas-authorization/SKILL.md)。每个 `[ApiController]` Action 必须声明 `[RequireWorkspacePermission]` / `[RequireProjectPermission]` / `[RequireTaskPermission]` / `[RequireInstanceAdmin]` / `[AllowAuthenticatedSelf]` / `[AllowAnonymous]`；禁止在 Controller 中散落裸 `WorkspaceRole` 比较或新增 `WorkspaceAdminGuard` 调用。

## Go CLI（`cli/`）

- **文件原子写**：写入配置、凭据或缓存等持久化文件时，必须复用 `cli/internal/fsutil.WriteFileAtomic`（唯一临时文件 + `0600` 权限 + 原子重命名），禁止使用固定 `.tmp` 后缀以免多进程并发竞态。
- **取消与清空语义分离**：交互式选择器与编辑流程严禁将「用户取消」与「显式清空字段」编码为同一个空字符串 `""`；使用显式 `(value, ok, err)` 或独立哨兵区分。
- **会话刷新并发与瞬断保护**：遵循 [ADR-0002](./docs/adr/0002-openapi-contract-and-go-cli.md)。Refresh Token 轮转前必须持有本地文件互斥锁；严格区分 `401/403`（清理凭据）与 `5xx/429/408/网络错误`（瞬断保留凭据）。
- **无 `--set-*` 长参数**：任务编辑保持三层渐进交互（`$EDITOR` diff PATCH / 交互选择器 / 短动词与 `patch k=v`）。

## 前端（`frontend/`）

- **唯一认证客户端**：所有 `/api/` 与 `/auth/` 请求必须经由 `authClient` 发起，禁止在页面或组件中裸调 `fetch()`（由静态扫描护栏测试保障）。
- **跨页写操作单一 Seam**：多页共享的资源变更、乐观更新与离线缓存失效收拢到单一 composable Seam（如 `useWorkspaceMutations`），由页面按需组合调用，避免跨页复制粘贴。
- **重启无感自愈**：刷新失败必须区分 `unauthorized (401/403)` 与 `transient (5xx/网络异常)`，瞬断不得清空会话或强制跳 `/login`。
- **中文字号下限（≥ 12px）**：中文界面严禁在业务代码或 `app.config.ts` 主题覆写中使用小于 `12px` 的字号（如 `text-[11px]`、`text-[10px]`、`text-[8px]`），统一以 `text-xs`（12px）起步；对 `@nuxt/ui` 默认小于 12px 的尺寸变体（如 `UBadge`、`USelect` 分组标题）在 `frontend/app/app.config.ts` 集中抬升，并由 `frontend/tests/typography-guard.test.ts` 静态扫描守卫。
- **设置类侧栏页布局一致性**：`ScopedSettingsLayout` 子页使用扁平 `border-b border-default` 分节，不套多层独立边框卡片；移动端 flex 行项带 `min-w-0` 与 `break-words` 防止水平溢出。
- **富文本初始化与真实编辑隔离**：接入 TipTap Markdown 序列化时必须以首次序列化输出作为基线，禁止对未聚焦/未编辑实例主动调用 `getMarkdown()`，避免列表补空行等规范化差异产生幽灵草稿或误发 `PATCH`。
- **能力驱动权限 UI**：前端功能显隐优先通过 `usePermissions()` 读取后端下发的 `myPermissions` 能力键，避免散落裸 `myRole === 'Guest'` 判断；权限管理保持主体优先模板编辑器 + 单人特例抽屉，避免 XY 轴大棋盘。
