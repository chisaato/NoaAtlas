---
name: atlas-dogfooding
description: >-
  使用 `atlas` CLI 对 NoaAtlas 进行 dogfooding 开发协作。在以下场景激活：
  (1) 通过 `atlas` 查询或拉取 NoaAtlas 待办任务（默认项目 `ATLAS`）；
  (2) 将本地 `.scratch/<feature-slug>/` 的 Spec/Ticket 与线上 NoaAtlas 任务进行双写创建与关联；
  (3) 同步任务状态流转、阻塞变更与 `--agent-summary` 收口评论；
  (4) dogfooding 期间维护本机 `atlas` CLI 二进制与 OS keyring 隔离。
---

# NoaAtlas Dogfooding 工作流

使用本机已登录的 `atlas` CLI 管理需求与 Ticket，同时以本地 `.scratch/<feature-slug>/` 维护完整规格与切片详情。目录结构与标签词表以 [docs/agents/issue-tracker.md](../../../docs/agents/issue-tracker.md) 和 [docs/agents/triage-labels.md](../../../docs/agents/triage-labels.md) 为单一权威源。

## 步骤

### 1. 检查 CLI 与当前上下文

- 若仓库根目录存在 `AGENTS.local.md`（本地未跟踪文件），先阅读其中的本机 CLI、默认实例与环境说明；不将其中的私有信息复制到受跟踪文件或日志。

```bash
atlas auth status
atlas get projects -o table
```

- 上下文不明确时，补充运行 `atlas profile list` 与 `atlas workspace list`。
- 若 `atlas` 不在 `PATH`，按 [cli/README.md](../../../cli/README.md) 构建安装。
- 若未登录或会话过期，停止并提示用户执行 `atlas auth login`（无桌面环境或受控浏览器辅助登录使用 `ATLAS_HEADLESS=1 atlas auth login`）；不硬编码或猜测实例地址与凭据。
- **完成标准**：已确认当前激活的 profile、workspace 与目标项目前缀（默认 `ATLAS` / `NoaAtlas`，或用户指定项目）。

### 2. 拉取并筛选任务（防上下文膨胀）

始终带上 `--limit`、`--fields` 与 `-o table|json` 裁剪输出：

```bash
atlas get tasks -p ATLAS --ready --limit 20 --fields key,title,state,priority,assignee -o table
atlas query 'category != Closed' -p ATLAS --limit 20 --fields key,title,state,priority -o table
```

- 选定目标后，用 `atlas view <KEY>`（或 `atlas get tasks <KEY> -o json`）读取完整内容，并检查仓库内已有 `.scratch/<feature-slug>/` 目录。
- 自定义 JQL 前，先用 `atlas jql schema` 确认字段与函数，再用 `atlas jql validate '<expr>'` 预检语法。
- **完成标准**：已定位目标任务及其关联子任务/本地目录，明确当前状态与依赖。

### 3. 需求澄清与本地/线上双写

- 按 [docs/agents/issue-tracker.md](../../../docs/agents/issue-tracker.md) 组织 `.scratch/<feature-slug>/`（`README.md`、`spec.md`、`issues/<NN>-<slug>.md`），按 [docs/agents/triage-labels.md](../../../docs/agents/triage-labels.md) 使用 5 个标准标签。
- 若存在 `needs-info` 未决设计问题，先与用户确认后再编码。
- 双写分工：
  - **本地 `.scratch/<feature-slug>/`（权威详版）**：完整 Spec、已拍板决策、垂直切片 Ticket 与验收细节，并在 frontmatter 或元信息中记录线上 Key（如 `ATLAS-1` / `ATLAS-2`）。
  - **线上 `atlas`（简明索引版）**：创建精简父任务与子任务，仅包含目标、核心验收要点与对应本地 `.scratch/...` 相对路径，不把长篇 Spec 原文复制进线上描述。
- `atlas create` 已原生支持 `--parent`、`--blocks`、`--blocked-by`（也可事后用 `atlas patch <CHILD_KEY> parent=<PARENT_KEY>` 或 `atlas link` 补挂）：

```bash
atlas create "<子任务标题>" -p ATLAS --priority Medium \
  --parent <PARENT_KEY> --blocked-by <PREREQ_KEY> \
  --body "<简明目标、验收要点与 .scratch/... 路径>"
```

- 查看项目或父任务下的完整依赖 DAG，可使用 `atlas graph -p ATLAS` 或 `atlas graph --root <PARENT_KEY>`（支持 `-o table|json|yaml|dot`）。
- 方向化 JQL 查询依赖时使用 `linkedIssues("<KEY>", "blocked_by")`（前置阻塞项）或 `linkedIssues("<KEY>", "blocks")`（被阻塞的下游项）。
- 执行涉及新特性的命令前，可用 `atlas compat` 检查当前服务端版本与能力矩阵。

- **完成标准**：本地详版与线上简明版均已就绪，线上子任务已关联到父任务，双方 Key 与路径互相可查。

### 4. 实施推进与状态同步

- **开始实施**：将父任务与当前子任务移至活跃状态（`atlas mv <KEY> Active`，或先用 `atlas get workflows` 查具体状态名），同时将本地对应 Ticket 标为 `in_progress`。
- **范围变更或阻塞**：先更新 `.scratch/<feature-slug>/`，再通过 `atlas comment <KEY> --agent-summary "..."` 同步摘要。
- **切片/特性收口**（按顺序执行）：
  1. 执行仓库校验：`just check`（若改动后端 API 或 OpenAPI，先执行 `just sync-contract`）。
  2. 将 `.scratch/<feature-slug>/README.md` 与 `issues/*.md` 更新为 `done`，补齐验证结果。
  3. 用 `atlas mv <KEY> Closed`（或具体结束状态名）关闭全部子任务与父任务。
  4. 在父任务补充简明收口评论：`atlas comment <PARENT_KEY> --agent-summary "..."`（涵盖主要改动、验证结果与本地 `.scratch/...` 路径）。
  5. 核对最终任务树状态：

```bash
atlas query 'parent = "<PARENT_KEY>" OR key = "<PARENT_KEY>"' -p ATLAS --limit 20 --fields key,title,state,priority -o table
```

- **完成标准**：本地文档、线上任务树状态、收口评论与仓库验证结果完全一致。

### 4.5 分级关票与上下文溢出想法即时落盘

- **分级关票**：
  - **确定性可机验任务**（CLI、后端 API、单测/集成测试、AI 自拆执行子票）：验证（及按需部署冒烟）通过后由 AI 直接关闭并附 `--agent-summary`。
  - **主观体验 / UI / 移动端 / 开放式人类 User Story**：交付后保留活跃态并在 `--agent-summary` 附上人类验收清单；人类确认后再关闭，若仅完成 60–70% 则继续在本票打磨，避免过早关票导致反复开废话新单。
- **溢出想法即时落盘**：对话中每当用户提到「日后再做」「以后补文档」「先记下来」等延后灵感或跨会话事项，主动写入对应 Ticket 评论或新建轻量关联票（`atlas link ... --type relates_to`），不让想法留在聊天上下文里随会话丢失。

### 5. Markdown 排版与换行规范

通过 `atlas create --body`、`atlas comment`、`atlas patch` 写入正文或评论时，**严禁把多段总结或多条验收要点用分号/空格粘成一整行**（否则在前端 Markdown 卡片中会糊成一段）：

- 段落之间保留一个空行（`\n\n`），列表项逐行以 `- ` 开头，代码块使用三反引号围栏（```` ``` ````）。
- 在 bash 中优先使用 heredoc 或 `$'...\n\n...'` 传入**真实换行符**，不要传入字面量 `\n`：

```bash
atlas comment <KEY> --agent-summary "$(cat <<'EOF'
已完成本阶段改动并通过全仓验证。

验收结果：
- 后端：`dotnet test` 全绿
- 前端：`vitest` / `typecheck` / `build` 全绿
EOF
)"
```

### 6. CLI 升级窗口、Keyring 隔离与鲁棒性原则

- **Keyring 隔离**：日常 dogfooding 直接复用 OS keyring 中的活跃会话；自动化测试与 E2E 进程通过 `ATLAS_KEYRING_SERVICE` 注入独立 service name 隔离凭据（无桌面 keyring 环境配合 `ATLAS_NO_KEYRING=1` 降级），避免污染宿主机真实 `default` profile。
- **Breaking API 升级窗口**：涉及破坏性契约变更时，先用旧版 `atlas` 完成当前可同步的状态流转，待新版后端部署上线后再编译替换本机 `atlas` 二进制（`cd cli && go test -race ./... && go build ./...`）。
- **两条硬原则**：
  - **不阻塞**：升级窗口或断网导致 `atlas` 暂时不可用时，直接先写入本地 `.scratch/<feature-slug>/` 继续推进，不原地等待。
  - **不丢失**：在本地 `README.md` 或对应 Ticket 标注待补写项，待兼容恢复后第一时间补齐线上状态与收口评论并核对双端一致。

## 常用命令速查与避坑

- 资源列表使用 `kubectl` 风格子命令：`atlas get projects`、`atlas get tasks`、`atlas get workflows`（不是 `atlas project list`）。
- `atlas patch <KEY>` 支持 `key=value` 形式（或 `-f <file>`），可用字段：`title`、`state`、`category`、`priority`、`assignee`、`cycle`、`parent`、`emoji`、`body`。
- 跟踪在仓库中的文档与 skill 中只写通用命令与相对路径，不写入私有实例域名、凭据或个人家目录路径。
