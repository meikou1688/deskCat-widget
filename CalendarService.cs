using System.Net.Http;
using Ical.Net;
using Ical.Net.CalendarComponents;

namespace DeskWidget;

public record AgendaItem(DateTime Start, DateTime End, bool AllDay, string Title, string Location)
{
    public string Key => $"{Title}|{Start:O}";

    public string DayText
    {
        get
        {
            if (Start.Date == DateTime.Today) return "今天";
            if (Start.Date == DateTime.Today.AddDays(1)) return "明天";
            return $"{Start:M/d} {WeekdayName(Start.DayOfWeek)}";
        }
    }

    public string TimeText => AllDay ? "整天" : $"{Start:HH:mm} – {End:HH:mm}";

    public bool HasLocation => !string.IsNullOrWhiteSpace(Location);

    private static string WeekdayName(DayOfWeek d) => "週" + "日一二三四五六"[(int)d];
}

/// <summary>
/// 讀取日曆的 iCal 訂閱網址（例如 Google 日曆的「私人網址（iCal 格式）」）。
/// 只讀不寫；網址等同密碼，絕對不要寫進記錄或錯誤訊息。
/// </summary>
public static class CalendarService
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };

    /// <summary>整理使用者貼上的網址；不合格時回傳 null。</summary>
    public static string? NormalizeUrl(string? input)
    {
        var s = (input ?? "").Trim();
        if (s.StartsWith("webcal://", StringComparison.OrdinalIgnoreCase)) s = "https://" + s[9..];
        if (!Uri.TryCreate(s, UriKind.Absolute, out var uri)) return null;
        if (uri.Scheme != Uri.UriSchemeHttps) return null;
        return uri.AbsoluteUri;
    }

    public static async Task<List<AgendaItem>> FetchAsync(string url, DateTime from, DateTime to)
    {
        string ics;
        try
        {
            ics = await Http.GetStringAsync(url);
        }
        catch (HttpRequestException ex)
        {
            // 不把原始例外往外丟，避免訊息裡帶出網址
            throw new InvalidOperationException(ex.StatusCode is { } code
                ? $"日曆伺服器回應 {(int)code}"
                : "無法連線到日曆伺服器");
        }
        catch (TaskCanceledException)
        {
            throw new InvalidOperationException("連線逾時");
        }

        return Parse(ics, from, to);
    }

    public static List<AgendaItem> Parse(string ics, DateTime from, DateTime to)
    {
        var list = new List<AgendaItem>();
        var calendar = Calendar.Load(ics);
        if (calendar == null) return list;

        foreach (var occ in calendar.GetOccurrences(from, to))
        {
            if (occ.Source is not CalendarEvent ev) continue;
            if (string.Equals(ev.Status, "CANCELLED", StringComparison.OrdinalIgnoreCase)) continue;

            var p = occ.Period;
            if (p?.StartTime == null) continue;

            bool allDay = ev.IsAllDay;
            DateTime start, end;
            if (allDay)
            {
                start = DateTime.SpecifyKind(p.StartTime.Value.Date, DateTimeKind.Local);
                end = p.EndTime != null
                    ? DateTime.SpecifyKind(p.EndTime.Value.Date, DateTimeKind.Local)
                    : start.AddDays(1);
            }
            else
            {
                start = p.StartTime.AsSystemLocal;
                end = p.EndTime != null ? p.EndTime.AsSystemLocal : start;
            }

            if (end <= from || start >= to) continue;

            list.Add(new AgendaItem(start, end, allDay,
                string.IsNullOrWhiteSpace(ev.Summary) ? "（無標題）" : ev.Summary.Trim(),
                ev.Location?.Trim() ?? ""));
        }

        list.Sort((a, b) =>
        {
            int c = a.Start.CompareTo(b.Start);
            return c != 0 ? c : string.CompareOrdinal(a.Title, b.Title);
        });
        return list;
    }
}
