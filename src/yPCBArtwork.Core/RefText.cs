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

    /// <summary>
    /// 부품 몸체 (보드 좌표): 풋프린트 실크 외곽선 + 패드를 감싼 사각형, 코트야드 안으로 자름.
    /// 코트야드는 여유가 넉넉해서(2012 칩 4.5 x 2.8) 번호 글자가 부품에서 멀어지므로, 글자 자리는 몸체 기준으로 잡음 (v0.19.3)
    /// </summary>
    public static RectD Body(Component c)
    {
        var cy = Board.Courtyard(c);
        double x1 = double.MaxValue, y1 = double.MaxValue, x2 = double.MinValue, y2 = double.MinValue;
        void P(double lx, double ly)
        {
            var (ox, oy) = Board.Xf(c, lx, ly); double x = c.X + ox, y = c.Y + oy;
            if (x < cy.X1 - 0.5 || x > cy.X2 + 0.5 || y < cy.Y1 - 0.5 || y > cy.Y2 + 0.5) return;   // 코트야드 밖 엉뚱한 실크는 무시
            x1 = Math.Min(x1, x); y1 = Math.Min(y1, y); x2 = Math.Max(x2, x); y2 = Math.Max(y2, y);
        }
        foreach (var l in c.Fp.SilkLines()) { P(l[0], l[1]); P(l[2], l[3]); }
        foreach (var p in c.Fp.Pads) { double hw = Math.Max(p.W, p.Drill) / 2, hh = Math.Max(p.H, p.Drill) / 2; P(p.X - hw, p.Y - hh); P(p.X + hw, p.Y + hh); }
        if (x1 > x2) return cy;
        return new RectD(Math.Max(x1, cy.X1), Math.Max(y1, cy.Y1), Math.Min(x2, cy.X2), Math.Min(y2, cy.Y2));
    }

    /// <summary>부품 실크 선 (보드 좌표, 코트야드 밖으로 멀리 나간 선은 뺌)</summary>
    public static IEnumerable<double[]> SilkWorld(Component c)
    {
        var cy = Inf(Board.Courtyard(c), 0.5);
        foreach (var l in c.Fp.SilkLines())
        {
            var (ax, ay) = Board.Xf(c, l[0], l[1]); var (bx, by) = Board.Xf(c, l[2], l[3]);
            var q = new[] { c.X + ax, c.Y + ay, c.X + bx, c.Y + by };
            bool inA = q[0] >= cy.X1 && q[0] <= cy.X2 && q[1] >= cy.Y1 && q[1] <= cy.Y2, inB = q[2] >= cy.X1 && q[2] <= cy.X2 && q[3] >= cy.Y1 && q[3] <= cy.Y2;
            if (inA || inB) yield return q;
        }
    }
    public const double SilkLineW = 0.15;
    /// <summary>글자 사각형이 실크 선(폭 0.15 + 여유 clr)과 닿는지</summary>
    public static bool HitsSilk(double[] l, RectD r, double clr) =>
        SegHits(new Track { X1 = l[0], Y1 = l[1], X2 = l[2], Y2 = l[3], W = SilkLineW + 2 * clr }, r);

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
        public double FloorH = 0.6;          // 그래도 자리가 없으면 이 높이까지 (마지막 단계)
        public double PadClear = 0.2, LabelGap = 0.25, EdgeClear = 0.3;
        public double SilkClear = 0.05, HoleClear = 0.3;   // 실크 선과 여유, 구멍(드릴)과 여유 (v0.19.3)
    }
    public class Result
    {
        public int Outside, Inside, Vertical, Shrunk, OverOther, Far, MovedIn;
        public List<string> Failed = new();
        public override string ToString() =>
            $"바깥 {Outside}개, 부품 위 {Inside}개 (세로 {Vertical}, 작게 {Shrunk}"
            + (OverOther > 0 ? $", 이웃 부품 외곽 위 {OverOther}" : "") + (Far > 0 ? $", 멀리 {Far}" : "") + ")"
            + (MovedIn > 0 ? $", 보드 밖 → 안 {MovedIn}개" : "") + (Failed.Count > 0 ? $", 자리 없음 {Failed.Count}개: " + string.Join(", ", Failed.Take(15)) : "");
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
    static double RDist(RectD a, RectD c) { double dx = Math.Max(0, Math.Max(c.X1 - a.X2, a.X1 - c.X2)), dy = Math.Max(0, Math.Max(c.Y1 - a.Y2, a.Y1 - c.Y2)); return Math.Sqrt(dx * dx + dy * dy); }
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
            hard.Add(Inf(Body(c), 0.05), (i, 0));   // 몸체 (실크 외곽 + 패드) — v0.19.3 전에는 코트야드
            if (!todoSet.Contains(i) && c.Ref != "") hard.Add(Inf(Rect(c), o.LabelGap), (i, 2));
        }
        foreach (var p in b.AllPads())
        {
            double hw = p.W / 2, hh = p.H / 2;
            if (p.Drill > 0) { hw = Math.Max(hw, p.Drill / 2); hh = Math.Max(hh, p.Drill / 2); }
            hard.Add(new RectD(p.X - hw - o.PadClear, p.Y - hh - o.PadClear, p.X + hw + o.PadClear, p.Y + hh + o.PadClear), (p.CompIndex, 1));
            if (p.Drill > 0) { double dr = p.Drill / 2 + o.HoleClear; hard.Add(new RectD(p.X - dr, p.Y - dr, p.X + dr, p.Y + dr), (p.CompIndex, 1)); }
        }
        foreach (var st in b.Texts) hard.Add(Inf(Rect(st), o.LabelGap), (-1, 2));   // 실크 글자도 피함
        foreach (var v in b.Vias) { double r = v.D / 2 + o.PadClear; hard.Add(new RectD(v.X - r, v.Y - r, v.X + r, v.Y + r), (-1, 1)); }
        var silk = new Index<(double[] l, bool bottom)>();   // 모든 부품의 실크 선 (자기 부품 선도 피함, 같은 면만)
        foreach (var c in b.Components)
            foreach (var l in SilkWorld(c))
                silk.Add(new RectD(Math.Min(l[0], l[2]), Math.Min(l[1], l[3]), Math.Max(l[0], l[2]), Math.Max(l[1], l[3])), (l, c.Bottom));
        bool OnSilk(RectD r, bool bottom) { foreach (var (_, (l, bt)) in silk.Query(Inf(r, o.SilkClear + SilkLineW))) if (bt == bottom && HitsSilk(l, r, o.SilkClear)) return true; return false; }
        var bodies = new Index<int>();
        for (int i = 0; i < b.Components.Count; i++) if (b.Components[i].Ref != "") bodies.Add(Body(b.Components[i]), i);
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
            return !OnSilk(r, b.Components[ci].Bottom);
        }
        double Cost(int ci, RectD r, RectD cy)
        {
            double k = 0;
            foreach (var (_, t) in tracks.Query(r)) if (SegHits(t, r)) k += 1.5;
            if (Ov(r, cy)) k += 8;
            // v0.19.3: 다른 부품 몸체가 자기 몸체보다 더 가까우면 어느 부품 번호인지 헷갈림 → 비용
            double own = RDist(r, cy);
            foreach (var (br, oi) in bodies.Query(Inf(r, own + 0.01)))
                if (oi != ci && b.Components[oi].Bottom == b.Components[ci].Bottom && RDist(r, br) < own - 0.05) { k += 6 + 4 * (own - RDist(r, br)); break; }
            return k;
        }
        // 후보: 부품 외곽 둘레 (위·오른쪽·아래·왼쪽 × 정렬 × 간격), 세로
        IEnumerable<(double x, double y, int rot, double cost)> Outside(Component c, double h)
        {
            var cy = Body(c); double w = Width(c.Ref, h), mx = (cy.X1 + cy.X2) / 2, my = (cy.Y1 + cy.Y2) / 2;
            var gaps = Enumerable.Range(2, 19).Select(k => k * 0.05).Concat(new[] { 1.3, 1.6, 2.0, 2.5, 3.0 }).ToArray();   // 0.1~1.0 은 0.05 간격 (좁은 틈에도 들어가게)
            foreach (int rot in o.AllowVertical ? new[] { 0, 90 } : new[] { 0 })
            {
                double bw = rot == 0 ? w : h, bh = rot == 0 ? h : w, rc = rot == 0 ? 0 : 1.2;
                for (int gi = 0; gi < gaps.Length; gi++)
                {
                    double g = gaps[gi], gc = g * 1.6 + rc;
                    var xs = new[] { (cy.X1 + bw / 2, 0.0), (mx, 0.15), (cy.X2 - bw / 2, 0.3) };
                    var ys = new[] { (my, 0.0), (cy.Y1 + bh / 2, 0.15), (cy.Y2 - bh / 2, 0.3) };
                    foreach (var (x, ac) in xs) yield return (x, cy.Y1 - g - bh / 2, rot, gc + ac);           // 위
                    foreach (var (y, ac) in ys) yield return (cy.X2 + g + bw / 2, y, rot, gc + ac + 0.3);      // 오른쪽
                    foreach (var (x, ac) in xs) yield return (x, cy.Y2 + g + bh / 2, rot, gc + ac + 0.4);      // 아래
                    foreach (var (y, ac) in ys) yield return (cy.X1 - g - bw / 2, y, rot, gc + ac + 0.5);      // 왼쪽
                }
            }
        }
        // 부품 위 (가운데부터, 패드 사이 빈 곳)
        IEnumerable<(double x, double y, int rot, double cost)> Inside(Component c, double h)
        {
            var cy = Body(c); double mx = (cy.X1 + cy.X2) / 2, my = (cy.Y1 + cy.Y2) / 2;
            foreach (int rot in o.AllowVertical ? new[] { 0, 90 } : new[] { 0 })
            {
                double rc = rot == 0 ? 0 : 1.2;
                for (double dy = 0; dy <= (cy.Y2 - cy.Y1) / 2 + 1e-9; dy += 0.25)
                    for (double dx = 0; dx <= (cy.X2 - cy.X1) / 2 + 1e-9; dx += 0.25)
                        foreach (var (sx, sy) in new[] { (1, 1), (-1, 1), (1, -1), (-1, -1) })
                        {
                            if ((dx == 0 && sx < 0) || (dy == 0 && sy < 0)) continue;
                            yield return (mx + sx * dx, my + sy * dy, rot, rc + (dx + dy) * 0.5);
                        }
            }
        }
        // 마지막 수단: 부품 둘레를 넓게 (보드 안, 다른 글자와 안 겹치게)
        IEnumerable<(double x, double y, int rot, double cost)> Far(Component c, double h)
        {
            var cy = Body(c); double mx = (cy.X1 + cy.X2) / 2, my = (cy.Y1 + cy.Y2) / 2;
            double R = Math.Max(b.Width, b.Height);
            for (double d = 0; d <= R; d += 0.5)
                foreach (int rot in o.AllowVertical ? new[] { 0, 90 } : new[] { 0 })
                    for (double t = -d; t <= d + 1e-9; t += 0.5)
                        foreach (var (x, y) in new[] { (mx + t, cy.Y1 - d), (cy.X2 + d, my + t), (mx + t, cy.Y2 + d), (cy.X1 - d, my + t) })
                            yield return (x, y, rot, d + (rot == 0 ? 0 : 0.6) + Math.Abs(t) * 0.3);
        }
        // relax 0 = 단단히, 1 = 다른 부품 외곽 위 허용, 2 = 패드·비아 위도 허용 (글자끼리·보드 밖·컷아웃은 끝까지 피함)
        bool FreeR(int ci, RectD r, int relax)
        {
            if (relax == 0) return Free(ci, r);
            if (r.X1 < E || r.Y1 < E || r.X2 > b.Width - E || r.Y2 > b.Height - E) return false;
            if (Cutout.RectHits(b.Cutouts, r, E) || SlotHole.RectHits(b.Slots, r, E)) return false;
            foreach (var (_, (owner, kind)) in hard.Query(r))
                if (kind == 2 || (kind == 1 && relax < 2)) return false;
            return relax >= 2 || !OnSilk(r, b.Components[ci].Bottom);
        }
        double CostR(int ci, RectD r, RectD cy, int relax)
        {
            double k = Cost(ci, r, cy);
            if (relax >= 1) foreach (var (_, (owner, kind)) in hard.Query(r)) { if (kind == 0 && owner != ci) k += 6; else if (kind == 1) k += 20; }
            return k;
        }
        List<double> Heights(double lo)
        {
            var hs = new List<double> { o.H };
            for (double hh = o.H - 0.1; hh > lo + 1e-9; hh -= 0.1) hs.Add(Math.Round(hh, 3));
            if (lo < o.H) hs.Add(lo);
            return hs;
        }
        double floorH = Math.Min(o.MinH, o.FloorH);
        // 단계: 바깥(단단히) → 바깥(남의 부품 외곽 위) → 자기 부품 위 → 더 작게 바깥 → 넓게 찾기
        // v0.19.3: 바깥(단단히)은 마지막 높이(FloorH)까지 먼저 — 남의 부품 몸체 위(가려짐)보다 작은 글자가 나음
        var stages = new List<(Func<Component, double, IEnumerable<(double x, double y, int rot, double cost)>> gen, int relax, double lo, int kind)>
        {
            (Outside, 0, floorH, 0), (Outside, 1, o.MinH, 1),
        };
        if (o.AllowInside) stages.Add((Inside, 0, o.MinH, 2));
        if (floorH < o.MinH - 1e-9) stages.Add((Outside, 1, floorH, 1));
        stages.Add((Far, 1, floorH, 3)); stages.Add((Far, 2, floorH, 3));

        // 놓을 곳이 적은 부품부터
        int Options(int ci) { var c = b.Components[ci]; var bd = Body(c); return Outside(c, o.H).Count(k => { var r = RectOf(k.x, k.y, Width(c.Ref, o.H), o.H, k.rot); return !Ov(r, bd) && Free(ci, r); }); }
        foreach (int ci in todo.OrderBy(Options).ToList())
        {
            var c = b.Components[ci]; var cy = Body(c);
            var before = Rect(c);
            bool wasOut = before.X1 < 0 || before.Y1 < 0 || before.X2 > b.Width || before.Y2 > b.Height;
            (double x, double y, int rot, double h, double cost, int kind)? best = null;
            foreach (var (gen, relax, lo, kind) in stages)
            {
                foreach (double h in Heights(lo))
                {
                    if (best != null) break;
                    double w = Width(c.Ref, h), hc = (o.H - h) * 30;
                    int seen = 0;
                    foreach (var (x, y, rot, cost0) in gen(c, h))
                    {
                        if (kind == 3 && best != null && (cost0 - 0.6) / 1.3 > best.Value.cost) break;   // 더 먼 고리는 볼 필요 없음
                        if (kind == 3 && ++seen > 60000) break;
                        var r = Inf(RectOf(x, y, w, h, rot), StrokeW(h) / 2);   // 획 굵기까지 (v0.19.3)
                        if (best != null && cost0 + hc >= best.Value.cost) continue;
                        if (!FreeR(ci, r, relax)) continue;
                        if (kind != 2 && Ov(r, cy)) continue;   // 바깥 단계에서는 자기 부품 위 안 됨
                        double cost = cost0 + hc + CostR(ci, r, cy, relax);
                        if (best == null || cost < best.Value.cost) best = (x, y, rot, h, cost, kind);
                    }
                }
                if (best != null) break;
            }
            if (best is not { } bb)
            {
                // 그래도 없으면 보드 안으로만 끌어들임
                if (wasOut)
                {
                    var (x, y, w, h, rot) = Box(c); var r = RectOf(x, y, w, h, rot);
                    double nx = x + Math.Max(0, E - r.X1) - Math.Max(0, r.X2 - (b.Width - E));
                    double ny = y + Math.Max(0, E - r.Y1) - Math.Max(0, r.Y2 - (b.Height - E));
                    SetWorld(c, nx, ny, rot, h); res.MovedIn++;
                }
                res.Failed.Add(c.Ref);
                hard.Add(Inf(Rect(c), o.LabelGap), (ci, 2));   // 그대로 두고 다른 글자가 피하게
                continue;
            }
            SetWorld(c, bb.x, bb.y, bb.rot, bb.h);
            var fr = Rect(c);
            hard.Add(Inf(fr, o.LabelGap), (ci, 2));
            if (Ov(fr, cy)) res.Inside++; else res.Outside++;
            if (bb.kind == 1) res.OverOther++;
            if (bb.kind == 3) res.Far++;
            if (wasOut) res.MovedIn++;
            if (bb.rot == 90) res.Vertical++;
            if (bb.h < o.H - 1e-9) res.Shrunk++;
        }
        return res;
    }

    /// <summary>번호 글자 문제 종류</summary>
    [Flags] public enum Issue { None = 0, OffBoard = 1, OverLabel = 2, OverPad = 4, InBody = 8, OverSilk = 16 }

    /// <summary>
    /// 마무리 검사: 부품 번호 글자가 보드 밖(가장자리·컷아웃·슬롯홀 포함), 다른 번호/실크 글자와 겹침, 패드·비아 위, 자기 부품 몸체 안인지.
    /// 문제 있는 부품 번호 → 문제 종류
    /// </summary>
    public static Dictionary<int, Issue> Check(Board b)
    {
        var res = new Dictionary<int, Issue>();
        var rects = new List<(int ci, RectD r)>();
        for (int i = 0; i < b.Components.Count; i++) if (b.Components[i].Ref != "") rects.Add((i, Rect(b.Components[i])));
        var pads = b.AllPads();
        void Add(int ci, Issue f) => res[ci] = (res.TryGetValue(ci, out var v) ? v : Issue.None) | f;
        foreach (var (ci, r0) in rects)
        {
            var r = Inf(r0, StrokeW(H(b.Components[ci])) / 2);   // 획 굵기까지 (v0.19.3)
            if (r.X1 < 0 || r.Y1 < 0 || r.X2 > b.Width || r.Y2 > b.Height || Cutout.RectHits(b.Cutouts, r, 0) || SlotHole.RectHits(b.Slots, r, 0)) Add(ci, Issue.OffBoard);
            foreach (var p in pads)
            {
                double hw = Math.Max(p.W, p.Drill) / 2, hh = Math.Max(p.H, p.Drill) / 2;
                if (Ov(r, new RectD(p.X - hw, p.Y - hh, p.X + hw, p.Y + hh))) { Add(ci, Issue.OverPad); break; }
            }
            foreach (var v in b.Vias) if (Ov(r, new RectD(v.X - v.D / 2, v.Y - v.D / 2, v.X + v.D / 2, v.Y + v.D / 2))) { Add(ci, Issue.OverPad); break; }
            foreach (var st in b.Texts) if (st.Bottom == b.Components[ci].Bottom && Ov(r, Rect(st))) { Add(ci, Issue.OverLabel); break; }
            if (Ov(r, Body(b.Components[ci]))) Add(ci, Issue.InBody);   // v0.19.3: 코트야드가 아니라 몸체(실크 외곽 + 패드)
            foreach (var oc in b.Components)
            {
                if (oc.Bottom != b.Components[ci].Bottom) continue;
                if (SilkWorld(oc).Any(l => HitsSilk(l, r, 0))) { Add(ci, Issue.OverSilk); break; }
            }
        }
        for (int a = 0; a < rects.Count; a++)
            for (int k = a + 1; k < rects.Count; k++)
                if (b.Components[rects[a].ci].Bottom == b.Components[rects[k].ci].Bottom && Ov(rects[a].r, rects[k].r)) { Add(rects[a].ci, Issue.OverLabel); Add(rects[k].ci, Issue.OverLabel); }
        return res;
    }
    public static string Describe(Board b, Dictionary<int, Issue> m)
    {
        int Cnt(Issue f) => m.Values.Count(v => (v & f) != 0);
        var parts = new List<string>();
        if (Cnt(Issue.OffBoard) > 0) parts.Add($"보드 밖 {Cnt(Issue.OffBoard)}");
        if (Cnt(Issue.OverLabel) > 0) parts.Add($"글자 겹침 {Cnt(Issue.OverLabel)}");
        if (Cnt(Issue.OverPad) > 0) parts.Add($"패드·비아 위 {Cnt(Issue.OverPad)}");
        if (Cnt(Issue.InBody) > 0) parts.Add($"부품 몸체 안 {Cnt(Issue.InBody)}");
        if (Cnt(Issue.OverSilk) > 0) parts.Add($"실크 선 위 {Cnt(Issue.OverSilk)}");
        return parts.Count == 0 ? "문제 없음" : string.Join(", ", parts);
    }

    /// <summary>
    /// 아트웍 마무리: 부품 번호 글자 정리.
    ///  all = true → 전체를 다시 배치 (자동배선 끝), false → 문제 있는 글자만 (Gerber 출력 전).
    ///  돌려줌: 정리 결과(없으면 null), 정리 뒤 남은 문제
    /// </summary>
    public static (Result? placed, Dictionary<int, Issue> left) Finish(Board b, bool all, Options? o = null)
    {
        Result? r = null;
        if (all) r = AutoPlace(b, null, o);
        else
        {
            var bad = Check(b).Keys.ToList();
            if (bad.Count > 0) r = AutoPlace(b, bad, o);
        }
        return (r, Check(b));
    }
}
