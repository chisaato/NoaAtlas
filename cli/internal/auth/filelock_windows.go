//go:build windows

package auth

import (
	"fmt"
	"os"
	"path/filepath"
	"time"
)

// WithRefreshLock 在 Windows 上通过排他创建锁文件协调 Refresh Token 轮转。
func WithRefreshLock(lockPath string, fn func() error) error {
	dir := filepath.Dir(lockPath)
	if err := os.MkdirAll(dir, 0o700); err != nil {
		return fmt.Errorf("创建锁目录 %s 失败: %w", dir, err)
	}

	deadline := time.Now().Add(15 * time.Second)
	for {
		f, err := os.OpenFile(lockPath, os.O_CREATE|os.O_EXCL|os.O_RDWR, 0o600)
		if err == nil {
			defer func() {
				_ = f.Close()
				_ = os.Remove(lockPath)
			}()
			return fn()
		}
		if !os.IsExist(err) {
			return fmt.Errorf("获取刷新互斥锁失败: %w", err)
		}
		if time.Now().After(deadline) {
			return fmt.Errorf("等待刷新互斥锁超时")
		}
		time.Sleep(50 * time.Millisecond)
	}
}
