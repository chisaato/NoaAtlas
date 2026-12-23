# 04: 多 OIDC Provider 静态配置与已绑定用户交换码登录

**What to build:** 支持通过配置文件/环境变量静态接入多个 OIDC Provider（零数据库动态凭据 UI、零跨站关联 Cookie），使已绑定 **External Identity** 的用户能够完成 Authorization Code + PKCE 认证并经由 60 秒一次性 **OIDC Exchange Code** 安全兑换正式双 Token 登录。

**Blocked by:** 01: 双 Token 本地登录、重启安全签名与统一认证客户端

**Status:** done

- [x] 支持 `Auth:Oidc:Providers` 静态多 Provider 配置，并通过 `GET /api/auth/config` 向前端输出启用的 Provider 键名与展示信息（不含密钥）。
- [x] 持久化 `oidc_auth_states`（一次性 `state` 哈希、`Flow`、`ProviderKey`、PKCE `S256` `CodeVerifier`、`Nonce`、经白名单校验防开放重定向的 `ReturnUrl`、10 分钟过期时间与 `ConsumedAt`），全程不依赖跨站关联 Cookie。
- [x] 持久化 `external_identities` 表，对 `(Issuer, Subject)` 建立全局唯一约束并关联 `PrincipalId`；持久化 60 秒一次性 `oidc_exchange_codes`（仅存哈希与 `ConsumedAt`）。
- [x] 交付 `GET /api/auth/oidc/{provider}/login`、`GET /api/auth/oidc/{provider}/callback` 与 `POST /api/auth/oidc/exchange`；严格校验 `state` 单次消费、ID Token 签名/`iss`/`aud`/`nonce`/`exp`，命中已绑定 `(issuer, subject)` 时签发 **OIDC Exchange Code** 回跳前端回调页，过期/伪造/复用交换码均返回 400/401。
- [x] 前端 `/login` 动态渲染多 OIDC Provider 登录按钮，交付 `/auth/oidc/callback` 页面完成交换码兑换双 Token 并跳回安全目标页。
- [x] 在后端集成测试接缝中接入进程内 OIDC 上游 HTTP 替身，端到端验证：多 Provider 登录跳转与回调、PKCE/`nonce`/`state` 校验与重放拒绝、开放重定向拦截、已绑定用户通过交换码换双 Token 成功、交换码过期与二次使用拒绝。
