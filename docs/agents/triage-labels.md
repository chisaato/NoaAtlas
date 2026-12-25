# Triage 标签词表

本仓库统一使用以下 **5 个状态标签** 与 **2 个分类标签**（与 Matt Pocock skills 的 canonical roles 对应）：

## 状态标签（互斥，每个 Ticket 至少保留其一）

| Canonical Role | 本仓库标签 | 含义 |
| :--- | :--- | :--- |
| `needs-triage` | `needs-triage` | 新记录，尚未评估范围、优先级或归属 |
| `needs-info` | `needs-info` | 存在未决问题或缺失关键约束，需补充信息后再拆分或开工 |
| `ready-for-agent` | `ready-for-agent` | 规格与验收标准已明确，可交由 Agent 实施 |
| `ready-for-human` | `ready-for-human` | 需要人工决策、外部配置或手动验证 |
| `wontfix` | `wontfix` | 已明确决定不做或已由其他方案替代 |

## 分类标签（可选，可与状态标签组合）

| Canonical Role | 本仓库标签 | 含义 |
| :--- | :--- | :--- |
| `bug` | `bug` | 缺陷修复或回归问题 |
| `enhancement` | `enhancement` | 新功能、体验优化或架构演进 |

## 使用规则与线上同步约定

- 每个 `.scratch/<feature-slug>/issues/<NN>-<slug>.md` 在 YAML frontmatter 的 `labels` 字段中至少带一个状态标签；从 `needs-info` 进入实施前必须先补齐未决设计决策并改为 `ready-for-agent`。
- **线上 NoaAtlas 过渡约定**：在后端 Phase 2 原生 `labels` 字段落地前，状态/分类标签以本地 Markdown frontmatter 为权威，线上任务如需快速区分可在正文首行附带 `Labels: ready-for-agent, enhancement`（或通过工作流状态 `Open / Active / Closed` + `atlas view` 配合本地文档判定）。
- 不擅自新增同义标签；确需扩展词表时先更新本文件。
