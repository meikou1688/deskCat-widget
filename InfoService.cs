using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Xml.Linq;

namespace DeskWidget;

public record ClockItem(string City, string Time, string Day);
public record MarketItem(string Name, string Value, string Change, int Direction);
public record NewsItem(string Title, string Url);
public record WorldCity(string Name, string ZoneId);
public record NewsPreset(string Name, string Url);

/// <summary>「資訊」區塊的資料：世界時鐘、匯率、台股收盤、新聞標題。都是免金鑰的公開來源，只在這台電腦上讀取。</summary>
public static class InfoService
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static readonly HttpClient Http = Make();

    private static HttpClient Make()
    {
        var h = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("DeskWidget");
        return h;
    }

    // ───────── 世界時鐘（Windows 內建的時區資料，不用連網） ─────────

    public static readonly WorldCity[] Cities =
    {
        new("台北", "Taipei Standard Time"), new("東京", "Tokyo Standard Time"), new("首爾", "Korea Standard Time"),
        new("上海", "China Standard Time"), new("香港", "China Standard Time"), new("新加坡", "Singapore Standard Time"),
        new("曼谷", "SE Asia Standard Time"), new("雪梨", "AUS Eastern Standard Time"), new("杜拜", "Arabian Standard Time"),
        new("倫敦", "GMT Standard Time"), new("巴黎", "Romance Standard Time"), new("柏林", "W. Europe Standard Time"),
        new("紐約", "Eastern Standard Time"), new("芝加哥", "Central Standard Time"), new("洛杉磯", "Pacific Standard Time"),
        new("溫哥華", "Pacific Standard Time"), new("多倫多", "Eastern Standard Time"),
    };

    public static List<ClockItem> Clocks(IEnumerable<string> names, DateTime localNow)
    {
        var list = new List<ClockItem>();
        foreach (string name in names)
        {
            var city = Array.Find(Cities, c => c.Name == name);
            if (city == null) continue;
            try
            {
                var there = TimeZoneInfo.ConvertTime(localNow, TimeZoneInfo.Local, TimeZoneInfo.FindSystemTimeZoneById(city.ZoneId));
                int d = (there.Date - localNow.Date).Days;
                list.Add(new ClockItem(city.Name, there.ToString("HH:mm", Inv), d > 0 ? "明天" : d < 0 ? "昨天" : ""));
            }
            catch { }
        }
        return list;
    }

    public static List<string> Codes(string text, int max) =>
        (text ?? "").Split(new[] { ',', '，', ' ', '、', ';' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(s => s.Trim().ToUpperInvariant()).Where(s => s.Length is > 0 and <= 8 && s.All(char.IsLetterOrDigit))
            .Distinct().Take(max).ToList();

    // ───────── 匯率：Frankfurter（各國央行公布的參考匯率，每個營業日更新） ─────────

    private static readonly Dictionary<string, string> CurrencyNames = new()
    {
        ["USD"] = "美元", ["JPY"] = "日圓", ["EUR"] = "歐元", ["CNY"] = "人民幣", ["HKD"] = "港幣", ["KRW"] = "韓元",
        ["GBP"] = "英鎊", ["AUD"] = "澳幣", ["CAD"] = "加幣", ["SGD"] = "新加坡幣", ["CHF"] = "瑞士法郎", ["THB"] = "泰銖",
        ["NZD"] = "紐幣", ["MYR"] = "馬幣", ["VND"] = "越南盾", ["PHP"] = "披索", ["IDR"] = "印尼盾",
    };

    /// <summary>每一種外幣換新台幣的參考匯率。回傳項目與資料日期。</summary>
    public static async Task<(List<MarketItem> Items, string Date)> RatesAsync(List<string> codes)
    {
        var items = new List<MarketItem>();
        codes = codes.Where(c => c != "TWD" && c.Length == 3).ToList();
        if (codes.Count == 0) return (items, "");
        using var doc = JsonDocument.Parse(await Http.GetStringAsync(
            $"https://api.frankfurter.dev/v2/rates?base=TWD&quotes={string.Join(",", codes)}"));
        string date = "";
        var got = new Dictionary<string, double>();
        foreach (var r in doc.RootElement.EnumerateArray())
        {
            double rate = r.GetProperty("rate").GetDouble();
            if (rate > 0) got[r.GetProperty("quote").GetString() ?? ""] = 1 / rate;
            date = r.GetProperty("date").GetString() ?? date;
        }
        foreach (string c in codes)
            if (got.TryGetValue(c, out double twd))
                items.Add(new MarketItem($"{(CurrencyNames.TryGetValue(c, out var n) ? n : c)} {c}",
                    twd.ToString(twd >= 10 ? "0.00" : twd >= 1 ? "0.000" : "0.0000", Inv), "", 0));
        return (items, date);
    }

    // ───────── 台股：臺灣證券交易所 OpenAPI（每日收盤資料，不是即時報價） ─────────

    private static string RocDate(string s) =>
        s.Length == 7 && int.TryParse(s[..3], out int y) ? $"{y + 1911}/{s[3..5]}/{s[5..]}" : s;

    public static async Task<(List<MarketItem> Items, string Date)> StocksAsync(List<string> codes)
    {
        var items = new List<MarketItem>();
        string date = "";
        try
        {
            using var idx = JsonDocument.Parse(await Http.GetStringAsync("https://openapi.twse.com.tw/v1/exchangeReport/MI_INDEX"));
            foreach (var r in idx.RootElement.EnumerateArray())
            {
                if (r.GetProperty("指數").GetString() != "發行量加權股價指數") continue;
                string sign = r.GetProperty("漲跌").GetString() ?? "";
                string pts = r.GetProperty("漲跌點數").GetString() ?? "";
                string pct = r.GetProperty("漲跌百分比").GetString() ?? "";
                int dir = sign == "+" ? 1 : sign == "-" ? -1 : 0;
                items.Add(new MarketItem("加權指數", r.GetProperty("收盤指數").GetString() ?? "", $"{sign}{pts}（{pct.TrimStart('-', '+')}%）", dir));
                date = RocDate(r.GetProperty("日期").GetString() ?? "");
                break;
            }
        }
        catch { }
        if (codes.Count == 0) return (items, date);
        using var doc = JsonDocument.Parse(await Http.GetStringAsync("https://openapi.twse.com.tw/v1/exchangeReport/STOCK_DAY_ALL"));
        var rows = new Dictionary<string, JsonElement>();
        foreach (var r in doc.RootElement.EnumerateArray()) rows[r.GetProperty("Code").GetString() ?? ""] = r;
        foreach (string c in codes)
        {
            if (!rows.TryGetValue(c, out var r)) { items.Add(new MarketItem(c, "查不到", "", 0)); continue; }
            string close = r.GetProperty("ClosingPrice").GetString() ?? "";
            double.TryParse(r.GetProperty("Change").GetString(), NumberStyles.Float, Inv, out double ch);
            double.TryParse(close, NumberStyles.Float, Inv, out double cl);
            double prev = cl - ch;
            string pct = prev > 0 ? $"（{Math.Abs(ch / prev * 100):0.00}%）" : "";
            items.Add(new MarketItem($"{r.GetProperty("Name").GetString()} {c}", close.Length > 0 ? close : "—",
                ch == 0 ? "0.00" : $"{(ch > 0 ? "+" : "-")}{Math.Abs(ch):0.00}{pct}", Math.Sign(ch)));
            if (date.Length == 0) date = RocDate(r.GetProperty("Date").GetString() ?? "");
        }
        return (items, date);
    }

    // ───────── 新聞：讀 RSS／Atom，只顯示標題，點了用瀏覽器開原始網站 ─────────

    public static readonly NewsPreset[] NewsPresets =
    {
        new("中央社 國際", "https://feeds.feedburner.com/rsscna/intworld"),
        new("中央社 財經", "https://feeds.feedburner.com/rsscna/finance"),
        new("中央社 科技", "https://feeds.feedburner.com/rsscna/technology"),
        new("公視新聞", "https://news.pts.org.tw/xml/newsfeed.xml"),
        new("中央廣播電臺", "https://www.rti.org.tw/rss"),
    };

    public static bool IsWebUrl(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttps || u.Scheme == Uri.UriSchemeHttp);

    public static async Task<List<NewsItem>> NewsAsync(string feedUrl, int count)
    {
        var list = new List<NewsItem>();
        if (!IsWebUrl(feedUrl)) return list;
        var doc = XDocument.Parse(await Http.GetStringAsync(feedUrl));
        foreach (var e in doc.Descendants().Where(x => x.Name.LocalName is "item" or "entry"))
        {
            string title = e.Elements().FirstOrDefault(x => x.Name.LocalName == "title")?.Value ?? "";
            var link = e.Elements().FirstOrDefault(x => x.Name.LocalName == "link");
            string url = (link?.Attribute("href")?.Value ?? link?.Value ?? "").Trim();
            title = WebUtility.HtmlDecode(title).Replace('\n', ' ').Replace('　', ' ').Trim();
            if (title.Length == 0 || !IsWebUrl(url)) continue;
            list.Add(new NewsItem(title, url));
            if (list.Count >= count) break;
        }
        return list;
    }
}
