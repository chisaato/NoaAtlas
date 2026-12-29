# 01 — 后端：项目星标持久化与轻量 `#` 联想接口

- 状态：已完成
- 对应需求：ATLAS-85、侧栏项目星标与目录页

## 目标
- 新增 `ProjectStar` 实体、`issues.project_stars` 表及 `AddProjectStars` EF 迁移。
- 新增独立 `ProjectStarsController`（`PUT/DELETE /api/projects/{id}/star`），并在 `ProjectsController` 响应中返回 `isStarred`。
- 新增独立 `TaskSuggestService` 与 `GET /api/tasks/suggest` 轻量联想接口（不扫正文/评论、不 `COUNT(*)`）。
- 补齐集成测试 `ProjectStarsAndTaskSuggestTests.cs` 并执行 `just sync-contract`。

## 验收记录
- 已生成并核对迁移 `20261229072042_AddProjectStars.cs`。
- `ProjectStarsAndTaskSuggestTests` 已覆盖幂等星标、跨主体隔离、权限 403/404、`#number`/数字前缀/短编号/历史别名/标题检索及排除正文/评论。
- `OpenApiContractTests.cs` 已登记 `starProject`、`unstarProject`、`suggestTasks`；`just sync-contract` 已更新 OpenAPI、Go 与 TS 契约。
