# 01: OpenAPI 3.0 无库导出管道与 Go Client 骨架

**What to build:** 打通“后端强类型 DTO → OpenAPI 3.0 **API Contract** 无数据库导出 → `oapi-codegen` 自动生成 Go 客户端 → `atlas` CLI 发起真实类型化调用”的最小端到端闭环，并建立防漂移检测与 Go 测试接缝。

**Blocked by:** None (can start immediately)

**Status:** done

- [x] 后端接入 `.NET 10` 内置 OpenAPI 能力并显式锁定规范版本为 OpenAPI 3.0，确保枚举按字符串 schema 输出并与运行时 JSON 序列化一致。
- [x] 提供显式无数据库导出模式（跳过迁移、种子初始化与引导超管逻辑），将 **API Contract** 快照落盘为仓库内版本化文件，并新增自动化测试断言运行时导出结果与入库快照一致无漂移。
- [x] 统一错误响应 DTO 为既有 `ApiErrorResponse(Code, Error)`，保持与现有 Web 前端 100% 兼容。
- [x] 对首批核心接口（当前用户 `me`、项目列表/创建/更新、工作流列表）补齐强类型 Request/Response DTO 与清晰 `operationId`，更新 **API Contract** 快照。
- [x] 初始化 monorepo 下的独立 Go 模块 `cli/`，通过 Go `tool` 指令锁定 `oapi-codegen` 版本并配置 `go generate` 从 **API Contract** 生成轻量的 `ClientWithResponses` 客户端。
- [x] 实现最小可用 `atlas` 命令（`atlas version`、`atlas get projects|p` 支持 `-o table|wide|json|yaml`），支持通过环境变量指定服务地址与 PAT 完成一次真实端到端查询。
- [x] 建立 Go 单元测试接缝（进程内 `httptest` 替身），覆盖生成的客户端反序列化、错误响应映射以及 `-o` 输出格式。

> **验证结果**：`dotnet test Noa.Atlas.slnx` 12/12 通过；`cli` 下 `go generate ./...`、`go test -v ./...` 与 `go build ./...` 全部通过。
