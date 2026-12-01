// yPCBArtwork - 거버에서 배치 가져오기
//  예전에 만든 보드의 거버(TOP/BOTTOM 동박 + TOP 솔더마스크)를 읽어 지금 보드의 부품을 같은 자리에 놓는다.
//  거버에는 부품 번호가 없고, 판이 바뀌면 번호도 달라지므로 '동박으로 이어진 섬'과 회로도의 넷을 맞춰 자리를 찾는다.
//   1) 거버 읽기 → 패드(마스크 플래시), 동박 도형
//   2) 동박 도형을 이어 섬(전기적으로 붙은 묶음) 만들기, 비아·스루홀은 TOP/BOTTOM 같은 자리 플래시로 연결
//   3) 부품마다 들어갈 수 있는 자리 후보 찾기 (풋프린트 그대로 / 줄 간격·핀 간격이 다른 경우 / 2핀 간격이 다른 경우)
//   4) 같은 섬에 같은 넷이 오도록 담금질(SA) + 맞바꾸기 다듬기로 부품 ↔ 자리 정함
//   5) 풋프린트가 거버 패드와 다르면 거버 패드 그대로 새 풋프린트(이름_GBR)를 만들어 씀
namespace YPcb.Core;

public static class GerberImport
{
    // ---------------- 거버 읽기 ----------------
    public class Feat
    {
        public double X1, Y1, X2, Y2, R;         // 캡슐(선분 + 반지름). 플래시는 긴 축 방향 선분
        public bool Flash;
        public double W, H;                      // 플래시 크기
        public char Shape = 'C';                 // C, R, O (그 밖은 C)
        public List<(double x, double y)>? Poly; // G36 영역
    }

    public class Layer
    {
        public List<Feat> Feats = new();
        public List<(double x1, double y1, double x2, double y2)> Lines = new();   // 외곽 찾기용 선
    }

    public static Layer Parse(string text)
    {
        var L = new Layer();
        double unit = 25.4; int xi = 2, xd = 4, yi = 2, yd = 4; bool trailing = false;
        var ap = new Dictionary<int, (char t, double[] p)>();
        // % ... % 블록 (설정) 과 본문 분리
        var body = new System.Text.StringBuilder();
        int i = 0;
        while (i < text.Length)
        {
            if (text[i] == '%')
            {
                int j = text.IndexOf('%', i + 1); if (j < 0) break;
                var blk = text.Substring(i + 1, j - i - 1).Replace("\r", "").Replace("\n", "");
                foreach (var cmd0 in blk.Split('*'))
                {
                    var cmd = cmd0.Trim();
                    if (cmd.StartsWith("MOIN")) unit = 25.4;
                    else if (cmd.StartsWith("MOMM")) unit = 1;
                    else if (cmd.StartsWith("FS"))
                    {
                        trailing = cmd.Length > 2 && cmd[2] == 'T';
                        int xp = cmd.IndexOf('X'), yp = cmd.IndexOf('Y');
                        if (xp >= 0 && xp + 2 < cmd.Length) { xi = cmd[xp + 1] - '0'; xd = cmd[xp + 2] - '0'; }
                        if (yp >= 0 && yp + 2 < cmd.Length) { yi = cmd[yp + 1] - '0'; yd = cmd[yp + 2] - '0'; }
                    }
                    else if (cmd.StartsWith("AD"))
                    {
                        var m = System.Text.RegularExpressions.Regex.Match(cmd, @"^ADD0*(\d+)([A-Za-z_][A-Za-z0-9_.]*)(?:,(.*))?$");
                        if (!m.Success) continue;
                        int id = int.Parse(m.Groups[1].Value);
                        string t = m.Groups[2].Value;
                        var ps = m.Groups[3].Success ? m.Groups[3].Value.Split('X', StringSplitOptions.RemoveEmptyEntries)
                            .Select(s => double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v * unit : 0).ToArray() : Array.Empty<double>();
                        char tc = t == "C" ? 'C' : t == "R" ? 'R' : t == "O" ? 'O' : 'C';
                        if (t != "C" && t != "R" && t != "O") ps = ps.Length > 0 ? new[] { ps[0] } : new[] { 0.25 };   // 매크로 등: 첫 값 지름의 원으로 봄
                        if (ps.Length == 0) ps = new[] { 0.25 };
                        ap[id] = (tc, ps);
                    }
                }
                i = j + 1;
            }
            else { body.Append(text[i]); i++; }
        }

        double Num(string s, int ii, int dd)
        {
            bool neg = s.StartsWith("-"); if (s.StartsWith("-") || s.StartsWith("+")) s = s[1..];
            if (s.Contains('.')) return double.Parse(s, System.Globalization.CultureInfo.InvariantCulture) * (neg ? -1 : 1) * unit;
            if (trailing) s = s.PadRight(ii + dd, '0');
            double v = long.Parse(s) / Math.Pow(10, dd);
            return (neg ? -v : v) * unit;
        }

        double x = 0, y = 0; int mode = 1; int cur = -1; bool region = false; bool clear = false;
        var poly = new List<(double, double)>();
        void AddArcPts(double x0, double y0, double x1, double y1, double ci, double cj, int dir, Action<double, double, double, double> seg)
        {
            double cx = x0 + ci, cy = y0 + cj, R = Math.Sqrt(ci * ci + cj * cj);
            double a0 = Math.Atan2(y0 - cy, x0 - cx), a1 = Math.Atan2(y1 - cy, x1 - cx);
            if (dir == 3) { if (a1 <= a0) a1 += 2 * Math.PI; } else { if (a1 >= a0) a1 -= 2 * Math.PI; }
            int n = Math.Max(2, (int)(Math.Abs(a1 - a0) * R / 0.5));
            double px = x0, py = y0;
            for (int k = 1; k <= n; k++)
            {
                double a = a0 + (a1 - a0) * k / n, qx = cx + R * Math.Cos(a), qy = cy + R * Math.Sin(a);
                seg(px, py, qx, qy); px = qx; py = qy;
            }
        }
        void FlushRegion()
        {
            if (poly.Count >= 3 && !clear)
            {
                var f = new Feat { Poly = poly.ToList(), X1 = poly.Min(p => p.Item1), Y1 = poly.Min(p => p.Item2), X2 = poly.Max(p => p.Item1), Y2 = poly.Max(p => p.Item2) };
                L.Feats.Add(f);
            }
            poly.Clear();
        }
        foreach (var raw in body.ToString().Split('*'))
        {
            var cmd = raw.Replace("\r", "").Replace("\n", "").Trim();
            if (cmd.Length == 0 || cmd.StartsWith("G04") || cmd.StartsWith("M0")) continue;
            if (cmd.StartsWith("G36")) { region = true; poly.Clear(); continue; }
            if (cmd.StartsWith("G37")) { FlushRegion(); region = false; continue; }
            if (cmd.StartsWith("LPC")) { clear = true; continue; }
            if (cmd.StartsWith("LPD")) { clear = false; continue; }
            var mm = System.Text.RegularExpressions.Regex.Match(cmd, @"^(?:G0?(\d+))?(?:X([+-]?[\d.]+))?(?:Y([+-]?[\d.]+))?(?:I([+-]?[\d.]+))?(?:J([+-]?[\d.]+))?(?:D0*(\d+))?$");
            if (!mm.Success) continue;
            if (mm.Groups[1].Success) { int g = int.Parse(mm.Groups[1].Value); if (g >= 1 && g <= 3) mode = g; }
            int? d = mm.Groups[6].Success ? int.Parse(mm.Groups[6].Value) : null;
            if (d >= 10) { cur = d.Value; continue; }
            bool hasXY = mm.Groups[2].Success || mm.Groups[3].Success;
            if (!hasXY && d == null) continue;
            double nx = mm.Groups[2].Success ? Num(mm.Groups[2].Value, xi, xd) : x;
            double ny = mm.Groups[3].Success ? Num(mm.Groups[3].Value, yi, yd) : y;
            double ci = mm.Groups[4].Success ? Num(mm.Groups[4].Value, xi, xd) : 0;
            double cj = mm.Groups[5].Success ? Num(mm.Groups[5].Value, yi, yd) : 0;
            int dd = d ?? 1;
            var a = ap.TryGetValue(cur, out var av) ? av : ('C', new[] { 0.25 });
            double wid = a.Item2[0];
            if (region)
            {
                if (dd == 2) { FlushRegion(); poly.Add((nx, ny)); }
                else if (dd == 1)
                {
                    if (poly.Count == 0) poly.Add((x, y));
                    if (mode == 1) poly.Add((nx, ny));
                    else AddArcPts(x, y, nx, ny, ci, cj, mode, (p, q, r, s) => poly.Add((r, s)));
                }
            }
            else if (!clear)
            {
                if (dd == 1)
                {
                    if (mode == 1)
                    {
                        L.Feats.Add(new Feat { X1 = x, Y1 = y, X2 = nx, Y2 = ny, R = wid / 2 });
                        L.Lines.Add((x, y, nx, ny));
                    }
                    else AddArcPts(x, y, nx, ny, ci, cj, mode, (p, q, r, s) => L.Feats.Add(new Feat { X1 = p, Y1 = q, X2 = r, Y2 = s, R = wid / 2 }));
                }
                else if (dd == 3)
                {
                    double w = wid, h = a.Item2.Length > 1 ? a.Item2[1] : wid;
                    if (a.Item1 == 'C') h = w;
                    var f = new Feat { Flash = true, W = w, H = h, Shape = a.Item1 };
                    if (w >= h) { f.X1 = nx - (w - h) / 2; f.X2 = nx + (w - h) / 2; f.Y1 = f.Y2 = ny; f.R = h / 2; }
                    else { f.Y1 = ny - (h - w) / 2; f.Y2 = ny + (h - w) / 2; f.X1 = f.X2 = nx; f.R = w / 2; }
                    L.Feats.Add(f);
                }
            }
            x = nx; y = ny;
        }
        return L;
    }

    // ---------------- 기하 ----------------
    static double PtSeg(double px, double py, double x1, double y1, double x2, double y2)
    {
        double vx = x2 - x1, vy = y2 - y1, l = vx * vx + vy * vy;
        double t = l == 0 ? 0 : Math.Clamp(((px - x1) * vx + (py - y1) * vy) / l, 0, 1);
        double dx = px - x1 - t * vx, dy = py - y1 - t * vy;
        return Math.Sqrt(dx * dx + dy * dy);
    }
    static double Cross(double ax, double ay, double bx, double by, double cx, double cy) => (cy - ay) * (bx - ax) - (by - ay) * (cx - ax);
    static double SegSeg(double ax, double ay, double bx, double by, double cx, double cy, double dx, double dy)
    {
        if (Cross(ax, ay, cx, cy, dx, dy) * Cross(bx, by, cx, cy, dx, dy) < 0 && Cross(ax, ay, bx, by, cx, cy) * Cross(ax, ay, bx, by, dx, dy) < 0) return 0;
        return Math.Min(Math.Min(PtSeg(ax, ay, cx, cy, dx, dy), PtSeg(bx, by, cx, cy, dx, dy)), Math.Min(PtSeg(cx, cy, ax, ay, bx, by), PtSeg(dx, dy, ax, ay, bx, by)));
    }
    static bool InPoly(List<(double x, double y)> p, double x, double y)
    {
        bool c = false;
        for (int i = 0, j = p.Count - 1; i < p.Count; j = i++)
            if ((p[i].y > y) != (p[j].y > y) && x < (p[j].x - p[i].x) * (y - p[i].y) / (p[j].y - p[i].y) + p[i].x) c = !c;
        return c;
    }
    static bool Touch(Feat a, Feat b)
    {
        if (a.Poly == null && b.Poly == null) return SegSeg(a.X1, a.Y1, a.X2, a.Y2, b.X1, b.Y1, b.X2, b.Y2) < a.R + b.R - 0.01;
        if (a.Poly != null && b.Poly != null)
        {
            if (InPoly(a.Poly, b.Poly[0].x, b.Poly[0].y) || InPoly(b.Poly, a.Poly[0].x, a.Poly[0].y)) return true;
            for (int i = 0; i < a.Poly.Count; i++)
            {
                var p = a.Poly[i]; var q = a.Poly[(i + 1) % a.Poly.Count];
                for (int j = 0; j < b.Poly.Count; j++)
                {
                    var r = b.Poly[j]; var s = b.Poly[(j + 1) % b.Poly.Count];
                    if (SegSeg(p.x, p.y, q.x, q.y, r.x, r.y, s.x, s.y) < 1e-6) return true;
                }
            }
            return false;
        }
        var pf = a.Poly != null ? a : b; var cf = a.Poly != null ? b : a;
        if (InPoly(pf.Poly!, cf.X1, cf.Y1) || InPoly(pf.Poly!, cf.X2, cf.Y2)) return true;
        for (int i = 0; i < pf.Poly!.Count; i++)
        {
            var p = pf.Poly[i]; var q = pf.Poly[(i + 1) % pf.Poly.Count];
            if (SegSeg(p.x, p.y, q.x, q.y, cf.X1, cf.Y1, cf.X2, cf.Y2) < cf.R - 0.01) return true;
        }
        return false;
    }

    class UF
    {
        readonly int[] p;
        public UF(int n) { p = Enumerable.Range(0, n).ToArray(); }
        public int F(int a) { while (p[a] != a) { p[a] = p[p[a]]; a = p[a]; } return a; }
        public void U(int a, int b) { p[F(a)] = F(b); }
    }

    static void Islands(List<Feat> F, UF uf, int off)
    {
        const double cell = 2.0;
        var grid = new Dictionary<(int, int), List<int>>();
        for (int i = 0; i < F.Count; i++)
        {
            var f = F[i];
            double x1 = Math.Min(f.X1, f.X2) - f.R, x2 = Math.Max(f.X1, f.X2) + f.R, y1 = Math.Min(f.Y1, f.Y2) - f.R, y2 = Math.Max(f.Y1, f.Y2) + f.R;
            if (f.Poly != null) { x1 = f.X1; x2 = f.X2; y1 = f.Y1; y2 = f.Y2; }
            for (int gx = (int)Math.Floor(x1 / cell); gx <= (int)Math.Floor(x2 / cell); gx++)
                for (int gy = (int)Math.Floor(y1 / cell); gy <= (int)Math.Floor(y2 / cell); gy++)
                {
                    if (!grid.TryGetValue((gx, gy), out var l)) grid[(gx, gy)] = l = new List<int>();
                    l.Add(i);
                }
        }
        foreach (var l in grid.Values)
            for (int a = 0; a < l.Count; a++)
                for (int b = a + 1; b < l.Count; b++)
                {
                    if (uf.F(l[a] + off) == uf.F(l[b] + off)) continue;
                    if (Touch(F[l[a]], F[l[b]])) uf.U(l[a] + off, l[b] + off);
                }
    }

    // ---------------- 패드 / 후보 ----------------
    public record GPad(double X, double Y, double W, double H, char Shape);

    class Ctx
    {
        public List<GPad> G = new();
        public int[] Isl = Array.Empty<int>();
        public Dictionary<(int, int), List<int>> Grid = new();
        public int Near(double x, double y, double tol)
        {
            int best = -1; double bd = tol;
            int cx = (int)Math.Floor(x), cy = (int)Math.Floor(y);
            for (int dx = -1; dx <= 1; dx++)
                for (int dy = -1; dy <= 1; dy++)
                    if (Grid.TryGetValue((cx + dx, cy + dy), out var l))
                        foreach (var i in l)
                        {
                            double d = Math.Sqrt((G[i].X - x) * (G[i].X - x) + (G[i].Y - y) * (G[i].Y - y));
                            if (d < bd) { bd = d; best = i; }
                        }
            return best;
        }
        public bool SameAp(int a, int b) => Math.Abs(G[a].W - G[b].W) < 0.02 && Math.Abs(G[a].H - G[b].H) < 0.02;
    }

    // 회전: 화면(y 아래) 기준 Board.RotPt 와 같게
    static (double, double) Rot(double x, double y, int r) => Board.RotPt(x, y, r);

    static (double w, double h) Dims(PadDef p, int r) => r % 180 != 0 ? (p.H, p.W) : (p.W, p.H);

    static bool OkShape(PadDef p, int r, GPad g)
    {
        var (w, h) = Dims(p, r);
        if (h <= 0 || g.H <= 0) return true;
        double a1 = w / h, a2 = g.W / g.H;
        return !((a1 > 1.1 && a2 < 1 / 1.1) || (a1 < 1 / 1.1 && a2 > 1.1));
    }

    static bool Closed(Ctx c, List<int> m)
    {
        if (m.Count == 1) return true;
        var ms = new HashSet<int>(m);
        double lim = 0;
        foreach (var a in m)
        {
            double nn = double.MaxValue;
            foreach (var b in m) if (b != a) nn = Math.Min(nn, Math.Sqrt((c.G[a].X - c.G[b].X) * (c.G[a].X - c.G[b].X) + (c.G[a].Y - c.G[b].Y) * (c.G[a].Y - c.G[b].Y)));
            lim = Math.Max(lim, nn);
        }
        lim *= 1.25;
        double X0 = m.Min(a => c.G[a].X) - 0.2, X1 = m.Max(a => c.G[a].X) + 0.2, Y0 = m.Min(a => c.G[a].Y) - 0.2, Y1 = m.Max(a => c.G[a].Y) + 0.2;
        foreach (var a in m)
        {
            var g = c.G[a];
            int gx = (int)Math.Floor(g.X), gy = (int)Math.Floor(g.Y);
            for (int dx = -2; dx <= 2; dx++)
                for (int dy = -2; dy <= 2; dy++)
                    if (c.Grid.TryGetValue((gx + dx, gy + dy), out var l))
                        foreach (var i in l)
                        {
                            if (ms.Contains(i)) continue;
                            var h = c.G[i];
                            if (h.X > X0 && h.X < X1 && h.Y > Y0 && h.Y < Y1 && m.Any(q => c.SameAp(i, q))) return false;
                            if (m.Count >= 3 && c.SameAp(i, a) && Math.Sqrt((h.X - g.X) * (h.X - g.X) + (h.Y - g.Y) * (h.Y - g.Y)) < lim) return false;
                        }
        }
        return true;
    }

    // 2핀 자리인데 SOT23 같은 3핀 자리의 일부로 보이면 버림
    static bool SotLike(Ctx c, List<int> m)
    {
        if (m.Count != 2) return false;
        var a = c.G[m[0]]; var b = c.G[m[1]];
        double D = Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
        if (D < 1e-6) return true;
        int gx = (int)Math.Floor(a.X), gy = (int)Math.Floor(a.Y), rr = (int)Math.Ceiling(1.4 * D) + 1;
        for (int dx = -rr; dx <= rr; dx++)
            for (int dy = -rr; dy <= rr; dy++)
                if (c.Grid.TryGetValue((gx + dx, gy + dy), out var l))
                    foreach (var i in l)
                    {
                        if (i == m[0] || i == m[1] || !c.SameAp(i, m[0])) continue;
                        var g = c.G[i];
                        double d1 = Math.Sqrt((g.X - a.X) * (g.X - a.X) + (g.Y - a.Y) * (g.Y - a.Y)), d2 = Math.Sqrt((g.X - b.X) * (g.X - b.X) + (g.Y - b.Y) * (g.Y - b.Y));
                        if (d1 < 1.4 * D && d2 < 1.4 * D)
                        {
                            double vx = b.X - a.X, vy = b.Y - a.Y, h = Math.Abs((g.X - a.X) * vy - (g.Y - a.Y) * vx) / D;
                            if (h > 0.5) return true;
                        }
                    }
        return false;
    }

    record Cand(int Rot, int[] M);

    /// <summary>풋프린트 그대로(stretch=false) 또는 축 방향으로 늘이고 줄인 모양(2핀만)으로 자리 찾기</summary>
    static List<Cand> Simple(Ctx c, Footprint fp, bool stretch, CancellationToken ct)
    {
        var P = fp.Pads; int n = P.Count; var outl = new List<Cand>();
        if (n == 0) return outl;
        for (int r = 0; r < 360; r += 90)
        {
            ct.ThrowIfCancellationRequested();
            var rp = P.Select(p => Rot(p.X, p.Y, r)).ToArray();
            int far = 0; double fd = -1;
            for (int i = 0; i < n; i++) { double d = Math.Sqrt((rp[i].Item1 - rp[0].Item1) * (rp[i].Item1 - rp[0].Item1) + (rp[i].Item2 - rp[0].Item2) * (rp[i].Item2 - rp[0].Item2)); if (d > fd) { fd = d; far = i; } }
            double ex = rp[far].Item1 - rp[0].Item1, ey = rp[far].Item2 - rp[0].Item2;
            for (int ga = 0; ga < c.G.Count; ga++)
            {
                var g = c.G[ga];
                if (!OkShape(P[0], r, g)) continue;
                var hyps = new List<(double sx, double sy)>();
                if (!stretch) hyps.Add((1, 1));
                else
                {
                    int rr = (int)Math.Ceiling(fd * 2.3) + 1, gx = (int)Math.Floor(g.X), gy = (int)Math.Floor(g.Y);
                    for (int dx = -rr; dx <= rr; dx++)
                        for (int dy = -rr; dy <= rr; dy++)
                            if (c.Grid.TryGetValue((gx + dx, gy + dy), out var l))
                                foreach (var gb in l)
                                {
                                    if (gb == ga) continue;
                                    var h = c.G[gb];
                                    if (n == 2 && !c.SameAp(ga, gb)) continue;
                                    double ddx = h.X - g.X, ddy = h.Y - g.Y;
                                    double? sx = Math.Abs(ex) > 0.5 ? ddx / ex : (Math.Abs(ddx) < 0.3 ? 1.0 : null);
                                    double? sy = Math.Abs(ey) > 0.5 ? ddy / ey : (Math.Abs(ddy) < 0.3 ? 1.0 : null);
                                    if (sx == null || sy == null || !(sx > 0.4 && sx < 2.2 && sy > 0.4 && sy < 2.2)) continue;
                                    if (sx == 1.0 && sy == 1.0) continue;
                                    hyps.Add((sx.Value, sy.Value));
                                }
                }
                foreach (var (sx, sy) in hyps)
                {
                    var m = new List<int>(); bool ok = true;
                    for (int i = 0; i < n && ok; i++)
                    {
                        double X = g.X + (rp[i].Item1 - rp[0].Item1) * sx, Y = g.Y + (rp[i].Item2 - rp[0].Item2) * sy;
                        int gi = c.Near(X, Y, 0.3);
                        if (gi < 0 || m.Contains(gi) || !OkShape(P[i], r, c.G[gi])) ok = false; else m.Add(gi);
                    }
                    if (ok && Closed(c, m)) outl.Add(new Cand(r, m.ToArray()));
                }
            }
        }
        return Dedupe(outl);
    }

    static readonly double[] Pitches = { 0.4, 0.5, 0.635, 0.65, 0.8, 0.95, 1.0, 1.27, 1.5, 1.9, 2.0, 2.5, 2.54, 3.5, 3.96, 5.0 };

    /// <summary>줄 간격(d)과 핀 간격 배율(s)이 다른 같은 꼴 (SOIC ↔ TSSOP, QFP 줄 간격 등)</summary>
    static List<Cand> Model(Ctx c, Footprint fp, CancellationToken ct)
    {
        var P = fp.Pads; int n = P.Count; var outl = new List<Cand>();
        for (int r = 0; r < 360; r += 90)
        {
            var rp0 = P.Select(p => Rot(p.X, p.Y, r)).ToArray();
            double cx = rp0.Average(q => q.Item1), cy = rp0.Average(q => q.Item2);
            var rp = rp0.Select(q => (q.Item1 - cx, q.Item2 - cy)).ToArray();
            var nrm = new int[n];
            for (int i = 0; i < n; i++)
            {
                var (w, h) = Dims(P[i], r);
                if (n > 2 && Math.Max(w, h) / Math.Max(1e-6, Math.Min(w, h)) > 1.2) nrm[i] = w > h ? 0 : 1;
                else nrm[i] = Math.Abs(rp[i].Item1) >= Math.Abs(rp[i].Item2) ? 0 : 1;
            }
            double po = double.MaxValue;
            for (int i = 0; i < n; i++)
                for (int j = i + 1; j < n; j++)
                    if (nrm[i] == nrm[j])
                    {
                        double a = nrm[i] == 0 ? rp[i].Item2 - rp[j].Item2 : rp[i].Item1 - rp[j].Item1;
                        double bn = nrm[i] == 0 ? Math.Abs(rp[i].Item1 - rp[j].Item1) : Math.Abs(rp[i].Item2 - rp[j].Item2);
                        if (bn < 0.05 && Math.Abs(a) > 0.05) po = Math.Min(po, Math.Abs(a));
                    }
            var ss = new SortedSet<double> { 1.0 };
            if (po < double.MaxValue) foreach (var p in Pitches) if (p / po > 0.35 && p / po < 2.6) ss.Add(Math.Round(p / po, 4));
            foreach (var s in ss)
                for (int di = -30; di <= 30; di++)
                {
                    ct.ThrowIfCancellationRequested();
                    double d = di * 0.1;
                    if (s == 1.0 && di == 0) continue;
                    var q = new (double, double)[n];
                    for (int i = 0; i < n; i++)
                    {
                        var (x, y) = rp[i];
                        if (nrm[i] == 0) q[i] = (Math.Abs(x) > 1e-6 ? Math.CopySign(Math.Abs(x) + d, x) : 0, y * s);
                        else q[i] = (x * s, Math.Abs(y) > 1e-6 ? Math.CopySign(Math.Abs(y) + d, y) : 0);
                    }
                    for (int ga = 0; ga < c.G.Count; ga++)
                    {
                        var g = c.G[ga];
                        if (!OkShape(P[0], r, g)) continue;
                        double ox = g.X - q[0].Item1, oy = g.Y - q[0].Item2;
                        var m = new List<int>(); bool ok = true;
                        for (int i = 0; i < n && ok; i++)
                        {
                            int gi = c.Near(ox + q[i].Item1, oy + q[i].Item2, 0.3);
                            if (gi < 0 || m.Contains(gi) || !OkShape(P[i], r, c.G[gi])) { ok = false; break; }
                            if (n <= 4 && i > 0 && !c.SameAp(gi, m[0])) { ok = false; break; }
                            m.Add(gi);
                        }
                        if (ok && Closed(c, m)) outl.Add(new Cand(r, m.ToArray()));
                    }
                }
        }
        return Dedupe(outl);
    }

    static List<Cand> Dedupe(List<Cand> l)
    {
        var seen = new HashSet<string>(); var o = new List<Cand>();
        foreach (var v in l) if (seen.Add(string.Join(",", v.M))) o.Add(v);
        return o;
    }

    // ---------------- 결과 ----------------
    public class Result
    {
        public Board Board = null!;
        public int Placed, NewFootprints, GerberPads, Islands;
        public double Width, Height;
        public List<string> Unplaced = new();
        public List<string> Log = new();
    }

    public class Files
    {
        public string TopCopper = "", BottomCopper = "", TopMask = "", Outline = "";
    }

    /// <summary>파일 이름으로 거버 층 짐작 (PADS art001/art002/sm001, KiCad/Altium GTL/GBL/GTS 등)</summary>
    public static Files Guess(IEnumerable<string> paths)
    {
        var f = new Files();
        foreach (var p in paths)
        {
            var n = Path.GetFileName(p).ToLowerInvariant(); var ext = Path.GetExtension(n);
            if (ext == ".rep" || ext == ".drl" || ext == ".txt" && n.Contains("drill")) continue;
            if (n.Contains("art001") || ext == ".gtl" || ext == ".cmp" || n.Contains("f_cu") || n.Contains("f.cu") || n.Contains("top_copper") || n.Contains("copper_top")) f.TopCopper = p;
            else if (n.Contains("art002") || ext == ".gbl" || ext == ".sol" || n.Contains("b_cu") || n.Contains("b.cu") || n.Contains("bottom_copper") || n.Contains("copper_bottom")) f.BottomCopper = p;
            else if (ext == ".gko" || ext == ".gm1" || n.Contains("edge_cuts") || n.Contains("edge.cuts") || n.Contains("outline")) f.Outline = p;
            else if (n.Contains("sm001") || ext == ".gts" || ext == ".stc" || n.Contains("f_mask") || n.Contains("f.mask") || n.Contains("soldermask_top") || n.Contains("mask_top")) f.TopMask = p;
        }
        return f;
    }

    /// <summary>외곽: 축에 나란한 긴 선 4개로 된 가장 큰 사각형. 없으면 패드 범위 + 2mm</summary>
    static (double x0, double y0, double x1, double y1) Outline(IEnumerable<Layer> layers, List<GPad> pads)
    {
        var lines = layers.SelectMany(l => l.Lines).Where(t => Math.Sqrt((t.x2 - t.x1) * (t.x2 - t.x1) + (t.y2 - t.y1) * (t.y2 - t.y1)) > 15).ToList();
        var hs = lines.Where(t => Math.Abs(t.y1 - t.y2) < 0.01).Select(t => (y: t.y1, a: Math.Min(t.x1, t.x2), b: Math.Max(t.x1, t.x2))).ToList();
        var vs = lines.Where(t => Math.Abs(t.x1 - t.x2) < 0.01).Select(t => (x: t.x1, a: Math.Min(t.y1, t.y2), b: Math.Max(t.y1, t.y2))).ToList();
        (double, double, double, double)? best = null; double ba = 0;
        double px0 = pads.Min(p => p.X), px1 = pads.Max(p => p.X), py0 = pads.Min(p => p.Y), py1 = pads.Max(p => p.Y);
        foreach (var h1 in hs)
            foreach (var h2 in hs)
            {
                if (h2.y <= h1.y + 5 || Math.Abs(h1.a - h2.a) > 0.05 || Math.Abs(h1.b - h2.b) > 0.05) continue;
                bool left = vs.Any(v => Math.Abs(v.x - h1.a) < 0.05 && v.a <= h1.y + 0.05 && v.b >= h2.y - 0.05);
                bool right = vs.Any(v => Math.Abs(v.x - h1.b) < 0.05 && v.a <= h1.y + 0.05 && v.b >= h2.y - 0.05);
                if (!left || !right) continue;
                // 패드 대부분을 감싸야 함
                int inside = pads.Count(p => p.X > h1.a && p.X < h1.b && p.Y > h1.y && p.Y < h2.y);
                if (inside < pads.Count * 0.9) continue;
                double area = (h1.b - h1.a) * (h2.y - h1.y);
                if (best == null || area < ba) { best = (h1.a, h1.y, h1.b, h2.y); ba = area; }
            }
        return best ?? (px0 - 2, py0 - 2, px1 + 2, py1 + 2);
    }

    // ---------------- 실행 ----------------
    public static Result Run(Board old, Files files, Action<string>? progress = null, CancellationToken ct = default, int seedCount = 3)
    {
        var res = new Result();
        void Say(string s) { res.Log.Add(s); progress?.Invoke(s); }
        if (!File.Exists(files.TopCopper)) throw new Exception("TOP 동박 거버를 고르세요.");
        var top = Parse(File.ReadAllText(files.TopCopper));
        var bot = File.Exists(files.BottomCopper) ? Parse(File.ReadAllText(files.BottomCopper)) : new Layer();
        var mask = File.Exists(files.TopMask) ? Parse(File.ReadAllText(files.TopMask)) : null;
        var edge = File.Exists(files.Outline) ? Parse(File.ReadAllText(files.Outline)) : null;
        // 거버는 y 위 방향 → 보드 좌표(y 아래)로 뒤집음. 원점은 외곽 결정 후 옮김
        void Flip(Layer l)
        {
            foreach (var f in l.Feats) { f.Y1 = -f.Y1; f.Y2 = -f.Y2; if (f.Poly != null) { f.Poly = f.Poly.Select(p => (p.x, -p.y)).ToList(); (f.Y1, f.Y2) = (f.Poly.Min(p => p.y), f.Poly.Max(p => p.y)); } }
            l.Lines = l.Lines.Select(t => (t.x1, -t.y1, t.x2, -t.y2)).ToList();
        }
        Flip(top); Flip(bot); if (mask != null) Flip(mask); if (edge != null) Flip(edge);

        // 패드: 마스크 플래시 (없으면 TOP 동박 플래시 중 비아 아닌 것)
        var ctx = new Ctx();
        if (mask != null)
            foreach (var f in mask.Feats.Where(f => f.Flash)) ctx.G.Add(new GPad((f.X1 + f.X2) / 2, (f.Y1 + f.Y2) / 2, f.W, f.H, f.Shape));
        else
        {
            var botRound = new HashSet<(long, long)>(bot.Feats.Where(f => f.Flash && f.Shape == 'C' && f.W <= 1.1).Select(f => ((long)Math.Round((f.X1 + f.X2) * 5), (long)Math.Round((f.Y1 + f.Y2) * 5))));
            foreach (var f in top.Feats.Where(f => f.Flash))
            {
                var k = ((long)Math.Round((f.X1 + f.X2) * 5), (long)Math.Round((f.Y1 + f.Y2) * 5));
                if (f.Shape == 'C' && botRound.Contains(k)) continue;
                ctx.G.Add(new GPad((f.X1 + f.X2) / 2, (f.Y1 + f.Y2) / 2, f.W, f.H, f.Shape));
            }
        }
        if (ctx.G.Count == 0) throw new Exception("거버에서 패드(플래시)를 찾지 못했습니다.");
        var ol = Outline(edge != null ? new[] { edge } : mask != null ? new[] { mask, top } : new[] { top }, ctx.G);
        double OX = ol.x0, OY = ol.y0;
        res.Width = Math.Round(ol.x1 - ol.x0, 3); res.Height = Math.Round(ol.y1 - ol.y0, 3);
        ctx.G = ctx.G.Select(g => g with { X = g.X - OX, Y = g.Y - OY }).ToList();
        void Shift(Layer l) { foreach (var f in l.Feats) { f.X1 -= OX; f.X2 -= OX; f.Y1 -= OY; f.Y2 -= OY; if (f.Poly != null) f.Poly = f.Poly.Select(p => (p.x - OX, p.y - OY)).ToList(); } }
        Shift(top); Shift(bot);
        for (int i = 0; i < ctx.G.Count; i++) { var g = ctx.G[i]; var k = ((int)Math.Floor(g.X), (int)Math.Floor(g.Y)); if (!ctx.Grid.TryGetValue(k, out var l)) ctx.Grid[k] = l = new List<int>(); l.Add(i); }
        res.GerberPads = ctx.G.Count;
        Say($"거버 패드 {ctx.G.Count}개, 보드 외곽 {res.Width:0.##} × {res.Height:0.##} mm");

        // 동박 섬
        var T = top.Feats; var B = bot.Feats;
        var uf = new UF(T.Count + B.Count);
        Islands(T, uf, 0); Islands(B, uf, T.Count);
        var bf = new Dictionary<(long, long), List<int>>();
        for (int i = 0; i < B.Count; i++) if (B[i].Flash) { var k = ((long)Math.Round((B[i].X1 + B[i].X2) * 5), (long)Math.Round((B[i].Y1 + B[i].Y2) * 5)); if (!bf.TryGetValue(k, out var l)) bf[k] = l = new(); l.Add(i); }
        var tflash = new Dictionary<(long, long), int>();
        for (int i = 0; i < T.Count; i++)
            if (T[i].Flash)
            {
                var k = ((long)Math.Round((T[i].X1 + T[i].X2) * 5), (long)Math.Round((T[i].Y1 + T[i].Y2) * 5));
                tflash.TryAdd(k, i);
                if (bf.TryGetValue(k, out var l)) foreach (var j in l) uf.U(i, j + T.Count);
            }
        ctx.Isl = new int[ctx.G.Count];
        for (int i = 0; i < ctx.G.Count; i++)
        {
            var g = ctx.G[i];
            var k = ((long)Math.Round(g.X * 10), (long)Math.Round(g.Y * 10));
            int fi = -1;
            if (tflash.TryGetValue(k, out var t0)) fi = t0;
            else
            {
                double bd = 0.3;
                for (int j = 0; j < T.Count; j++) if (T[j].Flash) { double d = Math.Sqrt(Math.Pow((T[j].X1 + T[j].X2) / 2 - g.X, 2) + Math.Pow((T[j].Y1 + T[j].Y2) / 2 - g.Y, 2)); if (d < bd) { bd = d; fi = j; } }
            }
            ctx.Isl[i] = fi >= 0 ? uf.F(fi) : -1 - i;
        }
        res.Islands = ctx.Isl.Distinct().Count();
        Say($"동박 연결 섬 {res.Islands}개");

        // 후보 (같은 풋프린트는 한 번만 계산)
        var comps = old.Components;
        var cache = new Dictionary<string, List<Cand>>();
        var cands = new List<Cand>[comps.Count];
        for (int ci = 0; ci < comps.Count; ci++)
        {
            ct.ThrowIfCancellationRequested();
            var fp = comps[ci].Fp;
            string key = fp.Name + "|" + string.Join(";", fp.Pads.Select(p => $"{p.X:0.###},{p.Y:0.###},{p.W:0.##},{p.H:0.##}"));
            if (!cache.TryGetValue(key, out var cl))
            {
                cl = Simple(ctx, fp, false, ct);
                if (fp.Pads.Count == 2)
                {
                    var seen = new HashSet<string>(cl.Select(v => string.Join(",", v.M)));
                    cl.AddRange(Simple(ctx, fp, true, ct).Where(v => !seen.Contains(string.Join(",", v.M))));
                    cl = cl.Where(v => !SotLike(ctx, v.M.ToList())).ToList();
                }
                else if (cl.Count == 0 && fp.Pads.Count >= 3) cl = Model(ctx, fp, ct);
                cache[key] = cl;
                progress?.Invoke($"자리 후보 찾는 중… {ci + 1}/{comps.Count}");
            }
            cands[ci] = cl;
        }
        Say($"자리 후보: 풋프린트 {cache.Count}종, 후보 없는 부품 {cands.Count(c => c.Count == 0)}개");

        // 담금질 여러 번 → 가장 좋은 것
        Assignment? best = null;
        for (int s = 0; s < seedCount; s++)
        {
            ct.ThrowIfCancellationRequested();
            var a = new Assignment(ctx, old, cands, 1000 + s * 7919);
            a.Anneal(1_500_000, 3.0, ct, p => progress?.Invoke($"넷 맞추는 중 {s + 1}/{seedCount}… {p}%"));
            a.Polish(ct); a.Fill(-30);
            Say($"  시도 {s + 1}: 점수 {a.Score:0}, 배치 {a.Cur.Count(k => k >= 0)}개");
            if (best == null || a.Score > best.Score) best = a;
        }

        // 보드 만들기
        var b = old.DeepClone();
        b.Width = res.Width; b.Height = res.Height;
        b.Tracks.Clear(); b.Vias.Clear(); b.Pours.Clear();
        double nx = b.Width + 5, ny = 0, rowH = 0;
        for (int ci = 0; ci < b.Components.Count; ci++)
        {
            var c = b.Components[ci];
            int k = best!.Cur[ci];
            if (k < 0)
            {
                var cy = c.Fp.Courtyard; double w = cy.X2 - cy.X1, h = cy.Y2 - cy.Y1;
                if (ny + h > b.Height && ny > 0) { nx += rowH + 2; ny = 0; rowH = 0; }
                c.Rot = 0; c.X = Math.Round(nx - cy.X1, 3); c.Y = Math.Round(ny - cy.Y1, 3); c.Locked = false;
                ny += h + 2; rowH = Math.Max(rowH, w);
                res.Unplaced.Add(c.Ref); continue;
            }
            var cd = cands[ci][k]; int r = cd.Rot; var P = c.Fp.Pads;
            var gp = cd.M.Select(g => ctx.G[g]).ToArray();
            var rp = P.Select(p => Rot(p.X, p.Y, r)).ToArray();
            double X = 0, Y = 0;
            for (int i = 0; i < P.Count; i++) { X += gp[i].X - rp[i].Item1; Y += gp[i].Y - rp[i].Item2; }
            X /= P.Count; Y /= P.Count;
            double err = 0;
            for (int i = 0; i < P.Count; i++) err = Math.Max(err, Math.Sqrt(Math.Pow(X + rp[i].Item1 - gp[i].X, 2) + Math.Pow(Y + rp[i].Item2 - gp[i].Y, 2)));
            if (err > 0.12)
            {
                // 거버 패드 그대로 새 풋프린트
                X = gp.Average(g => g.X); Y = gp.Average(g => g.Y);
                var nf = new Footprint { Name = c.FpName.EndsWith("_GBR") ? c.FpName : c.FpName + "_GBR" };
                int inv = (360 - r) % 360;
                for (int i = 0; i < P.Count; i++)
                {
                    var (lx, ly) = Rot(gp[i].X - X, gp[i].Y - Y, inv);
                    double w = r % 180 != 0 ? gp[i].H : gp[i].W, h = r % 180 != 0 ? gp[i].W : gp[i].H;
                    var shp = gp[i].Shape == 'R' ? PadShape.Rect : gp[i].Shape == 'O' ? PadShape.Oval : (Math.Abs(w - h) < 0.01 ? PadShape.Circle : PadShape.Oval);
                    nf.Pads.Add(new PadDef { Name = P[i].Name, X = Math.Round(lx, 4), Y = Math.Round(ly, 4), W = Math.Round(w, 3), H = Math.Round(h, 3), Drill = P[i].Drill, Smd = P[i].Smd, Shape = shp });
                }
                double x1 = nf.Pads.Min(p => p.X - p.W / 2), x2 = nf.Pads.Max(p => p.X + p.W / 2), y1 = nf.Pads.Min(p => p.Y - p.H / 2), y2 = nf.Pads.Max(p => p.Y + p.H / 2);
                const double sm = 0.3;
                nf.Silk.Add(new[] { x1 - sm, y1 - sm, x2 + sm, y1 - sm }); nf.Silk.Add(new[] { x2 + sm, y1 - sm, x2 + sm, y2 + sm });
                nf.Silk.Add(new[] { x2 + sm, y2 + sm, x1 - sm, y2 + sm }); nf.Silk.Add(new[] { x1 - sm, y2 + sm, x1 - sm, y1 - sm });
                nf.Courtyard = new RectD(Math.Round(x1 - 0.5, 3), Math.Round(y1 - 0.5, 3), Math.Round(x2 + 0.5, 3), Math.Round(y2 + 0.5, 3));
                c.Fp = nf; c.FpName = nf.Name; res.NewFootprints++;
            }
            c.X = Math.Round(X, 4); c.Y = Math.Round(Y, 4); c.Rot = r; c.Locked = true;
            res.Placed++;
        }
        res.Board = b;
        Say($"배치 {res.Placed}개 (풋프린트를 거버 패드로 새로 만든 부품 {res.NewFootprints}개), 못 맞춘 부품 {res.Unplaced.Count}개");
        return res;
    }

    // ---------------- 넷 맞추기 (담금질) ----------------
    class Assignment
    {
        const double WD = 3.0, WS = 0.3, BONUS = 1.5;
        readonly Ctx c; readonly List<Cand>[] cands;
        readonly (int I, int n, int g)[][][] CP;       // [comp][cand][pad]
        readonly int[][] siteOf;                        // [comp][cand] → 자리 번호
        readonly Dictionary<int, Dictionary<int, List<int>>> bySite = new();   // 자리 → comp → cand 들
        readonly int[][] sitesOfComp;
        readonly int[] refs;
        public readonly int[] Cur;
        readonly Dictionary<int, int> owner = new();   // 거버 패드 → comp
        readonly Dictionary<long, int> cnt = new();
        readonly Dictionary<int, int> totI = new(), totN = new();
        public double Score;
        readonly Random rnd;
        readonly int[][] sitePads;

        public Assignment(Ctx ctx, Board b, List<Cand>[] cands, int seed)
        {
            c = ctx; this.cands = cands; rnd = new Random(seed);
            int n = b.Components.Count;
            CP = new (int, int, int)[n][][]; siteOf = new int[n][]; Cur = Enumerable.Repeat(-1, n).ToArray();
            var siteIds = new Dictionary<string, int>(); var sp = new List<int[]>();
            for (int ci = 0; ci < n; ci++)
            {
                var comp = b.Components[ci];
                CP[ci] = cands[ci].Select(cd => cd.M.Select((g, p) => (ctx.Isl[g], comp.PadNet.Length > p ? comp.PadNet[p] : 0, g)).ToArray()).ToArray();
                siteOf[ci] = new int[cands[ci].Count];
                for (int k = 0; k < cands[ci].Count; k++)
                {
                    var sorted = cands[ci][k].M.OrderBy(v => v).ToArray();
                    var key = string.Join(",", sorted);
                    if (!siteIds.TryGetValue(key, out var sid)) { sid = siteIds.Count; siteIds[key] = sid; sp.Add(sorted); }
                    siteOf[ci][k] = sid;
                    if (!bySite.TryGetValue(sid, out var d)) bySite[sid] = d = new();
                    if (!d.TryGetValue(ci, out var l)) d[ci] = l = new();
                    l.Add(k);
                }
            }
            sitePads = sp.ToArray();
            sitesOfComp = siteOf.Select(s => s.Distinct().ToArray()).ToArray();
            refs = Enumerable.Range(0, n).Where(i => cands[i].Count > 0).ToArray();
            // 처음: 후보 적은 부품부터, 이미 놓인 같은 넷이 많은 자리로
            foreach (var ci in refs.OrderBy(i => cands[i].Count))
            {
                int bk = -1; double bs = double.MinValue;
                for (int k = 0; k < cands[ci].Count; k++)
                {
                    if (CP[ci][k].Any(t => owner.ContainsKey(t.g))) continue;
                    double s = CP[ci][k].Count(t => t.n != 0 && cnt.GetValueOrDefault(Key(t.I, t.n)) > 0) + rnd.NextDouble() * 0.5;
                    if (s > bs) { bs = s; bk = k; }
                }
                if (bk >= 0) Place(ci, bk);
            }
        }

        static long Key(int I, int n) => ((long)I << 32) ^ (uint)n;

        void Add(int I, int n, int sgn)
        {
            if (n == 0) return;
            long k = Key(I, n);
            int cIn = cnt.GetValueOrDefault(k), tI = totI.GetValueOrDefault(I), tN = totN.GetValueOrDefault(n);
            if (sgn > 0)
            {
                Score += cIn - WD * (tI - cIn) - WS * (tN - cIn) + BONUS;
                cnt[k] = cIn + 1; totI[I] = tI + 1; totN[n] = tN + 1;
            }
            else
            {
                cIn--; tI--; tN--;
                cnt[k] = cIn; totI[I] = tI; totN[n] = tN;
                Score -= cIn - WD * (tI - cIn) - WS * (tN - cIn) + BONUS;
            }
        }
        void Place(int ci, int k) { Cur[ci] = k; foreach (var t in CP[ci][k]) { Add(t.I, t.n, 1); owner[t.g] = ci; } }
        void Unplace(int ci) { int k = Cur[ci]; Cur[ci] = -1; foreach (var t in CP[ci][k]) { Add(t.I, t.n, -1); owner.Remove(t.g); } }
        int BestOn(int ci, int sid)
        {
            int bk = -1; double bs = double.MinValue;
            foreach (var k in bySite[sid][ci]) { Place(ci, k); if (Score > bs) { bs = Score; bk = k; } Unplace(ci); }
            return bk;
        }
        HashSet<int> Occ(int sid, int self) { var o = new HashSet<int>(); foreach (var g in sitePads[sid]) if (owner.TryGetValue(g, out var w) && w != self) o.Add(w); return o; }

        public void Anneal(int N, double T0, CancellationToken ct, Action<int>? prog)
        {
            if (refs.Length == 0) return;
            for (int it = 0; it < N; it++)
            {
                if ((it & 0xFFFF) == 0) { ct.ThrowIfCancellationRequested(); prog?.Invoke((int)(100L * it / N)); }
                double T = T0 * (1 - (double)it / N) + 0.02;
                int r = refs[rnd.Next(refs.Length)];
                int s = sitesOfComp[r][rnd.Next(sitesOfComp[r].Length)];
                int prev = Cur[r]; double old = Score;
                var occ = Occ(s, r);
                if (occ.Count == 0)
                {
                    if (prev >= 0) Unplace(r);
                    int k = BestOn(r, s); Place(r, k);
                    if (prev >= 0 && k == prev) continue;
                    if (Score < old && rnd.NextDouble() > Math.Exp((Score - old) / T)) { Unplace(r); if (prev >= 0) Place(r, prev); }
                }
                else if (occ.Count == 1)
                {
                    int r2 = occ.First(); int prev2 = Cur[r2];
                    if (siteOf[r2][prev2] != s) continue;
                    if (prev < 0)
                    {
                        Unplace(r2); int k = BestOn(r, s); Place(r, k);
                        if (Score < old && rnd.NextDouble() > Math.Exp((Score - old) / T)) { Unplace(r); Place(r2, prev2); }
                        continue;
                    }
                    int so = siteOf[r][prev];
                    if (!bySite[so].ContainsKey(r2)) continue;
                    Unplace(r); Unplace(r2);
                    int k1 = BestOn(r, s); Place(r, k1); int k2 = BestOn(r2, so); Place(r2, k2);
                    if (Score < old && rnd.NextDouble() > Math.Exp((Score - old) / T)) { Unplace(r); Unplace(r2); Place(r, prev); Place(r2, prev2); }
                }
            }
        }

        /// <summary>한 부품 옮기기 / 자리 뺏고 밀려난 부품은 가장 좋은 빈자리로 — 더 나아지지 않을 때까지</summary>
        public void Polish(CancellationToken ct)
        {
            bool improved = true; int rounds = 0;
            while (improved && rounds++ < 20)
            {
                improved = false;
                foreach (var r in refs)
                {
                    ct.ThrowIfCancellationRequested();
                    foreach (var s in sitesOfComp[r])
                    {
                        int prev = Cur[r]; double old = Score;
                        var occ = Occ(s, r);
                        if (occ.Count == 0)
                        {
                            if (prev >= 0) Unplace(r);
                            int k = BestOn(r, s); Place(r, k);
                            if (Score > old + 1e-9) improved = true;
                            else { Unplace(r); if (prev >= 0) Place(r, prev); }
                        }
                        else if (occ.Count == 1 && prev >= 0)
                        {
                            int r2 = occ.First(); int prev2 = Cur[r2];
                            if (siteOf[r2][prev2] != s) continue;
                            Unplace(r); Unplace(r2);
                            int k = BestOn(r, s); Place(r, k);
                            int bk = -1; double bs = Score;
                            foreach (var s2 in sitesOfComp[r2])
                            {
                                if (sitePads[s2].Any(g => owner.ContainsKey(g))) continue;
                                int kk = BestOn(r2, s2); Place(r2, kk); if (Score > bs) { bs = Score; bk = kk; } Unplace(r2);
                            }
                            if (bk >= 0) Place(r2, bk);
                            if (Score > old + 1e-9) improved = true;
                            else { Unplace(r); if (Cur[r2] >= 0) Unplace(r2); Place(r, prev); Place(r2, prev2); }
                        }
                    }
                }
            }
        }

        /// <summary>못 놓은 부품을 빈자리 중 가장 나은 곳에 (점수가 너무 나빠지면 안 놓음)</summary>
        public void Fill(double threshold)
        {
            while (true)
            {
                int br = -1, bk = -1; double bd = double.MinValue;
                foreach (var r in refs)
                {
                    if (Cur[r] >= 0) continue;
                    foreach (var s in sitesOfComp[r])
                    {
                        if (sitePads[s].Any(g => owner.ContainsKey(g))) continue;
                        double old = Score; int k = BestOn(r, s); Place(r, k); double d = Score - old; Unplace(r);
                        if (d > bd) { bd = d; br = r; bk = k; }
                    }
                }
                if (br < 0 || bd < threshold) break;
                Place(br, bk);
            }
        }
    }
}
