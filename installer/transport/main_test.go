package main

import (
	"bytes"
	"crypto/tls"
	"encoding/binary"
	"encoding/json"
	"encoding/pem"
	"errors"
	"io"
	"net/http"
	"net/http/httptest"
	"strings"
	"testing"
)

func TestHTTPS(t *testing.T) {
	const message = "{\"model\":\"Тест\",\"stream\":false}"
	server := httptest.NewTLSServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		if r.TLS == nil || r.TLS.Version < tls.VersionTLS12 {
			t.Error("TLS 1.2+ required")
		}
		got, _ := io.ReadAll(r.Body)
		if string(got) != message || r.Header.Get("Authorization") != "Bearer sample" ||
			r.Header.Get("X-GitHub-Api-Version") != "test" || r.Header.Get("Anthropic-Version") != "test" {
			t.Error("body or provider headers lost")
		}
		w.Header().Set("Content-Type", "application/json")
		w.Header().Set("X-OAuth-Scopes", "repo, read:user")
		io.WriteString(w, "ответ")
	}))
	defer server.Close()
	cmd := command{Op: "http", Method: "POST", URL: server.URL, Length: int64(len(message)), Headers: http.Header{
		"Authorization": {"Bearer sample"}, "X-GitHub-Api-Version": {"test"}, "anthropic-version": {"test"},
	}}
	if _, _, err := request(cmd, strings.NewReader(message)); err == nil || !strings.Contains(err.Error(), "сертификат") {
		t.Fatalf("untrusted HTTPS must be rejected, got: %v", err)
	}
	// Test trust exists only in this process, for this test server.
	original := roots
	defer func() { roots = original }()
	roots = pem.EncodeToMemory(&pem.Block{Type: "CERTIFICATE", Bytes: server.Certificate().Raw})
	var in, out bytes.Buffer
	header, _ := json.Marshal(cmd)
	binary.Write(&in, binary.LittleEndian, uint32(len(header)))
	in.Write(header)
	in.WriteString(message)
	serve(&in, &out)
	var size uint32
	binary.Read(&out, binary.LittleEndian, &size)
	var result struct {
		Result response
		Error  string
	}
	if err := json.Unmarshal(out.Next(int(size)), &result); err != nil || result.Result.Status != 200 ||
		len(result.Result.OAuthScopes) != 1 || result.Result.OAuthScopes[0] != "repo, read:user" {
		t.Fatalf("HTTPS response: %v %v", result.Error, err)
	}
	binary.Read(&out, binary.LittleEndian, &size)
	if string(out.Next(int(size))) != "ответ" || out.Len() != 4 || binary.LittleEndian.Uint32(out.Bytes()) != 0 {
		t.Fatal("incorrect body framing")
	}
}

func TestNoCredentialRedirect(t *testing.T) {
	server := httptest.NewServer(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		if r.URL.Path != "/" {
			t.Error("authorization followed a redirect")
		}
		http.Redirect(w, r, "/other", 302)
	}))
	defer server.Close()
	cmd := command{Method: "GET", URL: server.URL, Redirects: 4, Headers: http.Header{"Authorization": {"Bearer sample"}}}
	res, body, err := request(cmd, bytes.NewReader(nil))
	if err != nil {
		t.Fatal(err)
	}
	body.Close()
	if res.(response).Status != 302 {
		t.Error("expected original status")
	}
}

type brokenReader struct{}

func (brokenReader) Read([]byte) (int, error) { return 0, errors.New("truncated") }
func TestTruncatedBody(t *testing.T) {
	var out bytes.Buffer
	if err := stream(&out, brokenReader{}); err == nil || out.Len() != 0 {
		t.Error("stream error marked complete")
	}
}
