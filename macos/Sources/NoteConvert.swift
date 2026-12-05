import AppKit
import UniformTypeIdentifiers

/// Converts sticky notes between the macOS format (rich text, `StickyRecord`) and the Windows format (`Notes/StickyNotes.cs`: blocks of
/// runs, lists, tables, code and images), so notes can be synchronized, imported and exported.
///
/// A note that came from Windows keeps its original JSON (`foreign`) together with the rich text it was converted to (`foreignContent`).
/// While the text is untouched on this Mac the original is handed back unchanged, so tables, positions and images are not lost by
/// merely syncing. Once the note is edited here, its text is converted again (tables and lists become plain text lines).
@MainActor
enum NoteConvert {
    /// Index = Mac tint (see `StickyCard.tints`); -1 is the theme color and has no Windows counterpart.
    static let colors = ["blue", "purple", "pink", "green", "yellow"]
    private static let baseSize: CGFloat = 13
    private static let lineSeparator = "\u{2028}"

    static func key(_ record: StickyRecord) -> String {
        record.syncId ?? record.id.uuidString.replacingOccurrences(of: "-", with: "").lowercased()
    }

    private static func nul(_ value: Any?) -> Any { value ?? NSNull() }
    private static func colorValue(_ tint: Int) -> Any { colors.indices.contains(tint) ? colors[tint] : NSNull() }

    // MARK: macOS -> Windows

    static func export(_ record: StickyRecord) -> [String: Any] {
        let id = key(record)
        var note: [String: Any]
        if let raw = record.foreign, let data = raw.data(using: .utf8),
           let parsed = (try? JSONSerialization.jsonObject(with: data)) as? [String: Any] {
            note = parsed
            if record.content != record.foreignContent { note["Content"] = blocks(from: record.content) }
            if colors.indices.contains(record.tint) { note["Color"] = colors[record.tint] }
        } else {
            note = [
                "Left": NSNull(), "Top": NSNull(), "Ruled": true, "FontSize": NSNull(),
                "Content": blocks(from: record.content), "Color": colorValue(record.tint),
                "Width": nul(record.frame.map { Double($0.width) }),
                "Height": nul(record.frame.map { Double($0.height) }),
                "Pinned": record.pinned, "Created": nul(record.created.map { NSNumber(value: $0) })
            ]
        }
        note["Id"] = id
        return note
    }

    private static func inline(_ kind: String, text: String? = nil, bold: Bool = false, italic: Bool = false, underline: Bool = false,
                               strike: Bool = false, mono: Bool = false, size: Double? = nil, png: Data? = nil, width: Double? = nil) -> [String: Any] {
        [
            "Kind": kind, "Text": nul(text), "Bold": bold, "Italic": italic, "Underline": underline, "Strike": strike,
            "Checked": false, "Png": nul(png.map { $0.base64EncodedString() }), "Mono": mono,
            "Size": nul(size), "Width": nul(width)
        ]
    }

    private static func block(_ kind: String, _ inlines: [[String: Any]]) -> [String: Any] {
        ["Kind": kind, "Inlines": inlines, "Items": NSNull(), "Numbered": false, "Columns": 0]
    }

    static func blocks(from content: Data?) -> [[String: Any]] {
        guard let content, let text = NSAttributedString(rtfd: content, documentAttributes: nil) else { return [] }
        let whole = text.string as NSString
        var result: [[String: Any]] = []
        var previousWasCode = false
        whole.enumerateSubstrings(in: NSRange(location: 0, length: whole.length), options: [.byParagraphs, .substringNotRequired]) { _, range, _, _ in
            var inlines: [[String: Any]] = []
            var allMono = range.length > 0
            text.enumerateAttributes(in: range, options: []) { attributes, run, _ in
                if let attachment = attributes[.attachment] as? NSTextAttachment {
                    allMono = false
                    if let png = pngData(attachment) {
                        let width = attachment.bounds.width > 0 ? Double(attachment.bounds.width) : nil
                        inlines.append(inline("image", png: png, width: width))
                    }
                    return
                }
                let font = attributes[.font] as? NSFont
                let traits = font.map { NSFontManager.shared.traits(of: $0) } ?? []
                let mono = font?.isFixedPitch ?? false
                if !mono { allMono = false }
                let size = font.map { Double($0.pointSize) }.flatMap { abs($0 - Double(baseSize)) > 0.5 ? $0 : nil }
                let underline = ((attributes[.underlineStyle] as? Int) ?? 0) != 0
                let strike = ((attributes[.strikethroughStyle] as? Int) ?? 0) != 0
                let pieces = whole.substring(with: run).components(separatedBy: lineSeparator)
                for (index, piece) in pieces.enumerated() {
                    if index > 0 { inlines.append(inline("line")) }
                    let clean = piece.replacingOccurrences(of: "\u{FFFC}", with: "")
                    if !clean.isEmpty {
                        inlines.append(inline("run", text: clean, bold: traits.contains(.boldFontMask), italic: traits.contains(.italicFontMask),
                                              underline: underline, strike: strike, mono: mono && !allMono, size: size))
                    }
                }
            }
            if allMono {
                // Monospace paragraphs form one code block, like Windows MergeCode.
                let plain = inlines.map { item -> [String: Any] in var copy = item; copy["Mono"] = false; return copy }
                if previousWasCode, var last = result.popLast() {
                    last["Inlines"] = ((last["Inlines"] as? [[String: Any]]) ?? []) + [inline("line")] + plain
                    result.append(last)
                } else {
                    result.append(block("code", plain))
                }
                previousWasCode = true
            } else {
                result.append(block("text", inlines))
                previousWasCode = false
            }
        }
        return result
    }

    private static func pngData(_ attachment: NSTextAttachment) -> Data? {
        var image = attachment.image
        if image == nil, let data = attachment.fileWrapper?.regularFileContents { image = NSImage(data: data) }
        guard let image, let tiff = image.tiffRepresentation, let rep = NSBitmapImageRep(data: tiff),
              rep.pixelsWide > 0, rep.pixelsHigh > 0, rep.pixelsWide <= 4096, rep.pixelsHigh <= 4096,
              let png = rep.representation(using: .png, properties: [:]), png.count <= 8_000_000 else { return nil }
        return png
    }

    // MARK: Windows -> macOS

    /// The record for a Windows note; `existing` keeps its window frame and identity.
    static func apply(_ note: [String: Any], to existing: StickyRecord?) -> StickyRecord? {
        guard let id = note["Id"] as? String, !id.isEmpty else { return nil }
        var record = existing ?? StickyRecord()
        record.content = rtfd(from: note["Content"] as? [[String: Any]] ?? [])
        record.syncId = id
        record.foreignContent = record.content
        if let data = try? JSONSerialization.data(withJSONObject: note, options: [.sortedKeys]) { record.foreign = String(data: data, encoding: .utf8) }
        if let color = note["Color"] as? String, let index = colors.firstIndex(of: color) {
            record.tint = index
        } else if existing == nil {
            record.tint = -1
        }
        if let created = (note["Created"] as? NSNumber)?.int64Value { record.created = created }
        if existing == nil {
            record.pinned = note["Pinned"] as? Bool ?? false
            if record.created == nil { record.created = Int64((Date().timeIntervalSince1970 * 1_000).rounded()) }
        }
        return record
    }

    static func rtfd(from blocks: [[String: Any]]) -> Data? {
        let result = NSMutableAttributedString()
        let paragraphs = paragraphs(of: blocks)
        for (index, paragraph) in paragraphs.enumerated() {
            if index > 0 { result.append(NSAttributedString(string: "\n", attributes: [.font: NSFont.systemFont(ofSize: baseSize)])) }
            result.append(paragraph)
        }
        guard result.length > 0 else { return nil }
        return result.rtfd(from: NSRange(location: 0, length: result.length), documentAttributes: [.documentType: NSAttributedString.DocumentType.rtfd])
    }

    private static func paragraphs(of blocks: [[String: Any]]) -> [NSAttributedString] {
        var lines: [NSAttributedString] = []
        for block in blocks {
            switch block["Kind"] as? String {
            case "list":
                let numbered = block["Numbered"] as? Bool ?? false
                for (index, item) in (block["Items"] as? [[[String: Any]]] ?? []).enumerated() {
                    for (row, line) in paragraphs(of: item).enumerated() {
                        let marker = row == 0 ? (numbered ? "\(index + 1). " : "\u{2022} ") : "    "
                        let prefixed = NSMutableAttributedString(string: marker, attributes: [.font: NSFont.systemFont(ofSize: baseSize)])
                        prefixed.append(line)
                        lines.append(prefixed)
                    }
                }
            case "table":
                let columns = max(block["Columns"] as? Int ?? 0, 1)
                let cells = (block["Items"] as? [[[String: Any]]] ?? []).map { cell in
                    paragraphs(of: cell).map(\.string).joined(separator: " ")
                }
                var start = 0
                while start < cells.count {
                    let row = cells[start..<min(start + columns, cells.count)].joined(separator: " | ")
                    lines.append(NSAttributedString(string: row, attributes: [.font: NSFont.systemFont(ofSize: baseSize)]))
                    start += columns
                }
            default:
                lines.append(paragraph(block["Inlines"] as? [[String: Any]] ?? [], code: block["Kind"] as? String == "code"))
            }
        }
        return lines
    }

    private static func paragraph(_ inlines: [[String: Any]], code: Bool) -> NSAttributedString {
        let result = NSMutableAttributedString()
        for item in inlines {
            let size = min(max(CGFloat((item["Size"] as? NSNumber)?.doubleValue ?? Double(baseSize)), 6), 72)
            switch item["Kind"] as? String {
            case "line":
                result.append(NSAttributedString(string: lineSeparator, attributes: [.font: NSFont.systemFont(ofSize: baseSize)]))
            case "check":
                let mark = item["Checked"] as? Bool == true ? "\u{2611} " : "\u{2610} "
                result.append(NSAttributedString(string: mark, attributes: [.font: NSFont.systemFont(ofSize: baseSize)]))
            case "image":
                if let text = item["Png"] as? String, let png = Data(base64Encoded: text) {
                    let attachment = NSTextAttachment(data: png, ofType: UTType.png.identifier)
                    if let image = NSImage(data: png), image.size.width > 0 {
                        let wanted = CGFloat((item["Width"] as? NSNumber)?.doubleValue ?? Double(image.size.width))
                        let width = min(max(wanted, 8), 600)
                        attachment.bounds = CGRect(x: 0, y: 0, width: width, height: width * image.size.height / image.size.width)
                    }
                    result.append(NSAttributedString(attachment: attachment))
                }
            default:
                var font: NSFont = code || item["Mono"] as? Bool == true ? .monospacedSystemFont(ofSize: size, weight: .regular) : .systemFont(ofSize: size)
                if item["Bold"] as? Bool == true { font = NSFontManager.shared.convert(font, toHaveTrait: .boldFontMask) }
                if item["Italic"] as? Bool == true { font = NSFontManager.shared.convert(font, toHaveTrait: .italicFontMask) }
                var attributes: [NSAttributedString.Key: Any] = [.font: font]
                if item["Underline"] as? Bool == true { attributes[.underlineStyle] = NSUnderlineStyle.single.rawValue }
                if item["Strike"] as? Bool == true { attributes[.strikethroughStyle] = NSUnderlineStyle.single.rawValue }
                result.append(NSAttributedString(string: item["Text"] as? String ?? "", attributes: attributes))
            }
        }
        if result.length == 0 { result.append(NSAttributedString(string: "", attributes: [.font: NSFont.systemFont(ofSize: baseSize)])) }
        return result
    }

    // MARK: Self check (run by the smoke test)

    static func verify() throws {
        func fail(_ message: String) -> MacError { MacError("Note conversion: " + message) }
        let windows: [String: Any] = [
            "Id": "a1b2c3", "Left": 10.0, "Top": 20.0, "Color": "pink", "Width": 300.0, "Height": 200.0, "Pinned": false, "Ruled": true,
            "FontSize": NSNull(), "Created": NSNumber(value: 1_790_000_000_000 as Int64),
            "Content": [
                ["Kind": "text", "Inlines": [inline("run", text: "Привет, ", bold: true), inline("run", text: "мир", italic: true)],
                 "Items": NSNull(), "Numbered": false, "Columns": 0],
                ["Kind": "list", "Inlines": NSNull(), "Items": [[block("text", [inline("run", text: "первый")])], [block("text", [inline("run", text: "второй")])]],
                 "Numbered": true, "Columns": 0],
                ["Kind": "table", "Inlines": NSNull(), "Items": [[block("text", [inline("run", text: "A")])], [block("text", [inline("run", text: "B")])]],
                 "Numbered": false, "Columns": 2]
            ] as [[String: Any]]
        ]
        guard let record = apply(windows, to: nil), let content = record.content else { throw fail("import failed") }
        guard let text = NSAttributedString(rtfd: content, documentAttributes: nil)?.string,
              text.contains("Привет, мир"), text.contains("1. первый"), text.contains("2. второй"), text.contains("A | B") else { throw fail("text lost") }
        guard record.tint == 2 else { throw fail("color not mapped") }
        let same = export(record)
        guard same["Id"] as? String == "a1b2c3", same["Left"] as? Double == 10.0, (same["Content"] as? [[String: Any]])?.count == 3 else {
            throw fail("untouched note was not returned unchanged")
        }
        var edited = record
        let body = NSMutableAttributedString(string: "Новый текст", attributes: [.font: NSFontManager.shared.convert(.systemFont(ofSize: 13), toHaveTrait: .boldFontMask)])
        edited.content = body.rtfd(from: NSRange(location: 0, length: body.length), documentAttributes: [.documentType: NSAttributedString.DocumentType.rtfd])
        let changed = export(edited)
        let blocks = changed["Content"] as? [[String: Any]] ?? []
        let first = (blocks.first?["Inlines"] as? [[String: Any]])?.first
        guard changed["Left"] as? Double == 10.0, blocks.count == 1, first?["Text"] as? String == "Новый текст", first?["Bold"] as? Bool == true else {
            throw fail("edited note was not converted")
        }
        var native = StickyRecord()
        native.content = content
        native.tint = -1
        let created = export(native)
        guard (created["Id"] as? String)?.count == 32, created["Color"] is NSNull, JSONSerialization.isValidJSONObject(created) else { throw fail("native note export") }
    }
}
