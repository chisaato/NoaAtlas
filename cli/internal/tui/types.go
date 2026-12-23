package tui

import (
	"context"

	openapi_types "github.com/oapi-codegen/runtime/types"

	"noa-atlas/cli/internal/api"
	"noa-atlas/cli/internal/media"
	"noa-atlas/cli/internal/taskdoc"
)

// FocusArea 表示当前主界面拥有焦点的栏位。
type FocusArea int

const (
	FocusSidebar FocusArea = iota
	FocusList
	FocusDetail
)

func (f FocusArea) String() string {
	switch f {
	case FocusSidebar:
		return "Sidebar"
	case FocusList:
		return "List"
	case FocusDetail:
		return "Detail"
	default:
		return "Unknown"
	}
}

// Mode 表示当前交互模式（常规浏览或各类内联输入/浮层）。
type Mode int

const (
	ModeNormal Mode = iota
	ModeFilter
	ModeJQL
	ModePicker
	ModeComment
	ModeCheatSheet
)

func (m Mode) String() string {
	switch m {
	case ModeNormal:
		return "Normal"
	case ModeFilter:
		return "Filter"
	case ModeJQL:
		return "JQL"
	case ModePicker:
		return "Picker"
	case ModeComment:
		return "Comment"
	case ModeCheatSheet:
		return "CheatSheet"
	default:
		return "Unknown"
	}
}

// PickerKind 标识单键内联选择器对应的任务字段。
type PickerKind string

const (
	PickerState    PickerKind = "state"
	PickerPriority PickerKind = "priority"
	PickerAssignee PickerKind = "assignee"
	PickerCycle    PickerKind = "cycle"
)

func (k PickerKind) Title() string {
	switch k {
	case PickerState:
		return "修改状态 (State)"
	case PickerPriority:
		return "修改优先级 (Priority)"
	case PickerAssignee:
		return "修改指派人 (Assignee)"
	case PickerCycle:
		return "修改周期 (Cycle)"
	default:
		return "选择字段"
	}
}

// SidebarItemKind 标识左侧导航项类型。
type SidebarItemKind string

const (
	SidebarAllTasks SidebarItemKind = "all"
	SidebarProject  SidebarItemKind = "project"
	SidebarView     SidebarItemKind = "view"
)

// SidebarItem 表示左侧导航栏中的一条可选项。
type SidebarItem struct {
	Kind      SidebarItemKind
	Label     string
	ProjectID *openapi_types.UUID
	JQL       string
}

// PickerOption 表示内联选择器中的一项。
type PickerOption struct {
	Label string
	Value string
}

// Backend 定义 TUI 依赖的数据读写接口，便于进程内组件测试。
type Backend interface {
	ListProjects(ctx context.Context) ([]api.ProjectResponse, error)
	ListViews(ctx context.Context) ([]api.SavedViewResponse, error)
	ListTasks(ctx context.Context, params *api.ListTasksParams) ([]api.TaskListItemResponse, error)
	GetTask(ctx context.Context, key string) (*api.TaskDetailResponse, error)
	ListPrincipals(ctx context.Context) ([]api.PrincipalItemResponse, error)
	ListCycles(ctx context.Context) ([]api.CycleResponse, error)
	PatchTask(ctx context.Context, key string, patch map[string]any) (*api.TaskDetailResponse, error)
	AddTaskToCycle(ctx context.Context, cycleID openapi_types.UUID, key string) error
	RemoveTaskFromCycle(ctx context.Context, cycleID openapi_types.UUID, key string) error
	AddTaskComment(ctx context.Context, key string, content string) (*api.TaskCommentResponse, error)
	TaskToDoc(ctx context.Context, task *api.TaskDetailResponse) taskdoc.Document
	ApplyTaskDiff(ctx context.Context, task *api.TaskDetailResponse, diff taskdoc.FieldDiff) (*api.TaskDetailResponse, bool, error)
}

// Config 配置 Bubbletea TUI 模型。
type Config struct {
	Backend       Backend
	ProfileName   string
	MediaRenderer *media.Renderer
	NoImages      bool
	EditorCommand string
	OnWrite       func(resource string)
	Width         int
	Height        int
}

type sidebarLoadedMsg struct {
	projects []api.ProjectResponse
	views    []api.SavedViewResponse
	err      error
}

type tasksLoadedMsg struct {
	tasks []api.TaskListItemResponse
	jql   string
	err   error
}

type taskDetailLoadedMsg struct {
	task *api.TaskDetailResponse
	err  error
}

type pickerOptionsLoadedMsg struct {
	kind    PickerKind
	options []PickerOption
	err     error
}

type mutationDoneMsg struct {
	taskKey string
	summary string
	err     error
}

type commentAddedMsg struct {
	taskKey string
	err     error
}

type editorExitedMsg struct {
	taskKey   string
	draftPath string
	before    taskdoc.Document
	task      *api.TaskDetailResponse
	err       error
}

type editorSubmitDoneMsg struct {
	taskKey   string
	draftPath string
	changed   bool
	err       error
}

type statusMsg struct {
	text  string
	isErr bool
}
