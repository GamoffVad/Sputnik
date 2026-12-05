import AppKit
import Foundation
import ImageIO
import UniformTypeIdentifiers

struct MacError: LocalizedError {
    let errorDescription: String?
    init(_ message: String) { errorDescription = message }
}

@MainActor
final class MacStore {
    let root: URL
    let dataDirectory: URL
    let pets: URL
    let pending: URL
    let icons: URL
    private let workspace: URL
    private let fm = FileManager.default

    init(dataOverride: URL? = nil) throws {
        guard let resources = Bundle.main.resourceURL,
              FileManager.default.fileExists(atPath: resources.appendingPathComponent("wwwroot/index.html").path) else {
            throw MacError("В пакете отсутствуют файлы интерфейса «Спутника».")
        }
        root = resources.appendingPathComponent("wwwroot", isDirectory: true)
        let support = try FileManager.default.url(for: .applicationSupportDirectory, in: .userDomainMask, appropriateFor: nil, create: true)
        let directory = dataOverride ?? support.appendingPathComponent("Sputnik", isDirectory: true)
        dataDirectory = directory
        pets = directory.appendingPathComponent("pets", isDirectory: true)
        pending = directory.appendingPathComponent("preview", isDirectory: true)
        icons = directory.appendingPathComponent("icons", isDirectory: true)
        workspace = directory.appendingPathComponent("workspace.json")
        for folder in [dataDirectory, pets, pending, icons] {
            try fm.createDirectory(at: folder, withIntermediateDirectories: true, attributes: [.posixPermissions: 0o700])
        }
        let yesterday = Date().addingTimeInterval(-86_400)
        for entry in (try? fm.contentsOfDirectory(at: pending, includingPropertiesForKeys: [.contentModificationDateKey])) ?? [] {
            if let date = try? entry.resourceValues(forKeys: [.contentModificationDateKey]).contentModificationDate,
               date < yesterday { try? fm.removeItem(at: entry) }
        }
    }

    func readWorkspace() -> [String: Any] { read(workspace) ?? [:] }

    func writeWorkspace(_ value: [String: Any]) throws { try write(value, to: workspace) }

    /// Data files shared in format with the Windows app; the web UI reads and writes them whole.
    static let featureFiles: Set<String> = ["dates.json", "notification-settings.json", "focus.json",
                                                   "profiles.json", "tasks.json", "notifications.json", "hotkeys.json", "sticky-notes.json",
                                                   "modules.json", "weather-cache.json", "sync-config.json", "sync-status.json"]
    /// Per-profile synchronization state ("sync-state-<profile>.json") is allowed besides the fixed names.
    static func allowedFeature(_ name: String) -> Bool {
        featureFiles.contains(name) || name.range(of: "^sync-state-[A-Za-z0-9_-]{1,64}\\.json$", options: .regularExpression) != nil
    }

    func readFeature(_ name: String) throws -> Any {
        guard Self.allowedFeature(name) else { throw MacError("Недопустимое имя файла данных.") }
        let url = dataDirectory.appendingPathComponent(name)
        guard let data = try? Data(contentsOf: url) else { return [Any]() }
        guard let value = try? JSONSerialization.jsonObject(with: data) else {
            Self.keepCorruptCopy(of: url)
            return [Any]()
        }
        return value
    }

    func writeFeature(_ name: String, _ value: Any?) throws {
        guard Self.allowedFeature(name) else { throw MacError("Недопустимое имя файла данных.") }
        guard let value, JSONSerialization.isValidJSONObject(value) else { throw MacError("Некорректные данные.") }
        let bytes = try JSONSerialization.data(withJSONObject: value, options: [.sortedKeys])
        guard bytes.count <= 8_000_000 else { throw MacError("Локальные данные слишком велики.") }
        try bytes.write(to: dataDirectory.appendingPathComponent(name), options: .atomic)
    }

    func readSettings(_ name: String) -> [String: Any] { read(dataDirectory.appendingPathComponent(name)) ?? [:] }

    func writeSettings(_ value: [String: Any], name: String) throws {
        try write(value, to: dataDirectory.appendingPathComponent(name))
    }

    func bundledPetManifests() -> [[String: Any]] {
        guard let data = try? Data(contentsOf: root.appendingPathComponent("assets/pets.json")) else { return [] }
        return (try? JSONSerialization.jsonObject(with: data)) as? [[String: Any]] ?? []
    }

    func installedPetManifests() -> [[String: Any]] {
        let bundledIDs = Set(bundledPetManifests().compactMap { $0["id"] as? String })
        let items = (try? fm.contentsOfDirectory(at: pets, includingPropertiesForKeys: [.isDirectoryKey], options: .skipsHiddenFiles)) ?? []
        return items.compactMap { folder in
            guard let info = read(folder.appendingPathComponent("pet.json")),
                  info["id"] as? String == folder.lastPathComponent,
                  !bundledIDs.contains(folder.lastPathComponent) else { return nil }
            return info
        }.sorted { ($0["name"] as? String ?? "") < ($1["name"] as? String ?? "") }
    }

    func webPet(_ pet: [String: Any], path: String) -> [String: Any] {
        var copy = pet
        func webNeutral(_ item: [String: Any]) -> [String: Any] {
            var result = item
            if let name = item["file"] as? String { result["file"] = path + "/" + name }
            return result
        }
        if let neutral = pet["neutral"] as? [String: Any] { copy["neutral"] = webNeutral(neutral) }
        copy["animations"] = (pet["animations"] as? [[String: Any]] ?? []).map { clip in
            var clip = clip
            if let neutral = clip["neutral"] as? [String: Any] { clip["neutral"] = webNeutral(neutral) }
            if let sheets = clip["sheets"] as? [[String: Any]] {
                clip["sheets"] = sheets.map { source in
                    var sheet = source
                    if let name = sheet["file"] as? String { sheet["file"] = path + "/" + name }
                    return sheet
                }
            } else if let name = clip["file"] as? String { clip["file"] = path + "/" + name }
            return clip
        }
        return copy
    }

    func choosePet() throws -> String? {
        let panel = NSOpenPanel()
        panel.allowedContentTypes = [UTType(filenameExtension: "pet") ?? .data]
        panel.canChooseDirectories = false
        panel.allowsMultipleSelection = false
        panel.message = "Выберите файл питомца «Спутника»."
        return panel.runModal() == .OK ? panel.url?.path : nil
    }

    func stagePet(_ path: String) async throws -> [String: Any] {
        let token = UUID().uuidString.lowercased()
        let stage = pending.appendingPathComponent(token, isDirectory: true)
        let bundled = root.appendingPathComponent("assets/pets.json")
        let pets = self.pets
        let file = URL(fileURLWithPath: path)
        let bytes = try await Task.detached(priority: .userInitiated) {
            let validated = try PetArchive.stage(file, at: stage, library: pets, builtins: bundled)
            return try JSONSerialization.data(withJSONObject: validated)
        }.value
        guard let manifest = try JSONSerialization.jsonObject(with: bytes) as? [String: Any] else {
            throw MacError("Не удалось подготовить предпросмотр питомца.")
        }
        var preview = webPet(manifest, path: "preview/\(token)")
        preview["token"] = token
        if let id = manifest["id"] as? String {
            preview["replacesExisting"] = fm.fileExists(atPath: pets.appendingPathComponent(id).path)
        }
        return preview
    }

    func installPet(_ token: String) throws -> [String: Any] {
        guard UUID(uuidString: token)?.uuidString.lowercased() == token else {
            throw MacError("Откройте файл питомца снова.")
        }
        let stage = pending.appendingPathComponent(token, isDirectory: true)
        guard var info = read(stage.appendingPathComponent("pet.json")), let id = info["id"] as? String,
              id.range(of: "^[a-z0-9][a-z0-9-]{0,48}$", options: .regularExpression) != nil else {
            throw MacError("Пакет не найден. Откройте файл питомца снова.")
        }
        // Reload images even when an update keeps the same animation metadata.
        info["resourceRevision"] = UUID().uuidString.lowercased()
        try write(info, to: stage.appendingPathComponent("pet.json"))
        let target = pets.appendingPathComponent(id, isDirectory: true)
        var previous: URL?
        if fm.fileExists(atPath: target.path) {
            let backups = dataDirectory.appendingPathComponent("pet-backups", isDirectory: true)
            try fm.createDirectory(at: backups, withIntermediateDirectories: true)
            let backup = backups.appendingPathComponent(id + "-" + UUID().uuidString.lowercased(), isDirectory: true)
            try fm.moveItem(at: target, to: backup)
            previous = backup
        }
        do { try fm.moveItem(at: stage, to: target) }
        catch {
            if let previous { try fm.moveItem(at: previous, to: target) }
            throw error
        }
        return webPet(info, path: "pets/\(id)")
    }

    private func read(_ url: URL) -> [String: Any]? {
        guard let data = try? Data(contentsOf: url) else { return nil }
        guard let value = (try? JSONSerialization.jsonObject(with: data)) as? [String: Any] else {
            Self.keepCorruptCopy(of: url)
            return nil
        }
        return value
    }

    /// A file that cannot be read is not deleted or silently replaced: a copy ".corrupt" is kept next to it (once).
    nonisolated static func keepCorruptCopy(of url: URL) {
        let copy = url.appendingPathExtension("corrupt")
        guard !FileManager.default.fileExists(atPath: copy.path) else { return }
        try? FileManager.default.copyItem(at: url, to: copy)
    }

    private func write(_ value: [String: Any], to path: URL) throws {
        let bytes = try JSONSerialization.data(withJSONObject: value, options: [.sortedKeys])
        guard bytes.count <= 8_000_000 else { throw MacError("Локальные данные слишком велики.") }
        try bytes.write(to: path, options: .atomic)
    }
}

enum PetArchive {
    private static let maximum = 2 * 1024 * 1024 * 1024

    static func stage(_ source: URL, at directory: URL, library: URL, builtins: URL) throws -> [String: Any] {
        let fm = FileManager.default
        guard source.pathExtension.lowercased() == "pet" else {
            throw MacError("Выберите файл питомца с расширением .pet. Образ установщика .dmg здесь не открывается.")
        }
        let info = try source.resourceValues(forKeys: [.fileSizeKey, .isRegularFileKey])
        guard info.isRegularFile == true, let length = info.fileSize else {
            throw MacError("Не удалось прочитать файл .pet. Скачайте его полностью и откройте снова.")
        }
        guard length <= maximum + 1024 * 1024 else { throw MacError("Размер файла .pet превышает допустимый предел.") }
        try fm.createDirectory(at: directory, withIntermediateDirectories: false, attributes: nil)
        do {
            let archive = directory.appendingPathComponent("source.zip")
            try fm.copyItem(at: source, to: archive)
            let bytes = try Data(contentsOf: archive, options: .mappedIfSafe)
            let lengths = try entries(bytes)
            guard let length = lengths["manifest.json"], length <= 65536 else {
                throw MacError("В пакете нет допустимого manifest.json.")
            }
            let manifestData = try extract("manifest.json", size: length, from: archive)
            guard let pet = try JSONSerialization.jsonObject(with: manifestData) as? [String: Any],
                  let schema = pet["schemaVersion"] as? Int, (1...3).contains(schema),
                  let id = pet["id"] as? String, matches(id, "^[a-z0-9][a-z0-9-]{0,48}$"),
                  let rawTheme = pet["theme"] as? [String: Any],
                  let clips = pet["animations"] as? [[String: Any]], (1...24).contains(clips.count) else {
                throw MacError("Некорректный пакет питомца.")
            }
            let builtins = (try? JSONSerialization.jsonObject(with: Data(contentsOf: builtins))) as? [[String: Any]] ?? []
            guard !builtins.contains(where: { $0["id"] as? String == id }) else {
                throw MacError("Этот питомец уже входит в приложение.")
            }
            let name = try field(pet, "name", limit: 60)
            let description = pet["description"] as? String ?? ""
            guard description.count <= 300 else { throw MacError("Описание питомца слишком длинное.") }
            var theme = ["name": try field(rawTheme, "name", limit: 35)]
            for key in ["accent", "background", "surface"] {
                let color = try field(rawTheme, key, limit: 7)
                guard matches(color, "^#[A-Fa-f0-9]{6}$") else { throw MacError("Укажите цвет в формате #RRGGBB.") }
                theme[key] = color
            }
            var animations = [[String: Any]]()
            var names = Set<String>()
            var extracted = 0
            func readViewport(_ value: [String: Any], width: Int, height: Int) throws -> [String: Any] {
                func number(_ key: String) throws -> Double {
                    guard let n = value[key] as? NSNumber, n.doubleValue.isFinite,
                          abs(n.doubleValue) <= 8192 else { throw MacError("Некорректная область отображения.") }
                    return n.doubleValue
                }
                let x = try number("x"), y = try number("y"), w = try number("width"), h = try number("height")
                guard w >= 1, h >= 1, x < Double(width), y < Double(height), x + w > 0, y + h > 0 else {
                    throw MacError("Область отображения не содержит кадр.")
                }
                return ["x": x, "y": y, "width": w, "height": h]
            }
            func readNeutral(_ source: [String: Any], asset: String) throws -> [String: Any] {
                let file = try field(source, "file", limit: 160)
                guard matches(file, "^(?:[a-zA-Z0-9_-]+/)*[a-zA-Z0-9_-]+\\.[pP][nN][gG]$"),
                      let size = lengths[file], size > 0, size <= 512 * 1024 * 1024 else {
                    throw MacError("Некорректный опорный кадр.")
                }
                let data = try extract(file, size: size, from: archive)
                guard let image = CGImageSourceCreateWithData(data as CFData, nil),
                      CGImageSourceGetType(image).map({ ($0 as String) == UTType.png.identifier }) == true,
                      let props = CGImageSourceCopyPropertiesAtIndex(image, 0, nil) as? [String: Any],
                      let width = props[kCGImagePropertyPixelWidth as String] as? Int,
                      let height = props[kCGImagePropertyPixelHeight as String] as? Int,
                      width > 0, height > 0, width <= 2048, height <= 2048 else {
                    throw MacError("Некорректный размер опорного кадра.")
                }
                try data.write(to: directory.appendingPathComponent(asset), options: .atomic)
                var result: [String: Any] = ["file": asset]
                if source["blendFrames"] != nil { result["blendFrames"] = try integer(source, "blendFrames", 0...8) }
                if let viewport = source["viewport"] as? [String: Any] {
                    result["viewport"] = try readViewport(viewport, width: width, height: height)
                }
                return result
            }
            let neutral = try (pet["neutral"] as? [String: Any]).map { try readNeutral($0, asset: "neutral.png") }
            if schema == 3 && neutral == nil { throw MacError("Добавьте общий опорный кадр питомца.") }
            for (index, clip) in clips.enumerated() {
                let title = try field(clip, "name", limit: 60)
                guard names.insert(title.lowercased()).inserted else { throw MacError("Названия анимаций должны различаться.") }
                let w = try integer(clip, "frameWidth", 1...2048)
                let h = try integer(clip, "frameHeight", 1...2048)
                let count = try integer(clip, "frameCount", 1...480)
                let columns = try integer(clip, "columns", 1...64)
                let fps = try integer(clip, "fps", 1...60)
                var installed: [String: Any] = ["name": title, "frameWidth": w, "frameHeight": h,
                                                  "frameCount": count, "columns": columns, "fps": fps]
                if let clipNeutral = clip["neutral"] as? [String: Any] {
                    installed["neutral"] = try readNeutral(clipNeutral, asset: "neutral-\(index).png")
                }
                if let viewport = clip["viewport"] as? [String: Any] {
                    installed["viewport"] = try readViewport(viewport, width: w, height: h)
                }
                func extractSheet(_ part: [String: Any], asset: String, frames: Int) throws {
                    let file = try field(part, "file", limit: 160)
                    guard matches(file, "^(?:[a-zA-Z0-9_-]+/)*[a-zA-Z0-9_-]+\\.[pP][nN][gG]$"),
                          let size = lengths[file], size > 0 else { throw MacError("Некорректный PNG-лист.") }
                    extracted += size
                    guard size <= 512 * 1024 * 1024, extracted <= maximum else { throw MacError("Суммарный размер листов слишком велик.") }
                    let width = w * columns
                    let height = h * ((frames + columns - 1) / columns)
                    guard width <= 8192, height <= 8192, width * height <= 32_000_000 else {
                        throw MacError("Размер PNG-листа превышает допустимый.")
                    }
                    let data = try extract(file, size: size, from: archive)
                    guard let image = CGImageSourceCreateWithData(data as CFData, nil),
                          CGImageSourceGetType(image).map({ ($0 as String) == UTType.png.identifier }) == true,
                          let props = CGImageSourceCopyPropertiesAtIndex(image, 0, nil) as? [String: Any],
                          props[kCGImagePropertyPixelWidth as String] as? Int == width,
                          props[kCGImagePropertyPixelHeight as String] as? Int == height else {
                        throw MacError("Размер PNG не соответствует сетке кадров.")
                    }
                    try data.write(to: directory.appendingPathComponent(asset), options: .atomic)
                }
                if let sheets = clip["sheets"] as? [[String: Any]] {
                    guard (1...12).contains(sheets.count) else { throw MacError("Некорректное число PNG-листов.") }
                    var installedSheets = [[String: Any]]()
                    var total = 0
                    for (page, part) in sheets.enumerated() {
                        guard total < count else { throw MacError("Число кадров в PNG-листах превышено.") }
                        let frames = try integer(part, "frames", 1...(count - total))
                        let asset = "clip-\(index)-\(page).png"
                        try extractSheet(part, asset: asset, frames: frames)
                        installedSheets.append(["file": asset, "frames": frames])
                        total += frames
                    }
                    guard total == count else { throw MacError("Число кадров в PNG-листах не совпадает с анимацией.") }
                    installed["sheets"] = installedSheets
                } else {
                    let asset = "clip-\(index).png"
                    try extractSheet(clip, asset: asset, frames: count)
                    installed["file"] = asset
                }
                animations.append(installed)
            }
            try fm.removeItem(at: archive)
            var installed: [String: Any] = ["id": id, "name": name, "description": description,
                                            "theme": theme, "animations": animations]
            if let neutral { installed["neutral"] = neutral }
            if let scale = pet["displayScale"] as? Double, (0.75...3.6).contains(scale) { installed["displayScale"] = scale }
            try JSONSerialization.data(withJSONObject: installed).write(to: directory.appendingPathComponent("pet.json"), options: .atomic)
            return installed
        } catch {
            try? fm.removeItem(at: directory)
            throw error
        }
    }

    private static func entries(_ data: Data) throws -> [String: Int] {
        func u16(_ p: Int) -> Int { Int(data[p]) | Int(data[p+1]) << 8 }
        func u32(_ p: Int) -> Int { u16(p) | u16(p+2) << 16 }
        let error = MacError("В архиве питомца некорректный ZIP-каталог.")
        guard data.count >= 22, data.count <= maximum + 1024 * 1024 else { throw error }
        let lower = max(0, data.count - 65557)
        guard let end = stride(from: data.count - 22, through: lower, by: -1).first(where: {
            u32($0) == 0x06054b50 && $0 + 22 + u16($0 + 20) == data.count
        }), u16(end+4) == 0, u16(end+6) == 0 else { throw error }
        let count = u16(end+10)
        let size = u32(end+12)
        var offset = u32(end+16)
        guard (1...256).contains(count), u16(end+8) == count, offset + size == end else { throw error }
        var listed = [String: Int]()
        var total = 0
        for _ in 0..<count {
            guard offset + 46 <= end, u32(offset) == 0x02014b50, u16(offset+8) & 1 == 0,
                  [0,8].contains(u16(offset+10)) else { throw error }
            let length = u32(offset+24), nameLength = u16(offset+28)
            let next = offset + 46 + nameLength + u16(offset+30) + u16(offset+32)
            guard next <= end, nameLength > 0, nameLength <= 160,
                  let name = String(data: data[(offset+46)..<(offset+46+nameLength)], encoding: .utf8),
                  matches(name, "^[a-zA-Z0-9_-]+(?:/[a-zA-Z0-9_-]+)*(?:\\.[a-zA-Z0-9]+)?/?$"),
                  listed[name] == nil else { throw error }
            total += length
            guard total <= maximum else { throw MacError("Пакет слишком велик.") }
            listed[name] = length
            offset = next
        }
        guard offset == end else { throw error }
        return listed
    }

    private static func extract(_ name: String, size: Int, from archive: URL) throws -> Data {
        let pipe = Pipe()
        let command = Process()
        command.executableURL = URL(fileURLWithPath: "/usr/bin/unzip")
        command.arguments = ["-p", archive.path, name]
        command.standardInput = FileHandle.nullDevice
        command.standardOutput = pipe
        command.standardError = FileHandle.nullDevice
        try command.run()
        var data = Data()
        do {
            while let chunk = try pipe.fileHandleForReading.read(upToCount: 64 * 1024), !chunk.isEmpty {
                guard data.count + chunk.count <= size else { throw MacError("Размер элемента ZIP не совпадает с каталогом.") }
                data.append(chunk)
            }
        } catch {
            command.terminate()
            command.waitUntilExit()
            throw error
        }
        command.waitUntilExit()
        guard command.terminationStatus == 0, data.count == size else {
            throw MacError("Не удалось прочитать элемент архива.")
        }
        return data
    }

    private static func matches(_ value: String, _ expression: String) -> Bool {
        value.range(of: expression, options: .regularExpression) == value.startIndex..<value.endIndex
    }

    private static func field(_ object: [String: Any], _ key: String, limit: Int) throws -> String {
        let value = (object[key] as? String ?? "").trimmingCharacters(in: .whitespacesAndNewlines)
        guard (1...limit).contains(value.count) else { throw MacError("Проверьте поле \(key).") }
        return value
    }

    private static func integer(_ object: [String: Any], _ key: String, _ limit: ClosedRange<Int>) throws -> Int {
        guard let value = object[key] as? Int, limit.contains(value) else { throw MacError("Проверьте поле \(key).") }
        return value
    }
}
