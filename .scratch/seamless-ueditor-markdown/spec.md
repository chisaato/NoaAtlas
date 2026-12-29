# 基于 Nuxt UI UEditor 的无感 Markdown 编辑器（Spec）

> 状态：`done`
> 线上任务：`ATLAS-43`（Epic）→ `ATLAS-48` → `ATLAS-49` → `ATLAS-50`

## 1. 背景与问题
- 当前 `LiveMarkdownEditor.vue` 采用「`<MarkdownContent>` 预览 DOM ↔ `<textarea>` 源码框」双 DOM 切换：点击正文进入编辑时整棵 DOM 重建、字体/边框/高度瞬间跳变，观感有明显闪烁，与 Linear / Plane 的无感原地编辑体验存在差距。
- 当前项目已安装 `@nuxt/ui@^4.13.2`，其内置 `UEditor` 家族组件（底层 TipTap v3 + `@tiptap/markdown`），原生支持 `content-type="markdown"`、`UEditorToolbar`（含 `bubble` 选中浮动条）、`UEditorSuggestionMenu` 与 `UEditorMentionMenu`。

## 2. 已拍板设计（Grilling 结论）
- **全场景覆盖**：任务正文（`document`）、评论输入（`compact`）、新建任务（`default`）全部切换为基于 Nuxt UI `UEditor` 的无感 Markdown 编辑器。
- **交互形态**：
  - 默认即所见即所得无感编辑（点击即落光标，无外框切换、无字体跳变、无高度闪烁）；
  - 选中文本时浮现轻量 **Bubble Toolbar**（加粗、斜体、行内代码、链接、标题/列表切换）；
  - 右下角 / 工具栏角落提供克制的 **`</>` 源码模式开关**（默认关闭，开启时临时切换为纯文本 Markdown `<textarea>`，关闭时同步回 `UEditor`）。
- **延续 Slot 架构**：保留 `#actions-left`（正文插「子任务」「关联」，评论仅保留附件上传与 `</>` 源码切换）与 `#actions-right`（评论插「发送 ↑」）。

## 3. 详细技术规格

### 3.1 依赖与扩展配置
- 在 `frontend/package.json` 显式安装 `@nuxt/ui` `UEditor` 所需的 TipTap v3 依赖（`@tiptap/vue-3`、`@tiptap/pm`、`@tiptap/starter-kit`、`@tiptap/markdown`、`@tiptap/extension-placeholder`、`@tiptap/extension-image`、`@tiptap/extension-bubble-menu`、`@tiptap/extension-task-list`、`@tiptap/extension-task-item` 等）。
- **自定义扩展**：
  1. **受保护附件图片节点**：扩展 `Image` 节点渲染逻辑，对内部受保护附件 URL 自动复用 `api.fetchAttachmentBlobUrl`（与 `URL.revokeObjectURL` 生命周期管理），避免 `<img>` 因无鉴权 Header 裂图。
  2. **任务引用交互**：支持 `#42` / `ATLAS-12` 高亮与点击跳转（编辑态 Cmd/Ctrl+Click 跳转，只读态直接点击跳转）。
  3. **粘贴与拖拽图片上传**：在 ProseMirror `handlePaste` / `handleDrop` 中拦截图片文件，调用 `api.uploadAttachment` 后在光标处插入图片节点；离线或 `local-*` 未同步任务给出清晰错误提示，绝不静默失效。

### 3.2 统一组件与三场景适配（`LiveMarkdownEditor.vue`）
- **`variant="document"`（任务正文）**：
  - 始终挂载同一个 `UEditor` 实例（无外框、与阅读排版完全一致），点击任意位置直接落光标编辑，失焦或 `Cmd/Ctrl+S` 自动保存；
  - 选中文本浮现 `UEditorToolbar layout="bubble"`；
  - 底部一行轻量动作条：自带「附件」「`</>` 源码」+ `#actions-left`（正文传入「子任务」「关联」）。
- **`variant="compact"`（任务评论）**：
  - 统一 `rounded-lg border border-default` 轻量圆角框内嵌 `UEditor`（支持 `Cmd/Ctrl+Enter` 发送评论、粘贴图片直接内联预览）；
  - 底部动作条仅留「附件」「`</>` 源码」+ `#actions-right`（「发送 ↑」）。
- **`variant="default"`（新建任务页 / 弹窗）**：
  - 与 `TaskComposer.vue` 对接，保持 `Cmd/Ctrl+Enter` 快速提交任务能力。
- **只读展示（评论卡片 / 历史摘要）**：继续使用轻量 `MarkdownContent.vue`（零 TipTap 实例开销，列表滚动流畅）。

### 3.3 本地草稿持久化与 SWR 防冲刷兼容
- `UEditor` 双向绑定 Markdown 字符串；外部 `modelValue` 因 SWR 刷新变化时，仅在内容确实不同且当前字段非 dirty 时同步文档，绝不打断用户正在输入的选区与光标。
- 复用既有 `useAtlasCache` 草稿持久化与切换任务重置错误态机制。
- 关注首包体积：评估动态按需加载或代码分割策略，保证离线预缓存（`precache-manifest.json`）与首屏加载性能可控。

## 4. 切片拆解（严格依赖顺序）
1. **Slice 1**：安装 TipTap v3 依赖并搭建基于 `UEditor` 的核心封装（受保护图片节点、粘贴上传、Bubble Toolbar 与 `</>` 源码切换）
2. **Slice 2**：改造 `LiveMarkdownEditor.vue`（`document` / `compact` / `default` + Slot）并接入正文、评论与新建任务三场景
3. **Slice 3**：适配草稿持久化、SWR 光标保护、任务切换重置、包体检查与单元测试补齐
