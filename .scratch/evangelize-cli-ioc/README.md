# CLI-First 推广、平台 IoC 上下文注入与多仓协作闭环

- **Status**: `done`
- **Parent Task**: `ATLAS-74`
- **Spec**: [spec.md](./spec.md)

## 线上任务映射表

| 本地切片 | 线上 Key | 前置依赖 | 状态 | 说明 |
| :--- | :--- | :--- | :--- | :--- |
| [01-remove-mcp-controller.md](./issues/01-remove-mcp-controller.md) | `ATLAS-75` | - | `done` | 移除核心 `McpController.cs` 并同步契约与文档 |
| [02-backend-metadata-and-project-instructions.md](./issues/02-backend-metadata-and-project-instructions.md) | `ATLAS-76` | `ATLAS-75` | `done` | `TaskItem`/`TaskActivity` `metadata` (`jsonb`) + `Project.agent_instructions` 继承 + 修复 `CreateProject` `workflowId` 校验 |
| [03-cli-project-bind-and-cached-context.md](./issues/03-cli-project-bind-and-cached-context.md) | `ATLAS-77` | `ATLAS-76` | `done` | `atlas project` + 并发安全 `bindings.json` + 缓存 IoC `atlas context` |
| [04-dual-search-and-deterministic-graph-brief.md](./issues/04-dual-search-and-deterministic-graph-brief.md) | `ATLAS-78` | `ATLAS-77` | `done` | 双模式 `atlas search` + 确定性 `atlas graph -o brief` / `--why` / `--blast` |
| [05-local-zero-plugin-evangelism-infra.md](./issues/05-local-zero-plugin-evangelism-infra.md) | `ATLAS-79` | - | `done` | 本机零插件传福音基建（全局 Skill、私有 Dogfooding、5 Skill 2 行钩子、`setup-matt-pocock-skills`） |
| [06-onboard-target-repos.md](./issues/06-onboard-target-repos.md) | `ATLAS-80` | `ATLAS-77`, `ATLAS-79` | `done` | 首批重点仓库建档与本机绑定上线（开源仓零侵入） |

## 远期插件范例挂单

- `ATLAS-81`: `[Plugin Example] Noa.Atlas.Modules.Mcp：独立可选 MCP 薄 Shim 插件`
- `ATLAS-82`: `[Plugin Example] Noa.Atlas.Modules.GitSync：Percona 式 GitHub 非对称同步插件`（blocked by `ATLAS-76`）
