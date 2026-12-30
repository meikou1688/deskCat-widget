namespace DeskWidget.Pet;

/// <summary>貓可以爬的一面牆。</summary>
/// <param name="X">牆面的水平位置。</param>
/// <param name="Side">牆在貓的哪一邊：+1 右邊，-1 左邊。</param>
/// <param name="Dir">從地面出發往哪個方向爬：-1 往上，+1 往下。</param>
/// <param name="Length">最遠可以爬多遠。</param>
public readonly record struct PetWall(double X, int Side, int Dir, double Length);

/// <summary>貓的活動範圍：一段可以走的地面，加上最多兩面可以爬的牆。</summary>
public sealed class PetStage
{
    public double FloorY;
    public double X0, X1;
    public PetWall? LeftWall, RightWall;
}

/// <summary>決定貓現在要做什麼、走到哪裡。純計算，不依賴介面框架，所以可以在任何環境測試。</summary>
public sealed class PetBrain
{
    private const double WalkSpeed = 46, ClimbSpeed = 30, JumpHeight = 28, JumpCrouch = 0.12, JumpAir = 0.52, JumpLand = 0.16;

    private readonly Random _rng;
    private PetStage _stage = new() { X0 = 0, X1 = 200 };
    private PetAction _action = PetAction.Idle;
    private double _t, _duration = 1.5, _travel, _lift;
    private int _facing = 1;
    private double _targetX;
    private PetAction _afterWalk = PetAction.Idle;   // 走到定點後要做的事
    private PetWall _wall;
    private double _climb;         // 目前離地面多遠
    private int _climbPhase;       // 0 爬出去、1 停著看風景、2 爬回來
    private bool _moving, _wallRight;
    private PetAction _last = PetAction.Idle;

    public PetBrain(int? seed = null) => _rng = seed is int s ? new Random(s) : new Random();

    /// <summary>貓腳的位置。</summary>
    public double X { get; private set; }
    public double Y { get; private set; }

    public PetAction Action => _action;

    /// <summary>開始喵叫的那一刻觸發，用來播放聲音。</summary>
    public event Action? Meowed;

    public PetPose Pose => new(_action, _t, _facing, _lift, _travel, _wall.Side, _moving);

    /// <summary>靜止的動作不需要畫得那麼頻繁，藉此省電。</summary>
    public int SuggestedFps => _action switch
    {
        PetAction.Sleep => 8,
        PetAction.Idle => 15,
        _ => 30,
    };

    public void SetStage(PetStage stage, bool reset = false)
    {
        _stage = stage;
        if (reset)
        {
            X = stage.X0 + (stage.X1 - stage.X0) * (0.3 + _rng.NextDouble() * 0.4);
            Begin(PetAction.Idle, 1.2);
        }
        Place();
    }

    private void Place()
    {
        if (_action == PetAction.Climb)
        {
            X = _wall.X;
            Y = _stage.FloorY + _wall.Dir * _climb;
        }
        else
        {
            X = Math.Clamp(X, _stage.X0, Math.Max(_stage.X0, _stage.X1));
            Y = _stage.FloorY;
        }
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
                double k = Math.Clamp((_t - JumpCrouch) / JumpAir, 0, 1);
                _lift = 4 * JumpHeight * k * (1 - k);
                if (k is > 0 and < 1)
                {
                    double nx = X + _facing * 62 * dt;
                    if (nx >= _stage.X0 && nx <= _stage.X1) X = nx;
                }
                if (_t >= _duration) Next(now);
                break;
            }
            case PetAction.Climb:
            {
                double step = ClimbSpeed * dt;
                _moving = _climbPhase != 1;
                if (_climbPhase == 0)
                {
                    _climb += step; _travel += step;
                    if (_climb >= _duration) { _climb = _duration; _climbPhase = 1; _t = 0; }
                }
                else if (_climbPhase == 1)
                {
                    if (_t > 1.6) _climbPhase = 2;
                }
                else
                {
                    _climb -= step; _travel += step;
                    if (_climb <= 0)
                    {
                        // 回到地面，轉身離開牆邊
                        _climb = 0;
                        _facing = _wallRight ? -1 : 1;
                        X = _wallRight ? _stage.X1 : _stage.X0;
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

    private void WalkTo(double x, PetAction then)
    {
        _targetX = Math.Clamp(x, _stage.X0, Math.Max(_stage.X0, _stage.X1));
        _afterWalk = then;
        _facing = _targetX >= X ? 1 : -1;
        Begin(PetAction.Walk, 0);
    }

    private void Arrive()
    {
        switch (_afterWalk)
        {
            case PetAction.Climb:
                _climb = 0; _climbPhase = 0; _travel = 0;
                Begin(PetAction.Climb, _wall.Length);   // 攀爬時 _duration 當作要爬的距離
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
        double width = _stage.X1 - _stage.X0;
        bool night = now.Hour < 6;
        var options = new List<(PetAction a, double w)>
        {
            (PetAction.Idle, 10), (PetAction.Groom, 14), (PetAction.Meow, 8), (PetAction.Sleep, night ? 60 : 4),
        };
        if (width > 30)
        {
            options.Add((PetAction.Walk, 30));
            options.Add((PetAction.Jump, 11));
        }
        if (width > 90)
        {
            options.Add((PetAction.Eat, 9));
            options.Add((PetAction.Scratch, 10));
        }
        if (_stage.LeftWall is { Length: > 40 } || _stage.RightWall is { Length: > 40 }) options.Add((PetAction.Climb, 11));
        options.RemoveAll(o => o.a == _last && o.a != PetAction.Walk);

        double total = options.Sum(o => o.w), pick = _rng.NextDouble() * total;
        var choice = PetAction.Idle;
        foreach (var (a, w) in options)
        {
            if ((pick -= w) <= 0) { choice = a; break; }
        }
        _last = choice;

        switch (choice)
        {
            case PetAction.Walk:
                WalkTo(_stage.X0 + _rng.NextDouble() * width, PetAction.Idle);
                break;
            case PetAction.Jump:
                if (_rng.Next(2) == 0) _facing = -_facing;
                Begin(PetAction.Jump, JumpCrouch + JumpAir + JumpLand);
                break;
            case PetAction.Eat:
            case PetAction.Scratch:
            {
                // 碗和抓柱會出現在貓的前方，所以要留一點空間
                double x = _stage.X0 + 10 + _rng.NextDouble() * Math.Max(0, width - 80);
                WalkTo(x, choice);
                break;
            }
            case PetAction.Climb:
            {
                bool right = _stage.RightWall is { Length: > 40 } && (_stage.LeftWall is not { Length: > 40 } || _rng.Next(2) == 0);
                _wallRight = right;
                _wall = right ? _stage.RightWall!.Value : _stage.LeftWall!.Value;
                WalkTo(right ? _stage.X1 : _stage.X0, PetAction.Climb);
                break;
            }
            case PetAction.Groom: Begin(PetAction.Groom, 3 + _rng.NextDouble() * 2); break;
            case PetAction.Meow: Begin(PetAction.Meow, 1.7); break;
            case PetAction.Sleep: Begin(PetAction.Sleep, night ? 60 + _rng.NextDouble() * 60 : 14 + _rng.NextDouble() * 12); break;
            default: Begin(PetAction.Idle, 1.5 + _rng.NextDouble() * 3); break;
        }
    }
}
