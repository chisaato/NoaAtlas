# 03 — 前端：编辑器留白、图片 Lightbox、秒跳创建与 `#` 联想

- 状态：已完成
- 对应需求：ATLAS-84、ATLAS-85

## 目标
- 全局 `app.config.ts` 与 `LiveMarkdownEditor.vue` 消除默认 `sm:px-8` 留白与视图切换跳动。
- `<AttachmentPreviewHost />` 上移到 `app.vue`；新增原生 `<dialog>` 实现的 `ImageLightboxModal.vue`，接通编辑器图片、Markdown 正文/链接图片、附件条图片 3 个入口并分流外链图片。
- 封装 `warmCreatedTaskCache` 并重构创建流程为缓存预热秒跳 + 防抢跳竞态 + `continuousAdd` 递增 `editorResetSeq` 清空编辑器。
- 新增 `taskAutocompleteExtension.ts` 与 `TaskReferencePopover.vue` 实现 `#` 任务引用联想。

## 验收记录
- 已通过 `bun run typecheck`、`bun run build` 与 `image-compression.test.ts` 中的触发器单测。
