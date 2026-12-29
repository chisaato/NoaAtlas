# Workspace + Project Label / 互斥标签组系统（Spec）

> 状态：`done`
> 线上任务：`ATLAS-51`（Epic，blocked by `ATLAS-42`，blocks `ATLAS-43`）→ `ATLAS-52` → `ATLAS-53` → `ATLAS-54`

## 1. 背景与目标
- 补齐 NoaAtlas 缺失的一等公民 **Label / Tag** 体系，使任务分类、分诊与多维筛选达到 GitHub Issues + Linear 的协同体验。
- 采用 **Workspace 共享 + Project 专属扩展** 的分层继承模型（与后续工作流/状态模板的「工作区定义 + 项目覆盖/扩展」演进架构保持一致）。
- 支持可选的 **互斥标签组（Label Group）**：同组内单选互斥（如 `type` 组承载 `Epic / Story / Task / Bug`），普通标签自由多选。

## 2. 领域模型与数据库设计（`issues` schema）

### 2.1 `TaskLabel`（`issues.task_labels`）
- `Id` (`Guid`, UUIDv7)
- `WorkspaceId` (`Guid`, FK → `workspaces.id`, Cascade)
- `ProjectId` (`Guid?`, FK → `projects.id`, Cascade)：`null` 表示 Workspace 级共享标签，非空表示该 Project 专属标签
- `Name` (`string`, max 64)：展示名（如 `Bug`、`Epic`、`needs-info`）
- `Color` (`string`, max 24)：语义色或十六进制色（默认使用柔和现代调色板）
- `Description` (`string?`, max 256)
- `GroupKey` (`string?`, max 48)：所属互斥组标识（如 `type`、`triage`）；`null` 表示普通多选标签；同一 `GroupKey` 内在同一任务上仅允许选中 1 个标签
- `GroupName` (`string?`, max 64)：互斥组显示名（如 `类型`、`分诊状态`）
- `SortOrder` (`int`)
- `CreatedAt` / `UpdatedAt`
- **唯一索引**：
  - Workspace 级唯一：`(workspace_id, lower(name)) WHERE project_id IS NULL`
  - Project 级唯一：`(project_id, lower(name)) WHERE project_id IS NOT NULL`

### 2.2 `TaskItemLabel`（`issues.task_item_labels`）
- `TaskItemId` (`Guid`, FK → `task_items.id`, Cascade)
- `LabelId` (`Guid`, FK → `task_labels.id`, Cascade)
- `CreatedAt` (`DateTimeOffset`)
- 复合主键 `(task_item_id, label_id)`，索引 `(label_id, task_item_id)`（加速 JQL 按标签筛选）。

### 2.3 互斥组与跨项目移动规则
- **互斥替换**：向任务贴上带 `GroupKey` 的标签时，服务端自动移除该任务上同 `GroupKey` 的旧标签并记录清晰的 `TaskActivity`（`LABELS_CHANGED`）。
- **跨项目移动任务**：保留 Workspace 级标签；若任务身上带有源项目专属标签，移动项目时自动清理失效的源项目专属标签（或按同名匹配目标项目标签）。
- **Workspace 预置默认标签**：创建 Workspace 时自动播种一组克制默认标签（用户可自由改名/改色/删除）：
  - `type` 互斥组（组名 `类型`）：`Epic`、`Story`、`Feature`、`Bug`、`Chore`
  - 普通多选标签：`needs-info`、`ready`、`tech-debt`

## 3. API、JQL 与 CLI 契约
- **标签管理 API**：
  - `GET /api/labels?projectId=...`：返回当前 Workspace 共享标签 +（若指定 `projectId`）该项目专属标签
  - `POST /api/labels`：创建 Workspace 级或 Project 级标签（校验权限：Workspace 级需 Admin/Owner，Project 级需项目 Manage/Admin）
  - `PATCH /api/labels/{id}` / `DELETE /api/labels/{id}`
- **任务读写与打标**：
  - `TaskListItemResponse` / `TaskDetailResponse` 返回 `labels: TaskLabelBadgeDto[]`（`id`, `name`, `color`, `groupKey`, `groupName`, `scope: 'workspace' | 'project'`）
  - `CreateTaskRequest` 支持 `labelIds?: Guid[]`
  - `UpdateTaskRequest` 支持 `labelIds?: Guid[]`、`addLabelIds?: Guid[]`、`removeLabelIds?: Guid[]`
- **JQL 扩展**：
  - `label = "Bug"`、`label != "Bug"`、`label IN ("Epic", "Story")`、`label IS EMPTY`、`label IS NOT EMPTY`
  - 更新 `GET /api/jql/schema` 暴露 `label` 字段与运算符
- **Go CLI（`atlas`）**：
  - `atlas label list [--project <KEY>]` / `atlas label create <name> [--project <KEY>] [--color ...] [--group <key>]`
  - `atlas create ... --label Bug --label needs-info`
  - `atlas patch <KEY> +label=Bug -label=needs-info`

## 4. 前端体验
- **Settings 管理页**：
  - `WorkspaceSettingsShell` 新增「标签管理」Tab（管理工作区共享标签与互斥组）；
  - `ProjectSettingsShell` 新增「标签管理」Tab（顶部展示「继承自工作区」只读/跳转清单 + 下方管理「本项目专属标签」，为后续工作流模板的继承/覆盖布局打样）。
- **任务列表 / 看板 / 详情 / 新建**：
  - 列表行与看板卡片展示紧凑彩色圆点微圆角 Label 胶囊（避免视觉噪音）；
  - 详情页属性栏与新建任务支持搜索/勾选标签，选中互斥组内新标签时立即视觉替换同组旧标签。

## 5. 切片拆解（严格依赖顺序）
1. **Slice 1**：后端领域模型、PostgreSQL 迁移、Workspace 预置播种、标签 CRUD 与任务打标/互斥组逻辑 + JQL `label` 支持
2. **Slice 2**：同步 OpenAPI 契约与 Go CLI（`atlas label`、`--label`、`+label/-label`）
3. **Slice 3**：前端 Workspace/Project 标签管理设置页 + 列表/看板/详情/新建任务 Label 选择与展示 + 单元测试
