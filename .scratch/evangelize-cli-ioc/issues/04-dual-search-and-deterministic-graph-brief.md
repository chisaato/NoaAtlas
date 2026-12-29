---
status: done
labels: [enhancement, ready-for-agent]
atlas_key: ATLAS-78
blocked_by: [03]
---

# 04: 搜索双模式（多词关键词 + JQL）与确定性星图算子简报

**What to build:**
1. 后端 `TaskQueryService` 的 `SearchTerm`（`q`）升级为按空白分词的多词 AND 检索（覆盖 `title` / `shortKey` / `descriptionMd` / `comments`），并视需要补 `pg_trgm` 迁移索引；CLI 新增 `atlas search <keywords...>`（支持 `-p`/`--ready`/`--category`/`--label`/`--limit`/`--fields`/`-o`），并与 `atlas query '<jql>' -q "..."` 双模式共存。
2. 为 `atlas graph` 新增纯算法确定性输出格式 `-o brief` 与定向诊断参数 `--why <KEY>`（根因未完成阻塞叶子与阻塞链）、`--blast <KEY>`（下游波及半径），自动计算并输出 Execution Waves（拓扑并行波次）、Critical Path（最长未完成阻塞链）与 High-Leverage Bottlenecks（传递解锁杠杆 Top N）。

**Blocked by:** 03

- [x] 后端 `q` 升级为多词 AND + 评论内容检索，并补齐后端集成测试
- [x] CLI 新增 `atlas search` 命令与测试，并支持 `atlas query` 叠加 `-q`
- [x] CLI `atlas graph` 新增 `-o brief`、`--why`、`--blast` 与纯算法图分析单测（含多分支、汇合、跨层级阻塞等用例）
- [x] `just check` 全绿，重建安装 `~/.local/bin/atlas`
