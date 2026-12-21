# 03 - 多维视图投影与 JQL 查询引擎

NoaAtlas 将「查哪些任务」与「怎么把它们摆出来」彻底解耦，让 **清单、看板、泳道、积压、冲刺、星图** 可以无摩擦共存。

---

## 1. 视图正交投影模型（`saved_views`）

任何视图本质上都只是 **一个查询条件 + 一组前端投影参数**：

| 投影维度 | 可选配置 | 说明 |
| :--- | :--- | :--- |
| **过滤条件（Query）** | 可视化筛选器 / JQL 字符串 | 速记板、积压池、本周冲刺、某人待办共用同一底层查询引擎 |
| **展示形态（Display）** | `list` / `board` / `swimlane` / `constellation` | 移动端强制默认 `list`（最素净的传统列表）；桌面端按需切 `constellation`（星图） |
| **列轴（Columns）** | 生命周期阶段 / 自定义子状态 / 优先级 / Cycle | 全局跨项目视图默认按 `Open / Active / Closed`（或开/关）收敛；单项目内可展开自定义状态 |
| **泳道轴（Swimlanes）** | 无 / Project / Assignee / Priority / Parent | 支持一键开启/切换泳道（例如：按项目分组的本周冲刺看板） |
| **密度（Density）** | `compact`（极简 ToDo） / `standard` | 隐性个人项目默认 `compact`，一秒勾选 |

> **关键原则**：所有预设视图（Inbox 速记板、Backlog 积压、Current Cycle 本周冲刺）都只是预置好的 `saved_views` 组合，而不是锁死在 Project 上的僵化类型。

---

## 2. 兼容 JQL 的三段式查询引擎

为同时兼顾人类可视化筛选、前端 URL 分享、以及大模型/Agent 零学习成本调用，查询引擎采用标准 **JQL 子集 + AI 扩展函数**：

1. **词法与语法分析（Lexer & Parser → AST）**
   - 零外部重型依赖的手写递归下降 / Pratt 解析器；
   - 输出精确到行列号的错误信息与合法字段/操作符提示，便于 AI Agent 在 MCP 调用失败时自纠错。
2. **语义校验与 ACL 强注入**
   - 校验字段名、值类型与函数签名；
   - **强制拼接当前访问者的 Project ACL 过滤条件**，确保任何 JQL 查询都不越权读取私有项目。
3. **表达式树编译（AST → `Expression<Func<TaskItem, bool>>`）**
   - 依托完整 IL 运行时，将 AST 编译为类型安全且参数化防注入的 EF Core `.Where(expr)`，直接下推至 PostgreSQL 18 执行。

---

## 3. 一期操作符与函数清单

* **逻辑与比较操作符**：`AND`、`OR`、`NOT`、`()`、`=`、`!=`、`>`、`>=`、`<`、`<=`、`IN`、`NOT IN`、`~`（模糊文本）、`IS EMPTY`、`IS NOT EMPTY`（直接解决 Plane 等工具缺少 `NOT` 导致状态扩展破坏视图的问题）。
* **标准高频函数**：
  - 时间：`now()`、`startOfDay()`、`endOfDay()`、`startOfWeek()`、`endOfWeek()`、`startOfMonth()`（支持偏移如 `-7d`）
  - 身份与周期：`currentUser()`、`membersOf("group")`、`currentCycle()` / `openSprints()` / `futureSprints()` / `closedSprints()`
  - 关系：`linkedIssues("ENG-12", "blocks")`
* **NoaAtlas 扩展函数**：
  - `isReady()`：翻译为“不存在未完成 `BLOCKS` 前置任务”的 `NOT EXISTS` 子查询，专供 AI Agent 与人类锁定当前可立即推进的任务。
  - `inSubtree("PROJ")`：利用 PostgreSQL `ltree` `<@` 与 GiST 索引检索整个项目子树下的任务。
* **二期扩展**：依托 `task_activities` 不可变日志表支持 `WAS` 与 `CHANGED` 时态检索。
