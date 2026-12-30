using System.Diagnostics;
using System.Text.Json;

namespace DeskWidget.Pet;

/// <summary>
/// 用圖片畫貓。圖片和對應表放在 Assets/cat/：sprites.json 列出每張圖的大小、腳的位置，
/// 以及每個動作要用哪幾張圖。要換造型或加畫格，只要換圖片和這份對應表，不用改程式。
/// </summary>
public sealed class SpritePainter
{
    private sealed class Sprite
    {
        public string File { get; set; } = "";
        /// <summary>圖片的像素大小。</summary>
        public double Width { get; set; }
        public double Height { get; set; }
        /// <summary>貓腳踩地的位置（像素，從圖片左上角算起）。省略時是底邊中央。</summary>
        public double? AnchorX { get; set; }
        public double? AnchorY { get; set; }
        /// <summary>畫出來的高度（小工具的邏輯單位）。</summary>
        public double Size { get; set; } = 64;
        /// <summary>翻上圓盤的圖專用（像素）：前爪底緣的位置，播放時對到圓盤左緣的頂面。</summary>
        public double? PawX { get; set; }
        public double? PawY { get; set; }
        /// <summary>腳底（圖裡看得到的最低點）比錨點高多少像素。跳躍圖的畫布含騰空高度時會大於 0。</summary>
        public double FootGap { get; set; }
        /// <summary>攀爬圖專用（像素）：這一格後腳最靠右的位置，播放時貼到柱子的邊緣。</summary>
        public double? ContactX { get; set; }
        /// <summary>貓跳台專用（像素）：柱子左右邊緣、圓盤頂面的高度（從圖頂算起）與可趴範圍。</summary>
        public double? PoleLeft { get; set; }
        public double? PoleRight { get; set; }
        public double? SurfaceY { get; set; }
        public double? DiscLeft { get; set; }
        public double? DiscRight { get; set; }
        /// <summary>原圖裡貓面向哪一邊：1 右、-1 左。</summary>
        public int Facing { get; set; } = 1;
    }

    private sealed class Anim
    {
        public string[] Frames { get; set; } = Array.Empty<string>();
        /// <summary>每秒換幾張圖。</summary>
        public double Fps { get; set; } = 4;
        /// <summary>播放方式：loop 循環、once 播一次後停在最後一張、pingpong 來回播放。</summary>
        public string Loop { get; set; } = "loop";
        /// <summary>上下起伏的幅度。</summary>
        public double Bob { get; set; }
        /// <summary>左右搖晃的角度。</summary>
        public double Rock { get; set; }
        /// <summary>呼吸時身體伸縮的比例。</summary>
        public double Breathe { get; set; }
        /// <summary>起伏與搖晃的速度。</summary>
        public double Speed { get; set; } = 6;
    }

    private sealed class ClimbInfo
    {
        public double ContactX { get; set; }
        public double Step { get; set; }
        public double Reach { get; set; }
    }

    private sealed class Manifest
    {
        public string? Name { get; set; }
        public Dictionary<string, Sprite> Sprites { get; set; } = new();
        public Dictionary<string, Anim> Actions { get; set; } = new();
        /// <summary>道具圖，例如貓跳台（tree）。沒有提供時用內建的線條畫。</summary>
        public Dictionary<string, Sprite> Props { get; set; } = new();
        /// <summary>攀爬圖量出來的數值（像素，以攀爬圖為準）：後腳碰到柱子的位置、每蹬一步上升多少、腳底到前爪的高度。</summary>
        public ClimbInfo? Climb { get; set; }
    }

    private const double FadeSeconds = 0.16;

    private readonly Manifest _m;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private string _cur = "", _prev = "", _curKey = "";
    private double _switchedAt = -10;
    private int _prevFlip = 1;

    /// <summary>貓的名字（對應表有寫的話）。</summary>
    public string? Name => _m.Name;

    private SpritePainter(Manifest m) => _m = m;

    /// <summary>讀取對應表。內容不完整（沒有「Idle」動作，或用了不存在的圖）時回傳 null，由呼叫端退回內建造型。</summary>
    public static SpritePainter? Load(string json)
    {
        Manifest? m;
        try
        {
            m = JsonSerializer.Deserialize<Manifest>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        }
        catch (JsonException) { return null; }
        if (m == null || !m.Actions.TryGetValue("Idle", out var idle) || idle.Frames.Length == 0) return null;
        foreach (var a in m.Actions.Values)
            foreach (var f in a.Frames)
                if (!m.Sprites.TryGetValue(f, out var s) || s.Width <= 0 || s.Height <= 0 || s.File.Length == 0) return null;
        return new SpritePainter(m);
    }

    /// <summary>
    /// 從跳台圖和攀爬圖的實際尺寸，算出攀爬時各個位置（給 PetBrain 用）。
    /// 柱子的位置是反推的：讓攀爬圖裡後腳碰到的地方剛好落在柱子的左邊緣。
    /// </summary>
    public PetBrain.TreeSpec? TreeSpec
    {
        get
        {
            if (!_m.Props.TryGetValue("tree", out var t) || t.Width <= 0 || t.Height <= 0) return null;
            if (!_m.Actions.TryGetValue("Climb", out var anim) || anim.Frames.Length == 0) return null;
            var cat = _m.Sprites[anim.Frames[0]];
            double ts = t.Size / t.Height, cs = cat.Size / cat.Height;
            double ax = t.AnchorX ?? t.Width / 2;
            double poleLeft = ((t.PoleLeft ?? ax - t.Width * 0.14) - ax) * ts;           // 相對於柱子中心（負值）
            double surface = (t.Height - (t.SurfaceY ?? t.Height * 0.03)) * ts;
            double discCenter = (((t.DiscLeft ?? 0) + (t.DiscRight ?? t.Width)) / 2 - ax) * ts;
            double contact = ((_m.Climb?.ContactX ?? cat.Width * 0.82) - (cat.AnchorX ?? cat.Width / 2)) * cs;
            double step = (_m.Climb?.Step ?? cat.Height * 0.075) * cs;
            double reach = (_m.Climb?.Reach ?? cat.Height * 0.7) * cs;
            double poleX = contact - poleLeft - 1.5;   // 後腳壓進柱子一點點，看起來才是抓著
            double discLeft = ((t.DiscLeft ?? 0) - ax) * ts;
            return new PetBrain.TreeSpec(poleX, surface, poleX + discCenter, step, reach, poleX + discLeft);
        }
    }

    /// <summary>圓盤可趴範圍寬度的一半（和貓圖相同的單位）。</summary>
    public double DiscHalfWidth =>
        _m.Props.TryGetValue("tree", out var t) && t.Height > 0 ? ((t.DiscRight ?? t.Width) - (t.DiscLeft ?? 0)) / 2 * (t.Size / t.Height) : 22;

    /// <summary>所有會用到的圖片檔名，方便事先檢查檔案都在。</summary>
    public IEnumerable<string> Files => _m.Sprites.Values.Concat(_m.Props.Values).Where(s => s.File.Length > 0).Select(s => s.File).Distinct();

    /// <summary>測試用：指定現在的時間，讓輸出結果固定。</summary>
    public double? FixedClock { get; set; }

    public void Draw(ICanvas c, PetPose p)
    {
        double now = FixedClock ?? _clock.Elapsed.TotalSeconds;
        int face = p.Facing >= 0 ? 1 : -1;
        bool air = p.Action == PetAction.Jump && p.Lift > 1;

        // 跳躍分成空中和落地兩組圖；攀爬依階段換圖。對應表沒有提供的動作就用「Idle」
        string key = p.Action switch
        {
            PetAction.Jump => air ? "Jump" : "Land",
            PetAction.Climb => p.Phase switch { 0 => "Idle", 1 => "Climb", 2 => "Mount", 3 => "ClimbRest", 4 => "JumpDown", _ => "Land" },
            _ => p.Action.ToString(),
        };
        if (!_m.Actions.TryGetValue(key, out var anim) || anim.Frames.Length == 0)
        {
            if (key == "Mount" && _m.Actions.TryGetValue("ClimbRest", out var rest)) anim = rest;
            else if (key == "JumpDown" && _m.Actions.TryGetValue("Jump", out var jump)) anim = jump;
            else if (key == "ClimbRest" && _m.Actions.TryGetValue("Climb", out var cl)) anim = cl;
            else anim = _m.Actions["Idle"];
        }

        int index = FrameIndex(anim, p.Action == PetAction.Walk && anim.Fps <= 0 ? p.Travel / 9 : p.Time * Math.Max(anim.Fps, 0.01));
        if (p.Frame >= 0 && key == "Climb") index = p.Frame % anim.Frames.Length;
        string name = anim.Frames[index];

        // 起伏與搖晃：走路時跟著移動距離，其他動作跟著時間
        double phase = p.Action == PetAction.Walk ? p.Travel / 5.5 : p.Time * anim.Speed;
        double bob = -Math.Abs(Math.Sin(phase)) * anim.Bob;
        double rock = Math.Sin(phase) * anim.Rock;
        double breathe = 1 + Math.Sin(p.Time * 2) * anim.Breathe;
        if (air && anim.Frames.Length == 1) rock += -8 * Math.Cos(Math.Clamp(p.Time / 0.6, 0, 1) * Math.PI);   // 起跳抬頭、落下低頭

        bool climbing = p.Action == PetAction.Climb;
        double lift = p.Lift, dx = 0;
        if (climbing)
        {
            // 貓跳台立在貓原本站的地面上，位置固定；貓的位移由行為邏輯依跳台尺寸算好傳進來
            dx = p.Dx;
            bob = 0; rock = 0;
            if (p.Phase != 3) breathe = 1;
            if (_m.Props.TryGetValue("tree", out var tree) && tree.Width > 0 && tree.Height > 0)
                Blit(c, tree, PetBrain.Tree.PoleX, 0, 0, 1, 1, p.Fade);
            else
            {
                c.Push(PetBrain.Tree.PoleX - 11, 0);
                PetRenderer.Tree(c, 0);
                c.Pop();
            }
        }
        // 逐格的跳躍圖本身已經畫出騰空的高度，程式的跳躍高度就只加一點點
        else if (p.Action == PetAction.Jump && anim.Frames.Length > 1) lift *= 0.3;

        // 只有換動作時才淡入淡出；同一個動作裡的逐格畫格直接切換，否則會有殘影
        if (key != _curKey)
        {
            _prev = _cur;
            _prevFlip = _lastFlip;
            _curKey = key;
            _switchedAt = now;
        }
        _cur = name;
        double k = Math.Clamp((now - _switchedAt) / FadeSeconds, 0, 1);
        var sprite = _m.Sprites[name];
        // 收腿的那幾格後腳比伸腿時離柱子遠，逐格把身體往柱子靠，後腳才會一直踩在柱子上
        if (climbing && key == "Climb" && sprite.ContactX is double cx && _m.Climb is { } cm)
            dx += (cm.ContactX - cx) * (sprite.Size / sprite.Height);
        if (climbing && key == "Mount" && anim.Frames.Length > 1)
        {
            // 翻上圓盤：每一格都依圖裡量到的位置擺放，前爪對準圓盤左緣的頂面，最後一格四腳站在頂面上
            var g = PetBrain.Tree;
            int i = Math.Min(anim.Frames.Length - 1, (int)(p.Time / 0.75 * anim.Frames.Length));
            name = anim.Frames[i];
            sprite = _m.Sprites[name];
            double sc = sprite.Size / sprite.Height;
            double ax = sprite.AnchorX ?? sprite.Width / 2, ay = sprite.AnchorY ?? sprite.Height;
            double along = anim.Frames.Length > 1 ? (double)i / (anim.Frames.Length - 1) : 1;
            if (sprite.PawX is double px && sprite.PawY is double py)
            {
                dx = g.DiscLeft + 3 + along * 26 - (px - ax) * sc;    // 前爪從圓盤邊緣逐格往裡面搭
                lift = g.SurfaceY - (ay - py) * sc;
            }
            else
            {
                dx = g.DiscLeft + 26;
                lift = g.SurfaceY;
            }
        }
        else if (climbing && p.Phase == 4)
        {
            if (key == "JumpDown" && anim.Frames.Length > 1)
            {
                // 第一格在圓盤邊緣壓低身體，之後的格是撲出去的姿勢
                name = anim.Frames[p.Moving ? Math.Min(anim.Frames.Length - 1, 1 + (int)(p.Time * 2)) : 0];
                sprite = _m.Sprites[name];
            }
            // 位置由程式決定，所以要扣掉圖片自己畫的騰空高度
            lift -= sprite.FootGap * (sprite.Size / sprite.Height);
        }
        int flip = face * (sprite.Facing >= 0 ? 1 : -1);
        _lastFlip = flip;

        // 換姿勢時舊圖淡出、新圖淡入並輕輕彈一下，才不會生硬地跳格
        if (k < 1 && _prev.Length > 0 && _m.Sprites.TryGetValue(_prev, out var old))
            Blit(c, old, dx, -lift, 0, _prevFlip, 1, 1 - k * k);
        double pop = k < 1 ? 1 + 0.05 * Math.Sin(k * Math.PI) : 1;
        Blit(c, sprite, dx, -lift + bob, rock * face, flip, breathe * pop, k);

        PetRenderer.Effects(c, p);
    }

    private int _lastFlip = 1;

    private static int FrameIndex(Anim anim, double position)
    {
        int n = anim.Frames.Length, i = (int)Math.Max(0, position);
        if (n <= 1) return 0;
        switch (anim.Loop.ToLowerInvariant())
        {
            case "once": return Math.Min(i, n - 1);
            case "pingpong":
                int period = 2 * n - 2, k = i % period;
                return k < n ? k : period - k;
            default: return i % n;
        }
    }

    private static void Blit(ICanvas c, Sprite s, double x, double y, double rotate, int flip, double stretchY, double opacity)
    {
        double scale = s.Size / s.Height;
        double ax = s.AnchorX ?? s.Width / 2, ay = s.AnchorY ?? s.Height;
        c.Push(x, y, rotate, flip * scale, scale * stretchY);
        c.Image(s.File, -ax, -ay, s.Width, s.Height, opacity);
        c.Pop();
    }
}
