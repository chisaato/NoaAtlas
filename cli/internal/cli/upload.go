package cli

import (
	"fmt"
	"os"
	"strconv"
	"strings"

	openapi_types "github.com/oapi-codegen/runtime/types"
	"github.com/spf13/cobra"

	"noa-atlas/cli/internal/api"
	"noa-atlas/cli/internal/output"
)

type uploadOutputPayload struct {
	api.AttachmentResponse
	Markdown string `json:"markdown"`
}

func newUploadCmd(profileFlag *string) *cobra.Command {
	var (
		taskFlag     string
		projectFlag  string
		outputFormat string
	)

	cmd := &cobra.Command{
		Use:   "upload <file>...",
		Short: "Upload one or more file/image attachments and print Markdown links",
		Args:  cobra.MinimumNArgs(1),
		RunE: func(cmd *cobra.Command, args []string) error {
			filePaths := make([]string, 0, len(args))
			for _, a := range args {
				filePath := strings.TrimSpace(a)
				info, err := os.Stat(filePath)
				if err != nil {
					return fmt.Errorf("无法读取本地文件 %q: %w", filePath, err)
				}
				if info.IsDir() {
					return fmt.Errorf("%q 是目录，请指定要上传的文件", filePath)
				}
				filePaths = append(filePaths, filePath)
			}

			format, err := output.ParseFormat(outputFormat)
			if err != nil {
				return err
			}
			switch format {
			case output.FormatMD, output.FormatJSON, output.FormatTable:
			default:
				return fmt.Errorf("upload 不支持输出格式 %q，可选值: md|json|table", outputFormat)
			}

			client, err := resolveClient(cmd, *profileFlag)
			if err != nil {
				return err
			}
			ctx := cmd.Context()

			var (
				projectID *openapi_types.UUID
				taskID    *openapi_types.UUID
			)
			if trimmedTask := strings.TrimSpace(taskFlag); trimmedTask != "" {
				task, err := client.GetTask(ctx, trimmedTask)
				if err != nil {
					return err
				}
				id := task.Id
				taskID = &id
			}
			if trimmedProj := strings.TrimSpace(projectFlag); trimmedProj != "" {
				proj, err := findProject(ctx, client, trimmedProj)
				if err != nil {
					return err
				}
				id := proj.Id
				projectID = &id
			}

			payloads := make([]uploadOutputPayload, 0, len(filePaths))
			for i, filePath := range filePaths {
				uploaded, err := client.UploadAttachment(ctx, filePath, projectID, taskID)
				if err != nil {
					if len(filePaths) > 1 {
						return fmt.Errorf("上传 %q 失败（已成功上传 %d/%d 个）: %w", filePath, i, len(filePaths), err)
					}
					return err
				}
				fullURL := resolveAttachmentURL(client.BaseURL(), uploaded.Url)
				payload := uploadOutputPayload{
					AttachmentResponse: *uploaded,
					Markdown:           formatAttachmentMarkdown(uploaded.FileName, fullURL, uploaded.IsImage),
				}
				payload.Url = fullURL
				payloads = append(payloads, payload)
			}

			out := cmd.OutOrStdout()
			switch format {
			case output.FormatJSON:
				// 单文件保持历史输出（单个对象），多文件输出对象数组
				if len(payloads) == 1 {
					return output.WriteJSON(out, payloads[0])
				}
				return output.WriteJSON(out, payloads)
			case output.FormatTable:
				headers := []string{"ID", "NAME", "TYPE", "SIZE", "URL"}
				rows := make([][]string, 0, len(payloads))
				for _, p := range payloads {
					rows = append(rows, []string{
						p.Id.String(),
						p.FileName,
						p.ContentType,
						strconv.FormatInt(p.SizeBytes, 10),
						p.Url,
					})
				}
				return output.WriteTable(out, headers, rows)
			default:
				for _, p := range payloads {
					if _, err := fmt.Fprintln(out, p.Markdown); err != nil {
						return err
					}
				}
				return nil
			}
		},
	}

	cmd.Flags().StringVar(&taskFlag, "task", "", "Associate attachment(s) with a task (KEY or ID)")
	cmd.Flags().StringVar(&projectFlag, "project", "", "Associate attachment(s) with a project (prefix, name, or ID)")
	cmd.Flags().StringVarP(&outputFormat, "output", "o", string(output.FormatMD), "Output format: md|json|table")
	return cmd
}

func resolveAttachmentURL(baseURL, rawPath string) string {
	trimmed := strings.TrimSpace(rawPath)
	if strings.HasPrefix(trimmed, "http://") || strings.HasPrefix(trimmed, "https://") {
		return trimmed
	}
	base := strings.TrimRight(strings.TrimSpace(baseURL), "/")
	if base == "" {
		return trimmed
	}
	if strings.HasPrefix(trimmed, "/") {
		return base + trimmed
	}
	return base + "/" + trimmed
}

func formatAttachmentMarkdown(fileName, url string, isImage bool) string {
	escapedName := strings.ReplaceAll(fileName, "[", `\[`)
	escapedName = strings.ReplaceAll(escapedName, "]", `\]`)
	if isImage {
		return fmt.Sprintf("![%s](%s)", escapedName, url)
	}
	return fmt.Sprintf("[%s](%s)", escapedName, url)
}
