// yPCBArtwork - 배선 다듬기 (F11)
//  고른 배선(트랙·비아)을 보기 좋게 정리합니다. 연결은 그대로, 간격 규칙은 지금보다 나빠지지 않게.
//   1) 길이 0 인 트랙·똑같이 겹친 트랙 지우기
//   2) 쓸모없는 비아 지우기: 스루홀 패드 위 비아, 한쪽 레이어에만 닿는 비아, 아무것에도 안 닿는 비아
//   3) 끝이 허공인 짧은 꼬리 지우기
//   4) 핀·비아·갈림길 사이 한 줄(체인)을 0/45/90° 직선(또는 두 토막)으로 곧게 — 계단·지그재그·0/45/90° 가 아닌 선분 정리
//   5) 90° 꺾임을 45° 로 깎기
//  넷마다 끝난 뒤 연결(미연결 수)이 늘었으면 그 넷은 원래대로 되돌립니다.
namespace YPcb.Core;

public static class TrackTidy
{
    public class Options
    {
        /// <summary>계단·지그재그를 0/45/90° 직선(또는 두 토막)으로 곧게</summary>
        public bool Straighten = true;
        /// <summary>90° 꺾임을 45° 로 깎기</summary>
        public bool Chamfer = true;
        /// <summary>쓸모없는 비아 지우기</summary>
        public bool RemoveVias = true;
        /// <summary>끝이 허공인 짧은 꼬리 지우기</summary>
        public bool RemoveStubs = true;
        /// <summary>꺾임 깎기 한쪽 길이 최대 (mm)</summary>
        public double MaxChamfer = 1.0;
        /// <summary>지울 꼬리의 최대 길이 (mm). 이보다 긴 미완성 배선은 남김</summary>
        public double MaxStub = 1.5;
    }

    public class Result
    {
        public int TearsRemoved, TracksBefore, TracksAfter, ViasRemoved, StubsRemoved, Duplicates, AnglesFixed, CornersChamfered, ChainsChanged, NetsReverted, Nets;
        public double LengthBefore, LengthAfter;
        /// <summary>다듬은 뒤 남은(새로 만든 것 포함) 트랙 — 화면에서 이어서 고르게</summary>
        public List<Track> Tracks = new();
        /// <summary>연결이 끊어질 뻔해 되돌린 넷 이름</summary>
        public List<string> RevertedNets = new();
        public bool Changed => ViasRemoved + StubsRemoved + Duplicates + ChainsChanged + TearsRemoved > 0;
        public string Summary()
        {
            if (!Changed) return NetsReverted > 0 ? $"다듬기: 바꾸면 연결이 끊어져 그대로 둠 (넷 {NetsReverted}개)" : "다듬기: 이미 깔끔합니다 (바꿀 것 없음)";
            var parts = new List<string> { $"트랙 {TracksBefore} → {TracksAfter}개", $"길이 {LengthBefore:0.#} → {LengthAfter:0.#}mm" };
            if (AnglesFixed > 0) parts.Add($"각도 고침 {AnglesFixed}");
            if (CornersChamfered > 0) parts.Add($"45° 깎기 {CornersChamfered}");
            if (ViasRemoved > 0) parts.Add($"비아 {ViasRemoved}개 지움");
            if (StubsRemoved > 0) parts.Add($"꼬리 {StubsRemoved}개 지움");
            if (Duplicates > 0) parts.Add($"겹친·길이 0 트랙 {Duplicates}개 지움");
            if (TearsRemoved > 0) parts.Add($"티어드롭 {TearsRemoved}개 지움 (다시 넣으려면 배선 ▾ ▸ 티어드롭 넣기)");
            if (NetsReverted > 0) parts.Add($"연결이 끊어질 뻔한 넷 {NetsReverted}개는 그대로 둠");
            return "다듬기: " + string.Join(", ", parts);
        }
    }

    const double Eps = 0.005;
    static double Len(Track t) => Math.Sqrt((t.X2 - t.X1) * (t.X2 - t.X1) + (t.Y2 - t.Y1) * (t.Y2 - t.Y1));

    /// <summary>선분이 0/45/90° 인가</summary>
    public static bool IsOctilinear(double x1, double y1, double x2, double y2)
    {
        double dx = Math.Abs(x2 - x1), dy = Math.Abs(y2 - y1);
        return dx < 1e-3 || dy < 1e-3 || Math.Abs(dx - dy) < 1e-3;
    }
    public static bool IsOctilinear(Track t) => IsOctilinear(t.X1, t.Y1, t.X2, t.Y2);

    /// <summary>보드 전체 다듬기</summary>
    public static Result TidyAll(Board b, Options? opt = null) => Tidy(b, b.Tracks.ToList(), b.Vias.ToList(), opt);

    /// <summary>고른 트랙·비아 다듬기. 고르지 않은 배선은 건드리지 않습니다 (장애물로만 봄)</summary>
    public static Result Tidy(Board b, IEnumerable<Track> selTracks, IEnumerable<Via>? selVias = null, Options? opt = null)
    {
        opt ??= new Options();
        selTracks = selTracks.ToList();
        // 티어드롭은 다듬을 넷에서 먼저 지움 (다듬은 뒤 '티어드롭 넣기' 로 다시 만듦)
        var tearNets = selTracks.Select(t => t.Net).Concat((selVias ?? Enumerable.Empty<Via>()).Select(v => v.Net)).ToHashSet();
        int tears = b.Tracks.RemoveAll(t => t.Tear && tearNets.Contains(t.Net));
        var all = b.Tracks.ToHashSet();
        var sel = selTracks.Where(all.Contains).ToHashSet();
        var allV = b.Vias.ToHashSet();
        var vsel = (selVias ?? Enumerable.Empty<Via>()).Where(allV.Contains).ToHashSet();
        var res = new Result { TracksBefore = sel.Count, LengthBefore = sel.Sum(Len), TearsRemoved = tears };
        var nets = sel.Select(t => t.Net).Concat(vsel.Select(v => v.Net)).Where(n => n != 0).Distinct().ToList();
        res.Nets = nets.Count;
        if (nets.Count == 0) { res.Tracks = sel.ToList(); res.TracksAfter = sel.Count; res.LengthAfter = res.LengthBefore; return res; }

        var pads = b.AllPads();
        var pourNets = PourSpec.NetIds(b);
        var outTracks = new HashSet<Track>();
        var work = new Result();

        foreach (int net in nets)
        {
            var keepT = b.Tracks.Where(t => t.Net == net).ToList(); var keepV = b.Vias.Where(v => v.Net == net).ToList();
            var npads = pads.Where(p => p.Net == net).ToList();
            int before = Islands(b, net, npads);
            var nsel = sel.Where(t => t.Net == net).ToHashSet();
            var nvsel = vsel.Where(v => v.Net == net).ToHashSet();
            var step = new Result();
            TidyNet(b, net, nsel, nvsel, npads, pourNets.Contains(net), opt, step);
            if (Islands(b, net, npads) > before)
            {
                // 연결이 끊어지면 이 넷은 원래대로 (바로 되돌려서 다음 넷이 실제 모양을 장애물로 봄)
                b.Tracks.RemoveAll(t => t.Net == net); b.Vias.RemoveAll(v => v.Net == net);
                b.Tracks.AddRange(keepT); b.Vias.AddRange(keepV);
                foreach (var t in sel.Where(t => t.Net == net)) outTracks.Add(t);
                res.NetsReverted++; res.RevertedNets.Add(b.NetName(net));
                continue;
            }
            foreach (var t in nsel) outTracks.Add(t);
            work.StubsRemoved += step.StubsRemoved; work.Duplicates += step.Duplicates; work.AnglesFixed += step.AnglesFixed;
            work.CornersChamfered += step.CornersChamfered; work.ChainsChanged += step.ChainsChanged;
        }
        var live = b.Tracks.ToHashSet();
        res.Tracks = outTracks.Where(live.Contains).ToList();
        res.TracksAfter = res.Tracks.Count;
        res.LengthAfter = res.Tracks.Sum(Len);
        res.ViasRemoved = b.Vias.Count < allV.Count ? allV.Count - b.Vias.Count : 0;
        res.StubsRemoved = work.StubsRemoved; res.Duplicates = work.Duplicates; res.AnglesFixed = work.AnglesFixed;
        res.CornersChamfered = work.CornersChamfered; res.ChainsChanged = work.ChainsChanged;
        return res;
    }

    /// <summary>넷의 패드가 몇 덩어리로 나뉘어 있는가 (트랙·비아·동박으로 이어진 것끼리 한 덩어리)</summary>
    static int Islands(Board b, int net, List<PadWorld> npads)
    {
        var items = new List<CopperItem>();
        foreach (var p in npads) items.Add(new CopperItem { Net = net, Kind = ItemKind.Pad, P = p });
        int np = items.Count;
        foreach (var t in b.Tracks) if (t.Net == net) items.Add(new CopperItem { Net = net, Kind = ItemKind.Trk, T = t });
        foreach (var v in b.Vias) if (v.Net == net) items.Add(new CopperItem { Net = net, Kind = ItemKind.Via, V = v });
        foreach (var q in b.Pours) if (q.Net == net) items.Add(new CopperItem { Net = net, Kind = ItemKind.Pour, Q = q });
        var roots = Connectivity.GroupItems(items);
        return Enumerable.Range(0, np).Select(i => roots[i]).Distinct().Count();
    }

    // ======================================================================
    static void TidyNet(Board b, int net, HashSet<Track> sel, HashSet<Via> vsel, List<PadWorld> npads, bool pourNet, Options opt, Result r)
    {
        // 1) 길이 0, 똑같이 겹친 트랙
        foreach (var t in sel.ToList())
        {
            if (Len(t) < 1e-4) { b.Tracks.Remove(t); sel.Remove(t); r.Duplicates++; continue; }
        }
        var list = sel.ToList();
        for (int i = 0; i < list.Count; i++)
            for (int j = i + 1; j < list.Count; j++)
            {
                var a = list[i]; var c = list[j];
                if (!sel.Contains(a) || !sel.Contains(c) || a.Layer != c.Layer) continue;
                bool same = (Near(a.X1, a.Y1, c.X1, c.Y1) && Near(a.X2, a.Y2, c.X2, c.Y2)) || (Near(a.X1, a.Y1, c.X2, c.Y2) && Near(a.X2, a.Y2, c.X1, c.Y1));
                if (!same) continue;
                var drop = a.W >= c.W ? c : a; var keep = drop == a ? c : a;
                keep.Locked |= drop.Locked;
                b.Tracks.Remove(drop); sel.Remove(drop); r.Duplicates++;
            }

        // 2) 쓸모없는 비아
        if (opt.RemoveVias)
        {
            var cand = new HashSet<Via>(vsel);
            foreach (var v in b.Vias.Where(v => v.Net == net))
                if (sel.Any(t => TouchVia(t, v))) cand.Add(v);
            foreach (var v in cand)
            {
                if (!b.Vias.Contains(v)) continue;
                bool onTh = npads.Any(p => !p.Smd && Geom.PadSegDist(p, v.X, v.Y, v.X, v.Y) <= 0);
                bool remove = onTh;
                if (!remove && !pourNet)   // 동박 넷(GND 등)의 비아는 평면 연결일 수 있어 남김
                {
                    var layers = new HashSet<int>();
                    foreach (var t in b.Tracks) if (t.Net == net && Geom.PtSegDist(v.X, v.Y, t.X1, t.Y1, t.X2, t.Y2) <= v.D / 2 + t.W / 2) layers.Add(t.Layer);   // 비아를 지나가는 트랙도
                    foreach (var p in npads) if (p.Smd && Geom.PadSegDist(p, v.X, v.Y, v.X, v.Y) <= v.D / 2) layers.Add(p.Side);
                    foreach (var q in b.Pours) if (q.Net == net && q.ContainsPt(v.X, v.Y)) layers.Add(q.Layer);
                    remove = layers.Count <= 1;
                }
                if (remove) b.Vias.Remove(v);
            }
        }

        // 3) 허공에 끝나는 짧은 꼬리
        if (opt.RemoveStubs)
        {
            bool again = true;
            while (again)
            {
                again = false;
                foreach (var t in sel.ToList())
                {
                    if (Len(t) > opt.MaxStub) continue;
                    if (EndConnected(b, t, t.X1, t.Y1, npads) && EndConnected(b, t, t.X2, t.Y2, npads)) continue;
                    b.Tracks.Remove(t); sel.Remove(t); r.StubsRemoved++; again = true;
                }
            }
        }

        if (!opt.Straighten && !opt.Chamfer) return;

        // 4) 체인 만들기
        var obs = new Obstacles(b, net);
        var netTracks = b.Tracks.Where(t => t.Net == net).ToList();
        var netVias = b.Vias.Where(v => v.Net == net).ToList();
        var visited = new HashSet<Track>();
        foreach (var start in sel.ToList())
        {
            if (visited.Contains(start) || !sel.Contains(start)) continue;
            var chain = BuildChain(start, sel, netTracks, netVias, npads, visited);
            if (chain == null) continue;
            var (pts, tracks) = chain.Value;
            var w = tracks[0].W; int layer = tracks[0].Layer;
            if (TouchedMidway(pts, tracks, netTracks, netVias, npads)) continue;
            var orig = pts.ToList();
            var np = opt.Straighten ? Straighten(orig, w, layer, obs, r) : orig.ToList();
            int ch = 0;
            if (opt.Chamfer) np = ChamferCorners(np, w, layer, obs, opt.MaxChamfer, ref ch);
            if (SamePath(np, orig)) continue;
            int offBefore = Segs(orig).Count(s => !IsOctilinear(s.a.x, s.a.y, s.b.x, s.b.y));
            int offAfter = Segs(np).Count(s => !IsOctilinear(s.a.x, s.a.y, s.b.x, s.b.y));
            r.AnglesFixed += Math.Max(0, offBefore - offAfter);
            r.CornersChamfered += ch;
            r.ChainsChanged++;
            bool locked = tracks.Any(t => t.Locked), auto = tracks.All(t => t.Auto);
            foreach (var t in tracks) { b.Tracks.Remove(t); sel.Remove(t); }
            foreach (var (a, c) in Segs(np))
            {
                if (Math.Abs(a.x - c.x) < 1e-6 && Math.Abs(a.y - c.y) < 1e-6) continue;
                var nt = new Track { Net = net, Layer = layer, W = w, X1 = R4(a.x), Y1 = R4(a.y), X2 = R4(c.x), Y2 = R4(c.y), Locked = locked, Auto = auto };
                b.Tracks.Add(nt); sel.Add(nt); visited.Add(nt);
            }
            netTracks = b.Tracks.Where(t => t.Net == net).ToList();
        }
    }

    static double R4(double v) => Math.Round(v, 4);
    static bool Near(double x1, double y1, double x2, double y2) => Math.Abs(x1 - x2) <= Eps && Math.Abs(y1 - y2) <= Eps;
    static bool TouchVia(Track t, Via v)
    {
        double r2 = v.D * v.D / 4;
        return (t.X1 - v.X) * (t.X1 - v.X) + (t.Y1 - v.Y) * (t.Y1 - v.Y) <= r2 || (t.X2 - v.X) * (t.X2 - v.X) + (t.Y2 - v.Y) * (t.Y2 - v.Y) <= r2;
    }

    /// <summary>트랙 끝(x,y)이 패드·비아·다른 트랙·동박에 닿는가 (동박이 겹치면 닿음)</summary>
    static bool EndConnected(Board b, Track t, double x, double y, List<PadWorld> npads)
    {
        double hw = t.W / 2;
        foreach (var p in npads) if (p.OnLayer(t.Layer) && Geom.PadSegDist(p, x, y, x, y) <= hw) return true;
        foreach (var v in b.Vias) if (v.Net == t.Net && Math.Sqrt((v.X - x) * (v.X - x) + (v.Y - y) * (v.Y - y)) <= v.D / 2 + hw) return true;
        foreach (var o in b.Tracks)
            if (o != t && o.Net == t.Net && o.Layer == t.Layer && Geom.PtSegDist(x, y, o.X1, o.Y1, o.X2, o.Y2) <= (o.W / 2 + hw)) return true;
        foreach (var q in b.Pours) if (q.Net == t.Net && q.Layer == t.Layer && q.ContainsPt(x, y)) return true;
        return false;
    }

    /// <summary>
    /// start 에서 양쪽으로, 고른 트랙만 따라 '두 갈래·비아 없음·패드 없음·같은 폭' 인 점을 지나며 이어진 한 줄.
    /// 끝점은 그대로 두고 가운데만 바꿉니다.
    /// </summary>
    static (List<(double x, double y)> pts, List<Track> tracks)? BuildChain(Track start, HashSet<Track> sel, List<Track> netTracks, List<Via> netVias, List<PadWorld> npads, HashSet<Track> visited)
    {
        var layerTracks = netTracks.Where(t => t.Layer == start.Layer).ToList();
        bool Anchor(double x, double y, Track from, out Track? next)
        {
            next = null;
            if (npads.Any(p => p.OnLayer(from.Layer) && Geom.PadSegDist(p, x, y, x, y) <= 1e-6)) return true;
            if (netVias.Any(v => (v.X - x) * (v.X - x) + (v.Y - y) * (v.Y - y) <= v.D * v.D / 4)) return true;
            var ends = new List<Track>();
            foreach (var o in layerTracks)
            {
                if (o == from) continue;
                bool e = Near(o.X1, o.Y1, x, y) || Near(o.X2, o.Y2, x, y);
                if (e) { ends.Add(o); continue; }
                // T 갈림: 이 점이 o 의 가운데에 붙음 (o 의 끝 근처면 계단의 작은 꺾임일 뿐이므로 갈림으로 보지 않음)
                double endGap = Math.Min(Math.Sqrt((o.X1 - x) * (o.X1 - x) + (o.Y1 - y) * (o.Y1 - y)), Math.Sqrt((o.X2 - x) * (o.X2 - x) + (o.Y2 - y) * (o.Y2 - y)));
                if (endGap > Math.Max(o.W, from.W) && Geom.PtSegDist(x, y, o.X1, o.Y1, o.X2, o.Y2) <= Math.Max(Eps, Math.Min(o.W, from.W) / 2)) return true;
            }
            if (ends.Count != 1) return true;
            var n = ends[0];
            if (!sel.Contains(n) || visited.Contains(n) || Math.Abs(n.W - from.W) > 1e-6) return true;
            next = n; return false;
        }
        visited.Add(start);
        var tracks = new LinkedList<Track>(); tracks.AddFirst(start);
        var pts = new LinkedList<(double x, double y)>();
        pts.AddFirst((start.X1, start.Y1)); pts.AddLast((start.X2, start.Y2));
        // 뒤쪽 (X2 방향)
        var cur = start; var (cx, cy) = (start.X2, start.Y2);
        while (!Anchor(cx, cy, cur, out var nx) && nx != null)
        {
            visited.Add(nx); tracks.AddLast(nx);
            (cx, cy) = Near(nx.X1, nx.Y1, cx, cy) ? (nx.X2, nx.Y2) : (nx.X1, nx.Y1);
            pts.AddLast((cx, cy)); cur = nx;
            if (Near(cx, cy, start.X1, start.Y1)) return null;   // 고리
        }
        cur = start; (cx, cy) = (start.X1, start.Y1);
        while (!Anchor(cx, cy, cur, out var nx) && nx != null)
        {
            visited.Add(nx); tracks.AddFirst(nx);
            (cx, cy) = Near(nx.X1, nx.Y1, cx, cy) ? (nx.X2, nx.Y2) : (nx.X1, nx.Y1);
            pts.AddFirst((cx, cy)); cur = nx;
        }
        return (pts.ToList(), tracks.ToList());
    }

    /// <summary>
    /// 체인 몸통에 같은 넷의 다른 동박(패드·비아·트랙)이 양 끝 말고 다른 곳에서 닿는가.
    /// 그런 체인은 모양을 바꾸면 그 연결이 끊어질 수 있으므로 건드리지 않음.
    /// </summary>
    static bool TouchedMidway(List<(double x, double y)> pts, List<Track> tracks, List<Track> netTracks, List<Via> netVias, List<PadWorld> npads)
    {
        var a = pts[0]; var z = pts[^1];
        var set = tracks.ToHashSet();
        double hw = tracks[0].W / 2; int layer = tracks[0].Layer;
        bool AtEnd(Func<double, double, double> dist) => dist(a.x, a.y) <= hw + 1e-6 || dist(z.x, z.y) <= hw + 1e-6;
        foreach (var t in tracks)
        {
            foreach (var p in npads)
                if (p.OnLayer(layer) && Geom.PadSegDist(p, t.X1, t.Y1, t.X2, t.Y2) <= hw && !AtEnd((x, y) => Geom.PadSegDist(p, x, y, x, y))) return true;
            foreach (var v in netVias)
                if (Geom.PtSegDist(v.X, v.Y, t.X1, t.Y1, t.X2, t.Y2) <= v.D / 2 + hw && !AtEnd((x, y) => Math.Sqrt((x - v.X) * (x - v.X) + (y - v.Y) * (y - v.Y)) - v.D / 2)) return true;
            foreach (var o in netTracks)
            {
                if (set.Contains(o) || o.Layer != layer) continue;
                if (Geom.SegSegDist(o.X1, o.Y1, o.X2, o.Y2, t.X1, t.Y1, t.X2, t.Y2) <= (o.W + t.W) / 2 && !AtEnd((x, y) => Geom.PtSegDist(x, y, o.X1, o.Y1, o.X2, o.Y2) - o.W / 2)) return true;
            }
        }
        return false;
    }

    static IEnumerable<((double x, double y) a, (double x, double y) b)> Segs(List<(double x, double y)> p)
    {
        for (int i = 0; i + 1 < p.Count; i++) yield return (p[i], p[i + 1]);
    }
    static bool SamePath(List<(double x, double y)> a, List<(double x, double y)> b) =>
        a.Count == b.Count && a.Zip(b).All(z => Math.Abs(z.First.x - z.Second.x) < 1e-6 && Math.Abs(z.First.y - z.Second.y) < 1e-6);

    /// <summary>a → c 를 0/45/90° 로 잇는 길 후보 (한 토막이면 하나, 아니면 대각선 먼저 / 직선 먼저 두 가지)</summary>
    static List<List<(double x, double y)>> Candidates((double x, double y) a, (double x, double y) c, (double x, double y)? prevDir)
    {
        var o = new List<List<(double x, double y)>>();
        if (IsOctilinear(a.x, a.y, c.x, c.y)) { o.Add(new() { c }); return o; }
        double dx = c.x - a.x, dy = c.y - a.y, adx = Math.Abs(dx), ady = Math.Abs(dy), d = Math.Min(adx, ady);
        double sx = Math.Sign(dx), sy = Math.Sign(dy);
        var diagFirst = (a.x + sx * d, a.y + sy * d);
        var straightFirst = (c.x - sx * d, c.y - sy * d);
        o.Add(new() { diagFirst, c });
        o.Add(new() { straightFirst, c });
        if (prevDir is (double px, double py))
        {
            // 앞 선분과 덜 꺾이는 것 먼저
            double Turn(List<(double x, double y)> path)
            {
                double ux = path[0].x - a.x, uy = path[0].y - a.y, l = Math.Sqrt(ux * ux + uy * uy);
                return l < 1e-9 ? 0 : -(ux * px + uy * py) / l;
            }
            o.Sort((p, q) => Turn(p).CompareTo(Turn(q)));
        }
        return o;
    }

    /// <summary>점 목록을 앞에서부터, 갈 수 있는 가장 먼 점까지 0/45/90° 한두 토막으로 바로 잇기</summary>
    static List<(double x, double y)> Straighten(List<(double x, double y)> p, double w, int layer, Obstacles obs, Result r)
    {
        int n = p.Count - 1;
        var o = new List<(double x, double y)> { p[0] };
        int i = 0;
        while (i < n)
        {
            (double x, double y)? prevDir = null;
            if (o.Count >= 2) { var a = o[^2]; var c = o[^1]; double l = Math.Sqrt((c.x - a.x) * (c.x - a.x) + (c.y - a.y) * (c.y - a.y)); if (l > 1e-9) prevDir = ((c.x - a.x) / l, (c.y - a.y) / l); }
            int best = -1; List<(double x, double y)>? bestPath = null;
            for (int j = n; j > i && best < 0; j--)
            {
                if (j == i + 1 && IsOctilinear(p[i].x, p[i].y, p[j].x, p[j].y)) { best = j; bestPath = new() { p[j] }; break; }
                var orig = p.GetRange(i, j - i + 1);
                foreach (var cand in Candidates(p[i], p[j], prevDir))
                {
                    var full = new List<(double x, double y)> { p[i] }; full.AddRange(cand);
                    if (obs.PathOk(full, orig, w, layer)) { best = j; bestPath = cand; break; }
                }
            }
            if (best < 0) { best = i + 1; bestPath = new() { p[i + 1] }; }
            o.AddRange(bestPath!);
            i = best;
        }
        // 한 줄 위의 점 빼기
        for (int k = o.Count - 2; k >= 1; k--)
        {
            var a = o[k - 1]; var m = o[k]; var c = o[k + 1];
            double cross = (m.x - a.x) * (c.y - m.y) - (m.y - a.y) * (c.x - m.x);
            double dot = (m.x - a.x) * (c.x - m.x) + (m.y - a.y) * (c.y - m.y);
            if (Math.Abs(cross) < 1e-6 && dot > 0) o.RemoveAt(k);
        }
        return o;
    }

    /// <summary>90° 꺾임을 45° 대각선으로 깎기 (간격이 될 때만)</summary>
    static List<(double x, double y)> ChamferCorners(List<(double x, double y)> p, double w, int layer, Obstacles obs, double maxLeg, ref int count)
    {
        var o = p.ToList();
        for (int k = 1; k + 1 < o.Count; k++)
        {
            var a = o[k - 1]; var v = o[k]; var c = o[k + 1];
            double ux = v.x - a.x, uy = v.y - a.y, l1 = Math.Sqrt(ux * ux + uy * uy);
            double wx = c.x - v.x, wy = c.y - v.y, l2 = Math.Sqrt(wx * wx + wy * wy);
            if (l1 < 1e-6 || l2 < 1e-6) continue;
            ux /= l1; uy /= l1; wx /= l2; wy /= l2;
            if (Math.Abs(ux * wx + uy * wy) > 1e-3) continue;   // 90° 꺾임만
            // 양쪽 선분은 반 이상 남겨 핀·비아에 똑바로 들어가게
            double leg = Math.Min(maxLeg, Math.Min(l1 * 0.5, l2 * 0.5));
            leg = Math.Floor(leg / 0.0254) * 0.0254;   // 깔끔한 숫자로
            if (leg < Math.Max(0.15, w * 0.6)) continue;
            var pa = (v.x - ux * leg, v.y - uy * leg); var pc = (v.x + wx * leg, v.y + wy * leg);
            if (!obs.PathOk(new() { pa, pc }, new() { pa, v, pc }, w, layer)) continue;
            o[k] = pa; o.Insert(k + 1, pc); k++;
            count++;
        }
        return o;
    }

    // ======================================================================
    /// <summary>다른 넷 동박·보드 외곽·컷아웃·슬롯홀 간격 검사 (격자 버킷으로 빠르게)</summary>
    internal sealed class Obstacles
    {
        readonly Board b; readonly int net; readonly double clr, edge;
        const double Cell = 2.0;
        readonly Dictionary<(int, int), List<int>> grid = new();
        readonly List<Ob> items = new();
        record struct Ob(int Layer, double X1, double Y1, double X2, double Y2, Func<double, double, double, double, double> Dist, double Need);

        public Obstacles(Board b, int net) { this.b = b; this.net = net; clr = b.Rules.Clearance; edge = b.Rules.EdgeClear; Build(); }

        void Add(Ob o)
        {
            int i = items.Count; items.Add(o);
            for (int gx = (int)Math.Floor(o.X1 / Cell); gx <= (int)Math.Floor(o.X2 / Cell); gx++)
                for (int gy = (int)Math.Floor(o.Y1 / Cell); gy <= (int)Math.Floor(o.Y2 / Cell); gy++)
                {
                    if (!grid.TryGetValue((gx, gy), out var l)) grid[(gx, gy)] = l = new();
                    l.Add(i);
                }
        }

        void Build()
        {
            foreach (var t in b.Tracks)
            {
                if (t.Net == net) continue;
                var tt = t; double r = t.W / 2;
                Add(new Ob(t.Layer, Math.Min(t.X1, t.X2) - r, Math.Min(t.Y1, t.Y2) - r, Math.Max(t.X1, t.X2) + r, Math.Max(t.Y1, t.Y2) + r,
                    (x1, y1, x2, y2) => Geom.SegSegDist(x1, y1, x2, y2, tt.X1, tt.Y1, tt.X2, tt.Y2) - tt.W / 2, clr));
            }
            foreach (var v in b.Vias)
            {
                if (v.Net == net) continue;
                var vv = v; double r = v.D / 2;
                Add(new Ob(-1, v.X - r, v.Y - r, v.X + r, v.Y + r, (x1, y1, x2, y2) => Geom.PtSegDist(vv.X, vv.Y, x1, y1, x2, y2) - vv.D / 2, clr));
            }
            foreach (var p in b.AllPads())
            {
                if (p.Net == net && net != 0) continue;
                var pp = p;
                int layer = p.Smd ? p.Side : -1;
                Add(new Ob(layer, p.X - p.W / 2, p.Y - p.H / 2, p.X + p.W / 2, p.Y + p.H / 2, (x1, y1, x2, y2) => Geom.PadSegDist(pp, x1, y1, x2, y2), clr));
            }
            foreach (var cu in b.CopperCutouts())
            {
                if (!cu.Valid) continue;
                var c = cu; var bb = cu.Bounds();
                Add(new Ob(-1, bb.X1, bb.Y1, bb.X2, bb.Y2, (x1, y1, x2, y2) => c.SegDist(x1, y1, x2, y2), edge));
            }
            foreach (var sh in b.Slots ?? new())
            {
                if (!sh.Valid) continue;
                var s = sh; var bb = sh.Bounds(); double rr = sh.Plated ? sh.OuterR : sh.W / 2;
                Add(new Ob(-1, bb.X1, bb.Y1, bb.X2, bb.Y2, (x1, y1, x2, y2) => s.SegCenterDist(x1, y1, x2, y2) - rr, sh.Plated ? clr : edge));
            }
        }

        double EdgeDist(double x1, double y1, double x2, double y2) =>
            Math.Min(Math.Min(Math.Min(x1, x2), Math.Min(y1, y2)), Math.Min(b.Width - Math.Max(x1, x2), b.Height - Math.Max(y1, y2)));

        IEnumerable<int> Near(double x1, double y1, double x2, double y2, double grow)
        {
            var seen = new HashSet<int>();
            for (int gx = (int)Math.Floor((Math.Min(x1, x2) - grow) / Cell); gx <= (int)Math.Floor((Math.Max(x1, x2) + grow) / Cell); gx++)
                for (int gy = (int)Math.Floor((Math.Min(y1, y2) - grow) / Cell); gy <= (int)Math.Floor((Math.Max(y1, y2) + grow) / Cell); gy++)
                    if (grid.TryGetValue((gx, gy), out var l)) foreach (var i in l) if (seen.Add(i)) yield return i;
        }

        /// <summary>
        /// 새 길(path)이 간격 규칙을 지키는가. 원래 길(orig)이 이미 규칙보다 가까웠던 장애물(파인피치 패드 등)은
        /// 원래보다 더 가까워지지만 않으면 됨.
        /// </summary>
        public bool PathOk(List<(double x, double y)> path, List<(double x, double y)> orig, double w, int layer)
        {
            double hw = w / 2;
            double OrigMin(Func<double, double, double, double, double> f)
            {
                double m = double.MaxValue;
                for (int k = 0; k + 1 < orig.Count; k++) m = Math.Min(m, f(orig[k].x, orig[k].y, orig[k + 1].x, orig[k + 1].y));
                return m;
            }
            for (int k = 0; k + 1 < path.Count; k++)
            {
                var (x1, y1) = path[k]; var (x2, y2) = path[k + 1];
                double e = EdgeDist(x1, y1, x2, y2) - hw;
                if (e < edge - 1e-4 && e < OrigMin(EdgeDist) - hw - 1e-4) return false;
                foreach (int i in Near(x1, y1, x2, y2, hw + Math.Max(clr, edge) + 0.05))
                {
                    var o = items[i];
                    if (o.Layer >= 0 && o.Layer != layer) continue;
                    double g = o.Dist(x1, y1, x2, y2) - hw;
                    if (g >= o.Need - 1e-4) continue;
                    if (g < OrigMin(o.Dist) - hw - 1e-4) return false;
                }
            }
            return true;
        }
    }
}
