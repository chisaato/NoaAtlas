package cli

import (
	"fmt"
	"os"
	"strings"

	openapi_types "github.com/oapi-codegen/runtime/types"
	"github.com/spf13/cobra"

	"noa-atlas/cli/internal/api"
)

// attachOptions 汇总写任务命令（create / patch / comment）共用的 --attach 系列 flag。
type attachOptions struct {
	files       []string
	appendLinks bool
}

func (o *attachOptions) bind(cmd *cobra.Command) {
	cmd.Flags().StringSliceVar(&o.files, "attach", nil, "Upload local file(s) and bind them to the task (repeatable)")
	cmd.Flags().BoolVar(&o.appendLinks, "append-attach-links", false, "Append Markdown links of uploaded attachments to the task body / comment")
}

// validate 在发起任何写请求前校验附件文件，避免任务已创建后才发现文件缺失。
func (o *attachOptions) validate() error {
	cleaned := make([]string, 0, len(o.files))
	for _, f := range o.files {
		p := strings.TrimSpace(f)
		if p == "" {
			continue
		}
		info, err := os.Stat(p)
		if err != nil {
			return fmt.Errorf("无法读取 --attach 文件 %q: %w", p, err)
		}
		if info.IsDir() {
			return fmt.Errorf("--attach 的 %q 是目录，请指定文件", p)
		}
		cleaned = append(cleaned, p)
	}
	o.files = cleaned
	if o.appendLinks && len(o.files) == 0 {
		return fmt.Errorf("--append-attach-links 需要同时提供至少一个 --attach 文件")
	}
	return nil
}

func (o *attachOptions) active() bool { return len(o.files) > 0 }

// uploadTaskAttachments 依次上传文件并绑定到指定任务，返回结果与可直接拼接的 Markdown 链接块。
func uploadTaskAttachments(cmd *cobra.Command, client *api.AtlasClient, files []string, projectID, taskID openapi_types.UUID) ([]api.AttachmentResponse, string, error) {
	uploaded := make([]api.AttachmentResponse, 0, len(files))
	for _, f := range files {
		pid, tid := projectID, taskID
		att, err := client.UploadAttachment(cmd.Context(), f, &pid, &tid)
		if err != nil {
			return uploaded, "", fmt.Errorf("上传附件 %q 失败（已成功上传 %d/%d 个）: %w", f, len(uploaded), len(files), err)
		}
		uploaded = append(uploaded, *att)
	}

	out := cmd.OutOrStdout()
	if _, err := fmt.Fprintf(out, "Attached %d file(s):\n", len(uploaded)); err != nil {
		return uploaded, "", err
	}
	lines := make([]string, 0, len(uploaded))
	for _, att := range uploaded {
		link := formatAttachmentMarkdown(att.FileName, resolveAttachmentURL(client.BaseURL(), att.Url), att.IsImage)
		lines = append(lines, link)
		if _, err := fmt.Fprintf(out, "  %s  %s\n", att.Id.String(), link); err != nil {
			return uploaded, "", err
		}
	}
	return uploaded, strings.Join(lines, "\n"), nil
}

// appendBlock 将 block 以空行分隔追加到 base 末尾；base 为空时直接返回 block。
func appendBlock(base, block string) string {
	trimmed := strings.TrimRight(base, "\n ")
	if trimmed == "" {
		return block
	}
	return trimmed + "\n\n" + block
}

// finishPatchExtras 在 patch 主体成功后处理附件上传、正文追加附件链接与收口摘要评论。
func finishPatchExtras(cmd *cobra.Command, client *api.AtlasClient, task *api.TaskDetailResponse, attach attachOptions, summary string, summaryProvided bool) error {
	if attach.active() {
		_, links, err := uploadTaskAttachments(cmd, client, attach.files, task.ProjectId, task.Id)
		if err != nil {
			return fmt.Errorf("任务 %s 已更新，但%w", task.DisplayKey, err)
		}
		if attach.appendLinks {
			current := ""
			if task.DescriptionMd != nil {
				current = *task.DescriptionMd
			}
			if _, err := client.PatchTask(cmd.Context(), task.DisplayKey, map[string]any{"descriptionMd": appendBlock(current, links)}); err != nil {
				return fmt.Errorf("任务 %s 已更新且附件已上传，但追加附件链接到正文失败: %w", task.DisplayKey, err)
			}
		}
	}
	if summaryProvided {
		if _, err := client.AddTaskComment(cmd.Context(), task.DisplayKey, strings.TrimSpace(summary), true); err != nil {
			return fmt.Errorf("任务 %s 已更新，但发布收口摘要评论失败: %w", task.DisplayKey, err)
		}
		if _, err := fmt.Fprintf(cmd.OutOrStdout(), "Posted agent summary on %s\n", task.DisplayKey); err != nil {
			return err
		}
	}
	return nil
}
