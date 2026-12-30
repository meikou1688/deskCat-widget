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

    private sealed class Manifest
    {
        public string? Name { get; set; }
        public Dictionary<string, Sprite> Sprites { get; set; } = new();
        public Dictionary<string, Anim> Actions { get; set; } = new();
        /// <summary>道具圖，例如貓跳台（tree）。沒有提供時用內建的線條畫。</summary>
        public Dictionary<string, Sprite> Props { get; set; } = new();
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

    /// <summary>所有會用到的圖片檔名，方便事先檢查檔案都在。</summary>
    public IEnumerable<string> Files => _m.Sprites.Values.Concat(_m.Props.Values).Where(s => s.File.Length > 0).Select(s => s.File).Distinct();

    /// <summary>測試用：指定現在的時間，讓輸出結果固定。</summary>
    public double? FixedClock { get; set; }

    public void Draw(ICanvas c, PetPose p)
    {
        double now = FixedClock ?? _clock.Elapsed.TotalSeconds;
        int face = p.Facing >= 0 ? 1 : -1;
        bool air = p.Action == PetAction.Jump && p.Lift > 1;

        // 跳躍分成空中和落地兩組圖；對應表沒有提供的動作就用「Idle」
        string key = p.Action switch
        {
            PetAction.Jump => air ? "Jump" : "Land",
            PetAction.Climb => p.Moving ? "Climb" : "ClimbRest",
            _ => p.Action.ToString(),
        };
        if (!_m.Actions.TryGetValue(key, out var anim) || anim.Frames.Length == 0)
        {
            if (key == "ClimbRest" && _m.Actions.TryGetValue("Climb", out var cl)) anim = cl;
            else if (key == "Land" && _m.Actions.TryGetValue("Idle", out var idle)) anim = idle;
            else anim = _m.Actions["Idle"];
        }

        int index = FrameIndex(anim, p.Action == PetAction.Walk && anim.Fps <= 0 ? p.Travel / 9 : p.Time * Math.Max(anim.Fps, 0.01));
        string name = anim.Frames[index];

        // 起伏與搖晃：走路時跟著移動距離，其他動作跟著時間
        double phase = p.Action == PetAction.Walk ? p.Travel / 5.5 : p.Time * anim.Speed;
        double bob = -Math.Abs(Math.Sin(phase)) * anim.Bob;
        double rock = Math.Sin(phase) * anim.Rock;
        double breathe = 1 + Math.Sin(p.Time * 2) * anim.Breathe;
        if (air && anim.Frames.Length == 1) rock += -8 * Math.Cos(Math.Clamp(p.Time / 0.6, 0, 1) * Math.PI);   // 起跳抬頭、落下低頭

        if (p.Action == PetAction.Climb)
        {
            // 貓跳台立在地面上；貓往上爬時，地面相對於貓是往下移
            if (_m.Props.TryGetValue("tree", out var tree) && tree.Width > 0 && tree.Height > 0)
                Blit(c, tree, 11, p.Lift, 0, 1, 1, 1);
            else PetRenderer.Tree(c, p.Lift);
        }
        double lift = p.Action == PetAction.Climb ? 0 : p.Lift;
        // 逐格的跳躍圖本身已經畫出騰空的高度，程式的跳躍高度就只加一點點
        if (p.Action == PetAction.Jump && anim.Frames.Length > 1) lift *= 0.3;
        double dx = p.Action == PetAction.Climb ? -6 : 0;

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
