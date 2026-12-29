//go:build windows

package fsutil

import (
	"fmt"
	"os"
	"path/filepath"
	"time"
)

// WithFileLock 在 Windows 上通过排他创建锁文件实现跨进程互斥锁。
func WithFileLock(lockPath string, fn func() error) error {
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
			return fmt.Errorf("获取互斥锁 %s 失败: %w", lockPath, err)
		}
		if time.Now().After(deadline) {
			return fmt.Errorf("等待互斥锁 %s 超时", lockPath)
		}
		time.Sleep(50 * time.Millisecond)
	}
}
