package main

import (
	"os"
	"path/filepath"
	"testing"
)

func TestExportAndImportPO_RoundTrip(t *testing.T) {
	dir := t.TempDir()
	enPath := filepath.Join(dir, "en.yaml")
	zhPath := filepath.Join(dir, "zh-CN.yaml")
	poPath := filepath.Join(dir, "zh-CN.po")
	reimportedPath := filepath.Join(dir, "reimported.yaml")

	if err := os.WriteFile(enPath, []byte("cmd.root.short: NoaAtlas CLI\nusage.footer: Use \"atlas --help\"\n"), 0o600); err != nil {
		t.Fatal(err)
	}
	if err := os.WriteFile(zhPath, []byte("cmd.root.short: NoaAtlas 命令行\nusage.footer: 使用 \"atlas --help\"\n"), 0o600); err != nil {
		t.Fatal(err)
	}

	if err := run([]string{"export-po", "--source", enPath, "--target", zhPath, "--lang", "zh-CN", "--out", poPath}); err != nil {
		t.Fatalf("export-po failed: %v", err)
	}
	if err := run([]string{"import-po", "--in", poPath, "--out", reimportedPath}); err != nil {
		t.Fatalf("import-po failed: %v", err)
	}

	got, err := readYAMLMap(reimportedPath)
	if err != nil {
		t.Fatalf("read reimported: %v", err)
	}
	if got["cmd.root.short"] != "NoaAtlas 命令行" || got["usage.footer"] != `使用 "atlas --help"` {
		t.Fatalf("round-trip mismatch: %+v", got)
	}
}
