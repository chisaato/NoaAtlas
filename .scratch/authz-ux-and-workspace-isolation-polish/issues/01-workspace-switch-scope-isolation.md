---
status: done
labels:
  - ready-for-agent
  - bug
atlas_key: ATLAS-113
depends_on: []
---

# 01. 修复切换工作区残留作用域导致跨空间 403 报错

- **Commit**：`007ae6f`（`fix(frontend): clear stale scope state and prevent cross-workspace queries on workspace switch`）
- **根因**：工作区切换时 `useWorkspaceMutations.ts` 在路由同步前抢跑触发 `loadWorkspaceData()`，`useAtlasWorkspace.ts` 保留旧 `meta` 列表与星图 `rootTask`/`scopeId`，引发跨工作区请求并触发 `403`。

## 关键改动

- `frontend/app/utils/workspaceScope.ts`：新增作用域归属校验纯函数。
- `frontend/app/composables/useAtlasWorkspace.ts`：引入 `metaWorkspaceId`、`isMetaSyncedForActiveWorkspace` 与 `clearScopedWorkspaceState`，`switchWorkspace` 跳转前同步清理并返回导航结果 `Promise<boolean>`。
- `frontend/app/composables/useWorkspaceMutations.ts`：仅在未发生路由跳转时执行 `onWorkspaceSwitched` 刷新。
- `frontend/app/composables/useWorkspaceTaskFeed.ts`：新增 `clearFeedState()`，为 feed 与星图轮询增加工作区门禁。
- `frontend/app/pages/w/[wsId]/index.vue`：切换 `routeWsId` 时清理搜索/JQL 与 feed 状态，校验 `scope`/`scopeId` 查询参数。
- `frontend/tests/workspace-scope-switch.test.ts`：新增切换防串态单元测试。

## 验证结果

- `./scripts/check-guardrails.sh`：通过。
- 前端 Vitest：`36/36` 文件（`193` 项用例）通过；`nuxt typecheck` 与 `nuxt build` 通过。
- 已完成 Web 镜像部署并验证线上首页返回 `200`。
