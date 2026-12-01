// yPCBArtwork - EDIF 넷리스트(.EDN) + 회로도 EDIF(.EDF) 합치기
//  OrCAD Capture 의 Create Netlist ▸ EDIF 2 0 0 (.EDN) 은 RefDes 와 연결은 정확하지만
//  Value / PCB Footprint 속성이 없고, 이름 있는 핀(GATE, DRAIN …)은 핀 번호 대신 이름으로 나온다.
//  같은 회로를 Export Design ▸ EDIF 로 만든 .EDF 에서 값·풋프린트·핀 번호를 가져온다.
//  .EDF 의 RefDes 가 낡았어도(다른 설계에서 복사한 페이지 등) 연결된 넷 이름으로 부품을 맞춘다.
namespace YPcb.Core;

public static class EdifMerge
{
    /// <summary>값이 하나도 없는(모두 cell 이름인) 넷리스트인가 — OrCAD .EDN</summary>
    public static bool LacksValues(Netlist nl) =>
        nl.Components.Count > 0 && nl.Components.All(c => string.IsNullOrEmpty(c.Footprint) && (c.Value == c.Cell || c.Value == ""));

    public class Result { public int ByNets, ByRef, ByParts, Unmatched, PinsRenamed; public List<string> UnmatchedRefs = new(); }

    /// <summary>edn 의 부품에 edf 의 Value / Footprint / 핀 번호를 채움 (edn 을 직접 고침)</summary>
    public static Result Merge(Netlist edn, Netlist edf)
    {
        var res = new Result();
        var ednNodes = NodesByRef(edn);
        var edfNodes = NodesByRef(edf);
        string Sig(Dictionary<string, List<(string Pin, string Net)>> d, NlComponent c) =>
            string.Join("|", (d.GetValueOrDefault(c.Ref) ?? new()).Select(x => x.Net).OrderBy(x => x, StringComparer.Ordinal));
        string Norm(string cell) => new string(cell.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();

        var edfBySig = edf.Components.GroupBy(c => Norm(c.Cell) + "#" + c.Pins.Count + "#" + Sig(edfNodes, c)).ToDictionary(g => g.Key, g => g.ToList());
        var edfByRef = edf.Components.GroupBy(c => c.Ref, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);
        var used = new HashSet<NlComponent>();

        foreach (var c in edn.Components)
        {
            NlComponent? m = null;
            string sig = Sig(ednNodes, c);
            bool connected = sig.Length > 0;
            if (connected && edfBySig.TryGetValue(Norm(c.Cell) + "#" + c.Pins.Count + "#" + sig, out var cands))
            {
                var free = cands.Where(x => !used.Contains(x)).ToList();
                if (free.Count == 0) free = cands;
                // 같은 넷에 똑같이 붙은 후보가 여럿이면(예: VCC-GND 바이패스 C) 보드에서 서로 바꿔도 같으므로
                // 같은 RefDes 를 먼저, 없으면 아직 안 쓴 것을 차례로
                m = free.FirstOrDefault(x => string.Equals(x.Ref, c.Ref, StringComparison.OrdinalIgnoreCase)) ?? free[0];
                res.ByNets++;
            }
            if (m == null && edfByRef.TryGetValue(c.Ref, out var sameRef))
            {
                m = sameRef.FirstOrDefault(x => Norm(x.Cell) == Norm(c.Cell) && x.Pins.Count == c.Pins.Count && !used.Contains(x));
                if (m != null) res.ByRef++;
            }
            if (m == null && connected)
            {
                // 여러 파트로 나뉜 부품(저항 어레이, LM393 A/B …): EDF 에선 파트마다 따로, EDN 에선 한 패키지.
                // 연결된 넷이 이 부품 넷의 부분집합인 같은 cell 의 파트 중 가장 많이 겹치는 것
                var mySet = (ednNodes.GetValueOrDefault(c.Ref) ?? new()).Select(x => x.Net).ToHashSet();
                m = edf.Components
                    .Where(x => !used.Contains(x) && Norm(x.Cell) == Norm(c.Cell))
                    .Select(x => (x, nets: (edfNodes.GetValueOrDefault(x.Ref) ?? new()).Select(y => y.Net).ToList()))
                    .Where(t => t.nets.Count > 0 && t.nets.All(mySet.Contains))
                    .OrderByDescending(t => t.nets.Count).Select(t => t.x).FirstOrDefault();
                if (m != null) { res.ByParts++; used.Add(m); c.Value = m.Value; c.Footprint = m.Footprint; continue; }
            }
            if (m == null) { res.Unmatched++; res.UnmatchedRefs.Add(c.Ref); continue; }
            used.Add(m);
            c.Value = m.Value;
            c.Footprint = m.Footprint;
            res.PinsRenamed += RenamePins(edn, c, ednNodes.GetValueOrDefault(c.Ref), m, edfNodes.GetValueOrDefault(m.Ref));
        }
        if (res.Unmatched > 0)
            edn.Warnings.Add($"EDF 에서 값을 찾지 못한 부품 {res.Unmatched}개: {string.Join(", ", res.UnmatchedRefs.Take(20))}{(res.Unmatched > 20 ? " …" : "")} — 부품 탭에서 풋프린트를 확인하세요");
        return res;
    }

    // 이름 핀(GATE 등)을 EDF 의 핀 번호로: 같은 넷에 붙은 EDF 핀을 찾음
    static int RenamePins(Netlist edn, NlComponent c, List<(string Pin, string Net)>? mine, NlComponent m, List<(string Pin, string Net)>? theirs)
    {
        if (mine == null || theirs == null) return 0;
        if (c.Pins.All(p => m.Pins.Contains(p))) return 0;   // 이미 같은 핀 이름
        var map = new Dictionary<string, string>();
        foreach (var g in mine.GroupBy(x => x.Net))
        {
            var a = g.Select(x => x.Pin).Distinct().ToList();
            var b = theirs.Where(x => x.Net == g.Key).Select(x => x.Pin).Distinct().ToList();
            if (a.Count == 1 && b.Count == 1) map[a[0]] = b[0];
        }
        // 연결 없는 핀: 남은 것끼리 순서대로
        var restA = c.Pins.Where(p => !map.ContainsKey(p)).ToList();
        var restB = m.Pins.Where(p => !map.ContainsValue(p)).ToList();
        if (restA.Count == restB.Count) for (int i = 0; i < restA.Count; i++) map[restA[i]] = restB[i];
        else return 0;
        if (map.Values.Distinct().Count() != map.Count) return 0;
        foreach (var n in edn.Nets) foreach (var nd in n.Nodes)
            if (nd.Ref == c.Ref && map.TryGetValue(nd.Pin, out var np)) nd.Pin = np;
        c.Pins = c.Pins.Select(p => map.GetValueOrDefault(p, p)).ToList();
        return map.Count(kv => kv.Key != kv.Value);
    }

    static Dictionary<string, List<(string Pin, string Net)>> NodesByRef(Netlist nl)
    {
        var d = new Dictionary<string, List<(string, string)>>();
        foreach (var n in nl.Nets)
            foreach (var nd in n.Nodes)
            {
                if (!d.TryGetValue(nd.Ref, out var l)) d[nd.Ref] = l = new();
                l.Add((nd.Pin, NetKey(n.Name)));
            }
        return d;
    }

    // OrCAD 넷리스트는 '+24V' → 'PLUS24V', '3.3V' → '3_3V' 처럼 바꾸기도 함
    static string NetKey(string name) =>
        new string(name.ToUpperInvariant().Replace("PLUS", "+").Replace("MINUS", "-").Where(char.IsLetterOrDigit).ToArray());
}
