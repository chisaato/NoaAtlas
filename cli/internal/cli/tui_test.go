package cli

import (
	"bytes"
	"strings"
	"testing"

	"github.com/spf13/cobra"
)

func TestBareAtlasNonTTYPrintsHelpWithoutStartingTUI(t *testing.T) {
	t.Setenv("ATLAS_LANG", "en")
	orig := runTUIProgram
	defer func() { runTUIProgram = orig }()

	called := false
	runTUIProgram = func(_ *cobra.Command, _ string, _ bool) error {
		called = true
		return nil
	}

	cmd := NewRootCmd()
	var out bytes.Buffer
	cmd.SetIn(strings.NewReader(""))
	cmd.SetOut(&out)
	cmd.SetErr(&out)
	cmd.SetArgs([]string{})

	if err := cmd.Execute(); err != nil {
		t.Fatalf("bare atlas non-TTY returned error: %v", err)
	}
	if called {
		t.Fatalf("expected bare atlas in non-TTY mode NOT to launch TUI")
	}
	if !strings.Contains(out.String(), "Available Commands:") {
		t.Fatalf("expected help output in non-TTY mode, got:\n%s", out.String())
	}
}

func TestAtlasTUISubcommandForwardsFlags(t *testing.T) {
	orig := runTUIProgram
	defer func() { runTUIProgram = orig }()

	var gotProfile string
	var gotNoImages bool
	called := false
	runTUIProgram = func(_ *cobra.Command, profile string, noImages bool) error {
		called = true
		gotProfile = profile
		gotNoImages = noImages
		return nil
	}

	cmd := NewRootCmd()
	cmd.SetArgs([]string{"tui", "--profile", "work", "--no-images"})
	if err := cmd.Execute(); err != nil {
		t.Fatalf("atlas tui returned error: %v", err)
	}
	if !called || gotProfile != "work" || !gotNoImages {
		t.Fatalf("unexpected runTUIProgram args: called=%v profile=%q noImages=%v", called, gotProfile, gotNoImages)
	}
}
