---
status: done
labels:
  - ready-for-agent
  - enhancement
atlas_key: "ATLAS-32"
blocked_by:
  - "ATLAS-28"
---

# 增强 Service Worker 构建期静态分包预缓存与离线导航韧性

## 目标

解决新安装 PWA 断网时点击未访问路由（如 `/tasks/new`、`/tasks/[id]`）因缺少 Nuxt 路由 chunk 而白屏的问题，同时严格维持不缓存任何鉴权 `/api/*` 响应的安全红线。详细规格见 [spec.md](../spec.md)。

## 改动范围

1. **构建期静态资源清单生成**
   - 在 Nuxt 构建流程（`nuxt.config.ts` Nitro 钩子或构建脚本）扫描输出目录中的 `/_nuxt/*.js`、`/_nuxt/*.css` 与 App Shell 图标，生成 `precache-manifest.json`（含基于内容/构建时间的版本号，不含任何业务数据或接口路径）。
2. **Service Worker 升级**
   - 更新 `frontend/public/sw.js`：`install` 阶段读取清单后台预缓存核心前端分包；`activate` 阶段清理旧版本缓存；导航请求离线回退 App Shell。
   - 保持严格过滤：所有 `/api/*`、跨域请求、认证回调与非 GET 请求直接放行绝不缓存。
3. **Chunk 加载失败兜底 UI**
   - 补充路由懒加载分包失败的友好离线降级提示与「重新加载」操作，避免白屏或无响应。
4. **测试**
   - 在 `bun run build` 流程校验 `precache-manifest.json` 已生成且仅含静态资源路径（不含 `/api/`）；新增轻量单测校验清单生成/过滤逻辑。

## 验收标准

- `cd frontend && bun run build` 产出的 `precache-manifest.json` 覆盖核心 JS/CSS 分包与图标且不含任何 `/api/*` 路径。
- 生产构建预览下首屏加载完成并断网后，导航至此前未访问的 `/tasks/new`、`/tasks/[id]` 仍可正常加载页面壳。
