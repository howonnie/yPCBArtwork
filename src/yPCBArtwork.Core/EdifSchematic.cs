// yPCBArtwork - OrCAD Capture "회로도(SCHEMATIC) EDIF" 해석 (cap2edi / File ▸ Export Design ▸ EDIF)
//
//  netlist EDIF 와 달리:
//   - 부품(instance)과 넷(net)이 페이지(page) 안에 있다
//   - RefDes 는 (designator (stringDisplay "R12" ...)), 멀티섹션은 Designator 속성에 섹션 문자(A,B..)
//   - 각 핀(portInstance)에 물리 핀 번호(designator)와 OrCAD 가 해석한 "Net Name" 속성이 있다
//   - 전원 심볼/오프페이지 커넥터는 instanceRef 없는 portRef(페이지 포트) 로 나타난다
//   - 주석(Annotate)되지 않은 "R?" 나 복사로 생긴 중복 RefDes 가 흔하다 → 자동 번호 부여
//
//  연결은 세 가지를 모두 합친다 (union-find):
//   1) 페이지 넷의 portRef(instanceRef) 핀,  2) 이름이 같은 넷/페이지 포트(전역),  3) 핀의 Net Name 속성
using System.Text.RegularExpressions;

namespace YPcb.Core;

public static partial class Edif
{
    class SchInst
    {
        public int Page; public string Id = "";
        public Cell Cell = null!;
        public string Desig = "", Section = "", Value = "", Footprint = "";
        public Dictionary<string, string> PinOf = new();          // 포트 id → 물리 핀
        public Dictionary<string, string> NetNameOf = new();      // 포트 id → Net Name 속성
        public HashSet<string> NoConnect = new();
        public int Comp = -1;
    }

    static readonly Regex AutoNet = new(@"^N\d+$", RegexOptions.Compiled);

    static Netlist ParseSchematic(SNode edif, List<Cell> schCells, Func<SNode?, Cell?> resolve, Netlist res)
    {
        // 최상위 디자인 셀 우선, 없으면 페이지가 있는 모든 셀
        var design = edif.Child("design");
        if (design != null) res.Design = NameOf(design[1]).Disp;
        var top = design != null ? resolve(design.Child("cellref")) : null;
        var useCells = top != null && schCells.Contains(top) ? new List<Cell> { top } : schCells;
        if (useCells.Count > 1) res.Warnings.Add($"페이지가 있는 셀이 {useCells.Count}개 — 모두 한 회로로 합칩니다 (계층 회로도는 평면으로 처리)");

        var pages = useCells.SelectMany(c => c.Contents!.Children("page")).ToList();
        var insts = new List<SchInst>();
        var instByKey = new Dictionary<(int, string), SchInst>();
        int skipped = 0;

        for (int pi = 0; pi < pages.Count; pi++)
        {
            foreach (var inst in pages[pi].Children("instance"))
            {
                var inm = NameOf(inst[1]);
                var viewRef = inst.Child("viewref");
                var cell = resolve(viewRef != null ? viewRef.Child("cellref") : inst.Child("cellref"));
                var portInsts = inst.Children("portinstance").ToList();
                var desig = (FirstStr(inst.Child("designator")) ?? "").Trim();
                // 타이틀블록 등 그래픽 심볼: 포트가 없거나 RefDes 가 없음
                if (cell == null || (cell.PortOrder.Count == 0 && portInsts.Count == 0) || desig.Length == 0) { skipped++; continue; }
                var props = PropsOf(inst);
                var si = new SchInst
                {
                    Page = pi, Id = inm.Id, Cell = cell, Desig = desig,
                    Section = (Get(props, "DESIGNATOR") ?? "").Trim(),
                    Value = Get(props, "VALUE", "PART_VALUE") ?? cell.Name,
                    Footprint = Get(props, "PCB_FOOTPRINT", "PCBFOOTPRINT", "FOOTPRINT", "JEDEC_TYPE") ?? ""
                };
                // 핀 번호: portInstance designator > 셀 포트 designator > 포트 이름
                foreach (var pid in cell.PortOrder)
                    si.PinOf[pid] = cell.PortPin.TryGetValue(pid, out var pp) ? pp : cell.Ports[pid];
                foreach (var pin in portInsts)
                {
                    var pid = NameOf(pin[1]).Id;
                    var num = (FirstStr(pin.Child("designator")) ?? "").Trim();
                    if (num.Length > 0) si.PinOf[pid] = num;
                    else if (!si.PinOf.ContainsKey(pid)) si.PinOf[pid] = pid.TrimStart('&');
                    var pp2 = PropsOf(pin);
                    var nn = Get(pp2, "NET_NAME");
                    if (!string.IsNullOrWhiteSpace(nn)) si.NetNameOf[pid] = nn.Trim();
                    if (string.Equals(Get(pp2, "IS_NO_CONNECT"), "True", StringComparison.OrdinalIgnoreCase)) si.NoConnect.Add(pid);
                }
                insts.Add(si);
                instByKey[(pi, inm.Id)] = si;
            }
        }

        // ---------- 부품 묶기 (멀티섹션) + RefDes 정리 ----------
        string BaseRef(SchInst s) =>
            s.Section.Length > 0 && s.Desig.Length > s.Section.Length && s.Desig.EndsWith(s.Section, StringComparison.OrdinalIgnoreCase)
                ? s.Desig[..^s.Section.Length] : s.Desig;
        static string Prefix(string r) { var m = Regex.Match(r, "^[A-Za-z_]+"); return m.Success ? m.Value.ToUpperInvariant() : "X"; }

        var comps = new List<(string baseRef, Cell cell, List<SchInst> parts)>();
        var sectionGroups = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in insts)
        {
            var br = BaseRef(s);
            bool annotated = !br.Contains('?');
            if (annotated && s.Section.Length > 0)
            {
                var key = br + "|" + s.Cell.Id;
                if (sectionGroups.TryGetValue(key, out int gi) && !comps[gi].parts.Any(p => p.Section.Equals(s.Section, StringComparison.OrdinalIgnoreCase)))
                { comps[gi].parts.Add(s); s.Comp = gi; continue; }
                if (!sectionGroups.ContainsKey(key)) sectionGroups[key] = comps.Count;
            }
            s.Comp = comps.Count;
            comps.Add((br, s.Cell, new List<SchInst> { s }));
        }

        // 고유 RefDes 부여: 주석된 것은 처음 나온 것이 이름 유지, 나머지(? / 중복)는 같은 접두어의 다음 번호
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var maxNum = new Dictionary<string, int>();
        foreach (var c in comps)
        {
            var m = Regex.Match(c.baseRef, "^([A-Za-z_]+)(\\d+)$");
            if (m.Success) { var p = m.Groups[1].Value.ToUpperInvariant(); maxNum[p] = Math.Max(maxNum.GetValueOrDefault(p), int.Parse(m.Groups[2].Value)); }
        }
        var refs = new string[comps.Count];
        int renamedUnannotated = 0, renamedDup = 0;
        var dupExamples = new List<string>();
        for (int i = 0; i < comps.Count; i++)
        {
            var br = comps[i].baseRef;
            if (!br.Contains('?') && used.Add(br)) { refs[i] = br; continue; }
            var p = Prefix(br);
            int n = maxNum.GetValueOrDefault(p) + 1;
            while (used.Contains(p + n)) n++;
            maxNum[p] = n;
            refs[i] = p + n; used.Add(refs[i]);
            if (br.Contains('?')) renamedUnannotated++;
            else { renamedDup++; if (dupExamples.Count < 8) dupExamples.Add(br + "→" + refs[i]); }
        }
        if (renamedUnannotated > 0) res.Warnings.Add($"주석(Annotate)되지 않은 부품 {renamedUnannotated}개('R?' 등)에 RefDes 자동 부여 — OrCAD 에서 Tools ▸ Annotate 후 다시 export 하길 권장");
        if (renamedDup > 0) res.Warnings.Add($"중복 RefDes {renamedDup}개 번호 변경: {string.Join(", ", dupExamples)}{(renamedDup > dupExamples.Count ? " …" : "")}");
        if (skipped > 0) res.Warnings.Add($"그래픽 심볼(타이틀블록 등) {skipped}개 제외");

        // ---------- union-find ----------
        var parent = new Dictionary<string, string>();
        string Find(string a) { while (parent[a] != a) { parent[a] = parent[parent[a]]; a = parent[a]; } return a; }
        void Mk(string a) { if (!parent.ContainsKey(a)) parent[a] = a; }
        void Union(string a, string b) { Mk(a); Mk(b); a = Find(a); b = Find(b); if (a != b) parent[a] = b; }
        var displayName = new Dictionary<string, string>();   // 넷 키 → 표시 이름
        var pinNode = new Dictionary<string, NlNode>();
        string NetKey(string name) { var k = "N:" + name.Trim().ToUpperInvariant(); Mk(k); displayName.TryAdd(k, name.Trim()); return k; }
        string PinKey(SchInst s, string pid)
        {
            var k = "P:" + refs[s.Comp] + ":" + s.PinOf[pid];
            Mk(k); pinNode.TryAdd(k, new NlNode { Ref = refs[s.Comp], Pin = s.PinOf[pid] });
            return k;
        }

        // 컴포넌트 출력 (핀 목록은 물리 핀 번호 합집합)
        for (int i = 0; i < comps.Count; i++)
        {
            var c = comps[i];
            var first = c.parts[0];
            var pins = new List<string>();
            foreach (var s in c.parts) foreach (var pid in s.Cell.PortOrder.Concat(s.PinOf.Keys).Distinct())
                    if (s.PinOf.TryGetValue(pid, out var pn) && !pins.Contains(pn)) pins.Add(pn);
            var fp = c.parts.Select(s => s.Footprint).FirstOrDefault(f => f.Length > 0) ?? "";
            res.Components.Add(new NlComponent { Ref = refs[i], Value = first.Value, Footprint = fp, Cell = c.cell.Name, Pins = pins });
            foreach (var s in c.parts)
                foreach (var kv in s.NetNameOf)
                    if (!s.NoConnect.Contains(kv.Key) && s.PinOf.ContainsKey(kv.Key)) Union(PinKey(s, kv.Key), NetKey(kv.Value));
        }

        // 페이지 넷
        for (int pi = 0; pi < pages.Count; pi++)
        {
            var portName = new Dictionary<string, string>();
            foreach (var pimp in pages[pi].Children("portimplementation"))
            { var n = NameOf(pimp[1]); portName[n.Id] = n.Disp.Length > 0 && n.Disp != n.Id ? n.Disp : DecodeId(n.Id); }
            foreach (var net in pages[pi].Children("net"))
            {
                var nn = NameOf(net[1]);
                var netKey = NetKey(nn.Disp.Length > 0 ? nn.Disp : DecodeId(nn.Id));
                var joined = net.Child("joined");
                if (joined == null) continue;
                foreach (var pr in joined.Children("portref"))
                {
                    var portId = NameOf(pr[1]).Id;
                    var ir = pr.Child("instanceref");
                    if (ir == null)
                    {   // 페이지 포트 (전원 심볼/오프페이지/계층 포트) → 이름으로 전역 연결
                        Union(netKey, NetKey(portName.TryGetValue(portId, out var d) ? d : DecodeId(portId)));
                        continue;
                    }
                    var iid = NameOf(ir[1]).Id;
                    if (!instByKey.TryGetValue((pi, iid), out var s)) continue;   // 그래픽 심볼
                    if (!s.PinOf.ContainsKey(portId)) { s.PinOf[portId] = portId.TrimStart('&'); }
                    if (s.NoConnect.Contains(portId)) continue;
                    Union(netKey, PinKey(s, portId));
                }
            }
        }

        // 페이지 넷에서만 발견된 핀도 부품 핀 목록에 추가
        var compByRef = res.Components.ToDictionary(c => c.Ref, StringComparer.OrdinalIgnoreCase);
        foreach (var nd in pinNode.Values)
            if (compByRef.TryGetValue(nd.Ref, out var cc) && !cc.Pins.Contains(nd.Pin)) cc.Pins.Add(nd.Pin);

        // 넷 생성
        var groups = new Dictionary<string, (List<string> names, List<NlNode> nodes)>();
        foreach (var k in parent.Keys.ToList())
        {
            var r = Find(k);
            if (!groups.TryGetValue(r, out var g)) groups[r] = g = (new List<string>(), new List<NlNode>());
            if (displayName.TryGetValue(k, out var nm)) g.names.Add(nm);
            if (pinNode.TryGetValue(k, out var nd)) g.nodes.Add(nd);
        }
        var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int autoN = 1;
        foreach (var g in groups.Values)
        {
            if (g.nodes.Count < 1) continue;
            // 사람이 붙인 이름(N12345 형식이 아닌 것) 우선, 그다음 짧은 것
            var name = g.names.OrderBy(n => AutoNet.IsMatch(n) ? 1 : 0).ThenBy(n => n.Length).FirstOrDefault() ?? ("NET" + autoN++);
            string bs = name; int c = 1;
            while (usedNames.Contains(name)) name = bs + "_" + (c++);
            usedNames.Add(name);
            res.Nets.Add(new NlNet { Name = name, Nodes = g.nodes });
        }
        // 부품의 모든 핀이 넷에 들어가지 않은 핀은 미연결로 둔다 (단일 핀 넷은 배선 대상 아님)
        return res;
    }
}
