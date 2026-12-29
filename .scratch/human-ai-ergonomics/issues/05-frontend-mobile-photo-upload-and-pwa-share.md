# 05 — 前端：移动端传图优化、客户端压缩与 PWA `share_target`

- 状态：已完成
- 对应需求：ATLAS-86

## 目标
- 新建 `frontend/app/utils/imageCompression.ts` 进行方向校正、降采样、PNG->WebP/JPEG/HEIC->JPEG 转码与体积兜底，保留 GIF 动图。
- 新建 `frontend/app/components/EditorUploadActions.vue` 拆分相册、拍照、通用文件入口，在 `LiveMarkdownEditor.vue` 与 `TaskAttachmentsBar.vue` 支持多选与压缩上传。
- 更新 `manifest.webmanifest`、`sw.js` 并新增 `pages/share-target.vue`、`utils/shareTarget.ts`，在 `pages/tasks/new.vue` 安全消费并清理共享载荷。

## 验收记录
- 已新增 `image-compression.test.ts` 与 `share-target.test.ts` 并通过 `bun run typecheck` 与 `bun run build`。
