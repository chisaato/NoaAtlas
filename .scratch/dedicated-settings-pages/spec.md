# 工作区与项目设置迁移至独立页面（仿 Linear）

## 1. 背景与痛点

当前「工作区设置与成员」与「项目设置」均通过弹窗（`WorkspaceModal` / `ProjectModal`）承载，并在 `index.vue`、`tasks/[id].vue`、`tasks/new.vue` 三个页面重复挂载状态与处理函数。随着后续工作区策略、项目工作流、权限体系、集成配置等能力不断增加，弹窗存在以下问题：

- 移动端与小屏下表单和成员/ACL 列表拥挤、滚动体验差；
- 缺少独立可分享、可刷新、可收藏的设置 URL；
- 弹窗状态与业务页面强耦合，新增设置项维护成本高。

## 2. 目标与非目标

### 目标
- 参考 Linear 的设置信息架构，将工作区管理、项目管理与账号设置统一收口至 `/settings/*` 独立页面；
- 提供单层互斥侧栏外壳 `SettingsShell.vue`，支持桌面端折叠/调整宽度与移动端抽屉/快捷子导航；
- 完整保留现有工作区常规编辑、删除工作区、成员增删改角色、项目信息/前缀/工作流/可见范围/隐性标记以及子树 ACL 能力，并在单项目页增强 ACL 行内角色切换与工作流状态预览；
- 精简 `WorkspaceModal.vue` 与 `ProjectModal.vue` 为创建专用弹窗，清理三大业务页面的编辑弹窗冗余代码。

### 非目标
- 不新增或修改后端 API 与 OpenAPI 契约（全部复用现有接口）；
- 不改变「新建工作区」和「新建项目」的轻量创建弹窗流程；
- 不改造 `/admin` 超管后台本身布局（仅在设置侧栏提供入口）。

## 3. 路由与信息架构

| 路由 | 职责 |
| :--- | :--- |
| `/settings` | 自动重定向至 `/settings/workspace` |
| `/settings/workspace` | 工作区常规信息编辑（名称、Slug、描述）、只读角色提示、Owner 删除非默认工作区 |
| `/settings/workspace/members` | 工作区成员搜索、角色修改、行内二次确认移出、从已知成员或 UUID 添加成员 |
| `/settings/projects` | 项目设置总览（正式项目树与隐性速记本列表、可见范围/工作流摘要、新建项目入口） |
| `/settings/projects/[id]` | 单项目设置（基本信息、短前缀、工作流方案与状态预览、可见范围与说明、隐性标记、项目子树 ACL 授权与行内改角色） |
| `/settings/account` | 接入统一 `SettingsShell`，保留本地密码、OIDC 绑定/解绑、设备会话与 PAT 管理 |

## 4. `SettingsShell.vue` 设计

- 基于 Nuxt UI v4 `UDashboardGroup`（`storage-key="noa-atlas-settings-v1"`，`unit="rem"`）+ `UDashboardSidebar` + `UDashboardPanel`；
- 与工作台侧栏互斥：进入 `/settings/*` 后左侧仅显示设置导航；
- 侧栏内容：
  - 顶部：`← 返回工作台`（支持折叠为图标）；
  - 工作区切换器：显示当前工作区并支持下拉切换；若当前在 `/settings/projects/[id]` 且切换工作区，跳回 `/settings/projects`；
  - 分组「工作区」：`常规`、`成员与角色`（带成员计数）；
  - 分组「项目」：`所有项目`、按层级缩进的正式项目列表、隐性速记本列表；
  - 分组「个人」：`账号与安全`；
  - 分组「实例管理」：仅实例管理员可见的 `超管后台` 入口。
- 路由变更自动关闭移动端抽屉；未加载工作区元数据时自动触发 `refreshMetadata()`，遇 `401` 重定向登录页。
- 顶部栏与内容区遵循 `pt-safe` / `pb-safe-4` 安全区适配，内容容器居中 `max-w-3xl`。

## 5. 交互与规范约束

- 全部网络请求经 `useAtlasApi()` / `authClient` 发起，禁止裸 `fetch` / `$fetch`；
- 中文字号下限为 `text-xs`（12px），输入框使用 `text-base sm:text-sm` 避免移动端自动缩放；
- `USelect` 未选态使用 `undefined` 或 `'__AUTO__'` 哨兵值，禁止空字符串选项 value；
- Slug、UUID、短前缀输入启用 `autocorrect="off" autocapitalize="none" spellcheck="false"`；
- 危险操作（删除工作区、移出成员）默认采用中性样式并提供明确的二次确认。

## 6. 验收标准

1. 从工作台左侧工作区菜单点击「工作区设置与成员」跳转至 `/settings/workspace`；
2. 从侧栏项目或速记本行设置按钮点击后跳转至 `/settings/projects/<id>`；
3. `/settings/account` 与其他设置页共享同一设置侧栏外壳，所有现有账号安全功能保持不变；
4. 工作区常规编辑/删除、成员增删改角色、项目编辑与 ACL 增删改角色均可在独立页面完成且支持页面刷新；
5. `index.vue`、`tasks/[id].vue`、`tasks/new.vue` 中不再包含管理工作区或编辑项目的弹窗状态与事件；
6. 新增单元测试与既有守卫测试通过，`just check` 与前端 `bun run build` 均 0 错误。
