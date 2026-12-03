// yPCBArtwork - 보드 캔버스 (렌더링 + 마우스 편집 + 수동배선)
using System.Drawing.Drawing2D;
using YPcb.Core;

namespace YPcb.App;

public partial class BoardView : Control
{
    Board? board_;
    // 디자이너가 저장할 속성이 아님 (.NET 9 이상 WinForms 분석기 WFO1000 대비: 표시 안 함으로 명시)
    [System.ComponentModel.Browsable(false)]
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Board? Board { get => board_; set { if (!ReferenceEquals(board_, value)) { SelSlot = null; slotA = null; slotDrag = -1; SlotTool = false; SelCutout = null; cutPts.Clear(); cutDrag = -1; CutoutTool = CutTool.None; SelRegion = null; SelText = null; pendingText = null; measA = measB = null; } board_ = value; } }
    public ConnResult? Rats;
    public List<DrcError> DrcErrors = new();
    /// <summary>부품을 고르면 연결된 선·부품만 밝게 (나머지는 어둡게)</summary>
    public bool ShowConnHi = true;
    /// <summary>ShowTop: TOP 배선·동박 (스루홀 패드의 TOP 면 포함), ShowTopSmd: TOP SMD 패드</summary>
    public bool ShowTopSmd = true;
    /// <summary>배치 영역 (Board.Regions) 표시. 이름표·테두리를 눌러 고르고, 끌면 묶인 부품과 함께 이동, 손잡이로 크기 조절</summary>
    public bool ShowGroupRegions = true;
    /// <summary>선택된 배치 영역 (Board.Regions 인덱스)</summary>
    public int? SelRegion;
    public PlaceRegion? SelectedRegion => Board != null && SelRegion is int k && k >= 0 && k < Board.Regions.Count ? Board.Regions[k] : null;
    // 영역 끌기: 0 = 이동, 1~8 = 손잡이 (크기 조절)
    int regionMode = -1; bool regionMoved; double regionSx, regionSy; RectD regionStart;
    Dictionary<int, (double x, double y)> regionParts = new();
    static readonly Color[] RegionCols = { Color.FromArgb(230, 120, 255), Color.FromArgb(255, 200, 60), Color.FromArgb(90, 220, 255), Color.FromArgb(120, 255, 120), Color.FromArgb(255, 130, 130), Color.FromArgb(200, 200, 200) };
    static readonly Font RegionFont = new("Malgun Gothic", 10, FontStyle.Bold);
    string RegionLabel(PlaceRegion r) => $"{r.Name} ({r.Refs.Count})";
    RectangleF RegionLabelRect(PlaceRegion r)
    {
        var sz = TextRenderer.MeasureText(RegionLabel(r), RegionFont);
        return new RectangleF(SX(r.X1) + 2, SY(r.Y1) + 1, sz.Width + 2, sz.Height + 1);
    }
    // 손잡이 1~8: 왼위, 위, 오른위, 오른, 오른아래, 아래, 왼아래, 왼
    PointF[] RegionHandles(PlaceRegion r)
    {
        float x1 = SX(r.X1), x2 = SX(r.X2), y1 = SY(r.Y1), y2 = SY(r.Y2), xm = (x1 + x2) / 2, ym = (y1 + y2) / 2;
        return new[] { new PointF(x1, y1), new(xm, y1), new(x2, y1), new(x2, ym), new(x2, y2), new(xm, y2), new(x1, y2), new(x1, ym) };
    }
    /// <summary>화면 점에서 영역 찾기: (영역, 모드) 모드 0 = 이름표·테두리 (이동), 1~8 = 선택된 영역의 손잡이</summary>
    (int k, int mode)? HitRegion(Point p)
    {
        if (Board == null || !ShowGroupRegions || Board.Regions.Count == 0) return null;
        if (SelectedRegion is PlaceRegion sr)
        {
            var hs = RegionHandles(sr);
            for (int h = 0; h < hs.Length; h++) if (Math.Abs(p.X - hs[h].X) <= 6 && Math.Abs(p.Y - hs[h].Y) <= 6) return (SelRegion!.Value, h + 1);
        }
        for (int k = Board.Regions.Count - 1; k >= 0; k--)
            if (RegionLabelRect(Board.Regions[k]).Contains(p)) return (k, 0);
        for (int k = Board.Regions.Count - 1; k >= 0; k--)
        {
            var r = Board.Regions[k];
            float x1 = SX(r.X1), x2 = SX(r.X2), y1 = SY(r.Y1), y2 = SY(r.Y2);
            bool inX = p.X >= x1 - 4 && p.X <= x2 + 4, inY = p.Y >= y1 - 4 && p.Y <= y2 + 4;
            if ((inY && (Math.Abs(p.X - x1) <= 4 || Math.Abs(p.X - x2) <= 4)) || (inX && (Math.Abs(p.Y - y1) <= 4 || Math.Abs(p.Y - y2) <= 4))) return (k, 0);
        }
        return null;
    }
    public void SelectRegion(int? k) { SelRegion = k; if (k != null) { SelComps.Clear(); SelComp = null; SelTrack = null; SelText = null; SelCutout = null; SelSlot = null; } SelectionChanged?.Invoke(); Invalidate(); }

    // ---------- 거리 재기 (M) ----------
    /// <summary>거리 재기: 두 점을 차례로 클릭. 핀(패드)·비아를 누르면 그 중심, 트랙 끝 근처면 끝점, 아니면 누른 자리</summary>
    public bool MeasureMode { get; private set; }
    public event Action<string>? Measured;
    (double x, double y, PadWorld? pad, string what)? measA, measB;
    public void SetMeasureMode(bool on)
    {
        if (on && ManualMode) return;
        MeasureMode = on; measA = measB = null;
        Info?.Invoke(on ? "거리 재기: 첫 점(핀·비아·트랙 끝 또는 아무 곳)을 클릭하세요. 오른쪽 클릭·Esc·M 으로 끝" : "거리 재기 끝");
        Invalidate();
    }
    (double x, double y, PadWorld? pad, string what) MeasureSnap(double x, double y)
    {
        var b = Board!;
        if (HitPad(x, y) is PadWorld p) return (p.X, p.Y, p, $"{p.Comp.Ref}.{p.Name}");
        foreach (var v in b.Vias) if (Math.Abs(v.X - x) <= v.D / 2 && Math.Abs(v.Y - y) <= v.D / 2 && (v.X - x) * (v.X - x) + (v.Y - y) * (v.Y - y) <= v.D * v.D / 4) return (v.X, v.Y, null, "비아");
        double tol = 6 / scale;
        foreach (var t in b.Tracks)
            foreach (var (ex, ey) in new[] { (t.X1, t.Y1), (t.X2, t.Y2) })
                if (Math.Abs(ex - x) <= tol && Math.Abs(ey - y) <= tol) return (ex, ey, null, "트랙 끝");
        return (Math.Round(x, 3), Math.Round(y, 3), null, "점");
    }
    static string Mm(double v) => v.ToString("0.###");
    string MeasureText((double x, double y, PadWorld? pad, string what) a, (double x, double y, PadWorld? pad, string what) c)
    {
        double dx = c.x - a.x, dy = c.y - a.y, l = Math.Sqrt(dx * dx + dy * dy);
        string s = $"{a.what} → {c.what}:  거리 {Mm(l)} mm ({Mm(l / 0.0254)} mil)   가로 {Mm(Math.Abs(dx))}  세로 {Mm(Math.Abs(dy))} mm";
        if (a.pad != null && c.pad != null && !ReferenceEquals(a.pad, c.pad)) s += $"   패드 사이 간격(동박 끝~끝) {Mm(Geom.PadPadGap(a.pad, c.pad))} mm";
        return s;
    }
    /// <summary>마지막으로 잰 결과 (오른쪽 패널 표시용)</summary>
    public string? LastMeasure;

    // ---------- 실크 글자 ----------
    /// <summary>선택된 실크 글자 (Board.Texts 인덱스)</summary>
    public int? SelText;
    public SilkText? SelectedText => Board != null && SelText is int k && k >= 0 && k < Board.Texts.Count ? Board.Texts[k] : null;
    SilkText? pendingText;
    int? textDrag; double textOffX, textOffY; bool textMoved;
    /// <summary>실크 글자를 더블클릭 (고치기 창)</summary>
    public event Action? TextDoubleClicked;
    /// <summary>다음 클릭한 자리에 글자를 놓음</summary>
    public void BeginPlaceText(SilkText t) { pendingText = t; SetMeasureMode(false); Info?.Invoke($"'{t.Text}' — 놓을 자리를 클릭하세요 (Esc 취소)"); Invalidate(); }
    public bool CancelPlaceText() { if (pendingText == null) return false; pendingText = null; Info?.Invoke("글자 넣기 취소"); Invalidate(); return true; }
    bool ShowSilk => ShowSilkTop || ShowSilkBot;
    /// <summary>그 면의 실크를 보이는가 (bottom = BOTTOM 실크)</summary>
    bool SilkOn(bool bottom) => bottom ? ShowSilkBot : ShowSilkTop;
    int? HitText(double x, double y)
    {
        if (Board == null || !ShowSilk) return null;
        double tol = 3 / scale;
        for (int i = Board.Texts.Count - 1; i >= 0; i--)
        {
            if (!SilkOn(Board.Texts[i].Bottom)) continue;
            var r = RefText.Rect(Board.Texts[i]);
            if (x >= r.X1 - tol && x <= r.X2 + tol && y >= r.Y1 - tol && y <= r.Y2 + tol) return i;
        }
        return null;
    }
    public bool DeleteSelectedText()
    {
        if (Board == null || SelText is not int k || k >= Board.Texts.Count) return false;
        BeforeEdit?.Invoke();
        Board.Texts.RemoveAt(k); SelText = null;
        BoardChanged?.Invoke(); SelectionChanged?.Invoke(); Invalidate(); return true;
    }
    /// <summary>선택된 영역 지우기 (부품은 그대로)</summary>
    public bool DeleteSelectedRegion()
    {
        if (Board == null || SelRegion is not int k || k >= Board.Regions.Count) return false;
        BeforeEdit?.Invoke();
        Board.Regions.RemoveAt(k); SelRegion = null;
        BoardChanged?.Invoke(); SelectionChanged?.Invoke(); Invalidate(); return true;
    }
    /// <summary>ShowBot: BOTTOM 배선·동박, ShowBotPad: BOTTOM 패드 (스루홀 핀의 BOTTOM 면)</summary>
    public bool ShowBotPad = true;
    public bool ShowTop = true, ShowBot = true, ShowSilkTop = true, ShowSilkBot = true, ShowRats = true, ShowDrc = true, ShowPour = true, ShowInner = true;
    public int ActiveLayer { get; private set; }
    public int? SelComp;
    /// <summary>함께 선택된 부품들 (Shift+클릭 / Shift+끌기 상자). SelComp 는 그중 마지막으로 누른 것</summary>
    public readonly HashSet<int> SelComps = new();
    bool IsSel(int ci) => ci == SelComp || SelComps.Contains(ci);
    /// <summary>부품 하나만 선택 (목록에서 고를 때 등)</summary>
    /// <summary>부품 번호 글자만 고른 상태 (그 부품 번호). 화살표 = 글자 이동, R = 글자 90° 회전, +/- = 글자 크기, 끌기 = 옮기기</summary>
    public int? SelRef;
    public void SelectOne(int? ci) { SelRef = null; SelVia = null; SelPin = null; if (ci != null) { SelText = null; SelRegion = null; SelCutout = null; SelSlot = null; } SelComps.Clear(); if (ci != null) SelComps.Add(ci.Value); SelComp = ci; }
    // 선택된 부품들: 여러 개면 모두, 아니면 SelComp 하나
    public List<int> SelectedComps() => Selected();
    List<int> Selected() => SelComps.Count > 0 ? SelComps.OrderBy(i => i).ToList() : SelComp is int s ? new() { s } : new();
    public Track? SelTrack;
    public int? SelNet;
    public string? RoutingNet;

    /// <summary>편집 직전 (실행취소 스냅샷용)</summary>
    public event Action? BeforeEdit;
    /// <summary>보드 내용이 바뀜 (ratsnest/표 갱신 필요)</summary>
    public event Action? BoardChanged;
    /// <summary>선택만 바뀜</summary>
    public event Action? SelectionChanged;
    public event Action<string>? Info;
    public event Action<double, double>? CursorMoved;
    public event Action? ActiveLayerChanged;

    double scale = 10, ox = 40, oy = 60;
    Point mouse;
    // 드래그 상태
    bool panning, dragMoved; int? dragComp; double dragDx, dragDy; Point panStart; double panOx, panOy;
    // 수동배선
    public bool ManualMode { get; private set; }
    class Manual { public int Net, Layer; public List<(double x, double y)> Pts = new(); }
    Manual? manual;

    static readonly Color CTop = Color.FromArgb(229, 72, 77), CBot = Color.FromArgb(62, 140, 255), CPadTH = Color.FromArgb(184, 184, 184), CPadTHBot = Color.FromArgb(222, 212, 140), CGroup = Color.FromArgb(60, 215, 190),   // CPadTHBot: BOTTOM 실장 부품의 스루홀 패드(약한 노랑), CGroup: 부품 그룹 테두리
        CVia = Color.FromArgb(208, 208, 208), CSilk = Color.FromArgb(210, 210, 210), CSilkFixed = Color.FromArgb(255, 255, 255), CSilkBot = Color.FromArgb(225, 140, 70), CSilkBotFixed = Color.FromArgb(255, 185, 120), CRats = Color.FromArgb(245, 217, 10),
        CBoard = Color.FromArgb(13, 42, 28), CEdge = Color.FromArgb(224, 192, 96), CDrc = Color.FromArgb(255, 61, 245), CBg = Color.FromArgb(11, 13, 16),
        CSel = Color.FromArgb(79, 224, 255);

    public BoardView()
    {
        DoubleBuffered = true; ResizeRedraw = true;
        SetStyle(ControlStyles.Selectable | ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint, true);
        BackColor = CBg;
        Cursor = Cursors.Cross;
    }

    // ---------- 좌표 변환 ----------
    float SX(double x) => (float)(x * scale + ox);
    float SY(double y) => (float)(y * scale + oy);
    double WX(double px) => (px - ox) / scale;
    double WY(double py) => (py - oy) / scale;
    (double x, double y) SnapPt(Point p)
    {
        double g = Board!.Rules.Grid;
        return (Math.Round(WX(p.X) / g) * g, Math.Round(WY(p.Y) / g) * g);
    }

    public void Fit()
    {
        if (Board == null || Width < 10) return;
        double maxX = Board.Width;
        foreach (var c in Board.Components) maxX = Math.Max(maxX, c.X + 8);
        const int m = 30;
        scale = Math.Min((Width - 2.0 * m) / maxX, (Height - 2.0 * m) / Board.Height);
        ox = (Width - maxX * scale) / 2; oy = (Height - Board.Height * scale) / 2;
        Invalidate();
    }
    // 선택 부품의 넷(전원 넷 제외)과 그 넷에 붙은 부품들. 강조할 것이 없으면 null
    (HashSet<int> nets, HashSet<int> related)? ConnHighlight()
    {
        if (!ShowConnHi || Board == null || SelNet != null || manual != null) return null;
        var sel = Selected();
        if (sel.Count == 0) return null;
        // 전원·접지 넷도 강조(넷마다 다른 색)하지만, 그 넷에 닿는 부품까지 밝히면 보드 전체가 밝아지므로 연결 부품은 신호 넷으로만
        var nets = new HashSet<int>(); var sig = new HashSet<int>();
        foreach (var ci in sel)
            foreach (var n in Board.Components[ci].PadNet)
                if (n != 0 && Board.NetById(n) is { } net) { nets.Add(n); if (!Placer.PowerNamed(Board, net)) sig.Add(n); }
        var related = new HashSet<int>(sel);
        foreach (var n in sig) foreach (var p in Board.NetById(n)!.Pads) related.Add(p.Comp);
        return (nets, related);
    }

    /// <summary>선택한 부품(여러 개면 그 가운데)으로 화면 이동. 너무 작게 보이면 조금 확대</summary>
    public bool GoToSelected()
    {
        var sel = Selected();
        if (Board == null || sel.Count == 0) return false;
        var rs = sel.Select(i => Board.Courtyard(Board.Components[i])).ToList();
        double x1 = rs.Min(r => r.X1), y1 = rs.Min(r => r.Y1), x2 = rs.Max(r => r.X2), y2 = rs.Max(r => r.Y2);
        if (scale < 8) scale = Math.Max(scale, Math.Min(8, Math.Min(Width / Math.Max(1, x2 - x1 + 20), Height / Math.Max(1, y2 - y1 + 20))));
        CenterOn((x1 + x2) / 2, (y1 + y2) / 2);
        return true;
    }
    public void CenterOn(double x, double y) { ox = Width / 2.0 - x * scale; oy = Height / 2.0 - y * scale; Invalidate(); }
    /// <summary>활성이 '부품'이면 클릭할 때 부품을 먼저, 아니면 활성 레이어(TOP/BOTTOM)의 배선을 먼저 고름</summary>
    public bool PartsActive { get; private set; }
    /// <summary>L 키: TOP → BOTTOM → 부품 → TOP</summary>
    public void CycleActive()
    {
        if (ManualMode) { SetActiveLayer(1 - ActiveLayer); return; }   // 수동배선 중에는 TOP ↔ BOTTOM 만
        if (PartsActive) SetActiveLayer(0);
        else if (ActiveLayer == 0) SetActiveLayer(1);
        else { PartsActive = true; ActiveLayerChanged?.Invoke(); Invalidate(); }
    }
    public void SetPartsActive() { PartsActive = true; ActiveLayerChanged?.Invoke(); Invalidate(); }
    public void SetActiveLayer(int L)
    {
        PartsActive = false;
        ActiveLayer = L;
        if (manual != null) manual.Layer = L;
        ActiveLayerChanged?.Invoke(); Invalidate();
    }

    // ---------- 렌더링 ----------
    float Alpha(int net) => SelNet != null && net != SelNet ? 0.28f : 1f;
    // 전원·접지 넷 강조색: 넷마다 서로 다른 밝은 색 (신호 노랑과 겹치지 않게). 보드의 전원 넷 이름순으로 고정 배정
    static readonly Color[] PowerPalette =
    {
        Color.FromArgb(255, 64, 255),  // 마젠타
        Color.FromArgb(0, 230, 255),   // 시안
        Color.FromArgb(255, 150, 40),  // 주황
        Color.FromArgb(120, 255, 80),  // 연두
        Color.FromArgb(255, 120, 170), // 분홍
        Color.FromArgb(110, 170, 255), // 하늘
        Color.FromArgb(190, 130, 255), // 보라
        Color.FromArgb(60, 255, 190),  // 민트
        Color.FromArgb(255, 110, 90),  // 산호
        Color.FromArgb(245, 245, 245), // 흰색
    };
    Dictionary<int, Color> PowerColors()
    {
        var res = new Dictionary<int, Color>();
        if (Board is not Board b) return res;
        int k = 0;
        foreach (var n in b.Nets.Where(n => n.Pads.Count > 0 && Placer.PowerNamed(b, n)).OrderBy(n => n.Name, StringComparer.OrdinalIgnoreCase))
            res[n.Id] = PowerPalette[k++ % PowerPalette.Length];
        return res;
    }

    static Color A(Color c, float a) => Color.FromArgb((int)(255 * Math.Clamp(a, 0, 1)), c);

    void FillPad(Graphics gr, PadWorld p, Color col)
    {
        float w = (float)(p.W * scale), h = (float)(p.H * scale), x = SX(p.X), y = SY(p.Y);
        using var br = new SolidBrush(col);
        if (p.Shape == PadShape.Circle) gr.FillEllipse(br, x - w / 2, y - h / 2, w, h);
        else if (p.Shape == PadShape.Oval)
        {
            float r = Math.Min(w, h);
            using var path = new GraphicsPath();
            path.AddArc(x - w / 2, y - h / 2, r, r, 180, 90); path.AddArc(x + w / 2 - r, y - h / 2, r, r, 270, 90);
            path.AddArc(x + w / 2 - r, y + h / 2 - r, r, r, 0, 90); path.AddArc(x - w / 2, y + h / 2 - r, r, r, 90, 90);
            path.CloseFigure(); gr.FillPath(br, path);
        }
        else gr.FillRectangle(br, x - w / 2, y - h / 2, w, h);
    }

    void DrawTracks(Graphics gr, int layer, Color col)
    {
        foreach (var t in Board!.Tracks)
        {
            if (t.Layer != layer) continue;
            float a = Alpha(t.Net) * (layer == ActiveLayer ? 1f : 0.75f);
            using var pen = new Pen(A(IsTrackSel(t) ? Color.White : col, IsTrackSel(t) ? 1f : a), Math.Max(1f, (float)(t.W * scale)))
            { StartCap = LineCap.Round, EndCap = LineCap.Round };
            gr.DrawLine(pen, SX(t.X1), SY(t.Y1), SX(t.X2), SY(t.Y2));
        }
    }

    void DrawPours(Graphics gr, int layer, Color col)
    {
        foreach (var q in Board!.Pours)
        {
            if (q.Layer != layer) continue;
            float a = (SelNet != null && q.Net != SelNet ? 0.12f : 0.38f) * (layer == ActiveLayer ? 1f : 0.8f) * (layer > 1 ? 0.55f : 1f);
            using var br = new SolidBrush(A(col, a));
            // 경계를 정수 픽셀로 맞춰 이웃 직사각형과 겹치거나 틈이 생기지 않게 (반투명 이중 칠 방지)
            var rects = q.Rects.Select(r =>
            {
                int x1 = (int)Math.Floor(SX((r[0] - 0.5) * q.G)), x2 = (int)Math.Floor(SX((r[2] + 0.5) * q.G));
                int y1 = (int)Math.Floor(SY((r[1] - 0.5) * q.G)), y2 = (int)Math.Floor(SY((r[3] + 0.5) * q.G));
                return new Rectangle(x1, y1, Math.Max(1, x2 - x1), Math.Max(1, y2 - y1));
            }).ToArray();
            if (rects.Length == 0) continue;
            var sm = gr.SmoothingMode;
            gr.SmoothingMode = SmoothingMode.None;      // 직사각형 경계 이음새 방지
            gr.FillRectangles(br, rects);
            if (q.Spokes is { Count: > 0 })   // 써멀 스포크: 패드 가장자리 → 셀 경계 (평평한 끝, 겹침 없음)
            {
                foreach (var s in q.Spokes)
                {
                    float hw = (float)(s[4] / 2 * scale);
                    float x1 = SX(Math.Min(s[0], s[2])), x2 = SX(Math.Max(s[0], s[2])), y1 = SY(Math.Min(s[1], s[3])), y2 = SY(Math.Max(s[1], s[3]));
                    if (Math.Abs(s[1] - s[3]) < 1e-9) { y1 -= hw; y2 += hw; } else { x1 -= hw; x2 += hw; }
                    gr.FillRectangle(br, Math.Min(x1, x2), Math.Min(y1, y2), Math.Max(1f, Math.Abs(x2 - x1)), Math.Max(1f, Math.Abs(y2 - y1)));
                }
            }
            gr.SmoothingMode = sm;
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var gr = e.Graphics;
        gr.Clear(CBg);
        if (Board == null)
        {
            using var f = new Font("Malgun Gothic", 12);
            TextRenderer.DrawText(gr, "OrCAD Capture → Tools ▸ Create Netlist ▸ EDIF 2 0 0 으로 만든 .edf 파일을 여세요\n(또는 [샘플] 버튼)",
                f, ClientRectangle, Color.Gray, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            return;
        }
        gr.SmoothingMode = SmoothingMode.AntiAlias;
        var b = Board;
        // 격자 점
        double gstep = 2.54; while (gstep * scale < 12) gstep *= 2;
        using (var gb = new SolidBrush(Color.FromArgb(31, 37, 46)))
            for (double gx = 0; gx <= b.Width + 0.01; gx += gstep)
                for (double gy = 0; gy <= b.Height + 0.01; gy += gstep) gr.FillRectangle(gb, SX(gx) - 0.5f, SY(gy) - 0.5f, 1, 1);
        // 보드
        using (var op = new GraphicsPath())
        {
            op.AddPolygon(b.OutlinePts().Select(p => new PointF(SX(p.x), SY(p.y))).ToArray());   // 둥근 모서리 반영
            using (var bb = new SolidBrush(A(CBoard, 0.6f))) gr.FillPath(bb, op);
            using (var ep = new Pen(CEdge, 1.5f)) gr.DrawPath(ep, op);
        }
        PaintCutoutHoles(gr);   // 보드 안쪽 컷아웃 = 구멍

        var pads = b.AllPads();
        // 내층 평면 (4층): 가장 아래에 옅게
        if (ShowInner && ShowPour) { DrawPours(gr, PourSpec.IN2, Color.FromArgb(230, 160, 40)); DrawPours(gr, PourSpec.IN1, Color.FromArgb(70, 190, 110)); }
        foreach (int L in ActiveLayer == 0 ? new[] { 1, 0 } : new[] { 0, 1 })
        {
            if ((L == 0 && !ShowTop && !ShowTopSmd) || (L == 1 && !ShowBot && !ShowBotPad)) continue;
            bool wires = L == 0 ? ShowTop : ShowBot;   // 배선을 끄고 패드만 볼 때는 배선·동박 생략
            if (wires && ShowPour) DrawPours(gr, L, L == 0 ? CTop : CBot);
            if (wires) DrawTracks(gr, L, L == 0 ? CTop : CBot);
            foreach (var p in pads)
            {
                if (!p.OnLayer(L)) continue;
                if (L == 0 && (p.Smd ? !ShowTopSmd : !ShowTop)) continue;
                if (L == 1 && !ShowBotPad) continue;
                Color c = p.Smd ? (p.Side == 1 ? CBot : CTop) : p.Comp.Bottom ? CPadTHBot : (L == 1 && ActiveLayer == 1 ? Color.FromArgb(143, 182, 255) : CPadTH);
                if (SelNet != null && p.Net == SelNet) c = Color.White;
                FillPad(gr, p, A(c, Alpha(p.Net) * PinDim(p)));
            }
        }
        using (var hole = new SolidBrush(CBg))
        {
            foreach (var p in pads)
                if (!p.Smd && p.Drill > 0)
                {
                    if (Gerber.SlotOf(p) is { } sl)
                    {
                        using var sp = new Pen(hole.Color, (float)(p.Drill * scale)) { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round };
                        gr.DrawLine(sp, SX(sl.x1), SY(sl.y1), SX(sl.x2), SY(sl.y2));
                    }
                    else { float r = (float)(p.Drill * scale / 2); gr.FillEllipse(hole, SX(p.X) - r, SY(p.Y) - r, 2 * r, 2 * r); }
                }
            if (ShowTop || ShowBot) foreach (var v in b.Vias)   // 비아는 배선과 함께
            {
                float r = (float)(v.D * scale / 2), rd = (float)(v.Drill * scale / 2);
                using var vb = new SolidBrush(SetValid && selVias.Contains(v) ? Color.White : A(CVia, Alpha(v.Net)));
                gr.FillEllipse(vb, SX(v.X) - r, SY(v.Y) - r, 2 * r, 2 * r);
                gr.FillEllipse(hole, SX(v.X) - rd, SY(v.Y) - rd, 2 * rd, 2 * rd);
            }
        }
        // 실크
        if (ShowSilk)
        {
            // 실크 글자
            for (int ti = 0; ti < b.Texts.Count; ti++)
            {
                var st = b.Texts[ti]; bool tsel = ti == SelText;
                if (!SilkOn(st.Bottom)) continue;
                using var tp = new Pen(tsel ? CSel : st.Bottom ? CSilkBot : CSilk, Math.Max(1f, (float)(RefText.StrokeW(st.H) * scale))) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                foreach (var s in RefText.Segments(st)) gr.DrawLine(tp, SX(s[0]), SY(s[1]), SX(s[2]), SY(s[3]));
                if (tsel)
                {
                    var r = RefText.Rect(st);
                    using var bp = new Pen(Color.FromArgb(160, CSel), 1) { DashStyle = DashStyle.Dot };
                    gr.DrawRectangle(bp, SX(r.X1) - 3, SY(r.Y1) - 3, (float)((r.X2 - r.X1) * scale) + 6, (float)((r.Y2 - r.Y1) * scale) + 6);
                }
            }
            using var pinFont = new Font("Consolas", (float)Math.Max(5, scale * 0.35));
            for (int ci = 0; ci < b.Components.Count; ci++)
            {
                var c = b.Components[ci]; bool sel = IsSel(ci);
                if (!SilkOn(c.Bottom)) continue;
                // 수동 위치(자동배치 고정) 부품은 밝게. TOP 실크는 흰색, BOTTOM 실크는 주황
                var silkCol = c.Bottom ? (c.Locked ? CSilkBotFixed : CSilkBot) : c.Locked ? CSilkFixed : CSilk;
                using var pen = new Pen(sel ? CSel : silkCol, sel ? 2 : 1);
                foreach (var s in c.Fp.SilkLines())
                {
                    var (ax, ay) = Board.Xf(c, s[0], s[1]); var (bx2, by2) = Board.Xf(c, s[2], s[3]);
                    gr.DrawLine(pen, SX(c.X + ax), SY(c.Y + ay), SX(c.X + bx2), SY(c.Y + by2));
                }
                var cy = Board.Courtyard(c);
                if (c.Locked)
                {
                    // 수동 위치 부품: 흰색 점선 테두리
                    using var lp = new Pen(CSilkFixed, 1) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dash };
                    gr.DrawRectangle(lp, SX(cy.X1), SY(cy.Y1), (float)((cy.X2 - cy.X1) * scale), (float)((cy.Y2 - cy.Y1) * scale));
                }
                DrawRef(gr, c, sel ? CSel : silkCol, sel);
                if (scale > 14)
                {
                    using var pb = new SolidBrush(Color.FromArgb(30, 30, 30));
                    var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                    for (int i = 0; i < c.Fp.Pads.Count; i++) { var p = b.PadWorld(ci, i); gr.DrawString(p.Name, pinFont, pb, SX(p.X), SY(p.Y), sf); }
                }
            }
        }
        // 부품 그룹: 청록 점선 테두리 + 이름 (그룹째 골라져 있으면 실선)
        if (ShowGroups && b.Groups.Count > 0)
        {
            using var gf = new Font("Malgun Gothic", 8, FontStyle.Bold);
            for (int gi = 0; gi < b.Groups.Count; gi++)
            {
                var mem = PartGroups.Members(b, gi);
                if (mem.Count == 0) continue;
                var r = PartGroups.Bounds(b, gi);
                bool gsel = mem.All(IsSel);
                const double pad = 0.5;
                float gx = SX(r.X1 - pad), gy = SY(r.Y1 - pad), gw = (float)((r.X2 - r.X1 + 2 * pad) * scale), gh = (float)((r.Y2 - r.Y1 + 2 * pad) * scale);
                using var gp = new Pen(gsel ? CGroup : Color.FromArgb(150, CGroup), gsel ? 2f : 1.2f) { DashStyle = gsel ? DashStyle.Solid : DashStyle.Dash };
                gr.DrawRectangle(gp, gx, gy, gw, gh);
                var label = $"{b.Groups[gi].Name} ({mem.Count})";
                var sz = gr.MeasureString(label, gf);
                using (var lb = new SolidBrush(Color.FromArgb(gsel ? 210 : 150, 10, 40, 40))) gr.FillRectangle(lb, gx, gy - sz.Height - 1, sz.Width + 2, sz.Height);
                using var gtb = new SolidBrush(gsel ? CGroup : Color.FromArgb(200, CGroup));
                gr.DrawString(label, gf, gtb, gx + 1, gy - sz.Height - 1);
            }
        }
        // 배치 영역 (전원 묶음)
        if (ShowGroupRegions && b.Regions.Count > 0)
        {
            for (int k = 0; k < b.Regions.Count; k++)
            {
                var r = b.Regions[k];
                bool rs = k == SelRegion;
                var col = RegionCols[k % RegionCols.Length];
                float rx = SX(r.X1), ry = SY(r.Y1), rw = (float)((r.X2 - r.X1) * scale), rh = (float)((r.Y2 - r.Y1) * scale);
                if (rs) using (var fb = new SolidBrush(Color.FromArgb(28, col))) gr.FillRectangle(fb, rx, ry, rw, rh);
                using var gp = new Pen(col, rs ? 3 : 2) { DashStyle = rs ? System.Drawing.Drawing2D.DashStyle.Solid : System.Drawing.Drawing2D.DashStyle.Dash };
                gr.DrawRectangle(gp, rx, ry, rw, rh);
                var lr = RegionLabelRect(r);
                if (rs) using (var lb = new SolidBrush(Color.FromArgb(200, 20, 20, 30))) gr.FillRectangle(lb, lr);
                using var gb = new SolidBrush(col);
                gr.DrawString(RegionLabel(r), RegionFont, gb, lr.X + 1, lr.Y + 1);
                if (rs)
                {
                    using var hb = new SolidBrush(Color.White); using var hp = new Pen(col, 1.5f);
                    foreach (var h in RegionHandles(r)) { gr.FillRectangle(hb, h.X - 4, h.Y - 4, 8, 8); gr.DrawRectangle(hp, h.X - 4, h.Y - 4, 8, 8); }
                }
            }
        }
        // 부품 연결 강조: 선택한 부품에 연결된 선(배선·Ratsnest)은 노랑, 나머지 선은 회색,
        //  연결된 부품은 밝게, 나머지는 어둡게
        var hi = ConnHighlight();
        if (hi != null)
        {
            using (var dim = new SolidBrush(Color.FromArgb(145, CBg))) gr.FillRectangle(dim, ClientRectangle);
            var (hiNets, related) = hi.Value;
            // 전원·접지 넷(GND, VCC, 3.3V, E24V, 24G …)은 밝은 마젠타, 나머지는 노랑
            var pcol = PowerColors();
            Color HiCol(int net) => pcol.TryGetValue(net, out var pc) ? pc : CRats;
            foreach (var t in b.Tracks)
            {
                if (!hiNets.Contains(t.Net)) continue;
                if ((t.Layer == 0 && !ShowTop) || (t.Layer == 1 && !ShowBot)) continue;
                using var tp = new Pen(A(HiCol(t.Net), t.Layer == ActiveLayer ? 0.82f : 0.6f), Math.Max(1.5f, (float)(t.W * scale))) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                gr.DrawLine(tp, SX(t.X1), SY(t.Y1), SX(t.X2), SY(t.Y2));
            }
            foreach (var v in b.Vias)
                if (hiNets.Contains(v.Net)) { float r = (float)(v.D * scale / 2); using var vb = new SolidBrush(A(HiCol(v.Net), 0.85f)); gr.FillEllipse(vb, SX(v.X) - r, SY(v.Y) - r, 2 * r, 2 * r); }
            using var holeB = new SolidBrush(CBg);
            foreach (int ci in related)
            {
                var c = b.Components[ci]; bool sel = IsSel(ci);
                for (int i = 0; i < c.Fp.Pads.Count; i++)
                {
                    var p = b.PadWorld(ci, i);
                    if (p.Smd ? (p.Side == 1 ? !ShowBotPad : !ShowTopSmd) : !(ShowTop || ShowBotPad)) continue;
                    Color col = hiNets.Contains(p.Net) ? HiCol(p.Net) : p.Smd ? (p.Side == 1 ? CBot : CTop) : p.Comp.Bottom ? CPadTHBot : CPadTH;
                    FillPad(gr, p, A(col, PinDim(p)));
                    if (!p.Smd && p.Drill > 0 && Gerber.SlotOf(p) == null) { float r = (float)(p.Drill * scale / 2); gr.FillEllipse(holeB, SX(p.X) - r, SY(p.Y) - r, 2 * r, 2 * r); }
                }
                if (!SilkOn(c.Bottom)) continue;
                var hsc = c.Bottom ? (c.Locked ? CSilkBotFixed : CSilkBot) : c.Locked ? CSilkFixed : CSilk;
                using var pen = new Pen(sel ? CSel : hsc, sel ? 2 : 1);
                foreach (var s in c.Fp.SilkLines())
                {
                    var (ax, ay) = Board.Xf(c, s[0], s[1]); var (bx2, by2) = Board.Xf(c, s[2], s[3]);
                    gr.DrawLine(pen, SX(c.X + ax), SY(c.Y + ay), SX(c.X + bx2), SY(c.Y + by2));
                }
                var cy = Board.Courtyard(c);
                DrawRef(gr, c, sel ? CSel : hsc, sel);
            }
        }
        // Ratsnest
        var pcolR = hi != null ? PowerColors() : new Dictionary<int, Color>();
        if (ShowRats && Rats != null)
            foreach (var r in Rats.Rats)
            {
                bool on = hi != null && hi.Value.nets.Contains(r.Net);
                using var rp = hi != null
                    ? new Pen(on ? A(CRats, 0.85f) : Color.FromArgb(90, 128, 128, 128), 1)   // 선택한 부품의 연결선(Ratsnest)은 선택 전과 같은 노랑
                    : new Pen(A(CRats, SelNet != null && r.Net != SelNet ? 0.2f : 0.85f), 1);
                gr.DrawLine(rp, SX(r.X1), SY(r.Y1), SX(r.X2), SY(r.Y2));
            }
        // 연결 강조 범례: 선택 부품에 닿는 전원 넷과 그 색
        if (hi != null)
        {
            var legend = hi.Value.nets.Where(pcolR.ContainsKey).Select(id => (name: b.NetName(id), col: pcolR[id])).OrderBy(t => t.name).ToList();
            if (legend.Count > 0)
            {
                using var lf = new Font("Malgun Gothic", 9, FontStyle.Bold);
                float lx = 10, ly = 10, lh = lf.Height + 4;
                float lw = 30 + legend.Max(t => gr.MeasureString(t.name, lf).Width);
                using (var bg = new SolidBrush(Color.FromArgb(200, 10, 12, 16))) gr.FillRectangle(bg, lx - 4, ly - 4, lw + 8, lh * (legend.Count + 1) + 8);
                using (var sb = new SolidBrush(CRats)) { gr.FillRectangle(sb, lx, ly + lh / 2 - 2, 20, 4); gr.DrawString("신호", lf, sb, lx + 26, ly); }
                for (int i = 0; i < legend.Count; i++)
                {
                    float y = ly + lh * (i + 1);
                    using var cb = new SolidBrush(legend[i].col);
                    gr.FillRectangle(cb, lx, y + lh / 2 - 2, 20, 4);
                    gr.DrawString(legend[i].name, lf, cb, lx + 26, y);
                }
            }
        }
        // 컷아웃 윤곽·손잡이·그리는 중인 모양
        PaintCutoutOverlay(gr);
        PaintSlots(gr);   // 슬롯홀
        // DRC
        if (ShowDrc)
            using (var dp = new Pen(CDrc, 2))
                foreach (var er in DrcErrors)
                {
                    if (er.Type == "unrouted") continue;
                    float x = SX(er.X), y = SY(er.Y);
                    gr.DrawLine(dp, x - 6, y - 6, x + 6, y + 6); gr.DrawLine(dp, x + 6, y - 6, x - 6, y + 6);
                }
        // 거리 재기 선
        if (MeasureMode && measA is { } ma)
        {
            var mb = measB ?? MeasureSnap(WX(mouse.X), WY(mouse.Y));
            using var mp = new Pen(Color.FromArgb(255, 235, 80), 1.5f) { DashStyle = DashStyle.Dash };
            float ax = SX(ma.x), ay = SY(ma.y), bx = SX(mb.x), by = SY(mb.y);
            gr.DrawLine(mp, ax, ay, bx, by);
            using var tp = new Pen(Color.FromArgb(120, 255, 235, 80), 1) { DashStyle = DashStyle.Dot };
            gr.DrawLine(tp, ax, ay, bx, ay); gr.DrawLine(tp, bx, ay, bx, by);
            using var cp = new Pen(Color.FromArgb(255, 235, 80), 2);
            foreach (var (px, py) in new[] { (ax, ay), (bx, by) }) { gr.DrawEllipse(cp, px - 5, py - 5, 10, 10); gr.DrawLine(cp, px - 8, py, px + 8, py); gr.DrawLine(cp, px, py - 8, px, py + 8); }
            double dx = mb.x - ma.x, dy = mb.y - ma.y; string lab = $"{Mm(Math.Sqrt(dx * dx + dy * dy))} mm";
            if (ma.pad != null && mb.pad != null && !ReferenceEquals(ma.pad, mb.pad)) lab += $"  (간격 {Mm(Geom.PadPadGap(ma.pad, mb.pad))})";
            using var lf = new Font("Malgun Gothic", 10, FontStyle.Bold);
            var sz = gr.MeasureString(lab, lf); float lx = (ax + bx) / 2 + 8, ly = (ay + by) / 2 - sz.Height - 4;
            using (var bg = new SolidBrush(Color.FromArgb(210, 20, 20, 20))) gr.FillRectangle(bg, lx - 3, ly - 1, sz.Width + 6, sz.Height + 2);
            using (var tb = new SolidBrush(Color.FromArgb(255, 235, 80))) gr.DrawString(lab, lf, tb, lx, ly);
        }
        // 글자 놓기 미리보기
        if (pendingText is SilkText pv)
        {
            using var pp = new Pen(Color.FromArgb(160, CSel), Math.Max(1f, (float)(RefText.StrokeW(pv.H) * scale))) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            double px0 = WX(mouse.X), py0 = WY(mouse.Y);
            foreach (var s in RefText.Segs(pv.Text, px0, py0, pv.H, pv.Rot)) gr.DrawLine(pp, SX(s[0]), SY(s[1]), SX(s[2]), SY(s[3]));
        }
        // 수동배선 미리보기
        if (manual != null)
        {
            var pts = manual.Pts.Concat(new[] { SnapPt(mouse) }).Select(p => new PointF(SX(p.x), SY(p.y))).ToArray();
            using var mp = new Pen(A(manual.Layer == 0 ? CTop : CBot, 0.7f), (float)(b.NetWidth(manual.Net) * scale)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
            if (pts.Length > 1) gr.DrawLines(mp, pts);
        }
        // 핀 스왑 첫 핀: 주황 굵은 테두리 + 안내
        if (SwapFirst is (int sc, int spad) && sc < b.Components.Count && spad < b.Components[sc].Fp.Pads.Count)
        {
            var p = b.PadWorld(sc, spad);
            float r = (float)(Math.Max(p.W, p.H) * scale / 2) + 5;
            using var sp2 = new Pen(Color.FromArgb(255, 150, 30), 3);
            gr.DrawEllipse(sp2, SX(p.X) - r, SY(p.Y) - r, 2 * r, 2 * r);
            TextRenderer.DrawText(gr, $"핀 스왑: {b.Components[sc].Ref}.{PinSwap.PinOfPad(b.Components[sc], spad)} ({b.NetName(p.Net)}) — 바꿀 다른 핀에서 다시 '핀 스왑'(S), Esc 취소",
                Font, new Point(10, Height - 44), Color.FromArgb(255, 170, 60));
        }
        if (RoutingNet != null)
            TextRenderer.DrawText(gr, "배선중: " + RoutingNet, Font, new Point(10, Height - 22), Color.White);
        DrawSelPin(gr);
        DrawSelVia(gr);
        DrawTidyBox(gr);
        // 왼쪽 끌기 선택 상자
        if (boxStart is Point bs && !TidyBoxMode)
        {
            using (var bf = new SolidBrush(Color.FromArgb(40, CSel))) gr.FillRectangle(bf, Math.Min(bs.X, mouse.X), Math.Min(bs.Y, mouse.Y), Math.Abs(mouse.X - bs.X), Math.Abs(mouse.Y - bs.Y));
            using var bp = new Pen(CSel, 1) { DashStyle = DashStyle.Dash };
            gr.DrawRectangle(bp, Math.Min(bs.X, mouse.X), Math.Min(bs.Y, mouse.Y), Math.Abs(mouse.X - bs.X), Math.Abs(mouse.Y - bs.Y));
        }
        if (SelComps.Count > 1)
            TextRenderer.DrawText(gr, $"{SelComps.Count}개 선택  (화살표: 이동, R: 회전, B: 면, K: 고정, G: 그룹)", Font, new Point(10, Height - 40), CSel);
    }

    // ---------- 히트 테스트 ----------
    /// <summary>레퍼런스 글자: 실크 거버와 같은 선 글꼴, 실제 크기. 선택한 부품의 글자는 테두리 (끌어서 옮김)</summary>
    void DrawRef(Graphics gr, Component c, Color col, bool sel)
    {
        if (SelRef is int sr && sr < Board!.Components.Count && ReferenceEquals(Board.Components[sr], c))
        {
            var rr = RefText.Rect(c);
            using var hb = new SolidBrush(Color.FromArgb(70, 255, 150, 30));
            using var hp = new Pen(Color.FromArgb(255, 150, 30), 2);
            float hx = SX(rr.X1) - 3, hy = SY(rr.Y1) - 3, hw = (float)((rr.X2 - rr.X1) * scale) + 6, hh = (float)((rr.Y2 - rr.Y1) * scale) + 6;
            gr.FillRectangle(hb, hx, hy, hw, hh); gr.DrawRectangle(hp, hx, hy, hw, hh);
        }
        using var p = new Pen(col, Math.Max(1f, (float)(0.15 * scale))) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        foreach (var s in RefText.Segments(c)) gr.DrawLine(p, SX(s[0]), SY(s[1]), SX(s[2]), SY(s[3]));
        if (sel)
        {
            var r = RefText.Rect(c);
            using var bp = new Pen(Color.FromArgb(150, col), 1) { DashStyle = DashStyle.Dot };
            gr.DrawRectangle(bp, SX(r.X1) - 2, SY(r.Y1) - 2, (float)((r.X2 - r.X1) * scale) + 4, (float)((r.Y2 - r.Y1) * scale) + 4);
        }
    }
    /// <summary>레퍼런스 글자 찾기: 선택된 부품(또는 활성이 부품이면 모든 부품)의 글자</summary>
    int? HitRef(double x, double y, bool any = false)
    {
        if (Board == null || !ShowSilk) return null;
        double tol = 3 / scale;
        for (int i = Board.Components.Count - 1; i >= 0; i--)
        {
            if (!any && !PartsActive && !IsSel(i)) continue;
            if (!SilkOn(Board.Components[i].Bottom)) continue;
            var r = RefText.Rect(Board.Components[i]);
            if (x >= r.X1 - tol && x <= r.X2 + tol && y >= r.Y1 - tol && y <= r.Y2 + tol) return i;
        }
        return null;
    }
    int? refDrag; double refOffX, refOffY; bool refMoved;
    /// <summary>선택한 부품들의 레퍼런스 가로↔세로</summary>
    public bool ToggleRefRotSelected()
    {
        var l = Selected(); if (Board == null || l.Count == 0) return false;
        BeforeEdit?.Invoke();
        foreach (int i in l) { var c = Board.Components[i]; var (x, y, _, h, r) = RefText.Box(c); RefText.SetWorld(c, x, y, r % 180 == 90 ? 0 : 90, h); }
        BoardChanged?.Invoke(); Invalidate(); return true;
    }
    public bool ResetRefSelected()
    {
        var l = Selected(); if (Board == null || l.Count == 0) return false;
        BeforeEdit?.Invoke();
        foreach (int i in l) RefText.Reset(Board.Components[i]);
        BoardChanged?.Invoke(); Invalidate(); return true;
    }

    int? HitComp(double x, double y)
    {
        for (int i = Board!.Components.Count - 1; i >= 0; i--)
            if (Board.Courtyard(Board.Components[i]).Contains(x, y)) return i;
        return null;
    }
    Track? HitTrack(double x, double y, int layer = -1)
    {
        double tol = 4 / scale, bd = double.MaxValue; Track? best = null;
        foreach (var t in Board!.Tracks)
        {
            if (layer >= 0 && t.Layer != layer) continue;
            if ((t.Layer == 0 && !ShowTop) || (t.Layer == 1 && !ShowBot)) continue;
            double d = Geom.PtSegDist(x, y, t.X1, t.Y1, t.X2, t.Y2) - t.W / 2;
            if (d < tol && d < bd) { bd = d; best = t; }
        }
        return best;
    }
    PadWorld? HitPad(double x, double y) => Board!.AllPads().FirstOrDefault(p => Geom.PadSegDist(p, x, y, x, y) <= 0);

    // ---------- 마우스 ----------
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e); Focus();
        if (Board == null) return;
        mouse = e.Location;
        double x = WX(e.X), y = WY(e.Y);
        if (e.Button == MouseButtons.Left) { SelRef = null; SelVia = null; SelPin = null; }   // 글자를 다시 누르면 아래에서 다시 고름
        if (e.Button == MouseButtons.Right) rightDown = e.Location;
        // 컷아웃 그리기 도구 / 선택된 컷아웃 손잡이
        if (SlotMouseDown(e, x, y)) return;
        if (CutoutMouseDown(e, x, y)) return;
        if (e.Button == MouseButtons.Left && SelCutout != null) { SelCutout = null; Invalidate(); }
        if (e.Button == MouseButtons.Left && SelSlot != null) { SelSlot = null; Invalidate(); }
        // 거리 재기·글자 놓기 중 오른쪽 클릭 = 끝내기
        if (e.Button == MouseButtons.Right && (MeasureMode || pendingText != null)) { rightDown = null; if (!CancelPlaceText()) SetMeasureMode(false); return; }
        // 부품 위 오른쪽 끌기: 그 부품 하나만 옮김. 선택·연결 강조는 건드리지 않음 (끌지 않고 놓으면 부품 메뉴)
        rightComp = null;
        if (e.Button == MouseButtons.Right && !ManualMode && HitComp(x, y) is int rc)
        {
            var c = Board.Components[rc];
            rightComp = rc; dragDx = c.X - x; dragDy = c.Y - y;
            return;
        }
        if (e.Button == MouseButtons.Middle || e.Button == MouseButtons.Right || (e.Button == MouseButtons.Left && Kbd.Mods.HasFlag(Keys.Alt)))
        { StartPan(e.Location); return; }
        if (e.Button != MouseButtons.Left) return;
        // 다듬기 구역 고르기
        if (TidyBoxMode) { boxStart = e.Location; Invalidate(); return; }
        // 실크 글자 놓기
        if (pendingText is SilkText pt)
        {
            BeforeEdit?.Invoke();
            pt.X = Math.Round(x / 0.05) * 0.05; pt.Y = Math.Round(y / 0.05) * 0.05;
            Board.Texts.Add(pt); pendingText = null;
            SelComps.Clear(); SelComp = null; SelTrack = null; SelRegion = null; SelText = Board.Texts.Count - 1;
            BoardChanged?.Invoke(); SelectionChanged?.Invoke(); Invalidate(); return;
        }
        // 거리 재기: 첫 점 → 둘째 점 (그다음 클릭은 새로 시작)
        if (MeasureMode)
        {
            var sp = MeasureSnap(x, y);
            if (measA == null || measB != null) { measA = sp; measB = null; Info?.Invoke($"거리 재기: {sp.what} ({Mm(sp.x)}, {Mm(sp.y)}) — 둘째 점을 클릭하세요"); }
            else { measB = sp; LastMeasure = MeasureText(measA.Value, sp); Measured?.Invoke(LastMeasure); }
            Invalidate(); return;
        }
        // 실크 글자: 누르면 선택, 끌면 이동, 더블클릭이면 고치기
        if (!ManualMode && !Kbd.Mods.HasFlag(Keys.Shift) && HitText(x, y) is int ti)
        {
            SelComps.Clear(); SelComp = null; SelTrack = null; SelRegion = null; SelText = ti;
            if (e.Clicks >= 2) { SelectionChanged?.Invoke(); Invalidate(); TextDoubleClicked?.Invoke(); return; }
            var st = Board.Texts[ti];
            BeforeEdit?.Invoke();
            textDrag = ti; textOffX = st.X - x; textOffY = st.Y - y; textMoved = false;
            SelectionChanged?.Invoke(); Invalidate(); return;
        }
        SelText = null;
        // 배치 영역: 이름표·테두리를 누르면 선택하고 끌면 이동 (묶인 부품도 함께), 선택된 영역의 손잡이를 끌면 크기 조절
        if (!ManualMode && HitRegion(e.Location) is (int rk, int rmode))
        {
            SelectRegion(rk);
            var reg = Board.Regions[rk];
            BeforeEdit?.Invoke();
            regionMode = rmode; regionMoved = false; regionSx = x; regionSy = y; regionStart = reg.Rect;
            regionParts = PowerGroups.Members(Board, reg).Where(i => !Board.Components[i].Locked && !Board.Components[i].BoardOnly)
                .ToDictionary(i => i, i => (Board.Components[i].X, Board.Components[i].Y));
            return;
        }
        if (SelRegion != null) { SelRegion = null; }
        // 선택한 부품의 레퍼런스 글자를 누르고 끌면 글자만 옮김 (활성이 '부품'이면 아무 부품의 글자나)
        //  다른 부품의 글자도 누르면 그 글자만 골라짐 (단, 다른 부품 몸체 위에 겹친 글자는 그 부품이 먼저)
        if (!ManualMode && !Kbd.Mods.HasFlag(Keys.Shift) && e.Button == MouseButtons.Left && HitRef(x, y, true) is int rci
            && (IsSel(rci) || PartsActive || HitComp(x, y) is not int hc0 || hc0 == rci))
        {
            var (lx, ly, _, _, _) = RefText.Box(Board.Components[rci]);
            if (!IsSel(rci) || SelComps.Count > 1) SelectOne(rci);
            SelRef = rci;
            BeforeEdit?.Invoke();
            refDrag = rci; refOffX = lx - x; refOffY = ly - y; refMoved = false;
            SelectionChanged?.Invoke(); Invalidate(); return;
        }
        // 이미 선택된 트랙을 다시 눌러 끌면 그 트랙 고치기 (끝점 근처 = 끝점, 가운데 = 선분째, 이어진 선분은 따라감)
        if ((!ManualMode || manual == null) && SelTrack != null && HitTrack(x, y) == SelTrack
            && !(ManualMode && HitPad(x, y) != null))
        {
            BeforeEdit?.Invoke();
            trackDrag = ManualRoute.BeginDrag(Board, SelTrack, x, y, Math.Max(SelTrack.W, 8 / scale));
            trackMoved = false;
            return;
        }
        if (ManualMode)
        {
            // 수동배선 중이 아닐 때 패드 밖의 트랙을 누르면 트랙 선택 (Del 로 지우기, 다시 눌러 끌면 고치기)
            if (manual == null && HitPad(x, y) == null && HitTrack(x, y) is Track mt) { SelTrack = mt; SelectionChanged?.Invoke(); Invalidate(); return; }
            ManualClick(e.Location, x, y, e.Clicks >= 2); return;
        }
        // 비아 클릭: 비아만 고름 (Del 로 지우기). 활성이 '부품'이면 부품이 없는 자리에서만
        if (!Kbd.Mods.HasFlag(Keys.Shift) && HitVia(x, y) is Via hv && (!PartsActive || HitComp(x, y) == null))
        {
            SelComps.Clear(); SelComp = null; SelTrack = null; SelNet = null; SelRegion = null; SelVia = hv;
            Info?.Invoke($"비아 — 넷 {Board.NetName(hv.Net)}, 지름 {hv.D:0.###} / 드릴 {hv.Drill:0.###}mm, X {hv.X:0.###} Y {hv.Y:0.###}   [Del 지우기 · F11 다듬기]");
            SelectionChanged?.Invoke(); Invalidate(); return;
        }
        // 활성이 TOP/BOTTOM 이면 활성 레이어 배선 → 다른 레이어 배선 → 부품 순서로 고름 (Shift 로 부품 여러 개 고를 때는 부품)
        bool shift = Kbd.Mods.HasFlag(Keys.Shift);
        bool ctrl = Kbd.Mods.HasFlag(Keys.Control);   // Ctrl+클릭: 그룹 안의 부품 하나만 고름
        var activeTrack = !PartsActive && !shift ? HitTrack(x, y, ActiveLayer) ?? HitTrack(x, y, 1 - ActiveLayer) : null;
        var ci = activeTrack != null ? null : HitComp(x, y);
        // 부품·배선이 없는 자리의 컷아웃: 고르고 끌어 옮기기
        if (!shift && ci == null && activeTrack == null && HitTrack(x, y) == null && (SlotBodyDown(e, x, y) || CutoutBodyDown(e, x, y))) return;
        if (shift)
        {
            // Shift+클릭: 선택에 더하기/빼기,  Shift+빈 곳 끌기: 상자 안 부품 선택
            if (SelComps.Count == 0 && SelComp is int prev) SelComps.Add(prev);
            SelTrack = null;
            if (ci == null) { boxStart = e.Location; SelectionChanged?.Invoke(); Invalidate(); return; }
            var grp = ctrl || !ShowGroups ? new List<int> { ci.Value } : PartGroups.Expand(Board, new[] { ci.Value });   // 그룹이면 그룹째 더하기/빼기
            if (!SelComps.Contains(ci.Value)) foreach (var g in grp) SelComps.Add(g);
            else { foreach (var g in grp) SelComps.Remove(g); SelComp = SelComps.Count > 0 ? SelComps.Last() : null; SelectionChanged?.Invoke(); Invalidate(); return; }
        }
        else if (ci == null || ctrl || !SelComps.Contains(ci.Value)) SelComps.Clear();   // 선택된 무리 안을 누르면 무리째 끌기
        var t = activeTrack ?? (ci == null ? HitTrack(x, y) : null);
        SelTrack = t; SelComp = ci;
        // 부품의 패드를 눌렀으면 그 핀도 고름 (밝게 + 오른쪽 패널에 핀 정보). 끌면 부품째 이동은 그대로
        SelPin = ci != null && !shift && PadOf(ci.Value, x, y) is PadWorld spp ? (spp.CompIndex, spp.Idx) : null;
        if (ci != null)   // 수동 위치(Locked) 부품도 손으로는 옮길 수 있음 — 자동배치만 건드리지 않음
        {
            if (SelComps.Count == 0)
                foreach (var g in ctrl || !ShowGroups ? new List<int> { ci.Value } : PartGroups.Expand(Board, new[] { ci.Value })) SelComps.Add(g);   // 그룹에 든 부품이면 그룹 전체
            BeforeEdit?.Invoke();
            var c = Board.Components[ci.Value];
            dragComp = ci; dragDx = c.X - x; dragDy = c.Y - y; dragMoved = false;
            dragStart = SelComps.ToDictionary(i => i, i => (Board.Components[i].X, Board.Components[i].Y));
        }
        else
        {
            // 부품 밖 왼쪽 끌기: 영역 안 부품 선택 (화면 이동은 오른쪽·가운데 버튼 끌기).
            //  트랙 위에서 시작해도 끌면 영역 선택, 끌지 않고 놓으면 그 트랙 선택
            if (t == null) { var p = HitPad(x, y); if (p != null && p.Net != 0) SelNet = p.Net; }
            SelComp = null; SelComps.Clear();
            boxStart = e.Location;
        }
        SelectionChanged?.Invoke(); Invalidate();
    }
    void StartPan(Point p) { panning = true; panStart = p; panOx = ox; panOy = oy; }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        mouse = e.Location;
        if (Board == null) return;
        CursorMoved?.Invoke(WX(e.X), WY(e.Y));
        if (panning) { ox = panOx + e.X - panStart.X; oy = panOy + e.Y - panStart.Y; Invalidate(); }
        else if (SlotMouseMove(e)) { }
        else if (CutoutMouseMove(e)) { }
        else if (textDrag is int tdi)
        {
            var st = Board.Texts[tdi];
            double nx = Math.Round((WX(e.X) + textOffX) / 0.05) * 0.05, ny = Math.Round((WY(e.Y) + textOffY) / 0.05) * 0.05;
            if (Math.Abs(nx - st.X) + Math.Abs(ny - st.Y) > 1e-9) { st.X = Math.Round(nx, 4); st.Y = Math.Round(ny, 4); textMoved = true; Invalidate(); }
        }
        else if (MeasureMode && measA != null && measB == null) { Info?.Invoke(MeasureText(measA.Value, MeasureSnap(WX(e.X), WY(e.Y)))); Invalidate(); }
        else if (refDrag is int rdi)
        {
            var c = Board.Components[rdi];
            double nx = Math.Round((WX(e.X) + refOffX) / 0.05) * 0.05, ny = Math.Round((WY(e.Y) + refOffY) / 0.05) * 0.05;
            var (ox0, oy0, _, _, _) = RefText.Box(c);
            if (Math.Abs(nx - ox0) + Math.Abs(ny - oy0) > 1e-9) { RefText.SetWorld(c, nx, ny); refMoved = true; Invalidate(); }
        }
        else if (regionMode >= 0 && SelectedRegion is PlaceRegion rg)
        {
            // 이동: 한 칸(MoveStep) 단위로 → 격자에 맞춘 부품은 계속 격자 위. 크기 조절: 변을 한 칸 격자에, 최소 2mm
            double st = MoveStep, mx = WX(e.X), my = WY(e.Y);
            var s = regionStart;
            if (regionMode == 0)
            {
                double dx = Math.Round((mx - regionSx) / st) * st, dy = Math.Round((my - regionSy) / st) * st;
                rg.Rect = new RectD(s.X1 + dx, s.Y1 + dy, s.X2 + dx, s.Y2 + dy);
                foreach (var (i, (px, py)) in regionParts) { Board.Components[i].X = Math.Round(px + dx, 4); Board.Components[i].Y = Math.Round(py + dy, 4); }
                regionMoved |= Math.Abs(dx) + Math.Abs(dy) > 1e-9;
            }
            else
            {
                int h = regionMode - 1;
                double Sn(double v) => Math.Round(v / st) * st;
                double x1 = s.X1, y1 = s.Y1, x2 = s.X2, y2 = s.Y2;
                if (h is 0 or 6 or 7) x1 = Math.Min(Sn(mx), x2 - 2);
                if (h is 2 or 3 or 4) x2 = Math.Max(Sn(mx), x1 + 2);
                if (h is 0 or 1 or 2) y1 = Math.Min(Sn(my), y2 - 2);
                if (h is 4 or 5 or 6) y2 = Math.Max(Sn(my), y1 + 2);
                rg.Rect = new RectD(x1, y1, x2, y2);
                regionMoved |= Math.Abs(x1 - s.X1) + Math.Abs(x2 - s.X2) + Math.Abs(y1 - s.Y1) + Math.Abs(y2 - s.Y2) > 1e-9;
            }
            Info?.Invoke($"{rg.Name}: {rg.X2 - rg.X1:0.###} × {rg.Y2 - rg.Y1:0.###} mm  ({rg.X1:0.###}, {rg.Y1:0.###})");
            Invalidate();
        }
        else if (trackDrag != null)
        {
            double g = Board.Rules.Grid, dx, dy;
            if (trackDrag.WholeSegment) { dx = Math.Round((WX(e.X) - trackDrag.Sx) / g) * g; dy = Math.Round((WY(e.Y) - trackDrag.Sy) / g) * g; }
            else
            {
                var (sx, sy) = SnapPt(e.Location);
                var t = trackDrag.Track; double ex = trackDrag.Moves.First(m => m.t == t).x, ey = trackDrag.Moves.First(m => m.t == t).y;
                dx = sx - ex; dy = sy - ey;
            }
            ManualRoute.DragTo(trackDrag, dx, dy);
            trackMoved |= Math.Abs(dx) + Math.Abs(dy) > 1e-9; Invalidate();
        }
        else if (rightComp is int rc && dragComp == null && rightDown is Point rd0 && Math.Abs(e.X - rd0.X) + Math.Abs(e.Y - rd0.Y) >= 5)
        {
            // 오른쪽 끌기 시작: 이 부품만 (선택 무리와 상관없이)
            BeforeEdit?.Invoke();
            var c = Board.Components[rc];
            dragComp = rc; dragMoved = false;
            dragStart = new() { [rc] = (c.X, c.Y) };
            OnMouseMove(e);
        }
        else if (dragComp != null)
        {
            // 끌기: 마우스가 움직인 거리만큼 한 칸(MoveStep: 1.27 / 0.635 / 0.3175 / 0.254mm) 단위로 옮김.
            //  누르기만 하거나 반 칸도 안 움직이면 제자리 (격자에 끌어당기지 않음). 격자 맞춤은 화살표 이동·회전·'격자에 맞추기' 때만
            double st = MoveStep;
            var (sx0, sy0) = dragStart[dragComp.Value];
            double tx = WX(e.X) + dragDx, ty = WY(e.Y) + dragDy;
            double dx = Math.Round((tx - sx0) / st) * st, dy = Math.Round((ty - sy0) / st) * st;
            foreach (var (i, (px, py)) in dragStart) { Board.Components[i].X = Math.Round((px + dx) * 10000) / 10000; Board.Components[i].Y = Math.Round((py + dy) * 10000) / 10000; }
            if (dx != 0 || dy != 0) dragMoved = true;
            Invalidate();
        }
        else if (boxStart != null) Invalidate();
        else if (manual != null) Invalidate();
        else if (pendingText != null) Invalidate();
        else if (!ManualMode && (SlotHover(e.Location) || CutoutHover(e.Location))) { }
        else if (!ManualMode)
        {
            // 영역 이름표·테두리·손잡이 위에서는 커서 모양으로 알려 줌
            var hr = HitRegion(e.Location);
            var cur = hr == null ? Cursors.Cross : hr.Value.mode switch
            {
                0 => Cursors.SizeAll, 1 or 5 => Cursors.SizeNWSE, 3 or 7 => Cursors.SizeNESW, 2 or 6 => Cursors.SizeNS, _ => Cursors.SizeWE,
            };
            if (Cursor != cur && (Cursor == Cursors.Cross || hr != null || Cursor == Cursors.SizeAll || Cursor == Cursors.SizeNWSE || Cursor == Cursors.SizeNESW || Cursor == Cursors.SizeNS || Cursor == Cursors.SizeWE)) Cursor = cur;
        }
    }
    /// <summary>드래그가 실제로 움직이지 않았으면 직전 스냅샷 취소 요청</summary>
    public event Action? CancelEdit;
    /// <summary>손잡이로 영역 크기를 바꿈 (놓은 뒤 한 번)</summary>
    public event Action? RegionResized;
    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (SlotMouseUp(e) || CutoutMouseUp(e)) { rightDown = null; panning = false; return; }
        if (textDrag != null)
        {
            textDrag = null;
            if (textMoved) BoardChanged?.Invoke(); else CancelEdit?.Invoke();
            SelectionChanged?.Invoke(); return;
        }
        if (refDrag != null)
        {
            refDrag = null;
            if (refMoved) BoardChanged?.Invoke(); else CancelEdit?.Invoke();
            SelectionChanged?.Invoke(); return;
        }
        if (regionMode >= 0)
        {
            bool resized = regionMode > 0 && regionMoved;
            regionMode = -1;
            if (regionMoved) BoardChanged?.Invoke(); else CancelEdit?.Invoke();
            if (resized) RegionResized?.Invoke();
            SelectionChanged?.Invoke(); return;
        }
        if (trackDrag != null)
        {
            if (trackMoved) { ManualRoute.EndDrag(Board!, trackDrag); trackDrag = null; BoardChanged?.Invoke(); }
            else { foreach (var a in trackDrag.Added) Board!.Tracks.Remove(a); trackDrag = null; CancelEdit?.Invoke(); }
            return;
        }
        bool rightDragged = rightComp != null && dragComp != null;
        if (dragComp != null) { if (dragMoved) BoardChanged?.Invoke(); else CancelEdit?.Invoke(); }
        dragComp = null; panning = false; rightComp = null;
        if (rightDragged) { rightDown = null; return; }
        if (TidyBoxMode && boxStart is Point tbs && Board != null)
        {
            boxStart = null;
            bool dragged = Math.Abs(e.X - tbs.X) + Math.Abs(e.Y - tbs.Y) >= 4;
            SetTidyBox(false);
            if (dragged) TidyBox(Math.Min(WX(tbs.X), WX(e.X)), Math.Min(WY(tbs.Y), WY(e.Y)), Math.Max(WX(tbs.X), WX(e.X)), Math.Max(WY(tbs.Y), WY(e.Y)));
            else Info?.Invoke("다듬기: 끌어서 구역을 고르세요 (F11 로 다시 시작)");
            Invalidate(); return;
        }
        if (boxStart is Point bs && Board != null)
        {
            if (Math.Abs(e.X - bs.X) + Math.Abs(e.Y - bs.Y) < 4) { boxStart = null; SelectionChanged?.Invoke(); Invalidate(); return; }   // 끌지 않은 클릭
            SelTrack = null;
            double x1 = Math.Min(WX(bs.X), WX(e.X)), x2 = Math.Max(WX(bs.X), WX(e.X)), y1 = Math.Min(WY(bs.Y), WY(e.Y)), y2 = Math.Max(WY(bs.Y), WY(e.Y));
            for (int i = 0; i < Board.Components.Count; i++)
            {
                var r = Board.Courtyard(Board.Components[i]);
                if (r.X1 >= x1 && r.X2 <= x2 && r.Y1 >= y1 && r.Y2 <= y2) SelComps.Add(i);
            }
            if (ShowGroups && !Kbd.Mods.HasFlag(Keys.Control)) foreach (var g in PartGroups.Expand(Board, SelComps.ToList())) SelComps.Add(g);   // 그룹 일부만 들어가도 그룹째
            SelComp = SelComps.Count > 0 ? SelComps.Last() : null;
            boxStart = null; SelectionChanged?.Invoke(); Invalidate();
        }
        // 우클릭(끌지 않고 놓음) → 부품 메뉴
        if (e.Button == MouseButtons.Right && rightDown is Point rd && Math.Abs(e.X - rd.X) + Math.Abs(e.Y - rd.Y) < 5 && Board != null && manual == null)
            ShowCompMenu(e.Location);
        rightDown = null;
    }
    Point? rightDown, boxStart;
    int? rightComp;
    ManualRoute.Drag? trackDrag; bool trackMoved;   // 오른쪽 버튼을 누른 부품 (끌면 이 부품만 이동)
    Dictionary<int, (double X, double Y)> dragStart = new();

    // 부품 우클릭 메뉴: 좌로 90° / 우로 90° / 180° 회전, 수동 위치
    void ShowCompMenu(Point at)
    {
        var ci = HitComp(WX(at.X), WY(at.Y));
        menuPad = HitPad(WX(at.X), WY(at.Y));
        if (ci == null && menuPad != null) ci = menuPad.CompIndex;
        if (ci == null) return;
        if (!SelComps.Contains(ci.Value))   // 선택된 무리 위에서 누르면 무리 전체에 적용
        {
            SelComps.Clear();
            foreach (var g in ShowGroups ? PartGroups.Expand(Board!, new[] { ci.Value }) : new List<int> { ci.Value }) SelComps.Add(g);
        }
        SelComp = ci; SelTrack = null; SelectionChanged?.Invoke(); Invalidate();
        var c = Board!.Components[ci.Value];
        if (UnderWine) { ShowRotatePopup(ci.Value, at); return; }   // Wine 에서는 ContextMenuStrip 이 DPI 오류로 죽음
        BuildCompMenu();
        menuComp = ci.Value;
        menuTitle!.Text = $"{c.Ref}  ({c.FpName})";
        menuFixed!.Checked = c.Locked;
        UpdateGroupMenu(ci.Value);
        menuFlip!.Text = c.Bottom ? "TOP 으로 옮기기 (지금 BOTTOM)" : "BOTTOM 으로 옮기기 (지금 TOP)";
        menuSwap!.Visible = menuSwapSep!.Visible = menuNet!.Visible = menuPad != null;
        if (menuPad != null) menuNet.Text = $"핀 넷 바꾸기… — {menuPad.Comp.Ref}.{PinSwap.PinOfPad(menuPad.Comp, menuPad.Idx)} ({Board.NetName(menuPad.Net)})";
        if (menuPad != null) menuSwap.Text = SwapMenuText(menuPad);
        compMenu!.Show(this, at);
    }
    static readonly bool UnderWine = DetectWine();
    static bool DetectWine()
    {
        try { using var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"Software\Wine"); return k != null; }
        catch { return false; }
    }
    ContextMenuStrip? compMenu; ToolStripLabel? menuTitle; ToolStripMenuItem[]? menuRot; ToolStripMenuItem? menuFixed, menuSwap, menuNet, menuFlip, menuGrpMake, menuGrpAdd, menuGrpRemove, menuGrpUngroup;
    void UpdateGroupMenu(int ci)
    {
        var sel = Selected();
        int g = PartGroups.GroupOf(Board!, ci);
        menuGrpMake!.Visible = sel.Count >= 2 && PartGroups.WholeGroup(Board!, sel) < 0;
        menuGrpMake.Text = $"그룹 만들기 (선택한 {sel.Count}개)";
        menuGrpAdd!.Visible = sel.Any(i => PartGroups.GroupOf(Board!, i) >= 0) && PartGroups.WholeGroup(Board!, sel) < 0 && sel.Select(i => PartGroups.GroupOf(Board!, i)).Distinct().Count() > 1;
        menuGrpRemove!.Visible = g >= 0;
        menuGrpRemove.Text = g >= 0 ? $"{Board!.Components[ci].Ref} 를 그룹 {Board.Groups[g].Name} 에서 빼기" : "그룹에서 빼기";
        menuGrpUngroup!.Visible = sel.Any(i => PartGroups.GroupOf(Board!, i) >= 0);
    }
    /// <summary>핀 우클릭 ▸ 핀 넷 바꾸기</summary>
    public event Action<PadWorld>? PinNetEditRequested; ToolStripSeparator? menuSwapSep; int menuComp;
    PadWorld? menuPad;

    // ---------- 핀 스왑: 첫 핀에서 '핀 스왑' → 둘째 핀에서 '핀 스왑' = 두 핀의 넷을 맞바꿈 ----------
    /// <summary>첫 번째로 고른 핀 (부품, 패드). null 이면 대기 중 아님</summary>
    public (int Comp, int Pad)? SwapFirst;
    /// <summary>두 핀이 정해짐: (부품A, 패드A, 부품B, 패드B)</summary>
    public event Action<int, int, int, int>? PinSwapRequested;
    string SwapMenuText(PadWorld p)
    {
        var who = $"{p.Comp.Ref}.{PinSwap.PinOfPad(p.Comp, p.Idx)} ({Board!.NetName(p.Net)})";
        if (SwapFirst is not (int fc, int fp)) return $"핀 스왑 — 첫 핀: {who}";
        if (fc == p.CompIndex && fp == p.Idx) return "핀 스왑 취소";
        var f = Board.Components[fc];
        return $"핀 스왑 — {f.Ref}.{PinSwap.PinOfPad(f, fp)} ↔ {who}";
    }
    /// <summary>이 패드에서 '핀 스왑': 첫 핀이면 기억, 둘째 핀이면 맞바꾸기 요청</summary>
    public void PinSwapAt(PadWorld p)
    {
        if (Board == null) return;
        if (SwapFirst is not (int fc, int fp))
        {
            SwapFirst = (p.CompIndex, p.Idx);
            Info?.Invoke($"핀 스왑: {p.Comp.Ref}.{PinSwap.PinOfPad(p.Comp, p.Idx)} 선택 — 바꿀 다른 핀 위에서 다시 '핀 스왑'(우클릭 메뉴 또는 S), Esc 취소");
        }
        else if (fc == p.CompIndex && fp == p.Idx) { SwapFirst = null; Info?.Invoke("핀 스왑 취소"); }
        else { SwapFirst = null; PinSwapRequested?.Invoke(fc, fp, p.CompIndex, p.Idx); }
        Invalidate();
    }
    /// <summary>S 키: 마우스 아래 핀에서 핀 스왑. 핀이 없으면 false</summary>
    public bool PinSwapAtCursor()
    {
        if (Board == null) return false;
        var p = HitPad(WX(mouse.X), WY(mouse.Y));
        if (p == null) return false;
        PinSwapAt(p); return true;
    }
    public bool CancelPinSwap() { if (SwapFirst == null) return false; SwapFirst = null; Info?.Invoke("핀 스왑 취소"); Invalidate(); return true; }
    void BuildCompMenu()
    {
        if (compMenu != null) return;
        compMenu = new ContextMenuStrip();
        menuTitle = new ToolStripLabel("") { Font = new Font(Font, FontStyle.Bold) };
        compMenu.Items.Add(menuTitle);
        compMenu.Items.Add(new ToolStripSeparator());
        menuRot = new ToolStripMenuItem[RotChoices.Length];
        for (int i = 0; i < RotChoices.Length; i++)
        {
            var (text, delta) = RotChoices[i];
            menuRot[i] = new ToolStripMenuItem(text);
            menuRot[i].Click += (_, _) => RotateBy(menuComp, delta);
            compMenu.Items.Add(menuRot[i]);
        }
        menuFlip = new ToolStripMenuItem("TOP ↔ BOTTOM 면 바꾸기") { ShortcutKeyDisplayString = "B" };
        menuFlip.Click += (_, _) => FlipSelected();
        compMenu.Items.Add(menuFlip);
        compMenu.Items.Add(new ToolStripSeparator());
        menuGrpMake = new ToolStripMenuItem("그룹 만들기") { ShortcutKeyDisplayString = "G" };
        menuGrpMake.Click += (_, _) => GroupSelected();
        menuGrpAdd = new ToolStripMenuItem("그룹에 추가");
        menuGrpAdd.Click += (_, _) => AddToGroupSelected();
        menuGrpRemove = new ToolStripMenuItem("이 부품을 그룹에서 빼기");
        menuGrpRemove.Click += (_, _) => RemoveFromGroup(new() { menuComp });
        menuGrpUngroup = new ToolStripMenuItem("그룹 풀기") { ShortcutKeyDisplayString = "Shift+G" };
        menuGrpUngroup.Click += (_, _) => UngroupSelected();
        compMenu.Items.AddRange(new ToolStripItem[] { menuGrpMake, menuGrpAdd, menuGrpRemove, menuGrpUngroup });
        compMenu.Items.Add(new ToolStripSeparator());
        menuFixed = new ToolStripMenuItem("고정 (자동배치에서 안 옮김)") { ShortcutKeyDisplayString = "K" };
        menuFixed.Click += (_, _) => SetFixed(menuComp, !Board!.Components[menuComp].Locked);
        compMenu.Items.Add(menuFixed);
        menuSwapSep = new ToolStripSeparator();
        compMenu.Items.Add(menuSwapSep);
        menuSwap = new ToolStripMenuItem("핀 스왑") { ShortcutKeyDisplayString = "S" };
        menuSwap.Click += (_, _) => { if (menuPad != null) PinSwapAt(menuPad); };
        compMenu.Items.Add(menuSwap);
        menuNet = new ToolStripMenuItem("핀 넷 바꾸기…");
        menuNet.Click += (_, _) => { if (menuPad != null) PinNetEditRequested?.Invoke(menuPad); };
        compMenu.Items.Add(menuNet);
    }
    /// <summary>수동 위치: 자동배치가 이 부품을 옮기지 않고 피해서 배치함</summary>
    public void SetFixed(int ci, bool on)
    {
        if (Board == null) return;
        var list = SelComps.Contains(ci) ? Selected() : new() { ci };
        if (list.All(i => Board.Components[i].Locked == on)) return;
        BeforeEdit?.Invoke();
        foreach (var i in list) Board.Components[i].Locked = on;
        string who = list.Count == 1 ? Board.Components[ci].Ref : $"{list.Count}개 부품";
        Info?.Invoke(on ? $"{who}: 수동 위치 — 자동배치에서 이 자리를 고정합니다" : $"{who}: 수동 위치 해제");
        BoardChanged?.Invoke();
    }
    // 대체 메뉴: 테두리 없는 작은 창에 회전 버튼 4개
    void ShowRotatePopup(int ci, Point at)
    {
        var c = Board!.Components[ci];
        var pop = new Form { FormBorderStyle = FormBorderStyle.FixedToolWindow, ShowInTaskbar = false, StartPosition = FormStartPosition.Manual,
            Text = c.Ref, ClientSize = new Size(160, (RotChoices.Length + 2) * 28 + 8), Location = PointToScreen(at), KeyPreview = true };
        int y = 4;
        foreach (var (text, delta) in RotChoices)
        {
            var b = new Button { Text = text, Left = 4, Top = y, Width = 152, Height = 26 };
            bool done = false;
            void Apply() { if (done) return; done = true; pop.Close(); RotateBy(ci, delta); }
            b.Click += (_, _) => Apply();
            b.MouseDown += (_, e) => { if (e.Button == MouseButtons.Left && b.Enabled) Apply(); };   // 비활성 창의 첫 클릭도 바로 적용
            pop.Controls.Add(b); y += 28;
        }
        var fl = new Button { Text = c.Bottom ? "TOP 으로 (B)" : "BOTTOM 으로 (B)", Left = 4, Top = y, Width = 152, Height = 26 };
        bool fldone = false;
        void DoFlip() { if (fldone) return; fldone = true; pop.Close(); FlipSelected(); }
        fl.Click += (_, _) => DoFlip();
        fl.MouseDown += (_, e) => { if (e.Button == MouseButtons.Left) DoFlip(); };
        pop.Controls.Add(fl); y += 28;
        var fx = new Button { Text = (c.Locked ? "● " : "") + "수동 위치 고정", Left = 4, Top = y, Width = 152, Height = 26 };
        bool fdone = false;
        void ToggleFixed() { if (fdone) return; fdone = true; pop.Close(); SetFixed(ci, !c.Locked); }
        fx.Click += (_, _) => ToggleFixed();
        fx.MouseDown += (_, e) => { if (e.Button == MouseButtons.Left) ToggleFixed(); };
        pop.Controls.Add(fx);
        if (menuPad is { } mp)
        {
            pop.ClientSize = new Size(pop.ClientSize.Width + 140, pop.ClientSize.Height + 56);
            foreach (Control cc in pop.Controls) cc.Width = pop.ClientSize.Width - 8;
            var sw = new Button { Text = SwapMenuText(mp), Left = 4, Top = y + 28, Width = pop.ClientSize.Width - 8, Height = 26 };
            bool sdone = false;
            void DoSwap() { if (sdone) return; sdone = true; pop.Close(); PinSwapAt(mp); }
            sw.Click += (_, _) => DoSwap();
            sw.MouseDown += (_, e) => { if (e.Button == MouseButtons.Left) DoSwap(); };
            pop.Controls.Add(sw);
            var ne = new Button { Text = "핀 넷 바꾸기…", Left = 4, Top = y + 56, Width = pop.ClientSize.Width - 8, Height = 26 };
            bool ndone = false;
            void DoNet() { if (ndone) return; ndone = true; pop.Close(); PinNetEditRequested?.Invoke(mp); }
            ne.Click += (_, _) => DoNet();
            ne.MouseDown += (_, e) => { if (e.Button == MouseButtons.Left) DoNet(); };
            pop.Controls.Add(ne);
        }
        pop.KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) pop.Close(); };
        pop.Deactivate += (_, _) => pop.Close();
        pop.FormClosed += (_, _) => pop.Dispose();
        pop.Shown += (_, _) => pop.Activate();
        pop.Show(FindForm());
    }
    // 우클릭 회전: 화면(y 아래) 기준 Rot +90 = 시계 방향(우로)
    static readonly (string Text, int Delta)[] RotChoices = { ("좌로 90° 회전", 270), ("우로 90° 회전", 90), ("180° 회전", 180), ("좌우 대칭 이동 (X)", -1), ("상하 대칭 이동 (Y)", -2) };
    /// <summary>부품(선택된 무리면 모두)을 delta 도만큼 돌림</summary>
    public void RotateBy(int ci, int delta)
    {
        if (Board == null) return;
        var list = SelComps.Contains(ci) ? Selected() : new() { ci };
        TransformGroup(list, delta);
    }

    /// <summary>
    /// 선택 묶음 변환: kind 90/180/270 = 회전(화면 기준 시계 방향), -1 = 좌우 대칭 이동, -2 = 상하 대칭 이동.
    /// 여러 개면 묶음 전체의 가운데를 기준으로 (서로의 배치 모양 유지), 하나면 제자리 회전.
    /// 대칭 이동은 위치만 뒤집고 부품 방향은 그대로 (부품 자체를 뒤집지는 않음 — 같은 면에 실장)
    /// </summary>
    public void TransformGroup(List<int> list, int kind)
    {
        if (Board == null || list.Count == 0) return;
        if (list.Count == 1 && kind < 0) { Info?.Invoke("대칭 이동은 부품을 2개 이상 선택했을 때 씁니다"); return; }
        BeforeEdit?.Invoke();
        if (list.Count == 1)
        {
            var c = Board.Components[list[0]]; c.Rot = (c.Rot + kind) % 360;
            if (Pin1Snap) (c.X, c.Y) = Board.SnapPin1(list[0], c.X, c.Y, MoveStep);   // 돌린 뒤에도 1번 핀이 격자 위에
            BoardChanged?.Invoke(); return;
        }
        double x1 = double.MaxValue, y1 = double.MaxValue, x2 = double.MinValue, y2 = double.MinValue;
        foreach (var i in list) { var r = Board.Courtyard(Board.Components[i]); x1 = Math.Min(x1, r.X1); y1 = Math.Min(y1, r.Y1); x2 = Math.Max(x2, r.X2); y2 = Math.Max(y2, r.Y2); }
        const double gs = 0.635;   // 가운데를 반 칸 격자에 맞춰, 1.27mm 격자 위 부품이 변환 뒤에도 격자 위에 남게
        double cx = Math.Round((x1 + x2) / 2 / gs) * gs, cy = Math.Round((y1 + y2) / 2 / gs) * gs;
        foreach (var i in list)
        {
            var c = Board.Components[i];
            double dx = c.X - cx, dy = c.Y - cy;
            if (kind > 0) { (dx, dy) = Board.RotPt(dx, dy, kind); c.Rot = (c.Rot + kind) % 360; }
            else if (kind == -1) dx = -dx;
            else dy = -dy;
            c.X = Math.Round((cx + dx) * 10000) / 10000; c.Y = Math.Round((cy + dy) * 10000) / 10000;
        }
        string what = kind switch { 90 => "우로 90° 회전", 270 => "좌로 90° 회전", 180 => "180° 회전", -1 => "좌우 대칭 이동", _ => "상하 대칭 이동" };
        Info?.Invoke($"{list.Count}개 부품 묶음째 {what} (배선은 다시 연결하세요)");
        BoardChanged?.Invoke();
    }
    /// <summary>
    /// B 키: 선택 부품을 TOP ↔ BOTTOM 으로 뒤집음 (제자리, 위에서 볼 때 좌우 거울).
    /// 여러 개를 골랐을 때 하나라도 TOP 이면 모두 BOTTOM 으로, 모두 BOTTOM 이면 모두 TOP 으로
    /// </summary>
    public bool FlipSelected()
    {
        if (Board != null && SelectedText is SilkText st)   // 실크 글자를 골랐으면 그 글자의 면을 바꿈
        {
            BeforeEdit?.Invoke();
            st.Bottom = !st.Bottom;
            Info?.Invoke($"실크 글자 '{st.Text}': {(st.Bottom ? "BOTTOM" : "TOP")} 실크로 옮김");
            BoardChanged?.Invoke(); SelectionChanged?.Invoke(); Invalidate();
            return true;
        }
        var list = Selected();
        if (Board == null || list.Count == 0) return false;
        bool toBottom = list.Any(i => !Board.Components[i].Bottom);
        BeforeEdit?.Invoke();
        if (PartGroups.WholeGroup(Board, list) >= 0)   // 그룹째 뒤집으면 배치도 거울처럼 (반대 면에서 본 모양 그대로)
        {
            var gb = PartGroups.Bounds(Board, PartGroups.WholeGroup(Board, list));
            const double gs = 0.635;
            double gcx = Math.Round((gb.X1 + gb.X2) / 2 / gs) * gs;
            foreach (var i in list) { var c = Board.Components[i]; c.X = Math.Round((2 * gcx - c.X) * 10000) / 10000; }
        }
        foreach (var i in list)
        {
            var c = Board.Components[i];
            if (c.Bottom == toBottom) continue;
            Board.FlipSide(i);
            if (Pin1Snap) (c.X, c.Y) = Board.SnapPin1(i, c.X, c.Y, MoveStep);   // 뒤집힌 1번 핀도 격자 위에
        }
        string who = list.Count == 1 ? Board.Components[list[0]].Ref : $"{list.Count}개 부품";
        Info?.Invoke($"{who}: {(toBottom ? "BOTTOM" : "TOP")} 면으로 옮김 (붙은 배선은 다시 연결하세요, Ctrl+Z 되돌리기)");
        BoardChanged?.Invoke();
        return true;
    }
    // ---------- 부품 그룹 ----------
    /// <summary>부품 그룹 표시·그룹째 고르기 (끄면 그룹을 무시하고 하나씩 고름)</summary>
    public bool ShowGroups = true;
    /// <summary>G: 고른 부품(2개 이상)으로 새 그룹</summary>
    public bool GroupSelected()
    {
        var list = Selected();
        if (Board == null || list.Count < 2) { Info?.Invoke("그룹 만들기: 부품을 2개 이상 고르세요 (Shift+클릭, 상자 선택)"); return false; }
        BeforeEdit?.Invoke();
        int g = PartGroups.Make(Board, list);
        Info?.Invoke($"그룹 {Board.Groups[g].Name} 만듦: {list.Count}개 부품 — 하나를 누르면 모두 골라져 함께 이동·회전(R)·면 바꾸기(B). Ctrl+클릭은 하나만");
        BoardChanged?.Invoke(); SelectionChanged?.Invoke(); Invalidate(); return true;
    }
    /// <summary>Shift+G (또는 Ctrl+Shift+G): 고른 부품이 든 그룹 풀기</summary>
    public bool UngroupSelected()
    {
        var list = Selected();
        if (Board == null || !list.Any(i => PartGroups.GroupOf(Board, i) >= 0)) { Info?.Invoke("그룹 풀기: 그룹에 든 부품을 고르세요"); return false; }
        BeforeEdit?.Invoke();
        int n = PartGroups.Ungroup(Board, list);
        Info?.Invoke($"그룹 {n}개 풂 (부품은 그대로)");
        BoardChanged?.Invoke(); SelectionChanged?.Invoke(); Invalidate(); return true;
    }
    /// <summary>그룹에 추가: 그룹 하나 + 더할 부품을 함께 고른 뒤 (Shift+클릭). 마지막에 누른 부품의 그룹이 우선</summary>
    public bool AddToGroupSelected()
    {
        var list = Selected();
        if (Board == null) return false;
        BeforeEdit?.Invoke();
        var (g, n) = PartGroups.Add(Board, list, SelComp);
        if (g < 0) { CancelEdit?.Invoke(); Info?.Invoke("그룹에 추가: 그룹(부품 하나를 누르면 그룹째 골라짐)과 더할 부품을 Shift+클릭으로 함께 고르세요"); return false; }
        if (n == 0) { CancelEdit?.Invoke(); Info?.Invoke("더할 부품이 없습니다 (모두 이미 그 그룹에 있음)"); return false; }
        Info?.Invoke($"그룹 {Board.Groups[g].Name} 에 {n}개 추가 (이제 {Board.Groups[g].Refs.Count}개)");
        BoardChanged?.Invoke(); SelectionChanged?.Invoke(); Invalidate(); return true;
    }
    /// <summary>부품을 그룹에서 빼기. comps = null 이면 선택에서: 그룹 전체가 골라져 있으면 마지막에 누른 부품만</summary>
    public bool RemoveFromGroup(List<int>? comps = null)
    {
        if (Board == null) return false;
        var list = comps ?? Selected();
        if (comps == null && PartGroups.WholeGroup(Board, list) >= 0) list = SelComp is int a ? new() { a } : new();
        list = list.Where(i => PartGroups.GroupOf(Board, i) >= 0).ToList();
        if (list.Count == 0) { Info?.Invoke("그룹에서 빼기: 그룹에 든 부품을 Ctrl+클릭으로 하나만 고르거나, 우클릭 ▸ 그룹에서 빼기"); return false; }
        BeforeEdit?.Invoke();
        string who = list.Count == 1 ? Board.Components[list[0]].Ref : $"{list.Count}개 부품";
        PartGroups.Remove(Board, list);
        Info?.Invoke($"{who}: 그룹에서 뺌");
        foreach (var i in list) SelComps.Remove(i);
        BoardChanged?.Invoke(); SelectionChanged?.Invoke(); Invalidate(); return true;
    }
    /// <summary>X / Y 키: 선택 부품 좌우 / 상하 대칭 이동</summary>
    public bool MirrorSelected(bool horizontal)
    {
        var list = Selected();
        if (Board == null || list.Count == 0) return false;
        TransformGroup(list, horizontal ? -1 : -2);
        return true;
    }
    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (Board == null) return;
        double f = e.Delta > 0 ? 1.2 : 1 / 1.2, x = WX(e.X), y = WY(e.Y);
        scale = Math.Clamp(scale * f, 1, 300);
        ox = e.X - x * scale; oy = e.Y - y * scale; Invalidate();
    }
    protected override bool IsInputKey(Keys keyData) => true;
    /// <summary>끌기·화면 이동·상자 선택 중이던 상태를 버림 (창이 다시 활성화될 때: 잠금·절전 뒤 마우스 버튼이 눌린 채로 남지 않게)</summary>
    public void ResetTransient()
    {
        bool any = panning || dragComp != null || boxStart != null || rightDown != null;
        panning = false; dragComp = null; boxStart = null; rightDown = null; rightComp = null;
        if (trackDrag != null) { foreach (var a in trackDrag.Added) if (!trackMoved) Board?.Tracks.Remove(a); trackDrag = null; any = true; }
        if (Capture) Capture = false;
        if (any) Invalidate();
    }

    // ---------- 수동 배선 ----------
    public void SetManualMode(bool on)
    {
        ManualMode = on; manual = null;
        if (!on && manualAnchor != null) { manualAnchor = null; SelNet = null; }
        Cursor = on ? Cursors.Hand : Cursors.Cross; Invalidate();
    }
    void ManualClick(Point pt, double x, double y, bool dbl)
    {
        var p = SnapPt(pt);
        if (manual == null)
        {
            var pad = HitPad(x, y);
            if (pad == null || pad.Net == 0) { Info?.Invoke("넷이 연결된 패드를 클릭하여 시작하세요"); return; }
            if (pad.Smd && ActiveLayer != pad.Side) SetActiveLayer(pad.Side);   // SMD 패드는 자기 면에서 시작
            BeforeEdit?.Invoke();
            manual = new Manual { Net = pad.Net, Layer = ActiveLayer };
            manual.Pts.Add((pad.X, pad.Y));
            manualAnchor = (pad.CompIndex, pad.Idx);
            SelNet = pad.Net; SelTrack = null;   // 이 핀과 이어질 핀들을 흰색으로
            Info?.Invoke($"수동배선: {Board!.NetName(pad.Net)} — 이어질 핀은 흰색. 다른 핀 위에서 A = 그 연결만 자동배선");
            return;
        }
        AddManualPoint(p);
        var end = HitPad(x, y);
        if (dbl || (end != null && end.Net == manual.Net && manual.Pts.Count > 1))
        {
            if (end != null && end.Net == manual.Net) manual.Pts[^1] = (end.X, end.Y);
            FinishManual(); return;
        }
        Invalidate();
    }
    void AddManualPoint((double x, double y) p)
    {
        var a = manual!.Pts[^1];
        if (Math.Abs(a.x - p.x) < 1e-6 && Math.Abs(a.y - p.y) < 1e-6) return;
        manual.Pts.Add(p);
    }
    void FlushManualSegs()
    {
        double w = Board!.NetWidth(manual!.Net);
        for (int i = 1; i < manual.Pts.Count; i++)
        {
            var a = manual.Pts[i - 1]; var c = manual.Pts[i];
            Board.Tracks.Add(new Track { Net = manual.Net, Layer = manual.Layer, X1 = a.x, Y1 = a.y, X2 = c.x, Y2 = c.y, W = w, Locked = true });
        }
        manual.Pts = new() { manual.Pts[^1] };
    }
    public void ManualVia()
    {
        if (manual == null || Board!.Rules.Layers == 1) return;
        AddManualPoint(SnapPt(mouse)); FlushManualSegs();
        var last = manual.Pts[0];
        Board.Vias.Add(new Via { Net = manual.Net, X = last.x, Y = last.y, D = Board.Rules.ViaDia, Drill = Board.Rules.ViaDrill, Locked = true });
        SetActiveLayer(1 - manual.Layer);
        Invalidate();
    }
    public void FinishManual()
    {
        if (manual == null) return;
        FlushManualSegs(); manual = null; BoardChanged?.Invoke();
    }
    public bool InManualRoute => manual != null;

    /// <summary>수동배선에서 마지막으로 시작한 핀 (A 키 자동 연결의 출발점)</summary>
    (int Comp, int Pad)? manualAnchor;
    /// <summary>A 키: 출발 핀 → 마우스 아래 핀 (같은 넷) 연결 하나만 자동배선 요청</summary>
    public event Action<int, int, int, int>? AutoConnectRequested;
    public bool AutoConnectAtCursor()
    {
        if (Board == null || !ManualMode) return false;
        var p = HitPad(WX(mouse.X), WY(mouse.Y));
        if (manualAnchor is not (int ac, int ap) || ac >= Board.Components.Count) { Info?.Invoke("A: 먼저 출발 핀을 클릭하세요 (수동배선 모드)"); return true; }
        if (p == null) { Info?.Invoke("A: 연결할 핀 위에 마우스를 두고 누르세요"); return true; }
        if (p.Net != Board.Components[ac].PadNet[ap]) { Info?.Invoke($"A: 다른 넷의 핀입니다 ({Board.NetName(p.Net)}) — 흰색 핀 중에서 고르세요"); return true; }
        if (manual != null) { FlushManualSegsIfAny(); manual = null; }   // 그리던 선은 놓은 곳까지만 남김
        AutoConnectRequested?.Invoke(ac, ap, p.CompIndex, p.Idx);
        return true;
    }
    void FlushManualSegsIfAny() { if (manual != null && manual.Pts.Count > 1) FlushManualSegs(); }

    // ---------- 편집 명령 ----------
    /// <summary>선택한 부품을 화살표 키로 이동 (연속으로 누르면 실행취소 한 번으로 묶음)</summary>
    public bool NudgeSelected(double dx, double dy)
    {
        if (NudgeSlot(dx, dy) || NudgeCutout(dx, dy)) return true;
        if (SelRef is int sri && Board != null && sri < Board.Components.Count)
        {
            if ((DateTime.Now - lastNudge).TotalSeconds > 1.5) BeforeEdit?.Invoke();
            lastNudge = DateTime.Now;
            var c = Board.Components[sri];
            var (x0, y0, _, _, _) = RefText.Box(c);
            RefText.SetWorld(c, Math.Round(x0 + dx, 4), Math.Round(y0 + dy, 4));
            Info?.Invoke($"{c.Ref} 번호 글자: ({x0 + dx:0.###}, {y0 + dy:0.###})");
            Invalidate();
            if (Nudged != null) Nudged(); else BoardChanged?.Invoke();
            return true;
        }
        if (Board != null && SelectedRegion is PlaceRegion nr)
        {
            // 영역 선택 중: 영역과 묶인 부품을 함께 한 칸씩
            if ((DateTime.Now - lastNudge).TotalSeconds > 1.5) BeforeEdit?.Invoke();
            lastNudge = DateTime.Now;
            PowerGroups.MoveRegion(Board, nr, dx, dy);
            Info?.Invoke($"{nr.Name}: ({nr.X1:0.###}, {nr.Y1:0.###})");
            if (Nudged != null) Nudged(); else BoardChanged?.Invoke();
            Invalidate(); return true;
        }
        var list = Selected();
        if (Board == null || list.Count == 0) return false;
        if ((DateTime.Now - lastNudge).TotalSeconds > 1.5) BeforeEdit?.Invoke();
        lastNudge = DateTime.Now;
        // 한 칸 이동이면: 첫 부품의 1번 핀(끄면 부품 중심)이 움직이는 방향으로 격자에 붙게 (나머지는 같은 만큼).
        //  격자에서 벗어나 있던 부품은 첫 화살표에서 격자 위로 옴. 마우스 끌기는 격자에 맞추지 않음
        double st = MoveStep;
        if (Math.Abs(Math.Abs(dx) - st) < 1e-9 || Math.Abs(Math.Abs(dy) - st) < 1e-9)
        {
            var c0 = Board.Components[list[0]];
            var (nx, ny) = Pin1Snap ? Board.SnapPin1(list[0], c0.X + dx, c0.Y + dy, st)
                                    : (Math.Round((c0.X + dx) / st) * st, Math.Round((c0.Y + dy) / st) * st);
            if (dx != 0) dx = nx - c0.X;
            if (dy != 0) dy = ny - c0.Y;
        }
        foreach (var i in list) { var c = Board.Components[i]; c.X = Math.Round((c.X + dx) * 10000) / 10000; c.Y = Math.Round((c.Y + dy) * 10000) / 10000; }
        // 화면만 바로 다시 그리고, 연결선·목록 갱신(무거움)은 키를 멈춘 뒤 한 번 (Nudged 받는 쪽에서 늦춰 처리)
        Invalidate();
        if (Nudged != null) Nudged(); else BoardChanged?.Invoke();
        return true;
    }
    DateTime lastNudge;
    /// <summary>고를 수 있는 이동 한 칸 (mm): 50 mil, 25 mil, 12.5 mil, 10 mil</summary>
    public static readonly double[] Steps = { 1.27, 0.635, 0.3175, 0.254 };
    public static string StepText(double st) => st switch { 1.27 => "1.27mm (50mil)", 0.635 => "0.635mm (25mil)", 0.3175 => "0.3175mm (12.5mil)", 0.254 => "0.254mm (10mil)", _ => $"{st}mm" };
    /// <summary>부품 이동 한 칸: 끌기 격자, 화살표 이동, 영역 이동·크기 조절에 씀</summary>
    public double MoveStep = 1.27;
    /// <summary>화살표·회전 때 1번 핀을 격자에 맞춤 (끄면 부품 중심). 마우스 끌기는 격자에 맞추지 않고 한 칸 단위로만 옮김</summary>
    public bool Pin1Snap = true;
    /// <summary>화살표 이동 때 (BoardChanged 대신): 받는 쪽이 갱신을 모아서 함</summary>
    public event Action? Nudged;
    /// <summary>선택한 부품의 수동 위치(고정) 켜기/끄기: 하나라도 안 고정이면 모두 고정, 아니면 모두 해제</summary>
    public bool ToggleFixedSelected()
    {
        var list = Selected();
        if (Board == null || list.Count == 0) return false;
        SetFixed(list[0], !list.All(i => Board.Components[i].Locked));
        return true;
    }

    /// <summary>고른 부품 번호 글자를 제자리에서 90° 돌림 (0 → 90 → 180 → 270)</summary>
    public bool RotateSelectedRef()
    {
        if (SelRef is not int sri || Board == null || sri >= Board.Components.Count) return false;
        BeforeEdit?.Invoke();
        var c = Board.Components[sri];
        var (x, y, _, h, r) = RefText.Box(c);
        RefText.SetWorld(c, x, y, (r + 90) % 360, h);
        BoardChanged?.Invoke(); Invalidate(); return true;
    }
    /// <summary>고른 부품 번호 글자(글자만 골랐으면 그것, 아니면 고른 부품들의 글자) 높이를 d mm 만큼</summary>
    public bool ResizeSelectedRef(double d)
    {
        if (Board == null) return false;
        var l = SelRef is int sri && sri < Board.Components.Count ? new List<int> { sri } : Selected();
        if (l.Count == 0) return false;
        BeforeEdit?.Invoke();
        foreach (int i in l)
        {
            var c = Board.Components[i];
            var (x, y, _, h, r) = RefText.Box(c);
            RefText.SetWorld(c, x, y, r, Math.Round(Math.Clamp(h + d, 0.3, 5), 2));
        }
        BoardChanged?.Invoke(); Invalidate(); return true;
    }
    public void RotateSelected()
    {
        if (RotateSelectedRef()) return;
        var list = Selected();
        if (Board == null || list.Count == 0) return;
        TransformGroup(list, 90);   // 여러 개면 묶음째 (서로의 배치 모양 유지)
    }
    // ---------- 배선 선택 넓히기 (E): 선분 → 핀 to 핀 구간 → 넷 전체 → 선분 ----------
    readonly HashSet<Track> selSet = new();
    readonly HashSet<Via> selVias = new();
    Track? selAnchor;
    TrackEdit.Span? selSpan;
    /// <summary>0 = 선분 하나, 1 = 핀 to 핀 구간, 2 = 넷 전체</summary>
    public int TrackSelLevel => SetValid ? selLevel : 0;
    int selLevel;
    bool SetValid => SelTrack != null && selAnchor == SelTrack;
    bool IsTrackSel(Track t) => t == SelTrack || (SetValid && selSet.Contains(t));
    public List<Track> SelectedTracks() => SetValid ? selSet.ToList() : SelTrack != null ? new() { SelTrack } : new();
    public TrackEdit.Span? SelectedSpan() =>
        SelTrack == null ? null : SetValid && selSpan != null ? selSpan : new TrackEdit.Span { Tracks = new() { SelTrack } };

    /// <summary>E: 선택을 한 단계 넓힘. 상태 문구를 돌려줌</summary>
    public string ExpandTrackSelection()
    {
        if (Board == null || SelTrack == null) return "E: 먼저 배선(트랙)을 하나 고르세요";
        int lv = SetValid ? (selLevel + 1) % 3 : 1;
        selAnchor = SelTrack; selLevel = lv; selSet.Clear(); selVias.Clear();
        selSpan = lv switch
        {
            1 => TrackEdit.PinToPin(Board, SelTrack),
            2 => TrackEdit.WholeNet(Board, SelTrack.Net),
            _ => new TrackEdit.Span { Tracks = new() { SelTrack } }
        };
        foreach (var t in selSpan.Tracks) selSet.Add(t);
        foreach (var v in selSpan.Vias) selVias.Add(v);
        Invalidate();
        return Describe();
    }

    public string Describe()
    {
        var s = SelectedSpan();
        if (Board == null || s == null) return "";
        string net = Board.NetName(SelTrack!.Net);
        var ws = s.Tracks.Select(t => Math.Round(t.W, 3)).Distinct().OrderBy(w => w).ToList();
        string w = ws.Count == 1 ? $"폭 {ws[0]}mm" : $"폭 {ws.First()}~{ws.Last()}mm";
        string what = TrackSelLevel switch { 1 => "핀 to 핀 구간", 2 => "넷 전체", _ => "선분" };
        string pins = TrackSelLevel == 1 ? (s.EndPads.Count == 2 ? $"  {s.EndPads[0].Comp.Ref}.{s.EndPads[0].Name} ↔ {s.EndPads[1].Comp.Ref}.{s.EndPads[1].Name}" : "  (한쪽 끝이 갈림길)") : "";
        int locked = s.Tracks.Count(t => t.Locked);
        return $"{what} — 넷 {net}, 트랙 {s.Tracks.Count}개{(s.Vias.Count > 0 ? $", 비아 {s.Vias.Count}개" : "")}, 길이 {s.Length:0.##}mm, {w}{(locked > 0 ? $", 잠김 {locked}" : "")}{pins}   [E 넓히기 · F11 다듬기 · Shift+W 두께 · +/- 0.05mm · K 잠금 · Shift+R 다시 배선 · Del 삭제]";
    }

    void AfterTrackEdit(bool keep)
    {
        if (!keep) { SelTrack = null; selAnchor = null; selSet.Clear(); selVias.Clear(); selSpan = null; }
        BoardChanged?.Invoke(); Invalidate();
    }

    public void DeleteSelectedTrack()
    {
        if (Board == null || SelTrack == null) return;
        BeforeEdit?.Invoke();
        var s = SelectedSpan()!;
        var (nt, nv) = TrackEdit.Delete(Board, s);
        Info?.Invoke($"배선 삭제: 트랙 {nt}개{(nv > 0 ? $", 비아 {nv}개" : "")} (Ctrl+Z 되돌리기)");
        AfterTrackEdit(false);
    }

    /// <summary>선택한 배선 두께를 w 로 (abs) 또는 w 만큼 더함 (delta)</summary>
    public bool SetSelectedWidth(double w, bool delta = false)
    {
        var ts = SelectedTracks();
        if (Board == null || ts.Count == 0) return false;
        BeforeEdit?.Invoke();
        foreach (var t in ts) t.W = Math.Round(Math.Clamp(delta ? t.W + w : w, 0.1, 10), 4);
        AfterTrackEdit(true);
        Info?.Invoke(Describe());
        return true;
    }

    public bool ToggleLockSelected()
    {
        var ts = SelectedTracks();
        if (Board == null || ts.Count == 0) return false;
        BeforeEdit?.Invoke();
        bool on = ts.Any(t => !t.Locked);
        foreach (var t in ts) t.Locked = on;
        if (SetValid) foreach (var v in selVias) v.Locked = on;
        AfterTrackEdit(true);
        Info?.Invoke((on ? "잠금: 자동배선이 지우거나 바꾸지 않음 — " : "잠금 풂 — ") + Describe());
        return true;
    }

    /// <summary>Shift+R: 핀 to 핀 구간을 지우고 두 핀 사이만 다시 자동배선</summary>
    public string RerouteSelected()
    {
        if (Board == null || SelTrack == null) return "Shift+R: 먼저 배선을 고르세요";
        var s = TrackSelLevel == 1 && selSpan != null ? selSpan : TrackEdit.PinToPin(Board, SelTrack);
        BeforeEdit?.Invoke();
        var (ok, msg) = TrackEdit.Reroute(Board, s);
        if (!ok) { CancelEdit?.Invoke(); return "다시 배선 못 함: " + msg; }
        AfterTrackEdit(false);
        return msg + " (Ctrl+Z 되돌리기)";
    }
    public void ClearSelection() { SelVia = null; SelPin = null; SelSlot = null; SelCutout = null; SelRef = null; SelText = null; SelRegion = null; SelComps.Clear(); SelComp = null; SelTrack = null; SelNet = null; SelectionChanged?.Invoke(); Invalidate(); }
}
