# 注册策略真值表、OIDC 创号拆分、个人资料可改与去默认共享工作区（Spec）

> 状态：`done`（`ATLAS-69` 已完成三端实现与验证）
> 关联领域：Auth / OIDC / InstanceSettings / UserProvisioning / Account Profile

## 1. 背景与核心目标

1. **彻底拆清两个概念**：
   - **本地注册（Local Registration）**：是否允许在官网通过「账号 + 密码」直接注册新账号；
   - **OIDC 创号（OIDC Signup）**：当用户通过 OIDC 登录、且其 `(Issuer, Subject)` 尚未绑定任何站内账号时，是否允许创建一个全新账号（**注意：已绑定的 OIDC 用户始终可以登录；未绑定的 OIDC 用户始终可以在回调页通过密码验证绑定到已有账号**）。
2. **邀请码职责单一**：邀请码 **只管注册建号**，彻底不承担“把人拉进某个 Workspace”的职责；拉人进工作区由用户注册完毕后在 Workspace 设置页的成员管理中独立完成。
3. **彻底移除「新用户默认加入共享 Default Workspace」**：
   - 删除 `WorkspaceOnboardingMode`（`SharedDefaultWorkspace` / `PersonalWorkspacePerUser`）、`DefaultSharedWorkspaceId`、`DefaultRole`；
   - 任何新注册、OIDC 建号或管理员创建的人类用户，默认都会自动获得**只属于他自己的独立个人工作区**（如 `<DisplayName> 的工作区`，角色 `Owner` + 默认标签集 + 默认个人速记本），绝不自动塞进站长或其他人的共享工作区。
4. **用户名（`Username`）与邮箱（`Email`）均允许用户自助修改**：
   - 站内唯一身份主键永远是不可变 UUIDv7 `Principal.Id`，外部身份主键永远是 `(Issuer, Subject)`；
   - 用户可在账号设置页自由修改 `DisplayName`、`Username`、`Email`（小写归一化 + 格式校验 + 全局唯一性 + 捕获 Postgres `23505` 返回规范 `409`）。
5. **组合真值表驱动（Zero-Gap Truth Table）**：所有 `(OOBE × LocalRegistrationPolicy × OidcSignupPolicy × ProviderOverride × AllowedGroups × 绑定态 × 邀请码)` 组合均有明确、无死角、可测试的确定行为。

---

## 2. 配置模型设计（InstanceSettings）

替换原有的两个模糊布尔项与共享工作区字段：

| 字段 | 类型 | 可选值 / 默认值 | 说明 |
| --- | --- | --- | --- |
| `LocalRegistrationPolicy` | `SignupPolicy` enum | `Disabled`（默认） / `InviteOnly` / `Open` | 官网本地账号密码注册策略 |
| `OidcSignupPolicy` | `SignupPolicy` enum | `Disabled`（默认） / `InviteOnly` / `Open` | OIDC 首次登录创建新账号全局默认策略 |
| `ProviderPoliciesJson` | `jsonb` | `Record<providerKey, OidcProviderPolicy>` | 按 OIDC Provider 覆盖：`SignupPolicyOverride?: SignupPolicy \| null`、`AllowedGroups: string[]` |

- **迁移策略（平滑无损）**：
  - 旧 `AllowLocalRegistration = true` → `LocalRegistrationPolicy = Open`，否则 `Disabled`；
  - 旧 `AllowOidcCreateUser = true` → `OidcSignupPolicy = Open`，否则 `Disabled`；
  - 旧 `ProviderPoliciesJson` 中的 `allowCreateUserOverride` + `requireInvite` 平滑映射到 `signupPolicyOverride`（`false -> Disabled`、`true + requireInvite -> InviteOnly`、`true + !requireInvite -> Open`）；
  - 删除 `workspace_onboarding_mode`、`default_shared_workspace_id`、`default_role` 列（以及旧布尔列）。

---

## 3. 完整组合真值表（Truth Table）

> 前置不变量：
> - **OOBE 未完成（库中尚无 `Human` 用户）**：无论策略如何，`/api/auth/register` 与 `/api/auth/oidc/create-user` 均返回 `403 setup_required`，仅允许 `/api/auth/setup` 完成首位超管初始化。
> - **已绑定的 OIDC 用户**：无论 `LocalRegistrationPolicy` 与 `OidcSignupPolicy` 为何值，只要用户未被 `IsDisabled`，OIDC 登录**永远成功签发会话**。
> - **未绑定的 OIDC 用户 → 绑定已有账号**：无论两个策略为何值，在回调页均可通过输入已有账号密码绑定 `(Issuer, Subject)`（除非该账号被停用）。

### 3.1 本地注册通道（`POST /api/auth/register` 与 `/login` UI）

| `LocalRegistrationPolicy` | `/login` 是否展示「注册」Tab | 注册表单是否显示邀请码输入框 | 提交无邀请码 | 提交有效邀请码 | 提交无效/已耗尽/已作废邀请码 |
| --- | --- | --- | --- | --- | --- |
| `Disabled` | 否（展示提示） | — | `403 registration_disabled` | `403 registration_disabled` | `403 registration_disabled` |
| `InviteOnly` | 是（标注「需邀请码」） | 是（必填） | `400 invite_code_required` | `201` 建号 + 扣减邀请码 + 建个人工作区 + 签发会话 | `400 invalid_invite_code` |
| `Open` | 是 | 否（不要求，传入也不报错不扣减） | `201` 建号 + 建个人工作区 + 签发会话 | `201` 建号（忽略多余邀请码） | `201` 建号（忽略多余邀请码） |

### 3.2 OIDC 创号通道（未绑定外部身份时，先求有效策略 `effectivePolicy = providerOverride ?? OidcSignupPolicy`）

| `effectivePolicy` | `AllowedGroups` 校验 | `/auth/oidc/callback` 默认选中 Tab | 是否允许创建新账号 | 建号流程与结果 |
| --- | --- | --- | --- | --- |
| 任意 | 配置了 `AllowedGroups` 且用户组无交集 | `link`（绑定已有账号） | **否**（`group_not_allowed`） | 仅可绑定已有账号；调用 `create-user` 返 `403 oidc_group_not_allowed` |
| `Disabled` | 通过 / 未配置 | `link`（绑定已有账号） | **否**（`oidc_signup_disabled`） | 仅可绑定已有账号；调用 `create-user` 返 `403 oidc_signup_disabled` |
| `InviteOnly` | 通过 / 未配置 | **`create`**（可切换回 `link`） | **是（需邀请码）** | 表单必填有效邀请码 + 可确认/修改预填用户名与邮箱 → 消费邀请码 + 建个人工作区 + 绑定身份 + 签发会话 |
| `Open` | 通过 / 未配置 | **`create`**（可切换回 `link`） | **是（免邀请码）** | 表单确认/微调预填用户名与邮箱（一键即可完成）→ 建个人工作区 + 绑定身份 + 签发会话（若未来需要「完全免确认静默 JIT」，可在 `OidcSignupPolicy` 增加 `AutoCreate` 或开关扩展） |

### 3.3 交叉组合核验（`Local × OIDC` 9 种组合无死角）

| # | `LocalRegistrationPolicy` | `OidcSignupPolicy` | 典型部署场景 | 预期行为验证 |
| --- | --- | --- | --- | --- |
| 1 | `Disabled` | `Disabled` | 封闭私有实例 | 仅超管在后台建号；已有用户可密码或已绑定 OIDC 登录；未绑定 OIDC 仅能绑定已有账号 |
| 2 | `Disabled` | `InviteOnly` | 仅邀请制 SSO 社区 | 官网无注册入口；OIDC 新用户凭邀请码建号 |
| 3 | `Disabled` | `Open` | 企业/校园内部 SSO | 官网无密码注册；任何通过 OIDC（及组白名单）的人直接建号 |
| 4 | `InviteOnly` | `Disabled` | 邀请制本地账号 + 可选后绑 OIDC | 官网凭邀请码注册；OIDC 不建新号，仅绑定已有本地账号 |
| 5 | `InviteOnly` | `InviteOnly` | 双通道全邀请制 | 两条路均须核销有效邀请码（同一批邀请码池通用） |
| 6 | `InviteOnly` | `Open` | 内部 SSO 免邀请 + 外部访客凭邀请码 | 官网注册要邀请码；OIDC 新用户免邀请码直接建号 |
| 7 | `Open` | `Disabled` | 公开本地注册 + OIDC 仅作辅助登录 | 官网直接注册；OIDC 不建号，提示先注册或直接绑定已有账号 |
| 8 | `Open` | `InviteOnly` | 公开本地注册 + OIDC 受控建号 | 官网直接注册；OIDC 建号需邀请码（可叠加组白名单） |
| 9 | `Open` | `Open` | 全开放社区实例 | 本地与 OIDC 均可直接建号 |

---

## 4. 用户名与邮箱可自助修改 + 并发唯一性保护

- **后端接口**：新增 `PATCH /api/auth/me`（认证用户本人调用）：
  - 请求体：`UpdateMyProfileRequest(string? DisplayName, string? Username, string? Email, bool ClearEmail = false)`（或规范可空语义，明确区分“不修改邮箱”与“清空邮箱”）；
  - `Username` 校验：`^[a-z0-9][a-z0-9._-]{1,31}$`（小写归一化），唯一冲突返 `409 username_already_exists`；
  - `Email` 校验：合法邮箱格式（小写归一化），唯一冲突返 `409 email_already_exists`；
  - 统一在 `POST /api/auth/register`、`POST /api/auth/oidc/create-user`、`POST /api/admin/users`、`PATCH /api/auth/me` 捕获 Postgres `23505`（区分 `ix_users_username` / `ix_users_email`），并发竞态一律返回 `409` 而非 `500`。
- **前端账号设置页（`/settings/account`）**：
  - 「个人资料」卡片支持在线修改并保存 **显示名称（DisplayName）**、**用户名（Username）**、**邮箱（Email）**，保存后同步刷新当前登录态 `currentUser`。

---

## 5. 待与用户确认的 2 个小细节

1. **OIDC `Open` 模式**：默认做成「回调页预填好用户名/邮箱、一键点“创建并进入”」（方便用户趁机改个喜欢的用户名，也可切换到“绑定已有账号”），还是希望再加一个可选开关「允许 OIDC 免确认静默建号」？
2. **多用户独立工作区下的 `Project.KeyPrefix` / `TaskItem.ShortKey`**：是否在本轮顺手改为按 `WorkspaceId` 联合唯一（防止用户 A 建了 `DEV` 后用户 B 在自己工作区无法建 `DEV`）？
