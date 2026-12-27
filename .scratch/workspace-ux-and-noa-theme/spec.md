# 工作台排序与工具栏重构、显示设置下沉及生盐诺亚 OKLCH 动态配色

## 1. 背景与问题

在 Dogfooding 体验中发现以下 5 类交互与视觉问题：

1. **缺少排序与默认顺序反直觉**：后端默认按 `Category ASC, SortOrder ASC, CreatedAt ASC` 返回任务，用户打开工作台无法第一时间看到最近更新的任务，且无前端排序切换。
2. **工作台工具栏信息冗余与错位**：第二栏左侧的只读工作流徽章（如 `标准三态 (Simple)`）并非交互控件且放在过滤位令人困惑；`QuickCaptureBar` 跨越列表/看板/星图三种模式，在星图模式下于右侧出现项目下拉选择器，破坏从左到右的阅读与上下文心智。
3. **快速录入框占用过重**：对齐 Linear、Plane、Jira 的成熟动线，新建入口应统一收口至右上角按钮与桌面快捷键 `C`，JQL 高级查询默认收起按需展开。
4. **「显示」设置未能按上下文下沉**：顶栏常驻的「显示」弹窗包含看板专属的泳道与列轴，在列表或星图模式下存在干扰。
5. **主色调与对比度问题**：原 `indigo` 偏紫且暗色模式对比度偏低，不符合生盐诺亚（Ushio Noa）清澈蓝视觉基调；同时缺少用户自定义主题色与现代感知均匀色彩派生能力。

## 2. 详细方案

### 2.1 切片 01 — 默认最近更新排序与多维排序
- 后端 `TasksController.List` 默认排序改为 `.OrderByDescending(t => t.UpdatedAt).ThenByDescending(t => t.CreatedAt)`。
- 新增 `frontend/app/utils/taskSorting.ts`：`sortTasks(tasks, field, dir)` 支持 `updatedAt`、`createdAt`、`priority`、`number`、`state` 与 `asc` / `desc` 切换，平局稳定回退 `updatedAt DESC, number DESC`。
- `useAtlasWorkspace` 持久化 `sortField` / `sortDir` 至 `localStorage['noa_atlas_task_sort']`，默认 `{ field: 'updatedAt', dir: 'desc' }`。

### 2.2 切片 02 — 移除 `QuickCaptureBar` 与仿 Linear 快捷过滤条
- 删除 `frontend/app/components/QuickCaptureBar.vue`。
- 全局新建入口收口到右上角 `+ 新建任务`（桌面端附 `C` 键提示）+ 无修饰键全局快捷键 `C`；兼容 PWA `/?capture=1` 直接打开创建流程。
- 移除第二栏工作流只读徽章，左侧改为仿 Linear 胶囊条：`进行中`、`待处理`、`全部` + `新建视图过滤器` 图标按钮。
- `readyOnly`（仅看未被阻塞的可推进任务）与 JQL 编辑器一同收纳进默认折叠的高级筛选面板，启用时以可取消芯片呈现。

### 2.3 切片 03 — 显示设置按视图上下文下沉
- 移除顶栏常驻全局「显示」`UPopover`。
- 列表模式顶部就近提供「排序 + 升降序」（移动端可用）以及桌面端「分组 / 紧凑密度 / 重置」。
- 看板模式顶部就近提供「泳道 / 列轴 / 排序 + 升降序 / 重置」。
- 星图模式不渲染任何列表/看板专属控件或项目切换器。

### 2.4 切片 04 — 生盐诺亚蓝 OKLCH 动态配色与对比度升级
- 新增 `frontend/app/utils/themePalette.ts`：纯 TS 实现 sRGB ↔ OKLab ↔ OKLCH 转换、二分查找 sRGB gamut mapping、`50..950` 感知均匀色阶生成以及 WCAG 相对亮度/对比度计算。
- 新增 `frontend/app/composables/useThemeAccent.ts` 与 `frontend/app/plugins/theme-accent.client.ts`，支持用户自定义主题色并即时覆写 `--ui-color-primary-*` CSS 变量，持久化到 `localStorage['noa_atlas_theme_accent']`。
- 更新 `frontend/app/app.config.ts`（`primary: 'blue'`, `neutral: 'slate'`）、`frontend/nuxt.config.ts`（`color-scheme: light dark`）与 `frontend/app/assets/css/main.css` 语义对比度令牌。
- 在 `/settings/account/appearance` 新增外观与主题设置页（明暗切换、7 个预设主题色含默认生盐诺亚蓝 `#2563EB`、取色器、Hex 输入校验、`50..950` 色阶条、实时按钮/徽章预览及亮/暗模式 WCAG 对比度显示）。

## 3. 验收标准

1. 默认列表与 API 返回按最近更新（`UpdatedAt DESC`）排序，支持前端切换排序字段与升降序并刷新保留。
2. `QuickCaptureBar.vue` 已删除；星图不再出现右侧项目下拉；按 `C` 键可创建任务且输入时不会误触。
3. 过滤条不再展示工作流模板徽章，仿 Linear 展示 `进行中 / 待处理 / 全部`；JQL 与 Ready 默认折叠。
4. 列表、看板、星图各自仅展示对应上下文的显示设置控件。
5. 默认主色为生盐诺亚蓝，`/settings/account/appearance` 支持实时切换与自定义主题色并确保对比度达标。
6. `just check` 与 `cd frontend && bun run build` 全绿通过。
