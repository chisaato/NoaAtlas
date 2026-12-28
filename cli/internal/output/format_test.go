package output

import (
	"strings"
	"testing"
)

func TestParseFormatAllowed(t *testing.T) {
	got, err := ParseFormatAllowed("", FormatTable, FormatJSON, FormatYAML)
	if err != nil || got != FormatTable {
		t.Fatalf("empty format = (%q, %v), want (%q, nil)", got, err, FormatTable)
	}

	got, err = ParseFormatAllowed(" JSON ", FormatTable, FormatJSON, FormatYAML)
	if err != nil || got != FormatJSON {
		t.Fatalf("JSON format = (%q, %v), want (%q, nil)", got, err, FormatJSON)
	}

	if _, err := ParseFormatAllowed("wide", FormatTable, FormatJSON, FormatYAML); err == nil || !strings.Contains(err.Error(), "table|json|yaml") {
		t.Fatalf("expected error listing allowed formats, got %v", err)
	}

	if _, err := ParseFormatAllowed("xml", FormatTable, FormatJSON, FormatYAML); err == nil || !strings.Contains(err.Error(), "table|json|yaml") {
		t.Fatalf("expected error listing allowed formats for unknown format, got %v", err)
	}
}
