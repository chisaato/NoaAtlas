# NoaAtlas 术语表

本表定义 NoaAtlas 身份、认证与权限领域的核心术语。仅记录概念边界，不包含实现细节。

## Local User

在 NoaAtlas 中拥有独立身份记录、权限归属与工作数据的本地用户账号，可配置本地密码，也可仅通过已绑定的 **External Identity** 登录。
_Avoid_: "本地账号"与外部登录混称；不要用邮箱作为用户的唯一身份标识。

## External Identity

由受信任的外部 OIDC Provider 颁发、以 `(issuer, subject)` 组合全局唯一标识的外部身份凭证，必须显式绑定到某个 **Local User** 后才能用于登录。
_Avoid_: 不要以邮箱或用户名匹配自动绑定外部身份。

## Pending Link Ticket

用户通过外部 OIDC 完成身份校验、但该 **External Identity** 尚未绑定任何 **Local User** 时签发的一次性短命票据，用于后续显式选择“绑定已有用户”或“新建用户”。
_Avoid_: 不要在未完成显式选择或未满足准入策略前直接创建 **Local User** 或发放正式登录会话。

## Refresh Token Family

由同一次登录产生、通过轮转不断派生新令牌的刷新令牌族；若已消耗的旧刷新令牌被再次使用，整族立即失效以阻断重放攻击。

## Instance Admin Console

仅面向实例级超级管理员开放的全局管理区域（类似 Plane God Mode 或 Jira 系统管理区），用于管理实例级准入策略与系统配置。
_Avoid_: 不要与单个项目的管理员角色混淆。

## OIDC Exchange Code

OIDC 回调验证成功后颁发的一次性短命交换码（60 秒），前端经由 CORS 接口凭此换取正式访问与刷新令牌，避免在 URL 或跨站 Cookie 中暴露令牌。
_Avoid_: 不要在重定向 URL 参数或跨站 Cookie 中直接下发正式 Access Token 或 Refresh Token。

## DevMock

仅在开发环境显式开启开关时生效的模拟身份模式，用于在无真实登录流程的本地调试阶段切换主体；生产环境强制关闭。
_Avoid_: 不要作为生产环境的未认证兜底身份机制。

## CLI Exchange Code

用户在浏览器完成 NoaAtlas 身份认证并显式确认授权后签发的一次性短命交换码（60 秒），CLI 结合 PKCE 校验码凭此换取正式双 Token 会话，复用所有上游认证方式（本地密码及任意外部 OIDC Provider）。
_Avoid_: 不要与 **OIDC Exchange Code** 混淆，也不要在 localhost 回调 URL 中直接下发正式 Access Token 或 Refresh Token。

## API Contract

由后端基于强类型请求与响应模型导出的 OpenAPI 3.0 契约快照，作为 Go CLI 客户端与未来多端 SDK 代码生成的唯一事实源。
_Avoid_: 不要在客户端手写与后端平行的 DTO 定义，也不要让契约快照与后端接口长期漂移。

## CLI Profile

CLI 本地保存的命名实例配置单元，用于隔离不同 NoaAtlas 实例的服务端地址、认证方式、默认项目与动态补全缓存。
_Avoid_: 不要将不同实例的令牌、会话或补全缓存混存在全局命名空间。
