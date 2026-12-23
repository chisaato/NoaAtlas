# 06: Markdown 导出与 Kitty 协议终端图片渲染

**What to build:** 支持将单个任务、项目或 Saved View 导出为与 `atlas edit` 共享同一 schema 的 Markdown 文件，并在支持 Kitty Graphics Protocol 的终端中内联渲染 Markdown 图片链接与用户头像，在其他终端优雅降级。

**Blocked by:** 04: kubectl 风格查询与三层渐进任务编辑

**Status:** done

- [x] `-o md` 与 `atlas export <KEY|project|view> --to <file|dir>` 均可用，批量导出生成带稳定文件名与完整正文/评论的 `.md` 文件。
- [x] 导出 Markdown 的 YAML frontmatter 与 `atlas edit` 共用同一份 schema 定义，保证字段命名与类型双向一致可往返解析。
- [x] 实现终端图片渲染能力探测（识别 Kitty、Ghostty、WezTerm 等兼容终端），基于任务描述/评论中的 Markdown 外链图片与用户 `AvatarUrl` 输出 Kitty Graphics Protocol 内联图像。
- [x] 不支持 Kitty 协议的终端、非 TTY 管道输出或显式传入 `--no-images` 时，自动降级为 `[Image: alt](url)` 可读占位符且不输出任何残留控制转义序列。
- [x] Go 测试验证单条/批量 Markdown 导出内容与 frontmatter 往返一致性、能力探测开关、降级占位符与无控制序列泄漏。

> **验证结果**：合入 `feat/openapi-go-cli` 后 `cli` 下 `go test -race ./... && go build ./...` 全部通过（`internal/media` 与 `export_test.go` 均通过）。
