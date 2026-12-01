// yPCBArtwork - 전원별 묶어 배치
//  전원 넷을 우선순위대로 (예: 3.3V → VCC → 5V → 24V) 훑으며, 그 전원에 연결된 부품 중 앞 그룹에 아직 안 들어간 것을 한 그룹으로 묶음.
//  어느 전원에도 안 붙은 부품은 '나머지' 그룹. 보드를 그룹 면적 비율로 띠(영역)로 나누고, 그룹마다 자기 영역 안에서 자동배치.
//  고정(수동 위치) 부품은 그대로 두고, 영역에 걸친 고정 부품은 그 영역 배치 때 장애물·연결 기준으로 씀.
using System.Text.RegularExpressions;

namespace YPcb.Core;

public static class PowerGroups
{
    public class Group
    {
        public string Name = "";
        public int Net;                 // 0 = 나머지
        public List<int> Comps = new();
        public double Area;
        public RectD Region;
    }

    static bool Ground(Net n) => Regex.IsMatch(n.Name, @"GND|VSS|^\d+V?G\d*$|^0V$", RegexOptions.IgnoreCase);

    /// <summary>이름에서 전압 (3.3V, +3V3, 5V, E24V …). 없으면 VCC/VDD 류는 4 (3.3V 와 5V 사이), 나머지 99</summary>
    public static double Volt(string name)
    {
        var s = name.ToUpperInvariant();
        var m = Regex.Match(s, @"(\d+)V(\d+)");                 // 3V3
        if (m.Success) return double.Parse(m.Groups[1].Value + "." + m.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture);
        m = Regex.Match(s, @"(\d+(?:[.,]\d+)?)\s*V");          // 3.3V, 24V
        if (m.Success) return double.Parse(m.Groups[1].Value.Replace(',', '.'), System.Globalization.CultureInfo.InvariantCulture);
        if (Regex.IsMatch(s, @"VCC|VDD|VIN")) return 4;
        return 99;
    }

    /// <summary>묶을 수 있는 전원 넷 (접지 제외), 전압 낮은 순</summary>
    public static List<Net> Candidates(Board b) =>
        b.Nets.Where(n => n.Pads.Count >= 2 && Placer.PowerNamed(b, n) && !Ground(n))
              .OrderBy(n => Volt(n.Name)).ThenByDescending(n => n.Pads.Count).ThenBy(n => n.Name).ToList();

    /// <summary>저장된 순서(이름) → 넷 id. 비었으면 후보 전부</summary>
    public static List<int> OrderFromRules(Board b)
    {
        var cand = Candidates(b);
        var names = b.Rules.PowerGroupOrder.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (names.Length == 0) return cand.Select(n => n.Id).ToList();
        return names.Select(nm => b.Nets.FirstOrDefault(n => string.Equals(n.Name, nm, StringComparison.OrdinalIgnoreCase))).Where(n => n != null).Select(n => n!.Id).Distinct().ToList();
    }

    static bool Movable(Component c) => !c.Locked && !c.BoardOnly;

    static double CompArea(Component c)
    {
        var cy = c.Fp.Courtyard; double hl = 0.6 + Math.Min(6, 0.2 * c.Fp.Pads.Count);
        return (cy.X2 - cy.X1 + hl) * (cy.Y2 - cy.Y1 + hl);
    }

    /// <summary>우선순위 순으로 묶기. 앞 그룹에 들어간 부품은 뒤 그룹에서 뺌. 빈 그룹은 버림, 마지막에 '나머지'</summary>
    public static List<Group> Classify(Board b, IList<int> order)
    {
        var taken = new HashSet<int>();
        var groups = new List<Group>();
        foreach (int net in order)
        {
            var n = b.NetById(net); if (n == null) continue;
            var g = new Group { Name = n.Name, Net = net };
            foreach (var p in n.Pads)
                if (Movable(b.Components[p.Comp]) && taken.Add(p.Comp)) g.Comps.Add(p.Comp);
            if (g.Comps.Count > 0) groups.Add(g);
        }
        var rest = new Group { Name = "나머지", Net = 0 };
        for (int i = 0; i < b.Components.Count; i++) if (Movable(b.Components[i]) && !taken.Contains(i)) rest.Comps.Add(i);
        if (rest.Comps.Count > 0) groups.Add(rest);
        foreach (var g in groups) { g.Comps.Sort(); g.Area = g.Comps.Sum(i => CompArea(b.Components[i])); }
        return groups;
    }

    /// <summary>
    /// 보드 안쪽을 그룹 면적 비율로 나눔. 우선순위 순서를 지키며 둘로 가르기를 되풀이해 (긴 변을 자름) 영역이 정사각형에 가깝게.
    /// 영역 넓이 = 그룹 부품 면적 + 그 영역에 걸친 고정 부품 면적을 고려한 비율
    /// </summary>
    public static void Layout(Board b, List<Group> groups, bool? vertical = null)
    {
        double e = b.Rules.EdgeClear + 0.5;
        Split(groups, 0, groups.Count, new RectD(e, e, b.Width - e, b.Height - e), vertical);
    }

    static double W(Group g) => Math.Max(g.Area, 1);

    static void Split(List<Group> gs, int from, int to, RectD r, bool? vertical)
    {
        if (to - from == 1) { gs[from].Region = r; return; }
        double total = 0; for (int i = from; i < to; i++) total += W(gs[i]);
        // 앞쪽 묶음의 면적이 절반에 가장 가까운 곳에서 자름
        int cut = from + 1; double acc = W(gs[from]), best = Math.Abs(acc - total / 2);
        for (int i = from + 1; i < to - 1; i++)
        {
            double a2 = acc + W(gs[i]);
            if (Math.Abs(a2 - total / 2) < best) { best = Math.Abs(a2 - total / 2); cut = i + 1; acc = a2; } else break;
        }
        double f = acc / total;
        bool cutX = vertical ?? (r.X2 - r.X1 >= r.Y2 - r.Y1);   // 넓으면 세로로 자름 (왼쪽·오른쪽)
        if (cutX)
        {
            double m = r.X1 + (r.X2 - r.X1) * f;
            Split(gs, from, cut, new RectD(r.X1, r.Y1, m, r.Y2), null);
            Split(gs, cut, to, new RectD(m, r.Y1, r.X2, r.Y2), null);
        }
        else
        {
            double m = r.Y1 + (r.Y2 - r.Y1) * f;
            Split(gs, from, cut, new RectD(r.X1, r.Y1, r.X2, m), null);
            Split(gs, cut, to, new RectD(r.X1, m, r.X2, r.Y2), null);
        }
    }

    static bool Overlap(RectD a, RectD c) => a.X1 < c.X2 && c.X1 < a.X2 && a.Y1 < c.Y2 && c.Y1 < a.Y2;

    /// <summary>
    /// 전원별 묶어 배치. order = 전원 넷 id (우선순위). autoSize 면 보드 크기를 정하고, 못 놓은 부품이 있으면 보드를 키워 다시.
    /// </summary>
    public static PlaceResult Place(Board b, IList<int> order, bool autoSize, bool? vertical = null, Action<string>? progress = null, CancellationToken ct = default)
    {
        if (autoSize) Placer.AutoSize(b);
        var groups = Classify(b, order);
        PlaceResult res = new();
        double effort0 = Placer.EffortOverride ?? b.Rules.PlaceEffort;
        int? trials0 = Placer.TrialsOverride; double? eff0 = Placer.EffortOverride;
        try
        {
            for (int attempt = 0; attempt < (autoSize ? 5 : 1); attempt++)
            {
                Layout(b, groups, vertical);
                res = new PlaceResult();
                double tot = groups.Sum(g => g.Area);
                for (int gi = 0; gi < groups.Count && !ct.IsCancellationRequested; gi++)
                {
                    var g = groups[gi];
                    // 그룹마다 정밀 배치 시간은 면적 비율로 나눔 (전체가 보통 자동배치와 비슷한 시간), 후보는 2개
                    Placer.EffortOverride = effort0 <= 0 ? 0 : Math.Max(2, effort0 * g.Area / Math.Max(1, tot));
                    Placer.TrialsOverride = Math.Min(2, trials0 ?? b.Rules.PlaceTrials);
                    var r = PlaceGroup(b, g, m => progress?.Invoke($"[{gi + 1}/{groups.Count} {g.Name} {g.Comps.Count}개] " + m), ct);
                    res.Failed.AddRange(r.Failed);
                }
                if (res.Failed.Count > 0 && !ct.IsCancellationRequested) res = Rescue(b, groups, progress, ct, attempt == (autoSize ? 4 : 0) || !autoSize);
                if (res.Failed.Count == 0 || !autoSize || ct.IsCancellationRequested) break;
                progress?.Invoke($"못 놓은 부품 {res.Failed.Count}개 — 보드를 키워 다시");
                b.Width = Math.Ceiling(b.Width * 1.12 / 5) * 5;
                b.Height = Math.Ceiling(b.Height * 1.12 / 5) * 5;
            }
        }
        finally { Placer.EffortOverride = eff0; Placer.TrialsOverride = trials0; }
        progress?.Invoke("배치 끝: " + string.Join(" → ", groups.Select(g => $"{g.Name} {g.Comps.Count}개")));
        return res;
    }

    /// <summary>
    /// 자기 영역에 못 들어간 부품: 놓인 부품을 잠시 고정하고 보드 전체에서 빈 곳에 놓음.
    /// final 이 아니면 (보드를 키워 다시 할 수 있으면) 남은 실패만 돌려줌
    /// </summary>
    static PlaceResult Rescue(Board b, List<Group> groups, Action<string>? progress, CancellationToken ct, bool final)
    {
        var failed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // 영역 밖에 있는 (= 못 놓인) 부품 찾기
        var bad = new List<int>();
        foreach (var g in groups)
            foreach (int i in g.Comps)
            {
                var cy = Board.Courtyard(b.Components[i]); var R = g.Region;
                if (cy.X1 < R.X1 - 0.6 || cy.X2 > R.X2 + 0.6 || cy.Y1 < R.Y1 - 0.6 || cy.Y2 > R.Y2 + 0.6) bad.Add(i);
            }
        if (bad.Count == 0) return new PlaceResult();
        if (!final) return new PlaceResult { Failed = bad.Select(i => b.Components[i].Ref).ToList() };
        progress?.Invoke($"영역에 못 들어간 부품 {bad.Count}개 — 남은 빈 곳에 놓음");
        var lockedBefore = b.Components.Select(c => c.Locked).ToArray();
        var badSet = bad.ToHashSet();
        for (int i = 0; i < b.Components.Count; i++) if (!badSet.Contains(i)) b.Components[i].Locked = true;
        double? eff = Placer.EffortOverride; int? tr = Placer.TrialsOverride;
        try { Placer.EffortOverride = Math.Min(eff ?? 3, 3); Placer.TrialsOverride = 1; return Placer.Place(b, false, 1, progress, ct); }
        finally { for (int i = 0; i < b.Components.Count; i++) b.Components[i].Locked = lockedBefore[i]; Placer.EffortOverride = eff; Placer.TrialsOverride = tr; }
    }

    /// <summary>나눈 그룹들을 보드에 저장되는 배치 영역으로 (b.Regions 를 바꿈)</summary>
    public static void SaveRegions(Board b, List<Group> groups)
    {
        b.Regions = groups.Select(g => new PlaceRegion
        {
            Name = g.Name, Net = g.Net > 0 ? b.NetName(g.Net) : "",
            X1 = Math.Round(g.Region.X1, 3), Y1 = Math.Round(g.Region.Y1, 3), X2 = Math.Round(g.Region.X2, 3), Y2 = Math.Round(g.Region.Y2, 3),
            Refs = g.Comps.Select(i => b.Components[i].Ref).ToList(),
        }).ToList();
    }

    /// <summary>영역에 묶인 부품 인덱스 (지금 보드에 있는 것만)</summary>
    public static List<int> Members(Board b, PlaceRegion r)
    {
        var set = new HashSet<string>(r.Refs, StringComparer.OrdinalIgnoreCase);
        var l = new List<int>();
        for (int i = 0; i < b.Components.Count; i++) if (set.Contains(b.Components[i].Ref)) l.Add(i);
        return l;
    }

    /// <summary>영역과 묶인 부품(고정 안 된 것)을 함께 옮김</summary>
    public static void MoveRegion(Board b, PlaceRegion r, double dx, double dy)
    {
        r.Rect = new RectD(r.X1 + dx, r.Y1 + dy, r.X2 + dx, r.Y2 + dy);
        foreach (int i in Members(b, r))
        {
            var c = b.Components[i];
            if (c.Locked || c.BoardOnly) continue;
            c.X = Math.Round(c.X + dx, 4); c.Y = Math.Round(c.Y + dy, 4);
        }
    }

    /// <summary>
    /// 영역 안 다시 배치: 묶인 부품을 (크기를 바꾼) 영역 안에 다시 놓음.
    /// 영역에 걸친 다른 부품은 그대로 두고 피해 감
    /// </summary>
    public static PlaceResult PlaceInRegion(Board b, PlaceRegion r, Action<string>? progress = null, CancellationToken ct = default, ISet<int>? ignore = null)
    {
        var mem = Members(b, r).Where(i => Movable(b.Components[i])).ToList();
        var g = new Group { Name = r.Name, Comps = mem, Region = r.Rect };
        var memSet = mem.ToHashSet();
        var lockedBefore = b.Components.Select(c => c.Locked).ToArray();
        for (int i = 0; i < b.Components.Count; i++)
            if (!memSet.Contains(i) && !(ignore?.Contains(i) ?? false) && Overlap(Board.Courtyard(b.Components[i]), r.Rect)) b.Components[i].Locked = true;
        // ignore: 곧 자기 영역으로 옮겨질 부품 → 잠그지 않으므로 영역 배치 사본에 들어가지 않음 (장애물 아님)
        double? eff = Placer.EffortOverride; int? tr = Placer.TrialsOverride;
        try
        {
            Placer.TrialsOverride = 1;
            Placer.EffortOverride = Math.Min(Placer.EffortOverride ?? b.Rules.PlaceEffort, 5);
            var res = PlaceGroup(b, g, progress, ct);
            // 영역이 좁아 못 들어간 부품: 겹치지 않게 보드의 남은 빈 곳에 (이름은 Failed 로 알려 줌)
            if (res.Failed.Count > 0 && !ct.IsCancellationRequested) Rescue(b, new List<Group> { g }, progress, ct, true);
            return res;
        }
        finally
        {
            for (int i = 0; i < b.Components.Count; i++) b.Components[i].Locked = lockedBefore[i];
            Placer.EffortOverride = eff; Placer.TrialsOverride = tr;
        }
    }

    /// <summary>
    /// 손으로 고친 영역(b.Regions) 그대로 전체 다시 배치: 영역을 다시 나누지 않고, 영역마다 묶인 부품을 그 안에 배치.
    /// 아직 차례가 안 온 영역의 부품은 장애물로 보지 않음. 영역에 못 들어간 부품은 남은 빈 곳에
    /// </summary>
    public static PlaceResult PlaceAllRegions(Board b, Action<string>? progress = null, CancellationToken ct = default)
    {
        var regs = b.Regions.ToList();
        var mems = regs.Select(r => Members(b, r).Where(i => Movable(b.Components[i])).ToList()).ToList();
        double tot = regs.Sum(r => Math.Max(1, (r.X2 - r.X1) * (r.Y2 - r.Y1)));
        double effort0 = Placer.EffortOverride ?? b.Rules.PlaceEffort;
        double? eff0 = Placer.EffortOverride;
        var res = new PlaceResult();
        try
        {
            for (int k = 0; k < regs.Count && !ct.IsCancellationRequested; k++)
            {
                var later = mems.Skip(k + 1).SelectMany(m => m).ToHashSet();
                var r = regs[k];
                Placer.EffortOverride = effort0 <= 0 ? 0 : Math.Max(2, effort0 * Math.Max(1, (r.X2 - r.X1) * (r.Y2 - r.Y1)) / tot);
                PlaceInRegion(b, r, m => progress?.Invoke($"[{k + 1}/{regs.Count} {r.Name} {mems[k].Count}개] " + m), ct, later);
            }
        }
        finally { Placer.EffortOverride = eff0; }
        if (!ct.IsCancellationRequested)
        {
            var groups = regs.Select((r, k) => new Group { Name = r.Name, Comps = mems[k], Region = r.Rect }).ToList();
            res = Rescue(b, groups, progress, ct, true);
        }
        progress?.Invoke("영역대로 다시 배치 끝" + (res.Failed.Count > 0 ? $" — 못 놓음 {res.Failed.Count}개" : ""));
        return res;
    }

    /// <summary>그룹 하나를 자기 영역(보드 사본)에서 배치하고 위치를 돌려 놓음</summary>
    static PlaceResult PlaceGroup(Board b, Group g, Action<string>? progress, CancellationToken ct)
    {
        var R = g.Region;
        var keep = new SortedSet<int>(g.Comps);
        for (int i = 0; i < b.Components.Count; i++)
        {
            var c = b.Components[i];
            if (!Movable(c) && Overlap(Board.Courtyard(c), R)) keep.Add(i);
        }
        var sub = b.DeepClone();
        sub.Tracks.Clear(); sub.Vias.Clear(); sub.Pours.Clear();
        for (int i = sub.Components.Count - 1; i >= 0; i--) if (!keep.Contains(i)) MountingHoles.RemoveComponent(sub, i);
        var map = keep.ToList();   // sub 인덱스 → 원래 인덱스
        foreach (var c in sub.Components) { c.X -= R.X1; c.Y -= R.Y1; }
        foreach (var k in sub.Cutouts) k.Offset(-R.X1, -R.Y1);   // 컷아웃도 영역 좌표로
        foreach (var s in sub.Slots) s.Offset(-R.X1, -R.Y1);
        sub.Width = R.X2 - R.X1; sub.Height = R.Y2 - R.Y1;
        sub.Rules.EdgeClear = 0.3;
        var r = Placer.Place(sub, false, 2, progress, ct);
        for (int k = 0; k < map.Count; k++)
        {
            var o = b.Components[map[k]];
            if (!Movable(o)) continue;
            var s = sub.Components[k];
            o.X = Math.Round(s.X + R.X1, 4); o.Y = Math.Round(s.Y + R.Y1, 4); o.Rot = s.Rot;
        }
        return r;
    }
}
