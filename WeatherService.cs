using System.Globalization;
using System.Net.Http;
using System.Text.Json;

namespace DeskWidget;

public record ForecastDay(string Day, string Icon, string Range);

public record WeatherData(
    double Temp, double Feels, int Humidity, double Wind, int Code, bool IsDay,
    double High, double Low, int? RainChance, List<ForecastDay> Days);

public record GeoResult(string Name, double Latitude, double Longitude, string Display);

/// <summary>天氣資料來自 Open-Meteo（免金鑰）。只會送出城市名稱或經緯度。</summary>
public static class WeatherService
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(12) };
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static async Task<WeatherData> GetAsync(double lat, double lon)
    {
        var url = "https://api.open-meteo.com/v1/forecast" +
                  $"?latitude={lat.ToString(Inv)}&longitude={lon.ToString(Inv)}" +
                  "&current=temperature_2m,relative_humidity_2m,apparent_temperature,weather_code,wind_speed_10m,is_day" +
                  "&daily=temperature_2m_max,temperature_2m_min,precipitation_probability_max,weather_code" +
                  "&timezone=auto&forecast_days=4";

        using var doc = JsonDocument.Parse(await Http.GetStringAsync(url));
        var cur = doc.RootElement.GetProperty("current");
        var daily = doc.RootElement.GetProperty("daily");
        var times = daily.GetProperty("time");
        var max = daily.GetProperty("temperature_2m_max");
        var min = daily.GetProperty("temperature_2m_min");
        var rain = daily.GetProperty("precipitation_probability_max");
        var codes = daily.GetProperty("weather_code");

        var days = new List<ForecastDay>();
        for (int i = 1; i < times.GetArrayLength(); i++)
        {
            var date = DateTime.Parse(times[i].GetString()!, Inv);
            days.Add(new ForecastDay(
                WeekdayName(date.DayOfWeek),
                Describe(Num(codes[i]) is { } c ? (int)c : -1, true).Icon,
                $"{Fmt(Num(max[i]))}° / {Fmt(Num(min[i]))}°"));
        }

        return new WeatherData(
            Num(cur.GetProperty("temperature_2m")) ?? double.NaN,
            Num(cur.GetProperty("apparent_temperature")) ?? double.NaN,
            (int)(Num(cur.GetProperty("relative_humidity_2m")) ?? 0),
            Num(cur.GetProperty("wind_speed_10m")) ?? 0,
            (int)(Num(cur.GetProperty("weather_code")) ?? -1),
            (Num(cur.GetProperty("is_day")) ?? 1) > 0,
            Num(max[0]) ?? double.NaN,
            Num(min[0]) ?? double.NaN,
            Num(rain[0]) is { } r ? (int)r : null,
            days);
    }

    /// <summary>
    /// 搜尋城市。中文地名在這個服務的收錄不完整，所以同時試「加上市」與「台／臺」的寫法，
    /// 合併後依人口排序，交給使用者挑選。
    /// </summary>
    public static async Task<List<GeoResult>> FindCitiesAsync(string name)
    {
        name = name.Trim();
        var queries = new List<string> { name };
        if (name.Length > 0 && name.Length <= 4 && !"市縣鄉鎮區".Contains(name[^1])) queries.Add(name + "市");
        foreach (var q in queries.ToArray())
        {
            if (q.Contains('台')) queries.Add(q.Replace('台', '臺'));
            else if (q.Contains('臺')) queries.Add(q.Replace('臺', '台'));
        }

        var found = new List<(GeoResult Geo, double Pop)>();
        foreach (var q in queries)
        {
            var url = "https://geocoding-api.open-meteo.com/v1/search?count=5&language=zh&format=json&name=" +
                      Uri.EscapeDataString(q);
            using var doc = JsonDocument.Parse(await Http.GetStringAsync(url));
            if (!doc.RootElement.TryGetProperty("results", out var results)) continue;
            foreach (var r in results.EnumerateArray())
            {
                double lat = r.GetProperty("latitude").GetDouble(), lon = r.GetProperty("longitude").GetDouble();
                if (found.Any(f => Math.Abs(f.Geo.Latitude - lat) < 0.01 && Math.Abs(f.Geo.Longitude - lon) < 0.01)) continue;
                string n = r.GetProperty("name").GetString() ?? q;
                string admin = r.TryGetProperty("admin1", out var a) ? a.GetString() ?? "" : "";
                string cc = r.TryGetProperty("country_code", out var c) ? c.GetString() ?? "" : "";
                double pop = r.TryGetProperty("population", out var p) && p.ValueKind == JsonValueKind.Number ? p.GetDouble() : 0;
                var where = string.Join("，", new[] { admin == n ? "" : admin, cc }.Where(x => x.Length > 0));
                found.Add((new GeoResult(n, lat, lon, where.Length > 0 ? $"{n}（{where}）" : n), pop));
            }
        }

        return found.OrderByDescending(f => f.Pop).Take(5).Select(f => f.Geo).ToList();
    }

    private static double? Num(JsonElement e) => e.ValueKind == JsonValueKind.Number ? e.GetDouble() : null;

    public static string Fmt(double? v) => v is { } d && !double.IsNaN(d) ? Math.Round(d).ToString("0", Inv) : "—";

    public static string WeekdayName(DayOfWeek d) => "週" + "日一二三四五六"[(int)d];

    /// <summary>WMO 天氣代碼對應的中文描述與圖示。</summary>
    public static (string Text, string Icon) Describe(int code, bool isDay) => code switch
    {
        0 => ("晴朗", isDay ? "☀" : "☾"),
        1 => ("大致晴朗", isDay ? "☀" : "☾"),
        2 => ("多雲時晴", "⛅"),
        3 => ("陰天", "☁"),
        45 or 48 => ("有霧", "≋"),
        51 or 53 or 55 => ("毛毛雨", "☂"),
        56 or 57 => ("凍雨", "☂"),
        61 => ("小雨", "☂"),
        63 => ("中雨", "☂"),
        65 => ("大雨", "☔"),
        66 or 67 => ("凍雨", "☔"),
        71 or 73 or 75 or 77 => ("下雪", "❄"),
        80 or 81 => ("陣雨", "☂"),
        82 => ("強烈陣雨", "☔"),
        85 or 86 => ("陣雪", "❄"),
        95 => ("雷雨", "⚡"),
        96 or 99 => ("雷雨夾冰雹", "⚡"),
        _ => ("天氣不明", "·"),
    };
}
