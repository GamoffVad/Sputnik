import AppKit
import Foundation
import Security

/// Transports for synchronization: a shared folder and a GitHub repository. The merge itself is done by the web UI (sync-engine.js);
/// this file only moves the per-device snapshots ("Sputnik-sync-v1/<device>.json", the same layout as the Windows app) and keeps the
/// GitHub token in the Keychain. The token is never given to the web page.
@MainActor
enum SyncRemote {
    private static let folderName = "Sputnik-sync-v1"
    private static let maxFile = 64_000_000
    private static let session: URLSession = {
        let config = URLSessionConfiguration.ephemeral
        config.timeoutIntervalForRequest = 30
        config.timeoutIntervalForResource = 90
        config.httpCookieStorage = nil
        return URLSession(configuration: config)
    }()
    private static let tokenQuery: [String: Any] = [
        kSecClass as String: kSecClassGenericPassword,
        kSecAttrService as String: "com.gamoffvad.sputnik", kSecAttrAccount as String: "sync-github"
    ]

    static func execute(_ action: String, _ values: [String: Any], store: MacStore) async throws -> Any? {
        switch action {
        case "syncPickFolder":
            let panel = NSOpenPanel()
            panel.canChooseDirectories = true
            panel.canChooseFiles = false
            panel.canCreateDirectories = true
            panel.prompt = "Выбрать"
            panel.message = "Выберите общую папку для синхронизации (например, в iCloud Drive, Dropbox или на сетевом диске)."
            NSApp.activate(ignoringOtherApps: true)
            return panel.runModal() == .OK ? panel.url?.path : nil
        case "syncFolderRead":
            return try readFolder(try folder(values, store: store))
        case "syncFolderWrite":
            let url = try folder(values, store: store)
            let directory = url.appendingPathComponent(folderName)
            try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
            try serialize(values["state"]).write(to: directory.appendingPathComponent(try device(values) + ".json"), options: .atomic)
            return nil
        case "syncGitHub":
            return try await gitHub(values)
        case "syncToken":
            switch values["op"] as? String {
            case "set":
                let token = (values["token"] as? String ?? "").trimmingCharacters(in: .whitespacesAndNewlines)
                guard (10...400).contains(token.count), !token.contains(where: { $0.isWhitespace || !$0.isASCII }) else {
                    throw MacError("Токен содержит недопустимые символы.")
                }
                try storeToken(token)
                return true
            case "clear":
                try storeToken(nil)
                return false
            default:
                return readToken() != nil
            }
        case "syncBackup":
            let directory = store.dataDirectory.appendingPathComponent("sync-backups")
            try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
            let stamp = ISO8601DateFormatter().string(from: Date()).replacingOccurrences(of: ":", with: "")
            try serialize(values["value"]).write(to: directory.appendingPathComponent(stamp + "-" + UUID().uuidString + ".json"), options: .atomic)
            let old = (try? FileManager.default.contentsOfDirectory(at: directory, includingPropertiesForKeys: nil))?.sorted { $0.lastPathComponent < $1.lastPathComponent } ?? []
            for file in old.dropLast(30) { try? FileManager.default.removeItem(at: file) }
            return nil
        default:
            throw MacError("Неизвестное действие синхронизации.")
        }
    }

    private static func serialize(_ value: Any?) throws -> Data {
        guard let value, JSONSerialization.isValidJSONObject(value) else { throw MacError("Некорректные данные синхронизации.") }
        let bytes = try JSONSerialization.data(withJSONObject: value, options: [.sortedKeys])
        guard bytes.count <= maxFile else { throw MacError("Данные синхронизации слишком велики.") }
        return bytes
    }

    private static func device(_ values: [String: Any]) throws -> String {
        guard let id = values["device"] as? String, id.count == 32, id.allSatisfy({ $0.isHexDigit }) else {
            throw MacError("Некорректный идентификатор устройства.")
        }
        return id
    }

    /// The shared folder: it must exist and stay outside the application's own data, like in the Windows app.
    private static func folder(_ values: [String: Any], store: MacStore) throws -> URL {
        let path = (values["folder"] as? String ?? "").trimmingCharacters(in: .whitespacesAndNewlines)
        guard !path.isEmpty else { throw MacError("Выберите общую папку.") }
        let url = URL(fileURLWithPath: (path as NSString).expandingTildeInPath).standardizedFileURL.resolvingSymlinksInPath()
        let own = store.dataDirectory.standardizedFileURL.resolvingSymlinksInPath().path + "/"
        let chosen = url.path + "/"
        if chosen.hasPrefix(own) || own.hasPrefix(chosen) { throw MacError("Выберите отдельную общую папку вне данных приложения.") }
        var directory: ObjCBool = false
        guard FileManager.default.fileExists(atPath: url.path, isDirectory: &directory), directory.boolValue else { throw MacError("Общая папка недоступна.") }
        return url
    }

    private static func readFolder(_ url: URL) throws -> [Any] {
        let directory = url.appendingPathComponent(folderName)
        guard FileManager.default.fileExists(atPath: directory.path) else { return [] }
        let files = try FileManager.default.contentsOfDirectory(at: directory, includingPropertiesForKeys: [.fileSizeKey])
            .filter { $0.pathExtension.lowercased() == "json" }
        guard files.count <= 100 else { throw MacError("Слишком много устройств в общей папке.") }
        return try files.map { file in
            let size = (try? file.resourceValues(forKeys: [.fileSizeKey]).fileSize) ?? 0
            guard size <= maxFile else { throw MacError("Файл синхронизации слишком велик.") }
            guard let data = try? Data(contentsOf: file), let peer = try? JSONSerialization.jsonObject(with: data) as? [String: Any] else {
                throw MacError("Повреждён файл синхронизации.")
            }
            return peer
        }
    }

    // MARK: GitHub

    private static func readToken() -> String? {
        var query = tokenQuery
        query[kSecReturnData as String] = true
        var value: AnyObject?
        guard SecItemCopyMatching(query as CFDictionary, &value) == errSecSuccess, let data = value as? Data else { return nil }
        return String(data: data, encoding: .utf8)
    }

    private static func storeToken(_ token: String?) throws {
        if let token {
            let data = Data(token.utf8)
            let status = SecItemUpdate(tokenQuery as CFDictionary, [kSecValueData as String: data] as CFDictionary)
            if status == errSecItemNotFound {
                var item = tokenQuery
                item[kSecValueData as String] = data
                guard SecItemAdd(item as CFDictionary, nil) == errSecSuccess else { throw MacError("Не удалось сохранить токен в Связке ключей.") }
            } else if status != errSecSuccess { throw MacError("Не удалось обновить токен в Связке ключей.") }
        } else {
            let status = SecItemDelete(tokenQuery as CFDictionary)
            guard status == errSecSuccess || status == errSecItemNotFound else { throw MacError("Не удалось удалить токен.") }
        }
    }

    private struct Repository {
        let name: String, branch: String, directory: String

        init(_ values: [String: Any]) throws {
            name = (values["repo"] as? String ?? "").trimmingCharacters(in: .whitespacesAndNewlines)
            branch = (values["branch"] as? String ?? "").trimmingCharacters(in: .whitespacesAndNewlines)
            directory = (values["path"] as? String ?? "").trimmingCharacters(in: CharacterSet(charactersIn: "/ ")).replacingOccurrences(of: "\\", with: "/")
            let nameOK = name.range(of: "^[A-Za-z0-9._-]{1,100}/[A-Za-z0-9._-]{1,100}$", options: .regularExpression) != nil
            guard nameOK else { throw MacError("Укажите репозиторий в виде владелец/название, например ivan/sputnik-data.") }
            guard branch.isEmpty || branch.range(of: "^[A-Za-z0-9._/-]{1,100}$", options: .regularExpression) != nil else { throw MacError("Недопустимое имя ветки.") }
            guard !directory.contains(".."), !directory.contains("?"), !directory.contains("#"), !directory.unicodeScalars.contains(where: { $0.value < 32 }) else {
                throw MacError("Недопустимая папка в репозитории.")
            }
        }

        func url(_ file: String? = nil) -> URL {
            let allowed = CharacterSet.alphanumerics.union(CharacterSet(charactersIn: "-._~"))
            var parts = directory.split(separator: "/").map(String.init) + [SyncRemote.folderName]
            if let file { parts.append(file) }
            let path = parts.compactMap { $0.addingPercentEncoding(withAllowedCharacters: allowed) }.joined(separator: "/")
            var text = "https://api.github.com/repos/\(name)/contents/\(path)"
            if !branch.isEmpty, let encoded = branch.addingPercentEncoding(withAllowedCharacters: allowed) { text += "?ref=\(encoded)" }
            return URL(string: text)!
        }
    }

    private static func send(_ method: String, _ url: URL, token: String, accept: String = "application/vnd.github+json", body: Data? = nil) async throws -> (Data, Int) {
        var request = URLRequest(url: url)
        request.httpMethod = method
        request.setValue("Bearer \(token)", forHTTPHeaderField: "Authorization")
        request.setValue(accept, forHTTPHeaderField: "Accept")
        request.setValue("Sputnik-sync", forHTTPHeaderField: "User-Agent")
        request.setValue("2022-11-28", forHTTPHeaderField: "X-GitHub-Api-Version")
        if let body {
            request.httpBody = body
            request.setValue("application/json", forHTTPHeaderField: "Content-Type")
        }
        let data: Data, response: URLResponse
        do { (data, response) = try await session.data(for: request) } catch { throw MacError("Нет связи с GitHub. Проверьте подключение.") }
        let status = (response as? HTTPURLResponse)?.statusCode ?? 0
        if (200..<300).contains(status) || (status == 404 && method == "GET") { return (data, status) }
        switch status {
        case 401: throw MacError("GitHub отклонил токен. Проверьте, что он не истёк.")
        case 403: throw MacError("Нет доступа или превышен лимит запросов GitHub. Проверьте права токена (Contents: Read and write).")
        case 404: throw MacError("Репозиторий или ветка не найдены, либо токен не имеет к ним доступа.")
        case 409, 422: throw MacError("Файл на GitHub изменился одновременно. Повторите синхронизацию.")
        default: throw MacError("GitHub вернул ошибку \(status).")
        }
    }

    private static func gitHub(_ values: [String: Any]) async throws -> Any? {
        let repository = try Repository(values)
        guard let token = readToken() else { throw MacError("Укажите токен доступа GitHub.") }
        switch values["op"] as? String {
        case "test":
            let (data, status) = try await send("GET", URL(string: "https://api.github.com/repos/\(repository.name)")!, token: token)
            guard status != 404 else { throw MacError("Репозиторий не найден или токен не имеет к нему доступа.") }
            let info = (try? JSONSerialization.jsonObject(with: data)) as? [String: Any]
            if ((info?["permissions"] as? [String: Any])?["push"] as? Bool) == false { throw MacError("У токена нет права записи в этот репозиторий.") }
            let isPublic = (info?["private"] as? Bool) == false
            return "Подключение работает." + (isPublic ? " Внимание: репозиторий публичный, ваши данные увидят все." : "")
        case "download":
            let (listing, status) = try await send("GET", repository.url(), token: token)
            guard status != 404 else { return [Any]() }
            guard let list = (try? JSONSerialization.jsonObject(with: listing)) as? [[String: Any]] else { throw MacError("Неожиданный ответ GitHub.") }
            var files: [String] = []
            for item in list {
                let name = item["name"] as? String ?? ""
                guard item["type"] as? String == "file", name.lowercased().hasSuffix(".json"), !name.contains(where: { "/\\:".contains($0) }) else { continue }
                if ((item["size"] as? NSNumber)?.intValue ?? 0) > maxFile { throw MacError("Файл синхронизации слишком велик.") }
                files.append(name)
            }
            guard files.count <= 100 else { throw MacError("Слишком много устройств в репозитории.") }
            var peers: [Any] = []
            for name in files {
                let (data, code) = try await send("GET", repository.url(name), token: token, accept: "application/vnd.github.raw+json")
                if code == 404 { continue }
                guard let peer = (try? JSONSerialization.jsonObject(with: data)) as? [String: Any] else { throw MacError("Повреждён файл синхронизации.") }
                peers.append(peer)
            }
            return peers
        case "upload":
            let name = try device(values) + ".json"
            let content = try serialize(values["state"])
            var sha: String?
            let (current, status) = try await send("GET", repository.url(name), token: token)
            if status != 404 { sha = ((try? JSONSerialization.jsonObject(with: current)) as? [String: Any])?["sha"] as? String }
            var body: [String: Any] = ["message": "Спутник: синхронизация", "content": content.base64EncodedString()]
            if let sha { body["sha"] = sha }
            if !repository.branch.isEmpty { body["branch"] = repository.branch }
            _ = try await send("PUT", repository.url(name), token: token, body: try JSONSerialization.data(withJSONObject: body))
            return nil
        default:
            throw MacError("Неизвестное действие GitHub.")
        }
    }
}
