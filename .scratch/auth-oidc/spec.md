# NoaAtlas 双 Token Bearer 认证、多 OIDC 显式双向绑定与超管后台规格

- **状态标签**：`ready-for-agent`
- **关联 ADR**：[0001-dual-token-bearer-auth-and-explicit-oidc-linking.md](../../docs/adr/0001-dual-token-bearer-auth-and-explicit-oidc-linking.md)
- **相关术语**：[GLOSSARY.md](../../GLOSSARY.md)

## Problem Statement

NoaAtlas 面向经典前后端分离部署（前端与后端位于不同域名，通过 CORS 通信，不假设同源反代），但当前骨架缺乏正式身份认证、授权隔离、多 OIDC 登录与账号管理能力：

- 所有接口默认回退到固定用户或信任调用方传入的 `X-Principal-Id` 请求头，未认证请求不会被拒绝，无法安全用于真实多用户或公网部署。
- 用户既无法通过本地密码登录，也无法接入多个外部 OIDC Provider 并安全地双向显式绑定 **Local User** 与 **External Identity**；若简单以邮箱匹配自动合并账号，在多 Provider 与邮箱变更场景下会造成账号接管风险。
- 实例缺少独立于项目级权限的 **Instance Admin Console**，运维人员无法在不修改配置文件和重启服务的情况下动态开关本地注册、OIDC 建号、组限制或邀请码准入。
- 参考项目 `ba-auto-sign` 在双 Token 改造后曾出现**后端重启后必须手动刷新前端页面，否则操作持续返回 401**的严重体验摩擦（源于空字符串密钥配置未回退、散落裸 `fetch` 绕过自动刷新、重启窗口 5xx/网络异常被误判为会话失效，以及多标签页并发刷新触发重放吊销整族），NoaAtlas 必须从第一天起在架构和护栏上彻底根治同类问题。

## Solution

建立一套适用于经典前后端分离部署的双 Token Bearer 认证、显式双向 OIDC 绑定与实例级动态准入体系：

- 后端统一签发短命 JWT Access Token 与 PostgreSQL 持久化轮转 Refresh Token（强制单次使用与重放吊销整族），签名密钥持久化并对空字符串配置安全回退，兼容既有 Agent / CLI API Token，生产环境强制拒绝未认证请求。
- 前端仅将 Access Token 保存在内存、Refresh Token 持久化在 `localStorage`，所有 API 请求统一经过唯一认证客户端（附静态扫描护栏禁用散落裸 `fetch`），实现 401 单次刷新重放、同页并发折叠、`navigator.locks` + `BroadcastChannel` 跨标签互斥刷新与登出广播、到期前主动续期，以及后端重启瞬断（5xx/网络异常）不丢登录态的无感自愈。
- 支持静态配置多 OIDC Provider，授权状态（`state` / PKCE `S256` / `nonce`）持久化在 PostgreSQL，零跨站关联 Cookie；已绑定用户通过 60 秒一次性 **OIDC Exchange Code** 回跳兑换双 Token；未绑定用户获得 10 分钟一次性 **Pending Link Ticket**，显式选择验密绑定已有 **Local User** 或按后台策略新建用户；已登录用户可在账号安全页手工绑定与解绑 **External Identity**。
- 提供独立于项目级 `AclRole` 的 **Instance Admin Console**，支持通过显式启动配置幂等引导首个超级管理员（兼容存量 `gzzchh`），动态控制本地注册开关、OIDC 建号开关、默认角色、按 Provider 覆盖的允许组与邀请码策略，以及用户启用/禁用与超管授权。

## User Stories

### 本地认证、无刷新自愈与会话安全

1. 作为 **Local User**，我希望使用用户名或邮箱搭配本地密码登录，以便安全进入我的个人与协作工作台。
2. 作为 **Local User**，我希望短命 Access Token 过期或后端服务重启后，无需手动刷新页面就能自动续期并完成正在进行的操作，以便不中断工作流。
3. 作为 **Local User**，我希望在后端重启的瞬断窗口（502/503/504 或网络中断）内不会被错误清空登录态或强制跳转登录页，以便服务恢复后继续操作。
4. 作为 **Local User**，我希望同时打开多个浏览器标签页工作时，并发续期不会互相踩踏触发重放检测而导致全部掉线，以便稳定使用多标签工作台。
5. 作为 **Local User**，我希望在一个标签页点击登出后，其他已打开的标签页立即同步退出登录状态，以便避免共享设备上的残留会话风险。
6. 作为 **Local User**，我希望在账号安全页面查看所有活跃登录会话（含设备/UA 摘要与最近时间）并单独吊销某一条会话，以便及时清理可疑或废弃设备。
7. 作为 **Local User**，我希望已泄露或被重放的旧 Refresh Token 一旦再次提交，整个 **Refresh Token Family** 立即失效并要求重新登录，以便阻断令牌窃取风险。
8. 作为 **Local User**，我希望能够设置或修改本地密码（包括仅通过 OIDC 创建、初始无密码的用户首次设密），以便按需启用密码登录方式。
9. 作为 **Local User**，我希望被禁用后所有现有 Access Token 与 Refresh Token 立即失效且无法再登录，以便管理员能即时收回访问权。

### 多 OIDC 登录与显式双向绑定

10. 作为用户，我希望在登录页动态看到当前实例已启用的所有 OIDC Provider 入口按钮，以便选择偏好的外部身份源登录。
11. 作为已绑定 **External Identity** 的用户，我希望完成 OIDC 回调后经由一次性短命 **OIDC Exchange Code** 安全兑换正式双 Token 并返回原目标页面，以便不在 URL 或跨站 Cookie 中暴露正式令牌。
12. 作为使用尚未绑定 **External Identity** 的用户，我希望回调后获得一次性 **Pending Link Ticket** 并进入显式选择页面，而不是被系统根据邮箱自动合并到某个已有账号，以便避免账号混淆与接管风险。
13. 作为持有 **Pending Link Ticket** 的用户，我希望选择“绑定已有 **Local User**”并现场验证目标账号的本地密码后完成绑定与登录，以便安全关联既有工作数据。
14. 作为持有 **Pending Link Ticket** 且后台允许建号的用户，我希望选择“新建 **Local User**”，即使不设本地密码也能创建账号、自动获得私有默认速记本并完成登录，以便零门槛开始使用。
15. 作为持有 **Pending Link Ticket** 的用户，如果我填写的预填邮箱已与已有 **Local User** 冲突，我希望系统明确提示修改邮箱或留空，而不是自动合并或报错崩溃，以便保持邮箱非唯一身份键的原则。
16. 作为已登录的 **Local User**，我希望在账号安全页面主动发起绑定新的 **External Identity**，且授权 `state` 强制绑定到我当前的主体身份以防 CSRF，以便安全挂接多个外部登录源。
17. 作为已登录的 **Local User**，当我尝试绑定的 `(issuer, subject)` 已经归属其他 **Local User** 时，我希望系统严格拒绝并提示冲突，以便杜绝跨账号抢占外部身份。
18. 作为已登录的 **Local User**，我希望在账号安全页面查看并解绑已挂接的 **External Identity**；若我尚未设置本地密码且这是最后一个外部身份，系统应阻止解绑并提示先设置本地密码，以便防止自我锁死。

### Instance Admin Console 与动态准入策略

19. 作为部署运维人员，我希望通过显式启动配置 `Auth:BootstrapAdmin` 幂等引导首个超级管理员（兼容升级存量 `gzzchh` 用户），且系统绝不会自动将第一个 OIDC 登录用户提权为超管，以便安全完成冷启动。
20. 作为超级管理员，我希望在 **Instance Admin Console** 中动态开关全局本地注册（`AllowLocalRegistration`，默认关闭）与全局 OIDC 建号（`AllowOidcCreateUser`，默认关闭），以便无需改配置重启即可收放注册入口。
21. 作为超级管理员，我希望按 OIDC Provider 覆盖允许的用户组（`AllowedGroups`）和是否强制邀请码（`RequireInvite`），以便对不同外部身份源实施差异化准入。
22. 作为超级管理员，我希望创建、查看并作废带有最大使用次数与过期时间的邀请码，以便在关闭开放注册时按需发放受控准入凭证。
23. 作为超级管理员，我希望在 **Instance Admin Console** 查看用户列表、启用或禁用用户、授予或撤销其他用户的超管权限，且系统阻止禁用或撤销最后一个活跃超管，以便防止实例失去管理入口。
24. 作为超级管理员，我希望在 **Instance Admin Console** 只读查看静态配置的 OIDC Provider 启用状态与连接摘要，以便核对部署配置而不引入数据库明文凭据风险。
25. 作为普通项目成员或项目管理员，我希望无法访问任何实例级管理接口（统一返回 403），以便实例级权限与项目级 `AclRole` 严格隔离。

### Agent / CLI 与部署运维

26. 作为 Agent / MCP / CLI 使用者，我希望既有的 API Token（PAT）继续通过 `Authorization: Bearer` 或 `X-Api-Key` 无缝调用受保护接口且不受 JWT 过期机制影响，以便现有自动化工具无需改造成本。
27. 作为部署运维人员，我希望仅通过配置 CORS 允许源白名单与前端公共 API 基址即可完成独立域名部署，且重启后端服务时持久化签名密钥与数据库会话不失效，以便获得可预期的运维体验。
28. 作为本地开发者，我希望仅在 Development 环境且显式开启 `DevMock` 开关时保留主体切换兜底，且生产环境绝对禁止启用，以便兼顾本地快速调试与线上安全底线。

## Implementation Decisions

### 身份与持久化数据模型

- **Local User 扩展**：增加可空的 `PasswordHash`、布尔型 `IsInstanceAdmin`（默认 `false`）和 `IsDisabled`（默认 `false`）。`Email` 改为可空，并改用仅对非空归一化邮箱生效的部分唯一索引，确保邮箱绝不作为 OIDC 身份键；OIDC 新建用户如邮箱冲突则提示修改或留空，禁止隐式合并。
- **Refresh Token（会话族）**：单独持久化，仅保存令牌的 SHA-256 哈希；记录 `FamilyId`、`PrincipalId`、`UsedAt`、`RevokedAt`、`RevokedReason`、`ExpiresAt`、`AbsoluteExpiresAt`、创建与最近使用时间、设备/UA 摘要。轮转时对旧行加排他行锁（`FOR UPDATE`），检测 `UsedAt` 非空时立即吊销整个 `FamilyId`（`refresh-replay`）。
- **External Identity**：持久化外部身份绑定，对 `(Issuer, Subject)` 建立全局唯一约束，关联 `PrincipalId`、`ProviderKey`、外部展示信息快照与绑定时间。
- **OIDC Auth State**：持久化授权流程状态，包含一次性 `State` 哈希、`Purpose`（`Login` 或 `Link`）、`PrincipalId`（`Link` 模式下必填且强绑定发起者）、`ProviderKey`、PKCE `CodeVerifier`、`Nonce`、`ReturnUrl`、`ExpiresAt`（10 分钟）与 `ConsumedAt`。不依赖易在跨域或反向代理下丢失的关联 Cookie。
- **OIDC Exchange Code**：哈希存储 60 秒一次性交换码，绑定目标会话签发信息与 `ConsumedAt`，单次消费后立即作废。
- **Pending Link Ticket**：哈希存储 10 分钟一次性票据，记录 `ProviderKey`、`Issuer`、`Subject`、外部展示声明与 `Groups` 快照及 `ConsumedAt`。
- **Instance Auth Settings**：单例动态策略表，包含 `AllowLocalRegistration`（默认 `false`）、`AllowOidcCreateUser`（默认 `false`）与 `DefaultRole`。
- **OIDC Provider Policy**：按 `ProviderKey` 存储动态覆盖策略，包含 `AllowedGroups`（为空表示不限组）与 `RequireInvite`（默认 `false`）。
- **Registration Invite**：持久化邀请码哈希与展示前缀、`MaxUses`、`UsedCount`、`ExpiresAt`、`RevokedAt`、创建者与创建说明。

### 认证、授权与环境边界

- **统一凭证识别**：后端按凭证特征清晰区分既有 PAT API Token 与 JWT Access Token（例如基于 `noa_` 前缀与 JWT 三段式结构分别校验）；禁用用户或对应会话已吊销的 JWT 立即拒绝。
- **严格未认证拒绝**：生产路径彻底移除默认用户兜底与 `X-Principal-Id` 请求头信任，所有受保护接口未认证一律返回 `401 Unauthorized`。
- **DevMock 环境门控**：仅当宿主环境为 `Development` 且显式配置 `Auth:DevMock:Enabled = true` 时，才允许回退到 `DevMock` 主体切换逻辑；非 Development 环境即使误配开关也必须强制关闭并输出告警。
- **实例超管授权策略**：定义独立的 `InstanceAdmin` 授权策略（校验当前主体为活跃且 `IsInstanceAdmin == true`），保护所有 `/api/admin/**` 接口，非超管统一返回 `403 Forbidden`，与项目级 `AclRole` 完全解耦。
- **经典前后端分离 CORS**：后端显式配置允许源白名单、允许方法与请求头（含 `Authorization`、`Content-Type`），不假设同源反代，不依赖跨站 Cookie。
- **安全回跳校验**：OIDC `ReturnUrl` 仅允许相对路径或命中 CORS 允许源白名单的绝对 URL，阻断开放重定向。

### 密钥持久化与防重启失效

- **JWT HS256 签名密钥读取**：优先读取 `Auth:Jwt:SigningKey`，判定条件必须使用 `string.IsNullOrWhiteSpace`（绝不使用 `is not null` 或 `??`），读取后执行 `Trim()`。
- **落盘回退策略**：未配置显式密钥时，按 `Auth:KeyDirectory` → `DataProtection:KeyDirectory` → 默认应用密钥目录顺序解析（同样使用 `IsNullOrWhiteSpace` + `Trim()`），在该目录下原子创建 `jwt-signing.key`（至少 32 字节随机密钥，Unix 权限 `0600`，并发创建互斥，读取后 `Trim()`）。
- **令牌标识与默认 TTL**：JWT 头部携带 `kid`（密钥摘要短指纹），为未来平滑轮换预留能力；默认值固定为 Access Token 15 分钟、Refresh Token 30 天轮转续期（绝对上限 90 天）、**OIDC Exchange Code** 60 秒、**Pending Link Ticket** 与 `OIDC Auth State` 10 分钟。

### HTTP API 契约

- **公开引导与本地认证**：
  - `GET /api/auth/providers`：返回是否允许本地注册（`allowLocalRegistration`）、已启用 OIDC Provider 列表（键名、展示名等只读非敏信息）及当前是否开启 `DevMock`。
  - `POST /api/auth/login`：支持用户名或归一化邮箱 + 密码登录，返回 Access Token、过期时间、Refresh Token 与当前用户信息。
  - `POST /api/auth/register`：受 `AllowLocalRegistration` 动态开关门控，关闭时返回 `403`；成功后原子创建 **Local User** 与私有默认速记本并签发双 Token。
  - `POST /api/auth/refresh`：凭 Refresh Token 原子轮转签发新双 Token；已消耗令牌重放时吊销整族并返回 `401`；无效/过期/禁用均返回 `401`。
  - `POST /api/auth/logout`：吊销当前 Refresh Token 所属会话族并幂等返回成功。
- **个人身份、会话与密码管理（需认证）**：
  - `GET /api/me`：扩展返回 `isInstanceAdmin`、`hasLocalPassword` 与 `email`。
  - `GET /api/auth/sessions`：列出当前用户的所有活跃会话（不含令牌明文或完整哈希）。
  - `DELETE /api/auth/sessions/{id}`：仅允许吊销当前用户自己的会话族。
  - `POST /api/auth/password`：无本地密码用户允许直接设置初始密码；已有本地密码用户必须验证旧密码后更新。
- **OIDC 登录与双向显式绑定**：
  - `GET /api/auth/oidc/{provider}/login`：校验 Provider 存在且启用，写入 `Purpose = Login` 的 `OIDC Auth State`（含 PKCE `S256`、`nonce`、校验后的 `ReturnUrl`），重定向至上游授权端点。
  - `GET /api/auth/oidc/{provider}/callback`：严格校验并单次消费 `OIDC Auth State`、换取令牌、验证 ID Token 签名/`iss`/`aud`/`nonce`/`exp`：
    - `Login` 分支：命中已有 **External Identity** 时签发 60 秒 **OIDC Exchange Code** 并回跳前端回调页；未命中时签发 10 分钟 **Pending Link Ticket** 并回跳前端显式绑定页，**绝不按邮箱自动绑定**。
    - `Link` 分支：核验目标 `PrincipalId` 有效且活跃；若 `(issuer, subject)` 已被任一用户占用则拒绝（返回冲突结果回跳账号安全页提示 `409`）；否则完成绑定并回跳账号安全页。
  - `POST /api/auth/oidc/exchange`：凭一次性 **OIDC Exchange Code** 兑换正式双 Token 与返回路径。
  - `GET /api/auth/oidc/pending/{ticket}`：返回票据对应外部展示信息与**按后台实时策略计算的建号许可状态**（是否允许新建用户、是否需要邀请码、当前用户组是否满足 `AllowedGroups`）。
  - `POST /api/auth/oidc/pending/link-existing`：凭有效票据、目标账号标识与本地密码现场验密后完成绑定、消费票据并签发双 Token。
  - `POST /api/auth/oidc/pending/create-user`：凭有效票据按实时策略校验 `AllowOidcCreateUser`、`AllowedGroups`、`RequireInvite`（原子扣减邀请码使用次数）与可选邮箱冲突校验；通过后创建无密码（`PasswordHash = null`）**Local User**、自动初始化私有默认速记本、绑定外部身份、消费票据并签发双 Token。
  - `POST /api/auth/oidc/{provider}/link/start`（需认证）：将新生成的 `Purpose = Link` `OIDC Auth State` 强绑定到当前 `principal_id`，返回上游授权跳转 URL 供前端跳转。
  - `GET /api/auth/external-identities`（需认证）：列出当前用户已绑定的外部身份列表。
  - `DELETE /api/auth/external-identities/{id}`（需认证）：仅允许解绑本人外部身份；若 `PasswordHash == null` 且这是最后一个 **External Identity**，返回 `409` 阻止解绑。
- **Instance Admin Console（需 `InstanceAdmin`）**：
  - `GET /api/admin/auth-settings` / `PUT /api/admin/auth-settings`：读写全局动态策略，并随 `GET` 返回静态配置的 OIDC Provider 只读摘要及其覆盖策略。
  - `GET /api/admin/oidc-policies/{provider}` / `PUT /api/admin/oidc-policies/{provider}`：按 Provider 读写 `AllowedGroups` 与 `RequireInvite`。
  - `GET /api/admin/invites` / `POST /api/admin/invites` / `DELETE /api/admin/invites/{id}`：列出、创建（仅创建响应返回一次明文邀请码）与作废邀请码。
  - `GET /api/admin/users` / `PATCH /api/admin/users/{id}`：查询用户（含 `isInstanceAdmin`、`isDisabled`、`hasLocalPassword`、已绑定 Provider 数量），支持启用/禁用与超管授权变更；若操作会导致活跃超管人数归零则返回 `409`。

### 新用户初始化与存量默认用户迁移

- 提取统一的用户初始化逻辑：无论通过本地注册、OIDC 新建用户还是其他建号入口创建 Human **Local User**，都在同一事务内自动创建一个私有默认速记本（`IsImplicit = true`、`Visibility = Private`、绑定默认极简二态工作流）。
- 启动时执行幂等引导逻辑：当数据库中不存在任何活跃超管时，检查显式配置 `Auth:BootstrapAdmin`（支持指定用户名、邮箱与初始密码）；若命中存量用户（如 `gzzchh`）则升级为 `IsInstanceAdmin = true` 并在缺失密码时补齐密码哈希；若不存在则创建并初始化私有默认速记本；若未配置则记录明确的启动告警日志，绝不自动提权任何后续 OIDC 用户。

### 前端架构与交互范围

- **独立后端基址**：通过公共运行时配置（`apiBase`）直连后端独立域名，不假设 Nitro 同源反代；未配置时可回退相对路径以兼容单机开发代理。
- **唯一认证客户端**：Access Token 仅放内存，Refresh Token 存 `localStorage`。所有 `/api/` 请求统一经由该客户端发送：
  - 自动注入 `Authorization: Bearer`；
  - 遇 `401` 时进行同页并发折叠与单次刷新重放（非幂等操作保留可配置的禁止重放选项）；
  - 使用 `navigator.locks` 与 `BroadcastChannel` 实现跨标签页刷新互斥、新令牌/过期时间广播与登出同步；
  - 依据 Access Token 过期时间安排到期前 60 秒主动续期，并在 `visibilitychange` / `focus` 时检查并提前续期；
  - 刷新结果严格分为 `refreshed` / `unauthorized (401/403)` / `transient (5xx/网络异常)`：仅在 `unauthorized` 时清空本地 Refresh Token 并跳转 `/login`，`transient` 必须保留状态并把错误返回调用方，确保重启窗口恢复后无刷新自愈。
- **页面范围**：
  - `/login`：本地用户名/邮箱+密码登录、按 `/api/auth/providers` 动态渲染 OIDC 入口按钮，仅在 `allowLocalRegistration` 为真时展示注册页签。
  - `/auth/oidc/callback`：读取一次性 **OIDC Exchange Code** 调用兑换接口，写入令牌后跳转回安全目标页。
  - `/auth/oidc/pending`：拉取 **Pending Link Ticket** 状态，始终提供“绑定已有账号（现场验密）”，仅在后台实时策略允许时展示“新建本地用户”（并按需显示邀请码输入与邮箱冲突提醒）。
  - 账号安全区域（可作为独立设置页或入口面板）：查看与吊销活跃会话、设置或修改本地密码、查看已绑定的 **External Identity**、发起绑定新 Provider 与解绑（展示无密码防锁死提示）。
  - `/admin`（**Instance Admin Console**）：仅对 `isInstanceAdmin` 用户展示入口与内容，包含全局认证策略开关、按 Provider 策略覆盖、只读静态 Provider 状态、邀请码管理、用户列表与权限/启用状态管理。

## Testing Decisions

- **好测试标准**：仅验证外部可观测行为（HTTP 状态码、CORS 响应头、响应体字段、数据库持久化状态、客户端重放/跳转/存储副作用），不断言内部私有方法或具体实现结构。
- **最高测试接缝（全栈仅 2 个接缝）**：
  1. **后端 HTTP 集成接缝**：使用真实 ASP.NET Core 托管工厂与真实 PostgreSQL 18（运行真实迁移、CORS、认证与授权中间件），仅在系统最外边界替身两项依赖：① 可控时间源（验证 15 分钟、60 秒、10 分钟、30 天/90 天过期与轮转）；② 进程内 OIDC 上游 HTTP 替身（模拟 Discovery / JWKS / Token / UserInfo，可按测试场景返回不同 `issuer`、`subject`、`groups` 与邮箱）。通过“共用同一密钥目录与同一 PostgreSQL 数据库重建第二个托管实例”真实模拟后端重启。
  2. **前端认证客户端与静态护栏接缝**：使用 Vitest 在唯一认证客户端边界运行测试（仅替身 `fetch`、`localStorage`、`BroadcastChannel`、`navigator.locks` 与计时器），验证 401 刷新重放、同页并发折叠、跨标签锁互斥与登出广播、主动续期、5xx/网络瞬断不清状态且恢复后自愈；并包含一条静态扫描测试，禁止认证客户端之外直接调用裸 `fetch` 访问 `/api/` 或 `/auth/`。
- **既有测试基线**：仓库当前尚无任何前后端测试工程（Prior art 为空），由 Ticket 01 率先建立这两个最小可复用的测试接缝，后续所有 Ticket 直接复用，不再引入多余测试层。

## Out of Scope

- 数据库动态增删或编辑 OIDC Provider 的 Client ID / Secret / Discovery URL 界面（已明确仅支持静态配置）。
- 基于邮箱或用户名匹配的隐式自动绑定或自动账号合并。
- 邮件发送服务（SMTP 找回密码、邮箱验证链接、邮件发送邀请码）。
- MFA / TOTP / Passkey / WebAuthn、LDAP / SAML 2.0、SCIM 组织同步。
- 项目级 `AclRole` 模型的重新设计，或 Orchard Core 多租户（Shell）拆分。

## Further Notes

- 持续警惕 `ba-auto-sign` 踩过的两个根因陷阱：① 任何密钥或目录配置读取都必须使用 `string.IsNullOrWhiteSpace` 判定回退并 `Trim()`，禁止使用 `??` 或 `is not null`；② 后续所有前端功能开发必须走唯一认证客户端，静态扫描护栏必须在自动化测试中保持常绿。
- 启用正式认证后，原有工作台在未登录访问 `/` 时应能顺畅跳转 `/login`，而已有 Agent MCP 调用凭静态 API Token 保持向后兼容。
