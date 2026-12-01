// yPCBArtwork - 채널(게이트) 바꾸기 추천
//  74xx245 / 541 / 573 / 574 / 373 / 244 버퍼·래치, 04 / 14 인버터, 00 / 08 / 32 / 86 게이트,
//  TLP291-4 / PC847 같은 4채널 포토커플러는 안쪽 채널이 서로 같다.
//  채널끼리 (입력·출력 넷을 함께) 바꿔도 회로 동작은 같으므로, 배치된 위치에서
//  넷 길이(HPWL)가 가장 짧아지도록 채널을 다시 짝지어 꼬인 연결을 푼다.
//  결과는 '회로도에서 이 핀에 이 넷을 연결' 목록으로 보여 주고, 보드에 바로 적용할 수도 있다.
using System.Text.RegularExpressions;

namespace YPcb.Core;

public static class PinSwap
{
    /// <summary>부품 종류: 이름 패턴, 핀 수, 채널 묶음(같은 묶음 안에서만 바꿀 수 있음). 채널 = 핀 번호 목록(입력…출력 순서)</summary>
    public record Kind(string Name, Regex Match, int Pins, string[][][] Groups);

    static string[] P(params int[] pins) => pins.Select(p => p.ToString()).ToArray();
    static Regex Logic(string codes) => new($"(^|[^0-9])(SN)?(74)?[A-Z]{{0,5}}({codes})([^0-9]|$)", RegexOptions.IgnoreCase);

    public static readonly Kind[] Kinds =
    {
        // DIR=1, A1..A8=2..9, B1..B8=18..11
        new("8비트 버스 버퍼 (245)", Logic("245"), 20, new[] { Enumerable.Range(0, 8).Select(i => P(2 + i, 18 - i)).ToArray() }),
        // OE1=1, A1..A8=2..9, Y1..Y8=18..11, OE2=19
        new("8비트 버퍼 (540/541)", Logic("540|541"), 20, new[] { Enumerable.Range(0, 8).Select(i => P(2 + i, 18 - i)).ToArray() }),
        // OE=1, D0..D7=2..9, Q0..Q7=19..12
        new("8비트 래치/플립플롭 (573/574)", Logic("573|574|563|564"), 20, new[] { Enumerable.Range(0, 8).Select(i => P(2 + i, 19 - i)).ToArray() }),
        // 373/374: Q0=2 D0=3 D1=4 Q1=5 Q2=6 D2=7 D3=8 Q3=9, Q4=12 D4=13 D5=14 Q5=15 Q6=16 D6=17 D7=18 Q7=19
        new("8비트 래치/플립플롭 (373/374)", Logic("373|374"), 20, new[] { new[] { P(3, 2), P(4, 5), P(7, 6), P(8, 9), P(13, 12), P(14, 15), P(17, 16), P(18, 19) } }),
        // 244: 1OE 가 1A1~1A4, 2OE 가 2A1~2A4 → 묶음 둘
        new("4비트×2 버퍼 (244/240)", Logic("244|240"), 20, new[]
        {
            new[] { P(2, 18), P(4, 16), P(6, 14), P(8, 12) },
            new[] { P(11, 9), P(13, 7), P(15, 5), P(17, 3) },
        }),
        new("6회로 인버터/버퍼 (04/14/07/17)", Logic("04|14|07|17|05|06|16|U04"), 14, new[] { new[] { P(1, 2), P(3, 4), P(5, 6), P(9, 8), P(11, 10), P(13, 12) } }),
        // 쿼드 2입력 게이트: (A, B, Y)
        new("4회로 2입력 게이트 (00/08/32/86)", Logic("00|08|32|86|03|09|26|37|38|132"), 14, new[] { new[] { P(1, 2, 3), P(4, 5, 6), P(9, 10, 8), P(12, 13, 11) } }),
        // 4채널 포토커플러: 애노드/캐소드 1-2, 3-4, 5-6, 7-8 ↔ 컬렉터/이미터 16-15, 14-13, 12-11, 10-9
        new("4채널 포토커플러 (TLP291-4 등)", new Regex("TLP29[0-3]-?4|TLP28[01]-?4|TLP181-?4|PC847|LTV-?847|PS2801-?4|PS2501-?4|K847P|EL847|TCMT1107|TCMT4", RegexOptions.IgnoreCase), 16,
            new[] { Enumerable.Range(0, 4).Select(i => P(2 * i + 1, 2 * i + 2, 16 - 2 * i, 15 - 2 * i)).ToArray() }),
        // 2채널 포토커플러: 1-2, 3-4 ↔ 8-7, 6-5
        new("2채널 포토커플러 (TLP291-2 등)", new Regex("TLP29[0-3]-?2|TLP28[01]-?2|PC827|LTV-?827|PS2801-?2|PS2501-?2|EL827", RegexOptions.IgnoreCase), 8,
            new[] { new[] { P(1, 2, 8, 7), P(3, 4, 6, 5) } }),
    };

    public static Kind? KindOf(Component c)
    {
        int n = c.Fp.Pads.Count;
        foreach (var k in Kinds)
            if (k.Match.IsMatch(c.Value) && (n == k.Pins || c.Pins.Count == k.Pins)) return k;
        return null;
    }

    public class Change { public string Pin = ""; public int OldNet, NewNet; }

    public class Suggestion
    {
        public int Comp;
        public string Ref = "", Value = "", Kind = "";
        public double Before, After;
        /// <summary>묶음별: NewOf[g][k] = 원래 채널 NewOf[g][k] 의 넷들이 채널 k 로 옴</summary>
        public List<int[]> NewOf = new();
        public List<Change> Changes = new();
        public List<string> Lines = new();
        public double Gain => Before - After;
        /// <summary>길이는 같아도 꼬임(순서 뒤집힘)이 풀리는 정도</summary>
        public int CrossBefore, CrossAfter;
    }

    /// <summary>보드의 모든 해당 부품에 대해 채널을 다시 짝지어 넷 길이가 줄면 추천 (minGain mm 이상)</summary>
    public static List<Suggestion> Analyze(Board b, double minGain = 0.5)
    {
        var res = new List<Suggestion>();
        for (int ci = 0; ci < b.Components.Count; ci++)
        {
            var s = AnalyzeOne(b, ci);
            if (s != null && (s.Gain >= minGain || s.CrossAfter < s.CrossBefore)) res.Add(s);
        }
        return res.OrderByDescending(s => s.Gain).ToList();
    }

    public static Suggestion? AnalyzeOne(Board b, int ci)
    {
        var c = b.Components[ci];
        var kind = KindOf(c);
        if (kind == null) return null;
        // 핀 → 패드 인덱스, 핀 → 넷
        int PadOf(string pin) => c.PinMap.TryGetValue(pin, out var pn) ? c.Fp.Pads.FindIndex(p => p.Name == pn) : c.Fp.Pads.FindIndex(p => p.Name == pin);
        int NetOf(string pin) { int pi = PadOf(pin); return pi >= 0 ? c.PadNet[pi] : 0; }
        var sug = new Suggestion { Comp = ci, Ref = c.Ref, Value = c.Value, Kind = kind.Name };
        foreach (var group in kind.Groups)
        {
            int m = group.Length;
            if (group.Any(ch => ch.Any(pin => PadOf(pin) < 0))) return null;
            var groupPads = group.SelectMany(ch => ch.Select(PadOf)).ToHashSet();
            // cost[j, k]: 채널 j 의 넷들을 채널 k 핀 자리에 둘 때 길이
            //  길이(HPWL)가 같은 짝이 여럿이면(핀이 모두 한쪽에 있을 때 등) 거리 제곱이 작은 쪽 = 꼬이지 않은 순서
            var cost = new double[m, m]; var len = new double[m, m];
            for (int j = 0; j < m; j++)
                for (int k = 0; k < m; k++)
                {
                    double t = 0, tie = 0;
                    for (int q = 0; q < group[j].Length; q++)
                    {
                        int net = NetOf(group[j][q]);
                        if (net == 0 || b.NetById(net) is not { } nn || b.IsPowerNet(nn)) continue;
                        var at = b.PadWorld(ci, PadOf(group[k][q]));
                        t += NetLength(b, nn, ci, groupPads, at.X, at.Y, out double d2);
                        tie += d2;
                    }
                    len[j, k] = t; cost[j, k] = t + 0.002 * tie;
                }
            double before = Enumerable.Range(0, m).Sum(k => len[k, k]);
            var (best, _) = BestAssign(cost, m);
            double after = Enumerable.Range(0, m).Sum(k => len[best[k], k]);
            double cBefore = Enumerable.Range(0, m).Sum(k => cost[k, k]), cAfter = Enumerable.Range(0, m).Sum(k => cost[best[k], k]);
            // 채택: 길이가 0.5mm 이상 줄거나, 길이는 같고 연결선 꼬임(교차)이 줄 때
            var ident = Enumerable.Range(0, m).ToArray();
            int xBefore = Crossings(ident), xAfter = Crossings(best);
            bool take = (after < before - 0.5 && xAfter <= xBefore) || (after <= before + 1e-6 && cAfter < cBefore - 0.05 && xAfter < xBefore);
            if (!take) best = ident;
            else { sug.Before += before; sug.After += after; sug.CrossBefore += xBefore; sug.CrossAfter += xAfter; }

            // perm 대로 짝지었을 때, 채널 핀 → 넷의 가장 가까운 다른 패드 선분끼리의 교차 수
            int Crossings(int[] perm)
            {
                var segs = new List<(int net, double x1, double y1, double x2, double y2)>();
                for (int k = 0; k < m; k++)
                    for (int q = 0; q < group[k].Length; q++)
                    {
                        int net = NetOf(group[perm[k]][q]);
                        if (net == 0 || b.NetById(net) is not { } nn || b.IsPowerNet(nn)) continue;
                        var at = b.PadWorld(ci, PadOf(group[k][q]));
                        PadWorld? near = null; double bd = double.MaxValue;
                        foreach (var p in nn.Pads)
                        {
                            if (p.Comp == ci && groupPads.Contains(p.Pad)) continue;
                            var w = b.PadWorld(p.Comp, p.Pad); double d = Math.Abs(w.X - at.X) + Math.Abs(w.Y - at.Y);
                            if (d < bd) { bd = d; near = w; }
                        }
                        if (near != null) segs.Add((net, at.X, at.Y, near.X, near.Y));
                    }
                int n = 0;
                for (int i = 0; i < segs.Count; i++)
                    for (int j = i + 1; j < segs.Count; j++)
                        if (segs[i].net != segs[j].net && Geom.SegSegDist(segs[i].x1, segs[i].y1, segs[i].x2, segs[i].y2, segs[j].x1, segs[j].y1, segs[j].x2, segs[j].y2) < 1e-9) n++;
                return n;
            }
            sug.NewOf.Add(best);
            for (int k = 0; k < m; k++)
            {
                if (best[k] == k) continue;
                var from = group[best[k]];
                var parts = new List<string>();
                for (int q = 0; q < group[k].Length; q++)
                {
                    int nw = NetOf(from[q]), old = NetOf(group[k][q]);
                    sug.Changes.Add(new Change { Pin = group[k][q], OldNet = old, NewNet = nw });
                    parts.Add($"{group[k][q]}번 {b.NetName(old)} → {b.NetName(nw)}");
                }
                sug.Lines.Add($"  채널 {string.Join("/", group[k])}  ←  원래 {string.Join("/", from)} 핀의 연결:  " + string.Join(",  ", parts));
            }
        }
        return sug.Changes.Count > 0 ? sug : null;
    }

    // 넷의 HPWL: 이 부품의 해당 묶음 패드는 빼고, 대신 (x, y) 한 점을 넣어서
    //  d2 = 나머지 패드 무게중심까지 거리 제곱
    static double NetLength(Board b, Net n, int ci, HashSet<int> skipPads, double x, double y, out double d2)
    {
        double x1 = x, x2 = x, y1 = y, y2 = y, sx = 0, sy = 0; int cnt = 0;
        foreach (var p in n.Pads)
        {
            if (p.Comp == ci && skipPads.Contains(p.Pad)) continue;
            var w = b.PadWorld(p.Comp, p.Pad);
            x1 = Math.Min(x1, w.X); x2 = Math.Max(x2, w.X); y1 = Math.Min(y1, w.Y); y2 = Math.Max(y2, w.Y);
            sx += w.X; sy += w.Y; cnt++;
        }
        d2 = cnt > 0 ? (x - sx / cnt) * (x - sx / cnt) + (y - sy / cnt) * (y - sy / cnt) : 0;
        return (x2 - x1) + (y2 - y1);
    }

    // 채널 수가 8 이하라 모든 순열을 봄 (8! = 40320)
    static (int[] perm, double cost) BestAssign(double[,] cost, int m)
    {
        var cur = new int[m]; var used = new bool[m];
        var best = Enumerable.Range(0, m).ToArray();
        double bestC = Enumerable.Range(0, m).Sum(k => cost[k, k]) - 1e-9;
        void Rec(int k, double acc)
        {
            if (acc >= bestC) return;
            if (k == m) { bestC = acc; best = (int[])cur.Clone(); return; }
            for (int j = 0; j < m; j++)
            {
                if (used[j]) continue;
                used[j] = true; cur[k] = j;
                Rec(k + 1, acc + cost[j, k]);
                used[j] = false;
            }
        }
        Rec(0, 0);
        return (best, Math.Max(0, Enumerable.Range(0, m).Sum(k => cost[best[k], k])));
    }

    /// <summary>
    /// 보드에 적용: 해당 핀들의 넷을 바꾸고, 바뀐 넷의 배선(트랙·비아)은 지움 (다시 배선 필요).
    /// 지운 트랙 수를 돌려줌
    /// </summary>
    public static int Apply(Board b, Suggestion s)
    {
        var c = b.Components[s.Comp];
        int PadOf(string pin) => c.PinMap.TryGetValue(pin, out var pn) ? c.Fp.Pads.FindIndex(p => p.Name == pn) : c.Fp.Pads.FindIndex(p => p.Name == pin);
        var touched = new HashSet<int>();
        foreach (var ch in s.Changes)
        {
            int pi = PadOf(ch.Pin);
            if (pi < 0) continue;
            b.SwapLog.Add(new SwapRecord { Time = DateTime.Now, Kind = "채널", RefA = c.Ref, PinA = ch.Pin, NetA = b.NetName(ch.OldNet), NetB = b.NetName(ch.NewNet) });
            touched.Add(ch.OldNet); touched.Add(ch.NewNet);
            c.PadNet[pi] = ch.NewNet;
            if (ch.NewNet != 0) c.PinNet[ch.Pin] = ch.NewNet; else c.PinNet.Remove(ch.Pin);
        }
        // 넷의 패드 목록 다시
        foreach (var n in b.Nets) n.Pads.RemoveAll(p => p.Comp == s.Comp);
        for (int i = 0; i < c.PadNet.Length; i++)
            if (c.PadNet[i] != 0) b.NetById(c.PadNet[i])?.Pads.Add(new PadRef(s.Comp, i));
        touched.Remove(0);
        int removed = b.Tracks.RemoveAll(t => touched.Contains(t.Net));
        b.Vias.RemoveAll(v => touched.Contains(v.Net));
        return removed;
    }

    /// <summary>패드의 회로도 핀 이름 (PinMap 역방향, 없으면 패드 이름)</summary>
    public static string PinOfPad(Component c, int pad)
    {
        var pn = c.Fp.Pads[pad].Name;
        foreach (var kv in c.PinMap) if (kv.Value == pn) return kv.Key;
        return pn;
    }

    static void SetPadNet(Board b, int ci, int pad, int net)
    {
        var c = b.Components[ci];
        int old = c.PadNet[pad];
        c.PadNet[pad] = net;
        var pin = PinOfPad(c, pad);
        if (net != 0) c.PinNet[pin] = net; else c.PinNet.Remove(pin);
        b.NetById(old)?.Pads.RemoveAll(p => p.Comp == ci && p.Pad == pad);
        if (net != 0) b.NetById(net)?.Pads.Add(new PadRef(ci, pad));
    }

    /// <summary>
    /// 핀 스왑: 두 패드(같은 부품이든 다른 부품이든)의 넷을 맞바꾸고 이력에 남김.
    /// 바뀐 두 넷의 배선(트랙·비아)은 지움 (다시 배선 필요). 넷이 같으면 null.
    /// </summary>
    public static (SwapRecord rec, int removed)? SwapPads(Board b, int ca, int pa, int cb, int pb)
    {
        var A = b.Components[ca]; var B = b.Components[cb];
        if (ca == cb && pa == pb) return null;
        int na = A.PadNet[pa], nb = B.PadNet[pb];
        if (na == nb) return null;
        var rec = new SwapRecord
        {
            Time = DateTime.Now, Kind = "핀",
            RefA = A.Ref, PinA = PinOfPad(A, pa), NetA = b.NetName(na),
            RefB = B.Ref, PinB = PinOfPad(B, pb), NetB = b.NetName(nb),
        };
        SetPadNet(b, ca, pa, nb);
        SetPadNet(b, cb, pb, na);
        var touched = new HashSet<int> { na, nb }; touched.Remove(0);
        int removed = b.Tracks.RemoveAll(t => touched.Contains(t.Net));
        b.Vias.RemoveAll(v => touched.Contains(v.Net));
        b.SwapLog.Add(rec);
        return (rec, removed);
    }

    /// <summary>
    /// 핀 넷 바꾸기: 한 패드를 다른 넷으로 옮김 (net 0 = 연결 없음). 두 넷의 배선은 지우고 이력에 남김. 같은 넷이면 null.
    /// </summary>
    public static (SwapRecord rec, int removed)? SetNet(Board b, int ci, int pad, int net)
    {
        var c = b.Components[ci];
        int old = c.PadNet[pad];
        if (old == net) return null;
        var rec = new SwapRecord { Time = DateTime.Now, Kind = "넷", RefA = c.Ref, PinA = PinOfPad(c, pad), NetA = b.NetName(old), NetB = net == 0 ? "(연결 없음)" : b.NetName(net) };
        SetPadNet(b, ci, pad, net);
        var touched = new HashSet<int> { old, net }; touched.Remove(0);
        int removed = b.Tracks.RemoveAll(t => touched.Contains(t.Net));
        b.Vias.RemoveAll(v => touched.Contains(v.Net));
        b.SwapLog.Add(rec);
        return (rec, removed);
    }

    /// <summary>스왑 이력 CSV (회로도에 옮겨 적을 목록)</summary>
    public static string LogCsv(IEnumerable<SwapRecord> log)
    {
        var sb = new System.Text.StringBuilder("Time,Kind,RefA,PinA,NetA_before,RefB,PinB,NetB_before\r\n");
        foreach (var r in log)
            sb.Append($"{r.Time:yyyy-MM-dd HH:mm:ss},{r.Kind},{r.RefA},{r.PinA},{r.NetA},{r.RefB},{r.PinB},{r.NetB}\r\n");
        return sb.ToString();
    }

    /// <summary>회로도 변경 목록 (CSV): RefDes, 핀, 지금 넷, 바꿀 넷</summary>
    public static string ToCsv(Board b, IEnumerable<Suggestion> list)
    {
        var sb = new System.Text.StringBuilder("RefDes,Value,Pin,CurrentNet,NewNet\r\n");
        foreach (var s in list)
            foreach (var ch in s.Changes)
                sb.Append($"{s.Ref},{s.Value},{ch.Pin},{b.NetName(ch.OldNet)},{b.NetName(ch.NewNet)}\r\n");
        return sb.ToString();
    }
}
