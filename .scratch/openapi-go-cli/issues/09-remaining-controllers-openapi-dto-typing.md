# 09: 【后续挂起】剩余后端 Controller 强类型 DTO 补全

**What to build:** 在 CLI 核心业务面完成契约化之后，补齐后端剩余 Controller（认证会话、OIDC、实例管理后台、StarMap、MCP 等）的强类型 Request/Response DTO 与 OpenAPI 标注，实现全站 **API Contract** 100% 强类型覆盖。

**Blocked by:** 02: 核心业务面强类型 DTO 与 API 契约补全

**Status:** done

> **完成说明**：已补齐 `AuthSession`、`OIDC`、`Admin`、`StarMap`、`MCP` 以及遗漏的 3 个 `Projects/{id}/acl` 端点，实现全站 `/api/` 100% 强类型契约覆盖。

- [x] 为 `AuthSession`、`OIDC`、`Admin`、`StarMap`、`MCP` 等剩余 Controller 的全部接口补齐强类型 Request/Response DTO、清晰 `operationId` 与成功/错误响应标注。
- [x] 确认无匿名对象返回导致的空 schema 或 `any` 退化，错误响应统一使用 `ApiErrorResponse`。
- [x] 重新导出 **API Contract** 快照并通过防漂移检测，全站后端与前端既有测试 100% 通过。

> **验证结果**：`just sync-contract` 成功；`just test-backend` 18/18 通过（含全站 `/api/` 扫描断言）；`just test-cli` 全部通过。
