# 12: 本地文件系统附件存储驱动与 Storage:Provider 抽象切换

**What to build:** 基于 Ticket 11 预留的 `IObjectStorageService` 抽象，新增 `LocalObjectStorageService`（本地磁盘驱动）与 `Storage:Provider`（`Local` | `S3` | `None`）配置切换，使个人自部署与本地开发无需额外起 MinIO/S3 即可开箱使用附件与图片上传，同时保持向后兼容与相同安全护栏。

**Blocked by:** 11

**Status:** done

## 设计约束

- **配置约定**：
  - 在 `StorageOptions` 新增 `Provider`（字符串，忽略大小写：`Local`、`S3`、`None`，默认空字符串）与 `Local` 节（`LocalStorageOptions.RootPath`，默认 `App_Data/attachments`）。
  - **向后兼容**：当 `Provider` 为空时，若 `Storage:S3` 配置完整（`Bucket` + `AccessKeyId` + `SecretAccessKey`），自动回退为 `S3`；否则视为 `None`（`IsConfigured = false`，上传返回 `503 storage_not_configured`）。
  - 显式设为 `Local` 时，允许相对路径（相对 `IHostEnvironment.ContentRootPath` 解析）或绝对路径；启动或首次写入自动创建目录。
- **安全与一致性底线**：
  - 绝不将 `RootPath` 挂载为静态文件目录，读取一律经 `GET /api/attachments/{id}` 做 ACL 与 `nosniff` 响应头。
  - **防路径穿越**：对任何 `objectKey` 拒绝 `..`、绝对路径、反斜杠或 NUL 字符，并用 `Path.GetFullPath` 断言解析后的文件路径严格位于 `Path.GetFullPath(RootPath)` 目录之内。
  - **原子落盘**：`PutObjectAsync` 先写入同目录临时文件，完整落盘并刷新后再 `File.Move(tmp, target, overwrite: true)`，失败时清理临时文件。
  - `GetObjectAsync` 文件不存在返回 `null`；`DeleteObjectAsync` 幂等（文件不存在不抛错）。
- **文档说明**：在 `src/Noa.Atlas.Web/appsettings.json` 补齐 `Storage:Provider` 与 `Storage:Local:RootPath` 占位配置与说明（单实例/本地开发用 `Local`，多副本横向扩容用 `S3`）。

## 验收清单

- [x] 新增 `LocalObjectStorageService` 并按 `Storage:Provider` 在 `Startup.cs` 注册对应 `IObjectStorageService` 实现。
- [x] 补齐向后兼容逻辑（`Provider` 留空且 S3 完整 → S3；留空且 S3 未配 → None；显式 `Local` → Local）。
- [x] 实现严格路径穿越防护与临时文件原子落盘。
- [x] 新增后端集成测试覆盖 `Local` 驱动完整上传/下载/`ETag` 304/ACL/删除，以及路径穿越拦截单测；不破坏既有 `S3` 测试。
- [x] 全仓 `just check` 通过，0 警告。

> **完成记录**：commit `75d2c18`（合并 `2756790`）。新增 `LocalObjectStorageService.cs`、`DisabledObjectStorageService.cs` 与 `StorageOptions.ResolveProvider()`；后端测试 37/37 通过、`-warnaserror` 0 警告。
