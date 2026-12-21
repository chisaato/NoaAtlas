# NoaAtlas 架构与产品设计规范

> 本文档结合真实使用痛点（User Story 驱动）与系统工程约束固化而成，替代早期在线草稿 `noa-scope-architecture-v2.md`，作为后续迭代的单一规范索引。

## 索引（按需阅读对应分片）

- [01 - 产品定位与体验原则](./01-product-principles.md)：User Story 驱动、个人隐性项目与速记板、视图正交共存、Live Markdown、桌面星图与移动端极简列表
- [02 - 领域模型与 PostgreSQL 18 设计](./02-domain-and-data-model.md)：三轴正交、Project 级 ACL 隔离、UUID 内键 + 全局数字 ID/短 ID 别名、3 阶段状态 + 独立完结原因、DAG 星图与 Phase 1 骨架 DDL
- [03 - 多维视图投影与 JQL 查询引擎](./03-jql-and-views.md)：清单/看板/泳道/积压/冲刺/星图投影抽象、JQL 三段式编译器与 AI 扩展函数
- [04 - 工程底座、AI 协同与演进路线](./04-ai-mcp-and-plugins.md)：Orchard Core (`ocmvc`) + `Abstractions` 模块边界、Nuxt 4 + `@nuxt/ui` v4、MCP + CLI 能力清单与分期路线

## 已拍板技术决策摘要

| 维度 | 决策 | 说明 |
| :--- | :--- | :--- |
| **后端底座** | **保留 Orchard Core (`ocmvc`)** + 原生 EF Core / PG18 | 只用 `ocmvc` 做模块发现、Feature 开关与 Shell 多租户，不引入 CMS/YesSql；补薄契约层 `Noa.Atlas.Abstractions` |
| **前端栈** | **升级为 Nuxt 4 + `@nuxt/ui` v4** | 内置 Vite + Vue + `@nuxt/ui`，不强制 `ssr: false`，桌面端与移动端共享同一套领域接口 |
| **数据基石** | **PostgreSQL 18 (`ltree` + `JSONB`) + EF Migrations** | 内部外键全用 `UUID`；对外统一用全局数字 ID (`#42`) 与可选短 ID (`ENG-42`) + 别名 |
| **需求驱动** | **真实 User Story 优先** | 以实际痛点与日常使用体验裁剪字段和交互，不做纯形式化流程 |
