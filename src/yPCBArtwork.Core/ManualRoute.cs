// yPCBArtwork - 수동배선 보조
//  1) 두 핀 사이 연결 하나만 자동배선 (수동배선 중 A 키)
//  2) 배선(트랙) 끌어서 고치기: 끝점 이동 / 선분 이동 (이어진 선분은 따라감)
namespace YPcb.Core;

public static class ManualRoute
{
    /// <summary>
    /// 패드 A 와 패드 B(같은 넷) 사이만 자동배선. 다른 배선·부품은 건드리지 않고 장애물로 둠.
    /// 만든 트랙·비아는 수동(Locked) 배선으로 보드에 더함. 결과 문구를 돌려줌 (성공이면 ok = true).
    /// </summary>
    public static (bool ok, string msg, int tracks, int vias) AutoConnect(Board b, int ca, int pa, int cb, int pb)
    {
        int net = b.Components[ca].PadNet[pa];
        if (net == 0 || b.Components[cb].PadNet[pb] != net) return (false, "두 핀의 넷이 다릅니다", 0, 0);
        if (ca == cb && pa == pb) return (false, "같은 핀입니다", 0, 0);
        if (Connected(b, net, ca, pa, cb, pb)) return (false, "두 핀은 이미 배선으로 이어져 있습니다", 0, 0);

        // 사본에서: 이 넷에는 두 핀만 남기고, 나머지 핀과 이 넷의 기존 배선은 임시 넷(장애물)로 옮김
        var w = b.DeepClone();
        int tmp = w.Nets.Count == 0 ? 1 : w.Nets.Max(n => n.Id) + 1;
        var tnet = new Net { Id = tmp, Name = "__tmp" };
        var N = w.NetById(net)!;
        foreach (var p in N.Pads.ToList())
        {
            if ((p.Comp == ca && p.Pad == pa) || (p.Comp == cb && p.Pad == pb)) continue;
            N.Pads.Remove(p); tnet.Pads.Add(p); w.Components[p.Comp].PadNet[p.Pad] = tmp;
        }
        w.Nets.Add(tnet);
        foreach (var t in w.Tracks) if (t.Net == net) t.Net = tmp;
        foreach (var v in w.Vias) if (v.Net == net) v.Net = tmp;
        foreach (var q in w.Pours) if (q.Net == net) q.Net = tmp;
        int t0 = w.Tracks.Count, v0 = w.Vias.Count;

        var r = new Router(w, null, iterations: 1, maxRipOverride: 0, keepTracks: true, onlyNets: new HashSet<int> { net }, pourPhase: false);
        int guard = 0;
        while (!r.Done && guard++ < 1000) r.Step();
        var newT = w.Tracks.Where(t => t.Net == net).ToList();
        var newV = w.Vias.Where(v => v.Net == net).ToList();
        if (newT.Count == 0 || !Connected(w, net, ca, pa, cb, pb)) return (false, "길을 찾지 못했습니다 (막혀 있음) — 손으로 배선하세요", 0, 0);
        foreach (var t in newT) b.Tracks.Add(new Track { Net = net, Layer = t.Layer, X1 = t.X1, Y1 = t.Y1, X2 = t.X2, Y2 = t.Y2, W = t.W, Locked = true });
        foreach (var v in newV) b.Vias.Add(new Via { Net = net, X = v.X, Y = v.Y, D = v.D, Drill = v.Drill, Locked = true });
        return (true, "연결함", newT.Count, newV.Count);
    }

    /// <summary>두 패드가 배선(트랙·비아)으로 이미 이어져 있는지</summary>
    public static bool Connected(Board b, int net, int ca, int pa, int cb, int pb)
    {
        // 같은 넷의 '섬'(트랙·비아로 이어진 패드들)을 직접 계산
        return Island(b, net, b.PadWorld(ca, pa)).Contains((cb, pb));
    }

    // 패드 A 에서 같은 넷의 트랙·비아·패드를 따라 닿는 패드들
    static HashSet<(int, int)> Island(Board b, int net, PadWorld start)
    {
        var pads = b.AllPads().Where(p => p.Net == net).ToList();
        var tracks = b.Tracks.Where(t => t.Net == net).ToList();
        var vias = b.Vias.Where(v => v.Net == net).ToList();
        const double eps = 0.02;
        bool TT(Track a, Track c) => a.Layer == c.Layer && Geom.SegSegDist(a.X1, a.Y1, a.X2, a.Y2, c.X1, c.Y1, c.X2, c.Y2) <= Math.Max(eps, Math.Min(a.W, c.W) / 2);
        bool VT(Via v, Track t) => Geom.PtSegDist(v.X, v.Y, t.X1, t.Y1, t.X2, t.Y2) <= v.D / 2 + eps;
        var seenP = new HashSet<PadWorld> { start }; var seenT = new HashSet<Track>(); var seenV = new HashSet<Via>();
        var qP = new Queue<PadWorld>(); qP.Enqueue(start);
        var qT = new Queue<Track>(); var qV = new Queue<Via>();
        while (qP.Count + qT.Count + qV.Count > 0)
        {
            if (qP.Count > 0)
            {
                var p = qP.Dequeue();
                foreach (var t in tracks) if (!seenT.Contains(t) && p.OnLayer(t.Layer) && Geom.PadSegDist(p, t.X1, t.Y1, t.X2, t.Y2) <= eps) { seenT.Add(t); qT.Enqueue(t); }
                foreach (var v in vias) if (!seenV.Contains(v) && !p.Smd && Math.Abs(v.X - p.X) < 1e-6 && Math.Abs(v.Y - p.Y) < 1e-6) { seenV.Add(v); qV.Enqueue(v); }
            }
            else if (qT.Count > 0)
            {
                var t = qT.Dequeue();
                foreach (var c in tracks) if (!seenT.Contains(c) && TT(t, c)) { seenT.Add(c); qT.Enqueue(c); }
                foreach (var v in vias) if (!seenV.Contains(v) && VT(v, t)) { seenV.Add(v); qV.Enqueue(v); }
                foreach (var p in pads) if (!seenP.Contains(p) && p.OnLayer(t.Layer) && Geom.PadSegDist(p, t.X1, t.Y1, t.X2, t.Y2) <= eps) { seenP.Add(p); qP.Enqueue(p); }
            }
            else
            {
                var v = qV.Dequeue();
                foreach (var t in tracks) if (!seenT.Contains(t) && VT(v, t)) { seenT.Add(t); qT.Enqueue(t); }
            }
        }
        return seenP.Select(p => (p.CompIndex, p.Idx)).ToHashSet();
    }

    // ---------- 트랙 끌어서 고치기 ----------
    /// <summary>끌기 시작 때 기억해 두는 것: 움직일 끝점들 (트랙, 몇 번째 끝점, 원래 좌표)</summary>
    public class Drag
    {
        public Track Track = null!;
        public bool WholeSegment;                     // true = 선분 통째로, false = 한 끝점
        public int End;                               // 끝점 끌기일 때 0 = (X1,Y1), 1 = (X2,Y2)
        public List<(Track t, int end, double x, double y)> Moves = new();
        public List<(Via v, double x, double y)> ViaMoves = new();
        public List<Track> Added = new();             // 패드에 붙은 끝을 옮길 때 이어 준 짧은 선분
        public double Sx, Sy;                         // 끌기 시작 위치
    }

    const double Eps = 1e-4;
    static bool Same(double ax, double ay, double bx, double by) => Math.Abs(ax - bx) < Eps && Math.Abs(ay - by) < Eps;

    /// <summary>끌기 시작: 끝점 근처(tolEnd 이내)면 그 끝점, 아니면 선분 전체. 같은 점에 이어진 같은 넷·층 트랙 끝과 비아도 함께 움직임</summary>
    public static Drag BeginDrag(Board b, Track t, double x, double y, double tolEnd)
    {
        var d = new Drag { Track = t, Sx = x, Sy = y };
        double d1 = Math.Sqrt((x - t.X1) * (x - t.X1) + (y - t.Y1) * (y - t.Y1)), d2 = Math.Sqrt((x - t.X2) * (x - t.X2) + (y - t.Y2) * (y - t.Y2));
        var ends = new List<int>();
        if (Math.Min(d1, d2) <= tolEnd) { d.End = d1 <= d2 ? 0 : 1; ends.Add(d.End); }
        else { d.WholeSegment = true; ends.Add(0); ends.Add(1); }
        foreach (int e in ends)
        {
            double ex = e == 0 ? t.X1 : t.X2, ey = e == 0 ? t.Y1 : t.Y2;
            // 패드 중심에 붙은 끝은 패드에서 떨어지지 않게: 그 끝은 그대로 두고 짧은 선분을 새로 이어 줌
            if (d.WholeSegment && b.AllPads().Any(p => p.Net == t.Net && Same(p.X, p.Y, ex, ey)))
            {
                var link = new Track { Net = t.Net, Layer = t.Layer, X1 = ex, Y1 = ey, X2 = ex, Y2 = ey, W = t.W, Locked = true };
                b.Tracks.Add(link); d.Added.Add(link);
                d.Moves.Add((link, 1, ex, ey));
                d.Moves.Add((t, e, ex, ey));
                continue;
            }
            foreach (var o in b.Tracks)
            {
                if (o.Net != t.Net) continue;
                if (o.Layer == t.Layer || b.Vias.Any(v => v.Net == t.Net && Same(v.X, v.Y, ex, ey)))
                {
                    if (Same(o.X1, o.Y1, ex, ey) && !d.Moves.Any(m => m.t == o && m.end == 0)) d.Moves.Add((o, 0, ex, ey));
                    if (Same(o.X2, o.Y2, ex, ey) && !d.Moves.Any(m => m.t == o && m.end == 1)) d.Moves.Add((o, 1, ex, ey));
                }
            }
            foreach (var v in b.Vias) if (v.Net == t.Net && Same(v.X, v.Y, ex, ey)) d.ViaMoves.Add((v, ex, ey));
        }
        return d;
    }

    /// <summary>끌기 중: 시작 위치에서 (dx,dy) 만큼 (격자에 맞춘 값). 원래 좌표 기준으로 다시 놓음</summary>
    public static void DragTo(Drag d, double dx, double dy)
    {
        foreach (var (t, e, x, y) in d.Moves)
        {
            if (e == 0) { t.X1 = x + dx; t.Y1 = y + dy; } else { t.X2 = x + dx; t.Y2 = y + dy; }
            t.Locked = true; t.Auto = false;
        }
        foreach (var (v, x, y) in d.ViaMoves) { v.X = x + dx; v.Y = y + dy; v.Locked = true; v.Auto = false; }
    }

    /// <summary>끌기 끝: 길이가 0 이 된 선분은 지움</summary>
    public static void EndDrag(Board b, Drag d)
    {
        b.Tracks.RemoveAll(t => Same(t.X1, t.Y1, t.X2, t.Y2) && (d.Added.Contains(t) || d.Moves.Any(m => m.t == t)));
    }
}
