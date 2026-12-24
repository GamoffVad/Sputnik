package main

import (
	"crypto/rand"
	"crypto/rsa"
	"crypto/x509"
	"encoding/pem"
	"errors"
	"io"
	"net"
	"os"
	"strconv"
	"strings"
	"time"

	"github.com/pkg/sftp"
	"golang.org/x/crypto/ssh"
)

var badKey = errors.New("Это не закрытый SSH-ключ или он защищён парольной фразой.")
var changedHost = errors.New("Ключ сервера изменился. Подключение остановлено.")
var disconnected = errors.New("Не удалось подключиться к серверу. Проверьте адрес, порт и интернет.")

func generate() ([]string, error) {
	key, err := rsa.GenerateKey(rand.Reader, 3072)
	if err != nil {
		return nil, err
	}
	pub, err := ssh.NewPublicKey(&key.PublicKey)
	if err != nil {
		return nil, err
	}
	// Match the PKCS#1 PEM and OpenSSH public line produced by the desktop app.
	private := pem.EncodeToMemory(&pem.Block{Type: "RSA PRIVATE KEY", Bytes: x509.MarshalPKCS1PrivateKey(key)})
	return []string{string(private), strings.TrimSpace(string(ssh.MarshalAuthorizedKey(pub))) + " sputnik"}, nil
}

func (s *session) login(c command) (string, error) {
	var seen string
	address := net.JoinHostPort(c.Host, strconv.Itoa(c.Port))
	expected := strings.TrimRight(strings.TrimPrefix(c.Fingerprint, "SHA256:"), "=")
	if c.Op == "install" && expected == "" {
		return "", changedHost
	}
	mismatch := false
	cfg := &ssh.ClientConfig{User: c.User, HostKeyCallback: func(_ string, _ net.Addr, key ssh.PublicKey) error {
		seen = strings.TrimPrefix(ssh.FingerprintSHA256(key), "SHA256:")
		if c.Op == "probe" {
			return errors.New("probe complete")
		}
		mismatch = expected != "" && seen != expected
		if mismatch {
			return changedHost
		}
		return nil
	}}
	if c.Op == "probe" {
		cfg.User = "probe"
	} else if c.Key != "" {
		signer, err := ssh.ParsePrivateKey([]byte(c.Key))
		if err != nil {
			return "", badKey
		}
		cfg.Auth = []ssh.AuthMethod{ssh.PublicKeys(signer)}
	} else {
		cfg.Auth = []ssh.AuthMethod{ssh.Password(c.Password)}
	}
	conn, err := net.DialTimeout("tcp", address, 20*time.Second)
	if err != nil {
		return "", disconnected
	}
	s.conn = conn
	conn.SetDeadline(time.Now().Add(20 * time.Second))
	handshake, channels, requests, err := ssh.NewClientConn(conn, address, cfg)
	if c.Op == "probe" && seen != "" {
		return seen, nil
	}
	if mismatch {
		return "", changedHost
	}
	if err != nil {
		if seen == "" {
			return "", disconnected
		}
		if c.Key != "" {
			return "", errors.New("Сервер не принял SSH-ключ.")
		}
		return "", errors.New("Сервер отклонил логин или пароль.")
	}
	s.ssh = ssh.NewClient(handshake, channels, requests)
	return seen, nil
}

func (s *session) install(public string) error {
	key, _, options, rest, err := ssh.ParseAuthorizedKey([]byte(public))
	if err != nil || len(options) != 0 || len(rest) != 0 {
		return badKey
	}
	// Re-encode only the key. Neither user-supplied comments nor options are
	// included in the shell command running under this user's SSH account.
	line := strings.TrimSpace(string(ssh.MarshalAuthorizedKey(key))) + " sputnik"
	if strings.ContainsAny(line, "'\r\n") {
		return badKey
	}
	shell, err := s.ssh.NewSession()
	if err != nil {
		return err
	}
	defer shell.Close()
	return shell.Run("mkdir -p ~/.ssh && chmod 700 ~/.ssh && echo '" + line + "' >> ~/.ssh/authorized_keys && chmod 600 ~/.ssh/authorized_keys")
}

func (s *session) remote(c command, body io.Reader) (any, io.ReadCloser, error) {
	switch c.Op {
	case "generate":
		pair, err := generate()
		return pair, nil, err
	case "validate":
		if _, err := ssh.ParsePrivateKey([]byte(c.Key)); err != nil {
			return nil, nil, badKey
		}
		return true, nil, nil
	case "probe", "connect", "install":
		seen, err := s.login(c)
		if err != nil || c.Op == "probe" {
			return seen, nil, err
		}
		if c.Op == "install" {
			return true, nil, s.install(c.PublicKey)
		}
		s.sftp, err = sftp.NewClient(s.ssh)
		if err != nil {
			return nil, nil, errors.New("На сервере недоступна подсистема SFTP.")
		}
		dir, err := s.sftp.Getwd()
		return []string{seen, dir}, nil, err
	}
	if s.sftp == nil {
		return nil, nil, disconnected
	}
	s.conn.SetDeadline(time.Now().Add(60 * time.Second))
	switch c.Op {
	case "exists":
		_, err := s.sftp.Stat(c.Path)
		if os.IsNotExist(err) {
			return false, nil, nil
		}
		return err == nil, nil, err
	case "mkdir":
		return true, nil, s.sftp.Mkdir(c.Path)
	case "list":
		files, err := s.sftp.ReadDir(c.Path)
		if err != nil {
			return nil, nil, err
		}
		rows := make([]entry, 0, len(files))
		for _, f := range files {
			rows = append(rows, entry{f.Name(), f.Size(), f.IsDir(), f.Mode().IsRegular()})
		}
		return rows, nil, nil
	case "download":
		file, err := s.sftp.Open(c.Path)
		if err != nil {
			return nil, nil, err
		}
		return true, file, nil
	case "upload":
		flags := os.O_WRONLY | os.O_CREATE | os.O_TRUNC
		if !c.Overwrite {
			flags |= os.O_EXCL
		}
		file, err := s.sftp.OpenFile(c.Path, flags)
		if err != nil {
			return nil, nil, err
		}
		_, err = io.CopyN(file, body, c.Length)
		if closeErr := file.Close(); err == nil {
			err = closeErr
		}
		return true, nil, err
	case "rename":
		if c.Overwrite {
			// Some servers implement atomic replacement without listing the
			// extension. Only fall back when the operation is unsupported.
			err := s.sftp.PosixRename(c.Path, c.Destination)
			var status *sftp.StatusError
			if !errors.As(err, &status) || status.FxCode() != sftp.ErrSSHFxOpUnsupported {
				return true, nil, err
			}
		}
		return true, nil, s.sftp.Rename(c.Path, c.Destination)
	}
	return nil, nil, errors.New("Недопустимая операция.")
}
