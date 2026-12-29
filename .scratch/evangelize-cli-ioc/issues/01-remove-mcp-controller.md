---
status: done
labels: [enhancement, ready-for-agent]
atlas_key: ATLAS-75
blocked_by: []
---

# 01: 移除核心 McpController 并同步 OpenAPI 与架构文档

**What to build:** 从 `Noa.Atlas.Modules.Issues` 移除未使用的 `McpController.cs`（停止继续背负 29KB 死代码债），清理 `Program.cs` 路由横幅与集成测试中的 `/api/mcp` 断言，更新 `docs/architecture/04-ai-mcp-and-plugins.md` 明确 CLI-First 与 MCP-as-Plugin 路线，并同步 OpenAPI 与前后端生成代码。

**Blocked by:** None (can start immediately)

- [x] 移除 `src/Noa.Atlas.Modules.Issues/Features/Mcp/McpController.cs` 与空目录
- [x] 清理 `Program.cs`、`DualTokenAuthTests.cs`、`OpenApiContractTests.cs`、`WorkspacePermissionsTests.cs` 中对 `/api/mcp` 的引用
- [x] 更新 `docs/architecture/04-ai-mcp-and-plugins.md` 说明 MCP 将在未来以独立 Orchard 插件形态提供
- [x] 运行 `just sync-contract && just check` 全绿
