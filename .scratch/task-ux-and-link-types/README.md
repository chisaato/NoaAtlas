# task-ux-and-link-types 特性进度

- **状态标签**：`done`（原始分诊标签 `ready-for-agent`，`ATLAS-4` / `ATLAS-5` / `ATLAS-6` / `ATLAS-7` 已全部完成）
- **关联线上任务**：`ATLAS-4`、`ATLAS-5`、`ATLAS-6`、`ATLAS-7`
- **完整规格**：[spec.md](./spec.md)
- **关联 ADR**：[0002-openapi-contract-and-go-cli.md](../../docs/adr/0002-openapi-contract-and-go-cli.md)、[0003-workspace-and-project-dual-layer-acl.md](../../docs/adr/0003-workspace-and-project-dual-layer-acl.md)
- **相关术语**：[GLOSSARY.md](../../GLOSSARY.md)

## 已拍板决策汇总

1. **`ATLAS-7`（可扩展任务关联）**：采用 Jira 风格可扩展 **Task Link Type**（4 类语义 `Blocking` / `Directed` / `Symmetric` / `Duplicate` + 正反双向视角标签），内置 4 套后端预设模板（`standard-cn`、`software-eng`、`product-minimal`、`english-jira`），支持在 **Instance Admin Console** 一键应用模板与自定义增删改查。
2. **`ATLAS-4`（仿 Linear 大画布编辑器）**：按视口宽度分流——PC 端（`>= 768px`）使用宽弹窗并支持保留草稿展开到独立全屏页面；移动端（`< 768px`）直接跳转独立新建任务页。
3. **`ATLAS-6`（快速添加与连续添加）**：大画布编辑器与快速录入栏默认创建完成后跳转至新任务详情页；开启「继续添加」开关后停留在当前界面，清空标题/正文/表情、保留项目/优先级/Cycle 并自动重新聚焦，同时通过 Toast 提供直达入口。
4. **`ATLAS-5`（任务详情顶栏与危险操作收口）**：任务详情页右上角仅保留保存态提示与「···」更多操作菜单；删除收敛到菜单内并经二次确认弹窗（默认聚焦「取消」）；复制链接轻量置于左侧任务编号旁；右侧属性面板承担状态主切换与短 ID 复制。

## 垂直切片任务与依赖

| 序号 | Ticket | 线上 Key | Blocked by | 状态 |
| :--- | :--- | :--- | :--- | :--- |
| 01 | [可扩展任务关联类型、双向语义与预设模板](./issues/01-extensible-bidirectional-task-links.md) | `ATLAS-7` | None | `done` |
| 02 | [仿 Linear 大画布任务编辑器与视口分流](./issues/02-linear-style-task-composer-and-viewport-routing.md) | `ATLAS-4` | None | `done` |
| 03 | [快速添加任务默认跳转与连续添加模式](./issues/03-quick-capture-redirect-and-continuous-add.md) | `ATLAS-6` | 02 | `done` |
| 04 | [任务详情页顶部操作区重构与危险操作收口](./issues/04-task-detail-header-and-destructive-action-redesign.md) | `ATLAS-5` | 01 | `done` |

```text
01 (ATLAS-7) ──► 04 (ATLAS-5)
02 (ATLAS-4) ──► 03 (ATLAS-6)
```

## 验证汇总

- **契约同步**：`just sync-contract` 成功导出 OpenAPI 3.0 快照并重新生成 Go / TypeScript 客户端，共享枚举 schema 保持确定性（不含随机默认属性）。
- **后端测试**：`dotnet test Noa.Atlas.slnx` → **46/46 通过，0 失败**（含新增 `TaskLinkTypesAndBidirectionalTests`、`OpenApiContractTests` 与 `CliBinaryEndToEndTests`）。
- **Go CLI 测试与重编**：`cd cli && go test -race ./... && go build ./...` 全包通过；本地 `atlas` CLI 已重编并验证包含 `link`、`unlink` 与 `get link-types`。
- **前端校验与构建**：`bun run api:check` 零漂移；Vitest **5 文件 25/25 通过**（含视口分流、连续建单复位、关联方向化工具与最小字号护栏）；`nuxt typecheck` 通过；`bun run build` 成功。
- **线上状态**：`ATLAS-4`、`ATLAS-5`、`ATLAS-6`、`ATLAS-7` 均已写入 `--agent-summary` 并流转至 `已结束`。
