# 03: Instance Admin Console、初始超管引导与动态注册策略

**What to build:** 建立独立于项目级 `AclRole` 的 **Instance Admin Console** 与显式初始超管引导机制，让超级管理员可以无需重启服务即可动态管理本地注册、OIDC 建号、按 Provider 覆盖的组/邀请码策略、邀请码与用户启用/超管权限，并让所有新建 Human **Local User** 自动获得私有默认速记本。

**Blocked by:** 01: 双 Token 本地登录、重启安全签名与统一认证客户端

**Status:** done

- [x] 定义独立 `InstanceAdmin` 授权策略（基于 `IsInstanceAdmin` 且账号未禁用），保护所有 `/api/admin/**` 接口；未认证返回 401，非超管（含项目管理员）统一返回 403。
- [x] 启动时读取显式配置 `Auth:BootstrapAdmin` 幂等创建或升级首个超管（兼容存量 `gzzchh` 用户，且不覆盖已修改密码），未配置时仅跳过或告警，严禁自动提权首个登录用户。
- [x] 落地 PostgreSQL 动态策略模型：`instance_settings`（`AllowLocalRegistration` 默认 `false`、`AllowOidcCreateUser` 默认 `false`、`DefaultRole`、按 Provider 覆盖的 JSONB `ProviderPoliciesJson`）及 `invite_codes`（哈希存储、最大使用次数、已用次数、过期时间、作废状态）。
- [x] 抽取统一的新用户初始化逻辑 `UserProvisioningService`：新建 Human **Local User** 时自动创建私有默认速记本（`IsImplicit = true`、`Visibility = Private`、绑定默认极简二态工作流）。
- [x] 提供公开能力端点 `GET /api/auth/config` 与受 `AllowLocalRegistration` 门控的 `POST /api/auth/register`（关闭时返回 403；开启时注册成功即创建私有默认速记本并签发双 Token）。
- [x] 提供超管接口：`GET/PATCH /api/admin/settings`（均返回含 `configuredProviders` 的脱敏响应，不含 `ClientSecret`）、`GET/POST/DELETE /api/admin/invites`（明文邀请码仅在创建响应中返回一次）、`GET/POST /api/admin/users`（支持无密码预置账号）、`PATCH /api/admin/users/{principalId}`（禁用或撤销超管不得导致活跃超管归零，否则返回 409）。
- [x] 前端交付 `/admin` **Instance Admin Console** 页面（全局开关、只读静态 Provider 状态与动态策略覆盖、邀请码增删作废、用户管理），并在 `/login` 中仅当 `allowLocalRegistration` 为真时展示注册页签。
- [x] 后端集成测试覆盖：`Auth:BootstrapAdmin` 幂等引导且不覆盖改密、非超管访问 403、注册开关即时生效、默认速记本自动创建、`GET`/`PATCH /api/admin/settings` 返回 `configuredProviders` 且不泄露 `ClientSecret`、无密码建号、以及最后超管防锁死 409。
