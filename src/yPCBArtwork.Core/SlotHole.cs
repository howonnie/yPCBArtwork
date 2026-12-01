// yPCBArtwork - 보드 슬롯홀 (길쭉한 구멍, 끝이 둥근 캡슐 모양)
//  두 끝 중심 (X1,Y1)-(X2,Y2) + 폭 W. 길이 0 이면 둥근 구멍
//  - 비도금(NPTH): 구멍 둘레를 보드 외곽처럼 (외곽 여유). -NPTH.DRL 에 G85 슬롯
//  - 도금(PTH): 구멍 둘레에 동박 링(Ring) — 넷 없는 동박이라 다른 동박은 클리어런스만큼 떨어짐. DRL 에 G85 슬롯
using System.Text.Json.Serialization;

namespace YPcb.Core;

public class SlotHole
{
    public double X1, Y1, X2, Y2;
    /// <summary>슬롯 폭 = 드릴(라우터) 지름 mm</summary>
    public double W = 1.0;
    /// <summary>도금 슬롯 (구멍 안쪽 도금 + 양면 동박 링)</summary>
    public bool Plated;
    /// <summary>도금 슬롯의 동박 링 폭 mm (구멍 가장자리에서 바깥으로)</summary>
    public double Ring = 0.3;

    public static SlotHole Make(double x1, double y1, double x2, double y2, double w, bool plated = false, double ring = 0.3)
    { var s = new SlotHole { X1 = x1, Y1 = y1, X2 = x2, Y2 = y2, W = w, Plated = plated, Ring = ring }; s.RoundAll(); return s; }

    /// <summary>가운데 (X, Y), 전체 길이 L (끝~끝, 둥근 끝 포함), 폭 W, 각도 deg (0 = 가로, 90 = 세로)</summary>
    public static SlotHole FromCenter(double x, double y, double len, double w, double deg, bool plated = false, double ring = 0.3)
    {
        double half = Math.Max(0, len - w) / 2, a = deg * Math.PI / 180;
        return Make(x - half * Math.Cos(a), y - half * Math.Sin(a), x + half * Math.Cos(a), y + half * Math.Sin(a), w, plated, ring);
    }

    [JsonIgnore] public double Cx => (X1 + X2) / 2;
    [JsonIgnore] public double Cy => (Y1 + Y2) / 2;
    /// <summary>중심선 길이 (두 끝 중심 사이)</summary>
    [JsonIgnore] public double Span => Math.Sqrt((X2 - X1) * (X2 - X1) + (Y2 - Y1) * (Y2 - Y1));
    /// <summary>전체 길이 (끝~끝)</summary>
    [JsonIgnore] public double Length => Span + W;
    [JsonIgnore] public double Angle => Span < 1e-9 ? 0 : Math.Round(Math.Atan2(Y2 - Y1, X2 - X1) * 180 / Math.PI, 3);
    [JsonIgnore] public bool IsRound => Span < 1e-6;
    /// <summary>바깥 반지름: 도금이면 링 바깥, 아니면 구멍</summary>
    [JsonIgnore] public double OuterR => W / 2 + (Plated ? Math.Max(0, Ring) : 0);
    public bool Valid => W > 0.05;

    public override string ToString() => (Plated ? "도금 " : "비도금 ") + (IsRound ? $"둥근 구멍 ⌀{W:0.###}" : $"슬롯 {W:0.###} × {Length:0.###} mm, {Angle:0.#}°") + $"  중심 ({Cx:0.###}, {Cy:0.###})";

    /// <summary>점에서 중심선까지 거리</summary>
    public double CenterDist(double x, double y) => Geom.PtSegDist(x, y, X1, Y1, X2, Y2);
    /// <summary>점에서 구멍 가장자리까지 (안쪽이면 0)</summary>
    public double HoleDist(double x, double y) => Math.Max(0, CenterDist(x, y) - W / 2);
    /// <summary>점에서 바깥(도금 링 또는 구멍) 가장자리까지 (안쪽이면 0)</summary>
    public double OuterDist(double x, double y) => Math.Max(0, CenterDist(x, y) - OuterR);

    /// <summary>선분 ↔ 중심선 거리</summary>
    public double SegCenterDist(double x1, double y1, double x2, double y2) => Geom.SegSegDist(x1, y1, x2, y2, X1, Y1, X2, Y2);

    /// <summary>직사각형 ↔ 중심선 거리 (걸치면 0)</summary>
    public double RectCenterDist(RectD r)
    {
        if (r.Contains(X1, Y1) || r.Contains(X2, Y2)) return 0;
        double d = double.MaxValue;
        foreach (var (ax, ay, bx, by) in new[] { (r.X1, r.Y1, r.X2, r.Y1), (r.X2, r.Y1, r.X2, r.Y2), (r.X2, r.Y2, r.X1, r.Y2), (r.X1, r.Y2, r.X1, r.Y1) })
            d = Math.Min(d, SegCenterDist(ax, ay, bx, by));
        return d;
    }

    /// <summary>패드 동박 ↔ 중심선 거리 (패드 안이면 0 이하)</summary>
    public double PadCenterDist(PadWorld p) => Geom.PadSegDist(p, X1, Y1, X2, Y2);

    public RectD Bounds(double grow = 0)
    {
        double r = OuterR + grow;
        return new RectD(Math.Min(X1, X2) - r, Math.Min(Y1, Y2) - r, Math.Max(X1, X2) + r, Math.Max(Y1, Y2) + r);
    }

    public void Offset(double dx, double dy) { X1 += dx; X2 += dx; Y1 += dy; Y2 += dy; RoundAll(); }
    public void RoundAll()
    {
        static double R4(double v) => Math.Round(v, 4);
        X1 = R4(X1); Y1 = R4(Y1); X2 = R4(X2); Y2 = R4(Y2); W = R4(W); Ring = R4(Ring);
    }
    public SlotHole Clone() => (SlotHole)MemberwiseClone();

    /// <summary>가운데·길이·각도로 다시 정함 (폭은 W 그대로)</summary>
    public void SetCenter(double x, double y, double len, double deg)
    {
        var n = FromCenter(x, y, len, W, deg);
        X1 = n.X1; Y1 = n.Y1; X2 = n.X2; Y2 = n.Y2;
    }

    // ---------- 보드 전체 ----------
    /// <summary>비도금 구멍 가장자리까지 가장 가까운 거리 (외곽 여유 판정용, 없거나 lim 보다 멀면 lim)</summary>
    public static double MinNpthDist(IList<SlotHole>? ss, double x, double y, double lim)
    {
        if (ss == null) return lim;
        double d = lim;
        foreach (var s in ss)
        {
            if (s.Plated) continue;
            var b = s.Bounds();
            if (x < b.X1 - d || x > b.X2 + d || y < b.Y1 - d || y > b.Y2 + d) continue;
            d = Math.Min(d, s.HoleDist(x, y));
        }
        return d;
    }

    /// <summary>직사각형(부품 외곽 등)이 어떤 슬롯 바깥과 margin 안으로 가까운가</summary>
    public static bool RectHits(IList<SlotHole>? ss, RectD r, double margin)
    {
        if (ss == null) return false;
        foreach (var s in ss)
        {
            var b = s.Bounds(margin);
            if (r.X2 <= b.X1 || r.X1 >= b.X2 || r.Y2 <= b.Y1 || r.Y1 >= b.Y2) continue;
            if (s.RectCenterDist(r) - s.OuterR < margin) return true;
        }
        return false;
    }
}
