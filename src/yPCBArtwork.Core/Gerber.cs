// yPCBArtwork - Gerber RS-274X(X2) / Excellon 드릴 출력 + ZIP
using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace YPcb.Core;

public static class Gerber
{
    static readonly CultureInfo IC = CultureInfo.InvariantCulture;
    static string F4(double v) => v.ToString("F4", IC);

    class Layer
    {
        readonly double H; readonly string name, fn;
        readonly Dictionary<string, int> ap = new();
        readonly List<string> apList = new(), body = new();
        int cur = -1;
        public Layer(Board b, string name, string fn) { H = b.Height; this.name = name; this.fn = fn; }
        static string Fmt(double v) => ((long)Math.Round(v * 1e6)).ToString(IC); // 4.6 형식
        int Aperture(string key, string def)
        {
            if (!ap.TryGetValue(key, out int d)) { d = 10 + apList.Count; ap[key] = d; apList.Add($"%ADD{d}{def}*%"); }
            return d;
        }
        void Use(int d) { if (cur != d) { body.Add($"D{d}*"); cur = d; } }
        string XY(double x, double y) => "X" + Fmt(x) + "Y" + Fmt(H - y);
        public void Line(double x1, double y1, double x2, double y2, double w)
        {
            Use(Aperture("C" + F4(w), "C," + F4(w)));
            body.Add(XY(x1, y1) + "D02*"); body.Add(XY(x2, y2) + "D01*");
        }
        /// <summary>채워진 직사각형 영역 (G36/G37)</summary>
        public void Region(double x1, double y1, double x2, double y2)
        {
            body.Add("G36*");
            body.Add(XY(x1, y1) + "D02*"); body.Add(XY(x2, y1) + "D01*"); body.Add(XY(x2, y2) + "D01*");
            body.Add(XY(x1, y2) + "D01*"); body.Add(XY(x1, y1) + "D01*");
            body.Add("G37*");
        }
        public void Flash(double x, double y, PadShape shape, double w, double h)
        {
            int d = shape switch
            {
                PadShape.Circle => Aperture("C" + F4(w), "C," + F4(w)),
                PadShape.Oval => Aperture("O" + F4(w) + "x" + F4(h), "O," + F4(w) + "X" + F4(h)),
                _ => Aperture("R" + F4(w) + "x" + F4(h), "R," + F4(w) + "X" + F4(h))
            };
            Use(d);
            body.Add(XY(x, y) + "D03*");
        }
        public string Text()
        {
            var sb = new StringBuilder();
            sb.Append($"G04 yPCBArtwork {name}*\n%TF.GenerationSoftware,yPCBArtwork,1.0*%\n%TF.FileFunction,{fn}*%\n%FSLAX46Y46*%\n%MOMM*%\n%LPD*%\n");
            foreach (var a in apList) sb.Append(a).Append('\n');
            sb.Append("G01*\n");
            foreach (var l in body) sb.Append(l).Append('\n');
            sb.Append("M02*\n");
            return sb.ToString();
        }
    }

    // 실크 글자용 선 글꼴 (부품 번호 R1, U3 …). 4 × 6 격자 (y 0 = 위), 꺾은선 목록. 곡선은 모서리를 깎아 표현
    //  '0' 은 'O' 와 구별되게 사선, 소문자는 대문자로
    static readonly Dictionary<char, string> Font = new()
    {
        ['0'] = "1,0 3,0 4,1 4,5 3,6 1,6 0,5 0,1 1,0|0.6,4.8 3.4,1.2",
        ['1'] = "0.8,1.2 2,0 2,6|0.8,6 3.2,6",
        ['2'] = "0,1 1,0 3,0 4,1 4,2 0,6 4,6",
        ['3'] = "0,1 1,0 3,0 4,1 4,2 3,3 4,4 4,5 3,6 1,6 0,5|1.4,3 3,3",
        ['4'] = "3,6 3,0 0,4 0,4.2 4,4.2",
        ['5'] = "4,0 0.4,0 0,3 3,3 4,4 4,5 3,6 1,6 0,5",
        ['6'] = "3.6,0 1,0 0,1 0,5 1,6 3,6 4,5 4,4 3,3 0,3",
        ['7'] = "0,0 4,0 4,0.8 1.4,6",
        ['8'] = "1,3 0,2 0,1 1,0 3,0 4,1 4,2 3,3 1,3 0,4 0,5 1,6 3,6 4,5 4,4 3,3",
        ['9'] = "4,3 1,3 0,2 0,1 1,0 3,0 4,1 4,5 3,6 0.4,6",
        ['A'] = "0,6 0,2 2,0 4,2 4,6|0,4 4,4",
        ['B'] = "0,3 3,3 4,2 4,1 3,0 0,0 0,6 3,6 4,5 4,4 3,3",
        ['C'] = "4,1 3,0 1,0 0,1 0,5 1,6 3,6 4,5",
        ['D'] = "0,0 2.4,0 4,1.6 4,4.4 2.4,6 0,6 0,0",
        ['E'] = "4,0 0,0 0,6 4,6|0,3 3,3",
        ['F'] = "4,0 0,0 0,6|0,3 3,3",
        ['G'] = "4,1 3,0 1,0 0,1 0,5 1,6 3,6 4,5 4,3.2 2.2,3.2",
        ['H'] = "0,0 0,6|4,0 4,6|0,3 4,3",
        ['I'] = "1,0 3,0|2,0 2,6|1,6 3,6",
        ['J'] = "1.6,0 4,0 4,5 3,6 1,6 0,5",
        ['K'] = "0,0 0,6|4,0 0,4|1.4,2.6 4,6",
        ['L'] = "0,0 0,6 4,6",
        ['M'] = "0,6 0,0 2,3 4,0 4,6",
        ['N'] = "0,6 0,0 4,6 4,0",
        ['O'] = "1,0 3,0 4,1 4,5 3,6 1,6 0,5 0,1 1,0",
        ['P'] = "0,6 0,0 3,0 4,1 4,2.2 3,3.2 0,3.2",
        ['Q'] = "1,0 3,0 4,1 4,5 3,6 1,6 0,5 0,1 1,0|2.2,4.2 4,6",
        ['R'] = "0,6 0,0 3,0 4,1 4,2.2 3,3.2 0,3.2|2,3.2 4,6",
        ['S'] = "4,1 3,0 1,0 0,1 0,2 1,3 3,3 4,4 4,5 3,6 1,6 0,5",
        ['T'] = "0,0 4,0|2,0 2,6",
        ['U'] = "0,0 0,5 1,6 3,6 4,5 4,0",
        ['V'] = "0,0 2,6 4,0",
        ['W'] = "0,0 1,6 2,2.4 3,6 4,0",
        ['X'] = "0,0 4,6|4,0 0,6",
        ['Y'] = "0,0 2,3 4,0|2,3 2,6",
        ['Z'] = "0,0 4,0 0,6 4,6",
        ['-'] = "1,3 3,3", ['_'] = "0,6 4,6", ['+'] = "2,1.6 2,4.4|0.6,3 3.4,3", ['.'] = "1.7,5.6 2.3,5.6 2.3,6 1.7,6 1.7,5.6",
        ['/'] = "0.4,6 3.6,0", ['('] = "2.8,0 1.6,1.2 1.6,4.8 2.8,6", [')'] = "1.2,0 2.4,1.2 2.4,4.8 1.2,6",
        [':'] = "1.8,1.6 2.2,1.6 2.2,2 1.8,2 1.8,1.6|1.8,4.6 2.2,4.6 2.2,5 1.8,5 1.8,4.6", [','] = "2.2,5.4 2.2,6 1.6,7", ['='] = "0.6,2.2 3.4,2.2|0.6,3.8 3.4,3.8",
        ['%'] = "0,6 4,0|0.4,0.4 1.2,0.4 1.2,1.4 0.4,1.4 0.4,0.4|2.8,4.6 3.6,4.6 3.6,5.6 2.8,5.6 2.8,4.6", ['\''] = "2,0 2,1.6", ['!'] = "2,0 2,4|2,5.4 2,6", ['?'] = "0,1 1,0 3,0 4,1 4,2 2,3.4 2,4.2|2,5.4 2,6",
        ['['] = "2.8,0 1.6,0 1.6,6 2.8,6", [']'] = "1.2,0 2.4,0 2.4,6 1.2,6", ['<'] = "3.4,1 0.6,3 3.4,5", ['>'] = "0.6,1 3.4,3 0.6,5", ['~'] = "0.4,3.4 1.4,2.6 2.6,3.4 3.6,2.6",
        ['#'] = "1.4,0.8 1,5.2|3,0.8 2.6,5.2|0.4,2.2 3.8,2.2|0.2,3.8 3.6,3.8", ['*'] = "2,1.6 2,4.4|0.8,2.3 3.2,3.7|0.8,3.7 3.2,2.3",
    };
    static readonly Dictionary<char, List<(double x, double y)[]>> FontParsed = Font.ToDictionary(kv => kv.Key, kv => kv.Value.Split('|')
        .Select(st => st.Split(' ').Select(pt => { var a = pt.Split(','); return (double.Parse(a[0], System.Globalization.CultureInfo.InvariantCulture), double.Parse(a[1], System.Globalization.CultureInfo.InvariantCulture)); }).ToArray()).ToList());

    /// <summary>실크 글꼴에 있는 글자인지 (공백 포함, 소문자는 대문자로)</summary>
    public static bool HasGlyph(char c) => c == ' ' || Font.ContainsKey(char.ToUpperInvariant(c));

    /// <summary>글자 선분 (x1,y1,x2,y2): x = 왼쪽, y = 글자 아래 기준, h = 글자 높이 (글자 폭 0.6h, 간격 0.25h) — 화면 표시에도 사용</summary>
    public static IEnumerable<double[]> TextSegments(string str, double x, double y, double h)
    {
        double cw = h * 0.6, sx = cw / 4, sy = h / 6; var s = str.ToUpperInvariant();
        for (int i = 0; i < s.Length; i++)
        {
            if (!FontParsed.TryGetValue(s[i], out var strokes)) continue;
            double x0 = x + i * (cw + h * 0.25), y0 = y - h;
            foreach (var st in strokes)
                for (int k = 0; k + 1 < st.Length; k++)
                    yield return new[] { x0 + st[k].x * sx, y0 + st[k].y * sy, x0 + st[k + 1].x * sx, y0 + st[k + 1].y * sy };
        }
    }

    static void SilkOf(Board board, Layer layer, int side) => Silk(board, layer.Line, (x, y, d) => layer.Flash(x, y, PadShape.Circle, d, d), side);

    /// <summary>실크 도형 (부품 외곽선, 1번 핀 점, 부품 번호 글자). Gerber 출력과 인쇄가 같이 씀</summary>
    /// <param name="side">0 = TOP 실크 (TOP 부품 + 실크 글자), 1 = BOTTOM 실크 (BOTTOM 부품), -1 = 모두</param>
    /// <summary>Gerber 가 찍는 1번 핀 점 위치 (풋프린트 좌표). 찍지 않으면 null</summary>
    public static (double X, double Y)? Pin1Spot(Footprint fp)
    {
        if (fp.Pads.Count <= 2 || FootprintLibrary.HasPin1Mark(fp)) return null;
        return FootprintLibrary.InnerPin1Spot(fp, 0.2);
    }

    public static void Silk(Board board, Action<double, double, double, double, double> line, Action<double, double, double> dot, int side = 0)
    {
        const double w = 0.15;
        var spots = new Dictionary<Footprint, (double X, double Y)?>(ReferenceEqualityComparer.Instance);   // 같은 풋프린트는 한 번만 계산
        foreach (var c in board.Components)
        {
            if (side >= 0 && c.Bottom != (side == 1)) continue;
            foreach (var s in c.Fp.SilkLines())
            {
                var (ax, ay) = Board.Xf(c, s[0], s[1]); var (bx, by) = Board.Xf(c, s[2], s[3]);
                line(c.X + ax, c.Y + ay, c.X + bx, c.Y + by, w);
            }
            if (c.Fp.Pads.Count == 0) continue;
            // 1번 핀 표시: 실크 외곽 안쪽, 1번 패드 가까이 (v0.19.2 — 예전엔 외곽 밖이라 이웃 실크와 겹침).
            // 2단자(극성은 다이오드 기호·+ 표시로), 이미 점이 있는 풋프린트, 안쪽에 자리가 없는 풋프린트는 생략
            if (!spots.TryGetValue(c.Fp, out var spot)) spots[c.Fp] = spot = Pin1Spot(c.Fp);
            if (spot is { } sp)
            {
                var (dx, dy) = Board.Xf(c, sp.X, sp.Y);
                dot(c.X + dx, c.Y + dy, 0.4);
            }
            foreach (var l in RefText.Segments(c)) line(l[0], l[1], l[2], l[3], w);
        }
        // 실크 글자 (글자마다 TOP / BOTTOM)
        foreach (var t in board.Texts)
        {
            if (side >= 0 && t.Bottom != (side == 1)) continue;
            double tw = RefText.StrokeW(t.H);
            foreach (var l in RefText.Segments(t)) line(l[0], l[1], l[2], l[3], tw);
        }
    }

    public static Dictionary<string, string> ExportAll(Board board)
    {
        var name = System.Text.RegularExpressions.Regex.Replace(string.IsNullOrEmpty(board.Name) ? "board" : board.Name, "[^\\w-]+", "_");
        var files = new Dictionary<string, string>();
        var pads = board.AllPads(); double mask = board.Rules.MaskMargin, paste = board.Rules.PasteMargin;
        bool four = board.Rules.Layers == 4;
        // 레이어 인덱스: 0 TOP, 1 BOTTOM, 2 IN1, 3 IN2 (4층이면 물리 순서 L1 TOP, L2 IN1, L3 IN2, L4 BOTTOM)
        var cu = new[] { new Layer(board, "Top Copper", "Copper,L1,Top"), new Layer(board, "Bottom Copper", four ? "Copper,L4,Bot" : "Copper,L2,Bot"),
            new Layer(board, "Inner1 Copper (Plane)", "Copper,L2,Inr,Plane"), new Layer(board, "Inner2 Copper (Plane)", "Copper,L3,Inr,Plane") };
        var sm = new[] { new Layer(board, "Top Soldermask", "Soldermask,Top"), new Layer(board, "Bottom Soldermask", "Soldermask,Bot") };
        var sp = new[] { new Layer(board, "Top Paste", "Paste,Top"), new Layer(board, "Bottom Paste", "Paste,Bot") };
        // 동박 채우기 영역
        foreach (var q in board.Pours)
            foreach (var r in q.Rects)
                cu[q.Layer].Region((r[0] - 0.5) * q.G, (r[1] - 0.5) * q.G, (r[2] + 0.5) * q.G, (r[3] + 0.5) * q.G);
        foreach (var q in board.Pours)   // 써멀 릴리프 스포크
            foreach (var s in q.Spokes ?? new()) cu[q.Layer].Line(s[0], s[1], s[2], s[3], s[4]);
        foreach (var p in pads)
            foreach (int L in p.Smd ? new[] { p.Side } : new[] { 0, 1 })
            {
                if (!IsNpth(p)) cu[L].Flash(p.X, p.Y, p.Shape, p.W, p.H);   // 비도금 구멍은 동박 없음
                sm[L].Flash(p.X, p.Y, p.Shape, Math.Max(0.01, p.W + mask * 2), Math.Max(0.01, p.H + mask * 2));
                if (p.Smd && p.W + paste * 2 > 0.02 && p.H + paste * 2 > 0.02) sp[L].Flash(p.X, p.Y, p.Shape, p.W + paste * 2, p.H + paste * 2);   // 메탈 마스크: SMD 패드만
            }
        foreach (var t in board.Tracks) cu[t.Layer].Line(t.X1, t.Y1, t.X2, t.Y2, t.W);
        // 슬롯홀: 도금이면 양면 동박 링, 마스크는 열어 둠 (선 = 둥근 끝 캡슐)
        foreach (var s in board.Slots ?? new())
        {
            if (!s.Valid) continue;
            if (s.Plated) { cu[0].Line(s.X1, s.Y1, s.X2, s.Y2, 2 * s.OuterR); cu[1].Line(s.X1, s.Y1, s.X2, s.Y2, 2 * s.OuterR); }
            double mw = 2 * s.OuterR + mask * 2;
            sm[0].Line(s.X1, s.Y1, s.X2, s.Y2, mw); sm[1].Line(s.X1, s.Y1, s.X2, s.Y2, mw);
        }
        foreach (var v in board.Vias) { cu[0].Flash(v.X, v.Y, PadShape.Circle, v.D, v.D); cu[1].Flash(v.X, v.Y, PadShape.Circle, v.D, v.D); }
        var silk = new Layer(board, "Top Silkscreen", "Legend,Top");
        SilkOf(board, silk, 0);
        var silkB = new Layer(board, "Bottom Silkscreen", "Legend,Bot");
        SilkOf(board, silkB, 1);
        var outl = new Layer(board, "Board Outline", "Profile,NP");
        double W = board.Width, H = board.Height;
        var bo = board.OutlinePts(24);   // 둥근 모서리면 원호를 잘게 나눈 선분
        for (int i = 0; i < bo.Count; i++) { var p = bo[i]; var q = bo[(i + 1) % bo.Count]; outl.Line(p.x, p.y, q.x, q.y, 0.1); }
        // 보드 안쪽 컷아웃: 닫힌 윤곽을 같은 외곽 레이어에 (제조사가 안쪽 닫힌 윤곽을 따냄)
        foreach (var k in board.Cutouts ?? new())
        {
            if (!k.Valid || k.Keepout) continue;   // 금지 영역은 따내지 않음
            var ol = k.Outline(k.Shape == CutoutShape.Circle ? Math.Clamp((int)Math.Ceiling(k.R * 24), 36, 360) : 72);
            for (int i = 0; i < ol.Count; i++) { var p = ol[i]; var q = ol[(i + 1) % ol.Count]; outl.Line(p.x, p.y, q.x, q.y, 0.1); }
        }

        files[name + ".GTL"] = cu[0].Text();
        files[name + ".GBL"] = cu[1].Text();
        if (four) { files[name + ".G2L"] = cu[2].Text(); files[name + ".G3L"] = cu[3].Text(); }
        files[name + ".GTS"] = sm[0].Text();
        files[name + ".GBS"] = sm[1].Text();
        bool topSmd = pads.Any(p => p.Smd && p.Side == 0), botSmd = pads.Any(p => p.Smd && p.Side == 1);
        if (topSmd) files[name + ".GTP"] = sp[0].Text();
        if (botSmd) files[name + ".GBP"] = sp[1].Text();
        files[name + ".GTO"] = silk.Text();
        if (board.Components.Any(c => c.Bottom) || board.Texts.Any(t => t.Bottom)) files[name + ".GBO"] = silkB.Text();
        files[name + ".GKO"] = outl.Text();
        var slots = (board.Slots ?? new()).Where(s => s.Valid).ToList();
        files[name + ".DRL"] = Drill(board, pads.Where(p => !IsNpth(p)).ToList(), true, slots.Where(s => s.Plated));
        if (pads.Any(IsNpth) || slots.Any(s => !s.Plated)) files[name + "-NPTH.DRL"] = Drill(board, pads.Where(IsNpth).ToList(), false, slots.Where(s => !s.Plated));
        files[name + "_README.txt"] = "yPCBArtwork Gerber 출력\n" +
            "GTL 상면 동박 / GBL 하면 동박 / GTS,GBS 솔더마스크 / GTP,GBP 솔더 페이스트(메탈 마스크, SMD 패드가 있는 면만) / GTO 상면 실크 / GBO 하면 실크(BOTTOM 부품이 있을 때) / GKO 외곽(보드 안쪽 컷아웃 윤곽 포함) / DRL Excellon 드릴(mm, PTH, 타원 패드는 G85 슬롯) / -NPTH.DRL 비도금 구멍 (슬롯홀은 G85 슬롯: 도금은 DRL, 비도금은 -NPTH.DRL)\n" +
            (four ? "4층: 층 순서 GTL(L1) / G2L(L2 내층 평면) / G3L(L3 내층 평면) / GBL(L4). 내층은 positive 평면 (anti-pad 반영)\n" : "") +
            $"보드 크기: {W.ToString(IC)} x {H.ToString(IC)} mm" + (board.Rules.CornerRadius >= 0.05 ? $", 모서리 R{board.Rules.CornerRadius.ToString(IC)}" : "") + ", 비아 텐팅\n" +
            ((board.Cutouts?.Count(k => !k.Keepout) ?? 0) > 0 ? $"보드 안쪽 컷아웃 {board.Cutouts!.Count(k => !k.Keepout)}개: GKO 의 안쪽 닫힌 윤곽 = 따내는 자리 (라우팅)\n" : "");
        return files;
    }

    /// <summary>비도금 구멍(NPTH): TH 패드인데 패드가 구멍보다 크지 않음</summary>
    public static bool IsNpth(PadWorld p) => !p.Smd && p.Drill > 0 && Math.Max(p.W, p.H) <= p.Drill + 1e-6;

    /// <summary>타원 TH 패드의 구멍은 슬롯: 폭 = Drill, 길이 = Drill + (패드 긴 변 - 짧은 변). 슬롯이 아니면 null</summary>
    public static (double x1, double y1, double x2, double y2)? SlotOf(PadWorld p)
    {
        if (p.Smd || p.Drill <= 0 || p.Shape != PadShape.Oval || Math.Abs(p.W - p.H) < 0.01) return null;
        double half = Math.Abs(p.W - p.H) / 2;
        return p.W > p.H ? (p.X - half, p.Y, p.X + half, p.Y) : (p.X, p.Y - half, p.X, p.Y + half);
    }

    static string Drill(Board board, List<PadWorld> pads, bool plated, IEnumerable<SlotHole>? slots = null)
    {
        var tools = new Dictionary<string, (int n, double d, List<string> pts)>();
        var list = new List<string>();
        string P(double x, double y) => $"X{x.ToString("F3", IC)}Y{(board.Height - y).ToString("F3", IC)}";
        void Add(double d, string cmd)
        {
            var k = d.ToString("F3", IC);
            if (!tools.ContainsKey(k)) { tools[k] = (list.Count + 1, d, new()); list.Add(k); }
            tools[k].pts.Add(cmd);
        }
        foreach (var p in pads)
        {
            if (p.Smd || p.Drill <= 0) continue;
            if (SlotOf(p) is { } s) Add(p.Drill, P(s.x1, s.y1) + "G85" + P(s.x2, s.y2));   // 슬롯 (G85)
            else Add(p.Drill, P(p.X, p.Y));
        }
        foreach (var s in slots ?? Enumerable.Empty<SlotHole>())
            if (s.IsRound) Add(s.W, P(s.X1, s.Y1));                                  // 둥근 구멍
            else Add(s.W, P(s.X1, s.Y1) + "G85" + P(s.X2, s.Y2));                     // 슬롯 (G85)
        if (plated) foreach (var v in board.Vias) Add(v.Drill, P(v.X, v.Y));
        var sb = new StringBuilder($"M48\n; yPCBArtwork Excellon {(plated ? "PTH" : "NPTH")}\nMETRIC,TZ\nFMAT,2\n");
        foreach (var k in list) sb.Append($"T{tools[k].n}C{tools[k].d.ToString("F3", IC)}\n");
        sb.Append("%\nG90\nG05\n");
        foreach (var k in list)
        {
            sb.Append($"T{tools[k].n}\n");
            foreach (var c in tools[k].pts) sb.Append(c).Append('\n');
        }
        sb.Append("T0\nM30\n");
        return sb.ToString();
    }

    public static void WriteZip(Dictionary<string, string> files, string path)
    {
        if (File.Exists(path)) File.Delete(path);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var kv in files)
        {
            var e = zip.CreateEntry(kv.Key, CompressionLevel.Optimal);
            using var w = new StreamWriter(e.Open(), new UTF8Encoding(false));
            w.Write(kv.Value);
        }
    }
}
