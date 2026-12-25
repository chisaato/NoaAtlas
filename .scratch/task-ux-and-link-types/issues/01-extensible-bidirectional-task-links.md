# 01: 可扩展任务关联类型、双向语义与预设模板

**What to build:** 将任务关联从固定三枚举升级为 Jira 风格、由 **Instance Admin Console** 统一治理的可扩展 **Task Link Type**，支持阻塞依赖、有向顺序、对称无向与重复引用四类语义、正反双向视角标签与 4 套内置预设模板；无缝贯通无损历史迁移、后端图判环与双侧活动记录、**API Contract** 确定性导出、JQL/MCP 查询、星图可视化、Go CLI 关联命令以及超管后台管理界面。

**Blocked by:** None (can start immediately)

**Online key:** `ATLAS-7`

**Labels:** `ready-for-agent`

**Status:** done

- [x] 提供实例级 **Task Link Type** 定义模型与四类语义枚举、方向枚举，并通过无损迁移幂等预置 4 条中文标准类型、回填历史关联且自动去重反向对称关联。
- [x] 支持在 **Instance Admin Console** 查询并一键应用 4 套内置预设模板（`standard-cn`、`software-eng`、`product-minimal`、`english-jira`，可选停用未包含类型），并支持自定义类型增删改查；系统内置类型与在用类型锁定语义且拒绝删除（返回 `409 Conflict`），停用类型禁止新建但允许解除旧关联。
- [x] 创建关联时按当前视角支持 `Outward` / `Inward` / `Symmetric` 方向并自动规范化翻转存储；`Blocking` 语义跨全部阻塞类型判环，`Directed` 语义在启用时判环，`Symmetric` 语义双方向幂等去重；读写删除均受 **Dual-Layer ACL** 校验，并在关联两端任务记录活动日志。
- [x] 详情查询返回视角方向、视角标签、对端任务摘要与语义颜色；前端关联选择器展开正反方向选项并按颜色与箭头渲染，星图新增有向顺序边样式与图例。
- [x] JQL 就绪判定覆盖所有 `Blocking` 语义关联，关联检索兼容类型 key、规范化名称、旧枚举名与双方向；MCP 工具同步适配语义与方向参数。
- [x] OpenAPI 3.0 契约导出保持共享枚举 schema 确定性（无非确定性默认属性），并通过统一契约同步流程重新生成 Go 与 TypeScript 客户端。
- [x] Go CLI 新增查询关联类型、建立/解除双向关联命令并升级任务详情输出（兼容旧服务端无新字段时的方向回退），且本地 CLI 已重编可用。
- [x] 后端集成测试、Go CLI 竞争检测测试、前端单元测试与契约零漂移检查全部通过。

> **验证结果**：`just sync-contract` 成功；`dotnet test Noa.Atlas.slnx` **46/46 通过**（含新增关联语义、模板应用与 CRUD 保护端到端用例）；`cd cli && go test -race ./... && go build ./...` 全包通过且本地 `atlas` 二进制已重编；前端 `api:check` 零漂移。
