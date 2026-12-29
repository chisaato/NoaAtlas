# 02 — CLI：统一 `--label` 语法与 `patch project=`

- 状态：已完成
- 对应需求：ATLAS-85、侧栏项目星标

## 目标
- 新增 `cli/internal/cli/label_filter.go`，统一 `,`/重复 flag 为 OR、`+` 为 AND，拒绝空分段。
- `atlas get tasks` 与 `atlas search` 共用该解析器（`StringArrayVar`），并允许与 JQL 叠加。
- `atlas get projects` 支持 `--starred`。
- `atlas patch <KEY> project=<TARGET>` 与 `atlas edit` 支持跨项目迁移，先解析目标项目再解析目标工作流状态与 `addLabels`。

## 验收记录
- 已新增 `label_filter_test.go`、`patch_project_test.go` 并更新 `search_test.go`，`go test ./internal/cli/... ./internal/taskdoc/...` 全通过。
- 已重建 `/home/gzzchh/.local/bin/atlas`，核对 `atlas get tasks --help` 与 `atlas search --help` 均显示 `--label` 的 `,` = OR、`+` = AND 语义说明。
