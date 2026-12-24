# 13: AI 友好 JQL 高级查询 CLI 接口

**What to build:** 将后端已完备的 JQL 引擎与 `POST /api/jql/validate` 能力面向 AI Agent 与高级用户暴露为一流 CLI 接口：新增 `atlas jql schema`、`atlas jql validate`、`atlas query` 快捷命令，并为 `query` 与 `get tasks` 补齐 `--limit` 与 `--fields` 防上下文爆炸参数。

**Blocked by:** 04, 09

**Status:** done

## 设计约束

- **`atlas jql schema [-o md|json]`**：
  - 结构化输出与后端 `JqlCompiler.cs` 完全对齐的 JQL 能力清单：支持的字段（`project`、`key`、`number`、`title`、`text`、`status`、`category`、`resolution`、`priority`、`assignee`、`creator`、`cycle`、`parent`、`isImplicit`、`created`、`updated`、`closed`）、运算符（`=`、`!=`、`~`、`>`、`>=`、`<`、`<=`、`IN`、`NOT IN`、`IS EMPTY`、`IS NOT EMPTY`、`AND`、`OR`、`NOT`，显式注明不支持 `!~` 而用 `NOT (field ~ "...")`）、AI 扩展函数（`isReady()`、`inSubtree(...)`、`linkedIssues(...)`、`currentUser()`、`membersOf(...)`）与典型 AI 查询示例。
  - 纯本地离线即可执行（无需网络或登录），方便 AI Agent 零延迟、零幻觉自发现。
- **`atlas jql validate "<JQL>" [-o table|json]`**：
  - 调用 `oapi-codegen` 已生成的 `ValidateJql`（`POST /api/jql/validate`）；
  - 合法时返回退出码 `0`（`-o json` 输出 `{"valid":true}`）；
  - 语法错误时输出后端返回的 `error` 及 `line` / `column` 位置，并返回非零退出码（便于 AI Agent 自动修正重试）。
- **`atlas query "<JQL>"` 与防上下文爆炸参数**：
  - `atlas query "<JQL>"` 作为面向脚本与 AI Agent 的快捷查询入口（支持 `-p/--project`、`--category`、`--ready`、`--cycle`、`--limit`、`--fields`、`-o table|wide|json|yaml|md`，默认 `-o table`，支持 `-o json` 供 AI 消费）；
  - 同时为 `atlas get tasks` 增加 `--limit <N>`（`N > 0` 时截断返回前 N 条，避免列表过大撑爆上下文）与 `--fields <f1,f2,...>`（白名单字段投影，支持 `key`、`title`、`state`、`category`、`priority`、`assignee`、`project`、`cycle`、`updated`、`created`、`id`、`body` 等；用于 `json`/`yaml`/`table` 输出时仅输出指定字段；非法字段名返回明确错误并列出可选字段）。
  - 注册合理补全（如 `query` 的 `--project`/`--cycle`、`--fields` 静态候选补全）。

## 验收清单

- [x] 实现 `atlas jql schema [-o md|json]`，字段/运算符/函数与 `JqlCompiler.cs` 100% 一致。
- [x] 实现 `atlas jql validate "<JQL>" [-o table|json]`（复用 `ValidateJql`），语法错误返回非零退出码并附带行列号。
- [x] 实现 `atlas query "<JQL>"` 并为 `query` 与 `get tasks` 补齐 `--limit` 与 `--fields` 字段投影。
- [x] 补齐 `cli/internal/cli/jql_test.go` 单元测试（覆盖 `schema`、`validate` 成功/失败、`query`、`--limit`、`--fields` 投影与非法字段报错）。
- [x] 更新 `cli/README.md` 简要说明 AI/JQL 用法；全仓 `just check` 通过。

> **完成记录**：commit `7af02a1`（合并 `5ffb991`）。新增 `cli/internal/cli/jql.go`、`jql_test.go`、`AtlasClient.ValidateJql`，扩展 `get.go` `--limit`/`--fields` 与 `completion.go` 补全，`go test -race ./...` 全部通过。
