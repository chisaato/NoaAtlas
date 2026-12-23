# 10: 【后续挂起】前端 OpenAPI TypeScript 客户端生成

**What to build:** 基于全量强类型的 **API Contract**（`docs/api/openapi.json`）为 `frontend/` 接入自动化的 TypeScript 类型与客户端生成，消除前端手写 DTO 与后端接口的漂移，并与既有唯一认证客户端集成。

**Blocked by:** 09: 【后续挂起】剩余后端 Controller 强类型 DTO 补全

**Status:** ready-for-agent

> **挂起说明**：本 Ticket 不属于当前轮 01–08 必做范围；**当前执行轮结束后需第一时间提醒用户推进**。

- [ ] 为 `frontend/` 接入与 OpenAPI 3.0 兼容的 TypeScript 类型/客户端生成脚本（例如 `openapi-typescript`），并纳入前端校验流程防漂移。
- [ ] 将生成类型接入既有唯一认证客户端，保持跨标签刷新锁、瞬断保护与静态禁裸 `fetch` 护栏完整不变。
- [ ] 逐步替换关键页面的手写请求/响应类型，确保前端测试、类型检查与完整构建全部通过。
