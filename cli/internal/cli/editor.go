package cli

import (
	"bufio"
	"fmt"
	"os"
	"os/exec"
	"strconv"
	"strings"

	"github.com/spf13/cobra"

	"noa-atlas/cli/internal/api"
	"noa-atlas/cli/internal/config"
	"noa-atlas/cli/internal/taskdoc"
)

func resolveEditor() string {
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

func runEditor(filePath string) error {
	editor := resolveEditor()
	parts := strings.Fields(editor)
	if len(parts) == 0 {
		return fmt.Errorf("未找到可用的编辑器")
	}
	args := append(parts[1:], filePath)
	cmd := exec.Command(parts[0], args...)
	cmd.Stdin = os.Stdin
	cmd.Stdout = os.Stdout
	cmd.Stderr = os.Stderr
	return cmd.Run()
}

func newEditCmd(profileFlag *string) *cobra.Command {
	var (
		interactive bool
		draftPath   string
	)

	cmd := &cobra.Command{
		Use:   "edit <KEY>",
		Short: "Edit a task in $EDITOR or interactively",
		Args:  cobra.ExactArgs(1),
		RunE: func(cmd *cobra.Command, args []string) error {
			eff, err := config.ResolveEffective(*profileFlag)
			if err != nil {
				return err
			}
			client, err := resolveClient(cmd, *profileFlag)
			if err != nil {
				return err
			}

			key := args[0]
			task, err := client.GetTask(cmd.Context(), key)
			if err != nil {
				return err
			}

			if interactive {
				return runInteractiveEdit(cmd, client, eff.ProfileName, task)
			}

			before := taskDetailToDoc(cmd.Context(), client, task)
			targetFile := strings.TrimSpace(draftPath)
			isTemp := false

			if targetFile == "" {
				rendered, err := taskdoc.Render(before)
				if err != nil {
					return err
				}
				safeKey := strings.ReplaceAll(strings.ToLower(task.DisplayKey), "/", "-")
				tmp, err := os.CreateTemp("", fmt.Sprintf("atlas-%s-*.md", safeKey))
				if err != nil {
					return fmt.Errorf("创建临时草稿文件失败: %w", err)
				}
				targetFile = tmp.Name()
				isTemp = true
				if _, err := tmp.Write(rendered); err != nil {
					_ = tmp.Close()
					return fmt.Errorf("写入草稿文件 %s 失败: %w", targetFile, err)
				}
				if err := tmp.Close(); err != nil {
					return fmt.Errorf("关闭草稿文件 %s 失败: %w", targetFile, err)
				}
			}

			if err := runEditor(targetFile); err != nil {
				return fmt.Errorf("编辑器退出异常（草稿已保留：%s）: %w", targetFile, err)
			}

			editedRaw, err := os.ReadFile(targetFile)
			if err != nil {
				return fmt.Errorf("读取草稿文件 %s 失败: %w", targetFile, err)
			}

			after, err := taskdoc.Parse(editedRaw)
			if err != nil {
				return fmt.Errorf("YAML frontmatter 解析失败: %w\n草稿已保留：%s（可使用 atlas edit %s --draft %s 继续编辑）",
					err, targetFile, task.DisplayKey, targetFile)
			}

			diff := taskdoc.Diff(before, after)
			if diff.Empty() {
				if isTemp {
					_ = os.Remove(targetFile)
				}
				_, err := fmt.Fprintf(cmd.OutOrStdout(), "No changes for %s.\n", task.DisplayKey)
				return err
			}

			updated, changed, err := applyTaskDiff(cmd.Context(), client, eff.ProfileName, task, diff)
			if err != nil {
				return fmt.Errorf("提交修改失败: %w\n草稿已保留：%s（可使用 atlas edit %s --draft %s 继续编辑）",
					err, targetFile, task.DisplayKey, targetFile)
			}

			if isTemp {
				_ = os.Remove(targetFile)
			}
			if !changed {
				_, err := fmt.Fprintf(cmd.OutOrStdout(), "No changes for %s.\n", task.DisplayKey)
				return err
			}
			_, err = fmt.Fprintf(cmd.OutOrStdout(), "Updated %s: %s\n", updated.DisplayKey, updated.Title)
			return err
		},
	}

	cmd.Flags().BoolVarP(&interactive, "interactive", "i", false, "Use interactive field selector instead of $EDITOR")
	cmd.Flags().StringVar(&draftPath, "draft", "", "Continue editing from a preserved local draft file")
	return cmd
}

type pickerOption struct {
	label string
	value string
}

func runInteractiveEdit(cmd *cobra.Command, client *api.AtlasClient, profile string, task *api.TaskDetailResponse) error {
	reader := bufio.NewReader(cmd.InOrStdin())
	out := cmd.OutOrStdout()

	fmt.Fprintf(out, "Interactive edit: %s — %s\n", task.DisplayKey, task.Title)
	fields := []pickerOption{
		{label: fmt.Sprintf("state    (current: %s)", derefOr(task.StateName, "-")), value: "state"},
		{label: fmt.Sprintf("priority (current: %s)", task.Priority), value: "priority"},
		{label: fmt.Sprintf("assignee (current: %s)", derefOr(task.AssigneeName, "-")), value: "assignee"},
		{label: fmt.Sprintf("cycle    (current: %d assigned)", len(task.CycleIds)), value: "cycle"},
		{label: "quit", value: "quit"},
	}

	selectedField, ok, err := promptFuzzySelect(reader, out, "Select field to update", fields)
	if err != nil || !ok || selectedField == "quit" {
		return err
	}

	var diff taskdoc.FieldDiff
	switch selectedField {
	case "state":
		states, err := resolveProjectWorkflowStates(cmd.Context(), client, task.ProjectId)
		if err != nil {
			return err
		}
		opts := make([]pickerOption, 0, len(states))
		for _, st := range states {
			opts = append(opts, pickerOption{
				label: fmt.Sprintf("%s (%s)", st.Name, st.Category),
				value: st.Name,
			})
		}
		val, ok, err := promptFuzzySelect(reader, out, "Select state", opts)
		if err != nil || !ok || val == "" {
			return err
		}
		diff.State = &val

	case "priority":
		opts := []pickerOption{
			{label: "Urgent", value: "Urgent"},
			{label: "High", value: "High"},
			{label: "Medium", value: "Medium"},
			{label: "Low", value: "Low"},
			{label: "None", value: "None"},
		}
		val, ok, err := promptFuzzySelect(reader, out, "Select priority", opts)
		if err != nil || !ok || val == "" {
			return err
		}
		diff.Priority = &val

	case "assignee":
		principals, err := client.ListPrincipals(cmd.Context())
		if err != nil {
			return err
		}
		opts := []pickerOption{{label: "(unassign / none)", value: ""}}
		for _, p := range principals {
			val := p.DisplayName
			if p.Username != nil && *p.Username != "" {
				val = *p.Username
			}
			opts = append(opts, pickerOption{
				label: fmt.Sprintf("%s (@%s)", p.DisplayName, val),
				value: val,
			})
		}
		val, ok, err := promptFuzzySelect(reader, out, "Select assignee", opts)
		if err != nil || !ok {
			return err
		}
		diff.Assignee = &val

	case "cycle":
		cycles, err := client.ListCycles(cmd.Context())
		if err != nil {
			return err
		}
		opts := []pickerOption{{label: "(clear cycle)", value: ""}}
		for _, c := range cycles {
			opts = append(opts, pickerOption{label: c.Name, value: c.Name})
		}
		val, ok, err := promptFuzzySelect(reader, out, "Select cycle", opts)
		if err != nil || !ok {
			return err
		}
		diff.Cycle = &val
	}

	updated, changed, err := applyTaskDiff(cmd.Context(), client, profile, task, diff)
	if err != nil {
		return err
	}
	if changed {
		_, err = fmt.Fprintf(out, "Updated %s (%s)\n", updated.DisplayKey, selectedField)
		return err
	}
	return nil
}

func promptFuzzySelect(reader *bufio.Reader, out interface{ Write([]byte) (int, error) }, prompt string, options []pickerOption) (string, bool, error) {
	if len(options) == 0 {
		return "", false, fmt.Errorf("没有可选项")
	}

	filtered := options
	for {
		fmt.Fprintf(out, "\n%s:\n", prompt)
		for i, opt := range filtered {
			fmt.Fprintf(out, "  [%d] %s\n", i+1, opt.label)
		}
		fmt.Fprintf(out, "Enter number or filter text (empty to cancel): ")

		line, err := reader.ReadString('\n')
		if err != nil && len(line) == 0 {
			return "", false, nil
		}
		input := strings.TrimSpace(line)
		if input == "" {
			return "", false, nil
		}

		if idx, convErr := strconv.Atoi(input); convErr == nil && idx >= 1 && idx <= len(filtered) {
			return filtered[idx-1].value, true, nil
		}

		// 精确匹配 value 或 label
		lower := strings.ToLower(input)
		for _, opt := range filtered {
			if strings.ToLower(opt.value) == lower || strings.ToLower(opt.label) == lower {
				return opt.value, true, nil
			}
		}

		// 模糊子序列/子串过滤
		var next []pickerOption
		for _, opt := range options {
			if fuzzyMatch(opt.label, input) || fuzzyMatch(opt.value, input) {
				next = append(next, opt)
			}
		}
		if len(next) == 1 {
			return next[0].value, true, nil
		}
		if len(next) == 0 {
			fmt.Fprintf(out, "No matches for %q, resetting list.\n", input)
			filtered = options
			continue
		}
		filtered = next
	}
}

func fuzzyMatch(text, pattern string) bool {
	t := strings.ToLower(text)
	p := strings.ToLower(pattern)
	if strings.Contains(t, p) {
		return true
	}
	pr := []rune(p)
	pi := 0
	for _, r := range t {
		if r == pr[pi] {
			pi++
			if pi == len(pr) {
				return true
			}
		}
	}
	return false
}
