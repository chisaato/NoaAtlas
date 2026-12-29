package cli

import (
	"context"
	"fmt"
	"strings"

	"github.com/google/uuid"
	openapi_types "github.com/oapi-codegen/runtime/types"

	"noa-atlas/cli/internal/api"
	"noa-atlas/cli/internal/taskdoc"
)

func normalizePriority(raw string) (string, error) {
	switch strings.ToLower(strings.TrimSpace(raw)) {
	case "none":
		return string(api.TaskPriorityNone), nil
	case "low":
		return string(api.TaskPriorityLow), nil
	case "medium", "med":
		return string(api.TaskPriorityMedium), nil
	case "high":
		return string(api.TaskPriorityHigh), nil
	case "urgent":
		return string(api.TaskPriorityUrgent), nil
	default:
		return "", fmt.Errorf("无效的优先级 %q，可选值: None|Low|Medium|High|Urgent", raw)
	}
}

func normalizeCategory(raw string) (string, error) {
	switch strings.ToLower(strings.TrimSpace(raw)) {
	case "open", "todo", "backlog":
		return string(api.Open), nil
	case "active", "in_progress", "inprogress", "doing":
		return string(api.Active), nil
	case "closed", "done":
		return string(api.Closed), nil
	default:
		return "", fmt.Errorf("无效的状态类别 %q，可选值: Open|Active|Closed", raw)
	}
}

func isClearValue(raw string) bool {
	switch strings.ToLower(strings.TrimSpace(raw)) {
	case "", "none", "clear", "null", "-":
		return true
	default:
		return false
	}
}

func resolveCycleID(ctx context.Context, client *api.AtlasClient, raw string) (openapi_types.UUID, error) {
	if id, err := uuid.Parse(strings.TrimSpace(raw)); err == nil {
		return openapi_types.UUID(id), nil
	}
	cycles, err := client.ListCycles(ctx)
	if err != nil {
		return openapi_types.UUID{}, err
	}
	target := strings.ToLower(strings.TrimSpace(raw))
	for _, c := range cycles {
		if strings.ToLower(c.Name) == target {
			return c.Id, nil
		}
	}
	return openapi_types.UUID{}, fmt.Errorf("未找到名为 %q 的周期（Cycle）", raw)
}

func resolvePrincipalID(ctx context.Context, client *api.AtlasClient, raw string) (openapi_types.UUID, string, error) {
	trimmed := strings.TrimPrefix(strings.TrimSpace(raw), "@")
	if id, err := uuid.Parse(trimmed); err == nil {
		return openapi_types.UUID(id), trimmed, nil
	}
	principals, err := client.ListPrincipals(ctx)
	if err != nil {
		return openapi_types.UUID{}, "", err
	}
	target := strings.ToLower(trimmed)
	for _, p := range principals {
		if p.Username != nil && strings.ToLower(*p.Username) == target {
			return p.Id, *p.Username, nil
		}
	}
	for _, p := range principals {
		if strings.ToLower(p.DisplayName) == target {
			label := p.DisplayName
			if p.Username != nil && *p.Username != "" {
				label = *p.Username
			}
			return p.Id, label, nil
		}
	}
	return openapi_types.UUID{}, "", fmt.Errorf("未找到用户或主体 %q", raw)
}

func resolveProjectWorkflowStates(ctx context.Context, client *api.AtlasClient, projectID openapi_types.UUID) ([]api.ProjectWorkflowStateResponse, error) {
	projects, err := client.ListProjects(ctx)
	if err != nil {
		return nil, err
	}
	for _, p := range projects {
		if p.Id == projectID {
			return p.EffectiveWorkflow.States, nil
		}
	}
	return nil, nil
}

// resolveStateTarget 将状态名、ID 或类别名解析为 stateId 或 targetCategory。
func resolveStateTarget(ctx context.Context, client *api.AtlasClient, projectID openapi_types.UUID, raw string) (stateID *openapi_types.UUID, targetCategory *string, matchedLabel string, err error) {
	trimmed := strings.TrimSpace(raw)
	if id, parseErr := uuid.Parse(trimmed); parseErr == nil {
		u := openapi_types.UUID(id)
		return &u, nil, trimmed, nil
	}

	states, _ := resolveProjectWorkflowStates(ctx, client, projectID)
	target := strings.ToLower(trimmed)
	for _, st := range states {
		if strings.ToLower(st.Name) == target {
			id := st.Id
			return &id, nil, st.Name, nil
		}
	}

	// 支持按类别匹配（优先匹配工作流中的默认/首个状态）
	if cat, catErr := normalizeCategory(trimmed); catErr == nil {
		for _, st := range states {
			if string(st.Category) == cat && st.IsDefault {
				id := st.Id
				return &id, nil, st.Name, nil
			}
		}
		for _, st := range states {
			if string(st.Category) == cat {
				id := st.Id
				return &id, nil, st.Name, nil
			}
		}
		return nil, &cat, cat, nil
	}

	return nil, nil, "", fmt.Errorf("未找到匹配的工作流状态或类别 %q", raw)
}

func taskDetailToDoc(ctx context.Context, client *api.AtlasClient, task *api.TaskDetailResponse) taskdoc.Document {
	doc := taskdoc.Document{
		Key:      task.DisplayKey,
		Title:    task.Title,
		State:    derefOr(task.StateName, ""),
		Category: api.UnionString(task.StateCategory),
		Priority: string(task.Priority),
		Assignee: derefOr(task.AssigneeName, ""),
		Project:  derefOr(task.ProjectPrefix, ""),
		Emoji:    derefOr(task.Emoji, ""),
		Body:     derefOr(task.DescriptionMd, ""),
	}

	if len(task.CycleIds) > 0 {
		if cycles, err := client.ListCycles(ctx); err == nil {
			for _, c := range cycles {
				if c.Id == task.CycleIds[0] {
					doc.Cycle = c.Name
					break
				}
			}
		}
		if doc.Cycle == "" {
			doc.Cycle = task.CycleIds[0].String()
		}
	}

	if task.ParentKey != nil && strings.TrimSpace(*task.ParentKey) != "" {
		doc.Parent = strings.TrimSpace(*task.ParentKey)
	} else if task.ParentTaskId != nil {
		if parent, err := client.GetTask(ctx, task.ParentTaskId.String()); err == nil {
			doc.Parent = parent.DisplayKey
		} else {
			doc.Parent = task.ParentTaskId.String()
		}
	}

	return doc
}

func buildPatchFromDiff(ctx context.Context, client *api.AtlasClient, task *api.TaskDetailResponse, diff taskdoc.FieldDiff) (map[string]any, *string, openapi_types.UUID, error) {
	patch := make(map[string]any)
	effectiveProjectID := task.ProjectId
	if diff.Project != nil {
		targetRaw := strings.TrimSpace(*diff.Project)
		if targetRaw == "" || isClearValue(targetRaw) {
			return nil, nil, effectiveProjectID, fmt.Errorf("任务不能清除所属项目，请指定目标项目 Key、名称或 ID")
		}
		targetProject, err := resolveProjectByKeyOrID(ctx, client, targetRaw)
		if err != nil {
			return nil, nil, effectiveProjectID, err
		}
		if targetProject.Id != task.ProjectId {
			patch["moveToProjectId"] = targetProject.Id.String()
			effectiveProjectID = targetProject.Id
		}
	}
	if diff.Title != nil {
		if strings.TrimSpace(*diff.Title) == "" {
			return nil, nil, effectiveProjectID, fmt.Errorf("任务标题不能为空")
		}
		patch["title"] = *diff.Title
	}
	if diff.Priority != nil {
		prio, err := normalizePriority(*diff.Priority)
		if err != nil {
			return nil, nil, effectiveProjectID, err
		}
		patch["priority"] = prio
	}
	if diff.State != nil {
		stateID, targetCat, _, err := resolveStateTarget(ctx, client, effectiveProjectID, *diff.State)
		if err != nil {
			return nil, nil, effectiveProjectID, err
		}
		if stateID != nil {
			patch["stateId"] = stateID.String()
		} else if targetCat != nil {
			patch["targetCategory"] = *targetCat
		}
	} else if diff.Category != nil {
		cat, err := normalizeCategory(*diff.Category)
		if err != nil {
			return nil, nil, effectiveProjectID, err
		}
		patch["targetCategory"] = cat
	}
	if diff.Assignee != nil {
		if isClearValue(*diff.Assignee) {
			patch["clearAssignee"] = true
		} else {
			pid, _, err := resolvePrincipalID(ctx, client, *diff.Assignee)
			if err != nil {
				return nil, nil, effectiveProjectID, err
			}
			patch["assigneePrincipalId"] = pid.String()
		}
	}
	if diff.Parent != nil {
		if isClearValue(*diff.Parent) {
			patch["clearParent"] = true
		} else {
			parentTask, err := client.GetTask(ctx, *diff.Parent)
			if err != nil {
				return nil, nil, effectiveProjectID, fmt.Errorf("解析父任务 %q 失败: %w", *diff.Parent, err)
			}
			patch["parentTaskId"] = parentTask.Id.String()
		}
	}
	if diff.Emoji != nil {
		patch["emoji"] = *diff.Emoji
	}
	if diff.Body != nil {
		patch["descriptionMd"] = *diff.Body
	}
	return patch, diff.Cycle, effectiveProjectID, nil
}

func applyTaskDiff(ctx context.Context, client *api.AtlasClient, profile string, task *api.TaskDetailResponse, diff taskdoc.FieldDiff) (*api.TaskDetailResponse, bool, error) {
	if diff.Empty() {
		return task, false, nil
	}

	patch, cycleChange, _, err := buildPatchFromDiff(ctx, client, task, diff)
	if err != nil {
		return nil, false, err
	}

	updated := task
	if len(patch) > 0 {
		updated, err = client.PatchTask(ctx, task.DisplayKey, patch)
		if err != nil {
			return nil, false, err
		}
	}

	if cycleChange != nil {
		if err := applyCycleChange(ctx, client, updated, *cycleChange); err != nil {
			return nil, false, err
		}
		if refreshed, err := client.GetTask(ctx, updated.DisplayKey); err == nil {
			updated = refreshed
		}
	}

	notifyWrite(profile, "tasks")
	return updated, true, nil
}

func applyCycleChange(ctx context.Context, client *api.AtlasClient, task *api.TaskDetailResponse, rawCycle string) error {
	if isClearValue(rawCycle) {
		for _, oldID := range task.CycleIds {
			if err := client.RemoveTaskFromCycle(ctx, oldID, task.DisplayKey); err != nil {
				return err
			}
		}
		return nil
	}

	newID, err := resolveCycleID(ctx, client, rawCycle)
	if err != nil {
		return err
	}
	for _, oldID := range task.CycleIds {
		if oldID != newID {
			if err := client.RemoveTaskFromCycle(ctx, oldID, task.DisplayKey); err != nil {
				return err
			}
		}
	}
	return client.AddTaskToCycle(ctx, newID, task.DisplayKey)
}
