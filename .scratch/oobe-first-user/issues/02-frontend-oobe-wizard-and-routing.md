---
status: done
labels:
  - feat
  - frontend
  - auth
blocked_by:
  - 01-backend-oobe-setup-api-and-guards.md
online_key: ATLAS-3
---

# 02 前端 OOBE 向导、路由协同与单测

## 目标

实现 `/setup` 开箱引导页面、`/login` 与全局鉴权中间件协同跳转、前端纯函数校验工具与单元测试，并同步领域文档。

## 涉及文件

- `frontend/app/types/atlas.ts`
- `frontend/app/utils/oobe.ts`
- `frontend/app/composables/useAtlasApi.ts`
- `frontend/app/middleware/auth.global.ts`
- `frontend/app/pages/login.vue`
- `frontend/app/pages/setup.vue`
- `frontend/tests/oobe-setup.test.ts`
- `GLOSSARY.md`、`docs/adr/0001-dual-token-bearer-auth-and-explicit-oidc-linking.md`

## 验收标准

- 未认证状态下访问 `/setup` 不被守卫拦截；已初始化实例访问 `/setup` 自动跳回 `/` 或 `/login`。
- 未初始化实例访问 `/login` 自动清空本地会话并重定向到 `/setup`。
- `/setup` 完整支持可选口令、管理员账号、默认工作空间（名称与 Slug 联动/手改锁定）及注册策略开关，且遵守 `>= 12px` 中文字号下限。
- 提交成功后清除残留工作区 ID、应用新双 Token 会话并进入 `/`。
- `just check` 与 `frontend` `bun run build` 全绿。
