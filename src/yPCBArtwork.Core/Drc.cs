// yPCBArtwork - DRC (Design Rule Check)
namespace YPcb.Core;

public class DrcError
{
    public string Type = "", Msg = "";
    public double X, Y;
    public override string ToString() => $"[{Type}] {Msg} @({X:F2},{Y:F2})";
}

public static class Drc
{
    public static List<DrcError> Run(Board board)
    {
        var R = board.Rules; double clr = R.Clearance - 1e-3;
        var o = new List<DrcError>();
        var pads = board.AllPads();
        void Err(string type, string msg, double x, double y) => o.Add(new DrcError { Type = type, Msg = msg, X = x, Y = y });
        double cl = R.Clearance;
        double[] TB(Track t) { double r = t.W / 2 + cl; return new[] { Math.Min(t.X1, t.X2) - r, Math.Min(t.Y1, t.Y2) - r, Math.Max(t.X1, t.X2) + r, Math.Max(t.Y1, t.Y2) + r }; }
        double[] VB(Via v) { double r = v.D / 2 + cl; return new[] { v.X - r, v.Y - r, v.X + r, v.Y + r }; }
        double[] PB(PadWorld p) { double hw = p.W / 2 + cl, hh = p.H / 2 + cl; return new[] { p.X - hw, p.Y - hh, p.X + hw, p.Y + hh }; }
        static bool Hit(double[] a, double[] b) => a[0] <= b[2] && a[2] >= b[0] && a[1] <= b[3] && a[3] >= b[1];

        // 패드-패드 간격 (같은 부품 내 파인피치 판정용)
        static double PadPadDist(PadWorld a, PadWorld b)
        {
            double hx = b.W / 2, hy = b.H / 2, l = b.X - hx, r = b.X + hx, t = b.Y - hy, bt = b.Y + hy;
            return Math.Min(Math.Min(Geom.PadSegDist(a, l, t, r, t), Geom.PadSegDist(a, r, t, r, bt)),
                Math.Min(Geom.PadSegDist(a, r, bt, l, bt), Geom.PadSegDist(a, l, bt, l, t)));
        }
        // 트랙 끝점이 들어 있는 자기 넷 패드
        IEnumerable<PadWorld> OwnPadsAt(Track tr) => pads.Where(p => p.Net == tr.Net && p.Net != 0 && p.OnLayer(tr.Layer) &&
            (Geom.PadSegDist(p, tr.X1, tr.Y1, tr.X1, tr.Y1) <= 0 || Geom.PadSegDist(p, tr.X2, tr.Y2, tr.X2, tr.Y2) <= 0));
        var finePitch = new HashSet<string>();

        // 써멀 스포크도 트랙처럼 간격 검사
        var T = board.Tracks.Concat(board.Pours.SelectMany(q => (q.Spokes ?? new()).Select(s =>
            new Track { Net = q.Net, Layer = q.Layer, X1 = s[0], Y1 = s[1], X2 = s[2], Y2 = s[3], W = s[4] }))).ToList();
        var V = board.Vias;
        var tb = T.Select(TB).ToArray(); var vb = V.Select(VB).ToArray(); var pb = pads.Select(PB).ToArray();

        for (int i = 0; i < T.Count; i++)
        {
            var a = T[i];
            for (int j = i + 1; j < T.Count; j++)   // 트랙-트랙
            {
                var bt = T[j];
                if (a.Net == bt.Net || a.Layer != bt.Layer || !Hit(tb[i], tb[j])) continue;
                double d = Geom.SegSegDist(a.X1, a.Y1, a.X2, a.Y2, bt.X1, bt.Y1, bt.X2, bt.Y2) - (a.W + bt.W) / 2;
                if (d < clr) Err("clearance", $"트랙-트랙 {board.NetName(a.Net)} / {board.NetName(bt.Net)} 간격 {Math.Max(0, d):F3}mm", (a.X1 + a.X2) / 2, (a.Y1 + a.Y2) / 2);
            }
            for (int p = 0; p < pads.Count; p++)   // 트랙-패드
            {
                var pd = pads[p];
                if (pd.Net == a.Net && pd.Net != 0) continue;
                if (!pd.OnLayer(a.Layer)) continue;
                if (!Hit(tb[i], pb[p])) continue;
                double dp = Geom.PadSegDist(pd, a.X1, a.Y1, a.X2, a.Y2) - a.W / 2;
                // 패드 자체 간격이 규칙보다 좁은 파인피치: 패드 안의 트랙은 패드 간격만큼만 떨어질 수 있음 → 풋프린트 문제로 별도 보고
                if (dp < clr && OwnPadsAt(a).Any(q => PadPadDist(q, pd) <= dp + 1e-3))
                { finePitch.Add(pd.Comp.Ref); continue; }
                if (dp < clr) Err("clearance", $"트랙-패드 {board.NetName(a.Net)} / {pd.Comp.Ref}.{pd.Name} 간격 {Math.Max(0, dp):F3}mm (트랙 w={a.W:F2} L{a.Layer} ({a.X1:F2},{a.Y1:F2})-({a.X2:F2},{a.Y2:F2}), 패드 {pd.W:F2}x{pd.H:F2})", pd.X, pd.Y);
            }
            for (int v = 0; v < V.Count; v++)       // 트랙-비아
            {
                if (V[v].Net == a.Net || !Hit(tb[i], vb[v])) continue;
                double dv = Geom.PtSegDist(V[v].X, V[v].Y, a.X1, a.Y1, a.X2, a.Y2) - a.W / 2 - V[v].D / 2;
                if (dv < clr) Err("clearance", $"트랙-비아 {board.NetName(a.Net)} / {board.NetName(V[v].Net)}", V[v].X, V[v].Y);
            }
            double e = Math.Min(Math.Min(Math.Min(a.X1, a.X2), Math.Min(a.Y1, a.Y2)),
                Math.Min(board.Width - Math.Max(a.X1, a.X2), board.Height - Math.Max(a.Y1, a.Y2))) - a.W / 2;
            if (e < R.EdgeClear - 1e-3) Err("edge", $"트랙이 보드 외곽에 너무 가까움 ({board.NetName(a.Net)})", a.X1, a.Y1);
        }
        for (int i = 0; i < V.Count; i++)
        {
            for (int j = i + 1; j < V.Count; j++)
            {
                if (V[i].Net == V[j].Net) continue;
                double dd = Math.Sqrt(Math.Pow(V[i].X - V[j].X, 2) + Math.Pow(V[i].Y - V[j].Y, 2)) - (V[i].D + V[j].D) / 2;
                if (dd < clr) Err("clearance", $"비아-비아 {board.NetName(V[i].Net)} / {board.NetName(V[j].Net)}", V[i].X, V[i].Y);
            }
            for (int p = 0; p < pads.Count; p++)
            {
                if (pads[p].Net == V[i].Net && V[i].Net != 0) continue;
                if (!Hit(vb[i], pb[p])) continue;
                double dvp = Geom.PadSegDist(pads[p], V[i].X, V[i].Y, V[i].X, V[i].Y) - V[i].D / 2;
                if (dvp < clr) Err("clearance", $"비아-패드 {board.NetName(V[i].Net)} / {pads[p].Comp.Ref}.{pads[p].Name}", V[i].X, V[i].Y);
            }
        }
        // 동박 채우기 ↔ 다른 넷 동박 간격
        foreach (var q in board.Pours)
        {
            var qb = q.Bounds(); double G = q.G, half = G * 0.71;
            bool Near(double x1, double y1, double x2, double y2, Func<double, double, double> dist)
            {
                if (x2 + clr + G < qb.X1 || x1 - clr - G > qb.X2 || y2 + clr + G < qb.Y1 || y1 - clr - G > qb.Y2) return false;
                int i1 = (int)Math.Floor((x1 - clr - G) / G), i2 = (int)Math.Ceiling((x2 + clr + G) / G);
                int j1 = (int)Math.Floor((y1 - clr - G) / G), j2 = (int)Math.Ceiling((y2 + clr + G) / G);
                for (int j = j1; j <= j2; j++)
                    for (int i = i1; i <= i2; i++)
                        if (q.ContainsCell(i, j) && dist(i * G, j * G) - half < clr) return true;
                return false;
            }
            foreach (var t in T)
                if (t.Net != q.Net && t.Layer == q.Layer &&
                    Near(Math.Min(t.X1, t.X2) - t.W / 2, Math.Min(t.Y1, t.Y2) - t.W / 2, Math.Max(t.X1, t.X2) + t.W / 2, Math.Max(t.Y1, t.Y2) + t.W / 2,
                        (x, y) => Geom.PtSegDist(x, y, t.X1, t.Y1, t.X2, t.Y2) - t.W / 2))
                    Err("clearance", $"동박({board.NetName(q.Net)})-트랙 {board.NetName(t.Net)}", (t.X1 + t.X2) / 2, (t.Y1 + t.Y2) / 2);
            foreach (var v in V)
                if (v.Net != q.Net && Near(v.X - v.D / 2, v.Y - v.D / 2, v.X + v.D / 2, v.Y + v.D / 2, (x, y) => Math.Sqrt((x - v.X) * (x - v.X) + (y - v.Y) * (y - v.Y)) - v.D / 2))
                    Err("clearance", $"동박({board.NetName(q.Net)})-비아 {board.NetName(v.Net)}", v.X, v.Y);
            foreach (var p in pads)
                if (p.Net != q.Net && p.OnLayer(q.Layer) && Near(p.X - p.W / 2, p.Y - p.H / 2, p.X + p.W / 2, p.Y + p.H / 2, (x, y) => Geom.PadSegDist(p, x, y, x, y)))
                    Err("clearance", $"동박({board.NetName(q.Net)})-패드 {p.Comp.Ref}.{p.Name}", p.X, p.Y);
        }
        foreach (var r in finePitch)
        {
            var c = board.Components.First(cc => cc.Ref == r);
            Err("footprint", $"{r} ({c.FpName}): 패드 간격이 클리어런스({R.Clearance}mm)보다 좁음 — 파인피치 규칙/풋프린트 확인", c.X, c.Y);
        }
        // 부품 겹침 / 보드 밖
        var cys = board.Components.Select(Board.Courtyard).ToArray();
        for (int ci = 0; ci < cys.Length; ci++)
        {
            var a = cys[ci]; var c = board.Components[ci];
            if (a.X1 < 0 || a.Y1 < 0 || a.X2 > board.Width || a.Y2 > board.Height) Err("placement", c.Ref + " 보드 밖", c.X, c.Y);
            for (int k = ci + 1; k < cys.Length; k++)
            {
                var b2 = cys[k];
                // TOP 부품과 BOTTOM 부품은 둘 다 SMD 면 같은 자리에 겹쳐 놓을 수 있음 (관통 패드가 있으면 반대 면도 막음)
                var ok2 = board.Components[k];
                if (c.Bottom != ok2.Bottom && c.Fp.Pads.All(p => p.Smd) && ok2.Fp.Pads.All(p => p.Smd)) continue;
                if (a.X1 < b2.X2 && a.X2 > b2.X1 && a.Y1 < b2.Y2 && a.Y2 > b2.Y1) Err("placement", $"{c.Ref} / {board.Components[k].Ref} 코트야드 겹침", c.X, c.Y);
            }
        }
        // 보드 안쪽 컷아웃: 동박은 외곽 여유(EdgeClear)만큼, 부품 외곽은 겹치지 않게
        var cuts = board.CopperCutouts();   // 컷아웃 + 금지 영역 + 둥근 모서리
        for (int k = 0; k < cuts.Count; k++)
        {
            var cu = cuts[k]; if (!cu.Valid) continue;
            var bb = cu.Bounds(); double m = R.EdgeClear + 1;
            bool Near(double x1, double y1, double x2, double y2) => !(x2 < bb.X1 - m || x1 > bb.X2 + m || y2 < bb.Y1 - m || y1 > bb.Y2 + m);
            string nm = cu.Corner ? "둥근 모서리" : cu.Keepout ? $"금지 영역 {k + 1}({cu.Kind})" : $"컷아웃 {k + 1}({cu.Kind})";
            foreach (var t in T)
            {
                if (!Near(Math.Min(t.X1, t.X2), Math.Min(t.Y1, t.Y2), Math.Max(t.X1, t.X2), Math.Max(t.Y1, t.Y2))) continue;
                double d = cu.SegDist(t.X1, t.Y1, t.X2, t.Y2) - t.W / 2;
                if (d < R.EdgeClear - 1e-3) Err("edge", $"트랙이 {nm}에 너무 가까움 ({board.NetName(t.Net)}, {Math.Max(0, d):F3}mm)", (t.X1 + t.X2) / 2, (t.Y1 + t.Y2) / 2);
            }
            foreach (var v in V)
            {
                if (!Near(v.X, v.Y, v.X, v.Y)) continue;
                double d = cu.Dist(v.X, v.Y) - v.D / 2;
                if (d < R.EdgeClear - 1e-3) Err("edge", $"비아가 {nm}에 너무 가까움 ({board.NetName(v.Net)}, {Math.Max(0, d):F3}mm)", v.X, v.Y);
            }
            foreach (var p in pads)
            {
                if (cu.Keepout) break;   // 금지 영역 안 부품 패드는 허용 (모듈 안테나 자리 등)
                if (!Near(p.X - p.W / 2, p.Y - p.H / 2, p.X + p.W / 2, p.Y + p.H / 2)) continue;
                double d = cu.PadDist(p);
                if (d < R.EdgeClear - 1e-3) Err("edge", $"패드 {p.Comp.Ref}.{p.Name} 가 {nm}에 너무 가까움 ({Math.Max(0, d):F3}mm)", p.X, p.Y);
            }
            foreach (var q in board.Pours)
            {
                double G = q.G; bool hit = false;
                for (int j = (int)Math.Floor((bb.Y1 - R.EdgeClear) / G); j <= (int)Math.Ceiling((bb.Y2 + R.EdgeClear) / G) && !hit; j++)
                    for (int i = (int)Math.Floor((bb.X1 - R.EdgeClear) / G); i <= (int)Math.Ceiling((bb.X2 + R.EdgeClear) / G) && !hit; i++)
                        if (q.ContainsCell(i, j) && cu.Dist(i * G, j * G) < R.EdgeClear - 1e-3) hit = true;
                if (hit) Err("edge", $"동박({board.NetName(q.Net)}, {PourSpec.LayerName(q.Layer)})이 {nm}에 걸침 — 동박을 다시 채우세요", (bb.X1 + bb.X2) / 2, (bb.Y1 + bb.Y2) / 2);
            }
            for (int ci = 0; ci < cys.Length && !cu.Keepout; ci++)
                if (cu.RectDist(cys[ci]) <= 0) Err("placement", $"{board.Components[ci].Ref} 가 {nm}에 걸침", board.Components[ci].X, board.Components[ci].Y);
            for (int j = k + 1; j < cuts.Count; j++)
                if (cuts[j].Valid && !cu.Corner && !cuts[j].Corner && cu.Keepout == cuts[j].Keepout && cu.RectDist(cuts[j].Bounds()) <= 0 && cu.Outline().Any(q => cuts[j].Contains(q.x, q.y)))
                    Err("cutout", $"{nm} 와 컷아웃 {j + 1} 이 겹침", (bb.X1 + bb.X2) / 2, (bb.Y1 + bb.Y2) / 2);
            if (!cu.Corner && (bb.X1 < 0 || bb.Y1 < 0 || bb.X2 > board.Width || bb.Y2 > board.Height))
                Err("cutout", $"{nm} 가 보드 밖으로 나감 (안쪽 컷아웃은 보드 외곽 안에 있어야 함)", (bb.X1 + bb.X2) / 2, (bb.Y1 + bb.Y2) / 2);
        }
        // 슬롯홀: 비도금은 구멍 가장자리에서 외곽 여유, 도금은 링에서 클리어런스. 부품 외곽은 겹치지 않게
        var slots = board.Slots ?? new();
        for (int k = 0; k < slots.Count; k++)
        {
            var sh = slots[k]; if (!sh.Valid) continue;
            double need = sh.Plated ? R.Clearance : R.EdgeClear, rr = sh.Plated ? sh.OuterR : sh.W / 2;
            var sbb = sh.Bounds(need + 1);
            bool NearS(double x1, double y1, double x2, double y2) => !(x2 < sbb.X1 || x1 > sbb.X2 || y2 < sbb.Y1 || y1 > sbb.Y2);
            string nm = $"슬롯홀 {k + 1}";
            foreach (var t in T)
            {
                if (!NearS(Math.Min(t.X1, t.X2) - t.W, Math.Min(t.Y1, t.Y2) - t.W, Math.Max(t.X1, t.X2) + t.W, Math.Max(t.Y1, t.Y2) + t.W)) continue;
                double d = sh.SegCenterDist(t.X1, t.Y1, t.X2, t.Y2) - rr - t.W / 2;
                if (d < need - 1e-3) Err(sh.Plated ? "clearance" : "edge", $"트랙이 {nm}에 너무 가까움 ({board.NetName(t.Net)}, {Math.Max(0, d):F3}mm)", (t.X1 + t.X2) / 2, (t.Y1 + t.Y2) / 2);
            }
            foreach (var v in V)
            {
                if (!NearS(v.X - v.D, v.Y - v.D, v.X + v.D, v.Y + v.D)) continue;
                double d = sh.CenterDist(v.X, v.Y) - rr - v.D / 2;
                if (d < need - 1e-3) Err(sh.Plated ? "clearance" : "edge", $"비아가 {nm}에 너무 가까움 ({board.NetName(v.Net)}, {Math.Max(0, d):F3}mm)", v.X, v.Y);
            }
            foreach (var p in pads)
            {
                if (!NearS(p.X - p.W / 2, p.Y - p.H / 2, p.X + p.W / 2, p.Y + p.H / 2)) continue;
                double d = sh.PadCenterDist(p) - rr;
                if (d < need - 1e-3) Err(sh.Plated ? "clearance" : "edge", $"패드 {p.Comp.Ref}.{p.Name} 가 {nm}에 너무 가까움 ({Math.Max(0, d):F3}mm)", p.X, p.Y);
            }
            foreach (var q in board.Pours)
            {
                double G = q.G, half = G * 0.71; bool hit = false;
                for (int j = (int)Math.Floor(sbb.Y1 / G); j <= (int)Math.Ceiling(sbb.Y2 / G) && !hit; j++)
                    for (int i = (int)Math.Floor(sbb.X1 / G); i <= (int)Math.Ceiling(sbb.X2 / G) && !hit; i++)
                        if (q.ContainsCell(i, j) && sh.CenterDist(i * G, j * G) - rr < (sh.Plated ? need + half * 0.5 : need) - 1e-3) hit = true;
                if (hit) Err(sh.Plated ? "clearance" : "edge", $"동박({board.NetName(q.Net)}, {PourSpec.LayerName(q.Layer)})이 {nm}에 걸침 — 동박을 다시 채우세요", sh.Cx, sh.Cy);
            }
            for (int ci = 0; ci < cys.Length; ci++)
                if (sh.RectCenterDist(cys[ci]) < sh.OuterR)
                    Err("placement", $"{board.Components[ci].Ref} 가 {nm}에 걸침", board.Components[ci].X, board.Components[ci].Y);
            var ob = sh.Bounds();
            if (ob.X1 < 0 || ob.Y1 < 0 || ob.X2 > board.Width || ob.Y2 > board.Height) Err("slot", $"{nm} 가 보드 밖으로 나감", sh.Cx, sh.Cy);
            for (int j = k + 1; j < slots.Count; j++)
                if (Geom.SegSegDist(sh.X1, sh.Y1, sh.X2, sh.Y2, slots[j].X1, slots[j].Y1, slots[j].X2, slots[j].Y2) - sh.W / 2 - slots[j].W / 2 < 0.3)
                    Err("slot", $"{nm} 와 슬롯홀 {j + 1} 사이가 0.3mm 보다 좁음", sh.Cx, sh.Cy);
        }
        foreach (var r in Connectivity.Compute(board).Rats)
            Err("unrouted", "미연결: " + board.NetName(r.Net), (r.X1 + r.X2) / 2, (r.Y1 + r.Y2) / 2);
        return o;
    }
}
