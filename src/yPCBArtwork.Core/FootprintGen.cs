// yPCBArtwork - 데이터시트 치수 → 풋프린트 자동 생성 (IPC-7351 nominal 근사)
//  패키지 도면의 치수(e, b, E, E1, D, L …)를 넣으면 랜드(패드)와 실크를 계산한다.
//  결과는 풋프린트 편집기에서 그대로 고칠 수 있다.
//  단위: mm, 원점: 부품 중심, 1번 핀: 왼쪽 위에서 시작해 반시계 방향 (Footprints.cs 와 같은 규칙)
using System.Globalization;

namespace YPcb.Core;

public enum PkgFamily { Chip, Soic, Qfp, Qfn, Dip, Header }

/// <summary>입력 항목 하나 (도면 기호, 이름, 설명)</summary>
public record PkgParam(string Key, string Symbol, string Label, string Help);

public class PackageSpec
{
    public PkgFamily Family;
    public string Name = "";
    public Dictionary<string, double> V = new();
    public double this[string k] { get => V.GetValueOrDefault(k); set => V[k] = value; }

    public PackageSpec() { }
    public PackageSpec(PkgFamily f, string name, params (string k, double v)[] vals)
    {
        Family = f; Name = name;
        foreach (var (k, v) in vals) V[k] = v;
    }
    public PackageSpec Clone() => new() { Family = Family, Name = Name, V = new(V) };
}

public static class FootprintGen
{
    // 랜드 계산 여유 (IPC-7351 nominal 근사)
    const double ToeGull = 0.45, HeelGull = 0.25, ToeChip = 0.45, ToeQfn = 0.3, HeelQfn = 0.05, SilkGap = 0.2;

    public static readonly Dictionary<PkgFamily, string> FamilyNames = new()
    {
        [PkgFamily.Chip] = "칩 2단자 (저항·콘덴서·인덕터)",
        [PkgFamily.Soic] = "2면 걸윙 (SOIC·SSOP·TSSOP·MSOP)",
        [PkgFamily.Qfp] = "4면 걸윙 (QFP·LQFP·TQFP)",
        [PkgFamily.Qfn] = "노리드 (QFN·DFN, 노출 패드)",
        [PkgFamily.Dip] = "관통 2열 (DIP)",
        [PkgFamily.Header] = "핀 헤더 / 커넥터 (관통)",
    };

    public static PkgParam[] Params(PkgFamily f) => f switch
    {
        PkgFamily.Chip => new[]
        {
            new PkgParam("L", "L", "몸체 길이", "단자 끝에서 끝까지의 길이 (예: 2012 → 2.0)"),
            new PkgParam("W", "W", "몸체 폭", "부품 폭 (예: 2012 → 1.25)"),
            new PkgParam("T", "T (a)", "단자 길이", "양 끝 전극(단자) 한쪽의 길이 (예: 2012 → 0.5)"),
            new PkgParam("S", "-", "실크 모양", "0 = 사각형 (저항), 1 = 위·아래 가로선 (콘덴서), 2 = 사각형 + 1번 쪽 극성 선 (다이오드·탄탈)"),
        },
        PkgFamily.Soic => new[]
        {
            new PkgParam("N", "N", "핀 수", "전체 핀 수 (양쪽 합)"),
            new PkgParam("e", "e", "핀 간격 (pitch)", "이웃 핀 중심 간격"),
            new PkgParam("E", "E (HE)", "리드 끝-끝 폭", "양쪽 리드 끝에서 끝까지 (lead span)"),
            new PkgParam("E1", "E1", "몸체 폭", "플라스틱 몸체 폭"),
            new PkgParam("D", "D", "몸체 길이", "핀이 늘어선 방향의 몸체 길이"),
            new PkgParam("b", "b", "리드 폭", "리드 한 개의 폭"),
            new PkgParam("Lp", "L (Lp)", "리드 발 길이", "기판에 닿는 리드 끝부분 길이"),
        },
        PkgFamily.Qfp => new[]
        {
            new PkgParam("N", "N", "핀 수", "전체 핀 수"),
            new PkgParam("Ns", "-", "왼쪽 한 변 핀 수", "왼쪽/오른쪽 변의 핀 수 (정사각형이면 N/4). 위/아래 변 = (N - 2×이 값)/2"),
            new PkgParam("e", "e", "핀 간격 (pitch)", "이웃 핀 중심 간격"),
            new PkgParam("HD", "HD (D)", "리드 끝-끝 (가로)", "왼쪽 리드 끝에서 오른쪽 리드 끝까지"),
            new PkgParam("HE", "HE (E)", "리드 끝-끝 (세로)", "위 리드 끝에서 아래 리드 끝까지"),
            new PkgParam("D1", "D1", "몸체 가로", "플라스틱 몸체 가로 길이"),
            new PkgParam("E1", "E1", "몸체 세로", "플라스틱 몸체 세로 길이"),
            new PkgParam("b", "b", "리드 폭", "리드 한 개의 폭"),
            new PkgParam("Lp", "L (Lp)", "리드 발 길이", "기판에 닿는 리드 끝부분 길이"),
        },
        PkgFamily.Qfn => new[]
        {
            new PkgParam("N", "N", "핀 수", "노출 패드를 뺀 핀 수"),
            new PkgParam("Ns", "-", "왼쪽 한 변 핀 수", "왼쪽/오른쪽 변의 핀 수. 정사각형 QFN 이면 N/4, DFN 이면 N/2 (위/아래 변 0)"),
            new PkgParam("e", "e", "핀 간격 (pitch)", "이웃 핀 중심 간격"),
            new PkgParam("D", "D", "몸체 가로", "몸체 가로 길이"),
            new PkgParam("E", "E", "몸체 세로", "몸체 세로 길이"),
            new PkgParam("b", "b", "단자 폭", "단자 한 개의 폭"),
            new PkgParam("Lp", "L", "단자 길이", "몸체 가장자리에서 안쪽으로 들어간 단자 길이"),
            new PkgParam("D2", "D2", "노출 패드 가로", "바닥 방열(노출) 패드 가로. 0 이면 없음"),
            new PkgParam("E2", "E2", "노출 패드 세로", "바닥 방열(노출) 패드 세로. 0 이면 없음"),
        },
        PkgFamily.Dip => new[]
        {
            new PkgParam("N", "N", "핀 수", "전체 핀 수"),
            new PkgParam("e", "e", "핀 간격", "보통 2.54"),
            new PkgParam("E", "eA (E)", "열 간격", "두 열의 핀 중심 간격 (300mil = 7.62, 600mil = 15.24)"),
            new PkgParam("b", "b", "리드 굵기", "기판에 꽂히는 리드 폭/지름 → 드릴 = 이 값 + 0.3"),
            new PkgParam("D", "D", "몸체 길이", "몸체 길이 (0 이면 핀 수로 계산)"),
        },
        PkgFamily.Header => new[]
        {
            new PkgParam("R", "-", "핀 줄 수 (세로)", "한 줄에 늘어선 핀 수"),
            new PkgParam("C", "-", "열 수 (가로)", "1 = 1열, 2 = 2열"),
            new PkgParam("e", "e", "핀 간격", "보통 2.54, 2.0, 1.27"),
            new PkgParam("b", "b", "핀 굵기", "핀 지름/폭 (정사각 핀 0.64 → 드릴 1.0)"),
        },
        _ => Array.Empty<PkgParam>()
    };

    static double R2(double v) => Math.Round(v, 2);
    static double R3(double v) => Math.Round(v, 3);

    static PadDef Smd(int name, double x, double y, double w, double h) =>
        new() { Name = name.ToString(), X = R3(x), Y = R3(y), W = R2(w), H = R2(h), Shape = PadShape.Rect, Smd = true };
    static PadDef Th(int name, double x, double y, double d, double drill, bool square) =>
        new() { Name = name.ToString(), X = R3(x), Y = R3(y), W = R2(d), H = R2(d), Drill = R2(drill), Shape = square ? PadShape.Rect : PadShape.Circle };

    /// <summary>미세 피치에서 이웃 패드 사이가 0.2mm 이상 되도록 패드 폭 제한</summary>
    static double PadWidth(double b, double e) => Math.Max(0.15, Math.Min(b + (e > 0.65 ? 0.2 : 0.15), e - 0.2));

    /// <summary>걸윙 랜드: (패드 중심 거리(중심에서), 패드 길이)</summary>
    static (double c, double len) GullLand(double span, double lp)
    {
        double z = span + 2 * ToeGull, g = Math.Max(0.4, span - 2 * lp - 2 * HeelGull);
        return ((z + g) / 4, (z - g) / 2);
    }

    /// <summary>실크 사각형 (1번 핀이 있는 왼쪽 위 모서리는 비스듬히 잘라 표시)</summary>
    static IEnumerable<double[]> ChamferRect(double x1, double y1, double x2, double y2, double ch)
    {
        ch = Math.Min(ch, Math.Min(x2 - x1, y2 - y1) / 3);
        return new[]
        {
            new[] { x1 + ch, y1, x2, y1 }, new[] { x2, y1, x2, y2 }, new[] { x2, y2, x1, y2 }, new[] { x1, y2, x1, y1 + ch }, new[] { x1, y1 + ch, x1 + ch, y1 }
        }.Select(s => s.Select(R3).ToArray());
    }

    /// <summary>치수로 풋프린트 생성. warnings 에 확인할 점을 담는다</summary>
    public static Footprint Build(PackageSpec s, List<string>? warnings = null)
    {
        warnings ??= new();
        var fp = new Footprint { Name = s.Name.Trim().Length > 0 ? s.Name.Trim() : "NEW" };
        switch (s.Family)
        {
            case PkgFamily.Chip:
            {
                double L = s["L"], W = s["W"], T = s["T"];
                if (L <= 0 || W <= 0 || T <= 0 || 2 * T >= L) { warnings.Add("L, W, T 를 확인하세요 (2T < L)"); break; }
                double z = L + 2 * ToeChip, g = Math.Max(0.2, L - 2 * T), len = (z - g) / 2, c = (z + g) / 4, w = W + 0.1;
                fp.Pads.Add(Smd(1, -c, 0, len, w)); fp.Pads.Add(Smd(2, c, 0, len, w));
                double sx = R2(c + len / 2 + 0.25), sy = R2(Math.Max(w, W) / 2 + 0.25);
                int style = (int)s["S"];
                if (style == 1) fp.Silk.AddRange(new[] { new[] { -sx, -sy, sx, -sy }, new[] { -sx, sy, sx, sy } });
                else fp.Silk.AddRange(FootprintLibrary.SilkRect(-sx, -sy, sx, sy));
                if (style == 2) fp.Silk.Add(new[] { R2(-sx + 0.25), -sy, R2(-sx + 0.25), sy });
                break;
            }
            case PkgFamily.Soic:
            {
                int n = (int)s["N"]; double e = s["e"], E = s["E"], E1 = s["E1"], D = s["D"], b = s["b"], lp = s["Lp"];
                if (n < 2 || n % 2 != 0 || e <= 0 || E <= 0 || lp <= 0) { warnings.Add("N(짝수), e, E, L 을 확인하세요"); break; }
                var (c, len) = GullLand(E, lp);
                double w = PadWidth(b, e);
                int half = n / 2; double y0 = -(half - 1) * e / 2;
                for (int i = 0; i < half; i++) fp.Pads.Add(Smd(i + 1, -c, y0 + i * e, len, w));
                for (int i = 0; i < half; i++) fp.Pads.Add(Smd(half + i + 1, c, -y0 - i * e, len, w));
                double inner = c - len / 2;
                double sx = Math.Min(E1 > 0 ? E1 / 2 : inner, inner - SilkGap), sy = Math.Max(D / 2, -y0 + w / 2 + SilkGap + 0.1);
                if (sx < 0.3) warnings.Add("패드 안쪽 간격이 좁아 실크를 몸체 크기로 그리지 못했습니다");
                fp.Silk.AddRange(ChamferRect(-sx, -sy, sx, sy, 0.8));
                if (D > 0 && (half - 1) * e + w > D + 0.6) warnings.Add($"핀 {half}개 × 간격 {e} 가 몸체 길이 D={D} 보다 깁니다");
                break;
            }
            case PkgFamily.Qfp:
            case PkgFamily.Qfn:
            {
                bool qfn = s.Family == PkgFamily.Qfn;
                int n = (int)s["N"], ns = (int)s["Ns"]; double e = s["e"], b = s["b"], lp = s["Lp"];
                if (ns <= 0) ns = n / 4;
                int nt = (n - 2 * ns) / 2;
                if (n <= 0 || e <= 0 || lp <= 0 || ns <= 0 || nt < 0 || 2 * ns + 2 * nt != n) { warnings.Add("N, 한 변 핀 수, e, L 을 확인하세요 (N = 2×왼쪽 + 2×위쪽)"); break; }
                double cx, cy, lenX, lenY;   // 왼/오른 변 패드 중심 x, 위/아래 변 패드 중심 y, 패드 길이
                double bodyX = qfn ? s["D"] : s["D1"], bodyY = qfn ? s["E"] : s["E1"];
                if (qfn)
                {
                    // 노리드: 바깥은 몸체보다 ToeQfn 만큼, 안쪽은 단자 끝보다 HeelQfn 만큼
                    double ox = bodyX / 2 + ToeQfn, ix = bodyX / 2 - lp - HeelQfn, oy = bodyY / 2 + ToeQfn, iy = bodyY / 2 - lp - HeelQfn;
                    cx = (ox + ix) / 2; lenX = ox - ix; cy = (oy + iy) / 2; lenY = oy - iy;
                }
                else
                {
                    (cx, lenX) = GullLand(s["HD"], lp);
                    (cy, lenY) = GullLand(s["HE"] > 0 ? s["HE"] : s["HD"], lp);
                }
                double w = PadWidth(b, e);
                double oL = (ns - 1) * e / 2, oT = (nt - 1) * e / 2;
                if (nt > 0)
                {
                    // 모서리에서 옆 변 끝 패드와 0.2mm 이상 떨어지도록 패드 안쪽 끝을 바깥으로 줄임
                    double minIx = oT + w / 2 + 0.2, minIy = oL + w / 2 + 0.2;
                    double ix = cx - lenX / 2, iy = cy - lenY / 2;
                    if (ix < minIx) { double ox = cx + lenX / 2; cx = (ox + minIx) / 2; lenX = ox - minIx; warnings.Add("모서리 패드 간격 때문에 패드 안쪽 길이를 줄였습니다"); }
                    if (iy < minIy) { double oy = cy + lenY / 2; cy = (oy + minIy) / 2; lenY = oy - minIy; }
                    if (lenX < 0.3 || lenY < 0.3) warnings.Add("패드가 너무 짧습니다 — 핀 수와 몸체 크기를 확인하세요");
                }
                int k = 1;
                for (int i = 0; i < ns; i++) fp.Pads.Add(Smd(k++, -cx, -oL + i * e, lenX, w));       // 왼쪽: 위 → 아래
                for (int i = 0; i < nt; i++) fp.Pads.Add(Smd(k++, -oT + i * e, cy, w, lenY));       // 아래: 왼 → 오른
                for (int i = 0; i < ns; i++) fp.Pads.Add(Smd(k++, cx, oL - i * e, lenX, w));        // 오른쪽: 아래 → 위
                for (int i = 0; i < nt; i++) fp.Pads.Add(Smd(k++, oT - i * e, -cy, w, lenY));      // 위: 오른 → 왼
                if (qfn && s["D2"] > 0 && s["E2"] > 0)
                {
                    fp.Pads.Add(Smd(k, 0, 0, s["D2"], s["E2"]));
                    double gapX = cx - lenX / 2 - s["D2"] / 2, gapY = nt > 0 ? cy - lenY / 2 - s["E2"] / 2 : 9;
                    if (Math.Min(gapX, gapY) < 0.2) warnings.Add("노출 패드와 단자 패드 사이가 0.2mm 보다 좁습니다 — D2/E2 를 확인하세요");
                    warnings.Add($"노출 패드는 {k}번 패드입니다. 회로도에서 GND 핀 등으로 연결하려면 그 핀 번호를 {k} 로 맞추세요");
                }
                if (qfn)
                {
                    // 몸체 모서리 괄호 모양 (패드에 닿지 않는 부분만) + 1번 핀 쪽 사선
                    double sx = bodyX / 2 + 0.15, sy = bodyY / 2 + 0.15;
                    double ex = Math.Max(oT + w / 2 + SilkGap + 0.1, 0) , ey = oL + w / 2 + SilkGap + 0.1;
                    if (nt == 0) ex = 0;
                    if (sx - ex > 0.2)
                        foreach (var y in new[] { -sy, sy }) { fp.Silk.Add(new[] { R3(-sx), R3(y), R3(-ex), R3(y) }); fp.Silk.Add(new[] { R3(ex), R3(y), R3(sx), R3(y) }); }
                    if (sy - ey > 0.2)
                        foreach (var x in new[] { -sx, sx }) { fp.Silk.Add(new[] { R3(x), R3(-sy), R3(x), R3(-ey) }); fp.Silk.Add(new[] { R3(x), R3(ey), R3(x), R3(sy) }); }
                    if (FootprintLibrary.InnerPin1Spot(fp, 0.15) is { } d1) fp.Arcs.Add(new[] { d1.X, d1.Y, 0.15, 0, 360 });   // 1번 핀 점 (몸체 안쪽)
                }
                else
                {
                    double ix = cx - lenX / 2 - SilkGap, iy = cy - lenY / 2 - SilkGap;
                    double sx = Math.Min(bodyX > 0 ? bodyX / 2 : ix, ix), sy = Math.Min(bodyY > 0 ? bodyY / 2 : iy, iy);
                    fp.Silk.AddRange(ChamferRect(-sx, -sy, sx, sy, 1.0));
                }
                if (bodyX > 0 && 2 * (oT + w / 2) > bodyX + 0.6 || bodyY > 0 && 2 * (oL + w / 2) > bodyY + 0.6) warnings.Add("핀 수 × 간격이 몸체보다 깁니다 — 한 변 핀 수나 e 를 확인하세요");
                break;
            }
            case PkgFamily.Dip:
            {
                int n = (int)s["N"]; double e = s["e"], E = s["E"], b = s["b"];
                if (n < 2 || n % 2 != 0 || e <= 0 || E <= 0) { warnings.Add("N(짝수), e, 열 간격을 확인하세요"); break; }
                double drill = Math.Ceiling((b + 0.3) / 0.05) * 0.05, pad = Math.Max(1.6, drill + 0.7);
                if (pad > e - 0.25) { pad = e - 0.25; warnings.Add($"패드 지름을 {pad:0.##}mm 로 줄였습니다 (핀 간격)"); }
                int half = n / 2; double y0 = -(half - 1) * e / 2;
                for (int i = 0; i < half; i++) fp.Pads.Add(Th(i + 1, -E / 2, y0 + i * e, pad, drill, i == 0));
                for (int i = 0; i < half; i++) fp.Pads.Add(Th(half + i + 1, E / 2, -y0 - i * e, pad, drill, false));
                double sx = E / 2 - pad / 2 - 0.3, sy = Math.Max(s["D"] / 2, -y0 + e / 2);
                fp.Silk.AddRange(FootprintLibrary.SilkRect(R3(-sx), R3(-sy), R3(sx), R3(sy)));
                fp.Arcs.Add(new[] { 0, R3(-sy), 0.6, 0, 180 });   // 1번 쪽 반달 홈
                break;
            }
            case PkgFamily.Header:
            {
                int rows = (int)s["R"], cols = Math.Max(1, (int)s["C"]); double e = s["e"], b = s["b"];
                if (rows < 1 || e <= 0) { warnings.Add("핀 줄 수와 간격을 확인하세요"); break; }
                double drill = Math.Ceiling(((b > 0 ? b * 1.2 : 0.64 * 1.2) + 0.2) / 0.05) * 0.05, pad = Math.Min(Math.Max(drill + 0.7, 1.2), e - 0.25);
                double x0 = -(cols - 1) * e / 2, y0 = -(rows - 1) * e / 2; int k = 1;
                for (int r = 0; r < rows; r++)
                    for (int c = 0; c < cols; c++) { fp.Pads.Add(Th(k, x0 + c * e, y0 + r * e, pad, drill, k == 1)); k++; }
                double sx = cols * e / 2, sy = rows * e / 2;
                fp.Silk.AddRange(FootprintLibrary.SilkRect(R3(-sx), R3(-sy), R3(sx), R3(sy)));
                break;
            }
        }
        if (fp.Pads.Count == 0) fp.Pads.Add(Smd(1, 0, 0, 1, 1));
        FootprintLibrary.UpdateCourtyard(fp);
        return fp;
    }

    // ---------- 기본 풋프린트 ----------
    //  JEDEC 대표 치수(nominal). 라이브러리가 처음 만들어질 때 넣는다.
    static PackageSpec Soic(string name, int n, double e, double E, double E1, double D, double b, double lp) =>
        new(PkgFamily.Soic, name, ("N", n), ("e", e), ("E", E), ("E1", E1), ("D", D), ("b", b), ("Lp", lp));
    static PackageSpec Qfp(string name, int n, double e, double span, double body, double b) =>
        new(PkgFamily.Qfp, name, ("N", n), ("Ns", n / 4), ("e", e), ("HD", span), ("HE", span), ("D1", body), ("E1", body), ("b", b), ("Lp", 0.6));
    static PackageSpec Qfn(string name, int n, double body, double e, double ep) =>
        new(PkgFamily.Qfn, name, ("N", n), ("Ns", n / 4), ("e", e), ("D", body), ("E", body), ("b", 0.25), ("Lp", 0.4), ("D2", ep), ("E2", ep));
    static PackageSpec Dip(int n, double rowSpan) =>
        new(PkgFamily.Dip, "DIP" + n, ("N", n), ("e", 2.54), ("E", rowSpan), ("b", 0.5), ("D", 0));

    /// <summary>패키지 치수 예시 (마법사의 '시작 값')</summary>
    public static List<PackageSpec> Presets()
    {
        var o = new List<PackageSpec>();
        foreach (var (code, d) in new[] { ("1005", new[] { 1.0, 0.5, 0.25 }), ("1608", new[] { 1.6, 0.8, 0.35 }), ("2012", new[] { 2.0, 1.25, 0.5 }), ("3216", new[] { 3.2, 1.6, 0.5 }), ("3225", new[] { 3.2, 2.5, 0.5 }) })
            o.Add(new PackageSpec(PkgFamily.Chip, "R" + code, ("L", d[0]), ("W", d[1]), ("T", d[2]), ("S", 0)));
        o.Add(Soic("SOIC8", 8, 1.27, 6.0, 3.9, 4.9, 0.42, 0.84));
        o.Add(Soic("SOIC14", 14, 1.27, 6.0, 3.9, 8.65, 0.42, 0.84));
        o.Add(Soic("SOIC16", 16, 1.27, 6.0, 3.9, 9.9, 0.42, 0.84));
        o.Add(Soic("SOIC16W", 16, 1.27, 10.3, 7.5, 10.3, 0.42, 0.84));
        o.Add(Soic("SOIC20W", 20, 1.27, 10.3, 7.5, 12.8, 0.42, 0.84));
        o.Add(Soic("SSOP20", 20, 0.65, 7.8, 5.3, 7.2, 0.3, 0.75));
        o.Add(Soic("SSOP28", 28, 0.65, 7.8, 5.3, 10.2, 0.3, 0.75));
        foreach (var (n, d) in new[] { (8, 3.0), (14, 5.0), (16, 5.0), (20, 6.5), (24, 7.8), (28, 9.7) })
            o.Add(Soic("TSSOP" + n, n, 0.65, 6.4, 4.4, d, 0.25, 0.6));
        o.Add(Soic("MSOP8", 8, 0.65, 4.9, 3.0, 3.0, 0.3, 0.55));
        o.Add(Soic("MSOP10", 10, 0.5, 4.9, 3.0, 3.0, 0.23, 0.55));
        o.Add(Qfp("LQFP32", 32, 0.8, 9.0, 7.0, 0.37));
        o.Add(Qfp("LQFP44", 44, 0.8, 12.0, 10.0, 0.37));
        o.Add(Qfp("LQFP48", 48, 0.5, 9.0, 7.0, 0.22));
        o.Add(Qfp("LQFP64", 64, 0.5, 12.0, 10.0, 0.22));
        o.Add(Qfp("LQFP100", 100, 0.5, 16.0, 14.0, 0.22));
        o.Add(Qfp("LQFP144", 144, 0.5, 22.0, 20.0, 0.22));
        o.Add(Qfp("TQFP32", 32, 0.8, 9.0, 7.0, 0.37));
        o.Add(Qfp("TQFP44", 44, 0.8, 12.0, 10.0, 0.37));
        o.Add(Qfn("QFN16", 16, 3.0, 0.5, 1.7));
        o.Add(Qfn("QFN20", 20, 4.0, 0.5, 2.6));
        o.Add(Qfn("QFN24", 24, 4.0, 0.5, 2.6));
        o.Add(Qfn("QFN32", 32, 5.0, 0.5, 3.45));
        o.Add(Qfn("QFN48", 48, 7.0, 0.5, 5.15));
        foreach (var n in new[] { 8, 14, 16, 18, 20, 24 }) o.Add(Dip(n, 7.62));
        foreach (var n in new[] { 28, 40 }) o.Add(Dip(n, 15.24));
        foreach (var r in new[] { 2, 3, 4, 5, 6, 8, 10 }) o.Add(new PackageSpec(PkgFamily.Header, $"HDR1X{r}", ("R", r), ("C", 1), ("e", 2.54), ("b", 0.64)));
        foreach (var r in new[] { 3, 5, 10 }) o.Add(new PackageSpec(PkgFamily.Header, $"HDR2X{r}", ("R", r), ("C", 2), ("e", 2.54), ("b", 0.64)));
        return o;
    }

    /// <summary>라이브러리에 미리 넣는 풋프린트 전체</summary>
    public static List<Footprint> Standard()
    {
        var list = Presets().Where(p => p.Family != PkgFamily.Chip).Select(p => Build(p)).ToList();
        // 칩 저항/콘덴서: 미터(2012) 와 인치(0805) 이름 모두
        var imperial = new Dictionary<string, string> { ["1005"] = "0402", ["1608"] = "0603", ["2012"] = "0805", ["3216"] = "1206" };
        foreach (var t in FootprintLibrary.TemplateNames.Where(t => t != "빈 풋프린트"))
        {
            var f = FootprintLibrary.Template(t);
            list.Add(f);
            var code = f.Name[1..];
            if (imperial.TryGetValue(code, out var imp)) { var g = FootprintLibrary.Clone(f); g.Name = f.Name[0] + imp; list.Add(g); }
        }
        // SOT/SOD/SMA/TO 등 핀 위치가 정해진 패키지는 기존 생성기 모양 (패드에 걸친 실크만 잘라 냄)
        foreach (var name in new[] { "SOT23", "SOT23-5", "SOT23-6", "SOT223", "SOD123", "SOD323", "SMA", "SMB", "SMC", "TO92", "TO220", "HC49" })
            if (Footprints.Parametric(name) is { } f) { ClipSilk(f); list.Add(f); }
        // DINKLE ECH350V 헤더 (3.5mm 피치, 2~8핀)
        for (int n = 2; n <= 8; n++) list.Add(Ech350v(n));
        for (int n = 2; n <= 8; n++) list.Add(Smw250(n));
        // SMD 알루미늄 전해콘덴서 (삼영 MVK 등 VC 타입) — 이름은 Value 표기('6.3pi')와 같게
        foreach (var (name, A, a, b, c) in new[] { ("4PI", 4.3, 1.0, 2.6, 1.6), ("5PI", 5.3, 1.4, 3.0, 1.6), ("6.3PI", 6.6, 1.9, 3.5, 1.6), ("8PI", 8.3, 2.3, 4.5, 1.6), ("10PI", 10.3, 4.5, 4.4, 2.2) })
            list.Add(SmdEcap(name, A, a, b, c));
        // 탄탈 콘덴서 (AVX TAJ 등, EIA Metric): L, W, W1(단자 폭), A(단자 길이)
        foreach (var (code, L, W, W1, A) in new[] { ("3216", 3.2, 1.6, 1.2, 0.8), ("3528", 3.5, 2.8, 2.2, 0.8), ("6032", 6.0, 3.2, 2.2, 1.3), ("7343", 7.3, 4.3, 2.4, 1.3), ("7361", 7.3, 6.1, 3.1, 1.3) })
            list.Add(Tantal("TT" + code, L, W, W1, A));
        // DINKLE 5EHDVC 헤더 (5.0mm 피치, 2~5핀)
        for (int n = 2; n <= 5; n++) list.Add(Ehdvc5(n));
        // USB-C 16핀 (HRO TYPE-C-31-M-12, LCSC C165948) — 회로도 Value 'USBC_16P' 로도 찾도록 같은 모양을 두 이름으로
        list.Add(Abm3());
        list.Add(Lqh3np());
        var usb = UsbC16Hro();
        list.Add(usb);
        var usb2 = FootprintLibrary.Clone(usb); usb2.Name = "USBC_16P"; list.Add(usb2);
        // 2026-12-06: YPC20A-MAIN V1.0 / DUTCHCOFFEE 거버에서 발췌한 모양이 기본 (같은 이름은 바꾸고, 없던 것은 추가)
        foreach (var f in Ypc20Footprints.All())
        {
            int i = list.FindIndex(x => string.Equals(x.Name, f.Name, StringComparison.OrdinalIgnoreCase));
            if (i >= 0) list[i] = f; else list.Add(f);
        }
        return list;
    }

    /// <summary>DINKLE 5EHDVC-0nP: 피치 5.0, 구멍 1.6~1.7(→1.7), 패드 2.8, 몸체 5(n-1)+6.6 × 8.47 (핀 줄을 몸체 가운데로 가정)</summary>
    public static Footprint Ehdvc5(int n)
    {
        const double p = 5.0, pad = 2.8, drill = 1.7;
        var fp = new Footprint { Name = $"5EHDVC-{n:00}P" };
        double x0 = -p * (n - 1) / 2;
        for (int i = 0; i < n; i++)
            fp.Pads.Add(new PadDef { Name = (i + 1).ToString(), X = x0 + i * p, Y = 0, W = pad, H = pad, Drill = drill, Shape = i == 0 ? PadShape.Rect : PadShape.Circle });
        double hx = p * (n - 1) / 2 + 3.3, hy = 8.47 / 2;
        fp.Silk.AddRange(new[] { new[] { -hx, -hy, hx, -hy }, new[] { hx, -hy, hx, hy }, new[] { hx, hy, -hx, hy }, new[] { -hx, hy, -hx, -hy } });
        ClipSilk(fp);
        FootprintLibrary.UpdateCourtyard(fp);
        return fp;
    }

    /// <summary>
    /// USB-C 16핀 리셉터클 HRO TYPE-C-31-M-12 (LCSC C165948). 패드 좌표는 KiCad 라이브러리(USB_C_Receptacle_HRO_TYPE-C-31-M-12)와 같음.
    /// 위쪽(-y)이 신호 패드, 아래쪽(+y)이 꽂는 입구(보드 가장자리 쪽). 핀 번호는 회로도 1~16:
    /// 1 A1, 2 B12, 3 A4, 4 B9, 5 B8, 6 A5, 7 B7, 8 A6, 9 A7, 10 B6, 11 A8, 12 B5, 13 B4, 14 A9, 15 B1, 16 A12.
    /// 쉴드 다리 S1~S4 는 타원 슬롯(도금), 위치 고정 구멍 H1/H2 는 Ø0.65 비도금.
    /// </summary>
    /// <summary>Abracon ABM3 크리스털 5.0×3.2mm, 2패드 (ABM3-8.000MHZ-D2Y-T 등). 패드 1.9×2.4 @ ±2.05 (KiCad 와 같음)</summary>
    public static Footprint Abm3()
    {
        var fp = new Footprint { Name = "ABM3" };
        fp.Pads.Add(new PadDef { Name = "1", X = -2.05, Y = 0, W = 1.9, H = 2.4, Shape = PadShape.Rect, Smd = true });
        fp.Pads.Add(new PadDef { Name = "2", X = 2.05, Y = 0, W = 1.9, H = 2.4, Shape = PadShape.Rect, Smd = true });
        double hx = 2.95, hy = 1.8;
        fp.Silk.AddRange(new[]
        {
            new[] { -hx, -hy, hx, -hy }, new[] { hx, -hy, hx, hy }, new[] { hx, hy, -hx, hy }, new[] { -hx, hy, -hx, -hy },
            new[] { -hx - 0.4, -hy, -hx - 0.4, hy },   // 1번 쪽 표시
        });
        ClipSilk(fp);
        FootprintLibrary.UpdateCourtyard(fp);
        return fp;
    }

    /// <summary>
    /// Murata LQH3NP 파워 인덕터 3.0×3.0mm, 2패드 (LQH3NPN2R2MJ0/MM0 등, 두께 1.1/1.4 공통).
    /// Murata 표준 랜드: 패드 1.4(길이)×3.0(폭), 패드 사이 0.8 → 중심 간격 2.2mm. 전극 0.9±0.2.
    /// </summary>
    public static Footprint Lqh3np()
    {
        var fp = new Footprint { Name = "LQH3NP" };
        fp.Pads.Add(new PadDef { Name = "1", X = -1.1, Y = 0, W = 1.4, H = 3.0, Shape = PadShape.Rect, Smd = true });
        fp.Pads.Add(new PadDef { Name = "2", X = 1.1, Y = 0, W = 1.4, H = 3.0, Shape = PadShape.Rect, Smd = true });
        double hx = 1.6, hy = 1.75;   // 몸체 3.0×3.0 바깥 (실크는 패드에 걸친 부분이 잘려 위·아래 줄만 남음)
        fp.Silk.AddRange(new[] { new[] { -hx, -hy, hx, -hy }, new[] { hx, -hy, hx, hy }, new[] { hx, hy, -hx, hy }, new[] { -hx, hy, -hx, -hy } });
        ClipSilk(fp);
        FootprintLibrary.UpdateCourtyard(fp);
        return fp;
    }

    public static Footprint UsbC16Hro()
    {
        var fp = new Footprint { Name = "TYPE-C-31-M-12" };
        const double y = -4.045, h = 1.45;
        foreach (var (name, x, w) in new[] {
            ("1", -3.25, 0.6), ("2", -3.25, 0.6), ("3", -2.45, 0.6), ("4", -2.45, 0.6), ("5", -1.75, 0.3), ("6", -1.25, 0.3), ("7", -0.75, 0.3), ("8", -0.25, 0.3),
            ("9", 0.25, 0.3), ("10", 0.75, 0.3), ("11", 1.25, 0.3), ("12", 1.75, 0.3), ("13", 2.45, 0.6), ("14", 2.45, 0.6), ("15", 3.25, 0.6), ("16", 3.25, 0.6) })
            fp.Pads.Add(new PadDef { Name = name, X = x, Y = y, W = w, H = h, Shape = PadShape.Rect, Smd = true });
        // 쉴드: 패드 1.0×2.1 / 슬롯 0.6×1.7, 패드 1.0×1.6 / 슬롯 0.6×1.2 (타원 TH 패드 = 슬롯 구멍)
        foreach (var sx in new[] { -4.32, 4.32 })
        {
            fp.Pads.Add(new PadDef { Name = sx < 0 ? "S1" : "S2", X = sx, Y = -3.13, W = 1.0, H = 2.1, Drill = 0.6, Shape = PadShape.Oval });
            fp.Pads.Add(new PadDef { Name = sx < 0 ? "S3" : "S4", X = sx, Y = 1.05, W = 1.0, H = 1.6, Drill = 0.6, Shape = PadShape.Oval });
        }
        // 위치 고정 핀 구멍 (비도금: 패드 크기 = 구멍 크기)
        foreach (var hx in new[] { -2.89, 2.89 })
            fp.Pads.Add(new PadDef { Name = hx < 0 ? "H1" : "H2", X = hx, Y = -2.6, W = 0.65, H = 0.65, Drill = 0.65, Shape = PadShape.Circle });
        // 몸체 8.94 × 7.35, 입구 쪽 굵은 선 두 줄
        double bx = 4.47, top = -3.65, bot = 3.7;
        fp.Silk.AddRange(new[]
        {
            new[] { -bx, top, -bx, bot }, new[] { bx, top, bx, bot }, new[] { -bx, bot, bx, bot }, new[] { -bx, bot - 0.15, bx, bot - 0.15 },
            new[] { -bx, top, -3.7, top }, new[] { 3.7, top, bx, top },
        });
        ClipSilk(fp);
        FootprintLibrary.UpdateCourtyard(fp);
        return fp;
    }

    /// <summary>SMD 탄탈: 패드 폭 = W1+0.15, 바깥 끝 = L/2+0.55, 안쪽 끝 = L/2-A-0.1. 1번 = + (왼쪽 굵은 선 + '+' 기호)</summary>
    public static Footprint Tantal(string name, double L, double W, double W1, double A)
    {
        var fp = new Footprint { Name = name };
        double outer = L / 2 + 0.55, inner = L / 2 - A - 0.1, len = outer - inner, cx = (outer + inner) / 2, pw = W1 + 0.15;
        fp.Pads.Add(new PadDef { Name = "1", X = -cx, Y = 0, W = len, H = pw, Shape = PadShape.Rect, Smd = true });
        fp.Pads.Add(new PadDef { Name = "2", X = cx, Y = 0, W = len, H = pw, Shape = PadShape.Rect, Smd = true });
        double hx = outer + 0.25, hy = Math.Max(W, pw) / 2 + 0.2;
        FootprintLibrary.TantalSilk(fp, Math.Round(hx, 3), Math.Round(hy, 3));   // + 쪽 굵은 선, - 쪽 가는 선, '+' 기호
        ClipSilk(fp);
        FootprintLibrary.UpdateCourtyard(fp);
        return fp;
    }

    /// <summary>DINKLE ECH350V-0n: 피치 3.5, 구멍 Ø1.4~1.6(→1.5), 몸체 3.5(n-1)+4.3 × 7.0, 핀 줄에서 한쪽 4.2 / 반대쪽 2.8</summary>
    /// <summary>연호 SMW250-nn 웨이퍼 (2.5mm 피치, 스트레이트 DIP). 몸체 길이 D = (n-1)·2.5 + 4.9 (데이터시트 표).
    /// 몸체 깊이 5.0, 핀 줄은 가운데로 가정 — 홀 Ø1.0 / 패드 Ø1.7</summary>
    public static Footprint Smw250(int n)
    {
        const double p = 2.5, pad = 1.7, drill = 1.0;
        var fp = new Footprint { Name = $"SMW250-{n:00}" };
        double x0 = -p * (n - 1) / 2;
        for (int i = 0; i < n; i++)
            fp.Pads.Add(new PadDef { Name = (i + 1).ToString(), X = x0 + i * p, Y = 0, W = pad, H = pad, Drill = drill, Shape = i == 0 ? PadShape.Rect : PadShape.Circle });
        double hx = p * (n - 1) / 2 + 2.45, top = -2.5, bot = 2.5;
        fp.Silk.AddRange(new[]
        {
            new[] { -hx, top, hx, top }, new[] { hx, top, hx, bot }, new[] { hx, bot, -hx, bot }, new[] { -hx, bot, -hx, top },
            new[] { -hx, top + 0.8, hx, top + 0.8 },   // 플러그 꽂는 쪽 표시선
        });
        ClipSilk(fp);
        FootprintLibrary.UpdateCourtyard(fp);
        return fp;
    }

    public static Footprint Ech350v(int n)
    {
        const double p = 3.5, pad = 2.4, drill = 1.5;
        var fp = new Footprint { Name = $"ECH350V-{n:00}" };
        double x0 = -p * (n - 1) / 2;
        for (int i = 0; i < n; i++)
            fp.Pads.Add(new PadDef { Name = (i + 1).ToString(), X = x0 + i * p, Y = 0, W = pad, H = pad, Drill = drill, Shape = i == 0 ? PadShape.Rect : PadShape.Circle });
        double hx = p * (n - 1) / 2 + 2.15, top = -4.2, bot = 2.8;
        fp.Silk.AddRange(new[]
        {
            new[] { -hx, top, hx, top }, new[] { hx, top, hx, bot }, new[] { hx, bot, -hx, bot }, new[] { -hx, bot, -hx, top },
            new[] { -hx, top + 1.2, hx, top + 1.2 },   // 플러그 꽂는 쪽 표시선
        });
        ClipSilk(fp);
        FootprintLibrary.UpdateCourtyard(fp);
        return fp;
    }

    /// <summary>SMD 전해콘덴서: A = 바닥판 크기, 랜드 a(패드 사이) / b(패드 길이) / c(패드 폭). 1번 패드 = +, 왼쪽(모서리 깎인 쪽)</summary>
    public static Footprint SmdEcap(string name, double A, double a, double b, double c)
    {
        var fp = new Footprint { Name = name };
        double px = a / 2 + b / 2;
        fp.Pads.Add(new PadDef { Name = "1", X = -px, Y = 0, W = b, H = c, Shape = PadShape.Rect, Smd = true });
        fp.Pads.Add(new PadDef { Name = "2", X = px, Y = 0, W = b, H = c, Shape = PadShape.Rect, Smd = true });
        double h = A / 2, ch = A / 4;
        fp.Silk.AddRange(new[]
        {
            new[] { -h + ch, -h, h, -h }, new[] { h, -h, h, h }, new[] { h, h, -h + ch, h },
            new[] { -h + ch, h, -h, h - ch }, new[] { -h, h - ch, -h, -h + ch }, new[] { -h, -h + ch, -h + ch, -h },
        });
        // + 표시: 몸체 안쪽, 1번 쪽 위 (모서리 깎인 선을 피해 패드 중심의 절반 위치, v0.19.2 — 예전엔 몸체 밖)
        double room = h - c / 2 - 0.2 - 0.15, s = Math.Min(0.5, (room - 0.1) / 2);
        if (s >= 0.25) FootprintLibrary.PlusSign(fp, Math.Round(-px / 2, 3), Math.Round(-(c / 2 + 0.2 + room / 2), 3), Math.Round(s, 3));
        else FootprintLibrary.PlusSign(fp, Math.Round(-px, 3), Math.Round(-h - 0.8, 3), 0.4);
        ClipSilk(fp);
        FootprintLibrary.UpdateCourtyard(fp);
        return fp;
    }

    /// <summary>패드에서 gap 안쪽으로 들어간 실크 직선 부분을 잘라 냄 (실크가 패드에 인쇄되지 않도록). 잘라 낸 선 수</summary>
    public static int ClipSilk(Footprint fp, double gap = 0.2)
    {
        var pads = fp.Pads.Select(q => new PadWorld { X = q.X, Y = q.Y, W = q.W, H = q.H, Shape = q.Shape }).ToList();
        bool Inside(double x, double y) => pads.Any(p => Geom.PadSegDist(p, x, y, x, y) < gap);
        var outp = new List<double[]>(); int cut = 0;
        foreach (var s in fp.Silk)
        {
            double len = Math.Sqrt((s[2] - s[0]) * (s[2] - s[0]) + (s[3] - s[1]) * (s[3] - s[1]));
            int n = Math.Max(1, (int)Math.Ceiling(len / 0.02));
            double? runStart = null; bool any = false;
            for (int i = 0; i <= n; i++)
            {
                double t = (double)i / n;
                bool ins = Inside(s[0] + (s[2] - s[0]) * t, s[1] + (s[3] - s[1]) * t);
                if (ins) any = true;
                if (!ins && runStart == null) runStart = t;
                if ((ins || i == n) && runStart != null)
                {
                    double t1 = ins ? (double)(i - 1) / n : 1, t0 = runStart.Value;
                    if ((t1 - t0) * len > 0.1)
                        outp.Add(new[] { R3(s[0] + (s[2] - s[0]) * t0), R3(s[1] + (s[3] - s[1]) * t0), R3(s[0] + (s[2] - s[0]) * t1), R3(s[1] + (s[3] - s[1]) * t1) });
                    runStart = null;
                }
            }
            if (any) cut++;
        }
        fp.Silk = outp;
        return cut;
    }

    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    /// <summary>"SOIC8: N=8 e=1.27 …" 형식 요약 (로그/툴팁용)</summary>
    public static string Describe(PackageSpec s) =>
        s.Name + ": " + string.Join(" ", Params(s.Family).Select(p => $"{p.Key}={s[p.Key].ToString("0.###", Inv)}"));
}
