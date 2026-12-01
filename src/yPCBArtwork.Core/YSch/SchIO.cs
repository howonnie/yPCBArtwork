// ySchCAD 1.7.0 의 SchIO / MultiPart 일부 사본 (회로도 역반영용: .ysch 읽기만)
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace YSch.Core;

public static class SchIO
{
    public static readonly JsonSerializerOptions Json = new()
    {
        IncludeFields = true, WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public static Schematic Deserialize(string text)
    {
        var s = JsonSerializer.Deserialize<Schematic>(text, Json) ?? throw new InvalidDataException("빈 파일");
        if (s.Format != "ySchCAD") throw new InvalidDataException("ySchCAD 회로도 파일이 아닙니다");
        if (s.Sheets.Count == 0) s.Sheets.Add(new Sheet());
        MultiPart.Normalize(s.Cache.Values);
        if (s.Version < 2)   // 예전 파일: 십자 끝점은 연결이었으므로 접점을 찍어 그대로 유지
        {
            foreach (var sh in s.Sheets)
                foreach (var (x, y) in Netlister.Crossings(s, sh)) sh.Junctions.Add(new Junction { X = x, Y = y });
            s.Version = 2;
        }
        return s;
    }
}

public static class MultiPart
{
    public static string Letter(int section) => section is >= 0 and < 26 ? ((char)('A' + section)).ToString() : "?" + section;

    static readonly Regex SecDesc = new(@"^(.*) 섹션 ([A-Z])$");

    public static void Normalize(IEnumerable<SymbolDef> symbols)
    {
        var list = symbols.ToList();
        var found = new List<(SymbolDef s, string pkg, int sec)>();
        foreach (var s in list)
        {
            if (s.Package.Length > 0) continue;
            var m = SecDesc.Match(s.Description);
            if (m.Success && Regex.IsMatch(s.Name, "_" + m.Groups[2].Value + @"(_\d+)?$")) found.Add((s, m.Groups[1].Value, m.Groups[2].Value[0] - 'A'));
        }
        foreach (var g in found.GroupBy(f => f.pkg))
        {
            int n = Math.Max(g.Max(f => f.sec) + 1, g.Count());
            if (n < 2) continue;
            foreach (var (s, pkg, sec) in g) { s.Package = pkg; s.Section = sec; s.SectionCount = n; }
        }
    }
}
