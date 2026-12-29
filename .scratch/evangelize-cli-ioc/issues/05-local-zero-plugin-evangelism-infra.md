---
status: done
labels: [enhancement, ready-for-agent]
atlas_key: ATLAS-79
blocked_by: []
---

# 05: 本机零插件传福音基建（全局 Skill、私有 Dogfooding 指令与 Matt Pocock 钩子）

**What to build:**
严格遵循“NoaAtlas 仅负责 Issue Tracker 侧注入、主流程仍为 `Matt -> issue tracker -> 本地 + Noa -> AI 调 CLI`”边界，在本机用户目录落地零插件基础设施：
1. 新建全局 `~/.agents/skills/atlas-tracker/SKILL.md`（精简双写协议、命令速查、降级原则，不含私有域名与凭据）。
2. 新建本机私有 `~/.config/atlas/local-instructions.md`（个人 Dogfooding 摩擦捕获规则，两档防刷屏阈值，永不入任何仓库）。
3. 为 `~/.agents/skills/{to-spec,to-tickets,implement-spec,triage,wayfinder}/SKILL.md` 添加 2 行 `atlas context` 探测钩子，并提供幂等补丁脚本 `~/.config/atlas/patch-matt-skills.sh` 便于上游更新后一键重打。
4. 升级 `~/.agents/skills/setup-matt-pocock-skills/` 增加 `issue-tracker-noaatlas.md` 模板与可选推荐项。

**Blocked by:** None (can start immediately)

- [x] 创建 `~/.agents/skills/atlas-tracker/SKILL.md`
- [x] 创建 `~/.config/atlas/local-instructions.md`
- [x] 创建并执行 `~/.config/atlas/patch-matt-skills.sh` 为 5 个 Matt Pocock Skill 幂等注入 2 行 `atlas context` 探测指令
- [x] 更新 `~/.agents/skills/setup-matt-pocock-skills/SKILL.md` 并新增 `issue-tracker-noaatlas.md`
