# 08: CLI 跨平台打包与端到端烟雾验证

**What to build:** 提供可复现的多平台静态二进制构建与发布配置，并通过真实后端 + 编译后的 `atlas` 二进制端到端烟雾测试，完成本轮 OpenAPI 3.0 + Go CLI 特性的完整收敛验收。

**Blocked by:** 05: 服务端动态 Tab 补全与 fzf 流式协作, 07: Bubbletea 全交互 TUI 与常驻快捷键 Cheat Sheet

**Status:** done

- [x] 配置可复现的发布构建流程（支持版本/提交号注入），可交叉编译 Linux / macOS / Windows（amd64 & arm64）静态二进制并产出校验和。
- [x] 在真实测试后端（PostgreSQL 18）上针对编译后的 `atlas` 二进制运行端到端烟雾测试，覆盖：认证（PAT 与 PKCE 回调）、`get` / `describe` / `-o` 格式、`edit` / `mv` / `assign` / `comment` / `patch`、`export` Markdown、`completion` 动态补全及非 TTY 安全降级。
- [x] 编写简洁的 CLI 使用与发布说明（涵盖安装、浏览器登录与无头 PAT 配置、Shell 补全与 `fzf` 集成提示）。
- [x] 确认全部后端测试、**API Contract** 防漂移测试、Go 单元/组件测试与构建全部通过；任务收尾时提醒用户推进挂起的 **Ticket 09、Ticket 10 与 Ticket 11**。

> **验证结果**：`dotnet test Noa.Atlas.slnx` 16/16 通过（含真实 Kestrel + PG18 端到端烟雾测试）；`cli` 下 `go test -race ./... && go build ./...` 全部通过；6 平台静态交叉编译（9.2M–11M）及 `SHA256SUMS` 校验通过。
