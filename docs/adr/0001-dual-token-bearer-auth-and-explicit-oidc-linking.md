# 0001. 双 Token Bearer 认证与显式双向 OIDC 绑定

- **状态**：Accepted
- **日期**：2026-12-24

## 背景（Context）

NoaAtlas 面向**经典前后端分离部署**（前端与后端位于不同域名，通过 CORS 通信，不假设同源反代），同时需要支持多 OIDC Provider 登录与本地密码登录。现有骨架仅通过 `X-Principal-Id` 或静态 API Token 识别主体，并在缺失时兜底到默认用户，无法用于正式多用户部署。

同时，参考项目 `ba-auto-sign` 在双 Token 改造后出现了**后端重启后必须刷新前端页面，否则操作持续返回 401**的体验摩擦。经排查，其根因包括：

1. JWT 签名密钥读取逻辑将空字符串配置视为有效值，而非回退到持久化密钥目录；
2. 大量前端请求绕过统一认证客户端直接调用原生 `fetch()`，遇到 401 不触发静默刷新与重放；
3. 刷新失败未区分“认证失效（401/403）”与“重启瞬断（5xx/网络异常）”，导致重启窗口内误清状态或踢回登录页；
4. 缺少跨标签页刷新锁，并发标签页同时轮转同一 Refresh Token 可能触发重放检测并吊销整族。

## 决策（Decision）

1. **双 Token（Bearer + CORS）**（Q1）：
   - 后端统一签发短命 JWT Access Token 与存储在 PostgreSQL 18 中的可轮转 Refresh Token。
   - 前端通过 `Authorization: Bearer` 携带 Access Token，不依赖跨站 Cookie。
   - Refresh Token 强制单次轮转（Rotation），检测复用时立即吊销整个 **Refresh Token Family**。
   - OIDC 回调完成后通过一次性短命交换码回跳前端兑换双 Token，避免在 URL 或跨站 Cookie 中直接暴露正式令牌。
2. **本地密码登录与环境边界**（Q2）：
   - 支持本地「用户名/邮箱 + 密码」登录；**Local User** 的 `PasswordHash` 可为空（仅通过 OIDC 登录的用户可无本地密码）。
   - 关闭公开匿名本地注册；仅在 Development 环境显式开启开关时保留 `DevMock`。
3. **多 OIDC Provider 静态配置**（Q3）：
   - 通过配置项 `Auth:Oidc:Providers` 与路由 `/auth/oidc/{provider}/...` 支持多 Provider。
   - Provider 连接信息来自配置文件或环境变量，不做数据库动态 Provider 配置 UI。
4. **双向显式账号绑定**（Q4）：
   - 严禁基于邮箱或用户名做隐式自动绑定，不以邮箱作唯一标识。
   - 未绑定的 **External Identity** 绑定已有 **Local User** 时必须现场验证本地密码。
   - 已登录态发起的 OIDC 绑定流程必须将 `state` 强绑定到当前 `principal_id` 以防 CSRF。
   - `(issuer, subject)` 全局唯一，冲突时严格拒绝。
   - 无本地密码的 **Local User** 禁止解绑最后一个 **External Identity**。
5. **后端重启无感自愈与跨域会话持有**（Q8，吸收 `ba-auto-sign` 教训）：
   - 密钥读取统一使用 `string.IsNullOrWhiteSpace` 判定回退并 `Trim()`，持久化签名密钥与 Refresh Token 记录，重启后既有有效令牌不失效。
   - 短命 JWT Access Token 仅存前端内存，Refresh Token 持久化在 `localStorage`（不依赖跨站 Cookie），配合严格 CSP、强制单次轮转与复用吊销整族缓解 XSS 风险。
   - 前端所有 API 请求必须经由统一认证客户端（禁止散落裸 `fetch()`），并配静态扫描护栏测试。
   - 刷新逻辑必须严格区分“认证失效（401/403）”与“后端重启瞬断（5xx/网络异常）”，瞬断不得清空会话或强制跳登录页。
   - 通过 `navigator.locks` 与 `BroadcastChannel` 实现多标签页刷新互斥与登出同步，并在到期前 60 秒及窗口唤醒时主动续期，避免并发轮转误触发重放吊销。
6. **静态连接与动态策略拆分**（Q5）：
   - OIDC Provider 连接信息与凭据继续留配置文件或环境变量（遵循 Q3）。
   - 全局注册与建号策略存入 PostgreSQL，由 **Instance Admin Console** 动态开关，包括 `AllowLocalRegistration`（默认关闭）、`AllowOidcCreateUser`（默认关闭）、`DefaultRole`，以及按 Provider 覆盖的 `AllowedGroups` / `RequireInvite`（含邀请码管理）。
7. **实例级超管权限边界与引导**（Q7）：
   - 在 **Local User** 上引入独立 `IsInstanceAdmin` 标识，与项目级 `AclRole` 完全解耦。
   - 数据库尚无任何超管时，仅通过显式启动配置 `Auth:BootstrapAdmin` 幂等引导首个超管（兼容存量用户），**严禁**自动提权首个 OIDC 登录用户。
   - 后续补充（2026-12-25）：未启用 `Auth:BootstrapAdmin` 且数据库尚无任何人类用户时，允许经由 Web OOBE（`/setup` / `POST /api/auth/setup`，支持可选 `Auth:SetupToken` 保护与 `instance_settings` 行锁防并发抢注）强制创建首个本地账号密码型应急超管及初始默认工作空间，并在未初始化期间拦截 `register` 与 `oidc/create-user` 旁路建号。
   - 禁止撤销或禁用最后一个活跃超管，防止实例管理锁死。
8. **OIDC 状态持久化**：
   - OIDC 授权流程的 `state`、PKCE（`S256`）`code_verifier` 与 `nonce` 统一持久化在 PostgreSQL，不依赖易在跨域或代理下丢失损坏的关联 Cookie。
   - 已登录态发起的绑定流程经由携带 Bearer 令牌的 `POST .../link/start` 接口获取授权跳转地址，将 `state` 强绑定到当前 `principal_id`。
9. **新用户建号初始化与存量默认用户迁移**（Q9）：
   - 所有新建 Human **Local User** 自动创建私有默认速记本（`IsImplicit = true`、`Visibility = Private`）。
   - 生产环境彻底移除默认用户兜底与 `X-Principal-Id` 伪造，仅在 Development 且显式开启 `DevMock` 开关时保留。
   - 存量 `gzzchh` 默认用户通过 `Auth:BootstrapAdmin` 或一次性管理命令幂等升级为超管并设置本地密码（或随后显式绑定 **External Identity**）。
10. **默认 TTL 与签名密钥标识**（Q10）：
    - JWT Access Token：15 分钟，头部携带 `kid` 以便后续平滑轮换签名密钥。
    - Refresh Token：30 天轮转续期，绝对生命周期上限 90 天。
    - **OIDC Exchange Code**：60 秒（单次消费）。
    - **Pending Link Ticket** 与 OIDC `state`：10 分钟（单次消费）。

## 理由与权衡（Rationale / Trade-offs）

- 选择 Bearer 双 Token 而非 HttpOnly Cookie：跨域名部署下 Cookie 受 `SameSite`、`Secure` 与 CORS 凭据策略限制更脆，Bearer + 交换码模型在前后端分离与 CLI/MCP 生态中边界更清晰。
- 代价：Refresh Token 持久化在 `localStorage` 需依赖严格 CSP、短命 Access Token、强制单次轮转及复用吊销整族来收敛 XSS 风险；前端必须维护统一的认证客户端、跨标签互斥锁与静态护栏。
- 强制显式双向绑定增加了首次绑定一步操作，但彻底杜绝了因邮箱变更、多 Provider 声明不可信或账号抢注引发的接管风险。
- 将 OIDC `state`/PKCE 存入 PostgreSQL 略微增加了数据库读写，但消除了跨域回调场景下关联 Cookie 丢失导致的登录失败。

## 后果（Consequences）

- 后续所有后端受保护接口必须拒绝未认证请求（返回 401），移除生产路径的默认用户兜底与 `X-Principal-Id` 伪造。
- 前端与 OpenAPI 客户端需从骨架期就内置统一认证客户端、跨标签刷新互斥、瞬断保护与静态扫描护栏。
- OIDC 建号开关与实例级准入策略统一落在 PostgreSQL 并由 **Instance Admin Console** 动态管理，静态配置仅保留 OIDC Provider 连接凭据、`Auth:BootstrapAdmin` 与 `DevMock` 开关。
- 完整规格与垂直切片任务见 `.scratch/auth-oidc/`。
