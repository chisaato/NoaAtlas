---
status: done
labels:
  - ready-for-agent
  - enhancement
atlas_key: ATLAS-114
depends_on: []
---

# 02. 重构项目共享与授权页、全局 Badge 间距与成员权限抽屉

- **Commit**：`e0939d3`（`refactor(frontend): consolidate project access settings, polish badges and member permissions drawer`）
- **决策记录**：完整 Q1–Q8 见 [spec.md](../spec.md)。

## 关键改动

- `frontend/app/app.config.ts`：全局放宽 Badge 内边距（`xs: px-2 py-0.5`、`sm: px-2.5 py-1`、`md: px-3 py-1`）。
- `frontend/app/types/atlas.ts`：新增 `PROJECT_VISIBILITY_META.*.shortLabel`、`ACL_ROLE_LABELS`、`ACL_ROLE_OPTIONS`（纯中文：`只读` / `协作` / `管理`）。
- `frontend/app/components/ProjectSettingsShell.vue`：顶栏「查看任务」调整为 `size="sm" variant="ghost"`。
- `frontend/app/components/ProjectPermissionSchemeSection.vue`：合并可见性与权限方案选择器，统一显式「保存策略」与重置按钮。
- `frontend/app/components/ProjectGrantAccessModal.vue`：新增统一授权弹窗，支持「工作区成员与组」/「外部用户」切换。
- `frontend/app/components/ProjectMemberPermissionsDrawer.vue`：新增成员切换器（支持 `Human` / `Agent`），精简头部并移除 `Specific Wins` 术语。
- `frontend/app/pages/w/[wsId]/settings/projects/[id]/access.vue`：移除 `#actions`，收拢为「访问策略」与「成员与授权」2 个区块，补全隐式 `工作区继承` 个人覆盖行与行内二次确认移除。
- `frontend/app/pages/w/[wsId]/settings/projects/[id]/index.vue`：可见性改为只读摘要并跳转至共享与授权页。
- `frontend/tests/permissions.test.ts`：补充 Q1–Q8 结构与文案断言。

## 验证结果

- `./scripts/check-guardrails.sh`：通过。
- 前端 Vitest：`36/36` 文件（`193` 项用例）通过；`nuxt typecheck` 与 `nuxt build` 通过。
- 已完成 Web 镜像部署并验证线上首页返回 `200`。
