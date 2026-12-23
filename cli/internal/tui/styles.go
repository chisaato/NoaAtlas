package tui

import "github.com/charmbracelet/lipgloss"

var (
	colorPrimary = lipgloss.Color("63")
	colorActive  = lipgloss.Color("81")
	colorMuted   = lipgloss.Color("241")
	colorText    = lipgloss.Color("252")
	colorError   = lipgloss.Color("203")
	colorSuccess = lipgloss.Color("78")
	colorWarn    = lipgloss.Color("214")
	colorBgBar   = lipgloss.Color("236")

	headerStyle = lipgloss.NewStyle().
			Bold(true).
			Foreground(lipgloss.Color("230")).
			Background(colorPrimary).
			Padding(0, 1)

	paneStyle = lipgloss.NewStyle().
			Border(lipgloss.RoundedBorder()).
			BorderForeground(lipgloss.Color("238")).
			Padding(0, 1)

	activePaneStyle = lipgloss.NewStyle().
			Border(lipgloss.RoundedBorder()).
			BorderForeground(colorActive).
			Padding(0, 1)

	paneTitleStyle = lipgloss.NewStyle().
			Bold(true).
			Foreground(colorMuted)

	activePaneTitleStyle = lipgloss.NewStyle().
				Bold(true).
				Foreground(colorActive)

	selectedItemStyle = lipgloss.NewStyle().
				Bold(true).
				Foreground(lipgloss.Color("230")).
				Background(colorPrimary)

	normalItemStyle = lipgloss.NewStyle().
			Foreground(colorText)

	mutedStyle = lipgloss.NewStyle().
			Foreground(colorMuted)

	statusMsgStyle = lipgloss.NewStyle().
			Foreground(colorSuccess).
			Padding(0, 1)

	statusErrStyle = lipgloss.NewStyle().
			Foreground(colorError).
			Bold(true).
			Padding(0, 1)

	shortcutBarStyle = lipgloss.NewStyle().
				Background(colorBgBar).
				Foreground(colorText).
				Padding(0, 1)

	keyBadgeStyle = lipgloss.NewStyle().
			Bold(true).
			Foreground(colorActive)

	inputBarStyle = lipgloss.NewStyle().
			Border(lipgloss.NormalBorder(), true, false, false, false).
			BorderForeground(colorActive).
			Padding(0, 1)

	modalStyle = lipgloss.NewStyle().
			Border(lipgloss.DoubleBorder()).
			BorderForeground(colorActive).
			Padding(1, 2)

	modalTitleStyle = lipgloss.NewStyle().
			Bold(true).
			Foreground(colorActive)

	groupTitleStyle = lipgloss.NewStyle().
			Bold(true).
			Foreground(colorWarn)
)

func priorityBadge(p string) string {
	switch p {
	case "Urgent":
		return lipgloss.NewStyle().Foreground(lipgloss.Color("196")).Bold(true).Render("!")
	case "High":
		return lipgloss.NewStyle().Foreground(lipgloss.Color("208")).Render("↑")
	case "Medium":
		return lipgloss.NewStyle().Foreground(lipgloss.Color("220")).Render("•")
	case "Low":
		return lipgloss.NewStyle().Foreground(lipgloss.Color("245")).Render("↓")
	default:
		return mutedStyle.Render("·")
	}
}
