package cli

import (
	"bytes"
	"encoding/json"
	"net/http"
	"net/http/httptest"
	"os"
	"path/filepath"
	"strings"
	"testing"
	"time"

	openapi_types "github.com/oapi-codegen/runtime/types"
	"github.com/google/uuid"

	"noa-atlas/cli/internal/api"
)

func TestUploadCmd_MarkdownJSONTableAndValidation(t *testing.T) {
	tmpDir := t.TempDir()
	imgFile := filepath.Join(tmpDir, "shot.png")
	if err := os.WriteFile(imgFile, []byte{0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a}, 0o644); err != nil {
		t.Fatalf("write temp image: %v", err)
	}
	docFile := filepath.Join(tmpDir, "spec.txt")
	if err := os.WriteFile(docFile, []byte("hello"), 0o644); err != nil {
		t.Fatalf("write temp doc: %v", err)
	}

	taskID := openapi_types.UUID(uuid.MustParse("01900000-0000-7000-8000-000000000100"))
	projID := openapi_types.UUID(uuid.MustParse("01900000-0000-7000-8000-000000000200"))
	attID := openapi_types.UUID(uuid.MustParse("01900000-0000-7000-8000-000000000300"))

	var (
		lastAuth      string
		lastTaskField string
		lastProjField string
	)

	srv := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		switch {
		case r.Method == http.MethodGet && r.URL.Path == "/api/tasks/ENG-1":
			w.Header().Set("Content-Type", "application/json")
			_ = json.NewEncoder(w).Encode(map[string]any{
				"id":         taskID.String(),
				"displayKey": "ENG-1",
				"projectId":  projID.String(),
				"title":      "Test task",
				"priority":   "Medium",
				"createdAt":  time.Now().UTC(),
				"updatedAt":  time.Now().UTC(),
			})
		case r.Method == http.MethodGet && r.URL.Path == "/api/projects":
			w.Header().Set("Content-Type", "application/json")
			_ = json.NewEncoder(w).Encode([]map[string]any{
				{
					"id":              projID.String(),
					"name":            "Engineering",
					"keyPrefix":       "ENG",
					"effectivePrefix": "ENG",
					"path":            "p1",
					"visibility":      "Private",
					"createdAt":       time.Now().UTC(),
				},
			})
		case r.Method == http.MethodPost && r.URL.Path == "/api/attachments":
			lastAuth = r.Header.Get("Authorization")
			if err := r.ParseMultipartForm(4 << 20); err != nil {
				http.Error(w, err.Error(), http.StatusBadRequest)
				return
			}
			lastTaskField = r.FormValue("taskId")
			lastProjField = r.FormValue("projectId")
			_, fh, err := r.FormFile("file")
			if err != nil {
				http.Error(w, err.Error(), http.StatusBadRequest)
				return
			}
			isImage := strings.HasSuffix(fh.Filename, ".png")
			ct := "text/plain"
			if isImage {
				ct = "image/png"
			}
			w.Header().Set("Content-Type", "application/json")
			w.WriteHeader(http.StatusCreated)
			_ = json.NewEncoder(w).Encode(api.AttachmentResponse{
				Id:          attID,
				FileName:    fh.Filename,
				ContentType: ct,
				SizeBytes:   fh.Size,
				Sha256:      "abc123",
				IsImage:     isImage,
				Url:         "/api/attachments/" + attID.String(),
				ProjectId:   &projID,
				TaskId:      &taskID,
				CreatedAt:   time.Now().UTC(),
			})
		default:
			http.NotFound(w, r)
		}
	}))
	t.Cleanup(srv.Close)

	t.Setenv("XDG_CONFIG_HOME", filepath.Join(tmpDir, "cfg"))
	t.Setenv("ATLAS_API_URL", srv.URL)
	t.Setenv("ATLAS_TOKEN", "noa_test_upload_token")

	t.Run("image defaults to markdown image link and sends task/project ids", func(t *testing.T) {
		var out bytes.Buffer
		root := NewRootCmd()
		root.SetOut(&out)
		root.SetErr(&out)
		root.SetArgs([]string{"upload", imgFile, "--task", "ENG-1", "--project", "ENG"})
		if err := root.Execute(); err != nil {
			t.Fatalf("upload image failed: %v", err)
		}
		want := "![shot.png](" + srv.URL + "/api/attachments/" + attID.String() + ")"
		if strings.TrimSpace(out.String()) != want {
			t.Fatalf("got %q, want %q", strings.TrimSpace(out.String()), want)
		}
		if lastAuth != "Bearer noa_test_upload_token" {
			t.Fatalf("expected bearer token, got %q", lastAuth)
		}
		if lastTaskField != taskID.String() || lastProjField != projID.String() {
			t.Fatalf("unexpected form ids: task=%q proj=%q", lastTaskField, lastProjField)
		}
	})

	t.Run("non-image outputs standard markdown link", func(t *testing.T) {
		var out bytes.Buffer
		root := NewRootCmd()
		root.SetOut(&out)
		root.SetErr(&out)
		root.SetArgs([]string{"upload", docFile})
		if err := root.Execute(); err != nil {
			t.Fatalf("upload doc failed: %v", err)
		}
		want := "[spec.txt](" + srv.URL + "/api/attachments/" + attID.String() + ")"
		if strings.TrimSpace(out.String()) != want {
			t.Fatalf("got %q, want %q", strings.TrimSpace(out.String()), want)
		}
	})

	t.Run("json and table output formats", func(t *testing.T) {
		var jsonOut bytes.Buffer
		rootJSON := NewRootCmd()
		rootJSON.SetOut(&jsonOut)
		rootJSON.SetArgs([]string{"upload", imgFile, "-o", "json"})
		if err := rootJSON.Execute(); err != nil {
			t.Fatalf("upload json failed: %v", err)
		}
		var parsed map[string]any
		if err := json.Unmarshal(jsonOut.Bytes(), &parsed); err != nil {
			t.Fatalf("invalid json output: %v (%s)", err, jsonOut.String())
		}
		if parsed["url"] != srv.URL+"/api/attachments/"+attID.String() {
			t.Fatalf("unexpected json url: %v", parsed["url"])
		}
		if parsed["markdown"] != "![shot.png]("+srv.URL+"/api/attachments/"+attID.String()+")" {
			t.Fatalf("unexpected json markdown: %v", parsed["markdown"])
		}

		var tableOut bytes.Buffer
		rootTable := NewRootCmd()
		rootTable.SetOut(&tableOut)
		rootTable.SetArgs([]string{"upload", docFile, "-o", "table"})
		if err := rootTable.Execute(); err != nil {
			t.Fatalf("upload table failed: %v", err)
		}
		if !strings.Contains(tableOut.String(), "ID") || !strings.Contains(tableOut.String(), "spec.txt") {
			t.Fatalf("unexpected table output:\n%s", tableOut.String())
		}
	})

	t.Run("missing file returns error before request", func(t *testing.T) {
		var out bytes.Buffer
		root := NewRootCmd()
		root.SetOut(&out)
		root.SetErr(&out)
		root.SetArgs([]string{"upload", filepath.Join(tmpDir, "does-not-exist.png")})
		if err := root.Execute(); err == nil {
			t.Fatalf("expected error for missing file")
		}
	})
}
