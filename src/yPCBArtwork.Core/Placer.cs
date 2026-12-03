// yPCBArtwork - 자동 배치 (스프링 배치 → 겹침 없이 놓기 → 반복 개선)
//  - 고정(수동 위치) 커넥터의 패드를 닻으로, 연결된 부품을 스프링으로 당겨 대략 자리를 정함
//    → 커넥터에 붙는 부품은 커넥터 옆, 많이 연결된 CPU 는 가운데
//  - 후보 위치(1.27mm 격자) × 회전(0/90/180/270) 중 넷 길이 비용 최소 위치 선택
//  - 커넥터(J/P/CN/X)는 보드 가장자리 선호
//  - 부품 주변에 핀 수에 비례한 배선 채널 확보
//  - 이후 각 부품을 빼고 다시 넣는 개선 반복
using System.Text.RegularExpressions;

namespace YPcb.Core;

public class PlaceResult { public List<string> Failed = new(); }

public static class Placer
{
    static bool IsConnector(Component c) => Regex.IsMatch(c.Ref, "^(J|P|CN|CON|X)\\d", RegexOptions.IgnoreCase);

    // 3.3V, +5V, 3V3, E24V, 24G, 5G, GND, VCC, AVDD, VBAT …
    static readonly Regex PowerName = new(@"^[+-]?[A-Z]{0,2}\d+([.,]\d+)?V\d*$|^[+-]?\d+V\d+$|^\d+V?G(ND)?\d*$|GND|^[AD]?V(CC|DD|SS|EE)|^VBAT", RegexOptions.IgnoreCase);
    /// <summary>이름으로 본 전원·접지 넷 (설정의 전원 넷 + 3.3V/E24V/24G/GND/VCC… 꼴)</summary>
    public static bool PowerNamed(Board b, Net n) => b.IsPowerNet(n) || PowerName.IsMatch(n.Name);
    /// <summary>전원·접지처럼 어디에나 있는 넷 (설정의 전원 넷, 이름이 3.3V/GND/VCC… 꼴, 패드 16개 넘음)</summary>
    public static bool PowerLike(Board b, Net n) => b.IsPowerNet(n) || n.Pads.Count > 16 || PowerName.IsMatch(n.Name);
    static bool GroundLike(Net n) => Regex.IsMatch(n.Name, @"GND|VSS|^\d+V?G\d*$", RegexOptions.IgnoreCase);

    /// <summary>부품 하나를 다른 부품의 특정 핀 옆에 붙이는 관계 (배치 때 가상 2핀 넷으로 당김)</summary>
    public class Attach
    {
        public int Comp, Pad, ToComp, ToPad;
        public double W;
        public string Role = "";
    }

    // 벤치마크용 스위치
    public static bool RolesOn = true, EscapeOn = true;

    /// <summary>
    /// 부품 역할 찾기:
    ///  ① 커넥터 전용 — 신호 넷이 커넥터(또는 같은 커넥터 전용 부품)에만 닿는 작은 부품 → 그 커넥터 핀 옆
    ///  ② 채널 — 버퍼·포토커플러(채널 바꾸기 대상)의 핀에 직접 붙은 작은 부품 → 그 핀 옆 (같은 쪽 3개 이상이면 핀 순서대로 한 줄)
    ///  ③ 풀업/풀다운 — 한쪽은 전원, 한쪽은 IC 핀에 닿는 2핀 부품 → 그 IC 핀 옆
    ///  ④ 바이패스 — 전원과 접지 사이 2핀 콘덴서 → IC 의 그 전원 핀 옆 (핀마다 하나씩 나눠 줌)
    /// </summary>
    public static List<Attach> Roles(Board b)
    {
        var comps = b.Components; int nc = comps.Count;
        var pow = b.Nets.Select(n => PowerLike(b, n)).ToArray();
        bool Sig(int net) => net > 0 && net <= pow.Length && !pow[net - 1];
        bool IsIc(int i) => comps[i].Fp.Pads.Count >= 8 && !IsConnector(comps[i]);
        bool Small(int i) => comps[i].Fp.Pads.Count <= 6 && !IsConnector(comps[i]) && !comps[i].Locked;
        int PadOn(int i, int net) => Array.IndexOf(comps[i].PadNet, net);
        var sigNets = Enumerable.Range(0, nc).Select(i => comps[i].PadNet.Where(Sig).Distinct().ToList()).ToArray();
        var res = new List<Attach>();
        var done = new bool[nc];

        // ① 커넥터 전용
        var co = Enumerable.Range(0, nc).Select(i => Small(i) && sigNets[i].Count > 0).ToArray();
        for (bool ch = true; ch;)
        {
            ch = false;
            for (int i = 0; i < nc; i++)
            {
                if (!co[i]) continue;
                bool ok = sigNets[i].All(k => b.Nets[k - 1].Pads.All(p => p.Comp == i || IsConnector(comps[p.Comp]) || co[p.Comp]));
                if (!ok) { co[i] = false; ch = true; }
            }
        }
        for (int i = 0; i < nc; i++)
        {
            if (!co[i]) continue;
            foreach (var k in sigNets[i])
                foreach (var p in b.Nets[k - 1].Pads)
                    if (p.Comp != i && IsConnector(comps[p.Comp]))
                    {
                        res.Add(new Attach { Comp = i, Pad = PadOn(i, k), ToComp = p.Comp, ToPad = p.Pad, W = 3, Role = "커넥터" });
                        done[i] = true; break;
                    }
        }

        // ② 채널 부품에 직접 붙은 부품
        for (int m = 0; m < nc; m++)
        {
            if (PinSwap.KindOf(comps[m]) == null) continue;
            for (int p = 0; p < comps[m].PadNet.Length; p++)
            {
                int k = comps[m].PadNet[p];
                if (!Sig(k)) continue;
                var others = b.Nets[k - 1].Pads.Select(q => q.Comp).Where(c => c != m).Distinct().ToList();
                if (others.Count > 2) continue;
                foreach (var j in others)
                    if (!done[j] && Small(j) && comps[j].Fp.Pads.Count <= 3)
                    {
                        res.Add(new Attach { Comp = j, Pad = PadOn(j, k), ToComp = m, ToPad = p, W = 2, Role = "채널" });
                        done[j] = true;
                    }
            }
        }

        // ③ 풀업/풀다운 (한쪽 전원, 한쪽 신호 — 신호 넷에서 핀이 가장 많은 IC 핀 옆)
        for (int j = 0; j < nc; j++)
        {
            if (done[j] || !Small(j) || comps[j].Fp.Pads.Count != 2) continue;
            int a = comps[j].PadNet[0], c2 = comps[j].PadNet[1];
            int s = Sig(a) && !Sig(c2) && c2 > 0 ? a : Sig(c2) && !Sig(a) && a > 0 ? c2 : 0;
            if (s == 0) continue;
            var ic = b.Nets[s - 1].Pads.Where(q => q.Comp != j && IsIc(q.Comp)).OrderByDescending(q => comps[q.Comp].Fp.Pads.Count).FirstOrDefault();
            if (ic == null) continue;
            res.Add(new Attach { Comp = j, Pad = PadOn(j, s), ToComp = ic.Comp, ToPad = ic.Pad, W = 2, Role = "풀업/풀다운" });
            done[j] = true;
        }

        // ④ 바이패스 콘덴서: 전원–접지 2핀, 작은 것 (큰 전해콘덴서 제외)
        var caps = new Dictionary<int, List<int>>();     // 전원 넷 → 콘덴서
        for (int j = 0; j < nc; j++)
        {
            var c = comps[j];
            if (done[j] || !Small(j) || c.Fp.Pads.Count != 2 || !Regex.IsMatch(c.Ref, @"^[A-Z]{0,2}C\d", RegexOptions.IgnoreCase)) continue;
            var cy = c.Fp.Courtyard;
            if ((cy.X2 - cy.X1) * (cy.Y2 - cy.Y1) > 30) continue;
            int a = c.PadNet[0], c2 = c.PadNet[1];
            if (a <= 0 || c2 <= 0 || a == c2 || Sig(a) || Sig(c2)) continue;
            bool ga = GroundLike(b.Nets[a - 1]), gc = GroundLike(b.Nets[c2 - 1]);
            if (ga == gc) continue;
            int pn = ga ? c2 : a;
            if (!caps.TryGetValue(pn, out var l)) caps[pn] = l = new List<int>();
            l.Add(j);
        }
        foreach (var (pn, list0) in caps)
        {
            // BC… (바이패스로 이름 붙인 것) 먼저, 그다음 작은 것부터
            var list = list0.OrderBy(j => comps[j].Ref.StartsWith("BC", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                .ThenBy(j => (comps[j].Fp.Courtyard.X2 - comps[j].Fp.Courtyard.X1) * (comps[j].Fp.Courtyard.Y2 - comps[j].Fp.Courtyard.Y1)).ToList();
            // IC 마다 그 전원 핀 목록, 핀 많은 IC 부터 한 바퀴씩 돌며 하나씩
            var pins = b.Nets[pn - 1].Pads.Where(q => IsIc(q.Comp)).GroupBy(q => q.Comp)
                .OrderByDescending(g => comps[g.Key].Fp.Pads.Count).Select(g => g.ToList()).ToList();
            if (pins.Count == 0) continue;
            var seq = new List<PadRef>();
            for (int r = 0; seq.Count < list.Count && r < 64; r++)
                foreach (var g in pins) if (r < g.Count && seq.Count < list.Count) seq.Add(g[r]);
            for (int t = 0; t < seq.Count; t++)
            {
                int j = list[t];
                res.Add(new Attach { Comp = j, Pad = PadOn(j, pn), ToComp = seq[t].Comp, ToPad = seq[t].Pad, W = 4, Role = "바이패스" });
            }
        }
        return res;
    }

    /// <summary>패드가 부품의 어느 변에 있는지 (회전 전 기준): 0 오른쪽, 1 아래, 2 왼쪽, 3 위</summary>
    static int LocalSide(Component c, int pad)
    {
        var (x, y) = LocalNorm(c, pad);
        return Math.Abs(x) >= Math.Abs(y) ? (x >= 0 ? 0 : 2) : (y >= 0 ? 1 : 3);
    }
    /// <summary>패드가 붙은 변을 따라가는 좌표 (회전 전 기준)</summary>
    static double LocalAlong(Component c, int pad) => LocalSide(c, pad) % 2 == 0 ? c.Fp.Pads[pad].Y : c.Fp.Pads[pad].X;
    static (double x, double y) LocalNorm(Component c, int pad)
    {
        var p = c.Fp.Pads[pad];
        var cy = c.Fp.Courtyard;
        double hx = Math.Max(0.1, (cy.X2 - cy.X1) / 2), hy = Math.Max(0.1, (cy.Y2 - cy.Y1) / 2);
        return ((p.X - (cy.X1 + cy.X2) / 2) / hx, (p.Y - (cy.Y1 + cy.Y2) / 2) / hy);
    }

    /// <summary>패드가 부품의 어느 변에 있는지 → 바깥 방향 단위 벡터 (회전 반영)</summary>
    static (double x, double y) PadNormal(Component c, int pad)
    {
        var (lx, ly) = LocalNorm(c, pad);      // 변까지 거리 비율로 비교 (긴 부품도 맞게)
        (double x, double y) n = Math.Abs(lx) >= Math.Abs(ly) ? (Math.Sign(lx), 0) : (0, Math.Sign(ly));
        return Board.Xf(c, n.x, n.y);
    }

    public static void AutoSize(Board board)
    {
        double area = 0;
        foreach (var c in board.Components)
        {
            var cy = c.Fp.Courtyard; double hl = 0.6 + Math.Min(6, 0.2 * c.Fp.Pads.Count);
            area += (cy.X2 - cy.X1 + hl) * (cy.Y2 - cy.Y1 + hl);
        }
        double A = area * Math.Max(1.0, board.Rules.PlaceArea) * Math.Max(1.0, board.Rules.PlaceSpacing) + 100, w = Math.Sqrt(A * 1.5), h = A / w;
        board.Width = Math.Ceiling(w / 5) * 5;
        board.Height = Math.Ceiling(h / 5) * 5;
        // 수동 위치(고정) 부품이 보드 안에 들어오도록
        double edge = board.Rules.EdgeClear + 1.0;
        foreach (var c in board.Components.Where(c => c.Locked))
        {
            var r = Board.Courtyard(c);
            board.Width = Math.Max(board.Width, Math.Ceiling((r.X2 + edge) / 5) * 5);
            board.Height = Math.Max(board.Height, Math.Ceiling((r.Y2 + edge) / 5) * 5);
        }
    }

    /// <summary>
    /// 자동배치. progress 는 진행 상황 문구, ct 로 중간에 끝내면 (정밀 배치 단계) 그때까지의 결과를 씀.
    /// 정밀 배치 시간은 board.Rules.PlaceEffort 초 (0 이면 건너뜀)
    /// </summary>
    public static PlaceResult Place(Board board, bool autoSize, int passes = 2, Action<string>? progress = null, CancellationToken ct = default)
    {
        if (!autoSize) return PlaceBest(board, passes, progress, ct);
        AutoSize(board);
        // 자동 크기: 다 안 들어가면 보드를 키워 재시도
        PlaceResult r = new();
        for (int t = 0; t < 8; t++)
        {
            r = PlaceOnce(board, passes, progress, ct);
            if (r.Failed.Count == 0) return Trials(board, passes, progress, ct, r);
            board.Width = Math.Ceiling(board.Width * 1.12 / 5) * 5;
            board.Height = Math.Ceiling(board.Height * 1.12 / 5) * 5;
        }
        return r;
    }

    static PlaceResult PlaceBest(Board board, int passes, Action<string>? progress, CancellationToken ct)
        => Trials(board, passes, progress, ct, PlaceOnce(board, passes, progress, ct));

    /// <summary>
    /// 여러 배치 후보 비교: 정밀 배치는 무작위로 움직여 보므로 할 때마다 결과가 조금씩 다름.
    /// 후보마다 보드 사본에서 빠른 시험 배선(반복 1회)을 해서 연결이 가장 많이 되는 배치를 고름 (같으면 넷 길이가 짧은 쪽).
    /// 첫 후보(first)는 이미 놓인 상태로 받음. 취소하면 그때까지 가장 좋은 후보를 남김
    /// </summary>
    static PlaceResult Trials(Board board, int passes, Action<string>? progress, CancellationToken ct, PlaceResult first)
    {
        int n = Math.Max(1, TrialsOverride ?? board.Rules.PlaceTrials);
        double effort = EffortOverride ?? board.Rules.PlaceEffort;
        if (n <= 1 || effort <= 0 || first.Failed.Count > 0 || ct.IsCancellationRequested) return first;
        var comps = board.Components;
        (double x, double y, int rot)[] Snap() => comps.Select(c => (c.X, c.Y, c.Rot)).ToArray();
        void Restore((double x, double y, int rot)[] s) { for (int i = 0; i < comps.Count; i++) (comps[i].X, comps[i].Y, comps[i].Rot) = s[i]; }
        var best = Snap(); var bestR = first;
        var (bd, bt, bl) = TrialScore(board, ct);
        progress?.Invoke($"후보 1/{n}: 시험 배선 연결 {bd}/{bt}, 넷 길이 {bl:0} mm");
        int seed0 = AnnealSeed;
        double cw0 = CongWeight;
        try
        {
            for (int t = 1; t < n && !ct.IsCancellationRequested; t++)
            {
                AnnealSeed = seed0 + 7919 * t;
                CongWeight = t % 2 == 1 ? 0 : cw0 * 2;      // 혼잡 고려 정도도 후보마다 바꿔 다양하게
                var r = PlaceOnce(board, passes, m => progress?.Invoke($"후보 {t + 1}/{n}: " + m), ct);
                if (ct.IsCancellationRequested || r.Failed.Count > 0) continue;
                var (d, tot, len) = TrialScore(board, ct);
                if (ct.IsCancellationRequested) break;
                bool better = d > bd || (d == bd && len < bl);
                if (better) { best = Snap(); bestR = r; bd = d; bl = len; }
                progress?.Invoke($"후보 {t + 1}/{n}: 시험 배선 연결 {d}/{tot}, 넷 길이 {len:0} mm" + (better ? "  ← 지금까지 최고" : $"  (최고 {bd}/{tot})"));
            }
        }
        finally { AnnealSeed = seed0; CongWeight = cw0; }
        Restore(best);
        progress?.Invoke($"배치 끝: 후보 중 최고 — 시험 배선 연결 {bd}/{bt}, 넷 길이 {bl:0} mm");
        return bestR;
    }

    /// <summary>보드 사본에 빠른 시험 배선 → (연결된 수, 전체 연결 수, 신호 넷 길이 합)</summary>
    static (int done, int total, double len) TrialScore(Board board, CancellationToken ct)
    {
        double len = 0;
        foreach (var n in board.Nets)
        {
            if (board.IsPowerNet(n) || n.Pads.Count < 2) continue;
            double x1 = double.MaxValue, y1 = double.MaxValue, x2 = double.MinValue, y2 = double.MinValue;
            foreach (var p in n.Pads) { var w = board.PadWorld(p.Comp, p.Pad); x1 = Math.Min(x1, w.X); y1 = Math.Min(y1, w.Y); x2 = Math.Max(x2, w.X); y2 = Math.Max(y2, w.Y); }
            len += (x2 - x1) + (y2 - y1);
        }
        var b = board.DeepClone();
        b.Tracks.RemoveAll(t => !t.Locked); b.Vias.RemoveAll(v => !v.Locked);
        var router = new Router(b, null, 1);
        int guard = 0;
        while (!router.Done && guard++ < 100000 && !ct.IsCancellationRequested) router.Step();
        var cr = Connectivity.Compute(b);
        return (cr.Done, cr.Total, len);
    }

    // 벤치마크용 스위치
    public static bool SpreadOn = true, RowsOn = true;

    /// <summary>보드 가장자리(8mm 이내)에 붙은 고정 부품들의 안쪽 사각형 — 자동배치 부품을 이 안에 고르게 퍼뜨림</summary>
    static (double x1, double y1, double x2, double y2) InnerArea(Board board, double edge)
    {
        double x1 = edge, y1 = edge, x2 = board.Width - edge, y2 = board.Height - edge;
        foreach (var c in board.Components.Where(c => c.Locked))
        {
            var r = Board.Courtyard(c);
            double dl = r.X1, dr = board.Width - r.X2, dt = r.Y1, db = board.Height - r.Y2, m = Math.Min(Math.Min(dl, dr), Math.Min(dt, db));
            if (m > 8) continue;
            if (m == dl) x1 = Math.Max(x1, r.X2);
            else if (m == dr) x2 = Math.Min(x2, r.X1);
            else if (m == dt) y1 = Math.Max(y1, r.Y2);
            else y2 = Math.Min(y2, r.Y1);
        }
        // 너무 좁아지면(가장자리 부품이 큰 경우) 보드 전체로
        if (x2 - x1 < board.Width * 0.4 || y2 - y1 < board.Height * 0.4) return (edge, edge, board.Width - edge, board.Height - edge);
        return (x1 + 1, y1 + 1, x2 - 1, y2 - 1);
    }

    /// <summary>
    /// 한 방향 퍼뜨리기 (cell shifting): 수직 방향으로 띠 6개, 각 띠를 칸 10개로 나눠 부품 면적이 고르게 되도록
    /// 칸 경계를 옮기고 칸 안의 상대 위치는 유지. a = 퍼뜨릴 좌표, b = 띠를 나눌 좌표, mix = 새 위치 비율
    /// </summary>
    static void Spread(List<int> mov, double[] a, double[] b, double[] area, double a1, double a2, double b1, double b2, double mix)
    {
        const int nStripe = 6, nBin = 10;
        double bw = (a2 - a1) / nBin, sh = (b2 - b1) / nStripe;
        for (int s = 0; s < nStripe; s++)
        {
            var mem = mov.Where(i => Math.Clamp((int)((b[i] - b1) / sh), 0, nStripe - 1) == s).ToList();
            if (mem.Count < 2) continue;
            var util = new double[nBin];
            foreach (var i in mem) util[Math.Clamp((int)((a[i] - a1) / bw), 0, nBin - 1)] += area[i];
            double total = util.Sum(), bas = total / nBin * 0.25;
            var nb = new double[nBin + 1]; nb[0] = a1;
            double cum = 0, sum = total + bas * nBin;
            for (int k = 0; k < nBin; k++) { cum += util[k] + bas; nb[k + 1] = a1 + (a2 - a1) * cum / sum; }
            foreach (var i in mem)
            {
                double v = Math.Clamp(a[i], a1, a2);
                int k = Math.Clamp((int)((v - a1) / bw), 0, nBin - 1);
                double t = (v - (a1 + k * bw)) / bw;
                a[i] = (1 - mix) * a[i] + mix * (nb[k] + t * (nb[k + 1] - nb[k]));
            }
        }
    }

    // 정밀 배치(담금질) 조정값 — 벤치마크용으로 열어 둠
    public static double CongCap = 1.6, CongWeight = 1.0, AnnealT0 = 1.0;

    public static int AnnealSeed, RotMinPads = 16;
    public static double EscW = 0.5;
    public static bool OldPower, BypTight = true;
    public static double BypGap = 0;
    public static bool ChEscape = true;
    public static double? EffortOverride;

    public static int? TrialsOverride;

    static PlaceResult PlaceOnce(Board board, int passes, Action<string>? progress, CancellationToken ct)
    {
        var comps = board.Components;
        int nc = comps.Count;
        var R = board.Rules; double pitch = R.TrackWidth + R.Clearance;
        double sp = Math.Max(0.3, R.PlaceSpacing);
        var halo = comps.Select(c => sp * (0.6 + Math.Min(6, 0.35 * pitch * c.Fp.Pads.Count))).ToArray();
        double edge = R.EdgeClear + 1.0;
        double step = 1.27 * Math.Max(1, Math.Round(Math.Max(board.Width, board.Height) / 80));
        double cxB = board.Width / 2, cyB = board.Height / 2;

        // 넷 분류: 전원·큰 넷(GND, VCC …)은 어디에나 있으므로 위치 결정에 거의 영향 없게
        var nets = board.Nets.Where(n => n.Pads.Count >= 2).ToList();
        int nn0 = nets.Count;
        var netIdx = new Dictionary<int, int>();
        for (int k = 0; k < nn0; k++) netIdx[nets[k].Id] = k;
        // 역할에 따라 붙일 부품 → 가상 2핀 넷 (커넥터 핀·채널 핀·풀업 IC 핀·IC 전원 핀 옆으로 당김)
        var att = (RolesOn && R.PlaceRoles ? Roles(board) : new List<Attach>()).Where(a => a.Pad >= 0 && a.ToPad >= 0 && !comps[a.Comp].Locked).ToList();
        foreach (var a in att) nets.Add(new Net { Id = -1, Name = "~" + a.Role, Pads = { new PadRef(a.Comp, a.Pad), new PadRef(a.ToComp, a.ToPad) } });
        int nn = nets.Count;
        var netW = new double[nn];
        var netComps = new List<int>[nn];
        var netsOf = Enumerable.Range(0, nc).Select(_ => new List<int>()).ToArray();
        for (int k = 0; k < nn; k++)
        {
            var n = nets[k];
            netComps[k] = n.Pads.Select(p => p.Comp).Distinct().ToList();
            netW[k] = k >= nn0 ? att[k - nn0].W : (OldPower ? board.IsPowerNet(n) || n.Pads.Count > 16 : PowerLike(board, n)) ? 0.05 : 1.0;
            foreach (var ci in netComps[k]) netsOf[ci].Add(k);
        }

        var placed = comps.Select(c => c.Locked).ToArray();
        // 바이패스 콘덴서 → 붙을 IC 와 그 전원 핀 (IC 를 놓자마자 그 핀 바로 옆에 먼저 놓고 고정)
        var bypOf = Enumerable.Repeat(-1, nc).ToArray(); var bypPin = new int[nc]; var bypPad = new int[nc];
        foreach (var a in att.Where(a => a.Role == "바이패스")) { bypOf[a.Comp] = a.ToComp; bypPin[a.Comp] = a.ToPad; bypPad[a.Comp] = a.Pad; }
        // 핀 많은 IC(CPU)와 채널 IC(버퍼·포토커플러: 입력 변은 커넥터 쪽, 출력 변은 CPU 쪽으로)
        var bigIc = comps.Select(c => EscapeOn && R.PlaceRoles && !IsConnector(c) && (c.Fp.Pads.Count >= 32 || ChEscape && PinSwap.KindOf(c) != null)).ToArray();
        var pinned = new bool[nc];     // 채널 줄이 붙은 IC: 다시 놓기·정밀 배치에서 옮기지 않음
        var movable = Enumerable.Range(0, nc).Where(i => !comps[i].Locked).ToList();
        var rect = comps.Select(Board.Courtyard).ToArray();

        // ── 1단계: 이차(스프링) 배치 ── 고정 부품(커넥터)의 패드를 닻으로 삼아
        //  연결된 부품끼리 스프링으로 당김 → 커넥터 부품은 커넥터 옆, 많이 연결된 CPU 는 가운데로
        var qx = new double[nc]; var qy = new double[nc];
        for (int i = 0; i < nc; i++) { qx[i] = comps[i].Locked ? comps[i].X : cxB; qy[i] = comps[i].Locked ? comps[i].Y : cyB; }
        var springs = Enumerable.Range(0, nc).Select(_ => new List<(int j, double ax, double ay, double w)>()).ToArray();
        for (int k = 0; k < nn; k++)
        {
            var cs = netComps[k]; int m = cs.Count;
            if (m < 2 || netW[k] < 1) continue;
            double w = (k >= nn0 ? netW[k] : 1.0) / (m - 1);
            foreach (var i in cs)
            {
                if (comps[i].Locked) continue;
                foreach (var j in cs)
                {
                    if (j == i) continue;
                    if (comps[j].Locked)
                    {
                        // 고정 부품: 이 넷에 닿는 패드 위치를 닻으로
                        var pads = nets[k].Pads.Where(p => p.Comp == j).Select(p => board.PadWorld(p.Comp, p.Pad)).ToList();
                        springs[i].Add((-1, pads.Average(p => p.X), pads.Average(p => p.Y), w));
                    }
                    else springs[i].Add((j, 0, 0, w));
                }
            }
        }
        const double centerPull = 0.002;
        for (int it = 0; it < 400; it++)
            foreach (var i in movable)
            {
                double sx = centerPull * cxB, sy = centerPull * cyB, sw = centerPull;
                foreach (var (j, ax, ay, w) in springs[i])
                {
                    if (j < 0) { sx += w * ax; sy += w * ay; }
                    else { sx += w * qx[j]; sy += w * qy[j]; }
                    sw += w;
                }
                qx[i] = sx / sw; qy[i] = sy / sw;
            }

        // ── 1b단계: 퍼뜨리기 ── 스프링 배치는 가운데로 몰리므로, 가장자리 고정 부품(커넥터) 안쪽 영역에
        //  부품 면적이 고르게 차도록 순서는 지키면서 위치를 늘림 (가로·세로 번갈아)
        var (ix1, iy1, ix2, iy2) = InnerArea(board, edge);
        var area = comps.Select((c, i) => (c.Fp.Courtyard.X2 - c.Fp.Courtyard.X1 + halo[i]) * (c.Fp.Courtyard.Y2 - c.Fp.Courtyard.Y1 + halo[i])).ToArray();
        if (movable.Count > 4 && SpreadOn)
            for (int it = 0; it < 4; it++)
            {
                Spread(movable, qx, qy, area, ix1, ix2, iy1, iy2, 0.6);
                Spread(movable, qy, qx, area, iy1, iy2, ix1, ix2, 0.6);
            }

        // 넷 하나의 패드 묶음 길이(HPWL). ci 를 뺀 나머지 배치 패드의 bbox 는 BestSpot 마다 한 번만 계산
        var ox1 = new double[nn]; var oy1 = new double[nn]; var ox2 = new double[nn]; var oy2 = new double[nn]; var ocnt = new int[nn];
        void OthersBox(int ci)
        {
            foreach (var k in netsOf[ci])
            {
                double x1 = double.MaxValue, y1 = double.MaxValue, x2 = double.MinValue, y2 = double.MinValue; int cnt = 0;
                foreach (var p in nets[k].Pads)
                {
                    if (p.Comp == ci || !placed[p.Comp]) continue;
                    var pw = board.PadWorld(p.Comp, p.Pad);
                    x1 = Math.Min(x1, pw.X); y1 = Math.Min(y1, pw.Y); x2 = Math.Max(x2, pw.X); y2 = Math.Max(y2, pw.Y); cnt++;
                }
                ox1[k] = x1; oy1[k] = y1; ox2[k] = x2; oy2[k] = y2; ocnt[k] = cnt;
            }
        }
        // 지금 위치에서 ci 가 걸친 넷들의 길이 합 (OthersBox(ci) 가 먼저 불려 있어야 함)
        double dispW = 0;           // 1단계 위치에서 벗어난 거리에 대한 가중치 (처음 놓을 때만)
        double Cost(int ci)
        {
            var c = comps[ci]; double total = 0;
            foreach (var k in netsOf[ci])
            {
                double x1 = ox1[k], y1 = oy1[k], x2 = ox2[k], y2 = oy2[k];
                foreach (var p in nets[k].Pads)
                {
                    if (p.Comp != ci) continue;
                    var pw = board.PadWorld(ci, p.Pad);
                    x1 = Math.Min(x1, pw.X); y1 = Math.Min(y1, pw.Y); x2 = Math.Max(x2, pw.X); y2 = Math.Max(y2, pw.Y);
                }
                total += netW[k] * ((x2 - x1) + (y2 - y1));
            }
            if (IsConnector(c))
            {
                var cy = Board.Courtyard(c);
                total += 0.5 * Math.Min(Math.Min(cy.X1, cy.Y1), Math.Min(board.Width - cy.X2, board.Height - cy.Y2));
            }
            if (dispW > 0) total += dispW * (Math.Abs(c.X - qx[ci]) + Math.Abs(c.Y - qy[ci]));
            total += 0.002 * (Math.Abs(c.X - cxB) + Math.Abs(c.Y - cyB));
            if (bigIc[ci]) total += EscW * Escape(ci);
            return total;
        }

        // CPU 처럼 핀 많은 IC 의 '핀 빠져나가기' 비용: 핀이 향한 변의 바깥쪽에 상대가 있어야 배선이 바로 나감.
        //  상대(그 넷의 다른 패드 무게중심)가 핀 뒤쪽(IC 몸통 너머)에 있으면 그 거리만큼 벌점 → IC 방향·위치를 핀 기준으로 정함
        double Escape(int ci)
        {
            var c = comps[ci]; double e = 0;
            for (int p = 0; p < c.PadNet.Length; p++)
            {
                if (!netIdx.TryGetValue(c.PadNet[p], out int k) || netW[k] < 1) continue;
                double sx = 0, sy = 0; int cnt = 0;
                foreach (var q in nets[k].Pads)
                {
                    if (q.Comp == ci || !placed[q.Comp]) continue;
                    var w = board.PadWorld(q.Comp, q.Pad); sx += w.X; sy += w.Y; cnt++;
                }
                if (cnt == 0) continue;
                var pw = board.PadWorld(ci, p); var nv = PadNormal(c, p);
                double behind = -((sx / cnt - pw.X) * nv.x + (sy / cnt - pw.Y) * nv.y);
                if (behind > 0) e += behind;
            }
            return e;
        }

        bool Overlaps(int ci)
        {
            var a = Board.Courtyard(comps[ci]);
            if (a.X1 < edge || a.Y1 < edge || a.X2 > board.Width - edge || a.Y2 > board.Height - edge) return true;
            if (Cutout.RectHits(board.CopperCutouts(), a, edge)) return true;   // 컷아웃 둘레도 보드 외곽처럼
            if (SlotHole.RectHits(board.Slots, a, edge)) return true;   // 슬롯홀도
            for (int j = 0; j < nc; j++)
            {
                if (j == ci || !placed[j]) continue;
                var b = rect[j];
                // 바이패스 콘덴서와 그 IC 사이는 배선 채널 대신 콘덴서 자기 여유만 (전원 핀에 바짝)
                double gap = BypTight && (bypOf[ci] == j || bypOf[j] == ci) ? Math.Max(Math.Min(halo[ci], halo[j]), BypGap * Math.Max(halo[ci], halo[j])) : Math.Max(halo[ci], halo[j]);
                if (a.X1 < b.X2 + gap && a.X2 + gap > b.X1 && a.Y1 < b.Y2 + gap && a.Y2 + gap > b.Y1) return true;
            }
            return false;
        }

        double Snap(double v) => Math.Round(v / step) * step;
        int[] rots = { 0, 90, 180, 270 };
        var grid = new List<(double x, double y)>();
        for (double y = edge; y <= board.Height - edge; y += step)
            for (double x = edge; x <= board.Width - edge; x += step) grid.Add((Snap(x), Snap(y)));

        // 배치된 이웃 패드의 무게중심 (없으면 1단계 위치)
        (double x, double y) Centroid(int ci)
        {
            double sx = 0, sy = 0, sw = 0;
            foreach (var k in netsOf[ci])
                foreach (var p in nets[k].Pads)
                    if (p.Comp != ci && placed[p.Comp]) { var pw = board.PadWorld(p.Comp, p.Pad); sx += netW[k] * pw.X; sy += netW[k] * pw.Y; sw += netW[k]; }
            return sw > 0 ? (sx / sw, sy / sw) : (qx[ci], qy[ci]);
        }

        // 목표점에서 가까운 순으로 후보 시험, 유효 후보 maxValid 개를 보면 중단
        (double x, double y, int rot, double v)? BestSpot(int ci, double tx, double ty, int maxValid)
        {
            var c = comps[ci];
            OthersBox(ci);
            var cand = grid.OrderBy(g => (g.x - tx) * (g.x - tx) + (g.y - ty) * (g.y - ty));
            (double x, double y, int rot, double v)? best = null;
            int valid = 0;
            foreach (var (x, y) in cand)
            {
                bool any = false;
                foreach (var r in rots)
                {
                    c.X = x; c.Y = y; c.Rot = r;
                    if (Overlaps(ci)) continue;
                    any = true;
                    double v = Cost(ci);
                    if (best == null || v < best.Value.v - 1e-9) best = (c.X, c.Y, r, v);
                }
                if (any && ++valid >= maxValid) break;
            }
            return best;
        }

        // ── 2단계: 겹치지 않게 차례로 놓기 ──
        //  큰 부품(핀 많은 CPU 등)을 먼저 1단계 자리에, 나머지는 이미 놓인 부품과의 길이 + 1단계 자리와의 거리
        //  (큰 전해콘덴서처럼 면적이 큰 부품도 먼저 — 나중엔 들어갈 빈자리가 없을 수 있음)
        var chIc = comps.Select(c => RolesOn && R.PlaceRoles && PinSwap.KindOf(c) != null).ToArray();
        var order = movable.OrderByDescending(i => comps[i].Fp.Pads.Count >= 16 || chIc[i] ? Math.Max(16, comps[i].Fp.Pads.Count) : area[i] >= 60 ? 1 : 0)
            .ThenByDescending(i => netsOf[i].Sum(k => netW[k]))
            .ThenByDescending(i => comps[i].Fp.Pads.Count).ToList();
        var failed = new List<int>();
        // 비슷한 회로(같은 풋프린트·값에 같은 종류의 부품이 붙은 것, 3개 이상)는 일렬로
        // 채널 부품(버퍼·포토커플러) 한 변의 핀에 붙은 부품, 한 IC 한 변의 풀업·풀다운 3개 이상 → 그 변 바깥에 핀 순서대로 한 줄 (한 핀에 둘이면 두 번째 줄)
        var inCh = new bool[nc];
        var attPad = new int[nc]; var attTo = new int[nc];
        foreach (var a in att) { attPad[a.Comp] = a.Pad; attTo[a.Comp] = a.ToPad; }
        var chRows = new List<(int ic, List<int> mem, int tier)>();
        if (R.PlaceRows)
            foreach (var g in att.Where(a => a.Role == "채널" || a.Role == "풀업/풀다운").GroupBy(a => (a.ToComp, LocalSide(comps[a.ToComp], a.ToPad))))
            {
                var icc = comps[g.Key.ToComp];
                var l = g.OrderBy(a => LocalAlong(icc, a.ToPad)).ToList();
                var tiers = new List<List<Attach>>(); var cntOn = new Dictionary<int, int>();
                foreach (var a in l)
                {
                    int t = cntOn.GetValueOrDefault(a.ToPad); cntOn[a.ToPad] = t + 1;
                    while (tiers.Count <= t) tiers.Add(new List<Attach>());
                    tiers[t].Add(a);
                }
                for (int t = 0; t < tiers.Count; t++)
                    if (tiers[t].Count >= 3)
                    {
                        chRows.Add((g.Key.ToComp, tiers[t].Select(a => a.Comp).ToList(), t));
                        foreach (var a in tiers[t]) inCh[a.Comp] = true;
                    }
            }
        var rows = RowsOn && R.PlaceRows ? SimilarGroups() : new List<List<int>>();
        int chBase = rows.Count;
        foreach (var cr in chRows) rows.Add(cr.mem);
        var rowOf = new int[nc]; Array.Fill(rowOf, -1);
        for (int g = 0; g < rows.Count; g++) foreach (var i in rows[g]) rowOf[i] = g;
        var aligned = new bool[nc];
        // 바이패스 콘덴서보다 그 IC 를 먼저 (IC 를 놓자마자 콘덴서를 전원 핀 옆에 놓으므로)
        {
            var o2 = new List<int>(); var inO = new bool[nc];
            foreach (int ci in order)
            {
                if (bypOf[ci] >= 0 && !comps[bypOf[ci]].Locked && !inO[bypOf[ci]]) { o2.Add(bypOf[ci]); inO[bypOf[ci]] = true; }
                if (!inO[ci]) { o2.Add(ci); inO[ci] = true; }
            }
            order = o2;
        }
        foreach (int i in Enumerable.Range(0, nc).Where(i => comps[i].Locked)) PlaceBypass(i);
        dispW = 0.4;
        foreach (int ci in order)
        {
            var c = comps[ci];
            if (placed[ci]) continue;
            if (rowOf[ci] >= 0)
            {
                int g = rowOf[ci];
                if (g >= chBase ? PlaceChannelRow(g - chBase) || PlaceRow(rows[g]) : PlaceRow(rows[g])) continue;
            }
            var b = BestSpot(ci, qx[ci], qy[ci], 48);
            if (b != null) { c.X = b.Value.x; c.Y = b.Value.y; c.Rot = b.Value.rot; placed[ci] = true; rect[ci] = Board.Courtyard(c); }
            else failed.Add(ci);
            if (placed[ci]) PlaceBypass(ci);
            // 채널 IC 를 놓으면 바로 그 핀 옆 줄을 놓음 (나중엔 주변이 차서 자리가 없음)
            if (placed[ci])
                for (int r = 0; r < chRows.Count; r++)
                    if (chRows[r].ic == ci && !chRows[r].mem.Any(i => placed[i])) PlaceChannelRow(r);
        }
        dispW = 0;

        // ── 3단계: 개선 ── 하나씩 빼서 이웃 무게중심 근처에 다시 놓기 + 같은 풋프린트끼리 자리 바꾸기
        int nPass = Math.Max(passes, comps.Any(c => c.Locked) ? 6 : passes);
        for (int p = 0; p < nPass; p++)
        {
            bool moved = false;
            foreach (int ci in order)
            {
                if (!placed[ci] || aligned[ci] || pinned[ci]) continue;
                var c = comps[ci];
                double ox = c.X, oy = c.Y; int orot = c.Rot;
                placed[ci] = false;
                OthersBox(ci);
                double oldCost = Cost(ci);
                var (tx, ty) = Centroid(ci);
                var b = BestSpot(ci, tx, ty, 64);
                if (b != null && b.Value.v < oldCost - 1e-6) { c.X = b.Value.x; c.Y = b.Value.y; c.Rot = b.Value.rot; moved = true; }
                else { c.X = ox; c.Y = oy; c.Rot = orot; }
                placed[ci] = true; rect[ci] = Board.Courtyard(c);
            }
            if (SwapPass()) moved = true;
            if (!moved) break;
        }
        if (failed.Count == 0) Anneal(EffortOverride ?? board.Rules.PlaceEffort);

        // 같은 모양·값이고 붙은 부품 종류도 같은 것끼리 (전원 넷 제외). 9개 이상이면 8개 이하 줄로 나눔
        List<List<int>> SimilarGroups()
        {
            string Key(int i) => comps[i].FpName + "|" + comps[i].Value;
            var sig = new string[nc];
            foreach (var i in movable)
            {
                var nb = new SortedSet<string>(StringComparer.Ordinal);
                foreach (var k in netsOf[i]) if (netW[k] >= 1) foreach (var j in netComps[k]) if (j != i) nb.Add(Key(j));
                sig[i] = string.Join(",", nb);
            }
            var res = new List<List<int>>();
            foreach (var g in movable.Where(i => !inCh[i] && bypOf[i] < 0 && !IsConnector(comps[i]) && comps[i].Fp.Pads.Count <= 8 && sig[i].Length > 0).GroupBy(i => Key(i) + "#" + sig[i]))
            {
                var l = g.ToList();
                if (l.Count < 3) continue;
                bool horiz = l.Max(i => qx[i]) - l.Min(i => qx[i]) >= l.Max(i => qy[i]) - l.Min(i => qy[i]);
                l = l.OrderBy(i => horiz ? qx[i] : qy[i]).ToList();
                int chunks = (l.Count + 7) / 8, per = (l.Count + chunks - 1) / chunks;
                for (int s = 0; s < l.Count; s += per) { var part = l.Skip(s).Take(per).ToList(); if (part.Count >= 3) res.Add(part); }
            }
            return res;
        }

        // 묶음을 한 줄(가로 또는 세로, 같은 각도, 같은 간격)로: 1단계 위치의 가운데에서 가까운 빈 자리 중 길이가 가장 짧은 곳
        bool PlaceRow(List<int> mem)
        {
            double gx = mem.Average(i => qx[i]), gy = mem.Average(i => qy[i]);
            (double ax, double ay, bool horiz, int rot, double v, List<int> ord)? best = null;
            var cand = grid.OrderBy(g => (g.x - gx) * (g.x - gx) + (g.y - gy) * (g.y - gy)).ToList();
            foreach (bool horiz in new[] { true, false })
            {
                var ord = mem.OrderBy(i => horiz ? qx[i] : qy[i]).ToList();
                foreach (int rot in rots)
                {
                    double along = 0, across = 0, hmax = 0;
                    foreach (var i in ord)
                    {
                        var c = comps[i]; c.Rot = rot; c.X = 0; c.Y = 0;
                        var r = Board.Courtyard(c);
                        along = Math.Max(along, horiz ? r.X2 - r.X1 : r.Y2 - r.Y1);
                        across = Math.Max(across, horiz ? r.Y2 - r.Y1 : r.X2 - r.X1);
                        hmax = Math.Max(hmax, halo[i]);
                    }
                    if (along > across + 1e-6) continue;     // 짧은 쪽으로 나란히 (줄이 길어지지 않게)
                    double pitchRow = Math.Ceiling((along + hmax + 0.05) / 1.27) * 1.27;
                    int valid = 0;
                    foreach (var (x0, y0) in cand)
                    {
                        bool ok = true;
                        for (int t = 0; t < ord.Count && ok; t++)
                        {
                            var c = comps[ord[t]]; double off = (t - (ord.Count - 1) / 2.0) * pitchRow;
                            c.Rot = rot; c.X = horiz ? Snap(x0) + off : Snap(x0); c.Y = horiz ? Snap(y0) : Snap(y0) + off;
                            if (Overlaps(ord[t])) ok = false;
                        }
                        if (!ok) continue;
                        double v = 0;
                        foreach (var i in ord) { OthersBox(i); v += Cost(i); }
                        if (best == null || v < best.Value.v) best = (x0, y0, horiz, rot, v, ord);
                        if (++valid >= 24) break;
                    }
                }
            }
            if (best == null) return false;
            var bb = best.Value;
            {
                double along = 0, hmax = 0;
                foreach (var i in bb.ord)
                {
                    var c = comps[i]; c.Rot = bb.rot; c.X = 0; c.Y = 0;
                    var r = Board.Courtyard(c);
                    along = Math.Max(along, bb.horiz ? r.X2 - r.X1 : r.Y2 - r.Y1);
                    hmax = Math.Max(hmax, halo[i]);
                }
                double pitchRow = Math.Ceiling((along + hmax + 0.05) / 1.27) * 1.27;
                for (int t = 0; t < bb.ord.Count; t++)
                {
                    int i = bb.ord[t]; var c = comps[i]; double off = (t - (bb.ord.Count - 1) / 2.0) * pitchRow;
                    c.Rot = bb.rot; c.X = bb.horiz ? Snap(bb.ax) + off : Snap(bb.ax); c.Y = bb.horiz ? Snap(bb.ay) : Snap(bb.ay) + off;
                    placed[i] = true; aligned[i] = true; rect[i] = Board.Courtyard(c);
                }
            }
            return true;
        }

        // 채널 줄: IC 의 그 변 바깥에, 변과 나란히, 붙는 핀 순서대로. 각 부품은 긴 쪽이 IC 에서 바깥으로(짧은 쪽으로 나란히),
        //  붙는 패드가 IC 쪽. IC 에서 가까운 곳부터 바깥으로, 옆으로 조금씩 밀어 보며 빈 자리를 찾음
        bool PlaceChannelRow(int r)
        {
            var (ic, mem, tier) = chRows[r];
            if (!placed[ic]) return false;
            var C = comps[ic];
            var nv = PadNormal(C, attTo[mem[0]]);
            double nx = nv.x, ny = nv.y, dx = -ny, dy = nx;
            double Along(int i) { var w = board.PadWorld(ic, attTo[i]); return w.X * dx + w.Y * dy; }
            var ord = mem.OrderBy(Along).ToList();
            int N = ord.Count;
            var rotOf = new int[N];
            double along = 0, across = 0, hm = 0;
            for (int t = 0; t < N; t++)
            {
                var c = comps[ord[t]]; int bestRot = -1; double bestProj = double.MaxValue, ea0 = 0, en0 = 0;
                foreach (int rot in rots)
                {
                    c.Rot = rot; c.X = 0; c.Y = 0;
                    var cr = Board.Courtyard(c);
                    double ea = Math.Abs(dx) > 0.5 ? cr.X2 - cr.X1 : cr.Y2 - cr.Y1, en = Math.Abs(nx) > 0.5 ? cr.X2 - cr.X1 : cr.Y2 - cr.Y1;
                    if (ea > en + 1e-6) continue;
                    var pw = board.PadWorld(ord[t], attPad[ord[t]]);
                    double proj = pw.X * nx + pw.Y * ny;
                    if (proj < bestProj - 1e-9) { bestProj = proj; bestRot = rot; ea0 = ea; en0 = en; }
                }
                if (bestRot < 0) return false;
                rotOf[t] = bestRot; along = Math.Max(along, ea0); across = Math.Max(across, en0); hm = Math.Max(hm, halo[ord[t]]);
            }
            double pitchRow = Math.Ceiling((along + hm + 0.05) / 0.635) * 0.635;
            var icr = rect[ic];
            double icx = (icr.X1 + icr.X2) / 2, icy = (icr.Y1 + icr.Y2) / 2;
            double half = Math.Abs(nx) > 0.5 ? (icr.X2 - icr.X1) / 2 : (icr.Y2 - icr.Y1) / 2;
            double icAlong = icx * dx + icy * dy;
            double center = ord.Average(Along);
            double S(double v) => Math.Round(v / 0.635) * 0.635;
            for (double s = half + Math.Max(halo[ic], hm) + across / 2 + tier * (across + hm); s < half + 30; s += 0.635)
                for (int sl = 0; sl <= 20; sl++)
                {
                    double slide = (sl % 2 == 1 ? 1 : -1) * ((sl + 1) / 2) * 0.635;
                    bool ok = true;
                    for (int t = 0; t < N && ok; t++)
                    {
                        var c = comps[ord[t]];
                        double off = center + slide + (t - (N - 1) / 2.0) * pitchRow - icAlong;
                        c.Rot = rotOf[t]; c.X = S(icx + nx * s + dx * off); c.Y = S(icy + ny * s + dy * off);
                        if (Overlaps(ord[t])) ok = false;
                    }
                    if (!ok) continue;
                    for (int t = 0; t < N; t++)
                    {
                        var c = comps[ord[t]];
                        double off = center + slide + (t - (N - 1) / 2.0) * pitchRow - icAlong;
                        c.Rot = rotOf[t]; c.X = S(icx + nx * s + dx * off); c.Y = S(icy + ny * s + dy * off);
                        int i = ord[t]; placed[i] = true; aligned[i] = true; rect[i] = Board.Courtyard(c);
                    }
                    pinned[ic] = true;
                    return true;
                }
            return false;
        }

        // 바이패스 콘덴서: 붙을 전원 핀에서 가장 가까운 빈 자리 (콘덴서 전원 패드 ↔ IC 전원 핀 거리 최소, 접지 패드는 바깥쪽),
        //  놓은 뒤 콘덴서와 IC 는 고정 (이후 단계에서 떨어지지 않게)
        void PlaceBypass(int ic)
        {
            bool any = false;
            foreach (int cap in movable.Where(i => bypOf[i] == ic && !placed[i]).OrderBy(i => comps[i].Ref.StartsWith("BC", StringComparison.OrdinalIgnoreCase) ? 0 : 1))
            {
                var c = comps[cap];
                var pin = board.PadWorld(ic, bypPin[cap]);
                var nv = PadNormal(comps[ic], bypPin[cap]);
                int gnd = 1 - bypPad[cap];
                (double x, double y, int rot, double v)? best = null;
                const double gs = 0.635;
                for (double dy = -12; dy <= 12; dy += gs)
                    for (double dx = -12; dx <= 12; dx += gs)
                        foreach (int rot in rots)
                        {
                            c.Rot = rot; c.X = 0; c.Y = 0;
                            var pp = board.PadWorld(cap, bypPad[cap]); var gp = board.PadWorld(cap, gnd);
                            // 전원 패드를 핀 + (dx,dy) 에 오도록
                            c.X = Math.Round((pin.X + dx - pp.X) / gs) * gs; c.Y = Math.Round((pin.Y + dy - pp.Y) / gs) * gs;
                            double px = c.X + pp.X, py = c.Y + pp.Y, gx = c.X + gp.X, gy = c.Y + gp.Y;
                            double d = Math.Sqrt((px - pin.X) * (px - pin.X) + (py - pin.Y) * (py - pin.Y));
                            if (best != null && d >= best.Value.v) continue;
                            // 접지 패드가 IC 쪽(핀 뒤)으로 가면 조금 손해
                            double v = d + 0.2 * Math.Max(0, -((gx - px) * nv.x + (gy - py) * nv.y));
                            if (best != null && v >= best.Value.v) continue;
                            if (Overlaps(cap)) continue;
                            best = (c.X, c.Y, rot, v);
                        }
                if (best == null) continue;
                c.X = best.Value.x; c.Y = best.Value.y; c.Rot = best.Value.rot;
                placed[cap] = true; pinned[cap] = true; rect[cap] = Board.Courtyard(c); any = true;
            }
            if (any) pinned[ic] = true;
        }

        // 같은 풋프린트 두 부품의 자리를 바꿔 길이가 줄면 바꿈
        bool SwapPass()
        {
            bool any = false;
            foreach (var g in order.Where(i => placed[i]).GroupBy(i => comps[i].FpName))
            {
                var l = g.ToList();
                if (l.Count < 2 || l.Count > 80) continue;
                for (int a = 0; a < l.Count; a++)
                    for (int b = a + 1; b < l.Count; b++)
                    {
                        int i = l[a], j = l[b];
                        if (aligned[i] != aligned[j] || pinned[i] || pinned[j]) continue;   // 일렬 배치를 깨지 않게
                        double before = PairCost(i, j);
                        Exchange(i, j);
                        double after = PairCost(i, j);
                        if (after < before - 1e-6) { any = true; continue; }
                        Exchange(i, j);
                    }
            }
            return any;
        }
        void Exchange(int i, int j)
        {
            var a = comps[i]; var b = comps[j];
            (a.X, b.X) = (b.X, a.X); (a.Y, b.Y) = (b.Y, a.Y); (a.Rot, b.Rot) = (b.Rot, a.Rot);
            rect[i] = Board.Courtyard(a); rect[j] = Board.Courtyard(b);
        }
        // 두 부품이 걸친 넷들의 전체 길이
        double PairCost(int i, int j)
        {
            double t = 0;
            foreach (var k in netsOf[i].Union(netsOf[j]))
            {
                double x1 = double.MaxValue, y1 = double.MaxValue, x2 = double.MinValue, y2 = double.MinValue;
                foreach (var p in nets[k].Pads)
                {
                    if (!placed[p.Comp]) continue;
                    var pw = board.PadWorld(p.Comp, p.Pad);
                    x1 = Math.Min(x1, pw.X); y1 = Math.Min(y1, pw.Y); x2 = Math.Max(x2, pw.X); y2 = Math.Max(y2, pw.Y);
                }
                if (x2 >= x1) t += netW[k] * ((x2 - x1) + (y2 - y1));
            }
            return t;
        }

        // ── 4단계: 정밀 배치 (담금질, simulated annealing) ──
        //  부품 하나 옮기기/돌리기, 비슷한 크기 두 부품 맞바꾸기를 무작위로 시도해서
        //  비용 = 넷 길이(HPWL) + 배선 혼잡(RUDY: 넷 상자에 퍼진 배선 밀도가 한계를 넘는 만큼) 이 줄면 받아들이고,
        //  늘어도 '온도'에 따라 가끔 받아들여 국소 최적에서 빠져나옴. 온도는 시간에 따라 내려감.
        //  일렬 배치한 부품은 같은 줄 안에서만 맞바꿈
        void Anneal(double seconds)
        {
            if (seconds <= 0 || ct.IsCancellationRequested) return;
            // 고정한 IC 는 바이패스 콘덴서·채널 줄과 한 덩어리로만 옮김 (평행 이동)
            var grp = new List<int>?[nc];
            foreach (int ic in movable.Where(i => pinned[i] && !comps[i].Locked && bypOf[i] < 0))
            {
                var l = new List<int> { ic };
                l.AddRange(movable.Where(i => placed[i] && bypOf[i] == ic && pinned[i]));
                foreach (var cr in chRows) if (cr.ic == ic) l.AddRange(cr.mem.Where(i => placed[i] && aligned[i]));
                grp[ic] = l.Distinct().ToList();
            }
            var mov = movable.Where(i => placed[i] && (!pinned[i] || grp[i] != null)).ToList();
            if (mov.Count < 2) return;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var rnd = new Random(12345 + AnnealSeed);
            const double g = 2.0;
            int gw = Math.Max(1, (int)Math.Ceiling(board.Width / g)), gh = Math.Max(1, (int)Math.Ceiling(board.Height / g));
            var dens = new double[gw * gh];
            double pen = 0;
            double Pen(double v) => v > CongCap ? (v - CongCap) * (v - CongCap) : 0;
            var hp = new double[nn];
            var nb = new (double x1, double y1, double x2, double y2)[nn];
            void Box(int k)
            {
                double x1 = double.MaxValue, y1 = double.MaxValue, x2 = double.MinValue, y2 = double.MinValue;
                foreach (var p in nets[k].Pads)
                {
                    if (!placed[p.Comp]) continue;
                    var w = board.PadWorld(p.Comp, p.Pad);
                    x1 = Math.Min(x1, w.X); y1 = Math.Min(y1, w.Y); x2 = Math.Max(x2, w.X); y2 = Math.Max(y2, w.Y);
                }
                if (x1 > x2) { x1 = x2 = y1 = y2 = 0; }
                nb[k] = (x1, y1, x2, y2); hp[k] = (x2 - x1) + (y2 - y1);
            }
            void Rudy(int k, int sign)
            {
                if (netW[k] < 1 || k >= nn0) return;     // 전원·큰 넷, 가상(붙이기) 넷은 혼잡에서 뺌
                var (x1, y1, x2, y2) = nb[k];
                double w = Math.Max(g, x2 - x1), h = Math.Max(g, y2 - y1), d = sign * (w + h) / (w * h);
                int bx1 = Math.Clamp((int)(x1 / g), 0, gw - 1), bx2 = Math.Clamp((int)(x2 / g), 0, gw - 1);
                int by1 = Math.Clamp((int)(y1 / g), 0, gh - 1), by2 = Math.Clamp((int)(y2 / g), 0, gh - 1);
                for (int by = by1; by <= by2; by++)
                    for (int bx = bx1; bx <= bx2; bx++)
                    {
                        int id = by * gw + bx;
                        pen -= Pen(dens[id]); dens[id] += d; pen += Pen(dens[id]);
                    }
            }
            for (int k = 0; k < nn; k++) { Box(k); Rudy(k, 1); }
            // 핀 많은 IC 의 핀 빠져나가기 비용 (IC 마다 저장, 그 IC 의 넷이 움직이면 다시 계산)
            var bigs = Enumerable.Range(0, nc).Where(i => bigIc[i]).ToList();
            var bigNets = bigs.ToDictionary(b => b, b => new HashSet<int>(netsOf[b]));
            var escV = new double[nc];
            foreach (var b in bigs) escV[b] = Escape(b);
            var escSave = new List<(int b, double v)>();
            double Total() { double t = 0; for (int k = 0; k < nn; k++) t += netW[k] * hp[k]; foreach (var b in bigs) t += EscW * escV[b]; return t + CongWeight * g * g * pen; }

            double R0 = Math.Max(board.Width, board.Height) * 0.3;
            var affected = new List<int>();
            var saveHp = new List<(int k, double hp, (double, double, double, double) box)>();
            // 한 번 시도: 받아들이면 true. T<=0 이면 좋아질 때만
            var gSave = new List<(int m, double x, double y)>();
            bool GroupTry(int head, double T, double radius, out double delta)
            {
                delta = 0;
                var mem = grp[head]!;
                double ddx = Math.Round((rnd.NextDouble() * 2 - 1) * radius / 1.27) * 1.27, ddy = Math.Round((rnd.NextDouble() * 2 - 1) * radius / 1.27) * 1.27;
                if (ddx == 0 && ddy == 0) return false;
                affected.Clear();
                foreach (var m in mem) foreach (var k in netsOf[m]) if (!affected.Contains(k)) affected.Add(k);
                saveHp.Clear(); gSave.Clear();
                double before = 0, penBefore = pen;
                foreach (var k in affected) { before += netW[k] * hp[k]; saveHp.Add((k, hp[k], nb[k])); Rudy(k, -1); }
                foreach (var m in mem) { var c = comps[m]; gSave.Add((m, c.X, c.Y)); c.X += ddx; c.Y += ddy; rect[m] = Board.Courtyard(c); }
                bool ok = mem.All(m => !Overlaps(m));
                if (ok)
                {
                    double after = 0;
                    foreach (var k in affected) { Box(k); Rudy(k, 1); after += netW[k] * hp[k]; }
                    double de = 0; escSave.Clear();
                    foreach (var b in bigs)
                        if (mem.Contains(b) || affected.Any(bigNets[b].Contains))
                        {
                            double ne = Escape(b); de += ne - escV[b]; escSave.Add((b, escV[b])); escV[b] = ne;
                        }
                    delta = after - before + CongWeight * g * g * (pen - penBefore) + EscW * de;
                    if (delta < -1e-9 || (T > 0 && rnd.NextDouble() < Math.Exp(-delta / T))) return true;
                    foreach (var k in affected) Rudy(k, -1);
                    foreach (var (b, v) in escSave) escV[b] = v;
                }
                foreach (var (m, x, y) in gSave) { comps[m].X = x; comps[m].Y = y; rect[m] = Board.Courtyard(comps[m]); }
                foreach (var (k, h, b) in saveHp) { hp[k] = h; nb[k] = b; Rudy(k, 1); }
                return false;
            }

            bool Try(double T, double radius, out double delta)
            {
                delta = 0;
                int i = mov[rnd.Next(mov.Count)], j = -1;
                if (grp[i] != null) return GroupTry(i, T, radius, out delta);
                var ci = comps[i];
                double ox = ci.X, oy = ci.Y; int orot = ci.Rot;
                double jx = 0, jy = 0; int jrot = 0;
                if (aligned[i])
                {
                    var row = rows[rowOf[i]];
                    j = row[rnd.Next(row.Count)];
                    if (j == i) return false;
                }
                else if (rnd.NextDouble() < 0.3)
                {
                    // 비슷한 크기의 가까운 부품과 맞바꾸기
                    for (int t = 0; t < 8 && j < 0; t++)
                    {
                        int c = mov[rnd.Next(mov.Count)];
                        if (c == i || aligned[c] || grp[c] != null) continue;
                        double ra = area[c] / area[i];
                        if (ra < 0.5 || ra > 2 || Math.Abs(comps[c].X - ox) + Math.Abs(comps[c].Y - oy) > 2 * radius) continue;
                        j = c;
                    }
                    if (j < 0) return false;
                }
                // 영향 받는 넷
                affected.Clear();
                foreach (var k in netsOf[i]) affected.Add(k);
                if (j >= 0) foreach (var k in netsOf[j]) if (!affected.Contains(k)) affected.Add(k);
                saveHp.Clear();
                double before = 0, penBefore = pen;
                foreach (var k in affected) { before += netW[k] * hp[k]; saveHp.Add((k, hp[k], nb[k])); Rudy(k, -1); }
                // 옮기기
                if (j >= 0)
                {
                    var cj = comps[j]; jx = cj.X; jy = cj.Y; jrot = cj.Rot;
                    (ci.X, cj.X) = (cj.X, ci.X); (ci.Y, cj.Y) = (cj.Y, ci.Y);
                    if (aligned[i]) (ci.Rot, cj.Rot) = (cj.Rot, ci.Rot);
                    rect[i] = Board.Courtyard(ci); rect[j] = Board.Courtyard(cj);
                }
                else if (ci.Fp.Pads.Count >= RotMinPads && rnd.NextDouble() < 0.3)
                {
                    // 제자리 회전: 큰 IC(정사각 QFP 등)는 옮기기는 거의 겹쳐서 실패하지만 돌리기는 늘 가능 — 핀 방향이 배선에 큰 영향
                    int r = rots[rnd.Next(4)];
                    if (r == orot) r = rots[(Array.IndexOf(rots, orot) + 1 + rnd.Next(3)) % 4];
                    ci.Rot = r;
                    rect[i] = Board.Courtyard(ci);
                }
                else
                {
                    ci.X = Math.Round((ox + (rnd.NextDouble() * 2 - 1) * radius) / 1.27) * 1.27;
                    ci.Y = Math.Round((oy + (rnd.NextDouble() * 2 - 1) * radius) / 1.27) * 1.27;
                    if (rnd.NextDouble() < 0.2) ci.Rot = rots[rnd.Next(4)];
                    rect[i] = Board.Courtyard(ci);
                }
                bool ok = !Overlaps(i) && (j < 0 || !Overlaps(j));
                if (ok)
                {
                    double after = 0;
                    foreach (var k in affected) { Box(k); Rudy(k, 1); after += netW[k] * hp[k]; }
                    double de = 0; escSave.Clear();
                    foreach (var b in bigs)
                        if (b == i || b == j || affected.Any(bigNets[b].Contains))
                        {
                            double ne = Escape(b); de += ne - escV[b]; escSave.Add((b, escV[b])); escV[b] = ne;
                        }
                    delta = after - before + CongWeight * g * g * (pen - penBefore) + EscW * de;
                    if (delta < -1e-9 || (T > 0 && rnd.NextDouble() < Math.Exp(-delta / T))) return true;
                    foreach (var k in affected) Rudy(k, -1);
                    foreach (var (b, v) in escSave) escV[b] = v;
                }
                // 되돌리기
                ci.X = ox; ci.Y = oy; ci.Rot = orot; rect[i] = Board.Courtyard(ci);
                if (j >= 0) { var cj = comps[j]; cj.X = jx; cj.Y = jy; cj.Rot = jrot; rect[j] = Board.Courtyard(cj); }
                foreach (var (k, h, b) in saveHp) { hp[k] = h; nb[k] = b; Rudy(k, 1); }
                return false;   // delta 는 시험한 변화량 (겹쳐서 못 놓았으면 0)
            }

            // 처음 온도: 무작위 시도의 평균 증가량
            double sum = 0; int cnt = 0;
            for (int t = 0; t < 400; t++) { Try(0, R0 * 0.3, out var d); if (d > 0) { sum += d; cnt++; } }
            double T0 = (cnt > 0 ? sum / cnt : 1) * AnnealT0, Tend = T0 * 0.002;
            double start = Total(), lastReport = 0;
            long tries = 0, accepted = 0;
            while (!ct.IsCancellationRequested)
            {
                double f = sw.Elapsed.TotalSeconds / seconds;
                if (f >= 1) break;
                double T = T0 * Math.Pow(Tend / T0, f);
                double radius = Math.Max(1.27, R0 * Math.Pow(1 - f, 1.5));
                for (int s = 0; s < 200; s++) { tries++; if (Try(T, radius, out _)) accepted++; }
                if (progress != null && sw.Elapsed.TotalSeconds - lastReport >= 1)
                {
                    lastReport = sw.Elapsed.TotalSeconds;
                    progress($"정밀 배치 {Math.Min(100, f * 100):0}%  비용 {start:0} → {Total():0}  (시도 {tries:N0})");
                }
            }
            // 마무리: 온도 0 으로 좋아지는 것만
            for (int s = 0; s < 20 * mov.Count && !ct.IsCancellationRequested; s++) Try(0, 2.54, out _);
            progress?.Invoke($"정밀 배치 끝: 비용 {start:0} → {Total():0}, 시도 {tries:N0}, 받아들임 {accepted:N0}");
        }

        // 배치 실패 부품은 보드 밖 오른쪽에 쌓음
        double fy = 5;
        foreach (int ci in failed) { var c = comps[ci]; c.Rot = 0; c.X = board.Width + 10; c.Y = fy + 5; fy += 12; }
        return new PlaceResult { Failed = failed.Select(i => comps[i].Ref).ToList() };
    }
}
