// yPCBArtwork - 부품 그룹: 고른 부품을 묶어 두면 클릭 한 번에 함께 골라지고 함께 이동·회전·면 바꾸기
//  부품 번호(Ref)로 저장하므로 회로도 다시 읽기 뒤에도 유지. 한 부품은 한 그룹에만 들어감
namespace YPcb.Core;

/// <summary>부품 그룹 (이름 + 묶인 부품 Ref)</summary>
public class PartGroup
{
    public string Name = "";
    public List<string> Refs = new();
}

public static class PartGroups
{
    /// <summary>부품 ci 가 든 그룹 번호 (없으면 -1)</summary>
    public static int GroupOf(Board b, int ci)
    {
        var r = b.Components[ci].Ref;
        return b.Groups.FindIndex(g => g.Refs.Contains(r));
    }

    /// <summary>그룹 gi 의 부품 번호들 (보드에 있는 것만)</summary>
    public static List<int> Members(Board b, int gi)
    {
        if (gi < 0 || gi >= b.Groups.Count) return new();
        var set = b.Groups[gi].Refs.ToHashSet();
        var o = new List<int>();
        for (int i = 0; i < b.Components.Count; i++) if (set.Contains(b.Components[i].Ref)) o.Add(i);
        return o;
    }

    /// <summary>고른 부품에 그룹 전체를 더한 목록 (그룹에 든 부품 하나만 골라도 그룹째)</summary>
    public static List<int> Expand(Board b, IEnumerable<int> comps)
    {
        var o = new HashSet<int>();
        foreach (int ci in comps)
        {
            o.Add(ci);
            int g = GroupOf(b, ci);
            if (g >= 0) foreach (int m in Members(b, g)) o.Add(m);
        }
        return o.OrderBy(i => i).ToList();
    }

    /// <summary>선택이 그룹 하나를 빠짐없이 덮는가 (그룹 밖 부품 없음) → 그 그룹 번호, 아니면 -1</summary>
    public static int WholeGroup(Board b, IReadOnlyCollection<int> comps)
    {
        if (comps.Count < 2) return -1;
        int g = GroupOf(b, comps.First());
        if (g < 0 || comps.Any(c => GroupOf(b, c) != g)) return -1;
        return Members(b, g).Count == comps.Count ? g : -1;
    }

    static string NewName(Board b)
    {
        for (int n = 1; ; n++) { var s = "G" + n; if (!b.Groups.Any(g => g.Name == s)) return s; }
    }

    /// <summary>부품을 다른 그룹에서 빼기 (빼고 나서 1개 이하로 남은 그룹은 없앰)</summary>
    static void Detach(Board b, IEnumerable<int> comps)
    {
        var refs = comps.Select(i => b.Components[i].Ref).ToHashSet();
        foreach (var g in b.Groups) g.Refs.RemoveAll(refs.Contains);
        Cleanup(b);
    }

    /// <summary>없는 부품 Ref 지우기, 같은 Ref 두 그룹 금지, 1개 이하 그룹 없앰</summary>
    public static void Cleanup(Board b)
    {
        var have = b.Components.Select(c => c.Ref).ToHashSet();
        var seen = new HashSet<string>();
        foreach (var g in b.Groups) g.Refs = g.Refs.Where(r => have.Contains(r) && seen.Add(r)).ToList();
        b.Groups.RemoveAll(g => g.Refs.Count < 2);
    }

    /// <summary>고른 부품(2개 이상)으로 새 그룹. 다른 그룹에 있던 부품은 거기서 빠짐. 새 그룹 번호, 실패 -1</summary>
    public static int Make(Board b, IReadOnlyCollection<int> comps, string? name = null)
    {
        if (comps.Count < 2) return -1;
        Detach(b, comps);
        b.Groups.Add(new PartGroup { Name = string.IsNullOrWhiteSpace(name) ? NewName(b) : name.Trim(), Refs = comps.OrderBy(i => i).Select(i => b.Components[i].Ref).ToList() });
        return b.Groups.Count - 1;
    }

    /// <summary>고른 부품이 든 그룹을 모두 풂. 푼 그룹 수</summary>
    public static int Ungroup(Board b, IEnumerable<int> comps)
    {
        var gs = comps.Select(c => GroupOf(b, c)).Where(g => g >= 0).Distinct().OrderByDescending(g => g).ToList();
        foreach (int g in gs) b.Groups.RemoveAt(g);
        return gs.Count;
    }

    /// <summary>
    /// 고른 부품을 그룹에 더함. 대상: anchor 부품의 그룹, 없으면 고른 부품 중 처음 나오는 그룹.
    /// 다른 그룹에 있던 부품은 그 그룹에서 빠져 대상 그룹으로 옴. (대상 그룹 번호, 더한 수), 대상 없으면 (-1, 0)
    /// </summary>
    public static (int group, int added) Add(Board b, IReadOnlyCollection<int> comps, int? anchor = null)
    {
        int tg = anchor is int a ? GroupOf(b, a) : -1;
        if (tg < 0) tg = comps.Select(c => GroupOf(b, c)).FirstOrDefault(g => g >= 0, -1);
        if (tg < 0) return (-1, 0);
        var target = b.Groups[tg];
        var add = comps.Where(c => GroupOf(b, c) != tg).ToList();
        if (add.Count == 0) return (tg, 0);
        Detach(b, add);
        if (!b.Groups.Contains(target)) b.Groups.Add(target);   // (Detach 가 지우지 않음 — 대상에는 안 빠진 부품이 2개 이상 남아 있음)
        target.Refs.AddRange(add.Select(i => b.Components[i].Ref));
        return (b.Groups.IndexOf(target), add.Count);
    }

    /// <summary>부품을 그룹에서 뺌. 뺀 수</summary>
    public static int Remove(Board b, IEnumerable<int> comps)
    {
        var list = comps.Where(c => GroupOf(b, c) >= 0).ToList();
        Detach(b, list);
        return list.Count;
    }

    /// <summary>그룹 전체를 둘러싼 사각형 (부품 외곽 기준)</summary>
    public static RectD Bounds(Board b, int gi)
    {
        double x1 = double.MaxValue, y1 = double.MaxValue, x2 = double.MinValue, y2 = double.MinValue;
        foreach (int i in Members(b, gi)) { var r = Board.Courtyard(b.Components[i]); x1 = Math.Min(x1, r.X1); y1 = Math.Min(y1, r.Y1); x2 = Math.Max(x2, r.X2); y2 = Math.Max(y2, r.Y2); }
        return new RectD(x1, y1, x2, y2);
    }
}
