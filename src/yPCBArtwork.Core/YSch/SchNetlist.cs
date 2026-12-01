// ySchCAD 1.7.0 의 Core/Netlist.cs 사본 (회로도 역반영용)
// ySchCAD - 연결 해석 (와이어/핀/라벨/전원 → 넷)
using System.Text.RegularExpressions;

namespace YSch.Core;

public class NetNode
{
    public Sheet Sheet = null!;
    public Part Part = null!;
    public PinDef Pin = null!;
    public int X, Y;
    public string Ref => Part.Ref;
}

public class Net
{
    public string Name = "";
    public bool Named;                       // 라벨/전원으로 이름이 붙은 넷
    public List<NetNode> Nodes = new();
    public List<(Sheet sheet, Wire wire)> Wires = new();
    public List<string> Aliases = new();     // 붙어 있는 다른 이름들
}

public class Connectivity
{
    public List<Net> Nets = new();
    public List<string> Warnings = new();
    public Dictionary<Wire, Net> WireNet = new(ReferenceEqualityComparer.Instance);
    public Dictionary<(Part, PinDef), Net> PinNet = new();
    /// <summary>점 (페이지, x, y) 의 넷 (와이어 끝/핀/라벨 위치)</summary>
    public Dictionary<(Sheet, int, int), Net> PointNet = new();
    public Net? NetOf(Part p, PinDef pin) => PinNet.GetValueOrDefault((p, pin));
}

public static class Netlister
{
    class UF
    {
        readonly List<int> p = new();
        public int New() { p.Add(p.Count); return p.Count - 1; }
        public int Find(int a) { while (p[a] != a) { p[a] = p[p[a]]; a = p[a]; } return a; }
        public void Union(int a, int b) { a = Find(a); b = Find(b); if (a != b) p[a] = b; }
    }

    public static Connectivity Build(Schematic sch)
    {
        var res = new Connectivity();
        var uf = new UF();
        var global = new Dictionary<string, int>();
        var globalKind = new Dictionary<int, (string name, int prio)>();   // uf 노드 → 이름(우선순위: 전원 0, 라벨 1, 오프페이지 2, 숨은핀 3)
        int G(string name, int prio, string? key = null)
        {
            key ??= name;
            if (!global.TryGetValue(key, out var id)) { id = uf.New(); global[key] = id; }
            if (!globalKind.TryGetValue(id, out var k) || prio < k.prio) globalKind[id] = (name, prio);
            return id;
        }
        // 계층: 블록이 가리키는 페이지의 포트는 "페이지/이름" 으로만 블록 핀과 연결
        var blockPages = new HashSet<string>(sch.Sheets.SelectMany(s => s.Blocks).Select(b => b.Page), StringComparer.OrdinalIgnoreCase);
        static string HKey(string page, string name) => "\u0001" + page.ToUpperInvariant() + "/" + name;

        var pinNodes = new List<(int id, NetNode node)>();
        var wireNodes = new List<(int id, Sheet s, Wire w)>();
        var pointIds = new Dictionary<(Sheet, int, int), int>();

        foreach (var sh in sch.Sheets)
        {
            var pts = new Dictionary<(int, int), int>();
            int P(int x, int y)
            {
                if (!pts.TryGetValue((x, y), out var id)) { id = uf.New(); pts[(x, y)] = id; pointIds[(sh, x, y)] = id; }
                return id;
            }
            // 와이어: 두 끝점 연결
            var wires = sh.Wires.Where(w => !w.IsPoint).ToList();
            // 십자 교차점(끝점 4개, 접점 없음): 가로 두 선과 세로 두 선은 서로 연결하지 않음
            var crossV = new Dictionary<(int, int), int>();
            var crosses = Crossings(sch, sh);
            int Pw(Wire w, int x, int y)
            {
                if (w.X1 != w.X2 || !crosses.Contains((x, y))) return P(x, y);
                if (!crossV.TryGetValue((x, y), out var id)) crossV[(x, y)] = id = uf.New();
                return id;
            }
            var wid = new Dictionary<Wire, int>();
            foreach (var w in wires) { int a = Pw(w, w.X1, w.Y1), b = Pw(w, w.X2, w.Y2); uf.Union(a, b); wireNodes.Add((a, sh, w)); wid[w] = a; }
            // 연결점 후보
            var attach = new List<(int x, int y)>();
            foreach (var w in wires) { attach.Add((w.X1, w.Y1)); attach.Add((w.X2, w.Y2)); }
            foreach (var p in sh.Parts)
            {
                var sym = sch.Sym(p.Symbol);
                if (sym == null) { res.Warnings.Add($"{p.Ref}: 심볼 '{p.Symbol}' 없음"); continue; }
                var xf = p.Xf;
                foreach (var pin in sym.Pins)
                {
                    var q = xf.Pt(pin.X, pin.Y);
                    int id;
                    if (pin.Hidden) { id = uf.New(); uf.Union(id, G(pin.Name, 3)); }
                    else { id = P(q.x, q.y); attach.Add(q); }
                    pinNodes.Add((id, new NetNode { Sheet = sh, Part = p, Pin = pin, X = q.x, Y = q.y }));
                }
            }
            foreach (var l in sh.Labels) { uf.Union(P(l.X, l.Y), G(l.Name, 1)); attach.Add((l.X, l.Y)); }
            foreach (var pw in sh.Powers) { uf.Union(P(pw.X, pw.Y), G(pw.Name, 0)); attach.Add((pw.X, pw.Y)); }
            foreach (var o in sh.OffPages) { uf.Union(P(o.X, o.Y), G(o.Name, 2)); attach.Add((o.X, o.Y)); }
            foreach (var hp in sh.Ports)
            {
                int gid = blockPages.Contains(sh.Name) ? G(hp.Name, 2, HKey(sh.Name, hp.Name)) : G(hp.Name, 2);
                uf.Union(P(hp.X, hp.Y), gid); attach.Add((hp.X, hp.Y));
            }
            foreach (var b in sh.Blocks)
                foreach (var bp in b.Pins)
                {
                    var q = b.PinPt(bp);
                    uf.Union(P(q.x, q.y), G(bp.Name, 2, HKey(b.Page, bp.Name))); attach.Add(q);
                }
            foreach (var j in sh.Junctions) { P(j.X, j.Y); attach.Add((j.X, j.Y)); }

            // 연결점이 와이어 중간에 있으면 그 와이어와 연결 (T 접속). 교차만 하는 와이어는 연결하지 않음.
            // 일직선 와이어 두 개가 이어진 점(다른 것 없음)은 그냥 한 줄이므로, 그 점을 지나가는 와이어와는 연결하지 않음
            var through = StraightJoints(wires, attach.Skip(wires.Count * 2));
            through.UnionWith(crosses);
            var hz = wires.Where(w => w.Y1 == w.Y2).GroupBy(w => w.Y1).ToDictionary(g => g.Key, g => g.ToList());
            var vt = wires.Where(w => w.X1 == w.X2).GroupBy(w => w.X1).ToDictionary(g => g.Key, g => g.ToList());
            var diag = wires.Where(w => w.X1 != w.X2 && w.Y1 != w.Y2).ToList();
            foreach (var (x, y) in attach.Distinct())
            {
                if (through.Contains((x, y))) continue;
                int id = P(x, y);
                if (hz.TryGetValue(y, out var hl)) foreach (var w in hl) if (w.OnSegment(x, y)) uf.Union(id, wid[w]);
                if (vt.TryGetValue(x, out var vl)) foreach (var w in vl) if (w.OnSegment(x, y)) uf.Union(id, wid[w]);
                foreach (var w in diag) if (w.OnSegment(x, y)) uf.Union(id, wid[w]);
            }
        }

        // ---------- 그룹 → 넷 ----------
        var groups = new Dictionary<int, Net>();
        Net GroupNet(int id)
        {
            int r = uf.Find(id);
            if (!groups.TryGetValue(r, out var n)) groups[r] = n = new Net();
            return n;
        }
        foreach (var (id, node) in pinNodes) { var n = GroupNet(id); n.Nodes.Add(node); res.PinNet[(node.Part, node.Pin)] = n; }
        foreach (var (id, s, w) in wireNodes) { var n = GroupNet(id); n.Wires.Add((s, w)); res.WireNet[w] = n; }
        foreach (var kv in pointIds) res.PointNet[kv.Key] = GroupNet(kv.Value);

        // 이름: 그룹 안의 전역 이름 중 우선순위가 가장 높은 것
        var names = new Dictionary<int, List<(string name, int prio)>>();
        foreach (var kv in globalKind)
        {
            int r = uf.Find(kv.Key);
            if (!names.TryGetValue(r, out var l)) names[r] = l = new();
            l.Add(kv.Value);
        }
        foreach (var (r, n) in groups)
        {
            if (!names.TryGetValue(r, out var l)) continue;
            var best = l.OrderBy(t => t.prio).ThenBy(t => t.name, StringComparer.Ordinal).ToList();
            n.Name = best[0].name; n.Named = true;
            n.Aliases = best.Skip(1).Select(t => t.name).Distinct().Where(a => a != n.Name).ToList();
            // 숨은 전원핀 이름은 충돌로 보지 않음
            var conflict = best.Where(t => t.prio < 3).Select(t => t.name).Distinct().ToList();
            if (conflict.Count > 1 && n.Nodes.Count > 0) res.Warnings.Add($"넷 이름 여러 개가 한 넷에 연결됨: {string.Join(", ", conflict)} → '{n.Name}' 사용");
        }
        // 계층 블록으로 나뉜 같은 이름의 넷은 뒤에 _2, _3 … 을 붙여 구분
        var usedNm = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var n in groups.Values.Where(n => n.Named).OrderBy(n => -n.Nodes.Count))
        {
            var b = n.Name; int k = 2;
            while (!usedNm.Add(n.Name)) n.Name = b + "_" + k++;
        }
        // 이름 없는 넷: N00001 … (첫 핀의 RefDes 순서로 번호)
        int seq = 1;
        foreach (var n in groups.Values.Where(n => !n.Named && n.Nodes.Count > 0)
                     .OrderBy(n => n.Nodes.Select(d => NatKey(d.Ref) + ":" + NatKey(d.Pin.Number)).Min(), StringComparer.Ordinal))
            n.Name = $"N{seq++:00000}";
        foreach (var n in groups.Values.Where(n => n.Name == "")) n.Name = $"N{seq++:00000}";
        foreach (var n in groups.Values)
            n.Nodes = n.Nodes.OrderBy(d => NatKey(d.Ref), StringComparer.Ordinal).ThenBy(d => NatKey(d.Pin.Number), StringComparer.Ordinal).ToList();
        res.Nets = groups.Values.OrderBy(n => n.Named ? 0 : 1).ThenBy(n => NatKey(n.Name), StringComparer.Ordinal).ToList();
        return res;
    }

    /// <summary>자연 정렬 키: 숫자를 10자리로 채움 (R2 &lt; R10)</summary>
    public static string NatKey(string s) => Regex.Replace(s ?? "", "\\d+", m => m.Value.PadLeft(10, '0'));

    /// <summary>
    /// 와이어 끝이 정확히 두 개, 같은 방향 일직선으로 반대쪽에서 만나고 핀·라벨·접점 등 다른 것은 없는 점.
    /// 이런 점은 한 줄의 이음매일 뿐이라 다른 와이어가 그 위를 지나가도 연결(접점)이 아님
    /// </summary>
    /// <summary>십자 교차점: 와이어 끝 4개가 상하좌우로 만나고, 핀·라벨·접점 등 다른 것이 없는 점. 연결하지 않음 (접점 J 를 찍으면 연결).</summary>
    public static HashSet<(int, int)> Crossings(Schematic sch, Sheet sh)
    {
        var dirs = new Dictionary<(int, int), List<(int, int)>>();
        foreach (var w in sh.Wires)
        {
            if (w.IsPoint || (w.X1 != w.X2 && w.Y1 != w.Y2)) continue;
            void E(int x, int y, int ox, int oy) { if (!dirs.TryGetValue((x, y), out var l)) dirs[(x, y)] = l = new(); l.Add((Math.Sign(ox - x), Math.Sign(oy - y))); }
            E(w.X1, w.Y1, w.X2, w.Y2); E(w.X2, w.Y2, w.X1, w.Y1);
        }
        var res = new HashSet<(int, int)>();
        foreach (var (pt, d) in dirs) if (d.Count == 4 && d.Distinct().Count() == 4) res.Add(pt);
        if (res.Count == 0) return res;
        // 다른 연결 객체가 있는 점은 교차가 아님
        foreach (var p in sh.Parts) foreach (var (pin, x, y) in sch.PinsOf(p)) if (!pin.Hidden) res.Remove((x, y));
        foreach (var l in sh.Labels) res.Remove((l.X, l.Y));
        foreach (var l in sh.Powers) res.Remove((l.X, l.Y));
        foreach (var l in sh.OffPages) res.Remove((l.X, l.Y));
        foreach (var l in sh.Ports) res.Remove((l.X, l.Y));
        foreach (var b in sh.Blocks) foreach (var bp in b.Pins) res.Remove(b.PinPt(bp));
        foreach (var j in sh.Junctions) res.Remove((j.X, j.Y));
        // 다른 와이어 끝/점이 이 점의 와이어 중간에 붙는 경우는 그대로 (드묾)
        return res;
    }

    public static HashSet<(int, int)> StraightJoints(IEnumerable<Wire> wires, IEnumerable<(int x, int y)> others)
    {
        var ends = new Dictionary<(int, int), List<(int dx, int dy)>>();
        void E(int x, int y, int ox, int oy)
        {
            if (!ends.TryGetValue((x, y), out var l)) ends[(x, y)] = l = new();
            l.Add((Math.Sign(ox - x), Math.Sign(oy - y)));
        }
        foreach (var w in wires) { if (w.IsPoint) continue; E(w.X1, w.Y1, w.X2, w.Y2); E(w.X2, w.Y2, w.X1, w.Y1); }
        var other = others.ToHashSet();
        var res = new HashSet<(int, int)>();
        foreach (var (pt, d) in ends)
            if (d.Count == 2 && !other.Contains(pt) && (d[0].dx == 0 || d[0].dy == 0) && d[0].dx == -d[1].dx && d[0].dy == -d[1].dy)
                res.Add(pt);
        return res;
    }

    /// <summary>접점 표시 위치: 와이어 끝/핀이 3개 이상 만나는 점, 와이어 중간에 다른 끝점이 붙은 점, 수동 접점</summary>
    public static List<(int x, int y)> JunctionDots(Schematic sch, Sheet sh)
    {
        var cnt = new Dictionary<(int, int), int>();
        void Add((int, int) p, int k = 1) => cnt[p] = cnt.GetValueOrDefault(p) + k;
        var wires = sh.Wires.Where(w => !w.IsPoint).ToList();
        foreach (var w in wires) { Add((w.X1, w.Y1)); Add((w.X2, w.Y2)); }
        foreach (var p in sh.Parts)
            foreach (var (pin, x, y) in sch.PinsOf(p)) if (!pin.Hidden) Add((x, y));
        var others = sh.Parts.SelectMany(p => sch.PinsOf(p).Where(t => !t.pin.Hidden).Select(t => (t.x, t.y)))
            .Concat(sh.Labels.Select(l => (l.X, l.Y))).Concat(sh.Powers.Select(l => (l.X, l.Y))).Concat(sh.OffPages.Select(l => (l.X, l.Y)))
            .Concat(sh.Ports.Select(l => (l.X, l.Y))).Concat(sh.Blocks.SelectMany(b => b.Pins.Select(b.PinPt))).Concat(sh.Junctions.Select(j => (j.X, j.Y)));
        var through = StraightJoints(wires, others);
        var crosses = Crossings(sch, sh);
        through.UnionWith(crosses);
        var keys = cnt.Keys.Where(k => !through.Contains(k)).ToList();
        foreach (var k in keys)
            foreach (var w in wires)
            {
                if ((w.X1, w.Y1) == k || (w.X2, w.Y2) == k) continue;
                if (w.OnSegment(k.Item1, k.Item2)) Add(k, 2);
            }
        var res = cnt.Where(kv => kv.Value >= 3 && !crosses.Contains(kv.Key)).Select(kv => kv.Key).ToList();
        foreach (var j in sh.Junctions) if (!res.Contains((j.X, j.Y))) res.Add((j.X, j.Y));
        return res;
    }
}
