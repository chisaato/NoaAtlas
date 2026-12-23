package tui

import (
	"context"
	"fmt"
	"strings"

	"github.com/charmbracelet/bubbles/textinput"
	"github.com/charmbracelet/bubbles/viewport"
	tea "github.com/charmbracelet/bubbletea"
	"github.com/google/uuid"

	"noa-atlas/cli/internal/api"
	"noa-atlas/cli/internal/media"
)

// Model 实现 NoaAtlas 的全屏交互 Bubbletea TUI 状态机。
type Model struct {
	cfg     Config
	backend Backend
	media   *media.Renderer

	width  int
	height int

	focus            FocusArea
	mode             Mode
	sidebarCollapsed bool

	// 侧栏数据与光标
	projects     []api.ProjectResponse
	views        []api.SavedViewResponse
	sidebarItems []SidebarItem
	sidebarIdx   int
	activeScope  SidebarItem

	// 任务列表数据与过滤
	tasks         []api.TaskListItemResponse
	filteredTasks []api.TaskListItemResponse
	taskIdx       int
	filterText    string
	activeJQL     string

	// 右侧详情预览
	selectedDetail *api.TaskDetailResponse
	detailView     viewport.Model
	detailReady    bool

	// 输入框
	filterInput  textinput.Model
	jqlInput     textinput.Model
	commentInput textinput.Model
	pickerInput  textinput.Model

	// 内联字段选择器
	pickerKind     PickerKind
	pickerOptions  []PickerOption
	pickerFiltered []PickerOption
	pickerIdx      int
	pickerLoading  bool

	// 状态消息（独立于底部常驻快捷键栏）
	statusText  string
	statusIsErr bool
	loading     bool
	quitting    bool
}

// NewModel 初始化 Bubbletea TUI 模型。
func NewModel(cfg Config) Model {
	renderer := cfg.MediaRenderer
	if renderer == nil {
		renderer = media.NewRenderer(media.Options{Enabled: false})
	}

	width := cfg.Width
	if width <= 0 {
		width = 120
	}
	height := cfg.Height
	if height <= 0 {
		height = 32
	}

	fi := textinput.New()
	fi.Placeholder = "输入关键字实时过滤..."
	fi.CharLimit = 128

	ji := textinput.New()
	ji.Placeholder = "例: state = Active AND priority = High"
	ji.CharLimit = 512

	ci := textinput.New()
	ci.Placeholder = "输入评论内容后按 Enter 提交..."
	ci.CharLimit = 2000

	pi := textinput.New()
	pi.Placeholder = "输入关键字筛选选项..."
	pi.CharLimit = 128

	allItem := SidebarItem{Kind: SidebarAllTasks, Label: "全部任务"}
	m := Model{
		cfg:          cfg,
		backend:      cfg.Backend,
		media:        renderer,
		width:        width,
		height:       height,
		focus:        FocusList,
		mode:         ModeNormal,
		sidebarItems: []SidebarItem{allItem},
		activeScope:  allItem,
		filterInput:  fi,
		jqlInput:     ji,
		commentInput: ci,
		pickerInput:  pi,
		detailView:   viewport.New(40, 20),
		detailReady:  true,
		loading:      cfg.Backend != nil,
		statusText:   "按 ? 或 F1 查看完整快捷键 Cheat Sheet",
	}
	m.resizeViewport()
	return m
}

// Focus 返回当前焦点区域（供测试与外部观察）。
func (m Model) Focus() FocusArea { return m.focus }

// Mode 返回当前交互模式（供测试与外部观察）。
func (m Model) Mode() Mode { return m.mode }

// Init 启动时并行拉取侧栏项目/视图与初始任务列表。
func (m Model) Init() tea.Cmd {
	if m.backend == nil {
		return nil
	}
	return tea.Batch(
		m.loadSidebarCmd(),
		m.loadTasksCmd(m.activeScope, m.activeJQL),
	)
}

// Update 处理终端输入、窗口大小变化与异步 API 消息。
func (m Model) Update(msg tea.Msg) (tea.Model, tea.Cmd) {
	switch msg := msg.(type) {
	case tea.WindowSizeMsg:
		m.width = msg.Width
		m.height = msg.Height
		if m.width < 72 && !m.sidebarCollapsed {
			m.sidebarCollapsed = true
		}
		m.resizeViewport()
		m.refreshDetailContent()
		return m, nil

	case sidebarLoadedMsg:
		if msg.err != nil {
			m.setError(fmt.Sprintf("加载侧栏失败: %v", msg.err))
			return m, nil
		}
		m.projects = msg.projects
		m.views = msg.views
		m.rebuildSidebarItems()
		return m, nil

	case tasksLoadedMsg:
		m.loading = false
		if msg.err != nil {
			m.setError(fmt.Sprintf("加载任务失败: %v", msg.err))
			return m, nil
		}
		m.tasks = msg.tasks
		m.activeJQL = msg.jql
		m.applyFilter()
		m.setInfo(fmt.Sprintf("已加载 %d 条任务", len(m.tasks)))
		if len(m.filteredTasks) > 0 {
			if m.taskIdx >= len(m.filteredTasks) {
				m.taskIdx = len(m.filteredTasks) - 1
			}
			return m, m.loadTaskDetailCmd(m.filteredTasks[m.taskIdx].DisplayKey)
		}
		m.selectedDetail = nil
		m.refreshDetailContent()
		return m, nil

	case taskDetailLoadedMsg:
		if msg.err != nil {
			m.setError(fmt.Sprintf("加载任务详情失败: %v", msg.err))
			return m, nil
		}
		m.selectedDetail = msg.task
		m.refreshDetailContent()
		return m, nil

	case pickerOptionsLoadedMsg:
		m.pickerLoading = false
		if msg.err != nil {
			m.mode = ModeNormal
			m.pickerInput.Blur()
			m.setError(fmt.Sprintf("加载选项失败: %v", msg.err))
			return m, nil
		}
		m.pickerKind = msg.kind
		m.pickerOptions = msg.options
		m.filterPickerOptions()
		m.pickerIdx = 0
		return m, nil

	case mutationDoneMsg:
		if msg.err != nil {
			m.setError(fmt.Sprintf("更新失败: %v", msg.err))
			return m, nil
		}
		m.notifyWrite("tasks")
		m.setInfo(msg.summary)
		return m, tea.Batch(
			m.loadTasksCmd(m.activeScope, m.activeJQL),
			m.loadTaskDetailCmd(msg.taskKey),
		)

	case commentAddedMsg:
		if msg.err != nil {
			m.setError(fmt.Sprintf("发表评论失败: %v", msg.err))
			return m, nil
		}
		m.notifyWrite("tasks")
		m.setInfo(fmt.Sprintf("已评论 %s", msg.taskKey))
		return m, m.loadTaskDetailCmd(msg.taskKey)

	case editorExitedMsg:
		return m, submitEditorDraftCmd(m.backend, msg)

	case editorSubmitDoneMsg:
		if msg.err != nil {
			m.setError(msg.err.Error())
			return m, nil
		}
		if !msg.changed {
			m.setInfo(fmt.Sprintf("No changes for %s", msg.taskKey))
			return m, nil
		}
		m.notifyWrite("tasks")
		m.setInfo(fmt.Sprintf("已保存 %s", msg.taskKey))
		return m, tea.Batch(
			m.loadTasksCmd(m.activeScope, m.activeJQL),
			m.loadTaskDetailCmd(msg.taskKey),
		)

	case statusMsg:
		if msg.isErr {
			m.setError(msg.text)
		} else {
			m.setInfo(msg.text)
		}
		return m, nil

	case tea.KeyMsg:
		return m.handleKey(msg)
	}

	return m, nil
}

func (m Model) handleKey(msg tea.KeyMsg) (tea.Model, tea.Cmd) {
	key := msg.String()

	// 全局 F1 随时切换 Cheat Sheet
	if key == "f1" {
		if m.mode == ModeCheatSheet {
			m.mode = ModeNormal
		} else {
			m.mode = ModeCheatSheet
		}
		return m, nil
	}

	// Cheat Sheet 浮层优先捕获退出键
	if m.mode == ModeCheatSheet {
		switch key {
		case "esc", "q", "?", "f1", "ctrl+c":
			m.mode = ModeNormal
		}
		return m, nil
	}

	// Ctrl+C 随时安全退出
	if key == "ctrl+c" {
		m.quitting = true
		return m, tea.Quit
	}

	// 各类输入/弹窗模式
	switch m.mode {
	case ModeFilter:
		return m.handleFilterKey(msg)
	case ModeJQL:
		return m.handleJQLKey(msg)
	case ModePicker:
		return m.handlePickerKey(msg)
	case ModeComment:
		return m.handleCommentKey(msg)
	}

	// 常规浏览模式全局快捷键
	switch key {
	case "?":
		m.mode = ModeCheatSheet
		return m, nil
	case "q":
		m.quitting = true
		return m, tea.Quit
	case "[":
		m.sidebarCollapsed = !m.sidebarCollapsed
		if m.sidebarCollapsed && m.focus == FocusSidebar {
			m.focus = FocusList
		}
		m.resizeViewport()
		m.refreshDetailContent()
		return m, nil
	case "tab":
		m.focusNext()
		return m, nil
	case "shift+tab":
		m.focusPrev()
		return m, nil
	case "h", "left":
		m.focusPrev()
		return m, nil
	case "l", "right":
		m.focusNext()
		return m, nil
	case "/":
		m.mode = ModeFilter
		m.filterInput.SetValue(m.filterText)
		m.filterInput.Focus()
		return m, textinput.Blink
	case "J", ":":
		m.mode = ModeJQL
		m.jqlInput.SetValue(m.activeJQL)
		m.jqlInput.Focus()
		return m, textinput.Blink
	case "r":
		m.loading = true
		m.setInfo("正在刷新...")
		cmds := []tea.Cmd{
			m.loadSidebarCmd(),
			m.loadTasksCmd(m.activeScope, m.activeJQL),
		}
		if cur := m.currentTaskKey(); cur != "" {
			cmds = append(cmds, m.loadTaskDetailCmd(cur))
		}
		return m, tea.Batch(cmds...)
	}

	// 任务级快捷操作（在 List / Detail 焦点均可用）
	if m.focus == FocusList || m.focus == FocusDetail {
		switch key {
		case "s":
			return m.openPicker(PickerState)
		case "p":
			return m.openPicker(PickerPriority)
		case "a":
			return m.openPicker(PickerAssignee)
		case "c":
			return m.openPicker(PickerCycle)
		case "m":
			if m.currentTaskKey() == "" {
				m.setError("请先选择一条任务")
				return m, nil
			}
			m.mode = ModeComment
			m.commentInput.SetValue("")
			m.commentInput.Focus()
			return m, textinput.Blink
		case "e":
			if m.selectedDetail == nil {
				m.setError("请先选择一条任务并等待详情加载完成")
				return m, nil
			}
			return m, prepareEditorCmd(m.backend, m.selectedDetail, m.cfg.EditorCommand)
		}
	}

	// 焦点区域导航
	switch m.focus {
	case FocusSidebar:
		switch key {
		case "j", "down":
			if m.sidebarIdx < len(m.sidebarItems)-1 {
				m.sidebarIdx++
			}
		case "k", "up":
			if m.sidebarIdx > 0 {
				m.sidebarIdx--
			}
		case "enter":
			if m.sidebarIdx >= 0 && m.sidebarIdx < len(m.sidebarItems) {
				m.activeScope = m.sidebarItems[m.sidebarIdx]
				m.activeJQL = m.activeScope.JQL
				m.focus = FocusList
				m.loading = true
				return m, m.loadTasksCmd(m.activeScope, m.activeJQL)
			}
		}

	case FocusList:
		switch key {
		case "j", "down":
			if m.taskIdx < len(m.filteredTasks)-1 {
				m.taskIdx++
				return m, m.loadTaskDetailCmd(m.filteredTasks[m.taskIdx].DisplayKey)
			}
		case "k", "up":
			if m.taskIdx > 0 {
				m.taskIdx--
				return m, m.loadTaskDetailCmd(m.filteredTasks[m.taskIdx].DisplayKey)
			}
		case "enter":
			if len(m.filteredTasks) > 0 {
				m.focus = FocusDetail
				return m, m.loadTaskDetailCmd(m.filteredTasks[m.taskIdx].DisplayKey)
			}
		}

	case FocusDetail:
		var cmd tea.Cmd
		switch key {
		case "j", "down":
			m.detailView.ScrollDown(1)
			return m, nil
		case "k", "up":
			m.detailView.ScrollUp(1)
			return m, nil
		case "pgdown", "f":
			m.detailView.HalfPageDown()
			return m, nil
		case "pgup", "b":
			m.detailView.HalfPageUp()
			return m, nil
		default:
			m.detailView, cmd = m.detailView.Update(msg)
			return m, cmd
		}
	}

	return m, nil
}

func (m Model) handleFilterKey(msg tea.KeyMsg) (tea.Model, tea.Cmd) {
	switch msg.String() {
	case "esc":
		m.filterText = ""
		m.filterInput.SetValue("")
		m.filterInput.Blur()
		m.mode = ModeNormal
		m.applyFilter()
		m.setInfo("已清除过滤")
		return m, nil
	case "enter":
		m.filterText = m.filterInput.Value()
		m.filterInput.Blur()
		m.mode = ModeNormal
		m.applyFilter()
		if len(m.filteredTasks) > 0 {
			return m, m.loadTaskDetailCmd(m.filteredTasks[m.taskIdx].DisplayKey)
		}
		return m, nil
	}

	var cmd tea.Cmd
	m.filterInput, cmd = m.filterInput.Update(msg)
	m.filterText = m.filterInput.Value()
	m.applyFilter()
	return m, cmd
}

func (m Model) handleJQLKey(msg tea.KeyMsg) (tea.Model, tea.Cmd) {
	switch msg.String() {
	case "esc":
		m.jqlInput.Blur()
		m.mode = ModeNormal
		return m, nil
	case "enter":
		query := strings.TrimSpace(m.jqlInput.Value())
		m.jqlInput.Blur()
		m.mode = ModeNormal
		m.activeJQL = query
		m.loading = true
		m.setInfo(fmt.Sprintf("正在按 JQL 查询: %s", query))
		return m, m.loadTasksCmd(m.activeScope, query)
	}

	var cmd tea.Cmd
	m.jqlInput, cmd = m.jqlInput.Update(msg)
	return m, cmd
}

func (m Model) handlePickerKey(msg tea.KeyMsg) (tea.Model, tea.Cmd) {
	switch msg.String() {
	case "esc":
		m.pickerInput.Blur()
		m.mode = ModeNormal
		return m, nil
	case "down", "ctrl+n":
		if m.pickerIdx < len(m.pickerFiltered)-1 {
			m.pickerIdx++
		}
		return m, nil
	case "up", "ctrl+p":
		if m.pickerIdx > 0 {
			m.pickerIdx--
		}
		return m, nil
	case "enter":
		if m.pickerLoading || len(m.pickerFiltered) == 0 || m.pickerIdx >= len(m.pickerFiltered) {
			m.pickerInput.Blur()
			m.mode = ModeNormal
			return m, nil
		}
		selected := m.pickerFiltered[m.pickerIdx]
		kind := m.pickerKind
		taskKey := m.currentTaskKey()
		m.pickerInput.Blur()
		m.mode = ModeNormal
		return m, m.applyPickerCmd(kind, taskKey, selected)
	}

	// 未处于文本输入时支持 j/k 快速移动
	if m.pickerInput.Value() == "" {
		switch msg.String() {
		case "j":
			if m.pickerIdx < len(m.pickerFiltered)-1 {
				m.pickerIdx++
			}
			return m, nil
		case "k":
			if m.pickerIdx > 0 {
				m.pickerIdx--
			}
			return m, nil
		}
	}

	var cmd tea.Cmd
	m.pickerInput, cmd = m.pickerInput.Update(msg)
	m.filterPickerOptions()
	m.pickerIdx = 0
	return m, cmd
}

func (m Model) handleCommentKey(msg tea.KeyMsg) (tea.Model, tea.Cmd) {
	switch msg.String() {
	case "esc":
		m.commentInput.Blur()
		m.mode = ModeNormal
		return m, nil
	case "enter":
		text := strings.TrimSpace(m.commentInput.Value())
		taskKey := m.currentTaskKey()
		m.commentInput.Blur()
		m.mode = ModeNormal
		if text == "" {
			m.setError("评论内容不能为空")
			return m, nil
		}
		return m, m.addCommentCmd(taskKey, text)
	}

	var cmd tea.Cmd
	m.commentInput, cmd = m.commentInput.Update(msg)
	return m, cmd
}

func (m Model) openPicker(kind PickerKind) (tea.Model, tea.Cmd) {
	if m.currentTaskKey() == "" {
		m.setError("请先选择一条任务")
		return m, nil
	}
	m.mode = ModePicker
	m.pickerKind = kind
	m.pickerInput.SetValue("")
	m.pickerInput.Focus()
	m.pickerIdx = 0

	if kind == PickerPriority {
		m.pickerLoading = false
		m.pickerOptions = []PickerOption{
			{Label: "Urgent", Value: "Urgent"},
			{Label: "High", Value: "High"},
			{Label: "Medium", Value: "Medium"},
			{Label: "Low", Value: "Low"},
			{Label: "None", Value: "None"},
		}
		m.filterPickerOptions()
		return m, textinput.Blink
	}

	m.pickerLoading = true
	m.pickerOptions = nil
	m.pickerFiltered = nil
	return m, tea.Batch(textinput.Blink, m.loadPickerOptionsCmd(kind))
}

func (m *Model) focusNext() {
	if m.sidebarCollapsed {
		if m.focus == FocusList {
			m.focus = FocusDetail
		} else {
			m.focus = FocusList
		}
		return
	}
	m.focus = (m.focus + 1) % 3
}

func (m *Model) focusPrev() {
	if m.sidebarCollapsed {
		if m.focus == FocusDetail {
			m.focus = FocusList
		} else {
			m.focus = FocusDetail
		}
		return
	}
	m.focus = (m.focus + 2) % 3
}

func (m *Model) rebuildSidebarItems() {
	items := []SidebarItem{
		{Kind: SidebarAllTasks, Label: "全部任务"},
	}
	for _, p := range m.projects {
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
	for _, v := range m.views {
		items = append(items, SidebarItem{
			Kind:  SidebarView,
			Label: fmt.Sprintf("★ %s", v.Name),
			JQL:   v.Jql,
		})
	}
	m.sidebarItems = items
	if m.sidebarIdx >= len(m.sidebarItems) {
		m.sidebarIdx = 0
	}
}

func (m *Model) applyFilter() {
	q := strings.ToLower(strings.TrimSpace(m.filterText))
	if q == "" {
		m.filteredTasks = m.tasks
	} else {
		var out []api.TaskListItemResponse
		for _, t := range m.tasks {
			hay := strings.ToLower(t.DisplayKey + " " + t.Title + " " + t.StateName)
			if t.AssigneeName != nil {
				hay += " " + strings.ToLower(*t.AssigneeName)
			}
			if fuzzyContains(hay, q) {
				out = append(out, t)
			}
		}
		m.filteredTasks = out
	}
	if m.taskIdx >= len(m.filteredTasks) {
		m.taskIdx = max(0, len(m.filteredTasks)-1)
	}
}

func (m *Model) filterPickerOptions() {
	q := strings.ToLower(strings.TrimSpace(m.pickerInput.Value()))
	if q == "" {
		m.pickerFiltered = m.pickerOptions
		return
	}
	var out []PickerOption
	for _, opt := range m.pickerOptions {
		if fuzzyContains(strings.ToLower(opt.Label+" "+opt.Value), q) {
			out = append(out, opt)
		}
	}
	m.pickerFiltered = out
}

func fuzzyContains(text, pattern string) bool {
	if strings.Contains(text, pattern) {
		return true
	}
	pr := []rune(pattern)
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

func (m Model) currentTaskKey() string {
	if m.taskIdx >= 0 && m.taskIdx < len(m.filteredTasks) {
		return m.filteredTasks[m.taskIdx].DisplayKey
	}
	if m.selectedDetail != nil {
		return m.selectedDetail.DisplayKey
	}
	return ""
}

func (m *Model) setInfo(text string) {
	m.statusText = text
	m.statusIsErr = false
}

func (m *Model) setError(text string) {
	m.statusText = text
	m.statusIsErr = true
}

func (m *Model) notifyWrite(resource string) {
	if m.cfg.OnWrite != nil {
		m.cfg.OnWrite(resource)
	}
}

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
