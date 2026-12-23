# 01: 双 Token 本地登录、重启安全签名与统一认证客户端

**What to build:** 搭建后端 HTTP 集成测试与前端 Vitest 测试双接缝，落地双 Token（Bearer + CORS）本地密码登录与登出闭环，使生产环境强制拒绝未认证请求（保留既有 API Token 兼容与显式 `DevMock` 开关），并确保后端重启后前端无需手动刷新即可静默续期完成后续请求。

**Blocked by:** None (can start immediately)

**Status:** done

- [x] **Local User** 扩展可空 `PasswordHash`、默认 `false` 的 `IsInstanceAdmin` / `IsDisabled`，`Email` 改为可空且仅对非空归一化值保持唯一约束；新增 PostgreSQL 持久化的 **Refresh Token Family** 存储（仅保存令牌 SHA-256 哈希、轮转使用标记、吊销原因与过期/绝对过期上限）。
- [x] JWT HS256 签名密钥优先读取 `Auth:Jwt:SigningKey`（使用 `IsNullOrWhiteSpace` 判定并 `Trim()`），否则按 `Auth:KeyDirectory` → `DataProtection:KeyDirectory` → 默认目录回退并原子落盘 `jwt-signing.key`（至少 32 字节、Unix `0600` 权限、读取后 `Trim()`）；JWT 头部携带 `kid`；默认 TTL 为 Access Token 15 分钟、Refresh Token 30 天轮转续期（绝对上限 90 天）。
- [x] 后端提供 `POST /api/auth/login`（支持用户名或邮箱 + 密码）、`POST /api/auth/refresh`（行锁原子轮转；重放已使用令牌立即吊销整个 **Refresh Token Family** 并返回 401）、`POST /api/auth/logout` 与扩展后的 `GET /api/me`（含 `isInstanceAdmin`、`hasPassword`、`email`）。
- [x] 既有 API Token（PAT）继续通过 `Authorization: Bearer` 或 `X-Api-Key` 正常访问受保护接口；未认证请求返回 401；生产环境彻底禁用默认用户兜底与 `X-Principal-Id`，仅 `Development` 且显式开启 `DevMock` 开关时允许启用。
- [x] 后端配置显式 CORS 允许源白名单（支持 `Authorization` 与 `Content-Type`），不依赖跨站 Cookie；前端支持通过公共配置 `NUXT_PUBLIC_API_BASE_URL` 直连独立后端域名。
- [x] 前端落地唯一认证客户端（Access Token 仅存内存，Refresh Token 存 `localStorage`），实现 Bearer 注入、401 同页并发折叠与单次刷新重放、严格区分 `unauthorized (401/403)` 与 `transient (5xx/网络异常)`（瞬断绝不清本地令牌或跳转 `/login`），并交付 `/login` 与登出闭环。
- [x] 建立后端 HTTP 集成测试接缝（真实托管工厂 + 真实 PostgreSQL 18 + 可控时钟）并验证：登录、15 分钟过期后静默刷新、重放吊销整族、禁用用户拦截、PAT 兼容、CORS 预检，以及“保留同一密钥目录与数据库重建第二个托管实例模拟后端重启”后既有令牌与续期依然有效。
- [x] 建立前端 Vitest 测试接缝并验证：401 刷新重放、并发只发一次刷新、502/网络异常不丢状态且恢复后自愈，以及静态扫描护栏禁止认证客户端之外直接裸调 `/api/` 或 `/auth/`。

> **验证结果**：`dotnet test Noa.Atlas.slnx` 10/10 通过；`frontend` 下 `bun run test` 4/4 通过、`bun run typecheck` 与 `bun run build` 均退出 0。
