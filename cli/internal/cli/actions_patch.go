package cli

import (
	"fmt"
	"os"
	"strings"

	"github.com/spf13/cobra"

	"noa-atlas/cli/internal/config"
	"noa-atlas/cli/internal/taskdoc"
)

func newPatchCmd(profileFlag *string) *cobra.Command {
	var (
		fromFile     string
		bodyFile     string
		agentSummary string
		summaryFile  string
		attach       attachOptions
	)

	cmd := &cobra.Command{
		Use:                "patch <KEY> [field=value ...]",
		Short:              "Patch task fields using key=value pairs or a YAML/Markdown document",
		DisableFlagParsing: true,
		RunE: func(cmd *cobra.Command, rawArgs []string) error {
			var (
				parseArgs    []string
				removeLabels []string
			)
			for _, a := range rawArgs {
				if strings.HasPrefix(strings.ToLower(a), "-label=") {
					val := strings.TrimSpace(a[len("-label="):])
					if val == "" {
						return fmt.Errorf("-label 不能为空")
					}
					removeLabels = append(removeLabels, val)
					continue
				}
				parseArgs = append(parseArgs, a)
			}

			cmd.DisableFlagParsing = false
			if err := cmd.ParseFlags(parseArgs); err != nil {
				return err
			}
			if helpFlag, _ := cmd.Flags().GetBool("help"); helpFlag {
				return cmd.Help()
			}
			args := cmd.Flags().Args()
			if len(args) < 1 {
				return fmt.Errorf("accepts at least 1 arg(s), received 0")
			}

			bodyText, bodyProvided, err := readTextFlagOrFile(cmd, "", "body", bodyFile, "body-file")
			if err != nil {
				return err
			}
			summaryText, summaryProvided, err := readTextFlagOrFile(cmd, agentSummary, "agent-summary", summaryFile, "summary-file")
			if err != nil {
				return err
			}
			if summaryProvided && strings.TrimSpace(summaryText) == "" {
				return fmt.Errorf("收口摘要内容不能为空")
			}
			if bodyFile == "-" && summaryFile == "-" {
				return fmt.Errorf("--body-file 与 --summary-file 不能同时从 stdin 读取")
			}
			if err := attach.validate(); err != nil {
				return err
			}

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

			var diff taskdoc.FieldDiff
			if strings.TrimSpace(fromFile) != "" {
				raw, err := os.ReadFile(fromFile)
				if err != nil {
					return fmt.Errorf("读取文件 %s 失败: %w", fromFile, err)
				}
				after, err := taskdoc.Parse(raw)
				if err != nil {
					return err
				}
				before := taskDetailToDoc(cmd.Context(), client, task)
				diff = taskdoc.Diff(before, after)
			}

			var addLabels []string
			for _, kv := range args[1:] {
				field, val, ok := strings.Cut(kv, "=")
				if !ok {
					return fmt.Errorf("无效的参数格式 %q，期望 field=value", kv)
				}
				field = strings.ToLower(strings.TrimSpace(field))
				val = strings.TrimSpace(val)
				switch field {
				case "+label":
					if val == "" {
						return fmt.Errorf("+label 不能为空")
					}
					addLabels = append(addLabels, val)
				case "-label":
					if val == "" {
						return fmt.Errorf("-label 不能为空")
					}
					removeLabels = append(removeLabels, val)
				default:
					if err := applyKVToDiff(&diff, field, val); err != nil {
						return err
					}
				}
			}

			if bodyProvided {
				if diff.Body != nil {
					return fmt.Errorf("--body-file 与 body=... / --from-file 中的正文不能同时指定")
				}
				diff.Body = &bodyText
			}

			if diff.Empty() && len(addLabels) == 0 && len(removeLabels) == 0 && !attach.active() && !summaryProvided {
				_, err := fmt.Fprintf(cmd.OutOrStdout(), "No changes for %s.\n", task.DisplayKey)
				return err
			}

			var (
				patch              map[string]any
				cycleChange        *string
				effectiveProjectID = task.ProjectId
			)
			if !diff.Empty() {
				patch, cycleChange, effectiveProjectID, err = buildPatchFromDiff(cmd.Context(), client, task, diff)
				if err != nil {
					return err
				}
			} else {
				patch = make(map[string]any)
			}

			if len(addLabels) > 0 {
				ids, err := resolveLabelIDs(cmd.Context(), client, &effectiveProjectID, addLabels)
				if err != nil {
					return err
				}
				idStrs := make([]string, 0, len(ids))
				for _, id := range ids {
					idStrs = append(idStrs, id.String())
				}
				patch["addLabelIds"] = idStrs
			}
			if len(removeLabels) > 0 {
				ids, err := resolveLabelIDs(cmd.Context(), client, &task.ProjectId, removeLabels)
				if err != nil {
					return err
				}
				idStrs := make([]string, 0, len(ids))
				for _, id := range ids {
					idStrs = append(idStrs, id.String())
				}
				patch["removeLabelIds"] = idStrs
			}

			updated := task
			if len(patch) > 0 {
				updated, err = client.PatchTask(cmd.Context(), task.DisplayKey, patch)
				if err != nil {
					return formatStateTransitionError(err)
				}
			}
			if cycleChange != nil {
				if err := applyCycleChange(cmd.Context(), client, updated, *cycleChange); err != nil {
					return err
				}
				if refreshed, err := client.GetTask(cmd.Context(), updated.DisplayKey); err == nil {
					updated = refreshed
				}
			}
			notifyWrite(eff.ProfileName, "tasks")
			if task.DisplayKey != updated.DisplayKey {
				if _, err := fmt.Fprintf(cmd.OutOrStdout(), "Patched %s -> %s: %s\n", task.DisplayKey, updated.DisplayKey, updated.Title); err != nil {
					return err
				}
			} else if _, err := fmt.Fprintf(cmd.OutOrStdout(), "Patched %s: %s\n", updated.DisplayKey, updated.Title); err != nil {
				return err
			}
			return finishPatchExtras(cmd, client, updated, attach, summaryText, summaryProvided)
		},
	}

	cmd.Flags().StringVarP(&fromFile, "from-file", "f", "", "Apply diff from a YAML frontmatter + Markdown file")
	cmd.Flags().StringVar(&bodyFile, "body-file", "", "Replace task description with the content of a UTF-8 file ('-' for stdin)")
	cmd.Flags().StringVar(&agentSummary, "agent-summary", "", "Post this text as an agent-summary comment after patching")
	cmd.Flags().StringVar(&summaryFile, "summary-file", "", "Read the agent-summary comment from a UTF-8 file ('-' for stdin; mutually exclusive with --agent-summary)")
	attach.bind(cmd)
	return cmd
}

func applyKVToDiff(diff *taskdoc.FieldDiff, field, val string) error {
	switch field {
	case "title":
		diff.Title = &val
	case "state":
		diff.State = &val
	case "category":
		diff.Category = &val
	case "priority":
		diff.Priority = &val
	case "assignee":
		diff.Assignee = &val
	case "cycle":
		diff.Cycle = &val
	case "parent":
		diff.Parent = &val
	case "project":
		diff.Project = &val
	case "emoji":
		diff.Emoji = &val
	case "body", "description", "descriptionmd":
		diff.Body = &val
	default:
		return fmt.Errorf("不支持的字段 %q，可选字段: title, state, category, priority, assignee, cycle, parent, project, emoji, body", field)
	}
	return nil
}
