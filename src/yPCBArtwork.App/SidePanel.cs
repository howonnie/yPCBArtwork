// yPCBArtwork - 오른쪽 속성·기능 패널
//  위: 선택한 것(부품 / 배선 / 넷 / 없으면 보드)의 속성과 그 자리에서 고치기
//  아래: 메뉴 안에 숨어 있던 기능을 버튼·체크박스로 펼쳐 둠 (활성, 보기, 배치, 배선, 파일)
using YPcb.Core;

namespace YPcb.App;

public partial class MainForm
{
    readonly List<ToolStripMenuItem> viewToggles = new();
    ToolStripMenuItem menuSide = null!;
    Panel side = null!;
    FlowLayoutPanel selBox = null!;
    Label selTitle = null!;
    bool sidePanelSyncing;
    readonly List<Action> sideSync = new();
    string selKey = "";

    const int SideW = 268;

    void BuildSidePanel()
    {
        side = new Panel { Dock = DockStyle.Right, Width = SideW + 36, AutoScroll = true, BackColor = Color.FromArgb(245, 246, 248), Padding = new Padding(6, 4, 4, 4) };
        var flow = new FlowLayoutPanel { MaximumSize = new Size(SideW + 4, 0), FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Location = new Point(6, 4) };
        side.Controls.Add(flow);

        // 절 제목: 왼쪽 파란 막대 + 굵은 글자 + 아래 선 (어디서 절이 바뀌는지 한눈에)
        Label Head(string t)
        {
            var l = new Label { Text = t, AutoSize = false, Width = SideW, Height = 24, TextAlign = ContentAlignment.MiddleLeft, Font = new Font(Font.FontFamily, Font.Size + 0.5f, FontStyle.Bold), ForeColor = Color.FromArgb(30, 55, 110), Margin = new Padding(0, 10, 0, 3), Padding = new Padding(8, 0, 0, 0) };
            l.Paint += (_, e) =>
            {
                using var bar = new SolidBrush(Color.FromArgb(70, 120, 210)); e.Graphics.FillRectangle(bar, 0, 4, 4, l.Height - 8);
                using var p = new Pen(Color.FromArgb(200, 210, 228)); e.Graphics.DrawLine(p, 0, l.Height - 1, l.Width, l.Height - 1);
            };
            flow.Controls.Add(l); return l;
        }
        FlowLayoutPanel Row()
        {
            var r = new FlowLayoutPanel { Width = SideW, MaximumSize = new Size(SideW, 0), AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true, Margin = new Padding(0) };
            flow.Controls.Add(r); return r;
        }
        Button Btn(FlowLayoutPanel r, string t, Action a, string? tip = null, int w = 128)
        {
            var b = new Button { Text = t, Width = w, Height = 26, Margin = new Padding(0, 1, 4, 1), FlatStyle = FlatStyle.System };
            b.Click += (_, _) => { a(); view.Focus(); };
            if (tip != null) new ToolTip().SetToolTip(b, tip);
            r.Controls.Add(b); return b;
        }
        CheckBox Chk(FlowLayoutPanel r, string t, Func<bool> get, Action<bool> set, Color? col = null, string? tip = null, int w = 128)
        {
            var c = new CheckBox { Text = t, Width = w, Height = 22, Margin = new Padding(0, 0, 4, 0), Checked = get() };
            if (col is Color cc) c.ForeColor = cc;
            c.CheckedChanged += (_, _) => { if (!sidePanelSyncing && c.Checked != get()) { set(c.Checked); view.Focus(); } };
            if (tip != null) new ToolTip().SetToolTip(c, tip);
            sideSync.Add(() => c.Checked = get());
            r.Controls.Add(c); return c;
        }

        // ---- 선택 ----
        selTitle = Head("선택");
        selTitle.BackColor = Color.FromArgb(226, 236, 252); selTitle.Height = 28; selTitle.ForeColor = Color.FromArgb(20, 45, 100);
        selBox = new FlowLayoutPanel { Width = SideW, MaximumSize = new Size(SideW, 0), AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = new Padding(0) };
        flow.Controls.Add(selBox);

        // ---- 활성 ----
        Head("활성 레이어  L — 클릭할 때 먼저 고를 것");
        var ra = Row();
        RadioButton Rad(string t, Func<bool> get, Action set)
        {
            var r = new RadioButton { Text = t, Width = 82, Height = 22, Margin = new Padding(0, 0, 4, 0), Checked = get() };
            r.CheckedChanged += (_, _) => { if (!sidePanelSyncing && r.Checked && !get()) { set(); view.Focus(); } };
            sideSync.Add(() => r.Checked = get());
            ra.Controls.Add(r); return r;
        }
        Rad("TOP", () => !view.PartsActive && view.ActiveLayer == 0, () => view.SetActiveLayer(0)).ForeColor = Color.FromArgb(200, 50, 55);
        Rad("BOTTOM", () => !view.PartsActive && view.ActiveLayer == 1, () => view.SetActiveLayer(1)).ForeColor = Color.FromArgb(40, 110, 230);
        Rad("부품", () => view.PartsActive, () => view.SetPartsActive());

        // ---- 보기 ----
        Head("보기");
        var rv = Row();
        foreach (var it in viewToggles)
        {
            var mi = it;
            Chk(rv, mi.Text, () => mi.Checked, v => mi.Checked = v, mi.ForeColor == SystemColors.ControlText ? null : mi.ForeColor, mi.ToolTipText);
        }
        Btn(Row(), "화면 맞춤  Home", () => view.Fit());

        // ---- 배치 ----
        Head("배치");
        var rp = Row();
        Btn(rp, "자동배치  F6", AutoPlace);
        Btn(rp, "전원별 묶어 배치…", PowerGroupPlace, "전원 우선순위대로 부품을 묶어 영역별로 배치");
        Btn(rp, "영역대로 재배치", RegionsPlaceAll, "손으로 고친 전원 묶음 영역 그대로 모든 묶음을 다시 배치");
        Btn(rp, "묶음 영역 지우기", ClearRegions, "전원 묶음 영역만 지움 (부품은 그대로)");
        Btn(rp, "격자에 맞추기…", AlignToGrid, "이미 놓인 부품을 1.27 / 0.635 / 0.3175 / 0.254mm 격자에 맞춤");
        Btn(rp, "고정홀 넣기…", AddMountingHoles, "보드 네 귀퉁이 나사 구멍");
        Btn(rp, "컷아웃 사각형  U", () => StartHoleCutout(CutTool.Rect), "보드 안쪽 사각형 컷아웃 그리기 (끌기)");
        Btn(rp, "컷아웃 원", () => StartHoleCutout(CutTool.Circle), "보드 안쪽 원 컷아웃 그리기 (중심에서 끌기)");
        Btn(rp, "컷아웃 다각형", () => StartHoleCutout(CutTool.Polygon), "꼭짓점 클릭, 첫 점·더블클릭·Enter 로 닫기");
        Btn(rp, "동박 금지 영역", () => StartKeepout(CutTool.Rect), "트랙·비아·동박이 못 들어가는 자리 (구멍 아님, 부품은 놓을 수 있음). 사각형 끌기, U 로 원·다각형");
        Btn(rp, "슬롯홀  O", ToggleSlotTool, "길쭉한 구멍(슬롯)·둥근 구멍 그리기. 한쪽 끝에서 다른 쪽 끝까지 끌기");
        Btn(rp, "거버에서 배치…", ImportGerberPlacement, "예전 보드 거버를 읽어 같은 자리에 배치");
        var rps = Row();
        rps.Controls.Add(new Label { Text = "이동 한 칸  H", AutoSize = true, Margin = new Padding(0, 6, 4, 0) });
        var stepBox = new ComboBox { Width = 150, DropDownStyle = ComboBoxStyle.DropDownList, Margin = new Padding(0, 2, 0, 2) };
        foreach (var st in BoardView.Steps) stepBox.Items.Add(BoardView.StepText(st));
        stepBox.SelectedIndex = Math.Max(0, Array.IndexOf(BoardView.Steps, view.MoveStep));
        stepBox.SelectedIndexChanged += (_, _) => { if (!sidePanelSyncing && stepBox.SelectedIndex >= 0 && BoardView.Steps[stepBox.SelectedIndex] != view.MoveStep) { SetMoveStep(BoardView.Steps[stepBox.SelectedIndex]); view.Focus(); } };
        new ToolTip().SetToolTip(stepBox, "부품 끌기·화살표 이동·영역 이동의 한 칸. Shift+화살표 0.254mm, Ctrl+화살표 0.0254mm");
        sideSync.Add(() => stepBox.SelectedIndex = Math.Max(0, Array.IndexOf(BoardView.Steps, view.MoveStep)));
        rps.Controls.Add(stepBox);
        var rp2 = Row();
        Chk(rp2, "1번 핀 격자 맞춤", () => view.Pin1Snap, v => SetPin1Snap(v), null, "화살표·회전 때 1번 핀을 격자 위에 (마우스 끌기는 맞추지 않음)");
        Chk(rp2, "보드크기 자동", () => btnAutoSize.Checked, v => btnAutoSize.Checked = v, null, "자동배치 때 보드 크기 자동 결정");

        // ---- 실크 ----
        Head("실크 · 글자");
        var rs = Row();
        Btn(rs, "번호 글자 정리…", AutoRefs, "부품 번호 글자를 다른 부품·패드에 가리지 않는 자리로 (전체 또는 선택)");
        Btn(rs, "실크 글자 넣기  T", AddSilkText, "실크에 글자 넣기 (TOP/BOTTOM 선택, 클릭해 고르고 끌어 옮기기, 더블클릭 고치기, Del 지우기)");

        // ---- 배선 ----
        Head("배선");
        var rr = Row();
        Btn(rr, "자동배선  F7", StartRoute).Font = new Font(Font, FontStyle.Bold);
        Btn(rr, "수동배선  W", ToggleManual, "패드 클릭으로 시작, 클릭으로 꺾기, V: 비아, 더블클릭/Esc: 끝");
        Btn(rr, "배선 다듬기  F11", TidyCommand, "고른 배선을 0/45/90° 로 반듯하게 (안 골랐으면 구역을 끌어서 고름)");
        Btn(rr, "전체 다듬기  ⇧F11", TidyAllCommand, "보드의 모든 배선 다듬기");
        Btn(rr, "배선 삭제…", Unroute);
        Btn(rr, "동박 채우기/제거", TogglePour);
        Btn(rr, "티어드롭 넣기", AddTeardrops, "트랙이 패드·비아로 들어가는 끝을 물방울 모양으로 넓힘 (간격이 모자란 곳은 건너뜀)");
        Btn(rr, "티어드롭 지우기", RemoveTeardrops);

        // ---- 검사 ----
        Head("검사 · 도구");
        var rt = Row();
        Btn(rt, "DRC 검사  F8", RunDrc, "간격·겹침·보드 밖 검사");
        Btn(rt, "거리 재기  M", ToggleMeasure, "두 점(핀·비아·트랙 끝)을 클릭해 거리 재기");
        Btn(rt, "찾기  Ctrl+F", FindDialog, "부품 번호·값·넷 이름으로 찾아 그 자리로 이동");

        // ---- 파일 ----
        Head("파일");
        var rf = Row();
        Btn(rf, "저장 (Ctrl+S)", Save, "열어 둔 파일에 덮어씀 (이전 내용은 .bak)");
        Btn(rf, "다른 이름으로 저장…", SaveAs, "Ctrl+Shift+S");
        Btn(rf, "인쇄… (Ctrl+P)", ShowPrint);
        Btn(rf, "Gerber 출력…  F9", ExportGerber);
        Btn(rf, "BOM · 좌표 출력…", ExportAssembly, "부품 목록(BOM)과 부품 좌표(CPL) CSV — 조립 업체용");
        Btn(rf, "회로도 다시 읽기…", ReloadNetlistDialog, "고친 회로도의 연결만 반영 (배치 유지)");
        Btn(rf, "회로도에 변경 저장…", SaveBackToSchematic, "핀 스왑·풋프린트 변경을 ySchCAD 회로도(.ysch)에 옮겨 새 파일로 저장");

        Head("도움말");
        var rh = Row();
        Btn(rh, "사용설명서  F1", ShowManual);
        Btn(rh, "단축키 표  ⇧F1", ShowShortcuts);
        var hint = new Label { Text = "F4: 이 패널 숨기기/보이기", AutoSize = true, ForeColor = Color.Gray, Margin = new Padding(0, 10, 0, 0) };
        flow.Controls.Add(hint);
        UpdateSidePanel();
    }

    // ---------- 선택 속성 ----------
    void UpdateSidePanel()
    {
        if (side == null) return;
        sidePanelSyncing = true;
        try { foreach (var a in sideSync) a(); }
        finally { sidePanelSyncing = false; }
        SyncLeftBar();
        FillSelection();
    }

    static string F(double v) => v.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);

    void FillSelection()
    {
        if (selBox == null) return;
        // 같은 대상이면 입력 중인 칸을 지우지 않도록 값만 다시 그림 (대상이 바뀌었을 때만 새로 만듦)
        string key = board == null ? "none" : view.SelectedSlot != null ? "s" + view.SelSlot : view.SlotTool ? "st" : view.SelectedCutout != null ? "k" + view.SelCutout : view.CutoutTool != CutTool.None ? "kt" + view.CutoutTool : view.SelectedText != null ? "x" + view.SelText : view.SelectedRegion != null ? "r" + view.SelRegion : view.SelVia != null ? "v" + view.SelVia.GetHashCode() : view.SelTrack != null ? "t" + view.SelTrack.GetHashCode() + "/" + view.TrackSelLevel
            : view.SelComp is int ci ? "c" + ci + (view.SelPin is (int pc, int pp) ? $"p{pc}.{pp}" : "") : view.SelNet is int sn ? "n" + sn : "b";
        string sig = key + "|" + SelectionSignature();
        if (sig == selKey) return;
        selKey = sig;
        selBox.SuspendLayout();
        foreach (Control c in selBox.Controls) c.Dispose();
        selBox.Controls.Clear();

        Label Line(string t, Color? col = null)
        {
            var l = new Label { Text = t, AutoSize = true, MaximumSize = new Size(SideW, 0), Margin = new Padding(0, 1, 0, 1) };
            if (col is Color c) l.ForeColor = c;
            selBox.Controls.Add(l); return l;
        }
        // 이름 ─ 값 한 줄 (이름은 회색 고정 폭, 값은 진하게) → 속성을 표처럼 읽기 쉽게
        Label KV(string k, string v, Color? vc = null, bool bold = false)
        {
            var row = new FlowLayoutPanel { Width = SideW, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = new Padding(0, 0, 0, 0) };
            row.Controls.Add(new Label { Text = k, AutoSize = false, Width = 64, Height = 18, ForeColor = Color.FromArgb(110, 118, 135), Margin = new Padding(0, 1, 2, 1), TextAlign = ContentAlignment.MiddleLeft });
            var lv = new Label { Text = v, AutoSize = true, MaximumSize = new Size(SideW - 68, 0), Margin = new Padding(0, 2, 0, 1), ForeColor = vc ?? Color.FromArgb(25, 28, 35) };
            if (bold) lv.Font = new Font(Font, FontStyle.Bold);
            row.Controls.Add(lv);
            selBox.Controls.Add(row); return lv;
        }
        // 눈에 띄는 카드 (고른 핀처럼 지금 가장 중요한 것)
        FlowLayoutPanel Card(Color back)
        {
            var c = new FlowLayoutPanel { Width = SideW, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = back, Padding = new Padding(6, 4, 4, 5), Margin = new Padding(0, 4, 0, 4) };
            selBox.Controls.Add(c); return c;
        }
        Label Sub(string t)
        {
            var l = new Label { Text = t, AutoSize = false, Width = SideW, Height = 18, TextAlign = ContentAlignment.BottomLeft, Font = new Font(Font.FontFamily, Font.Size - 0.5f, FontStyle.Bold), ForeColor = Color.FromArgb(90, 100, 130), Margin = new Padding(0, 7, 0, 1) };
            l.Paint += (_, e) => { using var p = new Pen(Color.FromArgb(215, 220, 230)) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dot }; e.Graphics.DrawLine(p, 0, l.Height - 1, l.Width, l.Height - 1); };
            selBox.Controls.Add(l); return l;
        }
        FlowLayoutPanel R() { var r = new FlowLayoutPanel { Width = SideW, MaximumSize = new Size(SideW, 0), AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true, Margin = new Padding(0, 2, 0, 0) }; selBox.Controls.Add(r); return r; }
        Button B(FlowLayoutPanel r, string t, Action a, int w = 84)
        {
            var b = new Button { Text = t, Width = w, Height = 25, Margin = new Padding(0, 1, 3, 1), FlatStyle = FlatStyle.System };
            b.Click += (_, _) => { a(); view.Focus(); }; r.Controls.Add(b); return b;
        }
        TextBox Field(FlowLayoutPanel r, string label, string val, int w = 58)
        {
            r.Controls.Add(new Label { Text = label, AutoSize = true, Margin = new Padding(0, 5, 2, 0) });
            var tb = new TextBox { Text = val, Width = w, ImeMode = ImeMode.Alpha, Margin = new Padding(0, 1, 6, 1) };
            r.Controls.Add(tb); return tb;
        }

        // 고른 핀 카드: 핀 번호·이름, 넷, 위치·크기, 같은 넷 핀, 연결 상태
        void PinCard(PadWorld p)
        {
            var b = board!;
            var card = Card(Color.FromArgb(255, 246, 214));
            Label CL(string t, Color? col = null, bool bold = false, float size = 0)
            {
                var l = new Label { Text = t, AutoSize = true, MaximumSize = new Size(SideW - 12, 0), Margin = new Padding(0, 1, 0, 1), ForeColor = col ?? Color.FromArgb(30, 30, 30) };
                if (bold || size > 0) l.Font = new Font(Font.FontFamily, size > 0 ? size : Font.Size, bold ? FontStyle.Bold : FontStyle.Regular);
                card.Controls.Add(l); return l;
            }
            string pin = PinSwap.PinOfPad(p.Comp, p.Idx);
            CL($"핀  {p.Comp.Ref}.{pin}", Color.FromArgb(120, 70, 0), true, Font.Size + 1.5f);
            if (pin != p.Name) CL($"패드 번호  {p.Name}", Color.DimGray);
            var net = b.NetById(p.Net);
            CL("넷  " + (p.Net == 0 ? "(연결 없음)" : b.NetName(p.Net)) + (net != null && b.IsPowerNet(net) ? "  · 전원" : ""), Color.FromArgb(20, 60, 140), true);
            CL($"위치  X {F(p.X)}   Y {F(p.Y)} mm", Color.FromArgb(40, 40, 40));
            string shape = p.Shape switch { PadShape.Circle => "원", PadShape.Oval => "타원", _ => "사각" };
            CL(p.Smd ? $"SMD {shape} {F(p.W)} × {F(p.H)} mm · {(p.Side == 1 ? "BOTTOM" : "TOP")}" : $"스루홀 {shape} {F(p.W)} × {F(p.H)} mm · 드릴 {F(p.Drill)}", Color.FromArgb(40, 40, 40));
            if (net != null && net.Pads.Count > 1)
            {
                var others = net.Pads.Where(q => !(q.Comp == p.CompIndex && q.Pad == p.Idx)).Select(q => b.Components[q.Comp].Ref + "." + PinSwap.PinOfPad(b.Components[q.Comp], q.Pad)).ToList();
                CL($"같은 넷 핀 {others.Count}개: " + string.Join(", ", others.Take(10)) + (others.Count > 10 ? " …" : ""), Color.FromArgb(70, 70, 70));
                bool done = !(view.Rats?.Rats.Any(r => r.Net == p.Net) ?? false);
                CL(done ? "✔ 이 넷은 모두 배선됨" : "● 이 넷에 아직 안 이은 연결이 있음 (노란 선)", done ? Color.FromArgb(20, 130, 60) : Color.FromArgb(190, 120, 0));
            }
            var rp = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true, MaximumSize = new Size(SideW - 10, 0), Margin = new Padding(0, 3, 0, 0), BackColor = card.BackColor };
            card.Controls.Add(rp);
            void PB(string t, Action a, int w) { var bt = new Button { Text = t, Width = w, Height = 25, Margin = new Padding(0, 1, 3, 1), FlatStyle = FlatStyle.System }; bt.Click += (_, _) => { a(); view.Focus(); }; rp.Controls.Add(bt); }
            if (p.Net != 0) PB("넷 강조", () => { view.SelNet = p.Net; view.Invalidate(); }, 70);
            PB("넷 바꾸기…", () => EditPinNet(p), 84);
            PB("핀 스왑  S", () => view.PinSwapAt(p), 84);
        }

        if (board == null) { selTitle.Text = "선택"; Line("보드가 없습니다. 파일 ▸ EDF 열기 / 프로젝트 열기", Color.Gray); }
        else if (view.SelectedSlot is SlotHole sh)
        {
            selTitle.Text = $"선택: 슬롯홀 {view.SelSlot + 1}";
            Line(sh.ToString());
            var r1 = R(); var fx = Field(r1, "X", F(sh.Cx)); var fy = Field(r1, "Y", F(sh.Cy));
            var r2 = R(); var fw = Field(r2, "폭", F(sh.W)); var fl = Field(r2, "길이", F(sh.Length));
            var r3 = R(); var fa = Field(r3, "각도", F(sh.Angle));
            var cp = new CheckBox { Text = "도금", Checked = sh.Plated, AutoSize = true, Margin = new Padding(0, 4, 6, 0) }; r3.Controls.Add(cp);
            var r4 = R(); var fr = Field(r4, "링 폭", F(sh.Ring));
            Line("X, Y = 가운데, 길이 = 끝~끝 (= 폭이면 둥근 구멍), 각도 0 = 가로 (mm, °)", Color.Gray);
            void ApplySlot()
            {
                if (!TextNorm.TryNum(fx.Text, out var x) || !TextNorm.TryNum(fy.Text, out var y) || !TextNorm.TryNum(fw.Text, out var w) || !TextNorm.TryNum(fl.Text, out var l)
                    || !TextNorm.TryNum(fa.Text, out var a) || !TextNorm.TryNum(fr.Text, out var ring) || w < 0.1 || l < w - 1e-9 || ring < 0)
                { stInfo.Text = "슬롯홀 숫자를 확인하세요 (폭 ≥ 0.1, 길이 ≥ 폭, 링 폭 ≥ 0)"; return; }
                Snapshot();
                sh.W = Math.Round(w, 4); sh.Plated = cp.Checked; sh.Ring = Math.Round(ring, 4); sh.SetCenter(x, y, l, a);
                RefreshAll(); view.Invalidate();
            }
            foreach (var tb in new[] { fx, fy, fw, fl, fa, fr }) tb.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { ApplySlot(); e.SuppressKeyPress = true; } };
            cp.CheckedChanged += (_, _) => ApplySlot();
            var rb = R();
            B(rb, "적용  Enter", ApplySlot, 128);
            B(rb, "삭제  Del", () => view.DeleteSelectedSlot(), 128);
            var rb2 = R();
            B(rb2, "넓게  +", () => view.ResizeSelectedSlot(0.1), 62);
            B(rb2, "좁게  -", () => view.ResizeSelectedSlot(-0.1), 62);
            Line("끌어서 옮기기, 두 끝 손잡이로 길이·방향, 화살표로 한 칸씩. 비도금은 둘레 '외곽 여유', 도금은 링에서 '클리어런스' 만큼 배선·동박이 피해 갑니다", Color.Gray);
        }
        else if (view.SlotTool)
        {
            selTitle.Text = "슬롯홀 그리기";
            Line("한쪽 끝 중심을 누르고 다른 쪽 끝까지 끄세요. 클릭만 하면 둥근 구멍.");
            var r1 = R(); var fw = Field(r1, "폭", F(BoardView.SlotW));
            var cp = new CheckBox { Text = "도금", Checked = BoardView.SlotPlated, AutoSize = true, Margin = new Padding(0, 4, 6, 0) }; r1.Controls.Add(cp);
            var r2 = R(); var fr = Field(r2, "링 폭", F(BoardView.SlotRing));
            void ApplyTool()
            {
                if (TextNorm.TryNum(fw.Text, out var w) && w >= 0.1) BoardView.SlotW = Math.Round(w, 3); else fw.Text = F(BoardView.SlotW);
                if (TextNorm.TryNum(fr.Text, out var ring) && ring >= 0) BoardView.SlotRing = Math.Round(ring, 3); else fr.Text = F(BoardView.SlotRing);
                BoardView.SlotPlated = cp.Checked;
                stInfo.Text = $"새 슬롯홀: 폭 {BoardView.SlotW:0.###}mm, {(BoardView.SlotPlated ? $"도금 (링 {BoardView.SlotRing:0.###})" : "비도금")}";
            }
            foreach (var tb in new[] { fw, fr }) { tb.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { ApplyTool(); e.SuppressKeyPress = true; view.Focus(); } }; tb.Leave += (_, _) => ApplyTool(); }
            cp.CheckedChanged += (_, _) => ApplyTool();
            Line($"격자: 이동 한 칸 {BoardView.StepText(view.MoveStep)} (H 로 바꿈), Ctrl 누르면 0.05mm", Color.Gray);
            var rb = R();
            B(rb, "숫자로 넣기…", AddSlotByNumbers, 100);
            B(rb, "끝  Esc", () => { view.SetSlotTool(false); UpdateSidePanel(); }, 70);
        }
        else if (view.SelectedCutout is Cutout cut)
        {
            selTitle.Text = $"선택: {(cut.Keepout ? "금지 영역" : "컷아웃")} {view.SelCutout + 1} ({cut.Kind})";
            Line(cut.ToString());
            var ck = new CheckBox { Text = "동박 금지 영역 (구멍 아님)", Checked = cut.Keepout, AutoSize = true, Margin = new Padding(0, 2, 0, 2) };
            new ToolTip().SetToolTip(ck, "켜면 보드를 따내지 않고 트랙·비아·동박 채우기만 못 들어가게 합니다 (안테나 아래, 나사 머리 자리 등). 부품은 놓을 수 있고 Gerber 외곽에 나가지 않습니다");
            ck.CheckedChanged += (_, _) =>
            {
                if (ck.Checked == cut.Keepout) return;
                Snapshot(); cut.Keepout = ck.Checked;
                stInfo.Text = cut.Keepout ? "금지 영역으로 바꿈 — 동박을 채웠다면 다시 채우세요" : "보드 안쪽 컷아웃(구멍)으로 바꿈";
                RefreshAll(); view.Invalidate(); UpdateSidePanel();
            };
            selBox.Controls.Add(ck);
            TextBox[] fs; Func<bool> apply;
            if (cut.Shape == CutoutShape.Rect)
            {
                var r1 = R(); var fx = Field(r1, "X", F(cut.X1)); var fy = Field(r1, "Y", F(cut.Y1));
                var r2 = R(); var fw = Field(r2, "가로", F(cut.X2 - cut.X1)); var fh = Field(r2, "세로", F(cut.Y2 - cut.Y1));
                Line("X, Y = 왼쪽 위 모서리 (mm)", Color.Gray);
                fs = new[] { fx, fy, fw, fh };
                apply = () =>
                {
                    if (!TextNorm.TryNum(fx.Text, out var x) || !TextNorm.TryNum(fy.Text, out var y) || !TextNorm.TryNum(fw.Text, out var w) || !TextNorm.TryNum(fh.Text, out var h) || w <= 0.01 || h <= 0.01) return false;
                    cut.X1 = x; cut.Y1 = y; cut.X2 = x + w; cut.Y2 = y + h; return true;
                };
            }
            else if (cut.Shape == CutoutShape.Circle)
            {
                var r1 = R(); var fx = Field(r1, "X", F(cut.X)); var fy = Field(r1, "Y", F(cut.Y));
                var r2 = R(); var fd = Field(r2, "지름", F(2 * cut.R));
                Line("X, Y = 중심 (mm)", Color.Gray);
                fs = new[] { fx, fy, fd };
                apply = () =>
                {
                    if (!TextNorm.TryNum(fx.Text, out var x) || !TextNorm.TryNum(fy.Text, out var y) || !TextNorm.TryNum(fd.Text, out var d) || d <= 0.01) return false;
                    cut.X = x; cut.Y = y; cut.R = d / 2; return true;
                };
            }
            else
            {
                selBox.Controls.Add(new Label { Text = "꼭짓점 (x,y 를 ; 또는 줄로 나눔, mm)", AutoSize = true, Margin = new Padding(0, 4, 0, 1) });
                var fp = new TextBox { Multiline = true, ScrollBars = ScrollBars.Vertical, Width = SideW, Height = 96, ImeMode = ImeMode.Alpha, Text = cut.PointsText().Replace("; ", "\r\n") };
                selBox.Controls.Add(fp);
                Line("손잡이 끌기 = 꼭짓점 옮기기, 변 더블클릭 = 넣기, 꼭짓점 더블클릭 = 빼기. 칸 안에서는 Ctrl+Enter = 적용", Color.Gray);
                fs = new[] { fp };
                apply = () => { var pts = Cutout.ParsePoints(fp.Text); if (pts == null) return false; cut.Pts = pts; return cut.Valid; };
            }
            void ApplyCut()
            {
                var before = cut.Clone();
                if (!apply() || !cut.Valid)
                {
                    cut.Shape = before.Shape; cut.X1 = before.X1; cut.Y1 = before.Y1; cut.X2 = before.X2; cut.Y2 = before.Y2; cut.X = before.X; cut.Y = before.Y; cut.R = before.R; cut.Pts = before.Pts;
                    stInfo.Text = "컷아웃 치수를 확인하세요 (숫자, 크기 > 0, 다각형은 꼭짓점 3개 이상)"; return;
                }
                var after = cut.Clone();
                cut.Shape = before.Shape; cut.X1 = before.X1; cut.Y1 = before.Y1; cut.X2 = before.X2; cut.Y2 = before.Y2; cut.X = before.X; cut.Y = before.Y; cut.R = before.R; cut.Pts = before.Pts;
                Snapshot();
                cut.X1 = after.X1; cut.Y1 = after.Y1; cut.X2 = after.X2; cut.Y2 = after.Y2; cut.X = after.X; cut.Y = after.Y; cut.R = after.R; cut.Pts = after.Pts; cut.RoundAll();
                RefreshAll(); view.Invalidate();
            }
            foreach (var tb in fs) tb.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter && (!tb.Multiline || e.Control)) { ApplyCut(); e.SuppressKeyPress = true; } };
            var rb = R();
            B(rb, "적용  Enter", ApplyCut, 128);
            B(rb, "삭제  Del", () => view.DeleteSelectedCutout(), 128);
            Line("끌어서 옮기기, 손잡이로 크기·모양, 화살표로 한 칸씩. 자동배치·배선·동박이 둘레 '외곽 여유' 만큼 피해 갑니다", Color.Gray);
        }
        else if (view.CutoutTool != CutTool.None)
        {
            selTitle.Text = (BoardView.NewKeepout ? "동박 금지 영역 그리기: " : "컷아웃 그리기: ") + BoardView.CutToolText(view.CutoutTool);
            Line(view.CutoutTool switch
            {
                CutTool.Rect => "한 모서리에서 맞은편 모서리까지 끄세요.",
                CutTool.Circle => "중심을 누르고 반지름만큼 끄세요.",
                _ => "꼭짓점을 차례로 클릭하고 첫 점 클릭·더블클릭·Enter 로 닫으세요. Backspace = 마지막 점 빼기.",
            });
            Line($"격자: 이동 한 칸 {BoardView.StepText(view.MoveStep)} (H 로 바꿈), Ctrl 누르면 0.05mm", Color.Gray);
            var rb = R();
            B(rb, "사각형", () => StartCutout(CutTool.Rect), 62);
            B(rb, "원", () => StartCutout(CutTool.Circle), 50);
            B(rb, "다각형", () => StartCutout(CutTool.Polygon), 62);
            B(rb, "끝  Esc", () => { view.SetCutoutTool(CutTool.None); UpdateSidePanel(); }, 70);
        }
        else if (view.SelectedText is SilkText stx)
        {
            selTitle.Text = "선택: 실크 글자";
            var rt = R();
            var tTxt = Field(rt, "글자", stx.Text, 200);
            var rt2 = R();
            var tH = Field(rt2, "높이", F(stx.H), 50);
            rt2.Controls.Add(new Label { Text = "회전", AutoSize = true, Margin = new Padding(0, 5, 2, 0) });
            var tRot = new ComboBox { Width = 58, DropDownStyle = ComboBoxStyle.DropDownList, Margin = new Padding(0, 1, 6, 1) };
            tRot.Items.AddRange(new object[] { "0", "90", "180", "270" }); tRot.SelectedItem = stx.Rot.ToString();
            rt2.Controls.Add(tRot);
            var rt3 = R();
            var tX = Field(rt3, "X", F(stx.X)); var tY = Field(rt3, "Y", F(stx.Y));
            void ApplyText()
            {
                if (tTxt.Text.Trim().Length == 0 || !TextNorm.TryNum(tH.Text, out var h) || h < 0.5 || h > 20 || !TextNorm.TryNum(tX.Text, out var x) || !TextNorm.TryNum(tY.Text, out var y))
                { stInfo.Text = "글자, 높이(0.5~20mm), X, Y 를 확인하세요"; return; }
                Snapshot();
                stx.Text = tTxt.Text.Trim(); stx.H = Math.Round(h, 3); stx.Rot = int.Parse((string)tRot.SelectedItem!); stx.X = Math.Round(x, 4); stx.Y = Math.Round(y, 4);
                RefreshAll(); view.Invalidate();
            }
            foreach (var tb in new[] { tTxt, tH, tX, tY }) tb.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { ApplyText(); e.SuppressKeyPress = true; } };
            var missing = stx.Text.Where(c => !Gerber.HasGlyph(c)).Distinct().ToList();
            if (missing.Count > 0) Line("실크에 안 나오는 글자: " + string.Join(" ", missing), Color.FromArgb(200, 80, 0));
            Line("끌어서 옮기기, 더블클릭으로 고치기", Color.Gray);
            var rb3 = R();
            B(rb3, "적용  Enter", ApplyText, 128);
            B(rb3, "삭제  Del", () => view.DeleteSelectedText(), 128);
            var rb4 = R();
            B(rb4, stx.Bottom ? "TOP 실크로 옮기기  B" : "BOTTOM 실크로 옮기기  B", () => view.FlipSelected(), 180);
            Line($"면  {(stx.Bottom ? "BOTTOM 실크 (거울 글자)" : "TOP 실크")}", stx.Bottom ? Color.FromArgb(190, 90, 20) : (Color?)null);
        }
        else if (view.SelRef is int rci && rci < board.Components.Count)
        {
            var c = board.Components[rci];
            selTitle.Text = "선택: 부품 번호 글자 " + c.Ref;
            var (rx, ry, _, rh, rr) = RefText.Box(c);
            Line($"{c.Ref}  {c.Value} 의 번호 글자 ({(c.Bottom ? "BOTTOM" : "TOP")} 실크)", Color.FromArgb(30, 30, 30)).Font = new Font(Font, FontStyle.Bold);
            var r1 = R();
            var fH = Field(r1, "높이", F(rh), 50);
            r1.Controls.Add(new Label { Text = "회전", AutoSize = true, Margin = new Padding(0, 5, 2, 0) });
            var fRot = new ComboBox { Width = 58, DropDownStyle = ComboBoxStyle.DropDownList, Margin = new Padding(0, 1, 6, 1) };
            fRot.Items.AddRange(new object[] { "0", "90", "180", "270" }); fRot.SelectedItem = (((rr % 360) + 360) % 360).ToString();
            r1.Controls.Add(fRot);
            var r2 = R();
            var fX = Field(r2, "X", F(rx)); var fY = Field(r2, "Y", F(ry));
            void ApplyRef()
            {
                if (!TextNorm.TryNum(fH.Text, out var h) || h < 0.3 || h > 5 || !TextNorm.TryNum(fX.Text, out var x) || !TextNorm.TryNum(fY.Text, out var y))
                { stInfo.Text = "높이(0.3~5mm), X, Y 를 확인하세요"; return; }
                Snapshot();
                RefText.SetWorld(c, Math.Round(x, 4), Math.Round(y, 4), int.Parse((string)fRot.SelectedItem!), Math.Round(h, 2));
                RefreshAll(); view.Invalidate();
            }
            foreach (var tb in new[] { fH, fX, fY }) tb.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { ApplyRef(); e.SuppressKeyPress = true; } };
            fRot.SelectionChangeCommitted += (_, _) => ApplyRef();
            var r3 = R();
            B(r3, "적용  Enter", ApplyRef, 84);
            B(r3, "90° 돌리기  R", () => view.RotateSelectedRef(), 100);
            var r4 = R();
            B(r4, "크게  +", () => view.ResizeSelectedRef(0.1), 62);
            B(r4, "작게  -", () => view.ResizeSelectedRef(-0.1), 62);
            B(r4, "기본 위치", () => { view.ResetRefSelected(); }, 76);
            var r5 = R();
            B(r5, "자동 위치", () => AutoRefsFor(new List<int> { rci }), 84);
            B(r5, "부품 고르기", () => { view.SelectOne(rci); view.Invalidate(); UpdateSidePanel(); }, 84);
            Line("끌어서 옮기기 · 화살표 0.254mm (Shift/Ctrl 0.05mm) · R 90° 회전 · +/- 높이 0.1mm · Esc 풀기", Color.Gray);
        }
        else if (view.SelectedRegion is PlaceRegion pr)
        {
            selTitle.Text = "선택: 전원 묶음 영역 " + pr.Name;
            if (pr.Net != "") Line($"전원 넷  {pr.Net}");
            Line($"크기  {pr.X2 - pr.X1:0.###} × {pr.Y2 - pr.Y1:0.###} mm");
            Line($"위치  ({pr.X1:0.###}, {pr.Y1:0.###}) ~ ({pr.X2:0.###}, {pr.Y2:0.###})");
            var mem = PowerGroups.Members(board, pr);
            int outside = mem.Count(i => { var cy = Board.Courtyard(board.Components[i]); return cy.X1 < pr.X1 - 0.01 || cy.X2 > pr.X2 + 0.01 || cy.Y1 < pr.Y1 - 0.01 || cy.Y2 > pr.Y2 + 0.01; });
            Line($"묶인 부품  {mem.Count}개" + (outside > 0 ? $"  (영역 밖 {outside}개)" : ""), outside > 0 ? Color.FromArgb(200, 80, 0) : null);
            Line(string.Join(", ", pr.Refs.Take(30)) + (pr.Refs.Count > 30 ? " …" : ""), Color.Gray);
            var rs = R();
            var tw = Field(rs, "가로", $"{pr.X2 - pr.X1:0.###}"); var th = Field(rs, "세로", $"{pr.Y2 - pr.Y1:0.###}");
            B(rs, "적용", () => RegionSetSize(tw.Text, th.Text), 50);
            Line("이름표·테두리를 끌면 묶인 부품과 함께 이동, 흰 손잡이를 끌면 크기 조절", Color.Gray);
            var rau = new CheckBox { Text = "크기 바꾸면 바로 다시 배치", Checked = regionAutoPlace, AutoSize = true, Margin = new Padding(0, 2, 0, 2) };
            rau.CheckedChanged += (_, _) => SetRegionAutoPlace(rau.Checked);
            selBox.Controls.Add(rau);
            var rb = R();
            B(rb, "영역 안 다시 배치", RegionPlaceAgain, 128);
            B(rb, "묶인 부품 선택", () => { var l = PowerGroups.Members(board, pr); view.SelRegion = null; view.SelComps.Clear(); foreach (var i in l) view.SelComps.Add(i); view.SelComp = l.Count > 0 ? l[^1] : null; view.Invalidate(); UpdateSidePanel(); }, 128);
            B(rb, "영역 지우기  Del", () => view.DeleteSelectedRegion(), 128);
            B(rb, "모든 영역 지우기", ClearRegions, 128);
            B(rb, "영역대로 전체 재배치", RegionsPlaceAll, 128);
        }
        else if (view.SelVia is Via sv && board.Vias.Contains(sv))
        {
            selTitle.Text = "선택: 비아";
            var vt = board.Tracks.Where(t => t.Net == sv.Net && Geom.PtSegDist(sv.X, sv.Y, t.X1, t.Y1, t.X2, t.Y2) <= sv.D / 2 + t.W / 2).ToList();
            KV("넷", board.NetName(sv.Net), Color.FromArgb(20, 60, 140), true);
            KV("위치", $"X {F(sv.X)}   Y {F(sv.Y)} mm");
            KV("크기", $"지름 {F(sv.D)} / 드릴 {F(sv.Drill)} mm");
            KV("닿은 배선", $"TOP {vt.Count(t => t.Layer == 0)}개 · BOTTOM {vt.Count(t => t.Layer == 1)}개" + (vt.Any(t => t.Layer > 1) ? $" · 내층 {vt.Count(t => t.Layer > 1)}개" : ""));
            KV("잠금", sv.Locked ? "잠김 (자동배선이 안 바꿈)" : "없음");
            if (vt.Select(t => t.Layer).Distinct().Count() <= 1)
                Line("한쪽 레이어에만 닿아 있어 쓸모없는 비아일 수 있습니다 — F11 다듬기로 정리", Color.FromArgb(170, 100, 0));
            var rb = R();
            B(rb, "지우기  Del", () => view.DeleteSelectedVia(), 128);
            B(rb, "다듬기  F11", TidyCommand, 128);
            B(R(), "이 넷 강조", () => { view.SelNet = sv.Net; view.SelVia = null; view.Invalidate(); UpdateSidePanel(); }, 128);
            Line("비아를 지우면 끊어진 연결은 노란 선으로 보입니다. Ctrl+Z 로 되돌리기", Color.Gray);
        }
        else if (view.SelTrack != null)
        {
            var s = view.SelectedSpan()!;
            string what = view.TrackSelLevel switch { 1 => "핀 to 핀 구간", 2 => "넷 전체", _ => "배선 선분" };
            selTitle.Text = "선택: " + what;
            var t0 = view.SelTrack;
            KV("넷", board.NetName(t0.Net), Color.FromArgb(20, 60, 140), true);
            KV("레이어", t0.Layer == 0 ? "TOP" : t0.Layer == 1 ? "BOTTOM" : "내층", t0.Layer == 0 ? Color.FromArgb(190, 40, 45) : t0.Layer == 1 ? Color.FromArgb(30, 90, 200) : null);
            KV("크기", $"트랙 {s.Tracks.Count}개" + (s.Vias.Count > 0 ? $", 비아 {s.Vias.Count}개" : "") + $", 길이 {s.Length:0.##} mm");
            if (view.TrackSelLevel == 1)
                KV("핀", s.EndPads.Count == 2 ? $"{s.EndPads[0].Comp.Ref}.{s.EndPads[0].Name} ↔ {s.EndPads[1].Comp.Ref}.{s.EndPads[1].Name}" : "한쪽 끝이 갈림길에서 끝남", Color.FromArgb(40, 60, 120));
            int locked = s.Tracks.Count(t => t.Locked);
            KV("잠금", locked == 0 ? "없음" : locked == s.Tracks.Count ? "모두 (자동배선이 건드리지 않음)" : $"{locked}/{s.Tracks.Count}");
            int off = s.Tracks.Count(t => !TrackTidy.IsOctilinear(t));
            if (off > 0) KV("각도", $"0/45/90° 가 아닌 선분 {off}개 — F11 다듬기", Color.FromArgb(170, 100, 0));
            var rw = R();
            var ws = s.Tracks.Select(t => Math.Round(t.W, 3)).Distinct().OrderBy(w => w).ToList();
            var wbox = Field(rw, "폭 (mm)", ws.Count == 1 ? F(ws[0]) : "", 56);
            if (ws.Count > 1) rw.Controls.Add(new Label { Text = $"({F(ws.First())}~{F(ws.Last())})", AutoSize = true, Margin = new Padding(0, 5, 4, 0) });
            void ApplyW() { if (TextNorm.TryNum(wbox.Text, out var w) && w >= 0.1 && w <= 10) { view.SetSelectedWidth(w); stInfo.Text = view.Describe(); } else stInfo.Text = "폭은 0.1 ~ 10 mm"; }
            B(rw, "적용", ApplyW, 50);
            wbox.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { ApplyW(); e.SuppressKeyPress = true; } };
            var rq = R();
            B(rq, "신호 " + F(board.Rules.TrackWidth), () => view.SetSelectedWidth(board.Rules.TrackWidth), 84);
            B(rq, "전원 " + F(board.Rules.PowerWidth), () => view.SetSelectedWidth(board.Rules.PowerWidth), 84);
            B(rq, "-0.05", () => view.SetSelectedWidth(-0.05, true), 44);
            B(rq, "+0.05", () => view.SetSelectedWidth(0.05, true), 44);
            var rb = R();
            B(rb, view.TrackSelLevel switch { 0 => "구간 선택  E", 1 => "넷 전체  E", _ => "선분만  E" }, () => stInfo.Text = view.ExpandTrackSelection(), 128);
            B(rb, locked == s.Tracks.Count ? "잠금 풀기  K" : "잠그기  K", () => view.ToggleLockSelected(), 128);
            B(rb, "다시 배선  ⇧R", () => stInfo.Text = view.RerouteSelected(), 128);
            B(rb, "삭제  Del", () => view.DeleteSelectedTrack(), 128);
            var rtd = R();
            B(rtd, "다듬기  F11", TidyCommand, 128).Font = new Font(Font, FontStyle.Bold);
            B(rtd, "두께…  ⇧W", () => TrackWidthDialog(), 128);
            Line("다듬기: 0/45/90° 로 반듯하게, 계단·지그재그·쓸모없는 비아 정리. 선분 하나만 골랐으면 그 핀 to 핀 구간을 다듬습니다", Color.Gray);
        }
        else if (view.SelComp is int ci2 && ci2 < board.Components.Count)
        {
            var c = board.Components[ci2];
            var selList = view.SelectedComps();
            int nsel = selList.Count;
            int grp = PartGroups.GroupOf(board, ci2);
            int whole = PartGroups.WholeGroup(board, selList);
            selTitle.Text = whole >= 0 ? $"선택: 그룹 {board.Groups[whole].Name} ({nsel}개, 기준 {c.Ref})" : nsel > 1 ? $"선택: 부품 {nsel}개 (기준 {c.Ref})" : "선택: 부품 " + c.Ref;

            // ── 고른 핀 ──
            if (view.SelectedPin() is PadWorld sp && sp.CompIndex == ci2) PinCard(sp);

            // ── 정보 ──
            Line($"{c.Ref}  {c.Value}", Color.FromArgb(30, 30, 30)).Font = new Font(Font, FontStyle.Bold);
            Line($"풋프린트  {c.FpName}{(c.FpGuessed ? " (추정)" : "")} · 패드 {c.Fp.Pads.Count} · 넷 {c.PadNet.Where(n => n != 0).Distinct().Count()}" + (c.BoardOnly ? " · 보드 전용" : ""));
            int pi = Board.Pin1Index(c);
            if (pi >= 0) { var p1 = board.PadWorld(ci2, pi); Line($"1번 핀  X {F(p1.X)}  Y {F(p1.Y)}", Color.DimGray); }
            Line($"실장 면  {(c.Bottom ? "BOTTOM (아래면, 좌우 뒤집힘)" : "TOP")}" + (c.Locked ? " · 고정" : ""), c.Bottom ? Color.FromArgb(40, 80, 170) : (Color?)null);

            // ── 위치·방향 ──
            Sub("위치 · 방향");
            var rx = R();
            var xb = Field(rx, "X", F(c.X)); var yb = Field(rx, "Y", F(c.Y));
            rx.Controls.Add(new Label { Text = "회전", AutoSize = true, Margin = new Padding(0, 5, 2, 0) });
            var rot = new ComboBox { Width = 52, DropDownStyle = ComboBoxStyle.DropDownList, Margin = new Padding(0, 1, 0, 1) };
            rot.Items.AddRange(new object[] { "0", "90", "180", "270" }); rot.SelectedItem = c.Rot.ToString();
            rx.Controls.Add(rot);
            void Apply()
            {
                if (!TextNorm.TryNum(xb.Text, out var x) || !TextNorm.TryNum(yb.Text, out var y)) { stInfo.Text = "X, Y 는 숫자 (mm)"; return; }
                Snapshot();
                c.X = Math.Round(x, 4); c.Y = Math.Round(y, 4); c.Rot = int.Parse((string)rot.SelectedItem!);
                RefreshAll(); view.Invalidate();
                stInfo.Text = $"{c.Ref}: X {F(c.X)} Y {F(c.Y)} 회전 {c.Rot}° (Ctrl+Z 되돌리기)";
            }
            foreach (var tb in new[] { xb, yb }) tb.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { Apply(); e.SuppressKeyPress = true; } };
            var ra = R();
            B(ra, "적용  Enter", Apply, 76);
            B(ra, "1번 핀을 격자에", () => { Snapshot(); (c.X, c.Y) = board.SnapPin1(ci2, c.X, c.Y, view.MoveStep); RefreshAll(); }, 104);
            B(ra, "화면 이동  F2", () => view.GoToSelected(), 78);
            var rb = R();
            B(rb, "회전  R", () => view.RotateSelected(), 72);
            B(rb, c.Bottom ? "TOP 으로  B" : "BOTTOM 으로  B", () => view.FlipSelected(), 104);
            B(rb, c.Locked ? "고정 풀기  K" : "고정  K", () => { if (view.ToggleFixedSelected()) RefreshAll(); }, 80);
            if (nsel >= 2)
            {
                var rm = R();
                B(rm, "좌우 대칭  X", () => view.MirrorSelected(true), 128);
                B(rm, "상하 대칭  Y", () => view.MirrorSelected(false), 128);
            }

            // ── 그룹 ──
            Sub("그룹");
            if (grp >= 0)
            {
                var pg = board.Groups[grp];
                Line($"{pg.Name} — {pg.Refs.Count}개: {string.Join(", ", pg.Refs.Take(12))}{(pg.Refs.Count > 12 ? " …" : "")}", Color.FromArgb(20, 130, 115));
                var rgn = R();
                var gname = Field(rgn, "이름", pg.Name, 90);
                void Rename() { var n = gname.Text.Trim(); if (n.Length == 0 || n == pg.Name) return; Snapshot(); pg.Name = n; view.Invalidate(); stInfo.Text = $"그룹 이름: {n}"; }
                B(rgn, "적용", Rename, 50);
                gname.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { Rename(); e.SuppressKeyPress = true; } };
            }
            else Line("그룹에 들지 않음", Color.DimGray);
            var rg = R();
            if (nsel >= 2 && whole < 0) B(rg, "그룹 만들기  G", () => view.GroupSelected(), 128);
            if (whole < 0 && selList.Any(i => PartGroups.GroupOf(board, i) >= 0) && selList.Select(i => PartGroups.GroupOf(board, i)).Distinct().Count() > 1)
                B(rg, "그룹에 추가", () => view.AddToGroupSelected(), 128);
            if (grp >= 0)
            {
                B(rg, whole >= 0 ? $"{c.Ref} 빼기" : "그룹에서 빼기", () => view.RemoveFromGroup(), 128);
                B(rg, "그룹 풀기  Shift+G", () => view.UngroupSelected(), 128);
            }
            Line("그룹 부품을 누르면 그룹째 골라짐 · Ctrl+클릭은 하나만", Color.Gray);

            // ── 부품 번호 글자 ──
            Sub("부품 번호 글자 (실크)");
            var (rfx, rfy, _, rfh, rfr) = RefText.Box(c);
            Line($"{(c.RefDx == null ? "기본 위치" : $"X {F(rfx)} Y {F(rfy)}")} · {(rfr == 90 ? "세로" : "가로")} · 높이 {rfh:0.##}mm · 글자를 끌어 옮기기", Color.DimGray);
            var rf = R();
            B(rf, "자동 위치", () => AutoRefsFor(view.SelectedComps()), 84);
            B(rf, "가로/세로  N", () => view.ToggleRefRotSelected(), 92);
            B(rf, "기본 위치", () => view.ResetRefSelected(), 76);
            var rfh2 = R();
            var rfH = Field(rfh2, "높이 (mm)", $"{rfh:0.##}", 44);
            B(rfh2, "적용", () => SetRefHeight(rfH.Text), 50);

            // ── 풋프린트 ──
            Sub("풋프린트");
            B(R(), "풋프린트 바꾸기…", () => { SyncSelection(); ChangeFootprintDialog(); }, 128);
        }
        else if (view.SelNet is int sn2 && board.NetById(sn2) is { } net)
        {
            selTitle.Text = "선택: 넷 " + net.Name;
            var ts = board.Tracks.Where(t => t.Net == net.Id).ToList();
            KV("핀", $"{net.Pads.Count}개" + (board.IsPowerNet(net) ? " · 전원 넷" : ""), null, true);
            KV("배선", $"트랙 {ts.Count}개, 길이 {ts.Sum(t => Math.Sqrt((t.X2 - t.X1) * (t.X2 - t.X1) + (t.Y2 - t.Y1) * (t.Y2 - t.Y1))):0.#} mm, 비아 {board.Vias.Count(v => v.Net == net.Id)}개");
            Line(string.Join(", ", net.Pads.Take(12).Select(p => board.Components[p.Comp].Ref + "." + board.Components[p.Comp].Fp.Pads[p.Pad].Name)) + (net.Pads.Count > 12 ? " …" : ""), Color.DimGray);
            if (ts.Count > 0)
            {
                var r = R();
                B(r, "이 넷 배선 고르기", () => { view.SelTrack = ts[0]; view.ExpandTrackSelection(); view.ExpandTrackSelection(); UpdateSidePanel(); stInfo.Text = view.Describe(); }, 128);
            }
        }
        else
        {
            selTitle.Text = "선택: 없음 (보드)";
            KV("보드", board.Name, null, true);
            KV("크기", $"{F(board.Width)} × {F(board.Height)} mm, {board.Rules.Layers}층");
            KV("부품·넷", $"부품 {board.Components.Count}개, 넷 {board.Nets.Count}개");
            KV("배선", $"트랙 {board.Tracks.Count}개, 비아 {board.Vias.Count}개");
            KV("완성률", stRoute.Text, Color.FromArgb(40, 60, 120));
            if (board.Regions.Count > 0) Line($"전원 묶음 영역 {board.Regions.Count}개 — 이름표·테두리를 누르면 고름");
            if (view.MeasureMode) Line("거리 재기 중 (M / Esc 로 끝): 두 점을 클릭", Color.FromArgb(160, 120, 0));
            if (view.LastMeasure != null) Line("마지막 거리: " + view.LastMeasure, Color.FromArgb(160, 120, 0));
            Line("부품·핀·배선·비아를 클릭하면 여기에 속성이 나옵니다.", Color.Gray);
        }
        selBox.ResumeLayout();
    }

    /// <summary>선택 속성이 바뀌었는지 (값이 같으면 다시 만들지 않음)</summary>
    string SelectionSignature()
    {
        if (board == null) return "";
        if (view.SelectedSlot is SlotHole shs) return $"{shs}/{shs.X1}/{shs.Y1}/{shs.X2}/{shs.Y2}/{shs.Ring}/{board.Slots.Count}";
        if (view.SlotTool) return $"{BoardView.SlotW}/{BoardView.SlotPlated}/{BoardView.SlotRing}";
        if (view.SelectedCutout is Cutout kc) return $"{kc}/{kc.PointsText()}/{board.Cutouts.Count}";
        if (view.SelectedText is SilkText stx) return $"{stx.Text}/{stx.X}/{stx.Y}/{stx.H}/{stx.Rot}/{stx.Bottom}";
        if (view.SelectedRegion is PlaceRegion pr) return $"{pr.X1}/{pr.Y1}/{pr.X2}/{pr.Y2}/{pr.Refs.Count}/{board.Regions.Count}";
        if (view.SelVia is Via sv) return $"{sv.X}/{sv.Y}/{sv.Locked}/{board.Tracks.Count}";
        if (view.SelTrack != null)
        {
            var s = view.SelectedSpan()!;
            return $"{s.Tracks.Count}/{s.Tracks.Sum(t => t.W):0.####}/{s.Tracks.Count(t => t.Locked)}/{s.Length:0.###}";
        }
        if (view.SelComp is int ci && ci < board.Components.Count) { var c = board.Components[ci]; return $"{view.SelRef}/{c.X}/{c.Y}/{c.Rot}/{c.Locked}/{c.FpName}/{view.SelectedComps().Count}/{view.MoveStep}/{c.RefDx}/{c.RefDy}/{c.RefRot}/{c.RefH}/{c.Bottom}/{string.Join(";", board.Groups.Select(g => g.Name + ":" + g.Refs.Count))}/{PartGroups.GroupOf(board, ci)}"; }
        if (view.SelNet is int sn) return $"{board.Tracks.Count(t => t.Net == sn)}";
        return stRoute.Text + board.Width + board.Height + board.Components.Count + "/" + board.Regions.Count + "/" + view.MeasureMode + view.LastMeasure;
    }
}
