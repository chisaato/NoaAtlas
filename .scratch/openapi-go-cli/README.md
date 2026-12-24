# openapi-go-cli 特性进度

- **状态标签**：`in-progress`（Tickets 01–11 已完成；新增 Tickets 12–13 实施中）
- **完整规格**：[spec.md](./spec.md)
- **关联 ADR**：[0001-dual-token-bearer-auth-and-explicit-oidc-linking.md](../../docs/adr/0001-dual-token-bearer-auth-and-explicit-oidc-linking.md)、[0002-openapi-contract-and-go-cli.md](../../docs/adr/0002-openapi-contract-and-go-cli.md)
- **相关术语**：[GLOSSARY.md](../../GLOSSARY.md)

## 已拍板决策汇总（Round 1 – Round 3）

- **特性范围与后续挂起**：本轮完成「后端 OpenAPI 3.0 契约管道 + 核心业务面强类型 DTO + Go CLI (`atlas`)」端到端闭环；同时显式挂起 **Ticket 09（剩余 Controller 强类型 DTO）**、**Ticket 10（前端 TypeScript 客户端生成）** 与 **Ticket 11（后端 S3 图片/附件存储）**。**本轮执行结束后第一时间提醒用户推进 09 / 10 / 11。**
- **仓库布局与命令名**：monorepo 内独立 Go 模块 `cli/`（与 `src/`、`frontend/` 并列），二进制命令名 `atlas`。
- **契约工具链**：`.NET 10` 内置 `Microsoft.AspNetCore.OpenApi` 固定导出 OpenAPI 3.0（无数据库导出模式落盘 `docs/api/openapi.json` 并做防漂移检测）；错误响应沿用 `ApiErrorResponse(Code, Error)`；Go 侧通过 `cli/go.mod` 的 Go `tool` 指令锁定 `oapi-codegen`（生成 `ClientWithResponses`）。
- **认证方案**：拒绝引入 OpenIddict 等重型 OIDC Provider 套娃。主方案采用轻量浏览器 **Authorization Code + PKCE (`S256`)**（复用本地密码与 Zitadel 等全部上游 OIDC，签发 60s 一次性 **CLI Exchange Code** 兑换 ADR-0001 标准双 Token，纳入 `/api/auth/sessions` 管理），CLI 侧加本地文件锁防并发 Refresh Token 轮转；无头/CI/Agent 支持 `--no-browser`、`--token <PAT>` 与 `ATLAS_TOKEN` 环境变量。
- **配置与凭据**：XDG 多 **CLI Profile**（`~/.config/atlas/config.yaml`）；Token 优先存系统钥匙串（`go-keyring`），无 keyring 时自动降级为 `0600` 本地文件；环境变量优先级最高。
- **`kubectl` 语法与输出**：`atlas <verb> <resource>` 语序与资源短别名（`tasks|t`、`projects|p`、`cycles|c`、`views|v`、`workflows|wf`），统一 `-o table|wide|json|yaml|md`；无子命令或 `atlas tui` 进入全屏 TUI。
- **三层渐进编辑（禁 `--set-*` 长 flag）**：`$EDITOR`（YAML frontmatter + Markdown diff PATCH，失败保留草稿） / `-i` 交互选择器 / 高频短动词（`mv`、`assign`、`comment`、`create`）+ 脚本用 `patch <KEY> key=value`。
- **动态补全与 `fzf` 协作**：服务端动态补全覆盖 Task Key（含标题提示）、Project Key、Saved View、Cycle、Workflow State、Assignee；按 **CLI Profile** 隔离本地缓存（30s TTL，写后失效）、前缀过滤、800ms 硬超时静默降级、对 `fzf`/`fzf-tab` 流式加载友好。
- **Markdown 导出与 Kitty 图片协议**：`-o md` / `atlas export` 与 `atlas edit` 共享同一套 frontmatter schema；终端图片支持 Kitty Graphics Protocol 自动探测与 `[Image: alt](url)` 降级（支持 `--no-images`）。
- **Bubbletea TUI 可发现性**：底部常驻当前上下文高频快捷键栏，固定绑定 `?`（及 `F1`）切换完整 **Cheat Sheet** 浮层，不要求用户背快捷键。

## 垂直切片任务与依赖

### 本轮核心实施（01–08）

| 序号 | Ticket | Blocked by | 状态 |
| :--- | :--- | :--- | :--- |
| 01 | [OpenAPI 3.0 无库导出管道与 Go Client 骨架](./issues/01-openapi-pipeline-and-go-client-foundation.md) | None | `done` |
| 02 | [核心业务面强类型 DTO 与 API 契约补全](./issues/02-core-domain-api-contract-typing.md) | 01 | `done` |
| 03 | [轻量浏览器 PKCE 登录、PAT 备选与多 Profile 凭据存储](./issues/03-cli-browser-pkce-auth-pat-and-profiles.md) | 01 | `done` |
| 04 | [kubectl 风格查询与三层渐进任务编辑](./issues/04-kubectl-style-read-and-task-editing.md) | 02, 03 | `done` |
| 05 | [服务端动态 Tab 补全与 fzf 流式协作](./issues/05-dynamic-server-completion-and-fzf-support.md) | 04 | `done` |
| 06 | [Markdown 导出与 Kitty 协议终端图片渲染](./issues/06-markdown-export-and-kitty-graphics.md) | 04 | `done` |
| 07 | [Bubbletea 全交互 TUI 与常驻快捷键 Cheat Sheet](./issues/07-bubbletea-interactive-tui.md) | 04, 06 | `done` |
| 08 | [CLI 跨平台打包与端到端烟雾验证](./issues/08-cli-release-packaging-and-e2e-verification.md) | 05, 07 | `done` |

### 后续任务（09–11）

| 序号 | Ticket | Blocked by | 状态 | 备注 |
| :--- | :--- | :--- | :--- | :--- |
| 09 | [剩余后端 Controller 强类型 DTO 补全](./issues/09-remaining-controllers-openapi-dto-typing.md) | 02 | `done` | 全站 `/api/` 100% 契约覆盖 |
| 10 | [前端 OpenAPI TypeScript 客户端生成](./issues/10-frontend-openapi-typescript-client-generation.md) | 09 | `done` | `openapi-typescript` + `api:check` 已入 `just check` |
| 11 | [后端 S3 兼容图片与附件对象存储](./issues/11-backend-s3-attachment-and-image-storage.md) | None | `done` | `AWSSDK.S3` + `atlas upload` + Kitty 同源鉴权 + Web 粘贴上传 |
| 12 | [本地文件系统附件存储驱动与 Storage:Provider 抽象切换](./issues/12-local-filesystem-attachment-storage-driver.md) | 11 | `in-progress` | `LocalObjectStorageService` + `Local`/`S3`/`None` 切换 |
| 13 | [AI 友好 JQL 高级查询 CLI 接口](./issues/13-ai-friendly-jql-cli-interface.md) | 04, 09 | `in-progress` | `atlas jql schema/validate` + `atlas query` + `--limit`/`--fields` |

## 依赖关系图

```text
01 (首批前沿)
 ├── 02 ────────┬── 09 (挂起) ── 10 (挂起)
 │              │
 ├── 03 ────────┴── 04 ──┬── 05 ──────────┐
                         ├── 06 ── 07 ────┴── 08 (本轮收敛层)

11 (done · S3 图片/附件存储) ── 12 (in-progress · Local 存储驱动)
04/09 ── 13 (in-progress · AI 友好 JQL CLI 接口)
```

## 验证汇总

- **后端集成与契约测试**：`dotnet test Noa.Atlas.slnx --logger "console;verbosity=minimal"` → **20/20 通过**（0 编译警告、零 `NU1903`；含 OpenAPI 3.0 全站防漂移、轻量 PKCE S256 授权码流、真实 Kestrel + PG18 + 编译后 `atlas` 二进制端到端烟雾测试、进程内 S3 替身附件存储与鉴权测试）。
- **Go CLI 测试与构建**：`cd cli && go test -race ./... && go build ./...` → 全部包通过（含 `api`、`auth`、`cli`、`completion`、`config`、`fsutil`、`media`、`taskdoc`、`tui`）。
- **前端测试与类型检查**：`cd frontend && bun run api:check && bun run test && bun run typecheck` → OpenAPI `api:check` 0 差异、Vitest **2 文件 11/11 通过**、`nuxt typecheck` **0 错误**；`bun run build` 构建成功。
- **跨平台发布构建**：`cli/scripts/release.sh` → 6 平台静态二进制（`linux`/`darwin`/`windows` × `amd64`/`arm64`，9.2M–11M）及 `SHA256SUMS` 校验通过。
- **双轴 Code Review 修复**：commit `440116e`（CLI/PKCE 8 项）与 `5508f1c`（`auth-oidc` 安全/并发/Spec 项）。
