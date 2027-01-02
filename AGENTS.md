# NoaAtlas

> 协作、规格、分诊与领域建模的入口索引。仓库架构与产品规范见 [docs/architecture/README.md](./docs/architecture/README.md)。

## 工程栈

- **后端**：.NET 10 + `OrchardCore.Application.Mvc.Targets`（纯 `ocmvc`，不使用 CMS / YesSql）+ EF Core + PostgreSQL 18（`ltree` + `JSONB`）
- **解决方案**：`Noa.Atlas.slnx`
- **前端**：`frontend/`（Nuxt 4 + `@nuxt/ui` v4）
- **CLI**：`cli/`（Go + Cobra + Bubbletea，`oapi-codegen` 契约驱动）
- **统一校验与契约维护**：见 [justfile](./justfile)（`just check`、`just sync-contract`）

## 文档与协作约定

- **代码审查标准**：见 [CODING_STANDARDS.md](./CODING_STANDARDS.md)
- **术语表**：[GLOSSARY.md](./GLOSSARY.md)
- **架构决策记录**：`docs/adr/`
- **产品与架构分片**：[docs/architecture/README.md](./docs/architecture/README.md)
- **本机联调与部署信息**：若工作区存在 `AGENTS.local.md`（已加入 `.gitignore`，不随仓库发布），涉及本机调试、反代、dogfooding 环境或生产部署前先阅读该文件。

## Agent skills

- **Issue tracker**（本地 Markdown + `atlas` CLI 双写适配）：见 [docs/agents/issue-tracker.md](./docs/agents/issue-tracker.md)
- **Triage labels**（5 状态标签 + 2 分类标签）：见 [docs/agents/triage-labels.md](./docs/agents/triage-labels.md)
- **Domain model & ADRs**：见 [docs/agents/domain.md](./docs/agents/domain.md)
- **Authorization & RBAC**（声明式特性、三层覆盖规则、遥测与审计）：见 [.agents/skills/atlas-authorization/SKILL.md](./.agents/skills/atlas-authorization/SKILL.md)

## 基本约束

- 未经明确要求，不改动无关的现有工作区改动。
- 面向用户的自然语言默认使用简体中文；代码、路径、配置键与日志保留原文。
- 认证与部署默认按**经典前后端分离（不同域名 + CORS）**设计，不假设同源反代。
