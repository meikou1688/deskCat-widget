using System.Globalization;

namespace DeskWidget.Pet;

/// <summary>畫圖用的最小介面。小工具用 WPF 實作，預覽工具用 SVG 實作，所以兩邊畫出來的貓完全一樣。</summary>
public interface ICanvas
{
    /// <summary>之後畫的東西會先縮放、再旋轉、最後平移。</summary>
    void Push(double tx, double ty, double rotateDeg = 0, double sx = 1, double sy = 1);
    void Pop();
    void Ellipse(double cx, double cy, double rx, double ry, string? fill, string? stroke = null, double strokeWidth = 0, double opacity = 1);
    void Path(string data, string? fill, string? stroke = null, double strokeWidth = 0);
    void Line(double x1, double y1, double x2, double y2, string stroke, double strokeWidth);
    void Text(double x, double y, string text, double size, string color, double opacity = 1);
    /// <summary>畫一張圖片。file 是貓圖資料夾裡的檔名。</summary>
    void Image(string file, double x, double y, double w, double h, double opacity = 1);
}

public enum PetAction { Idle, Walk, Jump, Groom, Meow, Eat, Scratch, Climb, Sleep }

/// <summary>某一瞬間貓的狀態。座標原點是貓腳踩的位置。</summary>
public record struct PetPose(
    PetAction Action,
    double Time,        // 這個動作已經進行幾秒
    int Facing,         // +1 面向右，-1 面向左
    double Lift,        // 離地高度（跳躍時是跳多高，攀爬時是爬多高）
    double Travel,      // 累計移動距離，用來讓腳步和移動速度一致
    int WallSide,       // 保留欄位，目前固定為 +1
    bool Moving,        // 攀爬或跳躍時是否正在移動
    int Phase = 0,      // 攀爬的階段：0 準備、1 往上爬、2 翻上圓盤、3 趴在圓盤上、4 跳下來、5 落地
    double Dx = 0,      // 攀爬時貓相對於原本站立位置的水平位移
    int Frame = -1,     // 指定畫格（攀爬時每一步對應一格，腳才不會滑）；-1 表示依時間播放
    double Fade = 1);   // 道具（貓跳台）的不透明度

/// <summary>三花貓的全身造型與每個動作的畫法。純計算，不依賴任何介面框架。</summary>
public static class PetRenderer
{
    private const string W = "#FFFDF8", Shade = "#EFE8DC", O = "#F29A4A", K = "#2B2630", Pink = "#F7B8B8", Nose = "#E88A8A";

    private enum Eyes { Open, Wide, Closed, Happy }
    private enum Mouth { Smile, Open, Tongue }

    private static string F(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);

    public static void Draw(ICanvas c, PetPose p)
    {
        double t = p.Time;
        int face = p.Facing >= 0 ? 1 : -1;

        // 道具不跟著貓翻轉或跳動
        if (p.Action == PetAction.Scratch) Post(c, face * 31, t);

        if (p.Action == PetAction.Climb)
        {
            // 內建造型的簡化版：跳台立在右邊，貓依階段爬上去、坐在上面、再回到地面
            var g = PetBrain.Tree;
            c.Push(g.PoleX - 11, 0);
            Tree(c, 0);
            c.Pop();
            c.Push(p.Dx, -p.Lift, p.Phase == 1 ? -90 : 0);
            if (p.Phase == 1) Stand(c, p.Travel / 5.0, 0, -2, 2, 55, Eyes.Open, Mouth.Smile, 0, 1, 0);
            else Sit(c, t, groom: false, meow: false);
            c.Pop();
            return;
        }

        c.Push(0, -p.Lift, 0, face, 1);
        switch (p.Action)
        {
            case PetAction.Walk:
            {
                double phase = p.Travel / 5.5;
                Stand(c, phase, Math.Abs(Math.Sin(phase)) * -1.5, 0, 0, Math.Sin(phase) * 2, Blink(t), Mouth.Smile,
                    Math.Sin(t * 4) * 4, 1, 0);
                break;
            }
            case PetAction.Jump:
            {
                // 起跳前蹲一下，在空中伸展，落地再壓扁
                bool air = p.Lift > 1;
                double squash = air ? -0.1 : 0.12 * Math.Max(0, Math.Cos(t * 14));
                Stand(c, 0.6, 0, 0, air ? -2 : 1, air ? -8 : 0, air ? Eyes.Wide : Eyes.Open, air ? Mouth.Open : Mouth.Smile,
                    air ? -10 : 2, 0, air ? 1 : 0, squash);
                break;
            }
            case PetAction.Eat:
            {
                // 低頭吃，一口一口點頭
                double nod = Math.Max(0, Math.Sin(t * 9)) * 3.5;
                Stand(c, 0, 0, 7, 17 + nod, 14, Eyes.Happy, nod > 1.6 ? Mouth.Open : Mouth.Smile, Math.Sin(t * 5) * 6, 0, 0);
                break;
            }
            case PetAction.Groom:
                Sit(c, t, groom: true, meow: false);
                break;
            case PetAction.Meow:
                Sit(c, t, groom: false, meow: true);
                break;
            case PetAction.Scratch:
                ScratchPose(c, t);
                break;
            case PetAction.Sleep:
                SleepPose(c, t);
                break;
            default:
                Sit(c, t, groom: false, meow: false);
                break;
        }
        c.Pop();

        // 碗畫在貓的前面，頭才會像是埋進碗裡
        if (p.Action == PetAction.Eat) Bowl(c, face * 43, t);

        Effects(c, p);
    }

    /// <summary>「喵～」和睡覺的 z。文字不能跟著左右翻轉，所以獨立畫；圖片版的貓也共用。</summary>
    public static void Effects(ICanvas c, PetPose p)
    {
        double t = p.Time;
        int face = p.Facing >= 0 ? 1 : -1;
        if (p.Action == PetAction.Meow)
        {
            double a = Math.Clamp(1.4 - t, 0, 1) * Math.Clamp(t * 6, 0, 1);
            c.Text(face * 36 - 12, -74 - t * 8, "喵～", 15, O, a);
        }
        else if (p.Action == PetAction.Sleep)
        {
            for (int i = 0; i < 3; i++)
            {
                double k = (t * 0.45 + i / 3.0) % 1.0;
                c.Text(face * (24 + k * 16) - 4, -34 - k * 30, "z", 9 + k * 8, "#8E94A6", Math.Sin(k * Math.PI));
            }
        }
    }

    private static Eyes Blink(double t) => t % 3.7 > 3.55 ? Eyes.Closed : Eyes.Open;

    // ───────── 站姿：走路、跳躍、吃飯、攀爬共用 ─────────

    private static void Stand(ICanvas c, double phase, double bob, double headDx, double headDy, double headTilt,
        Eyes eyes, Mouth mouth, double tailWag, double stride, double tuck, double squash = 0)
    {
        double s = Math.Sin(phase) * 7 * stride;
        double liftA = Math.Max(0, Math.Cos(phase)) * 3 * stride;   // 往前跨的那隻腳抬高
        double liftB = Math.Max(0, -Math.Cos(phase)) * 3 * stride;
        double by = -22 + bob - tuck * 2;
        double ry = 14 * (1 - squash), rx = 24 * (1 + squash * 0.6);
        double footY = -tuck * 7;

        // 尾巴（黑色）
        c.Path($"M -22,{F(by)} Q {F(-40 + tailWag * 0.5)},{F(by - 2)} {F(-37 + tailWag)},{F(by - 22)}", null, K, 7.5);

        // 遠側的腳
        Leg(c, -15, by + 9, -15 - s - tuck * 6, footY - liftB, true);
        Leg(c, 11, by + 9, 11 + s + tuck * 7, footY - liftA, true);

        // 身體與橘色斑塊
        c.Ellipse(-2, by, rx, ry, W, K, 3);
        c.Ellipse(-11, by - ry * 0.45, 10, ry * 0.42, O);
        c.Ellipse(9, by + ry * 0.1, 5, ry * 0.3, K, null, 0, 0.9);

        // 近側的腳
        Leg(c, -9, by + 9, -9 + s - tuck * 6, footY - liftA, false);
        Leg(c, 16, by + 9, 16 - s + tuck * 7, footY - liftB, false);

        Head(c, 19 + headDx, by - 19 + headDy, headTilt, eyes, mouth);
    }

    private static void Leg(ICanvas c, double hx, double hy, double fx, double fy, bool far)
    {
        c.Line(hx, hy, fx, fy - 3, K, 11);
        c.Line(hx, hy, fx, fy - 3, far ? Shade : W, 5.5);
    }

    // ───────── 坐姿：發呆、舔毛、喵叫 ─────────

    private static void Sit(ICanvas c, double t, bool groom, bool meow)
    {
        double wag = Math.Sin(t * 2.2) * 5;
        double breathe = Math.Sin(t * 2) * 0.6;

        // 尾巴繞在身後，尾端輕輕擺動
        c.Path($"M -16,-5 Q -36,-2 {F(-35 + wag * 0.4)},{F(-20 - wag)}", null, K, 7.5);

        // 後腿、身體
        c.Ellipse(-10, -9, 14, 9, W, K, 3);
        c.Ellipse(-1, -22 - breathe, 15, 20, W, K, 3);
        c.Ellipse(-9, -26 - breathe, 6.5, 9, O);
        c.Ellipse(-10, -9, 12.5, 7.5, W);

        // 前腳
        Leg(c, 3, -14, 3, 0, true);
        if (groom)
        {
            // 抬起一隻前腳到嘴邊，頭一下一下地舔
            double lick = Math.Sin(t * 7);
            double headTilt = 16 + lick * 5;
            Head(c, 10, -45 - breathe + lick * 1.2, headTilt, Eyes.Closed, lick > 0 ? Mouth.Tongue : Mouth.Smile);
            c.Line(9, -18, 21, -33 + lick * 1.5, K, 11);
            c.Line(9, -18, 21, -33 + lick * 1.5, W, 5.5);
            c.Ellipse(21.5, -34 + lick * 1.5, 4.6, 4.2, W, K, 2.2);
        }
        else
        {
            Leg(c, 10, -14, 10, 0, false);
            if (meow)
            {
                bool open = t > 0.12 && t < 1.15;
                Head(c, 9, -46 - breathe - (open ? 1.5 : 0), open ? -9 : 0, open ? Eyes.Happy : Eyes.Open, open ? Mouth.Open : Mouth.Smile);
            }
            else
            {
                double look = Math.Sin(t * 0.9) * 3;
                Head(c, 9, -46 - breathe, look, Blink(t), Mouth.Smile);
            }
        }
    }

    // ───────── 磨爪：站起來扒貓抓柱 ─────────

    private static void ScratchPose(ICanvas c, double t)
    {
        double a = Math.Sin(t * 11) * 5;
        c.Path($"M -8,-6 Q -30,-4 {F(-30 + Math.Sin(t * 5) * 3)},-22", null, K, 7.5);
        c.Ellipse(-6, -9, 12, 9, W, K, 3);
        // 身體往柱子的方向伸長
        c.Push(2, -28, 14);
        c.Ellipse(0, 0, 13, 23, W, K, 3);
        c.Ellipse(-6, -4, 6, 9, O);
        c.Pop();
        c.Ellipse(-6, -9, 10.5, 7.5, W);
        Leg(c, -3, -8, 2, 0, false);

        // 兩隻前腳一上一下地抓
        c.Line(8, -40, 24, -50 + a, K, 11);
        c.Line(8, -40, 24, -50 + a, Shade, 5.5);
        Head(c, 6, -58, -10, Eyes.Happy, Mouth.Smile);
        c.Line(10, -36, 24, -41 - a, K, 11);
        c.Line(10, -36, 24, -41 - a, W, 5.5);
    }

    // ───────── 睡覺：縮成一團 ─────────

    private static void SleepPose(ICanvas c, double t)
    {
        double b = Math.Sin(t * 1.4) * 1.2;
        c.Ellipse(-3, -13 - b * 0.5, 27, 13 + b, W, K, 3);
        c.Ellipse(-13, -19 - b, 11, 6, O);
        // 尾巴繞到身體前面
        c.Path("M -26,-8 Q -30,2 -6,-2 Q 8,-1 14,-5", null, K, 7.5);
        Head(c, 15, -19 - b * 0.4, 10, Eyes.Closed, Mouth.Smile, 0.46);
    }

    // ───────── 頭：沿用選定的吉祥物造型 ─────────

    private static void Head(ICanvas c, double cx, double cy, double tilt, Eyes eyes, Mouth mouth, double scale = 0.5)
    {
        c.Push(cx, cy, tilt, scale, scale);
        c.Push(-60, -58);

        c.Path("M22,40 L25,8 L52,24 Z", O, K, 5.5);
        c.Path("M98,40 L95,8 L68,24 Z", K, K, 5.5);
        c.Path("M30,30 L31,18 L41,25 Z", Pink);
        c.Path("M90,30 L89,18 L79,25 Z", Pink);
        c.Ellipse(60, 58, 46, 38, W);
        c.Path("M60,20 A46,38 0 0 0 16.8,45 Q38,52 46,36 Q51,26 60,20 Z", O);
        c.Path("M71.9,21.3 A46,38 0 0 1 97.7,36.2 Q84,42 79,31 Q76,24 71.9,21.3 Z", K);
        c.Ellipse(60, 58, 46, 38, null, K, 5.5);
        c.Path("M57,70 h6 l-3,3.6 z", Nose, Nose, 1.5);
        c.Ellipse(31, 72, 5.5, 5.5, Pink, null, 0, 0.7);
        c.Ellipse(89, 72, 5.5, 5.5, Pink, null, 0, 0.7);
        c.Path("M20,64 h-12 M21,70 l-11,4 M100,64 h12 M99,70 l11,4", null, K, 2.6);

        switch (eyes)
        {
            case Eyes.Open:
                c.Ellipse(44, 61, 4.8, 6.2, K);
                c.Ellipse(76, 61, 4.8, 6.2, K);
                c.Ellipse(45.5, 59, 1.7, 1.7, "#FFFFFF");
                c.Ellipse(77.5, 59, 1.7, 1.7, "#FFFFFF");
                break;
            case Eyes.Wide:
                c.Ellipse(44, 60, 7, 7, K);
                c.Ellipse(76, 60, 7, 7, K);
                c.Ellipse(46.5, 57.5, 2.4, 2.4, "#FFFFFF");
                c.Ellipse(78.5, 57.5, 2.4, 2.4, "#FFFFFF");
                break;
            case Eyes.Closed:
                c.Path("M38,61 q6,5 12,0 M70,61 q6,5 12,0", null, K, 3.6);
                break;
            case Eyes.Happy:
                c.Path("M38,63 q6,-7 12,0 M70,63 q6,-7 12,0", null, K, 3.6);
                break;
        }

        switch (mouth)
        {
            case Mouth.Open:
                c.Ellipse(60, 79.5, 4.6, 5.2, Nose, K, 2.6);
                break;
            case Mouth.Tongue:
                c.Path("M60,75 q-4,5 -8,1 M60,75 q4,5 8,1", null, K, 3.2);
                c.Ellipse(60, 81.5, 3.4, 4.6, "#F28B9A", K, 1.6);
                break;
            default:
                c.Path("M60,75 q-4,5 -8,1 M60,75 q4,5 8,1", null, K, 3.2);
                break;
        }

        c.Pop();
        c.Pop();
    }

    // ───────── 道具 ─────────

    private static void Bowl(ICanvas c, double x, double t)
    {
        // 飼料隨著時間慢慢變少
        double food = Math.Max(0, 1 - t / 5.0);
        if (food > 0.05) c.Ellipse(x, -10, 10 * (0.5 + food * 0.5), 2.5 + 3 * food, "#B07A4A", K, 2);
        c.Path($"M {F(x - 15)},-10 L {F(x + 15)},-10 L {F(x + 11)},0 L {F(x - 11)},0 Z", "#F59BA5", K, 3);
        c.Ellipse(x, -4.6, 2.6, 2.2, "#FFFFFF", null, 0, 0.85);
    }

    /// <summary>貓跳台：一根纏著麻繩的柱子，頂端有一塊平台。baseY 是地面相對於貓的位置。</summary>
    public static void Tree(ICanvas c, double baseY)
    {
        double top = baseY - PetBrain.Tree.SurfaceY + 7;
        c.Push(11, 0);
        c.Path($"M -18,{F(baseY)} L 18,{F(baseY)} L 18,{F(baseY - 6)} L -18,{F(baseY - 6)} Z", "#C9A27A", K, 3);
        c.Path($"M -6,{F(baseY - 6)} L 6,{F(baseY - 6)} L 6,{F(top)} L -6,{F(top)} Z", "#E2C59A", K, 3);
        for (double y = baseY - 14; y > top + 6; y -= 8)
            c.Line(-5, y, 5, y - 3, "#B98F63", 1.6);
        c.Path($"M -22,{F(top)} L 22,{F(top)} L 22,{F(top - 7)} L -22,{F(top - 7)} Z", "#F59BA5", K, 3);
        c.Pop();
    }

    private static void Post(ICanvas c, double x, double t)
    {
        double shake = Math.Sin(t * 22) * 0.5;
        c.Path($"M {F(x - 15)},0 L {F(x + 15)},0 L {F(x + 15)},-6 L {F(x - 15)},-6 Z", "#C9A27A", K, 3);
        c.Push(x + shake, 0);
        c.Path("M -6,-6 L 6,-6 L 6,-66 L -6,-66 Z", "#E2C59A", K, 3);
        for (int y = -14; y > -62; y -= 8)
            c.Line(-5, y, 5, y - 3, "#B98F63", 1.6);
        c.Ellipse(0, -68, 9, 4.5, "#F59BA5", K, 3);
        c.Pop();
    }
}
