package cli

import (
	"bytes"
	"strings"
	"testing"
)

func TestVersionCmdOutputsInjectedMetadata(t *testing.T) {
	origVersion, origCommit, origDate := Version, Commit, Date
	defer func() {
		Version = origVersion
		Commit = origCommit
		Date = origDate
	}()

	Version = "1.2.3"
	Commit = "abc1234"
	Date = "2026-12-24T00:00:00Z"

	cmd := NewRootCmd()
	var out bytes.Buffer
	cmd.SetOut(&out)
	cmd.SetErr(&out)
	cmd.SetArgs([]string{"version"})

	if err := cmd.Execute(); err != nil {
		t.Fatalf("atlas version returned error: %v", err)
	}

	got := strings.TrimSpace(out.String())
	want := "atlas 1.2.3 (abc1234, 2026-12-24T00:00:00Z)"
	if got != want {
		t.Fatalf("unexpected version output:\ngot:  %q\nwant: %q", got, want)
	}
}
