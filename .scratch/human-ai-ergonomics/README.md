# human-ai-ergonomics

NoaAtlas 人机协作体验与项目管理改进：坚持**零新增概念**，基于现有 `Project`、`TaskLabel`、JQL、附件预览和 CLI/Agent 能力修复生产 dogfooding 反馈的体验问题，并补充侧栏项目星标与 `/projects` 目录页。

## 与生产 Issue 的映射

| 生产任务 | 说明 | 本次对应范围 |
| --- | --- | --- |
| ATLAS-84 | 正文/编辑器左右留白、图片点击预览、`Ctrl+Enter` 创建卡顿与抢跳竞态 | Ticket 03 |
| ATLAS-85 | 人与 AI 协作：轻量 `#` 任务引用联想、按标签筛选、跨项目迁移 | Ticket 01、02、03、04 |
| ATLAS-86 | 移动端 WebUI 上传图片优化、客户端压缩、PWA `share_target` | Ticket 05 |
| 新需求 | 侧栏仅展示已星标项目 + `/projects` 全部项目目录页 | Ticket 01、02、04 |

> 说明：本次仅在仓库内完成实现与本机验证，**不**部署生产实例，也**不**提前关闭生产上的 `ATLAS-84`、`ATLAS-85`、`ATLAS-86`。

## Tickets

| 编号 | 文件 | 状态 |
| --- | --- | --- |
| 01 | [01-backend-project-stars-and-task-suggest.md](./issues/01-backend-project-stars-and-task-suggest.md) | 已完成（`just check` 全通过） |
| 02 | [02-cli-label-filter-and-project-move.md](./issues/02-cli-label-filter-and-project-move.md) | 已完成（`just check` 全通过） |
| 03 | [03-frontend-editor-lightbox-and-instant-create.md](./issues/03-frontend-editor-lightbox-and-instant-create.md) | 已完成（`just check` 全通过） |
| 04 | [04-frontend-projects-directory-stars-and-label-filter.md](./issues/04-frontend-projects-directory-stars-and-label-filter.md) | 已完成（`just check` 全通过） |
| 05 | [05-frontend-mobile-photo-upload-and-pwa-share.md](./issues/05-frontend-mobile-photo-upload-and-pwa-share.md) | 已完成（`just check` 全通过） |
