// yPCBArtwork - 동박 채우기 (copper pour / 폴리곤 pour)
//
//  - 규칙 PourNets: "넷:레이어" 목록 (예 "GND:B, 3.3V:T", 레이어 T=TOP B=BOTTOM 1=IN1 2=IN2, 생략 시 B)
//    4층 보드의 내층(IN1/IN2)은 평면 전용: 해당 넷은 트랙 배선에서 빠지고 비아/TH 패드로 연결
//  - 배선 격자(Grid) 위의 정사각 셀로 채움. 셀은 다른 넷 동박에서 (PourClearance + 셀 반대각선) 이상 떨어져야 함
//  - 4-연결 영역으로 나누고, 자기 넷 동박(패드/트랙/비아)에 닿지 않는 섬(island)은 제거
//  - 영역(섬) 하나가 Pour 하나: 연결성 계산에서 독립된 동박 조각으로 취급
//  - 출력: 세로로 합친 직사각형 목록 → Gerber G36/G37 영역
//  - 써멀 릴리프 (Rules.ThermalRelief, 기본 켬): 자기 넷 패드(SMD·스루홀)도 다른 넷 패드처럼 둘레를 비우고
//    상하좌우 4개 스포크(Spokes)로만 잇는다. 다른 넷 동박·외곽 여유에 걸리는 스포크는 뺀다. 비아는 통째로 덮음
using System.Text.Json.Serialization;

namespace YPcb.Core;

public class Pour
{
    public int Net, Layer;
    public double G;
    public List<int[]> Rects = new();   // [i0, j0, i1, j1] 셀 범위 (포함)
    /// <summary>써멀 릴리프 스포크 [x1, y1, x2, y2, w]: (x1,y1) 패드 가장자리 → (x2,y2) 동박 셀 경계. 동박과 같은 넷 구리</summary>
    public List<double[]> Spokes = new();

    [JsonIgnore] Dictionary<int, List<(int a, int b)>>? rows;
    Dictionary<int, List<(int a, int b)>> Rows()
    {
        if (rows != null) return rows;
        rows = new();
        foreach (var r in Rects)
            for (int j = r[1]; j <= r[3]; j++)
            {
                if (!rows.TryGetValue(j, out var l)) rows[j] = l = new();
                l.Add((r[0], r[2]));
            }
        return rows;
    }
    public bool ContainsCell(int i, int j)
    {
        if (!Rows().TryGetValue(j, out var l)) return false;
        foreach (var (a, b) in l) if (i >= a && i <= b) return true;
        return false;
    }
    public bool ContainsPt(double x, double y) => ContainsCell((int)Math.Round(x / G), (int)Math.Round(y / G));
    public RectD Bounds()
    {
        if (Rects.Count == 0) return new RectD(0, 0, 0, 0);
        int i0 = Rects.Min(r => r[0]), j0 = Rects.Min(r => r[1]), i1 = Rects.Max(r => r[2]), j1 = Rects.Max(r => r[3]);
        double x1 = (i0 - 0.5) * G, y1 = (j0 - 0.5) * G, x2 = (i1 + 0.5) * G, y2 = (j1 + 0.5) * G;
        foreach (var s in Spokes ?? new())
        {
            double h = s[4] / 2;
            x1 = Math.Min(x1, Math.Min(s[0], s[2]) - h); y1 = Math.Min(y1, Math.Min(s[1], s[3]) - h);
            x2 = Math.Max(x2, Math.Max(s[0], s[2]) + h); y2 = Math.Max(y2, Math.Max(s[1], s[3]) + h);
        }
        return new RectD(x1, y1, x2, y2);
    }
    public long CellCount => Rects.Sum(r => (long)(r[2] - r[0] + 1) * (r[3] - r[1] + 1));
}

public class PourSpec
{
    public int Net;
    public int[] Layers = Array.Empty<int>();

    public const int IN1 = 2, IN2 = 3;
    public bool Inner => Layers.Any(l => l >= IN1);
    public static string LayerName(int l) => l switch { 0 => "TOP", 1 => "BOTTOM", 2 => "IN1", 3 => "IN2", _ => "?" };

    /// <summary>"GND:B, 3.3V:T, AGND:TB, GND:1, 3.3V:2" 해석 (단면 보드는 BOTTOM 만, 내층은 4층 보드만)</summary>
    public static List<PourSpec> Parse(Board b)
    {
        var o = new List<PourSpec>();
        foreach (var tok in (b.Rules.PourNets ?? "").Split(',', ';'))
        {
            var t = tok.Trim();
            if (t.Length == 0) continue;
            string name = t, lay = "B";
            int c = t.LastIndexOf(':');
            if (c > 0) { name = t[..c].Trim(); lay = t[(c + 1)..].Trim().ToUpperInvariant(); }
            var net = b.Nets.FirstOrDefault(n => string.Equals(n.Name, name, StringComparison.OrdinalIgnoreCase));
            if (net == null) continue;
            var layers = new List<int>();
            if (b.Rules.Layers == 4)
            {
                if (lay.Contains("IN1") || lay.Contains('1')) layers.Add(IN1);
                if (lay.Contains("IN2") || lay.Contains('2')) layers.Add(IN2);
            }
            var outer = lay.Replace("IN1", "").Replace("IN2", "");
            if (outer.Contains('T') && b.Rules.Layers != 1) layers.Add(0);
            if (outer.Contains('B') || layers.Count == 0) layers.Add(1);
            o.Add(new PourSpec { Net = net.Id, Layers = layers.Distinct().ToArray() });
        }
        return o;
    }
    public static HashSet<int> NetIds(Board b) => Parse(b).Select(s => s.Net).ToHashSet();
}

public static class PourFiller
{
    /// <summary>규칙의 모든 pour 넷을 다시 채움 (기존 pour 는 지움)</summary>
    public static void Fill(Board b, Action<string>? log = null)
    {
        b.Pours.Clear();
        var specs = PourSpec.Parse(b);
        if (specs.Count == 0) return;
        var R = b.Rules;
        double g = R.Grid;
        int cols = (int)Math.Floor(b.Width / g) + 1, rows = (int)Math.Floor(b.Height / g) + 1, N = cols * rows;
        double half = g * 0.71;                         // 셀 중심 → 모서리
        double clr = Math.Max(R.PourClearance, R.Clearance);
        var pads = b.AllPads();
        bool thermal = R.ThermalRelief;
        double tGap = Math.Max(R.ThermalGap > 0 ? R.ThermalGap : clr, R.Clearance);   // 써멀 패드 둘레 간격

        foreach (var spec in specs)
            foreach (int L in spec.Layers)
            {
                var cuts = b.CopperCutouts();   // 컷아웃 + 금지 영역 + 둥근 모서리
                var blocked = new bool[N];
                var contact = new bool[N];
                // 보드 외곽
                for (int j = 0; j < rows; j++)
                    for (int i = 0; i < cols; i++)
                    {
                        double x = i * g, y = j * g;
                        double e = Math.Min(Math.Min(x, y), Math.Min(b.Width - x, b.Height - y));
                        if (cuts.Count > 0) e = Cutout.MinDist(cuts, x, y, e);   // 컷아웃·금지 영역·둥근 모서리 둘레
                        if (b.Slots is { Count: > 0 }) e = SlotHole.MinNpthDist(b.Slots, x, y, e);   // 비도금 슬롯홀
                        if (e < R.EdgeClear + half) blocked[j * cols + i] = true;
                    }
                void Mark(double x1, double y1, double x2, double y2, Func<double, double, double> dist, bool own, double gap = -1)
                {
                    double r = own ? 0 : (gap >= 0 ? gap : clr) + half;
                    int i1 = Math.Max(0, (int)Math.Floor((x1 - r) / g)), i2 = Math.Min(cols - 1, (int)Math.Ceiling((x2 + r) / g));
                    int j1 = Math.Max(0, (int)Math.Floor((y1 - r) / g)), j2 = Math.Min(rows - 1, (int)Math.Ceiling((y2 + r) / g));
                    for (int j = j1; j <= j2; j++)
                        for (int i = i1; i <= i2; i++)
                        {
                            double d = dist(i * g, j * g);
                            if (own) { if (d <= 0) contact[j * cols + i] = true; }
                            else if (d < r) blocked[j * cols + i] = true;
                        }
                }
                var thermalPads = new List<PadWorld>();
                foreach (var p in pads)
                {
                    if (!p.OnLayer(L)) continue;
                    bool own = p.Net == spec.Net && p.Net != 0;
                    if (own && thermal && !IsNpth(p)) { thermalPads.Add(p); own = false; }   // 써멀: 다른 넷 패드처럼 비우고 스포크로 잇기
                    Mark(p.X - p.W / 2, p.Y - p.H / 2, p.X + p.W / 2, p.Y + p.H / 2, (x, y) => Geom.PadSegDist(p, x, y, x, y), own,
                        thermalPads.Count > 0 && thermalPads[^1] == p ? tGap : -1);
                }
                foreach (var t in b.Tracks)
                {
                    if (t.Layer != L) continue;
                    Mark(Math.Min(t.X1, t.X2) - t.W / 2, Math.Min(t.Y1, t.Y2) - t.W / 2, Math.Max(t.X1, t.X2) + t.W / 2, Math.Max(t.Y1, t.Y2) + t.W / 2,
                        (x, y) => Geom.PtSegDist(x, y, t.X1, t.Y1, t.X2, t.Y2) - t.W / 2, t.Net == spec.Net);
                }
                foreach (var v in b.Vias)
                    Mark(v.X - v.D / 2, v.Y - v.D / 2, v.X + v.D / 2, v.Y + v.D / 2,
                        (x, y) => Math.Sqrt((x - v.X) * (x - v.X) + (y - v.Y) * (y - v.Y)) - v.D / 2, v.Net == spec.Net);
                foreach (var s in b.Slots ?? new())   // 도금 슬롯홀 링 (내층은 구멍 + 링 크기만큼 비움)
                    if (s.Plated) { var sb = s.Bounds(); Mark(sb.X1, sb.Y1, sb.X2, sb.Y2, (x, y) => s.CenterDist(x, y) - s.OuterR, false); }
                // 앞서 채운 다른 넷 pour (같은 레이어) — 셀 팽창으로 여유 확보
                int k = (int)Math.Ceiling((clr + 2 * half) / g);
                foreach (var other in b.Pours.Where(q => q.Layer == L && q.Net != spec.Net))
                    foreach (var r in other.Rects)
                        for (int j = Math.Max(0, r[1] - k); j <= Math.Min(rows - 1, r[3] + k); j++)
                            for (int i = Math.Max(0, r[0] - k); i <= Math.Min(cols - 1, r[2] + k); i++) blocked[j * cols + i] = true;

                // 써멀 스포크 후보: 패드 가장자리에서 상하좌우로, 처음 만나는 빈 셀까지. 다른 넷 동박·외곽 여유를 지키는 것만
                var spokes = new List<(double[] s, int cell)>();
                int noSpoke = 0;
                foreach (var p in thermalPads)
                {
                    double w = Math.Min(R.ThermalSpoke, Math.Min(p.W, p.H));
                    if (w < 0.05) continue;
                    int got = 0;
                    foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                    {
                        double ext = dx != 0 ? p.W / 2 : p.H / 2;
                        double sx = p.X + dx * ext, sy = p.Y + dy * ext;
                        int cell = -1; double ex = 0, ey = 0;
                        for (double t = 0; t <= tGap + 2 * half + 3 * g; t += g / 4)
                        {
                            double x = sx + dx * t, y = sy + dy * t;
                            int ci = (int)Math.Round(x / g), cj = (int)Math.Round(y / g);
                            if (ci < 0 || cj < 0 || ci >= cols || cj >= rows) break;
                            int c = cj * cols + ci;
                            if (blocked[c]) continue;
                            if (Geom.PadSegDist(p, ci * g, cj * g, ci * g, cj * g) < tGap) continue;   // 아직 패드 둘레 안
                            cell = c;
                            ex = dx != 0 ? (ci - dx * 0.5) * g : p.X;   // 셀 경계에서 끝
                            ey = dy != 0 ? (cj - dy * 0.5) * g : p.Y;
                            break;
                        }
                        if (cell < 0 || (ex - sx) * dx + (ey - sy) * dy <= 0) continue;
                        if (!SpokeOk(b, L, spec.Net, pads, sx, sy, ex, ey, w, clr)) continue;
                        contact[cell] = true;
                        spokes.Add((new[] { sx, sy, ex, ey, w }, cell));
                        got++;
                    }
                    if (got == 0) noSpoke++;
                }

                // 4-연결 영역 → 자기 넷 동박에 닿는 영역만 유지
                var label = new int[N];
                int lab = 0, kept = 0, removed = 0;
                var stack = new Stack<int>();
                for (int s0 = 0; s0 < N; s0++)
                {
                    if (blocked[s0] || label[s0] != 0) continue;
                    lab++;
                    var cells = new List<int>();
                    bool touches = false;
                    stack.Push(s0); label[s0] = lab;
                    while (stack.Count > 0)
                    {
                        int c = stack.Pop(); cells.Add(c);
                        if (contact[c]) touches = true;
                        int ci = c % cols, cj = c / cols;
                        if (ci > 0) Visit(c - 1); if (ci < cols - 1) Visit(c + 1);
                        if (cj > 0) Visit(c - cols); if (cj < rows - 1) Visit(c + cols);
                    }
                    void Visit(int n) { if (!blocked[n] && label[n] == 0) { label[n] = lab; stack.Push(n); } }
                    if (!touches || cells.Count < 4) { removed++; continue; }
                    var pq = new Pour { Net = spec.Net, Layer = L, G = g, Rects = ToRects(cells, cols) };
                    foreach (var (sp, cell) in spokes) if (label[cell] == lab) pq.Spokes.Add(sp);
                    b.Pours.Add(pq);
                    kept++;
                }
                int nSp = b.Pours.Where(q => q.Net == spec.Net && q.Layer == L).Sum(q => q.Spokes.Count);
                log?.Invoke($"  동박 채우기 {b.NetName(spec.Net)} ({PourSpec.LayerName(L)}): 영역 {kept}개, 고립 섬 {removed}개 제거"
                    + (thermal ? $", 써멀 패드 {thermalPads.Count}개 · 스포크 {nSp}개" + (noSpoke > 0 ? $" (스포크를 못 낸 패드 {noSpoke}개)" : "") : ""));
            }
    }

    static bool IsNpth(PadWorld p) => Gerber.IsNpth(p);

    /// <summary>스포크 (x1,y1)-(x2,y2) 폭 w 가 다른 넷 동박·외곽·컷아웃·슬롯홀·다른 넷 동박 채우기와 간격을 지키는가</summary>
    static bool SpokeOk(Board b, int L, int net, List<PadWorld> pads, double x1, double y1, double x2, double y2, double w, double clr)
    {
        var R = b.Rules; double h = w / 2, need = clr + h; var cuts = b.CopperCutouts();
        double bx1 = Math.Min(x1, x2) - need - 2, by1 = Math.Min(y1, y2) - need - 2, bx2 = Math.Max(x1, x2) + need + 2, by2 = Math.Max(y1, y2) + need + 2;
        bool Near(double ax1, double ay1, double ax2, double ay2) => !(ax2 < bx1 || ax1 > bx2 || ay2 < by1 || ay1 > by2);
        // 외곽 / 컷아웃 / 비도금 슬롯홀
        int n = Math.Max(1, (int)Math.Ceiling(Math.Sqrt((x2 - x1) * (x2 - x1) + (y2 - y1) * (y2 - y1)) / 0.05));
        for (int k = 0; k <= n; k++)
        {
            double x = x1 + (x2 - x1) * k / n, y = y1 + (y2 - y1) * k / n;
            double e = Math.Min(Math.Min(x, y), Math.Min(b.Width - x, b.Height - y));
            if (cuts.Count > 0) e = Cutout.MinDist(cuts, x, y, e);
            if (b.Slots is { Count: > 0 }) e = SlotHole.MinNpthDist(b.Slots, x, y, e);
            if (e < R.EdgeClear + h) return false;
        }
        foreach (var p in pads)
        {
            if (p.Net == net && p.Net != 0) continue;
            if (!p.OnLayer(L) && !(L >= PourSpec.IN1 && !p.Smd)) continue;
            if (!Near(p.X - p.W / 2, p.Y - p.H / 2, p.X + p.W / 2, p.Y + p.H / 2)) continue;
            if (Geom.PadSegDist(p, x1, y1, x2, y2) < need) return false;
        }
        foreach (var t in b.Tracks)
        {
            if (t.Layer != L || t.Net == net) continue;
            if (!Near(Math.Min(t.X1, t.X2), Math.Min(t.Y1, t.Y2), Math.Max(t.X1, t.X2), Math.Max(t.Y1, t.Y2))) continue;
            if (Geom.SegSegDist(x1, y1, x2, y2, t.X1, t.Y1, t.X2, t.Y2) - t.W / 2 < need) return false;
        }
        foreach (var v in b.Vias)
        {
            if (v.Net == net || !Near(v.X, v.Y, v.X, v.Y)) continue;
            if (Geom.PtSegDist(v.X, v.Y, x1, y1, x2, y2) - v.D / 2 < need) return false;
        }
        foreach (var s in b.Slots ?? new())
            if (s.Plated && s.Valid && s.SegCenterDist(x1, y1, x2, y2) - s.OuterR < need) return false;
        foreach (var q in b.Pours)
        {
            if (q.Layer != L || q.Net == net) continue;
            double G = q.G, half = G * 0.71;
            for (int j = (int)Math.Floor(by1 / G); j <= (int)Math.Ceiling(by2 / G); j++)
                for (int i = (int)Math.Floor(bx1 / G); i <= (int)Math.Ceiling(bx2 / G); i++)
                    if (q.ContainsCell(i, j) && Geom.PtSegDist(i * G, j * G, x1, y1, x2, y2) - half < need) return false;
        }
        return true;
    }

    // 셀 목록 → 행 단위 구간 → 같은 구간이 이어지는 행끼리 세로 병합한 직사각형
    static List<int[]> ToRects(List<int> cells, int cols)
    {
        var byRow = cells.GroupBy(c => c / cols).OrderBy(gq => gq.Key);
        var open = new Dictionary<(int, int), int[]>();
        var done = new List<int[]>();
        int prevRow = int.MinValue;
        foreach (var row in byRow)
        {
            int j = row.Key;
            var xs = row.Select(c => c % cols).OrderBy(x => x).ToList();
            var runs = new List<(int, int)>();
            int a = xs[0], p = xs[0];
            for (int q = 1; q < xs.Count; q++) { if (xs[q] == p + 1) { p = xs[q]; continue; } runs.Add((a, p)); a = p = xs[q]; }
            runs.Add((a, p));
            var next = new Dictionary<(int, int), int[]>();
            foreach (var run in runs)
            {
                if (j == prevRow + 1 && open.TryGetValue(run, out var r)) { r[3] = j; next[run] = r; open.Remove(run); }
                else next[run] = new[] { run.Item1, j, run.Item2, j };
            }
            done.AddRange(open.Values);
            open = next; prevRow = j;
        }
        done.AddRange(open.Values);
        return done;
    }
}
