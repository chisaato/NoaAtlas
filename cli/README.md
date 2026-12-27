# NoaAtlas CLI (`atlas`)

`atlas` 是 NoaAtlas 的原生 Go 命令行工具，基于仓库单一 **API Contract**（`docs/api/openapi.json`）生成强类型客户端，提供 `kubectl` 风格命令、轻量浏览器 PKCE 登录、三层字段编辑、动态 Tab 补全、Markdown 导出、Kitty 终端内联图片渲染与 Bubbletea 全交互 TUI。

## 1. 本地构建与多平台发布

### 本地构建

```bash
cd cli
go test -race ./...
go build -o atlas ./cmd/atlas
```

可通过 `-ldflags` 注入版本元数据（`atlas version` 会原样输出）：

```bash
go build -ldflags "-s -w \
  -X noa-atlas/cli/internal/cli.Version=v0.1.0 \
  -X noa-atlas/cli/internal/cli.Commit=$(git rev-parse --short HEAD) \
  -X noa-atlas/cli/internal/cli.Date=$(date -u +%Y-%m-%dT%H:%M:%SZ)" \
  -o atlas ./cmd/atlas
```

### 跨平台静态发布构建

仓库提供可复现的静态编译脚本（`CGO_ENABLED=0`，产出 `linux/amd64`、`linux/arm64`、`darwin/amd64`、`darwin/arm64`、`windows/amd64`、`windows/arm64` 六个目标二进制及 `SHA256SUMS`）：

```bash
./cli/scripts/release.sh ./dist
cd ./dist && sha256sum -c SHA256SUMS
```

支持通过环境变量覆盖版本信息：

```bash
VERSION=v0.1.0 COMMIT=$(git rev-parse --short HEAD) DATE=$(date -u +%Y-%m-%dT%H:%M:%SZ) \
  ./cli/scripts/release.sh /tmp/atlas-dist
```

同时提供 [`.goreleaser.yaml`](./.goreleaser.yaml) 供发布流水线直接打包归档与生成校验和。

## 2. 认证与多 Profile 配置

### 浏览器 PKCE 登录（推荐）

支持实例配置的全部登录方式（本地密码或上游 OIDC）：

```bash
atlas auth login --api-url https://api.example.com --frontend-url https://app.example.com
```

登录流采用 PKCE `S256` 与 60 秒单次消费的交换码兑换标准双 Token 会话；CLI 会话可在 Web 端会话列表中查看与吊销。多进程并发刷新 Access Token 时自动通过本地文件锁互斥。

### Headless / 自动化环境登录（`ATLAS_HEADLESS=1` / `--headless`）

在非交互终端、CI、Linux 无图形桌面环境，或通过 `ATLAS_HEADLESS=1` / `--headless` 显式启用时，`atlas auth login` 不会调用系统浏览器，而是直接输出单独一行的授权地址并继续监听本地 `127.0.0.1` 回调。由外部受控浏览器或用户打开该 URL 完成登录与授权后，CLI 会自动完成令牌兑换：

```bash
ATLAS_HEADLESS=1 atlas auth login --api-url https://api.example.com --frontend-url https://app.example.com
# 或
atlas auth login --headless --api-url https://api.example.com --frontend-url https://app.example.com
```

也支持通过 `ATLAS_FRONTEND_URL` 环境变量覆盖前端地址（与 `ATLAS_API_URL` 对称）。

### 无头 SSH / 远程环境登录（`--no-browser`）

```bash
atlas auth login --no-browser --api-url https://api.example.com --frontend-url https://app.example.com
```

终端会打印授权地址，在任意浏览器打开并确认后，将页面显示的一次性授权码粘贴回终端即可完成登录。

### PAT 与环境变量（CI / Agent）

```bash
# 保存到当前 profile
atlas auth login --api-url https://api.example.com --token <PAT>

# 或通过环境变量临时覆盖（优先级高于本地配置）
export ATLAS_API_URL=https://api.example.com
export ATLAS_TOKEN=<PAT>
export ATLAS_PROFILE=work
atlas auth status
```

- 配置文件与凭据遵循 XDG 规范（`$XDG_CONFIG_HOME/atlas/`）。
- 凭据优先存储于系统钥匙串（默认 service 名称为 `noa-atlas-cli`，可通过 `ATLAS_KEYRING_SERVICE` 覆写以隔离测试凭据）；在无桌面 keyring 的 Linux 容器/服务器中自动降级为权限 `0600` 的本地文件。
- 设置 `ATLAS_NO_KEYRING=1`（或 `true|yes|on`）可显式禁用系统钥匙串，强制使用 `0600` 本地凭据文件（适合自动化测试与隔离沙盒）。
- 使用 `atlas profile` 管理多个实例或工作区的隔离配置（API 地址、凭据、默认项目与补全缓存相互隔离）。

## 3. 常用命令与三层编辑

### `kubectl` 风格查询

支持资源短别名：`tasks|t`、`projects|p`、`cycles|c`、`views|v`、`workflows|wf`，以及统一输出格式 `-o table|wide|json|yaml|md`：

```bash
atlas get projects
atlas get p -o json
atlas get tasks --project PROJ --ready
atlas get t -o md
atlas describe task PROJ-12
atlas view PROJ-12
```

### AI 友好 JQL 高级查询与防上下文爆炸

面向 AI Agent 与自动化脚本，提供离线 Schema 自发现、语法预检、快捷 JQL 查询以及结果裁剪参数：

```bash
# 1. 纯本地离线查看与后端 JQL 引擎 100% 对齐的字段、运算符、AI 扩展函数与示例（无需登录）
atlas jql schema
atlas jql schema -o json

# 2. 预检 JQL 语法（语法错误时输出 line/column 并返回非零退出码，便于 Agent 自动修正）
atlas jql validate 'isReady() AND inSubtree("CORE") AND priority >= High'
atlas jql validate 'priority = High' -o json

# 3. 快捷 JQL 查询，并结合 --limit 与 --fields 白名单字段投影防止上下文爆炸
atlas query 'isReady() AND priority >= High' -p PROJ --limit 20 --fields key,title,state,priority,assignee -o json
atlas get tasks --jql 'assignee = currentUser() AND category != Closed' --limit 10 --fields key,title,state -o table
```

### 三层渐进字段编辑

1. **短动词（高频操作）**：
   ```bash
   atlas create "修复登录态刷新竞争" -p PROJ --priority High --body "补充复现步骤"
   atlas mv PROJ-12 "In Progress"
   atlas assign PROJ-12 @alice
   atlas comment PROJ-12 "已复现并定位原因"
   echo "来自管道的评论" | atlas comment PROJ-12
   ```
2. **轻量脚本 / Agent 补丁（无 `--set-*` 长参数）**：
   ```bash
   atlas patch PROJ-12 priority=Urgent title="新标题"
   atlas patch PROJ-12 --from-file task.md
   ```
3. **`$EDITOR` 全文档 diff 与 `-i` 交互选择器**：
   ```bash
   atlas edit PROJ-12      # 在 $EDITOR 打开 YAML frontmatter + Markdown，仅 PATCH 变更字段；校验失败保留草稿
   atlas edit PROJ-12 -i   # 交互式搜索选择器
   ```

## 4. 交互式 TUI (`atlas tui`)

在交互式终端中直接运行 `atlas` 或 `atlas tui` 即可进入全屏 Bubbletea TUI（非 TTY 下运行裸 `atlas` 会安全输出帮助文本）：

- 左侧项目 / Saved View 导航（`[` 折叠/展开），中间任务列表，右侧 Markdown 详情与评论预览。
- `/` 实时模糊过滤，`J` / `:` 打开 JQL 查询栏，`r` 刷新。
- `s` / `p` / `a` / `c` 打开内联选择器快速修改状态、优先级、指派人、周期，`m` 发表评论，`e` 唤起 `$EDITOR`。
- **底部状态栏**常驻当前焦点与模式对应的常用快捷键提示；按 `?` 或 `F1` 可随时打开/关闭完整 **Cheat Sheet** 浮层。

## 5. Shell 自动补全与 `fzf` / `fzf-tab`

```bash
# Zsh
source <(atlas completion zsh)

# Bash
source <(atlas completion bash)

# Fish
atlas completion fish | source

# PowerShell
atlas completion powershell | Out-String | Invoke-Expression
```

动态补全支持 Task Key（含标题摘要）、Project Key、Saved View、Cycle、Workflow State 与 Assignee：

- 按 **CLI Profile** 隔离的本地短命缓存（默认 TTL 30s），写命令成功后自动失效对应缓存。
- 支持前缀过滤与 `800ms` 硬超时，离线或接口慢时静默降级不卡死终端。
- 候选输出格式与数量上限面向 `fzf` / `fzf-tab` 流式过滤友好。

## 6. Markdown 导出与 Kitty 终端图片渲染

```bash
atlas export PROJ-12 --to ./PROJ-12.md
atlas export --project PROJ --to ./export-dir
atlas export --view "My Queue" --to ./view-export
```

`atlas export`、`-o md` 与 `atlas edit` 共享同一套 YAML frontmatter + Markdown 定义，导出文件可直接用于归档、协作或再编辑。

在支持 Kitty Graphics Protocol 的终端（如 Kitty、Ghostty、WezTerm）中，任务描述与评论中的图片支持内联渲染；非 Kitty 终端、管道非 TTY 或传入 `--no-images` 时自动安全降级为 `[Image: alt](url)`，不会向输出流写入控制转义序列。

## 7. OpenAPI 契约与客户端重生成

在仓库根目录执行：

```bash
# 1. 无数据库离线导出后端 OpenAPI 3.0 快照
dotnet run --project src/Noa.Atlas.Web -- --export-openapi docs/api/openapi.json

# 2. 使用 cli/go.mod 锁定的 oapi-codegen 版本重新生成 Go 客户端
cd cli && go generate ./internal/api
```
