// yPCBArtwork - 인쇄 (1:1 실제 크기 / 배율 / 용지에 맞춤, 크면 여러 장으로 나눠 찍기)
//  그림은 mm 단위로 그린다 (Graphics.PageUnit = Millimeter). 프린터 드라이버 배율이 100% 면 1:1 이 실제 크기.
using System.Drawing.Drawing2D;
using System.Drawing.Printing;
using YPcb.Core;

namespace YPcb.App;

public class PrintOptions
{
    public enum Mode { Actual, Scale, Fit }
    public Mode ScaleMode = Mode.Actual;
    public double Scale = 1.0;                 // Mode.Scale 일 때 배율 (2 = 2:1)
    /// <summary>Top: TOP 배선·동박·스루홀 패드 TOP 면, TopSmd: TOP SMD 패드</summary>
    public bool TopSmd = true;
    /// <summary>Bottom: BOTTOM 배선·동박, BottomPad: BOTTOM 패드 (스루홀 핀)</summary>
    public bool BottomPad = true;
    /// <summary>Silk: TOP 실크, SilkBot: BOTTOM 실크 (BOTTOM 부품·글자, 다른 색)</summary>
    public bool SilkBot = true;
    public bool Top = true, Bottom = true, Silk = true, Holes = true, Outline = true, Pour = true;
    public bool Mono;                          // 흑백 (모두 검정)
    public bool Mirror;                        // 좌우 반전 (BOTTOM 을 위에서 본 모양 등)
    public bool Header = true;                 // 위에 보드 이름·배율·쪽, 아래 10mm 눈금자

    public double EffectiveScale(double boardW, double boardH, double areaW, double areaH) => ScaleMode switch
    {
        Mode.Fit => Math.Min(areaW / boardW, areaH / boardH),
        Mode.Scale => Scale,
        _ => 1.0
    };
    public string ScaleText(double s) => s >= 1 ? $"{s:0.##}:1" : $"1:{1 / s:0.##}";
}

public static class PrintRender
{
    static readonly Color CTop = Color.FromArgb(200, 30, 30), CBot = Color.FromArgb(30, 70, 200), CSilk = Color.FromArgb(120, 100, 0), CSilkB = Color.FromArgb(215, 95, 0), CEdge = Color.FromArgb(0, 120, 0);

    /// <summary>보드를 mm 좌표로 그림 (호출하는 쪽이 변환을 맞춤)</summary>
    public static void Draw(Graphics g, Board b, PrintOptions o)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        Color C(Color c) => o.Mono ? Color.Black : c;
        var pads = b.AllPads();
        foreach (int L in new[] { 1, 0 })
        {
            if (L == 0 && !o.Top && !o.TopSmd || L == 1 && !o.Bottom && !o.BottomPad) continue;
            bool wires = L == 0 ? o.Top : o.Bottom;
            var col = C(L == 0 ? CTop : CBot);
            if (wires && o.Pour)
                using (var pb = new SolidBrush(o.Mono ? Color.Black : Color.FromArgb(110, col)))
                    foreach (var q in b.Pours.Where(q => q.Layer == L))
                    {
                        foreach (var r in q.Rects)
                            g.FillRectangle(pb, (float)((r[0] - 0.5) * q.G), (float)((r[1] - 0.5) * q.G), (float)((r[2] - r[0] + 1) * q.G), (float)((r[3] - r[1] + 1) * q.G));
                        foreach (var s in q.Spokes ?? new())   // 써멀 스포크
                        {
                            double h = s[4] / 2, x1 = Math.Min(s[0], s[2]), x2 = Math.Max(s[0], s[2]), y1 = Math.Min(s[1], s[3]), y2 = Math.Max(s[1], s[3]);
                            if (Math.Abs(s[1] - s[3]) < 1e-9) { y1 -= h; y2 += h; } else { x1 -= h; x2 += h; }
                            g.FillRectangle(pb, (float)x1, (float)y1, (float)(x2 - x1), (float)(y2 - y1));
                        }
                    }
            foreach (var t in b.Tracks.Where(t => wires && t.Layer == L))
            {
                using var pen = new Pen(col, (float)t.W) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                g.DrawLine(pen, (float)t.X1, (float)t.Y1, (float)t.X2, (float)t.Y2);
            }
            using var br = new SolidBrush(col);
            foreach (var p in pads)
            {
                if (!p.OnLayer(L)) continue;
                if (Gerber.IsNpth(p)) continue;
                if (L == 0 && (p.Smd ? !o.TopSmd : !o.Top)) continue;
                if (L == 1 && !o.BottomPad) continue;
                FillPad(g, br, p.X, p.Y, p.W, p.H, p.Shape);
            }
            if (wires) foreach (var v in b.Vias) g.FillEllipse(br, (float)(v.X - v.D / 2), (float)(v.Y - v.D / 2), (float)v.D, (float)v.D);
        }
        if (o.Holes)
            using (var hb = new SolidBrush(Color.White))
            {
                foreach (var p in pads.Where(p => !p.Smd && p.Drill > 0))
                {
                    if (Gerber.SlotOf(p) is { } sl)
                    {
                        using var sp = new Pen(Color.White, (float)p.Drill) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                        g.DrawLine(sp, (float)sl.x1, (float)sl.y1, (float)sl.x2, (float)sl.y2);
                    }
                    else g.FillEllipse(hb, (float)(p.X - p.Drill / 2), (float)(p.Y - p.Drill / 2), (float)p.Drill, (float)p.Drill);
                    if (Gerber.IsNpth(p) || !(o.Top || o.Bottom || o.BottomPad))   // 비도금 구멍, 또는 동박 없이 찍을 때 구멍 테두리
                        using (var np = new Pen(C(Color.Gray), 0.1f)) g.DrawEllipse(np, (float)(p.X - p.Drill / 2), (float)(p.Y - p.Drill / 2), (float)p.Drill, (float)p.Drill);
                }
                if (o.Top || o.Bottom) foreach (var v in b.Vias) g.FillEllipse(hb, (float)(v.X - v.Drill / 2), (float)(v.Y - v.Drill / 2), (float)v.Drill, (float)v.Drill);
            }
        foreach (int side in new[] { 1, 0 })   // BOTTOM 실크 먼저, TOP 실크를 위에
        {
            if (side == 0 ? !o.Silk : !o.SilkBot) continue;
            var sc = C(side == 0 ? CSilk : CSilkB);
            using var sb = new SolidBrush(sc);
            Gerber.Silk(b, (x1, y1, x2, y2, w) =>
            {
                using var pen = new Pen(sc, (float)w) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                g.DrawLine(pen, (float)x1, (float)y1, (float)x2, (float)y2);
            }, (x, y, d) => g.FillEllipse(sb, (float)(x - d / 2), (float)(y - d / 2), (float)d, (float)d), side);
        }
        if (o.Outline)
            using (var ep = new Pen(C(CEdge), 0.15f)) g.DrawPolygon(ep, b.OutlinePts().Select(p => new PointF((float)p.x, (float)p.y)).ToArray());   // 둥근 모서리 반영
        // 슬롯홀: 도금은 동박 링 (TOP/BOTTOM 동박을 찍을 때), 구멍은 흰색
        foreach (var s in b.Slots)
        {
            using var cap = new Pen(C(CTop), (float)(2 * s.OuterR)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            float ex = s.IsRound ? 0.001f : 0;
            if (s.Plated && (o.Top || o.Bottom || o.BottomPad)) { cap.Color = C(o.Top ? CTop : CBot); g.DrawLine(cap, (float)s.X1, (float)s.Y1, (float)s.X2 + ex, (float)s.Y2); }
            if (o.Holes || o.Outline)
            {
                using var hp = new Pen(Color.White, (float)s.W) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                g.DrawLine(hp, (float)s.X1, (float)s.Y1, (float)s.X2 + ex, (float)s.Y2);
                if (!s.Plated && o.Outline)
                    using (var gp = new GraphicsPath())
                    {
                        gp.AddLine((float)s.X1, (float)s.Y1, (float)s.X2 + ex, (float)s.Y2);
                        using var wp = new Pen(Color.Black, (float)s.W) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                        gp.Widen(wp);
                        using var ep = new Pen(C(CEdge), 0.1f); g.DrawPath(ep, gp);
                    }
            }
        }
        // 보드 안쪽 컷아웃: 따낼 자리는 비우고 (흰색) 외곽선과 같은 색 윤곽
        if ((o.Outline || o.Holes) && b.Cutouts.Count > 0)
            using (var wb = new SolidBrush(Color.White))
            using (var ep = new Pen(C(CEdge), 0.15f))
                foreach (var k in b.Cutouts)
                {
                    if (k.Keepout) continue;   // 금지 영역은 구멍이 아님
                    var pts = k.Outline(k.Shape == CutoutShape.Circle ? 120 : 72).Select(p => new PointF((float)p.x, (float)p.y)).ToArray();
                    if (pts.Length < 3) continue;
                    g.FillPolygon(wb, pts);
                    if (o.Outline) g.DrawPolygon(ep, pts);
                }
    }

    internal static void FillPad(Graphics g, Brush br, double x, double y, double w, double h, PadShape s)
    {
        float l = (float)(x - w / 2), t = (float)(y - h / 2);
        if (s == PadShape.Rect) { g.FillRectangle(br, l, t, (float)w, (float)h); return; }
        if (s == PadShape.Circle || Math.Abs(w - h) < 1e-6) { g.FillEllipse(br, l, t, (float)w, (float)h); return; }
        using var path = new GraphicsPath();
        float r = (float)Math.Min(w, h);
        if (w > h) { path.AddArc(l, t, r, r, 90, 180); path.AddArc((float)(x + w / 2) - r, t, r, r, 270, 180); }
        else { path.AddArc(l, t, r, r, 180, 180); path.AddArc(l, (float)(y + h / 2) - r, r, r, 0, 180); }
        path.CloseFigure();
        g.FillPath(br, path);
    }
}

/// <summary>인쇄 설정 창: 배율·층·흑백·반전, 프린터·용지, 미리보기, 인쇄</summary>
public class PrintBoardForm : Form
{
    readonly Board board;
    readonly PrintDocument doc = new();
    readonly PrintOptions o = new();
    readonly RadioButton rActual, rScale, rFit;
    readonly ComboBox scaleBox;
    readonly Label info;
    int page, pagesX, pagesY;
    bool autoOrient = true;

    public PrintBoardForm(Board b)
    {
        board = b;
        Text = "인쇄"; Font = new Font("Malgun Gothic", 9); StartPosition = FormStartPosition.CenterParent; ShowInTaskbar = false;
        FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false; ClientSize = new Size(520, 482);
        doc.DocumentName = $"yPCBArtwork - {b.Name}";
        doc.PrintPage += PrintPage;
        doc.BeginPrint += (_, _) => page = 0;
        doc.QueryPageSettings += (_, e) => { if (autoOrient) try { e.PageSettings.Landscape = BestLandscape(Paper.From(e.PageSettings)); } catch { } };

        var y = 10;
        Controls.Add(new Label { Text = "배율", Location = new Point(12, y), AutoSize = true, Font = new Font(Font, FontStyle.Bold) }); y += 24;
        rActual = new RadioButton { Text = "1:1 실제 크기", Location = new Point(24, y), AutoSize = true, Checked = true }; y += 26;
        rScale = new RadioButton { Text = "배율", Location = new Point(24, y), AutoSize = true };
        scaleBox = new ComboBox { Location = new Point(90, y - 2), Width = 110, DropDownStyle = ComboBoxStyle.DropDown, ImeMode = ImeMode.Alpha };
        scaleBox.Items.AddRange(new object[] { "2:1", "3:1", "4:1", "5:1", "1:2", "150%", "250%" });
        scaleBox.Text = "2:1";
        scaleBox.TextChanged += (_, _) => { rScale.Checked = true; UpdateInfo(); };
        Controls.Add(new Label { Text = "예: 2:1, 1:2, 250%, 3", Location = new Point(210, y + 2), AutoSize = true, ForeColor = Color.DimGray }); y += 28;
        rFit = new RadioButton { Text = "용지에 맞춤 (한 장)", Location = new Point(24, y), AutoSize = true }; y += 34;
        Controls.AddRange(new Control[] { rActual, rScale, scaleBox, rFit });
        foreach (var r in new[] { rActual, rScale, rFit }) r.CheckedChanged += (_, _) => UpdateInfo();

        Controls.Add(new Label { Text = "인쇄할 것", Location = new Point(12, y), AutoSize = true, Font = new Font(Font, FontStyle.Bold) });
        var preset = new ComboBox { Location = new Point(110, y - 3), Width = 300, DropDownStyle = ComboBoxStyle.DropDownList };
        preset.Items.AddRange(new object[] { "전체 (컬러)", "TOP 동박만 (흑백, 필름·토너 전사용)", "BOTTOM 동박만 (흑백, 위에서 본 모양)", "부품 배치도 (실크 + 외곽 + 구멍)", "TOP SMD 패드만 (흑백, 메탈마스크 확인용)" });
        Controls.Add(preset); y += 26;
        CheckBox Ck(string t, bool v, int x, int yy, Action<bool> set) { var c = new CheckBox { Text = t, Checked = v, Location = new Point(x, yy), AutoSize = true }; c.CheckedChanged += (_, _) => { set(c.Checked); UpdateInfo(); }; Controls.Add(c); return c; }
        var cTop = Ck("TOP 배선", o.Top, 24, y, v => o.Top = v); var cSmd = Ck("TOP SMD 패드", o.TopSmd, 150, y, v => o.TopSmd = v); var cPour = Ck("동박 채우기", o.Pour, 380, y, v => o.Pour = v); y += 26;
        var cBot = Ck("BOTTOM 배선", o.Bottom, 24, y, v => o.Bottom = v); var cBotPad = Ck("BOTTOM 패드 (스루홀 핀)", o.BottomPad, 150, y, v => o.BottomPad = v); y += 26;
        var cSilk = Ck("TOP 실크", o.Silk, 24, y, v => o.Silk = v); var cSilkB = Ck("BOTTOM 실크 (주황)", o.SilkBot, 150, y, v => o.SilkBot = v); var cHole = Ck("드릴 구멍", o.Holes, 300, y, v => o.Holes = v); var cEdge = Ck("보드 외곽", o.Outline, 400, y, v => o.Outline = v); y += 34;
        Controls.Add(new Label { Text = "모양", Location = new Point(12, y), AutoSize = true, Font = new Font(Font, FontStyle.Bold) }); y += 24;
        var cMono = Ck("흑백 (모두 검정)", o.Mono, 24, y, v => o.Mono = v); var cMir = Ck("좌우 반전 (미러)", o.Mirror, 170, y, v => o.Mirror = v); Ck("머리말·10mm 눈금자", o.Header, 320, y, v => o.Header = v); y += 26;
        Ck("용지 방향 자동 (장 수가 적은 쪽, 같으면 크게)", true, 24, y, v => autoOrient = v); y += 34;
        preset.SelectedIndexChanged += (_, _) =>
        {
            //                       top    smd    bot    botpad pour   silk   hole  edge  mono   mirror
            var s = preset.SelectedIndex switch
            {
                1 => new[] { true, true, false, false, true, false, true, true, true, false },
                2 => new[] { false, false, true, true, true, false, true, true, true, false },
                3 => new[] { false, false, false, false, false, true, true, true, true, false },
                4 => new[] { false, true, false, false, false, false, false, true, true, false },
                _ => new[] { true, true, true, true, true, true, true, true, false, false },
            };
            var cs = new[] { cTop, cSmd, cBot, cBotPad, cPour, cSilk, cHole, cEdge, cMono, cMir };
            for (int i = 0; i < cs.Length; i++) cs[i].Checked = s[i];
            cSilkB.Checked = s[5];
        };
        preset.SelectedIndex = 0;

        info = new Label { Location = new Point(12, y), Size = new Size(496, 54), ForeColor = Color.FromArgb(40, 60, 120) }; Controls.Add(info); y += 58;

        var bPrinter = new Button { Text = "프린터…", Location = new Point(12, y), AutoSize = true };
        var bPage = new Button { Text = "용지·방향…", Location = new Point(100, y), AutoSize = true };
        var bPrev = new Button { Text = "미리보기", Location = new Point(250, y), AutoSize = true };
        var bPrint = new Button { Text = "인쇄", Location = new Point(340, y), AutoSize = true, Font = new Font(Font, FontStyle.Bold) };
        var bClose = new Button { Text = "닫기", Location = new Point(425, y), AutoSize = true, DialogResult = DialogResult.Cancel };
        Controls.AddRange(new Control[] { bPrinter, bPage, bPrev, bPrint, bClose });
        CancelButton = bClose;
        bPrinter.Click += (_, _) => { using var d = new PrintDialog { Document = doc, UseEXDialog = true, AllowSomePages = false }; d.ShowDialog(this); ReadPrinter(); UpdateInfo(); };
        bPage.Click += (_, _) => { using var d = new PageSetupDialog { Document = doc, EnableMetric = true }; d.ShowDialog(this); ReadPrinter(); UpdateInfo(); };
        bPrev.Click += (_, _) =>
        {
            if (!Apply()) return;
            using var d = new PrintPreviewDialog { Document = doc, Width = 1000, Height = 760, UseAntiAlias = true, ShowIcon = false };
            try { d.ShowDialog(this); } catch (Exception ex) { MessageBox.Show(this, "미리보기 실패: " + ex.Message, "인쇄"); }
        };
        bPrint.Click += (_, _) =>
        {
            if (!Apply()) return;
            try { doc.Print(); DialogResult = DialogResult.OK; }
            catch (Exception ex) { MessageBox.Show(this, "인쇄 실패: " + ex.Message, "인쇄", MessageBoxButtons.OK, MessageBoxIcon.Error); }
        };
        Shown += (_, _) => { ReadPrinter(); UpdateInfo(); };
    }

    /// <summary>'2:1', '1:2', '250%', '3' → 배율</summary>
    static double? ParseScale(string s)
    {
        s = TextNorm.Ascii(s).Trim().Replace(" ", "");
        if (s.EndsWith("%") && TextNorm.TryNum(s[..^1], out var pc) && pc > 0) return pc / 100;
        var k = s.Split(':');
        if (k.Length == 2 && TextNorm.TryNum(k[0], out var a) && TextNorm.TryNum(k[1], out var b) && a > 0 && b > 0) return a / b;
        if (TextNorm.TryNum(s, out var v) && v > 0) return v;
        return null;
    }

    bool Apply() => Apply(false);
    /// <summary>quiet: 입력 중 (배율 칸에 '2:' 처럼 덜 적었을 때) 경고 창 없이 넘어감</summary>
    bool Apply(bool quiet)
    {
        o.ScaleMode = rFit.Checked ? PrintOptions.Mode.Fit : rScale.Checked ? PrintOptions.Mode.Scale : PrintOptions.Mode.Actual;
        if (o.ScaleMode == PrintOptions.Mode.Scale)
        {
            var s = ParseScale(scaleBox.Text);
            if (s == null || s < 0.05 || s > 50) { if (!quiet) MessageBox.Show(this, "배율을 2:1, 1:2, 250% 처럼 적어 주세요 (0.05 ~ 50).", "인쇄"); return false; }
            o.Scale = s.Value;
        }
        return true;
    }

    /// <summary>인쇄 가능 영역 (mm): 여백 안쪽, 머리말·눈금자 자리 빼고</summary>
    (double x, double y, double w, double h) Area(Rectangle marginBounds)
    {
        double x = marginBounds.Left * 0.254, y = marginBounds.Top * 0.254, w = marginBounds.Width * 0.254, h = marginBounds.Height * 0.254;
        if (o.Header) { y += 7; h -= 7 + 9; }
        return (x, y, Math.Max(10, w), Math.Max(10, h));
    }

    /// <summary>
    /// 용지 정보 (1/100 인치). 프린터 드라이버에 묻는 일은 느리므로 (체크박스마다 묻으면 창이 굼뜸)
    /// 창을 열 때와 프린터·용지 창을 닫았을 때만 읽어 둠
    /// </summary>
    record Paper(int W, int H, Margins M, string Name, string Printer, bool Landscape, bool Ok, string? Error)
    {
        public static Paper From(PageSettings ps) => new(ps.PaperSize.Width, ps.PaperSize.Height, (Margins)ps.Margins.Clone(), ps.PaperSize.PaperName, "", ps.Landscape, true, null);
    }
    Paper? paper;
    void ReadPrinter()
    {
        try
        {
            var ps = doc.DefaultPageSettings;
            paper = Paper.From(ps) with { Printer = doc.PrinterSettings.PrinterName };
        }
        catch (InvalidPrinterException) { paper = new Paper(0, 0, new Margins(), "", "", false, false, "설치된 프린터가 없습니다. Windows 설정에서 프린터(또는 Microsoft Print to PDF)를 추가하세요."); }
        catch (Exception ex) { paper = new Paper(0, 0, new Margins(), "", "", false, false, "프린터 정보를 읽지 못했습니다: " + ex.Message); }
    }

    /// <summary>용지·방향에 대한 배율과 가로×세로 장 수</summary>
    (double s, int nx, int ny) PaperLayout(Paper ps, bool landscape)
    {
        int pw = ps.W, ph = ps.H;
        if (landscape) (pw, ph) = (ph, pw);
        var m = ps.M;
        var a = Area(new Rectangle(m.Left, m.Top, pw - m.Left - m.Right, ph - m.Top - m.Bottom));
        double s = o.EffectiveScale(board.Width, board.Height, a.w, a.h);
        if (o.ScaleMode == PrintOptions.Mode.Fit) return (s, 1, 1);
        return (s, Math.Max(1, (int)Math.Ceiling(board.Width * s / a.w - 1e-6)), Math.Max(1, (int)Math.Ceiling(board.Height * s / a.h - 1e-6)));
    }

    bool BestLandscape(Paper ps)
    {
        var p = PaperLayout(ps, false); var l = PaperLayout(ps, true);
        int np = p.nx * p.ny, nl = l.nx * l.ny;
        return nl != np ? nl < np : l.s > p.s + 1e-9;
    }

    void UpdateInfo()
    {
        Apply(true);
        if (paper == null) return;   // 창이 뜨기 전 (체크박스 초기값 설정 중)
        if (!paper.Ok) { info.Text = paper.Error; return; }
        try
        {
            bool land = autoOrient ? BestLandscape(paper) : paper.Landscape;
            var (s, nx, ny) = PaperLayout(paper, land);
            string pn = paper.Name + (land ? " 가로" : " 세로");
            string txt = $"보드 {board.Width:0.##} × {board.Height:0.##} mm → 인쇄 {board.Width * s:0.#} × {board.Height * s:0.#} mm (배율 {o.ScaleText(s)})\r\n"
                      + $"프린터: {paper.Printer}, 용지 {pn}, {nx * ny}장" + (nx * ny > 1 ? $" ({nx}×{ny} 로 나눠 찍음)" : "")
                      + "\r\n※ 1:1 로 찍으려면 프린터 설정의 배율을 100% (실제 크기) 로 두세요. 아래 10mm 눈금자로 확인할 수 있습니다.";
            if (info.Text != txt) info.Text = txt;
        }
        catch (Exception ex) { info.Text = "프린터 정보를 읽지 못했습니다: " + ex.Message; }
    }

    void PrintPage(object? sender, PrintPageEventArgs e)
    {
        var g = e.Graphics!;
        var a = Area(e.MarginBounds);
        double s = o.EffectiveScale(board.Width, board.Height, a.w, a.h);
        double cw = board.Width * s, ch = board.Height * s;
        pagesX = o.ScaleMode == PrintOptions.Mode.Fit ? 1 : Math.Max(1, (int)Math.Ceiling(cw / a.w - 1e-6));
        pagesY = o.ScaleMode == PrintOptions.Mode.Fit ? 1 : Math.Max(1, (int)Math.Ceiling(ch / a.h - 1e-6));
        int total = pagesX * pagesY;
        int ix = page % pagesX, iy = page / pagesX;

        g.PageUnit = GraphicsUnit.Millimeter;
        // 프린터 원점은 인쇄 가능 영역의 왼쪽 위 (하드 여백만큼 안쪽) → 종이 기준으로 맞춤
        float hx = 0, hy = 0;
        try { hx = e.PageSettings.HardMarginX * 0.254f; hy = e.PageSettings.HardMarginY * 0.254f; } catch { }
        bool preview = (sender as PrintDocument)?.PrintController?.IsPreview ?? false;
        if (preview) { hx = 0; hy = 0; }

        // 한 장에 들어가면 가운데
        double offX = total == 1 ? (a.w - cw) / 2 : -ix * a.w, offY = total == 1 ? (a.h - ch) / 2 : -iy * a.h;
        var state = g.Save();
        g.SetClip(new RectangleF((float)(a.x - hx), (float)(a.y - hy), (float)a.w, (float)a.h));
        g.TranslateTransform((float)(a.x - hx + offX), (float)(a.y - hy + offY));
        g.ScaleTransform((float)s, (float)s);
        if (o.Mirror) { g.TranslateTransform((float)board.Width, 0); g.ScaleTransform(-1, 1); }
        PrintRender.Draw(g, board, o);
        g.Restore(state);

        if (o.Header)
        {
            using var f = new Font("Malgun Gothic", 3.2f, GraphicsUnit.Millimeter);
            string layers = string.Join("+", new[] { o.Top ? "TOP 배선" : null, o.TopSmd ? "TOP SMD" : null, o.Bottom ? "BOTTOM 배선" : null, o.BottomPad ? "BOTTOM 패드" : null, o.Silk ? "TOP 실크" : null, o.SilkBot ? "BOTTOM 실크" : null }.Where(t => t != null));
            string head = $"{board.Name}   {board.Width:0.##}×{board.Height:0.##} mm   배율 {o.ScaleText(s)}   {layers}{(o.Mirror ? "  (좌우 반전)" : "")}   {page + 1}/{total} 쪽" + (total > 1 ? $" (가로 {ix + 1}, 세로 {iy + 1})" : "") + $"   {DateTime.Now:yyyy-MM-dd HH:mm}   yPCBArtwork v{AppVersion.Version}";
            using (var sf = new StringFormat(StringFormatFlags.NoWrap) { Trimming = StringTrimming.EllipsisCharacter })
                g.DrawString(head, f, Brushes.Black, new RectangleF((float)(a.x - hx), (float)(a.y - hy - 6), (float)a.w, 5), sf);
            // 10mm 눈금자 (실제 길이 = 10mm × 1, 배율과 상관없이 종이 위 10mm)
            float rx = (float)(a.x - hx), ry = (float)(a.y - hy + a.h + 4);
            using var pen = new Pen(Color.Black, 0.25f);
            g.DrawLine(pen, rx, ry, rx + 10, ry);
            for (int i = 0; i <= 10; i++) g.DrawLine(pen, rx + i, ry, rx + i, ry - (i % 5 == 0 ? 2f : 1f));
            g.DrawString("10 mm (종이 위 실제 길이, 1:1 확인용)", f, Brushes.Black, rx + 12, ry - 3);
        }
        page++;
        e.HasMorePages = page < total;
        if (!e.HasMorePages) page = 0;
    }
}
