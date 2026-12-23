package tui

import (
	"context"
	"fmt"
	"strings"

	"github.com/charmbracelet/lipgloss"

	"noa-atlas/cli/internal/api"
)

func (m *Model) paneWidths() (sidebarW, listW, detailW int) {
	total := max(m.width, 40)
	if m.sidebarCollapsed {
		sidebarW = 0
		listW = max(24, total*2/5)
		detailW = max(20, total-listW)
		return
	}
	if total >= 110 {
		sidebarW = 24
		listW = 40
	} else if total >= 84 {
		sidebarW = 20
		listW = 30
	} else {
		sidebarW = 16
		listW = max(20, (total-sidebarW)/2)
	}
	detailW = max(20, total-sidebarW-listW)
	return
}

func (m *Model) bodyHeight() int {
	// 顶部标题栏 (1) + 状态消息行 (1) + 底部常驻快捷键栏 (1) + 额外输入框 (可选 2)
	reserved := 3
	if m.mode == ModeFilter || m.mode == ModeJQL || m.mode == ModeComment {
		reserved += 2
	}
	return max(6, m.height-reserved)
}

func (m *Model) resizeViewport() {
	_, _, detailW := m.paneWidths()
	innerW := max(10, detailW-4)
	innerH := max(4, m.bodyHeight()-4)
	m.detailView.Width = innerW
	m.detailView.Height = innerH
}

func (m *Model) refreshDetailContent() {
	if !m.detailReady {
		return
	}
	if m.selectedDetail == nil {
		m.detailView.SetContent(mutedStyle.Render("暂无选中任务。"))
		return
	}
	m.detailView.SetContent(m.renderTaskDetailText(m.selectedDetail))
}

func (m *Model) renderTaskDetailText(task *api.TaskDetailResponse) string {
	var b strings.Builder
	fmt.Fprintf(&b, "%s  %s\n", activePaneTitleStyle.Render(task.DisplayKey), task.Title)
	fmt.Fprintf(&b, "%s\n", strings.Repeat("─", max(10, m.detailView.Width)))

	state := "-"
	if task.StateName != nil && *task.StateName != "" {
		state = *task.StateName
	}
	assignee := "-"
	if task.AssigneeName != nil && *task.AssigneeName != "" {
		assignee = *task.AssigneeName
	}
	fmt.Fprintf(&b, "状态: %s   优先级: %s   指派: %s\n", state, task.Priority, assignee)
	if len(task.CycleIds) > 0 {
		fmt.Fprintf(&b, "周期: %d 个已关联\n", len(task.CycleIds))
	}

	if task.DescriptionMd != nil && strings.TrimSpace(*task.DescriptionMd) != "" {
		rendered := m.media.RenderMarkdown(context.Background(), strings.TrimSpace(*task.DescriptionMd))
		fmt.Fprintf(&b, "\n%s\n%s\n", groupTitleStyle.Render("描述"), rendered)
	} else {
		fmt.Fprintf(&b, "\n%s\n", mutedStyle.Render("（无描述正文）"))
	}

	var comments []api.TaskActivityResponse
	for _, a := range task.Activities {
		if a.Action == "comment" || a.Action == "commented" || (a.DetailMd != nil && strings.TrimSpace(*a.DetailMd) != "") {
			comments = append(comments, a)
		}
	}
	if len(comments) > 0 {
		fmt.Fprintf(&b, "\n%s\n", groupTitleStyle.Render(fmt.Sprintf("评论 (%d)", len(comments))))
		for _, c := range comments {
			ts := c.CreatedAt.Format("2006-01-02 15:04")
			body := ""
			if c.DetailMd != nil {
				body = m.media.RenderMarkdown(context.Background(), strings.TrimSpace(*c.DetailMd))
			}
			fmt.Fprintf(&b, "  [%s] %s: %s\n", ts, c.ActorName, body)
		}
	}
	return b.String()
}

// View 渲染完整 Bubbletea 终端界面（含底部常驻上下文快捷键提示栏与可选浮层）。
func (m Model) View() string {
	if m.quitting {
		return ""
	}

	header := m.renderHeader()
	bodyH := m.bodyHeight()
	sidebarW, listW, detailW := m.paneWidths()

	var main string
	switch m.mode {
	case ModeCheatSheet:
		main = m.renderCheatSheet(bodyH)
	case ModePicker:
		main = m.renderPickerModal(bodyH)
	default:
		panes := make([]string, 0, 3)
		if !m.sidebarCollapsed && sidebarW > 0 {
			panes = append(panes, m.renderSidebar(sidebarW, bodyH))
		}
		panes = append(panes, m.renderTaskList(listW, bodyH))
		panes = append(panes, m.renderDetailPane(detailW, bodyH))
		main = lipgloss.JoinHorizontal(lipgloss.Top, panes...)
	}

	parts := []string{header, main}
	switch m.mode {
	case ModeFilter:
		parts = append(parts, inputBarStyle.Width(m.width).Render("过滤 / "+m.filterInput.View()))
	case ModeJQL:
		parts = append(parts, inputBarStyle.Width(m.width).Render("JQL : "+m.jqlInput.View()))
	case ModeComment:
		parts = append(parts, inputBarStyle.Width(m.width).Render("评论 ("+m.currentTaskKey()+") : "+m.commentInput.View()))
	}

	parts = append(parts, m.renderStatusMessage())
	parts = append(parts, m.renderShortcutBar())
	return lipgloss.JoinVertical(lipgloss.Left, parts...)
}

func (m Model) renderHeader() string {
	profile := m.cfg.ProfileName
	if profile == "" {
		profile = "default"
	}
	scope := m.activeScope.Label
	if m.activeJQL != "" {
		scope += "  |  JQL: " + m.activeJQL
	}
	if m.filterText != "" {
		scope += "  |  过滤: " + m.filterText
	}
	title := fmt.Sprintf("NoaAtlas TUI  [%s]  ·  %s", profile, scope)
	return headerStyle.Width(m.width).Render(title)
}

func (m Model) renderSidebar(w, h int) string {
	style := paneStyle
	title := paneTitleStyle.Render("导航")
	if m.focus == FocusSidebar {
		style = activePaneStyle
		title = activePaneTitleStyle.Render("导航 *")
	}

	var b strings.Builder
	b.WriteString(title + "\n")
	innerW := max(4, w-4)
	for i, item := range m.sidebarItems {
		line := truncateText(item.Label, innerW)
		if i == m.sidebarIdx {
			b.WriteString(selectedItemStyle.Width(innerW).Render(line))
		} else {
			b.WriteString(normalItemStyle.Render(line))
		}
		if i < len(m.sidebarItems)-1 {
			b.WriteByte('\n')
		}
	}
	return style.Width(w - 2).Height(h - 2).Render(b.String())
}

func (m Model) renderTaskList(w, h int) string {
	style := paneStyle
	label := fmt.Sprintf("任务 (%d)", len(m.filteredTasks))
	title := paneTitleStyle.Render(label)
	if m.focus == FocusList {
		style = activePaneStyle
		title = activePaneTitleStyle.Render(label + " *")
	}

	var b strings.Builder
	b.WriteString(title + "\n")
	innerW := max(8, w-4)
	maxRows := max(1, h-4)

	if len(m.filteredTasks) == 0 {
		if m.loading {
			b.WriteString(mutedStyle.Render("正在加载任务..."))
		} else {
			b.WriteString(mutedStyle.Render("没有匹配的任务"))
		}
		return style.Width(w - 2).Height(h - 2).Render(b.String())
	}

	start := 0
	if m.taskIdx >= maxRows {
		start = m.taskIdx - maxRows + 1
	}
	end := min(len(m.filteredTasks), start+maxRows)

	for i := start; i < end; i++ {
		t := m.filteredTasks[i]
		badge := priorityBadge(string(t.Priority))
		raw := fmt.Sprintf("%s %s %s", badge, t.DisplayKey, t.Title)
		line := truncateText(raw, innerW)
		if i == m.taskIdx {
			b.WriteString(selectedItemStyle.Width(innerW).Render(line))
		} else {
			b.WriteString(normalItemStyle.Render(line))
		}
		if i < end-1 {
			b.WriteByte('\n')
		}
	}
	return style.Width(w - 2).Height(h - 2).Render(b.String())
}

func (m Model) renderDetailPane(w, h int) string {
	style := paneStyle
	title := paneTitleStyle.Render("详情与评论")
	if m.focus == FocusDetail {
		style = activePaneStyle
		title = activePaneTitleStyle.Render("详情与评论 *")
	}
	content := title + "\n" + m.detailView.View()
	return style.Width(w - 2).Height(h - 2).Render(content)
}

func (m Model) renderPickerModal(h int) string {
	var b strings.Builder
	fmt.Fprintf(&b, "%s  (%s)\n\n", modalTitleStyle.Render(m.pickerKind.Title()), m.currentTaskKey())
	b.WriteString("筛选: " + m.pickerInput.View() + "\n\n")

	if m.pickerLoading {
		b.WriteString(mutedStyle.Render("正在加载可选项..."))
	} else if len(m.pickerFiltered) == 0 {
		b.WriteString(mutedStyle.Render("没有匹配选项"))
	} else {
		maxRows := max(3, h-10)
		start := 0
		if m.pickerIdx >= maxRows {
			start = m.pickerIdx - maxRows + 1
		}
		end := min(len(m.pickerFiltered), start+maxRows)
		for i := start; i < end; i++ {
			opt := m.pickerFiltered[i]
			if i == m.pickerIdx {
				b.WriteString(selectedItemStyle.Render("▸ " + opt.Label))
			} else {
				b.WriteString(normalItemStyle.Render("  " + opt.Label))
			}
			b.WriteByte('\n')
		}
	}
	b.WriteString("\n" + mutedStyle.Render("Enter 确认  ·  Esc 取消"))
	box := modalStyle.Width(min(64, max(32, m.width-8))).Render(b.String())
	return lipgloss.Place(m.width, h, lipgloss.Center, lipgloss.Center, box)
}

func (m Model) renderCheatSheet(h int) string {
	var b strings.Builder
	b.WriteString(modalTitleStyle.Render("NoaAtlas TUI — 快捷键 Cheat Sheet") + "\n")
	b.WriteString(mutedStyle.Render("按 Esc / q / ? / F1 关闭此浮层") + "\n\n")

	for _, g := range CheatSheetGroups() {
		b.WriteString(groupTitleStyle.Render(g.Title) + "\n")
		for _, item := range g.Items {
			fmt.Fprintf(&b, "  %-26s %s\n", keyBadgeStyle.Render(item.Key), item.Desc)
		}
		b.WriteByte('\n')
	}

	box := modalStyle.Width(min(78, max(40, m.width-6))).Render(strings.TrimRight(b.String(), "\n"))
	return lipgloss.Place(m.width, h, lipgloss.Center, lipgloss.Center, box)
}

func (m Model) renderStatusMessage() string {
	if m.statusIsErr {
		return statusErrStyle.Width(m.width).Render("ERR: " + m.statusText)
	}
	return statusMsgStyle.Width(m.width).Render(m.statusText)
}

func (m Model) renderShortcutBar() string {
	hints := formatHints(ContextHints(m.focus, m.mode))
	return shortcutBarStyle.Width(m.width).Render(hints)
}

func truncateText(s string, maxLen int) string {
	if maxLen <= 0 {
		return ""
	}
	r := []rune(s)
	if len(r) <= maxLen {
		return s
	}
	if maxLen <= 1 {
		return string(r[:maxLen])
	}
	return string(r[:maxLen-1]) + "…"
}
