---
status: done
labels:
  - ready-for-agent
  - enhancement
atlas_key: "ATLAS-20"
blocked_by: []
---

# 生盐诺亚蓝默认主色、OKLCH 动态配色算法与全局对比度升级

## 改动范围

1. 新增 `frontend/app/utils/themePalette.ts`：纯 TS OKLCH 感知色阶生成、二分查找 sRGB gamut mapping 与 WCAG 对比度计算。
2. 新增 `frontend/app/composables/useThemeAccent.ts` 与 `frontend/app/plugins/theme-accent.client.ts`。
3. 更新 `frontend/app/app.config.ts`、`frontend/nuxt.config.ts` 与 `frontend/app/assets/css/main.css` 对比度令牌。
4. 在 `settingsNav.ts`、`AccountSettingsShell.vue` 新增 `/settings/account/appearance` 外观与主题设置页。
