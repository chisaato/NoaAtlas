---
status: done
labels: [enhancement, ready-for-agent]
atlas_key: ATLAS-76
blocked_by: [01]
---

# 02: 后端 Metadata JSONB 升级与 Project AgentInstructions 继承

**What to build:**
1. 为 `TaskItem` 与 `TaskActivity` 引入 `metadata`（PostgreSQL `jsonb`，默认 `{}`），无损迁移既有 `task_activities.co_author_type/co_author_name` 到 `metadata->'coAuthor'`，支持 `coAuthor`、`syncFrom`、`syncOut`、`originRepo` 等命名空间元数据，建立 `jsonb` GIN 索引，并保持既有 `X-Atlas-Co-Author` / CLI `--co-author` 与前端胶囊展示完全兼容。
2. 为 `Project` 新增 `agent_instructions` 可空字段（Issue Tracker 侧项目协作约定），在 `GET /api/projects`、`POST /api/projects`、`PATCH /api/projects/{id}` 支持读写，并在返回中沿 `ltree` 祖先链计算 `effectiveAgentInstructions`；同时修复 `ProjectsController.Create` 漏校验 `workflowId` 同 Workspace 归属的缺陷。

**Blocked by:** 01

- [x] EF Core 迁移：新增 `tasks.metadata`、`task_activities.metadata`（回填既有 `co_author_*` 后平滑兼容/清理）及 `projects.agent_instructions`
- [x] `TaskDetailResponse` / `TaskListItemResponse` / `TaskActivityResponse` / 创建与更新 DTO 支持 `metadata`，并保持 `coAuthor` 自动归属与前端胶囊正常显示
- [x] `ProjectResponse` 返回 `agentInstructions` 与沿 `ltree` 继承拼接的 `effectiveAgentInstructions`；`ProjectsController.Create` 补齐 `workflowId` 同 Workspace 校验
- [x] 补齐后端集成测试（Metadata 回填/读写、`agentInstructions` 祖先继承、`CreateProject` 跨 Workspace `workflowId` 拒绝）
- [x] 运行 `just sync-contract && just check` 全绿
