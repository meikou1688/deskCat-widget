namespace DeskWidget.Pet;

/// <summary>貓可以站的一段平面，例如一張卡片的上緣。</summary>
/// <param name="Id">用來在版面變動（捲動、調整大小）後認出同一個落腳處。</param>
/// <param name="Rest">可以停下來的區段（上方沒有文字或數字會被貓蓋住）。null 表示整段都可以停；空的表示只能路過。</param>
/// <param name="Tall">上方有足夠空白、可以立起貓跳台的區段。null 表示和 Rest 相同。</param>
public readonly record struct PetPlatform(int Id, double Y, double X0, double X1, IReadOnlyList<(double A, double B)>? Rest = null, IReadOnlyList<(double A, double B)>? Tall = null);

/// <summary>貓的活動範圍：一組可以站的平面。貓會在平面上走動，並在平面之間跳躍。</summary>
public sealed class PetStage
{
    public List<PetPlatform> Platforms { get; } = new();
}

/// <summary>決定貓現在要做什麼、走到哪裡。純計算，不依賴介面框架，所以可以在任何環境測試。</summary>
public sealed class PetBrain
{
    private const double WalkSpeed = 46, JumpHeight = 28, JumpCrouch = 0.12, JumpLand = 0.16;

    /// <summary>
    /// 貓跳台與攀爬圖的實際尺寸（單位和貓圖相同，坐姿貓高約 62），由圖片的對應表提供。
    /// 攀爬的每個位置都從這些數字算出來，所以換圖或縮放後爪子仍然對得上柱子、身體仍然趴在圓盤上。
    /// </summary>
    /// <param name="PoleX">柱子中心線在貓站立位置右邊多遠。</param>
    /// <param name="SurfaceY">圓盤頂面離地多高，貓趴著時肚子貼在這裡。</param>
    /// <param name="DiscX">圓盤可趴範圍的中心在貓站立位置右邊多遠。</param>
    /// <param name="Step">攀爬時每蹬一步身體上升多少（由攀爬圖收腿與伸腿的差距量出）。</param>
    /// <param name="Reach">攀爬圖從腳底到前爪的高度，用來決定爬到多高時前爪剛好搭上圓盤。</param>
    /// <param name="DiscLeft">圓盤左緣在貓站立位置右邊多遠（負值表示在左邊）。</param>
    public readonly record struct TreeSpec(double PoleX, double SurfaceY, double DiscX, double Step, double Reach, double DiscLeft);

    public static TreeSpec Tree { get; set; } = new(18, 100, 40, 6.6, 62, 12);

    /// <summary>腳底要爬到多高才換成翻上圓盤的動作。</summary>
    // 取整數步，腳才不會在最後一步滑動；前爪因此會剛好搭在圓盤上緣或略高一點
    private static double ClimbTop => Math.Max(1, Math.Ceiling((Tree.SurfaceY - Tree.Reach) / Tree.Step)) * Tree.Step;

    /// <summary>爬跳台時，貓加上跳台在落腳點上方、左右各需要多少空間（給版面判斷哪裡放得下）。</summary>
    public static (double Up, double Left, double Right) TreeClearance(double discHalfWidth) =>
        (Math.Max(Tree.SurfaceY + 50, ClimbTop + 92), 34, Tree.DiscX + Math.Max(discHalfWidth, 32) + 4);

    private const double ClimbHalfStep = 0.5, ClimbReady = 0.35, ClimbMount = 0.75, ClimbRest = 3.6, ClimbCrouch = 0.3, ClimbJump = 0.5, ClimbLand = 0.5;

    /// <summary>測試用：依序強制做這些動作，並縮短睡覺和趴著的時間。</summary>
    public Queue<PetAction> Script { get; } = new();
    public bool Looping { get; set; }
    private readonly List<PetAction> _scriptAll = new();

    private readonly Random _rng;
    private PetStage _stage = new();
    private PetPlatform _plat = new(0, 0, 0, 200);
    private PetAction _action = PetAction.Idle;
    private double _t, _duration = 1.5, _travel, _lift, _air = 0.52;
    private int _facing = 1;
    private double _targetX;
    private PetAction _afterWalk = PetAction.Idle;   // 走到定點後要做的事
    private double _climb, _climbDx, _fade = 1;   // 攀爬時貓相對於站立位置的高度與水平位移，以及跳台的不透明度
    private int _climbPhase, _climbFrame;         // 階段見 PetPose.Phase
    private bool _moving;
    private PetAction _last = PetAction.Idle;

    // 跳到另一個平面
    private bool _hop;
    private int _hopTo;
    private double _hopFromX, _hopFromY, _hopToX, _hopY;

    public PetBrain(int? seed = null) => _rng = seed is int s ? new Random(s) : new Random();

    /// <summary>貓腳的位置。</summary>
    public double X { get; private set; }
    public double Y { get; private set; }

    public PetAction Action => _action;
    public int PlatformId => _plat.Id;

    /// <summary>開始喵叫的那一刻觸發，用來播放聲音。</summary>
    public event Action? Meowed;

    public PetPose Pose => _action == PetAction.Climb
        ? new(_action, _t, _facing, _climb, _travel, 1, _moving, _climbPhase, _climbDx, _climbFrame, _fade)
        : new(_action, _t, _facing, _lift, _travel, 1, _moving);

    /// <summary>靜止的動作不需要畫得那麼頻繁，藉此省電。</summary>
    public int SuggestedFps => _action switch
    {
        PetAction.Sleep => 8,
        PetAction.Idle => 15,
        _ => 30,
    };

    public void SetStage(PetStage stage, bool reset = false)
    {
        if (stage.Platforms.Count == 0) return;
        _stage = stage;
        if (reset)
        {
            _plat = stage.Platforms[_rng.Next(stage.Platforms.Count)];
            X = _plat.X0 + (_plat.X1 - _plat.X0) * (0.3 + _rng.NextDouble() * 0.4);
            _hop = false;
            Begin(PetAction.Idle, 1.2);
        }

        // 版面正在變動（拉大縮小、拖動、捲動）：記下來，變動期間貓先安靜待著，等版面穩定再繼續活動。
        // 否則腳下的卡片忽有忽無、目的地一直移位，貓會不停重新起跳，或朝著已經不在卡片上的目標一直走
        string sig = Signature(stage);
        if (!reset && _stageSig.Length > 0 && sig != _stageSig) _unsettled = SettleSeconds;
        _stageSig = sig;
        if (_unsettled > 0 && !reset)
        {
            _hop = false;
            _plat = Find(_plat.Id) ?? stage.Platforms.MinBy(p => Math.Abs(p.Y - Y));
            if (_action != PetAction.Idle) { _climb = 0; _climbDx = 0; _climbPhase = 0; _fade = 1; Begin(PetAction.Idle, 0.6); }
            Place();
            return;
        }

        if (Find(_plat.Id) is { } same) _plat = same;
        else if (!_hop)
        {
            // 腳下的卡片不見了（被捲走或關掉），跳到最近的落腳處
            var near = stage.Platforms.MinBy(p => Math.Abs(p.Y - Y));
            StartHop(near, Math.Clamp(X, near.X0, Math.Max(near.X0, near.X1)));
        }
        if (_hop && Find(_hopTo) is null)
        {
            var near = stage.Platforms.MinBy(p => Math.Abs(p.Y - Y));
            _hopTo = near.Id;
            _hopToX = Math.Clamp(_hopToX, near.X0, Math.Max(near.X0, near.X1));
        }
        Place();
    }

    private string _stageSig = "";
    private double _unsettled;
    private const double SettleSeconds = 0.7;

    private static string Signature(PetStage stage)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var p in stage.Platforms) sb.Append(p.Id).Append(':').Append(Math.Round(p.Y)).Append(',').Append(Math.Round(p.X0)).Append(',').Append(Math.Round(p.X1)).Append(';');
        return sb.ToString();
    }

    private PetPlatform? Find(int id)
    {
        foreach (var p in _stage.Platforms)
            if (p.Id == id) return p;
        return null;
    }

    private void Place()
    {
        if (_hop) { Y = _hopY; return; }
        X = Math.Clamp(X, _plat.X0, Math.Max(_plat.X0, _plat.X1));
        Y = _plat.Y;   // 攀爬時貓的位移畫在圖裡，落腳點不動，所以不受縮放影響
    }

    public void Update(double dt, DateTime now)
    {
        dt = Math.Clamp(dt, 0, 0.1);
        if (_unsettled > 0)
        {
            // 版面還在變：原地待著，等穩定下來
            _unsettled -= dt;
            _t = Math.Min(_t + dt, 0.3);
            Place();
            return;
        }
        _t += dt;

        switch (_action)
        {
            case PetAction.Walk:
            {
                double step = WalkSpeed * dt;
                // 目的地一定要在腳下這張卡片的範圍內；走太久也直接當作到了，任何情況都不能一直原地踏步
                _targetX = Math.Clamp(_targetX, _plat.X0, Math.Max(_plat.X0, _plat.X1));
                if (_t > 20) X = _targetX;
                double left = _targetX - X;
                if (Math.Abs(left) <= step)
                {
                    X = _targetX;
                    Arrive();
                }
                else
                {
                    _facing = left > 0 ? 1 : -1;
                    X += _facing * step;
                    _travel += step;
                }
                break;
            }
            case PetAction.Jump:
            {
                double k = Math.Clamp((_t - JumpCrouch) / _air, 0, 1);
                if (_hop)
                {
                    // 從一個平面沿拋物線跳到另一個平面；目的地會跟著版面即時更新
                    double toY = Find(_hopTo)?.Y ?? _hopFromY;
                    double e = k * k * (3 - 2 * k);
                    X = _hopFromX + (_hopToX - _hopFromX) * e;
                    _hopY = _hopFromY + (toY - _hopFromY) * e;
                    _lift = 4 * (JumpHeight + Math.Abs(toY - _hopFromY) * 0.12) * k * (1 - k);
                    if (k >= 1)
                    {
                        _hop = false;
                        _plat = Find(_hopTo) ?? _plat;
                    }
                }
                else
                {
                    _lift = 4 * JumpHeight * k * (1 - k);
                    if (k is > 0 and < 1)
                    {
                        double nx = X + _facing * 62 * dt;
                        if (nx >= _plat.X0 && nx <= _plat.X1) X = nx;
                    }
                }
                if (_t >= _duration) { _hop = false; Next(now); }
                break;
            }
            case PetAction.Climb:
                UpdateClimb();
                break;
            default:
                if (_t >= _duration) Next(now);
                break;
        }
        Place();
    }

    private static double Ease(double k) { k = Math.Clamp(k, 0, 1); return k * k * (3 - 2 * k); }

    /// <summary>
    /// 爬貓跳台的整段動作。每個階段的位置都由跳台的實際尺寸決定：
    /// 往上爬時一步一格，只有蹬腿的那一瞬間身體才上升，所以抓著柱子的爪子不會滑；
    /// 爬到前爪搭上圓盤後翻上去趴好；休息完直接從圓盤跳回地面。
    /// </summary>
    private void UpdateClimb()
    {
        var g = Tree;
        double top = ClimbTop;
        _moving = false;
        _fade = 1;
        switch (_climbPhase)
        {
            case 0:   // 跳台出現，貓先看一眼
                _fade = Ease(_t / ClimbReady);
                _climb = 0; _climbDx = 0; _climbFrame = -1;
                if (_t >= ClimbReady) { _climbPhase = 1; _t = 0; }
                break;
            case 1:   // 往上爬：每半步先伸手收腿（身體不動），再蹬腿把身體推上去
            {
                double pos = _t / ClimbHalfStep;
                int k = (int)pos;
                double u = pos - k;
                _climb = Math.Min(top, g.Step * (k + Ease((u - 0.5) / 0.45)));
                _climbFrame = (2 * k + (u >= 0.5 ? 1 : 0)) % 4;
                _travel = _climb;
                _moving = true;
                if (_climb >= top - 0.01 && (u >= 0.97 || k * g.Step >= top)) { _climb = top; _climbPhase = 2; _t = 0; }
                break;
            }
            case 2:   // 前爪搭著圓盤，翻上去
            {
                double k = Ease(_t / ClimbMount);
                _climbFrame = -1;
                _climbDx = g.DiscX * k;
                _climb = top + (g.SurfaceY - top) * k + 6 * Math.Sin(k * Math.PI);
                _moving = true;
                if (_t >= ClimbMount) { _climb = g.SurfaceY; _climbDx = g.DiscX; _climbPhase = 3; _t = 0; }
                break;
            }
            case 3:   // 趴在圓盤上
                _climb = g.SurfaceY; _climbDx = g.DiscX;
                if (_t >= (Looping ? 1.6 : ClimbRest)) { _climbPhase = 4; _t = 0; _facing = -1; }
                break;
            case 4:   // 先走到圓盤左緣壓低身體，再往左下跳回原本站的位置
            {
                double edge = g.DiscLeft + 24;
                if (_t < ClimbCrouch)
                {
                    _climbDx = edge; _climb = g.SurfaceY;
                    break;
                }
                double k = Math.Clamp((_t - ClimbCrouch) / ClimbJump, 0, 1);
                _climbDx = edge * (1 - k);
                _climb = g.SurfaceY * (1 - k * k) + 8 * Math.Sin(k * Math.PI) * (1 - k);
                _moving = true;
                if (k >= 1) { _climb = 0; _climbDx = 0; _climbPhase = 5; _t = 0; }
                break;
            }
            default:  // 落地，跳台淡出
                _climb = 0; _climbDx = 0;
                _fade = 1 - Ease(_t / ClimbLand);
                if (_t >= ClimbLand) { _fade = 1; Begin(PetAction.Idle, 0.8); }
                break;
        }
    }

    private void Begin(PetAction a, double duration)
    {
        _action = a;
        _t = 0;
        _duration = duration;
        _lift = 0;
        _moving = false;
        if (a == PetAction.Meow) Meowed?.Invoke();
    }

    private void StartHop(PetPlatform to, double toX)
    {
        _hop = true;
        _hopTo = to.Id;
        _hopFromX = X;
        _hopFromY = _hopY = Y;
        _hopToX = toX;
        double dist = Math.Sqrt((toX - X) * (toX - X) + (to.Y - Y) * (to.Y - Y));
        _air = Math.Clamp(dist / 300, 0.45, 0.95);
        if (Math.Abs(toX - X) > 4) _facing = toX > X ? 1 : -1;
        Begin(PetAction.Jump, JumpCrouch + _air + JumpLand);
    }

    private void WalkTo(double x, PetAction then)
    {
        _targetX = Math.Clamp(x, _plat.X0, Math.Max(_plat.X0, _plat.X1));
        _afterWalk = then;
        _facing = _targetX >= X ? 1 : -1;
        Begin(PetAction.Walk, 0);
    }

    private void Arrive()
    {
        var a = _afterWalk;
        _afterWalk = PetAction.Idle;
        Perform(a);
    }

    /// <summary>在目前的位置開始做一個原地的動作。</summary>
    private void Perform(PetAction a)
    {
        bool night = DateTime.Now.Hour < 6;
        switch (a)
        {
            // 道具（飯糰、抓柱、跳台）都出現在貓的右前方，所以一律面向右
            case PetAction.Climb:
                _facing = 1; _climb = 0; _climbDx = 0; _climbPhase = 0; _climbFrame = -1; _travel = 0; _fade = 0;
                Begin(PetAction.Climb, 0);
                break;
            case PetAction.Eat: _facing = 1; Begin(PetAction.Eat, 4.6); break;
            case PetAction.Scratch: _facing = 1; Begin(PetAction.Scratch, 3.4); break;
            case PetAction.Groom: Begin(PetAction.Groom, 3 + _rng.NextDouble() * 2); break;
            case PetAction.Meow: Begin(PetAction.Meow, 1.7); break;
            case PetAction.Sleep: Begin(PetAction.Sleep, Looping ? 3 : night ? 60 + _rng.NextDouble() * 60 : 14 + _rng.NextDouble() * 12); break;
            default:
                // 停在會蓋住內容的地方時不要逗留
                Begin(PetAction.Idle, CanRestAt(_plat, X) ? 1.2 + _rng.NextDouble() * 2.6 : 0.15);
                break;
        }
    }

    private static bool CanRestAt(PetPlatform p, double x)
    {
        if (p.Rest == null) return true;
        foreach (var (a, b) in p.Rest)
            if (x >= a - 1 && x <= b + 1) return true;
        return false;
    }

    /// <summary>在平面上挑一個可以停下來的位置；roomRight 是右邊要留給道具的空間。沒有合適的位置時回傳 null。</summary>
    private double? PickRest(PetPlatform p, double roomRight, double near, bool tall = false)
    {
        double hi = p.X1 - roomRight;
        var spans = new List<(double A, double B)>();
        var list = tall && p.Tall != null ? p.Tall : p.Rest;
        if (list == null) spans.Add((p.X0, hi));
        else
            foreach (var (a, b) in list) spans.Add((Math.Max(a, p.X0), Math.Min(b, hi)));
        spans.RemoveAll(s => s.B < s.A);
        if (spans.Count == 0) return null;
        // 已經站在可以停的地方就不用動
        foreach (var (a, b) in spans)
            if (near >= a && near <= b && _rng.Next(3) > 0) return near;
        var pick = spans[_rng.Next(spans.Count)];
        return pick.A + _rng.NextDouble() * (pick.B - pick.A);
    }

    /// <summary>一個動作做完，挑下一個。剛做過的不會馬上重複。</summary>
    private void Next(DateTime now)
    {
        double width = _plat.X1 - _plat.X0;
        bool night = now.Hour < 6;
        bool canHop = _stage.Platforms.Count > 1;
        var options = new List<(PetAction a, double w, bool hop)>
        {
            (PetAction.Idle, 10, false), (PetAction.Groom, 14, false), (PetAction.Meow, 8, false),
            (PetAction.Sleep, night ? 60 : 4, false),
        };
        if (width > 30)
        {
            options.Add((PetAction.Walk, 26, false));
            options.Add((PetAction.Jump, 8, false));
        }
        if (width > 90)
        {
            options.Add((PetAction.Eat, 9, false));
            options.Add((PetAction.Scratch, 10, false));
            options.Add((PetAction.Climb, 10, false));
        }
        // 常常換地方，才會走遍上、中、下各區
        if (canHop) options.Add((PetAction.Jump, 24, true));
        options.RemoveAll(o => o.a == _last && o.a != PetAction.Walk && !o.hop);

        double total = options.Sum(o => o.w), pick = _rng.NextDouble() * total;
        var choice = options[0];
        foreach (var o in options)
        {
            if ((pick -= o.w) <= 0) { choice = o; break; }
        }
        if (Script.Count > 0 || (Looping && _scriptAll.Count > 0))
        {
            // 測試模式：照指定的順序做，做完一輪再重來
            if (_scriptAll.Count == 0) _scriptAll.AddRange(Script);
            if (Script.Count == 0) foreach (var a in _scriptAll) Script.Enqueue(a);
            choice = (Script.Dequeue(), 0, false);
        }
        _last = choice.hop ? PetAction.Walk : choice.a;

        if (choice.hop)
        {
            HopAway();
            return;
        }

        switch (choice.a)
        {
            case PetAction.Walk:
                WalkTo(PickRest(_plat, 0, double.NaN) ?? _plat.X0 + _rng.NextDouble() * width, PetAction.Idle);
                break;
            case PetAction.Jump:
                if (_rng.Next(2) == 0) _facing = -_facing;
                _air = 0.52;
                Begin(PetAction.Jump, JumpCrouch + _air + JumpLand);
                break;
            default:
            {
                // 原地的動作只在不會蓋住內容的位置做：先走到空位，這個平面沒有空位就換地方
                bool prop = choice.a is PetAction.Eat or PetAction.Scratch or PetAction.Climb;
                double? spot = PickRest(_plat, prop ? 70 : 0, X, choice.a == PetAction.Climb);
                // 這裡立不起貓跳台（會蓋住內容）就改成舔毛
                if (spot == null && choice.a == PetAction.Climb)
                {
                    choice = (PetAction.Groom, 0, false);
                    spot = PickRest(_plat, 0, X);
                }
                if (spot is double x)
                {
                    if (Math.Abs(x - X) < 2) Perform(choice.a);
                    else WalkTo(x, choice.a);
                }
                else if (canHop) HopAway();
                else Perform(choice.a);
                break;
            }
        }
    }

    /// <summary>跳到另一個平面，優先選有空位可以停的。</summary>
    private void HopAway()
    {
        var others = _stage.Platforms.Where(p => p.Id != _plat.Id).ToList();
        var good = others.Where(p => p.Rest == null || p.Rest.Count > 0).ToList();
        if (good.Count > 0 && _rng.Next(5) > 0) others = good;
        var to = others[_rng.Next(others.Count)];
        // 盡量落在正上方或正下方附近的空位，跳起來比較自然
        double tx = PickRest(to, 0, X) ?? Math.Clamp(X + (_rng.NextDouble() - 0.5) * 120, to.X0, Math.Max(to.X0, to.X1));
        StartHop(to, tx);
    }
}
