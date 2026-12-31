using System.Globalization;
using System.Text;
using DeskWidget.Pet;

// 把每個動作畫成 SVG，方便在沒有 Windows 的環境檢查造型。
// 用法：PetPreview <輸出資料夾>
var outDir = args.Length > 0 ? args[0] : "out";
Directory.CreateDirectory(outDir);

// 第三個參數給貓圖資料夾（裡面有 sprites.json）時，改用圖片版的貓畫預覽
Action<ICanvas, PetPose> draw = PetRenderer.Draw;
SpritePainter? sprites = null;
if (args.Length > 2)
{
    sprites = SpritePainter.Load(File.ReadAllText(Path.Combine(args[2], "sprites.json"))) ?? throw new Exception("sprites.json 內容不完整");
    foreach (var f in sprites.Files)
    {
        if (!File.Exists(Path.Combine(args[2], f))) throw new Exception($"缺少圖片：{f}");
        File.Copy(Path.Combine(args[2], f), Path.Combine(outDir, f), true);
    }
    draw = sprites.Draw;
    if (sprites.TreeSpec is { } spec) PetBrain.Tree = spec;
    Console.WriteLine($"tree {PetBrain.Tree}");
}

var actions = new (PetAction a, string name, double dur)[]
{
    (PetAction.Idle, "idle", 2), (PetAction.Walk, "walk", 1.2), (PetAction.Jump, "jump", 0.7),
    (PetAction.Groom, "groom", 1.8), (PetAction.Meow, "meow", 1.4), (PetAction.Eat, "eat", 2.1),
    (PetAction.Scratch, "scratch", 1.2), (PetAction.Climb, "climb", 1.2), (PetAction.Sleep, "sleep", 4),
};

// 一張總表：每個動作取 4 個瞬間
const int CW = 150, CH = 130;
var sheet = new SvgCanvas(CW * 4, CH * actions.Length, "#F4F6FA");
for (int r = 0; r < actions.Length; r++)
    for (int i = 0; i < 4; i++)
    {
        var (a, _, dur) = actions[r];
        double t = dur * i / 4.0;
        sheet.Push(CW * i + CW / 2, CH * r + CH - 22);
        sheet.Line(-70, a == PetAction.Climb ? Pose(a, t).Lift : 0, 70, a == PetAction.Climb ? Pose(a, t).Lift : 0, "#C9CFDB", 2);
        if (sprites != null) sprites.FixedClock = r * 100 + t;
        draw(sheet, Pose(a, t));
        sheet.Pop();
    }
File.WriteAllText(Path.Combine(outDir, "sheet.svg"), sheet.ToString());

// 每個動作的連續畫格（做 GIF 用）
foreach (var (a, name, dur) in actions)
{
    int n = (int)(dur * 20);
    for (int i = 0; i < n; i++)
    {
        var c = new SvgCanvas(200, 150, "#F4F6FA");
        c.Push(100, 125);
        if (a != PetAction.Climb) c.Line(-95, 0, 95, 0, "#C9CFDB", 2);
        if (sprites != null) sprites.FixedClock = 1000 + i / 20.0;
        draw(c, Pose(a, i / 20.0));
        c.Pop();
        File.WriteAllText(Path.Combine(outDir, $"{name}_{i:000}.svg"), c.ToString());
    }
}

// 強制播放一次完整的爬跳台：每 0.1 秒一格，檢查爪子、柱子、圓盤有沒有對上
{
    var b = new PetBrain(1) { Looping = true };
    b.Script.Enqueue(PetAction.Climb);
    var st = new PetStage();
    st.Platforms.Add(new PetPlatform(1, 0, 0, 400));
    b.SetStage(st, reset: true);
    int n = 0;
    bool started = false;
    for (double t = 0; t < 60 && n < 150; t += 0.05)
    {
        b.Update(0.05, new DateTime(2026, 1, 1, 14, 0, 0));
        if (b.Action == PetAction.Climb) started = true;
        else if (started) break;
        if (!started) continue;
        var c = new SvgCanvas(170, 230, "#F4F6FA");
        c.Push(60, 205);
        c.Line(-60, 0, 110, 0, "#C9CFDB", 1.5);
        if (sprites != null) sprites.FixedClock = 2000 + t;
        draw(c, b.Pose);
        c.Pop();
        File.WriteAllText(Path.Combine(outDir, $"climbseq_{n++:000}.svg"), c.ToString());
    }
    Console.WriteLine($"climb frames {n}");
}

// 模擬一段時間，確認行為切換正常，並輸出一段在面板上活動的畫格
{
    var brain = new PetBrain(7);
    int meows = 0;
    brain.Meowed += () => meows++;
    var stage = new PetStage();
    int[] cardY = { 120, 250, 380, 480 };
    for (int i = 0; i < cardY.Length; i++) stage.Platforms.Add(new PetPlatform(i + 1, cardY[i], 80, 320, i == 1 ? new List<(double, double)>() : i == 2 ? new List<(double, double)> { (200, 260) } : null));
    brain.SetStage(stage, reset: true);
    var seen = new Dictionary<PetAction, double>();
    var visited = new HashSet<int>();
    var now = new DateTime(2026, 1, 1, 14, 0, 0);
    int frame = 0;
    double sceneLen = args.Length > 1 ? double.Parse(args[1], CultureInfo.InvariantCulture) : 0;
    for (double t = 0; t < 1800; t += 1 / 15.0)
    {
        brain.Update(1 / 15.0, now);
        seen[brain.Action] = seen.GetValueOrDefault(brain.Action) + 1 / 15.0;
        visited.Add(brain.PlatformId);
        // 第 2 張卡片沒有空位、第 3 張只有 200 到 260 可以停：原地的動作不能發生在其他位置
        if (t < 600 && brain.Action is not (PetAction.Walk or PetAction.Jump or PetAction.Idle) && (brain.PlatformId == 2 || (brain.PlatformId == 3 && (brain.X < 199 || brain.X > 261)))) throw new Exception($"貓停在會蓋住內容的位置：{brain.Action} @ {brain.PlatformId},{brain.X:0}");
        // 模擬捲動：第 10 分鐘最上面的卡片被捲走，貓要自己換地方
        if (Math.Abs(t - 600) < 0.01) { stage = new PetStage(); for (int i = 1; i < cardY.Length; i++) stage.Platforms.Add(new PetPlatform(i + 1, cardY[i] - 60, 80, 320)); brain.SetStage(stage); }
        if (double.IsNaN(brain.X) || brain.X < 75 || brain.X > 325 || brain.Y < -10 || brain.Y > 500) throw new Exception($"貓跑出範圍：{brain.X}");
        if (t < sceneLen)
        {
            var c = new SvgCanvas(400, 560, "#FFFFFF");
            foreach (var pl in stage.Platforms) c.Path($"M 40,{pl.Y} L 360,{pl.Y} L 360,{pl.Y + 70} L 40,{pl.Y + 70} Z", "#EEF1F6", null, 0);
            c.Push(brain.X, brain.Y, 0, 0.72, 0.72);
            if (sprites != null) sprites.FixedClock = t;
            draw(c, brain.Pose);
            c.Pop();
            File.WriteAllText(Path.Combine(outDir, $"scene_{frame++:0000}.svg"), c.ToString());
        }
    }
    // 壓力測試：快速拉大又縮小（卡片的寬度、位置一直變，有些卡片忽有忽無），
    // 停手之後貓不能卡在同一個走路、跳躍或攀爬動作裡出不來，也不能站在卡片範圍外
    {
        var rnd = new Random(11);
        for (int trial = 0; trial < 300; trial++)
        {
            var b = new PetBrain(100 + trial);
            PetStage Make(double w, double dy, int skip)
            {
                var st = new PetStage();
                for (int i = 0; i < cardY.Length; i++) if (i != skip) st.Platforms.Add(new PetPlatform(i + 1, cardY[i] + dy, 80, 80 + w));
                return st;
            }
            b.SetStage(Make(240, 0, -1), reset: true);
            double warm = 5 + rnd.NextDouble() * 50;
            for (double t = 0; t < warm; t += 1 / 30.0) b.Update(1 / 30.0, now);
            PetStage last = Make(240, 0, -1);
            for (double t = 0; t < 4; t += 1 / 30.0)
            {
                last = Make(60 + rnd.NextDouble() * 500, rnd.NextDouble() * 80 - 40, rnd.Next(6) - 2);
                b.SetStage(last);
                b.Update(1 / 30.0, now);
            }
            PetAction cur = b.Action; double since = 0;
            for (double t = 0; t < 90; t += 1 / 30.0)
            {
                b.SetStage(last);
                b.Update(1 / 30.0, now);
                if (b.Action != cur) { cur = b.Action; since = 0; } else since += 1 / 30.0;
                if (cur is PetAction.Walk or PetAction.Jump or PetAction.Climb && since > 25)
                    throw new Exception($"縮放後貓卡在 {cur} 停不下來（第 {trial} 次）");
                var pl = last.Platforms.FirstOrDefault(q => q.Id == b.PlatformId);
                if (t > 5 && cur != PetAction.Jump && (b.X < pl.X0 - 1 || b.X > Math.Max(pl.X0, pl.X1) + 1))
                    throw new Exception($"縮放後貓站在卡片範圍外（第 {trial} 次）：{b.X:0} 不在 {pl.X0:0}..{pl.X1:0}");
            }
        }
        Console.WriteLine("resize stress ok");
    }
    foreach (var kv in seen.OrderBy(k => k.Key)) Console.WriteLine($"{kv.Key,-8} {kv.Value / 18:0.0}%");
    Console.WriteLine($"meows {meows}");
    if (visited.Count < 4) throw new Exception("貓沒有走遍每一張卡片");
    foreach (PetAction a in Enum.GetValues<PetAction>())
        if (!seen.ContainsKey(a)) throw new Exception($"30 分鐘內沒有出現動作：{a}");
}

static PetPose Pose(PetAction a, double t)
{
    double lift = 0, travel = 0;
    if (a == PetAction.Jump) { double k = Math.Clamp((t - 0.12) / 0.5, 0, 1); lift = 4 * 26 * k * (1 - k); }
    if (a == PetAction.Walk) travel = t * 45;
    if (a == PetAction.Climb) { travel = t * 30; lift = t * 30; }
    return new PetPose(a, t, 1, lift, travel, 1, true);
}

sealed class SvgCanvas : ICanvas
{
    private readonly StringBuilder _sb = new();
    private static string F(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);
    public SvgCanvas(int w, int h, string bg)
    {
        _sb.Append($"<svg xmlns='http://www.w3.org/2000/svg' width='{w}' height='{h}' viewBox='0 0 {w} {h}'>");
        _sb.Append($"<rect width='{w}' height='{h}' fill='{bg}'/>");
    }
    public void Push(double tx, double ty, double r = 0, double sx = 1, double sy = 1) =>
        _sb.Append($"<g transform='translate({F(tx)} {F(ty)}) rotate({F(r)}) scale({F(sx)} {F(sy)})'>");
    public void Pop() => _sb.Append("</g>");
    public void Ellipse(double cx, double cy, double rx, double ry, string? fill, string? stroke = null, double sw = 0, double opacity = 1) =>
        _sb.Append($"<ellipse cx='{F(cx)}' cy='{F(cy)}' rx='{F(rx)}' ry='{F(ry)}' fill='{fill ?? "none"}' stroke='{stroke ?? "none"}' stroke-width='{F(sw)}' opacity='{F(opacity)}'/>");
    public void Path(string d, string? fill, string? stroke = null, double sw = 0) =>
        _sb.Append($"<path d='{d}' fill='{fill ?? "none"}' stroke='{stroke ?? "none"}' stroke-width='{F(sw)}' stroke-linecap='round' stroke-linejoin='round'/>");
    public void Line(double x1, double y1, double x2, double y2, string stroke, double sw) =>
        _sb.Append($"<line x1='{F(x1)}' y1='{F(y1)}' x2='{F(x2)}' y2='{F(y2)}' stroke='{stroke}' stroke-width='{F(sw)}' stroke-linecap='round'/>");
    public void Text(double x, double y, string text, double size, string color, double opacity = 1) =>
        _sb.Append($"<text x='{F(x)}' y='{F(y)}' font-size='{F(size)}' font-weight='bold' font-family='Noto Sans CJK TC, sans-serif' fill='{color}' opacity='{F(opacity)}'>{text}</text>");
    public void Image(string file, double x, double y, double w, double h, double opacity = 1) =>
        _sb.Append($"<image href='{file}' x='{F(x)}' y='{F(y)}' width='{F(w)}' height='{F(h)}' opacity='{F(opacity)}'/>");
    public override string ToString() => _sb + "</svg>";
}
