namespace DeskWidget.Pet;

/// <summary>貓可以站的一段平面，例如一張卡片的上緣。</summary>
/// <param name="Id">用來在版面變動（捲動、調整大小）後認出同一個落腳處。</param>
public readonly record struct PetPlatform(int Id, double Y, double X0, double X1);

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
        switch (_afterWalk)
        {
            // 道具（碗、抓柱、跳台）都出現在貓的右前方，所以到定點後一律面向右
            case PetAction.Climb:
                _facing = 1; _climb = 0; _climbPhase = 0; _travel = 0;
                Begin(PetAction.Climb, 0);
                _moving = true;
                break;
            case PetAction.Eat: _facing = 1; Begin(PetAction.Eat, 4.6); break;
            case PetAction.Scratch: _facing = 1; Begin(PetAction.Scratch, 3.4); break;
            default: Begin(PetAction.Idle, 0.8 + _rng.NextDouble() * 1.5); break;
        }
        _afterWalk = PetAction.Idle;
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
            var others = _stage.Platforms.Where(p => p.Id != _plat.Id).ToList();
            var to = others[_rng.Next(others.Count)];
            // 盡量落在正上方或正下方附近，跳起來比較自然
            double span = Math.Max(0, to.X1 - to.X0);
            double tx = Math.Clamp(X + (_rng.NextDouble() - 0.5) * 120, to.X0, to.X0 + span);
            StartHop(to, tx);
            return;
        }

        switch (choice.a)
        {
            case PetAction.Walk:
                WalkTo(_plat.X0 + _rng.NextDouble() * width, PetAction.Idle);
                break;
            case PetAction.Jump:
                if (_rng.Next(2) == 0) _facing = -_facing;
                _air = 0.52;
                Begin(PetAction.Jump, JumpCrouch + _air + JumpLand);
                break;
            case PetAction.Eat:
            case PetAction.Scratch:
            case PetAction.Climb:
                // 右邊要留空間給道具
                WalkTo(_plat.X0 + 6 + _rng.NextDouble() * Math.Max(0, width - 76), choice.a);
                break;
            case PetAction.Groom: Begin(PetAction.Groom, 3 + _rng.NextDouble() * 2); break;
            case PetAction.Meow: Begin(PetAction.Meow, 1.7); break;
            case PetAction.Sleep: Begin(PetAction.Sleep, night ? 60 + _rng.NextDouble() * 60 : 14 + _rng.NextDouble() * 12); break;
            default: Begin(PetAction.Idle, 1.5 + _rng.NextDouble() * 3); break;
        }
    }
}
