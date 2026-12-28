package output

import (
	"encoding/json"
	"fmt"
	"io"
	"strings"
	"text/tabwriter"

	"gopkg.in/yaml.v3"
)

// Format 表示统一的 CLI 输出格式。
type Format string

const (
	FormatTable Format = "table"
	FormatWide  Format = "wide"
	FormatJSON  Format = "json"
	FormatYAML  Format = "yaml"
	FormatMD    Format = "md"
)

// ParseFormat 校验并规范化 -o 参数值。
func ParseFormat(raw string) (Format, error) {
	switch Format(strings.ToLower(strings.TrimSpace(raw))) {
	case "", FormatTable:
		return FormatTable, nil
	case FormatWide:
		return FormatWide, nil
	case FormatJSON:
		return FormatJSON, nil
	case FormatYAML:
		return FormatYAML, nil
	case FormatMD:
		return FormatMD, nil
	default:
		return "", fmt.Errorf("不支持的输出格式 %q，可选值: table|wide|json|yaml|md", raw)
	}
}

// ParseFormatAllowed 校验并规范化 -o 参数值，并限制在允许的输出格式集合内。
func ParseFormatAllowed(raw string, allowed ...Format) (Format, error) {
	f, err := ParseFormat(raw)
	if err != nil {
		return "", formatNotAllowedError(raw, allowed)
	}
	if len(allowed) == 0 {
		return f, nil
	}
	for _, candidate := range allowed {
		if f == candidate {
			return f, nil
		}
	}
	return "", formatNotAllowedError(raw, allowed)
}

func formatNotAllowedError(raw string, allowed []Format) error {
	if len(allowed) == 0 {
		return fmt.Errorf("不支持的输出格式 %q，可选值: table|wide|json|yaml|md", raw)
	}
	names := make([]string, 0, len(allowed))
	for _, f := range allowed {
		names = append(names, string(f))
	}
	return fmt.Errorf("不支持的输出格式 %q，可选值: %s", raw, strings.Join(names, "|"))
}

// WriteJSON 以带缩进的 JSON 格式输出数据。
func WriteJSON(w io.Writer, data any) error {
	enc := json.NewEncoder(w)
	enc.SetIndent("", "  ")
	return enc.Encode(data)
}

// WriteYAML 以 YAML 格式输出数据（通过 JSON 中转确保与 json tag 保持完全一致）。
func WriteYAML(w io.Writer, data any) error {
	raw, err := json.Marshal(data)
	if err != nil {
		return err
	}
	var generic any
	if err := json.Unmarshal(raw, &generic); err != nil {
		return err
	}
	enc := yaml.NewEncoder(w)
	enc.SetIndent(2)
	defer func() { _ = enc.Close() }()
	return enc.Encode(generic)
}

// WriteTable 输出对齐的制表符表格。
func WriteTable(w io.Writer, headers []string, rows [][]string) error {
	tw := tabwriter.NewWriter(w, 0, 2, 2, ' ', 0)
	if _, err := fmt.Fprintln(tw, strings.Join(headers, "\t")); err != nil {
		return err
	}
	for _, row := range rows {
		if _, err := fmt.Fprintln(tw, strings.Join(row, "\t")); err != nil {
			return err
		}
	}
	return tw.Flush()
}
