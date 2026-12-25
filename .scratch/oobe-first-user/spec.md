# OOBE（首次开箱引导）与首个管理员创建规格

## 1. 背景与目标

当前新部署空库（未启用 `Auth:BootstrapAdmin` 且 `Database:SeedDemoData=false`）启动后不存在任何人类用户与默认工作空间，无法通过 Web 端完成首次初始化。本特性提供安全的单次 Web OOBE 流程，同时保留 `Auth:BootstrapAdmin` 作为无人值守声明式初始化入口。

## 2. 状态判定与配置项

- **`NeedsSetup` 判定**：数据库中不存在任何 `UserProfile.Kind == PrincipalKind.Human` 的记录时为 `true`；否则为 `false`。
- **`Auth:SetupToken`（可选）**：
  - 在 `AuthOptions` 与 `appsettings.json` 中新增 `Auth:SetupToken`（默认 `""`）。
  - 仅当 `NeedsSetup == true` 且 `Auth:SetupToken` 非空白时，`GET /api/auth/config` 返回 `setupTokenRequired: true`。
  - 响应绝不暴露 `SetupToken` 明文。
  - `POST /api/auth/setup` 校验口令时，对两边 UTF-8 字节分别执行 `SHA256.HashData` 后调用 `CryptographicOperations.FixedTimeEquals`，消除长度与时序侧信道。
- **`Auth:BootstrapAdmin` 兼容**：
  - 保持现有行为；启用时启动即幂等创建超管，`NeedsSetup` 自动为 `false`，跳过 Web OOBE。
  - 未启用且无人类用户时，启动日志打印 `LogInformation` 提示通过 `/setup` 完成初始化（并注明是否启用了 `Auth:SetupToken` 保护）；已有非管理员人类用户但无活跃超管时保留原有 `LogWarning`。

## 3. 后端接口与安全守卫

### 3.1 `GET /api/auth/config`

在现有 `AuthConfigResponse` 上追加字段：

- `needsSetup: boolean`
- `setupTokenRequired: boolean`

### 3.2 `POST /api/auth/setup`（`completeInstanceSetup`）

允许匿名访问，请求体 `CompleteSetupRequest`：

- `username`（必填）：小写规范化后长度 `1..64` 且不含空白字符，否则 `400 invalid_username`。
- `displayName`（可选）：空时回退规范化用户名。
- `email`（可选）：规范化后若非空，必须包含 `@` 且长度 `<= 254`，否则 `400 invalid_email`。
- `password`（必填）：遵循 `PasswordService.ValidateNewPassword`（至少 8 位），否则 `400 weak_password`。
- `workspaceName`（可选）：空时默认 `"Default Workspace"`，长度 `<= 120`，否则 `400 invalid_workspace_name`。
- `workspaceSlug`（可选）：显式传入时转小写并校验 `^[a-z0-9](?:[a-z0-9-]*[a-z0-9])?$` 且长度 `<= 64`（否则 `400 invalid_workspace_slug`）；未传时由 `workspaceName` 提取（无有效 ASCII 字符时回退 `"default"`）。
- `allowLocalRegistration`（默认 `false`）
- `allowOidcCreateUser`（默认 `false`）
- `setupToken`（配置 `Auth:SetupToken` 时必填，校验失败返回 `403 invalid_setup_token`）

并发防抢注与原子写入流程：

1. 快速预检已存在人类用户则返回 `409 already_initialized`；若需口令则恒定时间校验。
2. 校验请求字段。
3. `EnsureSettingsRowAsync` 后开启 `ReadCommitted` 事务，执行 `SELECT * FROM issues.instance_settings WHERE id = 1 FOR UPDATE` 串行化并发初始化。
4. 锁内二次检查人类用户（冲突返回 `409 already_initialized`）及用户名/邮箱唯一性（冲突返回 `409 username_taken` / `email_taken`）。
5. 创建 `Principal` + `UserProfile`（`Kind = Human`, `IsInstanceAdmin = true`, `IsDisabled = false`, 哈希密码）。
6. 查找默认工作空间 `IsDefault == true`：若不存在则校验 `slug` 唯一性后新建；若已存在则校验 `slug` 不与其他空间冲突后更新 `Name`、`Slug`、`OwnerPrincipalId`、`IsDefault = true`。
7. 确保管理员拥有该工作空间 `Owner` 成员身份，并调用 `EnsureDefaultScratchpadAsync` 创建个人私有「速记本」。
8. 更新 `instance_settings` 中的 `AllowLocalRegistration`、`AllowOidcCreateUser`、`UpdatedAt`、`UpdatedByPrincipalId`。
9. 提交事务后签发双 Token 会话并返回 `201 Created`。

### 3.3 未初始化旁路守卫

- `POST /api/auth/register` 与 `POST /api/auth/oidc/create-user` 在实例尚无人类用户时直接返回 `403 setup_required`。

## 4. 前端交互与路由流转

- `frontend/app/middleware/auth.global.ts` 将 `/setup` 加入 `PUBLIC_PATHS`。
- `frontend/app/pages/login.vue` 加载 `getAuthConfig()` 后若 `needsSetup === true`，清空本地会话并 `router.replace('/setup')`。
- `frontend/app/pages/setup.vue`：
  - 加载前展示加载骨架；若 `!needsSetup`，按是否持有会话分别跳转 `/` 或 `/login`。
  - 单张连贯卡片内使用 `divide-y divide-default` 组织「初始化口令（按需）」「管理员账号」「初始工作空间」「注册策略」，遵循 `CODING_STANDARDS.md` 的 `>= 12px` 字号下限与简洁文案规范。
  - `workspaceSlug` 在用户未手动编辑前随 `workspaceName` 自动联动推导；手动编辑后锁定。
  - 提交前调用 `validateSetupInput` 进行客户端校验；提交成功清除旧 `activeWorkspaceId` 与 `localStorage` 残留后应用新会话并跳转 `/`。

## 5. 验收标准

1. 空库未启用 `BootstrapAdmin` 时，`GET /api/auth/config` 返回 `needsSetup: true`；`register` 与 `oidc/create-user` 均返回 `403 setup_required`。
2. 启用 `Auth:SetupToken` 时，响应不泄露口令；缺失/错误口令返回 `403 invalid_setup_token`；正确口令可成功完成初始化。
3. 5 个并发 `POST /api/auth/setup` 请求中恰好 1 个返回 `201 Created`，其余 4 个返回 `409 Conflict`（`already_initialized`）。
4. 初始化完成后返回的双 Token 可直接访问 `/api/me`、自定义 `/api/workspaces`、含私有「速记本」的 `/api/projects` 及 `/api/admin/settings`；再次访问 `/api/auth/config` 为 `needsSetup: false`。
5. 启用 `Auth:BootstrapAdmin` 时，启动后 `needsSetup: false` 且 `POST /api/auth/setup` 返回 `409 Conflict`。
6. `just check` 与 `frontend` `bun run build` 全部通过。
