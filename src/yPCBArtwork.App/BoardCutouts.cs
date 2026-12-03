// yPCBArtwork - 보드 안쪽 컷아웃 그리기·고치기 (BoardView 일부)
//  그리기: 사각형 = 끌기, 원 = 중심에서 끌기(반지름), 다각형 = 꼭짓점 클릭 → 첫 점 클릭 / 더블클릭 / Enter 로 닫기
//  고치기: 안쪽·테두리를 눌러 고르기, 끌면 이동, 손잡이 끌기 = 크기·꼭짓점, 다각형 변 더블클릭 = 꼭짓점 넣기, 꼭짓점 더블클릭 = 빼기
//  격자: 이동 한 칸(MoveStep), Ctrl 누르면 0.05mm
using System.Drawing.Drawing2D;
using YPcb.Core;

namespace YPcb.App;

public enum CutTool { None, Rect, Circle, Polygon }

public partial class BoardView
{
    /// <summary>지금 그리는 컷아웃 모양 (None = 그리기 아님)</summary>
    public CutTool CutoutTool { get; private set; }
    /// <summary>선택된 컷아웃 (Board.Cutouts 인덱스)</summary>
    public int? SelCutout;
    public Cutout? SelectedCutout => Board != null && SelCutout is int k && k >= 0 && k < Board.Cutouts.Count ? Board.Cutouts[k] : null;
    readonly List<(double x, double y)> cutPts = new();   // 그리는 중인 점 (사각형·원: 시작점 1개, 다각형: 꼭짓점들)
    bool cutDrawing;                                       // 사각형·원: 누르고 끄는 중
    int cutDrag = -1;                                      // 고치기: 0 = 이동, 1.. = 손잡이 번호 + 1
    Cutout? cutStart; double cutSx, cutSy; bool cutMoved;
    static readonly Color CCut = Color.FromArgb(255, 170, 60);
    /// <summary>금지 영역 색 (동박 금지 — 구멍 아님)</summary>
    static readonly Color CKeep = Color.FromArgb(230, 70, 200);
    /// <summary>다음에 그리는 컷아웃을 금지 영역으로 (배치 ▾ ▸ 동박 금지 영역 메뉴가 켬)</summary>
    public static bool NewKeepout;

    double CutGrid => Kbd.Mods.HasFlag(Keys.Control) ? 0.05 : MoveStep;
    (double x, double y) CutSnap(double x, double y) { double g = CutGrid; return (Math.Round(Math.Round(x / g) * g, 4), Math.Round(Math.Round(y / g) * g, 4)); }

    public static string CutToolText(CutTool t) => t switch { CutTool.Rect => "사각형", CutTool.Circle => "원", CutTool.Polygon => "다각형", _ => "" };

    /// <summary>컷아웃 그리기 시작/끝 (None = 끝)</summary>
    public void SetCutoutTool(CutTool t)
    {
        if (Board == null) t = CutTool.None;
        if (t != CutTool.None) { if (ManualMode) SetManualMode(false); SetMeasureMode(false); CancelPlaceText(); if (SlotTool) SetSlotTool(false); }
        CutoutTool = t; cutPts.Clear(); cutDrawing = false;
        Info?.Invoke(t switch
        {
            CutTool.Rect => "컷아웃(사각형): 한 모서리에서 맞은편 모서리까지 끄세요. Ctrl = 0.05mm 격자, 오른쪽 클릭·Esc = 끝",
            CutTool.Circle => "컷아웃(원): 중심을 누르고 반지름만큼 끄세요. Ctrl = 0.05mm 격자, 오른쪽 클릭·Esc = 끝",
            CutTool.Polygon => "컷아웃(다각형): 꼭짓점을 차례로 클릭 → 첫 점 클릭·더블클릭·Enter 로 닫기. Backspace = 마지막 점 빼기, Esc = 끝",
            _ => "컷아웃 그리기 끝",
        });
        SelectionChanged?.Invoke();
        Invalidate();
    }

    /// <summary>그리는 중인 다각형 닫기 (Enter). 점이 3개 미만이면 false</summary>
    public bool FinishCutoutPolygon()
    {
        if (CutoutTool != CutTool.Polygon || cutPts.Count < 3) return false;
        AddCutout(Cutout.Polygon(cutPts));
        cutPts.Clear(); Invalidate();
        return true;
    }
    /// <summary>다각형 마지막 점 빼기 (Backspace)</summary>
    public bool UndoCutoutPoint()
    {
        if (CutoutTool != CutTool.Polygon || cutPts.Count == 0) return false;
        cutPts.RemoveAt(cutPts.Count - 1); Invalidate(); return true;
    }
    /// <summary>Esc: 그리던 것 버리기 → 한 번 더 누르면 그리기 끝</summary>
    public bool CancelCutout()
    {
        if (CutoutTool == CutTool.None) return false;
        if (cutPts.Count > 0) { cutPts.Clear(); cutDrawing = false; Info?.Invoke("그리던 컷아웃 버림 (Esc 한 번 더 = 그리기 끝)"); Invalidate(); return true; }
        SetCutoutTool(CutTool.None); return true;
    }

    void AddCutout(Cutout k)
    {
        if (Board == null) return;
        k.RoundAll();
        if (!k.Valid) { Info?.Invoke("컷아웃이 너무 작습니다 — 다시 그리세요"); return; }
        BeforeEdit?.Invoke();
        k.Keepout = NewKeepout;
        Board.Cutouts.Add(k);
        SelectCutout(Board.Cutouts.Count - 1);
        Info?.Invoke($"{(k.Keepout ? "금지 영역" : "컷아웃")} {Board.Cutouts.Count} 추가: {k}  (계속 그리거나 Esc 로 끝)");
        BoardChanged?.Invoke();
    }

    public void SelectCutout(int? k)
    {
        SelCutout = k;
        if (k != null) { SelComps.Clear(); SelComp = null; SelTrack = null; SelText = null; SelRegion = null; SelRef = null; SelSlot = null; }
        SelectionChanged?.Invoke(); Invalidate();
    }

    public bool DeleteSelectedCutout()
    {
        if (Board == null || SelCutout is not int k || k >= Board.Cutouts.Count) return false;
        BeforeEdit?.Invoke();
        Board.Cutouts.RemoveAt(k); SelCutout = null;
        Info?.Invoke("컷아웃 지움");
        BoardChanged?.Invoke(); SelectionChanged?.Invoke(); Invalidate(); return true;
    }

    /// <summary>선택한 컷아웃을 dx, dy 만큼 (화살표)</summary>
    bool NudgeCutout(double dx, double dy)
    {
        if (SelectedCutout is not Cutout k) return false;
        if ((DateTime.Now - lastNudge).TotalSeconds > 1.5) BeforeEdit?.Invoke();
        lastNudge = DateTime.Now;
        k.Offset(dx, dy);
        Info?.Invoke($"컷아웃 {SelCutout + 1}: {k}");
        Invalidate();
        if (Nudged != null) Nudged(); else BoardChanged?.Invoke();
        return true;
    }

    /// <summary>화면 점 근처의 선택된 컷아웃 손잡이</summary>
    int HitCutoutHandle(Point p)
    {
        if (SelectedCutout is not Cutout k) return -1;
        var hs = k.Handles();
        for (int h = 0; h < hs.Count; h++) if (Math.Abs(p.X - SX(hs[h].x)) <= 6 && Math.Abs(p.Y - SY(hs[h].y)) <= 6) return h;
        return -1;
    }
    /// <summary>점이 들어 있거나 테두리 가까이 있는 컷아웃 (위에 그린 것 먼저)</summary>
    int? HitCutout(double x, double y)
    {
        if (Board == null) return null;
        double tol = 4 / scale;
        for (int i = Board.Cutouts.Count - 1; i >= 0; i--)
            if (Board.Cutouts[i].Dist(x, y) <= tol) return i;
        return null;
    }
    /// <summary>다각형 변 위 (꼭짓점 넣을 자리)</summary>
    bool OnPolygonEdge(Cutout k, double x, double y)
    {
        if (k.Shape != CutoutShape.Polygon) return false;
        double tol = 5 / scale;
        for (int i = 0, n = k.Pts.Count; i < n; i++)
        {
            var a = k.Pts[i]; var c = k.Pts[(i + 1) % n];
            if (Geom.PtSegDist(x, y, a[0], a[1], c[0], c[1]) <= tol) return true;
        }
        return false;
    }

    /// <summary>마우스 누름 — 그리기 도구·선택된 컷아웃 손잡이. 처리했으면 true</summary>
    bool CutoutMouseDown(MouseEventArgs e, double x, double y)
    {
        if (Board == null) return false;
        if (CutoutTool != CutTool.None)
        {
            if (e.Button == MouseButtons.Right)
            {
                if (!FinishCutoutPolygon()) SetCutoutTool(CutTool.None);
                rightDown = null; return true;
            }
            if (e.Button != MouseButtons.Left) return false;
            var p = CutSnap(x, y);
            if (CutoutTool == CutTool.Polygon)
            {
                bool closeHit = cutPts.Count >= 3 && Math.Abs(SX(cutPts[0].x) - e.X) <= 7 && Math.Abs(SY(cutPts[0].y) - e.Y) <= 7;
                if (closeHit || (e.Clicks >= 2 && cutPts.Count >= 3)) { FinishCutoutPolygon(); return true; }
                if (cutPts.Count == 0 || Math.Abs(cutPts[^1].x - p.x) + Math.Abs(cutPts[^1].y - p.y) > 1e-6) cutPts.Add(p);
                Info?.Invoke($"다각형 꼭짓점 {cutPts.Count}개 ({p.x:0.###}, {p.y:0.###}) — 첫 점 클릭·더블클릭·Enter 로 닫기");
            }
            else { cutPts.Clear(); cutPts.Add(p); cutDrawing = true; }
            Invalidate(); return true;
        }
        if (ManualMode || e.Button != MouseButtons.Left || Kbd.Mods.HasFlag(Keys.Shift)) return false;
        // 선택된 컷아웃의 손잡이
        if (SelectedCutout is Cutout sk)
        {
            int h = HitCutoutHandle(e.Location);
            if (h >= 0)
            {
                if (e.Clicks >= 2 && sk.Shape == CutoutShape.Polygon)
                {   // 꼭짓점 더블클릭 = 빼기 (3개는 남김)
                    if (sk.Pts.Count > 3) { BeforeEdit?.Invoke(); sk.Pts.RemoveAt(h); Info?.Invoke($"꼭짓점 뺌 — 남은 {sk.Pts.Count}개"); BoardChanged?.Invoke(); SelectionChanged?.Invoke(); }
                    else Info?.Invoke("다각형은 꼭짓점이 3개 이상이어야 합니다");
                    Invalidate(); return true;
                }
                BeforeEdit?.Invoke();
                cutDrag = h + 1; cutStart = sk.Clone(); cutSx = x; cutSy = y; cutMoved = false;
                return true;
            }
            if (e.Clicks >= 2 && OnPolygonEdge(sk, x, y))
            {   // 변 더블클릭 = 꼭짓점 넣기, 바로 끌 수 있음
                BeforeEdit?.Invoke();
                var (px, py) = CutSnap(x, y);
                int vi = sk.InsertVertex(px, py);
                cutDrag = vi + 1; cutStart = sk.Clone(); cutSx = x; cutSy = y; cutMoved = true;
                Info?.Invoke($"꼭짓점 넣음 — {sk.Pts.Count}개");
                BoardChanged?.Invoke(); SelectionChanged?.Invoke(); Invalidate(); return true;
            }
        }
        return false;
    }

    /// <summary>부품·배선이 없는 자리: 컷아웃을 고르고 끌기 시작. 처리했으면 true</summary>
    bool CutoutBodyDown(MouseEventArgs e, double x, double y)
    {
        if (HitCutout(x, y) is not int k) return false;
        SelectCutout(k);
        if (e.Clicks >= 2) return true;
        BeforeEdit?.Invoke();
        cutDrag = 0; cutStart = Board!.Cutouts[k].Clone(); cutSx = x; cutSy = y; cutMoved = false;
        return true;
    }

    bool CutoutMouseMove(MouseEventArgs e)
    {
        if (Board == null) return false;
        if (CutoutTool != CutTool.None)
        {
            if (cutPts.Count > 0)
            {
                var (mx, my) = CutSnap(WX(e.X), WY(e.Y)); var a = cutPts[^1];
                Info?.Invoke(CutoutTool switch
                {
                    CutTool.Rect when cutDrawing => $"사각형 {Math.Abs(mx - a.x):0.###} × {Math.Abs(my - a.y):0.###} mm",
                    CutTool.Circle when cutDrawing => $"원 지름 {2 * Math.Sqrt((mx - a.x) * (mx - a.x) + (my - a.y) * (my - a.y)):0.###} mm",
                    _ => $"다각형 꼭짓점 {cutPts.Count}개, 다음 점 ({mx:0.###}, {my:0.###})",
                });
            }
            Invalidate(); return true;
        }
        if (cutDrag >= 0 && SelectedCutout is Cutout k && cutStart != null)
        {
            double x = WX(e.X), y = WY(e.Y), g = CutGrid;
            if (cutDrag == 0)
            {
                double dx = Math.Round((x - cutSx) / g) * g, dy = Math.Round((y - cutSy) / g) * g;
                var n = cutStart.Clone(); n.Offset(dx, dy);
                k.X1 = n.X1; k.Y1 = n.Y1; k.X2 = n.X2; k.Y2 = n.Y2; k.X = n.X; k.Y = n.Y; k.Pts = n.Pts;
                cutMoved |= Math.Abs(dx) + Math.Abs(dy) > 1e-9;
            }
            else
            {
                var (sx, sy) = CutSnap(x, y);
                if (k.Shape == CutoutShape.Circle) { (sx, sy) = (x, y); }
                k.MoveHandle(cutStart, cutDrag - 1, sx, sy);
                if (k.Shape == CutoutShape.Circle) { k.R = Math.Max(0.1, Math.Round(k.R / (g / 2)) * (g / 2)); k.RoundAll(); }
                cutMoved = true;
            }
            Info?.Invoke($"컷아웃 {SelCutout + 1}: {k}");
            Invalidate(); return true;
        }
        return false;
    }

    /// <summary>선택된 컷아웃 손잡이 위면 손 모양 커서</summary>
    bool CutoutHover(Point p)
    {
        if (SelectedCutout == null) return false;
        if (HitCutoutHandle(p) >= 0) { if (Cursor != Cursors.Hand) Cursor = Cursors.Hand; return true; }
        if (Cursor == Cursors.Hand) Cursor = Cursors.Cross;
        return false;
    }

    bool CutoutMouseUp(MouseEventArgs e)
    {
        if (Board == null) return false;
        if (CutoutTool is CutTool.Rect or CutTool.Circle && cutDrawing && e.Button == MouseButtons.Left)
        {
            cutDrawing = false;
            var a = cutPts.Count > 0 ? cutPts[0] : CutSnap(WX(e.X), WY(e.Y));
            var b = CutSnap(WX(e.X), WY(e.Y));
            cutPts.Clear();
            if (CutoutTool == CutTool.Rect) AddCutout(Cutout.Rect(a.x, a.y, b.x, b.y));
            else
            {
                double r = Math.Sqrt((b.x - a.x) * (b.x - a.x) + (b.y - a.y) * (b.y - a.y));
                AddCutout(Cutout.Circle(a.x, a.y, r));
            }
            Invalidate(); return true;
        }
        if (cutDrag >= 0)
        {
            cutDrag = -1; cutStart = null;
            if (cutMoved) BoardChanged?.Invoke(); else CancelEdit?.Invoke();
            SelectionChanged?.Invoke(); Invalidate(); return true;
        }
        return CutoutTool != CutTool.None && e.Button != MouseButtons.Middle;
    }

    static GraphicsPath CutPath(Cutout k, Func<double, float> sx, Func<double, float> sy)
    {
        var gp = new GraphicsPath();
        if (k.Shape == CutoutShape.Circle) { float x1 = sx(k.X - k.R), y1 = sy(k.Y - k.R), x2 = sx(k.X + k.R), y2 = sy(k.Y + k.R); gp.AddEllipse(x1, y1, x2 - x1, y2 - y1); }
        else
        {
            var pts = k.Outline().Select(p => new PointF(sx(p.x), sy(p.y))).ToArray();
            if (pts.Length >= 2) gp.AddPolygon(pts);
        }
        return gp;
    }

    /// <summary>보드 바탕 위: 컷아웃 자리를 배경색으로 (구멍)</summary>
    void PaintCutoutHoles(Graphics gr)
    {
        if (Board == null || Board.Cutouts.Count == 0) return;
        using var bg = new SolidBrush(CBg);
        foreach (var k in Board.Cutouts) { if (k.Keepout) continue; using var gp = CutPath(k, SX, SY); gr.FillPath(bg, gp); }
    }

    /// <summary>맨 위: 컷아웃 윤곽·선택 손잡이·그리는 중인 모양</summary>
    void PaintCutoutOverlay(Graphics gr)
    {
        if (Board == null) return;
        using var dim = new SolidBrush(A(CBg, 0.78f));   // 안에 남은 동박·배선(다시 채우기 전)은 흐리게만 보임
        for (int i = 0; i < Board.Cutouts.Count; i++)
        {
            var k = Board.Cutouts[i]; bool sel = i == SelCutout;
            using var gp = CutPath(k, SX, SY);
            if (k.Keepout)
            {
                // 금지 영역: 구멍이 아니므로 흐리게 덮지 않고 자홍 점선 + 십자 빗금
                using (var ep = new Pen(sel ? CSel : CKeep, sel ? 2f : 1.5f) { DashStyle = DashStyle.Dash }) gr.DrawPath(ep, gp);
                using (var hp = new HatchBrush(HatchStyle.DiagonalCross, Color.FromArgb(sel ? 90 : 55, sel ? CSel : CKeep), Color.Transparent)) gr.FillPath(hp, gp);
                var kb = k.Bounds();
                using var kf = new Font("Malgun Gothic", 8f); using var kbr = new SolidBrush(sel ? CSel : CKeep);
                gr.DrawString("동박 금지", kf, kbr, SX(kb.X1) + 2, SY(kb.Y1) + 2);
            }
            else
            {
                gr.FillPath(dim, gp);
                using (var ep = new Pen(sel ? CSel : CEdge, sel ? 2f : 1.5f)) gr.DrawPath(ep, gp);
                using (var hp = new HatchBrush(HatchStyle.WideDownwardDiagonal, Color.FromArgb(sel ? 90 : 45, sel ? CSel : CEdge), Color.Transparent)) gr.FillPath(hp, gp);
            }
            if (sel)
            {
                using var hb = new SolidBrush(CSel); using var hpn = new Pen(Color.Black);
                foreach (var (hx, hy) in k.Handles()) { float px = SX(hx), py = SY(hy); gr.FillRectangle(hb, px - 4, py - 4, 8, 8); gr.DrawRectangle(hpn, px - 4, py - 4, 8, 8); }
            }
        }
        if (CutoutTool == CutTool.None || cutPts.Count == 0) return;
        var (mx, my) = CutSnap(WX(mouse.X), WY(mouse.Y));
        using var pp = new Pen(CCut, 1.5f) { DashStyle = DashStyle.Dash };
        var a = cutPts[0];
        if (CutoutTool == CutTool.Rect && cutDrawing)
        {
            float x1 = SX(Math.Min(a.x, mx)), y1 = SY(Math.Min(a.y, my)), x2 = SX(Math.Max(a.x, mx)), y2 = SY(Math.Max(a.y, my));
            gr.DrawRectangle(pp, x1, y1, x2 - x1, y2 - y1);
        }
        else if (CutoutTool == CutTool.Circle && cutDrawing)
        {
            double r = Math.Sqrt((mx - a.x) * (mx - a.x) + (my - a.y) * (my - a.y));
            gr.DrawEllipse(pp, SX(a.x - r), SY(a.y - r), (float)(2 * r * scale), (float)(2 * r * scale));
            gr.DrawLine(pp, SX(a.x), SY(a.y), SX(mx), SY(my));
        }
        else if (CutoutTool == CutTool.Polygon)
        {
            var pts = cutPts.Select(p => new PointF(SX(p.x), SY(p.y))).Concat(new[] { new PointF(SX(mx), SY(my)) }).ToArray();
            if (pts.Length >= 2) gr.DrawLines(pp, pts);
            using var cp = new Pen(Color.FromArgb(110, CCut), 1f) { DashStyle = DashStyle.Dot };
            if (pts.Length >= 3) gr.DrawLine(cp, pts[^1], pts[0]);
            using var vb = new SolidBrush(CCut);
            foreach (var p in cutPts) gr.FillRectangle(vb, SX(p.x) - 3, SY(p.y) - 3, 6, 6);
            if (cutPts.Count >= 3) using (var fp = new Pen(CCut, 1.5f)) gr.DrawEllipse(fp, SX(a.x) - 7, SY(a.y) - 7, 14, 14);   // 닫기 자리
        }
    }
}
