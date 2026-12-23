# 04: kubectl 风格查询与三层渐进任务编辑

**What to build:** 提供完整、`kubectl` 风格简洁可读的资源查询命令与杜绝 `--set-*` 超长参数的三层渐进任务编辑体验，让日常终端操作与脚本/Agent 调用都简洁顺手。

**Blocked by:** 02: 核心业务面强类型 DTO 与 API 契约补全, 03: 轻量浏览器 PKCE 登录、PAT 备选与多 Profile 凭据存储

**Status:** done

- [x] 实现完整 `kubectl` 风格读命令与资源短别名：`atlas get tasks|t`（支持项目、JQL、状态类别、`--ready`、周期、关键字筛选）、`projects|p`、`cycles|c`、`views|v`、`workflows|wf`，以及单条详情 `describe` / `view`；统一支持 `-o table|wide|json|yaml`。
- [x] 实现第 1 层编辑：`atlas edit <KEY>` 将任务渲染为「YAML frontmatter（title、state、priority、assignee、cycle、parent 等）+ Markdown 正文」并在 `$EDITOR` 打开；保存退出后按结构化 diff 仅 PATCH 变更字段；无变更不发写请求；服务端校验失败或 YAML 解析失败时保留本地草稿并提示路径以便继续修改。
- [x] 实现第 2 层编辑：`atlas edit <KEY> -i` 提供模糊搜索交互选择器，快捷修改状态、优先级、指派人、周期等字段。
- [x] 实现第 3 层编辑与短动词：`atlas create`（支持交互引导或模板）、`atlas mv <KEY> <state>`、`atlas assign <KEY> <user>`、`atlas comment <KEY>`（支持参数、stdin 管道或 `$EDITOR`），以及面向脚本/Agent 的 `atlas patch <KEY> field=value ...` 和 `--from-file`；全命令树不包含 `--set-title` / `--set-state` 等超长字段修改 flag。
- [x] 通过 Go 测试（`httptest` 契约替身 + 假 `$EDITOR`）覆盖所有读命令输出格式、diff PATCH（含空变更零请求与失败保留草稿）、短动词与 `patch` 行为。

> **验证结果**：`cli` 下 `go test -race ./... && go build ./...` 全部通过；抽出 `cli/internal/taskdoc` 共享 frontmatter schema 与 `cli.SetWriteHook` 写操作缓存失效钩子。
