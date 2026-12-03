// yPCBArtwork - 그리드 기반 A* 미로(Maze) 자동배선기
//
//  - 2층(TOP/BOTTOM) 8방향(45°) 배선, 비아 자동 삽입
//  - 설계규칙: 트랙폭(신호/전원), 클리어런스, 비아 크기, 보드 외곽 여유
//    → 신호/전원/비아 3종의 금지영역 맵을 미리 계산해 셀 조회만으로 DRC 보장
//  - 레이어 선호 방향(TOP=수평, BOTTOM=수직), 꺾임 비용, 비아 비용
//  - 넷 단위 Prim 트리 확장 (기존 배선 어디에나 T 분기), 고정 배선은 그룹으로 취급
//  - 창(window) 탐색 → 실패 시 전체 탐색
//  - 핀 사이 통로: 같은 부품의 이웃 패드 사이 가운데에 격자선이 없으면 그 자리에 격자선을 더함
//    (부품이 격자에 맞지 않게 놓여도 2.54mm 피치 핀 사이로 트랙이 지나감). 격자선은 xs/ys 배열,
//    더한 선 위로는 직선(가로·세로)만 다니고 45° 는 원래 격자점끼리만 → 대각선 모양은 그대로
//  - Rip-up & Reroute: 다른 넷 배선을 "부드러운 장애물"로 보고 경로를 찾은 뒤
//    가로막는 넷을 뜯어내고 다시 배선
//  - 혼잡 이력(history) 비용 + 반복(iteration): 실패 넷 우선 재배선, 최선 결과 유지
//  - 동박 채우기(pour) 넷(GND 등): 일반 배선에서 빼고, SMD 패드는 비아로 평면까지 fanout,
//    나머지 배선 후 pour 를 채우고, pour 가 못 이은 부분만 트랙으로 마무리
//
//  사용법:  var r = new Router(board, log); while (!r.Done) r.Step();
namespace YPcb.Core;

public class Router
{
    const int CLS_SIG = 0, CLS_PWR = 1, CLS_VIA = 2, CLS_NECK = 3, NCLS = 4;
    static readonly double SQ2 = Math.Sqrt(2);
    static readonly int[] DX = { 1, 0, -1, 0, 1, -1, -1, 1 };
    static readonly int[] DY = { 0, 1, 0, -1, 1, 1, -1, -1 };
    static readonly int[] Angle = { 0, 2, 4, 6, 1, 3, 5, 7 }; // 방향 → 45° 단위 각도

    // ---------- 최소 이진 힙 ----------
    sealed class Heap
    {
        double[] k = new double[1 << 16]; int[] v = new int[1 << 16];
        public int Count;
        public void Clear() => Count = 0;
        public void Push(double key, int val)
        {
            if (Count >= k.Length) { Array.Resize(ref k, k.Length * 2); Array.Resize(ref v, v.Length * 2); }
            int i = Count++;
            while (i > 0)
            {
                int p = (i - 1) >> 1;
                if (k[p] <= key) break;
                k[i] = k[p]; v[i] = v[p]; i = p;
            }
            k[i] = key; v[i] = val;
        }
        public int Pop()
        {
            int top = v[0], n = --Count;
            double key = k[n]; int val = v[n], i = 0;
            while (true)
            {
                int l = 2 * i + 1;
                if (l >= n) break;
                int r = l + 1, c = (r < n && k[r] < k[l]) ? r : l;
                if (k[c] >= key) break;
                k[i] = k[c]; v[i] = v[c]; i = c;
            }
            k[i] = key; v[i] = val;
            return top;
        }
    }

    class Result { public List<int> Path = new(); public List<int> Soft = new(); }
    class Group { public int Pads; public List<int> Cells = new(); public List<(double x, double y)> Pts = new(); }
    class Best { public int Fail; public Dictionary<int, int> Failed = new(); public List<Track> Tracks = new(); public List<Via> Vias = new(); }

    readonly Board b;
    readonly Action<string> log;
    readonly double g, margin, maxR;
    readonly double[] xs, ys;              // 격자선 좌표 (mm): 일정 간격 g + 핀 사이 통로선
    readonly double[] ux, uy;              // 격자선 좌표 (g 단위): 원래 격자선은 정확히 정수 (비용 계산이 예전과 똑같게)
    readonly int[] dxP, dxM, dyP, dyM;     // 대각선 이웃: 원래 격자점에서 ±g 떨어진 원래 격자점 인덱스 (없으면 -1)
    readonly double[] marg;   // 클래스별 여유: neck 은 직선 탈출이라 작게 (0.5mm 피치 패드 사이 통과용)
    readonly int cols, rows, N;
    readonly bool twoLayer;
    readonly bool[] layerOK;
    readonly double[] radii, edgeR;
    readonly int[][][] fixMap, trkMap;   // [class][layer][cell]
    readonly int[][] pinMap, pinId;       // [layer][cell]
    readonly bool[][] neck;               // 파인피치 패드 주변: 좁은 트랙(neck) 허용 영역
    readonly double neckW;
    readonly int[] tgt, seen, closed, came, ban;   // ban: 이번 넷에서 쓰지 않을 상태 (= tstamp)
    readonly float[] gs, hist;
    readonly sbyte[] dir;
    readonly byte[] soft;
    readonly Heap heap = new();
    readonly List<PadWorld> pads;
    readonly Dictionary<(int, int), int> padIdx = new();
    int stamp, tstamp;
    int maxRip;
    readonly int maxRip0, maxExpand = 3_000_000;
    List<Net> queue, order;
    Dictionary<int, int> ripCount = new();
    Dictionary<int, int> failed = new();
    Best? best;
    // 동박 채우기
    readonly List<PourSpec> pourSpecs;
    readonly HashSet<int> pourNets;
    readonly bool[] pourLayer = new bool[2];
    readonly bool pourPhase;
    readonly HashSet<Track> fixedT = new();   // 이 라우터가 건드리지 않는 기존 배선 (fanout, 이전 단계 결과)
    readonly HashSet<Via> fixedV = new();
    HashSet<int> domain = new();              // 이 라우터가 배선하는 넷

    public bool Done { get; private set; }
    public int Iter { get; private set; } = 1;
    public int MaxIter { get; }
    /// <summary>CPU(핀 32개 이상 IC) 신호 넷을 먼저 배선</summary>
    public static bool CpuFirst = true;
    /// <summary>레이어 선호 방향 벌점 (TOP 가로, BOTTOM 세로)</summary>
    public static double LayerPref = 0.6;
    /// <summary>핀 사이 통로 격자선 (끄면 예전처럼 일정 간격 격자만)</summary>
    public static bool PinChannels = true;
    /// <summary>더한 핀 사이 통로 격자선 수 (가로선 + 세로선)</summary>
    public int ChannelLines { get; }
    public int StepCount { get; private set; }
    public int TotalConn { get; }
    public int Unrouted { get; private set; }
    public Net? Current { get; private set; }
    public int Remaining => queue.Count;
    public int FailCount => failed.Values.Sum();

    public Router(Board board, Action<string>? onLog = null, int? iterations = null, int? maxRipOverride = null,
        bool keepTracks = false, HashSet<int>? onlyNets = null, bool pourPhase = true)
    {
        b = board; log = onLog ?? (_ => { });
        var R = board.Rules;
        g = R.Grid;
        twoLayer = R.Layers != 1;
        layerOK = twoLayer ? new[] { true, true } : new[] { false, true }; // 단면 = BOTTOM 만
        neckW = Math.Min(R.NeckWidth, R.TrackWidth);
        radii = new[] { R.Clearance + R.TrackWidth / 2, R.Clearance + R.PowerWidth / 2, R.Clearance + R.ViaDia / 2, R.Clearance + neckW / 2 };
        edgeR = new[] { R.EdgeClear + R.TrackWidth / 2, R.EdgeClear + R.PowerWidth / 2, R.EdgeClear + R.ViaDia / 2, R.EdgeClear + neckW / 2 };
        margin = g * 0.24;   // 대각선 선분의 격자 양자화 오차 여유
        marg = new[] { margin, margin, margin, g * 0.04 };
        maxR = radii.Max() + margin;
        pads = board.AllPads();
        var (chX, chY) = PinChannels ? ChannelLinesFor(pads, g, radii[CLS_SIG] + margin) : (new List<double>(), new List<double>());
        bool[] regX, regY;
        (xs, regX) = Lines(board.Width, g, chX);
        (ys, regY) = Lines(board.Height, g, chY);
        ChannelLines = xs.Length + ys.Length - (int)Math.Floor(board.Width / g) - (int)Math.Floor(board.Height / g) - 2;
        ux = xs.Select((v, i) => regX[i] ? Math.Round(v / g) : v / g).ToArray();
        uy = ys.Select((v, i) => regY[i] ? Math.Round(v / g) : v / g).ToArray();
        (dxP, dxM) = DiagSteps(xs, regX, g);
        (dyP, dyM) = DiagSteps(ys, regY, g);
        cols = xs.Length;
        rows = ys.Length;
        N = cols * rows;
        int[][][] Maps() => Enumerable.Range(0, NCLS).Select(_ => new[] { new int[N], new int[N] }).ToArray();
        neck = new[] { new bool[N], new bool[N] };
        fixMap = Maps(); trkMap = Maps();
        pinMap = new[] { new int[N], new int[N] };
        pinId = new[] { new int[N], new int[N] };
        tgt = new int[2 * N]; ban = new int[2 * N]; seen = new int[2 * N]; closed = new int[2 * N]; came = new int[2 * N];
        gs = new float[2 * N]; hist = new float[2 * N]; dir = new sbyte[2 * N]; soft = new byte[2 * N];
        maxRip = maxRipOverride ?? R.Passes; maxRip0 = maxRip;
        MaxIter = Math.Max(1, iterations ?? R.Iterations);

        for (int i = 0; i < pads.Count; i++) padIdx[(pads[i].CompIndex, pads[i].Idx)] = i;
        pourSpecs = PourSpec.Parse(board);
        pourNets = pourSpecs.Select(sp => sp.Net).ToHashSet();
        foreach (var sp in pourSpecs) foreach (int L in sp.Layers) if (L < 2) pourLayer[L] = true;
        this.pourPhase = pourPhase && pourSpecs.Count > 0;
        BuildStatic();

        if (keepTracks)
        {   // 기존 배선/pour 를 고정 장애물로 유지
            foreach (var t in board.Tracks) if (!t.Locked) { fixedT.Add(t); MarkSeg(fixMap, t); }
            foreach (var v in board.Vias) if (!v.Locked) { fixedV.Add(v); MarkVia(fixMap, v); }
            foreach (var q in board.Pours) MarkPour(fixMap, q);
        }
        else
        {   // 기존 자동배선 제거 (locked 유지)
            board.Tracks = board.Tracks.Where(t => t.Locked).ToList();
            board.Vias = board.Vias.Where(v => v.Locked).ToList();
            board.Pours.Clear();
        }
        RebuildTracks(null);
        if (this.pourPhase && (R.PourFanout || pourSpecs.Any(sp => sp.Inner))) Fanout();

        // 넷 순서: 추정 길이(MST) 짧은 순 (pour 넷은 pour 단계에서 처리)
        queue = board.Nets.Where(n => n.Pads.Count >= 2 &&
            (onlyNets != null ? onlyNets.Contains(n.Id) : !(this.pourPhase && pourNets.Contains(n.Id) && (R.PourExclude || pourSpecs.First(sp => sp.Net == n.Id).Inner)))).OrderBy(Estimate).ToList();
        // CPU 처럼 핀 많은 IC 의 신호 넷 먼저 (핀 사이가 가장 붐비므로 그쪽이 먼저 길을 잡게)
        if (CpuFirst)
        {
            var bigC = b.Components.Select((c, i) => (c, i)).Where(t => t.c.Fp.Pads.Count >= 32 && !System.Text.RegularExpressions.Regex.IsMatch(t.c.Ref, "^(J|P|CN|CON|X)\\d", System.Text.RegularExpressions.RegexOptions.IgnoreCase)).Select(t => t.i).ToHashSet();
            bool Cpu(Net n) => !b.IsPowerNet(n) && n.Pads.Count <= 16 && n.Pads.Any(p => bigC.Contains(p.Comp));
            queue = queue.Where(Cpu).Concat(queue.Where(n => !Cpu(n))).ToList();
        }
        order = queue.ToList();
        domain = queue.Select(n => n.Id).ToHashSet();
        TotalConn = board.Nets.Where(n => n.Pads.Count > 1).Sum(n => n.Pads.Count - 1);
        Done = queue.Count == 0 && !this.pourPhase;
        log($"배선 그리드 {cols}×{rows} ({g}mm" + (ChannelLines > 0 ? $", 핀 사이 통로선 {ChannelLines}개" : "") + $"), 넷 {queue.Count}개" +
            (this.pourPhase ? $", 동박 채우기 넷: {string.Join(", ", pourSpecs.Select(sp => b.NetName(sp.Net) + "(" + string.Join("+", sp.Layers.Select(PourSpec.LayerName)) + ")"))}" : ""));
    }

    double Estimate(Net net)
    {
        var pts = net.Pads.Select(p => b.PadWorld(p.Comp, p.Pad)).ToList();
        var inT = new List<PadWorld> { pts[0] }; var rest = pts.Skip(1).ToList(); double sum = 0;
        while (rest.Count > 0)
        {
            int bi = 0; double bd = double.MaxValue;
            for (int i = 0; i < rest.Count; i++)
                foreach (var q in inT) { double d = Math.Abs(rest[i].X - q.X) + Math.Abs(rest[i].Y - q.Y); if (d < bd) { bd = d; bi = i; } }
            sum += bd; inT.Add(rest[bi]); rest.RemoveAt(bi);
        }
        return sum;
    }

    // ---------- 격자선 ----------
    // 좌표 → 격자선 인덱스 (배열 a 는 오름차순)
    static int Floor(double[] a, double v)   // a[i] <= v 인 가장 큰 i (없으면 -1)
    {
        int lo = 0, hi = a.Length - 1, r = -1;
        while (lo <= hi) { int m = (lo + hi) >> 1; if (a[m] <= v + 1e-9) { r = m; lo = m + 1; } else hi = m - 1; }
        return r;
    }
    static int Ceil(double[] a, double v)    // a[i] >= v 인 가장 작은 i (없으면 a.Length)
    {
        int lo = 0, hi = a.Length - 1, r = a.Length;
        while (lo <= hi) { int m = (lo + hi) >> 1; if (a[m] >= v - 1e-9) { r = m; hi = m - 1; } else lo = m + 1; }
        return r;
    }
    static int Near(double[] a, double v)    // 가장 가까운 선
    {
        int i = Math.Clamp(Floor(a, v), 0, a.Length - 1);
        return i + 1 < a.Length && Math.Abs(a[i + 1] - v) < Math.Abs(a[i] - v) ? i + 1 : i;
    }
    static int Sgn(double d) => d > 1e-9 ? 1 : d < -1e-9 ? -1 : 0;

    // 일정 간격 격자선 (0, g, 2g, …) + 더할 선 → (좌표, 원래 격자선인가)
    static (double[] lines, bool[] regular) Lines(double size, double g, List<double> extra)
    {
        int n = (int)Math.Floor(size / g) + 1;
        var all = Enumerable.Range(0, n).Select(i => (v: i * g, reg: true)).ToList();
        foreach (double v in extra)
        {
            if (v <= 0 || v >= size) continue;
            int near = (int)Math.Round(v / g);
            if (Math.Abs(v - near * g) < 1e-3) continue;   // 이미 격자선 위
            all.Add((v, false));
        }
        all.Sort((p, q) => p.v.CompareTo(q.v));
        var o = new List<(double v, bool reg)>();
        foreach (var e in all)
            if (o.Count == 0 || e.v - o[^1].v >= 1e-3) o.Add(e);
            else if (e.reg) o[^1] = e;                        // 거의 같은 자리: 원래 선을 남김
        return (o.Select(e => e.v).ToArray(), o.Select(e => e.reg).ToArray());
    }

    // 원래 격자선 i 에서 ±g 떨어진 원래 격자선 (대각선 이동용)
    static (int[] plus, int[] minus) DiagSteps(double[] a, bool[] reg, double g)
    {
        int n = a.Length; var p = new int[n]; var m = new int[n];
        Array.Fill(p, -1); Array.Fill(m, -1);
        int prev = -1;
        for (int i = 0; i < n; i++)
        {
            if (!reg[i]) continue;
            if (prev >= 0 && Math.Abs(a[i] - a[prev] - g) < 1e-6) { p[prev] = i; m[i] = prev; }
            prev = i;
        }
        return (p, m);
    }

    /// <summary>
    /// 핀 사이 통로선: 같은 부품에서 같은 줄로 이웃한 두 패드 사이에 트랙이 지나갈 만큼 틈이 있는데
    /// 일정 간격 격자선 중에는 두 패드에서 need 이상 떨어진 선이 없으면, 틈 가운데에 선을 하나 더함.
    /// (세로선 = 가로로 이웃한 패드 사이, 가로선 = 세로로 이웃한 패드 사이)
    /// </summary>
    public static (List<double> xs, List<double> ys) ChannelLinesFor(List<PadWorld> pads, double g, double need)
    {
        var cx = new List<double>(); var cy = new List<double>();
        foreach (var grp in pads.GroupBy(p => p.CompIndex))
        {
            var list = grp.ToList();
            foreach (var p in list)
            {
                // 오른쪽 이웃 (같은 Y) → 세로 통로선
                PadWorld? qx = null, qy = null;
                foreach (var q in list)
                {
                    if (q == p) continue;
                    if (Math.Abs(q.Y - p.Y) < 1e-3 && q.X > p.X + 1e-3 && (qx == null || q.X < qx.X)) qx = q;
                    if (Math.Abs(q.X - p.X) < 1e-3 && q.Y > p.Y + 1e-3 && (qy == null || q.Y < qy.Y)) qy = q;
                }
                if (qx != null)
                {
                    double Clear(double x) => Math.Min(Geom.PadSegDist(p, x, p.Y, x, p.Y), Geom.PadSegDist(qx, x, p.Y, x, p.Y));
                    Try(cx, (p.X + qx.X) / 2, p.X, qx.X, Clear);
                }
                if (qy != null)
                {
                    double Clear(double y) => Math.Min(Geom.PadSegDist(p, p.X, y, p.X, y), Geom.PadSegDist(qy, p.X, y, p.X, y));
                    Try(cy, (p.Y + qy.Y) / 2, p.Y, qy.Y, Clear);
                }
            }
        }
        void Try(List<double> o, double mid, double a, double c, Func<double, double> clear)
        {
            if (clear(mid) < need) return;   // 가운데로도 못 지나가는 좁은 틈 (파인피치 등)
            for (long k = (long)Math.Ceiling(a / g); k * g < c; k++)
                if (k * g > a && clear(k * g) >= need) return;   // 원래 격자선으로 지나갈 수 있음
            o.Add(mid);
        }
        static List<double> Dedup(List<double> v) { v.Sort(); var o = new List<double>(); foreach (double x in v) if (o.Count == 0 || x - o[^1] >= 1e-3) o.Add(x); return o; }
        return (Dedup(cx), Dedup(cy));
    }

    // ---------- 장애물 맵 ----------
    void MarkCore(int[][][] M, int net, double x1, double y1, double x2, double y2, Func<double, double, double> dist, int[] layers, int[]? clip)
    {
        int i1 = Math.Max(0, Floor(xs, x1 - maxR)), i2 = Math.Min(cols - 1, Ceil(xs, x2 + maxR));
        int j1 = Math.Max(0, Floor(ys, y1 - maxR)), j2 = Math.Min(rows - 1, Ceil(ys, y2 + maxR));
        if (clip != null) { i1 = Math.Max(i1, clip[0]); j1 = Math.Max(j1, clip[1]); i2 = Math.Min(i2, clip[2]); j2 = Math.Min(j2, clip[3]); }
        for (int j = j1; j <= j2; j++)
        {
            double cy = ys[j];
            for (int i = i1; i <= i2; i++)
            {
                double d = dist(xs[i], cy);
                if (d >= maxR) continue;
                int idx = j * cols + i;
                for (int k = 0; k < NCLS; k++)
                {
                    if (d >= radii[k] + marg[k]) continue;
                    foreach (int L in layers)
                    {
                        var arr = M[k][L]; int v = arr[idx];
                        if (v == 0) arr[idx] = net; else if (v != net) arr[idx] = -1;
                    }
                }
            }
        }
    }
    void MarkPad(int[][][] M, int net, PadWorld p, int[] layers) =>
        MarkCore(M, net, p.X - p.W / 2, p.Y - p.H / 2, p.X + p.W / 2, p.Y + p.H / 2, (x, y) => Geom.PadSegDist(p, x, y, x, y), layers, null);
    void MarkSeg(int[][][] M, Track t, int[]? clip = null) =>
        MarkCore(M, t.Net, Math.Min(t.X1, t.X2) - t.W / 2, Math.Min(t.Y1, t.Y2) - t.W / 2, Math.Max(t.X1, t.X2) + t.W / 2, Math.Max(t.Y1, t.Y2) + t.W / 2,
            (x, y) => Geom.PtSegDist(x, y, t.X1, t.Y1, t.X2, t.Y2) - t.W / 2, new[] { t.Layer }, clip);
    void MarkVia(int[][][] M, Via v, int[]? clip = null) =>
        MarkCore(M, v.Net, v.X - v.D / 2, v.Y - v.D / 2, v.X + v.D / 2, v.Y + v.D / 2,
            (x, y) => Math.Sqrt((x - v.X) * (x - v.X) + (y - v.Y) * (y - v.Y)) - v.D / 2, new[] { 0, 1 }, clip);

    // pour 영역(직사각형들)을 장애물 맵에 표시
    void MarkPour(int[][][] M, Pour q)
    {
        if (q.Layer > 1) return;   // 내층 평면은 배선 레이어가 아님
        foreach (var r in q.Rects)
        {
            var pw = new PadWorld
            {
                X = (r[0] + r[2]) / 2.0 * q.G, Y = (r[1] + r[3]) / 2.0 * q.G,
                W = (r[2] - r[0] + 1) * q.G, H = (r[3] - r[1] + 1) * q.G, Shape = PadShape.Rect, Net = q.Net
            };
            MarkPad(M, q.Net, pw, new[] { q.Layer });
        }
        foreach (var s in q.Spokes ?? new())   // 써멀 스포크
            MarkSeg(M, new Track { Net = q.Net, Layer = q.Layer, X1 = s[0], Y1 = s[1], X2 = s[2], Y2 = s[3], W = s[4] });
    }

    void BuildStatic()
    {
        // 보드 외곽 여유 (+ 컷아웃 둘레)
        var cuts = b.CopperCutouts();   // 컷아웃 + 금지 영역 + 둥근 모서리
        bool cut = cuts.Count > 0, npth = b.Slots is { } sl0 && sl0.Any(s => !s.Plated);
        for (int j = 0; j < rows; j++)
            for (int i = 0; i < cols; i++)
            {
                double x = xs[i], y = ys[j];
                double e = Math.Min(Math.Min(x, y), Math.Min(b.Width - x, b.Height - y));
                if (cut) e = Cutout.MinDist(cuts, x, y, e);   // 컷아웃 둘레도 외곽처럼
                if (npth) e = SlotHole.MinNpthDist(b.Slots, x, y, e);   // 비도금 슬롯홀도
                for (int k = 0; k < NCLS; k++) if (e < edgeR[k]) { fixMap[k][0][j * cols + i] = -1; fixMap[k][1][j * cols + i] = -1; }
            }
        // 도금 슬롯홀: 넷 없는 동박 링 (양면)
        foreach (var s in b.Slots ?? new())
        {
            if (!s.Plated) continue;
            var sb = s.Bounds();
            MarkCore(fixMap, -1, sb.X1, sb.Y1, sb.X2, sb.Y2, (x, y) => s.CenterDist(x, y) - s.OuterR, new[] { 0, 1 }, null);
        }
        for (int pi = 0; pi < pads.Count; pi++)
        {
            var p = pads[pi];
            int net = p.Net != 0 ? p.Net : -1;
            int[] layers = p.Smd ? new[] { p.Side } : new[] { 0, 1 };
            MarkPad(fixMap, net, p, layers);
            // 패드 내부 셀
            int i1 = Math.Max(0, Ceil(xs, p.X - p.W / 2)), i2 = Math.Min(cols - 1, Floor(xs, p.X + p.W / 2));
            int j1 = Math.Max(0, Ceil(ys, p.Y - p.H / 2)), j2 = Math.Min(rows - 1, Floor(ys, p.Y + p.H / 2));
            bool any = false;
            for (int jj = j1; jj <= j2; jj++)
                for (int ii = i1; ii <= i2; ii++)
                {
                    if (Geom.PadSegDist(p, xs[ii], ys[jj], xs[ii], ys[jj]) > 0) continue;
                    foreach (int L in layers) { pinMap[L][jj * cols + ii] = net; pinId[L][jj * cols + ii] = pi + 1; }
                    any = true;
                }
            if (!any)
            {
                int ci = Near(xs, p.X), cj = Near(ys, p.Y);
                foreach (int L in layers) { pinMap[L][cj * cols + ci] = net; pinId[L][cj * cols + ci] = pi + 1; }
            }
        }
        foreach (var t in b.Tracks) if (t.Locked) MarkSeg(fixMap, t);
        foreach (var v in b.Vias) if (v.Locked) MarkVia(fixMap, v);
        BuildNeckZones();
    }

    // 파인피치 패드(같은 부품의 이웃 패드와 중심 간격 < 0.8mm) 주변 1.2mm 를 neck 영역으로
    void BuildNeckZones()
    {
        if (neckW >= b.Rules.TrackWidth - 1e-9) return;
        const double zone = 1.2, finePitch = 0.8;
        foreach (var grp in pads.GroupBy(p => p.CompIndex))
        {
            var list = grp.ToList();
            foreach (var p in list)
            {
                bool fine = list.Any(q => q != p && Math.Abs(q.X - p.X) + Math.Abs(q.Y - p.Y) < finePitch);
                if (!fine) continue;
                int[] layers = p.Smd ? new[] { p.Side } : new[] { 0, 1 };
                int i1 = Math.Max(0, Floor(xs, p.X - p.W / 2 - zone)), i2 = Math.Min(cols - 1, Ceil(xs, p.X + p.W / 2 + zone));
                int j1 = Math.Max(0, Floor(ys, p.Y - p.H / 2 - zone)), j2 = Math.Min(rows - 1, Ceil(ys, p.Y + p.H / 2 + zone));
                for (int j = j1; j <= j2; j++)
                    for (int i = i1; i <= i2; i++)
                        if (Geom.PadSegDist(p, xs[i], ys[j], xs[i], ys[j]) < zone)
                            foreach (int L in layers) neck[L][j * cols + i] = true;
            }
        }
    }

    // region: mm 단위 [x1,y1,x2,y2] — 주어지면 그 영역만 다시 계산
    void RebuildTracks(double[]? region)
    {
        if (region == null)
        {
            for (int k = 0; k < NCLS; k++) for (int L = 0; L < 2; L++) Array.Clear(trkMap[k][L]);
            foreach (var t in b.Tracks) if (!t.Locked && !fixedT.Contains(t)) MarkSeg(trkMap, t);
            foreach (var v in b.Vias) if (!v.Locked && !fixedV.Contains(v)) MarkVia(trkMap, v);
            return;
        }
        var clip = new[] {
            Math.Max(0, Floor(xs, region[0] - maxR)), Math.Max(0, Floor(ys, region[1] - maxR)),
            Math.Min(cols - 1, Ceil(xs, region[2] + maxR)), Math.Min(rows - 1, Ceil(ys, region[3] + maxR)) };
        for (int k = 0; k < NCLS; k++)
            for (int L = 0; L < 2; L++)
                for (int j = clip[1]; j <= clip[3]; j++) Array.Clear(trkMap[k][L], j * cols + clip[0], clip[2] - clip[0] + 1);
        double X1 = xs[clip[0]] - maxR, Y1 = ys[clip[1]] - maxR, X2 = xs[clip[2]] + maxR, Y2 = ys[clip[3]] + maxR;
        foreach (var t in b.Tracks)
        {
            if (t.Locked || fixedT.Contains(t) || Math.Max(t.X1, t.X2) + t.W < X1 || Math.Min(t.X1, t.X2) - t.W > X2 || Math.Max(t.Y1, t.Y2) + t.W < Y1 || Math.Min(t.Y1, t.Y2) - t.W > Y2) continue;
            MarkSeg(trkMap, t, clip);
        }
        foreach (var v in b.Vias)
        {
            if (v.Locked || fixedV.Contains(v) || v.X + v.D < X1 || v.X - v.D > X2 || v.Y + v.D < Y1 || v.Y - v.D > Y2) continue;
            MarkVia(trkMap, v, clip);
        }
    }

    // 0 = 막힘, 1 = 통과, 2 = 다른 넷 자동배선(soft)
    int Pass(int k, int L, int idx, int net)
    {
        if (k != CLS_VIA && neck[L][idx]) k = CLS_NECK;   // 파인피치 주변은 좁은 트랙 기준
        int f = fixMap[k][L][idx];
        // 자기 넷 패드 내부는 인접 패드 여유에 걸려도 진입 허용 (파인피치 대응)
        if (f != 0 && f != net && pinMap[L][idx] != net) return 0;
        int t = trkMap[k][L][idx];
        if (t != 0 && t != net) return 2;
        return 1;
    }
    int ViaPass(int idx, int net)
    {
        if (pinMap[0][idx] != 0 || pinMap[1][idx] != 0) return 0; // via-in-pad 금지
        int a = Pass(CLS_VIA, 0, idx, net), c = Pass(CLS_VIA, 1, idx, net);
        return Math.Min(a, c) == 0 ? 0 : Math.Max(a, c);
    }

    // ---------- A* ----------
    Result? Search(int net, int k, List<int> sources, int gx, int gy, bool allowSoft, int[]? win,
        Func<int, bool>? goal = null, bool allowVia = true)
    {
        var R = b.Rules;
        int st = ++stamp, ts = tstamp;
        heap.Clear();
        int wi1 = 0, wj1 = 0, wi2 = cols - 1, wj2 = rows - 1;
        if (win != null) { wi1 = win[0]; wj1 = win[1]; wi2 = win[2]; wj2 = win[3]; }
        double prefPen = twoLayer ? LayerPref : 0, bendC = R.BendCost, viaC = R.ViaCost, softC = 40, HW = 1.2;
        double H(int x, int y) { if (goal != null) return 0; double dx = Math.Abs(ux[x] - ux[gx]), dy = Math.Abs(uy[y] - uy[gy]); return HW * (dx > dy ? dx + (SQ2 - 1) * dy : dy + (SQ2 - 1) * dx); }
        // pour 레이어를 다른 넷이 쓰면 추가 비용 → 평면이 덜 쪼개짐
        double pen0 = 0, pen1 = 0;
        if (pourPhase && !pourNets.Contains(net)) { if (pourLayer[0]) pen0 = R.PourBias; if (pourLayer[1]) pen1 = R.PourBias; }
        foreach (int s in sources)
        {
            seen[s] = st; gs[s] = 0; came[s] = -1; dir[s] = -1; soft[s] = 0;
            int idx = s % N; heap.Push(H(idx % cols, idx / cols), s);
        }
        int expanded = 0;
        while (heap.Count > 0)
        {
            int s = heap.Pop();
            if (closed[s] == st || ban[s] == ts) continue;
            closed[s] = st;
            if (goal != null ? goal(s) : tgt[s] == ts) return Trace(s);
            if (++expanded > maxExpand) return null;
            int L = s >= N ? 1 : 0, idx = s - L * N, x = idx % cols, y = idx / cols;
            double g0 = gs[s]; int d0 = dir[s];
            for (int d = 0; d < 8; d++)
            {
                int nx, ny;
                if (d < 4) { nx = x + DX[d]; ny = y + DY[d]; }
                else
                {   // 대각선은 원래 격자점끼리만 (통로선은 건너뜀) → 45° 그대로
                    nx = DX[d] > 0 ? dxP[x] : dxM[x]; ny = DY[d] > 0 ? dyP[y] : dyM[y];
                    if (nx < 0 || ny < 0) continue;
                }
                if (nx < wi1 || ny < wj1 || nx > wi2 || ny > wj2) continue;
                int nidx = ny * cols + nx, ns = L * N + nidx;
                if (closed[ns] == st) continue;
                int pc = Pass(k, L, nidx, net);
                if (pc == 0 || (pc == 2 && !allowSoft)) continue;
                if (d >= 4) // 대각선: 모서리 끼기 방지
                {
                    int p1 = Pass(k, L, y * cols + nx, net), p2 = Pass(k, L, ny * cols + x, net);
                    if (p1 == 0 || p2 == 0 || (!allowSoft && (p1 == 2 || p2 == 2))) continue;
                }
                // 길이 비용 (격자 한 칸 = 1). 통로선 근처의 짧은 칸은 길이만큼만
                double len = d < 4 ? Math.Abs(ux[nx] - ux[x]) + Math.Abs(uy[ny] - uy[y]) : 1;
                double sc = Math.Min(1, len);
                double c = d < 4 ? len : SQ2 + 0.15;
                // 레이어 선호 방향: TOP 수평, BOTTOM 수직
                if (prefPen > 0)
                {
                    if (L == 0 && DY[d] != 0) c += prefPen * (d < 4 ? len : 0.5);
                    if (L == 1 && DX[d] != 0) c += prefPen * (d < 4 ? len : 0.5);
                }
                if (d0 >= 0 && d0 != d)
                {
                    int diff = Math.Abs(Angle[d] - Angle[d0]); if (diff > 4) diff = 8 - diff;
                    c += diff == 1 ? bendC * 0.5 : (diff == 2 ? bendC : bendC * 6);
                }
                if (pc == 2) c += softC * sc;
                c += (hist[ns] + (L == 0 ? pen0 : pen1)) * sc;
                double ng = g0 + c;
                if (seen[ns] != st || ng < gs[ns])
                {
                    seen[ns] = st; gs[ns] = (float)ng; came[ns] = s; dir[ns] = (sbyte)d; soft[ns] = (byte)(pc == 2 ? 1 : 0);
                    heap.Push(ng + H(nx, ny), ns);
                }
            }
            // 비아
            if (twoLayer && allowVia)
            {
                int os = (1 - L) * N + idx;
                if (closed[os] != st)
                {
                    int vp = ViaPass(idx, net);
                    if (vp == 1 || (vp == 2 && allowSoft))
                    {
                        double vg = g0 + viaC + (vp == 2 ? softC : 0) + hist[os];
                        if (seen[os] != st || vg < gs[os])
                        {
                            seen[os] = st; gs[os] = (float)vg; came[os] = s; dir[os] = -1; soft[os] = (byte)(vp == 2 ? 1 : 0);
                            heap.Push(vg + H(x, y), os);
                        }
                    }
                }
            }
        }
        return null;
    }

    Result Trace(int s)
    {
        var r = new Result();
        while (s >= 0) { r.Path.Add(s); if (soft[s] != 0) r.Soft.Add(s); s = came[s]; }
        r.Path.Reverse();
        return r;
    }

    // 경로 → 트랙/비아 (직선 구간 병합)
    (List<Track> tracks, List<Via> vias) ToGeometry(List<int> path, int net, double w, PadWorld? srcPad, PadWorld? dstPad)
    {
        var R = b.Rules;
        var tracks = new List<Track>(); var vias = new List<Via>();
        // 파인피치 패드: 패드 안쪽 격자점은 패드 축에서 최대 g/2 어긋남 → 옆 패드 모서리에 너무 가까워짐.
        // 패드 안의 경로를 버리고 [패드 중심 → 패드 축 위 점 → 첫 바깥 격자점] 으로 빠져나감
        (double x, double y)? srcJog = null, dstJog = null;
        bool FineAt(PadWorld p) { int i = Near(xs, p.X), j = Near(ys, p.Y); return neck[0][j * cols + i] | neck[1][j * cols + i]; }
        (double, double) Axis(PadWorld p, int s0) { int L0 = s0 >= N ? 1 : 0, id = s0 - L0 * N; double ex = xs[id % cols], ey = ys[id / cols]; return p.W >= p.H ? (ex, p.Y) : (p.X, ey); }
        if (srcPad != null && path.Count > 1 && FineAt(srcPad))
        {
            int a = 0, L0 = path[0] >= N ? 1 : 0;
            while (a < path.Count - 1 && (path[a] >= N ? 1 : 0) == L0 && PadAt(path[a], net) == srcPad) a++;
            if (a > 0 && (path[a] >= N ? 1 : 0) == L0) { srcJog = Axis(srcPad, path[a]); path = path.GetRange(a, path.Count - a); }
        }
        if (dstPad != null && path.Count > 1 && FineAt(dstPad))
        {
            int e = path.Count - 1, L1 = path[e] >= N ? 1 : 0;
            while (e > 0 && (path[e] >= N ? 1 : 0) == L1 && PadAt(path[e], net) == dstPad) e--;
            if (e < path.Count - 1 && (path[e] >= N ? 1 : 0) == L1) { dstJog = Axis(dstPad, path[e]); path = path.GetRange(0, e + 1); }
        }
        var pts = path.Select(s => { int L = s >= N ? 1 : 0, idx = s - L * N; return (L, x: xs[idx % cols], y: ys[idx / cols]); }).ToList();
        // 자기 넷 패드 내부 여부 (패드 경계에서 선분을 끊어 neck-down 적용)
        bool InPad(int i) => PadAt(path[i], net) != null;
        bool InNeck(int i) { int s0 = path[i], L0 = s0 >= N ? 1 : 0; return neck[L0][s0 - L0 * N]; }
        void Flush(int a, int e)
        {
            if (e <= a) return;
            double sx = pts[a].x, sy = pts[a].y, px = sx, py = sy; int? pdx = null, pdy = null;
            bool pin = InPad(a), pnk = InNeck(a);
            for (int i = a + 1; i <= e; i++)
            {
                int dx = Sgn(pts[i].x - px), dy = Sgn(pts[i].y - py);   // 통로선 근처 칸은 g 보다 짧음
                bool nin = InPad(i), nnk = InNeck(i);
                if (pdx != null && (dx != pdx || dy != pdy || nin != pin || nnk != pnk))
                {
                    tracks.Add(new Track { Net = net, Layer = pts[a].L, X1 = sx, Y1 = sy, X2 = px, Y2 = py, W = w, Auto = true });
                    sx = px; sy = py;
                }
                pdx = dx; pdy = dy; px = pts[i].x; py = pts[i].y; pin = nin; pnk = nnk;
            }
            tracks.Add(new Track { Net = net, Layer = pts[a].L, X1 = sx, Y1 = sy, X2 = px, Y2 = py, W = w, Auto = true });
        }
        int runStart = 0;
        for (int i = 1; i < pts.Count; i++)
            if (pts[i].L != pts[i - 1].L)
            {
                Flush(runStart, i - 1);
                vias.Add(new Via { Net = net, X = pts[i].x, Y = pts[i].y, D = R.ViaDia, Drill = R.ViaDrill, Auto = true });
                runStart = i;
            }
        Flush(runStart, pts.Count - 1);
        // 패드 중심까지 스텁
        var f = pts[0]; var l = pts[^1];
        if (srcJog is (double jx, double jy))
        {
            tracks.Insert(0, new Track { Net = net, Layer = f.L, X1 = jx, Y1 = jy, X2 = f.x, Y2 = f.y, W = w, Auto = true });
            tracks.Insert(0, new Track { Net = net, Layer = f.L, X1 = srcPad!.X, Y1 = srcPad.Y, X2 = jx, Y2 = jy, W = w, Auto = true });
        }
        else if (srcPad != null && (Math.Abs(srcPad.X - f.x) > 1e-6 || Math.Abs(srcPad.Y - f.y) > 1e-6))
            tracks.Insert(0, new Track { Net = net, Layer = f.L, X1 = srcPad.X, Y1 = srcPad.Y, X2 = f.x, Y2 = f.y, W = w, Auto = true });
        if (dstJog is (double kx, double ky))
        {
            tracks.Add(new Track { Net = net, Layer = l.L, X1 = l.x, Y1 = l.y, X2 = kx, Y2 = ky, W = w, Auto = true });
            tracks.Add(new Track { Net = net, Layer = l.L, X1 = kx, Y1 = ky, X2 = dstPad!.X, Y2 = dstPad.Y, W = w, Auto = true });
        }
        else if (dstPad != null && (Math.Abs(dstPad.X - l.x) > 1e-6 || Math.Abs(dstPad.Y - l.y) > 1e-6))
            tracks.Add(new Track { Net = net, Layer = l.L, X1 = l.x, Y1 = l.y, X2 = dstPad.X, Y2 = dstPad.Y, W = w, Auto = true });
        tracks.RemoveAll(t => Math.Abs(t.X1 - t.X2) <= 1e-6 && Math.Abs(t.Y1 - t.Y2) <= 1e-6);
        // Neck-down: 끝점이 자기 넷 패드 안에 있는 선분은 패드 폭 이하로 (파인피치에서 옆 패드 침범 방지)
        foreach (var t in tracks)
        {
            double nw = t.W;
            foreach (var (x, y) in new[] { (t.X1, t.Y1), (t.X2, t.Y2) })
            {
                int i = Near(xs, x), j = Near(ys, y);
                int pid = pinId[t.Layer][j * cols + i];
                if (pid > 0 && pads[pid - 1].Net == net) nw = Math.Min(nw, Math.Min(pads[pid - 1].W, pads[pid - 1].H));
                if (neck[t.Layer][j * cols + i]) nw = Math.Min(nw, neckW);
            }
            t.W = nw;
        }
        return (tracks, vias);
    }

    List<int> PadStates(int pi)
    {
        var o = new List<int>(); var p = pads[pi];
        int i1 = Math.Max(0, Floor(xs, p.X - p.W)), i2 = Math.Min(cols - 1, Ceil(xs, p.X + p.W));
        int j1 = Math.Max(0, Floor(ys, p.Y - p.H)), j2 = Math.Min(rows - 1, Ceil(ys, p.Y + p.H));
        for (int j = j1; j <= j2; j++)
            for (int i = i1; i <= i2; i++)
            {
                int idx = j * cols + i;
                for (int L = 0; L < 2; L++) if (layerOK[L] && pinId[L][idx] == pi + 1) o.Add(L * N + idx);
            }
        return o;
    }

    // 새 꺾임(jog) 트랙 중 다른 넷 트랙·비아와 간격이 규칙보다 좁은 것이 있으면 그 트랙에 가장 가까운 경로 상태, 없으면 -1
    //  - 격자점끼리 이은 트랙은 장애물 맵이 이미 보장하므로 보지 않음
    //  - 같은 자기 넷 패드에 함께 닿은 다른 넷 트랙은 보지 않음 (수동 배선 보조는 같은 넷의 다른 배선을 임시 넷으로 바꿔 두므로)
    int TooClose(List<Track> tracks, int net, List<int> path)
    {
        double clr = b.Rules.Clearance - 1e-4;
        bool OnGrid(double x, double y) => Math.Abs(xs[Near(xs, x)] - x) < 1e-6 && Math.Abs(ys[Near(ys, y)] - y) < 1e-6;
        var own = pads.Where(p => p.Net == net).ToList();
        bool In(PadWorld p, double x, double y) => Geom.PadSegDist(p, x, y, x, y) <= 1e-9;
        foreach (var t in tracks)
        {
            if (OnGrid(t.X1, t.Y1) && OnGrid(t.X2, t.Y2)) continue;
            var tp = own.Where(p => p.OnLayer(t.Layer) && (In(p, t.X1, t.Y1) || In(p, t.X2, t.Y2))).ToList();
            double r = t.W / 2 + b.Rules.Clearance + 1, x1 = Math.Min(t.X1, t.X2) - r, x2 = Math.Max(t.X1, t.X2) + r, y1 = Math.Min(t.Y1, t.Y2) - r, y2 = Math.Max(t.Y1, t.Y2) + r;
            bool bad = false;
            foreach (var o in b.Tracks)
            {
                if (o.Net == net || o.Layer != t.Layer || Math.Max(o.X1, o.X2) < x1 || Math.Min(o.X1, o.X2) > x2 || Math.Max(o.Y1, o.Y2) < y1 || Math.Min(o.Y1, o.Y2) > y2) continue;
                if (Geom.SegSegDist(t.X1, t.Y1, t.X2, t.Y2, o.X1, o.Y1, o.X2, o.Y2) - (t.W + o.W) / 2 >= clr) continue;
                if (tp.Any(p => In(p, o.X1, o.Y1) || In(p, o.X2, o.Y2))) continue;
                bad = true; break;
            }
            if (!bad)
                foreach (var v in b.Vias)
                {
                    if (v.Net == net || v.X < x1 || v.X > x2 || v.Y < y1 || v.Y > y2) continue;
                    if (Geom.PtSegDist(v.X, v.Y, t.X1, t.Y1, t.X2, t.Y2) - t.W / 2 - v.D / 2 < clr) { bad = true; break; }
                }
            if (!bad) continue;
            int bi = -1; double bd = double.MaxValue;
            foreach (int s in path)
            {
                int L = s >= N ? 1 : 0, idx = s - L * N;
                if (L != t.Layer) continue;
                double d = Geom.PtSegDist(xs[idx % cols], ys[idx / cols], t.X1, t.Y1, t.X2, t.Y2);
                if (d < bd) { bd = d; bi = s; }
            }
            if (bi >= 0) return bi;
        }
        return -1;
    }

    // 다른 넷 배선 중 경로를 막는 넷 찾기
    List<int> Blockers(List<int> softStates, int net, int k)
    {
        var found = new HashSet<int>();
        double r = radii[k] + margin + 1e-6, rv = radii[CLS_VIA] + margin;
        foreach (int s in softStates)
        {
            int L = s >= N ? 1 : 0, idx = s - L * N; double x = xs[idx % cols], y = ys[idx / cols];
            bool viaMove = came[s] >= 0 && Math.Abs(came[s] - s) == N;
            foreach (var t in b.Tracks)
            {
                if (t.Locked || t.Net == net) continue;
                double d = Geom.PtSegDist(x, y, t.X1, t.Y1, t.X2, t.Y2) - t.W / 2;
                if (t.Layer == L && d < r) found.Add(t.Net);
                else if (viaMove && d < rv) found.Add(t.Net); // 비아 이동: 양 레이어 모두 확인
            }
            foreach (var v in b.Vias)
            {
                if (v.Locked || v.Net == net) continue;
                if (Math.Sqrt((x - v.X) * (x - v.X) + (y - v.Y) * (y - v.Y)) - v.D / 2 < Math.Max(r, rv)) found.Add(v.Net);
            }
        }
        return found.ToList();
    }

    // 넷의 자동배선 제거 → 제거된 영역 bbox (없으면 null)
    double[]? RipNet(int netId)
    {
        double[]? bb = null;
        void Grow(double x1, double y1, double x2, double y2)
        {
            if (bb == null) bb = new[] { x1, y1, x2, y2 };
            else { bb[0] = Math.Min(bb[0], x1); bb[1] = Math.Min(bb[1], y1); bb[2] = Math.Max(bb[2], x2); bb[3] = Math.Max(bb[3], y2); }
        }
        b.Tracks.RemoveAll(t =>
        {
            if (t.Locked || t.Net != netId || fixedT.Contains(t)) return false;
            Grow(Math.Min(t.X1, t.X2) - t.W, Math.Min(t.Y1, t.Y2) - t.W, Math.Max(t.X1, t.X2) + t.W, Math.Max(t.Y1, t.Y2) + t.W);
            return true;
        });
        b.Vias.RemoveAll(v =>
        {
            if (v.Locked || v.Net != netId || fixedV.Contains(v)) return false;
            Grow(v.X - v.D, v.Y - v.D, v.X + v.D, v.Y + v.D);
            return true;
        });
        return bb;
    }
    void RipAndRebuild(int netId) { var bb = RipNet(netId); if (bb != null) RebuildTracks(bb); }

    void Commit(List<Track> tracks, List<Via> vias)
    {
        foreach (var t in tracks) { b.Tracks.Add(t); MarkSeg(trkMap, t); }
        foreach (var v in vias) { b.Vias.Add(v); MarkVia(trkMap, v); }
    }
    void AddTargets(IEnumerable<int> states) { foreach (int s in states) tgt[s] = tstamp; }

    // 상태(셀)가 넷의 패드 내부면 그 패드
    PadWorld? PadAt(int s, int net)
    {
        int L = s >= N ? 1 : 0, pid = pinId[L][s - L * N];
        return pid > 0 && pads[pid - 1].Net == net ? pads[pid - 1] : null;
    }

    // 넷의 패드/고정배선 그룹
    List<Group> NetGroups(int netId, List<int> pis)
    {
        var items = pis.Select(pi => new CopperItem { Net = netId, Kind = ItemKind.Pad, P = pads[pi], Tag = pi }).ToList();
        foreach (var t in b.Tracks) if (t.Net == netId && t.Locked) items.Add(new CopperItem { Net = netId, Kind = ItemKind.Trk, T = t });
        foreach (var v in b.Vias) if (v.Net == netId && v.Locked) items.Add(new CopperItem { Net = netId, Kind = ItemKind.Via, V = v });
        // 고정 배선(fanout/이전 단계)과 pour 도 연결 그룹의 일부
        foreach (var t in fixedT) if (t.Net == netId) items.Add(new CopperItem { Net = netId, Kind = ItemKind.Trk, T = t });
        foreach (var v in fixedV) if (v.Net == netId) items.Add(new CopperItem { Net = netId, Kind = ItemKind.Via, V = v });
        foreach (var q in b.Pours) if (q.Net == netId && (q.Layer > 1 || layerOK[q.Layer])) items.Add(new CopperItem { Net = netId, Kind = ItemKind.Pour, Q = q });
        var roots = items.Count > pis.Count ? Connectivity.GroupItems(items) : Enumerable.Range(0, items.Count).ToArray();
        int Cell(int L, double x, double y)
        {
            if (x < -g / 2 || y < -g / 2 || x > xs[^1] + g / 2 || y > ys[^1] + g / 2 || !layerOK[L]) return -1;
            int i = Near(xs, x), j = Near(ys, y);
            return L * N + j * cols + i;
        }
        var map = new Dictionary<int, Group>(); var o = new List<Group>();
        for (int i = 0; i < items.Count; i++)
        {
            if (!map.TryGetValue(roots[i], out var G)) { map[roots[i]] = G = new Group(); o.Add(G); }
            var it = items[i];
            if (it.Kind == ItemKind.Pad) { G.Pads++; G.Cells.AddRange(PadStates(it.Tag)); G.Pts.Add((it.P!.X, it.P.Y)); }
            else if (it.Kind == ItemKind.Trk)
            {
                var t = it.T!; int n = Math.Max(1, (int)Math.Ceiling(Math.Sqrt(Math.Pow(t.X2 - t.X1, 2) + Math.Pow(t.Y2 - t.Y1, 2)) / (g / 2)));
                for (int k = 0; k <= n; k++) { int c = Cell(t.Layer, t.X1 + (t.X2 - t.X1) * k / n, t.Y1 + (t.Y2 - t.Y1) * k / n); if (c >= 0) G.Cells.Add(c); }
                G.Pts.Add((t.X1, t.Y1)); G.Pts.Add((t.X2, t.Y2));
            }
            else if (it.Kind == ItemKind.Pour)
            {
                var q = it.Q!; int L = q.Layer;
                if (L > 1) continue;   // 내층 평면: 연결 판정용 항목일 뿐 (셀은 비아/패드가 제공)
                foreach (var r in q.Rects)   // pour 셀(격자 q.G) 안에 드는 배선 격자점
                    for (int jj = Math.Max(0, Ceil(ys, r[1] * q.G)), j2 = Math.Min(rows - 1, Floor(ys, r[3] * q.G)); jj <= j2; jj++)
                        for (int ii = Math.Max(0, Ceil(xs, r[0] * q.G)), i2 = Math.Min(cols - 1, Floor(xs, r[2] * q.G)); ii <= i2; ii++)
                            G.Cells.Add(L * N + jj * cols + ii);
                int stepR = Math.Max(1, q.Rects.Count / 150);   // 거리 계산용 대표점 (최대 150개)
                for (int ri = 0; ri < q.Rects.Count; ri += stepR)
                { var r = q.Rects[ri]; G.Pts.Add(((r[0] + r[2]) / 2.0 * q.G, (r[1] + r[3]) / 2.0 * q.G)); }
            }
            else
            {
                for (int L = 0; L < 2; L++) { int c = Cell(L, it.V!.X, it.V.Y); if (c >= 0) G.Cells.Add(c); }
                G.Pts.Add((it.V!.X, it.V.Y));
            }
        }
        // 트리는 가장 큰 그룹(패드 많은 것, 동박 큰 것)에서 시작 — 갇힌 패드 하나에서 시작하면 전부 실패함
        return o.Where(G => G.Pads > 0).OrderByDescending(G => G.Pads).ThenByDescending(G => G.Cells.Count).ToList();
    }

    // 넷 하나 배선
    (int fail, List<int> ripped) RouteNet(Net net)
    {
        // pour 넷은 전류를 평면이 담당 → 평면 잇기 트랙은 신호 폭으로 (굵은 트랙은 빽빽한 곳을 못 지나감)
        int k = b.IsPowerNet(net) && !pourNets.Contains(net.Id) ? CLS_PWR : CLS_SIG;
        double w = k == CLS_PWR ? b.Rules.PowerWidth : b.Rules.TrackWidth;
        var pis = net.Pads.Select(p => padIdx.TryGetValue((p.Comp, p.Pad), out var i) ? i : -1).Where(i => i >= 0).ToList();
        var ripped = new List<int>();
        if (pis.Count < 2) return (0, ripped);
        tstamp = ++stamp; // 새 타깃 집합
        var groups = NetGroups(net.Id, pis);
        if (groups.Count == 0) return (0, ripped);
        var inTree = new List<Group> { groups[0] }; var rest = groups.Skip(1).ToList();
        AddTargets(groups[0].Cells);
        int fail = 0;
        while (rest.Count > 0)
        {
            // 트리에 가장 가까운 그룹 선택
            int bi = 0; double bd = double.MaxValue; (double x, double y) goal = default;
            for (int i = 0; i < rest.Count; i++)
                foreach (var tg in inTree)
                    foreach (var p in rest[i].Pts)
                        foreach (var q in tg.Pts)
                        {
                            double d = Math.Sqrt((p.x - q.x) * (p.x - q.x) + (p.y - q.y) * (p.y - q.y));
                            if (d < bd) { bd = d; bi = i; goal = q; }
                        }
            var grp = rest[bi]; rest.RemoveAt(bi);
            var src = grp.Cells;
            // 이미 트리에 닿아 있으면 건너뜀
            if (src.Any(s => tgt[s] == tstamp)) { inTree.Add(grp); AddTargets(src); continue; }
            int gx = Near(xs, goal.x), gy = Near(ys, goal.y);
            var res = src.Count > 0 ? Connect(net.Id, k, src, gx, gy, ripped) : null;
            var (tracks, vias) = res != null ? ToGeometry(res.Path, net.Id, w, PadAt(res.Path[0], net.Id), PadAt(res.Path[^1], net.Id)) : (new(), new());
            // 파인피치 패드로 들어가는 꺾임(jog)은 격자 밖 선분이라 장애물 맵이 보지 못함 → 다른 넷 트랙·비아와 실제 간격 확인,
            // 너무 가까우면 그 끝 격자점을 쓰지 않고 다시 찾기
            for (int tries = 0; res != null && tries < 6; tries++)
            {
                int bad = TooClose(tracks, net.Id, res.Path);
                if (bad < 0) break;
                ban[bad] = tstamp;
                res = Connect(net.Id, k, src, gx, gy, ripped);
                if (res != null) (tracks, vias) = ToGeometry(res.Path, net.Id, w, PadAt(res.Path[0], net.Id), PadAt(res.Path[^1], net.Id));
            }
            if (res == null) { fail += grp.Pads; continue; }
            Commit(tracks, vias);
            // 새 경로 + 그룹을 타깃에 추가 (비아 셀은 양 레이어)
            AddTargets(res.Path);
            foreach (var v in vias)
            {
                int c = Near(ys, v.Y) * cols + Near(xs, v.X);
                tgt[c] = tstamp; tgt[N + c] = tstamp;
            }
            AddTargets(src);
            inTree.Add(grp);
        }
        return (fail, ripped);
    }

    // 연결 하나 시도: 창 탐색 → 전체 soft 탐색으로 방해 넷 파악 → rip-up → 재탐색
    Result? Connect(int net, int k, List<int> src, int gx, int gy, List<int> ripped)
    {
        int s0 = src[0] % N, sx = s0 % cols, sy = s0 / cols;
        int m = Math.Max(24, (int)Math.Round(0.35 * Math.Max(Math.Abs(sx - gx), Math.Abs(sy - gy))));
        var win = new[] { Math.Max(0, Math.Min(sx, gx) - m), Math.Max(0, Math.Min(sy, gy) - m),
            Math.Min(cols - 1, Math.Max(sx, gx) + m), Math.Min(rows - 1, Math.Max(sy, gy) + m) };
        var res = Search(net, k, src, gx, gy, false, win);
        if (res != null) return res;
        var sres = Search(net, k, src, gx, gy, true, null);
        if (sres == null) return null;               // 고정 장애물로 완전히 막힘
        if (sres.Soft.Count == 0) return sres;       // 창 밖으로 돌아가는 정상 경로
        BumpHistory(sres.Soft);
        var bl = Blockers(sres.Soft, net, k);
        bool canRip = bl.Count > 0 && bl.All(id => ripCount.GetValueOrDefault(id) < maxRip);
        if (canRip)
        {
            foreach (int id in bl) { RipAndRebuild(id); ripCount[id] = ripCount.GetValueOrDefault(id) + 1; ripped.Add(id); }
            return Search(net, k, src, gx, gy, false, win) ?? Search(net, k, src, gx, gy, false, null);
        }
        return Search(net, k, src, gx, gy, false, null);
    }

    // 충돌 셀 주변에 혼잡 이력 비용 누적
    void BumpHistory(List<int> states)
    {
        foreach (int s in states)
        {
            int L = s >= N ? 1 : 0, idx = s - L * N, x = idx % cols, y = idx / cols;
            for (int dy = -2; dy <= 2; dy++)
                for (int dx = -2; dx <= 2; dx++)
                {
                    int nx = x + dx, ny = y + dy;
                    if (nx < 0 || ny < 0 || nx >= cols || ny >= rows) continue;
                    hist[L * N + ny * cols + nx] += (float)(0.8 / (1 + Math.Abs(dx) + Math.Abs(dy)));
                }
        }
    }

    // 한 단계 (넷 하나) 실행
    public void Step()
    {
        if (Done) return;
        if (queue.Count == 0) { EndIteration(); return; }
        var net = queue[0]; queue.RemoveAt(0);
        RipAndRebuild(net.Id); // 재배선 시 깨끗하게
        var (fail, ripped) = RouteNet(net);
        StepCount++;
        if (fail > 0) failed[net.Id] = fail; else failed.Remove(net.Id);
        if (ripped.Count > 0)
        {
            log($"  {net.Name}: rip-up → {string.Join(", ", ripped.Select(id => b.NetName(id)))} 재배선 대기");
            foreach (int id in ripped) { var n = b.NetById(id)!; if (!queue.Contains(n)) queue.Add(n); }
        }
        if (fail > 0) log($"  {net.Name}: {fail}개 연결 실패");
        Current = net;
        if (queue.Count == 0) EndIteration();
    }

    // 실제 연결성(DRC 와 동일 기준)으로 미연결 수 계산
    int UnroutedNow() => Connectivity.Compute(b).Rats.Count(r => domain.Contains(r.Net));
    int UnroutedAll() => Connectivity.Compute(b).Rats.Count;

    // SMD 패드 → 짧은 트랙 + 비아로 반대면 pour 까지 내림 (pour 가 TOP 에 없을 때)
    void Fanout()
    {
        var R = b.Rules;
        int made = 0, miss = 0;
        foreach (var sp in pourSpecs)
        {
            if (!twoLayer || sp.Layers.Contains(0)) continue;
            if (!R.PourFanout && !sp.Inner) continue;
            var net = b.NetById(sp.Net)!;
            const int k = CLS_SIG;              // fanout 은 짧으므로 신호 폭
            double w = R.TrackWidth;
            foreach (var pref in net.Pads)
            {
                if (!padIdx.TryGetValue((pref.Comp, pref.Pad), out int pi)) continue;
                var p = pads[pi];
                if (!p.Smd || sp.Layers.Contains(p.Side)) continue;
                int sl = p.Side;   // 패드가 놓인 면 (BOTTOM 실장 부품이면 1)
                var src = PadStates(pi).Where(st => st / N == sl).ToList();
                if (src.Count == 0) { miss++; continue; }
                int ci = Near(xs, p.X), cj = Near(ys, p.Y); double m = Math.Ceiling(3.0 / g) * g;
                var win = new[] { Math.Max(0, Floor(xs, xs[ci] - m)), Math.Max(0, Floor(ys, ys[cj] - m)), Math.Min(cols - 1, Ceil(xs, xs[ci] + m)), Math.Min(rows - 1, Ceil(ys, ys[cj] + m)) };
                tstamp = ++stamp;
                int netId = sp.Net;
                var res = Search(netId, k, src, ci, cj, false, win, st => st / N == sl && ViaPass(st % N, netId) == 1, allowVia: false);
                if (res == null) { miss++; continue; }
                int end = res.Path[^1] % N;   // 셀 번호 (BOTTOM 면 상태도 같은 셀)
                var (tracks, _) = ToGeometry(res.Path, netId, w, p, null);
                var via = new Via { Net = netId, X = xs[end % cols], Y = ys[end / cols], D = R.ViaDia, Drill = R.ViaDrill, Auto = true };
                foreach (var t in tracks) { b.Tracks.Add(t); fixedT.Add(t); MarkSeg(fixMap, t); }
                b.Vias.Add(via); fixedV.Add(via); MarkVia(fixMap, via);
                made++;
            }
        }
        if (made + miss > 0) log($"  fanout: SMD 패드 {made}개에 비아 생성" + (miss > 0 ? $", {miss}개 실패(공간 부족)" : ""));
    }

    // 한 반복 종료: 최선 결과 저장, 실패 시 실패 넷 우선으로 전체 재배선
    void EndIteration()
    {
        int nf = UnroutedNow();
        if (best == null || nf < best.Fail)
            best = new Best { Fail = nf, Failed = new Dictionary<int, int>(failed), Tracks = b.Tracks.ToList(), Vias = b.Vias.ToList() };
        log($"반복 {Iter}: 미연결 {nf}개");
        if (nf == 0 || Iter >= MaxIter) { Finish(); return; }
        Iter++;
        order = order.Where(n => failed.ContainsKey(n.Id)).Concat(order.Where(n => !failed.ContainsKey(n.Id))).ToList();
        queue = order.ToList();
        b.Tracks = b.Tracks.Where(t => t.Locked || fixedT.Contains(t)).ToList();
        b.Vias = b.Vias.Where(v => v.Locked || fixedV.Contains(v)).ToList();
        RebuildTracks(null);
        ripCount = new(); failed = new();
        maxRip = maxRip0;
    }

    void Finish()
    {
        if (Done) return;
        Done = true;
        if (best != null && best.Fail < UnroutedNow())
        {
            b.Tracks = best.Tracks; b.Vias = best.Vias; failed = best.Failed;
            RebuildTracks(null);
        }
        // 실패한 넷 마지막 재시도 (rip-up 없이, 개선될 때만 채택)
        maxRip = 0;
        int before = UnroutedNow(), nf = before;
        if (before > 0)
        {
            var keepT = b.Tracks.ToList(); var keepV = b.Vias.ToList();
            foreach (int id in failed.Keys.ToList()) { RipAndRebuild(id); RouteNet(b.NetById(id)!); }
            nf = UnroutedNow();
            if (nf > before) { b.Tracks = keepT; b.Vias = keepV; RebuildTracks(null); nf = before; }
        }
        if (pourPhase)
        {
            log("── 동박 채우기 ──");
            PourFiller.Fill(b, log);
            int left = Connectivity.Compute(b).Rats.Count(r => pourNets.Contains(r.Net));
            if (left > 0)
            {
                log($"  pour 로 연결되지 않은 {left}곳을 트랙으로 마무리");
                var sub = new Router(b, log, iterations: 2, keepTracks: true, onlyNets: pourNets, pourPhase: false);
                int guard = 0;
                while (!sub.Done && guard++ < 100000) sub.Step();
                PourFiller.Fill(b, log);
            }
        }
        nf = UnroutedAll();
        Unrouted = nf;
        log($"배선 완료: {TotalConn - nf}/{TotalConn} 연결, 트랙 {b.Tracks.Count}, 비아 {b.Vias.Count}" + (b.Pours.Count > 0 ? $", 동박 영역 {b.Pours.Count}개" : ""));
    }

    /// <summary>동기 전체 실행</summary>
    public static Router RouteAll(Board board, Action<string>? onLog = null, int? iterations = null)
    {
        var r = new Router(board, onLog, iterations);
        int guard = 0;
        while (!r.Done && guard++ < 100000) r.Step();
        return r;
    }
}
