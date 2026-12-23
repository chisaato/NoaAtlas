# 03: 轻量浏览器 PKCE 登录、PAT 备选与多 Profile 凭据存储

**What to build:** 让用户能通过 `atlas auth login` 一键拉起浏览器复用 NoaAtlas 全部上游登录方式（本地密码及 Zitadel 等外部 OIDC Provider）完成免套娃授权，同时支持无头环境 `--no-browser`、CI/Agent 的 PAT 与环境变量覆盖，并提供多 **CLI Profile** 隔离与并发安全刷新。

**Blocked by:** 01: OpenAPI 3.0 无库导出管道与 Go Client 骨架

**Status:** done

- [x] 后端新增轻量 CLI PKCE (`S256`) 授权码端点并持久化授权请求，签发 60 秒单次消费的 **CLI Exchange Code**；CLI 凭 `code + code_verifier` 兑换符合 ADR-0001 的标准双 Token（Access Token + 可轮转 Refresh Token），并纳入既有会话列表与吊销体系；错误 `code_verifier`、过期或重复消费均严格拒绝。
- [x] 前端新增 `/cli/authorize` 授权确认页：未登录自动引导至既有登录流程（本地密码或任意已配置外部 OIDC Provider），登录后展示授权范围并由用户显式确认；支持回跳本地 `127.0.0.1` 临时端口回调或展示授权码供 `--no-browser` 手动粘贴。
- [x] CLI 支持遵循 XDG 规范的多 **CLI Profile** 配置（服务端地址、前端地址、认证方式、默认项目），隔离不同实例的凭据与缓存；支持 `ATLAS_TOKEN` / `ATLAS_API_URL` 环境变量高优先级覆盖。
- [x] Refresh Token 与 PAT 优先写入系统钥匙串，无 keyring 服务的 Linux/容器环境自动降级为 `0600` 权限本地凭据文件；`logout` 同步清除本地凭据并撤销服务端会话。
- [x] 实现 `atlas auth login`（默认浏览器 PKCE，支持 `--no-browser` 与 `--token <PAT>`）、`atlas auth logout` 与 `atlas auth status`；更新 **API Contract** 并重生成 Go 客户端。
- [x] CLI 请求层统一注入 Bearer Token，在到期前主动续期并在遇到 401 时静默刷新重放；严格区分 401/403 认证失效与 5xx/网络瞬断（瞬断不清除本地凭据）；Refresh Token 轮转前强制获取本地文件互斥锁，防止多进程并发误触发 **Refresh Token Family** 重放吊销。
- [x] 后端集成测试覆盖 PKCE 完整闭环、错误校验码、重放与过期拒绝、会话吊销；Go 测试覆盖多 Profile 隔离、`0600` 降级、环境变量覆盖、并发轮转互斥与瞬断保留会话。

> **验证结果**：与 Ticket 02 合并后重新导出 `docs/api/openapi.json` 并重生成 `client.gen.go`；`dotnet test Noa.Atlas.slnx` 15/15 通过；`cli` 下 `go test -race ./...` 与 `go build ./...` 全部通过；前端 `bun run test`（4/4）与 `bun run typecheck` 通过。
