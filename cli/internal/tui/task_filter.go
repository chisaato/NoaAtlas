package tui

import (
	"fmt"
	"strings"

	"noa-atlas/cli/internal/api"
)

// BuildSidebarItems 按项目列表与已保存视图构造左侧导航栏条目。
func BuildSidebarItems(projects []api.ProjectResponse, views []api.SavedViewResponse) []SidebarItem {
	items := []SidebarItem{
		{Kind: SidebarAllTasks, Label: "全部任务"},
	}
	for _, p := range projects {
		id := p.Id
		prefix := p.Name
		if p.EffectivePrefix != nil && *p.EffectivePrefix != "" {
			prefix = *p.EffectivePrefix
		} else if p.KeyPrefix != nil && *p.KeyPrefix != "" {
			prefix = *p.KeyPrefix
		}
		items = append(items, SidebarItem{
			Kind:      SidebarProject,
			Label:     fmt.Sprintf("[%s] %s", prefix, p.Name),
			ProjectID: &id,
		})
	}
	for _, v := range views {
		items = append(items, SidebarItem{
			Kind:  SidebarView,
			Label: fmt.Sprintf("★ %s", v.Name),
			JQL:   v.Jql,
		})
	}
	return items
}

// FilterTasks 按关键字对任务列表做纯内存模糊过滤。
func FilterTasks(tasks []api.TaskListItemResponse, query string) []api.TaskListItemResponse {
	q := strings.ToLower(strings.TrimSpace(query))
	if q == "" {
		return tasks
	}
	out := make([]api.TaskListItemResponse, 0, len(tasks))
	for _, t := range tasks {
		hay := strings.ToLower(t.DisplayKey + " " + t.Title + " " + t.StateName)
		if t.AssigneeName != nil {
			hay += " " + strings.ToLower(*t.AssigneeName)
		}
		if FuzzyContains(hay, q) {
			out = append(out, t)
		}
	}
	return out
}

// FuzzyContains 支持连续子串匹配与顺序子序列模糊匹配。
func FuzzyContains(text, pattern string) bool {
	if strings.Contains(text, pattern) {
		return true
	}
	pr := []rune(pattern)
	if len(pr) == 0 {
		return true
	}
	pi := 0
	for _, r := range text {
		if r == pr[pi] {
			pi++
			if pi == len(pr) {
				return true
			}
		}
	}
	return false
}
