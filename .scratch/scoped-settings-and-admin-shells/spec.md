# 超管后台侧栏化改造与三类设置界面（工作区 / 账号 / 项目）独立拆分

## 1. 背景与目标

在 `ATLAS-8` 将工作区设置与项目设置从弹窗迁移至独立页面后，实测发现两个信息架构问题：

1. **超管后台信息过载**：`/admin` 仍为单页全量纵向堆叠（认证策略、OIDC Provider、邀请码、用户表、任务关联类型与模板全部塞在一页），阅读与操作负担重；
2. **三类设置边界混杂**：旧版 `SettingsShell.vue` 把「工作区」「所有项目」「个人账号」「超管后台」全部放进同一侧栏。随着后续在工作区层级持续扩展权限、模板、工作流状态流转，以及未来支持「工作区定义默认配置、项目按需 Override」的分层体系，不同作用域的设置应各自拥有纯粹、专注的界面。

本次改造的目标是将管理与设置区域彻底按作用域拆分为 **4 套独立但视觉统一的左栏右内容界面**（3 类 Settings + 1 套 Admin Console）。

## 2. 信息架构与路由表

### 2.1 共享布局底座：`ScopedSettingsLayout.vue`
- 基于 Nuxt UI v4 `UDashboardGroup` + `UDashboardSidebar`（可折叠、可调宽、移动端抽屉自动收起）+ `UDashboardPanel`；
- 顶部固定栏（`pt-safe`）+ 居中可滚动主内容区（`pb-safe-4`，支持 `3xl` / `4xl` / `5xl` 宽度）；
- 移动端在多子页场景下自动渲染顶部横向子导航条（`lg:hidden`），确保窄屏一触切换；
- 自动保证元数据已加载（未加载时拉取 `ws.refreshMetadata()`，遇 `401` 跳转登录）。

### 2.2 实例超管后台（`AdminSettingsShell.vue`，`/admin/*`）
集中处理 `isInstanceAdmin` 鉴权与 `403` 拒绝态，侧栏仅包含实例级治理项：

| 路由 | 侧栏标题 | 承载内容 |
| :--- | :--- | :--- |
| `/admin` | 认证与注册策略 | 本地注册/OIDC 建号开关、各 OIDC Provider 细粒度覆盖策略 |
| `/admin/users` | 用户管理 | 新建用户表单、用户表格、超管与启停状态管理 |
| `/admin/invites` | 邀请码 | 生成邀请码、一次性明文展示、邀请码列表与作废 |
| `/admin/link-types` | 任务关联类型 | 复用 `AdminLinkTypesSection.vue`（预设模板、自定义关联类型 CRUD） |

### 2.3 工作区设置（`WorkspaceSettingsShell.vue`，`/settings/workspace/*`）
仅聚焦当前选中的工作区（顶部支持工作区切换器），左侧不包含项目列表、个人账号或超管入口：

| 路由 | 侧栏标题 | 承载内容 |
| :--- | :--- | :--- |
| `/settings/workspace` | 常规 | 工作区概览、名称/Slug/描述编辑、Owner 删除非默认工作区 |
| `/settings/workspace/members` | 成员与角色 | 添加成员（已知成员/UUID）、搜索成员、改角色与行内确认移出 |

### 2.4 个人账号设置（`AccountSettingsShell.vue`，`/settings/account/*`）
仅聚焦当前登录用户的账号与安全（顶部展示个人头像与用户名），左侧不包含工作区、项目或超管入口：

| 路由 | 侧栏标题 | 承载内容 |
| :--- | :--- | :--- |
| `/settings/account` | 登录与安全 | 本地密码设置/修改、外部身份绑定 (OIDC)（兼容 `/auth/oidc/callback` 回调路径） |
| `/settings/account/sessions` | 活跃会话 | 活跃设备会话列表、单会话下线、退出全部设备 |
| `/settings/account/tokens` | 访问令牌 | 个人访问令牌 (PAT / MCP) 创建、一次性明文展示与吊销 |

### 2.5 单项目设置（`ProjectSettingsShell.vue`，`/settings/projects/[id]/*`）
仅聚焦当前打开的单个 Project（侧栏顶部展示项目身份、前缀与所属工作区上下文），左侧不包含其他项目、工作区导航或个人账号：

| 路由 | 侧栏标题 | 承载内容 |
| :--- | :--- | :--- |
| `/settings/projects/[id]` | 常规与工作流 | 基本信息、短前缀（显式标注「继承默认 / 自定义覆写」）、工作流方案（显式标注「继承默认 / 项目覆写」与状态流转预览）、可见范围、描述与隐性速记本标记 |
| `/settings/projects/[id]/access` | 共享与授权 | 当前可见范围摘要、项目及子项目共享授权 (ACL) 列表、行内改角色、二次确认移除、添加成员或 Agent 授权 |

> 访问 `/settings/projects` 时自动重定向至当前活动项目或首个项目的设置页；若当前工作区无项目则展示友好空态并返回工作台。

## 3. 验收标准

1. `/admin`、`/admin/users`、`/admin/invites`、`/admin/link-types` 均采用左侧栏 + 右侧内容布局，非超管访问任一子页均展示统一 403 提示；
2. `/settings/workspace` 与 `/settings/workspace/members` 的侧栏仅包含当前工作区相关项；
3. `/settings/account`、`/settings/account/sessions`、`/settings/account/tokens` 的侧栏仅包含当前用户个人账号相关项，且 OIDC 回调跳转 `/settings/account` 保持正常；
4. `/settings/projects/[id]` 与 `/settings/projects/[id]/access` 的侧栏仅包含该项目相关项，并清晰呈现所属工作区及工作流/前缀的「继承 vs 覆写」状态；
5. 旧版四合一 `SettingsShell.vue` 已移除，全量 `just check` 与前端 `bun run build` 均 0 错误。
