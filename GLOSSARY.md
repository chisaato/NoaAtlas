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

仅面向实例级超级管理员（`Instance Admin`）开放的全局管理区域（类似 Plane God Mode 或 Jira 系统管理区），用于管理实例级准入策略与系统配置。
_Avoid_: 不要与 **Workspace** 的 `Owner` / `Admin` 或单个项目的 `Project Admin` 混淆；实例超管负责全局系统治理，不自动享有具体空间内的业务项目读写权，也不可窥探个人 `Private` 项目。

## Workspace

组织或团队级的协作边界容器，用于统一承载成员池、项目集合、跨项目 Cycle、空间级共享视图与空间级自定义工作流；单个 **Local User** 可同时加入多个 **Workspace**，且成员身份是访问空间内一切资源的前置门槛。
_Avoid_: 不要与 **Instance Admin Console** 管理的实例级边界混淆，也不要把 **Workspace** 等同于“空间内所有项目默认全员公开”。

## WorkspaceRole

成员在特定 **Workspace** 内的空间级角色（`Guest`、`Member`、`Admin`、`Owner`），决定其空间管理权限以及对 `Workspace` 可见性项目的默认基础权限（`Guest` 默认无项目权限，仅见显式授权项目）。
_Avoid_: 不要与实例级超管（见 **Instance Admin Console**）或单项目级的显式 ACL 角色混淆；`Owner` 与 `Admin` 同样无权查看他人的 `Private` 项目。

## ProjectVisibility

项目面向所属 **Workspace** 成员的可见性策略，分为 `Private`（绝对私有，含个人隐性速记本，仅项目所有者可见，Workspace `Owner` / `Admin` 亦不可窥探）、`Shared`（仅项目所有者与显式获授项目 ACL / 子树继承的空间成员可见）与 `Workspace`（对空间 `Owner` / `Admin` 默认映射 `Admin`、对 `Member` 默认映射 `Member`、对 `Guest` 默认 `None`）。
_Avoid_: 不要将 `Workspace` 可见性误解为对 `Guest` 或未加入该空间的实例全局用户开放，也不要认为高阶 **WorkspaceRole** 可以穿透 `Private` 边界。

## Dual-Layer ACL

由 **Workspace** 成员门槛与 **ProjectVisibility** / 项目级显式授权（含子树继承）共同组成的双层访问控制模型；在满足空间成员前提下，有效项目权限取所有者角色、空间基础角色与项目显式授权中的最高值，移出空间时级联清理该成员在本空间非所有者项目的显式授权。
_Avoid_: 不要跳过 Workspace 成员校验而仅凭残留的项目级授权放行访问。

## Saved View Scope

已保存视图的可见范围，分为仅创建者私有的 `Personal` 与面向所属 **Workspace** 成员共享的 `Workspace`；共享视图内的任务结果仍按访问者的 **Dual-Layer ACL** 动态过滤。
_Avoid_: 不要在共享视图中绕过项目级权限向无权成员泄露任务数据。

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

## OOBE

实例在数据库尚无任何人类 **Local User** 时触发的一次性开箱引导（Out-of-Box Experience）流程，通过 `/setup` 与 `POST /api/auth/setup` 原子创建首个本地应急超管、初始默认 **Workspace** 与注册策略（可选受 `Auth:SetupToken` 保护），与无人值守声明式 `Auth:BootstrapAdmin` 模式互补。
_Avoid_: 不要让 OOBE 自动提权外部 OIDC 登录用户，也不要在已存在人类用户时重新放行初始化接口。

## Task Link Type

实例级可扩展的任务关联类型定义，用于描述任务之间的四种语义关系——阻塞依赖（`Blocking`）、有向顺序（`Directed`）、对称无向（`Symmetric`）与重复引用（`Duplicate`）——并配备正反双侧视角文案、可选判环规则与显示颜色，由 **Instance Admin Console** 统一治理。
_Avoid_: 不要将所有无方向的“关联”与具有先后顺序或阻塞约束的依赖混为一谈，也不要假设每条关联只存在单向阅读视角。
