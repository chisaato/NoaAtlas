# 规格说明：人机协作体验与项目管理改进（zero-new-concept）

## 设计原则

- **零新增概念**：不引入「待分诊模块」或独立随心记实体，复用既有 `Project`、`TaskLabel`、JQL、`AttachmentPreviewHost` 与本地 CLI/Agent。
- **单一语义**：CLI `--label` 不区分单参数与多参数，逗号 `,` 和重复 `--label` 均为 OR，加号 `+` 为 AND（例如 `--label bug+urgent,p0`）。
- **守住工程门禁**：单文件 `<= 800` 行、`frontend/app/pages/index.vue <= 1120` 行、无跨文件 `partial class`；前端禁止 `< 12px` 字号、禁止 `rounded-xl`/`rounded-2xl`、禁止裸 `fetch(`。

## 模块设计

### 1. 后端
- `ProjectStar` 实体与 `issues.project_stars` 关联表（复合主键 `(principal_id, project_id)`），按主体隔离项目星标；独立 `ProjectStarsController` 提供幂等 `PUT/DELETE /api/projects/{id}/star`；`ProjectResponse` 增加 `isStarred`。
- 轻量 `GET /api/tasks/suggest` 接口（独立 `TaskSuggestService`）：仅匹配 `number`、`short_key`、`title`、`task_key_aliases`，绝不扫描 `description_md` 或 `task_activities`，不做 `COUNT(*)`，按精确命中 / 前缀命中 / 同项目 / 未关闭 / `updated_at` 排序。
- 通过 `dotnet ef migrations add AddProjectStars` 落迁移，并通过 `just sync-contract` 同步 OpenAPI、Go 客户端和 TS 类型。

### 2. CLI
- `cli/internal/cli/label_filter.go` 统一解析 `--label`：`,` / 重复 flag 为 OR，`+` 为 AND，拒绝空分段并转义引号与反斜杠。
- `atlas get tasks` 与 `atlas search` 均支持统一 `--label`（`StringArrayVar`）和 JQL 叠加。
- `atlas get projects` 新增 `--starred` 过滤已星标项目。
- `atlas patch <KEY> project=<TARGET>` 与 `atlas edit` 支持跨项目迁移（`moveToProjectId`），且先解析目标项目再按目标项目解析 `state=` 与 `+label=`，写后输出 `Patched <OLD> -> <NEW>`。

### 3. 前端编辑器、预览与秒跳创建
- `app.config.ts` 全局覆盖 `ui.editor.slots.base` 为 `px-0 sm:px-0`，修复 `LiveMarkdownEditor.vue` 正文留白与源码视图切换跳动，增加 `document` 模式底部呼吸留白与点击空白聚焦。
- `<AttachmentPreviewHost />` 上移至 `app.vue` 全局单例挂载；新增原生 `<dialog>` 实现的 `ImageLightboxModal.vue`，支持多图画廊、缩放/拖拽、键盘操作，区分受保护附件与外链图片（外链不带 Bearer token）；接通编辑器图片、Markdown 正文/链接图片、附件条图片 3 个入口。
- 创建任务完成后立即预热本地缓存并乐观递增侧栏计数，非阻塞后台刷新元数据；非连续添加时若用户已关闭弹窗/切走路由则不抢跳，仅弹带「查看任务」操作按钮的 Toast；连续添加修复 `editorResetSeq` 残留正文问题。
- 新增 `taskAutocompleteExtension.ts` + `TaskReferencePopover.vue`，输入 `#`（排除行首 `# ` 标题与代码块/IME 组合态）时先本地过滤再防抖调用 `GET /api/tasks/suggest`，插入纯文本引用供现有 `createTaskReferenceExtension` 高亮。

### 4. 前端项目星标、目录页与工作台 Tag 筛选
- `useAtlasWorkspace.ts` 新增 `toggleProjectStar` 乐观更新（离线提示联网、失败回滚）与 `selectedLabelIds` / `availableLabels` 状态（持久化到 `pagePersistence.ts`）。
- 新建 `WorkspaceLabelFilter.vue` 与 `labelFilterJql.ts`，请求序列化阶段合成 OR JQL，不污染 `appliedJql`，保证与状态胶囊 / Ready / 搜索 / 手写 JQL 正交叠加；`TaskLabelPicker.vue` 增加 `allowMultipleInExclusiveGroup` 支持筛选多选。
- `WorkspaceSidebar.vue` 仅显示已星标正式项目 + 速记本（含当前未星标激活项目兜底与零星标引导），新增 `/projects` 目录页入口。
- 新建 `frontend/app/pages/projects/index.vue` 支持搜索、全部/已星标/顶层过滤、树形缩进、星标切换与设置跳转。

### 5. 前端移动端传图与 PWA `share_target`
- 新建 `frontend/app/utils/imageCompression.ts`：保留 GIF 动图，基于 `createImageBitmap({ imageOrientation: 'from-image' })` 与 `OffscreenCanvas`/`<canvas>` 降采样到长边 `<= 2048px`，PNG 尝试 WebP 保留透明通道，JPEG/HEIC 等转码 JPEG 并修正后缀，满足后端 10MB 与 4 种 MIME 校验。
- 新建 `frontend/app/components/EditorUploadActions.vue` 拆分相册（`image/* multiple`）、拍照（移动端 `capture="environment"`）、通用文件 3 个入口，并在 `LiveMarkdownEditor.vue` 与 `TaskAttachmentsBar.vue` 接入多选与压缩。
- 更新 `manifest.webmanifest` 与 `sw.js`（提升 `CACHE_VERSION`，在 `method !== 'GET'` 之前拦截 `POST /share-target`，写入独立 `noa-atlas-share-target-v1` 缓存并 303 跳转 `/tasks/new?shared=1&shareId=...`），新增 `pages/share-target.vue` 与 `utils/shareTarget.ts` 消费并清理载荷。
