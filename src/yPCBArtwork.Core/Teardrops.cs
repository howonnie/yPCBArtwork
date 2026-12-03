// yPCBArtwork - 티어드롭 (teardrop)
//  트랙이 패드·비아로 들어가는 끝을 물방울 모양으로 넓혀 드릴 어긋남·열·진동에 강하게 함.
//  - 모양은 보조 트랙 여러 개를 부채꼴로 겹쳐 만듦 (Track.Tear = true). 그래서 DRC·동박 채우기·Gerber·연결 계산이
//    보통 트랙처럼 그대로 다룸
//  - 각 보조 트랙: 패드(비아) 안의 점 → 트랙 위의 점 (패드 가장자리에서 패드 폭 × TearLength, 최대 2mm)
//  - 다른 넷 동박·외곽·컷아웃·금지 영역·슬롯홀과 클리어런스를 지키는 것만 넣음. 안 되면 좁게 한 번 더 시도
//  - 트랙 폭이 패드 폭의 0.75 배 이상이면 넣지 않음 (넓힐 것이 없음). 파인피치 패드는 저절로 빠짐
//  - 넣을 때마다 예전 티어드롭은 지우고 새로 만듦. 자동배선·다듬기 전에 지움
namespace YPcb.Core;

public static class Teardrops
{
    public class Result
    {
        public int Pads, Vias, Tracks, Skipped, Removed;
        public string Summary() => $"티어드롭: 패드 {Pads}곳 · 비아 {Vias}곳 (보조 트랙 {Tracks}개)" + (Skipped > 0 ? $", 간격이 모자라 못 넣은 곳 {Skipped}" : "") + (Removed > 0 ? $", 예전 티어드롭 {Removed}개 지움" : "");
    }

    public static int Remove(Board b) => b.Tracks.RemoveAll(t => t.Tear);
    public static int Count(Board b) => b.Tracks.Count(t => t.Tear);

    /// <summary>패드·비아 모양 (부호 있는 거리: 안쪽 음수)</summary>
    readonly record struct Target(double X, double Y, double W, double H, PadShape Shape, bool IsVia)
    {
        public double SD(double x, double y)
        {
            double dx = x - X, dy = y - Y;
            switch (Shape)
            {
                case PadShape.Circle: return Math.Sqrt(dx * dx + dy * dy) - W / 2;
                case PadShape.Oval:
                {
                    double r = Math.Min(W, H) / 2, hx = W / 2 - r, hy = H / 2 - r;   // 둥근 끝 막대 (stadium)
                    double px = Math.Max(Math.Abs(dx) - hx, 0), py = Math.Max(Math.Abs(dy) - hy, 0);
                    return Math.Sqrt(px * px + py * py) - r;
                }
                default:
                {
                    double qx = Math.Abs(dx) - W / 2, qy = Math.Abs(dy) - H / 2;
                    double ox = Math.Max(qx, 0), oy = Math.Max(qy, 0);
                    return Math.Sqrt(ox * ox + oy * oy) + Math.Min(Math.Max(qx, qy), 0);
                }
            }
        }
        /// <summary>방향 (vx, vy) 으로 잰 패드 반폭 (중심에서 가장자리까지)</summary>
        public double Half(double vx, double vy)
        {
            double lo = 0, hi = Math.Max(W, H);
            for (int k = 0; k < 30; k++) { double m = (lo + hi) / 2; if (SD(X + vx * m, Y + vy * m) <= 0) lo = m; else hi = m; }
            return lo;
        }
    }

    /// <summary>모든 트랙 끝 (또는 only 에 든 넷만) 에 티어드롭을 새로 넣음</summary>
    public static Result Add(Board b, ICollection<int>? onlyNets = null)
    {
        var res = new Result();
        res.Removed = b.Tracks.RemoveAll(t => t.Tear && (onlyNets == null || onlyNets.Contains(t.Net)));
        var R = b.Rules;
        var pads = b.AllPads();
        var baseTracks = b.Tracks.Where(t => !t.Tear && t.Net != 0 && (onlyNets == null || onlyNets.Contains(t.Net))).ToList();
        var obsCache = new Dictionary<int, TrackTidy.Obstacles>();
        var added = new List<Track>();
        var done = new HashSet<(double, double, int, int)>();   // 같은 패드·같은 트랙 방향 두 번 안 넣기

        foreach (var t in baseTracks)
        {
            double len = Math.Sqrt((t.X2 - t.X1) * (t.X2 - t.X1) + (t.Y2 - t.Y1) * (t.Y2 - t.Y1));
            if (len < 0.05) continue;
            foreach (bool first in new[] { true, false })
            {
                double ex = first ? t.X1 : t.X2, ey = first ? t.Y1 : t.Y2, fx = first ? t.X2 : t.X1, fy = first ? t.Y2 : t.Y1;
                Target? tg = null;
                foreach (var p in pads)
                {
                    if (p.Net != t.Net || !p.OnLayer(t.Layer) || Gerber.IsNpth(p)) continue;
                    if (Math.Abs(p.X - ex) > p.W || Math.Abs(p.Y - ey) > p.H) continue;
                    var c = new Target(p.X, p.Y, p.W, p.H, p.Shape, false);
                    if (c.SD(ex, ey) <= 1e-6) { tg = c; break; }
                }
                if (tg == null)
                    foreach (var v in b.Vias)
                        if (v.Net == t.Net && (v.X - ex) * (v.X - ex) + (v.Y - ey) * (v.Y - ey) <= v.D * v.D / 4 + 1e-6) { tg = new Target(v.X, v.Y, v.D, v.D, PadShape.Circle, true); break; }
                if (tg is not Target T) continue;

                double ux = (fx - ex) / len, uy = (fy - ey) / len, vx = -uy, vy = ux;
                var key = (Math.Round(T.X, 3), Math.Round(T.Y, 3), t.Layer, (int)Math.Round(Math.Atan2(uy, ux) * 180 / Math.PI));
                if (!done.Add(key)) continue;
                // 트랙이 패드를 빠져나가는 거리 (끝점 E 에서)
                double sExit = 0;
                while (sExit < len && T.SD(ex + ux * sExit, ey + uy * sExit) <= 0) sExit += 0.01;
                if (sExit >= len - 0.05) continue;   // 트랙이 거의 패드 안
                double hp = Math.Min(T.Half(vx, vy), T.Half(-vx, -vy));   // 트랙에 수직인 패드 반폭
                double w = t.W;
                if (2 * hp < w / 0.75) continue;   // 이미 패드만큼 굵음

                bool ok = false;
                foreach (double scale in new[] { 1.0, 0.6 })
                {
                    double lt = Math.Min(2.0, Math.Max(w, 2 * hp * R.TearLength * scale));
                    lt = Math.Min(lt, len - sExit - 0.02);
                    if (lt < w * 0.6) break;
                    double s = sExit + lt;
                    double px = ex + ux * s, py = ey + uy * s;   // 트랙 위 끝점
                    double oMax = Math.Max(0, (hp * Math.Clamp(R.TearWidth, 0.2, 1.0) - w / 2) * scale);
                    if (oMax < w * 0.25) break;
                    int n = Math.Max(1, (int)Math.Ceiling(oMax / (w * 0.7)));
                    var cand = new List<Track>();
                    for (int side = -1; side <= 1; side += 2)
                        for (int k = 1; k <= n; k++)
                        {
                            double o = side * oMax * k / n;
                            // 시작점: 패드 안 (둥근 끝이 패드 밖으로 안 나가게), 트랙 방향으로 될 수 있는 한 앞쪽
                            double a = sExit, sx = 0, sy = 0; bool found = false;
                            for (; a >= -hp; a -= 0.02)
                            {
                                sx = ex + ux * a + vx * o; sy = ey + uy * a + vy * o;
                                if (T.SD(sx, sy) <= -w / 2 + 1e-4) { found = true; break; }
                            }
                            if (!found) continue;
                            cand.Add(new Track { Net = t.Net, Layer = t.Layer, X1 = R4(sx), Y1 = R4(sy), X2 = R4(px), Y2 = R4(py), W = w, Tear = true, Auto = t.Auto });
                        }
                    if (cand.Count == 0) break;
                    if (!obsCache.TryGetValue(t.Net, out var obs)) obsCache[t.Net] = obs = new TrackTidy.Obstacles(b, t.Net);
                    var empty = new List<(double x, double y)>();
                    if (!cand.All(c => obs.PathOk(new() { (c.X1, c.Y1), (c.X2, c.Y2) }, empty, c.W, c.Layer))) continue;
                    added.AddRange(cand); ok = true;
                    if (T.IsVia) res.Vias++; else res.Pads++;
                    break;
                }
                if (!ok) res.Skipped++;
            }
        }
        // 서로 다른 넷 티어드롭끼리 가까우면 둘 다 뺌
        double clr = R.Clearance;
        var bad = new HashSet<Track>();
        for (int i = 0; i < added.Count; i++)
            for (int j = i + 1; j < added.Count; j++)
            {
                var a = added[i]; var c = added[j];
                if (a.Net == c.Net || a.Layer != c.Layer) continue;
                if (Math.Max(a.X1, a.X2) + 3 < Math.Min(c.X1, c.X2) || Math.Max(c.X1, c.X2) + 3 < Math.Min(a.X1, a.X2)) continue;
                if (Geom.SegSegDist(a.X1, a.Y1, a.X2, a.Y2, c.X1, c.Y1, c.X2, c.Y2) - (a.W + c.W) / 2 < clr - 1e-4) { bad.Add(a); bad.Add(c); }
            }
        if (bad.Count > 0) added.RemoveAll(bad.Contains);
        b.Tracks.AddRange(added);
        res.Tracks = added.Count;
        return res;
    }

    static double R4(double v) => Math.Round(v, 4);
}
