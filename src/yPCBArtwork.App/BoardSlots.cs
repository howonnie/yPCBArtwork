// yPCBArtwork - 슬롯홀 그리기·고치기 (BoardView 일부)
//  그리기 (O): 한쪽 끝 중심을 누르고 다른 쪽 끝 중심까지 끌기. 끌지 않고 클릭 = 둥근 구멍
//  폭·도금·링 폭은 SlotW / SlotPlated / SlotRing (오른쪽 패널에서 정함)
//  고치기: 눌러 고르고 끌어 옮기기, 두 끝 손잡이 끌기 = 길이·방향, + / - = 폭 0.1mm, 화살표, Del
//  격자: 이동 한 칸(MoveStep), Ctrl = 0.05mm
using YPcb.Core;

namespace YPcb.App;

public partial class BoardView
{
    /// <summary>슬롯홀 그리기 중</summary>
    public bool SlotTool { get; private set; }
    /// <summary>새로 그릴 슬롯의 폭·도금·링 폭</summary>
    public static double SlotW = 1.0, SlotRing = 0.3;
    public static bool SlotPlated;
    public int? SelSlot;
    public SlotHole? SelectedSlot => Board != null && SelSlot is int k && k >= 0 && k < Board.Slots.Count ? Board.Slots[k] : null;
    (double x, double y)? slotA;
    int slotDrag = -1;   // 0 = 이동, 1 = 끝1, 2 = 끝2
    SlotHole? slotStart; double slotSx, slotSy; bool slotMoved;
    static readonly Color CSlotHole = Color.FromArgb(20, 22, 26), CSlotNpth = Color.FromArgb(150, 220, 255);

    public void SetSlotTool(bool on)
    {
        if (Board == null) on = false;
        if (on) { if (ManualMode) SetManualMode(false); SetMeasureMode(false); CancelPlaceText(); if (CutoutTool != CutTool.None) SetCutoutTool(CutTool.None); }
        SlotTool = on; slotA = null;
        Info?.Invoke(on ? $"슬롯홀: 한쪽 끝 중심을 누르고 다른 쪽 끝까지 끄세요 (클릭만 = 둥근 구멍). 폭 {SlotW:0.###}mm, {(SlotPlated ? "도금" : "비도금")}. Ctrl = 0.05mm 격자, 오른쪽 클릭·Esc = 끝" : "슬롯홀 그리기 끝");
        SelectionChanged?.Invoke(); Invalidate();
    }

    public void SelectSlot(int? k)
    {
        SelSlot = k;
        if (k != null) { SelComps.Clear(); SelComp = null; SelTrack = null; SelText = null; SelRegion = null; SelRef = null; SelCutout = null; }
        SelectionChanged?.Invoke(); Invalidate();
    }

    public bool DeleteSelectedSlot()
    {
        if (Board == null || SelSlot is not int k || k >= Board.Slots.Count) return false;
        BeforeEdit?.Invoke();
        Board.Slots.RemoveAt(k); SelSlot = null;
        Info?.Invoke("슬롯홀 지움");
        BoardChanged?.Invoke(); SelectionChanged?.Invoke(); Invalidate(); return true;
    }

    /// <summary>고른 슬롯 폭 바꾸기 (+/-)</summary>
    public bool ResizeSelectedSlot(double dw)
    {
        if (SelectedSlot is not SlotHole s) return false;
        if ((DateTime.Now - lastNudge).TotalSeconds > 1.5) BeforeEdit?.Invoke();
        lastNudge = DateTime.Now;
        s.W = Math.Round(Math.Clamp(s.W + dw, 0.1, 20), 3);
        Info?.Invoke($"슬롯홀 {SelSlot + 1}: {s}");
        Invalidate();
        if (Nudged != null) Nudged(); else BoardChanged?.Invoke();
        return true;
    }

    bool NudgeSlot(double dx, double dy)
    {
        if (SelectedSlot is not SlotHole s) return false;
        if ((DateTime.Now - lastNudge).TotalSeconds > 1.5) BeforeEdit?.Invoke();
        lastNudge = DateTime.Now;
        s.Offset(dx, dy);
        Info?.Invoke($"슬롯홀 {SelSlot + 1}: {s}");
        Invalidate();
        if (Nudged != null) Nudged(); else BoardChanged?.Invoke();
        return true;
    }

    int HitSlotHandle(Point p)
    {
        if (SelectedSlot is not SlotHole s) return -1;
        if (Math.Abs(p.X - SX(s.X2)) <= 6 && Math.Abs(p.Y - SY(s.Y2)) <= 6 && !s.IsRound) return 2;
        if (Math.Abs(p.X - SX(s.X1)) <= 6 && Math.Abs(p.Y - SY(s.Y1)) <= 6 && !s.IsRound) return 1;
        return -1;
    }
    int? HitSlot(double x, double y)
    {
        if (Board == null) return null;
        double tol = 3 / scale;
        for (int i = Board.Slots.Count - 1; i >= 0; i--) if (Board.Slots[i].OuterDist(x, y) <= tol) return i;
        return null;
    }

    bool SlotMouseDown(MouseEventArgs e, double x, double y)
    {
        if (Board == null) return false;
        if (SlotTool)
        {
            if (e.Button == MouseButtons.Right) { SetSlotTool(false); rightDown = null; return true; }
            if (e.Button != MouseButtons.Left) return false;
            slotA = CutSnap(x, y); Invalidate(); return true;
        }
        if (ManualMode || e.Button != MouseButtons.Left || Kbd.Mods.HasFlag(Keys.Shift)) return false;
        if (SelectedSlot is SlotHole ss && HitSlotHandle(e.Location) is int h and > 0)
        {
            BeforeEdit?.Invoke();
            slotDrag = h; slotStart = ss.Clone(); slotSx = x; slotSy = y; slotMoved = false;
            return true;
        }
        return false;
    }

    /// <summary>부품·배선 없는 자리의 슬롯: 고르고 끌기</summary>
    bool SlotBodyDown(MouseEventArgs e, double x, double y)
    {
        if (HitSlot(x, y) is not int k) return false;
        SelectSlot(k);
        BeforeEdit?.Invoke();
        slotDrag = 0; slotStart = Board!.Slots[k].Clone(); slotSx = x; slotSy = y; slotMoved = false;
        return true;
    }

    bool SlotMouseMove(MouseEventArgs e)
    {
        if (Board == null) return false;
        if (SlotTool)
        {
            if (slotA is { } a)
            {
                var (mx, my) = CutSnap(WX(e.X), WY(e.Y));
                double span = Math.Sqrt((mx - a.x) * (mx - a.x) + (my - a.y) * (my - a.y));
                Info?.Invoke(span < 1e-6 ? $"둥근 구멍 ⌀{SlotW:0.###}" : $"슬롯 {SlotW:0.###} × {span + SlotW:0.###} mm, {Math.Atan2(my - a.y, mx - a.x) * 180 / Math.PI:0.#}°");
            }
            Invalidate(); return true;
        }
        if (slotDrag >= 0 && SelectedSlot is SlotHole s && slotStart != null)
        {
            double x = WX(e.X), y = WY(e.Y), g = CutGrid;
            if (slotDrag == 0)
            {
                double dx = Math.Round((x - slotSx) / g) * g, dy = Math.Round((y - slotSy) / g) * g;
                s.X1 = slotStart.X1; s.Y1 = slotStart.Y1; s.X2 = slotStart.X2; s.Y2 = slotStart.Y2; s.Offset(dx, dy);
                slotMoved |= Math.Abs(dx) + Math.Abs(dy) > 1e-9;
            }
            else
            {
                var (sx, sy) = CutSnap(x, y);
                if (slotDrag == 1) { s.X1 = sx; s.Y1 = sy; } else { s.X2 = sx; s.Y2 = sy; }
                s.RoundAll(); slotMoved = true;
            }
            Info?.Invoke($"슬롯홀 {SelSlot + 1}: {s}");
            Invalidate(); return true;
        }
        return false;
    }

    bool SlotHover(Point p)
    {
        if (SelectedSlot == null) return false;
        if (HitSlotHandle(p) > 0) { if (Cursor != Cursors.Hand) Cursor = Cursors.Hand; return true; }
        if (Cursor == Cursors.Hand) Cursor = Cursors.Cross;
        return false;
    }

    bool SlotMouseUp(MouseEventArgs e)
    {
        if (Board == null) return false;
        if (SlotTool && slotA is { } a && e.Button == MouseButtons.Left)
        {
            var b = CutSnap(WX(e.X), WY(e.Y));
            slotA = null;
            var s = SlotHole.Make(a.x, a.y, b.x, b.y, SlotW, SlotPlated, SlotRing);
            BeforeEdit?.Invoke();
            Board.Slots.Add(s);
            SelectSlot(Board.Slots.Count - 1);
            Info?.Invoke($"슬롯홀 {Board.Slots.Count} 추가: {s}  (계속 그리거나 Esc 로 끝)");
            BoardChanged?.Invoke(); Invalidate(); return true;
        }
        if (slotDrag >= 0)
        {
            slotDrag = -1; slotStart = null;
            if (slotMoved) BoardChanged?.Invoke(); else CancelEdit?.Invoke();
            SelectionChanged?.Invoke(); Invalidate(); return true;
        }
        return SlotTool && e.Button != MouseButtons.Middle;
    }

    void DrawSlotShape(Graphics gr, SlotHole s, Color ring, Color hole)
    {
        using (var rp = new Pen(ring, Math.Max(1f, (float)(2 * s.OuterR * scale))) { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round })
            gr.DrawLine(rp, SX(s.X1), SY(s.Y1), SX(s.X2) + (s.IsRound ? 0.01f : 0), SY(s.Y2));
        if (s.Plated)
            using (var hp = new Pen(hole, Math.Max(1f, (float)(s.W * scale))) { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round })
                gr.DrawLine(hp, SX(s.X1), SY(s.Y1), SX(s.X2) + (s.IsRound ? 0.01f : 0), SY(s.Y2));
    }

    /// <summary>슬롯홀 그리기 (부품 위): 도금 = 회색 링 + 검은 구멍, 비도금 = 검은 구멍 + 하늘색 테두리</summary>
    void PaintSlots(Graphics gr)
    {
        if (Board == null) return;
        for (int i = 0; i < Board.Slots.Count; i++)
        {
            var s = Board.Slots[i]; bool sel = i == SelSlot;
            if (s.Plated) DrawSlotShape(gr, s, sel ? CSel : CPadTH, CSlotHole);
            else
            {
                var o = s.Clone(); o.Plated = true; o.Ring = 1.2 / scale;   // 구멍 둘레 얇은 테두리 (화면 1px 쯤)
                DrawSlotShape(gr, o, sel ? CSel : CSlotNpth, CSlotHole);
            }
            if (sel && !s.IsRound)
            {
                using var hb = new SolidBrush(CSel); using var hpn = new Pen(Color.Black);
                foreach (var (hx, hy) in new[] { (s.X1, s.Y1), (s.X2, s.Y2) }) { float px = SX(hx), py = SY(hy); gr.FillRectangle(hb, px - 4, py - 4, 8, 8); gr.DrawRectangle(hpn, px - 4, py - 4, 8, 8); }
            }
        }
        if (SlotTool && slotA is { } a)
        {
            var (mx, my) = CutSnap(WX(mouse.X), WY(mouse.Y));
            var p = SlotHole.Make(a.x, a.y, mx, my, SlotW, SlotPlated, SlotRing);
            DrawSlotShape(gr, p, Color.FromArgb(150, CCut), Color.FromArgb(150, CSlotHole));
        }
    }
}
