# OpenAPI 3.0 契约管道与 Go CLI（`atlas`）规格说明

- **状态标签**：`ready-for-agent`
- **关联 ADR**：[ADR-0001](../../docs/adr/0001-dual-token-bearer-auth-and-explicit-oidc-linking.md)、[ADR-0002](../../docs/adr/0002-openapi-contract-and-go-cli.md)
- **术语表**：[GLOSSARY.md](../../GLOSSARY.md)

## Problem Statement

NoaAtlas 目前只有 Web 界面与直接面向 HTTP 的后端接口，缺乏面向开发者、终端重度用户与自动化脚本的原生 CLI（类似 `gh` / `kubectl` / `jira-cli`）。同时，后端控制器普遍返回无强类型标注的响应结构，既没有可机读的 **API Contract**，也无法自动生成 Go CLI 客户端或未来的前端 TypeScript 类型，导致多端契约容易漂移。

此外，NoaAtlas 已支持本地密码与多个外部 OIDC Provider（如 Zitadel）登录。若直接要求用户在终端手动申请并粘贴令牌，交互摩擦过高；若在后端搭建完整的 OIDC Provider，则会形成沉重的“CLI → NoaAtlas → Zitadel”套娃。最后，传统 CLI 常见的 `--set-title --set-state ...` 超长参数、需要死记硬背的快捷键以及会卡死终端的远端 Tab 补全，都会显著降低日常使用体验。

## Solution

建立一条由单一 **API Contract**（OpenAPI 3.0）驱动的后端—CLI 契约管道，并在 monorepo 下提供原生的 Go CLI（命令名 `atlas`）：

1. 后端以 `.NET 10` 内置 OpenAPI 能力显式输出 OpenAPI 3.0 快照并支持无数据库离线导出与防漂移校验，核心业务面采用强类型 DTO 与稳定操作名，错误模型沿用现有结构以兼容 Web 前端。
2. Go CLI 通过锁定版本的 `oapi-codegen` 自动生成轻量客户端，基于轻量浏览器 PKCE 授权码流（签发一次性 **CLI Exchange Code** 兑换标准双 Token 会话）实现低摩擦登录，同时支持 PAT 与环境变量以适配无头、CI 与 Agent 场景。
3. 命令体验融合 `kubectl` 风格简洁语序与统一输出格式、三层渐进字段编辑（`$EDITOR` YAML frontmatter + Markdown diff PATCH、交互选择器、短动词与轻量 `patch`）、服务端动态补全（短命缓存 + 前缀过滤 + 超时降级 + `fzf` 流式协作）、Markdown 导出、Kitty 协议终端内联看图，以及带底部常驻快捷键提示栏与 `?` Cheat Sheet 浮层的 Bubbletea 全交互 TUI。
4. 对本轮明确不实施但不可或缺的后续能力（剩余后端 Controller 强类型 DTO、前端 TypeScript 客户端生成、后端 S3 图片/附件存储），在任务目录中显式立项挂起跟踪。

## User Stories

1. As a backend maintainer, I want to export an OpenAPI 3.0 **API Contract** without connecting to PostgreSQL, so that CI and local tooling can inspect and diff API changes cleanly in database-free environments.
2. As a backend maintainer, I want an automated drift check between the running backend's OpenAPI document and the committed contract snapshot, so that API changes cannot silently fall out of sync with generated clients.
3. As a Go CLI maintainer, I want to regenerate the Go HTTP client from the committed **API Contract** using a repo-pinned tool version, so that any developer or CI runner gets reproducible client code without global tool installation.
4. As a backend maintainer, I want CLI-facing core endpoints to expose strongly typed request/response schemas and clear operation names while preserving the existing `{ code, error }` error format, so that the generated Go client is idiomatic and the existing Web frontend keeps working without breaking changes.
5. As a developer on a workstation, I want to run `atlas auth login` to authenticate in my browser using whatever method my NoaAtlas instance supports (local password or upstream OIDC such as Zitadel), so that I do not have to manually copy tokens or deal with nested OIDC setup.
6. As a security-conscious user, I want the browser CLI login flow to use PKCE and a 60-second single-use **CLI Exchange Code** exchanged for standard dual tokens, so that formal Access/Refresh tokens never appear in localhost callback URLs and I can see and revoke CLI sessions alongside Web sessions.
7. As a user running multiple CLI commands concurrently (or across shell panes), I want Refresh Token rotation to be coordinated by a local file lock, so that simultaneous commands do not trigger **Refresh Token Family** replay revocation and unexpectedly log me out.
8. As a developer on a headless SSH host, I want `atlas auth login --no-browser` to print the authorization URL and let me paste back the verification code, so that I can still use browser-based authentication without a local desktop environment.
9. As a CI pipeline or AI agent operator, I want to authenticate via `--token <PAT>` or environment variables (`ATLAS_TOKEN`, `ATLAS_API_URL`) that override local profiles, so that non-interactive automation works safely without storing browser sessions.
10. As a user working across multiple NoaAtlas instances, I want named **CLI Profile** entries with isolated URLs, credentials, default projects, and completion caches, so that switching between staging, personal, and work instances never leaks tokens or cache entries.
11. As a Linux container or server user without a desktop keyring daemon, I want credentials to automatically fall back from the system keyring to a `0600`-permission local credentials file, so that authentication works reliably in both desktop and headless environments.
12. As a developer familiar with `kubectl`, I want concise `<verb> <resource>` commands with short aliases (such as `get tasks|t`, `get projects|p`, `get cycles|c`, `get views|v`, `get workflows|wf`, and `describe`) and a unified `-o table|wide|json|yaml|md` output flag, so that I can read and script against NoaAtlas with minimal typing.
13. As a developer editing a task's title, state, priority, assignee, cycle, parent, or description, I want `atlas edit <KEY>` to open a YAML frontmatter + Markdown document in `$EDITOR` and PATCH only changed fields on exit, so that I never have to remember or type long `--set-*` flags.
14. As a developer who makes an invalid edit in `$EDITOR`, I want `atlas edit` to report the validation error and preserve my local draft for continued editing, so that I do not lose what I wrote.
15. As a developer who wants a quick interactive field update without opening a full editor, I want `atlas edit <KEY> -i` (and single-key pickers inside the TUI) to open searchable selection menus for state, priority, assignee, and cycle, so that common updates take seconds.
16. As a developer performing rapid daily transitions, I want short action verbs (`mv`, `assign`, `comment`, `create`) that support both concise positional inputs and `$EDITOR`/stdin for comment bodies, so that routine workflow changes feel effortless.
17. As a script or AI agent author, I want `atlas patch <KEY> field=value ...` and `--from-file` without `--set-*` sprawl, so that automated updates stay concise and readable.
18. As a terminal user, I want `atlas completion <bash|zsh|fish|powershell>` plus dynamic server-backed Tab completion for Task Keys (with title hints), Project Keys, Saved Views, Cycles, Workflow States, and Assignees, so that I can navigate remote entities as smoothly as `rclone` remotes.
19. As a terminal user pressing Tab on a flaky or slow network, I want completions to use a profile-isolated local cache (default 30s TTL, invalidated after writes), prefix filtering, and a hard 800ms timeout with silent fallback, so that Tab completion never freezes my shell.
20. As a user with `fzf` / `fzf-tab` installed, I want dynamic completion output formatted for incremental filtering and streaming without requiring the CLI to preload huge result sets, so that large workspaces stay responsive in fuzzy finders.
21. As a knowledge worker or note taker, I want `-o md` and `atlas export <KEY|project|view> --to <file|dir>` to emit Markdown files using the exact same YAML frontmatter schema as `atlas edit`, so that tasks can be archived, shared, or round-tripped cleanly.
22. As a user on a Kitty-compatible terminal (such as Kitty, Ghostty, or WezTerm), I want images referenced in task descriptions, comments, and avatars to render inline via the Kitty Graphics Protocol, while non-capable terminals or `--no-images` fall back gracefully to `[Image: alt](url)`, so that visual context works everywhere without garbling unsupported terminals.
23. As a developer who prefers visual terminal navigation, I want running bare `atlas` or `atlas tui` to open a full-screen interactive Bubbletea TUI with project/Saved View navigation, task list, live `/` filter, JQL bar, Markdown detail & comments pane, inline field pickers, and `e` to jump into `$EDITOR`, so that I can triage and work on issues without leaving the terminal.
24. As a TUI user who does not want to memorize keybindings, I want high-frequency context-sensitive shortcuts visibly pinned in a bottom status bar at all times and `?` / `F1` bound to toggle a full Cheat Sheet overlay, so that every action is immediately discoverable.
25. As a user installing `atlas`, I want cross-platform release builds with embedded version metadata and end-to-end verification against a real backend, so that I can trust the distributed binary works out of the box.
26. As a product owner planning follow-up milestones, I want explicit backlog tickets for remaining backend Controller DTO typing, frontend TypeScript client generation, and S3-compatible image/attachment storage, so that those essential capabilities are tracked and never forgotten.

## Implementation Decisions

- **契约与导出层**：后端引入 `.NET 10` 官方 OpenAPI 生成并显式固定规范版本为 OpenAPI 3.0；新增显式无数据库导出模式（跳过迁移、种子与引导超管写入）输出 `docs/api/openapi.json` 并提交入库；以集成测试对比运行时导出结果与入库快照以防止契约漂移。错误响应统一沿用 `ApiErrorResponse(Code, Error)`，保持既有前端完全兼容。
- **核心业务面契约化**：分两批将 CLI 核心接口（先 `me` / `projects` / `workflows`，再 `tasks` / `cycles` / `views` / `jql` / `principals` / `tokens`）补齐强类型 Request/Response DTO 与清晰 `operationId`，保证枚举按字符串 schema 输出并与运行时 JSON 序列化一致。剩余 Controller 移入挂起 Ticket 09。
- **Go 模块与代码生成管线**：在仓库根目录新建独立 Go 模块 `cli/`（与 `src/`、`frontend/` 并列），使用 Go `tool` 指令锁定 `oapi-codegen` 版本并通过 `go generate` 从 `docs/api/openapi.json` 生成 `ClientWithResponses`；通过请求拦截器统一注入 Bearer Token、处理到期前续期与瞬断区分。
- **轻量浏览器 PKCE 授权流与并发防护**：
  - 后端新增轻量 CLI 授权码端点（创建授权请求、确认并签发 60 秒单次消费的 **CLI Exchange Code**、凭 `code + code_verifier` 校验 PKCE `S256` 后兑换标准 Access/Refresh Token），数据持久化在 PostgreSQL 中，复用既有 **Refresh Token Family** 与会话管理接口，拒绝引入 OpenIddict 等重型 OIDC Provider。
  - 前端新增 `/cli/authorize` 授权确认页：未登录用户自动引导至既有登录流程（支持本地密码与所有已配置上游 OIDC Provider），登录后展示授权摘要并由用户显式点击确认，再回跳 `http://127.0.0.1:<port>/callback`（或展示验证码供 `--no-browser` 复制）。
  - CLI 侧支持多 **CLI Profile**（XDG 配置目录），凭据优先存系统钥匙串并自动降级为 `0600` 本地文件；环境变量优先级高于配置；Refresh Token 轮转前获取本地文件锁，避免多进程并发刷新误触发重放吊销。
- **`kubectl` 语法与三层编辑模型**：
  - 采用 `atlas <verb> <resource>` 语序、短资源别名及统一 `-o table|wide|json|yaml|md` 输出标志；严禁设计 `--set-xxx` 等超长字段赋值 flag。
  - `atlas edit <KEY>` 导出统一 YAML frontmatter + Markdown 文档至临时文件并拉起 `$EDITOR`，退出后按结构化 diff 仅发送变更字段 PATCH；无变更不发请求，校验失败保留草稿路径与内容。
  - 提供 `-i` 交互选择器、短动词（`mv`、`assign`、`comment`、`create`）以及面向脚本/Agent 的 `patch <KEY> key=value ...` / `--from-file`。
- **服务端动态补全与 `fzf` 协作**：
  - 通过 Cobra 动态补全函数向 `bash`/`zsh`/`fish`/`powershell` 提供服务端实时补全，覆盖 Task Key（附带标题摘要）、Project Key、Saved View、Cycle、Workflow State、Assignee。
  - 内置按 **CLI Profile** 隔离的本地缓存（默认 TTL 30s，所有写命令成功后主动清理对应缓存）、请求前缀过滤、800ms 硬超时与离线/失败静默降级。
  - 输出格式与数量上限设计对 `fzf` / `fzf-tab` 流式过滤友好，支持增量匹配而不一次性拉取全量历史数据。
- **Markdown 导出与 Kitty 图像协议**：
  - `-o md` 与 `atlas export <KEY|project|view> --to <file|dir>` 与 `atlas edit` 共享同一套 YAML frontmatter schema（单一定义源，避免导出与编辑字段分裂）。
  - 终端图片渲染基于任务描述/评论 Markdown 外链图片与用户头像 URL，自动探测 Kitty Graphics Protocol 兼容终端（支持显式 `--no-images` 开关）；不支持的终端降级为可读占位符 `[Image: alt](url)`。
- **Bubbletea TUI 与可发现性**：
  - 无子命令运行 `atlas` 或执行 `atlas tui` 启动全屏 TUI，支持项目/Saved View 导航、任务列表、`/` 实时筛选、JQL 输入栏、右侧 Markdown 详情与评论预览、内联字段选择器以及 `e` 唤起 `$EDITOR`。
  - 底部状态栏常驻当前焦点上下文的高频快捷键提示；固定绑定 `?` 与 `F1` 打开/关闭完整 Cheat Sheet 浮层，确保新用户无需记忆任何快捷键即可完成全部操作。
- **跨平台打包与后续演进**：构建脚本支持版本号注入与多平台（Linux/macOS/Windows）静态二进制产出；剩余 Controller 强类型 DTO（Ticket 09）、前端 TS 客户端生成（Ticket 10）、S3 对象存储与媒体闭环（Ticket 11）、本地文件系统存储驱动（Ticket 12）以及面向 AI Agent 的高级 JQL CLI 接口（Ticket 13）均按独立垂直切片演进。
- **可插拔附件存储驱动（Ticket 11 + 12）**：
  - 后端通过 `IObjectStorageService` 抽象隔离底层存储，支持 `Storage:Provider` 在 `Local`（单实例/本地开发开箱即用，落盘 `Storage:Local:RootPath`，默认 `App_Data/attachments`，防路径穿越 + 原子写，不暴露静态目录）、`S3`（多副本/云端生产，兼容 MinIO/R2/AWS S3）与 `None`（关闭上传返回 `503 storage_not_configured`）之间切换；若未显式设置 `Provider` 但配置了完整 `Storage:S3`，自动兼容视作 `S3`。
  - 无论底层驱动为 `Local` 或 `S3`，均强制经由 `AttachmentsController` 统一执行 Magic Bytes 嗅探、项目 ACL 鉴权与安全响应头。
- **AI 友好 JQL 高级查询接口（Ticket 13）**：
  - 提供 `atlas jql schema [-o md|json]` 输出与后端 `JqlCompiler` 对齐的完整字段、运算符、AI 扩展函数（`isReady()`、`inSubtree()`、`linkedIssues()`、`currentUser()`、`membersOf()`）及示例，供 AI Agent 零幻觉自发现。
  - 提供 `atlas jql validate "<JQL>" [-o table|json]` 复用 `POST /api/jql/validate`，非法语句返回非零退出码并标出行/列错误位置。
  - 提供快捷查询入口 `atlas query "<JQL>"`，并为 `query` 与 `get tasks` 补齐 `--limit <N>` 与 `--fields <f1,f2,...>` 字段投影参数，避免批量结果撑爆 AI 上下文窗口。

## Testing Decisions

好的测试只验证外部可观察行为（HTTP 契约、退出码、stdout/stderr 输出、文件内容与权限、状态转移），不绑定内部实现细节。三大测试接缝如下：

1. **后端接缝（沿用既有 .NET 集成测试体系）**：
   - 无数据库导出接缝：在不连接 PostgreSQL 的配置下启动导出模式，断言输出有效 OpenAPI 3.0 文档、核心路径与强类型 schema 完整、且与仓库快照 `docs/api/openapi.json` 一致无漂移。
   - 真实 HTTP + PostgreSQL 18 集成测试接缝（沿用 `.scratch/auth-oidc/` 已有测试工厂与可控时钟）：覆盖轻量 CLI PKCE 授权码完整流、错误 `code_verifier` 拒绝、交换码单次消费与 60s 过期、会话列表可见与吊销生效，以及核心业务接口契约改造后既有行为不变。
2. **Go CLI 接缝（新增 `cli/` 内单元测试与组件测试）**：
   - 使用进程内 `httptest` 契约替身服务器模拟 API、401 刷新、5xx 瞬断与慢响应超时，配合临时 XDG 目录验证：Profile 隔离、凭据 `0600` 降级、并发文件锁轮转互斥、环境变量覆盖。
   - 注入假 `$EDITOR` 与临时目录验证 `edit` 的 diff PATCH、无变更零请求、校验失败保留草稿；验证 `mv`/`assign`/`patch` 与 `-o table|wide|json|yaml|md` 及 `export` 输出格式。
   - 验证动态补全缓存命中/写后失效、前缀过滤、800ms 超时静默降级、Kitty 能力探测与降级占位符。
   - 验证 Bubbletea TUI 模型的关键按键状态转移：底部快捷键栏随焦点更新、`?`/`F1` 正确切换 Cheat Sheet 浮层、筛选与编辑触发。
3. **端到端烟雾接缝**：
   - 编译真实 `atlas` 二进制针对本地测试后端执行最小闭环烟雾测试（PAT/授权认证、查询、编辑/短动词、导出、补全命令）。

## Out of Scope

- **后续扩展 Ticket（均已纳入同一规格演进）**：
  - 剩余后端 Controller 全量强类型 DTO 改造（Ticket 09，已完成）。
  - `frontend/` 基于 `docs/api/openapi.json` 的 TypeScript 类型与客户端自动生成（Ticket 10，已完成）。
  - 后端接入 S3 兼容对象存储实现图片/附件上传、鉴权读取与 Web/CLI 闭环（Ticket 11，已完成）。
  - 本地文件系统附件存储驱动与 `Storage:Provider` 抽象切换（Ticket 12）。
  - 面向 AI Agent 的 JQL CLI 增强：`jql schema`、`jql validate`、`query` 与 `--limit`/`--fields`（Ticket 13）。
- **明确不做**：
  - 不在 NoaAtlas 中引入 OpenIddict 等完整第三方 OAuth2/OIDC Provider 或 `.well-known` Discovery / Device Flow。
  - 不提供 `--set-title`、`--set-state`、`--set-priority` 等超长字段修改 flag。

## Further Notes

- 决策优先级：所有认证与会话安全规则以 [ADR-0001](../../docs/adr/0001-dual-token-bearer-auth-and-explicit-oidc-linking.md) 为准，CLI 与 OpenAPI 契约架构以 [ADR-0002](../../docs/adr/0002-openapi-contract-and-go-cli.md) 为准。
- 当前阶段 01–08 为本轮核心实施范围；执行轮结束后必须第一时间提醒用户推进挂起的 Ticket 09（剩余 DTO）、Ticket 10（前端 TS 生成）与 Ticket 11（S3 图片存储）。
