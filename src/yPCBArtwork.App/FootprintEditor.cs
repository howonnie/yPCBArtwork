// yPCBArtwork - 풋프린트 편집기
//  mm 격자 위에 패드와 실크(선 / 사각형 / 원)를 그리고 사용자 라이브러리에 저장한다.
//  저장한 풋프린트는 이름으로 찾아 쓰므로 EDIF 의 PCB Footprint 속성이나 부품 탭의 풋프린트 변경에서 바로 쓸 수 있다.
using System.Drawing.Drawing2D;
using System.Globalization;
using YPcb.Core;

namespace YPcb.App;

public enum FpTool { Select, PadSmd, PadTh, Line, Rect, RoundRect, Circle, Arc }

/// <summary>풋프린트 캔버스 (mm 좌표, 원점 = 부품 중심, y 아래 방향)</summary>
public class FootprintCanvas : Control
{
    public Footprint? Fp;
    public FpTool Tool = FpTool.Select;
    public double Snap = 0.05;
    public int SelPad = -1, SelSilk = -1, SelArc = -1;
    public double CornerR = 0.5;   // 라운드 사각형 모서리 반경

    public event Action? BeforeEdit;
    public event Action? Changed;
    public event Action? SelectionChanged;
    public event Action<double, double>? CursorMoved;

    double scale = 40, ox, oy;
    Point mouse;
    bool panning; Point panStart; double panOx, panOy;
    // 끌어 옮기기
    bool dragging, dragMoved; double dragLastX, dragLastY;
    // 그리기 중인 첫 점 (선/사각형/원)
    (double x, double y)? pending;
    (double x, double y)? pending2;   // 원호: 중심(pending) 다음의 시작점

    static readonly Color CBg = Color.FromArgb(14, 17, 21), CGrid = Color.FromArgb(28, 33, 40), CGridMajor = Color.FromArgb(44, 52, 63),
        CAxis = Color.FromArgb(80, 92, 110), CSmd = Color.FromArgb(229, 72, 77), CTh = Color.FromArgb(184, 184, 184),
        CSilk = Color.FromArgb(240, 236, 200), CSel = Color.FromArgb(79, 224, 255), CCourt = Color.FromArgb(110, 120, 135);

    public FootprintCanvas()
    {
        DoubleBuffered = true; ResizeRedraw = true;
        SetStyle(ControlStyles.Selectable | ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint, true);
        BackColor = CBg; Cursor = Cursors.Cross;
    }

    float SX(double x) => (float)(x * scale + ox);
    float SY(double y) => (float)(y * scale + oy);
    double WX(double px) => (px - ox) / scale;
    double WY(double py) => (py - oy) / scale;
    double Sn(double v) => Snap > 0 ? Math.Round(Math.Round(v / Snap) * Snap, 4) : Math.Round(v, 4);
    (double x, double y) SnapPt(Point p) => (Sn(WX(p.X)), Sn(WY(p.Y)));

    public void Fit()
    {
        if (Width < 10 || Height < 10) return;
        double x1 = -2, y1 = -2, x2 = 2, y2 = 2;
        if (Fp != null)
        {
            FootprintLibrary.UpdateCourtyard(Fp);
            var c = Fp.Courtyard;
            x1 = Math.Min(x1, c.X1); y1 = Math.Min(y1, c.Y1); x2 = Math.Max(x2, c.X2); y2 = Math.Max(y2, c.Y2);
        }
        double w = x2 - x1, h = y2 - y1;
        scale = Math.Clamp(Math.Min((Width - 80) / w, (Height - 80) / h), 5, 400);
        ox = Width / 2.0 - (x1 + x2) / 2 * scale; oy = Height / 2.0 - (y1 + y2) / 2 * scale;
        Invalidate();
    }

    public void CancelDraw() { pending = null; pending2 = null; Invalidate(); }
    public void ClearSel() { SelPad = SelSilk = SelArc = -1; PadSet.Clear(); SilkSet.Clear(); ArcSet.Clear(); }

    // 여러 개 선택 (Ctrl+A, 빈 곳 드래그 상자, Shift+클릭). SelPad/SelSilk/SelArc 는 표와 맞추는 '대표' 선택
    public readonly HashSet<int> PadSet = new(), SilkSet = new(), ArcSet = new();
    bool IsPad(int i) => i == SelPad || PadSet.Contains(i);
    bool IsSilk(int i) => i == SelSilk || SilkSet.Contains(i);
    bool IsArc(int i) => i == SelArc || ArcSet.Contains(i);
    List<int> Sel(HashSet<int> set, int primary, int count) => set.Append(primary).Where(i => i >= 0 && i < count).Distinct().ToList();
    List<int> SelPads() => Sel(PadSet, SelPad, Fp?.Pads.Count ?? 0);
    List<int> SelSilks() => Sel(SilkSet, SelSilk, Fp?.Silk.Count ?? 0);
    List<int> SelArcs() => Sel(ArcSet, SelArc, Fp?.Arcs.Count ?? 0);
    public int SelCount => SelPads().Count + SelSilks().Count + SelArcs().Count;
    public bool HasSelection => SelCount > 0;

    /// <summary>패드·실크·원호 모두 선택 (Ctrl+A)</summary>
    public void SelectAll()
    {
        if (Fp == null) return;
        ClearSel();
        for (int i = 0; i < Fp.Pads.Count; i++) PadSet.Add(i);
        for (int i = 0; i < Fp.Silk.Count; i++) SilkSet.Add(i);
        for (int i = 0; i < Fp.Arcs.Count; i++) ArcSet.Add(i);
        SelectionChanged?.Invoke(); Invalidate();
    }

    // 원호/원의 감싸는 범위 (간단히 원 전체)
    static (double x1, double y1, double x2, double y2) ArcBox(double[] a) => (a[0] - a[2], a[1] - a[2], a[0] + a[2], a[1] + a[2]);

    /// <summary>상자 안에 완전히 들어가는 것을 선택에 더함</summary>
    void SelectInBox(double x1, double y1, double x2, double y2)
    {
        if (Fp == null) return;
        bool In(double ax1, double ay1, double ax2, double ay2) => ax1 >= x1 && ax2 <= x2 && ay1 >= y1 && ay2 <= y2;
        for (int i = 0; i < Fp.Pads.Count; i++) { var p = Fp.Pads[i]; if (In(p.X - p.W / 2, p.Y - p.H / 2, p.X + p.W / 2, p.Y + p.H / 2)) PadSet.Add(i); }
        for (int i = 0; i < Fp.Silk.Count; i++) { var s = Fp.Silk[i]; if (In(Math.Min(s[0], s[2]), Math.Min(s[1], s[3]), Math.Max(s[0], s[2]), Math.Max(s[1], s[3]))) SilkSet.Add(i); }
        for (int i = 0; i < Fp.Arcs.Count; i++) { var b = ArcBox(Fp.Arcs[i]); if (In(b.x1, b.y1, b.x2, b.y2)) ArcSet.Add(i); }
    }
    Point? boxStart;

    static double Deg(double dx, double dy) { double a = Math.Atan2(dy, dx) * 180 / Math.PI; return a < 0 ? a + 360 : a; }
    /// <summary>시작각에서 끝각까지 화면 시계 방향(+) 각도 (0~360)</summary>
    static double Sweep(double a0, double a1) { double s = a1 - a0; while (s <= 0) s += 360; return s; }

    void DrawArc(Graphics g, Pen pen, double cx, double cy, double r, double a0, double sweep)
    {
        float rr = (float)(r * scale);
        if (rr < 0.5f) return;
        if (Math.Abs(sweep) >= 360 - 1e-6) g.DrawEllipse(pen, SX(cx) - rr, SY(cy) - rr, 2 * rr, 2 * rr);
        else g.DrawArc(pen, SX(cx) - rr, SY(cy) - rr, 2 * rr, 2 * rr, (float)a0, (float)sweep);   // GDI 각도도 y 아래 기준 시계 방향
    }

    // ---------- 그리기 ----------
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(CBg);
        // 격자: 화면에서 8px 이상 간격이 되는 가장 작은 단계, 1mm 마다 진하게
        double step = 0.1;
        foreach (var s in new[] { 0.1, 0.25, 0.5, 1.0, 2.0, 5.0 }) { step = s; if (s * scale >= 8) break; }
        double wx1 = WX(0), wx2 = WX(Width), wy1 = WY(0), wy2 = WY(Height);
        using (var pm = new Pen(CGrid)) using (var pM = new Pen(CGridMajor))
        {
            for (double x = Math.Floor(wx1 / step) * step; x <= wx2; x += step)
            {
                bool major = Math.Abs(x - Math.Round(x)) < 1e-6;
                g.DrawLine(major ? pM : pm, SX(x), 0, SX(x), Height);
            }
            for (double y = Math.Floor(wy1 / step) * step; y <= wy2; y += step)
            {
                bool major = Math.Abs(y - Math.Round(y)) < 1e-6;
                g.DrawLine(major ? pM : pm, 0, SY(y), Width, SY(y));
            }
        }
        using (var pa = new Pen(CAxis)) { g.DrawLine(pa, SX(0), 0, SX(0), Height); g.DrawLine(pa, 0, SY(0), Width, SY(0)); }
        using (var f = new Font("Consolas", 8))
        using (var tb = new SolidBrush(CAxis))
            g.DrawString($"격자 {step:0.##}mm (진한 선 1mm)  ·  스냅 {Snap:0.###}mm", f, tb, 6, Height - 18);
        if (Fp == null) return;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        // courtyard
        FootprintLibrary.UpdateCourtyard(Fp);
        var cy = Fp.Courtyard;
        using (var cp = new Pen(CCourt) { DashStyle = DashStyle.Dash })
            g.DrawRectangle(cp, SX(cy.X1), SY(cy.Y1), (float)((cy.X2 - cy.X1) * scale), (float)((cy.Y2 - cy.Y1) * scale));

        // 패드
        using var pinFont = new Font("Consolas", (float)Math.Clamp(scale * 0.3, 7, 14), FontStyle.Bold);
        var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        for (int i = 0; i < Fp.Pads.Count; i++)
        {
            var p = Fp.Pads[i];
            float w = (float)(p.W * scale), h = (float)(p.H * scale), x = SX(p.X), y = SY(p.Y);
            using var br = new SolidBrush(IsPad(i) ? CSel : (p.Smd ? CSmd : CTh));
            if (p.Shape == PadShape.Circle) g.FillEllipse(br, x - w / 2, y - h / 2, w, h);
            else if (p.Shape == PadShape.Oval)
            {
                float r = Math.Max(1, Math.Min(w, h));
                using var path = new GraphicsPath();
                path.AddArc(x - w / 2, y - h / 2, r, r, 180, 90); path.AddArc(x + w / 2 - r, y - h / 2, r, r, 270, 90);
                path.AddArc(x + w / 2 - r, y + h / 2 - r, r, r, 0, 90); path.AddArc(x - w / 2, y + h / 2 - r, r, r, 90, 90);
                path.CloseFigure(); g.FillPath(br, path);
            }
            else g.FillRectangle(br, x - w / 2, y - h / 2, w, h);
            if (!p.Smd && p.Drill > 0)
            {
                float d = (float)(p.Drill * scale);
                bool npth = Math.Max(p.W, p.H) <= p.Drill + 1e-6;
                using var hb = new SolidBrush(CBg);
                if (Gerber.SlotOf(new PadWorld { W = p.W, H = p.H, Drill = p.Drill, Shape = p.Shape }) is { } sl)
                {
                    // 슬롯 구멍 (타원 TH 패드)
                    using var sp = new Pen(CBg, d) { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round };
                    g.DrawLine(sp, x + (float)(sl.x1 * scale), y + (float)(sl.y1 * scale), x + (float)(sl.x2 * scale), y + (float)(sl.y2 * scale));
                }
                else g.FillEllipse(hb, x - d / 2, y - d / 2, d, d);
                if (npth) { using var np = new Pen(Color.FromArgb(200, 200, 200), 1) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dot }; g.DrawEllipse(np, x - d / 2, y - d / 2, d, d); }   // 비도금 구멍 테두리
            }
            using var nb = new SolidBrush(Color.FromArgb(25, 25, 25));
            g.DrawString(p.Name, pinFont, nb, x, y, sf);
        }

        // 실크 (실제 인쇄 폭 0.15mm)
        float sw = Math.Max(1f, (float)(0.15 * scale));
        for (int i = 0; i < Fp.Silk.Count; i++)
        {
            var s = Fp.Silk[i];
            using var pen = new Pen(IsSilk(i) ? CSel : CSilk, IsSilk(i) ? sw + 2 : sw) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawLine(pen, SX(s[0]), SY(s[1]), SX(s[2]), SY(s[3]));
        }
        for (int i = 0; i < Fp.Arcs.Count; i++)
        {
            var a0 = Fp.Arcs[i];
            using var pen = new Pen(IsArc(i) ? CSel : CSilk, IsArc(i) ? sw + 2 : sw) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            DrawArc(g, pen, a0[0], a0[1], a0[2], a0[3], a0[4]);
        }

        // 드래그 상자 선택
        if (boxStart is Point bs)
        {
            using var bp = new Pen(CSel, 1) { DashStyle = DashStyle.Dash };
            g.DrawRectangle(bp, Math.Min(bs.X, mouse.X), Math.Min(bs.Y, mouse.Y), Math.Abs(mouse.X - bs.X), Math.Abs(mouse.Y - bs.Y));
        }
        if (SelCount > 1) TextRenderer.DrawText(g, $"{SelCount}개 선택  (화살표: 스냅 간격, Ctrl+화살표: 0.01mm)", Font, new Point(8, 8), CSel);

        // 그리는 중 미리보기
        if (pending is { } a && Tool is FpTool.Line or FpTool.Rect or FpTool.RoundRect or FpTool.Circle or FpTool.Arc)
        {
            var b = SnapPt(mouse);
            using var pp = new Pen(Color.FromArgb(180, CSel), sw) { DashStyle = DashStyle.Dash };
            double r = Math.Sqrt((b.x - a.x) * (b.x - a.x) + (b.y - a.y) * (b.y - a.y));
            if (Tool == FpTool.Line) g.DrawLine(pp, SX(a.x), SY(a.y), SX(b.x), SY(b.y));
            else if (Tool == FpTool.Rect)
                g.DrawRectangle(pp, SX(Math.Min(a.x, b.x)), SY(Math.Min(a.y, b.y)), (float)(Math.Abs(b.x - a.x) * scale), (float)(Math.Abs(b.y - a.y) * scale));
            else if (Tool == FpTool.RoundRect)
            {
                var (ls, arcs) = FootprintLibrary.SilkRoundRect(a.x, a.y, b.x, b.y, CornerR);
                foreach (var s in ls) g.DrawLine(pp, SX(s[0]), SY(s[1]), SX(s[2]), SY(s[3]));
                foreach (var c in arcs) DrawArc(g, pp, c[0], c[1], c[2], c[3], c[4]);
            }
            else if (Tool == FpTool.Circle || pending2 == null)
            {
                DrawArc(g, pp, a.x, a.y, r, 0, 360);
                if (Tool == FpTool.Arc) g.DrawLine(pp, SX(a.x), SY(a.y), SX(b.x), SY(b.y));
            }
            else
            {
                var s0 = pending2.Value;
                double ra = Math.Sqrt((s0.x - a.x) * (s0.x - a.x) + (s0.y - a.y) * (s0.y - a.y)), st = Deg(s0.x - a.x, s0.y - a.y);
                DrawArc(g, pp, a.x, a.y, ra, st, Sweep(st, Deg(b.x - a.x, b.y - a.y)));
            }
        }
    }

    // ---------- 히트 테스트 ----------
    int HitPad(double x, double y)
    {
        if (Fp == null) return -1;
        for (int i = Fp.Pads.Count - 1; i >= 0; i--)
        {
            var p = Fp.Pads[i];
            if (Math.Abs(x - p.X) <= p.W / 2 && Math.Abs(y - p.Y) <= p.H / 2) return i;
        }
        return -1;
    }
    int HitArc(double x, double y)
    {
        if (Fp == null) return -1;
        double tol = 5 / scale, best = double.MaxValue; int bi = -1;
        for (int i = 0; i < Fp.Arcs.Count; i++)
        {
            var a = Fp.Arcs[i];
            foreach (var s in Footprint.ArcSegments(a[0], a[1], a[2], a[3], a[4]))
            {
                double d = Geom.PtSegDist(x, y, s[0], s[1], s[2], s[3]);
                if (d < tol && d < best) { best = d; bi = i; }
            }
        }
        return bi;
    }
    int HitSilk(double x, double y)
    {
        if (Fp == null) return -1;
        double tol = 5 / scale, best = double.MaxValue; int bi = -1;
        for (int i = 0; i < Fp.Silk.Count; i++)
        {
            var s = Fp.Silk[i];
            double d = Geom.PtSegDist(x, y, s[0], s[1], s[2], s[3]);
            if (d < tol && d < best) { best = d; bi = i; }
        }
        return bi;
    }

    // ---------- 마우스 ----------
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e); Focus();
        mouse = e.Location;
        if (e.Button is MouseButtons.Middle or MouseButtons.Right) { panning = true; panStart = e.Location; panOx = ox; panOy = oy; return; }
        if (e.Button != MouseButtons.Left || Fp == null) return;
        double x = WX(e.X), y = WY(e.Y);
        var sp = SnapPt(e.Location);
        switch (Tool)
        {
            case FpTool.Select:
            {
                int hp = HitPad(x, y), hs = hp < 0 ? HitSilk(x, y) : -1, ha = hp < 0 && hs < 0 ? HitArc(x, y) : -1;
                bool shift = ModifierKeys.HasFlag(Keys.Shift);
                bool hitSel = (hp >= 0 && IsPad(hp)) || (hs >= 0 && IsSilk(hs)) || (ha >= 0 && IsArc(ha));
                if (hp < 0 && hs < 0 && ha < 0)
                {
                    // 빈 곳: 끌어서 상자 선택 (Shift 면 더하기)
                    if (!shift) ClearSel();
                    boxStart = e.Location;
                }
                else if (shift)
                {
                    // Shift+클릭: 지금 선택에 더하기/빼기
                    foreach (var (set, prim, idx) in new[] { (PadSet, SelPad, hp), (SilkSet, SelSilk, hs), (ArcSet, SelArc, ha) })
                    {
                        if (prim >= 0) set.Add(prim);
                        if (idx >= 0 && !set.Remove(idx)) set.Add(idx);
                    }
                    SelPad = SelSilk = SelArc = -1;
                }
                else if (!hitSel || SelCount <= 1)
                {
                    ClearSel(); SelPad = hp; SelSilk = hs; SelArc = ha;
                }
                // 선택된 것 위를 누르면 선택 전체를 끌어 옮김
                if (!shift && (hp >= 0 || hs >= 0 || ha >= 0)) { dragging = true; dragMoved = false; dragLastX = sp.x; dragLastY = sp.y; }
                SelectionChanged?.Invoke(); Invalidate();
                break;
            }
            case FpTool.PadSmd:
            case FpTool.PadTh:
                BeforeEdit?.Invoke();
                Fp.Pads.Add(NewPad(sp.x, sp.y, Tool == FpTool.PadSmd));
                ClearSel(); SelPad = Fp.Pads.Count - 1;
                Changed?.Invoke(); SelectionChanged?.Invoke(); Invalidate();
                break;
            default:
                if (pending == null) { pending = sp; Invalidate(); break; }
                var a = pending.Value;
                if (Math.Abs(a.x - sp.x) < 1e-9 && Math.Abs(a.y - sp.y) < 1e-9) break;
                double rad = Math.Round(Math.Sqrt((sp.x - a.x) * (sp.x - a.x) + (sp.y - a.y) * (sp.y - a.y)), 4);
                // 원호: 중심 → 시작점 → 끝점 (시계 방향으로 그려짐)
                if (Tool == FpTool.Arc && pending2 == null) { pending2 = sp; Invalidate(); break; }
                BeforeEdit?.Invoke();
                if (Tool == FpTool.Line) { Fp.Silk.Add(new[] { a.x, a.y, sp.x, sp.y }); pending = e.Clicks >= 2 ? null : sp; }   // 이어 그리기, 더블클릭/Esc 로 끝
                else if (Tool == FpTool.Rect) { Fp.Silk.AddRange(FootprintLibrary.SilkRect(Math.Min(a.x, sp.x), Math.Min(a.y, sp.y), Math.Max(a.x, sp.x), Math.Max(a.y, sp.y))); pending = null; }
                else if (Tool == FpTool.RoundRect)
                {
                    var (ls, arcs) = FootprintLibrary.SilkRoundRect(a.x, a.y, sp.x, sp.y, CornerR);
                    Fp.Silk.AddRange(ls); Fp.Arcs.AddRange(arcs); pending = null;
                }
                else if (Tool == FpTool.Circle) { Fp.Arcs.Add(new[] { a.x, a.y, rad, 0, 360 }); pending = null; }
                else
                {
                    var s0 = pending2!.Value;
                    double ra = Math.Round(Math.Sqrt((s0.x - a.x) * (s0.x - a.x) + (s0.y - a.y) * (s0.y - a.y)), 4), st = Deg(s0.x - a.x, s0.y - a.y);
                    Fp.Arcs.Add(new[] { a.x, a.y, ra, Math.Round(st, 2), Math.Round(Sweep(st, Deg(sp.x - a.x, sp.y - a.y)), 2) });
                    pending = pending2 = null;
                }
                Changed?.Invoke(); Invalidate();
                break;
        }
    }

    PadDef NewPad(double x, double y, bool smd)
    {
        // 같은 종류의 마지막 패드 크기를 이어서 사용
        var last = Fp!.Pads.LastOrDefault(p => p.Smd == smd);
        int next = Fp.Pads.Select(p => int.TryParse(p.Name, out int v) ? v : 0).DefaultIfEmpty(0).Max() + 1;
        return last != null
            ? new PadDef { Name = next.ToString(), X = x, Y = y, W = last.W, H = last.H, Shape = last.Shape, Drill = last.Drill, Smd = smd }
            : smd ? new PadDef { Name = next.ToString(), X = x, Y = y, W = 1.0, H = 1.35, Shape = PadShape.Rect, Smd = true }
                  : new PadDef { Name = next.ToString(), X = x, Y = y, W = 1.6, H = 1.6, Shape = next == 1 ? PadShape.Rect : PadShape.Circle, Drill = 0.8 };
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        mouse = e.Location;
        var sp = SnapPt(e.Location);
        CursorMoved?.Invoke(sp.x, sp.y);
        if (panning) { ox = panOx + e.X - panStart.X; oy = panOy + e.Y - panStart.Y; Invalidate(); return; }
        if (dragging && Fp != null)
        {
            double dx = sp.x - dragLastX, dy = sp.y - dragLastY;
            if (Math.Abs(dx) < 1e-9 && Math.Abs(dy) < 1e-9) return;
            if (!dragMoved) { BeforeEdit?.Invoke(); dragMoved = true; }
            MoveSelected(dx, dy, false);
            dragLastX = sp.x; dragLastY = sp.y;
            return;
        }
        if (pending != null || boxStart != null) Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (dragging && dragMoved) Changed?.Invoke();
        dragging = false; panning = false;
        if (boxStart is Point b)
        {
            boxStart = null;
            if (Math.Abs(e.X - b.X) + Math.Abs(e.Y - b.Y) > 3)
            {
                SelectInBox(Math.Min(WX(b.X), WX(e.X)), Math.Min(WY(b.Y), WY(e.Y)), Math.Max(WX(b.X), WX(e.X)), Math.Max(WY(b.Y), WY(e.Y)));
                // 하나만 잡혔으면 표에도 보이도록 대표 선택으로
                if (SelCount == 1)
                {
                    int p = SelPads().FirstOrDefault(-1), s = SelSilks().FirstOrDefault(-1), a = SelArcs().FirstOrDefault(-1);
                    ClearSel(); SelPad = p; SelSilk = s; SelArc = a;
                }
                SelectionChanged?.Invoke();
            }
            Invalidate();
        }
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        double f = e.Delta > 0 ? 1.2 : 1 / 1.2, x = WX(e.X), y = WY(e.Y);
        scale = Math.Clamp(scale * f, 3, 600);
        ox = e.X - x * scale; oy = e.Y - y * scale; Invalidate();
    }

    protected override bool IsInputKey(Keys keyData) => true;

    /// <summary>선택한 패드/실크 이동 (notify=true 면 변경 알림까지)</summary>
    public void MoveSelected(double dx, double dy, bool notify = true)
    {
        if (Fp == null) return;
        if (!HasSelection) return;
        foreach (var i in SelPads()) { var p = Fp.Pads[i]; p.X = Math.Round(p.X + dx, 4); p.Y = Math.Round(p.Y + dy, 4); }
        foreach (var i in SelSilks())
        {
            var s = Fp.Silk[i];
            s[0] = Math.Round(s[0] + dx, 4); s[1] = Math.Round(s[1] + dy, 4); s[2] = Math.Round(s[2] + dx, 4); s[3] = Math.Round(s[3] + dy, 4);
        }
        foreach (var i in SelArcs()) { var a = Fp.Arcs[i]; a[0] = Math.Round(a[0] + dx, 4); a[1] = Math.Round(a[1] + dy, 4); }
        if (notify) Changed?.Invoke();
        Invalidate();
    }

    public bool DeleteSelected()
    {
        if (Fp == null) return false;
        if (!HasSelection) return false;
        BeforeEdit?.Invoke();
        foreach (var i in SelPads().OrderByDescending(i => i)) Fp.Pads.RemoveAt(i);
        foreach (var i in SelSilks().OrderByDescending(i => i)) Fp.Silk.RemoveAt(i);
        foreach (var i in SelArcs().OrderByDescending(i => i)) Fp.Arcs.RemoveAt(i);
        ClearSel();
        Changed?.Invoke(); SelectionChanged?.Invoke(); Invalidate();
        return true;
    }
}

/// <summary>풋프린트 편집기 창</summary>
public class FootprintEditorForm : Form
{
    readonly FootprintLibrary lib;
    readonly FootprintCanvas canvas = new() { Dock = DockStyle.Fill };
    readonly ListBox libList = new() { Dock = DockStyle.Fill, IntegralHeight = false };
    readonly Label libTitle = new() { Dock = DockStyle.Top, Height = 20, Font = new Font("Malgun Gothic", 9, FontStyle.Bold) };
    readonly Label libPath = new() { Dock = DockStyle.Bottom, Height = 30, ForeColor = Color.Gray, Font = new Font("Malgun Gothic", 7.5f) };
    readonly TextBox nameBox = new() { Dock = DockStyle.Top };
    readonly DataGridView padGrid = MakeGrid(), silkGrid = MakeGrid(), arcGrid = MakeGrid();
    readonly Label sizeInfo = new() { Dock = DockStyle.Bottom, Height = 36, ForeColor = Color.DimGray };
    readonly ToolStripStatusLabel stCursor = new("X 0.000  Y 0.000 mm") { AutoSize = false, Width = 200, TextAlign = ContentAlignment.MiddleLeft };
    readonly ToolStripStatusLabel stHint = new("") { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
    readonly Dictionary<FpTool, ToolStripButton> toolButtons = new();
    readonly Stack<Footprint> undo = new();

    Footprint cur = new();
    string? origName;        // 라이브러리에서 불러온 이름 (새 풋프린트면 null)
    bool dirty, filling;

    /// <summary>'부품에 적용'으로 닫았을 때 적용할 풋프린트 이름</summary>
    public string? ChosenName { get; private set; }
    /// <summary>이 창에서 라이브러리에 저장한 풋프린트 이름들 (보드 부품 갱신용)</summary>
    public HashSet<string> SavedNames { get; } = new(StringComparer.OrdinalIgnoreCase);

    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    static string F(double v) => v.ToString("0.####", Inv);

    static DataGridView MakeGrid() => new()
    {
        Dock = DockStyle.Fill, AllowUserToAddRows = false, AllowUserToDeleteRows = false, AllowUserToResizeRows = false,
        RowHeadersVisible = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect, MultiSelect = false,
        AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, BackgroundColor = SystemColors.Window, BorderStyle = BorderStyle.FixedSingle,
        EditMode = DataGridViewEditMode.EditOnKeystrokeOrF2, ImeMode = ImeMode.Alpha
    };

    /// <param name="startName">처음 열 풋프린트 이름 (라이브러리 또는 파라메트릭 이름). null 이면 2012 저항 템플릿</param>
    /// <param name="applyTarget">'부품에 적용' 버튼에 표시할 대상 (null 이면 버튼 없음)</param>
    public FootprintEditorForm(FootprintLibrary library, string? startName = null, string? applyTarget = null)
    {
        lib = library;
        Text = "풋프린트 편집기";
        Size = new Size(1280, 780);
        MinimumSize = new Size(900, 560);
        StartPosition = FormStartPosition.CenterParent;
        Font = new Font("Malgun Gothic", 9);
        KeyPreview = true;

        // ---------- 도구 ----------
        var ts = new ToolStrip { GripStyle = ToolStripGripStyle.Hidden, Padding = new Padding(4), RenderMode = ToolStripRenderMode.System };
        void ToolBtn(FpTool t, string text, string tip)
        {
            var b = new ToolStripButton(text) { ToolTipText = tip, CheckOnClick = false };
            b.Click += (_, _) => SetTool(t);
            toolButtons[t] = b; ts.Items.Add(b);
        }
        ToolBtn(FpTool.Select, "선택/이동", "클릭 선택·끌어서 이동. 빈 곳 드래그: 상자 선택, Shift+클릭: 더하기/빼기, Ctrl+A: 전체. 화살표: 스냅 간격, Ctrl+화살표: 0.01mm, Delete: 삭제");
        ToolBtn(FpTool.PadSmd, "SMD 패드", "클릭한 곳에 SMD 패드 추가 (크기는 마지막 SMD 패드와 같게)");
        ToolBtn(FpTool.PadTh, "TH 패드", "클릭한 곳에 관통(TH) 패드 추가");
        ts.Items.Add(new ToolStripSeparator());
        ToolBtn(FpTool.Line, "실크 선", "클릭-클릭으로 선. 이어서 그려지며 더블클릭이나 Esc 로 끝냅니다");
        ToolBtn(FpTool.Rect, "실크 사각형", "두 모서리를 클릭");
        ToolBtn(FpTool.RoundRect, "라운드 사각형", "두 모서리를 클릭. 모서리 반경은 오른쪽 'R' 에서 고릅니다");
        ToolBtn(FpTool.Circle, "실크 원", "중심을 클릭한 뒤 반지름 위치를 클릭 (1번 핀 표시 점에도 사용)");
        ToolBtn(FpTool.Arc, "실크 원호", "중심 → 시작점 → 끝점 순서로 클릭. 시작점에서 시계 방향으로 그려집니다 (각도는 표에서 고칠 수 있음, 음수 = 반시계)");
        ts.Items.Add(new ToolStripLabel("R"));
        var rBox = new ToolStripComboBox { DropDownStyle = ComboBoxStyle.DropDown, Width = 60, ToolTipText = "라운드 사각형 모서리 반경 (mm)" };
        foreach (var s in new[] { "0.2", "0.25", "0.3", "0.5", "0.8", "1", "1.5", "2" }) rBox.Items.Add(s);
        rBox.Text = "0.5";
        rBox.TextChanged += (_, _) => { if (TextNorm.TryNum(rBox.Text, out var r) && r >= 0) canvas.CornerR = r; };
        ts.Items.Add(rBox);
        ts.Items.Add(new ToolStripSeparator());
        ts.Items.Add(new ToolStripLabel("스냅"));
        var snapBox = new ToolStripComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 80 };
        foreach (var s in new[] { "0.01", "0.025", "0.05", "0.1", "0.25", "0.5", "1.27" }) snapBox.Items.Add(s + " mm");
        snapBox.SelectedIndex = 2;
        snapBox.SelectedIndexChanged += (_, _) => { canvas.Snap = double.Parse(snapBox.Text.Split(' ')[0], Inv); canvas.Invalidate(); };
        ts.Items.Add(snapBox);
        ts.Items.Add(new ToolStripSeparator());
        var del = new ToolStripButton("선택 삭제") { ToolTipText = "Delete" }; del.Click += (_, _) => canvas.DeleteSelected(); ts.Items.Add(del);
        var und = new ToolStripButton("실행취소") { ToolTipText = "Ctrl+Z" }; und.Click += (_, _) => Undo(); ts.Items.Add(und);
        var fit = new ToolStripButton("화면맞춤") { ToolTipText = "F" }; fit.Click += (_, _) => canvas.Fit(); ts.Items.Add(fit);

        // ---------- 왼쪽: 라이브러리 ----------
        var left = new Panel { Dock = DockStyle.Left, Width = 230, Padding = new Padding(6) };
        var wizBtn = new Button { Dock = DockStyle.Top, Text = "도면 치수로 새로 만들기…", Height = 32, Font = new Font(Font, FontStyle.Bold) };
        wizBtn.Click += (_, _) => OpenWizard(null);
        var wizCur = new Button { Dock = DockStyle.Top, Text = "빈 풋프린트", Height = 26 };
        wizCur.Click += (_, _) => { if (ConfirmDiscard()) { LoadFp(FootprintLibrary.Template("빈 풋프린트"), null); SetTool(FpTool.PadSmd); } };
        var btnRow = new TableLayoutPanel { Dock = DockStyle.Bottom, Height = 128, ColumnCount = 2, RowCount = 4 };
        btnRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50)); btnRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        Button Small(string t, EventHandler h) { var b = new Button { Text = t, Dock = DockStyle.Fill }; b.Click += h; return b; }
        btnRow.Controls.Add(Small("복제", (_, _) => Duplicate()), 0, 0);
        btnRow.Controls.Add(Small("삭제", (_, _) => DeleteFromLib()), 1, 0);
        btnRow.Controls.Add(Small("가져오기…", (_, _) => ImportLib()), 0, 1);
        btnRow.Controls.Add(Small("내보내기…", (_, _) => ExportLib()), 1, 1);
        var stdBtn = Small("기본 풋프린트 다시 넣기", (_, _) => AddStandard());
        btnRow.Controls.Add(stdBtn, 0, 2); btnRow.SetColumnSpan(stdBtn, 2);
        var mgrBtn = Small("라이브러리 관리 (위치·외부·백업)…", (_, _) =>
        {
            if (!ConfirmDiscard()) return;
            using var m = new LibraryManagerForm(lib); m.ShowDialog(this);
            RefreshLibList(); SelectInList(origName);
        });
        btnRow.Controls.Add(mgrBtn, 0, 3); btnRow.SetColumnSpan(mgrBtn, 2);
        libList.SelectedIndexChanged += (_, _) =>
        {
            if (filling || libList.SelectedItem is not LibItem li) return;
            if (origName != null && string.Equals(li.Fp.Name, origName, StringComparison.OrdinalIgnoreCase)) return;
            if (!ConfirmDiscard()) { SelectInList(origName); return; }
            LoadFp(li.Fp, li.Fp.Name);
        };
        left.Controls.Add(libList); left.Controls.Add(new Label { Dock = DockStyle.Top, Height = 6 });
        left.Controls.Add(wizCur); left.Controls.Add(new Label { Dock = DockStyle.Top, Height = 4 }); left.Controls.Add(wizBtn);
        left.Controls.Add(new Label { Dock = DockStyle.Top, Height = 6 });
        left.Controls.Add(libTitle);
        left.Controls.Add(btnRow); left.Controls.Add(libPath);

        // ---------- 오른쪽: 이름 / 패드 표 / 실크 표 ----------
        var right = new Panel { Dock = DockStyle.Right, Width = 400, Padding = new Padding(6) };
        padGrid.Columns.Add("Name", "이름");
        foreach (var (n, h) in new[] { ("X", "X"), ("Y", "Y"), ("W", "폭"), ("H", "높이") }) padGrid.Columns.Add(n, h);
        var shapeCol = new DataGridViewComboBoxColumn { Name = "Shape", HeaderText = "모양", FlatStyle = FlatStyle.Flat };
        shapeCol.Items.AddRange("Rect", "Circle", "Oval");
        padGrid.Columns.Add(shapeCol);
        padGrid.Columns.Add(new DataGridViewCheckBoxColumn { Name = "Smd", HeaderText = "SMD" });
        padGrid.Columns.Add("Drill", "드릴");
        padGrid.Columns["Name"]!.FillWeight = 70; padGrid.Columns["Shape"]!.FillWeight = 110; padGrid.Columns["Smd"]!.FillWeight = 55;
        foreach (var n in new[] { "X1", "Y1", "X2", "Y2" }) silkGrid.Columns.Add(n, n);
        foreach (var (n, h) in new[] { ("CX", "중심X"), ("CY", "중심Y"), ("R", "반지름"), ("A0", "시작각°"), ("SW", "각도°") }) arcGrid.Columns.Add(n, h);
        arcGrid.CellValueChanged += (_, e) => { if (!filling && e.RowIndex >= 0) ArcRowEdited(e.RowIndex); };
        arcGrid.SelectionChanged += (_, _) =>
        {
            if (filling || !arcGrid.ContainsFocus || arcGrid.CurrentRow == null) return;
            canvas.ClearSel(); canvas.SelArc = arcGrid.CurrentRow.Index; ClearGridSel(padGrid); ClearGridSel(silkGrid); canvas.Invalidate();
        };
        padGrid.CurrentCellDirtyStateChanged += (_, _) => { if (padGrid.IsCurrentCellDirty && padGrid.CurrentCell is DataGridViewCheckBoxCell or DataGridViewComboBoxCell) padGrid.CommitEdit(DataGridViewDataErrorContexts.Commit); };
        padGrid.CellValueChanged += (_, e) => { if (!filling && e.RowIndex >= 0) PadRowEdited(e.RowIndex); };
        silkGrid.CellValueChanged += (_, e) => { if (!filling && e.RowIndex >= 0) SilkRowEdited(e.RowIndex); };
        padGrid.DataError += (_, e) => e.ThrowException = false;
        padGrid.SelectionChanged += (_, _) =>
        {
            if (filling || !padGrid.ContainsFocus || padGrid.CurrentRow == null) return;   // 표를 채울 때 첫 행 자동 선택은 무시
            canvas.ClearSel(); canvas.SelPad = padGrid.CurrentRow.Index; ClearGridSel(silkGrid); ClearGridSel(arcGrid); canvas.Invalidate();
        };
        silkGrid.SelectionChanged += (_, _) =>
        {
            if (filling || !silkGrid.ContainsFocus || silkGrid.CurrentRow == null) return;
            canvas.ClearSel(); canvas.SelSilk = silkGrid.CurrentRow.Index; ClearGridSel(padGrid); ClearGridSel(arcGrid); canvas.Invalidate();
        };
        var padHead = new Panel { Dock = DockStyle.Top, Height = 28 };
        padHead.Controls.Add(new Label { Text = "패드 (mm, 원점 = 부품 중심)", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Font = new Font(Font, FontStyle.Bold) });
        var addPad = new Button { Text = "+ 패드", Dock = DockStyle.Right, Width = 70 };
        addPad.Click += (_, _) => { PushUndo(); cur.Pads.Add(new PadDef { Name = NextPadName(), W = 1.0, H = 1.35, Shape = PadShape.Rect, Smd = true }); canvas.ClearSel(); canvas.SelPad = cur.Pads.Count - 1; Edited(); };
        padHead.Controls.Add(addPad);
        var silkHead = new Panel { Dock = DockStyle.Top, Height = 28 };
        silkHead.Controls.Add(new Label { Text = "실크 선 (시작 X1,Y1 → 끝 X2,Y2)", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Font = new Font(Font, FontStyle.Bold) });
        var addLine = new Button { Text = "+ 선", Dock = DockStyle.Right, Width = 70 };
        addLine.Click += (_, _) => { PushUndo(); cur.Silk.Add(new[] { -1.0, 0, 1.0, 0 }); canvas.ClearSel(); canvas.SelSilk = cur.Silk.Count - 1; Edited(); };
        silkHead.Controls.Add(addLine);
        var padBox = new Panel { Dock = DockStyle.Top, Height = 250 };
        padBox.Controls.Add(padGrid); padBox.Controls.Add(padHead);
        var silkBox = new Panel { Dock = DockStyle.Fill };
        var arcHead = new Panel { Dock = DockStyle.Top, Height = 28 };
        arcHead.Controls.Add(new Label { Text = "실크 원 / 원호 (각도: 0°=오른쪽, 시계 방향 +)", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Font = new Font(Font, FontStyle.Bold) });
        var addArc = new Button { Text = "+ 원호", Dock = DockStyle.Right, Width = 70 };
        addArc.Click += (_, _) => { PushUndo(); cur.Arcs.Add(new[] { 0, 0, 1.0, 180, 180 }); canvas.ClearSel(); canvas.SelArc = cur.Arcs.Count - 1; Edited(); };
        arcHead.Controls.Add(addArc);
        var arcBox = new Panel { Dock = DockStyle.Bottom, Height = 170 };
        arcBox.Controls.Add(arcGrid); arcBox.Controls.Add(arcHead);
        silkBox.Controls.Add(silkGrid); silkBox.Controls.Add(silkHead); silkBox.Controls.Add(arcBox);
        nameBox.TextChanged += (_, _) => { if (!filling) { dirty = true; UpdateTitle(); } };
        right.Controls.Add(silkBox);
        right.Controls.Add(new Label { Dock = DockStyle.Top, Height = 8 });
        right.Controls.Add(padBox);
        right.Controls.Add(new Label { Dock = DockStyle.Top, Height = 8 });
        right.Controls.Add(nameBox);
        right.Controls.Add(new Label { Dock = DockStyle.Top, Height = 20, Text = "풋프린트 이름 (EDIF 의 PCB Footprint 와 같은 이름이면 자동으로 사용)" });
        right.Controls.Add(sizeInfo);

        // ---------- 아래: 저장 / 적용 / 닫기 ----------
        var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 44, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(6) };
        var close = new Button { Text = "닫기", Width = 90, Height = 30 };
        close.Click += (_, _) => Close();
        var save = new Button { Text = "라이브러리에 저장 (Ctrl+S)", Width = 190, Height = 30, Font = new Font(Font, FontStyle.Bold) };
        save.Click += (_, _) => SaveToLib();
        bottom.Controls.Add(close);
        if (applyTarget != null)
        {
            var apply = new Button { Text = $"저장하고 {applyTarget}에 적용", AutoSize = true, Height = 30 };
            apply.Click += (_, _) => { if (SaveToLib()) { ChosenName = cur.Name; DialogResult = DialogResult.OK; Close(); } };
            bottom.Controls.Add(apply);
        }
        bottom.Controls.Add(save);

        var status = new StatusStrip();
        status.Items.AddRange(new ToolStripItem[] { stCursor, stHint });

        Controls.Add(canvas); Controls.Add(left); Controls.Add(right); Controls.Add(ts); Controls.Add(bottom); Controls.Add(status);

        // ---------- 캔버스 이벤트 ----------
        canvas.BeforeEdit += PushUndo;
        canvas.Changed += Edited;
        canvas.SelectionChanged += SyncGridSelection;
        canvas.CursorMoved += (x, y) => stCursor.Text = $"X {x:0.000}  Y {y:0.000} mm";
        FormClosing += (_, e) => { if (DialogResult != DialogResult.OK && !ConfirmDiscard()) e.Cancel = true; };
        Shown += (_, _) => { canvas.Fit(); SyncGridSelection(); };   // 표가 처음 그려질 때 첫 행이 자동 선택된 것을 지움

        SetTool(FpTool.Select);
        RefreshLibList();
        var start = startName != null ? lib.Find(startName) : null;
        if (start != null) LoadFp(start, start.Name);
        else if (startName != null && Footprints.TryMake(startName) is { } gen) { LoadFp(gen, null); stHint.Text = $"'{startName}' 은(는) 자동 생성 풋프린트입니다. 고쳐서 저장하면 라이브러리 것이 우선 사용됩니다"; }
        else if (lib.Items.Count > 0) LoadFp(lib.Items[0], lib.Items[0].Name);
        else LoadFp(FootprintLibrary.Template(FootprintLibrary.TemplateNames[0]), null);
    }

    record LibItem(Footprint Fp, bool External = false)
    {
        public override string ToString() => $"{Fp.Name}   ({Fp.Pads.Count}핀)" + (External ? "  [외부]" : "");
    }

    // ---------- 상태 ----------
    void SetTool(FpTool t)
    {
        canvas.Tool = t; canvas.CancelDraw();
        foreach (var kv in toolButtons) kv.Value.Checked = kv.Key == t;
        stHint.Text = toolButtons[t].ToolTipText;
        canvas.Cursor = t == FpTool.Select ? Cursors.Default : Cursors.Cross;
    }

    void UpdateTitle() => Text = "풋프린트 편집기 - " + (string.IsNullOrWhiteSpace(nameBox.Text) ? "(이름 없음)" : nameBox.Text.Trim()) + (dirty ? " *" : "");

    void LoadFp(Footprint fp, string? libName)
    {
        cur = FootprintLibrary.Clone(fp);
        origName = libName;
        undo.Clear();
        filling = true; nameBox.Text = cur.Name; filling = false;
        canvas.Fp = cur; canvas.ClearSel();
        dirty = false;
        RebuildGrids(); UpdateTitle(); canvas.Fit();
        SelectInList(libName);
    }

    void RefreshLibList()
    {
        filling = true;
        libList.BeginUpdate(); libList.Items.Clear();
        foreach (var f in lib.AllItems()) libList.Items.Add(new LibItem(f, lib.FindOwn(f.Name) == null));
        libList.EndUpdate();
        filling = false;
        int ext = libList.Items.Count - lib.Items.Count;
        libTitle.Text = $"라이브러리 ({lib.Items.Count}개" + (ext > 0 ? $" + 외부 {ext}개)" : ")");
        libPath.Text = lib.FilePath ?? FootprintLibrary.DefaultPath;
    }

    void SelectInList(string? name)
    {
        filling = true;
        libList.SelectedIndex = -1;
        if (name != null)
            for (int i = 0; i < libList.Items.Count; i++)
                if (libList.Items[i] is LibItem li && string.Equals(li.Fp.Name, name, StringComparison.OrdinalIgnoreCase)) { libList.SelectedIndex = i; break; }
        filling = false;
    }

    string NextPadName() => (cur.Pads.Select(p => int.TryParse(p.Name, out int v) ? v : 0).DefaultIfEmpty(0).Max() + 1).ToString();

    // ---------- 표 ----------
    void RebuildGrids()
    {
        filling = true;
        padGrid.Rows.Clear();
        foreach (var p in cur.Pads) padGrid.Rows.Add(p.Name, F(p.X), F(p.Y), F(p.W), F(p.H), p.Shape.ToString(), p.Smd, p.Smd ? "" : F(p.Drill));
        silkGrid.Rows.Clear();
        foreach (var s in cur.Silk) silkGrid.Rows.Add(F(s[0]), F(s[1]), F(s[2]), F(s[3]));
        arcGrid.Rows.Clear();
        foreach (var a in cur.Arcs) arcGrid.Rows.Add(F(a[0]), F(a[1]), F(a[2]), F(a[3]), F(a[4]));
        filling = false;
        SyncGridSelection();
        UpdateSizeInfo();
    }

    static void ClearGridSel(DataGridView g) { g.ClearSelection(); }

    void SyncGridSelection()
    {
        filling = true;
        padGrid.ClearSelection(); silkGrid.ClearSelection(); arcGrid.ClearSelection();
        if (canvas.SelPad >= 0 && canvas.SelPad < padGrid.Rows.Count)
        {
            padGrid.Rows[canvas.SelPad].Selected = true;
            padGrid.CurrentCell = padGrid.Rows[canvas.SelPad].Cells[0];
        }
        else if (canvas.SelSilk >= 0 && canvas.SelSilk < silkGrid.Rows.Count)
        {
            silkGrid.Rows[canvas.SelSilk].Selected = true;
            silkGrid.CurrentCell = silkGrid.Rows[canvas.SelSilk].Cells[0];
        }
        else if (canvas.SelArc >= 0 && canvas.SelArc < arcGrid.Rows.Count)
        {
            arcGrid.Rows[canvas.SelArc].Selected = true;
            arcGrid.CurrentCell = arcGrid.Rows[canvas.SelArc].Cells[0];
        }
        filling = false;
    }

    static bool Num(object? v, out double d)
    {
        return TextNorm.TryNum(Convert.ToString(v, Inv), out d);
    }

    void PadRowEdited(int row)
    {
        if (row >= cur.Pads.Count) return;
        var c = padGrid.Rows[row].Cells;
        var old = cur.Pads[row];
        var name = Convert.ToString(c["Name"].Value)?.Trim() ?? "";
        bool smd = c["Smd"].Value is true;
        if (name.Length == 0 || !Num(c["X"].Value, out var x) || !Num(c["Y"].Value, out var y) || !Num(c["W"].Value, out var w) || !Num(c["H"].Value, out var h) || w <= 0 || h <= 0)
        { stHint.Text = "숫자를 확인하세요 (폭/높이는 0보다 커야 합니다)"; RebuildGrids(); return; }
        double drill = old.Drill;
        if (!smd)
        {
            if (!Num(c["Drill"].Value, out drill) || drill <= 0) drill = old.Drill > 0 ? old.Drill : Math.Round(Math.Min(w, h) * 0.5, 2);
            if (drill >= Math.Min(w, h)) { stHint.Text = "드릴은 패드보다 작아야 합니다"; RebuildGrids(); return; }
        }
        PushUndo();
        old.Name = name; old.X = x; old.Y = y; old.W = w; old.H = h; old.Smd = smd; old.Drill = smd ? 0 : drill;
        if (Enum.TryParse<PadShape>(Convert.ToString(c["Shape"].Value), out var sh)) old.Shape = sh;
        if (cur.Pads.Count(p => p.Name == name) > 1) stHint.Text = $"패드 이름 '{name}' 이(가) 중복됩니다 — 회로도 핀과 연결할 때 하나만 쓰입니다";
        Edited(rebuild: false);
        if (!smd && Convert.ToString(c["Drill"].Value) != F(drill)) { filling = true; c["Drill"].Value = F(drill); filling = false; }
        if (smd && Convert.ToString(c["Drill"].Value) != "") { filling = true; c["Drill"].Value = ""; filling = false; }
    }

    void ArcRowEdited(int row)
    {
        if (row >= cur.Arcs.Count) return;
        var c = arcGrid.Rows[row].Cells;
        var v = new double[5];
        for (int i = 0; i < 5; i++)
            if (!Num(c[i].Value, out v[i])) { stHint.Text = "숫자를 확인하세요"; RebuildGrids(); return; }
        if (v[2] <= 0 || v[4] == 0) { stHint.Text = "반지름은 0보다 크고, 각도는 0이 아니어야 합니다 (360 = 원)"; RebuildGrids(); return; }
        v[4] = Math.Clamp(v[4], -360, 360);
        PushUndo();
        cur.Arcs[row] = v;
        Edited(rebuild: false);
    }

    void SilkRowEdited(int row)
    {
        if (row >= cur.Silk.Count) return;
        var c = silkGrid.Rows[row].Cells;
        var v = new double[4];
        for (int i = 0; i < 4; i++)
            if (!Num(c[i].Value, out v[i])) { stHint.Text = "숫자를 확인하세요"; RebuildGrids(); return; }
        PushUndo();
        cur.Silk[row] = v;
        Edited(rebuild: false);
    }

    void UpdateSizeInfo()
    {
        FootprintLibrary.UpdateCourtyard(cur, 0);
        var b = cur.Courtyard;
        int smd = cur.Pads.Count(p => p.Smd);
        sizeInfo.Text = cur.Pads.Count == 0 && cur.Silk.Count == 0 && cur.Arcs.Count == 0 ? "비어 있음"
            : $"외형 {b.X2 - b.X1:0.##} × {b.Y2 - b.Y1:0.##} mm   패드 {cur.Pads.Count}개 (SMD {smd}, TH {cur.Pads.Count - smd})   실크 선 {cur.Silk.Count}개, 원/원호 {cur.Arcs.Count}개";
        FootprintLibrary.UpdateCourtyard(cur);
    }

    // ---------- 편집 ----------
    void PushUndo() { undo.Push(FootprintLibrary.Clone(cur)); if (undo.Count > 100) { var a = undo.ToArray(); undo.Clear(); for (int i = 49; i >= 0; i--) undo.Push(a[i]); } }

    void Undo()
    {
        if (undo.Count == 0) return;
        var name = cur.Name;
        cur = undo.Pop(); cur.Name = name;
        canvas.Fp = cur; canvas.ClearSel();
        dirty = true; RebuildGrids(); UpdateTitle(); canvas.Invalidate();
    }

    void Edited() => Edited(true);
    void Edited(bool rebuild)
    {
        dirty = true;
        if (rebuild) RebuildGrids(); else UpdateSizeInfo();
        UpdateTitle(); canvas.Invalidate();
    }

    // ---------- 라이브러리 ----------
    bool ConfirmDiscard()
    {
        if (!dirty) return true;
        var ans = MessageBox.Show(this, $"'{nameBox.Text.Trim()}' 의 변경 내용을 라이브러리에 저장할까요?", "풋프린트 편집기", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
        if (ans == DialogResult.Cancel) return false;
        if (ans == DialogResult.Yes) return SaveToLib();
        dirty = false;
        return true;
    }

    bool SaveToLib()
    {
        var name = nameBox.Text.Trim();
        if (name.Length == 0) { MessageBox.Show(this, "풋프린트 이름을 입력하세요.", "저장"); nameBox.Focus(); return false; }
        if (cur.Pads.Count == 0) { MessageBox.Show(this, "패드가 하나 이상 있어야 합니다.", "저장"); return false; }
        var dup = cur.Pads.GroupBy(p => p.Name).FirstOrDefault(g => g.Count() > 1);
        if (dup != null) { MessageBox.Show(this, $"패드 이름 '{dup.Key}' 이(가) 중복됩니다. 패드 이름은 회로도 핀 번호와 연결되므로 서로 달라야 합니다.", "저장"); return false; }
        bool renamed = origName != null && !string.Equals(origName, name, StringComparison.OrdinalIgnoreCase);
        var existing = lib.FindOwn(name);
        if (existing != null && (origName == null || renamed) &&
            MessageBox.Show(this, $"라이브러리에 '{existing.Name}' 이(가) 이미 있습니다. 덮어쓸까요?", "저장", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
            return false;
        if (renamed)
        {
            var ans = MessageBox.Show(this, $"이름이 '{origName}' → '{name}' 로 바뀌었습니다.\n\n예 = 이름 변경 ('{origName}' 삭제)\n아니오 = 새 이름으로 복사 ('{origName}' 유지)",
                "저장", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
            if (ans == DialogResult.Cancel) return false;
            if (ans == DialogResult.Yes) lib.Remove(origName!);
        }
        cur.Name = name;
        FootprintLibrary.UpdateCourtyard(cur);
        lib.Put(cur);
        try { lib.Save(); }
        catch (Exception ex) { MessageBox.Show(this, "라이브러리 파일 저장 실패: " + ex.Message, "저장", MessageBoxButtons.OK, MessageBoxIcon.Error); return false; }
        SavedNames.Add(name);
        origName = name; dirty = false;
        RefreshLibList(); SelectInList(name); UpdateTitle();
        stHint.Text = $"저장됨: {name} → {lib.FilePath}";
        return true;
    }

    // ---------- 도면 치수 마법사 ----------
    void OpenWizard(PackageSpec? start)
    {
        if (!ConfirmDiscard()) return;
        using var w = new FootprintWizardForm(start);
        if (w.ShowDialog(this) != DialogResult.OK || w.Result == null) return;
        bool exists = lib.FindOwn(w.Result.Name) != null;
        LoadFp(w.Result, null);
        dirty = true; UpdateTitle();
        stHint.Text = $"치수로 만들었습니다 ({FootprintGen.Describe(w.Spec!)}). 고친 뒤 저장하세요" + (exists ? $" — 라이브러리에 '{w.Result.Name}' 이(가) 이미 있어 저장하면 덮어씁니다" : "");
    }

    void AddStandard()
    {
        int n = lib.AddStandard();
        if (n > 0) { try { lib.Save(); } catch (Exception ex) { MessageBox.Show(this, "라이브러리 파일 저장 실패: " + ex.Message); } }
        RefreshLibList(); SelectInList(origName);
        MessageBox.Show(this, n > 0 ? $"기본 풋프린트 {n}개를 넣었습니다 (같은 이름이 이미 있는 것은 그대로 둠)." : "기본 풋프린트가 모두 라이브러리에 있습니다.", "기본 풋프린트");
    }

    void Duplicate()
    {
        if (!ConfirmDiscard()) return;
        var copy = FootprintLibrary.Clone(cur);
        string baseName = cur.Name.Length > 0 ? cur.Name : "NEW", n = baseName + "_COPY";
        for (int i = 2; lib.Find(n) != null; i++) n = $"{baseName}_COPY{i}";
        copy.Name = n;
        LoadFp(copy, null);
        dirty = true; UpdateTitle();
        stHint.Text = "복제했습니다. 이름을 바꾸고 저장하세요";
    }

    void DeleteFromLib()
    {
        if (libList.SelectedItem is not LibItem li) { MessageBox.Show(this, "왼쪽 목록에서 지울 풋프린트를 고르세요.", "삭제"); return; }
        if (li.External) { MessageBox.Show(this, $"'{li.Fp.Name}' 은(는) 외부 라이브러리(읽기 전용)에 있어 여기서 지울 수 없습니다.\n라이브러리 관리에서 외부 라이브러리를 빼세요.", "삭제"); return; }
        if (MessageBox.Show(this, $"라이브러리에서 '{li.Fp.Name}' 을(를) 삭제할까요?\n이미 보드에 놓인 부품의 모양은 그대로 남습니다.", "삭제", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
        lib.Remove(li.Fp.Name);
        try { lib.Save(); } catch (Exception ex) { MessageBox.Show(this, "라이브러리 파일 저장 실패: " + ex.Message); }
        if (string.Equals(origName, li.Fp.Name, StringComparison.OrdinalIgnoreCase)) { origName = null; dirty = true; UpdateTitle(); }
        RefreshLibList();
    }

    void ImportLib()
    {
        using var d = new OpenFileDialog { Filter = "yPCBArtwork 풋프린트 라이브러리 (*.ypfl)|*.ypfl|JSON|*.json", Title = "라이브러리 가져오기 (현재 라이브러리에 합침)" };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            var other = FootprintLibrary.Load(d.FileName);
            int added = 0, replaced = 0;
            foreach (var f in other.Items) { if (lib.FindOwn(f.Name) != null) replaced++; else added++; lib.Put(f); SavedNames.Add(f.Name); }
            lib.Save();
            RefreshLibList(); SelectInList(origName);
            MessageBox.Show(this, $"{other.Items.Count}개를 가져왔습니다 (새로 추가 {added}, 같은 이름 교체 {replaced}).", "가져오기");
        }
        catch (Exception ex) { MessageBox.Show(this, "가져오기 실패: " + ex.Message, "가져오기", MessageBoxButtons.OK, MessageBoxIcon.Error); }
    }

    void ExportLib()
    {
        using var d = new SaveFileDialog { Filter = "yPCBArtwork 풋프린트 라이브러리 (*.ypfl)|*.ypfl", FileName = "footprints.ypfl", Title = "라이브러리 내보내기 (다른 PC 와 공유)" };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        try { File.WriteAllText(d.FileName, lib.Serialize()); stHint.Text = "내보냄: " + d.FileName; }
        catch (Exception ex) { MessageBox.Show(this, "내보내기 실패: " + ex.Message); }
    }

    // ---------- 키보드 ----------
    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == (Keys.Control | Keys.S)) { SaveToLib(); return true; }
        if (keyData == (Keys.Control | Keys.Z) && !(ActiveControl is TextBox || padGrid.IsCurrentCellInEditMode || silkGrid.IsCurrentCellInEditMode)) { Undo(); return true; }
        if (keyData == (Keys.Control | Keys.A) && !(ActiveControl is TextBox || ActiveControl is DataGridViewTextBoxEditingControl || padGrid.IsCurrentCellInEditMode || silkGrid.IsCurrentCellInEditMode || arcGrid.IsCurrentCellInEditMode))
        { canvas.SelectAll(); canvas.Focus(); return true; }
        if (canvas.Focused)
        {
            double s = Math.Max(canvas.Snap, 0.01);
            switch (keyData)
            {
                case Keys.Delete: canvas.DeleteSelected(); return true;
                case Keys.Escape: if (canvas.Tool != FpTool.Select) SetTool(FpTool.Select); else canvas.CancelDraw(); return true;
                case Keys.F: canvas.Fit(); return true;
                case Keys.Left: case Keys.Right: case Keys.Up: case Keys.Down:
                case Keys.Control | Keys.Left: case Keys.Control | Keys.Right: case Keys.Control | Keys.Up: case Keys.Control | Keys.Down:
                {
                    // 화살표 = 스냅 간격, Ctrl+화살표 = 0.01mm 미세 이동 (선택한 것 모두)
                    if (!canvas.HasSelection) break;
                    var k = keyData & Keys.KeyCode;
                    double st = keyData.HasFlag(Keys.Control) ? 0.01 : s;
                    PushUndo();
                    canvas.MoveSelected(k == Keys.Left ? -st : k == Keys.Right ? st : 0, k == Keys.Up ? -st : k == Keys.Down ? st : 0);
                    return true;
                }
                case Keys.Control | Keys.A: canvas.SelectAll(); return true;
            }
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }
}
