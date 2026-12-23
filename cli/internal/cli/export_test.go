package cli_test

import (
	"os"
	"path/filepath"
	"strings"
	"testing"

	"noa-atlas/cli/internal/taskdoc"
)

func TestMarkdownOutput_AndRoundTrip(t *testing.T) {
	m := newMockContractServer(t)
	setupTestEnv(t, m.server.URL)

	singleCases := [][]string{
		{"get", "t", "NOA-42", "-o", "md"},
		{"describe", "task", "NOA-42", "-o", "md"},
		{"view", "NOA-42", "-o", "md"},
	}

	for _, args := range singleCases {
		t.Run(strings.Join(args, " "), func(t *testing.T) {
			out, err := runCLI(t, args, nil)
			if err != nil {
				t.Fatalf("command %v failed: %v", args, err)
			}
			doc, err := taskdoc.Parse([]byte(out))
			if err != nil {
				t.Fatalf("exported markdown failed taskdoc.Parse: %v\noutput:\n%s", err, out)
			}
			if doc.Key != "NOA-42" {
				t.Errorf("Key = %q, want NOA-42", doc.Key)
			}
			if doc.Title != "Implement Ticket 04" {
				t.Errorf("Title = %q, want Implement Ticket 04", doc.Title)
			}
			if doc.State != "Todo" || doc.Category != "Open" || doc.Priority != "Medium" {
				t.Errorf("unexpected state/category/priority: %+v", doc)
			}
			if doc.Assignee != "alice" || doc.Cycle != "Sprint 12" || doc.Project != "NOA" {
				t.Errorf("unexpected assignee/cycle/project: %+v", doc)
			}
			if !strings.Contains(doc.Body, "Initial body") {
				t.Errorf("expected body to contain task description, got:\n%s", doc.Body)
			}
			if !strings.Contains(doc.Body, "## Comments") || !strings.Contains(doc.Body, "Looks good to start!") {
				t.Errorf("expected body to contain comments section, got:\n%s", doc.Body)
			}
		})
	}

	t.Run("get tasks -o md", func(t *testing.T) {
		out, err := runCLI(t, []string{"get", "tasks", "-o", "md"}, nil)
		if err != nil {
			t.Fatalf("get tasks -o md failed: %v", err)
		}
		if !strings.Contains(out, "key: NOA-42") || !strings.Contains(out, "title: Implement Ticket 04") || !strings.Contains(out, "Initial body") {
			t.Fatalf("unexpected list markdown output:\n%s", out)
		}
		doc, err := taskdoc.Parse([]byte(out))
		if err != nil {
			t.Fatalf("single-item list markdown should parse cleanly: %v\n%s", err, out)
		}
		if doc.Key != "NOA-42" {
			t.Fatalf("Key = %q, want NOA-42", doc.Key)
		}
	})
}

func TestExportCommand_SingleProjectAndView(t *testing.T) {
	m := newMockContractServer(t)
	setupTestEnv(t, m.server.URL)

	t.Run("export single task to file", func(t *testing.T) {
		dest := filepath.Join(t.TempDir(), "nested", "custom.md")
		out, err := runCLI(t, []string{"export", "NOA-42", "--to", dest}, nil)
		if err != nil {
			t.Fatalf("export single file failed: %v", err)
		}
		if !strings.Contains(out, dest) {
			t.Errorf("expected output to reference %s, got: %s", dest, out)
		}
		raw, err := os.ReadFile(dest)
		if err != nil {
			t.Fatalf("read exported file: %v", err)
		}
		doc, err := taskdoc.Parse(raw)
		if err != nil {
			t.Fatalf("exported file failed taskdoc.Parse: %v\n%s", err, string(raw))
		}
		if doc.Key != "NOA-42" || !strings.Contains(doc.Body, "Looks good to start!") {
			t.Fatalf("unexpected exported doc: %+v", doc)
		}
	})

	t.Run("export single task to directory", func(t *testing.T) {
		dir := t.TempDir()
		_, err := runCLI(t, []string{"export", "NOA-42", "--to", dir}, nil)
		if err != nil {
			t.Fatalf("export single to dir failed: %v", err)
		}
		expected := filepath.Join(dir, "NOA-42.md")
		raw, err := os.ReadFile(expected)
		if err != nil {
			t.Fatalf("expected %s to exist: %v", expected, err)
		}
		if _, err := taskdoc.Parse(raw); err != nil {
			t.Fatalf("taskdoc.Parse failed: %v", err)
		}
	})

	t.Run("export project batch auto-detect", func(t *testing.T) {
		dir := filepath.Join(t.TempDir(), "proj-export")
		out, err := runCLI(t, []string{"export", "NOA", "--to", dir}, nil)
		if err != nil {
			t.Fatalf("export project failed: %v", err)
		}
		if !strings.Contains(out, "Exported 1 task") {
			t.Errorf("unexpected summary output: %s", out)
		}
		if !strings.Contains(m.lastListQuery, "projectId="+testProjectID) {
			t.Errorf("expected projectId filter in query, got %q", m.lastListQuery)
		}
		raw, err := os.ReadFile(filepath.Join(dir, "NOA-42.md"))
		if err != nil {
			t.Fatalf("expected NOA-42.md in %s: %v", dir, err)
		}
		doc, err := taskdoc.Parse(raw)
		if err != nil {
			t.Fatalf("batch exported doc failed taskdoc.Parse: %v", err)
		}
		if doc.Key != "NOA-42" || !strings.Contains(doc.Body, "## Comments") {
			t.Fatalf("unexpected batch doc: %+v", doc)
		}
	})

	t.Run("export view batch auto-detect", func(t *testing.T) {
		dir := filepath.Join(t.TempDir(), "view-export")
		_, err := runCLI(t, []string{"export", "Ready Work", "--to", dir}, nil)
		if err != nil {
			t.Fatalf("export view failed: %v", err)
		}
		if !strings.Contains(m.lastListQuery, "jql=") {
			t.Errorf("expected jql filter in query, got %q", m.lastListQuery)
		}
		if _, err := os.Stat(filepath.Join(dir, "NOA-42.md")); err != nil {
			t.Fatalf("expected NOA-42.md in view export dir: %v", err)
		}
	})

	t.Run("export with explicit --project and --view flags", func(t *testing.T) {
		projDir := t.TempDir()
		if _, err := runCLI(t, []string{"export", "--project", "NOA", "--to", projDir}, nil); err != nil {
			t.Fatalf("export --project failed: %v", err)
		}
		if _, err := os.Stat(filepath.Join(projDir, "NOA-42.md")); err != nil {
			t.Fatalf("expected NOA-42.md: %v", err)
		}

		viewDir := t.TempDir()
		if _, err := runCLI(t, []string{"export", "--view", "Ready Work", "--to", viewDir}, nil); err != nil {
			t.Fatalf("export --view failed: %v", err)
		}
		if _, err := os.Stat(filepath.Join(viewDir, "NOA-42.md")); err != nil {
			t.Fatalf("expected NOA-42.md: %v", err)
		}
	})

	t.Run("export project refuses existing regular file as --to", func(t *testing.T) {
		file := filepath.Join(t.TempDir(), "exists.md")
		if err := os.WriteFile(file, []byte("hello"), 0o600); err != nil {
			t.Fatalf("write temp file: %v", err)
		}
		if _, err := runCLI(t, []string{"export", "--project", "NOA", "--to", file}, nil); err == nil {
			t.Fatal("expected error when batch exporting to a regular file")
		}
	})
}

func TestDescribeAndView_NoImagesNoEscapeLeak(t *testing.T) {
	m := newMockContractServer(t)
	setupTestEnv(t, m.server.URL)

	// Force Kitty env vars so we prove --no-images and non-TTY stdout both suppress APC escapes.
	t.Setenv("KITTY_WINDOW_ID", "1")
	t.Setenv("TERM", "xterm-kitty")

	for _, args := range [][]string{
		{"describe", "task", "NOA-42", "--no-images"},
		{"view", "NOA-42", "--no-images"},
	} {
		out, err := runCLI(t, args, nil)
		if err != nil {
			t.Fatalf("%v failed: %v", args, err)
		}
		if strings.Contains(out, "\x1b") {
			t.Fatalf("%v leaked escape sequence: %q", args, out)
		}
	}
}
