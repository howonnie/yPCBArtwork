// yPCBArtwork - 회로도 다시 읽기 (배치 유지)
//  고친 회로도(EDN/EDF)를 지금 보드에 반영한다. 부품 위치·회전·고정·풋프린트는 그대로 두고 연결만 바꾼다.
//  넷 이름은 회로도를 고치면 자동 이름(N2901045 등)이 바뀔 수 있으므로, 넷을 '붙은 패드 묶음'으로 비교한다.
//  패드 묶음이 그대로인 넷은 배선을 살리고, 바뀐 넷의 배선만 지운다.
namespace YPcb.Core;

public static class NetlistUpdate
{
    public class NetChange
    {
        public string OldName = "", NewName = "";
        public List<string> Added = new(), Removed = new();   // "Ref.핀"
        public override string ToString()
        {
            var name = OldName == "" ? $"(새 넷) {NewName}" : NewName == "" ? $"{OldName} (없어짐)" : OldName == NewName ? NewName : $"{OldName} → {NewName}";
            var parts = new List<string>();
            if (Added.Count > 0) parts.Add("+ " + string.Join(", ", Added));
            if (Removed.Count > 0) parts.Add("− " + string.Join(", ", Removed));
            return $"{name}: {string.Join("   ", parts)}";
        }
    }

    public class Result
    {
        public Board Board = null!;
        public List<NetChange> Changes = new();
        public List<string> AddedParts = new(), RemovedParts = new(), FootprintChanged = new();
        public int KeptTracks, RemovedTracks, Renamed;
        public bool Any => Changes.Count > 0 || AddedParts.Count > 0 || RemovedParts.Count > 0 || FootprintChanged.Count > 0;
    }

    static string Key(Board b, PadRef p)
    {
        var c = b.Components[p.Comp];
        return c.Ref + "." + PinSwap.PinOfPad(c, p.Pad);
    }

    /// <summary>새 넷리스트로 보드를 다시 만들되 배치·배선은 최대한 살림. old 는 바꾸지 않음</summary>
    public static Result Apply(Board old, Netlist nl)
    {
        var oldByRef = new Dictionary<string, Component>();
        foreach (var c in old.Components) oldByRef.TryAdd(c.Ref, c);
        var r = new Result();
        // 회로도의 PCB Footprint 가 바뀌지 않았으면 지금 보드의 풋프린트(손으로 바꾼 것 포함)를 씀
        var nlFp = new Dictionary<string, string>();
        foreach (var c in nl.Components)
        {
            nlFp[c.Ref] = c.Footprint;
            if (oldByRef.TryGetValue(c.Ref, out var oc)) c.Footprint = oc.FpName;
        }
        var b = Board.Create(nl, old.Rules);
        b.Name = old.Name; b.Width = old.Width; b.Height = old.Height;
        b.SwapLog = old.SwapLog.ToList();
        b.Regions = old.Regions;   // 전원 묶음 영역 (Ref 로 묶여 있어 그대로 씀)
        b.Texts = old.Texts;       // 실크 글자
        b.Cutouts = old.Cutouts ?? new();   // 컷아웃
        b.Slots = old.Slots ?? new();       // 슬롯홀
        b.Groups = old.Groups.Select(g => new PartGroup { Name = g.Name, Refs = g.Refs.ToList() }).ToList();   // 부품 그룹 (Ref 로 묶임, 없어진 부품은 아래에서 정리)
        b.Warnings.Clear();

        // 위치·회전·고정 옮기기, 새 부품은 보드 오른쪽 밖에 줄 세움
        double nx = old.Width + 5, ny = 0, rowH = 0;
        foreach (var c in b.Components)
        {
            if (oldByRef.TryGetValue(c.Ref, out var oc))
            {
                c.X = oc.X; c.Y = oc.Y; c.Rot = oc.Rot; c.Locked = oc.Locked; c.Bottom = oc.Bottom; c.FpGuessed = oc.FpGuessed;
                c.RefDx = oc.RefDx; c.RefDy = oc.RefDy; c.RefRot = oc.RefRot; c.RefH = oc.RefH;
                if (c.Fp.Pads.Count == oc.Fp.Pads.Count) c.Fp = FootprintLibrary.Clone(oc.Fp);   // 편집한 풋프린트 그대로
            }
            else
            {
                var cy = c.Fp.Courtyard;
                double w = cy.X2 - cy.X1, h = cy.Y2 - cy.Y1;
                if (ny + h > old.Height && ny > 0) { nx += rowH + 2; ny = 0; rowH = 0; }
                c.X = nx - cy.X1; c.Y = ny - cy.Y1; ny += h + 2; rowH = Math.Max(rowH, w);
                r.AddedParts.Add($"{c.Ref} ({c.Value})");
            }
        }
        var newRefs = b.Components.Select(c => c.Ref).ToHashSet();
        r.RemovedParts = old.Components.Where(c => !c.BoardOnly && !newRefs.Contains(c.Ref)).Select(c => $"{c.Ref} ({c.Value})").ToList();
        // 보드 전용 부품(고정홀)은 회로도와 상관없이 그대로 (넷 없음)
        foreach (var oc in old.Components.Where(c => c.BoardOnly && !newRefs.Contains(c.Ref)))
            b.Components.Add(new Component { Ref = oc.Ref, Value = oc.Value, FpName = oc.FpName, Fp = FootprintLibrary.Clone(oc.Fp), PadNet = new int[oc.Fp.Pads.Count],
                X = oc.X, Y = oc.Y, Rot = oc.Rot, Locked = oc.Locked, Bottom = oc.Bottom, BoardOnly = true, RefDx = oc.RefDx, RefDy = oc.RefDy, RefRot = oc.RefRot, RefH = oc.RefH });

        // 넷 대응: 패드 묶음이 가장 많이 겹치는 넷끼리
        var oldSets = old.Nets.ToDictionary(n => n.Id, n => n.Pads.Select(p => Key(old, p)).ToHashSet());
        var newSets = b.Nets.ToDictionary(n => n.Id, n => n.Pads.Select(p => Key(b, p)).ToHashSet());
        var padOldNet = new Dictionary<string, int>();
        foreach (var (id, set) in oldSets) foreach (var k in set) padOldNet[k] = id;
        var map = new Dictionary<int, int>();       // 패드 묶음이 똑같은 넷: old id → new id
        var matchedOld = new HashSet<int>();
        foreach (var n in b.Nets)
        {
            var set = newSets[n.Id];
            var best = set.Where(padOldNet.ContainsKey).GroupBy(k => padOldNet[k]).OrderByDescending(g => g.Count()).FirstOrDefault();
            if (best == null)
            {
                if (set.Count > 0) r.Changes.Add(new NetChange { NewName = n.Name, Added = set.OrderBy(s => s, NatCmp).ToList() });
                continue;
            }
            int oid = best.Key; matchedOld.Add(oid);
            var os = oldSets[oid];
            var add = set.Except(os).OrderBy(s => s, NatCmp).ToList();
            var rem = os.Except(set).Where(k => newRefs.Contains(k[..k.IndexOf('.')])).OrderBy(s => s, NatCmp).ToList();
            var oname = old.NetName(oid);
            if (add.Count == 0 && rem.Count == 0 && os.SetEquals(set)) { map[oid] = n.Id; if (oname != n.Name) r.Renamed++; }
            else if (add.Count > 0 || rem.Count > 0) r.Changes.Add(new NetChange { OldName = oname, NewName = n.Name, Added = add, Removed = rem });
        }
        foreach (var n in old.Nets)
            if (!matchedOld.Contains(n.Id))
            {
                var rem = oldSets[n.Id].Where(k => newRefs.Contains(k[..k.IndexOf('.')])).OrderBy(s => s, NatCmp).ToList();
                if (rem.Count > 0) r.Changes.Add(new NetChange { OldName = n.Name, Removed = rem });
            }

        // 풋프린트를 회로도에서 바꾼 부품 (지금 보드 것을 썼으므로 알려만 줌)
        foreach (var c in b.Components)
            if (oldByRef.TryGetValue(c.Ref, out var oc) && nlFp.TryGetValue(c.Ref, out var f) && !string.IsNullOrWhiteSpace(f)
                && !string.Equals(f.Trim(), oc.FpName, StringComparison.OrdinalIgnoreCase))
                r.FootprintChanged.Add($"{c.Ref}: 회로도 {f.Trim()} / 보드 {oc.FpName} (보드 것 유지, 바꾸려면 부품 탭에서 더블클릭)");

        // 배선: 패드 묶음이 그대로인 넷만 살림 (빠진 부품에 붙은 넷은 패드 묶음이 달라져 지워짐)
        foreach (var t in old.Tracks)
            if (map.TryGetValue(t.Net, out var nid)) { b.Tracks.Add(new Track { Net = nid, Layer = t.Layer, X1 = t.X1, Y1 = t.Y1, X2 = t.X2, Y2 = t.Y2, W = t.W, Locked = t.Locked, Auto = t.Auto }); r.KeptTracks++; }
            else r.RemovedTracks++;
        foreach (var v in old.Vias)
            if (map.TryGetValue(v.Net, out var nid)) b.Vias.Add(new Via { Net = nid, X = v.X, Y = v.Y, D = v.D, Drill = v.Drill, Locked = v.Locked, Auto = v.Auto });
        PartGroups.Cleanup(b);
        r.Board = b;
        return r;
    }

    static readonly Comparer<string> NatCmp = Comparer<string>.Create((a, b) =>
    {
        int i = 0, j = 0;
        while (i < a.Length && j < b.Length)
        {
            if (char.IsDigit(a[i]) && char.IsDigit(b[j]))
            {
                int si = i, sj = j;
                while (i < a.Length && char.IsDigit(a[i])) i++;
                while (j < b.Length && char.IsDigit(b[j])) j++;
                int c = long.Parse(a[si..i]).CompareTo(long.Parse(b[sj..j]));
                if (c != 0) return c;
            }
            else { int c = a[i].CompareTo(b[j]); if (c != 0) return c; i++; j++; }
        }
        return a.Length.CompareTo(b.Length);
    });
}
