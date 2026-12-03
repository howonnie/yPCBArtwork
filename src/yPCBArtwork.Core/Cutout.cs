// yPCBArtwork - 보드 안쪽 컷아웃 (구멍·슬롯·따낸 자리)
//  모양: 사각형 / 원 / 다각형. 좌표는 보드 mm (y 아래 방향)
//  - 자동배선·동박 채우기: 컷아웃 둘레 EdgeClear 안쪽은 외곽처럼 막음
//  - 자동배치: 부품 외곽(코트야드)이 컷아웃 + 여유와 겹치면 못 놓음
//  - DRC: 트랙·비아·패드가 컷아웃에 EdgeClear 보다 가까우면 'edge', 부품이 걸치면 'placement'
//  - Gerber: GKO(외곽) 에 컷아웃 윤곽을 함께 그림
using System.Text.Json.Serialization;

namespace YPcb.Core;

public enum CutoutShape { Rect, Circle, Polygon }

public class Cutout
{
    public CutoutShape Shape;
    /// <summary>사각형: 두 모서리 (X1,Y1)-(X2,Y2)</summary>
    public double X1, Y1, X2, Y2;
    /// <summary>원: 중심 (X, Y), 반지름 R</summary>
    public double X, Y, R;
    /// <summary>다각형: 꼭짓점 [x, y] (3개 이상, 닫힌 도형 — 마지막 점에서 첫 점으로 이어짐)</summary>
    public List<double[]> Pts = new();
    /// <summary>금지 영역 (keepout): 구멍이 아니라 동박(트랙·비아·동박 채우기)만 못 들어가는 자리. 부품은 놓을 수 있고 Gerber 외곽에 안 나감</summary>
    public bool Keepout;
    /// <summary>둥근 보드 모서리로 생긴 계산용 조각 (저장 안 함)</summary>
    [JsonIgnore] public bool Corner;
    [JsonIgnore] public string? Label;

    public static Cutout Rect(double x1, double y1, double x2, double y2) => new()
    { Shape = CutoutShape.Rect, X1 = Math.Min(x1, x2), Y1 = Math.Min(y1, y2), X2 = Math.Max(x1, x2), Y2 = Math.Max(y1, y2) };
    public static Cutout Circle(double x, double y, double r) => new() { Shape = CutoutShape.Circle, X = x, Y = y, R = Math.Abs(r) };
    public static Cutout Polygon(IEnumerable<(double x, double y)> pts) => new() { Shape = CutoutShape.Polygon, Pts = pts.Select(p => new[] { p.x, p.y }).ToList() };

    public string Kind => Corner ? "둥근 모서리" : (Keepout ? "금지 " : "") + Shape switch { CutoutShape.Rect => "사각형", CutoutShape.Circle => "원", _ => "다각형" };
    public override string ToString() => Shape switch
    {
        CutoutShape.Rect => $"사각형 {X2 - X1:0.###} × {Y2 - Y1:0.###} mm  ({X1:0.###}, {Y1:0.###})",
        CutoutShape.Circle => $"원 지름 {2 * R:0.###} mm  중심 ({X:0.###}, {Y:0.###})",
        _ => $"다각형 꼭짓점 {Pts.Count}개  ({Bounds().X1:0.###}, {Bounds().Y1:0.###})~({Bounds().X2:0.###}, {Bounds().Y2:0.###})",
    };

    public bool Valid => Shape switch
    {
        CutoutShape.Rect => X2 - X1 > 1e-3 && Y2 - Y1 > 1e-3,
        CutoutShape.Circle => R > 1e-3,
        _ => Pts.Count >= 3 && Math.Abs(Area()) > 1e-4,
    };

    public double Area()
    {
        switch (Shape)
        {
            case CutoutShape.Rect: return (X2 - X1) * (Y2 - Y1);
            case CutoutShape.Circle: return Math.PI * R * R;
            default:
                double a = 0;
                for (int i = 0, n = Pts.Count; i < n; i++) { var p = Pts[i]; var q = Pts[(i + 1) % n]; a += p[0] * q[1] - q[0] * p[1]; }
                return a / 2;
        }
    }

    public RectD Bounds() => Shape switch
    {
        CutoutShape.Rect => new RectD(X1, Y1, X2, Y2),
        CutoutShape.Circle => new RectD(X - R, Y - R, X + R, Y + R),
        _ => Pts.Count == 0 ? new RectD(0, 0, 0, 0) : new RectD(Pts.Min(p => p[0]), Pts.Min(p => p[1]), Pts.Max(p => p[0]), Pts.Max(p => p[1])),
    };

    /// <summary>윤곽 꼭짓점 (원은 seg 각형으로 근사). 화면·인쇄·Gerber 용</summary>
    public List<(double x, double y)> Outline(int seg = 72)
    {
        switch (Shape)
        {
            case CutoutShape.Rect: return new() { (X1, Y1), (X2, Y1), (X2, Y2), (X1, Y2) };
            case CutoutShape.Circle:
                var o = new List<(double, double)>();
                for (int i = 0; i < seg; i++) { double t = 2 * Math.PI * i / seg; o.Add((X + R * Math.Cos(t), Y + R * Math.Sin(t))); }
                return o;
            default: return Pts.Select(p => (p[0], p[1])).ToList();
        }
    }

    /// <summary>점이 컷아웃 안에 있는가</summary>
    public bool Contains(double x, double y)
    {
        switch (Shape)
        {
            case CutoutShape.Rect: return x >= X1 && x <= X2 && y >= Y1 && y <= Y2;
            case CutoutShape.Circle: return (x - X) * (x - X) + (y - Y) * (y - Y) <= R * R;
            default:
                bool inside = false;
                for (int i = 0, j = Pts.Count - 1; i < Pts.Count; j = i++)
                {
                    double xi = Pts[i][0], yi = Pts[i][1], xj = Pts[j][0], yj = Pts[j][1];
                    if ((yi > y) != (yj > y) && x < (xj - xi) * (y - yi) / (yj - yi) + xi) inside = !inside;
                }
                return inside;
        }
    }

    /// <summary>점에서 컷아웃까지 거리 (안쪽이면 0)</summary>
    public double Dist(double x, double y)
    {
        switch (Shape)
        {
            case CutoutShape.Rect:
                {
                    double dx = Math.Max(Math.Max(X1 - x, 0), x - X2), dy = Math.Max(Math.Max(Y1 - y, 0), y - Y2);
                    return Math.Sqrt(dx * dx + dy * dy);
                }
            case CutoutShape.Circle: return Math.Max(0, Math.Sqrt((x - X) * (x - X) + (y - Y) * (y - Y)) - R);
            default:
                if (Contains(x, y)) return 0;
                double d = double.MaxValue;
                for (int i = 0, n = Pts.Count; i < n; i++) { var p = Pts[i]; var q = Pts[(i + 1) % n]; d = Math.Min(d, Geom.PtSegDist(x, y, p[0], p[1], q[0], q[1])); }
                return d;
        }
    }

    /// <summary>선분(중심선)에서 컷아웃까지 거리 (걸치면 0)</summary>
    public double SegDist(double x1, double y1, double x2, double y2)
    {
        if (Shape == CutoutShape.Circle) return Math.Max(0, Geom.PtSegDist(X, Y, x1, y1, x2, y2) - R);
        if (Contains(x1, y1) || Contains(x2, y2)) return 0;
        var o = Outline(); double d = double.MaxValue;
        for (int i = 0, n = o.Count; i < n; i++)
        {
            var p = o[i]; var q = o[(i + 1) % n];
            d = Math.Min(d, Geom.SegSegDist(x1, y1, x2, y2, p.x, p.y, q.x, q.y));
        }
        return d;
    }

    /// <summary>직사각형(부품 외곽 등)에서 컷아웃까지 거리 (겹치면 0)</summary>
    public double RectDist(RectD r)
    {
        var b = Bounds();
        // 상자끼리도 멀면 바로 (상자 거리 ≤ 실제 거리)
        double bx = Math.Max(Math.Max(b.X1 - r.X2, r.X1 - b.X2), 0), by = Math.Max(Math.Max(b.Y1 - r.Y2, r.Y1 - b.Y2), 0);
        if (Shape == CutoutShape.Rect) return Math.Sqrt(bx * bx + by * by);
        if (Shape == CutoutShape.Circle)
        {
            double dx = Math.Max(Math.Max(r.X1 - X, 0), X - r.X2), dy = Math.Max(Math.Max(r.Y1 - Y, 0), Y - r.Y2);
            return Math.Max(0, Math.Sqrt(dx * dx + dy * dy) - R);
        }
        if (Pts.Count == 0) return double.MaxValue;
        if (r.Contains(Pts[0][0], Pts[0][1]) || Contains((r.X1 + r.X2) / 2, (r.Y1 + r.Y2) / 2)) return 0;
        double d = double.MaxValue;
        var e = new[] { (r.X1, r.Y1, r.X2, r.Y1), (r.X2, r.Y1, r.X2, r.Y2), (r.X2, r.Y2, r.X1, r.Y2), (r.X1, r.Y2, r.X1, r.Y1) };
        foreach (var (ax, ay, cx, cy) in e) d = Math.Min(d, SegDist(ax, ay, cx, cy));
        return d;
    }

    /// <summary>패드(동박) 외곽에서 컷아웃까지 거리 (겹치면 0)</summary>
    public double PadDist(PadWorld p)
    {
        if (p.Shape == PadShape.Circle) return Math.Max(0, Dist(p.X, p.Y) - p.W / 2);
        if (p.Shape == PadShape.Oval)
        {
            double r = Math.Min(p.W, p.H) / 2, hx = p.W / 2 - r, hy = p.H / 2 - r;
            return Math.Max(0, SegDist(p.X - hx, p.Y - hy, p.X + hx, p.Y + hy) - r);
        }
        return RectDist(new RectD(p.X - p.W / 2, p.Y - p.H / 2, p.X + p.W / 2, p.Y + p.H / 2));
    }

    public void Offset(double dx, double dy)
    {
        X1 += dx; X2 += dx; Y1 += dy; Y2 += dy; X += dx; Y += dy;
        foreach (var p in Pts) { p[0] += dx; p[1] += dy; }
        RoundAll();
    }

    public void RoundAll()
    {
        static double R4(double v) => Math.Round(v, 4);
        X1 = R4(X1); Y1 = R4(Y1); X2 = R4(X2); Y2 = R4(Y2); X = R4(X); Y = R4(Y); R = R4(R);
        foreach (var p in Pts) { p[0] = R4(p[0]); p[1] = R4(p[1]); }
    }

    public Cutout Clone() => new() { Shape = Shape, X1 = X1, Y1 = Y1, X2 = X2, Y2 = Y2, X = X, Y = Y, R = R, Keepout = Keepout, Pts = Pts.Select(p => (double[])p.Clone()).ToList() };

    // ---------- 편집 손잡이 ----------
    /// <summary>손잡이 위치 (사각형 8개: 왼위·위·오른위·오른·오른아래·아래·왼아래·왼, 원 4개: 오른·아래·왼·위 (반지름), 다각형: 꼭짓점)</summary>
    public List<(double x, double y)> Handles()
    {
        switch (Shape)
        {
            case CutoutShape.Rect:
                {
                    double xm = (X1 + X2) / 2, ym = (Y1 + Y2) / 2;
                    return new() { (X1, Y1), (xm, Y1), (X2, Y1), (X2, ym), (X2, Y2), (xm, Y2), (X1, Y2), (X1, ym) };
                }
            case CutoutShape.Circle: return new() { (X + R, Y), (X, Y + R), (X - R, Y), (X, Y - R) };
            default: return Pts.Select(p => (p[0], p[1])).ToList();
        }
    }

    /// <summary>손잡이 h 를 (x, y) 로 옮김. start = 끌기 시작 때 모양 (사각형 반대쪽 변 기준)</summary>
    public void MoveHandle(Cutout start, int h, double x, double y, double min = 0.2)
    {
        switch (Shape)
        {
            case CutoutShape.Rect:
                X1 = start.X1; Y1 = start.Y1; X2 = start.X2; Y2 = start.Y2;
                if (h is 0 or 6 or 7) X1 = Math.Min(x, X2 - min);
                if (h is 2 or 3 or 4) X2 = Math.Max(x, X1 + min);
                if (h is 0 or 1 or 2) Y1 = Math.Min(y, Y2 - min);
                if (h is 4 or 5 or 6) Y2 = Math.Max(y, Y1 + min);
                break;
            case CutoutShape.Circle:
                R = Math.Max(min / 2, Math.Sqrt((x - X) * (x - X) + (y - Y) * (y - Y)));
                break;
            default:
                if (h >= 0 && h < Pts.Count) { Pts[h][0] = x; Pts[h][1] = y; }
                break;
        }
        RoundAll();
    }

    /// <summary>다각형 변 위의 (x, y) 에 꼭짓점 넣기 (가장 가까운 변). 넣은 꼭짓점 번호</summary>
    public int InsertVertex(double x, double y)
    {
        if (Shape != CutoutShape.Polygon || Pts.Count < 2) return -1;
        int bi = 0; double bd = double.MaxValue;
        for (int i = 0, n = Pts.Count; i < n; i++)
        {
            var p = Pts[i]; var q = Pts[(i + 1) % n];
            double d = Geom.PtSegDist(x, y, p[0], p[1], q[0], q[1]);
            if (d < bd) { bd = d; bi = i; }
        }
        Pts.Insert(bi + 1, new[] { Math.Round(x, 4), Math.Round(y, 4) });
        return bi + 1;
    }

    // ---------- 보드 전체 ----------
    /// <summary>점에서 가장 가까운 컷아웃까지 거리 (컷아웃이 없거나 lim 보다 멀면 lim)</summary>
    public static double MinDist(IList<Cutout>? cs, double x, double y, double lim = double.MaxValue)
    {
        if (cs == null) return lim;
        double d = lim;
        foreach (var c in cs)
        {
            var b = c.Bounds();
            if (x < b.X1 - d || x > b.X2 + d || y < b.Y1 - d || y > b.Y2 + d) continue;
            d = Math.Min(d, c.Dist(x, y));
        }
        return d;
    }

    /// <summary>직사각형이 어떤 컷아웃과 margin 안으로 가까운가</summary>
    public static bool RectHits(IList<Cutout>? cs, RectD r, double margin)
    {
        if (cs == null) return false;
        foreach (var c in cs)
        {
            if (c.Keepout) continue;   // 금지 영역은 동박만 금지 (부품·글자는 놓을 수 있음)
            var b = c.Bounds();
            if (r.X2 + margin <= b.X1 || r.X1 - margin >= b.X2 || r.Y2 + margin <= b.Y1 || r.Y1 - margin >= b.Y2) continue;
            if (c.RectDist(r) < margin) return true;
        }
        return false;
    }

    /// <summary>다각형 꼭짓점 글: "x,y; x,y; ..." ↔ 목록</summary>
    public string PointsText() => string.Join("; ", Pts.Select(p => $"{p[0].ToString("0.####", System.Globalization.CultureInfo.InvariantCulture)},{p[1].ToString("0.####", System.Globalization.CultureInfo.InvariantCulture)}"));
    public static List<double[]>? ParsePoints(string s)
    {
        var o = new List<double[]>();
        foreach (var part in TextNorm.Ascii(s).Split(new[] { ';', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var xy = part.Split(new[] { ',', ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (xy.Length == 0) continue;
            if (xy.Length != 2) return null;
            if (!double.TryParse(xy[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var x) ||
                !double.TryParse(xy[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var y)) return null;
            o.Add(new[] { x, y });
        }
        return o.Count >= 3 ? o : null;
    }
}
