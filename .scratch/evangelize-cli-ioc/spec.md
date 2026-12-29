# Spec: NoaAtlas CLI-First 推广、平台反转控制（IoC）注入与多仓协作闭环

## Problem Statement

当前 NoaAtlas 仅在自身仓库通过手工维护的 `docs/agents/issue-tracker.md` 与仓内 `.agents/skills/atlas-dogfooding/SKILL.md` 进行 Dogfooding。要推广到本地其余 Matt Pocock 风格仓库（含开源仓库 `KeiTerm`、`misaka.os_base` 及多个私有仓库与 `bluearchive/` 多仓集群），面临以下痛点：

1. 直接往每个仓库 `AGENTS.md` 写倡议会膨胀每轮上下文并污染开源仓库；单靠全局 Skill 又存在部分模型不主动触发的方差。
2. `atlas` CLI 尚无 `project` 管理命令，也无并发安全的跨目录多对一项目绑定与本地缓存机制。
3. 后端存在 29KB 未使用的 `McpController.cs` 技术债；`TaskActivity.CoAuthor*` 仍为扁平列，尚无法承载 `syncFrom` 等外部同步元数据。
4. 搜索在 CLI 侧缺一等公民多词关键词入口；星图（Constellation）仅输出扁平节点边表，尚未向 AI 输出确定性图算子简报。

## Solution

建立 **CLI-First + 平台反转控制（IoC）+ 本机零插件传福音** 体系：

1. **移除核心技术债**：移除核心模块中未使用的 `McpController.cs`，未来插件体系落地后再以 `Noa.Atlas.Modules.Mcp` 独立可选插件形态回归（同步挂远期插件 Ticket，与 `Noa.Atlas.Modules.GitSync` 一并作为插件范例）。
2. **后端核心底座**：
   - 将 `CoAuthor` 升级为结构化 `Metadata`（PostgreSQL `JSONB`），覆盖 `TaskItem` 与 `TaskActivity`，统一承载 `coAuthor`、`syncFrom`、`syncOut`、`originRepo` 等来源元数据，无损迁移旧数据并建索引。
   - 在 `Project` 上新增 `agent_instructions`（Issue Tracker 侧项目微调指令，沿 `ltree` 项目树自顶向下继承拼接）；顺手修复 `ProjectsController.Create` 漏校验 `workflowId` 同 Workspace 归属的缺陷。
3. **CLI 治理、并发安全目录绑定与缓存 IoC 注入**：
   - 新增 `atlas project` 全套子命令（`list/view/create/update/set-workflow/set-labelset/acl/use`）。
   - 新增并发安全本机绑定存储 `~/.config/atlas/bindings.json`（仅 CLI 通过 `flock` + 临时文件 `fsync` + 原子 `rename` + `.bak` + Schema 校验写入，解析失败 Fail-Loud，**无 `optInOnly` 门控**），支持跨目录多对一、主项目+标签与无前缀子项目混搭、`{repo}` 动态模板。
   - 新增 `atlas context`（带本地 TTL 缓存 + `--refresh` + 写操作自动失效），一次输出「目录绑定 + 自动标签 + `.scratch/` 路径约定 + 平台继承的 `agent_instructions` + 本机私有 `~/.config/atlas/local-instructions.md`（Dogfooding 规则）」，并在 AI 环境下非 JSON 交互命令的 `stderr` 提供轻量发现提示。
   - 统一全查询命令消费默认项目（支持 `--all-projects` 逃逸），`atlas create` 支持 `projectId` 与自动注入 `default_labels`。
4. **搜索双模式与确定性星图算子**：
   - 后端 `q` 升级为多词空格分词 AND 检索（覆盖 `title`/`shortKey`/`descriptionMd`/`comments`）+ `pg_trgm` 索引；CLI 新增 `atlas search` 与 `atlas query` 共存。
   - `atlas graph` 新增确定性图算子输出 `-o brief` 及 `--why <KEY>` / `--blast <KEY>`（Execution Waves 拓扑分层、Critical Path 关键路径、High-Leverage Bottlenecks 传递解锁杠杆、Root Blockers 根因阻塞链、Blast Radius 影响半径）。
5. **本机零插件传福音基建与首批仓库上线**：
   - 严格限定 NoaAtlas 仅负责 **Issue Tracker 侧** 注入，主流程仍为 `Matt Pocock Skills -> issue tracker -> 本地 .scratch/ + NoaAtlas -> AI 调 CLI`。
   - 落地全局 `~/.agents/skills/atlas-tracker/SKILL.md` 与本机私有 `~/.config/atlas/local-instructions.md`；给 5 个 Matt Pocock Skill 打上 2 行 `atlas context` 探测钩子（附幂等补丁脚本）；升级 `setup-matt-pocock-skills`；完成首批重点仓库线上建档与本机绑定（开源仓 `KeiTerm`、`misaka.os_base` 保持 git 零侵入）。

## Implementation Decisions

- **No MCP in core**：立即从 `Noa.Atlas.Modules.Issues` 移除 `McpController.cs` 及关联测试断言，更新 OpenAPI 契约与 `docs/architecture/04-ai-mcp-and-plugins.md`。
- **Metadata JSONB**：`TaskItem.MetadataJson` 与 `TaskActivity.MetadataJson` 统一采用 `jsonb` 默认 `{}`；EF Migration 无损将既有 `task_activities.co_author_type/name` 回填至 `metadata->'coAuthor'`；兼容既有 `X-Atlas-Co-Author` Header 与 CLI `--co-author` 参数，同时开放扩展 `metadata` 读写能力。
- **Project AgentInstructions 继承**：仅承载 Issue Tracker 侧的项目协作规约（不塞通用编程规范）；`ProjectResponse` 返回自有 `agentInstructions` 与沿 `ltree` 祖先链自顶向下拼接后的 `effectiveAgentInstructions`。
- **并发安全绑定存储**：采用 `~/.config/atlas/bindings.json`（保留 Go `CGO_ENABLED=0` 零依赖静态编译特性），全部写操作经 `atlas bind` 独占文件锁与原子替换完成；**不设 `optInOnly` 门控**，未绑定目录走纯本地 `.scratch/` 零阻塞。
- **CLI 上下文缓存**：`atlas context` 缓存项目解析结果与 `effectiveAgentInstructions` 至按 profile 隔离的本地缓存文件（默认 TTL 5m，支持 `--refresh` / `--no-cache`，`atlas project update` 与 `atlas bind` 写操作自动失效缓存），避免每次调用都打服务端。
- **确定性图算子**：纯 O(V+E) 图算法在 CLI（基于 `StarMapConstellationResponse`）直接计算输出，零 LLM 二次概括，保证确定性与低 token 消耗。

## Out of Scope

- 不开发 Antigravity / OpenCode / Codex 客户端插件或 Hook。
- 本期不实现 `Noa.Atlas.Modules.Mcp` 与 `Noa.Atlas.Modules.GitSync` 运行时插件代码（仅挂远期 Ticket）。
- 不强制回填各业务仓库历史已结单的 `.scratch/` 文件到线上。
