---
status: done
labels:
  - ready-for-agent
  - enhancement
atlas_key: "ATLAS-30"
blocked_by: []
---

# 后端增补 Idempotency-Key 防重与标题/正文 ExpectedUpdatedAt 409 冲突检测契约

## 目标

为离线重试与多端协作提供最小化、完全向后兼容的服务端契约支撑，防止弱网重复创建任务/评论及标题/正文静默覆盖。详细规格见 [spec.md](../spec.md)。

## 改动范围

1. **轻量幂等防重表与拦截**
   - 新增实体 `IdempotencyRecord` 与表 `issues.idempotency_records`（复合唯一键 `(principal_id, idempotency_key, endpoint)`、响应状态码、JSON 响应体、创建时间）及 EF Core 迁移。
   - 在 `POST /api/tasks` 与 `POST /api/tasks/{idOrKey}/comments` 支持可选请求头 `Idempotency-Key`（长度校验 ≤ 128）：命中 24 小时内同键记录时直接返回首次响应（不重复建任务或评论）；不传该 Header 时行为完全不变。
2. **标题/正文轻冲突检测**
   - `TasksController.UpdateTaskRequest` 新增可选 `DateTimeOffset? ExpectedUpdatedAt`。
   - 仅当请求修改 `Title` 或 `DescriptionMd`、同时提供了 `ExpectedUpdatedAt` 且服务端 `task.UpdatedAt > ExpectedUpdatedAt` 时返回 `409 Conflict`（结构化负载：`code: "task_content_conflict"`、当前服务端 `updatedAt`、`title`、`descriptionMd` 及完整快照）。
   - 未传 `ExpectedUpdatedAt` 或仅修改状态/优先级/负责人/完结原因等非正文单字段时，继续按字段级 PATCH 直接合并。
3. **契约同步与测试**
   - 运行 `just sync-contract` 更新 `docs/api/openapi.json`、`frontend/app/types/api.gen.ts` 与 `cli/internal/api/client.gen.go`。
   - 新增后端集成测试：同 `Idempotency-Key` 重复创建任务/评论只产生一条记录；过期 `ExpectedUpdatedAt` 改标题/正文返回 `409` 并携带服务端快照；同情况下仅改 `Priority`/`StateId` 仍合并成功。

## 验收标准

- 完全向后兼容现有 Web/CLI 调用。
- 集成测试全绿且 `just check` / `bun run api:check` 通过。
