package taskdoc

import (
	"bytes"
	"fmt"
	"strings"

	"gopkg.in/yaml.v3"
)

const (
	frontmatterDelimiter = "---"
	// CommentsMarker 标识导出 Markdown 中只读评论区的起始边界，避免往返编辑时污染任务描述。
	CommentsMarker = "<!-- noa-atlas:comments -->"
)

// Document 定义任务在 YAML frontmatter + Markdown 正文中的共享模型。
// 供 atlas edit 与后续 Markdown 导出（-o md / atlas export）共同复用。
type Document struct {
	Key      string `yaml:"key,omitempty"`
	Title    string `yaml:"title"`
	State    string `yaml:"state,omitempty"`
	Category string `yaml:"category,omitempty"`
	Priority string `yaml:"priority,omitempty"`
	Assignee string `yaml:"assignee,omitempty"`
	Cycle    string `yaml:"cycle,omitempty"`
	Parent   string `yaml:"parent,omitempty"`
	Project  string `yaml:"project,omitempty"`
	Emoji    string `yaml:"emoji,omitempty"`
	Body     string `yaml:"-"`
}

// FieldDiff 记录 before 与 after 之间发生变化的字段；
// 指针为 nil 表示未变化，指向空字符串 "" 表示显式清空该字段。
type FieldDiff struct {
	Title    *string
	State    *string
	Category *string
	Priority *string
	Assignee *string
	Cycle    *string
	Parent   *string
	Project  *string
	Emoji    *string
	Body     *string
}

// Empty 表示没有任何可提交的字段变更。
func (d FieldDiff) Empty() bool {
	return d.Title == nil &&
		d.State == nil &&
		d.Category == nil &&
		d.Priority == nil &&
		d.Assignee == nil &&
		d.Cycle == nil &&
		d.Parent == nil &&
		d.Project == nil &&
		d.Emoji == nil &&
		d.Body == nil
}

// Render 将任务文档序列化为 YAML frontmatter + Markdown 正文。
func Render(doc Document) ([]byte, error) {
	var buf bytes.Buffer
	buf.WriteString(frontmatterDelimiter)
	buf.WriteByte('\n')

	enc := yaml.NewEncoder(&buf)
	enc.SetIndent(2)
	if err := enc.Encode(doc); err != nil {
		return nil, fmt.Errorf("序列化 YAML frontmatter 失败: %w", err)
	}
	if err := enc.Close(); err != nil {
		return nil, fmt.Errorf("关闭 YAML 编码器失败: %w", err)
	}

	buf.WriteString(frontmatterDelimiter)
	buf.WriteByte('\n')

	body := normalizeBody(doc.Body)
	if body != "" {
		buf.WriteByte('\n')
		buf.WriteString(body)
		buf.WriteByte('\n')
	}
	return buf.Bytes(), nil
}

// Parse 解析 YAML frontmatter + Markdown 正文，严格拒绝未知字段与非法 YAML。
func Parse(raw []byte) (Document, error) {
	text := strings.ReplaceAll(string(raw), "\r\n", "\n")
	if !strings.HasPrefix(text, frontmatterDelimiter+"\n") {
		return Document{}, fmt.Errorf("缺少 YAML frontmatter 起始分隔符 ---")
	}

	rest := text[len(frontmatterDelimiter)+1:]
	closingIdx := strings.Index(rest, "\n"+frontmatterDelimiter)
	var fmRaw, bodyRaw string
	if strings.HasPrefix(rest, frontmatterDelimiter+"\n") {
		fmRaw = ""
		bodyRaw = rest[len(frontmatterDelimiter)+1:]
	} else if closingIdx >= 0 {
		fmRaw = rest[:closingIdx]
		afterClose := rest[closingIdx+1+len(frontmatterDelimiter):]
		if afterClose == "" {
			bodyRaw = ""
		} else if strings.HasPrefix(afterClose, "\n") {
			bodyRaw = afterClose[1:]
		} else {
			return Document{}, fmt.Errorf("YAML frontmatter 结束分隔符 --- 后必须换行或结束")
		}
	} else {
		return Document{}, fmt.Errorf("缺少 YAML frontmatter 结束分隔符 ---")
	}

	var doc Document
	if strings.TrimSpace(fmRaw) != "" {
		dec := yaml.NewDecoder(strings.NewReader(fmRaw))
		dec.KnownFields(true)
		if err := dec.Decode(&doc); err != nil {
			return Document{}, fmt.Errorf("解析 YAML frontmatter 失败: %w", err)
		}
	}

	doc.Title = strings.TrimSpace(doc.Title)
	doc.State = strings.TrimSpace(doc.State)
	doc.Category = strings.TrimSpace(doc.Category)
	doc.Priority = strings.TrimSpace(doc.Priority)
	doc.Assignee = strings.TrimSpace(doc.Assignee)
	doc.Cycle = strings.TrimSpace(doc.Cycle)
	doc.Parent = strings.TrimSpace(doc.Parent)
	doc.Project = strings.TrimSpace(doc.Project)
	doc.Emoji = strings.TrimSpace(doc.Emoji)
	doc.Body = StripCommentsSection(bodyRaw)
	return doc, nil
}

// StripCommentsSection 剥离由 CommentsMarker 标识的导出只读评论区。
// 正文中用户手写的 "## Comments" 不带该标记，会被完整保留。
func StripCommentsSection(body string) string {
	body = normalizeBody(body)
	if body == "" {
		return ""
	}
	if body == CommentsMarker || strings.HasPrefix(body, CommentsMarker+"\n") {
		return ""
	}
	if idx := strings.Index(body, "\n"+CommentsMarker+"\n"); idx >= 0 {
		return normalizeBody(body[:idx])
	}
	if strings.HasSuffix(body, "\n"+CommentsMarker) {
		return normalizeBody(body[:len(body)-len("\n"+CommentsMarker)])
	}
	return body
}

// Diff 计算两个任务文档之间的结构化字段差异。
func Diff(before, after Document) FieldDiff {
	var diff FieldDiff
	if b, a := strings.TrimSpace(before.Title), strings.TrimSpace(after.Title); b != a {
		diff.Title = ptr(a)
	}
	if b, a := strings.TrimSpace(before.State), strings.TrimSpace(after.State); b != a {
		diff.State = ptr(a)
	}
	if b, a := strings.TrimSpace(before.Category), strings.TrimSpace(after.Category); b != a {
		diff.Category = ptr(a)
	}
	if b, a := strings.TrimSpace(before.Priority), strings.TrimSpace(after.Priority); b != a {
		diff.Priority = ptr(a)
	}
	if b, a := strings.TrimSpace(before.Assignee), strings.TrimSpace(after.Assignee); b != a {
		diff.Assignee = ptr(a)
	}
	if b, a := strings.TrimSpace(before.Cycle), strings.TrimSpace(after.Cycle); b != a {
		diff.Cycle = ptr(a)
	}
	if b, a := strings.TrimSpace(before.Parent), strings.TrimSpace(after.Parent); b != a {
		diff.Parent = ptr(a)
	}
	if b, a := strings.TrimSpace(before.Project), strings.TrimSpace(after.Project); a != "" && !strings.EqualFold(b, a) {
		diff.Project = ptr(a)
	}
	if b, a := strings.TrimSpace(before.Emoji), strings.TrimSpace(after.Emoji); b != a {
		diff.Emoji = ptr(a)
	}
	if b, a := normalizeBody(before.Body), normalizeBody(after.Body); b != a {
		diff.Body = ptr(a)
	}
	return diff
}

func normalizeBody(s string) string {
	s = strings.ReplaceAll(s, "\r\n", "\n")
	return strings.Trim(s, "\n")
}

func ptr(s string) *string {
	return &s
}
