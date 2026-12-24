package auth

import (
	"io"
	"os"
	"strings"
)

// LoginEnvMode 表示当前运行环境适用的 CLI PKCE 登录交互方式。
type LoginEnvMode int

const (
	// LoginEnvBrowser 桌面交互环境：监听本地回调并自动打开系统浏览器。
	LoginEnvBrowser LoginEnvMode = iota
	// LoginEnvHeadless Headless 或自动化环境：监听本地回调，仅输出授权 URL，不拉起浏览器。
	LoginEnvHeadless
	// LoginEnvRemoteManual 远程无桌面交互式 SSH 环境：输出授权 URL 并从 stdin 读取一次性授权码。
	LoginEnvRemoteManual
)

// ParseHeadlessEnv 解析 ATLAS_HEADLESS 环境变量，返回是否强制 Headless 以及是否显式配置。
func ParseHeadlessEnv(getenv func(string) string) (headless bool, ok bool) {
	if getenv == nil {
		return false, false
	}
	switch strings.ToLower(strings.TrimSpace(getenv("ATLAS_HEADLESS"))) {
	case "1", "true", "yes", "on":
		return true, true
	case "0", "false", "no", "off":
		return false, true
	default:
		return false, false
	}
}

// IsCharDevice 判断给定流是否为终端字符设备。
func IsCharDevice(stream any) bool {
	f, ok := stream.(*os.File)
	if !ok || f == nil {
		return false
	}
	info, err := f.Stat()
	if err != nil {
		return false
	}
	return (info.Mode() & os.ModeCharDevice) != 0
}

// IsInteractiveTerminal 判断标准输入输出是否均为交互式终端。
func IsInteractiveTerminal(in io.Reader, out io.Writer) bool {
	return IsCharDevice(in) && IsCharDevice(out)
}

// DetectLoginEnvMode 根据环境变量、终端交互状态与操作系统判定登录模式。
func DetectLoginEnvMode(in io.Reader, out io.Writer, goos string, getenv func(string) string) LoginEnvMode {
	if getenv == nil {
		getenv = os.Getenv
	}
	if headless, ok := ParseHeadlessEnv(getenv); ok {
		if headless {
			return LoginEnvHeadless
		}
		return LoginEnvBrowser
	}

	interactive := IsInteractiveTerminal(in, out)
	isCI := strings.TrimSpace(getenv("CI")) != "" || strings.EqualFold(strings.TrimSpace(getenv("TERM")), "dumb")
	if !interactive || isCI {
		return LoginEnvHeadless
	}

	hasGUI := true
	if goos != "darwin" && goos != "windows" {
		hasGUI = strings.TrimSpace(getenv("DISPLAY")) != "" || strings.TrimSpace(getenv("WAYLAND_DISPLAY")) != ""
	}
	isSSH := strings.TrimSpace(getenv("SSH_CONNECTION")) != "" ||
		strings.TrimSpace(getenv("SSH_CLIENT")) != "" ||
		strings.TrimSpace(getenv("SSH_TTY")) != ""

	if isSSH && !hasGUI {
		return LoginEnvRemoteManual
	}
	if !hasGUI {
		return LoginEnvHeadless
	}
	return LoginEnvBrowser
}
