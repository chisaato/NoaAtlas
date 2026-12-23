# 07: Bubbletea 全交互 TUI 与常驻快捷键 Cheat Sheet

**What to build:** 让用户直接运行 `atlas` 或 `atlas tui` 进入全屏交互终端工作台，流畅浏览项目/Saved View/任务详情/评论、筛选与编辑字段，并通过底部常驻高频快捷键栏与 `?` / `F1` Cheat Sheet 浮层做到零记忆负担。

**Blocked by:** 04: kubectl 风格查询与三层渐进任务编辑, 06: Markdown 导出与 Kitty 协议终端图片渲染

**Status:** done

- [x] 无子命令运行 `atlas`（TTY 下）或执行 `atlas tui` 启动 Bubbletea 全屏 TUI，展示项目/Saved View 侧栏导航、任务列表与右侧 Markdown 详情及评论预览（复用 Ticket 06 的 Kitty 探测与降级渲染）。
- [x] 支持 `/` 实时模糊过滤、JQL 查询输入栏、键盘导航与刷新。
- [x] 支持在 TUI 内按单键唤起字段选择器修改状态、优先级、指派人与周期，按 `e` 挂起 TUI 唤起 `$EDITOR` 编辑当前任务并在退出后自动刷新详情与列表，按 `c` 快速发表评论。
- [x] 底部状态栏必须始终展示当前焦点区域最常用的高频快捷键提示（随视图/焦点上下文动态切换），不隐藏在帮助子命令中。
- [x] 固定绑定 `?` 与 `F1` 一键弹出/关闭完整 **Cheat Sheet** 浮层，按分组列出全部快捷键与说明（含 `Esc`/`q` 返回提示）。
- [x] Go 组件测试驱动 Bubbletea Model 验证焦点切换、底部快捷键栏联动更新、`?`/`F1` 开关 Cheat Sheet、筛选输入与编辑触发状态转移。

> **验证结果**：`cli` 下 `go test -race ./... && go build ./...` 全部通过（注：TUI 中为避免与 `c` 周期选择器冲突，发表评论绑定为 `m` 并在底部快捷键栏与 Cheat Sheet 清晰标注）。
