# 09: 【后续挂起】剩余后端 Controller 强类型 DTO 补全

**What to build:** 在 CLI 核心业务面完成契约化之后，补齐后端剩余 Controller（认证会话、OIDC、实例管理后台、StarMap、MCP 等）的强类型 Request/Response DTO 与 OpenAPI 标注，实现全站 **API Contract** 100% 强类型覆盖。

**Blocked by:** 02: 核心业务面强类型 DTO 与 API 契约补全

**Status:** ready-for-agent

> **挂起说明**：本 Ticket 不属于当前轮 01–08 必做范围；**当前执行轮结束后需第一时间提醒用户推进**。

- [ ] 为 `AuthSession`、`OIDC`、`Admin`、`StarMap`、`MCP` 等剩余 Controller 的全部接口补齐强类型 Request/Response DTO、清晰 `operationId` 与成功/错误响应标注。
- [ ] 确认无匿名对象返回导致的空 schema 或 `any` 退化，错误响应统一使用 `ApiErrorResponse`。
- [ ] 重新导出 **API Contract** 快照并通过防漂移检测，全站后端与前端既有测试 100% 通过。
