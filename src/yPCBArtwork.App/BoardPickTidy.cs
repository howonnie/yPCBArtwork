// yPCBArtwork - 화면: 비아 고르기·지우기, 핀 고르기(강조), 배선 다듬기(F11), 확대/축소 버튼
using System.Drawing.Drawing2D;
using YPcb.Core;

namespace YPcb.App;

public partial class BoardView
{
    // ---------- 비아 ----------
    /// <summary>고른 비아 (클릭으로 고르고 Del 로 지움)</summary>
    public Via? SelVia;

    Via? HitVia(double x, double y)
    {
        if (Board == null || !(ShowTop || ShowBot)) return null;
        double tol = 3 / scale;
        Via? best = null; double bd = double.MaxValue;
        foreach (var v in Board.Vias)
        {
            double d = Math.Sqrt((v.X - x) * (v.X - x) + (v.Y - y) * (v.Y - y));
            if (d <= v.D / 2 + tol && d < bd) { bd = d; best = v; }
        }
        return best;
    }

    public bool DeleteSelectedVia()
    {
        if (Board == null || SelVia == null || !Board.Vias.Contains(SelVia)) return false;
        BeforeEdit?.Invoke();
        var v = SelVia;
        Board.Vias.Remove(v); SelVia = null;
        Info?.Invoke($"비아 삭제 ({Board.NetName(v.Net)}, X {v.X:0.###} Y {v.Y:0.###}) — 끊어진 연결은 노란 선으로 보입니다. Ctrl+Z 되돌리기");
        BoardChanged?.Invoke(); SelectionChanged?.Invoke(); Invalidate();
        return true;
    }

    /// <summary>고른 비아 둘레: 흰 고리 + 넷 이름</summary>
    void DrawSelVia(Graphics gr)
    {
        if (Board == null || SelVia is not Via v || !Board.Vias.Contains(v)) return;
        float r = (float)(v.D * scale / 2) + 4;
        using var p = new Pen(Color.White, 2.5f);
        gr.DrawEllipse(p, SX(v.X) - r, SY(v.Y) - r, 2 * r, 2 * r);
        using var p2 = new Pen(CSel, 1.2f) { DashStyle = DashStyle.Dot };
        gr.DrawEllipse(p2, SX(v.X) - r - 4, SY(v.Y) - r - 4, 2 * r + 8, 2 * r + 8);
        TextRenderer.DrawText(gr, $"비아 {Board.NetName(v.Net)}  (Del 지우기)", Font, new Point((int)(SX(v.X) + r + 6), (int)(SY(v.Y) - 8)), Color.White);
    }

    // ---------- 핀 ----------
    /// <summary>고른 핀 (부품 번호, 패드 번호). 부품의 패드를 누르면 그 부품과 함께 골라짐</summary>
    public (int comp, int pad)? SelPin;

    /// <summary>부품 ci 의 패드 중 (x, y) 에 있는 것</summary>
    PadWorld? PadOf(int ci, double x, double y)
    {
        var c = Board!.Components[ci];
        for (int i = 0; i < c.Fp.Pads.Count; i++)
        {
            var p = Board.PadWorld(ci, i);
            if (Geom.PadSegDist(p, x, y, x, y) <= 0) return p;
        }
        return null;
    }

    public PadWorld? SelectedPin()
    {
        if (Board == null || SelPin is not (int c, int i) || c >= Board.Components.Count || i >= Board.Components[c].Fp.Pads.Count) return null;
        return Board.PadWorld(c, i);
    }

    /// <summary>핀을 골랐을 때 다른 패드를 얼마나 흐리게 (같은 넷 핀은 그대로)</summary>
    float PinDim(PadWorld p)
    {
        if (SelPin is not (int c, int i)) return 1f;
        if (p.CompIndex == c && p.Idx == i) return 1f;
        var sp = SelectedPin();
        if (sp != null && sp.Net != 0 && p.Net == sp.Net) return 1f;
        return 0.45f;
    }

    /// <summary>고른 핀: 밝게 다시 칠하고 흰 테두리, 같은 넷 핀은 가는 흰 테두리, 옆에 핀 이름·넷</summary>
    void DrawSelPin(Graphics gr)
    {
        if (Board == null || SelectedPin() is not PadWorld p) return;
        foreach (var q in Board.AllPads())
        {
            if (q.Net == 0 || q.Net != p.Net || (q.CompIndex == p.CompIndex && q.Idx == p.Idx)) continue;
            float qw = (float)(q.W * scale) + 4, qh = (float)(q.H * scale) + 4;
            using var qp = new Pen(Color.FromArgb(210, 255, 255, 255), 1.3f) { DashStyle = DashStyle.Dash };
            gr.DrawRectangle(qp, SX(q.X) - qw / 2, SY(q.Y) - qh / 2, qw, qh);
        }
        Color baseC = p.Smd ? (p.Side == 1 ? CBot : CTop) : CPadTH;
        FillPad(gr, p, ControlPaint.Light(baseC, 0.7f));
        if (!p.Smd && p.Drill > 0) { float rd = (float)(p.Drill * scale / 2); using var hb = new SolidBrush(CBg); gr.FillEllipse(hb, SX(p.X) - rd, SY(p.Y) - rd, 2 * rd, 2 * rd); }
        float w = (float)(p.W * scale) + 6, h = (float)(p.H * scale) + 6;
        using (var op = new Pen(Color.White, 2.5f)) gr.DrawRectangle(op, SX(p.X) - w / 2, SY(p.Y) - h / 2, w, h);
        string pin = PinSwap.PinOfPad(p.Comp, p.Idx);
        string label = $"{p.Comp.Ref}.{pin}" + (pin != p.Name ? $" (패드 {p.Name})" : "") + $"  {Board.NetName(p.Net)}";
        var sz = TextRenderer.MeasureText(label, Font);
        var at = new Point((int)(SX(p.X) + w / 2 + 6), (int)(SY(p.Y) - sz.Height / 2));
        using (var bg = new SolidBrush(Color.FromArgb(200, 20, 24, 30))) gr.FillRectangle(bg, at.X - 3, at.Y - 1, sz.Width + 6, sz.Height + 2);
        TextRenderer.DrawText(gr, label, Font, at, Color.White);
    }

    // ---------- 확대 / 축소 (도구 막대·+/- 키) ----------
    public void ZoomBy(double f)
    {
        if (Board == null) return;
        double cx = Width / 2.0, cy = Height / 2.0, x = WX(cx), y = WY(cy);
        scale = Math.Clamp(scale * f, 1, 300);
        ox = cx - x * scale; oy = cy - y * scale; Invalidate();
    }

    // ---------- 다듬기 (F11) ----------
    /// <summary>다듬을 구역을 끌어서 고르는 중</summary>
    public bool TidyBoxMode { get; private set; }
    public event Action<string>? Tidied;
    public void SetTidyBox(bool on)
    {
        if (on && (ManualMode || Board == null)) return;
        TidyBoxMode = on;
        Cursor = on ? Cursors.SizeAll : Cursors.Cross;
        Info?.Invoke(on ? "다듬기: 다듬을 구역을 왼쪽 버튼으로 끌어서 고르세요 (구역에 걸친 배선·비아). Esc 취소" : "다듬기 끝");
        Invalidate();
    }

    /// <summary>
    /// 고른 배선을 다듬음. 선분 하나만 골랐으면 그 핀 to 핀 구간을, E 로 넓혔으면 넓힌 만큼, 비아만 골랐으면 그 비아만.
    /// 아무것도 안 골랐으면 false (구역 고르기로 넘어감)
    /// </summary>
    public bool TidySelected()
    {
        if (Board == null) return false;
        List<Track> ts; List<Via> vs;
        if (SelTrack != null)
        {
            var s = TrackSelLevel == 0 ? TrackEdit.PinToPin(Board, SelTrack) : SelectedSpan()!;
            ts = s.Tracks; vs = s.Vias;
        }
        else if (SelVia != null) { ts = new(); vs = new() { SelVia }; }
        else return false;
        RunTidy(ts, vs);
        return true;
    }

    public void TidyAll()
    {
        if (Board == null) return;
        RunTidy(Board.Tracks.ToList(), Board.Vias.ToList());
    }

    void TidyBox(double x1, double y1, double x2, double y2)
    {
        var ts = Board!.Tracks.Where(t => SegHitsRect(t.X1, t.Y1, t.X2, t.Y2, x1, y1, x2, y2)).ToList();
        var vs = Board.Vias.Where(v => v.X >= x1 && v.X <= x2 && v.Y >= y1 && v.Y <= y2).ToList();
        if (ts.Count == 0 && vs.Count == 0) { Info?.Invoke("다듬기: 고른 구역에 배선이 없습니다"); return; }
        RunTidy(ts, vs);
    }

    void RunTidy(List<Track> ts, List<Via> vs)
    {
        BeforeEdit?.Invoke();
        var r = TrackTidy.Tidy(Board!, ts, vs);
        if (!r.Changed) { CancelEdit?.Invoke(); Tidied?.Invoke(r.Summary()); return; }
        // 다듬은 배선을 계속 골라 둠 (바로 이어서 E·T·K·Del 등)
        SelVia = null; SelPin = null;
        selSet.Clear(); selVias.Clear();
        if (r.Tracks.Count > 0)
        {
            SelTrack = r.Tracks[0]; selAnchor = SelTrack; selLevel = 1;
            selSpan = new TrackEdit.Span { Tracks = r.Tracks.ToList() };
            foreach (var t in r.Tracks) selSet.Add(t);
        }
        else { SelTrack = null; selAnchor = null; selSpan = null; }
        BoardChanged?.Invoke(); SelectionChanged?.Invoke(); Invalidate();
        Tidied?.Invoke(r.Summary() + " (Ctrl+Z 되돌리기)");
    }

    static bool SegHitsRect(double ax, double ay, double bx, double by, double x1, double y1, double x2, double y2)
    {
        bool In(double x, double y) => x >= x1 && x <= x2 && y >= y1 && y <= y2;
        if (In(ax, ay) || In(bx, by)) return true;
        const double e = 1e-9;
        return Geom.SegSegDist(ax, ay, bx, by, x1, y1, x2, y1) < e || Geom.SegSegDist(ax, ay, bx, by, x2, y1, x2, y2) < e
            || Geom.SegSegDist(ax, ay, bx, by, x2, y2, x1, y2) < e || Geom.SegSegDist(ax, ay, bx, by, x1, y2, x1, y1) < e;
    }

    /// <summary>다듬기 구역 상자 (주황 점선)</summary>
    void DrawTidyBox(Graphics gr)
    {
        if (!TidyBoxMode) return;
        TextRenderer.DrawText(gr, "다듬기: 구역을 끌어서 고르세요 (Esc 취소)", Font, new Point(10, 8), Color.FromArgb(255, 190, 80));
        if (boxStart is not Point bs) return;
        var r = new Rectangle(Math.Min(bs.X, mouse.X), Math.Min(bs.Y, mouse.Y), Math.Abs(mouse.X - bs.X), Math.Abs(mouse.Y - bs.Y));
        using (var bf = new SolidBrush(Color.FromArgb(35, 255, 170, 40))) gr.FillRectangle(bf, r);
        using var bp = new Pen(Color.FromArgb(255, 170, 40), 1.5f) { DashStyle = DashStyle.Dash };
        gr.DrawRectangle(bp, r);
    }
}
