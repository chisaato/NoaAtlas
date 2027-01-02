# 02. 声明式鉴权特性、全局 Filter、OTel 遥测与覆盖率护栏

- **线上 Key**：`ATLAS-109`
- **状态**：`done`

## 验收要点

- 实现 `AuthzTelemetry`（`Meter`/`ActivitySource`/拒绝日志）与 `AuthzAuditWriter`。
- 实现 `[RequireWorkspacePermission]`、`[RequireProjectPermission]`、`[RequireTaskPermission]`、`[RequireInstanceAdmin]`、`[AllowAuthenticatedSelf]` 与全局 `PermissionAuthorizationFilter`。
- 添加 `ControllerAuthorizationGuardrailTests` 反射护栏测试（覆盖全部 Controller Action 的声明式鉴权特性校验；未在 `scripts/check-guardrails.sh` 中对 `WorkspaceRole.` 做正则拦截，因领域模型/DTO/Evaluator 合法引用该枚举，Controller 边界由反射测试严格约束）。
