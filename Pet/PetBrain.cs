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
    private const double WalkSpeed = 46, ClimbSpeed = 30, JumpHeight = 28, JumpCrouch = 0.12, JumpLand = 0.16;
    /// <summary>貓跳台的高度，也就是「爬」這個動作會離開地面多遠。</summary>
    public const double TreeHeight = 62;

    private readonly Random _rng;
    private PetStage _stage = new();
    private PetPlatform _plat = new(0, 0, 0, 200);
    private PetAction _action = PetAction.Idle;
    private double _t, _duration = 1.5, _travel, _lift, _air = 0.52;
    private int _facing = 1;
    private double _targetX;
    private PetAction _afterWalk = PetAction.Idle;   // 走到定點後要做的事
    private double _climb;         // 目前離地面多遠
    private int _climbPhase;       // 0 爬上去、1 停著看風景、2 爬下來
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

    public PetPose Pose => new(_action, _t, _facing, _action == PetAction.Climb ? _climb : _lift, _travel, 1, _moving);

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
        Y = _action == PetAction.Climb ? _plat.Y - _climb : _plat.Y;
    }

    public void Update(double dt, DateTime now)
    {
        dt = Math.Clamp(dt, 0, 0.1);
        _t += dt;

        switch (_action)
        {
            case PetAction.Walk:
            {
                double step = WalkSpeed * dt;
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
            {
                double step = ClimbSpeed * dt;
                _moving = _climbPhase != 1;
                if (_climbPhase == 0)
                {
                    _climb += step; _travel += step;
                    if (_climb >= TreeHeight) { _climb = TreeHeight; _climbPhase = 1; _t = 0; }
                }
                else if (_climbPhase == 1)
                {
                    if (_t > 2.2) _climbPhase = 2;
                }
                else
                {
                    _climb -= step; _travel += step;
                    if (_climb <= 0)
                    {
                        _climb = 0;
                        _facing = -1;
                        Begin(PetAction.Idle, 0.8);
                    }
                }
                break;
            }
            default:
                if (_t >= _duration) Next(now);
                break;
        }
        Place();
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
                _facing = 1; _climb = 0; _climbPhase = 0; _travel = 0;
                Begin(PetAction.Climb, 0);
                _moving = true;
                break;
            case PetAction.Eat: _facing = 1; Begin(PetAction.Eat, 4.6); break;
            case PetAction.Scratch: _facing = 1; Begin(PetAction.Scratch, 3.4); break;
            case PetAction.Groom: Begin(PetAction.Groom, 3 + _rng.NextDouble() * 2); break;
            case PetAction.Meow: Begin(PetAction.Meow, 1.7); break;
            case PetAction.Sleep: Begin(PetAction.Sleep, night ? 60 + _rng.NextDouble() * 60 : 14 + _rng.NextDouble() * 12); break;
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
