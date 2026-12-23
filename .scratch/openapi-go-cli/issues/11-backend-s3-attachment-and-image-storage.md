# 11: 【后续挂起】后端 S3 兼容图片与附件对象存储

**What to build:** 在后端接入 S3 兼容对象存储，为任务描述、评论与用户头像提供原生的图片与附件上传、鉴权访问和生命周期管理能力，补齐 Web 端与 Go CLI（Kitty 看图与终端上传）的媒体存储闭环。

**Blocked by:** None (independent backlog; requires brief `/grill-with-docs` before implementation)

**Status:** needs-info

> **挂起说明**：本 Ticket 不属于当前轮 01–08 必做范围；**当前执行轮结束后需第一时间提醒用户推进**。开工前需先通过简短 `/grill-with-docs` 明确对象存储选型/配置约定、预签名直传 vs 后端中转、私有桶鉴权读取方式以及大小/MIME 限制与孤儿清理策略。

- [ ] 明确 S3 兼容存储配置项、Bucket 布局、上传模式（预签名直传或后端代理）与访问鉴权策略。
- [ ] 实现附件元信息持久化与上传/查询/下载/删除 API，并同步更新 **API Contract**。
- [ ] 补齐 MIME/大小校验、项目级权限校验与防未授权读取，确保 Web 与 CLI（含 Kitty 图片渲染）可无缝读取受保护图片。
- [ ] 补充针对 S3 替身/兼容服务的后端集成测试与契约测试。
