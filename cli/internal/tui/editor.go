package tui

import (
	"context"
	"fmt"
	"os"
	"os/exec"
	"strings"

	tea "github.com/charmbracelet/bubbletea"

	"noa-atlas/cli/internal/api"
	"noa-atlas/cli/internal/taskdoc"
)

func resolveEditorCommand(override string) string {
	if s := strings.TrimSpace(override); s != "" {
		return s
	}
	for _, env := range []string{"VISUAL", "EDITOR"} {
		if v := strings.TrimSpace(os.Getenv(env)); v != "" {
			return v
		}
	}
	for _, candidate := range []string{"vi", "nano"} {
		if path, err := exec.LookPath(candidate); err == nil {
			return path
		}
	}
	return "vi"
}

func prepareEditorCmd(backend Backend, task *api.TaskDetailResponse, editorOverride string) tea.Cmd {
	if task == nil || backend == nil {
		return nil
	}
	before := backend.TaskToDoc(context.Background(), task)
	rendered, err := taskdoc.Render(before)
	if err != nil {
		return func() tea.Msg {
			return statusMsg{text: fmt.Sprintf("生成编辑草稿失败: %v", err), isErr: true}
		}
	}

	safeKey := strings.ReplaceAll(strings.ToLower(task.DisplayKey), "/", "-")
	tmp, err := os.CreateTemp("", fmt.Sprintf("atlas-tui-%s-*.md", safeKey))
	if err != nil {
		return func() tea.Msg {
			return statusMsg{text: fmt.Sprintf("创建临时草稿文件失败: %v", err), isErr: true}
		}
	}
	draftPath := tmp.Name()
	if _, err := tmp.Write(rendered); err != nil {
		_ = tmp.Close()
		return func() tea.Msg {
			return statusMsg{text: fmt.Sprintf("写入草稿文件 %s 失败: %v", draftPath, err), isErr: true}
		}
	}
	if err := tmp.Close(); err != nil {
		return func() tea.Msg {
			return statusMsg{text: fmt.Sprintf("关闭草稿文件 %s 失败: %v", draftPath, err), isErr: true}
		}
	}

	editor := resolveEditorCommand(editorOverride)
	parts := strings.Fields(editor)
	if len(parts) == 0 {
		return func() tea.Msg {
			return statusMsg{text: fmt.Sprintf("未找到可用编辑器（草稿已保留：%s）", draftPath), isErr: true}
		}
	}
	args := append(parts[1:], draftPath)
	c := exec.Command(parts[0], args...)

	taskCopy := *task
	return tea.ExecProcess(c, func(err error) tea.Msg {
		return editorExitedMsg{
			taskKey:   taskCopy.DisplayKey,
			draftPath: draftPath,
			before:    before,
			task:      &taskCopy,
			err:       err,
		}
	})
}

func submitEditorDraftCmd(backend Backend, msg editorExitedMsg) tea.Cmd {
	return func() tea.Msg {
		if msg.err != nil {
			return editorSubmitDoneMsg{
				taskKey:   msg.taskKey,
				draftPath: msg.draftPath,
				err:       fmt.Errorf("编辑器退出异常: %w（草稿已保留：%s）", msg.err, msg.draftPath),
			}
		}

		editedRaw, err := os.ReadFile(msg.draftPath)
		if err != nil {
			return editorSubmitDoneMsg{
				taskKey:   msg.taskKey,
				draftPath: msg.draftPath,
				err:       fmt.Errorf("读取草稿 %s 失败: %w", msg.draftPath, err),
			}
		}

		after, err := taskdoc.Parse(editedRaw)
		if err != nil {
			return editorSubmitDoneMsg{
				taskKey:   msg.taskKey,
				draftPath: msg.draftPath,
				err:       fmt.Errorf("YAML 解析失败: %v（草稿已保留：%s）", err, msg.draftPath),
			}
		}

		diff := taskdoc.Diff(msg.before, after)
		if diff.Empty() {
			_ = os.Remove(msg.draftPath)
			return editorSubmitDoneMsg{
				taskKey:   msg.taskKey,
				draftPath: msg.draftPath,
				changed:   false,
			}
		}

		_, changed, err := backend.ApplyTaskDiff(context.Background(), msg.task, diff)
		if err != nil {
			return editorSubmitDoneMsg{
				taskKey:   msg.taskKey,
				draftPath: msg.draftPath,
				err:       fmt.Errorf("保存修改失败: %v（草稿已保留：%s）", err, msg.draftPath),
			}
		}

		_ = os.Remove(msg.draftPath)
		return editorSubmitDoneMsg{
			taskKey:   msg.taskKey,
			draftPath: msg.draftPath,
			changed:   changed,
		}
	}
}
