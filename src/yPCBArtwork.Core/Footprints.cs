// yPCBArtwork - 파라메트릭 풋프린트 생성기
// OrCAD/Allegro, Altium, PADS 에서 흔히 쓰는 풋프린트 이름을 해석해 패드를 생성한다.
// 단위: mm, 원점: 부품 중심
using System.Globalization;
using System.Text.RegularExpressions;

namespace YPcb.Core;

public static class Footprints
{
    const double MIL = 0.0254;

    static PadDef Th(int name, double x, double y, double d, double drill, bool square = false) =>
        new() { Name = name.ToString(), X = x, Y = y, Shape = square ? PadShape.Rect : PadShape.Circle, W = d, H = d, Drill = drill };
    static PadDef Smd(int name, double x, double y, double w, double h) =>
        new() { Name = name.ToString(), X = x, Y = y, Shape = PadShape.Rect, W = w, H = h, Smd = true };

    static Footprint Finish(string name, List<PadDef> pads, double[]? body = null)
    {
        double x1 = double.MaxValue, y1 = double.MaxValue, x2 = double.MinValue, y2 = double.MinValue;
        foreach (var p in pads)
        {
            x1 = Math.Min(x1, p.X - p.W / 2); x2 = Math.Max(x2, p.X + p.W / 2);
            y1 = Math.Min(y1, p.Y - p.H / 2); y2 = Math.Max(y2, p.Y + p.H / 2);
        }
        if (body != null)
        {
            x1 = Math.Min(x1, -body[0] / 2); x2 = Math.Max(x2, body[0] / 2);
            y1 = Math.Min(y1, -body[1] / 2); y2 = Math.Max(y2, body[1] / 2);
        }
        double bx = body != null ? body[0] / 2 : (x2 - x1) / 2 + 0.25, by = body != null ? body[1] / 2 : (y2 - y1) / 2 + 0.25;
        var silk = new List<double[]> { new[] { -bx, -by, bx, -by }, new[] { bx, -by, bx, by }, new[] { bx, by, -bx, by }, new[] { -bx, by, -bx, -by } };
        const double m = 0.5;
        return new Footprint
        {
            Name = name, Pads = pads, Silk = silk,
            Courtyard = new RectD(Math.Min(x1, -bx) - m, Math.Min(y1, -by) - m, Math.Max(x2, bx) + m, Math.Max(y2, by) + m)
        };
    }

    // 듀얼 인라인 (DIP) - 1번핀 좌상단, 반시계 방향
    static Footprint Dip(string name, int n, double? rowSpan = null)
    {
        var pads = new List<PadDef>(); int half = n / 2; const double pitch = 2.54;
        double rs = rowSpan ?? (n > 24 ? 15.24 : 7.62);
        double y0 = -(half - 1) * pitch / 2;
        for (int i = 0; i < half; i++) pads.Add(Th(i + 1, -rs / 2, y0 + i * pitch, 1.6, 0.8, i == 0));
        for (int i = 0; i < half; i++) pads.Add(Th(half + i + 1, rs / 2, y0 + (half - 1 - i) * pitch, 1.6, 0.8));
        return Finish(name, pads, new[] { rs - 2.2, half * pitch });
    }

    // SOIC/SSOP/TSSOP 계열
    static Footprint Gullwing(string name, int n, double pitch, double span, double pw, double ph)
    {
        var pads = new List<PadDef>(); int half = n / 2;
        double y0 = -(half - 1) * pitch / 2;
        for (int i = 0; i < half; i++) pads.Add(Smd(i + 1, -span / 2, y0 + i * pitch, pw, ph));
        for (int i = 0; i < half; i++) pads.Add(Smd(half + i + 1, span / 2, y0 + (half - 1 - i) * pitch, pw, ph));
        return Finish(name, pads, new[] { span - pw - 0.6, half * pitch + 0.4 });
    }

    // QFP: 4면, 1번핀 좌측 상단에서 반시계
    static Footprint Qfp(string name, int n, double pitch)
    {
        int per = n / 4, k = 1; var pads = new List<PadDef>();
        double span = per * pitch + 2.5, pw = 1.5, ph = pitch * 0.55, o = (per - 1) * pitch / 2;
        for (int i = 0; i < per; i++) pads.Add(Smd(k++, -span / 2, -o + i * pitch, pw, ph));
        for (int i = 0; i < per; i++) pads.Add(Smd(k++, -o + i * pitch, span / 2, ph, pw));
        for (int i = 0; i < per; i++) pads.Add(Smd(k++, span / 2, o - i * pitch, pw, ph));
        for (int i = 0; i < per; i++) pads.Add(Smd(k++, o - i * pitch, -span / 2, ph, pw));
        return Finish(name, pads, new[] { span - pw - 0.5, span - pw - 0.5 });
    }

    // MxN 헤더
    static Footprint Header(string name, int rows, int cols, double pitch)
    {
        var pads = new List<PadDef>(); int k = 1;
        double x0 = -(cols - 1) * pitch / 2, y0 = -(rows - 1) * pitch / 2;
        for (int r = 0; r < rows; r++)
            for (int c = 0; c < cols; c++) { pads.Add(Th(k, x0 + c * pitch, y0 + r * pitch, 1.7, 1.0, k == 1)); k++; }
        return Finish(name, pads, new[] { cols * pitch, rows * pitch });
    }

    // 2단자 칩 (imperial code): [중심간격, 패드폭, 패드높이]
    public static readonly Dictionary<string, double[]> Chip = new()
    {
        ["0201"] = new[] { 0.8, 0.3, 0.4 }, ["0402"] = new[] { 1.0, 0.6, 0.6 }, ["0603"] = new[] { 1.6, 0.9, 0.95 },
        ["0805"] = new[] { 2.032, 1.016, 1.27 }, ["1206"] = new[] { 2.794, 1.27, 2.032 }, ["1210"] = new[] { 3.302, 1.524, 2.794 },   // 0805/1206/1210 = YPC20A·DUTCHCOFFEE 거버 기준
        ["1812"] = new[] { 4.2, 1.4, 3.4 }, ["2010"] = new[] { 4.6, 1.4, 2.6 }, ["2512"] = new[] { 6.0, 1.6, 3.3 }
    };
    static Footprint ChipFp(string name, string code)
    {
        var d = Chip[code];
        var pads = new List<PadDef> { Smd(1, -d[0] / 2, 0, d[1], d[2]), Smd(2, d[0] / 2, 0, d[1], d[2]) };
        if (Regex.IsMatch(name, "^(D|LED)", RegexOptions.IgnoreCase)) return Diode(name, pads, new[] { d[0] + d[1], d[2] });   // 칩 다이오드·LED
        return Finish(name, pads);
    }
    /// <summary>다이오드 2단자 (1 = A 왼쪽, 2 = K 오른쪽): 몸체 외곽 + K 쪽 굵은 선 + ▶| 기호</summary>
    static Footprint Diode(string name, List<PadDef> pads, double[] body)
    {
        var fp = Finish(name, pads, body);
        double sx = Math.Max(body[0] / 2, pads.Max(p => p.X + p.W / 2) + 0.25), sy = Math.Max(body[1] / 2, pads.Max(p => p.H) / 2 + 0.25);
        fp.Silk.Clear();
        FootprintLibrary.DiodeSilk(fp, Math.Round(sx, 3), Math.Round(sy, 3));
        FootprintLibrary.UpdateCourtyard(fp);
        return fp;
    }
    static Footprint TwoPinTH(string name, double spacing, double pad, double drill, double[]? body = null) =>
        Finish(name, new List<PadDef> { Th(1, -spacing / 2, 0, pad, drill, true), Th(2, spacing / 2, 0, pad, drill) }, body);

    static Footprint Generic(string name, int nPins)
    {
        if (nPins <= 1) return Finish(name, new List<PadDef> { Th(1, 0, 0, 2.0, 1.0) });
        if (nPins == 2) return TwoPinTH(name, 7.62, 1.8, 0.9);
        if (nPins == 3) return Finish(name, new List<PadDef> { Th(1, -2.54, 0, 1.6, 0.8, true), Th(2, 0, 0, 1.6, 0.8), Th(3, 2.54, 0, 1.6, 0.8) });
        int n = nPins % 2 == 1 ? nPins + 1 : nPins;
        var fp = Dip(name, n);
        if (n != nPins) fp.Pads.RemoveAt(fp.Pads.Count - 1);
        return fp;
    }

    static double D(string s) => double.Parse(s, CultureInfo.InvariantCulture);

    /// <summary>풋프린트 이름 해석 (모르는 이름이면 핀 수로 일반 풋프린트)</summary>
    public static Footprint Make(string? name, int nPins)
    {
        var raw = (name ?? "").Trim();
        return TryMake(raw) ?? Generic(raw.Length > 0 ? raw : "AUTO" + nPins, nPins);
    }

    /// <summary>인치 칩 이름을 mm(미터) 이름으로: C0805 → C2012, R1206 → R3216, LED0805 → LED2012. 아니면 그대로</summary>
    public static string ToMetric(string name)
    {
        var m = Regex.Match(name ?? "", "^(R|C|L|D|F|LED|CAP|RES|IND)?(0402|0603|0805|1206|1210|1812|2010|2512)$", RegexOptions.IgnoreCase);
        if (!m.Success) return name ?? "";
        var metric = Metric.Where(kv => kv.Value == m.Groups[2].Value && !kv.Key.EndsWith("M")).Select(kv => kv.Key).FirstOrDefault();
        return metric == null ? name! : m.Groups[1].Value.ToUpperInvariant() + metric;
    }

    // 미터 코드 → 인치 코드 (3216 → 1206 등)
    static readonly Dictionary<string, string> Metric = new()
    {
        ["0603M"] = "0201", ["1005"] = "0402", ["1608"] = "0603", ["2012"] = "0805", ["3216"] = "1206",
        ["3225"] = "1210", ["4532"] = "1812", ["5025"] = "2010", ["6332"] = "2512", ["6432"] = "2512"
    };

    /// <summary>풋프린트 이름 해석 (사용자 라이브러리 → 파라메트릭) — 알 수 있는 패키지가 아니면 null</summary>
    public static Footprint? TryMake(string? name)
    {
        var raw = (name ?? "").Trim();
        if (raw.Length == 0) return null;
        // 사용자 라이브러리(풋프린트 편집기에서 저장한 것)가 먼저
        var lib = FootprintLibrary.Current.Find(raw);
        if (lib != null) return FootprintLibrary.Clone(lib);
        // 크리스털 주문 번호 'ABM3-8.000MHZ-D2Y-T' → 'ABM3' (ABM3B 는 4패드라 다른 모양)
        if (Regex.IsMatch(raw, "^ABM3-", RegexOptions.IgnoreCase) && FootprintLibrary.Current.Find("ABM3") is { } abm)
        { var f = FootprintLibrary.Clone(abm); f.Name = raw; return f; }
        // Murata 파워 인덕터 'LQH3NPN2R2MJ0' 등 → 'LQH3NP' (3.0×3.0, 두께 무관)
        if (Regex.IsMatch(raw, "^LQH3NP", RegexOptions.IgnoreCase) && FootprintLibrary.Current.Find("LQH3NP") is { } lqh)
        { var f = FootprintLibrary.Clone(lqh); f.Name = raw; return f; }
        // 'SOT-23', 'SO-08', 'DO-214AC' 처럼 표기만 다른 패키지 이름 → 라이브러리의 기본 이름(SOT23, SOIC8, SMA …)
        if (Ypc20Footprints.Package(raw) is { } pk && !string.Equals(pk, raw, StringComparison.OrdinalIgnoreCase) && FootprintLibrary.Current.Find(pk) is { } pf)
        { var f = FootprintLibrary.Clone(pf); f.Name = raw; return f; }
        return Parametric(raw);
    }

    /// <summary>이름 규칙으로만 생성 (라이브러리 무시) — 모르는 이름이면 null</summary>
    public static Footprint? Parametric(string? name)
    {
        var raw = (name ?? "").Trim();
        if (raw.Length == 0) return null;
        var u = Regex.Replace(raw.ToUpperInvariant(), "[\\s_]", "");
        Match m;
        bool M(string pat) { m = Regex.Match(u, pat); return m.Success; }
        m = Match.Empty;

        if (M("^(?:P?DIP|DIL)-?(\\d+)(?:-?(300|600|W))?"))
        {
            var o = m.Groups[2].Value;
            return Dip(raw, int.Parse(m.Groups[1].Value), o == "600" || o == "W" ? 15.24 : o == "300" ? 7.62 : null);
        }
        if (M("^(?:L|T)?QFP-?(\\d+)(?:.*?P(0?\\.\\d+|\\d\\d))?"))
        {
            int qn = int.Parse(m.Groups[1].Value);
            var ps = m.Groups[2].Value;
            double pitch = ps.Length > 0 ? (ps.Contains('.') ? D(ps) : D(ps) / 100) : (qn >= 64 ? 0.5 : 0.8);
            return Qfp(raw, qn, pitch);
        }
        if (M("^TSSOP-?(\\d+)")) return Gullwing(raw, int.Parse(m.Groups[1].Value), 0.65, 5.8, 1.4, 0.4);
        if (M("^SSOP-?(\\d+)")) return Gullwing(raw, int.Parse(m.Groups[1].Value), 0.65, 7.0, 1.6, 0.4);
        if (M("^MSOP-?(\\d+)")) return Gullwing(raw, int.Parse(m.Groups[1].Value), 0.65, 4.4, 1.3, 0.4);
        if (M("^SOIC-?(\\d+)W") || M("^SOW-?(\\d+)")) return Gullwing(raw, int.Parse(m.Groups[1].Value), 1.27, 9.4, 2.0, 0.6);
        if (M("^(?:SOIC|SOP|SO)-?(\\d+)")) return Gullwing(raw, int.Parse(m.Groups[1].Value), 1.27, 5.4, 1.55, 0.6);
        if (M("^SOT-?223"))
            return Finish(raw, new List<PadDef> { Smd(1, -2.3, 3.15, 1.0, 2.0), Smd(2, 0, 3.15, 1.0, 2.0), Smd(3, 2.3, 3.15, 1.0, 2.0), Smd(4, 0, -3.15, 3.5, 2.0) }, new[] { 6.5, 3.5 });
        if (M("^SOT-?23-?(5|6)"))
        {
            var p6 = new List<PadDef> { Smd(1, -0.95, 1.2, 0.6, 1.1), Smd(2, 0, 1.2, 0.6, 1.1), Smd(3, 0.95, 1.2, 0.6, 1.1) };
            if (m.Groups[1].Value == "5") p6.AddRange(new[] { Smd(4, 0.95, -1.2, 0.6, 1.1), Smd(5, -0.95, -1.2, 0.6, 1.1) });
            else p6.AddRange(new[] { Smd(4, 0.95, -1.2, 0.6, 1.1), Smd(5, 0, -1.2, 0.6, 1.1), Smd(6, -0.95, -1.2, 0.6, 1.1) });
            return Finish(raw, p6, new[] { 3.0, 1.6 });
        }
        if (M("^SOT-?23")) return Finish(raw, new List<PadDef> { Smd(1, -0.95, 1.1, 0.8, 0.9), Smd(2, 0.95, 1.1, 0.8, 0.9), Smd(3, 0, -1.1, 0.8, 0.9) }, new[] { 3.0, 1.4 });
        if (M("^SOD-?123")) return Diode(raw, new List<PadDef> { Smd(1, -1.65, 0, 0.9, 1.2), Smd(2, 1.65, 0, 0.9, 1.2) }, new[] { 2.8, 1.6 });
        if (M("^SOD-?323")) return Diode(raw, new List<PadDef> { Smd(1, -1.15, 0, 0.6, 0.5), Smd(2, 1.15, 0, 0.6, 0.5) }, new[] { 1.8, 1.3 });
        if (M("^(SMA|DO-?214AC)")) return Diode(raw, new List<PadDef> { Smd(1, -2.0, 0, 1.5, 1.7), Smd(2, 2.0, 0, 1.5, 1.7) }, new[] { 4.4, 2.6 });
        if (M("^(SMB|DO-?214AA)")) return Diode(raw, new List<PadDef> { Smd(1, -2.2, 0, 2.2, 2.4), Smd(2, 2.2, 0, 2.2, 2.4) }, new[] { 4.4, 3.6 });
        if (M("^(SMC|DO-?214AB)")) return Diode(raw, new List<PadDef> { Smd(1, -3.4, 0, 2.5, 3.3), Smd(2, 3.4, 0, 2.5, 3.3) }, new[] { 6.9, 5.9 });
        if (M("^HC-?49")) return TwoPinTH(raw, 4.88, 1.6, 0.8, new[] { 11.0, 4.6 });
        if (M("^TO-?220")) return Finish(raw, new List<PadDef> { Th(1, -2.54, 0, 1.9, 1.1, true), Th(2, 0, 0, 1.9, 1.1), Th(3, 2.54, 0, 1.9, 1.1) }, new[] { 10.2, 4.6 });
        if (M("^TO-?92")) return Finish(raw, new List<PadDef> { Th(1, -2.54, 0, 1.5, 0.8, true), Th(2, 0, 0, 1.5, 0.8), Th(3, 2.54, 0, 1.5, 0.8) }, new[] { 5.2, 3.8 });
        if (M("^(?:R|C|L|D|F|LED|CAP|RES|IND)?(0201|0402|0603|0805|1206|1210|1812|2010|2512)")) return ChipFp(raw, m.Groups[1].Value);
        if (M("^(?:R|C|L|D|F|LED|CAP|RES|IND)?(1005|1608|2012|3216|3225|4532|5025|6332|6432)(?:M|METRIC)?$")) return ChipFp(raw, Metric[m.Groups[1].Value]);
        if (M("AXIAL-?(\\d*\\.?\\d+)"))
        {
            double sp = D(m.Groups[1].Value), mm = (sp < 2 ? sp * 1000 : sp * 100) * MIL;
            return TwoPinTH(raw, mm, 1.8, 0.9, new[] { mm * 0.55, 2.4 });
        }
        if (M("^(?:RAD|RADIAL|CAPPR)-?(\\d*\\.?\\d+)"))
        {
            double rs = D(m.Groups[1].Value), mm = rs < 1 ? rs * 1000 * MIL : (rs < 10 ? rs : rs / 10);
            return TwoPinTH(raw, mm, 1.8, 0.9, new[] { mm + 3, mm + 3 });
        }
        if (M("^LED-?(\\d)MM") || M("^LED(3|5)"))
        {
            double d = D(m.Groups[1].Value) + 0.8;
            return TwoPinTH(raw, 2.54, 1.8, 0.9, new[] { d, d });
        }
        if (M("^(?:HDR|HEADER|PINHD|CONN?|SIP|JUMPER|PIN|J)-?(\\d+)X(\\d+)"))
        {
            int a = int.Parse(m.Groups[1].Value), b = int.Parse(m.Groups[2].Value);
            return Header(raw, Math.Max(a, b), Math.Min(a, b), 2.54);
        }
        if (M("^(?:HDR|HEADER|PINHD|CONN?|SIP|JUMPER|PIN)-?(\\d+)")) return Header(raw, int.Parse(m.Groups[1].Value), 1, 2.54);
        if (M("^(?:MOLEX|JST)[A-Z]*-?(\\d+)")) return Header(raw, int.Parse(m.Groups[1].Value), 1, 2.5);
        return null;
    }

    /// <summary>부품의 실제 핀 수: 핀 개수와 가장 큰 숫자 핀 번호 중 큰 값 (멀티섹션/숨은 전원핀 대응)</summary>
    public static int EffectivePins(IEnumerable<string> pins)
    {
        int cnt = 0, max = 0;
        foreach (var p in pins) { cnt++; if (int.TryParse(p, out int v)) max = Math.Max(max, v); }
        return Math.Max(cnt, max);
    }

    /// <summary>
    /// PCB Footprint 속성이 비었을 때 풋프린트 이름 추정
    ///  1) Value 안의 패키지 표기 ("AT24C04/SO8", "TL431/SOT23", "2.2uF/TT(3216)")
    ///  2) RefDes 접두어 + 핀 수 규칙
    /// </summary>
    /// <summary>PCB Footprint 가 없을 때 풋프린트 이름 추정. 칩 부품은 mm 이름(2012, 3216 …)으로</summary>
    public static string Guess(string refDes, string value, int nPins) => ToMetric(GuessRaw(refDes, value, nPins));

    static string GuessRaw(string refDes, string value, int nPins)
    {
        // 00) 거버에서 발췌한 부품 표 (TLP290 → SO4, AQY212S → SOP4, A4950E → SOIC8-EP …) 와 값 안의 패키지 표기 (SO-08 → SOIC8)
        if (Ypc20Footprints.FromPart(value) is { } ypn && FootprintLibrary.Current.Find(ypn) is { } pnf && pnf.Pads.Count >= Math.Min(nPins, 2)) return pnf.Name;
        // 0') 'ECH350V(2P)', '5EHDVC(3P)' 처럼 '이름(n핀)' → 라이브러리의 '이름-0nP' / '이름-nP' / '이름-0n'
        var mp = Regex.Match(value ?? "", "^\\s*([A-Za-z0-9][A-Za-z0-9.\\-]*)\\s*\\(\\s*(\\d+)\\s*P\\s*\\)", RegexOptions.IgnoreCase);
        if (mp.Success)
        {
            int pn = int.Parse(mp.Groups[2].Value); var bn = mp.Groups[1].Value;
            foreach (var cand in new[] { $"{bn}-{pn:00}P", $"{bn}-{pn}P", $"{bn}-{pn:00}" })
                if (FootprintLibrary.Current.Find(cand) is { } lf && lf.Pads.Count >= nPins) return lf.Name;
        }
        // 0) 탄탈('…/TT/C3216', 'TANT 3528'): 같은 크기의 탄탈 풋프린트(TT3216 …)가 라이브러리에 있으면
        var toks = Regex.Split(value ?? "", "[/()\\s,;]+");
        if (nPins == 2 && toks.Any(t => Regex.IsMatch(t, "^(TT|TA|TAN|TANT|TANTAL|TANTALUM)$", RegexOptions.IgnoreCase)))
            foreach (var t in toks)
            {
                var mm = Regex.Match(t, "^C?(3216|3528|6032|7343|7361)(-\\d+)?$", RegexOptions.IgnoreCase);
                if (mm.Success && FootprintLibrary.Current.Find("TT" + mm.Groups[1].Value) != null) return "TT" + mm.Groups[1].Value;
            }
        // 1) Value 토큰 중 패키지로 해석되는 것
        foreach (var tok in Regex.Split(value ?? "", "[/()\\s,;]+"))
        {
            if (tok.Length < 3 || Regex.IsMatch(tok, "^\\d+(\\.\\d+)?[pnuµmkKMR]?[FHΩ]?$")) continue; // 값(10K, 0.1uF) 은 제외
            var fp = TryMake(tok);
            if (fp != null && fp.Pads.Count >= nPins) return tok.ToUpperInvariant();
        }
        var v = (value ?? "").ToUpperInvariant();
        var pre = Regex.Match(refDes.ToUpperInvariant(), "^[A-Z]+").Value;
        int n = nPins;
        // 2) 접두어 규칙
        switch (pre)
        {
            case "R": case "RN": case "FB": case "F":
                if (n == 2) return "R0805";
                break;
            case "C": case "BC": case "EC":
                if (n == 2) return Regex.IsMatch(v, "(10|22|47|100|220|470|1000)U") ? "C1206" : "C0805";
                break;
            case "L":
                if (n == 2) return "L1210";
                break;
            case "LED": case "D": case "ZD": case "TVS":
                if (n == 2) return v.Contains("LED") || pre == "LED" ? "LED0805" : "SOD123";
                if (n == 3) return "SOT23";
                break;
            case "Q": case "TR": case "FET":
                if (n == 3) return "SOT23";
                break;
            case "Y": case "X": case "XTAL":
                if (n == 2) return "HC49";
                if (n == 4) return "SOIC4";     // 4핀 SMD 크리스털 근사
                break;
            case "J": case "CN": case "CON": case "P": case "JP": case "H":
                return n <= 12 ? $"HDR1X{n}" : $"HDR2X{(n + 1) / 2}";
            case "SW": case "S":
                if (n == 2) return "RAD0.2";
                if (n == 4) return "DIP4";
                break;
        }
        if (v.Contains("1117") || v.Contains("SOT223")) return "SOT223";
        // IC 류
        if (n <= 2) return "R0805";
        if (n == 3) return "SOT23";
        if (n == 5) return "SOT23-5";
        if (n == 6) return "SOT23-6";
        if (n % 2 == 0 && n <= 28) return "SOIC" + n;
        if (n >= 32 && n % 4 == 0) return n >= 48 && FootprintLibrary.Current.Find($"LQFP{n}") == null ? $"LQFP{n}P0.5" : $"LQFP{n}";
        return "DIP" + (n % 2 == 0 ? n : n + 1);
    }

    // 회로도 핀 이름과 풋프린트 패드 이름 대응
    //  - 이름이 같으면 그대로 / 다이오드·LED 의 A,K 등 별칭 / 나머지는 순서대로
    static readonly Dictionary<string, string> Alias = new()
    {
        ["A"] = "1", ["ANODE"] = "1", ["+"] = "1", ["K"] = "2", ["CATHODE"] = "2", ["-"] = "2"
    };

    public static Dictionary<string, string> MapPins(Footprint fp, List<string> pinNames)
    {
        var padNames = fp.Pads.Select(p => p.Name).ToList();
        var map = new Dictionary<string, string>();
        var usedPad = new HashSet<string>();
        var rest = new List<string>();
        foreach (var pn in pinNames)
        {
            if (padNames.Contains(pn) && !usedPad.Contains(pn)) { map[pn] = pn; usedPad.Add(pn); }
            else rest.Add(pn);
        }
        var still = new List<string>();
        foreach (var pn in rest)
        {
            if (Alias.TryGetValue(pn.ToUpperInvariant(), out var al) && padNames.Contains(al) && !usedPad.Contains(al)) { map[pn] = al; usedPad.Add(al); }
            else still.Add(pn);
        }
        var free = padNames.Where(p => !usedPad.Contains(p)).ToList();
        for (int i = 0; i < still.Count && i < free.Count; i++) map[still[i]] = free[i];
        return map;
    }
}
