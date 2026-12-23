# 06: 已登录态手工绑定与解绑外部身份

**What to build:** 让已登录的 **Local User** 能在账号安全界面主动挂接新的 **External Identity**（`state` 强绑定当前主体防 CSRF，冲突严格拒绝）或解绑已有外部身份，并强制阻止无本地密码用户解绑最后一个外部身份以免自我锁死。

**Blocked by:** 02: 多标签页刷新协同、主动续期与个人会话安全; 04: 多 OIDC Provider 静态配置与已绑定用户交换码登录

**Status:** done

- [x] 提供需认证的 `POST /api/auth/oidc/{provider}/link/start`，将 `Flow = "Link"` 的 `OIDC Auth State` 强绑定到当前 `principal_id` 并返回授权跳转地址供前端跳转（不依赖跨站 Cookie 或 URL 携带 Bearer）。
- [x] OIDC 回调处理 `Link` 分支：严格验证并单次消费 `state` 及对应 `principal_id` 活跃状态；若 `(issuer, subject)` 已被其他 **Local User** 绑定则回跳 `identity_already_linked` 错误；未占用则写入 **External Identity** 并经一次性交换码回跳成功状态。
- [x] 提供需认证的 `GET /api/auth/identities`（返回当前用户已绑定的外部身份列表与 `canUnlink`）与 `DELETE /api/auth/identities/{id}`（仅允许操作本人记录；若 `PasswordHash == null` 且这是最后一个 **External Identity** 则返回 409 拒绝解绑）。
- [x] 前端 `/settings/account` 页面接入“绑定新外部身份”与“解绑”按钮、回调结果提示，以及无本地密码且仅剩单个外部身份时的防锁死提示。
- [x] 后端集成测试（复用进程内 OIDC 替身）覆盖：`link/start` 未认证 401、`state` 强绑定防伪造/跨主体重放、`(issuer, subject)` 已被他人占用拒绝、正常绑定与列表展示、无本地密码禁止解绑最后一个外部身份（409）、设置密码或绑定第二个身份后可正常解绑。
