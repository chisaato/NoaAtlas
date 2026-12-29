package cli

import "testing"

func TestBuildLabelFilterJQL(t *testing.T) {
	tests := []struct {
		name    string
		inputs  []string
		want    string
		wantErr bool
	}{
		{name: "empty", inputs: nil, want: ""},
		{name: "single", inputs: []string{"inbox"}, want: `label = "inbox"`},
		{name: "comma OR", inputs: []string{"bug,idea"}, want: `label IN ("bug", "idea")`},
		{name: "repeated flags OR", inputs: []string{"bug", "idea"}, want: `label IN ("bug", "idea")`},
		{name: "plus AND", inputs: []string{"bug+urgent"}, want: `(label = "bug" AND label = "urgent")`},
		{name: "mixed AND and OR", inputs: []string{"bug+urgent,p0"}, want: `((label = "bug" AND label = "urgent") OR label = "p0")`},
		{name: "dedupe case insensitive", inputs: []string{"Bug,bug", "idea"}, want: `label IN ("Bug", "idea")`},
		{name: "escape quotes and backslash", inputs: []string{`a"b\c`}, want: `label = "a\"b\\c"`},
		{name: "reject empty comma segment", inputs: []string{"a,,b"}, wantErr: true},
		{name: "reject trailing plus", inputs: []string{"a+"}, wantErr: true},
		{name: "reject whitespace only", inputs: []string{"   "}, wantErr: true},
	}

	for _, tc := range tests {
		t.Run(tc.name, func(t *testing.T) {
			got, err := BuildLabelFilterJQL(tc.inputs)
			if tc.wantErr {
				if err == nil {
					t.Fatalf("expected error for %v, got %q", tc.inputs, got)
				}
				return
			}
			if err != nil {
				t.Fatalf("unexpected error for %v: %v", tc.inputs, err)
			}
			if got != tc.want {
				t.Fatalf("BuildLabelFilterJQL(%v) = %q, want %q", tc.inputs, got, tc.want)
			}
		})
	}
}

func TestCombineJQL(t *testing.T) {
	if got := CombineJQL("", `label = "a"`); got != `label = "a"` {
		t.Fatalf("got %q", got)
	}
	if got := CombineJQL(`priority = High`, ""); got != `priority = High` {
		t.Fatalf("got %q", got)
	}
	if got := CombineJQL(`priority = High`, `label IN ("a", "b")`); got != `(priority = High) AND (label IN ("a", "b"))` {
		t.Fatalf("got %q", got)
	}
}
