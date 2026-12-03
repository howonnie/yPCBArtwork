// yPCBArtwork - 조립 파일: BOM(부품 목록) + 부품 좌표(Pick & Place / CPL) CSV
//  - BOM: 같은 값·풋프린트를 한 줄로 묶어 수량과 부품 번호 목록 (자연 정렬)
//  - CPL: 부품마다 중심 X/Y (mm, 원점 = 보드 왼쪽 아래, 위쪽이 +Y), 면(Top/Bottom), 회전(반시계 +, 0~359)
//    JLCPCB·PCBWay 등 조립 업체가 받는 열 이름 (Designator, Mid X, Mid Y, Layer, Rotation)
//  - 보드 전용 부품(고정홀 등)과 패드가 없는 부품은 뺌
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace YPcb.Core;

public static class Assembly
{
    static readonly CultureInfo IC = CultureInfo.InvariantCulture;

    /// <summary>조립 대상 부품: 보드 전용(고정홀 등)·패드 없는 부품 제외</summary>
    public static IEnumerable<Component> Parts(Board b) => b.Components.Where(c => !c.BoardOnly && c.Fp.Pads.Count > 0);

    /// <summary>R2 &lt; R10 처럼 숫자를 숫자로 비교하는 부품 번호 정렬 키</summary>
    public static string NaturalKey(string s) => Regex.Replace(s ?? "", @"\d+", m => m.Value.PadLeft(8, '0'));

    static string Q(string s)
    {
        s ??= "";
        return s.IndexOfAny(new[] { ',', '"', '\n', '\r' }) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
    }

    /// <summary>CPL 회전: 프로그램 회전(화면에서 시계 방향 +)을 업체 표준(위에서 볼 때 반시계 +)으로</summary>
    public static int CplRotation(Component c) => ((360 - c.Rot) % 360 + 360) % 360;

    /// <summary>BOM 줄: (값, 풋프린트, 면, 부품 번호들)</summary>
    public static List<(string value, string fp, string side, List<string> refs)> BomRows(Board b) =>
        Parts(b).GroupBy(c => (c.Value ?? "", c.FpName ?? ""))
            .Select(g =>
            {
                var refs = g.Select(c => c.Ref).OrderBy(NaturalKey, StringComparer.Ordinal).ToList();
                bool top = g.Any(c => !c.Bottom), bot = g.Any(c => c.Bottom);
                return (g.Key.Item1, g.Key.Item2, top && bot ? "Top+Bottom" : bot ? "Bottom" : "Top", refs);
            })
            .OrderBy(r => NaturalKey(r.refs[0]), StringComparer.Ordinal).ToList();

    public static string BomCsv(Board b)
    {
        var sb = new StringBuilder("Comment,Designator,Footprint,Quantity,Layer\r\n");
        foreach (var (value, fp, side, refs) in BomRows(b))
            sb.Append($"{Q(value)},{Q(string.Join(",", refs))},{Q(fp)},{refs.Count},{side}\r\n");
        return sb.ToString();
    }

    /// <summary>부품 중심 (패드 묶음의 가운데) — 원점이 풋프린트 중심이 아닐 수 있어 패드로 계산</summary>
    public static (double x, double y) Center(Board b, int ci)
    {
        var c = b.Components[ci];
        if (c.Fp.Pads.Count == 0) return (c.X, c.Y);
        double x1 = double.MaxValue, y1 = double.MaxValue, x2 = double.MinValue, y2 = double.MinValue;
        for (int i = 0; i < c.Fp.Pads.Count; i++)
        {
            var p = b.PadWorld(ci, i);
            x1 = Math.Min(x1, p.X - p.W / 2); y1 = Math.Min(y1, p.Y - p.H / 2);
            x2 = Math.Max(x2, p.X + p.W / 2); y2 = Math.Max(y2, p.Y + p.H / 2);
        }
        return ((x1 + x2) / 2, (y1 + y2) / 2);
    }

    public static string CplCsv(Board b)
    {
        var sb = new StringBuilder("Designator,Comment,Footprint,Mid X,Mid Y,Layer,Rotation\r\n");
        var idx = Enumerable.Range(0, b.Components.Count).Where(i => !b.Components[i].BoardOnly && b.Components[i].Fp.Pads.Count > 0)
            .OrderBy(i => NaturalKey(b.Components[i].Ref), StringComparer.Ordinal);
        foreach (int i in idx)
        {
            var c = b.Components[i];
            var (x, y) = Center(b, i);
            sb.Append($"{Q(c.Ref)},{Q(c.Value)},{Q(c.FpName)},{x.ToString("0.###", IC)}mm,{(b.Height - y).ToString("0.###", IC)}mm,{(c.Bottom ? "Bottom" : "Top")},{CplRotation(c)}\r\n");
        }
        return sb.ToString();
    }

    /// <summary>BOM·CPL 두 파일을 base 이름 옆에 저장 (UTF-8 BOM 포함, 엑셀에서 한글이 안 깨짐). 쓴 경로 목록</summary>
    public static List<string> Write(Board b, string basePath)
    {
        var dir = Path.GetDirectoryName(basePath) ?? ".";
        var stem = Path.GetFileNameWithoutExtension(basePath);
        foreach (var suf in new[] { "_BOM", "_CPL" }) if (stem.EndsWith(suf, StringComparison.OrdinalIgnoreCase)) stem = stem[..^suf.Length];
        var enc = new UTF8Encoding(true);
        var bom = Path.Combine(dir, stem + "_BOM.csv"); var cpl = Path.Combine(dir, stem + "_CPL.csv");
        File.WriteAllText(bom, BomCsv(b), enc);
        File.WriteAllText(cpl, CplCsv(b), enc);
        return new() { bom, cpl };
    }
}
