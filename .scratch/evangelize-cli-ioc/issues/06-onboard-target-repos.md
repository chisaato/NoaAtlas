---
status: done
labels: [enhancement, ready-for-agent]
atlas_key: ATLAS-80
blocked_by: [03, 05]
---

# 06: 首批重点仓库建档与本机绑定上线

**What to build:**
使用新实现的 `atlas project create` 与 `atlas bind`，完成用户点名的首批重点仓库在线上建档与本机绑定：
- 开源重点：`KeiTerm`（`KEITERM`）、`misaka.os_base`（`OSBASE`）——**保持仓库 git 零改动**，纯靠本机 `bindings.json` 生效。
- 私有重点：`orange`（`ORANGE`，含 `orange-streaming/*` 关联目录）、`Paymenter`（`PAY`，含 `pter-panel-vatzj`）、`aftertide-userscript`（`AFTERTIDE`）。
- BlueArchive 集群：主项目 `BA`（`ba-translate`、`ba-frida`、`Atrahasis-Rewrite` 共用主项目 + `repo:{repo}` 标签，并设置平台级 `agent_instructions`）+ 无前缀子项目 `ba-auto-sign`（挂在 `BA` 下，配置专属子项目 `agent_instructions`）。
- 为缺少基础 Matt Pocock 目录骨架的 `ba-frida` 与 `Atrahasis-Rewrite` 补齐精简 `docs/agents/`（私有仓）。

**Blocked by:** 03, 05

- [x] 使用 `atlas project create` 创建所需项目与 `BA / ba-auto-sign` 子项目，并写入项目级 `agent_instructions`
- [x] 使用 `atlas bind set` 写入本机 `~/.config/atlas/bindings.json`，验证在各目录执行 `atlas context` 返回预期结果
- [x] 验证 `KeiTerm` 与 `misaka.os_base` 的 `git status` 完全干净（零污染）
- [x] 为 `ba-frida` 与 `Atrahasis-Rewrite` 补齐基础 Matt Pocock 文档骨架
