import AppKit
import Foundation
import UniformTypeIdentifiers

/// File dialogs and backups for "Импорт и экспорт". The web page builds and validates the packages; this side only moves bytes.
@MainActor
enum DataFilesNative {
    private static let maxBytes = 64_000_000

    static func execute(_ action: String, _ values: [String: Any], store: MacStore) throws -> Any? {
        switch action {
        case "dataSave":
            guard let name = values["name"] as? String, let text = values["text"] as? String, text.utf8.count <= maxBytes else {
                throw MacError("Некорректные данные для сохранения.")
            }
            let panel = NSSavePanel()
            panel.allowedContentTypes = [.json]
            panel.nameFieldStringValue = name
            panel.canCreateDirectories = true
            NSApp.activate(ignoringOtherApps: true)
            guard panel.runModal() == .OK, let url = panel.url else { return nil }
            guard !url.standardizedFileURL.path.hasPrefix(store.dataDirectory.standardizedFileURL.path + "/") else {
                throw MacError("Выберите другую папку: эта используется приложением для хранения данных.")
            }
            try Data(text.utf8).write(to: url, options: .atomic)
            return url.lastPathComponent
        case "dataOpen":
            let panel = NSOpenPanel()
            panel.allowedContentTypes = [.json]
            panel.canChooseDirectories = false
            panel.allowsMultipleSelection = false
            NSApp.activate(ignoringOtherApps: true)
            guard panel.runModal() == .OK, let url = panel.url else { return nil }
            let size = (try? url.resourceValues(forKeys: [.fileSizeKey]).fileSize) ?? 0
            guard size <= maxBytes else { throw MacError("Файл слишком велик или имеет неподдерживаемый формат.") }
            guard let data = try? Data(contentsOf: url), let text = String(data: data, encoding: .utf8) else {
                throw MacError("Файл повреждён или содержит недопустимые данные.")
            }
            return text
        case "dataBackup":
            guard let value = values["value"], JSONSerialization.isValidJSONObject(value) else { throw MacError("Некорректная резервная копия.") }
            let directory = store.dataDirectory.appendingPathComponent("import-backups")
            try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
            let stamp = ISO8601DateFormatter().string(from: Date()).replacingOccurrences(of: ":", with: "")
            try JSONSerialization.data(withJSONObject: value).write(to: directory.appendingPathComponent(stamp + "-" + UUID().uuidString + ".json"), options: .atomic)
            let old = (try? FileManager.default.contentsOfDirectory(at: directory, includingPropertiesForKeys: nil))?.sorted { $0.lastPathComponent < $1.lastPathComponent } ?? []
            for file in old.dropLast(30) { try? FileManager.default.removeItem(at: file) }
            return nil
        default:
            throw MacError("Неизвестное действие.")
        }
    }
}
