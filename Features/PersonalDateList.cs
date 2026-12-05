using System.Globalization;
using System.Text.RegularExpressions;

namespace Sputnik;

/// <summary>Reads a pasted or loaded list of birthdays: one person per line, e.g. "Анна; 25.12.1990" or "Иван 3 марта".</summary>
internal static class PersonalDateList
{
    internal sealed record Entry(string Name, int Month, int Day, int? Year);
    internal sealed record Problem(int Line, string Text, string Reason);

    private static readonly Regex Numeric = new(@"(?<!\d)(\d{1,2})[./\-](\d{1,2})(?:[./\-](\d{4}|\d{2}))?(?!\d)", RegexOptions.Compiled);
    private static readonly Regex Iso = new(@"(?<!\d)(\d{4})[./\-](\d{1,2})[./\-](\d{1,2})(?!\d)", RegexOptions.Compiled);
    private static readonly Regex Worded = new(@"(?<!\d)(\d{1,2})\s+([А-Яа-яЁё]{3,10})\.?(?:\s+(\d{4})(?:\s*г(?:ода|\.)?)?)?", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    internal static (List<Entry> Entries, List<Problem> Problems) Parse(string text, int currentYear)
    {
        var entries = new List<Entry>();
        var problems = new List<Problem>();
        string[] lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        for (int index = 0; index < lines.Length; index++)
        {
            string line = lines[index].Trim().TrimStart('﻿');
            if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal) || line.StartsWith("//", StringComparison.Ordinal)) continue;
            if (TryParseLine(line, currentYear, out var entry, out string reason)) entries.Add(entry!);
            else problems.Add(new Problem(index + 1, line, reason));
        }
        return (entries, problems);
    }

    private static bool TryParseLine(string line, int currentYear, out Entry? entry, out string reason)
    {
        entry = null;
        int day, month;
        int? year = null;
        Match found;
        if ((found = Iso.Match(line)).Success)
        {
            year = int.Parse(found.Groups[1].Value, CultureInfo.InvariantCulture);
            month = int.Parse(found.Groups[2].Value, CultureInfo.InvariantCulture);
            day = int.Parse(found.Groups[3].Value, CultureInfo.InvariantCulture);
        }
        else if ((found = Numeric.Match(line)).Success)
        {
            day = int.Parse(found.Groups[1].Value, CultureInfo.InvariantCulture);
            month = int.Parse(found.Groups[2].Value, CultureInfo.InvariantCulture);
            if (found.Groups[3].Success)
            {
                int value = int.Parse(found.Groups[3].Value, CultureInfo.InvariantCulture);
                year = found.Groups[3].Value.Length == 2 ? (value <= currentYear % 100 ? 2000 + value : 1900 + value) : value;
            }
        }
        else if ((found = Worded.Match(line)).Success && MonthByName(found.Groups[2].Value) is { } named)
        {
            day = int.Parse(found.Groups[1].Value, CultureInfo.InvariantCulture);
            month = named;
            if (found.Groups[3].Success) year = int.Parse(found.Groups[3].Value, CultureInfo.InvariantCulture);
        }
        else { reason = "не найдена дата"; return false; }

        if (month is < 1 or > 12 || day < 1 || day > DateTime.DaysInMonth(2000, month)) { reason = "несуществующая дата"; return false; }
        if (year is { } y && (y < 1800 || y > currentYear)) { reason = "неверный год"; return false; }
        string name = (line.Remove(found.Index, found.Length)).Trim(' ', '\t', ';', ',', '-', '–', '—', ':', '|', '"', '(', ')');
        name = Regex.Replace(name, @"\s{2,}", " ");
        if (name.Length == 0) { reason = "нет имени"; return false; }
        if (name.Length > 120) { reason = "слишком длинное имя"; return false; }
        entry = new Entry(name, month, day, year);
        reason = "";
        return true;
    }

    private static int? MonthByName(string word)
    {
        string w = word.ToLowerInvariant().Replace('ё', 'е');
        string[] prefixes = ["янв", "фев", "мар", "апр", "мая", "май", "июн", "июл", "авг", "сен", "окт", "ноя", "дек"];
        int[] months = [1, 2, 3, 4, 5, 5, 6, 7, 8, 9, 10, 11, 12];
        for (int i = 0; i < prefixes.Length; i++)
            if (w.StartsWith(prefixes[i], StringComparison.Ordinal)) return months[i];
        return null;
    }
}
