package cli

import (
	"fmt"
	"io"
	"os"
	"strings"
	"unicode/utf8"

	"github.com/spf13/cobra"
)

// maxTextInputBytes 限制 --body-file / --summary-file 可读取的最大体积（2MB），防止误传大文件。
const maxTextInputBytes = 2 << 20

// readTextFlagOrFile 解析「内联文本 flag」与「文件 flag」二选一的文本输入。
// 返回 (text, provided, err)：provided 表示用户通过任一方式显式提供了内容。
// 文件路径为 "-" 时从 cmd 的 stdin 读取；两者同时提供时报互斥错误。
func readTextFlagOrFile(cmd *cobra.Command, inline, inlineFlag, filePath, fileFlag string) (string, bool, error) {
	inlineProvided := cmd.Flags().Changed(inlineFlag) || inline != ""
	trimmedPath := strings.TrimSpace(filePath)
	if inlineProvided && trimmedPath != "" {
		return "", false, fmt.Errorf("--%s 与 --%s 不能同时使用，请二选一", inlineFlag, fileFlag)
	}
	if trimmedPath == "" {
		return inline, inlineProvided, nil
	}

	var reader io.Reader
	if trimmedPath == "-" {
		reader = cmd.InOrStdin()
	} else {
		info, err := os.Stat(trimmedPath)
		if err != nil {
			return "", false, fmt.Errorf("无法读取 --%s 指定的文件 %q: %w", fileFlag, trimmedPath, err)
		}
		if info.IsDir() {
			return "", false, fmt.Errorf("--%s 指定的 %q 是目录，请提供文本文件", fileFlag, trimmedPath)
		}
		f, err := os.Open(trimmedPath)
		if err != nil {
			return "", false, fmt.Errorf("无法打开 --%s 指定的文件 %q: %w", fileFlag, trimmedPath, err)
		}
		defer func() { _ = f.Close() }()
		reader = f
	}

	raw, err := io.ReadAll(io.LimitReader(reader, maxTextInputBytes+1))
	if err != nil {
		return "", false, fmt.Errorf("读取 --%s 输入失败: %w", fileFlag, err)
	}
	if len(raw) > maxTextInputBytes {
		return "", false, fmt.Errorf("--%s 输入超过 %dMB 上限，请精简内容或改用附件上传", fileFlag, maxTextInputBytes>>20)
	}
	if !utf8.Valid(raw) {
		return "", false, fmt.Errorf("--%s 输入不是有效的 UTF-8 文本", fileFlag)
	}
	return string(raw), true, nil
}
