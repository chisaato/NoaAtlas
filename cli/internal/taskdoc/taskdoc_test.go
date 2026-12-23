package taskdoc_test

import (
	"strings"
	"testing"

	"noa-atlas/cli/internal/taskdoc"
)

func TestRenderAndParseRoundTrip(t *testing.T) {
	in := taskdoc.Document{
		Key:      "NOA-42",
		Title:    "实现 kubectl 风格查询",
		State:    "In Progress",
		Category: "Active",
		Priority: "High",
		Assignee: "alice",
		Cycle:    "Sprint 12",
		Parent:   "NOA-10",
		Project:  "NOA",
		Emoji:    "🚀",
		Body:     "## 目标\n\n支持 `get tasks` 与短别名。",
	}

	raw, err := taskdoc.Render(in)
	if err != nil {
		t.Fatalf("Render failed: %v", err)
	}
	text := string(raw)
	if !strings.HasPrefix(text, "---\n") {
		t.Fatalf("expected frontmatter prefix, got:\n%s", text)
	}
	if !strings.Contains(text, "title: 实现 kubectl 风格查询") {
		t.Fatalf("expected title in frontmatter, got:\n%s", text)
	}
	if !strings.Contains(text, "## 目标\n\n支持 `get tasks` 与短别名。") {
		t.Fatalf("expected body in output, got:\n%s", text)
	}

	out, err := taskdoc.Parse(raw)
	if err != nil {
		t.Fatalf("Parse failed: %v", err)
	}
	if out != in {
		t.Fatalf("round-trip mismatch:\ngot:  %+v\nwant: %+v", out, in)
	}
}

func TestParse_InvalidFrontmatter(t *testing.T) {
	cases := []struct {
		name string
		raw  string
	}{
		{"missing opening delimiter", "title: Foo\n---\nbody\n"},
		{"missing closing delimiter", "---\ntitle: Foo\nbody\n"},
		{"malformed yaml", "---\ntitle: [unclosed\n---\nbody\n"},
		{"unknown field", "---\ntitle: Foo\nbogus_field: 123\n---\nbody\n"},
	}

	for _, tc := range cases {
		t.Run(tc.name, func(t *testing.T) {
			if _, err := taskdoc.Parse([]byte(tc.raw)); err == nil {
				t.Fatalf("expected error for %s, got nil", tc.name)
			}
		})
	}
}

func TestDiff_OnlyChangedFields(t *testing.T) {
	before := taskdoc.Document{
		Key:      "NOA-42",
		Title:    "Old Title",
		State:    "Todo",
		Category: "Open",
		Priority: "Medium",
		Assignee: "alice",
		Cycle:    "Sprint 1",
		Parent:   "NOA-1",
		Project:  "NOA",
		Body:     "Original body",
	}

	t.Run("no changes", func(t *testing.T) {
		after := before
		diff := taskdoc.Diff(before, after)
		if !diff.Empty() {
			t.Fatalf("expected empty diff, got %+v", diff)
		}
	})

	t.Run("whitespace-only body trailing newline ignored", func(t *testing.T) {
		after := before
		after.Body = "Original body\n"
		diff := taskdoc.Diff(before, after)
		if !diff.Empty() {
			t.Fatalf("expected empty diff for trailing newline, got %+v", diff)
		}
	})

	t.Run("multiple changes including clear", func(t *testing.T) {
		after := before
		after.Title = "New Title"
		after.State = "Done"
		after.Priority = "Urgent"
		after.Assignee = "" // clear assignee
		after.Body = "Updated body"

		diff := taskdoc.Diff(before, after)
		if diff.Empty() {
			t.Fatal("expected non-empty diff")
		}
		if diff.Title == nil || *diff.Title != "New Title" {
			t.Errorf("unexpected Title diff: %v", diff.Title)
		}
		if diff.State == nil || *diff.State != "Done" {
			t.Errorf("unexpected State diff: %v", diff.State)
		}
		if diff.Priority == nil || *diff.Priority != "Urgent" {
			t.Errorf("unexpected Priority diff: %v", diff.Priority)
		}
		if diff.Assignee == nil || *diff.Assignee != "" {
			t.Errorf("expected Assignee clear diff (\"\"), got %v", diff.Assignee)
		}
		if diff.Body == nil || *diff.Body != "Updated body" {
			t.Errorf("unexpected Body diff: %v", diff.Body)
		}
		if diff.Cycle != nil {
			t.Errorf("expected Cycle unchanged, got %v", *diff.Cycle)
		}
		if diff.Parent != nil {
			t.Errorf("expected Parent unchanged, got %v", *diff.Parent)
		}
		if diff.Category != nil {
			t.Errorf("expected Category unchanged, got %v", *diff.Category)
		}
	})
}

func TestParse_StripsExportedCommentsOnly(t *testing.T) {
	t.Run("strips marker comments section", func(t *testing.T) {
		raw := "---\ntitle: Demo\n---\n\nMain description.\n\n" + taskdoc.CommentsMarker + "\n\n## Comments\n\n### alice (2026-12-24 01:00)\n\nHello!\n"
		doc, err := taskdoc.Parse([]byte(raw))
		if err != nil {
			t.Fatalf("Parse failed: %v", err)
		}
		if doc.Body != "Main description." {
			t.Fatalf("Body = %q, want %q", doc.Body, "Main description.")
		}
	})

	t.Run("preserves user authored Comments heading without marker", func(t *testing.T) {
		raw := "---\ntitle: Demo\n---\n\nMain description.\n\n## Comments\n\nUser written section.\n"
		doc, err := taskdoc.Parse([]byte(raw))
		if err != nil {
			t.Fatalf("Parse failed: %v", err)
		}
		want := "Main description.\n\n## Comments\n\nUser written section."
		if doc.Body != want {
			t.Fatalf("Body = %q, want %q", doc.Body, want)
		}
	})

	t.Run("strips comments when body is otherwise empty", func(t *testing.T) {
		raw := "---\ntitle: Demo\n---\n\n" + taskdoc.CommentsMarker + "\n\n## Comments\n\n### alice (2026-12-24 01:00)\n\nHello!\n"
		doc, err := taskdoc.Parse([]byte(raw))
		if err != nil {
			t.Fatalf("Parse failed: %v", err)
		}
		if doc.Body != "" {
			t.Fatalf("Body = %q, want empty", doc.Body)
		}
	})
}
