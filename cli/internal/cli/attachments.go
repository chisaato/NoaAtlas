package cli

import (
	"fmt"
	"io"
	"os"
	"path/filepath"
	"strconv"
	"strings"

	"github.com/google/uuid"
	openapi_types "github.com/oapi-codegen/runtime/types"
	"github.com/spf13/cobra"

	"noa-atlas/cli/internal/api"
	"noa-atlas/cli/internal/output"
)

func newAttachmentsCmd(profileFlag *string) *cobra.Command {
	cmd := &cobra.Command{
		Use:     "attachments",
		Aliases: []string{"attach"},
		Short:   "List, download or delete task/project attachments",
	}
	cmd.AddCommand(newAttachmentsLsCmd(profileFlag))
	cmd.AddCommand(newAttachmentsDlCmd(profileFlag))
	cmd.AddCommand(newAttachmentsRmCmd(profileFlag))
	return cmd
}

func parseAttachmentID(raw string) (openapi_types.UUID, error) {
	id, err := uuid.Parse(strings.TrimSpace(raw))
	if err != nil {
		return openapi_types.UUID{}, fmt.Errorf("无效的附件 ID %q（需为 UUID，可通过 atlas attachments ls 获取）", raw)
	}
	return openapi_types.UUID(id), nil
}

func newAttachmentsLsCmd(profileFlag *string) *cobra.Command {
	var (
		taskFlag     string
		projectFlag  string
		outputFormat string
	)
	cmd := &cobra.Command{
		Use:     "ls [KEY]",
		Aliases: []string{"list"},
		Short:   "List attachments of a task or project",
		Example: "  atlas attachments ls HIMARI-10\n  atlas attachments ls --task HIMARI-10\n  atlas attachments ls --project HIMARI",
		Args:    cobra.MaximumNArgs(1),
		RunE: func(cmd *cobra.Command, args []string) error {
			format, err := output.ParseFormatAllowed(outputFormat, output.FormatTable, output.FormatJSON, output.FormatYAML)
			if err != nil {
				return err
			}
			taskRaw, projRaw := strings.TrimSpace(taskFlag), strings.TrimSpace(projectFlag)
			if len(args) == 1 {
				posTask := strings.TrimSpace(args[0])
				if posTask == "" {
					return fmt.Errorf("任务 KEY 不能为空（示例：atlas attachments ls ATLAS-42 或 atlas attachments ls --project ATLAS）")
				}
				if taskRaw != "" {
					return fmt.Errorf("位置参数 <KEY> 与 --task 不能同时使用，请二选一")
				}
				if projRaw != "" {
					return fmt.Errorf("位置参数 <KEY> 与 --project 不能同时使用，请二选一")
				}
				taskRaw = posTask
			}
			if taskRaw == "" && projRaw == "" {
				return fmt.Errorf("必须通过位置参数 <KEY>、--task <KEY> 或 --project <PREFIX> 指定要列出附件的范围（示例：atlas attachments ls ATLAS-42 或 atlas attachments ls --project ATLAS）")
			}
			if taskRaw != "" && projRaw != "" {
				return fmt.Errorf("--task 与 --project 不能同时使用，请二选一")
			}
			client, err := resolveClient(cmd, *profileFlag)
			if err != nil {
				return err
			}

			params := &api.ListAttachmentsParams{}
			if taskRaw != "" {
				task, err := client.GetTask(cmd.Context(), taskRaw)
				if err != nil {
					return err
				}
				id := task.Id
				params.TaskId = &id
			} else {
				proj, err := findProject(cmd.Context(), client, projRaw)
				if err != nil {
					return err
				}
				id := proj.Id
				params.ProjectId = &id
			}

			items, err := client.ListAttachments(cmd.Context(), params)
			if err != nil {
				return err
			}

			out := cmd.OutOrStdout()
			switch format {
			case output.FormatJSON:
				return output.WriteJSON(out, items)
			case output.FormatYAML:
				return output.WriteYAML(out, items)
			}
			rows := make([][]string, 0, len(items))
			for _, a := range items {
				rows = append(rows, []string{
					a.Id.String(),
					a.FileName,
					a.ContentType,
					strconv.FormatInt(a.SizeBytes, 10),
					a.CreatedAt.Local().Format("2006-01-02 15:04"),
				})
			}
			return output.WriteTable(out, []string{"ID", "NAME", "TYPE", "SIZE", "CREATED"}, rows)
		},
	}
	cmd.Flags().StringVar(&taskFlag, "task", "", "List attachments of a task (KEY or ID)")
	cmd.Flags().StringVar(&projectFlag, "project", "", "List attachments of a project (prefix, name, or ID)")
	cmd.Flags().StringVarP(&outputFormat, "output", "o", "table", "Output format: table|json|yaml")
	return cmd
}

func newAttachmentsDlCmd(profileFlag *string) *cobra.Command {
	var (
		outputPath string
		force      bool
	)
	cmd := &cobra.Command{
		Use:     "dl <ATTACHMENT_ID>",
		Aliases: []string{"download"},
		Short:   "Download an attachment with the current credentials",
		Args:    cobra.ExactArgs(1),
		RunE: func(cmd *cobra.Command, args []string) error {
			id, err := parseAttachmentID(args[0])
			if err != nil {
				return err
			}
			client, err := resolveClient(cmd, *profileFlag)
			if err != nil {
				return err
			}
			body, serverName, err := client.DownloadAttachment(cmd.Context(), id)
			if err != nil {
				return err
			}
			defer func() { _ = body.Close() }()

			if strings.TrimSpace(outputPath) == "-" {
				_, err := io.Copy(cmd.OutOrStdout(), body)
				return err
			}

			target := resolveDownloadTarget(outputPath, serverName, id)
			flags := os.O_WRONLY | os.O_CREATE | os.O_EXCL
			if force {
				flags = os.O_WRONLY | os.O_CREATE | os.O_TRUNC
			}
			f, err := os.OpenFile(target, flags, 0o644)
			if err != nil {
				if os.IsExist(err) {
					return fmt.Errorf("目标文件 %q 已存在，使用 --force 覆盖或通过 -o 指定其他路径", target)
				}
				return fmt.Errorf("无法写入 %q: %w", target, err)
			}
			n, copyErr := io.Copy(f, body)
			closeErr := f.Close()
			if copyErr != nil {
				_ = os.Remove(target)
				return fmt.Errorf("下载附件失败: %w", copyErr)
			}
			if closeErr != nil {
				return closeErr
			}
			_, err = fmt.Fprintf(cmd.OutOrStdout(), "Downloaded %s (%d bytes) -> %s\n", id.String(), n, target)
			return err
		},
	}
	cmd.Flags().StringVarP(&outputPath, "output", "o", "", "Destination file or directory ('-' for stdout; default: server file name in the current directory)")
	cmd.Flags().BoolVar(&force, "force", false, "Overwrite the destination file if it already exists")
	return cmd
}

// resolveDownloadTarget 根据 -o、服务端文件名与附件 ID 推导本地保存路径；文件名统一取 Base 以避免路径穿越。
func resolveDownloadTarget(outputPath, serverName string, id openapi_types.UUID) string {
	name := filepath.Base(strings.TrimSpace(serverName))
	if name == "" || name == "." || name == ".." || name == string(filepath.Separator) {
		name = "attachment-" + id.String()
	}
	trimmed := strings.TrimSpace(outputPath)
	if trimmed == "" {
		return name
	}
	if info, err := os.Stat(trimmed); err == nil && info.IsDir() {
		return filepath.Join(trimmed, name)
	}
	return trimmed
}

func newAttachmentsRmCmd(profileFlag *string) *cobra.Command {
	return &cobra.Command{
		Use:     "rm <ATTACHMENT_ID>",
		Aliases: []string{"delete"},
		Short:   "Delete an attachment",
		Args:    cobra.ExactArgs(1),
		RunE: func(cmd *cobra.Command, args []string) error {
			id, err := parseAttachmentID(args[0])
			if err != nil {
				return err
			}
			client, err := resolveClient(cmd, *profileFlag)
			if err != nil {
				return err
			}
			if err := client.DeleteAttachment(cmd.Context(), id); err != nil {
				return err
			}
			_, err = fmt.Fprintf(cmd.OutOrStdout(), "Deleted attachment %s\n", id.String())
			return err
		},
	}
}
