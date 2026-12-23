# 02: 多标签页刷新协同、主动续期与个人会话安全

**What to build:** 在双 Token 认证基础之上，解决多标签页并发续期互相踩踏与长时间挂机切回窗口的体验摩擦，并让 **Local User** 能在账号安全界面自助查看/吊销活跃会话以及设置或修改本地密码。

**Blocked by:** 01: 双 Token 本地登录、重启安全签名与统一认证客户端

**Status:** done

- [x] 前端唯一认证客户端通过 `navigator.locks` 实现跨标签页刷新互斥，并通过 `BroadcastChannel` 同步刷新后的会话信息/过期时间及登出事件；任意标签页登出后其余标签页立即清理内存状态并退出。
- [x] 前端根据 Access Token 过期时间安排到期前 60 秒主动续期，并在页面 `visibilitychange`（切回可见）与 `focus` 时检查并提前触发续期。
- [x] 后端提供 `GET /api/auth/sessions`（返回当前用户的活跃会话列表、设备/UA 摘要与最近时间，不暴露明文或完整哈希）、`DELETE /api/auth/sessions/{familyId}`（仅允许吊销本人会话族，跨用户操作返回 404）与 `POST /api/auth/logout-all`。
- [x] 后端提供 `POST /api/auth/password`：尚无本地密码的 **Local User** 可直接设置初始密码；已有本地密码的用户必须校验旧密码通过后才可更新。
- [x] 前端提供 `/settings/account` 账号安全界面，完整展示活跃会话列表与单条吊销按钮、以及首次设置/修改本地密码表单（并对齐 `lastUsedAt ?? issuedAt` 与 PAT 创建/过期字段）。
- [x] 前端 Vitest 覆盖刷新合并、瞬断恢复与登出广播；后端集成测试覆盖会话列表归属隔离、单会话吊销后对应 Refresh Token 立即失效、以及无密码设密与旧密码错误拒绝。
