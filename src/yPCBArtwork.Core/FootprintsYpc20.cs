// yPCBArtwork - YPC20A-MAIN V1.0 거버에서 발췌한 표준 풋프린트
//  2026-12-06: 사용자가 준 YPC20A-MAIN V1.0 거버(PADS, 4층) + OrCAD BOM 을 기준으로 패드 크기·간격·드릴을 재서
//  앞으로 쓸 기본 풋프린트로 정함. 같은 이름의 예전 기본 풋프린트(R2012, SOIC8, LQFP100 …)를 이 모양으로 바꾸고,
//  보드에만 있던 부품(SO4 TLP290, SOP4 AQY212S, DB9M, DB26HD, RJ45 …)을 새로 넣는다.
//  거버의 둥근 끝 패드(둥근 어퍼처로 그은 패드)는 Oval, 사각 어퍼처 패드는 Rect 로 옮김.
//  단위: mm, 원점: 부품 중심, y 아래 방향, 1번 핀 왼쪽 위에서 반시계 (FootprintGen 과 같은 규칙)
//  핀 번호는 거버에 없으므로 패키지 표준 번호(1번 = 실크 점/사각 패드)를 씀 — 커넥터·LED·스위치는 CHANGELOG 의 '확인 필요' 참고
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace YPcb.Core;

public static class Ypc20Footprints
{
    public const string Source = "YPC20A-MAIN V1.0";

    static double R(double v) => Math.Round(v, 3);
    static PadDef S(string n, double x, double y, double w, double h, PadShape sh = PadShape.Rect) =>
        new() { Name = n, X = R(x), Y = R(y), W = R(w), H = R(h), Shape = sh, Smd = true };
    static PadDef T(string n, double x, double y, double w, double h, double drill, PadShape sh) =>
        new() { Name = n, X = R(x), Y = R(y), W = R(w), H = R(h), Drill = R(drill), Shape = sh };
    static PadDef Th(string n, double x, double y, double d, double drill, bool square = false) =>
        T(n, x, y, d, d, drill, square ? PadShape.Rect : PadShape.Circle);

    static Footprint Done(Footprint fp)
    {
        FootprintGen.ClipSilk(fp);
        FootprintLibrary.UpdateCourtyard(fp);
        return fp;
    }
    static void Rect(Footprint fp, double x1, double y1, double x2, double y2) => fp.Silk.AddRange(FootprintLibrary.SilkRect(R(x1), R(y1), R(x2), R(y2)));
    static void Line(Footprint fp, double x1, double y1, double x2, double y2) => fp.Silk.Add(new[] { R(x1), R(y1), R(x2), R(y2) });
    static void Dot(Footprint fp, double x, double y, double r = 0.15) => fp.Arcs.Add(new[] { R(x), R(y), r, 0, 360 });
    /// <summary>1번 핀 점을 몸체 실크 안쪽 1번 패드 가까이에 (v0.19.2 — 예전엔 외곽 밖)</summary>
    static void InnerDot(Footprint fp, double r = 0.15) { if (FootprintLibrary.InnerPin1Spot(fp, r) is { } p) Dot(fp, p.X, p.Y, r); }

    // ---------- 2단자 칩 ----------
    /// <summary>칩 2단자: 패드 len(x) × w(y), 중심 간격 pitch. style 0 = 사각형, 1 = 콘덴서(둥근 외곽 + 가운데 선), 2 = 다이오드(K 쪽 굵은 선 + ▶| 기호), 3 = 탄탈(+ 쪽 굵은 선 + '+' 기호)</summary>
    static Footprint Chip(string name, double len, double w, double pitch, int style, double bodyW = 0)
    {
        var fp = new Footprint { Name = name };
        fp.Pads.Add(S("1", -pitch / 2, 0, len, w));
        fp.Pads.Add(S("2", pitch / 2, 0, len, w));
        double sx = pitch / 2 + len / 2 + 0.25, sy = Math.Max(w, bodyW) / 2 + 0.25;
        if (style == 1) { FootprintLibrary.CapSilk(fp, R(sx), R(sy)); FootprintLibrary.UpdateCourtyard(fp); return fp; }   // 콘덴서: 둥근 외곽 + 가운데 선 (ClipSilk 안 함 — 패드 밖)
        if (style == 2) { FootprintLibrary.DiodeSilk(fp, R(sx), R(sy)); return Done(fp); }   // 다이오드: K 쪽 굵은 선 + 가운데 ▶| 기호
        if (style == 3) { FootprintLibrary.TantalSilk(fp, R(sx), R(sy)); return Done(fp); }  // 탄탈: + 쪽 굵은 선 + '+' 기호
        Rect(fp, -sx, -sy, sx, sy);
        return Done(fp);
    }

    // ---------- 2면 걸윙 (SOIC/TSSOP/SO4/SOP4/SC70) ----------
    /// <summary>n 핀, 핀 간격 e, 두 열 패드 중심 간격 span, 패드 len(x) × w(y). 몸체 bx × by 실크 + 1번 점</summary>
    static Footprint Dual(string name, int n, double e, double span, double len, double w, PadShape sh, double bx, double by)
    {
        var fp = new Footprint { Name = name };
        int half = n / 2; double y0 = -(half - 1) * e / 2;
        for (int i = 0; i < half; i++) fp.Pads.Add(S((i + 1).ToString(), -span / 2, y0 + i * e, len, w, sh));
        for (int i = 0; i < half; i++) fp.Pads.Add(S((half + i + 1).ToString(), span / 2, -y0 - i * e, len, w, sh));
        double inner = span / 2 - len / 2 - 0.2;
        double hx = Math.Min(bx / 2, inner), hy = Math.Max(by / 2, -y0 + w / 2 + 0.3);
        Rect(fp, -hx, -hy, hx, hy);
        InnerDot(fp);
        return Done(fp);
    }

    // ---------- 4면 (LQFP / QFN) ----------
    static Footprint Quad(string name, int n, double e, double span, double len, double w, double body, double ep, bool qfn)
    {
        var fp = new Footprint { Name = name };
        int per = n / 4, k = 1; double o = (per - 1) * e / 2, c = span / 2;
        for (int i = 0; i < per; i++) fp.Pads.Add(S((k++).ToString(), -c, -o + i * e, len, w, PadShape.Oval));   // 왼쪽 위→아래
        for (int i = 0; i < per; i++) fp.Pads.Add(S((k++).ToString(), -o + i * e, c, w, len, PadShape.Oval));    // 아래 왼→오른
        for (int i = 0; i < per; i++) fp.Pads.Add(S((k++).ToString(), c, o - i * e, len, w, PadShape.Oval));     // 오른쪽 아래→위
        for (int i = 0; i < per; i++) fp.Pads.Add(S((k++).ToString(), o - i * e, -c, w, len, PadShape.Oval));   // 위 오른→왼
        if (ep > 0) fp.Pads.Add(S((k++).ToString(), 0, 0, ep, ep));
        double h = body / 2 + (qfn ? 0.15 : 0);
        if (qfn)
        {
            double ex = o + w / 2 + 0.3;   // 패드 줄 끝에서 떨어진 모서리 괄호
            foreach (var y in new[] { -h, h }) { Line(fp, -h, y, -ex, y); Line(fp, ex, y, h, y); }
            foreach (var x in new[] { -h, h }) { Line(fp, x, -h, x, -ex); Line(fp, x, ex, x, h); }
            InnerDot(fp);
        }
        else
        {
            double hb = Math.Min(h, c - len / 2 - 0.2), ch = 1.0;
            fp.Silk.AddRange(new[] { new[] { R(-hb + ch), R(-hb), R(hb), R(-hb) }, new[] { R(hb), R(-hb), R(hb), R(hb) }, new[] { R(hb), R(hb), R(-hb), R(hb) }, new[] { R(-hb), R(hb), R(-hb), R(-hb + ch) }, new[] { R(-hb), R(-hb + ch), R(-hb + ch), R(-hb) } });
            Dot(fp, -hb + 1.2, -hb + 1.2, 0.3);
        }
        return Done(fp);
    }

    /// <summary>YPC20A 거버에서 발췌한 풋프린트 전체 (기본 라이브러리에서 같은 이름을 대신함)</summary>
    public static List<Footprint> All()
    {
        var L = new List<Footprint>();
        void Alias(Footprint f, params string[] names) { foreach (var n in names) { var g = FootprintLibrary.Clone(f); g.Name = n; L.Add(g); } }

        // --- 칩 R/C/L/LED: 2012 = 패드 1.016 × 1.27, 중심 간격 2.032 (R13, C17, L2, LD2 …) ---
        var r2012 = Chip("R2012", 1.016, 1.27, 2.032, 0, 1.25); L.Add(r2012); Alias(r2012, "R0805");
        var c2012 = Chip("C2012", 1.016, 1.27, 2.032, 1, 1.25); L.Add(c2012); Alias(c2012, "C0805");
        var l2012 = Chip("L2012", 1.016, 1.27, 2.032, 0, 1.25); L.Add(l2012); Alias(l2012, "L0805", "FB2012", "BEAD");
        var led = Chip("LED2012", 1.016, 1.27, 2.032, 2, 1.25); L.Add(led); Alias(led, "LED0805");
        // --- 3216 = 패드 1.27 × 2.032, 중심 간격 2.794 (C5, C23, C27, C34, C37 …) ---
        var r3216 = Chip("R3216", 1.27, 2.032, 2.794, 0, 1.6); L.Add(r3216); Alias(r3216, "R1206");
        var c3216 = Chip("C3216", 1.27, 2.032, 2.794, 1, 1.6); L.Add(c3216); Alias(c3216, "C1206");
        L.Add(Chip("TT3216", 1.27, 2.032, 2.794, 3, 1.6));
        // --- 다이오드 (1 = A, 2 = K, K 쪽 막대) ---
        L.Add(Chip("SOD123", 1.778, 2.032, 3.81, 2, 1.6));     // D11, D12 1N4148W
        L.Add(Chip("SMA", 2.54, 2.54, 5.08, 2, 2.6));          // D5 SS14, D6 1N4004W
        L.Add(Chip("SMB", 2.794, 2.794, 5.334, 2, 3.6));       // D7, D8 1SMB59xx
        // --- 전해 (VC 타입): 6.3pi 패드 4.064 × 1.778 / 간격 5.842, 8pi 4.445 × 2.032 / 7.112 ---
        L.Add(FootprintGen.SmdEcap("6.3PI", 6.6, 1.778, 4.064, 1.778));
        L.Add(FootprintGen.SmdEcap("8PI", 8.3, 2.667, 4.445, 2.032));
        // --- 인덕터 L1 SC7850D-220L: 둥근 패드 3.81 × 5.588, 간격 7.62 ---
        {
            var f = new Footprint { Name = "SC7850D" };
            f.Pads.Add(S("1", -3.81, 0, 3.81, 5.588, PadShape.Oval)); f.Pads.Add(S("2", 3.81, 0, 3.81, 5.588, PadShape.Oval));
            Rect(f, -3.9, -3.5, 3.9, 3.5);
            L.Add(Done(f));
        }
        // --- 크리스털 ---
        {
            var f = new Footprint { Name = "ABM3" };   // Y1, Y3: 패드 2.5 × 2.3, 간격 4.7
            f.Pads.Add(S("1", -2.35, 0, 2.5, 2.3)); f.Pads.Add(S("2", 2.35, 0, 2.5, 2.3));
            Rect(f, -2.75, -1.85, 2.75, 1.85); Line(f, -3.85, -1.85, -3.85, 1.85);
            L.Add(Done(f));
            var g = new Footprint { Name = "NX3215SA" };   // Y2 32.768kHz: 패드 1.524 × 1.778, 간격 3.048
            g.Pads.Add(S("1", -1.524, 0, 1.524, 1.778)); g.Pads.Add(S("2", 1.524, 0, 1.524, 1.778));
            Rect(g, -1.6, -1.15, 1.6, 1.15);
            L.Add(Done(g)); Alias(g, "NX3215");
        }
        // --- SOT 계열 ---
        {
            // SOT23 (D9 MMBZ5248B): 패드 0.965 × 1.397, 핀 간격 1.9, 열 간격 2.286. 1·2 아래, 3 위
            var f = new Footprint { Name = "SOT23" };
            f.Pads.Add(S("1", -0.95, 1.143, 0.965, 1.397, PadShape.Oval)); f.Pads.Add(S("2", 0.95, 1.143, 0.965, 1.397, PadShape.Oval)); f.Pads.Add(S("3", 0, -1.143, 0.965, 1.397, PadShape.Oval));
            Rect(f, -1.5, -0.7, 1.5, 0.7);
            L.Add(Done(f));
            // D1~D4 ESDA14V2L: 패드 1.016 × 1.524, 핀 간격 2.032, 열 간격 2.159
            var e = new Footprint { Name = "SOT23-ESDA14V2L" };
            e.Pads.Add(S("1", -1.016, 1.08, 1.016, 1.524, PadShape.Oval)); e.Pads.Add(S("2", 1.016, 1.08, 1.016, 1.524, PadShape.Oval)); e.Pads.Add(S("3", 0, -1.08, 1.016, 1.524, PadShape.Oval));
            Rect(e, -1.6, -0.6, 1.6, 0.6);
            L.Add(Done(e));
            // 트랜지스터용 SOT23 (YPC20A Q1 MMBT9013, DUTCHCOFFEE Q1~Q3 MMBT2222A/S8550, 실크 B C E): 패드 1.143 × 1.778, 핀 간격 2.032, 열 간격 2.54
            var q = new Footprint { Name = "SOT23-BCE" };
            q.Pads.Add(S("1", -1.016, 1.27, 1.143, 1.778, PadShape.Oval)); q.Pads.Add(S("2", 1.016, 1.27, 1.143, 1.778, PadShape.Oval)); q.Pads.Add(S("3", 0, -1.27, 1.143, 1.778, PadShape.Oval));
            Rect(q, -1.7, -0.5, 1.7, 0.5);
            L.Add(Done(q));
            // SOT23-5 (U13 STMPS2151) / SOT23-6 (D10 ESDA6V1BC6): 패드 0.5 × 2.0, 핀 간격 0.95, 열 간격 3.2
            var s5 = new Footprint { Name = "SOT23-5" };
            s5.Pads.AddRange(new[] { S("1", -0.95, 1.6, 0.5, 2.0, PadShape.Oval), S("2", 0, 1.6, 0.5, 2.0, PadShape.Oval), S("3", 0.95, 1.6, 0.5, 2.0, PadShape.Oval), S("4", 0.95, -1.6, 0.5, 2.0, PadShape.Oval), S("5", -0.95, -1.6, 0.5, 2.0, PadShape.Oval) });
            Rect(s5, -1.55, -0.45, 1.55, 0.45); InnerDot(s5, 0.12);
            L.Add(Done(s5));
            var s6 = new Footprint { Name = "SOT23-6" };
            s6.Pads.AddRange(new[] { S("1", -0.95, 1.6, 0.5, 2.0, PadShape.Oval), S("2", 0, 1.6, 0.5, 2.0, PadShape.Oval), S("3", 0.95, 1.6, 0.5, 2.0, PadShape.Oval), S("4", 0.95, -1.6, 0.5, 2.0, PadShape.Oval), S("5", 0, -1.6, 0.5, 2.0, PadShape.Oval), S("6", -0.95, -1.6, 0.5, 2.0, PadShape.Oval) });
            Rect(s6, -1.55, -0.45, 1.55, 0.45); InnerDot(s6, 0.12);
            L.Add(Done(s6));
            // SC70-5 (U29 74HC1G14): 패드 1.778 × 0.356, 핀 간격 0.65, 열 간격 2.7. 1~3 왼쪽 위→아래, 4 오른쪽 아래, 5 오른쪽 위
            var sc = new Footprint { Name = "SC70-5" };
            sc.Pads.AddRange(new[] { S("1", -1.35, -0.65, 1.778, 0.356, PadShape.Oval), S("2", -1.35, 0, 1.778, 0.356, PadShape.Oval), S("3", -1.35, 0.65, 1.778, 0.356, PadShape.Oval), S("4", 1.35, 0.65, 1.778, 0.356, PadShape.Oval), S("5", 1.35, -0.65, 1.778, 0.356, PadShape.Oval) });
            Rect(sc, -0.25, -1.1, 0.25, 1.1); InnerDot(sc, 0.08);
            L.Add(Done(sc)); Alias(sc, "SOT353");
            // SOT223 (U6 LM1117S): 다리 1.5 × 2.1 (둥근 끝), 간격 2.3, 탭 3.8 × 2.0, 열 간격 6.3
            var t = new Footprint { Name = "SOT223" };
            t.Pads.AddRange(new[] { S("1", -2.3, 3.15, 1.5, 2.1, PadShape.Oval), S("2", 0, 3.15, 1.5, 2.1, PadShape.Oval), S("3", 2.3, 3.15, 1.5, 2.1, PadShape.Oval), S("4", 0, -3.15, 3.8, 2.0) });
            Rect(t, -3.3, -1.8, 3.3, 1.8);
            L.Add(Done(t));
        }
        // --- 2면 IC ---
        var so8 = Dual("SOIC8", 8, 1.27, 6.096, 1.778, 0.762, PadShape.Oval, 3.9, 4.9); L.Add(so8); Alias(so8, "SO8", "SOP8", "SO-8");   // U1/U3/U5/U8/U9
        L.Add(Dual("TSSOP16", 16, 0.65, 6.2, 1.778, 0.356, PadShape.Oval, 4.4, 5.0));    // U2 SP3232EEY
        L.Add(Dual("TSSOP20", 20, 0.65, 6.6, 1.778, 0.356, PadShape.Oval, 4.4, 6.5));    // U4/U26/U27/U28
        L.Add(Dual("SO4", 4, 1.27, 7.112, 1.778, 0.762, PadShape.Oval, 3.7, 2.7));       // U14~U25 TLP290
        L.Add(Dual("SOP4", 4, 2.54, 6.858, 2.032, 1.27, PadShape.Oval, 4.4, 4.3));        // PC1~PC6 AQY212S
        // --- 4면 IC ---
        L.Add(Quad("LQFP100", 100, 0.5, 16.2, 2.0, 0.25, 14.0, 0, false));                // U7 STM32H743VG
        L.Add(Quad("QFN24", 24, 0.5, 4.6, 1.4, 0.25, 4.0, 2.6, true));                    // U11 LAN8742A (노출 패드 = 25번)

        // --- 커넥터 ---
        {
            // J4 2×20 핀헤더 (2.54, 패드 Ø1.778, 드릴 0.991). 1번 사각, 2번은 옆 열
            var f = new Footprint { Name = "HDR2X20" };
            int k = 1;
            for (int r = 0; r < 20; r++) for (int c = 0; c < 2; c++) { f.Pads.Add(Th(k.ToString(), -1.27 + c * 2.54, -24.13 + r * 2.54, 1.778, 0.991, k == 1)); k++; }
            Rect(f, -2.54, -25.4, 2.54, 25.4);
            L.Add(Done(f));
        }
        for (int n = 2; n <= 8; n++)
        {
            // 연호 SMW250-nn (J2, J5): 2.5 피치, 패드 1.651 × 2.286 둥근 끝 (1번 사각), 드릴 0.991
            var f = new Footprint { Name = $"SMW250-{n:00}" };
            double x0 = -2.5 * (n - 1) / 2;
            for (int i = 0; i < n; i++) f.Pads.Add(T((i + 1).ToString(), x0 + i * 2.5, 0, 1.651, 2.286, 0.991, i == 0 ? PadShape.Rect : PadShape.Oval));
            double hx = ((n - 1) * 2.5 + 4.9) / 2;
            Rect(f, -hx, -3.4, hx, 2.4); Line(f, -hx, -2.6, hx, -2.6);
            L.Add(Done(f));
        }
        for (int n = 2; n <= 8; n++)
        {
            // DINKLE ECH350R-0n (J1, 직각): 3.5 피치, 패드 2.286 × 3.81 둥근 끝, 드릴 1.6. 몸체는 핀 줄 위쪽(보드 가장자리 쪽)
            var f = new Footprint { Name = $"ECH350R-{n:00}" };
            double x0 = -3.5 * (n - 1) / 2;
            for (int i = 0; i < n; i++) f.Pads.Add(T((i + 1).ToString(), x0 + i * 3.5, 0, 2.286, 3.81, 1.6, i == 0 ? PadShape.Rect : PadShape.Oval));
            double hx = 3.5 * (n - 1) / 2 + 2.15;
            Rect(f, -hx, -8.1, hx, 1.0);
            L.Add(Done(f));
        }
        for (int n = 2; n <= 5; n++)
        {
            // DINKLE 5EHDRC-0nP (J3, 직각): 5.0 피치, 패드 3.048 × 4.318 둥근 끝, 드릴 1.8. 거버 그대로 1번이 오른쪽(▲ 표시), 몸체는 핀 줄 위쪽
            var f = new Footprint { Name = $"5EHDRC-{n:00}P" };
            double x0 = 5.0 * (n - 1) / 2;
            for (int i = 0; i < n; i++) f.Pads.Add(T((i + 1).ToString(), x0 - i * 5.0, 0, 3.048, 4.318, 1.8, i == 0 ? PadShape.Rect : PadShape.Oval));
            double hx = 5.0 * (n - 1) / 2 + 3.3;
            Rect(f, -hx, -9.0, hx, 1.65);
            Line(f, x0 - 0.5, 3.1, x0 + 0.5, 3.1); Line(f, x0 - 0.5, 3.1, x0, 2.4); Line(f, x0 + 0.5, 3.1, x0, 2.4);   // ▲ 1번
            L.Add(Done(f));
        }
        {
            // P1 D-SUB 9 수컷 직각: 위 5핀(1~5) / 아래 4핀(6~9), 핀 간격 2.743, 줄 간격 2.84, 고정 구멍 Ø3.2 (패드 5.08 × 3.81) 간격 24.99
            var f = new Footprint { Name = "DB9M" };
            for (int i = 0; i < 5; i++) f.Pads.Add(Th((i + 1).ToString(), -5.486 + i * 2.743, -1.42, 1.778, 0.991, i == 0));
            for (int i = 0; i < 4; i++) f.Pads.Add(Th((i + 6).ToString(), -4.115 + i * 2.743, 1.42, 1.778, 0.991));
            f.Pads.Add(T("M1", -12.495, 0, 5.08, 3.81, 3.2, PadShape.Oval)); f.Pads.Add(T("M2", 12.495, 0, 5.08, 3.81, 3.2, PadShape.Oval));
            Rect(f, -15.4, -3.6, 15.4, 3.5); Rect(f, -8.4, 3.5, 8.4, 9.5);
            L.Add(Done(f)); Alias(f, "DB9M-RA");
        }
        {
            // P2 D-SUB 26 고밀도(HD) 직각: 위 1~9, 가운데 10~18, 아래 19~26, 핀 간격 2.29, 줄 간격 2.54, 드릴 1.2, 고정 구멍 Ø3.2 간격 33.32
            var f = new Footprint { Name = "DB26HD" };
            for (int i = 0; i < 9; i++) f.Pads.Add(T((i + 1).ToString(), -8.65 + i * 2.29, -2.54, 1.651, 2.032, 1.2, i == 0 ? PadShape.Rect : PadShape.Oval));
            for (int i = 0; i < 9; i++) f.Pads.Add(T((i + 10).ToString(), -9.79 + i * 2.29, 0, 1.651, 2.032, 1.2, PadShape.Oval));
            for (int i = 0; i < 8; i++) f.Pads.Add(T((i + 19).ToString(), -8.65 + i * 2.29, 2.54, 1.651, 2.032, 1.2, PadShape.Oval));
            f.Pads.Add(T("M1", -16.66, 0, 5.08, 3.81, 3.2, PadShape.Oval)); f.Pads.Add(T("M2", 16.66, 0, 5.08, 3.81, 3.2, PadShape.Oval));
            Rect(f, -19.6, -4.5, 19.6, 4.5); Rect(f, -12.5, 4.5, 12.5, 10.3);
            L.Add(Done(f)); Alias(f, "DB26HD-RA", "DB26-3M");
        }
        {
            // U12 RJ45 (RT7-114AAG1A): 1~8 지그재그 (1 사각, 오른쪽 위), 드릴 0.914. LED 9/10 = 왼쪽(G), 11/12 = 오른쪽(Y), 드릴 0.991.
            // 쉴드 S1/S2 둥근 끝 2.032 × 3.048 드릴 1.6, 위치 구멍 H1/H2 Ø3.3 비도금
            var f = new Footprint { Name = "RJ45-RT7-114AAG1A" };
            double[] px = { 4.445, 3.175, 1.905, 0.635, -0.635, -1.905, -3.175, -4.445 };
            for (int i = 0; i < 8; i++) f.Pads.Add(Th((i + 1).ToString(), px[i], i % 2 == 0 ? -8.89 : -6.35, 1.778, 0.914, i == 0));
            f.Pads.Add(T("9", -6.775, 2.54, 1.905, 1.524, 0.991, PadShape.Oval)); f.Pads.Add(T("10", -6.775, 4.57, 1.905, 1.524, 0.991, PadShape.Oval));
            f.Pads.Add(T("11", 6.775, 2.54, 1.905, 1.524, 0.991, PadShape.Oval)); f.Pads.Add(T("12", 6.775, 4.57, 1.905, 1.524, 0.991, PadShape.Oval));
            f.Pads.Add(T("S1", -7.825, -3.05, 2.032, 3.048, 1.6, PadShape.Oval)); f.Pads.Add(T("S2", 7.825, -3.05, 2.032, 3.048, 1.6, PadShape.Oval));
            f.Pads.Add(T("H1", -5.715, 0, 3.3, 3.3, 3.3, PadShape.Circle)); f.Pads.Add(T("H2", 5.715, 0, 3.3, 3.3, 3.3, PadShape.Circle));
            Rect(f, -7.95, -10.6, 7.95, 11.0);
            L.Add(Done(f)); Alias(f, "RT7-114AAG1A");
        }
        {
            // 거버의 J6 (실크 'A1HSXX'): USB A 리셉터클 직각 4핀 (2.5/2.0/2.5), 쉴드 Ø2.489 패드 3.81 간격 13.14
            var f = new Footprint { Name = "USB-A-RA" };
            double[] px = { -3.5, -1.0, 1.0, 3.5 };
            for (int i = 0; i < 4; i++) f.Pads.Add(T((i + 1).ToString(), px[i], -2.71, 1.524, 2.286, 0.991, i == 0 ? PadShape.Rect : PadShape.Oval));
            f.Pads.Add(Th("S1", -6.57, 0, 3.81, 2.489)); f.Pads.Add(Th("S2", 6.57, 0, 3.81, 2.489));
            Rect(f, -6.6, -4.2, 6.6, 10.0);
            L.Add(Done(f));
        }
        {
            // LED1 3FGR4HD-T2 (4핀 2색 LED): 왼쪽 사각 2개(+), 오른쪽 둥근 2개. 2.5 × 2.54 격자, 패드 Ø1.778 드릴 0.991
            //  1 = 왼쪽 위, 2 = 오른쪽 위(G), 3 = 왼쪽 아래, 4 = 오른쪽 아래(R) — 데이터시트로 확인 필요
            var f = new Footprint { Name = "3FGR4HD" };
            f.Pads.Add(Th("1", -1.25, -1.27, 1.778, 0.991, true)); f.Pads.Add(Th("2", 1.25, -1.27, 1.778, 0.991));
            f.Pads.Add(Th("3", -1.25, 1.27, 1.778, 0.991, true)); f.Pads.Add(Th("4", 1.25, 1.27, 1.778, 0.991));
            Rect(f, -2.5, -2.6, 2.6, 2.6); Line(f, -3.6, -0.5, -2.8, -0.5); Line(f, -3.2, -0.9, -3.2, -0.1);
            L.Add(Done(f)); Alias(f, "3FGR4HD-T2");
        }
        {
            // SW1 KLT-1105VF (3.6mm) 직각 택트 스위치: 접점 1/2 Ø1.778 드릴 0.991 간격 4.5, 고정 다리 M1/M2 Ø2.54 드릴 1.295 간격 7.0
            var f = new Footprint { Name = "KLT-1105VF" };
            f.Pads.Add(Th("1", -2.25, 1.25, 1.778, 0.991)); f.Pads.Add(Th("2", 2.25, 1.25, 1.778, 0.991));
            f.Pads.Add(Th("M1", -3.5, -1.25, 2.54, 1.295)); f.Pads.Add(Th("M2", 3.5, -1.25, 2.54, 1.295));
            Rect(f, -3.6, -3.4, 3.6, 2.6);
            L.Add(Done(f));
        }

        // ================= DUTCHCOFFEE-2 (2024-06-19) 거버에서 — YPC20A 에 없던 것만 =================
        L.Add(Chip("R3225", 1.524, 2.794, 3.302, 0, 2.5)); Alias(L[^1], "R1210");                 // R54/R56/R66/R68 0.5Ω/0.5W
        L.Add(Chip("TT3528", 1.524, 3.048, 2.794, 3, 2.8));                                        // C4/C5/C9/C10/C31 10uF/TT/3528
        L.Add(FootprintGen.SmdEcap("5PI", 5.3, 1.524, 3.556, 1.651));                             // C30 10uF/50V/EC/5pi: 패드 3.556 × 1.651, 간격 5.08
        L.Add(Chip("BEAD120", 1.27, 1.016, 2.54, 0, 1.0));                                         // L2~L4 BEAD120: 패드 1.27 × 1.016, 간격 2.54
        {
            var f = new Footprint { Name = "FNR4020" };   // L1 FNR4020S220MT (4.0 × 4.0): 둥근 끝 패드 2.0 × 4.0, 간격 3.4
            f.Pads.Add(S("1", -1.7, 0, 2.0, 4.0, PadShape.Oval)); f.Pads.Add(S("2", 1.7, 0, 2.0, 4.0, PadShape.Oval));
            Rect(f, -2.1, -2.1, 2.1, 2.1);
            L.Add(Done(f));
        }
        L.Add(Dual("SOIC16", 16, 1.27, 6.096, 1.778, 0.762, PadShape.Oval, 3.9, 9.9)); Alias(L[^1], "SO16", "SOP16");   // U3/U4 HX711
        {
            var f = Dual("SOIC8-EP", 8, 1.27, 5.842, 1.778, 0.762, PadShape.Oval, 3.9, 4.9);   // U10/U12/U13/U15 A4950E: 노출 패드 9 = 2.41 × 3.3
            f.Pads.Add(S("9", 0, 0, 2.41, 3.3)); FootprintLibrary.UpdateCourtyard(f); L.Add(f);
            var g = Dual("HTSSOP16", 16, 0.65, 6.2, 1.778, 0.356, PadShape.Oval, 4.4, 5.0);   // U6/U7 DRV8874PWPR: 노출 패드 17 = 2.46 × 3.55
            g.Pads.Add(S("17", 0, 0, 2.46, 3.55)); FootprintLibrary.UpdateCourtyard(g); L.Add(g);
        }
        L.Add(Quad("LQFP64", 64, 0.5, 12.25, 2.2, 0.25, 10.0, 0, false));                           // U1 STM32F072R8T6
        for (int n = 2; n <= 8; n++)
        {
            // 연호 SMAW250-nn (J1~J4, J11, J12): 2.5 피치, 패드 Ø1.778 (1번 사각), 드릴 0.991. 몸체는 핀 줄 위쪽
            var f = new Footprint { Name = $"SMAW250-{n:00}" };
            double x0 = -2.5 * (n - 1) / 2;
            for (int i = 0; i < n; i++) f.Pads.Add(Th((i + 1).ToString(), x0 + i * 2.5, 0, 1.778, 0.991, i == 0));
            double hx = ((n - 1) * 2.5 + 4.9) / 2;
            Rect(f, -hx, -6.0, hx, 1.9);
            L.Add(Done(f));
        }
        foreach (var n in new[] { 12, 14 })
        {
            // J6/J8 CON12, J7/J9 CON14: 1열 2.54 헤더, 패드 Ø1.778 (1번 사각), 드릴 0.991
            var f = new Footprint { Name = $"HDR1X{n}" };
            double y0 = -2.54 * (n - 1) / 2;
            for (int i = 0; i < n; i++) f.Pads.Add(Th((i + 1).ToString(), 0, y0 + i * 2.54, 1.778, 0.991, i == 0));
            Rect(f, -1.27, y0 - 1.27, 1.27, -y0 + 1.27);
            L.Add(Done(f)); Alias(f, $"CON{n}");
        }
        {
            var f = new Footprint { Name = "LED3MM" };   // D1 LED/DIP: 패드 Ø1.524 (1 = A 사각), 드릴 0.813, 간격 2.54
            f.Pads.Add(Th("1", -1.27, 0, 1.524, 0.813, true)); f.Pads.Add(Th("2", 1.27, 0, 1.524, 0.813));
            f.Arcs.Add(new[] { 0.0, 0, 2.4, 0, 360 }); Line(f, 2.4, -1.3, 2.4, 1.3);
            L.Add(Done(f));
            var b = new Footprint { Name = "BUZZER12" };   // BZ1 SM-1205C: 지름 12, 핀 간격 7.62, 패드 Ø1.778 (1 = + 사각), 드릴 0.991
            b.Pads.Add(Th("1", -3.81, 0, 1.778, 0.991, true)); b.Pads.Add(Th("2", 3.81, 0, 1.778, 0.991));
            b.Arcs.Add(new[] { 0.0, 0, 6.0, 0, 360 }); Line(b, -3.81, -1.6, -3.81, -2.4); Line(b, -4.21, -2.0, -3.41, -2.0);
            L.Add(Done(b)); Alias(b, "SM-1205C");
        }
        return L;
    }

    /// <summary>YPC20A 보드의 부품 이름(값) → 풋프린트. PCB Footprint 속성이 비었을 때 값으로 찾음 (정규식, 대소문자 무시)</summary>
    public static readonly (string Pattern, string Footprint)[] PartMap =
    {
        ("^ESDA14V2L", "SOT23-ESDA14V2L"),
        ("^MMBT(9013|9012|2222A?|2907A?|3904|3906)|^S(8050|8550|9013|9012)", "SOT23-BCE"),
        ("^TL431|^ESDA6V1L", "SOT23"),
        ("^MMBZ52\\d\\d", "SOT23"),
        ("^ESDA6V1BC6", "SOT23-6"),
        ("^USBLC6-4SC6", "SOT23-6"),
        ("^STMPS2151", "SOT23-5"),
        ("^74(HC|LVC|AHC)1G\\d+", "SC70-5"),
        ("^1N4148W", "SOD123"),
        ("^1N400[1-7]W", "SMA"),
        ("^SS1[2-6]", "SMA"),
        ("^1SMB\\d", "SMB"),
        ("^LM1117S", "SOT223"),
        ("^TPS54231D", "SOIC8"),
        ("^TLP2168", "SOIC8"),
        ("^AT25DN512C", "SOIC8"),
        ("^AT24C\\d+", "SOIC8"),
        ("^SP3232EEY", "TSSOP16"),
        ("^74(LVC|ACT|HC|AHC)573APW|^74(LVC|ACT|HC|AHC)573PW", "TSSOP20"),
        ("^TLP290", "SO4"),
        ("^AQY21\\dS", "SOP4"),
        ("^STM32[A-Z]\\d{3}V|LQFP-?100", "LQFP100"),
        ("^LAN8742A", "QFN24"),
        ("^ABM3-", "ABM3"),
        ("^NX3215SA", "NX3215SA"),
        ("^SC7850D", "SC7850D"),
        ("^SMW250-(0[2-8])", "SMW250-$1"),
        ("^ECH350R-(0[2-8])", "ECH350R-$1"),
        ("^5EHDRC\\(([2-5])P\\)", "5EHDRC-0$1P"),
        ("^PINHEADER_SOCKET\\s*2X20", "HDR2X20"),
        ("^CONNECTOR\\s*DB9M", "DB9M"),
        ("^CONNECTOR\\s*DB26", "DB26HD"),
        ("^RT7-114AAG1A", "RJ45-RT7-114AAG1A"),
        ("^3FGR4HD", "3FGR4HD"),
        ("^KLT-1105VF", "KLT-1105VF"),
        ("^BEAD120", "BEAD120"),
        ("^BEAD$", "L2012"),
        ("^HX711", "SOIC16"),
        ("^A4950E", "SOIC8-EP"),
        ("^DRV8874PWP", "HTSSOP16"),
        ("^STM32[A-Z]\\d{3}R|LQFP-?64", "LQFP64"),
        ("^SMAW250-(0[2-8])", "SMAW250-$1"),
        ("^SMAW250-([2-8])$", "SMAW250-0$1"),
        ("^ECH350R-([2-8])$", "ECH350R-0$1"),
        ("^5EHDRC-([2-5])P", "5EHDRC-0$1P"),
        ("^CON(12|14)$", "HDR1X$1"),
        ("^FNR4020", "FNR4020"),
        ("^SM-1205C", "BUZZER12"),
        ("^LED/DIP", "LED3MM"),
        ("^LED[RGBYW]?$", "LED2012"),
    };

    /// <summary>값(부품 이름)으로 풋프린트 이름 찾기: 부품 표 → 값 안의 패키지 표기(SO-08, SOT-23, DO-214AC …). 없으면 null</summary>
    public static string? FromPart(string? value)
    {
        var v = (value ?? "").Trim();
        if (v.Length == 0) return null;
        foreach (var (pat, fp) in PartMap)
        {
            var m = Regex.Match(v, pat, RegexOptions.IgnoreCase);
            if (m.Success) return m.Result(fp);
        }
        foreach (var tok in Regex.Split(v, "[/()\\s,;]+"))
            if (Package(tok) is { } p) return p;
        return null;
    }

    /// <summary>패키지 표기 통일: SO-08 / SO8 / SOP8 → SOIC8, SOT-23 → SOT23, SOT-223 → SOT223, DO-214AC → SMA, DO-214AA → SMB, SO16 → SOIC16. 아니면 null</summary>
    public static string? Package(string? tok)
    {
        var u = Regex.Replace((tok ?? "").Trim().ToUpperInvariant(), "\\s", "");
        Match m;
        if ((m = Regex.Match(u, "^(?:SOIC|SOP|SO)-?0*(8|14|16)$")).Success) return "SOIC" + m.Groups[1].Value;
        if (Regex.IsMatch(u, "^SOT-?223$")) return "SOT223";
        if ((m = Regex.Match(u, "^SOT-?23(?:-?([56]))?$")).Success) return m.Groups[1].Success ? "SOT23-" + m.Groups[1].Value : "SOT23";
        if (Regex.IsMatch(u, "^(DO-?214AC|SMA)$")) return "SMA";
        if (Regex.IsMatch(u, "^(DO-?214AA|SMB)$")) return "SMB";
        if (Regex.IsMatch(u, "^SOD-?123$")) return "SOD123";
        if ((m = Regex.Match(u, "^(LQFP|TSSOP)-?(\\d+)$")).Success) return m.Groups[1].Value + m.Groups[2].Value;
        return null;
    }

    // ---------- 예전 기본 풋프린트 → 새 모양으로 바꾸기 ----------
    static readonly JsonSerializerOptions JsonOpt = new() { IncludeFields = true, WriteIndented = true, Converters = { new JsonStringEnumConverter() } };

    public static string Hash(Footprint f)
    {
        var s = JsonSerializer.Serialize(f, JsonOpt);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s)))[..16];
    }

    /// <summary>v0.18.0 까지의 기본 풋프린트 중 이번에 모양이 바뀐 것의 지문 (사용자가 고치지 않은 것만 새 모양으로 바꿈)</summary>
    public static readonly HashSet<string> OldStandardHashes = new()
    {
        "619F85A8487FB6AF", // 5PI
        "5B01CB83F6AD9F67", // 6.3PI
        "AD9F074A9A2AE1FB", // 8PI
        "E40EE2F685131DA8", // ABM3
        "BB386DDBD18A6FDB", // C0805
        "4E1A6091DF840FF9", // C1206
        "135475559814876A", // C2012
        "E3F4D6A3EA3D3639", // C3216
        "BD5EDAD49C2C2ECB", // LQFP64
        "79E64BD7B1363FE2", // LQFP100
        "2B895081FCBF72DE", // QFN24
        "7943BEFF3562F1EE", // R0805
        "A29991572A27DFAB", // R1206
        "0B1B3F3029B46EDA", // R2012
        "5B1EA8761C6E47B7", // R3216
        "D59A82C1D95C773F", // SMA
        "5E520A61271E345D", // SMB
        "B052DBA6800915C3", // SMW250-02
        "B6B5C50DB5B60074", // SMW250-03
        "76EEDABDC752B432", // SMW250-04
        "F424CEA4C8226217", // SMW250-05
        "A694791EBDED2A8F", // SMW250-06
        "06BCB81716130946", // SMW250-07
        "1F6D62F9D6FB48D3", // SMW250-08
        "3688CBC95E73283D", // SOD123
        "4D351EF5AC51ED10", // SOIC8
        "FA688F2F032D7EC6", // SOIC16
        "DCF418EA56982BEA", // SOT23
        "ED238BD3F7B90802", // SOT23-5
        "2EF767C5811E1135", // SOT23-6
        "FA25307E6F60A99F", // SOT223
        "7BB37038A0B1E973", // TSSOP16
        "92F4EC4F75C5470C", // TSSOP20
        "B07FA6ED0A5C3E0F", // TT3216
        "B08492F92E4E54BC", // TT3528
        // v0.19.1: 콘덴서 실크를 둥근 외곽 + 가운데 선으로 (v0.18.0 / v0.19.0 의 콘덴서 모양)
        "7174185A97BABD2D", // C0402
        "A07E428AC484623A", // C0603
        "ED7E9DE686D0AD95", // C1005
        "A95D1F1157995A49", // C1608
        "2F53B6FF21235D8D", // C0805 v0.19.0
        "202C1B76F65F6544", // C1206 v0.19.0
        "95C852E4998C09F1", // C2012 v0.19.0
        "C0E2D0E0B5CD6B26", // C3216 v0.19.0
        // v0.19.2: 1번 핀 점을 몸체 안쪽으로, 다이오드 기호·K 굵은 선, 탄탈 + 굵은 선·+ 기호, 전해 + 안쪽 (v0.19.1 까지의 모양)
        "833BCC3B61B2B452", // 10PI v0.19.1
        "F0459ABCF65113E8", // 4PI v0.19.1
        "62B64BA7A379BFB8", // 5PI v0.19.1
        "A747AD882A5A8164", // 6.3PI v0.19.1
        "C4631B641624C1DE", // 8PI v0.19.1
        "5AA534C1B8593F38", // HTSSOP16 v0.19.1
        "21F8A0CA1D9E0220", // LED0805 v0.19.1
        "763CF4892FDF002E", // LED2012 v0.19.1
        "09F32C71F5450395", // QFN16 v0.19.1
        "5312EC22EAD5A43B", // QFN20 v0.19.1
        "D5D364520C32BB3C", // QFN24 v0.19.1
        "99736F9D6716B4B4", // QFN32 v0.19.1
        "3299BAD61DB5ADDF", // QFN48 v0.19.1
        "9C39759197E3BD79", // SC70-5 v0.19.1
        "3F8D85ABA20B67C4", // SMA v0.19.1
        "0CF333FEF70DAFBA", // SMB v0.19.1
        "87FE87B3E30299F7", // SMC v0.19.1
        "5EC070D99D3F009D", // SO-8 v0.19.1
        "85553EEEC4CE8FE3", // SO16 v0.19.1
        "B90FA844C352ABC6", // SO4 v0.19.1
        "8E29C6E48699B541", // SO8 v0.19.1
        "FDA8C0F547295D43", // SOD123 v0.19.1
        "9A772CFB28B1D58F", // SOD323 v0.19.1
        "A3BC4E65950EA6A9", // SOIC16 v0.19.1
        "C25F540C59901063", // SOIC8 v0.19.1
        "2F3E7A0EE7453853", // SOIC8-EP v0.19.1
        "154D412E3F20F2EA", // SOP16 v0.19.1
        "0BBA58443217131B", // SOP4 v0.19.1
        "72A6BFC85BC7220E", // SOP8 v0.19.1
        "76D43A6106784406", // SOT23-5 v0.19.1
        "CD9B74BDAA766DE5", // SOT23-6 v0.19.1
        "F62FA389D1D46E37", // SOT353 v0.19.1
        "4B4DCBE6FDB2A361", // TSSOP16 v0.19.1
        "682FDEFD580401CE", // TSSOP20 v0.19.1
        "7E35A7B68D9DF5EC", // TT3216 v0.19.1
        "BF6EFDB43BB3B729", // TT3528 v0.19.1
        "E34E5FA19BF064E8", // TT6032 v0.19.1
        "EEA5CB91C1E2A4AE", // TT7343 v0.19.1
        "CBC3F5C49BCA02E8", // TT7361 v0.19.1
    };
}
