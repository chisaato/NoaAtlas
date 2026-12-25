---
status: done
labels:
  - feat
  - backend
  - auth
blocked_by: []
online_key: ATLAS-2
---

# 01 后端 OOBE 接口、并发防抢注与旁路守卫

## 目标

为 `Noa.Atlas.Modules.Issues` 与 `Noa.Atlas.Web` 增加可选 `Auth:SetupToken` 配置、`GET /api/auth/config` 状态字段、`POST /api/auth/setup` 原子初始化接口及未初始化旁路守卫，并补齐 OpenAPI 契约与集成测试。

## 涉及文件

- `src/Noa.Atlas.Modules.Issues/Features/AuthAcl/AuthOptions.cs`
- `src/Noa.Atlas.Web/appsettings.json`
- `src/Noa.Atlas.Modules.Issues/Features/AuthAcl/InstanceSettingsService.cs`
- `src/Noa.Atlas.Modules.Issues/Features/AuthAcl/AuthSessionController.cs`
- `src/Noa.Atlas.Modules.Issues/Features/AuthAcl/OidcController.cs`
- `docs/api/openapi.json`、`cli/internal/api/client.gen.go`、`frontend/app/types/api.gen.ts`（`just sync-contract`）
- `tests/Noa.Atlas.IntegrationTests/OobeSetupTests.cs`

## 验收标准

- 空库 `needsSetup == true`，`register` / `oidc/create-user` 返回 `403 setup_required`。
- `Auth:SetupToken` 配置非空时使用 `SHA256` + `CryptographicOperations.FixedTimeEquals` 校验且不泄露明文。
- `POST /api/auth/setup` 在 `instance_settings` 行锁内完成二次检查、建首个本地超管、创建/接管默认工作空间、创建私有「速记本」与写入注册策略。
- 5 并发初始化请求恰好 1 个 `201`、4 个 `409 already_initialized`。
- `BootstrapAdmin` 启用时 `needsSetup == false`，`setup` 返回 `409`。
- `just sync-contract` 与后端测试全绿。
