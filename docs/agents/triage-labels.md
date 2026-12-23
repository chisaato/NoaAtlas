# Triage 标签词表

本地 Ticket 与需求草稿统一使用以下 5 个默认标签：

| 标签 | 含义 |
| :--- | :--- |
| `needs-triage` | 新记录，尚未评估范围、优先级或归属 |
| `needs-info` | 存在未决问题或缺失关键约束，需补充信息后再拆分或开工 |
| `ready-for-agent` | 规格与验收标准已明确，可交由 Agent 实施 |
| `ready-for-human` | 需要人工决策、外部配置或手动验证 |
| `wontfix` | 已明确决定不做或已由其他方案替代 |

## 使用规则

- 每个 `.scratch/<feature-slug>/issues/<NN>-<slug>.md` 至少带一个状态标签；从 `needs-info` 进入实施前必须先补齐未决设计决策并改为 `ready-for-agent`。
- 不擅自新增同义标签；确需扩展词表时先更新本文件。
