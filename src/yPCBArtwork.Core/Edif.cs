// yPCBArtwork - EDIF 2.0.0 netlist 파서 (OrCAD Capture "EDIF 2 0 0" export)
using System.Text;
using System.Text.RegularExpressions;

namespace YPcb.Core;

public class NlComponent { public string Ref = "", Value = "", Footprint = "", Cell = ""; public List<string> Pins = new(); }
public class NlNode { public string Ref = "", Pin = ""; }
public class NlNet { public string Name = ""; public List<NlNode> Nodes = new(); }
public class Netlist
{
    public string Design = "design";
    public List<NlComponent> Components = new();
    public List<NlNet> Nets = new();
    public List<string> Warnings = new();
}

/// <summary>S-expression 노드: Atom(식별자) / Str(따옴표 문자열) / List</summary>
public class SNode
{
    public string? Atom, Str;
    public List<SNode>? List;
    public string? Keyword => List != null && List.Count > 0 && List[0].Atom != null ? List[0].Atom!.ToLowerInvariant() : null;
    public IEnumerable<SNode> Children(string kw) => List == null ? Enumerable.Empty<SNode>() : List.Skip(1).Where(c => c.Keyword == kw);
    public SNode? Child(string kw) => Children(kw).FirstOrDefault();
    public SNode? this[int i] => List != null && i < List.Count ? List[i] : null;
}

public static partial class Edif
{
    public static List<SNode> ParseSexpr(string text)
    {
        var root = new SNode { List = new List<SNode>() };
        var stack = new Stack<SNode>(); stack.Push(root);
        int i = 0, n = text.Length;
        while (i < n)
        {
            char c = text[i];
            if (c == '(') { var l = new SNode { List = new List<SNode>() }; stack.Peek().List!.Add(l); stack.Push(l); i++; }
            else if (c == ')') { if (stack.Count > 1) stack.Pop(); i++; }
            else if (c == '"')
            {
                int j = i + 1; var sb = new StringBuilder();
                // cap2edi 등은 80컬럼에서 문자열 중간도 줄바꿈 → 문자열 안의 CR/LF 는 버림
                while (j < n && text[j] != '"') { if (text[j] != '\r' && text[j] != '\n') sb.Append(text[j]); j++; }
                var s = Regex.Replace(sb.ToString(), "%(\\d+)%", m => ((char)int.Parse(m.Groups[1].Value)).ToString());
                stack.Peek().List!.Add(new SNode { Str = s });
                i = j + 1;
            }
            else if (c <= ' ') i++;
            else
            {
                int k = i;
                while (k < n && text[k] > ' ' && text[k] != '(' && text[k] != ')' && text[k] != '"') k++;
                stack.Peek().List!.Add(new SNode { Atom = text.Substring(i, k - i) });
                i = k;
            }
        }
        return root.List!;
    }

    record Name(string Id, string Disp);

    // nameDef: 식별자 또는 (rename id "표시이름") 또는 (array ...)
    static Name NameOf(SNode? node)
    {
        if (node == null) return new Name("", "");
        if (node.Atom != null) return new Name(node.Atom, node.Atom.TrimStart('&'));
        if (node.Str != null) return new Name(node.Str, node.Str);
        var k = node.Keyword;
        if (k == "rename")
        {
            var id = NameOf(node[1]).Id;
            var d = node[2];
            // (rename id (stringDisplay "표시이름" (display ...))) — OrCAD 넷 별칭은 이렇게 온다
            string disp = d?.Str ?? d?.Atom ?? (d?.Keyword == "stringdisplay" ? FirstStr(d) : null) ?? id;
            return new Name(id, disp);
        }
        if (k == "name" || k == "array") return NameOf(node[1]);
        return new Name("", "");
    }

    static string PropValue(SNode prop)
    {
        for (int i = 2; i < (prop.List?.Count ?? 0); i++)
        {
            var p = prop.List![i];
            var k = p.Keyword;
            if (k is "string" or "integer" or "number" or "boolean")
            {
                var v = p[1];
                if (v?.List != null) v = v[1];
                return v?.Str ?? v?.Atom ?? "";
            }
        }
        return "";
    }

    /// <summary>노드 안의 첫 번째 문자열 (stringDisplay 등으로 감싸진 값 포함)</summary>
    static string? FirstStr(SNode? n)
    {
        if (n == null) return null;
        if (n.Str != null) return n.Str;
        if (n.List == null) return null;
        for (int i = 1; i < n.List.Count; i++) { var v = FirstStr(n.List[i]); if (v != null) return v; }
        return null;
    }

    /// <summary>EDIF 식별자 디코딩: &amp; 제거, _NN_ → 문자 (예: &amp;3_46_3V → 3.3V)</summary>
    static string DecodeId(string id) =>
        Regex.Replace(id.TrimStart('&'), @"_(\d+)_", m => ((char)int.Parse(m.Groups[1].Value)).ToString());

    static string Norm(string s) => Regex.Replace(s.ToUpperInvariant(), "[\\s_]+", "_");

    static Dictionary<string, string> PropsOf(SNode node)
    {
        var props = new Dictionary<string, string>();
        foreach (var p in node.Children("property"))
        {
            var nm = NameOf(p[1]); var v = PropValue(p);
            props[Norm(nm.Disp)] = v;
            props[Norm(nm.Id)] = v;
        }
        return props;
    }

    class Cell
    {
        public string Lib = "", Id = "", Name = "";
        public Dictionary<string, string> Ports = new();
        public Dictionary<string, string> PortPin = new();   // 포트 id → 물리 핀 번호 (port 의 designator)
        public List<string> PortOrder = new();
        public SNode? Contents;
        public Dictionary<string, string> Props = new();
    }

    class Inst { public Cell? Cell; public string Path = ""; public bool Leaf; public string Ref = ""; }

    static string? Get(Dictionary<string, string> d, params string[] keys)
    {
        foreach (var k in keys) if (d.TryGetValue(k, out var v) && !string.IsNullOrEmpty(v)) return v;
        return null;
    }

    /// <summary>EDIF 파일 읽기: UTF-8 이 아니면 CP949(한글 Windows) 로 읽음</summary>
    public static string ReadFile(string path)
    {
        var bytes = File.ReadAllBytes(path);
        try { return new UTF8Encoding(false, true).GetString(bytes); }
        catch (DecoderFallbackException)
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding(949).GetString(bytes);
        }
    }

    public static Netlist Parse(string text)
    {
        var res = new Netlist();
        var tree = ParseSexpr(text);
        var edif = tree.FirstOrDefault(t => t.Keyword == "edif") ?? throw new InvalidDataException("EDIF 파일이 아닙니다 (edif 루트 없음)");

        var cells = new Dictionary<string, Cell>();
        var firstByName = new Dictionary<string, Cell>();
        foreach (var lib in edif.Children("library").Concat(edif.Children("external")))
        {
            var libName = NameOf(lib[1]).Id;
            foreach (var cell in lib.Children("cell"))
            {
                var cn = NameOf(cell[1]);
                var rec = new Cell { Lib = libName, Id = cn.Id, Name = cn.Disp };
                foreach (var view in cell.Children("view"))
                {
                    var iface = view.Child("interface");
                    if (iface != null)
                    {
                        foreach (var port in iface.Children("port"))
                        {
                            var pn = NameOf(port[1]);
                            if (!rec.Ports.ContainsKey(pn.Id)) rec.PortOrder.Add(pn.Id);
                            rec.Ports[pn.Id] = pn.Disp;
                            var pin = FirstStr(port.Child("designator"));
                            if (!string.IsNullOrWhiteSpace(pin)) rec.PortPin[pn.Id] = pin.Trim();
                        }
                        foreach (var kv in PropsOf(iface)) rec.Props[kv.Key] = kv.Value;
                    }
                    var contents = view.Child("contents");
                    if (contents != null) rec.Contents = contents;
                }
                foreach (var kv in PropsOf(cell)) rec.Props[kv.Key] = kv.Value;
                cells[libName + "/" + cn.Id] = rec;
                firstByName.TryAdd(cn.Id, rec);
            }
        }

        Cell? Resolve(SNode? cellRef)
        {
            if (cellRef == null) return null;
            var cid = NameOf(cellRef[1]).Id;
            var libRef = cellRef.Child("libraryref");
            if (libRef != null && cells.TryGetValue(NameOf(libRef[1]).Id + "/" + cid, out var c)) return c;
            return firstByName.GetValueOrDefault(cid);
        }

        // OrCAD Capture 회로도 EDIF (cap2edi, viewType SCHEMATIC): 부품/넷이 page 안에 있음
        var schCells = cells.Values.Where(c => c.Contents != null && c.Contents.Children("page").Any()).ToList();
        if (schCells.Count > 0) return ParseSchematic(edif, schCells, Resolve, res);

        Cell? top = null;
        var design = edif.Child("design");
        if (design != null) { res.Design = NameOf(design[1]).Disp; top = Resolve(design.Child("cellref")); }
        top ??= cells.Values.LastOrDefault(c => c.Contents != null);
        if (top?.Contents == null) throw new InvalidDataException("netlist contents 를 찾을 수 없습니다");

        // ---------- 계층 평탄화 (union-find) ----------
        var parent = new Dictionary<string, string>();
        string Find(string a) { while (parent[a] != a) { parent[a] = parent[parent[a]]; a = parent[a]; } return a; }
        void Mk(string a) { if (!parent.ContainsKey(a)) parent[a] = a; }
        void Union(string a, string b) { Mk(a); Mk(b); a = Find(a); b = Find(b); if (a != b) parent[a] = b; }
        var netNames = new Dictionary<string, string>();
        var pinKeys = new Dictionary<string, NlNode>();

        void Flatten(Cell cell, string prefix, int depth)
        {
            if (depth > 32) { res.Warnings.Add("계층 깊이 초과: " + cell.Name); return; }
            var instMap = new Dictionary<string, Inst>();
            string pfx = prefix.Replace('/', '_');
            foreach (var inst in cell.Contents!.Children("instance"))
            {
                var inm = NameOf(inst[1]);
                var viewRef = inst.Child("viewref");
                var icell = Resolve(viewRef != null ? viewRef.Child("cellref") : inst.Child("cellref"));
                var props = PropsOf(inst);
                var path = prefix + inm.Id;
                if (icell?.Contents != null)
                {
                    instMap[inm.Id] = new Inst { Cell = icell, Path = path };
                    Flatten(icell, path + "/", depth + 1);
                    continue;
                }
                var refd = Get(props, "REFERENCE", "REFDES", "PART_REFERENCE", "DESIGNATOR") ?? inm.Disp;
                if (prefix.Length > 0 && !props.ContainsKey("REFERENCE")) refd = pfx + refd;
                var fp = Get(props, "PCB_FOOTPRINT", "PCBFOOTPRINT", "FOOTPRINT", "JEDEC_TYPE", "PACKAGE", "PATTERN")
                         ?? (icell != null ? Get(icell.Props, "PCB_FOOTPRINT", "FOOTPRINT") : null) ?? "";
                var value = Get(props, "VALUE", "PART_VALUE", "PART_NAME") ?? (icell != null ? Get(icell.Props, "VALUE") : null) ?? icell?.Name ?? "";
                var comp = new NlComponent { Ref = refd, Value = value, Footprint = fp, Cell = icell?.Name ?? "?" };
                if (icell != null) foreach (var pid in icell.PortOrder) comp.Pins.Add(icell.Ports[pid]);
                res.Components.Add(comp);
                instMap[inm.Id] = new Inst { Cell = icell, Path = path, Leaf = true, Ref = refd };
                foreach (var pn in comp.Pins) { var k = "P:" + refd + ":" + pn; Mk(k); pinKeys[k] = new NlNode { Ref = refd, Pin = pn }; }
            }
            foreach (var net in cell.Contents!.Children("net"))
            {
                var nn = NameOf(net[1]);
                var netKey = "N:" + prefix + nn.Id;
                Mk(netKey);
                netNames[netKey] = pfx + nn.Disp;
                var joined = net.Child("joined");
                if (joined == null) continue;
                foreach (var pr in joined.Children("portref"))
                {
                    var portId = NameOf(pr[1]).Id;
                    var ir = pr.Child("instanceref");
                    if (ir == null) { Union(netKey, "PORT:" + prefix + portId); continue; }
                    var instId = NameOf(ir[1]).Id;
                    if (!instMap.TryGetValue(instId, out var inst)) { res.Warnings.Add("알 수 없는 instance: " + instId); continue; }
                    if (inst.Leaf)
                    {
                        var pname = inst.Cell != null && inst.Cell.Ports.TryGetValue(portId, out var pn) ? pn : portId.TrimStart('&');
                        var pk = "P:" + inst.Ref + ":" + pname;
                        Mk(pk); pinKeys[pk] = new NlNode { Ref = inst.Ref, Pin = pname };
                        Union(netKey, pk);
                    }
                    else Union(netKey, "PORT:" + inst.Path + "/" + portId);
                }
            }
        }
        Flatten(top, "", 0);

        var groups = new Dictionary<string, (List<string> names, List<NlNode> nodes)>();
        foreach (var k in parent.Keys.ToList())
        {
            var r = Find(k);
            if (!groups.TryGetValue(r, out var g)) groups[r] = g = (new List<string>(), new List<NlNode>());
            if (netNames.TryGetValue(k, out var nm)) g.names.Add(nm);
            if (pinKeys.TryGetValue(k, out var nd)) g.nodes.Add(nd);
        }
        var used = new HashSet<string>();
        foreach (var g in groups.Values)
        {
            if (g.nodes.Count < 1 || g.names.Count == 0) continue;
            var name = g.names.OrderBy(s => s.Length).First();
            string bs = name; int c = 1;
            while (used.Contains(name)) name = bs + "_" + (c++);
            used.Add(name);
            res.Nets.Add(new NlNet { Name = name, Nodes = g.nodes });
        }
        var seen = new HashSet<string>();
        foreach (var c in res.Components)
        {
            if (!seen.Add(c.Ref)) res.Warnings.Add("중복 RefDes: " + c.Ref);
            // PCB Footprint 가 없는 부품은 Board.Create 가 개수로 한 번만 알림
        }
        return res;
    }
}
