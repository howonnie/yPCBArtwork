// yPCBArtwork - 부품 레퍼런스(R1, U3 …) 실크 글자: 위치·모양, 자동 위치 잡기
//  배치·배선이 끝난 뒤 글자가 다른 부품·패드·비아·다른 글자에 가리지 않는 자리를 찾아 옮김
namespace YPcb.Core;

public static class RefText
{
    public const double DefaultH = 1.0;
    public static double Width(string s, double h) => s.Length == 0 ? 0 : s.Length * h * 0.85 - h * 0.25;
    public static double H(Component c) => c.RefH > 0 ? c.RefH : DefaultH;

    /// <summary>글자 가운데 (보드 좌표), 글자 폭·높이, 방향</summary>
    public static (double x, double y, double w, double h, int rot) Box(Component c)
    {
        double h = H(c), w = Width(c.Ref, h);
        if (c.RefDx is double dx && c.RefDy is double dy)
        {
            var (ox, oy) = Board.Xf(c, dx, dy);
            return (c.X + ox, c.Y + oy, w, h, c.RefRot);
        }
        var cy = Board.Courtyard(c);
        return (cy.X1 + w / 2, cy.Y1 - 0.6 - h / 2, w, h, 0);
    }

    static RectD RectOf(double x, double y, double w, double h, int rot) =>
        ((rot % 180) + 180) % 180 == 90 ? new RectD(x - h / 2, y - w / 2, x + h / 2, y + w / 2) : new RectD(x - w / 2, y - h / 2, x + w / 2, y + h / 2);
    public static RectD Rect(Component c) { var (x, y, w, h, r) = Box(c); return RectOf(x, y, w, h, r); }

    /// <summary>글자 선분 (실크 거버·인쇄·화면 공통)</summary>
    public static IEnumerable<double[]> Segments(Component c)
    {
        var (x, y, w, h, r) = Box(c);
        var segs = Segs(c.Ref, x, y, h, r);
        // BOTTOM 부품 글자는 아래에서 보고 읽도록 좌우 거울
        return c.Bottom ? segs.Select(s => new[] { 2 * x - s[0], s[1], 2 * x - s[2], s[3] }) : segs;
    }

    /// <summary>가운데 (x, y), 높이 h, 회전 rot(0/90/180/270, 90 = 아래에서 위로 읽음) 글자의 선분</summary>
    public static IEnumerable<double[]> Segs(string text, double x, double y, double h, int rot)
    {
        double w = Width(text, h);
        rot = ((rot % 360) + 360) % 360;
        (double, double) R(double px, double py)
        {
            double dx = px - x, dy = py - y;
            return rot switch { 90 => (x + dy, y - dx), 180 => (x - dx, y - dy), 270 => (x - dy, y + dx), _ => (px, py) };
        }
        foreach (var s in Gerber.TextSegments(text, x - w / 2, y + h / 2, h))
        {
            var (ax, ay) = R(s[0], s[1]); var (bx, by) = R(s[2], s[3]);
            yield return new[] { ax, ay, bx, by };
        }
    }
    /// <summary>글자 둘레 사각형</summary>
    public static RectD TextRect(string text, double x, double y, double h, int rot)
    {
        double w = Width(text, h);
        return ((rot % 180) + 180) % 180 == 90 ? new RectD(x - h / 2, y - w / 2, x + h / 2, y + w / 2) : new RectD(x - w / 2, y - h / 2, x + w / 2, y + h / 2);
    }
    public static RectD Rect(SilkText t) => TextRect(t.Text, t.X, t.Y, t.H, t.Rot);
    public static IEnumerable<double[]> Segments(SilkText t)
    {
        var segs = Segs(t.Text, t.X, t.Y, t.H, t.Rot);
        return t.Bottom ? segs.Select(s => new[] { 2 * t.X - s[0], s[1], 2 * t.X - s[2], s[3] }) : segs;
    }
    /// <summary>실크 글자 선 굵기 (글자가 크면 굵게)</summary>
    public static double StrokeW(double h) => Math.Max(0.15, Math.Round(h * 0.12, 3));

    /// <summary>글자 가운데를 보드 좌표 (wx, wy) 에 놓음</summary>
    public static void SetWorld(Component c, double wx, double wy, int? rot = null, double? h = null)
    {
        var (lx, ly) = Board.InvXf(c, wx - c.X, wy - c.Y);
        c.RefDx = Math.Round(lx, 4); c.RefDy = Math.Round(ly, 4);
        if (rot != null) c.RefRot = rot.Value;
        if (h != null) c.RefH = Math.Abs(h.Value - DefaultH) < 1e-9 ? 0 : h.Value;
    }
    public static void Reset(Component c) { c.RefDx = c.RefDy = null; c.RefRot = 0; c.RefH = 0; }

    public class Options
    {
        public double H = DefaultH;          // 글자 높이
        public double MinH = 0.7;            // 자리가 없으면 이 높이까지 줄여 봄
        public bool AllowVertical = true;    // 세로 글자 허용
        public bool AllowInside = true;      // 바깥에 자리가 없으면 자기 부품 위 (패드는 피함)
        public double PadClear = 0.2, LabelGap = 0.25, EdgeClear = 0.3;
    }
    public class Result
    {
        public int Outside, Inside, Vertical, Shrunk;
        public List<string> Failed = new();
        public override string ToString() =>
            $"바깥 {Outside}개, 부품 위 {Inside}개 (세로 {Vertical}, 작게 {Shrunk})" + (Failed.Count > 0 ? $", 자리 없음 {Failed.Count}개: " + string.Join(", ", Failed.Take(15)) : "");
    }

    // ---- 간단한 격자 색인 ----
    sealed class Index<T>
    {
        const double Cell = 2.0;
        readonly Dictionary<(int, int), List<(RectD r, T v)>> map = new();
        static int C(double v) => (int)Math.Floor(v / Cell);
        public void Add(RectD r, T v)
        {
            for (int i = C(r.X1); i <= C(r.X2); i++) for (int j = C(r.Y1); j <= C(r.Y2); j++)
            { if (!map.TryGetValue((i, j), out var l)) map[(i, j)] = l = new(); l.Add((r, v)); }
        }
        public IEnumerable<(RectD r, T v)> Query(RectD q)
        {
            HashSet<object>? seen = null;
            for (int i = C(q.X1); i <= C(q.X2); i++) for (int j = C(q.Y1); j <= C(q.Y2); j++)
                if (map.TryGetValue((i, j), out var l))
                    foreach (var e in l)
                        if (Ov(e.r, q) && (seen ??= new()).Add(e)) yield return e;
        }
    }
    static bool Ov(RectD a, RectD b) => a.X1 < b.X2 && b.X1 < a.X2 && a.Y1 < b.Y2 && b.Y1 < a.Y2;
    static RectD Inf(RectD r, double d) => new(r.X1 - d, r.Y1 - d, r.X2 + d, r.Y2 + d);

    /// <summary>선분(폭 w)이 사각형과 닿는지 (Liang–Barsky)</summary>
    static bool SegHits(Track t, RectD r0)
    {
        var r = Inf(r0, t.W / 2);
        double x0 = t.X1, y0 = t.Y1, dx = t.X2 - x0, dy = t.Y2 - y0, u0 = 0, u1 = 1;
        foreach (var (p, q) in new[] { (-dx, x0 - r.X1), (dx, r.X2 - x0), (-dy, y0 - r.Y1), (dy, r.Y2 - y0) })
        {
            if (Math.Abs(p) < 1e-12) { if (q < 0) return false; continue; }
            double u = q / p;
            if (p < 0) { if (u > u1) return false; if (u > u0) u0 = u; }
            else { if (u < u0) return false; if (u < u1) u1 = u; }
        }
        return true;
    }

    /// <summary>
    /// 레퍼런스 자동 위치. only = 이 부품들만 (null = 전부). 나머지 부품의 글자는 그대로 두고 피함.
    /// 단단히 피함: 다른 부품 외곽, 모든 패드, 비아, 다른 글자, 보드 가장자리.  덜 피함(비용): 배선, 자기 부품 위
    /// </summary>
    public static Result AutoPlace(Board b, IEnumerable<int>? only = null, Options? o = null)
    {
        o ??= new Options();
        var res = new Result();
        var todo = (only ?? Enumerable.Range(0, b.Components.Count)).Where(i => i >= 0 && i < b.Components.Count && b.Components[i].Ref != "").Distinct().ToList();
        var todoSet = todo.ToHashSet();
        // 고정 장애물: (사각형, 주인 부품, 종류 0 = 외곽, 1 = 패드/비아, 2 = 글자)
        var hard = new Index<(int owner, int kind)>();
        for (int i = 0; i < b.Components.Count; i++)
        {
            var c = b.Components[i];
            hard.Add(Inf(Board.Courtyard(c), 0.05), (i, 0));
            if (!todoSet.Contains(i) && c.Ref != "") hard.Add(Inf(Rect(c), o.LabelGap), (i, 2));
        }
        foreach (var p in b.AllPads())
        {
            double hw = p.W / 2, hh = p.H / 2;
            if (p.Drill > 0) { hw = Math.Max(hw, p.Drill / 2); hh = Math.Max(hh, p.Drill / 2); }
            hard.Add(new RectD(p.X - hw - o.PadClear, p.Y - hh - o.PadClear, p.X + hw + o.PadClear, p.Y + hh + o.PadClear), (p.CompIndex, 1));
        }
        foreach (var st in b.Texts) hard.Add(Inf(Rect(st), o.LabelGap), (-1, 2));   // 실크 글자도 피함
        foreach (var v in b.Vias) { double r = v.D / 2 + o.PadClear; hard.Add(new RectD(v.X - r, v.Y - r, v.X + r, v.Y + r), (-1, 1)); }
        var tracks = new Index<Track>();
        foreach (var t in b.Tracks) tracks.Add(new RectD(Math.Min(t.X1, t.X2) - t.W / 2, Math.Min(t.Y1, t.Y2) - t.W / 2, Math.Max(t.X1, t.X2) + t.W / 2, Math.Max(t.Y1, t.Y2) + t.W / 2), t);

        double E = o.EdgeClear;
        bool Free(int ci, RectD r)
        {
            if (r.X1 < E || r.Y1 < E || r.X2 > b.Width - E || r.Y2 > b.Height - E) return false;
            if (Cutout.RectHits(b.Cutouts, r, E)) return false;   // 컷아웃 위·가장자리에는 글자 안 놓음
            if (SlotHole.RectHits(b.Slots, r, E)) return false;   // 슬롯홀도
            foreach (var (_, (owner, kind)) in hard.Query(r))
                if (!(kind == 0 && owner == ci)) return false;   // 자기 부품 외곽 위는 허용 (비용)
            return true;
        }
        double Cost(int ci, RectD r, RectD cy)
        {
            double k = 0;
            foreach (var (_, t) in tracks.Query(r)) if (SegHits(t, r)) k += 1.5;
            if (Ov(r, cy)) k += 8;
            return k;
        }
        // 후보: 부품 외곽 둘레 (위·오른쪽·아래·왼쪽 × 정렬 × 간격), 세로, 부품 위 가운데
        IEnumerable<(double x, double y, int rot, double cost)> Cands(Component c, double h)
        {
            var cy = Board.Courtyard(c); double w = Width(c.Ref, h), mx = (cy.X1 + cy.X2) / 2, my = (cy.Y1 + cy.Y2) / 2;
            var gaps = new[] { 0.15, 0.5, 1.0, 1.6 };
            foreach (int rot in o.AllowVertical ? new[] { 0, 90 } : new[] { 0 })
            {
                double bw = rot == 0 ? w : h, bh = rot == 0 ? h : w, rc = rot == 0 ? 0 : 1.2;
                for (int gi = 0; gi < gaps.Length; gi++)
                {
                    double g = gaps[gi], gc = gi * 0.8 + rc;
                    var xs = new[] { (cy.X1 + bw / 2, 0.0), (mx, 0.15), (cy.X2 - bw / 2, 0.3) };
                    var ys = new[] { (my, 0.0), (cy.Y1 + bh / 2, 0.15), (cy.Y2 - bh / 2, 0.3) };
                    foreach (var (x, ac) in xs) yield return (x, cy.Y1 - g - bh / 2, rot, gc + ac);           // 위
                    foreach (var (y, ac) in ys) yield return (cy.X2 + g + bw / 2, y, rot, gc + ac + 0.3);      // 오른쪽
                    foreach (var (x, ac) in xs) yield return (x, cy.Y2 + g + bh / 2, rot, gc + ac + 0.4);      // 아래
                    foreach (var (y, ac) in ys) yield return (cy.X1 - g - bw / 2, y, rot, gc + ac + 0.5);      // 왼쪽
                }
                if (o.AllowInside) yield return (mx, my, rot, rc);
            }
        }
        // 놓을 곳이 적은 부품부터
        int Options(int ci) { var c = b.Components[ci]; return Cands(c, o.H).Count(k => Free(ci, RectOf(k.x, k.y, Width(c.Ref, o.H), o.H, k.rot))); }
        foreach (int ci in todo.OrderBy(Options).ToList())
        {
            var c = b.Components[ci]; var cy = Board.Courtyard(c);
            (double x, double y, int rot, double h, double cost)? best = null;
            var hs = new List<double> { o.H };
            for (double hh = o.H - 0.1; hh > o.MinH + 1e-9; hh -= 0.1) hs.Add(Math.Round(hh, 3));
            if (o.MinH < o.H) hs.Add(o.MinH);
            foreach (double h in hs)
            {
                if (best != null) break;
                double w = Width(c.Ref, h), hc = (o.H - h) * 30;
                foreach (var (x, y, rot, cost0) in Cands(c, h))
                {
                    var r = RectOf(x, y, w, h, rot);
                    if (best != null && cost0 + hc >= best.Value.cost) continue;
                    if (!Free(ci, r)) continue;
                    double cost = cost0 + hc + Cost(ci, r, cy);
                    if (best == null || cost < best.Value.cost) best = (x, y, rot, h, cost);
                }
            }
            if (best is not { } bb)
            {
                res.Failed.Add(c.Ref);
                hard.Add(Inf(Rect(c), o.LabelGap), (ci, 2));   // 그대로 두고 다른 글자가 피하게
                continue;
            }
            SetWorld(c, bb.x, bb.y, bb.rot, bb.h);
            var fr = Rect(c);
            hard.Add(Inf(fr, o.LabelGap), (ci, 2));
            if (Ov(fr, cy)) res.Inside++; else res.Outside++;
            if (bb.rot == 90) res.Vertical++;
            if (bb.h < o.H - 1e-9) res.Shrunk++;
        }
        return res;
    }
}
