package tui

import (
	"context"
	"fmt"
	"strings"

	tea "github.com/charmbracelet/bubbletea"
	"github.com/google/uuid"

	"noa-atlas/cli/internal/api"
)

func (m *Model) loadSidebarCmd() tea.Cmd {
	backend := m.backend
	return func() tea.Msg {
		projects, err := backend.ListProjects(context.Background())
		if err != nil {
			return sidebarLoadedMsg{err: err}
		}
		views, err := backend.ListViews(context.Background())
		if err != nil {
			return sidebarLoadedMsg{err: err}
		}
		return sidebarLoadedMsg{projects: projects, views: views}
	}
}

func (m *Model) loadTasksCmd(scope SidebarItem, jql string) tea.Cmd {
	backend := m.backend
	return func() tea.Msg {
		if backend == nil {
			return tasksLoadedMsg{}
		}
		params := &api.ListTasksParams{}
		if scope.ProjectID != nil {
			id := *scope.ProjectID
			params.ProjectId = &id
		}
		if q := strings.TrimSpace(jql); q != "" {
			params.Jql = &q
		}
		tasks, err := backend.ListTasks(context.Background(), params)
		return tasksLoadedMsg{tasks: tasks, jql: jql, err: err}
	}
}

func (m *Model) loadTaskDetailCmd(key string) tea.Cmd {
	backend := m.backend
	if backend == nil || strings.TrimSpace(key) == "" {
		return nil
	}
	return func() tea.Msg {
		task, err := backend.GetTask(context.Background(), key)
		return taskDetailLoadedMsg{task: task, err: err}
	}
}

func (m *Model) loadPickerOptionsCmd(kind PickerKind) tea.Cmd {
	backend := m.backend
	var projectID uuid.UUID
	if m.selectedDetail != nil {
		projectID = m.selectedDetail.ProjectId
	}
	return func() tea.Msg {
		ctx := context.Background()
		switch kind {
		case PickerState:
			projects, err := backend.ListProjects(ctx)
			if err != nil {
				return pickerOptionsLoadedMsg{kind: kind, err: err}
			}
			var opts []PickerOption
			for _, p := range projects {
				if projectID == uuid.Nil || p.Id == projectID {
					for _, st := range p.EffectiveWorkflow.States {
						opts = append(opts, PickerOption{
							Label: fmt.Sprintf("%s (%s)", st.Name, st.Category),
							Value: st.Id.String(),
						})
					}
					if projectID != uuid.Nil {
						break
					}
				}
			}
			return pickerOptionsLoadedMsg{kind: kind, options: opts}

		case PickerAssignee:
			principals, err := backend.ListPrincipals(ctx)
			if err != nil {
				return pickerOptionsLoadedMsg{kind: kind, err: err}
			}
			opts := []PickerOption{{Label: "(取消指派 / none)", Value: ""}}
			for _, p := range principals {
				opts = append(opts, PickerOption{
					Label: p.DisplayName,
					Value: p.Id.String(),
				})
			}
			return pickerOptionsLoadedMsg{kind: kind, options: opts}

		case PickerCycle:
			cycles, err := backend.ListCycles(ctx)
			if err != nil {
				return pickerOptionsLoadedMsg{kind: kind, err: err}
			}
			opts := []PickerOption{{Label: "(移出周期 / clear)", Value: ""}}
			for _, c := range cycles {
				opts = append(opts, PickerOption{
					Label: c.Name,
					Value: c.Id.String(),
				})
			}
			return pickerOptionsLoadedMsg{kind: kind, options: opts}
		}
		return pickerOptionsLoadedMsg{kind: kind}
	}
}

func (m *Model) applyPickerCmd(kind PickerKind, taskKey string, opt PickerOption) tea.Cmd {
	backend := m.backend
	detail := m.selectedDetail
	return func() tea.Msg {
		ctx := context.Background()
		switch kind {
		case PickerState:
			_, err := backend.PatchTask(ctx, taskKey, map[string]any{"stateId": opt.Value})
			return mutationDoneMsg{taskKey: taskKey, summary: fmt.Sprintf("已更新 %s 状态 -> %s", taskKey, opt.Label), err: err}
		case PickerPriority:
			_, err := backend.PatchTask(ctx, taskKey, map[string]any{"priority": opt.Value})
			return mutationDoneMsg{taskKey: taskKey, summary: fmt.Sprintf("已更新 %s 优先级 -> %s", taskKey, opt.Label), err: err}
		case PickerAssignee:
			patch := map[string]any{}
			if opt.Value == "" {
				patch["clearAssignee"] = true
			} else {
				patch["assigneePrincipalId"] = opt.Value
			}
			_, err := backend.PatchTask(ctx, taskKey, patch)
			return mutationDoneMsg{taskKey: taskKey, summary: fmt.Sprintf("已更新 %s 指派人 -> %s", taskKey, opt.Label), err: err}
		case PickerCycle:
			if detail != nil {
				for _, oldID := range detail.CycleIds {
					if opt.Value == "" || oldID.String() != opt.Value {
						if err := backend.RemoveTaskFromCycle(ctx, oldID, taskKey); err != nil {
							return mutationDoneMsg{taskKey: taskKey, err: err}
						}
					}
				}
			}
			if opt.Value != "" {
				cid, err := uuid.Parse(opt.Value)
				if err != nil {
					return mutationDoneMsg{taskKey: taskKey, err: err}
				}
				if err := backend.AddTaskToCycle(ctx, cid, taskKey); err != nil {
					return mutationDoneMsg{taskKey: taskKey, err: err}
				}
			}
			return mutationDoneMsg{taskKey: taskKey, summary: fmt.Sprintf("已更新 %s 周期 -> %s", taskKey, opt.Label)}
		}
		return nil
	}
}

func (m *Model) addCommentCmd(taskKey, content string) tea.Cmd {
	backend := m.backend
	return func() tea.Msg {
		_, err := backend.AddTaskComment(context.Background(), taskKey, content)
		return commentAddedMsg{taskKey: taskKey, err: err}
	}
}
