---
status: done
labels:
  - ready-for-agent
  - enhancement
atlas_key: "ATLAS-25"
blocked_by:
  - "ATLAS-23"
  - "ATLAS-24"
---

# 同步 OpenAPI 契约、改造 Go CLI 与前端工作区/超管页并补齐 ADR-0004

## 目标

完成契约生成、Go CLI 客户端侧名称解析、前端移除 Slug 与新增默认工作区/新用户策略配置 UI，并记录 ADR-0004。详细背景见 [spec.md](../spec.md)。

## 改动范围

1. **契约同步**
   - 执行 `just sync-contract`，更新 `docs/api/openapi.json`、`frontend/app/types/api.gen.ts`、`cli/internal/api/client.gen.go`。
2. **Go CLI（`cli/`）**
   - `cli/internal/api/client.go`：更新 `X-Workspace-Id` 注释与方法签名，仅传 UUID（移除 `idOrSlug` 命名），新增 `SetDefaultWorkspace(ctx, id)`。
   - `cli/internal/cli/workspace.go`：
     - `workspace create` 移除 `--slug` 标志。
     - `workspace list` 移除 `SLUG` 列。
     - `workspace use <id-or-name>` 改为客户端侧拉取当前用户可见工作区列表解析名称：合法 UUID 直接匹配，否则按 `Name` 大小写不敏感匹配——唯一命中写入对应 UUID 到 profile `default_workspace`，同名多条列出候选 ID 与角色提示用户改用 ID。
     - 新增 `workspace set-default <id-or-name>`（复用客户端侧名称解析逻辑）。
   - `cli/internal/cli/root.go` 与 `cli/internal/i18n/locales/{en,zh-CN}.yaml`：更新 `--workspace` 文案为 UUID 或本地名称解析语义。
   - 更新 `cli/internal/cli/workspace_test.go` 并新增同名空间歧义提示测试；重编译本机可写路径下的 `atlas` 二进制。
3. **前端（`frontend/`）**
   - 移除所有 Slug 输入、生成建议与校验：`WorkspaceModal.vue`、`pages/settings/workspace/index.vue`、`pages/setup.vue`、`utils/workspaceValidation.ts`（及对应测试）、`types/atlas.ts`。
   - `composables/useAtlasApi.ts`：清理 `slug` / `idOrSlug` 参数命名，新增 `setDefaultWorkspace(id)`。
   - 工作区切换器与 `pages/settings/workspace/index.vue`：增加「设为我的默认工作区」操作与当前默认标识。
   - `pages/admin/index.vue`：增加「新用户工作区策略」配置（`SharedDefaultWorkspace` / `PersonalWorkspacePerUser` 及共享默认空间选择器）。
   - 更新前端 Vitest 测试覆盖无 Slug 表单、设置默认工作区与超管新用户策略保存。
4. **ADR 文档**
   - 新增 `docs/adr/0004-workspace-uuid-identity-and-user-default-onboarding.md`，说明多用户/多租户/多实例下为何放弃全局 Slug 与实例级 `IsDefault`，以及暂未改造 `Project.KeyPrefix` / `TaskItem.ShortKey` 的后续演进边界。
   - 在 `docs/adr/0003-workspace-and-project-dual-layer-acl.md` 补充演进交叉引用说明。

## 验收标准

- `just check`、`cd cli && go test -race ./... && go build ./...`、`cd frontend && bun run api:check && bun run test && bun run typecheck && bun run build` 全部通过。
- 前端与 CLI 代码中（不含自动生成文件过渡期外）无残留 `Workspace.Slug` / `--slug` 逻辑。
- `docs/adr/0004-workspace-uuid-identity-and-user-default-onboarding.md` 与 `docs/adr/0003-*.md` 链接正确、术语一致。
