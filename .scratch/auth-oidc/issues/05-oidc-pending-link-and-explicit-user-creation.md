# 05: 未绑定 OIDC 显式绑定与建号流程（Pending Link Ticket）

**What to build:** 当用户完成 OIDC 验证但 `(issuer, subject)` 尚未绑定任何 **Local User** 时，颁发 10 分钟一次性 **Pending Link Ticket** 并引导用户显式选择“验密绑定已有账号”或“按超管后台实时策略新建无密码用户”，严禁任何基于邮箱的隐式自动绑定。

**Blocked by:** 03: Instance Admin Console、初始超管引导与动态注册策略; 04: 多 OIDC Provider 静态配置与已绑定用户交换码登录

**Status:** done

- [x] 回调命中未绑定 `(issuer, subject)` 时，即使上游返回的邮箱与已有 **Local User** 相同，也绝不自动绑定，而是持久化 `pending_link_tickets` 并经一次性交换码由 `POST /api/auth/oidc/exchange` 返回 `outcome: "pending_link"` 及 10 分钟一次性票据（URL 中不直接携带票据）。
- [x] `POST /api/auth/oidc/exchange` 返回外部身份展示摘要与按 **Instance Admin Console** 实时策略计算出的建号许可状态（`canCreateUser`、`createUserBlockedReason`、`requireInvite`）。
- [x] 提供 `POST /api/auth/oidc/link-existing`：必须现场验证目标 **Local User** 的本地密码（失败不消费票据并返回 401）；密码正确且 `(issuer, subject)` 无冲突时完成绑定、消费票据并签发双 Token。
- [x] 提供 `POST /api/auth/oidc/create-user`：严格校验 `AllowOidcCreateUser`、Provider 的 `AllowedGroups` 与 `RequireInvite`（需要邀请码时 `FOR UPDATE` 原子扣减可用次数）；若预填邮箱冲突返回 409 提示；通过后创建无密码（`PasswordHash = null`）**Local User**、自动初始化私有默认速记本、绑定 **External Identity**、消费票据并签发双 Token。
- [x] 前端在统一 `/auth/oidc/callback` 页面内承接 `pending_link` 分支：始终展示“绑定已有账号”表单，仅在实时策略允许时展示“创建新账号”表单（按需展示邀请码输入框与冲突错误提示），处理票据过期/已消费友好提示。
- [x] 后端集成测试（复用进程内 OIDC 替身）覆盖：同邮箱绝不自动绑定、验密失败不消费票据、验密成功绑定并登录、建号开关关闭返回 403、不满足 `AllowedGroups` 拒绝建号、启用 `RequireInvite` 时缺少或超限邀请码拒绝且成功原子扣减、无密码建号自动获得私有默认速记本、票据过期与二次消费拒绝。
