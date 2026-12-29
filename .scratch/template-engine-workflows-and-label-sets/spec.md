# 模板引擎与强制模板套用体系：工作流流转模板 + 标签集模板（Spec）

> 状态：`done`
> 线上任务：`ATLAS-59`（Epic）→ `ATLAS-60`（Slice 1 Backend 工作流）→ `ATLAS-61`（Slice 2 Backend 标签集）→ `ATLAS-62`（Slice 3 Contract + CLI）、`ATLAS-63`（Slice 4 Frontend）

## 1. 核心架构原则（Template-First）
- **禁止单项目私有魔改**：无论是**工作流（Workflow）**还是**标签集（LabelSet）**，都严格实行 **「先在模板库定义，再由项目套用」**。
- **两层治理边界**：
  1. **System 内置模板（只读）**：工作流内置 `simple`（标准三态）、`todo`（极简待办）、`dev`（研发五态：`待办(Open)` → `开发中(Active)` → `评审中(Active)` → `测试中(Active)` → `已完成(Closed)`，启用 `StrictTransitions = true` 与默认流转边，含退回路径）；不可直接修改或删除，支持一键 **Clone 为 Workspace 模板**。
  2. **Workspace 模板库（唯一可编辑定义处）**：管理员/所有者在 `Workspace Settings` 统一维护工作流模板与标签集模板，并可指定工作区默认工作流（`Workspace.DefaultWorkflowId`）与默认标签集（`LabelSet.IsDefault`）。
  3. **Project 套用层（只套用、不私有定制）**：项目只能选择「继承父项目/工作区默认模板」或「套用模板库中某个具名模板」。切换模板时提供 **Jira 式显式迁移映射弹窗**（展示每个旧状态/旧标签受影响任务数与默认推荐目标，用户可逐项修改后事务性原子迁移）。

## 2. 后端领域模型与迁移

### 2.1 工作流模板与流转引擎
- **`WorkflowTransition`（`issues.workflow_transitions`）**：`Id` (`Guid`, UUIDv7)、`WorkflowId`、`FromStateId`、`ToStateId`、`Name?` (max 64)；唯一约束 `(workflow_id, from_state_id, to_state_id)`，检查约束 `from_state_id <> to_state_id`。
- **`Workspace.DefaultWorkflowId`** (`Guid?`, FK → `workflows.id`, SetNull)：项目与祖先项目均未显式绑定 `WorkflowId` 时，优先回落至工作区默认工作流（非隐式项目），否则回落系统 `simple`（隐式项目回落 `todo`）。
- **流转校验规则**：`StrictTransitions == true` 时更新 `StateId` 必须命中 `(FromStateId, ToStateId)`，否则返回 `400 invalid_state_transition`（含允许的目标状态）；`StrictTransitions == false` 时允许工作流内任意状态互转。
- **工作流模板管理 API（`WorkflowsController`）**：`listWorkflows`、`createWorkflow`、`cloneWorkflow`、`updateWorkflow`（删被占用状态无映射返 `409 workflow_state_in_use`）、`deleteWorkflow`（系统或被引用返 `409 workflow_in_use`）、`setDefaultWorkflow`。

### 2.2 标签集模板化改造（`LabelSet`）
- **`LabelSet`（`issues.label_sets`）**：`Id`、`WorkspaceId`、`Name` (max 64)、`Description?` (max 256)、`IsDefault`、`CreatedAt`/`UpdatedAt`；唯一索引 `(workspace_id, lower(name))`、部分唯一索引 `(workspace_id) WHERE is_default = true`。
- **`Project.LabelSetId`** (`Guid?`, FK → `label_sets.id`, SetNull)：`null` 表示继承父项目或 Workspace 默认 `LabelSet`。
- **`TaskLabel` 归属迁移**：新增必填 `LabelSetId`（FK → `label_sets.id`, Cascade），平滑将旧 Workspace 级标签迁入工作区默认 `LabelSet`、旧项目专属标签转为具名 `LabelSet` 挂到该项目，再删除 `task_labels.project_id` 与旧索引，新建 `ux_task_labels_set_name (label_set_id, lower(name))`。
- **标签集模板管理 API（`LabelSetsController`）**：`listLabelSets`、`createLabelSet`、`cloneLabelSet`、`updateLabelSet`、`deleteLabelSet`（被引用或默认返 `409 label_set_in_use`）、`setDefaultLabelSet`。
- **`LabelsController`**：`GET /api/labels?projectId=...&labelSetId=...` 向后兼容返回生效标签集标签（追加 `LabelSetId`/`LabelSetName`）；`POST /api/labels` 仅接受 `LabelSetId`（可空回落默认标签集），禁止传 `ProjectId` 私建。

### 2.3 项目切换模板预览与 Jira 式原子迁移 API（`ProjectTemplateMigrationService`）
- **继承子树覆盖**：计算受影响任务范围时包含目标项目 `P` 本身及所有未显式覆写而继承 `P` 的后代子项目。
- `GET /api/projects/{id}/workflow-migration-preview?targetWorkflowId=...`（`previewProjectWorkflowMigration`）与 `POST /api/projects/{id}/workflow`（`applyProjectWorkflow`）。
- `GET /api/projects/{id}/label-set-migration-preview?targetLabelSetId=...`（`previewProjectLabelSetMigration`）与 `POST /api/projects/{id}/label-set`（`applyProjectLabelSet`）。
- `ProjectsController.Update`：直接改 `WorkflowId`/`ClearWorkflowId` 且存在受影响任务时返回 `409 workflow_migration_required`。

## 3. Go CLI 与前端体验
- **Go CLI（`ATLAS-62`）**：新增 `atlas workflow list/view/clone`、`atlas labelset list/create`；更新 `atlas label list/create` 支持 `--label-set`；`atlas mv` 对 `invalid_state_transition` 清晰展示允许的目标状态。
- **Frontend（`ATLAS-63`）**：
  - Workspace Settings：新增「工作流模板」（左侧系统只读/工作区模板列表 + 右侧状态清单、严格/宽松开关、可视化流转矩阵与顶部实时迷你预览）；升级「标签集模板」（左侧标签集列表 + 右侧标签与互斥组）。
  - Project Settings：「工作流」「标签集」锁定为纯套用视图（选择继承或具名模板 + 只读预览 + 跳转模板库），切换时先预览，有受影响任务弹出可复用 `TemplateMigrationModal.vue`（Jira 式映射弹窗）。
  - 任务状态联动：严格模式下 `TaskDetailSidebar` 仅呈现合法目标状态，看板拖拽非法列拒绝并 toast 提示。
