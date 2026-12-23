package cli

import (
	"context"
	"io"
	"os"

	tea "github.com/charmbracelet/bubbletea"
	openapi_types "github.com/oapi-codegen/runtime/types"
	"github.com/spf13/cobra"

	"noa-atlas/cli/internal/api"
	"noa-atlas/cli/internal/config"
	"noa-atlas/cli/internal/media"
	"noa-atlas/cli/internal/taskdoc"
	"noa-atlas/cli/internal/tui"
)

type apiTUIBackend struct {
	client  *api.AtlasClient
	profile string
}

func (b *apiTUIBackend) ListProjects(ctx context.Context) ([]api.ProjectResponse, error) {
	return b.client.ListProjects(ctx)
}

func (b *apiTUIBackend) ListViews(ctx context.Context) ([]api.SavedViewResponse, error) {
	return b.client.ListViews(ctx)
}

func (b *apiTUIBackend) ListTasks(ctx context.Context, params *api.ListTasksParams) ([]api.TaskListItemResponse, error) {
	return b.client.ListTasks(ctx, params)
}

func (b *apiTUIBackend) GetTask(ctx context.Context, key string) (*api.TaskDetailResponse, error) {
	return b.client.GetTask(ctx, key)
}

func (b *apiTUIBackend) ListPrincipals(ctx context.Context) ([]api.PrincipalItemResponse, error) {
	return b.client.ListPrincipals(ctx)
}

func (b *apiTUIBackend) ListCycles(ctx context.Context) ([]api.CycleResponse, error) {
	return b.client.ListCycles(ctx)
}

func (b *apiTUIBackend) PatchTask(ctx context.Context, key string, patch map[string]any) (*api.TaskDetailResponse, error) {
	return b.client.PatchTask(ctx, key, patch)
}

func (b *apiTUIBackend) AddTaskToCycle(ctx context.Context, cycleID openapi_types.UUID, key string) error {
	return b.client.AddTaskToCycle(ctx, cycleID, key)
}

func (b *apiTUIBackend) RemoveTaskFromCycle(ctx context.Context, cycleID openapi_types.UUID, key string) error {
	return b.client.RemoveTaskFromCycle(ctx, cycleID, key)
}

func (b *apiTUIBackend) AddTaskComment(ctx context.Context, key string, content string) (*api.TaskCommentResponse, error) {
	return b.client.AddTaskComment(ctx, key, content, false)
}

func (b *apiTUIBackend) TaskToDoc(ctx context.Context, task *api.TaskDetailResponse) taskdoc.Document {
	return taskDetailToDoc(ctx, b.client, task)
}

func (b *apiTUIBackend) ApplyTaskDiff(ctx context.Context, task *api.TaskDetailResponse, diff taskdoc.FieldDiff) (*api.TaskDetailResponse, bool, error) {
	return applyTaskDiff(ctx, b.client, b.profile, task, diff)
}

func isInteractiveTerminal(in io.Reader, out io.Writer) bool {
	return isCharDevice(in) && isCharDevice(out)
}

func isCharDevice(stream any) bool {
	f, ok := stream.(*os.File)
	if !ok || f == nil {
		return false
	}
	info, err := f.Stat()
	if err != nil {
		return false
	}
	return (info.Mode() & os.ModeCharDevice) != 0
}

// 可在单元测试中替换，避免测试启动真实全屏终端程序。
var runTUIProgram = func(profileFlag string, noImages bool) error {
	eff, err := config.ResolveEffective(profileFlag)
	if err != nil {
		return err
	}
	client, err := resolveClient(profileFlag)
	if err != nil {
		return err
	}

	var tokenProvider func(context.Context) string
	if tok := client.BearerToken(); tok != "" {
		tokenProvider = func(context.Context) string { return tok }
	}
	renderer := media.NewDefaultRendererWithAuth(os.Stdout, noImages, client.BaseURL(), client.HTTPClient(), tokenProvider)
	model := tui.NewModel(tui.Config{
		Backend:       &apiTUIBackend{client: client, profile: eff.ProfileName},
		ProfileName:   eff.ProfileName,
		MediaRenderer: renderer,
		NoImages:      noImages,
		EditorCommand: resolveEditor(),
		OnWrite: func(resource string) {
			notifyWrite(eff.ProfileName, resource)
		},
	})

	p := tea.NewProgram(model, tea.WithAltScreen())
	_, err = p.Run()
	return err
}

func newTuiCmd(profileFlag *string, noImages *bool) *cobra.Command {
	return &cobra.Command{
		Use:   "tui",
		Short: "Launch the interactive full-screen terminal UI",
		RunE: func(_ *cobra.Command, _ []string) error {
			return runTUIProgram(*profileFlag, *noImages)
		},
	}
}
