---
status: done
labels: [enhancement, ready-for-agent]
atlas_key: ATLAS-77
blocked_by: [02]
---

# 03: CLI Project 管理、并发安全目录绑定与缓存 IoC `atlas context`

**What to build:**
1. 新增 `atlas project`（alias `projects`/`proj`）全套子命令：`list`、`view`、`create`、`update`（含 `--instructions` / `--clear-instructions`）、`set-workflow`、`set-labelset`、`acl list|set|remove`、`use`。
2. 实现并发安全本机目录绑定 `~/.config/atlas/bindings.json` 与 `atlas bind set|rm|list`：使用 `flock` + 临时文件 `fsync` + 原子 `rename` + `.bak` 自动备份 + Schema 校验 + Fail-Loud 报错；**无 `optInOnly` 门控**；支持跨目录多对一、最长路径前缀继承合并、主项目+标签与无前缀子项目混搭、`{repo}` 动态模板。
3. 统一配置解析链（`flag` > `ATLAS_PROJECT` > `bindings.json` > 安全白名单 `.atlas.local.yaml`/`.atlas.yaml` > `profile.default_project`），补齐 `create` 支持 `projectId` 与自动注入 `default_labels`，查询命令统一消费默认项目并提供 `--all-projects` 逃逸。
4. 实现 `atlas context`（含按 profile 隔离的本地 TTL 缓存、`--refresh`/`--no-cache`、写操作自动失效），输出「绑定落点 + 自动标签 + `.scratch/` 路径格式 + 平台继承 `effectiveAgentInstructions` + 本机私有 `~/.config/atlas/local-instructions.md`」；并在 AI 自动环境（`CoAuthor`）下的非 JSON 交互命令 `stderr` 输出轻量发现提示。

**Blocked by:** 02

- [x] `cli/internal/api/projects.go` 与 `cli/internal/cli/project.go` 实现 `atlas project` 全套子命令与测试
- [x] `cli/internal/config/` 实现 `bindings.json` 并发安全锁写、原子替换、`.bak` 备份、Fail-Loud 校验、`ATLAS_PROJECT` 与统一解析链，补齐并发竞态单测（`go test -race`）
- [x] `atlas context` 实现本地 TTL 缓存、平台指令与 `~/.config/atlas/local-instructions.md` 合并输出及 AI `stderr` 轻量提示
- [x] `atlas create` 支持无前缀子项目（`projectId`）与自动注入 `default_labels`，查询命令支持默认项目与 `--all-projects`
- [x] `just test-cli` 全绿，并重建安装 `~/.local/bin/atlas`
