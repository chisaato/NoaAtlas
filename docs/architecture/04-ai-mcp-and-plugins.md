# 04 - 工程底座、AI 协同与演进路线

## 1. 后端架构：Orchard Core (`ocmvc`) + EF Core + 薄契约层

基于当前仓库已确立的 `Noa.Atlas.slnx`，坚持“**利用 `ocmvc` 的模块化与 Shell 多租户，远离 CMS/YesSql 重包裹**”的边界：

1. **`Noa.Atlas.Abstractions`（新增，极薄契约层）**
   - 仅定义跨模块契约：领域事件接口、流转门禁钩子（`ITransitionGuard`）、JQL 自定义函数扩展点（`IJqlFunctionContributor`）、MCP Tool 注册接口。
   - 所有外部或独立插件模块只依赖 `Abstractions`，严禁反向引用业务模块内部实现。
2. **`Noa.Atlas.Modules.Issues`（核心业务模块，按 Vertical Slice 组织）**
   - 保持 `OrchardCore.Module.Targets` 模块身份（`Startup.cs` + `Manifest.cs`），内部按功能垂直切片重构目录：
     - `Features/AuthAcl/`（Principals、Token、Workspaces 成员与 Project ACL 双层校验）
     - `Features/Projects/`（`ltree` 项目树、隐性项目、短 ID 原子发号与别名）
     - `Features/Tasks/`（任务 CRUD、WBS 父子拆解、状态流转与门禁、速记收件箱）
     - `Features/Cycles/`（Workspace 级跨项目周期）
     - `Features/StarMap/`（DAG `task_links`、递归 CTE 防环、拓扑图谱与进度聚合 API）
     - `Features/Jql/`（Parser + AST + `Expression<Func<...>>` 编译器 + `saved_views`）
   - 核心模块当前坚持 **CLI-First** 路线，不再内嵌 `Features/Mcp/McpController.cs`，避免在核心业务模块中维护独立的协议适配代码。
   - 为顺畅使用 `dotnet ef migrations`，在数据层提供明确的 `IDesignTimeDbContextFactory<IssuesDbContext>`。
3. **`Noa.Atlas.Web`（`ocmvc` 宿主壳）**
   - 装配 `AddOrchardCore().AddMvc()`、认证鉴权与插件模块自动发现，托管 API 与前端产物。
4. **未来扩展模块（`Noa.Atlas.Modules.*` / `Plugin.*`）**
   - 如 `Noa.Atlas.Modules.Mcp`（待插件体系落地后以独立可选模块 + 薄 Shim 形态回归，复用核心领域服务或 OpenAPI 契约）、`GitSync`（GitHub / 自建 GitLab 双向关联）、自定义门禁插件等，直接以 Orchard Module 或独立程序集接入，实现未来热插拔扩展能力。

---

## 2. 前端架构：升级为 Nuxt 4 + `@nuxt/ui` v4

将现有 `frontend/`（独立 Vite + Vue 3.5 + `@nuxt/ui` v4）平滑升级为 **Nuxt 4 + `@nuxt/ui` v4**（不强绑 `ssr: false`，按场景兼顾首屏与 SPA 交互）：

* **核心界面区块**：
  1. **随手速记板（Quick Capture）**：全局快捷键/顶部入口/移动端首屏直达，支持预设多个个人隐性项目切换，回车即建单。
  2. **多维工作台（桌面端）**：支持 **Workspace 切换**（集合/创建类 API 统一注入 `X-Workspace-Id` Header，缺省回退默认空间；单资源直链如 `/api/tasks/{idOrKey}` 由服务端反查所属 Workspace 并校验权限），同一套数据源在 `List`、`Board`、`Swimlane`、`Backlog`、`Cycle` 间无缝切换；提供可视化筛选器与 `Personal` / `Workspace` 共享视图，并支持一键切出 JQL 输入栏。
  3. **星图视图（Constellation）**：基于任务 `parent_task_id` 与 `task_links` 绘制网格化拓扑图，节点直接显示短 ID、标题、状态色标、子任务/前置阻塞进度及责任人（Human/Agent）。
  4. **Live Markdown 编辑器**：集成即时语法高亮所见即所得编辑器（类似 Obsidian / Joplin 体验），配合受控的附件/图片上传与 `#短ID`、`@成员` 引用卡片。
  5. **移动端极简模式**：自适应简化为**速记入口 + 传统素净列表**，专注随手记录与快速核对勾选。
* **插槽预留**：Layout 与任务详情页保留 `sidebar-menu`、`toolbar-action`、`task-detail-tab` 扩展位，供后续插件挂载 UI。

---

## 3. AI 原生协同：CLI-First 与 MCP-as-Plugin

原则：**人能读取、编辑、串联的核心能力，AI Agent 通过 `api_tokens`（带独立 `Agent` 账号）均可等价参与，并全量记入 `task_activities` 审计日志。**

* **CLI-First 路线**：当前核心优先通过 Go CLI（`atlas`，基于 OpenAPI 强类型契约生成）与 REST API 服务 AI Agent 协同；此前内嵌于 `Noa.Atlas.Modules.Issues` 的 `McpController` 已移除，以保持核心模块精简并避免双套协议漂移。
* **MCP-as-Plugin 演进**：待插件体系落地后，MCP 将以独立可选模块 `Noa.Atlas.Modules.Mcp`（薄 Shim 形态）回归，作为外围适配器复用核心能力，不侵入核心模块。
* **双层权限约束**：Agent 账号与人类用户遵循完全一致的 Workspace + Project 双层权限模型——Agent 必须先作为成员加入目标 **Workspace**（按 `WorkspaceRole` 受限，例如以 `Guest` 身份接入时默认无权访问任何项目），并满足目标项目的 `ProjectVisibility` / Project ACL 授权，方可读取或操作对应任务；Agent 同样无法越权访问未加入的 Workspace 或他人的 `Private` 项目。
* **Workspace 上下文传递**：集合/创建类 HTTP API、CLI 命令与未来 `Noa.Atlas.Modules.Mcp` 工具保持一致，均通过 `X-Workspace-Id` Header（UUID 或 `slug`）指定目标 **Workspace** 上下文，缺省自动回退至该账号的默认 Workspace；单资源直链操作（如按任务短 ID/UUID 读取或更新）由服务端根据资源反查所属 Workspace 并执行双层权限校验。

| 能力域 | CLI / 未来 MCP 插件能力 | 说明 |
| :--- | :--- | :--- |
| **检索与焦点** | `search_tasks` / `get_ready_tasks` | 支持 JQL；`get_ready_tasks` 只吐出前置 `BLOCKS` 已解除的任务，防止上下文爆炸 |
| **速记与拆单** | `quick_capture` / `split_task` | 将速记板一句话需求拆为带 WBS 与 `BLOCKS` 依赖的子任务图 |
| **星图与进度** | `get_constellation` / `link_tasks` | 查看全局或局部依赖拓扑、上下游完成度；加边时执行防环校验 |
| **认领与流转** | `claim_task` / `transition_task` | 原子认领任务给当前 Agent；推进状态时受门禁规则约束 |
| **产出留痕** | `add_comment(is_agent_summary)` / `get_task_history` | 记录阶段性产出摘要，或读取历次变更与遗留上下文 |

---

## 4. 演进路线图

1. **Phase 0（工程就绪）**：初始化 Git 仓库；固化本规范；补齐 `Noa.Atlas.Abstractions` 与 `IDesignTimeDbContextFactory`，用 EF Core Migrations 替代 `EnsureCreated()`。
2. **Phase 1（可用最小闭环）**：
   - 后端：落地 `principals`（全局 Human/Agent 身份）、`workspaces` / `workspace_members`（含三段式无损迁移 Expand → Backfill `Default Workspace` → Contract `NOT NULL`）、`projects`（`workspace_id` + `ltree` 嵌套 + 隐性项目 + `workflow_id` 继承 + 双层权限 + 原子发号/短 ID 别名）、`workflows` / `workflow_states`（内置二态/三态/多态预设 + Workspace 自定义）、`tasks`（全局数字 ID + 3 阶段状态/`resolution` + WBS）、`task_links`（DAG 防环）、Workspace 级 `cycles`、`saved_views`（`workspace_id` + `Personal`/`Workspace` 作用域）基础接口，以及第一版 JQL 核心解析器。
   - 前端：迁移至 Nuxt 4 + `@nuxt/ui` v4，跑通 **速记板 + 桌面清单/看板/泳道切换 + 基础星图预览 + Live Markdown 详情 + 移动端极简列表**。
3. **Phase 2（协同深化与跨库 SSOT）**：`initiatives`、`repositories` / `domain_repositories`、`issue_git_links`（GitHub / 自建 GitLab 联动）、可视化自定义工作流编辑器（`workflow_transitions` + `JSONB` 门禁）、`WAS`/`CHANGED` 时态 JQL、独立 CLI 工具深化、插件扩展机制及独立可选模块 `Noa.Atlas.Modules.Mcp`（薄 Shim 形态）。
