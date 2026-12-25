# 任务创建/详情体验优化与可扩展双向任务关联规格说明

- **状态标签**：`ready-for-agent`（已实施完成：`done`）
- **关联线上任务**：`ATLAS-4`、`ATLAS-5`、`ATLAS-6`、`ATLAS-7`
- **关联 ADR**：[0002-openapi-contract-and-go-cli.md](../../docs/adr/0002-openapi-contract-and-go-cli.md)、[0003-workspace-and-project-dual-layer-acl.md](../../docs/adr/0003-workspace-and-project-dual-layer-acl.md)
- **术语表**：[GLOSSARY.md](../../GLOSSARY.md)

## Problem Statement

NoaAtlas 现有的任务创建、详情操作和任务关联模型在实际高频使用中存在四类明显摩擦：

1. **狭小弹窗打断任务起草**：点击新建按钮弹出紧凑小窗，不适合撰写较长的 Markdown 描述与结构化信息，移动端体验尤其拥挤。
2. **快速建单流转与连续录入冲突**：新建任务后缺乏一致的「默认跳转详情页完善信息」行为，同时缺少面向批量录入的「继续添加」模式，用户不得不在频繁打开弹窗和反复切换页面之间来回折腾。
3. **任务详情顶栏语义混淆且误删风险高**：右上角并排摆放「打勾」「复制链接」「删除」按钮——移动端或初看时很难判断打勾是保存修改还是标记完成；破坏性删除暴露在最显眼位置极易误触；复制链接缺乏合理归属。
4. **任务关联缺乏方向语义与扩展能力**：原有固定的阻塞、关联、重复三类枚举无法区分前后顺序与正反视角，无法从“被阻塞”或“后于”的视角直接建立联系，对称关联也容易在两个方向重复创建；团队无法根据自身流程套用不同的关联措辞集合。

## Solution

围绕任务全生命周期体验与图模型语义，协同交付四项端到端改进：

1. **可扩展的 Task Link Type 与预设模板**：引入 Jira 风格、由 **Instance Admin Console** 统一治理的 **Task Link Type**（支持阻塞依赖、有向顺序、对称无向、重复引用四类语义及正反双向视角标签），内置 4 套开箱即用的预设模板并无损迁移历史关联，全面贯通任务详情、星图、JQL、MCP 与 Go CLI。
2. **仿 Linear 大画布任务编辑器（按视口分流）**：PC 端打开宽幅编辑弹窗并支持保留当前草稿一键展开为独立全屏页面；移动端直接进入独立全屏新建任务页，提供宽松舒适的即时 Markdown 编写体验。
3. **默认跳转 + 连续添加双模式**：无论是大画布编辑器还是快捷录入栏，默认在创建完成后跳转至新任务详情页以补充详细信息；开启「继续添加」开关后则停留当前界面、清空易变字段（保留项目/优先级/Cycle）、自动重新聚焦输入框，并通过提示条提供打开新任务的快捷入口。
4. **去噪收敛的任务详情顶栏与安全删除**：右上角仅保留保存态提示与「···」溢出菜单，复制链接轻量化移至任务编号旁，状态切换归位右侧属性面板，删除操作收口进菜单并增加默认聚焦「取消」的二次确认弹窗。

## User Stories

1. As a desktop user, I want clicking the create-task trigger to open a wide Linear-style composer modal, so that I can draft rich Markdown descriptions comfortably without leaving my current view.
2. As a desktop user, I want to expand the wide composer modal into a full-page task creation view without losing my title, body, emoji, project, priority, or cycle draft, so that complex tasks get dedicated screen space.
3. As a mobile user, I want clicking the create-task trigger on a narrow viewport to navigate directly to a full-page task creation view, so that I am never cramped inside a modal dialog.
4. As a task author, I want the composer to provide an immediate Markdown editor with a submission keyboard shortcut, so that I can write and create tasks without reaching for the mouse.
5. As a user creating a single task from the composer or quick-capture bar, I want creation to navigate automatically to the new task's detail page by default, so that I can immediately fill in assignees, links, or additional properties.
6. As a user batch-entering multiple tasks, I want a "continue adding" toggle on both the composer and quick-capture bar, so that I can submit one task after another without reopening dialogs or losing context.
7. As a user in continuous-add mode, I want the title, description, and emoji to clear while project, priority, and cycle stay selected and the title input refocuses automatically, so that I can type the next task immediately.
8. As a user in continuous-add mode, I want a toast confirmation with an action button to open the task I just created, so that I can still jump to it on demand without interrupting my capture streak.
9. As a user viewing a task detail page, I want the top-right header to show only the live save status and an overflow menu, so that I never confuse a completion checkmark with a save button.
10. As a user on a task detail page, I want copy-link, copy-ID, and copy-Markdown-link actions available from both a subtle header control beside the task key (and short ID in properties) and the overflow menu, so that sharing tasks is effortless without cluttering the header.
11. As a user updating task progress, I want the primary completion/reopen control anchored in the properties panel alongside status (and mirrored inside the overflow menu), so that state changes have one unambiguous mental model.
12. As a user deleting a task, I want delete tucked inside the overflow menu and gated by a confirmation modal whose default focus rests on Cancel, so that I cannot accidentally delete important work.
13. As a project member linking two tasks, I want to pick a relation from the current task's perspective—including outward or inward directions such as "blocks / is blocked by" or "precedes / follows"—so that I do not have to manually jump to the other task to flip the arrow.
14. As a project member reading either side of a task link, I want each task to display the appropriate perspective label, directional arrow, semantic color indicator, and counterpart task summary, so that task order and dependencies are immediately legible.
15. As a project member creating a blocking link, I want the system to detect cycles across all blocking link types and reject circular dependencies, so that task readiness and dependency graphs remain acyclic.
16. As a project member creating a directed order link whose type enforces acyclicity, I want circular ordering loops to be rejected, so that chronological workflows stay coherent.
17. As a project member creating a symmetric relation, I want the system to treat reverse duplicates idempotently, so that linking A to B and B to A never creates redundant mirrored entries.
18. As a collaborator auditing task history, I want linking two tasks to record activity entries on both tasks, so that either task's timeline explains how the relationship was introduced.
19. As a user exploring the constellation star map, I want directed order links rendered with directional arrows and semantic colors alongside blocking, hierarchy, symmetric, and duplicate links, so that sequencing and blocking are visually distinct.
20. As a JQL or MCP user, I want readiness queries to account for all blocking link types and linked-issue queries to match type keys, legacy names, and both directions, so that automation reflects custom link types accurately.
21. As a CLI user, I want commands to list link types, add or remove directional links, and display perspective labels and arrows in task details (with graceful fallback against older servers), so that terminal workflows match the web UI.
22. As an instance administrator, I want to inspect built-in link-type preset templates and apply any template (optionally disabling other types) in the **Instance Admin Console**, so that I can align link phrasing with my team's conventions in one click.
23. As an instance administrator, I want to create, edit, enable/disable, and delete custom **Task Link Type** definitions while system-defined and in-use types remain protected against destructive semantic changes or deletion, so that historical links are never corrupted.
24. As an operator upgrading an existing deployment, I want historical task links to migrate losslessly into the extensible link-type model with reversed symmetric duplicates cleaned up automatically, so that no existing dependency data is lost or broken.

## Implementation Decisions

- **数据模型与无损迁移**：
  - 引入实例级 **Task Link Type** 定义模型，包含稳定 key、显示名、四类语义（`Blocking`、`Directed`、`Symmetric`、`Duplicate`）、正反视角标签（`OutwardLabel`、`InwardLabel`）、是否强制判环（`EnforceAcyclic`）、颜色、排序、启用状态与系统内置标记，保留旧关联枚举列以支撑平滑兼容。
  - 引入关联方向枚举（`Outward`、`Inward`、`Symmetric`），将关联主键升级为包含方向两端任务与关联类型定义标识的三元组，并以受限外键保护在用定义不被级联删除。
  - 数据库迁移严格按幂等顺序执行：建表与唯一键索引、幂等预置 4 条默认中文标准类型（阻塞依赖、先后顺序、对称关联、重复引用）、添加可空外键并回填历史记录、清理反向重复的对称关联、收紧非空约束并切换主键与索引。
- **预设模板体系与管理端保护**：
  - 后端内置 4 套预设模板：`standard-cn`、`software-eng`、`product-minimal` 与 `english-jira`。
  - 通过面向 **Instance Admin Console** 的受保护管理接口提供模板查询、非破坏性应用（upsert 并可选停用其他未包含类型）与自定义类型增删改查。
  - 系统内置类型与已被历史关联引用的类型锁定其核心语义枚举；删除系统类型或仍被引用的类型必须返回 `409 Conflict`；停用类型后禁止新建，但仍允许用户解除既有历史关联。
- **关联图语义、权限与活动日志**：
  - 创建或删除关联时若传入 `Inward` 方向，服务端先规范化翻转源与目标再落盘，确保单向关系只有一种规范存储姿态。
  - `Blocking` 语义执行跨全部阻塞类型的递归图判环；`Directed` 语义在启用强制判环时执行同类型递归判环；`Symmetric` 语义在查询与写入时同时检查两个方向并保持幂等。
  - 关联创建与解除均受 **Dual-Layer ACL** 校验（删除操作同样校验目标任务访问权，避免跨权限探测或误删）；成功建立关联时在两侧任务均记录活动日志。
  - 请求契约保留对旧关联类型枚举的兼容回退，响应同时提供当前视角方向、视角标签、对端任务摘要、类型 key/名称、语义枚举与显示颜色。
- **跨端契约与查询生态集成**：
  - 遵循单一 **API Contract** 规范，新请求 DTO 中的可选枚举字段（如方向、语义）使用可空类型并在服务端应用默认值，避免 OpenAPI 导出器在共享枚举 schema 上非确定性地写入默认属性，确保契约快照可复现且无漂移。
  - 星图查询将关联语义映射为可区分的边分类与语义颜色（阻塞、有向顺序、层级、对称、重复），并对阻塞、有向顺序与层级参与分层布局。
  - JQL 过滤中的就绪判定基于所有 `Blocking` 语义关联；关联检索同时匹配类型 key、规范化命名与旧枚举名且覆盖双方向。
  - MCP 查询与关联工具同步兼容 `Blocking` 语义判定与方向化类型参数。
  - Go CLI 新增类型列表与双向添加/解除关联命令，更新详情输出为「视角标签 + 方向箭头 + 对端编号与标题」，并在对接缺少新字段的旧服务端时回退至源/目标编号推断方向。
- **前端大画布编辑器、视口分流与连续建单**：
  - 以 `768px` 作为 PC 与移动端分流断点：PC 端打开宽幅弹窗并内置展开为全屏页面按钮，移动端直接跳转至独立新建任务页。
  - 弹窗与独立新建任务页共享同一份草稿状态，保证从弹窗展开到全屏页面时标题、正文、表情及所选属性完整保留。
  - 大画布编辑器与快捷录入栏默认创建后跳转新任务详情页；开启「继续添加」开关后保留在当前界面，仅清空标题、正文与表情并保留项目、优先级与 Cycle，自动重新聚焦标题输入，同时通过带「打开」动作的提示条支持按需直达。
  - 编辑器支持即时 Markdown 模式、无边框画布与键盘提交快捷键，且不因未选择 Cycle 等可空属性使用空字符串值。
- **任务详情顶栏与危险操作规范**：
  - 详情页顶部右侧仅保留保存状态文本（保存中/已保存/保存失败）与「···」溢出菜单（复制任务链接、复制任务 ID、复制 Markdown 链接、标记已完成/重新打开、删除任务）。
  - 左侧任务编号旁保留轻量复制链接按钮；右侧属性面板提供状态主切换与短 ID 复制。
  - 删除任务通过独立二次确认弹窗执行，默认聚焦「取消」按钮，确认按钮采用危险语义色；所有界面文案遵循简洁中文与 `>= 12px` 字号下限规范。

## Testing Decisions

好的测试仅验证外部可观察行为（HTTP 状态码、错误码、响应结构、图判环与数据持久态、CLI 退出码与渲染输出、前端纯函数结果与静态守卫），不耦合内部实现细节。三大测试接缝如下：

1. **后端集成与契约测试接缝（沿用既有真实托管工厂 + 隔离 PostgreSQL 18 + OpenAPI 契约测试体系）**：
   - 验证默认 4 条关联类型自动初始化、`Inward` 方向规范化翻转与两侧视角标签、未解决阻塞计数、`Blocking` 与 `Directed` 判环拒绝（`400 Bad Request`）、`Symmetric` 反向幂等去重、星图 `Directed` 边输出、JQL 就绪与关联查询、双向解除、模板应用与自定义类型增删改查以及系统/在用类型 `409 Conflict` 删除保护。
   - 验证运行时导出的 OpenAPI 3.0 快照与入库契约文件完全一致，共享枚举 schema 稳定无随机漂移。
2. **Go CLI 测试接缝（沿用 `httptest` 契约替身与 `-race` 竞争检测）**：
   - 验证查询关联类型列表、正向/反向创建关联、解除关联、任务详情的视角标签与方向箭头输出，以及 CLI 端到端二进制烟雾用例与构建验证。
3. **前端测试与构建接缝（沿用 Vitest 纯逻辑测试 + 排版守卫 + 类型检查 + 生产构建）**：
   - 验证视口分流模式判定、连续建单草稿复位行为（保留项目/优先级/Cycle 且清空标题/正文/表情）、方向化关联下拉项构建与解析、方向箭头映射与 Markdown 链接格式化。
   - 沿用现有中文字号下限静态护栏、`api:check` 契约零漂移检查、类型检查及 Nuxt 生产构建。

## Out of Scope

- 不支持按 **Workspace** 或单个项目各自维护独立的 **Task Link Type** 定义集合（当前为实例级统一治理）。
- 不引入富文本所见即所得块编辑器替代现有的即时 Markdown 编辑器。
- 不实现跨多任务的批量关联矩阵编辑界面。
- 不重构任务列表与看板视图现有的快捷完成交互或全局键盘快捷键系统。

## Further Notes

- 所有改动已在 `main` 分支实施并通过全仓校验，且关联线上任务 `ATLAS-4`、`ATLAS-5`、`ATLAS-6`、`ATLAS-7` 均已补充摘要评论并流转至 `已结束`。
- 后端部署或首次启动时会自动执行新增的无损迁移，将既有任务关联平滑迁移至可扩展类型模型并清理反向重复的对称关联。
- 面向用户的文案与字号遵循既有排版约束与产品风格规范。
