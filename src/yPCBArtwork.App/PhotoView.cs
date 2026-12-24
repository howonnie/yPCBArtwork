// yPCBArtwork - 사진처럼 보기 (실물 미리보기)
//  만든 보드가 공장에서 나왔을 때 어떻게 보일지 사진처럼 그린다.
//  - 솔더마스크(초록·검정·파랑·빨강·흰색·보라·노랑): 맨 기판 위는 어둡게, 동박 위는 밝게, 동박 가장자리는 빛을 받아 도드라짐
//  - 드러난 패드는 표면처리 색 (금도금 ENIG / 납 HASL / 구리 OSP), 금속 결·반사
//  - 실크는 패드 위에서 잘림 (실제 공장과 같이), 비아는 마스크로 덮임(텐팅)
//  - 구멍·컷아웃·슬롯은 뚫려 아래 바닥과 그림자가 보임, 도금 구멍은 안쪽 벽이 금속
//  - TOP 은 위에서, BOTTOM 은 뒤집어 아래에서 본 모습 (글자가 바로 읽힘)
//  계산: GDI+ 로 층별 흑백 마스크(동박·마스크 열림·구멍·실크·외곽)를 그린 뒤 화소마다 합성한다.
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using YPcb.Core;

namespace YPcb.App;

public enum MaskColor { Green, Black, Blue, Red, White, Purple, Yellow }
public enum SurfaceFinish { Enig, Hasl, Osp }

public class PhotoOptions
{
    public MaskColor Mask = MaskColor.Green;
    public SurfaceFinish Finish = SurfaceFinish.Enig;
    /// <summary>0 자동 (흰색·노랑 마스크면 검정, 나머지 흰색), 1 흰색, 2 검정</summary>
    public int Silk;
    /// <summary>0 TOP + BOTTOM 나란히, 1 TOP 만, 2 BOTTOM 만</summary>
    public int Sides;
    /// <summary>두 면 배치: 0 자동 (가로로 긴 보드는 위아래), 1 나란히(좌우), 2 위아래</summary>
    public int Layout;
    /// <summary>위 제목(TOP / BOTTOM)과 아래 보드 이름·크기</summary>
    public bool Labels = true;

    public static readonly string[] MaskNames = { "초록", "검정", "파랑", "빨강", "흰색", "보라", "노랑" };
    public static readonly string[] FinishNames = { "금도금 (ENIG)", "납 (HASL)", "구리 (OSP)" };
    public static readonly string[] SilkNames = { "자동", "흰색", "검정" };
    public static readonly string[] SideNames = { "TOP + BOTTOM", "TOP 만", "BOTTOM 만" };
    public static readonly string[] LayoutNames = { "자동", "좌우", "위아래" };

    public bool BlackSilk => Silk == 2 || Silk == 0 && (Mask == MaskColor.White || Mask == MaskColor.Yellow);

    /// <summary>"green", "초록", "enig" 같은 이름으로 고르기 (명령줄용). 모르는 이름은 false</summary>
    public bool TrySet(string word)
    {
        string w = word.Trim().ToLowerInvariant();
        string[] me = { "green", "black", "blue", "red", "white", "purple", "yellow" };
        for (int i = 0; i < me.Length; i++) if (w == me[i] || w == MaskNames[i]) { Mask = (MaskColor)i; return true; }
        if (w is "enig" or "gold" or "금") { Finish = SurfaceFinish.Enig; return true; }
        if (w is "hasl" or "tin" or "납") { Finish = SurfaceFinish.Hasl; return true; }
        if (w is "osp" or "copper" or "구리") { Finish = SurfaceFinish.Osp; return true; }
        if (w is "top") { Sides = 1; return true; }
        if (w is "bottom" or "bot") { Sides = 2; return true; }
        if (w is "both") { Sides = 0; return true; }
        if (w is "horizontal" or "좌우") { Layout = 1; return true; }
        if (w is "vertical" or "위아래") { Layout = 2; return true; }
        if (w is "whitesilk") { Silk = 1; return true; }
        if (w is "blacksilk") { Silk = 2; return true; }
        if (w is "nolabels") { Labels = false; return true; }
        return false;
    }
}

public static class PhotoRender
{
    const double Margin = 4, Gap = 8, Head = 7, Foot = 6;   // mm (그림 둘레 여백, 두 면 사이, 위 제목, 아래 글)

    /// <summary>두 면을 위아래로 놓는가. 자동이면 16:10 화면에 더 크게 들어가는 쪽
    /// (가로가 세로의 약 1.7배를 넘는 보드는 위아래)</summary>
    public static bool Vertical(Board b, PhotoOptions o)
    {
        if (o.Sides != 0) return false;
        if (o.Layout != 0) return o.Layout == 2;
        double Fit((double w, double h) c) => Math.Min(16 / c.w, 10 / c.h);
        return Fit(CanvasMm(b, o, true)) > Fit(CanvasMm(b, o, false));
    }

    /// <summary>캔버스 크기 (mm)</summary>
    public static (double w, double h) CanvasMm(Board b, PhotoOptions o) => CanvasMm(b, o, Vertical(b, o));
    static (double w, double h) CanvasMm(Board b, PhotoOptions o, bool vertical)
    {
        int n = o.Sides == 0 ? 2 : 1;
        double head = o.Labels ? Head : 0, foot = o.Labels ? Foot : 0;
        if (vertical && n == 2)
            return (2 * Margin + b.Width, 2 * Margin + 2 * (head + b.Height) + Gap + foot);
        return (2 * Margin + n * b.Width + (n - 1) * Gap, 2 * Margin + head + b.Height + foot);
    }

    /// <summary>화소 수가 maxPixels 를 넘지 않는 가장 큰 배율 (px/mm, 최대 maxScale)</summary>
    public static double FitScale(Board b, PhotoOptions o, double maxPixels, double maxScale = 40)
    {
        var (w, h) = CanvasMm(b, o);
        return Math.Max(2, Math.Min(maxScale, Math.Sqrt(maxPixels / (w * h))));
    }

    struct Rgb { public float R, G, B; public Rgb(float r, float g, float b) { R = r; G = g; B = b; } }
    static Rgb C(int r, int g, int b) => new(r, g, b);
    static Rgb Lerp(Rgb a, Rgb b, float t) => new(a.R + (b.R - a.R) * t, a.G + (b.G - a.G) * t, a.B + (b.B - a.B) * t);
    static Rgb Mul(Rgb a, float k) => new(a.R * k, a.G * k, a.B * k);
    static Rgb Add(Rgb a, float k) => new(a.R + k, a.G + k, a.B + k);

    // 마스크 색: 맨 기판 위, 동박 위, 광택 (반사 세기)
    static (Rgb bare, Rgb cu, float gloss) MaskTone(MaskColor m) => m switch
    {
        MaskColor.Black => (C(17, 18, 20), C(34, 36, 39), 1.3f),
        MaskColor.Blue => (C(10, 36, 96), C(30, 70, 146), 1.0f),
        MaskColor.Red => (C(122, 16, 20), C(168, 38, 36), 1.0f),
        MaskColor.White => (C(214, 216, 212), C(234, 235, 231), 0.5f),
        MaskColor.Purple => (C(56, 20, 80), C(92, 46, 122), 1.0f),
        MaskColor.Yellow => (C(190, 158, 18), C(220, 192, 58), 0.7f),
        _ => (C(13, 76, 38), C(40, 128, 58), 1.0f),
    };
    static Rgb MetalTone(SurfaceFinish f) => f switch
    {
        SurfaceFinish.Hasl => C(192, 195, 200),
        SurfaceFinish.Osp => C(204, 126, 82),
        _ => C(214, 174, 92),
    };

    /// <summary>보드를 사진처럼 그린 그림. scale = px/mm</summary>
    public static Bitmap Render(Board b, PhotoOptions o, double scale)
    {
        var (cwMm, chMm) = CanvasMm(b, o);
        int w = Math.Max(16, (int)Math.Ceiling(cwMm * scale)), h = Math.Max(16, (int)Math.Ceiling(chMm * scale));
        float s = (float)scale;
        double head = o.Labels ? Head : 0;
        bool vert = Vertical(b, o);
        // 면별 변환 (mm → 화소). BOTTOM 은 좌우 뒤집기 (아래에서 본 모습). 위아래 배치면 BOTTOM 을 TOP 아래에
        var sides = new List<(int side, Matrix m, double x0, double y0)>();
        double x = Margin, y0 = Margin;
        foreach (int sd in o.Sides switch { 1 => new[] { 0 }, 2 => new[] { 1 }, _ => new[] { 0, 1 } })
        {
            double top = y0 + head;
            var m = sd == 0 ? new Matrix(s, 0, 0, s, (float)(x * s), (float)(top * s))
                            : new Matrix(-s, 0, 0, s, (float)((x + b.Width) * s), (float)(top * s));
            sides.Add((sd, m, x, y0));
            if (vert) y0 += head + b.Height + Gap; else x += b.Width + Gap;
        }
        double bottomY = sides.Max(t => t.y0) + head + b.Height;

        var pads = b.AllPads();
        double mm = b.Rules.MaskMargin;
        // ── 층별 마스크 ──
        float[] board = Raster(w, h, sides, (g, L) =>
        {
            g.FillPolygon(Brushes.White, b.OutlinePts(32).Select(p => new PointF((float)p.x, (float)p.y)).ToArray());
            foreach (var k in b.Cutouts)
            {
                if (k.Keepout) continue;
                if (k.Shape == CutoutShape.Circle) g.FillEllipse(Brushes.Black, (float)(k.X - k.R), (float)(k.Y - k.R), (float)(2 * k.R), (float)(2 * k.R));
                else { var pts = k.Outline().Select(p => new PointF((float)p.x, (float)p.y)).ToArray(); if (pts.Length >= 3) g.FillPolygon(Brushes.Black, pts); }
            }
        });
        float[] cu = Raster(w, h, sides, (g, L) =>
        {
            foreach (var q in b.Pours.Where(q => q.Layer == L))
            {
                foreach (var r in q.Rects)
                    g.FillRectangle(Brushes.White, (float)((r[0] - 0.5) * q.G), (float)((r[1] - 0.5) * q.G), (float)((r[2] - r[0] + 1) * q.G), (float)((r[3] - r[1] + 1) * q.G));
                foreach (var sp in q.Spokes ?? new()) Line(g, Color.White, sp[0], sp[1], sp[2], sp[3], sp[4]);
            }
            foreach (var t in b.Tracks.Where(t => t.Layer == L)) Line(g, Color.White, t.X1, t.Y1, t.X2, t.Y2, t.W);
            foreach (var p in pads) if (p.OnLayer(L) && !Gerber.IsNpth(p)) PrintRender.FillPad(g, Brushes.White, p.X, p.Y, p.W, p.H, p.Shape);
            foreach (var v in b.Vias) g.FillEllipse(Brushes.White, (float)(v.X - v.D / 2), (float)(v.Y - v.D / 2), (float)v.D, (float)v.D);
            foreach (var sl in b.Slots.Where(sl => sl.Valid && sl.Plated)) Line(g, Color.White, sl.X1, sl.Y1, sl.X2 + (sl.IsRound ? 0.001 : 0), sl.Y2, 2 * sl.OuterR);
        });
        float[] open = Raster(w, h, sides, (g, L) =>
        {
            foreach (var p in pads) if (p.OnLayer(L)) PrintRender.FillPad(g, Brushes.White, p.X, p.Y, Math.Max(0.01, p.W + 2 * mm), Math.Max(0.01, p.H + 2 * mm), p.Shape);
            foreach (var sl in b.Slots.Where(sl => sl.Valid)) Line(g, Color.White, sl.X1, sl.Y1, sl.X2 + (sl.IsRound ? 0.001 : 0), sl.Y2, 2 * sl.OuterR + 2 * mm);
        });
        // 뚫린 구멍 (부품 구멍·슬롯). plated: 도금 구멍만
        void Holes(Graphics g, bool platedOnly)
        {
            foreach (var p in pads.Where(p => !p.Smd && p.Drill > 0))
            {
                if (platedOnly && Gerber.IsNpth(p)) continue;
                if (Gerber.SlotOf(p) is { } sl) Line(g, Color.White, sl.x1, sl.y1, sl.x2, sl.y2, p.Drill);
                else g.FillEllipse(Brushes.White, (float)(p.X - p.Drill / 2), (float)(p.Y - p.Drill / 2), (float)p.Drill, (float)p.Drill);
            }
            foreach (var sl in b.Slots.Where(sl => sl.Valid && (!platedOnly || sl.Plated))) Line(g, Color.White, sl.X1, sl.Y1, sl.X2 + (sl.IsRound ? 0.001 : 0), sl.Y2, sl.W);
        }
        float[] hole = Raster(w, h, sides, (g, L) => Holes(g, false));
        float[] phole = Raster(w, h, sides, (g, L) => Holes(g, true));
        float[] via = Raster(w, h, sides, (g, L) =>
        {
            foreach (var v in b.Vias) g.FillEllipse(Brushes.White, (float)(v.X - v.Drill / 2), (float)(v.Y - v.Drill / 2), (float)v.Drill, (float)v.Drill);
        });
        float[] silk = Raster(w, h, sides, (g, L) =>
        {
            Gerber.Silk(b, (x1, y1, x2, y2, lw) => Line(g, Color.White, x1, y1, x2, y2, lw),
                (cx, cy, d) => g.FillEllipse(Brushes.White, (float)(cx - d / 2), (float)(cy - d / 2), (float)d, (float)d), L);
        });

        // ── 높이(동박 + 실크) → 빛 받는 면 ──
        int rEdge = Math.Max(1, (int)Math.Round(0.05 * scale));
        var height = new float[w * h];
        for (int i = 0; i < height.Length; i++) height[i] = cu[i] + 0.7f * silk[i] * (1 - open[i]);
        var hb = Blur(height, w, h, rEdge);
        var boardB = Blur(board, w, h, Math.Max(1, (int)Math.Round(0.12 * scale)));
        int rShadow = Math.Max(2, (int)Math.Round(0.9 * scale));
        var shadow = Blur(Shift(board, w, h, (int)Math.Round(0.7 * scale), (int)Math.Round(1.1 * scale)), w, h, rShadow);
        var holeB = Blur(hole, w, h, Math.Max(1, (int)Math.Round(0.08 * scale)));
        // 결 (노이즈): 고운 결 + 굵은 결 (HASL 울퉁불퉁)
        var rnd = new Random(12345);
        var noise = new float[w * h];
        for (int i = 0; i < noise.Length; i++) noise[i] = (float)(rnd.NextDouble() * 2 - 1);
        var lump = Blur(noise, w, h, Math.Max(1, (int)Math.Round(0.15 * scale)));
        float lumpK = 1f / Math.Max(0.02f, Std(lump));

        var (mBare, mCu, gloss) = MaskTone(o.Mask);
        var metal = MetalTone(o.Finish);
        float metalVar = o.Finish == SurfaceFinish.Hasl ? 0.07f : 0.015f;
        var silkCol = o.BlackSilk ? C(28, 28, 28) : C(236, 236, 228);
        var fr4 = C(190, 176, 120);
        var bgTop = C(46, 48, 52); var bgBot = C(26, 27, 30);
        float normK = rEdge * 1.6f;
        // 반사: 캔버스 왼쪽 위에서 오른쪽 아래로 넓은 띠
        float diag = w + h;

        var px = new byte[w * h * 4];
        Parallel.For(0, h, y =>
        {
            float fy = (float)y / h;
            var bg = Lerp(bgTop, bgBot, fy);
            for (int xx = 0; xx < w; xx++)
            {
                int i = y * w + xx;
                // 바닥 (보드 그림자)
                float vx = (float)xx / w - 0.5f, vy = fy - 0.5f;
                float vig = 1 - 0.35f * (vx * vx + vy * vy) * 2;
                var floor = Mul(bg, (1 - 0.55f * shadow[i]) * vig);
                floor = Add(floor, noise[i] * 1.5f);
                float bd = board[i];
                if (bd <= 0.002f) { Put(px, i, floor); continue; }

                // 빛: 왼쪽 위에서
                int xl = Math.Max(0, xx - 1), xr = Math.Min(w - 1, xx + 1), yu = Math.Max(0, y - 1), yd = Math.Min(h - 1, y + 1);
                float dhx = (hb[y * w + xr] - hb[y * w + xl]) * 0.5f, dhy = (hb[yd * w + xx] - hb[yu * w + xx]) * 0.5f;
                float shade = Math.Clamp((dhx + dhy) * 0.707f * normK, -1f, 1f);
                float spec = shade > 0 ? shade * shade * shade : 0;
                float band = (xx + y) / diag;   // 0..1
                float sheen = MathF.Exp(-(band - 0.32f) * (band - 0.32f) / 0.02f) * 0.6f + MathF.Exp(-(band - 0.78f) * (band - 0.78f) / 0.006f) * 0.25f;

                float c = cu[i], op = open[i];
                // 솔더마스크
                var mask = Lerp(mBare, mCu, c);
                mask = Mul(mask, 1 + 0.45f * shade);
                mask = Add(mask, (spec * 70 + sheen * 22) * gloss + noise[i] * 2.2f);
                // 마스크가 열린 곳: 금속 (동박 있음) 또는 맨 기판
                var m = Mul(metal, 1 + metalVar * lump[i] * lumpK + 0.25f * shade + 0.03f * noise[i]);
                m = Add(m, spec * 90 + sheen * 30 + (o.Finish == SurfaceFinish.Hasl ? MathF.Max(0, lump[i] * lumpK - 1.4f) * 18 : 0));
                var bare = Add(Mul(fr4, 0.9f + 0.05f * lump[i] * lumpK), noise[i] * 3);
                var openCol = Lerp(bare, m, c);
                var col = Lerp(mask, openCol, op);
                // 실크 (패드 위는 잘림)
                float sk = silk[i] * (1 - op);
                if (sk > 0)
                {
                    var sc = Add(Mul(silkCol, 1 + 0.12f * shade), noise[i] * 3 + spec * 20);
                    col = Lerp(col, sc, sk * 0.96f);
                }
                // 보드 가장자리: 마스크가 얇아져 기판 색이 비침
                float rim = Math.Clamp((1 - boardB[i]) * 2.2f, 0, 1) * (1 - op);
                if (rim > 0) col = Lerp(col, Lerp(Mul(fr4, 0.75f), col, 0.55f), rim * 0.7f);
                // 비아 (마스크로 덮여 오목)
                float vh = via[i];
                if (vh > 0) col = Lerp(col, Mul(mask, 0.55f), vh * 0.8f);
                // 뚫린 구멍: 안쪽 벽 → 아래 바닥
                float ho = hole[i];
                if (ho > 0)
                {
                    float depth = Math.Clamp((holeB[i] - 0.5f) * 2.2f, 0, 1);
                    var wall = phole[i] > 0.5f ? Mul(metal, 0.45f + 0.35f * (1 - depth)) : Mul(fr4, 0.45f);
                    var through = Mul(floor, 0.45f);
                    col = Lerp(col, Lerp(wall, through, MathF.Pow(depth, 0.6f)), ho);
                }
                Put(px, i, Lerp(floor, col, bd));
            }
        });

        var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        var data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        for (int y = 0; y < h; y++) Marshal.Copy(px, y * w * 4, data.Scan0 + y * data.Stride, w * 4);
        bmp.UnlockBits(data);

        if (o.Labels)
            using (var g = Graphics.FromImage(bmp))
            {
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                using var f1 = new Font(UiFont(), (float)(3.2 * scale), FontStyle.Bold, GraphicsUnit.Pixel);
                using var f2 = new Font(UiFont(), (float)(2.4 * scale), GraphicsUnit.Pixel);
                using var tb = new SolidBrush(Color.FromArgb(225, 228, 232));
                using var gb = new SolidBrush(Color.FromArgb(150, 155, 160));
                foreach (var (sd, _, x0, ly) in sides)
                    g.DrawString(sd == 0 ? "TOP" : "BOTTOM (뒤집어 본 모습)", f1, tb, (float)(x0 * scale), (float)(ly * scale));
                string info = $"{b.Name}   {b.Width:0.##} x {b.Height:0.##} mm   마스크 {PhotoOptions.MaskNames[(int)o.Mask]} · {PhotoOptions.FinishNames[(int)o.Finish]}   ·   {AppVersion.Title}";
                g.DrawString(info, f2, gb, (float)(Margin * scale), (float)((bottomY + 1.8) * scale));
            }
        foreach (var sd in sides) sd.m.Dispose();
        return bmp;
    }

    /// <summary>한글이 나오는 글꼴 (맑은 고딕, 없으면 나눔고딕, 그것도 없으면 기본)</summary>
    static string UiFont()
    {
        using var fc = new System.Drawing.Text.InstalledFontCollection();
        foreach (var n in new[] { "Malgun Gothic", "맑은 고딕", "NanumGothic", "나눔고딕" })
            if (fc.Families.Any(f => f.Name == n)) return n;
        return SystemFonts.DefaultFont.FontFamily.Name;
    }

    static void Put(byte[] px, int i, Rgb c)
    {
        px[i * 4] = (byte)Math.Clamp(c.B, 0, 255); px[i * 4 + 1] = (byte)Math.Clamp(c.G, 0, 255); px[i * 4 + 2] = (byte)Math.Clamp(c.R, 0, 255); px[i * 4 + 3] = 255;
    }

    // 지금 그리는 면의 변환 [m11, m12, m21, m22, dx, dy]. 선은 화소 좌표로 직접 바꿔 그린다
    // (변환을 건 채 펜 굵기를 mm 로 주면 GDI+ 구현에 따라 굵기가 다르게 나옴)
    static float[] cur = { 1, 0, 0, 1, 0, 0 };
    static void Line(Graphics g, Color c, double x1, double y1, double x2, double y2, double width)
    {
        var e = cur;
        float sc = MathF.Sqrt(MathF.Abs(e[0] * e[3] - e[1] * e[2]));
        PointF P(double x, double y) => new((float)(e[0] * x + e[2] * y + e[4]), (float)(e[1] * x + e[3] * y + e[5]));
        var st = g.Save();
        g.ResetTransform();
        using var pen = new Pen(c, (float)Math.Max(0.5, width * sc)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.DrawLine(pen, P(x1, y1), P(x2, y2));
        g.Restore(st);
    }

    /// <summary>면마다 같은 그리기를 흰색으로 → 밝기(0..1) 배열</summary>
    static float[] Raster(int w, int h, List<(int side, Matrix m, double x0, double y0)> sides, Action<Graphics, int> draw)
    {
        using var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.Black);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            foreach (var (side, m, _, _) in sides) { g.Transform = m; cur = m.Elements; draw(g, side); }
        }
        var data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        var row = new byte[w * 4];
        var a = new float[w * h];
        for (int y = 0; y < h; y++)
        {
            Marshal.Copy(data.Scan0 + y * data.Stride, row, 0, w * 4);
            for (int x = 0; x < w; x++) a[y * w + x] = row[x * 4 + 2] / 255f;
        }
        bmp.UnlockBits(data);
        return a;
    }

    static float[] Shift(float[] a, int w, int h, int dx, int dy)
    {
        var r = new float[a.Length];
        for (int y = 0; y < h; y++)
        {
            int sy = y - dy; if (sy < 0 || sy >= h) continue;
            for (int x = 0; x < w; x++) { int sx = x - dx; if (sx >= 0 && sx < w) r[y * w + x] = a[sy * w + sx]; }
        }
        return r;
    }

    static float Std(float[] a)
    {
        double s = 0; for (int i = 0; i < a.Length; i += 7) s += a[i] * a[i];
        return (float)Math.Sqrt(s / Math.Max(1, a.Length / 7));
    }

    /// <summary>상자 흐리기 3번 (가우스 근사), 반지름 r 화소</summary>
    public static float[] Blur(float[] src, int w, int h, int r)
    {
        var a = (float[])src.Clone(); var t = new float[a.Length];
        for (int pass = 0; pass < 3; pass++)
        {
            BoxH(a, t, w, h, r); BoxV(t, a, w, h, r);
        }
        return a;
    }
    static void BoxH(float[] s, float[] d, int w, int h, int r)
    {
        float k = 1f / (2 * r + 1);
        Parallel.For(0, h, y =>
        {
            int o = y * w; float acc = 0;
            for (int x = -r; x <= r; x++) acc += s[o + Math.Clamp(x, 0, w - 1)];
            for (int x = 0; x < w; x++)
            {
                d[o + x] = acc * k;
                acc += s[o + Math.Min(w - 1, x + r + 1)] - s[o + Math.Max(0, x - r)];
            }
        });
    }
    static void BoxV(float[] s, float[] d, int w, int h, int r)
    {
        float k = 1f / (2 * r + 1);
        Parallel.For(0, w, x =>
        {
            float acc = 0;
            for (int y = -r; y <= r; y++) acc += s[Math.Clamp(y, 0, h - 1) * w + x];
            for (int y = 0; y < h; y++)
            {
                d[y * w + x] = acc * k;
                acc += s[Math.Min(h - 1, y + r + 1) * w + x] - s[Math.Max(0, y - r) * w + x];
            }
        });
    }
}

/// <summary>사진처럼 보기 창: 마스크 색·표면처리·실크 색·면 고르기, 확대(휠)·끌기, PNG 저장</summary>
public class PhotoViewForm : Form
{
    readonly Board board;
    readonly PhotoOptions o = new();
    readonly ComboBox cMask, cFinish, cSilk, cSides, cLayout;
    readonly PictureBox pic;
    readonly Panel host;
    readonly Label info;
    Bitmap? img;
    float zoom = 0;   // 0 = 창에 맞춤
    Point drag; bool dragging;

    public PhotoViewForm(Board b)
    {
        board = b;
        Text = "사진처럼 보기 — " + b.Name;
        Size = new Size(1300, 860); StartPosition = FormStartPosition.CenterParent; KeyPreview = true;
        var bar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 38, Padding = new Padding(6, 6, 6, 0), WrapContents = false };
        ComboBox Combo(string label, string[] items, int sel, string tip)
        {
            bar.Controls.Add(new Label { Text = label, AutoSize = true, Margin = new Padding(8, 6, 2, 0) });
            var cb = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 120 };
            cb.Items.AddRange(items); cb.SelectedIndex = sel;
            new ToolTip().SetToolTip(cb, tip);
            cb.SelectedIndexChanged += (_, _) => Rerender();
            bar.Controls.Add(cb); return cb;
        }
        cMask = Combo("솔더마스크", PhotoOptions.MaskNames, 0, "기판을 덮는 색 (PCB 주문할 때 고르는 Solder Mask Color)");
        cFinish = Combo("표면처리", PhotoOptions.FinishNames, 0, "드러난 패드 색: ENIG 금색, HASL 은색, OSP 구리색");
        cSilk = Combo("실크", PhotoOptions.SilkNames, 0, "글자·외곽선 색 (자동: 흰색·노랑 마스크면 검정)");
        cSides = Combo("면", PhotoOptions.SideNames, 0, "BOTTOM 은 보드를 뒤집어 아래에서 본 모습");
        cLayout = Combo("배치", PhotoOptions.LayoutNames, 0, "TOP + BOTTOM 을 놓는 방향. 자동: 가로로 긴 보드는 위아래, 나머지는 좌우");
        cLayout.Width = 80;
        var bFit = new Button { Text = "화면 맞춤", AutoSize = true, Margin = new Padding(12, 2, 2, 0) };
        bFit.Click += (_, _) => { zoom = 0; Layout2(); };
        var bSave = new Button { Text = "PNG 저장…", AutoSize = true, Margin = new Padding(4, 2, 2, 0) };
        bSave.Click += (_, _) => SavePng();
        bar.Controls.Add(bFit); bar.Controls.Add(bSave);
        info = new Label { AutoSize = true, Margin = new Padding(12, 6, 0, 0), ForeColor = Color.DimGray, Text = "휠: 확대/축소, 끌기: 이동" };
        bar.Controls.Add(info);

        host = new Panel { Dock = DockStyle.Fill, BackColor = Color.FromArgb(30, 31, 34), AutoScroll = true };
        pic = new PictureBox { SizeMode = PictureBoxSizeMode.Zoom, Location = Point.Empty };
        host.Controls.Add(pic);
        Controls.Add(host); Controls.Add(bar);
        host.Resize += (_, _) => Layout2();
        pic.MouseWheel += OnWheel; host.MouseWheel += OnWheel;
        pic.MouseDown += (_, e) => { if (e.Button == MouseButtons.Left) { dragging = true; drag = e.Location; pic.Cursor = Cursors.SizeAll; } };
        pic.MouseUp += (_, _) => { dragging = false; pic.Cursor = Cursors.Default; };
        pic.MouseMove += (_, e) =>
        {
            if (!dragging) return;
            var p = host.AutoScrollPosition;
            host.AutoScrollPosition = new Point(-p.X - (e.X - drag.X), -p.Y - (e.Y - drag.Y));
        };
        pic.DoubleClick += (_, _) => { zoom = zoom == 0 ? 1 : 0; Layout2(); };
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) Close(); };
        Shown += (_, _) => Rerender();
    }

    void ReadOptions()
    {
        o.Mask = (MaskColor)cMask.SelectedIndex; o.Finish = (SurfaceFinish)cFinish.SelectedIndex;
        o.Silk = cSilk.SelectedIndex; o.Sides = cSides.SelectedIndex; o.Layout = cLayout.SelectedIndex;
    }

    void Rerender()
    {
        ReadOptions();
        Cursor = Cursors.WaitCursor;
        try
        {
            var old = img;
            double sc = PhotoRender.FitScale(board, o, 5.0e6, 30);
            img = PhotoRender.Render(board, o, sc);
            pic.Image = img; old?.Dispose();
            Layout2();
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "그리기 실패", MessageBoxButtons.OK, MessageBoxIcon.Error); }
        finally { Cursor = Cursors.Default; }
    }

    void OnWheel(object? sender, MouseEventArgs e)
    {
        if (img == null) return;
        float cur = zoom == 0 ? FitZoom() : zoom;
        zoom = Math.Clamp(cur * (e.Delta > 0 ? 1.25f : 0.8f), 0.05f, 8f);
        if (zoom <= FitZoom()) zoom = 0;
        Layout2();
    }
    float FitZoom() => img == null ? 1 : Math.Min((float)host.ClientSize.Width / img.Width, (float)host.ClientSize.Height / img.Height);

    void Layout2()
    {
        if (img == null) return;
        float z = zoom == 0 ? FitZoom() : zoom;
        int pw = Math.Max(1, (int)(img.Width * z)), ph = Math.Max(1, (int)(img.Height * z));
        pic.Size = new Size(pw, ph);
        pic.Location = new Point(Math.Max(0, (host.ClientSize.Width - pw) / 2) + host.AutoScrollPosition.X, Math.Max(0, (host.ClientSize.Height - ph) / 2) + host.AutoScrollPosition.Y);
        info.Text = $"{(int)Math.Round(z * 100)}%   휠: 확대/축소, 끌기: 이동, 두 번 클릭: 100% ↔ 맞춤";
    }

    void SavePng()
    {
        ReadOptions();
        using var d = new SaveFileDialog { Filter = "PNG 그림|*.png", FileName = $"{board.Name}_photo.png" };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        Cursor = Cursors.WaitCursor;
        try
        {
            // 저장은 화면보다 고운 배율 (최대 40 px/mm, 약 1000만 화소까지)
            using var big = PhotoRender.Render(board, o, PhotoRender.FitScale(board, o, 1.0e7, 40));
            big.Save(d.FileName, ImageFormat.Png);
            info.Text = $"저장함: {Path.GetFileName(d.FileName)} ({big.Width} x {big.Height})";
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "저장 실패", MessageBoxButtons.OK, MessageBoxIcon.Error); }
        finally { Cursor = Cursors.Default; }
    }

    protected override void Dispose(bool disposing) { if (disposing) img?.Dispose(); base.Dispose(disposing); }
}
