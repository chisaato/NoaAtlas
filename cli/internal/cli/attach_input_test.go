package cli_test

import (
	"encoding/json"
	"net/http"
	"net/http/httptest"
	"net/http/httputil"
	"net/url"
	"os"
	"path/filepath"
	"strings"
	"sync"
	"testing"
	"time"

	"github.com/google/uuid"
	openapi_types "github.com/oapi-codegen/runtime/types"

	"noa-atlas/cli/internal/api"
)

const testAttachmentID = "01900000-0000-7000-8000-000000000900"

// attachEnv 在契约 mock 之前放置附件端点，其余路径反向代理给 mock。
type attachEnv struct {
	m        *mockContractServer
	mu       sync.Mutex
	uploads  []string
	taskForm []string
	deleted  []string
	listRaw  string
}

func newAttachEnv(t *testing.T) *attachEnv {
	t.Helper()
	m := newMockContractServer(t)
	target, _ := url.Parse(m.server.URL)
	proxy := httputil.NewSingleHostReverseProxy(target)
	e := &attachEnv{m: m}
	mux := http.NewServeMux()
	mux.HandleFunc("/api/attachments", func(w http.ResponseWriter, r *http.Request) {
		switch r.Method {
		case http.MethodPost:
			if err := r.ParseMultipartForm(4 << 20); err != nil {
				http.Error(w, err.Error(), http.StatusBadRequest)
				return
			}
			_, fh, err := r.FormFile("file")
			if err != nil {
				http.Error(w, err.Error(), http.StatusBadRequest)
				return
			}
			e.mu.Lock()
			e.uploads = append(e.uploads, fh.Filename)
			e.taskForm = append(e.taskForm, r.FormValue("taskId"))
			e.mu.Unlock()
			writeJSON(w, http.StatusCreated, api.AttachmentResponse{
				Id:          mustUUID(testAttachmentID),
				FileName:    fh.Filename,
				ContentType: "text/plain",
				SizeBytes:   fh.Size,
				Sha256:      "abc",
				Url:         "/api/attachments/" + testAttachmentID,
				CreatedAt:   time.Now().UTC(),
			})
		case http.MethodGet:
			e.mu.Lock()
			e.listRaw = r.URL.RawQuery
			e.mu.Unlock()
			writeJSON(w, http.StatusOK, []api.AttachmentResponse{{
				Id: mustUUID(testAttachmentID), FileName: "a.txt", ContentType: "text/plain",
				SizeBytes: 5, Sha256: "abc", Url: "/api/attachments/" + testAttachmentID, CreatedAt: time.Now().UTC(),
			}})
		default:
			http.Error(w, "bad method", http.StatusMethodNotAllowed)
		}
	})
	mux.HandleFunc("/api/attachments/", func(w http.ResponseWriter, r *http.Request) {
		switch r.Method {
		case http.MethodGet:
			w.Header().Set("Content-Type", "text/plain")
			w.Header().Set("Content-Disposition", `attachment; filename="../evil name.txt"`)
			_, _ = w.Write([]byte("hello"))
		case http.MethodDelete:
			e.mu.Lock()
			e.deleted = append(e.deleted, strings.TrimPrefix(r.URL.Path, "/api/attachments/"))
			e.mu.Unlock()
			w.WriteHeader(http.StatusNoContent)
		}
	})
	mux.Handle("/", proxy)
	srv := httptest.NewServer(mux)
	t.Cleanup(srv.Close)
	setupTestEnv(t, srv.URL)
	return e
}

func writeTemp(t *testing.T, name, content string) string {
	t.Helper()
	p := filepath.Join(t.TempDir(), name)
	if err := os.WriteFile(p, []byte(content), 0o644); err != nil {
		t.Fatal(err)
	}
	return p
}

func TestBodyFileAndExclusion(t *testing.T) {
	e := newAttachEnv(t)
	bodyPath := writeTemp(t, "body.md", "# from file\n")

	if _, err := runCLI(t, []string{"create", "T", "-p", "noa", "--body-file", bodyPath}, nil); err != nil {
		t.Fatal(err)
	}
	if got := e.m.lastCreateBody["descriptionMd"]; got != "# from file\n" {
		t.Fatalf("descriptionMd = %v (%+v)", got, e.m.lastCreateBody)
	}
	if _, err := runCLI(t, []string{"create", "T", "-p", "noa", "--body-file", "-"}, strings.NewReader("stdin body")); err != nil {
		t.Fatal(err)
	}
	if got := e.m.lastCreateBody["descriptionMd"]; got != "stdin body" {
		t.Fatalf("stdin descriptionMd = %v", got)
	}
	if _, err := runCLI(t, []string{"create", "T", "-p", "noa", "--body", "x", "--body-file", bodyPath}, nil); err == nil || !strings.Contains(err.Error(), "不能同时使用") {
		t.Fatalf("expected exclusion error, got %v", err)
	}
	if _, err := runCLI(t, []string{"comment", "NOA-42", "--body-file", bodyPath}, nil); err != nil {
		t.Fatal(err)
	}
	if got := e.m.lastCommentBody["contentMd"]; got != "# from file" {
		t.Fatalf("comment contentMd = %v", got)
	}
	if _, err := runCLI(t, []string{"comment", "NOA-42", "inline", "--body-file", bodyPath}, nil); err == nil {
		t.Fatal("expected positional/body-file exclusion error")
	}
	huge := writeTemp(t, "huge.md", strings.Repeat("a", 2<<20+1))
	if _, err := runCLI(t, []string{"comment", "NOA-42", "--body-file", huge}, nil); err == nil {
		t.Fatal("expected size limit error")
	}
}

func TestPatchBodyAndSummaryFile(t *testing.T) {
	e := newAttachEnv(t)
	body := writeTemp(t, "b.md", "new body")
	sum := writeTemp(t, "s.md", "summary text")
	if _, err := runCLI(t, []string{"patch", "NOA-42", "--body-file", body, "--summary-file", sum}, nil); err != nil {
		t.Fatal(err)
	}
	if len(e.m.patchCalls) == 0 || e.m.patchCalls[0]["descriptionMd"] != "new body" {
		t.Fatalf("patchCalls = %+v", e.m.patchCalls)
	}
	if e.m.lastCommentBody["contentMd"] != "summary text" || e.m.lastCommentBody["isAgentSummary"] != true {
		t.Fatalf("summary comment = %+v", e.m.lastCommentBody)
	}
	if _, err := runCLI(t, []string{"patch", "NOA-42", "--agent-summary", "x", "--summary-file", sum}, nil); err == nil {
		t.Fatal("expected --agent-summary/--summary-file exclusion")
	}
}

func TestAttachFlags(t *testing.T) {
	e := newAttachEnv(t)
	f1 := writeTemp(t, "one.txt", "1")
	f2 := writeTemp(t, "two.txt", "2")

	out, err := runCLI(t, []string{"create", "T", "-p", "noa", "--attach", f1, "--attach", f2, "--append-attach-links"}, nil)
	if err != nil {
		t.Fatal(err)
	}
	if !strings.Contains(out, "Attached 2 file(s)") {
		t.Fatalf("out: %s", out)
	}
	if len(e.uploads) != 2 {
		t.Fatalf("uploads = %v", e.uploads)
	}

	e.uploads = nil
	if _, err := runCLI(t, []string{"patch", "NOA-42", "--attach", f1, "--append-attach-links"}, nil); err != nil {
		t.Fatal(err)
	}
	if len(e.uploads) != 1 || len(e.m.patchCalls) == 0 {
		t.Fatalf("uploads=%v patches=%v", e.uploads, e.m.patchCalls)
	}

	e.uploads = nil
	if _, err := runCLI(t, []string{"comment", "NOA-42", "see", "--attach", f2, "--append-attach-links"}, nil); err != nil {
		t.Fatal(err)
	}
	if len(e.uploads) != 1 || !strings.Contains(e.m.lastCommentBody["contentMd"].(string), "two.txt") {
		t.Fatalf("uploads=%v comment=%v", e.uploads, e.m.lastCommentBody)
	}

	if _, err := runCLI(t, []string{"comment", "NOA-42", "x", "--append-attach-links"}, nil); err == nil {
		t.Fatal("expected --append-attach-links without --attach to fail")
	}
	if _, err := runCLI(t, []string{"comment", "NOA-42", "x", "--attach", "/nonexistent/zzz"}, nil); err == nil {
		t.Fatal("expected missing file error")
	}
}

func TestUploadMultiFile(t *testing.T) {
	e := newAttachEnv(t)
	f1 := writeTemp(t, "one.txt", "1")
	f2 := writeTemp(t, "two.txt", "2")
	out, err := runCLI(t, []string{"upload", f1, f2, "--task", "NOA-42", "-o", "json"}, nil)
	if err != nil {
		t.Fatal(err)
	}
	var arr []map[string]any
	if err := json.Unmarshal([]byte(out), &arr); err != nil || len(arr) != 2 {
		t.Fatalf("json array expected: %v %q", err, out)
	}
	if len(e.uploads) != 2 {
		t.Fatalf("uploads = %v", e.uploads)
	}
	out, err = runCLI(t, []string{"upload", f1, "--task", "NOA-42", "-o", "json"}, nil)
	if err != nil {
		t.Fatal(err)
	}
	var one map[string]any
	if err := json.Unmarshal([]byte(out), &one); err != nil {
		t.Fatalf("single file should stay object: %v %q", err, out)
	}
	if _, err := runCLI(t, []string{"upload"}, nil); err == nil {
		t.Fatal("expected error with no files")
	}
}

func TestAttachmentsLsDlRm(t *testing.T) {
	e := newAttachEnv(t)

	out, err := runCLI(t, []string{"attachments", "ls", "--task", "NOA-42"}, nil)
	if err != nil {
		t.Fatal(err)
	}
	if !strings.Contains(out, testAttachmentID) || !strings.Contains(out, "a.txt") || !strings.Contains(e.listRaw, "taskId=") {
		t.Fatalf("out=%s query=%s", out, e.listRaw)
	}
	e.listRaw = ""
	out, err = runCLI(t, []string{"attachments", "ls", "NOA-42"}, nil)
	if err != nil {
		t.Fatal(err)
	}
	if !strings.Contains(out, testAttachmentID) || !strings.Contains(out, "a.txt") || !strings.Contains(e.listRaw, "taskId=") {
		t.Fatalf("positional out=%s query=%s", out, e.listRaw)
	}
	if out, err := runCLI(t, []string{"attach", "ls", "NOA-42", "-o", "json"}, nil); err != nil || !strings.HasPrefix(strings.TrimSpace(out), "[") {
		t.Fatalf("positional json: %v %s", err, out)
	}
	e.listRaw = ""
	if _, err := runCLI(t, []string{"attachments", "ls", "--project", "noa"}, nil); err != nil {
		t.Fatal(err)
	}
	if !strings.Contains(e.listRaw, "projectId=") {
		t.Fatalf("project query=%s", e.listRaw)
	}
	if _, err := runCLI(t, []string{"attachments", "ls", "NOA-42", "--task", "NOA-42"}, nil); err == nil || !strings.Contains(err.Error(), "不能同时使用") {
		t.Fatalf("expected positional/--task exclusive error, got %v", err)
	}
	if _, err := runCLI(t, []string{"attachments", "ls", "NOA-42", "--project", "noa"}, nil); err == nil || !strings.Contains(err.Error(), "不能同时使用") {
		t.Fatalf("expected positional/--project exclusive error, got %v", err)
	}
	if _, err := runCLI(t, []string{"attachments", "ls", ""}, nil); err == nil || !strings.Contains(err.Error(), "不能为空") {
		t.Fatalf("expected empty key error, got %v", err)
	}
	if _, err := runCLI(t, []string{"attach", "ls"}, nil); err == nil || !strings.Contains(err.Error(), "--task") || !strings.Contains(err.Error(), "--project") {
		t.Fatalf("expected scope required error with flags, got %v", err)
	}
	if _, err := runCLI(t, []string{"attach", "ls", "--task", "NOA-42", "--project", "noa"}, nil); err == nil {
		t.Fatal("expected exclusive error")
	}
	if out, err := runCLI(t, []string{"attachments", "ls", "--task", "NOA-42", "-o", "json"}, nil); err != nil || !strings.HasPrefix(strings.TrimSpace(out), "[") {
		t.Fatalf("json: %v %s", err, out)
	}

	dir := t.TempDir()
	out, err = runCLI(t, []string{"attachments", "dl", testAttachmentID, "-o", dir}, nil)
	if err != nil {
		t.Fatal(err)
	}
	// 服务端文件名中的 ../ 必须被剥离，文件落在目标目录内。
	data, rerr := os.ReadFile(filepath.Join(dir, "evil name.txt"))
	if rerr != nil || string(data) != "hello" || !strings.Contains(out, "Downloaded") {
		t.Fatalf("download: %v %q %s", rerr, data, out)
	}
	if _, err := runCLI(t, []string{"attachments", "dl", testAttachmentID, "-o", dir}, nil); err == nil || !strings.Contains(err.Error(), "--force") {
		t.Fatalf("expected exists error, got %v", err)
	}
	if _, err := runCLI(t, []string{"attachments", "dl", testAttachmentID, "-o", dir, "--force"}, nil); err != nil {
		t.Fatal(err)
	}
	if out, err := runCLI(t, []string{"attachments", "dl", testAttachmentID, "-o", "-"}, nil); err != nil || out != "hello" {
		t.Fatalf("stdout dl: %v %q", err, out)
	}
	if _, err := runCLI(t, []string{"attachments", "dl", "not-a-uuid"}, nil); err == nil {
		t.Fatal("expected invalid id error")
	}

	out, err = runCLI(t, []string{"attachments", "rm", testAttachmentID}, nil)
	if err != nil || !strings.Contains(out, "Deleted attachment "+testAttachmentID) || len(e.deleted) != 1 {
		t.Fatalf("rm: %v %s %v", err, out, e.deleted)
	}
}

func mustUUID(s string) openapi_types.UUID {
	id, err := uuid.Parse(s)
	if err != nil {
		panic(err)
	}
	return openapi_types.UUID(id)
}
