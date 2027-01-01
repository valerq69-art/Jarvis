using System.Text.RegularExpressions;

namespace Jarvis.App.Services;

/// <summary>Простые команды, на которые не нужна нейросеть: время, дата, поиск, напоминания.</summary>
public static class QuickCommands
{
    public enum Kind { None, Time, Date, Search, Video, Timer, NewChat }

    public sealed record Command(Kind Kind, string Text = "", int Seconds = 0);

    private static readonly Regex Amount = new(
        @"(?:(\d+|одну|один|две|два|три|четыре|пять|десять|пол)\s*)?(секунд[а-я]*|сек|минут[а-я]*|мин|час[а-я]*)(?=\s|$)");

    private static string Normalize(string s) =>
        Regex.Replace(Regex.Replace(s.ToLowerInvariant().Replace('ё', 'е'), @"[!?,«»""]|\.(?=\s|$)", " "), @"\s+", " ").Trim();

    /// <summary>
    /// «Найди …» без уточнения. Проверяется только для фраз, которые не оказались командой программы,
    /// а вопросы про экран остаются нейросети. Пустая строка — не сказано, что искать.
    /// </summary>
    public static string? BareSearch(string raw)
    {
        var m = Regex.Match(Normalize(raw), @"^(?:найди|поищи)(?:\s+(.+))?$");
        return m.Success && !m.Groups[1].Value.Contains("экран") ? m.Groups[1].Value : null;
    }

    public static Command Parse(string raw)
    {
        var s = Normalize(raw);
        if (Regex.IsMatch(s, @"^(?:сколько|который) (?:сейчас )?(?:время|времени|час)(?: сейчас)?$")) return new(Kind.Time);
        if (Regex.IsMatch(s, @"^(?:(?:какое|какой) (?:сегодня |сейчас )?(?:число|день|дата|день недели)(?: сегодня)?|какая (?:сегодня )?дата)$"))
            return new(Kind.Date);
        if (s is "новый разговор" or "очисти чат" or "забудь разговор") return new(Kind.NewChat);
        var m = Regex.Match(s, @"^(?:загугли|погугли|найди в (?:интернете|гугле)|поищи в (?:интернете|гугле))\s+(.+)$");
        if (m.Success) return new(Kind.Search, m.Groups[1].Value);
        m = Regex.Match(s, @"^(?:найди на ютубе|найди в ютубе|включи на ютубе|включи песню|включи клип)\s+(.+)$");
        if (m.Success) return new(Kind.Video, m.Groups[1].Value);

        var reminder = s.StartsWith("напомни", StringComparison.Ordinal);
        var timer = Regex.IsMatch(s, @"^(?:поставь |заведи |включи |запусти )?таймер");
        if (!timer && !(reminder && s.Contains("через "))) return new(Kind.None);
        var from = reminder ? s.IndexOf("через ", StringComparison.Ordinal) : 0;
        int seconds = 0, start = -1, end = -1;
        foreach (Match a in Amount.Matches(s))
        {
            if (a.Index < from || (end >= 0 && !Regex.IsMatch(s[end..a.Index], @"^\s*(?:и\s*)?$"))) continue;
            if (start < 0) start = a.Index;
            var unit = a.Groups[2].Value.StartsWith("сек") ? 1 : a.Groups[2].Value.StartsWith("мин") ? 60 : 3600;
            var count = a.Groups[1].Value switch
            {
                "" or "одну" or "один" => 1, "две" or "два" => 2, "три" => 3, "четыре" => 4,
                "пять" => 5, "десять" => 10, "пол" => 0,
                var n => n.Length > 6 ? 100_000 : int.Parse(n),
            };
            seconds += count == 0 ? unit / 2 : count * unit;
            end = a.Index + a.Length;
        }
        if (seconds <= 0 || seconds > 86400) return new(Kind.None);
        var text = "";
        if (reminder)
        {
            text = Regex.Replace(s["напомни".Length..from] + " " + s[end..], @"\s+", " ").Trim();
            text = Regex.Replace(text, @"^(?:мне )?(?:о том что |что )?", "").Trim();
            if (text == "мне") text = "";
        }
        return new(Kind.Timer, text, seconds);
    }
}
