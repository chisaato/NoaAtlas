# auth-oidc 特性进度

- **状态标签**：`done`
- **完整规格**：[spec.md](./spec.md)
- **关联 ADR**：[0001-dual-token-bearer-auth-and-explicit-oidc-linking.md](../../docs/adr/0001-dual-token-bearer-auth-and-explicit-oidc-linking.md)
- **相关术语**：[GLOSSARY.md](../../GLOSSARY.md)

## 已拍板决策汇总（Round 1 + Round 2）

- **部署硬约束**：经典前后端分离（不同域名 + CORS，不假设同源反代）。
- **绑定硬约束**：双向显式账号绑定，严禁隐式自动绑定，不以邮箱作唯一标识。
- **Q1 双 Token（Bearer + CORS）**：短命 JWT Access Token + PG18 轮转 Refresh Token（强制 Rotation + 复用吊销整族）；OIDC 回调使用 60 秒一次性 **OIDC Exchange Code** 回跳前端换 Token。
- **Q2 本地登录**：支持「用户名/邮箱 + 密码」（`PasswordHash` 可空）；关闭公开匿名本地注册；仅 `Development` 显式开关保留 **DevMock**。
- **Q3 多 OIDC Provider**：静态配置 `Auth:Oidc:Providers` + `/api/auth/oidc/{provider}/...`，不做数据库动态 Provider 配置 UI；授权 `state` / PKCE (`S256`) / `nonce` 持久化在 PostgreSQL。
- **Q4 双向绑定 4 条硬规则**：
  1. 未绑定 OIDC 绑已有账号须现场验密；
  2. 已登录态绑定 `state` 强绑定 `principal_id` 防 CSRF；
  3. 全局 `(issuer, subject)` 唯一冲突严格拒绝；
  4. 无本地密码禁止解绑最后一个 **External Identity**。
- **Q5 动态注册与建号策略**：静态连接凭据留配置；全局 `AllowLocalRegistration`（默认关）、`AllowOidcCreateUser`（默认关）、`DefaultRole` 与按 Provider 覆盖的 `AllowedGroups` / `RequireInvite`（含邀请码）存入 PostgreSQL 由 **Instance Admin Console** 动态控制。
- **Q6 仓库初始化**：已完成 `AGENTS.md`、`docs/agents/`、`GLOSSARY.md`、`docs/adr/0001-*.md` 与本目录。
- **Q7 超管权限边界与引导**：独立 `IsInstanceAdmin`（与项目级 `AclRole` 解耦），通过 `Auth:BootstrapAdmin` 幂等引导（兼容存量 `gzzchh`），严禁自动提权首个 OIDC 用户，禁止禁用/撤销最后一个活跃超管。
- **Q8 跨域持有与重启无感自愈**：Access Token 仅存内存，Refresh Token 存 `localStorage`；唯一认证客户端 + `navigator.locks`/`BroadcastChannel` + 到期前 60 秒主动续期 + 区分 `unauthorized` 与 `transient (5xx/网络)` + 静态禁裸 `fetch` 护栏；密钥读取强制 `IsNullOrWhiteSpace` 回退并 `Trim()`。
- **Q9 新用户初始化与迁移**：新建 Human **Local User** 自动创建私有默认速记本；生产移除默认用户兜底与 `X-Principal-Id`；存量 `gzzchh` 幂等升级。
- **Q10 默认 TTL 与 `kid`**：Access Token 15 分钟（带 `kid`）、Refresh Token 30 天（绝对上限 90 天）、**OIDC Exchange Code** 60 秒、**Pending Link Ticket** 与 OIDC `state` 10 分钟。

## 垂直切片任务与依赖

| 序号 | Ticket | Blocked by | 状态 |
| :--- | :--- | :--- | :--- |
| 01 | [双 Token 本地登录、重启安全签名与统一认证客户端](./issues/01-dual-token-local-login-and-cors-foundation.md) | None | `done` |
| 02 | [多标签页刷新协同、主动续期与个人会话安全](./issues/02-multi-tab-refresh-sync-and-session-security.md) | 01 | `done` |
| 03 | [Instance Admin Console、初始超管引导与动态注册策略](./issues/03-instance-admin-console-and-registration-policy.md) | 01 | `done` |
| 04 | [多 OIDC Provider 静态配置与已绑定用户交换码登录](./issues/04-multi-oidc-providers-and-exchange-code-login.md) | 01 | `done` |
| 05 | [未绑定 OIDC 显式绑定与建号流程（Pending Link Ticket）](./issues/05-oidc-pending-link-and-explicit-user-creation.md) | 03, 04 | `done` |
| 06 | [已登录态手工绑定与解绑外部身份](./issues/06-authenticated-oidc-linking-and-unlink-guard.md) | 02, 04 | `done` |

```text
01 (首批前沿)
 ├── 02 ────────┐
 ├── 03 ──┐     ├── 06 (收敛层)
 └── 04 ──┼─────┘
          └── 05 (收敛层)
```

## 验证汇总

- **后端集成测试**：`dotnet test Noa.Atlas.slnx --logger "console;verbosity=minimal"` 通过（10/10，0 失败；含隔离 PostgreSQL 18、可控时钟、模拟后端重启与进程内 OIDC 上游替身）。
- **前端测试与构建**：`frontend` 下 `bun run test`（4/4 通过，含禁裸 `fetch` 静态护栏）、`bun run typecheck`（0 错误、0 重复自动导入告警）、`bun run build`（Client / Server / Nitro 完整构建成功）。
- **接口路径收敛备注**：实现中统一为 `/api/auth/config`、`/api/admin/settings`（`GET`/`PATCH` 均返回脱敏 `configuredProviders`）、`/api/auth/oidc/exchange`（含 `pending_link` 分支）、`/api/auth/oidc/link-existing`、`/api/auth/oidc/create-user`、`/api/auth/identities` 与统一前端回调页 `/auth/oidc/callback`。
