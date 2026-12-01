// yPCBArtwork - 보드 모서리 고정홀 (회로도에 없는 보드 전용 부품 H1~H4)
namespace YPcb.Core;

public static class MountingHoles
{
    public class Options
    {
        public double Drill = 3.2;      // 구멍 지름 (M3 나사 = 3.2)
        public double Margin = 4.0;     // 보드 모서리에서 구멍 중심까지 (가로·세로 같음)
        public bool Plated;             // true: 도금 구멍 + 동박 링, false: 비도금 (NPTH)
        public double Pad = 6.0;        // 도금일 때 동박 링 바깥 지름
        public double Keep = 6.5;       // 다른 부품이 들어오지 못하는 지름 (나사 머리·와셔), 실크 원
        public bool TL = true, TR = true, BL = true, BR = true;
    }

    public static bool IsHole(Component c) => c.BoardOnly && c.FpName.StartsWith("MH_", StringComparison.Ordinal);

    public static Footprint Make(Options o)
    {
        double pad = o.Plated ? Math.Max(o.Pad, o.Drill + 0.4) : o.Drill;
        double keep = Math.Max(o.Keep, pad);
        var fp = new Footprint
        {
            Name = $"MH_{o.Drill:0.##}{(o.Plated ? "_PTH" : "_NPTH")}",
            Courtyard = new RectD(-keep / 2, -keep / 2, keep / 2, keep / 2)
        };
        fp.Pads.Add(new PadDef { Name = "1", Shape = PadShape.Circle, W = pad, H = pad, Drill = o.Drill });
        fp.Arcs.Add(new[] { 0, 0, keep / 2, 0, 360.0 });
        return fp;
    }

    /// <summary>예전 고정홀(H1~H4 등)을 지우고 모서리에 새로 넣음 (잠금). 넣은 Ref 목록</summary>
    public static List<string> Place(Board b, Options o)
    {
        // 예전 고정홀 제거 (넷이 없으니 넷 목록의 패드 인덱스만 맞춰 줌)
        for (int i = b.Components.Count - 1; i >= 0; i--)
            if (IsHole(b.Components[i])) RemoveComponent(b, i);
        var used = b.Components.Select(c => c.Ref).ToHashSet(StringComparer.OrdinalIgnoreCase);
        string pre = Enumerable.Range(1, 4).Any(k => used.Contains("H" + k)) ? "MH" : "H";
        var pts = new List<(double x, double y)>();
        double m = o.Margin, W = b.Width, H = b.Height;
        if (o.TL) pts.Add((m, m));
        if (o.TR) pts.Add((W - m, m));
        if (o.BL) pts.Add((m, H - m));
        if (o.BR) pts.Add((W - m, H - m));
        var refs = new List<string>();
        int n = 1;
        foreach (var (x, y) in pts)
        {
            while (used.Contains(pre + n)) n++;
            var fp = Make(o);
            var rf = pre + n++;
            b.Components.Add(new Component
            {
                Ref = rf, Value = o.Plated ? $"고정홀 Ø{o.Drill:0.##} 도금" : $"고정홀 Ø{o.Drill:0.##}", FpName = fp.Name, Fp = fp,
                PadNet = new int[fp.Pads.Count], X = x, Y = y, Locked = true, BoardOnly = true
            });
            refs.Add(rf);
        }
        return refs;
    }

    /// <summary>부품 하나 지우기: 넷의 PadRef 부품 번호를 당겨 맞춤</summary>
    public static void RemoveComponent(Board b, int ci)
    {
        b.Components.RemoveAt(ci);
        foreach (var net in b.Nets)
        {
            net.Pads.RemoveAll(p => p.Comp == ci);
            foreach (var p in net.Pads) if (p.Comp > ci) p.Comp--;
        }
    }

    public static int Remove(Board b)
    {
        int k = 0;
        for (int i = b.Components.Count - 1; i >= 0; i--)
            if (IsHole(b.Components[i])) { RemoveComponent(b, i); k++; }
        return k;
    }
}
