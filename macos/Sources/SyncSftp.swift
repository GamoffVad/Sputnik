import Foundation

/// "Мой сервер": the synchronization snapshots on an SSH server, moved with the system `sftp`, `ssh`, `ssh-keygen` and `ssh-keyscan`.
/// The server's host key is pinned (the user confirms its fingerprint once), login uses an SSH key made here; the password is only
/// used once to install the key and is never stored. Same "Sputnik-sync-v1/<device>.json" layout as the Windows app.
@MainActor
enum SyncSftp {
    private static let folderName = "Sputnik-sync-v1"
    private static let maxFile = 64_000_000

    struct Target {
        let host: String, port: Int, user: String, remote: String

        init(_ values: [String: Any], needsUser: Bool = true) throws {
            host = (values["host"] as? String ?? "").trimmingCharacters(in: .whitespacesAndNewlines)
            port = (values["port"] as? NSNumber)?.intValue ?? 22
            user = (values["user"] as? String ?? "").trimmingCharacters(in: .whitespacesAndNewlines)
            remote = (values["remote"] as? String ?? "").trimmingCharacters(in: .whitespacesAndNewlines).replacingOccurrences(of: "\\", with: "/")
            guard host.range(of: "^[A-Za-z0-9][A-Za-z0-9._:-]{0,252}$", options: .regularExpression) != nil else {
                throw MacError("Укажите адрес сервера, например 78.17.130.38.")
            }
            guard (1...65535).contains(port) else { throw MacError("Порт должен быть числом от 1 до 65535.") }
            if needsUser {
                guard user.range(of: "^[A-Za-z0-9_][A-Za-z0-9._-]{0,63}$", options: .regularExpression) != nil else { throw MacError("Укажите логин.") }
            }
        }

        /// The folder with the snapshots, as an sftp path (relative paths start in the account's home folder).
        func syncPath() throws -> (root: String, sync: String) {
            guard !remote.isEmpty else { throw MacError("Укажите папку на сервере, например /home/user/sputnik.") }
            guard !remote.contains(".."), !remote.contains("\""), !remote.unicodeScalars.contains(where: { $0.value < 32 || $0.value == 127 }) else {
                throw MacError("Недопустимый путь к папке на сервере.")
            }
            var root = remote
            if root == "~" { root = "." } else if root.hasPrefix("~/") { root = String(root.dropFirst(2)) }
            while root.count > 1 && root.hasSuffix("/") { root.removeLast() }
            return (root, root == "." ? folderName : (root == "/" ? "/" : root + "/") + folderName)
        }

        var key: String { "\(host.lowercased())_\(port)".replacingOccurrences(of: ":", with: "_") }
    }

    // MARK: Files

    private static func support(_ store: MacStore) throws -> URL {
        let directory = store.dataDirectory.appendingPathComponent("sync-ssh")
        try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true, attributes: [.posixPermissions: 0o700])
        return directory
    }

    private static func knownHosts(_ store: MacStore, _ target: Target) throws -> URL {
        let directory = try support(store).appendingPathComponent("known")
        try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true, attributes: [.posixPermissions: 0o700])
        return directory.appendingPathComponent(target.key)
    }

    private static func keyFile(_ store: MacStore) throws -> URL { try support(store).appendingPathComponent("id_sputnik") }

    private static func publicKey(_ store: MacStore) -> String? {
        guard let key = try? keyFile(store), case let file = key.appendingPathExtension("pub"),
              let text = try? String(contentsOf: file, encoding: .utf8) else { return nil }
        let line = text.trimmingCharacters(in: .whitespacesAndNewlines)
        return line.isEmpty ? nil : line
    }

    // MARK: Processes

    private final class Capture: @unchecked Sendable {
        var out = Data(), err = Data()
    }

    struct Output {
        let status: Int32
        let out: String
        let err: String
    }

    nonisolated static func run(_ path: String, _ arguments: [String], input: String? = nil, environment: [String: String] = [:], timeout: TimeInterval = 60) async throws -> Output {
        try await withCheckedThrowingContinuation { continuation in
            DispatchQueue.global().async {
                let process = Process()
                process.executableURL = URL(fileURLWithPath: path)
                process.arguments = arguments
                var env = ProcessInfo.processInfo.environment
                for (name, value) in environment { env[name] = value }
                process.environment = env
                let stdout = Pipe(), stderr = Pipe(), stdin = Pipe()
                process.standardOutput = stdout
                process.standardError = stderr
                process.standardInput = stdin
                do { try process.run() } catch {
                    continuation.resume(throwing: MacError("Не удалось запустить системную программу " + (path as NSString).lastPathComponent + "."))
                    return
                }
                let capture = Capture()
                let group = DispatchGroup()
                group.enter()
                DispatchQueue.global().async { capture.out = stdout.fileHandleForReading.readDataToEndOfFile(); group.leave() }
                group.enter()
                DispatchQueue.global().async { capture.err = stderr.fileHandleForReading.readDataToEndOfFile(); group.leave() }
                if let input { stdin.fileHandleForWriting.write(Data(input.utf8)) }
                try? stdin.fileHandleForWriting.close()
                let timer = DispatchWorkItem { if process.isRunning { process.terminate() } }
                DispatchQueue.global().asyncAfter(deadline: .now() + timeout, execute: timer)
                process.waitUntilExit()
                timer.cancel()
                group.wait()
                continuation.resume(returning: Output(status: process.terminationStatus,
                                                      out: String(decoding: capture.out, as: UTF8.self), err: String(decoding: capture.err, as: UTF8.self)))
            }
        }
    }

    private static func translate(_ output: Output) -> MacError {
        let text = output.err
        if text.contains("REMOTE HOST IDENTIFICATION HAS CHANGED") || text.contains("Host key verification failed") {
            return MacError("Ключ сервера изменился. Если вы не меняли сервер, подключение небезопасно. Нажмите «Проверить подключение» и подтвердите новый отпечаток.")
        }
        if text.contains("Permission denied") {
            return MacError("Сервер не принял ключ. Нажмите «Создать ключ и добавить на сервер» и введите пароль.")
        }
        if text.contains("Connection refused") || text.contains("Could not resolve") || text.contains("No route to host") || text.contains("timed out") || text.contains("Connection closed") {
            return MacError("Не удалось подключиться к серверу. Проверьте адрес, порт и подключение к сети.")
        }
        let detail = text.split(separator: "\n").last.map(String.init)?.trimmingCharacters(in: .whitespaces) ?? ""
        return MacError("Ошибка сервера" + (detail.isEmpty ? "." : ": " + detail))
    }

    private static func connectionOptions(_ target: Target, store: MacStore, port flag: String) throws -> [String] {
        let hosts = try knownHosts(store, target)
        guard let line = try? String(contentsOf: hosts, encoding: .utf8),
              let type = line.split(separator: " ").dropFirst().first.map(String.init) else {
            throw MacError("Подтвердите отпечаток ключа сервера: нажмите «Проверить подключение».")
        }
        return ["-o", "StrictHostKeyChecking=yes", "-o", "UserKnownHostsFile=" + hosts.path, "-o", "GlobalKnownHostsFile=/dev/null",
                "-o", "HostKeyAlgorithms=" + type, "-o", "ConnectTimeout=15", "-o", "ServerAliveInterval=15", "-o", "ServerAliveCountMax=3", flag, String(target.port)]
    }

    /// Runs sftp batch commands (one per line); lines starting with "-" may fail without stopping the batch.
    private static func sftp(_ target: Target, store: MacStore, _ commands: [String]) async throws -> Output {
        guard FileManager.default.fileExists(atPath: try keyFile(store).path) else {
            throw MacError("Создайте SSH-ключ: кнопка «Создать ключ и добавить на сервер».")
        }
        let identity = try keyFile(store).path
        let options = try connectionOptions(target, store: store, port: "-P")
        var arguments = ["-q", "-b", "-", "-o", "BatchMode=yes", "-o", "PreferredAuthentications=publickey", "-o", "IdentitiesOnly=yes", "-i", identity]
        arguments += options
        arguments.append(target.user + "@" + target.host)
        return try await run("/usr/bin/sftp", arguments, input: commands.joined(separator: "\n") + "\n")
    }

    // MARK: Host key and key pair

    private static func scan(_ target: Target) async throws -> (line: String, fingerprint: String) {
        let output = try await run("/usr/bin/ssh-keyscan", ["-T", "10", "-p", String(target.port), "-t", "ed25519,ecdsa,rsa", target.host], timeout: 25)
        let lines = output.out.split(separator: "\n").map(String.init).filter { !$0.hasPrefix("#") && !$0.isEmpty }
        guard !lines.isEmpty else { throw MacError("Не удалось подключиться к серверу. Проверьте адрес и порт.") }
        let line = ["ssh-ed25519", "ecdsa-sha2", "ssh-rsa"].compactMap { type in lines.first { $0.contains(" " + type) } }.first ?? lines[0]
        let temporary = FileManager.default.temporaryDirectory.appendingPathComponent("sputnik-hostkey-" + UUID().uuidString)
        try line.write(to: temporary, atomically: true, encoding: .utf8)
        defer { try? FileManager.default.removeItem(at: temporary) }
        let printed = try await run("/usr/bin/ssh-keygen", ["-l", "-E", "sha256", "-f", temporary.path], timeout: 15)
        guard let fingerprint = printed.out.split(separator: " ").dropFirst().first.map(String.init), fingerprint.hasPrefix("SHA256:") else {
            throw MacError("Не удалось прочитать ключ сервера.")
        }
        return (line, fingerprint)
    }

    private static func ensureKey(_ store: MacStore) async throws -> String {
        let file = try keyFile(store)
        if !FileManager.default.fileExists(atPath: file.path) {
            let made = try await run("/usr/bin/ssh-keygen", ["-q", "-t", "ed25519", "-N", "", "-C", "sputnik", "-f", file.path], timeout: 30)
            guard made.status == 0 else { throw MacError("Не удалось создать SSH-ключ.") }
        }
        guard let pub = publicKey(store) else { throw MacError("Не удалось прочитать открытый ключ.") }
        return pub
    }

    // MARK: Bridge

    static func execute(_ action: String, _ values: [String: Any], store: MacStore) async throws -> Any? {
        switch action {
        case "sftpKey":
            return ["exists": publicKey(store) != nil, "publicKey": publicKey(store) ?? ""]
        case "sftpProbe":
            let result = try await scan(try Target(values, needsUser: false))
            return ["fingerprint": result.fingerprint]
        case "sftpTrust":
            let target = try Target(values, needsUser: false)
            let result = try await scan(target)
            guard result.fingerprint == (values["fingerprint"] as? String) else { throw MacError("Ключ сервера изменился во время подтверждения. Повторите проверку.") }
            try (result.line + "\n").write(to: try knownHosts(store, target), atomically: true, encoding: .utf8)
            return nil
        case "sftpInstallKey":
            let target = try Target(values)
            let password = values["password"] as? String ?? ""
            guard !password.isEmpty, password.count <= 500 else { throw MacError("Введите пароль от сервера: он нужен один раз и не сохраняется.") }
            let pub = try await ensureKey(store)
            guard !pub.contains("'"), !pub.contains("\n") else { throw MacError("Недопустимый ключ.") }
            let askpass = try support(store).appendingPathComponent("askpass.sh")
            try "#!/bin/sh\nprintf '%s\\n' \"$SPUTNIK_ASKPASS\"\n".write(to: askpass, atomically: true, encoding: .utf8)
            try FileManager.default.setAttributes([.posixPermissions: 0o700], ofItemAtPath: askpass.path)
            defer { try? FileManager.default.removeItem(at: askpass) }
            let command = "mkdir -p ~/.ssh && chmod 700 ~/.ssh && (grep -qxF '\(pub)' ~/.ssh/authorized_keys 2>/dev/null || echo '\(pub)' >> ~/.ssh/authorized_keys) && chmod 600 ~/.ssh/authorized_keys"
            let options = try connectionOptions(target, store: store, port: "-p")
            let arguments = ["-o", "PubkeyAuthentication=no", "-o", "PreferredAuthentications=password,keyboard-interactive", "-o", "NumberOfPasswordPrompts=1"]
                + options + [target.user + "@" + target.host, command]
            let output = try await run("/usr/bin/ssh", arguments, environment: ["SSH_ASKPASS": askpass.path, "SSH_ASKPASS_REQUIRE": "force", "SPUTNIK_ASKPASS": password, "DISPLAY": ":0"], timeout: 45)
            guard output.status == 0 else {
                if output.err.contains("Permission denied") { throw MacError("Сервер отклонил логин или пароль.") }
                throw translate(output)
            }
            return ["publicKey": pub]
        case "sftp":
            return try await transfer(values, store: store)
        default:
            throw MacError("Неизвестное действие сервера.")
        }
    }

    private static func transfer(_ values: [String: Any], store: MacStore) async throws -> Any? {
        let target = try Target(values)
        let (root, sync) = try target.syncPath()
        switch values["op"] as? String {
        case "test":
            let output = try await sftp(target, store: store, ["ls \"\(root)\""])
            if output.status == 0 { return "Подключение работает." }
            if output.err.contains("No such file") || output.err.contains("not found") { return "Подключение работает. Папка " + root + " будет создана при первой синхронизации." }
            throw translate(output)
        case "download":
            let listing = try await sftp(target, store: store, ["ls -l \"\(sync)\""])
            if listing.status != 0 {
                if listing.err.contains("No such file") || listing.err.contains("not found") { return [Any]() }
                throw translate(listing)
            }
            let files = try parseListing(listing.out)
            guard files.count <= 100 else { throw MacError("Слишком много устройств на сервере.") }
            if files.contains(where: { $0.size > maxFile }) { throw MacError("Файл синхронизации слишком велик.") }
            guard !files.isEmpty else { return [Any]() }
            let temporary = FileManager.default.temporaryDirectory.appendingPathComponent("sputnik-sync-" + UUID().uuidString)
            try FileManager.default.createDirectory(at: temporary, withIntermediateDirectories: true, attributes: [.posixPermissions: 0o700])
            defer { try? FileManager.default.removeItem(at: temporary) }
            let fetched = try await sftp(target, store: store, files.map { "get \"\(sync)/\($0.name)\" \"\(temporary.path)/\($0.name)\"" })
            guard fetched.status == 0 else { throw translate(fetched) }
            return try files.map { file in
                guard let data = try? Data(contentsOf: temporary.appendingPathComponent(file.name)),
                      let peer = (try? JSONSerialization.jsonObject(with: data)) as? [String: Any] else { throw MacError("Повреждён файл синхронизации.") }
                return peer
            }
        case "upload":
            guard let device = values["device"] as? String, device.count == 32, device.allSatisfy({ $0.isHexDigit }),
                  let state = values["state"], JSONSerialization.isValidJSONObject(state) else { throw MacError("Некорректные данные синхронизации.") }
            let bytes = try JSONSerialization.data(withJSONObject: state, options: [.sortedKeys])
            guard bytes.count <= maxFile else { throw MacError("Данные синхронизации слишком велики.") }
            let temporary = FileManager.default.temporaryDirectory.appendingPathComponent("sputnik-sync-" + UUID().uuidString)
            try bytes.write(to: temporary, options: [.atomic])
            try FileManager.default.setAttributes([.posixPermissions: 0o600], ofItemAtPath: temporary.path)
            defer { try? FileManager.default.removeItem(at: temporary) }
            var commands = directories(of: sync).map { "-mkdir \"\($0)\"" }
            commands += ["put \"\(temporary.path)\" \"\(sync)/\(device).json.tmp\"", "-rm \"\(sync)/\(device).json\"",
                         "rename \"\(sync)/\(device).json.tmp\" \"\(sync)/\(device).json\""]
            let output = try await sftp(target, store: store, commands)
            guard output.status == 0 else { throw translate(output) }
            return nil
        default:
            throw MacError("Неизвестное действие сервера.")
        }
    }

    /// Every folder on the way to `path`, outermost first ("/a/b/c" gives "/a", "/a/b", "/a/b/c"; "a/b" gives "a", "a/b").
    nonisolated static func directories(of path: String) -> [String] {
        var result: [String] = []
        let absolute = path.hasPrefix("/")
        var accumulated = ""
        for part in path.split(separator: "/") where part != "." {
            accumulated = accumulated.isEmpty ? (absolute ? "/" + part : String(part)) : accumulated + "/" + part
            result.append(accumulated)
        }
        return result
    }

    /// Regular files named like "<name>.json" in an `ls -l` listing: (name, size).
    nonisolated static func parseListing(_ text: String) throws -> [(name: String, size: Int)] {
        let pattern = try NSRegularExpression(pattern: "^-\\S+\\s+\\S+\\s+\\S+\\s+\\S+\\s+(\\d+)\\s+\\S+\\s+\\S+\\s+\\S+\\s+(.+)$")
        var result: [(name: String, size: Int)] = []
        for line in text.split(separator: "\n").map(String.init) {
            let range = NSRange(line.startIndex..., in: line)
            guard let match = pattern.firstMatch(in: line, range: range), let sizeRange = Range(match.range(at: 1), in: line),
                  let nameRange = Range(match.range(at: 2), in: line), let size = Int(line[sizeRange]) else { continue }
            let name = String(line[nameRange]).trimmingCharacters(in: .whitespaces)
            guard name.lowercased().hasSuffix(".json"), name.range(of: "^[A-Za-z0-9._-]+$", options: .regularExpression) != nil else { continue }
            result.append((name, size))
        }
        return result
    }

    /// Smoke-test check of the parts that need no server.
    static func verify() async throws {
        let listing = """
        sftp> ls -l "Sputnik-sync-v1"
        drwxr-xr-x    2 ivan     ivan         4096 Dec  5 10:00 old
        -rw-r--r--    1 ivan     ivan        12345 Dec  5 10:00 0123456789abcdef0123456789abcdef.json
        -rw-r--r--    1 ivan     ivan           99 Dec  5 10:01 notes.txt
        -rw-r--r--    1 ivan     ivan            7 Dec  5 10:02 abc.json.tmp
        """
        let files = try parseListing(listing)
        guard files.count == 1, files[0].name == "0123456789abcdef0123456789abcdef.json", files[0].size == 12345 else { throw MacError("SFTP listing parser") }
        guard directories(of: "/home/u/sync/Sputnik-sync-v1") == ["/home", "/home/u", "/home/u/sync", "/home/u/sync/Sputnik-sync-v1"],
              directories(of: "sync/Sputnik-sync-v1") == ["sync", "sync/Sputnik-sync-v1"] else { throw MacError("SFTP directory list") }
        let target = try Target(["host": "example.com", "port": NSNumber(value: 2222), "user": "ivan", "remote": "~/sputnik"])
        guard try target.syncPath().sync == "sputnik/Sputnik-sync-v1", target.key == "example.com_2222" else { throw MacError("SFTP path") }
        for bad in [["host": "-oProxyCommand=x", "user": "a", "remote": "x"], ["host": "h", "user": "-a", "remote": "x"]] as [[String: Any]] {
            if (try? Target(bad)) != nil { throw MacError("SFTP argument check") }
        }
        // ssh-keygen is part of macOS: a key pair can be made without a server.
        let directory = FileManager.default.temporaryDirectory.appendingPathComponent("sputnik-keygen-" + UUID().uuidString)
        try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: directory) }
        let made = try await run("/usr/bin/ssh-keygen", ["-q", "-t", "ed25519", "-N", "", "-C", "sputnik", "-f", directory.appendingPathComponent("k").path], timeout: 30)
        let pub = (try? String(contentsOf: directory.appendingPathComponent("k.pub"), encoding: .utf8)) ?? ""
        guard made.status == 0, pub.hasPrefix("ssh-ed25519 ") else { throw MacError("ssh-keygen unavailable") }
    }
}
