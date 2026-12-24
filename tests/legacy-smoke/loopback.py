"""Functional checks for the built .NET 4 client. Requires Paramiko and Pillow.

Both servers listen only on loopback and use disposable fixtures. The optional
--online flag also sends one anonymous GET to the public GitHub API.
"""
import base64
import contextlib
import hashlib
import io
import json
import logging
import os
from pathlib import Path
import re
import socketserver
import subprocess
import sys
import tempfile
import threading
import time
import zipfile
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

import paramiko
from PIL import Image


class API(BaseHTTPRequestHandler):
    def log_message(self, *_):
        pass

    def send_json(self, value, scopes=None):
        raw = json.dumps(value, ensure_ascii=False).encode()
        self.send_response(200)
        self.send_header("Content-Type", "application/json; charset=utf-8")
        self.send_header("Content-Length", str(len(raw)))
        if scopes is not None:
            self.send_header("X-OAuth-Scopes", scopes)
        self.end_headers()
        self.wfile.write(raw)

    def do_GET(self):
        if self.path == "/v1/redirect":
            self.send_response(302)
            self.send_header("Location", "/v1/models")
            self.end_headers()
        elif self.path == "/v1/slow":
            time.sleep(2)
        elif self.path == "/v1/models" and self.headers.get("Authorization") == "Bearer sample-test-key":
            self.send_json({"data": [{"id": "stub"}]})
        elif self.path == "/v1/user" and self.headers.get("Authorization") == "Bearer example-token":
            self.send_json({"login": "fixture"}, scopes="repo, read:user")
        else:
            self.send_error(403)

    def do_PUT(self):
        body = json.loads(self.rfile.read(int(self.headers["Content-Length"])))
        if (self.path == "/v1/contents" and self.headers.get("Authorization") == "Bearer example-token"
                and self.headers.get("X-GitHub-Api-Version") == "2022-11-28" and body == {"message": "Сохранить"}):
            self.send_json({"commit": {"message": body["message"]}})
        else:
            self.send_error(400)

    def do_POST(self):
        data = json.loads(self.rfile.read(int(self.headers["Content-Length"])))
        if (self.path == "/v1/chat/completions" and self.headers.get("Authorization") == "Bearer sample-test-key"
                and data == {"model": "stub", "messages": [{"role": "user", "content": "Привет!"}], "stream": False}):
            self.send_json({"choices": [{"message": {"content": "Тестовый ответ"}}]})
        else:
            self.send_error(400)


class SSH(paramiko.ServerInterface):
    def __init__(self, server):
        self.server = server

    def get_allowed_auths(self, username):
        return "publickey,password"

    def check_auth_password(self, username, password):
        self.server.logins += 1
        if (username, password) == ("test", "test-password"):
            return paramiko.AUTH_SUCCESSFUL
        return paramiko.AUTH_FAILED

    def check_auth_publickey(self, username, key):
        if username == "test" and self.server.pub == key.get_base64():
            return paramiko.AUTH_SUCCESSFUL
        return paramiko.AUTH_FAILED

    def check_channel_request(self, kind, chanid):
        if kind == "session":
            return paramiko.OPEN_SUCCEEDED
        return paramiko.OPEN_FAILED_ADMINISTRATIVELY_PROHIBITED

    def check_channel_exec_request(self, channel, command):
        # Never execute commands in a test. Accept only the public-key fixture.
        match = re.search(rb"echo 'ssh-rsa ([A-Za-z0-9+/=]+) sputnik' >> ~/.ssh/authorized_keys", command)
        if not match:
            return False
        self.server.pub = match[1].decode("ascii")
        channel.send_exit_status(0)
        channel.shutdown_write()
        def finish():
            with contextlib.suppress(EOFError, OSError):
                channel.close()
        threading.Timer(0.1, finish).start()
        return True


class Files(paramiko.SFTPServerInterface):
    def __init__(self, ssh, *args, **kwargs):
        super().__init__(ssh, *args, **kwargs)
        self.root = ssh.server.root

    def local(self, path):
        result = (self.root / path.lstrip("/")).resolve()
        if not result.is_relative_to(self.root):
            raise PermissionError("outside test folder")
        return result

    def stat(self, path):
        try:
            return paramiko.SFTPAttributes.from_stat(self.local(path).stat())
        except FileNotFoundError:
            return paramiko.SFTP_NO_SUCH_FILE

    lstat = stat

    def mkdir(self, path, attr):
        self.local(path).mkdir()
        return paramiko.SFTP_OK

    def list_folder(self, path):
        return [paramiko.SFTPAttributes.from_stat(p.stat(), p.name) for p in self.local(path).iterdir()]

    def open(self, path, flags, attr):
        handle = paramiko.SFTPHandle(flags)
        if flags & os.O_WRONLY:
            handle.writefile = self.local(path).open("wb")
        else:
            handle.readfile = self.local(path).open("rb")
        return handle

    def posix_rename(self, old, new):
        self.local(old).replace(self.local(new))
        return paramiko.SFTP_OK


class Connection(socketserver.BaseRequestHandler):
    def handle(self):
        with paramiko.Transport(self.request) as transport:
            transport.add_server_key(self.server.hostkey)
            transport.set_subsystem_handler("sftp", paramiko.SFTPServer, Files)
            try:
                transport.start_server(server=SSH(self.server))
            except (EOFError, OSError, paramiko.SSHException):
                return
            channel = transport.accept(8)
            while channel and transport.is_active() and not channel.closed:
                channel.status_event.wait(0.05)


def pet(path):
    png = io.BytesIO()
    Image.new("RGBA", (2, 2), "#58a6ff").save(png, "PNG")
    manifest = {
        "schemaVersion": 2, "id": "sample-pet", "name": "Проверка",
        "theme": {"name": "Test", "accent": "#AABBCC", "surface": "#222222", "background": "#111111"},
        "animations": [{"name": "Idle", "file": "sheet.png", "frameWidth": 2, "frameHeight": 2,
                        "columns": 1, "frameCount": 1, "fps": 1}],
    }
    with zipfile.ZipFile(path, "w", zipfile.ZIP_DEFLATED) as z:
        z.writestr("manifest.json", json.dumps(manifest))
        z.writestr("sheet.png", png.getvalue())


def run(exe):
    with tempfile.TemporaryDirectory(prefix="Sputnik-test-") as work, \
            ThreadingHTTPServer(("127.0.0.1", 0), API) as api, \
            socketserver.ThreadingTCPServer(("127.0.0.1", 0), Connection) as ssh:
        directory = Path(work)
        pet(directory / "sample.pet")
        ssh.root = (directory / "remote").resolve()
        ssh.root.mkdir()
        ssh.logins, ssh.pub = 0, None
        ssh.hostkey = paramiko.RSAKey.generate(2048)
        sha = hashlib.sha256(ssh.hostkey.asbytes()).digest()
        fingerprint = base64.b64encode(sha).decode().rstrip("=")
        for server in (api, ssh):
            threading.Thread(target=server.serve_forever, daemon=True).start()
        try:
            argv = [str(exe.resolve()), work, f"http://127.0.0.1:{api.server_port}/v1", str(ssh.server_address[1]), fingerprint]
            if "--online" in sys.argv:
                argv.append("--online")
            for i, flag in enumerate(sys.argv[2:], start=2):
                if flag == "--pet-dir":
                    argv.extend([flag, str(Path(sys.argv[i + 1]).resolve())])
            subprocess.run(argv, check=True, timeout=600 if "--pet-dir" in argv else 120, cwd=work)
            # Probe + deliberately mismatched host must not attempt a password.
            if ssh.logins != 5:
                raise AssertionError(f"Unexpected password login count: {ssh.logins}")
        finally:
            api.shutdown()
            ssh.shutdown()


if __name__ == "__main__":
    logging.getLogger("paramiko.transport").setLevel(logging.CRITICAL)
    run(Path(sys.argv[1]))
