# AI 协同归属（Co-Authored-By）与任务详情页重构

> 对应线上主任务：`ATLAS-35`（子任务：`ATLAS-36` 后端、`ATLAS-37` CLI 与授权页、`ATLAS-38` 前端详情页与评论区）

## 1. 背景与目标

1. **AI 协同归属（Git `Co-Authored-By` 模式）**：
   - CLI 登录沿用人类用户的真实会话与权限（零额外影子账号/ACL 负担），但需要清晰区分某条操作是「人类本人操作」还是「AI 代表用户协同执行」。
   - 在 `TaskActivity` 上记录 `CoAuthorName` / `CoAuthorType`（`Agent` 等），覆盖任务创建、编辑、状态流转、评论、子任务、依赖关联等全量动态。
   - CLI 遵循三层优先级自动/显式声明 Co-Author：`--co-author`（及 `--no-co-author` 覆盖） > 环境变量 `ATLAS_CO_AUTHOR` / 自动识别常见 Agent 环境 > CLI 登录授权页 & Profile 默认配置。
2. **任务详情页 Linear 风格重构与 Markdown 评论区**：
   - 标题改为自动换行无边框 `textarea`，解决长标题截断；
   - 窄屏（`< lg`）在标题与正文之间呈现高频属性胶囊行（状态 / 优先级 / 负责人 / 项目），宽屏（`>= lg`）归位右侧属性列；
   - 正文改为无边框文档式编辑（点击原地编辑，去掉厚重外框与常驻工具栏），正文下方仅保留极简动作行（`📎 附件` · `＋ 子任务` · `🔗 关联`）；
   - 将「子任务」与「依赖与关联」合并为正文下方、评论上方**唯一一个**紧凑可折叠区（空态零占位，非空态无边框单行列表）；
   - 动态与评论区升级为 Linear 风格扁平流：系统变更翻译为单行中文时间线，评论升级为无内部分割线的圆角 Markdown 卡片（支持代码块、列表、粗体、`#42`/`ATLAS-1` 跳转与受保护附件图片），提供 `全部 / 仅评论 / 仅动态` 过滤与底部一体式 Markdown 评论输入框（支持预览、粘贴/上传图片、`Cmd/Ctrl+Enter` 发送），并展示低饱和无边框 `⚡ Co-authored by <Name>` 徽章。

## 2. 技术契约

### 2.1 后端（.NET 10 / EF Core）
- `TaskActivity` 新增：
  - `CoAuthorType`（`string?`, `maxLength: 32`，如 `"Agent"`）
  - `CoAuthorName`（`string?`, `maxLength: 64`，如 `"Antigravity"`、`"Claude Code"`、`"AI"`）
- 公共请求解析器 `CoAuthorContextAccessor`（Scoped）：
  - 读取请求头 `X-Atlas-Co-Author`（名称）与可选 `X-Atlas-Co-Author-Type`（默认 `"Agent"`）；
  - 当请求显式传 `IsAgentSummary = true` 或当前主体 `Kind == Agent` 时，若未提供 `CoAuthorName` 则回退为 `"AI"` / 主体名；
  - 统一注入到 `TaskService`（建单、更新、状态/属性变更、挂载项目、周期变更、建立/移除关联）与 `TasksController.AddComment`。
- `CliAuthRequest` 支持可选 `CoAuthorName`（由浏览器授权页勾选「此终端由 AI 协同使用」提交并随交换结果返回给 CLI 写入 Profile）。
- DTO：`TaskActivityItemResponse` 与 `TaskCommentResponse` 新增 `CoAuthorType`、`CoAuthorName`（保持向后兼容，可空）。

### 2.2 Go CLI（`cli/`）
- Profile 新增可选字段 `co_author`；
- 全局 flag 新增 `--co-author`（显式指定或空值禁用由 `--no-co-author` 控制）；
- 优先级：
  1. `--no-co-author` → 强制不发送；`--co-author <name>` → 发送指定名称；
  2. `ATLAS_CO_AUTHOR` 环境变量；若未设则自动嗅探常见 Agent 运行时环境变量（`ANTIGRAVITY_AGENT` / `AGY_CONVERSATION_ID` / `CLAUDECODE` / `OPENCODE` / `CODEX_SANDBOX` 等，映射为可读名称）；
  3. 当前 Profile 绑定的 `co_author`（可在 `atlas auth login --co-author <name>` 或浏览器授权页勾选后自动保存）。
- 请求头发送 `X-Atlas-Co-Author` 与 `X-Atlas-Co-Author-Type: Agent`。

### 2.3 前端（`frontend/`）
- 抽取 `frontend/app/utils/markdown.ts` + `frontend/app/components/MarkdownContent.vue` 供正文只读渲染与评论卡片共用；
- 新增 `frontend/app/utils/activityFormat.ts` 将后端 `CREATED` / `STATE_CHANGED` / `UPDATED` / `LINK_ADDED` 等动作翻译为自然中文单行描述；
- 更新 `LiveMarkdownEditor.vue` 支持极简无边框文档式模式（`variant="document"`），去掉厚重外框与常驻顶栏；
- 重构 `TaskDetailView.vue` 并升级 `cli/authorize.vue` 授权页支持可选勾选 AI 协同会话与 Agent 名称。
