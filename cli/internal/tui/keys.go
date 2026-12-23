package tui

import (
	"fmt"
	"strings"
)

// KeyHint 定义一条快捷键提示。
type KeyHint struct {
	Key  string
	Desc string
}

// KeyGroup 定义 Cheat Sheet 中的一个快捷键分组。
type KeyGroup struct {
	Title string
	Items []KeyHint
}

// CheatSheetGroups 是全部 TUI 快捷键的单一定义源，供 Cheat Sheet 浮层渲染与测试断言复用。
func CheatSheetGroups() []KeyGroup {
	return []KeyGroup{
		{
			Title: "导航与视图 (Navigation)",
			Items: []KeyHint{
				{Key: "j / k / ↑ / ↓", Desc: "上下移动或滚动详情"},
				{Key: "h / l / Tab / Shift+Tab", Desc: "切换焦点区域（侧栏 / 列表 / 详情）"},
				{Key: "Enter", Desc: "确认选择（切换项目/视图或打开详情）"},
				{Key: "[", Desc: "折叠 / 展开左侧导航栏"},
				{Key: "r", Desc: "刷新当前列表与详情"},
				{Key: "q / Ctrl+C", Desc: "退出 TUI（浮层打开时优先关闭）"},
			},
		},
		{
			Title: "搜索与查询 (Search & JQL)",
			Items: []KeyHint{
				{Key: "/", Desc: "实时模糊过滤当前任务列表"},
				{Key: "J / :", Desc: "打开 JQL 查询输入栏（回车拉取）"},
			},
		},
		{
			Title: "任务编辑 (Edit & Actions)",
			Items: []KeyHint{
				{Key: "s", Desc: "修改状态（内联选择器）"},
				{Key: "p", Desc: "修改优先级（内联选择器）"},
				{Key: "a", Desc: "修改指派人（内联选择器）"},
				{Key: "c", Desc: "修改周期 Cycle（内联选择器）"},
				{Key: "m", Desc: "发表评论（内联评论输入框）"},
				{Key: "e", Desc: "在 $EDITOR 中编辑当前任务（YAML + MD diff）"},
			},
		},
		{
			Title: "帮助 (Help)",
			Items: []KeyHint{
				{Key: "? / F1", Desc: "打开 / 关闭本 Cheat Sheet 浮层"},
				{Key: "Esc", Desc: "关闭当前浮层、取消输入或清除过滤"},
			},
		},
	}
}

// ContextHints 返回当前焦点与模式对应的底部常驻高频快捷键提示。
func ContextHints(focus FocusArea, mode Mode) []KeyHint {
	switch mode {
	case ModeCheatSheet:
		return []KeyHint{
			{Key: "Esc / q / ? / F1", Desc: "关闭 Cheat Sheet"},
		}
	case ModeFilter:
		return []KeyHint{
			{Key: "输入", Desc: "实时模糊过滤"},
			{Key: "Enter", Desc: "锁定结果"},
			{Key: "Esc", Desc: "清除并退出"},
			{Key: "?", Desc: "帮助"},
		}
	case ModeJQL:
		return []KeyHint{
			{Key: "输入", Desc: "JQL 语句"},
			{Key: "Enter", Desc: "执行查询"},
			{Key: "Esc", Desc: "取消"},
		}
	case ModePicker:
		return []KeyHint{
			{Key: "j/k", Desc: "选择"},
			{Key: "输入", Desc: "筛选"},
			{Key: "Enter", Desc: "确认"},
			{Key: "Esc", Desc: "取消"},
		}
	case ModeComment:
		return []KeyHint{
			{Key: "输入", Desc: "评论内容"},
			{Key: "Enter", Desc: "提交"},
			{Key: "Esc", Desc: "取消"},
		}
	}

	switch focus {
	case FocusSidebar:
		return []KeyHint{
			{Key: "j/k", Desc: "移动"},
			{Key: "Enter", Desc: "切换"},
			{Key: "l/Tab", Desc: "任务栏"},
			{Key: "[", Desc: "折叠"},
			{Key: "/", Desc: "过滤"},
			{Key: "J", Desc: "JQL"},
			{Key: "r", Desc: "刷新"},
			{Key: "?", Desc: "帮助"},
			{Key: "q", Desc: "退出"},
		}
	case FocusDetail:
		return []KeyHint{
			{Key: "j/k", Desc: "滚动"},
			{Key: "h/Tab", Desc: "返回列表"},
			{Key: "s", Desc: "状态"},
			{Key: "p", Desc: "优先级"},
			{Key: "a", Desc: "指派"},
			{Key: "c", Desc: "周期"},
			{Key: "m", Desc: "评论"},
			{Key: "e", Desc: "编辑"},
			{Key: "r", Desc: "刷新"},
			{Key: "?", Desc: "帮助"},
			{Key: "q", Desc: "退出"},
		}
	default:
		return []KeyHint{
			{Key: "j/k", Desc: "移动"},
			{Key: "Enter", Desc: "详情"},
			{Key: "/", Desc: "过滤"},
			{Key: "J", Desc: "JQL"},
			{Key: "s", Desc: "状态"},
			{Key: "p", Desc: "优先级"},
			{Key: "a", Desc: "指派"},
			{Key: "c", Desc: "周期"},
			{Key: "m", Desc: "评论"},
			{Key: "e", Desc: "编辑"},
			{Key: "r", Desc: "刷新"},
			{Key: "?", Desc: "帮助"},
			{Key: "q", Desc: "退出"},
		}
	}
}

func formatHints(hints []KeyHint) string {
	parts := make([]string, 0, len(hints))
	for _, h := range hints {
		parts = append(parts, fmt.Sprintf("%s %s", keyBadgeStyle.Render(h.Key), h.Desc))
	}
	return strings.Join(parts, "  ")
}
