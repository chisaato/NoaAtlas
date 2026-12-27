package tui

import "strings"

// PriorityPickerOptions 返回优先级内联选择器的静态候选列表。
func PriorityPickerOptions() []PickerOption {
	return []PickerOption{
		{Label: "Urgent", Value: "Urgent"},
		{Label: "High", Value: "High"},
		{Label: "Medium", Value: "Medium"},
		{Label: "Low", Value: "Low"},
		{Label: "None", Value: "None"},
	}
}

// FilterPickerOptions 按关键字对选择器候选项做纯内存模糊过滤。
func FilterPickerOptions(options []PickerOption, query string) []PickerOption {
	q := strings.ToLower(strings.TrimSpace(query))
	if q == "" {
		return options
	}
	out := make([]PickerOption, 0, len(options))
	for _, opt := range options {
		if FuzzyContains(strings.ToLower(opt.Label+" "+opt.Value), q) {
			out = append(out, opt)
		}
	}
	return out
}

// MovePickerIndex 在 [0, count-1] 范围内安全移动选择器光标。
func MovePickerIndex(idx, delta, count int) int {
	if count <= 0 {
		return 0
	}
	next := idx + delta
	if next < 0 {
		return 0
	}
	if next >= count {
		return count - 1
	}
	return next
}
