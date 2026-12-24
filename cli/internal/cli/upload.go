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
		Use:   "upload <file>",
		Short: "Upload a file or image attachment and print a Markdown link",
		Args:  cobra.ExactArgs(1),
		RunE: func(cmd *cobra.Command, args []string) error {
			filePath := strings.TrimSpace(args[0])
			info, err := os.Stat(filePath)
			if err != nil {
				return fmt.Errorf("无法读取本地文件 %q: %w", filePath, err)
			}
			if info.IsDir() {
				return fmt.Errorf("%q 是目录，请指定要上传的文件", filePath)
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

			uploaded, err := client.UploadAttachment(ctx, filePath, projectID, taskID)
			if err != nil {
				return err
			}

			fullURL := resolveAttachmentURL(client.BaseURL(), uploaded.Url)
			md := formatAttachmentMarkdown(uploaded.FileName, fullURL, uploaded.IsImage)

			out := cmd.OutOrStdout()
			switch format {
			case output.FormatJSON:
				payload := uploadOutputPayload{
					AttachmentResponse: *uploaded,
					Markdown:           md,
				}
				payload.Url = fullURL
				return output.WriteJSON(out, payload)
			case output.FormatTable:
				headers := []string{"ID", "NAME", "TYPE", "SIZE", "URL"}
				rows := [][]string{{
					uploaded.Id.String(),
					uploaded.FileName,
					uploaded.ContentType,
					strconv.FormatInt(uploaded.SizeBytes, 10),
					fullURL,
				}}
				return output.WriteTable(out, headers, rows)
			default:
				_, err = fmt.Fprintln(out, md)
				return err
			}
		},
	}

	cmd.Flags().StringVar(&taskFlag, "task", "", "Associate attachment with a task (KEY or ID)")
	cmd.Flags().StringVar(&projectFlag, "project", "", "Associate attachment with a project (prefix, name, or ID)")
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
