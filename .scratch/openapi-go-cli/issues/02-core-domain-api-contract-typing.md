# 02: 核心业务面强类型 DTO 与 API 契约补全

**What to build:** 将 CLI 高频核心业务面的剩余后端接口全部升级为强类型 Request/Response DTO 与稳定 `operationId`，重新导出 **API Contract** 并更新生成的 Go 客户端，使 CLI 后续命令完全建立在强类型契约之上且不破坏现有 Web 前端。

**Blocked by:** 01: OpenAPI 3.0 无库导出管道与 Go Client 骨架

**Status:** done

- [x] 对任务（列表/筛选/详情/创建/更新/删除/评论/关联/项目链接）、周期（列表/创建/任务绑定与解绑）、Saved View（列表/创建/删除）、JQL 校验以及主体/PAT 管理接口补齐强类型 Request/Response DTO 与清晰 `operationId`。
- [x] 所有上述接口显式标注成功与错误响应状态码及 `ApiErrorResponse`，无匿名对象返回导致的空 schema 或 `any` 退化。
- [x] 重新导出 **API Contract** 快照并校验防漂移测试通过；确认所有响应字段名与序列化格式保持与现有 Web 前端完全兼容。
- [x] 通过 `go generate` 重生成 Go 客户端并确保编译通过，覆盖核心资源查询与变更的请求/响应类型。
- [x] 运行既有后端集成测试与前端测试，验证契约强类型化未引入任何回归。

> **验证结果**：`dotnet test Noa.Atlas.slnx` 12/12 通过（覆盖 28 个核心 `operationId` 与防漂移校验）；`cli` 下 `go generate ./...`、`go test ./...`、`go build ./...` 全部通过。
