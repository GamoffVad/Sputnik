// Sputnik.Transport supplies TLS, SSH/SFTP and ZIP for the .NET 4.0 client.
// It only accepts commands on its anonymous stdin pipe. There is no listener,
// shell interface, configuration file or persistent credential cache.
package main

import (
	"archive/zip"
	"encoding/binary"
	"encoding/json"
	"errors"
	"io"
	"net"
	"net/http"
	"os"
	"time"

	"github.com/pkg/sftp"
	"golang.org/x/crypto/ssh"
)

type command struct {
	Op, Path, Destination                             string
	Length                                            int64
	Index                                             int
	Overwrite                                         bool
	URL, Method                                       string
	Headers                                           http.Header
	Redirects                                         int
	Host, User, Password, Fingerprint, Key, PublicKey string
	Port                                              int
}

type session struct {
	conn    net.Conn
	ssh     *ssh.Client
	sftp    *sftp.Client
	archive *zip.ReadCloser
}

func (s *session) close() {
	if s.conn != nil {
		s.conn.SetDeadline(time.Now().Add(500 * time.Millisecond))
		if s.sftp != nil {
			s.sftp.Close()
		}
		if s.ssh != nil {
			s.ssh.Close()
		}
		s.conn.Close()
	}
	if s.archive != nil {
		s.archive.Close()
	}
}

type reply struct {
	Result any
	Error  string
}

// Each reply starts with a little-endian uint32 and that many bytes of JSON.
// Binary responses continue in chunks and only terminate after a clean EOF.
func respond(out io.Writer, result any, err error) error {
	r := reply{Result: result}
	if err != nil {
		r.Error = err.Error()
	}
	data, err := json.Marshal(r)
	if err != nil || len(data) > 16<<20 {
		return errors.New("invalid response")
	}
	if err = binary.Write(out, binary.LittleEndian, uint32(len(data))); err != nil {
		return err
	}
	_, err = out.Write(data)
	return err
}

func stream(out io.Writer, src io.Reader) error {
	buf := make([]byte, 32768)
	for {
		n, err := src.Read(buf)
		if n > 0 {
			if e := binary.Write(out, binary.LittleEndian, uint32(n)); e != nil {
				return e
			}
			if _, e := out.Write(buf[:n]); e != nil {
				return e
			}
		}
		if err == io.EOF {
			return binary.Write(out, binary.LittleEndian, uint32(0))
		}
		if err != nil {
			return err
		}
	}
}

func serve(in io.Reader, out io.Writer) {
	var s session
	defer s.close()
	for {
		var size uint32
		if binary.Read(in, binary.LittleEndian, &size) != nil || size == 0 || size > 1<<20 {
			return
		}
		data := make([]byte, size)
		if _, err := io.ReadFull(in, data); err != nil {
			return
		}
		var req command
		if json.Unmarshal(data, &req) != nil || req.Length < 0 || req.Length > 256_000_000 {
			return
		}
		body := &io.LimitedReader{R: in, N: req.Length}
		result, reader, err := s.handle(req, body)
		// Drain any outstanding upload before replying on the other pipe.
		if _, e := io.Copy(io.Discard, body); e != nil || body.N != 0 {
			return
		}
		if e := respond(out, result, err); e != nil {
			return
		}
		if err != nil {
			return
		}
		if reader != nil {
			err = stream(out, reader)
			reader.Close()
			if err != nil {
				return
			}
		}
	}
}

func main() { serve(os.Stdin, os.Stdout) }

type entry struct {
	Name                       string
	Length                     int64
	IsDirectory, IsRegularFile bool
}

func (s *session) handle(c command, body io.Reader) (any, io.ReadCloser, error) {
	switch c.Op {
	case "http":
		return request(c, body)
	case "zip":
		archive, err := zip.OpenReader(c.Path)
		if err != nil {
			return nil, nil, errors.New("Не удалось открыть пакет питомца.")
		}
		s.archive = archive
		if len(archive.File) > 256 {
			return nil, nil, errors.New("Слишком много файлов в пакете.")
		}
		list := make([]entry, 0, len(archive.File))
		for _, f := range archive.File {
			if f.UncompressedSize64 > 512<<20 {
				return nil, nil, errors.New("Пакет слишком велик.")
			}
			list = append(list, entry{Name: f.Name, Length: int64(f.UncompressedSize64)})
		}
		return list, nil, nil
	case "entry":
		if s.archive == nil || c.Index < 0 || c.Index >= len(s.archive.File) {
			return nil, nil, errors.New("Не найден файл в пакете питомца.")
		}
		r, err := s.archive.File[c.Index].Open()
		return true, r, err
	default:
		return s.remote(c, body)
	}
}
