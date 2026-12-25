# oobe-first-user 特性进度

- **状态标签**：`done`（`ATLAS-1` / `ATLAS-2` / `ATLAS-3` 已全部完成）
- **关联线上任务**：`ATLAS-1`（子任务：`ATLAS-2`、`ATLAS-3`）
- **完整规格**：[spec.md](./spec.md)
- **相关术语**：[GLOSSARY.md](../../GLOSSARY.md)
- **关联 ADR**：[0001-dual-token-bearer-auth-and-explicit-oidc-linking.md](../../docs/adr/0001-dual-token-bearer-auth-and-explicit-oidc-linking.md)、[0003-workspace-and-project-dual-layer-acl.md](../../docs/adr/0003-workspace-and-project-dual-layer-acl.md)

## 已拍板决策汇总

1. **访问保护机制（A1）**：当数据库中不存在任何人类用户（`PrincipalKind.Human`）时开启 Web OOBE；默认直接开放，同时可选支持 `Auth:SetupToken`（配置非空时必须通过恒定时间校验才能完成初始化），并在后端通过数据库排他行锁防并发抢注。
2. **首个管理员创建方式（A2）**：强制创建本地账号 + 密码作为防外部 IdP 故障的应急超级管理员（`IsInstanceAdmin = true`），进入系统后再按需绑定 Zitadel 等 OIDC 身份。
3. **OOBE 向导涵盖范围（A3）**：单页连贯完成「首个实例管理员（用户名 / 显示名称 / 可选邮箱 / 密码）」+「初始默认工作空间（名称与 Slug，默认 `Default Workspace` / `default`）」+「实例注册策略（`AllowLocalRegistration` / `AllowOidcCreateUser`，默认均 `false`）」，提交后直接签发双 Token 自动登录进入工作台。
4. **`Auth:BootstrapAdmin` 定位（A4）**：保留作为可选的无人值守声明式初始化（`Enabled: true` 时启动即建好超管，`NeedsSetup` 自动为 `false`，跳过 Web OOBE）。

## 垂直切片任务与依赖

| 序号 | Ticket | 线上 Key | Blocked by | 状态 |
| :--- | :--- | :--- | :--- | :--- |
| 01 | [后端 OOBE 接口、并发防抢注与旁路守卫](./issues/01-backend-oobe-setup-api-and-guards.md) | `ATLAS-2` | None | `done` |
| 02 | [前端 OOBE 向导、路由协同与单测](./issues/02-frontend-oobe-wizard-and-routing.md) | `ATLAS-3` | 01 | `done` |

## 验证汇总

- **后端测试**：`dotnet test Noa.Atlas.slnx --logger "console;verbosity=minimal"` → **45/45 通过**（含新增 `OobeSetupTests` 5 项：空库检测与旁路拦截、`Auth:SetupToken` 防泄露与恒定时间校验、自定义工作空间/速记本/策略初始化、5 并发防抢注仅 1 胜出、`BootstrapAdmin` 跳过 OOBE）。
- **Go CLI 测试与构建**：`cd cli && go test -race ./... && go build ./...` → 全部通过。
- **前端校验与构建**：`bun run api:check` 0 差异；Vitest **4 文件 21/21 通过**（含 `oobe-setup.test.ts` 8 项与 `typography-guard.test.ts`）；`nuxt typecheck` **0 错误**；`bun run build` **构建成功**。
