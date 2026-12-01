// yPCBArtwork - 배선 편집: 선택한 트랙이 들어 있는 핀~핀 구간 / 넷 전체 찾기, 두께 바꾸기, 삭제, 잠금, 구간 다시 배선
namespace YPcb.Core;

public static class TrackEdit
{
    public class Span
    {
        public List<Track> Tracks = new();
        public List<Via> Vias = new();
        /// <summary>구간 양 끝 패드 (핀) — 끝이 갈림길이면 패드 없음</summary>
        public List<PadWorld> EndPads = new();
        public double Length => Tracks.Sum(t => Math.Sqrt((t.X2 - t.X1) * (t.X2 - t.X1) + (t.Y2 - t.Y1) * (t.Y2 - t.Y1)));
    }

    const double Eps = 0.02;

    static bool OnLayer(PadWorld p, int layer) => p.OnLayer(layer);
    static bool PtOnPad(PadWorld p, double x, double y) => Geom.PadSegDist(p, x, y, x, y) <= 1e-6;

    /// <summary>
    /// 트랙 t 에서 같은 넷의 트랙·비아를 따라가며, 핀(패드) 위 끝점이나 갈림길(세 갈래 이상)에서 멈춘 구간.
    /// 비아는 지나감 (TOP ↔ BOTTOM). 핀 to 핀 구간이면 EndPads 가 두 개.
    /// </summary>
    public static Span PinToPin(Board b, Track t)
    {
        int net = t.Net;
        var tracks = b.Tracks.Where(x => x.Net == net).ToList();
        var vias = b.Vias.Where(v => v.Net == net).ToList();
        var pads = b.AllPads().Where(p => p.Net == net).ToList();
        var span = new Span();
        var seen = new HashSet<Track> { t };
        var seenV = new HashSet<Via>();
        var q = new Queue<(Track tr, int end)>();   // end 0: (X1,Y1), 1: (X2,Y2)
        span.Tracks.Add(t);
        q.Enqueue((t, 0)); q.Enqueue((t, 1));
        while (q.Count > 0)
        {
            var (tr, end) = q.Dequeue();
            double x = end == 0 ? tr.X1 : tr.X2, y = end == 0 ? tr.Y1 : tr.Y2;
            // 핀 위면 멈춤
            var pad = pads.FirstOrDefault(p => OnLayer(p, tr.Layer) && PtOnPad(p, x, y));
            if (pad != null) { if (!span.EndPads.Any(p => p.CompIndex == pad.CompIndex && p.Idx == pad.Idx)) span.EndPads.Add(pad); continue; }
            // 이 점에 닿는 것들: 같은 레이어 트랙 끝점, 비아(→ 양쪽 레이어 트랙 끝점), 다른 트랙의 가운데(T 갈림)
            var via = vias.FirstOrDefault(v => Math.Abs(v.X - x) <= v.D / 2 && Math.Abs(v.Y - y) <= v.D / 2 && (v.X - x) * (v.X - x) + (v.Y - y) * (v.Y - y) <= v.D * v.D / 4);
            var nbr = new List<(Track tr, int end)>();
            bool tee = false;
            foreach (var o in tracks)
            {
                if (o == tr) continue;
                bool sameLayer = o.Layer == tr.Layer;
                for (int e = 0; e < 2; e++)
                {
                    double ox = e == 0 ? o.X1 : o.X2, oy = e == 0 ? o.Y1 : o.Y2;
                    bool touch = sameLayer && Math.Abs(ox - x) <= Eps && Math.Abs(oy - y) <= Eps;
                    if (!touch && via != null) touch = (ox - via.X) * (ox - via.X) + (oy - via.Y) * (oy - via.Y) <= via.D * via.D / 4;
                    if (touch) nbr.Add((o, e));
                }
                if (sameLayer && !nbr.Any(n => n.tr == o) && Geom.PtSegDist(x, y, o.X1, o.Y1, o.X2, o.Y2) <= Math.Max(Eps, Math.Min(o.W, tr.W) / 2)) tee = true;
            }
            if (via != null && seenV.Add(via)) span.Vias.Add(via);
            if (tee || nbr.Count >= 2) continue;   // 갈림길: 멈춤
            foreach (var (o, e) in nbr)
                if (seen.Add(o)) { span.Tracks.Add(o); q.Enqueue((o, 1 - e)); }
        }
        return span;
    }

    /// <summary>넷 전체 배선</summary>
    public static Span WholeNet(Board b, int net)
    {
        var s = new Span { Tracks = b.Tracks.Where(t => t.Net == net).ToList(), Vias = b.Vias.Where(v => v.Net == net).ToList() };
        return s;
    }

    public static void SetWidth(IEnumerable<Track> ts, double w) { foreach (var t in ts) t.W = w; }

    /// <summary>구간 삭제: 트랙과 (구간 안쪽에서만 쓰이던) 비아를 지움</summary>
    public static (int tracks, int vias) Delete(Board b, Span s)
    {
        var set = s.Tracks.ToHashSet();
        b.Tracks.RemoveAll(set.Contains);
        int nv = 0;
        foreach (var v in s.Vias)
        {
            bool used = b.Tracks.Any(t => t.Net == v.Net && (Near(t.X1, t.Y1, v) || Near(t.X2, t.Y2, v)));
            if (!used && b.Vias.Remove(v)) nv++;
        }
        return (set.Count, nv);
        static bool Near(double x, double y, Via v) => (x - v.X) * (x - v.X) + (y - v.Y) * (y - v.Y) <= v.D * v.D / 4;
    }

    /// <summary>핀 to 핀 구간을 지우고 그 두 핀 사이만 다시 자동배선. 실패하면 원래대로 되돌림</summary>
    public static (bool ok, string msg) Reroute(Board b, Span s)
    {
        if (s.EndPads.Count != 2) return (false, "양 끝이 모두 핀인 구간에서만 다시 배선할 수 있습니다 (갈림길에서 끝남)");
        var keepT = s.Tracks.ToList(); var keepV = s.Vias.ToList();
        var bt = b.Tracks.ToList(); var bv = b.Vias.ToList();
        Delete(b, s);
        var a = s.EndPads[0]; var c = s.EndPads[1];
        var r = ManualRoute.AutoConnect(b, a.CompIndex, a.Idx, c.CompIndex, c.Idx);
        if (!r.ok) { b.Tracks = bt; b.Vias = bv; return (false, r.msg); }
        return (true, $"다시 배선함: 트랙 {keepT.Count}개 → {r.tracks}개, 비아 {keepV.Count}개 → {r.vias}개");
    }
}
