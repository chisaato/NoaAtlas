package tui

import (
	"context"
	"errors"
	"os"
	"strings"
	"testing"
	"time"

	tea "github.com/charmbracelet/bubbletea"
	"github.com/google/uuid"
	openapi_types "github.com/oapi-codegen/runtime/types"

	"noa-atlas/cli/internal/api"
	"noa-atlas/cli/internal/media"
	"noa-atlas/cli/internal/taskdoc"
)

type fakeBackend struct {
	projects   []api.ProjectResponse
	views      []api.SavedViewResponse
	tasks      []api.TaskListItemResponse
	detail     *api.TaskDetailResponse
	principals []api.PrincipalItemResponse
	cycles     []api.CycleResponse

	lastListParams *api.ListTasksParams
	lastPatchKey   string
	lastPatchBody  map[string]any
	lastCommentKey string
	lastComment    string
	addedCycleID   openapi_types.UUID
	removedCycleID openapi_types.UUID
	diffCalls      int
	diffErr        error
}

func (f *fakeBackend) ListProjects(_ context.Context) ([]api.ProjectResponse, error) {
	return f.projects, nil
}

func (f *fakeBackend) ListViews(_ context.Context) ([]api.SavedViewResponse, error) {
	return f.views, nil
}

func (f *fakeBackend) ListTasks(_ context.Context, params *api.ListTasksParams) ([]api.TaskListItemResponse, error) {
	f.lastListParams = params
	return f.tasks, nil
}

func (f *fakeBackend) GetTask(_ context.Context, _ string) (*api.TaskDetailResponse, error) {
	return f.detail, nil
}

func (f *fakeBackend) ListPrincipals(_ context.Context) ([]api.PrincipalItemResponse, error) {
	return f.principals, nil
}

func (f *fakeBackend) ListCycles(_ context.Context) ([]api.CycleResponse, error) {
	return f.cycles, nil
}

func (f *fakeBackend) PatchTask(_ context.Context, key string, patch map[string]any) (*api.TaskDetailResponse, error) {
	f.lastPatchKey = key
	f.lastPatchBody = patch
	return f.detail, nil
}

func (f *fakeBackend) AddTaskToCycle(_ context.Context, cycleID openapi_types.UUID, _ string) error {
	f.addedCycleID = cycleID
	return nil
}

func (f *fakeBackend) RemoveTaskFromCycle(_ context.Context, cycleID openapi_types.UUID, _ string) error {
	f.removedCycleID = cycleID
	return nil
}

func (f *fakeBackend) AddTaskComment(_ context.Context, key string, content string) (*api.TaskCommentResponse, error) {
	f.lastCommentKey = key
	f.lastComment = content
	return &api.TaskCommentResponse{}, nil
}

func (f *fakeBackend) TaskToDoc(_ context.Context, task *api.TaskDetailResponse) taskdoc.Document {
	desc := ""
	if task.DescriptionMd != nil {
		desc = *task.DescriptionMd
	}
	state := ""
	if task.StateName != nil {
		state = *task.StateName
	}
	return taskdoc.Document{
		Key:      task.DisplayKey,
		Title:    task.Title,
		State:    state,
		Priority: string(task.Priority),
		Body:     desc,
	}
}

func (f *fakeBackend) ApplyTaskDiff(_ context.Context, task *api.TaskDetailResponse, _ taskdoc.FieldDiff) (*api.TaskDetailResponse, bool, error) {
	f.diffCalls++
	if f.diffErr != nil {
		return nil, false, f.diffErr
	}
	return task, true, nil
}

func strPtr(s string) *string { return &s }

func newSeededModel(t *testing.T) (Model, *fakeBackend, *[]string) {
	t.Helper()
	projID := uuid.MustParse("11111111-1111-1111-1111-111111111111")
	stateOpenID := uuid.MustParse("22222222-2222-2222-2222-222222222222")
	stateDoneID := uuid.MustParse("33333333-3333-3333-3333-333333333333")
	userID := uuid.MustParse("44444444-4444-4444-4444-444444444444")
	cycleID := uuid.MustParse("55555555-5555-5555-5555-555555555555")

	fb := &fakeBackend{
		projects: []api.ProjectResponse{
			{
				Id:              projID,
				Name:            "Atlas",
				EffectivePrefix: strPtr("ATL"),
				EffectiveWorkflow: api.ProjectWorkflowSummaryResponse{
					States: []api.ProjectWorkflowStateResponse{
						{Id: stateOpenID, Name: "Todo", Category: api.Open},
						{Id: stateDoneID, Name: "Done", Category: api.Closed},
					},
				},
			},
		},
		views: []api.SavedViewResponse{
			{Name: "My Active", Jql: "state = Active"},
		},
		tasks: []api.TaskListItemResponse{
			{DisplayKey: "ATL-1", Title: "Implement TUI", StateName: "Todo", Priority: api.TaskPriorityHigh, ProjectId: projID},
			{DisplayKey: "ATL-2", Title: "Fix Kitty fallback", StateName: "Done", Priority: api.TaskPriorityLow, ProjectId: projID},
		},
		detail: &api.TaskDetailResponse{
			DisplayKey:    "ATL-1",
			Title:         "Implement TUI",
			ProjectId:     projID,
			StateName:     strPtr("Todo"),
			Priority:      api.TaskPriorityHigh,
			DescriptionMd: strPtr("Preview screenshot:\n![Diagram](https://example.com/diagram.png)"),
			Activities: []api.TaskActivityResponse{
				{
					Action:    "COMMENTED",
					ActorName: "alice",
					DetailMd:  strPtr("Looks good!"),
					CreatedAt: time.Date(2026, 12, 24, 9, 0, 0, 0, time.UTC),
				},
				{
					Action:    "STATE_CHANGED",
					ActorName: "alice",
					DetailMd:  strPtr("Non-comment detail"),
					CreatedAt: time.Date(2026, 12, 24, 9, 5, 0, 0, time.UTC),
				},
			},
		},
		principals: []api.PrincipalItemResponse{
			{Id: userID, DisplayName: "Alice"},
		},
		cycles: []api.CycleResponse{
			{Id: cycleID, Name: "Sprint 1"},
		},
	}

	var writes []string
	m := NewModel(Config{
		Backend:       fb,
		ProfileName:   "test",
		MediaRenderer: media.NewRenderer(media.Options{Enabled: false}),
		Width:         120,
		Height:        36,
		OnWrite: func(res string) {
			writes = append(writes, res)
		},
	})

	// 载入初始数据
	next, _ := m.Update(sidebarLoadedMsg{projects: fb.projects, views: fb.views})
	m = next.(Model)
	next, _ = m.Update(tasksLoadedMsg{tasks: fb.tasks})
	m = next.(Model)
	next, _ = m.Update(taskDetailLoadedMsg{task: fb.detail})
	m = next.(Model)
	return m, fb, &writes
}

func keyMsg(k string) tea.KeyMsg {
	switch k {
	case "tab":
		return tea.KeyMsg{Type: tea.KeyTab}
	case "shift+tab":
		return tea.KeyMsg{Type: tea.KeyShiftTab}
	case "enter":
		return tea.KeyMsg{Type: tea.KeyEnter}
	case "esc":
		return tea.KeyMsg{Type: tea.KeyEsc}
	case "f1":
		return tea.KeyMsg{Type: tea.KeyF1}
	default:
		return tea.KeyMsg{Type: tea.KeyRunes, Runes: []rune(k)}
	}
}

func TestFocusSwitchAndContextualStatusBar(t *testing.T) {
	m, _, _ := newSeededModel(t)

	if m.Focus() != FocusList {
		t.Fatalf("expected initial focus FocusList, got %v", m.Focus())
	}
	listView := m.View()
	if !strings.Contains(listView, "过滤") || !strings.Contains(listView, "详情") {
		t.Fatalf("expected List shortcut bar hints, got:\n%s", listView)
	}

	// Tab -> Detail
	next, _ := m.Update(keyMsg("tab"))
	m = next.(Model)
	if m.Focus() != FocusDetail {
		t.Fatalf("expected focus FocusDetail after Tab, got %v", m.Focus())
	}
	detailView := m.View()
	if !strings.Contains(detailView, "滚动") || !strings.Contains(detailView, "返回列表") {
		t.Fatalf("expected Detail shortcut bar hints, got:\n%s", detailView)
	}

	// Tab -> Sidebar
	next, _ = m.Update(keyMsg("tab"))
	m = next.(Model)
	if m.Focus() != FocusSidebar {
		t.Fatalf("expected focus FocusSidebar after second Tab, got %v", m.Focus())
	}
	sidebarView := m.View()
	if !strings.Contains(sidebarView, "切换") || !strings.Contains(sidebarView, "任务栏") {
		t.Fatalf("expected Sidebar shortcut bar hints, got:\n%s", sidebarView)
	}

	// Shift+Tab -> Detail
	next, _ = m.Update(keyMsg("shift+tab"))
	m = next.(Model)
	if m.Focus() != FocusDetail {
		t.Fatalf("expected focus FocusDetail after Shift+Tab, got %v", m.Focus())
	}

	// h -> List
	next, _ = m.Update(keyMsg("h"))
	m = next.(Model)
	if m.Focus() != FocusList {
		t.Fatalf("expected focus FocusList after h, got %v", m.Focus())
	}
}

func TestCheatSheetToggleWithQuestionAndF1(t *testing.T) {
	m, _, _ := newSeededModel(t)

	// ? 打开
	next, _ := m.Update(keyMsg("?"))
	m = next.(Model)
	if m.Mode() != ModeCheatSheet {
		t.Fatalf("expected ModeCheatSheet after '?', got %v", m.Mode())
	}
	view := m.View()
	for _, want := range []string{"Cheat Sheet", "导航与视图", "搜索与查询", "任务编辑", "帮助", "Esc / q / ? / F1"} {
		if !strings.Contains(view, want) {
			t.Fatalf("Cheat Sheet missing %q", want)
		}
	}

	// ? 关闭
	next, _ = m.Update(keyMsg("?"))
	m = next.(Model)
	if m.Mode() != ModeNormal {
		t.Fatalf("expected ModeNormal after second '?', got %v", m.Mode())
	}

	// F1 打开，Esc 关闭
	next, _ = m.Update(keyMsg("f1"))
	m = next.(Model)
	if m.Mode() != ModeCheatSheet {
		t.Fatalf("expected ModeCheatSheet after F1, got %v", m.Mode())
	}
	next, _ = m.Update(keyMsg("esc"))
	m = next.(Model)
	if m.Mode() != ModeNormal {
		t.Fatalf("expected ModeNormal after Esc, got %v", m.Mode())
	}

	// F1 打开，q 关闭（不退出程序）
	next, _ = m.Update(keyMsg("f1"))
	m = next.(Model)
	next, cmd := m.Update(keyMsg("q"))
	m = next.(Model)
	if m.Mode() != ModeNormal || m.quitting || cmd != nil {
		t.Fatalf("expected 'q' inside Cheat Sheet to close overlay without quitting")
	}
}

func TestFilterAndJQLQueryFlow(t *testing.T) {
	m, fb, _ := newSeededModel(t)

	// '/' 打开实时过滤
	next, _ := m.Update(keyMsg("/"))
	m = next.(Model)
	if m.Mode() != ModeFilter {
		t.Fatalf("expected ModeFilter, got %v", m.Mode())
	}
	for _, r := range "kitty" {
		next, _ = m.Update(tea.KeyMsg{Type: tea.KeyRunes, Runes: []rune{r}})
		m = next.(Model)
	}
	if len(m.filteredTasks) != 1 || m.filteredTasks[0].DisplayKey != "ATL-2" {
		t.Fatalf("expected filtered tasks [ATL-2], got %+v", m.filteredTasks)
	}

	// Esc 清除过滤
	next, _ = m.Update(keyMsg("esc"))
	m = next.(Model)
	if m.Mode() != ModeNormal || len(m.filteredTasks) != 2 {
		t.Fatalf("expected filter cleared on Esc, mode=%v len=%d", m.Mode(), len(m.filteredTasks))
	}

	// 'J' 打开 JQL 输入栏并回车触发查询
	next, _ = m.Update(keyMsg("J"))
	m = next.(Model)
	if m.Mode() != ModeJQL {
		t.Fatalf("expected ModeJQL, got %v", m.Mode())
	}
	for _, r := range "priority = High" {
		next, _ = m.Update(tea.KeyMsg{Type: tea.KeyRunes, Runes: []rune{r}})
		m = next.(Model)
	}
	next, cmd := m.Update(keyMsg("enter"))
	m = next.(Model)
	if m.Mode() != ModeNormal {
		t.Fatalf("expected ModeNormal after JQL Enter, got %v", m.Mode())
	}
	if cmd == nil {
		t.Fatalf("expected JQL Enter to return fetch command")
	}
	_ = cmd()
	if fb.lastListParams == nil || fb.lastListParams.Jql == nil || *fb.lastListParams.Jql != "priority = High" {
		t.Fatalf("expected ListTasks called with Jql='priority = High', got %+v", fb.lastListParams)
	}
}

func TestPickersAndCommentTriggerBackendAndWriteHook(t *testing.T) {
	m, fb, writes := newSeededModel(t)

	// 'p' 优先级选择器（同步选项）
	next, _ := m.Update(keyMsg("p"))
	m = next.(Model)
	if m.Mode() != ModePicker || m.pickerKind != PickerPriority {
		t.Fatalf("expected priority picker, got mode=%v kind=%v", m.Mode(), m.pickerKind)
	}
	// 默认第一项 Urgent，回车确认
	next, cmd := m.Update(keyMsg("enter"))
	m = next.(Model)
	if cmd == nil {
		t.Fatalf("expected picker confirm cmd")
	}
	resMsg := cmd()
	if fb.lastPatchKey != "ATL-1" || fb.lastPatchBody["priority"] != "Urgent" {
		t.Fatalf("unexpected patch call: key=%s body=%+v", fb.lastPatchKey, fb.lastPatchBody)
	}
	next, _ = m.Update(resMsg)
	m = next.(Model)
	if len(*writes) == 0 || (*writes)[0] != "tasks" {
		t.Fatalf("expected OnWrite('tasks') after priority update, got %v", *writes)
	}

	// 'm' 发表评论
	next, _ = m.Update(keyMsg("m"))
	m = next.(Model)
	if m.Mode() != ModeComment {
		t.Fatalf("expected ModeComment on 'm', got %v", m.Mode())
	}
	for _, r := range "Ship it" {
		next, _ = m.Update(tea.KeyMsg{Type: tea.KeyRunes, Runes: []rune{r}})
		m = next.(Model)
	}
	next, cmd = m.Update(keyMsg("enter"))
	m = next.(Model)
	if cmd == nil {
		t.Fatalf("expected comment submit cmd")
	}
	resMsg = cmd()
	if fb.lastCommentKey != "ATL-1" || fb.lastComment != "Ship it" {
		t.Fatalf("unexpected comment call: key=%s text=%q", fb.lastCommentKey, fb.lastComment)
	}
	next, _ = m.Update(resMsg)
	_ = next.(Model)
	if len(*writes) < 2 {
		t.Fatalf("expected OnWrite called again after comment, got %v", *writes)
	}
}

func TestCycleAndStatePickersOpenAndLoad(t *testing.T) {
	m, fb, _ := newSeededModel(t)

	next, cmd := m.Update(keyMsg("s"))
	m = next.(Model)
	if m.Mode() != ModePicker || m.pickerKind != PickerState || cmd == nil {
		t.Fatalf("expected state picker to open with load cmd")
	}

	next, cmd = m.Update(keyMsg("esc"))
	m = next.(Model)
	if m.Mode() != ModeNormal {
		t.Fatalf("expected Esc to close state picker")
	}

	next, cmd = m.Update(keyMsg("c"))
	m = next.(Model)
	if m.Mode() != ModePicker || m.pickerKind != PickerCycle || cmd == nil {
		t.Fatalf("expected cycle picker to open on 'c'")
	}
	// 模拟选项加载完成
	next, _ = m.Update(pickerOptionsLoadedMsg{
		kind:    PickerCycle,
		options: []PickerOption{{Label: "Sprint 1", Value: fb.cycles[0].Id.String()}},
	})
	m = next.(Model)
	next, applyCmd := m.Update(keyMsg("enter"))
	m = next.(Model)
	if applyCmd == nil {
		t.Fatalf("expected cycle apply cmd")
	}
	_ = applyCmd()
	if fb.addedCycleID != fb.cycles[0].Id {
		t.Fatalf("expected task added to cycle %s, got %s", fb.cycles[0].Id, fb.addedCycleID)
	}
}

func TestEditorTriggerAndDraftPreservation(t *testing.T) {
	m, fb, writes := newSeededModel(t)

	// 'e' 返回 ExecProcess 命令
	_, cmd := m.Update(keyMsg("e"))
	if cmd == nil {
		t.Fatalf("expected 'e' to return editor ExecProcess cmd")
	}

	// 模拟保存失败时草稿文件保留在磁盘且状态栏提示路径
	tmp, err := os.CreateTemp(t.TempDir(), "draft-*.md")
	if err != nil {
		t.Fatal(err)
	}
	draftPath := tmp.Name()
	before := fb.TaskToDoc(context.Background(), fb.detail)
	modified := before
	modified.Title = "Updated Title"
	rendered, err := taskdoc.Render(modified)
	if err != nil {
		t.Fatal(err)
	}
	if _, err := tmp.Write(rendered); err != nil {
		t.Fatal(err)
	}
	_ = tmp.Close()

	fb.diffErr = errors.New("validation failed")
	next, submitCmd := m.Update(editorExitedMsg{
		taskKey:   "ATL-1",
		draftPath: draftPath,
		before:    before,
		task:      fb.detail,
	})
	m = next.(Model)
	doneMsg := submitCmd()
	next, _ = m.Update(doneMsg)
	m = next.(Model)

	if _, statErr := os.Stat(draftPath); statErr != nil {
		t.Fatalf("expected draft file preserved on error, got stat err: %v", statErr)
	}
	if !strings.Contains(m.statusText, draftPath) || !m.statusIsErr {
		t.Fatalf("expected error status containing draft path, got text=%q isErr=%v", m.statusText, m.statusIsErr)
	}

	// 成功保存时删除草稿并触发 OnWrite
	fb.diffErr = nil
	next, submitCmd = m.Update(editorExitedMsg{
		taskKey:   "ATL-1",
		draftPath: draftPath,
		before:    before,
		task:      fb.detail,
	})
	m = next.(Model)
	doneMsg = submitCmd()
	next, _ = m.Update(doneMsg)
	m = next.(Model)

	if _, statErr := os.Stat(draftPath); !os.IsNotExist(statErr) {
		t.Fatalf("expected draft removed on success, stat err=%v", statErr)
	}
	if len(*writes) == 0 {
		t.Fatalf("expected OnWrite invoked on successful editor save")
	}
}

func TestDetailViewUsesMediaFallbackWithoutControlSequences(t *testing.T) {
	m, _, _ := newSeededModel(t)
	view := m.View()

	if !strings.Contains(view, "[Image: Diagram](https://example.com/diagram.png)") {
		t.Fatalf("expected media fallback placeholder in detail view, got:\n%s", view)
	}
	if strings.Contains(view, "\x1b_G") {
		t.Fatalf("unexpected Kitty APC escape sequence leaked into degraded detail view")
	}
	if !strings.Contains(view, "Looks good!") {
		t.Fatalf("expected COMMENTED activity rendered in detail view, got:\n%s", view)
	}
	if strings.Contains(view, "Non-comment detail") {
		t.Fatalf("expected STATE_CHANGED activity with DetailMd excluded from comments, got:\n%s", view)
	}
}
