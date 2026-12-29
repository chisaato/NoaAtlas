package cli

import (
	"errors"
	"fmt"
	"io"
	"os"
	"strings"

	openapi_types "github.com/oapi-codegen/runtime/types"
	"github.com/spf13/cobra"

	"noa-atlas/cli/internal/api"
	"noa-atlas/cli/internal/config"
	"noa-atlas/cli/internal/taskdoc"
)

func newCreateCmd(profileFlag *string) *cobra.Command {
	var (
		project   string
		priority  string
		state     string
		assignee  string
		cycle     string
		parent    string
		labels    []string
		blocks    []string
		blockedBy []string
		body      string
		bodyFile  string
		attach    attachOptions
	)

	cmd := &cobra.Command{
		Use:   "create [title]",
		Short: "Create a new task",
		Args:  cobra.MaximumNArgs(1),
		RunE: func(cmd *cobra.Command, args []string) error {
			bodyText, _, err := readTextFlagOrFile(cmd, body, "body", bodyFile, "body-file")
			if err != nil {
				return err
			}
			if err := attach.validate(); err != nil {
				return err
			}
			eff, projCtx, err := resolveEffectiveAndProjectContext(cmd, *profileFlag, project)
			if err != nil {
				return err
			}
			client, err := newClientFromEffectiveWithDefaultStore(eff)
			if err != nil {
				return err
			}

			proj := projCtx.Project
			mergedLabels := mergeDefaultLabels(labels, projCtx.DefaultLabels)

			doc := taskdoc.Document{
				Project:  proj,
				Priority: strings.TrimSpace(priority),
				State:    strings.TrimSpace(state),
				Assignee: strings.TrimSpace(assignee),
				Cycle:    strings.TrimSpace(cycle),
				Parent:   strings.TrimSpace(parent),
				Body:     bodyText,
			}

			if len(args) == 1 && strings.TrimSpace(args[0]) != "" {
				doc.Title = strings.TrimSpace(args[0])
			} else {
				// 无标题参数时打开 $EDITOR 模板
				rendered, err := taskdoc.Render(doc)
				if err != nil {
					return err
				}
				tmp, err := os.CreateTemp("", "atlas-new-task-*.md")
				if err != nil {
					return fmt.Errorf("创建临时任务模板失败: %w", err)
				}
				targetFile := tmp.Name()
				if _, err := tmp.Write(rendered); err != nil {
					_ = tmp.Close()
					return err
				}
				if err := tmp.Close(); err != nil {
					return err
				}
				if err := runEditor(targetFile); err != nil {
					return fmt.Errorf("编辑器退出异常（草稿已保留：%s）: %w", targetFile, err)
				}
				raw, err := os.ReadFile(targetFile)
				if err != nil {
					return err
				}
				parsed, err := taskdoc.Parse(raw)
				if err != nil {
					return fmt.Errorf("YAML frontmatter 解析失败: %w\n草稿已保留：%s", err, targetFile)
				}
				doc = parsed
				_ = os.Remove(targetFile)
			}

			if strings.TrimSpace(doc.Title) == "" {
				return fmt.Errorf("任务标题不能为空")
			}

			payload := api.CreateTaskPayload{
				Title: doc.Title,
			}
			resolvedProj, err := applyCreateProjectTarget(cmd, client, doc.Project, &payload)
			if err != nil {
				return err
			}
			if doc.Body != "" {
				b := doc.Body
				payload.DescriptionMd = &b
			}
			if doc.Priority != "" {
				p, err := normalizePriority(doc.Priority)
				if err != nil {
					return err
				}
				payload.Priority = &p
			}
			if doc.Assignee != "" && !isClearValue(doc.Assignee) {
				pid, _, err := resolvePrincipalID(cmd.Context(), client, doc.Assignee)
				if err != nil {
					return err
				}
				payload.AssigneePrincipalID = &pid
			}
			if doc.Cycle != "" && !isClearValue(doc.Cycle) {
				cid, err := resolveCycleID(cmd.Context(), client, doc.Cycle)
				if err != nil {
					return err
				}
				payload.CycleID = &cid
			}
			if doc.Parent != "" && !isClearValue(doc.Parent) {
				parentTask, err := client.GetTask(cmd.Context(), doc.Parent)
				if err != nil {
					return fmt.Errorf("解析父任务 %q 失败: %w", doc.Parent, err)
				}
				payload.ParentTaskID = &parentTask.Id
			}
			if doc.State != "" {
				cat, err := normalizeCategory(doc.State)
				if err != nil {
					return err
				}
				payload.InitialCategory = &cat
			}
			if len(mergedLabels) > 0 {
				var targetProjectID *openapi_types.UUID
				if payload.ProjectID != nil {
					targetProjectID = payload.ProjectID
				} else if resolvedProj != nil {
					id := resolvedProj.Id
					targetProjectID = &id
				} else if doc.Project != "" {
					pid, err := resolveProjectID(cmd, client, doc.Project)
					if err != nil {
						return err
					}
					targetProjectID = &pid
				}
				labelIDs, err := resolveLabelIDs(cmd.Context(), client, targetProjectID, mergedLabels)
				if err != nil {
					return err
				}
				payload.LabelIDs = labelIDs
			}

			created, err := client.CreateTask(cmd.Context(), payload)
			if err != nil {
				return err
			}
			notifyWrite(eff.ProfileName, "tasks")
			if _, err := fmt.Fprintf(cmd.OutOrStdout(), "Created %s: %s\n", created.DisplayKey, created.Title); err != nil {
				return err
			}

			if attach.active() {
				_, links, err := uploadTaskAttachments(cmd, client, attach.files, created.ProjectId, created.Id)
				if err != nil {
					return fmt.Errorf("任务 %s 已创建，但%w", created.DisplayKey, err)
				}
				if attach.appendLinks {
					current := ""
					if created.DescriptionMd != nil {
						current = *created.DescriptionMd
					}
					if _, err := client.PatchTask(cmd.Context(), created.DisplayKey, map[string]any{"descriptionMd": appendBlock(current, links)}); err != nil {
						return fmt.Errorf("任务 %s 已创建且附件已上传，但追加附件链接到正文失败: %w", created.DisplayKey, err)
					}
				}
			}

			for _, rawTarget := range blocks {
				target := strings.TrimSpace(rawTarget)
				if target == "" {
					continue
				}
				if _, err := client.AddTaskLink(cmd.Context(), created.DisplayKey, api.AddTaskLinkPayload{
					TargetIDOrKey: target,
					LinkTypeKey:   "blocks",
					Direction:     "Outward",
				}); err != nil {
					return fmt.Errorf("任务 %s 已创建，但建立 blocks 关联 -> %s 失败: %w", created.DisplayKey, target, err)
				}
			}
			for _, rawTarget := range blockedBy {
				target := strings.TrimSpace(rawTarget)
				if target == "" {
					continue
				}
				if _, err := client.AddTaskLink(cmd.Context(), created.DisplayKey, api.AddTaskLinkPayload{
					TargetIDOrKey: target,
					LinkTypeKey:   "blocked_by",
				}); err != nil {
					return fmt.Errorf("任务 %s 已创建，但建立 blocked_by 关联 <- %s 失败: %w", created.DisplayKey, target, err)
				}
			}
			return nil
		},
	}

	cmd.Flags().StringVarP(&project, "project", "p", "", "Target project key prefix")
	cmd.Flags().StringVar(&priority, "priority", "", "Initial priority: None|Low|Medium|High|Urgent")
	cmd.Flags().StringVar(&state, "state", "", "Initial state category: Open|Active|Closed")
	cmd.Flags().StringVar(&assignee, "assignee", "", "Initial assignee username or ID")
	cmd.Flags().StringVar(&cycle, "cycle", "", "Initial cycle name or ID")
	cmd.Flags().StringVar(&parent, "parent", "", "Parent task key or ID")
	cmd.Flags().StringSliceVar(&labels, "label", nil, "Label name or ID to attach (repeatable)")
	cmd.Flags().StringSliceVar(&blocks, "blocks", nil, "Task key(s) that this new task blocks (repeatable)")
	cmd.Flags().StringSliceVar(&blockedBy, "blocked-by", nil, "Task key(s) that block this new task (repeatable)")
	cmd.Flags().StringVar(&body, "body", "", "Markdown description body")
	cmd.Flags().StringVar(&bodyFile, "body-file", "", "Read Markdown description body from a UTF-8 file ('-' for stdin; mutually exclusive with --body)")
	attach.bind(cmd)
	return cmd
}

func newMvCmd(profileFlag *string) *cobra.Command {
	return &cobra.Command{
		Use:   "mv <KEY> <state>",
		Short: "Move a task to a workflow state or category",
		Args:  cobra.ExactArgs(2),
		RunE: func(cmd *cobra.Command, args []string) error {
			eff, err := config.ResolveEffective(*profileFlag)
			if err != nil {
				return err
			}
			client, err := resolveClient(cmd, *profileFlag)
			if err != nil {
				return err
			}
			key, targetState := args[0], args[1]
			task, err := client.GetTask(cmd.Context(), key)
			if err != nil {
				return err
			}

			stateID, targetCat, label, err := resolveStateTarget(cmd.Context(), client, task.ProjectId, targetState)
			if err != nil {
				return err
			}
			patch := make(map[string]any)
			if stateID != nil {
				patch["stateId"] = stateID.String()
			} else if targetCat != nil {
				patch["targetCategory"] = *targetCat
			}

			updated, err := client.PatchTask(cmd.Context(), task.DisplayKey, patch)
			if err != nil {
				return formatStateTransitionError(err)
			}
			notifyWrite(eff.ProfileName, "tasks")
			_, err = fmt.Fprintf(cmd.OutOrStdout(), "Moved %s -> %s\n", updated.DisplayKey, label)
			return err
		},
	}
}

func formatStateTransitionError(err error) error {
	var apiErr *api.APIError
	if errors.As(err, &apiErr) && apiErr.Code == "invalid_state_transition" {
		msg := strings.TrimSpace(apiErr.Message)
		if msg == "" {
			msg = "当前工作流处于严格流转模式，不允许流转到目标状态。"
		}
		return fmt.Errorf("状态流转受限 (%s): %s\n提示: 可运行 `atlas workflow view <key>` 查看当前工作流允许的流转路径", apiErr.Code, msg)
	}
	return err
}

func newAssignCmd(profileFlag *string) *cobra.Command {
	return &cobra.Command{
		Use:   "assign <KEY> <user>",
		Short: "Assign a task to a user (use 'none' or 'clear' to unassign)",
		Args:  cobra.ExactArgs(2),
		RunE: func(cmd *cobra.Command, args []string) error {
			eff, err := config.ResolveEffective(*profileFlag)
			if err != nil {
				return err
			}
			client, err := resolveClient(cmd, *profileFlag)
			if err != nil {
				return err
			}
			key, targetUser := args[0], args[1]
			patch := make(map[string]any)
			label := "unassigned"
			if isClearValue(targetUser) {
				patch["clearAssignee"] = true
			} else {
				pid, resolvedLabel, err := resolvePrincipalID(cmd.Context(), client, targetUser)
				if err != nil {
					return err
				}
				patch["assigneePrincipalId"] = pid.String()
				label = resolvedLabel
			}

			updated, err := client.PatchTask(cmd.Context(), key, patch)
			if err != nil {
				return err
			}
			notifyWrite(eff.ProfileName, "tasks")
			_, err = fmt.Fprintf(cmd.OutOrStdout(), "Assigned %s -> %s\n", updated.DisplayKey, label)
			return err
		},
	}
}

func newCommentCmd(profileFlag *string) *cobra.Command {
	var (
		isAgentSummary bool
		bodyFile       string
		attach         attachOptions
	)

	cmd := &cobra.Command{
		Use:   "comment <KEY> [text]",
		Short: "Add a comment to a task (argument, stdin pipe, or $EDITOR)",
		Args:  cobra.RangeArgs(1, 2),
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
			var content string
			if len(args) == 2 && strings.TrimSpace(bodyFile) != "" {
				return fmt.Errorf("评论内容位置参数与 --body-file 不能同时使用，请二选一")
			}
			if err := attach.validate(); err != nil {
				return err
			}
			fileText, fromFile, err := readTextFlagOrFile(cmd, "", "body", bodyFile, "body-file")
			if err != nil {
				return err
			}
			if fromFile {
				content = fileText
			} else if len(args) == 2 {
				content = args[1]
			} else if attach.active() && attach.appendLinks {
				// 仅上传附件并以链接作为评论正文，无需再打开编辑器
			} else if isPipedStdin(cmd.InOrStdin()) {
				raw, err := io.ReadAll(cmd.InOrStdin())
				if err != nil {
					return fmt.Errorf("读取 stdin 失败: %w", err)
				}
				content = string(raw)
			} else {
				tmp, err := os.CreateTemp("", "atlas-comment-*.md")
				if err != nil {
					return fmt.Errorf("创建临时评论文件失败: %w", err)
				}
				targetFile := tmp.Name()
				_ = tmp.Close()
				if err := runEditor(targetFile); err != nil {
					return fmt.Errorf("编辑器退出异常（草稿已保留：%s）: %w", targetFile, err)
				}
				raw, err := os.ReadFile(targetFile)
				if err != nil {
					return err
				}
				content = string(raw)
				_ = os.Remove(targetFile)
			}

			content = strings.TrimSpace(content)
			if attach.active() {
				task, err := client.GetTask(cmd.Context(), key)
				if err != nil {
					return err
				}
				_, links, err := uploadTaskAttachments(cmd, client, attach.files, task.ProjectId, task.Id)
				if err != nil {
					return err
				}
				if attach.appendLinks {
					content = strings.TrimSpace(appendBlock(content, links))
				}
			}
			if content == "" {
				return fmt.Errorf("评论内容不能为空")
			}

			if _, err := client.AddTaskComment(cmd.Context(), key, content, isAgentSummary); err != nil {
				return err
			}
			notifyWrite(eff.ProfileName, "tasks")
			_, err = fmt.Fprintf(cmd.OutOrStdout(), "Commented on %s\n", key)
			return err
		},
	}
	cmd.Flags().BoolVar(&isAgentSummary, "agent-summary", false, "Mark comment as an agent summary")
	cmd.Flags().StringVar(&bodyFile, "body-file", "", "Read comment text from a UTF-8 file ('-' for stdin; mutually exclusive with the text argument)")
	attach.bind(cmd)
	return cmd
}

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

func parseLinkDirection(raw string, allowEmpty bool) (api.TaskLinkDirection, bool, error) {
	trimmed := strings.TrimSpace(raw)
	if trimmed == "" && allowEmpty {
		return "", false, nil
	}
	switch strings.ToLower(trimmed) {
	case "", "outward", "out":
		return api.TaskLinkDirectionOutward, true, nil
	case "inward", "in":
		return api.TaskLinkDirectionInward, true, nil
	case "symmetric":
		return api.TaskLinkDirectionSymmetric, true, nil
	default:
		return "", false, fmt.Errorf("无效的方向 %q，可选值: Outward, Inward, Symmetric", raw)
	}
}

func newLinkCmd(profileFlag *string) *cobra.Command {
	var (
		linkType  string
		direction string
	)

	cmd := &cobra.Command{
		Use:   "link <source> <target>",
		Short: "Create a directed or symmetric link between two tasks",
		Args:  cobra.ExactArgs(2),
		RunE: func(cmd *cobra.Command, args []string) error {
			eff, err := config.ResolveEffective(*profileFlag)
			if err != nil {
				return err
			}
			client, err := resolveClient(cmd, *profileFlag)
			if err != nil {
				return err
			}

			var dirStr string
			if cmd.Flags().Changed("direction") || strings.TrimSpace(direction) != "" {
				parsedDir, _, err := parseLinkDirection(direction, false)
				if err != nil {
					return err
				}
				dirStr = string(parsedDir)
			}

			res, err := client.AddTaskLink(cmd.Context(), args[0], api.AddTaskLinkPayload{
				TargetIDOrKey: args[1],
				LinkTypeKey:   strings.TrimSpace(linkType),
				Direction:     dirStr,
			})
			if err != nil {
				return err
			}
			notifyWrite(eff.ProfileName, "tasks")

			if res.Semantics == api.TaskLinkSemanticsSymmetric || res.Direction == api.TaskLinkDirectionSymmetric {
				_, err = fmt.Fprintf(cmd.OutOrStdout(), "Linked %s <-> %s (%s)\n", args[0], args[1], res.OutwardLabel)
				return err
			}
			if res.Direction == api.TaskLinkDirectionInward {
				_, err = fmt.Fprintf(cmd.OutOrStdout(), "Linked %s <- %s (%s / canonical: %s %s -> %s)\n", args[0], args[1], res.InwardLabel, args[1], res.OutwardLabel, args[0])
				return err
			}
			_, err = fmt.Fprintf(cmd.OutOrStdout(), "Linked %s -> %s (%s)\n", args[0], args[1], res.OutwardLabel)
			return err
		},
	}

	cmd.Flags().StringVarP(&linkType, "type", "t", "blocks", "Link type key or alias (e.g. blocks, blocked_by, precedes, follows, relates_to, duplicates)")
	cmd.Flags().StringVar(&direction, "direction", "", "Optional link direction relative to source task (Outward|Inward|Symmetric)")
	return cmd
}

func newUnlinkCmd(profileFlag *string) *cobra.Command {
	var (
		linkType  string
		direction string
	)

	cmd := &cobra.Command{
		Use:   "unlink <source> <target>",
		Short: "Remove a link between two tasks",
		Args:  cobra.ExactArgs(2),
		RunE: func(cmd *cobra.Command, args []string) error {
			eff, err := config.ResolveEffective(*profileFlag)
			if err != nil {
				return err
			}
			client, err := resolveClient(cmd, *profileFlag)
			if err != nil {
				return err
			}

			lt := strings.TrimSpace(linkType)
			target := args[1]
			params := &api.RemoveTaskLinkParams{
				TargetIdOrKey: &target,
				LinkTypeKey:   &lt,
			}
			if parsedDir, ok, err := parseLinkDirection(direction, true); err != nil {
				return err
			} else if ok {
				params.Direction = &parsedDir
			}

			if err := client.RemoveTaskLink(cmd.Context(), args[0], params); err != nil {
				return err
			}
			notifyWrite(eff.ProfileName, "tasks")
			_, err = fmt.Fprintf(cmd.OutOrStdout(), "Unlinked %s and %s (%s)\n", args[0], args[1], lt)
			return err
		},
	}

	cmd.Flags().StringVarP(&linkType, "type", "t", "blocks", "Link type key or alias to remove")
	cmd.Flags().StringVar(&direction, "direction", "", "Optional direction filter (Outward|Inward|Symmetric)")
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

func isPipedStdin(r io.Reader) bool {
	if r == nil {
		return false
	}
	f, ok := r.(*os.File)
	if !ok {
		return true
	}
	info, err := f.Stat()
	if err != nil {
		return false
	}
	return (info.Mode() & os.ModeCharDevice) == 0
}
