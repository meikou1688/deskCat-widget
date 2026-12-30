using DeskWidget;
var today = DateTime.Today;
string d(DateTime x) => x.ToString("yyyyMMdd");
var ics = $@"BEGIN:VCALENDAR
VERSION:2.0
PRODID:-//Google Inc//Google Calendar 70.9054//EN
X-WR-TIMEZONE:Asia/Taipei
BEGIN:VEVENT
DTSTART;TZID=Asia/Taipei:{d(today.AddDays(1))}T140000
DTEND;TZID=Asia/Taipei:{d(today.AddDays(1))}T150000
SUMMARY:設計評審
LOCATION:會議室 A
UID:a1
END:VEVENT
BEGIN:VEVENT
DTSTART;VALUE=DATE:{d(today.AddDays(2))}
DTEND;VALUE=DATE:{d(today.AddDays(3))}
SUMMARY:整天活動
UID:a2
END:VEVENT
BEGIN:VEVENT
DTSTART:{d(today.AddDays(-30))}T010000Z
DTEND:{d(today.AddDays(-30))}T013000Z
RRULE:FREQ=DAILY
SUMMARY:每日站會
UID:a3
END:VEVENT
BEGIN:VEVENT
DTSTART:{d(today.AddDays(1))}T030000Z
DTEND:{d(today.AddDays(1))}T040000Z
STATUS:CANCELLED
SUMMARY:取消的
UID:a4
END:VEVENT
END:VCALENDAR".Replace("\n", "\r\n");
var items = CalendarService.Parse(ics, DateTime.Now, today.AddDays(4));
foreach (var i in items) Console.WriteLine($"{i.DayText} {i.TimeText} {i.Title} [{i.Location}] {i.Start:O}");
Console.WriteLine(CalendarService.NormalizeUrl("webcal://calendar.google.com/x.ics") + " / " + (CalendarService.NormalizeUrl("http://a.b/c") ?? "null"));
var w = await WeatherService.GetAsync(25.05, 121.53);
Console.WriteLine($"{w.Temp} {WeatherService.Describe(w.Code, w.IsDay)} {w.High}/{w.Low} rain {w.RainChance} days {string.Join(",", w.Days)}");
foreach (var q in new[]{"高雄","台中","東京","qqqzzz"}) Console.WriteLine(q + " => " + string.Join(" | ", (await WeatherService.FindCitiesAsync(q)).Select(x => x.Display + " " + x.Latitude)));
