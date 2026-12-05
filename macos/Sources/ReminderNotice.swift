import AppKit
import Foundation

/// Mirrors Features/ReminderScheduler.cs and Desktop/NotificationSettings.cs, so workspace.json and
/// notification-settings.json written here stay interchangeable with the Windows app.
enum ReminderRules {
    static let snoozeChoices: [(title: String, command: String)] = [
        ("На 5 минут", "snooze:5"), ("На 10 минут", "snooze:10"), ("На 30 минут", "snooze:30"),
        ("На 1 час", "snooze:60"), ("Завтра в это время", "snooze:1440")
    ]

    /// "snooze" = 10 minutes, "snooze:N" = N minutes (1...10080).
    static func snoozeMinutes(_ command: String) -> Int {
        guard command.hasPrefix("snooze:"), let minutes = Int(command.dropFirst(7)), (1...10080).contains(minutes) else { return 10 }
        return minutes
    }

    static func due(_ row: [String: Any]) -> Double {
        (row["due"] as? NSNumber)?.doubleValue ?? -1
    }

    /// The oldest reminder that is due, not done and not dismissed for this due time.
    static func pending(_ rows: [[String: Any]], now: Double, dismissed: [String: Double]) -> [String: Any]? {
        rows.filter { row in
            guard let id = row["id"] as? String, row["title"] is String, row["done"] as? Bool != true else { return false }
            let time = due(row)
            return time >= 0 && time <= now && dismissed[id] != time
        }.min { due($0) < due($1) }
    }

    static func isQuiet(_ prefs: [String: Any], now: Date = Date(), calendar: Calendar = .current) -> Bool {
        if prefs["manual"] as? Bool == true {
            guard let until = prefs["until"] as? NSNumber else { return true }
            if until.doubleValue > now.timeIntervalSince1970 * 1000 { return true }
        }
        guard prefs["schedule"] as? Bool == true else { return false }
        let start = (prefs["start"] as? Int) ?? 1320
        let end = (prefs["end"] as? Int) ?? 540
        guard (0...1439).contains(start), (0...1439).contains(end) else { return false }
        let days = (prefs["days"] as? [Int]) ?? Array(0...6)
        let parts = calendar.dateComponents([.hour, .minute, .weekday], from: now)
        let minute = (parts.hour ?? 0) * 60 + (parts.minute ?? 0)
        let today = (parts.weekday ?? 1) - 1   // Calendar: 1 = Sunday; Windows: 0 = Sunday
        let yesterday = (today + 6) % 7
        if start == end { return days.contains(today) }
        if start < end { return days.contains(today) && minute >= start && minute < end }
        return (minute >= start && days.contains(today)) || (minute < end && days.contains(yesterday))
    }

    static func soundOn(_ prefs: [String: Any]) -> Bool { prefs["sound"] as? Bool != false }

    /// Next due time (ms) of a repeating reminder after `now`; nil when it does not repeat.
    static func next(_ row: [String: Any], now: Double) -> Double? {
        let kind = row["repeat"] as? String
        let scheduled = (row["scheduled"] as? NSNumber)?.doubleValue ?? due(row)
        if kind == "daily" || kind == "weekly" {
            let step = kind == "daily" ? 1 : 7
            let calendar = Calendar.current
            let initial = Date(timeIntervalSince1970: scheduled / 1000)
            let today = Date(timeIntervalSince1970: now / 1000)
            let passed = calendar.dateComponents([.day], from: calendar.startOfDay(for: initial), to: calendar.startOfDay(for: today)).day ?? 0
            guard var next = calendar.date(byAdding: .day, value: max(1, passed / step) * step, to: initial) else { return nil }
            while next.timeIntervalSince1970 * 1000 <= now {
                guard let later = calendar.date(byAdding: .day, value: step, to: next) else { return nil }
                next = later
            }
            return (next.timeIntervalSince1970 * 1000).rounded()
        }
        let minutes = kind == "custom" ? ((row["repeatMinutes"] as? NSNumber)?.intValue ?? 0) : (Int(kind ?? "") ?? 0)
        guard minutes >= 1 else { return nil }
        let interval = Double(minutes) * 60_000
        return scheduled + interval * max(1, ((now - scheduled) / interval).rounded(.down) + 1)
    }

    /// "done" or "snooze:N", applied like ReminderScheduler.Update.
    static func apply(_ row: inout [String: Any], command: String, now: Double) {
        if command.hasPrefix("snooze") {
            if row["scheduled"] == nil { row["scheduled"] = row["due"] }
            row["due"] = (now + Double(snoozeMinutes(command)) * 60_000).rounded()
        } else if let following = next(row, now: now) {
            row["scheduled"] = nil
            row["due"] = following
        } else {
            row["done"] = true
        }
    }

    @MainActor
    static func playSound() {
        if let sound = NSSound(named: NSSound.Name("Glass")) { sound.play() } else { NSSound.beep() }
    }
}

/// The card shown beside the pet when a reminder is due: title, time, "Готово" and a snooze menu.
@MainActor
final class ReminderNoticePanel {
    let panel: SputnikPanel
    private let later: SputnikButton

    init(title: String, detail: String, palette: SputnikPalette,
         done: @escaping () -> Void, snooze: @escaping (SputnikButton) -> Void, dismiss: @escaping () -> Void) {
        let width: CGFloat = 328
        let titleFont = NSFont.systemFont(ofSize: 18, weight: .semibold)
        let measured = NSString(string: title).boundingRect(
            with: CGSize(width: width - 28, height: 120), options: [.usesLineFragmentOrigin, .truncatesLastVisibleLine],
            attributes: [.font: titleFont])
        let titleHeight = min(120, max(24, ceil(measured.height)))
        let titleY: CGFloat = 78
        let headerY = titleY + titleHeight + 8
        let height = headerY + 16 + 14
        panel = SputnikPanel(size: CGSize(width: width, height: height), acceptsKeyboard: false)
        let card = paletteCard(palette, radius: 14)

        let stripe = NSView(frame: CGRect(x: 0, y: height - 4, width: width, height: 4))
        stripe.wantsLayer = true
        stripe.layer?.backgroundColor = palette.accent.cgColor
        card.addSubview(stripe)

        let heading = NSTextField(labelWithString: "Напоминание")
        heading.font = .systemFont(ofSize: 12, weight: .semibold)
        heading.textColor = palette.ink.withAlphaComponent(0.7)
        heading.frame = CGRect(x: 14, y: headerY, width: width - 70, height: 16)
        card.addSubview(heading)

        let close = SputnikButton(symbol: "xmark", accessibility: "Закрыть уведомление", tint: palette.ink, action: dismiss)
        close.hoverColor = palette.accent.withAlphaComponent(0.16)
        close.frame = CGRect(x: width - 14 - 24, y: headerY - 4, width: 24, height: 24)
        card.addSubview(close)

        let text = NSTextField(wrappingLabelWithString: title)
        text.font = titleFont
        text.textColor = palette.ink
        text.maximumNumberOfLines = 5
        text.lineBreakMode = .byTruncatingTail
        text.frame = CGRect(x: 14, y: titleY, width: width - 28, height: titleHeight)
        card.addSubview(text)

        let time = NSTextField(labelWithString: detail)
        time.font = .systemFont(ofSize: 12)
        time.textColor = palette.ink.withAlphaComponent(0.7)
        time.lineBreakMode = .byTruncatingTail
        time.frame = CGRect(x: 14, y: 56, width: width - 28, height: 16)
        card.addSubview(time)

        let buttonWidth = (width - 28 - 8) / 2
        let finish = SputnikButton(title: "Готово", accessibility: "Готово", tint: palette.background, action: done)
        finish.idleColor = palette.accent
        finish.hoverColor = palette.accent.blended(withFraction: 0.20, of: palette.ink) ?? palette.accent
        finish.layer?.backgroundColor = palette.accent.cgColor
        finish.alignment = .center
        finish.frame = CGRect(x: 14, y: 14, width: buttonWidth, height: 30)
        card.addSubview(finish)

        let laterButton = SputnikButton(title: "Отложить  ▾", accessibility: "Отложить", tint: palette.ink, action: {})
        laterButton.idleColor = palette.ink.withAlphaComponent(0.10)
        laterButton.hoverColor = palette.ink.withAlphaComponent(0.18)
        laterButton.layer?.backgroundColor = laterButton.idleColor.cgColor
        laterButton.alignment = .center
        laterButton.frame = CGRect(x: 14 + buttonWidth + 8, y: 14, width: buttonWidth, height: 30)
        laterButton.invoke = { [unowned laterButton] in snooze(laterButton) }
        card.addSubview(laterButton)
        later = laterButton

        panel.contentView = card
    }
}

/// Mirrors FocusClock.Tick: when the running interval is over, moves to the next phase (focus.json stays Windows-compatible).
enum FocusRules {
    /// Advances `value` when its interval has ended and returns the message to show; nil while the timer is not due.
    static func tick(_ value: inout [String: Any], now: Double) -> String? {
        guard value["running"] as? Bool == true, let due = (value["due"] as? NSNumber)?.doubleValue, due <= now else { return nil }
        let phase = value["phase"] as? String ?? "work"
        let every = max(1, (value["every"] as? NSNumber)?.intValue ?? 4)
        var completed = (value["completed"] as? NSNumber)?.intValue ?? 0
        if phase == "work" { completed += 1 }
        value["completed"] = completed
        let next = phase == "work" ? (completed % every == 0 ? "long" : "short") : "work"
        let fallback = next == "work" ? 25 : next == "short" ? 5 : 15
        let minutes = (value[next] as? NSNumber)?.intValue ?? fallback
        value["phase"] = next
        value["remaining"] = minutes * 60_000
        let automatic = value["auto"] as? Bool == true
        value["running"] = automatic
        if automatic {
            value["due"] = Int64(now) + Int64(minutes) * 60_000
            value["cycle"] = UUID().uuidString.replacingOccurrences(of: "-", with: "").lowercased()
        }
        return phase == "work" ? "Рабочий интервал завершён. Время отдохнуть." : "Перерыв завершён. Можно возвращаться к работе."
    }
}
