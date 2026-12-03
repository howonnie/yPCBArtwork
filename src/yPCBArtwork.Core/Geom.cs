// yPCBArtwork - 기하 유틸 + 연결성(ratsnest)
namespace YPcb.Core;

public static class Geom
{
    public static double PtSegDist(double px, double py, double x1, double y1, double x2, double y2)
    {
        double dx = x2 - x1, dy = y2 - y1, L = dx * dx + dy * dy;
        double t = L > 0 ? ((px - x1) * dx + (py - y1) * dy) / L : 0;
        t = Math.Clamp(t, 0, 1);
        return Math.Sqrt(Sq(px - (x1 + t * dx)) + Sq(py - (y1 + t * dy)));
    }
    static double Sq(double v) => v * v;

    static bool SegIntersect(double ax, double ay, double bx, double by, double cx, double cy, double dx, double dy)
    {
        static double O(double px, double py, double qx, double qy, double rx, double ry) => (qx - px) * (ry - py) - (qy - py) * (rx - px);
        double d1 = O(cx, cy, dx, dy, ax, ay), d2 = O(cx, cy, dx, dy, bx, by);
        double d3 = O(ax, ay, bx, by, cx, cy), d4 = O(ax, ay, bx, by, dx, dy);
        return ((d1 > 0 && d2 < 0) || (d1 < 0 && d2 > 0)) && ((d3 > 0 && d4 < 0) || (d3 < 0 && d4 > 0));
    }

    public static double SegSegDist(double ax, double ay, double bx, double by, double cx, double cy, double dx, double dy)
    {
        if (SegIntersect(ax, ay, bx, by, cx, cy, dx, dy)) return 0;
        return Math.Min(Math.Min(PtSegDist(ax, ay, cx, cy, dx, dy), PtSegDist(bx, by, cx, cy, dx, dy)),
            Math.Min(PtSegDist(cx, cy, ax, ay, bx, by), PtSegDist(dx, dy, ax, ay, bx, by)));
    }

    /// <summary>두 패드 동박 사이 간격 (끝~끝, 겹치면 0)</summary>
    public static double PadPadGap(PadWorld a, PadWorld b)
    {
        if (b.Shape == PadShape.Circle) return Math.Max(0, PadSegDist(a, b.X, b.Y, b.X, b.Y) - b.W / 2);
        if (a.Shape == PadShape.Circle) return Math.Max(0, PadSegDist(b, a.X, a.Y, a.X, a.Y) - a.W / 2);
        double hx = b.W / 2, hy = b.H / 2, l = b.X - hx, r = b.X + hx, t = b.Y - hy, bt = b.Y + hy;
        double d = PadSegDist(a, l, t, r, t);
        d = Math.Min(d, PadSegDist(a, r, t, r, bt)); d = Math.Min(d, PadSegDist(a, r, bt, l, bt)); d = Math.Min(d, PadSegDist(a, l, bt, l, t));
        if (PadSegDist(a, b.X, b.Y, b.X, b.Y) <= 0) d = 0;
        return Math.Max(0, d);
    }

    /// <summary>패드 외곽과 선분 중심선 사이 거리 (패드 내부면 0 이하)</summary>
    public static double PadSegDist(PadWorld p, double x1, double y1, double x2, double y2)
    {
        if (p.Shape == PadShape.Circle) return PtSegDist(p.X, p.Y, x1, y1, x2, y2) - p.W / 2;
        double hx = p.W / 2, hy = p.H / 2;
        double l = p.X - hx, r = p.X + hx, t = p.Y - hy, b = p.Y + hy;
        bool Inside(double x, double y) => x >= l && x <= r && y >= t && y <= b;
        if (Inside(x1, y1) || Inside(x2, y2)) return 0;
        double d = SegSegDist(x1, y1, x2, y2, l, t, r, t);
        d = Math.Min(d, SegSegDist(x1, y1, x2, y2, r, t, r, b));
        d = Math.Min(d, SegSegDist(x1, y1, x2, y2, r, b, l, b));
        d = Math.Min(d, SegSegDist(x1, y1, x2, y2, l, b, l, t));
        return d;
    }
}

public enum ItemKind { Pad, Trk, Via, Pour }

/// <summary>동박 요소 (패드/트랙/비아)</summary>
public class CopperItem
{
    public int Net;
    public ItemKind Kind;
    public PadWorld? P;
    public Track? T;
    public Via? V;
    public Pour? Q;
    public int Tag;   // 사용자 데이터 (라우터: 패드 인덱스)
}

public class Rat { public int Net; public double X1, Y1, X2, Y2; }

public class ConnResult
{
    public List<Rat> Rats = new();
    public Dictionary<int, bool> NetDone = new();
    public int Total, Done;
}

public static class Connectivity
{
    const double Eps = 0.01;

    static double[] Box(CopperItem it)
    {
        switch (it.Kind)
        {
            case ItemKind.Trk:
                { var g = it.T!; double r = g.W / 2; return new[] { Math.Min(g.X1, g.X2) - r, Math.Min(g.Y1, g.Y2) - r, Math.Max(g.X1, g.X2) + r, Math.Max(g.Y1, g.Y2) + r }; }
            case ItemKind.Via:
                { var g = it.V!; double r = g.D / 2; return new[] { g.X - r, g.Y - r, g.X + r, g.Y + r }; }
            case ItemKind.Pour:
                { var r = it.Q!.Bounds(); return new[] { r.X1, r.Y1, r.X2, r.Y2 }; }
            default:
                { var g = it.P!; return new[] { g.X - g.W / 2, g.Y - g.H / 2, g.X + g.W / 2, g.Y + g.H / 2 }; }
        }
    }

    // pour 와 다른 동박의 접촉: 동박 위 표본점이 pour 셀 안에 있으면 연결
    static bool PourTouches(Pour q, CopperItem o)
    {
        switch (o.Kind)
        {
            case ItemKind.Pour: return false;
            case ItemKind.Via:
                { var v = o.V!; double r = v.D / 4; return q.ContainsPt(v.X, v.Y) || q.ContainsPt(v.X + r, v.Y) || q.ContainsPt(v.X - r, v.Y) || q.ContainsPt(v.X, v.Y + r) || q.ContainsPt(v.X, v.Y - r); }
            case ItemKind.Trk:
                {
                    var t = o.T!;
                    if (t.Layer != q.Layer) return false;
                    int n = Math.Max(1, (int)Math.Ceiling(Math.Sqrt(Math.Pow(t.X2 - t.X1, 2) + Math.Pow(t.Y2 - t.Y1, 2)) / (q.G / 2)));
                    for (int k = 0; k <= n; k++) if (q.ContainsPt(t.X1 + (t.X2 - t.X1) * k / n, t.Y1 + (t.Y2 - t.Y1) * k / n)) return true;
                    return false;
                }
            default:
                {
                    var p = o.P!;
                    if (!p.OnLayer(q.Layer)) return false;
                    foreach (var s in q.Spokes ?? new())   // 써멀 스포크가 패드에서 나옴
                        if (Geom.PadSegDist(p, s[0], s[1], s[0], s[1]) <= s[4] / 2) return true;
                    for (int a = -1; a <= 1; a++)
                        for (int c = -1; c <= 1; c++)
                        {
                            double x = p.X + a * p.W * 0.35, y = p.Y + c * p.H * 0.35;
                            if (Geom.PadSegDist(p, x, y, x, y) <= 0 && q.ContainsPt(x, y)) return true;
                        }
                    return false;
                }
        }
    }

    public static bool Touches(CopperItem a, CopperItem b)
    {
        if (a.Kind == ItemKind.Pour) return PourTouches(a.Q!, b);
        if (b.Kind == ItemKind.Pour) return PourTouches(b.Q!, a);
        if (a.Kind == ItemKind.Trk && b.Kind == ItemKind.Trk)
        {
            var A = a.T!; var B = b.T!;
            if (A.Layer != B.Layer) return false;
            return Geom.SegSegDist(A.X1, A.Y1, A.X2, A.Y2, B.X1, B.Y1, B.X2, B.Y2) <= (A.W + B.W) / 2 - Eps;
        }
        if (a.Kind != ItemKind.Trk && b.Kind == ItemKind.Trk) return Touches(b, a);
        if (a.Kind == ItemKind.Trk)
        {
            var A = a.T!;
            if (b.Kind == ItemKind.Pad && !b.P!.OnLayer(A.Layer)) return false;
            double d = b.Kind == ItemKind.Via
                ? Geom.PtSegDist(b.V!.X, b.V.Y, A.X1, A.Y1, A.X2, A.Y2) - b.V.D / 2
                : Geom.PadSegDist(b.P!, A.X1, A.Y1, A.X2, A.Y2);
            return d <= A.W / 2 - Eps;
        }
        if (a.Kind == ItemKind.Pad && b.Kind == ItemKind.Pad)
        {
            if (a.P!.Comp == b.P!.Comp) return false;
            return Geom.PadSegDist(a.P, b.P.X, b.P.Y, b.P.X, b.P.Y) <= 0;
        }
        if (a.Kind == ItemKind.Via && b.Kind == ItemKind.Via)
            return Math.Sqrt(Math.Pow(a.V!.X - b.V!.X, 2) + Math.Pow(a.V.Y - b.V.Y, 2)) < (a.V.D + b.V.D) / 2;
        var P = a.Kind == ItemKind.Pad ? a.P! : b.P!;
        var V = a.Kind == ItemKind.Via ? a.V! : b.V!;
        return Geom.PadSegDist(P, V.X, V.Y, V.X, V.Y) <= V.D / 2 - Eps;
    }

    /// <summary>같은 넷 요소들을 접촉 기준으로 묶음 → 요소별 그룹 대표 인덱스</summary>
    public static int[] GroupItems(IList<CopperItem> items)
    {
        int n = items.Count;
        var parent = new int[n];
        for (int i = 0; i < n; i++) parent[i] = i;
        int Find(int a) { while (parent[a] != a) { parent[a] = parent[parent[a]]; a = parent[a]; } return a; }
        var bb = items.Select(Box).ToArray();
        var byNet = new Dictionary<int, List<int>>();
        for (int i = 0; i < n; i++)
        {
            if (!byNet.TryGetValue(items[i].Net, out var l)) byNet[items[i].Net] = l = new List<int>();
            l.Add(i);
        }
        foreach (var list in byNet.Values)
            for (int i = 0; i < list.Count; i++)
                for (int j = i + 1; j < list.Count; j++)
                {
                    var p = bb[list[i]]; var q = bb[list[j]];
                    if (p[0] > q[2] || q[0] > p[2] || p[1] > q[3] || q[1] > p[3]) continue;
                    int ra = Find(list[i]), rb = Find(list[j]);
                    if (ra == rb) continue;
                    if (Touches(items[list[i]], items[list[j]])) parent[ra] = rb;
                }
        var roots = new int[n];
        for (int i = 0; i < n; i++) roots[i] = Find(i);
        return roots;
    }

    /// <summary>연결 상태 계산 → 각 넷의 미연결 ratsnest (그룹 간 Prim MST)</summary>
    public static ConnResult Compute(Board board)
    {
        var items = new List<CopperItem>();
        foreach (var p in board.AllPads()) if (p.Net != 0) items.Add(new CopperItem { Net = p.Net, Kind = ItemKind.Pad, P = p });
        foreach (var t in board.Tracks) items.Add(new CopperItem { Net = t.Net, Kind = ItemKind.Trk, T = t });
        foreach (var v in board.Vias) items.Add(new CopperItem { Net = v.Net, Kind = ItemKind.Via, V = v });
        foreach (var q in board.Pours) items.Add(new CopperItem { Net = q.Net, Kind = ItemKind.Pour, Q = q });
        var roots = GroupItems(items);
        var result = new ConnResult();
        var padsByNet = new Dictionary<int, List<int>>();
        for (int i = 0; i < items.Count; i++)
            if (items[i].Kind == ItemKind.Pad)
            {
                if (!padsByNet.TryGetValue(items[i].Net, out var l)) padsByNet[items[i].Net] = l = new List<int>();
                l.Add(i);
            }
        foreach (var net in board.Nets)
        {
            if (!padsByNet.TryGetValue(net.Id, out var idx) || idx.Count < 2) { result.NetDone[net.Id] = true; continue; }
            var groups = idx.GroupBy(i => roots[i]).Select(g => g.Select(i => items[i].P!).ToList()).ToList();
            result.Total += idx.Count - 1;
            result.Done += idx.Count - groups.Count;
            result.NetDone[net.Id] = groups.Count == 1;
            var inTree = new List<int> { 0 };
            var rest = Enumerable.Range(1, groups.Count - 1).ToList();
            while (rest.Count > 0)
            {
                double bd = double.MaxValue; PadWorld? ba = null, bbp = null; int bk = 0;
                foreach (int ti in inTree)
                    for (int k = 0; k < rest.Count; k++)
                        foreach (var pa in groups[ti])
                            foreach (var pb in groups[rest[k]])
                            {
                                double d = Math.Sqrt(Math.Pow(pa.X - pb.X, 2) + Math.Pow(pa.Y - pb.Y, 2));
                                if (d < bd) { bd = d; ba = pa; bbp = pb; bk = k; }
                            }
                result.Rats.Add(new Rat { Net = net.Id, X1 = ba!.X, Y1 = ba.Y, X2 = bbp!.X, Y2 = bbp.Y });
                inTree.Add(rest[bk]); rest.RemoveAt(bk);
            }
        }
        return result;
    }
}
