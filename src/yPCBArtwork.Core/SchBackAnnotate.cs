// yPCBArtwork - 회로도 역반영: PCB 에서 바꾼 핀 스왑·채널 스왑·풋프린트를 ySchCAD 회로도(.ysch)에 옮겨 새 파일로 저장
//
//  · 풋프린트: 부품의 "Footprint" 를 PCB 의 풋프린트 이름으로 바꿈
//  · 핀 스왑: 회로도 넷과 PCB 넷을 비교해, 같은 부품 안에서 핀끼리 넷이 맞바뀐 것(순환 포함)을 찾음.
//    배선은 그대로 두고 그 자리의 핀 번호·이름을 맞바꾼 부품 전용 심볼("심볼~U5")을 설계 캐시에 넣음.
//    → 회로도 그림은 그대로, 넷리스트는 PCB 와 같아짐 (OrCAD 의 핀 스왑 역반영과 같은 방식)
//  · 그렇게 옮길 수 없는 변경(다른 부품 핀과 바꿈, 핀 하나의 넷만 바꿈 등)은 목록과 회로도 위 빨간 메모로 알려 줌
//  · 원본 JSON 을 그대로 두고 필요한 곳만 고치므로 ySchCAD 의 다른 내용은 바뀌지 않음.
//    이미 반영한 회로도에 다시 해도 바뀌는 것이 없음 (현재 회로도 연결과 PCB 를 비교하므로)
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using S = YSch.Core;

namespace YPcb.Core;

public static class SchBackAnnotate
{
    public const string VariantMark = "~";
    public const string NotePrefix = "PCB 변경 확인";

    public class Result
    {
        public List<string> Footprints = new();
        public List<string> PinSwaps = new();
        public List<string> Unresolved = new();
        public List<string> Warnings = new();
        public int SwappedPins, VariantSymbols, Notes;
        public string Json = "";
        public bool Any => Footprints.Count > 0 || SwappedPins > 0 || Unresolved.Count > 0;
        public IEnumerable<string> Lines()
        {
            if (!Any) yield return "회로도와 PCB 가 같습니다. 옮길 변경이 없습니다.";
            foreach (var s in Footprints) yield return "풋프린트  " + s;
            foreach (var s in PinSwaps) yield return "핀 스왑  " + s;
            foreach (var s in Unresolved) yield return "직접 고칠 것  " + s;
            foreach (var s in Warnings) yield return "참고  " + s;
        }
    }

    // 회로도 핀 한 자리 (페이지·부품·핀 순번)
    record Loc(int Sheet, int PartIdx, S.Part Part, int PinIdx, S.PinDef Pin);

    /// <summary>회로도(.ysch 내용)와 보드를 비교해 바꾼 회로도 JSON 을 만듦</summary>
    public static Result Run(Board b, string yschText)
    {
        var res = new Result();
        var sch = S.SchIO.Deserialize(yschText);
        var root = JsonNode.Parse(yschText)!.AsObject();
        var con = S.Netlister.Build(sch);

        var comps = new Dictionary<string, Component>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in b.Components.Where(c => !c.BoardOnly)) comps.TryAdd(c.Ref, c);

        // 회로도 핀 자리: Ref → 핀 번호 → 자리들
        var locs = new Dictionary<string, Dictionary<string, List<Loc>>>(StringComparer.OrdinalIgnoreCase);
        for (int si = 0; si < sch.Sheets.Count; si++)
            for (int pi = 0; pi < sch.Sheets[si].Parts.Count; pi++)
            {
                var p = sch.Sheets[si].Parts[pi];
                if (p.Ref.Length == 0 || p.Ref.Contains('?')) continue;
                var sym = sch.Sym(p.Symbol);
                if (sym == null) continue;
                if (!locs.TryGetValue(p.Ref, out var byPin)) locs[p.Ref] = byPin = new(StringComparer.OrdinalIgnoreCase);
                for (int k = 0; k < sym.Pins.Count; k++)
                {
                    var pin = sym.Pins[k];
                    if (!byPin.TryGetValue(pin.Number, out var l)) byPin[pin.Number] = l = new();
                    l.Add(new Loc(si, pi, p, k, pin));
                }
            }

        // 회로도 넷 (EDIF 로 나가는 넷만: 이름 없는 핀 하나짜리는 연결 없음)
        S.Net? SchNet(Loc l)
        {
            var n = con.NetOf(l.Part, l.Pin);
            return n == null || (n.Nodes.Count <= 1 && !n.Named) ? null : n;
        }
        string? PcbNet(Component c, string pin) => c.PinNet.TryGetValue(pin, out var id) && id != 0 ? b.NetName(id) : null;

        // ---- 회로도 넷 → PCB 넷 대응: 같은 이름 먼저, 그다음 겹치는 핀이 가장 많은 것 ----
        var count = new Dictionary<(S.Net, string), int>();
        foreach (var (rf, byPin) in locs)
        {
            if (!comps.TryGetValue(rf, out var c)) continue;
            foreach (var (num, l) in byPin)
            {
                var sn = SchNet(l[0]); var pn = PcbNet(c, num);
                if (sn == null || pn == null) continue;
                count[(sn, pn)] = count.GetValueOrDefault((sn, pn)) + 1;
            }
        }
        var map = new Dictionary<S.Net, string>();
        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (var ((sn, pn), _) in count.Where(kv => kv.Key.Item1.Name == kv.Key.Item2))
            if (!map.ContainsKey(sn) && used.Add(pn)) map[sn] = pn;
        foreach (var ((sn, pn), _) in count.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key.Item1.Name, StringComparer.Ordinal))
            if (!map.ContainsKey(sn) && used.Add(pn)) map[sn] = pn;

        // 회로도 넷이 PCB 에서 무엇이어야 하는가 (null = 연결 없음, "\u0001" = 대응 넷 없음)
        string? Expected(Loc l)
        {
            var sn = SchNet(l);
            if (sn == null) return null;
            return map.TryGetValue(sn, out var pn) ? pn : "\u0001" + sn.Name;
        }
        static string Show(string? n) => n == null ? "(연결 없음)" : n.StartsWith('\u0001') ? n[1..] : n;

        // ---- 부품마다: 바뀐 핀 찾기 → 같은 부품 안에서 맞바뀐 고리(순환)는 핀 번호·이름 바꾸기 ----
        var newIdent = new Dictionary<(int sheet, int part), Dictionary<int, S.PinDef>>();   // 자리 → 새 핀 정체
        var notes = new Dictionary<(int sheet, int part), List<string>>();
        foreach (var (rf, byPin) in locs.OrderBy(kv => S.Netlister.NatKey(kv.Key), StringComparer.Ordinal))
        {
            if (!comps.TryGetValue(rf, out var c)) continue;
            var changed = new List<(string num, Loc loc, string? exp, string? act)>();
            foreach (var (num, l) in byPin)
            {
                var exp = Expected(l[0]); var act = PcbNet(c, num);
                if (exp != null && exp.StartsWith('\u0001') && act == null) continue;   // 회로도에만 있는 넷 → 같다고 봄
                if (exp == act) continue;
                if (!c.Pins.Contains(num, StringComparer.OrdinalIgnoreCase) && act == null) continue;   // PCB 부품에 없는 핀
                changed.Add((num, l[0], exp, act));
            }
            if (changed.Count == 0) continue;
            // 바꿀 수 있는 핀: 회로도에 보이는 자리가 하나뿐인 핀
            bool Swappable(string num) => byPin[num].Count == 1 && !byPin[num][0].Pin.Hidden;
            var cand = changed.Where(t => Swappable(t.num)).ToList();
            // 핀 p (PCB 넷 act) 의 정체를 회로도 넷이 act 인 자리 q 로 옮김
            var target = new Dictionary<string, string>();   // p → q
            var taken = new HashSet<string>();
            foreach (var p in cand.OrderBy(t => S.Netlister.NatKey(t.num), StringComparer.Ordinal))
            {
                var q = cand.Where(t => !taken.Contains(t.num) && t.exp == p.act)
                            .OrderBy(t => t.num == p.num ? 1 : 0).ThenBy(t => S.Netlister.NatKey(t.num), StringComparer.Ordinal).FirstOrDefault();
                if (q.num == null) continue;
                target[p.num] = q.num; taken.Add(q.num);
            }
            // 닫힌 고리만 반영 (p→q→…→p)
            var done = new HashSet<string>();
            foreach (var start in target.Keys.ToList())
            {
                if (done.Contains(start)) continue;
                var cyc = new List<string>(); var cur = start;
                while (target.TryGetValue(cur, out var nx) && !cyc.Contains(cur)) { cyc.Add(cur); cur = nx; }
                if (cur != start || cyc.Count < 2) continue;
                foreach (var p in cyc)
                {
                    var q = byPin[target[p]][0]; var src = byPin[p][0].Pin;
                    var key = (q.Sheet, q.PartIdx);
                    if (!newIdent.TryGetValue(key, out var d)) newIdent[key] = d = new();
                    d[q.PinIdx] = src;
                    done.Add(p);
                }
                res.PinSwaps.Add($"{rf}: " + string.Join(" → ", cyc.Select(p => $"{p}({byPin[p][0].Pin.Name})")) + $" 자리 맞바꿈  [{string.Join(", ", cyc.Select(p => p + "=" + Show(PcbNet(c, p))))}]");
                res.SwappedPins += cyc.Count;
            }
            foreach (var t in changed.Where(t => !done.Contains(t.num)))
            {
                var nm = t.loc.Pin.Name.Length > 0 && t.loc.Pin.Name != t.num ? $"({t.loc.Pin.Name})" : "";
                res.Unresolved.Add($"{rf}.{t.num}{nm}: 회로도 {Show(t.exp)} → PCB {Show(t.act)}");
                var key = (t.loc.Sheet, t.loc.PartIdx);
                if (!notes.TryGetValue(key, out var nl)) notes[key] = nl = new();
                nl.Add($"{t.num}{nm}→{Show(t.act)}");
            }
        }

        var sheets = root["Sheets"]!.AsArray();
        var cache = root["Cache"] as JsonObject ?? (JsonObject)(root["Cache"] = new JsonObject());

        // ---- 핀 정체를 바꾼 부품 전용 심볼 ----
        foreach (var ((si, pi), ident) in newIdent)
        {
            var part = sch.Sheets[si].Parts[pi];
            var sym = sch.Sym(part.Symbol)!;
            var pins = sym.Pins.Select((p, k) => ident.TryGetValue(k, out var np) ? np : p).ToList();
            string baseName = part.Symbol;
            var suffix = VariantMark + part.Ref;
            if (baseName.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) baseName = baseName[..^suffix.Length];
            var pnode = sheets[si]!["Parts"]![pi]!;
            // 원래 심볼과 같아지면(스왑을 되돌린 경우) 원래 심볼로
            if (baseName != part.Symbol && sch.Sym(baseName) is { } orig && orig.Pins.Count == pins.Count &&
                pins.Select((p, k) => Same(p, orig.Pins[k])).All(x => x))
            {
                pnode["Symbol"] = baseName;
                continue;
            }
            var vname = baseName + suffix;
            var node = cache[part.Symbol]!.DeepClone().AsObject();
            node["Name"] = vname;
            var desc = node["Description"]?.GetValue<string>() ?? "";
            if (!desc.Contains("PCB 핀 스왑")) node["Description"] = (desc.Length > 0 ? desc + " " : "") + $"({part.Ref} 전용: PCB 핀 스왑 반영)";
            var pa = node["Pins"]!.AsArray();
            foreach (var (k, np) in ident)
            {
                var pn = pa[k]!.AsObject();
                pn["Number"] = np.Number; pn["Name"] = np.Name; pn["Type"] = np.Type.ToString();
                pn["Dot"] = np.Dot; pn["Clock"] = np.Clock;
            }
            cache[vname] = node;
            pnode["Symbol"] = vname;
            res.VariantSymbols++;
        }

        // ---- 풋프린트 ----
        var fpDone = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int si = 0; si < sch.Sheets.Count; si++)
            for (int pi = 0; pi < sch.Sheets[si].Parts.Count; pi++)
            {
                var p = sch.Sheets[si].Parts[pi];
                if (!comps.TryGetValue(p.Ref, out var c) || string.IsNullOrWhiteSpace(c.FpName)) continue;
                if (string.Equals(p.Footprint.Trim(), c.FpName.Trim(), StringComparison.OrdinalIgnoreCase)) continue;
                if (c.FpName.EndsWith("_GBR", StringComparison.Ordinal))
                {
                    if (fpDone.Add(p.Ref)) res.Warnings.Add($"{p.Ref}: 풋프린트 {c.FpName} 는 거버에서 만든 것(프로젝트에만 있음)이라 회로도에 옮기지 않음");
                    continue;
                }
                sheets[si]!["Parts"]![pi]!["Footprint"] = c.FpName;
                if (fpDone.Add(p.Ref)) res.Footprints.Add($"{p.Ref}: {(p.Footprint.Length > 0 ? p.Footprint : "(없음)")} → {c.FpName}");
            }

        // ---- 옮기지 못한 변경: 부품 옆에 빨간 메모 ----
        foreach (var ((si, pi), list) in notes)
        {
            var p = sch.Sheets[si].Parts[pi];
            var sym = sch.Sym(p.Symbol)!;
            var lb = sym.Bounds();
            var xf = p.Xf;
            var cs = new[] { xf.Pt(lb.X1, lb.Y1), xf.Pt(lb.X2, lb.Y1), xf.Pt(lb.X1, lb.Y2), xf.Pt(lb.X2, lb.Y2) };
            int nx = cs.Min(c => c.x), ny = cs.Max(c => c.y);
            var texts = sheets[si]!["Texts"] as JsonArray ?? (JsonArray)(sheets[si]!["Texts"] = new JsonArray());
            var msg = $"{NotePrefix} {sch.RefText(p)}: " + string.Join(", ", list);
            // 같은 메모가 이미 있으면 다시 넣지 않음
            if (texts.Any(t => t?["Text"]?.GetValue<string>() == msg)) continue;
            texts.Add(new JsonObject { ["Text"] = msg, ["X"] = nx, ["Y"] = ny + 15, ["Size"] = 8, ["Color"] = unchecked((int)0xFFE00000) });
            res.Notes++;
        }

        // 회로도에만 / PCB 에만 있는 부품
        var onlySch = locs.Keys.Where(r => !comps.ContainsKey(r)).OrderBy(S.Netlister.NatKey, StringComparer.Ordinal).ToList();
        var onlyPcb = comps.Keys.Where(r => !locs.ContainsKey(r)).OrderBy(S.Netlister.NatKey, StringComparer.Ordinal).ToList();
        if (onlySch.Count > 0) res.Warnings.Add($"회로도에만 있는 부품 {onlySch.Count}개: {string.Join(", ", onlySch.Take(20))}{(onlySch.Count > 20 ? " …" : "")}");
        if (onlyPcb.Count > 0) res.Warnings.Add($"PCB 에만 있는 부품 {onlyPcb.Count}개: {string.Join(", ", onlyPcb.Take(20))}{(onlyPcb.Count > 20 ? " …" : "")}");

        res.Json = root.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        return res;
    }

    static bool Same(S.PinDef a, S.PinDef b) => a.Number == b.Number && a.Name == b.Name && a.Type == b.Type && a.Dot == b.Dot && a.Clock == b.Clock;

    /// <summary>프로젝트·EDF 이름으로 짝이 되는 .ysch 찾기 (같은 폴더, 같은 이름)</summary>
    public static string? GuessSchPath(params string?[] paths)
    {
        foreach (var p in paths)
        {
            if (string.IsNullOrEmpty(p)) continue;
            try
            {
                var y = Path.ChangeExtension(p, ".ysch");
                if (File.Exists(y)) return y;
            }
            catch { }
        }
        return null;
    }
}
