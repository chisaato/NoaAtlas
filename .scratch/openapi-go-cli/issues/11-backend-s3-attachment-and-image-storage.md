# 11: 后端 S3 兼容图片与附件对象存储

**What to build:** 在后端接入 S3 兼容对象存储（`AWSSDK.S3`），为任务描述、评论提供图片与附件上传、鉴权访问和生命周期管理能力，同步补齐 OpenAPI 契约、Web 粘贴/按钮上传与 Go CLI（`atlas upload` + Kitty 同源鉴权拉图）的媒体存储闭环。

**Blocked by:** None

**Status:** done

> **已确认设计（遵循行业最佳实践）**：
> - 配置节 `Storage:S3`（`Endpoint`、`Region`、`Bucket`、`AccessKeyId`、`SecretAccessKey`、`ForcePathStyle = true`）与 `Storage:MaxFileSizeBytes`（默认 10 MiB）；未配置 `Bucket`/凭据时标记 `IsConfigured = false`，不阻塞启动与 `--export-openapi`，上传接口返回 `503 storage_not_configured`。
> - 采用后端代理流式上传 + 后端鉴权读取代理（`POST /api/attachments`、`GET /api/attachments/{id}`、`GET /api/attachments`、`DELETE /api/attachments/{id}`），按项目/任务 ACL 鉴权；无归属附件仅上传者或超管可读写删。
> - 文件头 Magic Bytes 嗅探白名单（`image/png`、`image/jpeg`、`image/webp`、`image/gif`、`application/pdf`、`application/zip`、`text/plain`、`text/markdown`、`application/json`），禁 `image/svg+xml` / `text/html` / 可执行文件。
> - 下载响应强加 `X-Content-Type-Options: nosniff`、`Cache-Control: private, max-age=300`、`ETag`（支持 `If-None-Match` 304）；图片 `inline`，非图片 `attachment`。
> - Go CLI Kitty 拉图仅在目标 URL 与当前 Profile `apiBaseURL` 同源（scheme + host + port）时携带 Bearer Token，外链绝不发送凭据。

- [x] 明确 S3 兼容存储配置项、Bucket 布局、上传模式（后端代理）与访问鉴权策略。
- [x] 实现附件元信息持久化与上传/查询/下载/删除 API，并同步更新 **API Contract**。
- [x] 补齐 MIME/大小校验、项目级权限校验与防未授权读取，确保 Web 与 CLI（含 Kitty 图片渲染）可无缝读取受保护图片。
- [x] 补充针对 S3 替身/兼容服务的后端集成测试、CLI 测试与契约测试。

> **完成记录**：commit `40fd4be`（合并 `eee0e0c`）。`AWSSDK.S3` `4.1.100.2`（零 `NU1903`）、`issues.attachments` 迁移 `20261223235225_AddAttachments.cs`、`AttachmentContentValidator` Magic Bytes 嗅探、`AttachmentsController`、`atlas upload`、Kitty `IsSameOrigin` 同源 Bearer 保护、`useAtlasApi.uploadAttachment` 与 `LiveMarkdownEditor.vue` 粘贴/按钮上传及受保护图片 `blob:` 预览、`InProcessS3Server` + `AttachmentsStorageTests` + CLI/前端测试全部通过。
