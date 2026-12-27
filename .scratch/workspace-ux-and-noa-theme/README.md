# workspace-ux-and-noa-theme 特性进度

- **状态标签**：`done`（分诊标签：`ready-for-agent`, `enhancement`）
- **关联线上任务**：父任务 `ATLAS-17`（子任务 `ATLAS-18`、`ATLAS-19`、`ATLAS-20`、`ATLAS-21`）
- **完整规格**：[spec.md](./spec.md)
- **前置提交**：`586933a`（设置与超管后台隔离）、`e72601d`（`login.vue` 生盐诺亚台词彩蛋）

## 已拍板决策汇总

1. **任务排序**：后端默认改为按 `UpdatedAt DESC, CreatedAt DESC`（最近更新优先）；前端新增纯工具 `taskSorting.ts`，支持 `最近更新 / 最新创建 / 优先级 / 编号 / 状态阶段` + 升/降序切换并持久化到 `localStorage`。
2. **移除 `QuickCaptureBar`**：创建任务统一收口到右上角 `+ 新建任务` 按钮与 PC 端全局快捷键 `C`（输入框聚焦或弹窗打开时不触发）；PWA 快捷入口 `/?capture=1` 直接唤起新建流程。
3. **仿 Linear 过滤条**：移除过滤条左侧只读工作流徽章（`标准三态 (Simple)`）；改为 `进行中 / 待处理 / 全部` 快捷胶囊 + `新建视图过滤器` 图标按钮；`可推进 Ready` 与 JQL 收纳进默认折叠的高级筛选面板，避免与自定义 View 冲突。
4. **显示设置下沉**：移除顶栏常驻的全局「显示」弹窗；列表模式就近提供「排序 / 分组 / 紧凑密度」，看板模式提供「泳道 / 列轴 / 排序」，星图模式保持纯净画布。
5. **生盐诺亚蓝 + OKLCH 动态配色与对比度升级**：默认主色切换为生盐诺亚蓝（`#2563EB`），采用纯 TypeScript OKLCH 感知色阶算法 + 二分查找 sRGB gamut mapping 动态生成 `50..950` 色阶；在 `/settings/account/appearance` 开放用户自定义主题色与明暗模式；全面抬升暗/亮色语义边框与次级文本对比度。

## 垂直切片任务与依赖

| 序号 | Ticket | 线上 Key | Blocked by | 状态 |
| :--- | :--- | :--- | :--- | :--- |
| 01 | [任务默认按最近更新排序与多维排序能力](./issues/01-task-default-updated-sort-and-sort-controls.md) | `ATLAS-18` | None | `done` |
| 02 | [工作台工具栏瘦身、移除 QuickCaptureBar 与仿 Linear 过滤条](./issues/02-toolbar-cleanup-remove-quick-capture-and-linear-filters.md) | `ATLAS-19` | None | `done` |
| 03 | [显示设置按列表/看板/星图视图上下文下沉](./issues/03-contextual-display-controls-for-list-board-starmap.md) | `ATLAS-21` | 01 (`ATLAS-18`), 02 (`ATLAS-19`) | `done` |
| 04 | [生盐诺亚蓝默认主色、OKLCH 动态配色算法与全局对比度升级](./issues/04-noa-blue-oklch-theme-and-contrast-upgrade.md) | `ATLAS-20` | None | `done` |

## 验证汇总

- **后端集成测试**：`49 passed / 0 failed`（`Noa.Atlas.IntegrationTests.dll`）
- **Go CLI**：`go test -race ./... && go build ./...` 通过
- **前端校验与构建**：
  - `bun run api:check`：与 `docs/api/openapi.json` 完全一致
  - `bun run test`：Vitest `8 test files / 42 tests passed`（含新增 `task-sorting.test.ts`、`theme-palette.test.ts` 及更新后的 `settings-pages.test.ts`、`typography-guard.test.ts`、`auth-client.test.ts`）
  - `bun run typecheck`：通过（`2.63s`）
  - `bun run build`：通过（`2.22s`，Client `368.23 kB gzip`）
