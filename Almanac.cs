using System.Globalization;
using System.Text;

namespace DeskWidget;

/// <summary>
/// 農曆日期與黃曆（宜、忌、沖煞、吉神凶煞）。
/// 農曆月日用 .NET 內建的 ChineseLunisolarCalendar 計算；黃曆內容來自 6tail 的 lunar-csharp（MIT 授權），
/// 它輸出簡體字，這裡用一張對照表換成臺灣慣用的寫法（對照表涵蓋它在 2000 到 2060 年間會輸出的所有詞）。
/// 各家黃曆的算法不同，內容可能和手邊的農民曆有出入，僅供參考。
/// </summary>
public static class Almanac
{
    private static readonly string[] MonthNames = { "正", "二", "三", "四", "五", "六", "七", "八", "九", "十", "十一", "十二" };
    private static readonly string[] DayTens = { "初", "十", "廿", "三" };
    private static readonly string[] Digits = { "十", "一", "二", "三", "四", "五", "六", "七", "八", "九" };
    private static readonly ChineseLunisolarCalendar Cal = new();

    /// <summary>例如「農曆十一月廿三」「農曆閏六月初六」。超出曆法範圍時回傳空字串。</summary>
    public static string LunarDate(DateTime date)
    {
        try
        {
            int year = Cal.GetYear(date), month = Cal.GetMonth(date), day = Cal.GetDayOfMonth(date);
            int leap = Cal.GetLeapMonth(year);          // 閏月在這一年裡排第幾個月；0 表示沒有閏月
            bool isLeap = leap > 0 && month == leap;
            if (leap > 0 && month >= leap) month--;
            string d = day == 10 ? "初十" : day == 20 ? "二十" : day == 30 ? "三十" : DayTens[day / 10] + Digits[day % 10];
            return $"農曆{(isLeap ? "閏" : "")}{MonthNames[month - 1]}月{d}";
        }
        catch { return ""; }
    }

    public record Day(string Title, string Luck, bool Good, string[] Lines);

    /// <summary>今天的黃曆說明。函式庫算不出來時回傳 null。</summary>
    public static Day? Today(DateTime date)
    {
        try
        {
            var l = Lunar.Lunar.FromDate(date);
            string god = T(l.DayTianShen), type = T(l.DayTianShenType);
            bool good = l.DayTianShenLuck == "吉";
            string luck = good
                ? $"今天是{type}日（{god}值日），傳統上算是吉日。"
                : $"今天是{type}日（{god}值日），傳統上比較不適合辦大事。";
            string chong = l.DayChongDesc;
            int close = chong.IndexOf(')');
            string animal = T(close >= 0 ? chong[(close + 1)..] : chong);
            var lines = new List<string>
            {
                "宜：" + Join(l.DayYi),
                "忌：" + Join(l.DayJi),
                $"沖煞：沖{animal}、煞{T(l.DaySha)}（屬{animal}的人今天宜低調）",
                $"干支：{l.YearInGanZhi}年 {l.MonthInGanZhi}月 {l.DayInGanZhi}日，建除十二神「{T(l.ZhiXing)}」",
                "吉神：" + Join(l.DayJiShen),
                "凶煞：" + Join(l.DayXiongSha),
            };
            return new Day($"{date:M月d日} {LunarDate(date)}", luck, good, lines.ToArray());
        }
        catch { return null; }
    }

    private static string Join(IEnumerable<string> items)
    {
        var sb = new StringBuilder();
        foreach (var s in items) { if (sb.Length > 0) sb.Append('、'); sb.Append(T(s)); }
        return sb.Length == 0 ? "無" : sb.ToString();
    }

    private static string T(string s) => Map.TryGetValue(s, out var t) ? t : s;

    private static readonly Dictionary<string, string> Map = new()
    {
        ["七鸟"] = "七鳥",
        ["三丧"] = "三喪",
        ["三阴"] = "三陰",
        ["上梁"] = "上樑",
        ["不将"] = "不將",
        ["东"] = "東",
        ["临日"] = "臨日",
        ["习艺"] = "習藝",
        ["五离"] = "五離",
        ["五虚"] = "五虛",
        ["会亲友"] = "會親友",
        ["修坟"] = "修墳",
        ["修门"] = "修門",
        ["修饰垣墙"] = "修飾垣牆",
        ["入学"] = "入學",
        ["入殓"] = "入殮",
        ["八专"] = "八專",
        ["八风"] = "八風",
        ["八龙"] = "八龍",
        ["六仪"] = "六儀",
        ["出货财"] = "出貨財",
        ["动土"] = "動土",
        ["勾陈"] = "勾陳",
        ["单阴"] = "單陰",
        ["厌对"] = "厭對",
        ["取渔"] = "取漁",
        ["合寿木"] = "合壽木",
        ["合帐"] = "合帳",
        ["启钻"] = "啟鑽",
        ["四击"] = "四擊",
        ["四废"] = "四廢",
        ["四离"] = "四離",
        ["四穷"] = "四窮",
        ["圣心"] = "聖心",
        ["坏垣"] = "壞垣",
        ["塑绘"] = "塑繪",
        ["复日"] = "復日",
        ["大会"] = "大會",
        ["大时"] = "大時",
        ["大败"] = "大敗",
        ["天仓"] = "天倉",
        ["天医"] = "天醫",
        ["天愿"] = "天願",
        ["天贼"] = "天賊",
        ["天马"] = "天馬",
        ["孤阳"] = "孤陽",
        ["安机械"] = "安機械",
        ["安门"] = "安門",
        ["宝光"] = "寶光",
        ["小会"] = "小會",
        ["小时"] = "小時",
        ["岁薄"] = "歲薄",
        ["平治道涂"] = "平治道塗",
        ["开"] = "開",
        ["开仓"] = "開倉",
        ["开光"] = "開光",
        ["开厕"] = "開廁",
        ["开市"] = "開市",
        ["开柱眼"] = "開柱眼",
        ["开池"] = "開池",
        ["开渠"] = "開渠",
        ["开生坟"] = "開生墳",
        ["归宁"] = "歸寧",
        ["归岫"] = "歸岫",
        ["归忌"] = "歸忌",
        ["执"] = "執",
        ["扫舍"] = "掃舍",
        ["招摇"] = "招搖",
        ["挂匾"] = "掛匾",
        ["教牛马"] = "教牛馬",
        ["斋醮"] = "齋醮",
        ["断蚁"] = "斷蟻",
        ["无"] = "無",
        ["时德"] = "時德",
        ["时阳"] = "時陽",
        ["时阴"] = "時陰",
        ["普护"] = "普護",
        ["月厌"] = "月厭",
        ["月虚"] = "月虛",
        ["架马"] = "架馬",
        ["栽种"] = "栽種",
        ["死气"] = "死氣",
        ["母仓"] = "母倉",
        ["求医"] = "求醫",
        ["游祸"] = "遊禍",
        ["满"] = "滿",
        ["灾煞"] = "災煞",
        ["牧养"] = "牧養",
        ["猪"] = "豬",
        ["理发"] = "理髮",
        ["生气"] = "生氣",
        ["畋猎"] = "畋獵",
        ["益后"] = "益後",
        ["盖屋"] = "蓋屋",
        ["竖柱"] = "豎柱",
        ["筑堤"] = "築堤",
        ["纯阳"] = "純陽",
        ["纯阴"] = "純陰",
        ["纳婿"] = "納婿",
        ["纳畜"] = "納畜",
        ["纳财"] = "納財",
        ["纳采"] = "納采",
        ["经络"] = "經絡",
        ["结网"] = "結網",
        ["绝阳"] = "絕陽",
        ["绝阴"] = "絕陰",
        ["续世"] = "續世",
        ["置产"] = "置產",
        ["行丧"] = "行喪",
        ["补垣"] = "補垣",
        ["触水龙"] = "觸水龍",
        ["订盟"] = "訂盟",
        ["词讼"] = "詞訟",
        ["诸事不宜"] = "諸事不宜",
        ["谢土"] = "謝土",
        ["进人口"] = "進人口",
        ["逐阵"] = "逐陣",
        ["造仓"] = "造倉",
        ["造庙"] = "造廟",
        ["造桥"] = "造橋",
        ["造车器"] = "造車器",
        ["金匮"] = "金匱",
        ["针灸"] = "針灸",
        ["闭"] = "閉",
        ["问名"] = "問名",
        ["阳德"] = "陽德",
        ["阳破阴冲"] = "陽破陰沖",
        ["阳错"] = "陽錯",
        ["阳错阴冲"] = "陽錯陰沖",
        ["阴位"] = "陰位",
        ["阴德"] = "陰德",
        ["阴神"] = "陰神",
        ["阴道冲阳"] = "陰道沖陽",
        ["阴错"] = "陰錯",
        ["阴阳交破"] = "陰陽交破",
        ["阴阳俱错"] = "陰陽俱錯",
        ["阴阳击冲"] = "陰陽擊沖",
        ["雇佣"] = "僱傭",
        ["青龙"] = "青龍",
        ["馀事勿取"] = "餘事勿取",
        ["马"] = "馬",
        ["驿马"] = "驛馬",
        ["鸡"] = "雞",
        ["鸣吠"] = "鳴吠",
        ["鸣吠对"] = "鳴吠對",
        ["黄道"] = "黃道",
        ["龙"] = "龍"
    };
}
