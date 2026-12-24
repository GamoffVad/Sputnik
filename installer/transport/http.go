package main

import (
	"bytes"
	"crypto/tls"
	"crypto/x509"
	_ "embed"
	"errors"
	"io"
	"net/http"
	"net/url"
	"time"
)

// The build verifies and embeds a pinned Mozilla trust store. Windows 7 RTM
// often has neither current public roots nor usable TLS 1.2 in Schannel.
//
//go:embed roots.pem
var roots []byte

type response struct {
	Status           int
	URL, ContentType string
	OAuthScopes      []string
}

func webURL(u *url.URL) bool {
	return u != nil && u.User == nil && u.Hostname() != "" && (u.Scheme == "https" || u.Scheme == "http")
}

func request(c command, body io.Reader) (any, io.ReadCloser, error) {
	if c.Method != "GET" && c.Method != "POST" && c.Method != "PUT" {
		return nil, nil, errors.New("Метод HTTP не поддерживается.")
	}
	data, err := io.ReadAll(body)
	if err != nil {
		return nil, nil, err
	}
	req, err := http.NewRequest(c.Method, c.URL, bytes.NewReader(data))
	if err != nil || !webURL(req.URL) {
		return nil, nil, errors.New("Некорректный адрес HTTP.")
	}
	for key, values := range c.Headers {
		switch http.CanonicalHeaderKey(key) {
		case "User-Agent", "Accept", "Content-Type", "Authorization", "X-Github-Api-Version", "Anthropic-Version":
			for _, value := range values {
				req.Header.Add(key, value)
			}
		}
	}
	pool, err := x509.SystemCertPool()
	if err != nil || pool == nil {
		pool = x509.NewCertPool()
	}
	if !pool.AppendCertsFromPEM(roots) {
		return nil, nil, errors.New("Не удалось загрузить сертификаты.")
	}
	transport := &http.Transport{
		Proxy: http.ProxyFromEnvironment, DisableKeepAlives: true, ForceAttemptHTTP2: true,
		TLSClientConfig:     &tls.Config{RootCAs: pool, MinVersion: tls.VersionTLS12},
		TLSHandshakeTimeout: 15 * time.Second, MaxResponseHeaderBytes: 1 << 20,
	}
	client := http.Client{
		Transport: transport, Timeout: 65 * time.Second,
		CheckRedirect: func(next *http.Request, via []*http.Request) error {
			if len(via) > c.Redirects || len(via) > 10 || !webURL(next.URL) ||
				req.Header.Get("Authorization") != "" || req.Method != "GET" ||
				(via[len(via)-1].URL.Scheme == "https" && next.URL.Scheme != "https") {
				return http.ErrUseLastResponse
			}
			return nil
		},
	}
	res, err := client.Do(req)
	if err != nil {
		var certError *tls.CertificateVerificationError
		if errors.As(err, &certError) {
			return nil, nil, errors.New("Не удалось проверить сертификат HTTPS. Проверьте дату и время компьютера.")
		}
		return nil, nil, errors.New("Не удалось подключиться к серверу HTTP. Проверьте адрес и соединение.")
	}
	return response{
		Status: res.StatusCode, URL: res.Request.URL.String(), ContentType: res.Header.Get("Content-Type"),
		OAuthScopes: res.Header.Values("X-OAuth-Scopes"),
	}, res.Body, nil
}
