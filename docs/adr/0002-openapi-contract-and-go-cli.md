# 0002. OpenAPI 3.0 契约管道与 Go CLI（`atlas`）

- **状态**：Accepted
- **日期**：2026-12-24

## 背景（Context）

NoaAtlas 需要一款面向开发者、运维与自动化脚本的原生 CLI（体验对标 `gh` / `kubectl` / `jira-cli`），同时希望以单一 **API Contract** 驱动 Go CLI 以及未来 `frontend/` 的 TypeScript 客户端生成，避免在后端、前端与 CLI 之间维护三套手写 DTO 导致契约漂移。

同时，后端已依据 [ADR-0001](./0001-dual-token-bearer-auth-and-explicit-oidc-linking.md) 落地了双 Token Bearer（Access Token + 可轮转 **Refresh Token Family**）与多上游 OIDC Provider（如 Zitadel）登录体系。CLI 需要无缝复用全部上游认证方式，而不能在 NoaAtlas 中再引入一套重型 OIDC Provider 形成“CLI → NoaAtlas → Zitadel”的协议套娃。

## 决策（Decision）

1. **Go 语言选型与仓库布局**
   - CLI 采用 Go 开发，利用单文件静态二进制、毫秒级冷启动、零依赖交叉编译，以及 Cobra 与 Charm（Bubbletea / Lipgloss / Huh）生态构建原生终端体验。
   - 源码放在当前 monorepo 的 `cli/` 目录（独立 `go.mod`，与 `src/`、`frontend/` 并列），以便在同一次变更中同步调整后端接口、更新 **API Contract**、重生成 Go 客户端并执行集成验证。
   - 二进制命令名定为 `atlas`。

2. **OpenAPI 3.0 契约管道与 `oapi-codegen`**
   - 后端使用 `.NET 10` 内置的 `Microsoft.AspNetCore.OpenApi` 显式锁定输出 **OpenAPI 3.0**（而非 3.1，以保证 Go 侧代码生成器的最高兼容性）。
   - 提供显式无数据库导出模式，跳过启动期 PostgreSQL 迁移与种子初始化，将 **API Contract** 快照落盘至 `docs/api/openapi.json` 并纳入版本控制；配合防漂移自动化测试，防止后端契约变更后忘记更新快照。
   - Go 侧选用 `oapi-codegen`（通过 `cli/go.mod` 的 Go `tool` 指令锁定版本并由 `go generate` 驱动），生成轻量的 `ClientWithResponses` 客户端，不依赖全局预装工具或重型运行时。
   - 错误响应模型统一沿用后端既有的 `ApiErrorResponse(Code, Error)`，保持与现有前端 100% 兼容，不切换为 RFC 7807 `ProblemDetails`。
   - 本轮优先对 CLI 核心业务面完成强类型请求/响应 DTO 契约化与清晰 `operationId` 标注；其余 Controller 全量 DTO 补齐与 `frontend/` TypeScript 客户端生成拆为后续挂起 Ticket 分阶段推进。

3. **轻量浏览器 PKCE 授权码流与 PAT 备选**
   - 拒绝在 NoaAtlas 后端引入 OpenIddict 等重型 OAuth2/OIDC Provider 基础设施。
   - 默认主登录流程采用轻量 **Authorization Code + PKCE (`S256`)**：`atlas auth login` 在本地监听 `127.0.0.1` 临时端口并拉起 NoaAtlas 前端 `/cli/authorize` 确认页；用户在浏览器中通过本地密码或任意已配置的上游 OIDC Provider 完成登录并显式确认授权后，后端签发 60 秒一次性 **CLI Exchange Code** 回跳 localhost；CLI 凭 `code + code_verifier` 换取 ADR-0001 标准双 Token 会话，统一纳入既有 `/api/auth/sessions` 会话查看与吊销体系。
   - 针对无头 SSH、CI 或 Agent 环境，提供 `--no-browser` 手动粘贴授权码模式、`--token <PAT>` 以及 `ATLAS_TOKEN` 环境变量覆盖。
   - CLI 侧在执行 Refresh Token 轮转时必须持有本地文件互斥锁，避免并发终端命令同时轮转同一枚 Refresh Token 而误触发 **Refresh Token Family** 重放吊销。

4. **配置与凭据存储**
   - 遵循 XDG 规范，在 `~/.config/atlas/config.yaml` 中维护多 **CLI Profile**（服务端 API 地址、前端地址、认证方式、默认项目等）。
   - Refresh Token 与 PAT 优先写入系统钥匙串（`go-keyring`）；在无 keyring 服务的 Linux 服务器或容器环境中，自动降级至 `0600` 权限的本地凭据文件 `~/.config/atlas/credentials.json`。
   - 环境变量（`ATLAS_TOKEN`、`ATLAS_API_URL`）优先级高于本地配置，便于 CI 与脚本覆盖。

5. **CLI 交互体验硬约束**
   - **语序与输出**：采用 `kubectl` 风格的 `atlas <verb> <resource>` 语序、资源短别名与统一 `-o table|wide|json|yaml|md` 输出格式；无子命令或 `atlas tui` 进入全屏交互 TUI。
   - **三层渐进编辑模型**：严禁使用 `set --arg1 --arg2` 等超长 flag 组合修改任务字段。人类与脚本统一通过以下三层交互完成修改：
     1. `$EDITOR` 文档编辑（YAML frontmatter + Markdown 正文，退出后按 diff 仅 PATCH 变更字段，校验失败保留本地草稿）；
     2. 交互式选择器（`-i` 或 TUI 内单键弹窗）；
     3. 高频短动词（如 `mv`、`assign`、`comment`）以及面向脚本/Agent 的轻量 `patch <KEY> key=value` / `--from-file`。
   - **TUI 可发现性**：Bubbletea TUI 强制在底部常驻当前上下文的高频快捷键提示栏，并固定绑定 `?`（及 `F1`）一键弹出/关闭完整 Cheat Sheet 浮层，不要求用户死记快捷键。
   - **服务端动态补全**：通过 Cobra 动态补全机制结合按 **CLI Profile** 隔离的本地短命缓存（默认 TTL 30 秒，写操作后主动失效）、前缀过滤与 800ms 硬超时静默降级，保证 Tab 补全永不卡死终端；输出格式保持对 `fzf` / `fzf-tab` 流式加载友好。
   - **富媒体与导出**：Markdown 导出与 `$EDITOR` 编辑共享同一套 YAML frontmatter schema；终端图片渲染支持 Kitty Graphics Protocol 自动探测与无损降级，不阻塞文本阅读。

## 理由与权衡（Rationale / Trade-offs）

- **选择 Go 而非 C# NativeAOT**：`atlas` 定位为薄客户端与终端交互工具，无需在本地复用大量后端领域代码。Go 在静态分发、启动速度、交叉编译与 TUI 生态（Bubbletea / Lipgloss）上优势明显，也规避了 C# AOT 在 JSON 反射、HTTP 与终端库上的裁剪风险。
- **选择 OpenAPI 3.0 + `oapi-codegen` 而非 3.1 / `ogen` / `Kiota`**：OpenAPI 3.0 在 Go 生态兼容性最成熟；`oapi-codegen` 生成代码简洁地道、几乎无额外运行时依赖，自带 `ClientWithResponses` 与 `RequestEditorFn`（便于统一注入 Bearer 与刷新逻辑）；`ogen` 对规范过于挑剔，`Kiota` 代码与运行时偏重。
- **选择轻量浏览器 PKCE 授权流而非 OpenIddict**：既彻底解决了“CLI → NoaAtlas → Zitadel”多层 OIDC 套娃问题，又复用全部现有登录与会话治理设施，实施与运维成本低了一个数量级。代价是不对外充当通用第三方 OAuth2/OIDC 授权服务器；若未来有外部生态需要标准 Discovery/Device Flow，可在此决策基础上单独演进。
- **先契约化核心业务面再补全站 DTO**：先闭环 CLI 高频业务面能最快验证整个导出—生成—调用链路，避免一次性修改 50+ 接口拖延交付；剩余接口与前端 TS 生成通过挂起 Ticket 显式追踪，避免遗漏。

## 后果（Consequences）

- 后端核心业务 Controller 必须逐步以强类型请求/响应 DTO 和明确 `operationId` 替代匿名对象返回值，并在 CI/测试中保持 `docs/api/openapi.json` 与代码同步。
- 后端新增轻量 CLI PKCE 授权码端点，前端新增 `/cli/authorize` 确认页；CLI 与 Web 会话共享同一套 **Refresh Token Family** 审计与吊销能力。
- 后续待推进项已在 `.scratch/openapi-go-cli/issues/` 中独立挂起跟踪：剩余后端 Controller 强类型 DTO 补全、前端 TypeScript 客户端生成、以及后端 S3 兼容图片/附件对象存储。
- 完整规格与垂直切片任务见 `.scratch/openapi-go-cli/`。
