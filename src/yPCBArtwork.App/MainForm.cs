// yPCBArtwork - 메인 창
using System.Diagnostics;
using YPcb.Core;

namespace YPcb.App;

public partial class MainForm : Form
{
    Board? board;
    readonly BoardView view = new() { Dock = DockStyle.Fill };
    readonly PropertyGrid grid;
    static readonly string[] CompCols = { "Ref", "Value", "Footprint", "Pad" }, NetCols = { "넷", "패드", "상태" };
    readonly ListView compList = MakeList(CompCols);
    readonly ListView netList = MakeList(NetCols);
    TabPage compPage = null!, netPage = null!, rulesPage = null!;
    // 왼쪽 목록 정렬 (열 머리글 클릭: 오름차순 ↔ 내림차순)
    int compSortCol = 0, netSortCol = -1;
    bool compSortDesc, netSortDesc;
    bool syncingLists;   // 목록 선택을 코드로 바꾸는 중 (화면 이동 등 되먹임 방지)
    readonly TextBox logBox = new() { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Font = new Font("Consolas", 9), BackColor = Color.FromArgb(20, 23, 28), ForeColor = Color.FromArgb(185, 194, 208) };
    readonly TabControl tabs = new() { Dock = DockStyle.Fill };
    readonly ToolStripStatusLabel stCursor = new("X 0.00 Y 0.00") { AutoSize = false, Width = 170, TextAlign = ContentAlignment.MiddleLeft };
    readonly ToolStripStatusLabel stRoute = new("-") { AutoSize = false, Width = 330, TextAlign = ContentAlignment.MiddleLeft };
    readonly ToolStripProgressBar progress = new() { Visible = false, Width = 160 };
    readonly ToolStripStatusLabel stInfo = new("") { Spring = true, TextAlign = ContentAlignment.MiddleRight };
    ToolStripButton btnRoute = null!, btnStop = null!, btnManual = null!;
    ToolStripMenuItem btnAutoSize = null!, btnPour = null!;
    ToolStripLabel lblActive = null!;
    ToolStripMenuItem menuPin1 = null!;
    ToolStripMenuItem menuAutoRefsRoute = null!;
    readonly List<ToolStripMenuItem> menuSteps = new();
    readonly Stack<string> undo = new();
    Router? router;
    readonly System.Windows.Forms.Timer routeTimer = new() { Interval = 1 };
    Stopwatch routeWatch = new();
    int routeTotal;

    static ListView MakeList(params string[] cols)
    {
        var lv = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, HideSelection = false, MultiSelect = false };
        foreach (var c in cols) lv.Columns.Add(c, c == "Footprint" ? 90 : (c == "넷" ? 110 : 60));
        return lv;
    }

    public MainForm()
    {
        grid = new PropertyGrid { Dock = DockStyle.Fill, ImeMode = ImeMode.Alpha };   // 설계규칙은 영문·숫자 입력 (한글 입력기를 영문 반자 모드로)
        Text = AppVersion.Title;
        Size = new Size(1400, 900);
        StartPosition = FormStartPosition.CenterScreen;
        KeyPreview = true;
        Font = new Font("Malgun Gothic", 9);
        try { using var ics = typeof(MainForm).Assembly.GetManifestResourceStream("YPcb.App.yPCBArtwork.ico"); if (ics != null) Icon = new Icon(ics); } catch { }

        // ---------- 툴바 ----------
        //  자주 쓰는 명령만 버튼으로 두고, 나머지는 종류별 드롭다운 메뉴(▾)로 묶음
        var ts = new ToolStrip { GripStyle = ToolStripGripStyle.Hidden, Padding = new Padding(4), RenderMode = ToolStripRenderMode.System };
        ToolStripButton B(string text, EventHandler h, string? tip = null) { var b = new ToolStripButton(text) { ToolTipText = tip ?? text }; b.Click += h; ts.Items.Add(b); return b; }
        void Sep() => ts.Items.Add(new ToolStripSeparator());
        ToolStripDropDownButton Menu(string text, string tip) { var m = new ToolStripDropDownButton(text) { ToolTipText = tip, ShowDropDownArrow = true }; ts.Items.Add(m); return m; }
        ToolStripMenuItem Item(ToolStripDropDownItem m, string text, EventHandler h, string? tip = null, string? keys = null)
        {
            var it = new ToolStripMenuItem(text) { ToolTipText = tip, ShortcutKeyDisplayString = keys };
            it.Click += h; m.DropDownItems.Add(it); return it;
        }
        ts.Items.Add(new ToolStripLabel(AppVersion.Title) { ToolTipText = $"yPCBArtwork v{AppVersion.Version} ({AppVersion.Date}) — 변경 내역은 CHANGELOG.md", Font = new Font("Segoe UI", 10, FontStyle.Bold), ForeColor = Color.SteelBlue });
        Sep();

        void MSep(ToolStripDropDownItem m) => m.DropDownItems.Add(new ToolStripSeparator());

        // ── 파일 ──
        var mFile = Menu("파일", "열기·저장·회로도 다시 읽기·Gerber·인쇄");
        Item(mFile, "EDF 열기…", (_, _) => OpenEdfDialog(), "OrCAD Capture 에서 export 한 EDIF 2.0.0 netlist", "Ctrl+O");
        Item(mFile, "프로젝트 열기…", (_, _) => OpenProjectDialog(), null, "Ctrl+Shift+O");
        Item(mFile, "샘플 열기", (_, _) => LoadEdif(Samples.BlinkerEdf(), "blinker.edf (샘플)"));
        MSep(mFile);
        Item(mFile, "저장", (_, _) => Save(), "열어 둔 .ypcb 파일에 그대로 덮어씁니다. 저장 전 내용은 같은 이름의 .bak 파일로 남습니다. 새 프로젝트면 이름을 묻습니다", "Ctrl+S");
        Item(mFile, "다른 이름으로 저장…", (_, _) => SaveAs(), null, "Ctrl+Shift+S");
        MSep(mFile);
        Item(mFile, "회로도 다시 읽기 (배치 유지)…", (_, _) => ReloadNetlistDialog(), "고친 회로도(EDN/EDF)의 연결만 지금 보드에 반영합니다. 부품 위치·고정·풋프린트와 바뀌지 않은 넷의 배선은 그대로");
        Item(mFile, "회로도(ysch)에 PCB 변경 저장…", (_, _) => SaveBackToSchematic(), "핀 스왑·채널 스왑·풋프린트 변경을 ySchCAD 회로도(.ysch)에 옮겨 새 파일로 저장합니다. 원래 회로도 파일은 그대로 둡니다");
        Item(mFile, "거버에서 배치 가져오기…", (_, _) => ImportGerberPlacement(), "예전 보드의 거버(TOP/BOTTOM 동박, TOP 솔더마스크)를 읽어 부품을 같은 자리·방향에 놓습니다. 부품 번호가 달라도 동박 연결(넷)로 맞춥니다");
        MSep(mFile);
        Item(mFile, "Gerber 출력…", (_, _) => ExportGerber(), null, "F9");
        Item(mFile, "조립 파일 (BOM · 부품 좌표) 출력…", (_, _) => ExportAssembly(), "부품 목록(BOM)과 부품 좌표(Pick & Place, CPL) CSV 두 파일. 조립 업체(JLCPCB 등) 형식");
        Item(mFile, "인쇄…", (_, _) => ShowPrint(), "1:1 실제 크기 / 배율 / 용지에 맞춤으로 인쇄 (미리보기)", "Ctrl+P");
        Item(mFile, "사진처럼 보기 (실물 미리보기)…", (_, _) => ShowPhoto(), "공장에서 나온 보드처럼: 솔더마스크 색, 금도금·납 패드, 흰 실크, 뚫린 구멍. TOP 과 뒤집은 BOTTOM 을 나란히, PNG 저장", "Ctrl+Shift+P");
        Item(mFile, "3D 모델 내보내기 (GLB, 부품 실장)…", (_, _) => ExportGlb(), "보드 + 실장된 부품을 3D 파일(.glb)로: 마스크·패드·실크가 그려진 기판, 칩 R·C·L, IC, 커넥터, 전해 콘덴서 … Windows 3D 뷰어·Blender·기구 CAD 에서 열림", "Ctrl+Shift+E");

        // ── 편집: 고른 부품에 하는 일 ──
        var mEdit = Menu("편집", "되돌리기, 고른 부품 회전·면·대칭·고정·그룹, 이동 한 칸");
        Item(mEdit, "되돌리기", (_, _) => DoUndo(), null, "Ctrl+Z");
        Item(mEdit, "다시 실행", (_, _) => DoRedo(), null, "Ctrl+Y");
        MSep(mEdit);
        Item(mEdit, "회전 (우로 90°)", (_, _) => view.RotateSelected(), "여러 개면 묶음 가운데를 기준으로 함께", "R");
        Item(mEdit, "TOP ↔ BOTTOM 면 바꾸기", (_, _) => { if (!view.FlipSelected()) stInfo.Text = "먼저 부품을 고르세요"; }, "제자리에서 좌우 거울로 뒤집어 반대 면에 실장. 실크 글자를 골랐으면 그 글자의 면", "B");
        Item(mEdit, "좌우 대칭 이동", (_, _) => { if (!view.MirrorSelected(true)) stInfo.Text = "부품을 2개 이상 고르세요"; }, "위치만 뒤집고 부품 방향은 그대로", "X");
        Item(mEdit, "상하 대칭 이동", (_, _) => { if (!view.MirrorSelected(false)) stInfo.Text = "부품을 2개 이상 고르세요"; }, null, "Y");
        Item(mEdit, "고정 켜기/끄기 (자동배치가 안 옮김)", (_, _) => LockKey(), "배선을 골랐으면 배선 잠금", "K");
        MSep(mEdit);
        Item(mEdit, "그룹 만들기", (_, _) => view.GroupSelected(), "고른 부품(2개 이상)을 묶음. 그룹 부품을 누르면 그룹째 골라져 함께 이동·회전", "G");
        Item(mEdit, "그룹에 추가", (_, _) => view.AddToGroupSelected(), "그룹과 더할 부품을 Shift+클릭으로 함께 고른 뒤");
        Item(mEdit, "그룹에서 빼기", (_, _) => view.RemoveFromGroup(), "Ctrl+클릭으로 부품 하나만 고른 뒤 (또는 부품 우클릭)");
        Item(mEdit, "그룹 풀기", (_, _) => view.UngroupSelected(), null, "Shift+G");
        MSep(mEdit);
        var mStep = new ToolStripMenuItem("이동 한 칸") { ToolTipText = "부품을 끌거나 화살표로 옮길 때 한 칸 (H 로 차례로 바꿈). Shift+화살표 0.254mm, Ctrl+화살표 0.0254mm" };
        mEdit.DropDownItems.Add(mStep);
        foreach (var st in BoardView.Steps)
        {
            double s0 = st;
            var it = new ToolStripMenuItem(BoardView.StepText(st)) { Tag = st, ShortcutKeyDisplayString = st == 1.27 ? "H 로 차례로" : null };
            it.Click += (_, _) => SetMoveStep(s0);
            mStep.DropDownItems.Add(it); menuSteps.Add(it);
        }
        menuPin1 = Item(mEdit, "1번 핀을 격자에 맞추기", (_, _) => SetPin1Snap(!view.Pin1Snap), "켜면 화살표로 옮기거나 돌릴 때 부품 중심 대신 1번 핀이 격자(이동 한 칸) 위에 옵니다. 마우스로 끌 때는 격자에 맞추지 않고 한 칸 단위로만 옮깁니다");
        SetPin1Snap(LibSettings.Load().Pin1Snap, false);
        Item(mEdit, "격자에 맞추기…", (_, _) => AlignToGrid(), "이미 놓인 부품(선택한 것 또는 전부)을 격자에 맞춥니다. 1번 핀 기준 또는 부품 중심 기준");

        // ── 배치: 자동배치와 보드 ──
        B("자동배치", (_, _) => AutoPlace(), "자동배치 (F6)");
        var mPlace = Menu("배치", "자동배치·전원별 묶어 배치·고정홀·보드 구성");
        Item(mPlace, "자동배치", (_, _) => AutoPlace(), null, "F6");
        btnAutoSize = new ToolStripMenuItem("보드크기 자동") { CheckOnClick = true, Checked = true, ToolTipText = "자동배치 시 보드 크기 자동 결정" };
        mPlace.DropDownItems.Add(btnAutoSize);
        var mPreset = new ToolStripMenuItem("보드 구성 프리셋") { ToolTipText = "레이어(2층/4층 내층 평면)와 부품 간격을 정하고 다시 배치합니다. 간격이 넓을수록 완성률이 오르지만 보드가 커집니다" };
        foreach (var bp in BoardPreset.All) { var it = new ToolStripMenuItem(bp.ToString()); it.Click += (_, _) => ApplyPreset(bp); mPreset.DropDownItems.Add(it); }
        mPlace.DropDownItems.Add(mPreset);
        MSep(mPlace);
        Item(mPlace, "전원별 묶어 배치…", (_, _) => PowerGroupPlace(), "3.3V → VCC → 5V → 24V 처럼 전원 우선순위대로 그 전원에 연결된 부품을 묶어 묶음마다 보드의 한 영역에 모아 배치");
        Item(mPlace, "선택 영역 안 다시 배치", (_, _) => RegionPlaceAgain(), "고른 전원 묶음 영역에 묶인 부품만 그 영역 안에 다시 배치");
        menuRegionAuto = Item(mPlace, "영역 크기 바꾸면 바로 다시 배치", (_, _) => SetRegionAutoPlace(!regionAutoPlace), "켜면 영역 손잡이를 끌어 놓을 때 그 영역 부품만 곧바로 다시 배치합니다");
        menuRegionAuto.Checked = regionAutoPlace;
        Item(mPlace, "고친 영역대로 전체 다시 배치", (_, _) => RegionsPlaceAll(), "손으로 고친 전원 묶음 영역을 그대로 두고 모든 묶음을 자기 영역 안에 다시 배치");
        Item(mPlace, "선택 영역 지우기", (_, _) => { if (!view.DeleteSelectedRegion()) stInfo.Text = "먼저 영역의 이름표나 테두리를 눌러 고르세요"; }, "영역만 지우고 부품은 그대로", "Del");
        Item(mPlace, "전원 묶음 영역 모두 지우기", (_, _) => ClearRegions(), "부품은 그대로 (실행취소 가능)");
        MSep(mPlace);
        Item(mPlace, "모서리 고정홀 넣기…", (_, _) => AddMountingHoles(), "보드 네 귀퉁이에 나사 구멍. 잠긴 부품 H1~H4 로 들어가 자동배치·배선이 피해 갑니다");
        var mCut = new ToolStripMenuItem("보드 안쪽 컷아웃") { ToolTipText = "보드 안에 구멍·슬롯(따낼 자리)을 그립니다. 자동배치·자동배선·동박 채우기가 피해 가고 Gerber 외곽(GKO)에 윤곽이 나갑니다" };
        mPlace.DropDownItems.Add(mCut);
        Item(mCut, "사각형 그리기", (_, _) => StartHoleCutout(CutTool.Rect), "한 모서리에서 맞은편 모서리까지 끌기", "U");
        Item(mCut, "원 그리기", (_, _) => StartHoleCutout(CutTool.Circle), "중심을 누르고 반지름만큼 끌기", "U U");
        Item(mCut, "다각형 그리기", (_, _) => StartHoleCutout(CutTool.Polygon), "꼭짓점을 차례로 클릭, 첫 점 클릭·더블클릭·Enter 로 닫기", "U U U");
        Item(mCut, "숫자로 넣기…", (_, _) => { BoardView.NewKeepout = false; AddCutoutByNumbers(); }, "모양과 치수(mm)를 적어 넣기");
        Item(mCut, "고른 컷아웃 지우기", (_, _) => { if (!view.DeleteSelectedCutout()) stInfo.Text = "먼저 컷아웃 안쪽이나 테두리를 눌러 고르세요"; }, null, "Del");
        Item(mCut, "컷아웃 모두 지우기", (_, _) => ClearCutouts(), "실행취소 가능");
        var mKeep = new ToolStripMenuItem("동박 금지 영역") { ToolTipText = "보드는 그대로 두고 트랙·비아·동박 채우기만 못 들어가게 할 자리 (안테나 아래, 나사 머리, 방열판 자리 등). 부품은 놓을 수 있습니다" };
        mPlace.DropDownItems.Add(mKeep);
        Item(mKeep, "사각형 그리기", (_, _) => StartKeepout(CutTool.Rect), "한 모서리에서 맞은편 모서리까지 끌기 (그리는 동안 U 로 모양 바꾸기)");
        Item(mKeep, "원 그리기", (_, _) => StartKeepout(CutTool.Circle), "중심을 누르고 반지름만큼 끌기");
        Item(mKeep, "다각형 그리기", (_, _) => StartKeepout(CutTool.Polygon), "꼭짓점을 차례로 클릭, 첫 점 클릭·더블클릭·Enter 로 닫기");
        Item(mKeep, "숫자로 넣기…", (_, _) => { BoardView.NewKeepout = true; AddCutoutByNumbers(); }, "모양과 치수(mm)를 적어 넣기");
        Item(mKeep, "금지 영역 모두 지우기", (_, _) => ClearKeepouts(), "실행취소 가능");
        var mSlot = new ToolStripMenuItem("슬롯홀") { ToolTipText = "보드에 길쭉한 구멍(슬롯)이나 둥근 구멍을 뚫습니다. 도금/비도금, Gerber 드릴에 G85 슬롯으로 나갑니다" };
        mPlace.DropDownItems.Add(mSlot);
        Item(mSlot, "슬롯홀 그리기", (_, _) => ToggleSlotTool(), "한쪽 끝 중심에서 다른 쪽 끝까지 끌기, 클릭만 = 둥근 구멍. 폭·도금은 오른쪽 패널", "O");
        Item(mSlot, "숫자로 넣기…", (_, _) => AddSlotByNumbers(), "가운데·길이·폭·각도·도금을 적어 넣기");
        Item(mSlot, "고른 슬롯홀 지우기", (_, _) => { if (!view.DeleteSelectedSlot()) stInfo.Text = "먼저 슬롯홀을 눌러 고르세요"; }, null, "Del");
        Item(mSlot, "슬롯홀 모두 지우기", (_, _) => ClearSlots(), "실행취소 가능");
        Sep();

        // ── 실크 ──
        var mSilk = Menu("실크", "부품 번호 글자·실크 글자");
        Item(mSilk, "부품 번호 글자 자동 정리…", (_, _) => AutoRefs(), "부품 번호(R1, U3 …) 글자를 다른 부품·패드·비아·다른 글자에 가리지 않는 자리로. 전체 또는 선택한 부품만");
        Item(mSilk, "부품 번호 글자 검사 · 문제만 고치기", (_, _) => FinishRefs(false, "검사"), "보드 밖·글자 겹침·패드 위·부품 몸체 안에 있는 번호 글자만 다시 놓습니다 (Gerber 출력 때도 저절로 함)");
        menuAutoRefsRoute = Item(mSilk, "자동배선 끝나면 번호 글자 자동 정리", (_, _) => SetAutoRefsAfterRoute(!autoRefsAfterRoute), "켜면 자동배선이 끝날 때마다 모든 부품 번호 글자를 보드 안, 부품 바깥, 서로 안 겹치게 다시 놓습니다 (Ctrl+Z 로 글자 정리만 되돌리기)");
        SetAutoRefsAfterRoute(LibSettings.Load().AutoRefsAfterRoute, false);
        Item(mSilk, "고른 부품 번호 글자 가로 / 세로", (_, _) => { if (!view.ToggleRefRotSelected()) stInfo.Text = "먼저 부품을 고르세요"; }, "글자를 끌어 옮기려면 부품을 고른 뒤 글자를 누르고 끌기", "N");
        Item(mSilk, "고른 부품 번호 글자 기본 위치로", (_, _) => { if (!view.ResetRefSelected()) stInfo.Text = "먼저 부품을 고르세요"; }, "부품 왼쪽 위 바깥");
        MSep(mSilk);
        Item(mSilk, "실크 글자 넣기…", (_, _) => AddSilkText(), "TOP 또는 BOTTOM 실크에 글자를 넣습니다. 클릭해 고르고 끌어 옮기기, 더블클릭으로 고치기, Del 로 지우기, B 로 면 바꾸기", "T");

        // ── 배선 ──
        btnRoute = B("자동배선", (_, _) => StartRoute(), "자동배선 (F7, 배선 중 F7 = 중지)");
        btnRoute.Font = new Font(Font, FontStyle.Bold);
        btnStop = B("중지", (_, _) => StopRoute()); btnStop.Enabled = false;
        btnManual = B("수동배선 (W)", (_, _) => ToggleManual(), "W: 패드 클릭으로 시작, 클릭으로 꺾기, V: 비아/레이어 전환, A: 흰 핀까지 자동 연결, 더블클릭/Esc: 종료");
        var mRoute = Menu("배선", "자동·수동 배선, 고른 배선 고치기, 동박");
        Item(mRoute, "자동배선", (_, _) => StartRoute(), null, "F7");
        Item(mRoute, "수동배선 모드", (_, _) => ToggleManual(), "패드 클릭 → 클릭으로 꺾기 → 더블클릭/Esc", "W");
        Item(mRoute, "배선 삭제…", (_, _) => Unroute());
        MSep(mRoute);
        Item(mRoute, "선택 넓히기: 선분 → 핀 to 핀 → 넷", (_, _) => stInfo.Text = view.ExpandTrackSelection(), "트랙을 고른 뒤 누를 때마다 넓어짐", "E");
        Item(mRoute, "선택 배선 두께…", (_, _) => { if (!TrackWidthDialog()) stInfo.Text = "먼저 배선을 고르세요"; }, "+/- 키로 0.05mm 씩", "Shift+W");
        Item(mRoute, "선택 배선 잠금 / 풀기", (_, _) => { if (!view.ToggleLockSelected()) stInfo.Text = "먼저 배선을 고르세요"; }, "잠근 배선은 자동배선이 지우거나 바꾸지 않습니다", "K");
        Item(mRoute, "선택 구간 다시 배선 (핀 to 핀)", (_, _) => stInfo.Text = view.RerouteSelected(), "구간을 지우고 두 핀 사이만 다시 자동배선", "Shift+R");
        Item(mRoute, "선택 배선 삭제", (_, _) => view.DeleteSelectedTrack(), null, "Del");
        Item(mRoute, "고른 비아 삭제", (_, _) => { if (!view.DeleteSelectedVia()) stInfo.Text = "먼저 비아를 클릭해 고르세요"; }, "비아를 클릭하면 비아만 골라집니다 (흰 고리)", "Del");
        MSep(mRoute);
        Item(mRoute, "배선 다듬기 (고른 구간 / 구역)", (_, _) => TidyCommand(), "고른 배선을 0/45/90° 로 반듯하게, 계단·지그재그·쓸모없는 비아·꼬리 정리. 아무것도 안 골랐으면 구역을 끌어서 고름", "F11");
        Item(mRoute, "배선 다듬기 (보드 전체)…", (_, _) => TidyAllCommand(), null, "Shift+F11");
        MSep(mRoute);
        Item(mRoute, "티어드롭 넣기", (_, _) => AddTeardrops(), "트랙이 패드·비아로 들어가는 끝을 물방울 모양으로 넓힘 (드릴 어긋남·끊어짐 방지). 간격이 모자란 곳은 건너뜀. 다시 누르면 새로 만듦");
        Item(mRoute, "티어드롭 지우기", (_, _) => RemoveTeardrops(), "자동배선·다듬기는 시작할 때 티어드롭을 알아서 지웁니다");
        MSep(mRoute);
        btnPour = Item(mRoute, "동박 채우기", (_, _) => TogglePour(), "동박이 없으면 설계규칙의 '채우기 넷'으로 채우고, 있으면 제거합니다 (실행취소 가능)");
        Sep();

        // ── 도구: 검사·스왑·라이브러리 ──
        var mTool = Menu("도구", "DRC·거리 재기·핀 스왑·풋프린트 라이브러리");
        Item(mTool, "DRC 검사", (_, _) => RunDrc(), "간격·겹침·보드 밖 검사", "F8");
        Item(mTool, "거리 재기", (_, _) => ToggleMeasure(), "두 점을 차례로 클릭. 핀·비아는 중심, 트랙 끝 근처면 끝점에 붙음. 두 핀이면 패드 동박 사이 간격도", "M");
        MSep(mTool);
        Item(mTool, "핀 스왑 사용법", (_, _) => MessageBox.Show(this,
            "1) 첫 번째 핀 위에서 우클릭 ▸ '핀 스왑' (또는 핀 위에 마우스를 두고 S)\n" +
            "2) 바꿀 두 번째 핀 위에서 다시 '핀 스왑' (또는 S)\n\n" +
            "두 핀의 넷이 서로 바뀌고, 두 넷의 배선은 지워집니다 (다시 배선). 같은 핀에서 한 번 더 누르거나 Esc 를 누르면 취소.\n" +
            "모든 스왑은 이력에 남아 프로젝트 파일과 함께 저장되고, 따로 %APPDATA%\\yPCBArtwork\\swap-history.csv 에도 계속 쌓입니다.",
            "핀 스왑", MessageBoxButtons.OK, MessageBoxIcon.Information), null, "S");
        Item(mTool, "채널 스왑 추천…", (_, _) => PinSwapSuggest(), "245/573/TLP291-4 등 같은 채널이 반복되는 부품에서 꼬인 연결을 푸는 채널 짝과 회로도 변경 목록");
        Item(mTool, "스왑 이력…", (_, _) => ShowSwapLog(), "지금까지 바꾼 핀·채널 목록, CSV 저장");
        MSep(mTool);
        Item(mTool, "풋프린트 편집기…", (_, _) => OpenFootprintEditor(), "mm 단위로 패드와 실크를 그려 사용자 라이브러리에 저장합니다");
        Item(mTool, "라이브러리 관리…", (_, _) => { using var m = new LibraryManagerForm(FootprintLibrary.Current); m.ShowDialog(this); }, "풋프린트 라이브러리 위치·외부 라이브러리·백업 관리");

        var mView = Menu("보기", "레이어·표시 켜기/끄기");
        // 표시 항목은 눌러도 메뉴가 닫히지 않게 (여러 개를 연달아 끄고 켤 때)
        mView.DropDown.Closing += (_, e) => { if (e.CloseReason == ToolStripDropDownCloseReason.ItemClicked) e.Cancel = true; };
        ToolStripMenuItem Toggle(string text, Action<bool> set, Color? col = null, string? tip = null)
        {
            var it = new ToolStripMenuItem(text) { CheckOnClick = true, Checked = true, ToolTipText = tip };
            if (col is Color c) it.ForeColor = c;
            it.CheckedChanged += (_, _) => { set(it.Checked); view.Invalidate(); UpdateSidePanel(); };
            mView.DropDownItems.Add(it); viewToggles.Add(it); return it;
        }
        Toggle("TOP 배선", v => view.ShowTop = v, Color.FromArgb(200, 50, 55), "TOP 면 트랙·동박 채우기 (스루홀 패드의 TOP 면 포함)");
        Toggle("TOP SMD 패드", v => view.ShowTopSmd = v, Color.FromArgb(225, 95, 80), "TOP 면 SMD 패드만 따로 켜기/끄기");
        Toggle("BOTTOM 배선", v => view.ShowBot = v, Color.FromArgb(40, 110, 230), "BOTTOM 면 트랙·동박 채우기");
        Toggle("BOTTOM 패드", v => view.ShowBotPad = v, Color.FromArgb(110, 160, 245), "BOTTOM 면 패드 (스루홀 핀)만 따로 켜기/끄기");
        Toggle("내층", v => view.ShowInner = v, Color.FromArgb(40, 140, 80));
        mView.DropDownItems.Add(new ToolStripSeparator());
        Toggle("TOP 실크", v => view.ShowSilkTop = v, Color.FromArgb(150, 150, 150), "TOP 면 실크 (TOP 부품 외곽·번호, TOP 실크 글자) — 화면에서 흰색");
        Toggle("BOTTOM 실크", v => view.ShowSilkBot = v, Color.FromArgb(215, 120, 60), "BOTTOM 면 실크 (BOTTOM 부품 외곽·번호, BOTTOM 실크 글자) — 화면에서 주황, 거울 글자");
        Toggle("Ratsnest", v => view.ShowRats = v, Color.FromArgb(170, 140, 0));
        Toggle("동박", v => view.ShowPour = v);
        Toggle("DRC 표시", v => view.ShowDrc = v, Color.FromArgb(200, 40, 190));
        menuRegions = Toggle("전원 묶음 영역", v => view.ShowGroupRegions = v, Color.FromArgb(160, 120, 200), "전원별 묶어 배치로 나눈 영역 (점선). 이름표·테두리를 눌러 고르고 끌어 옮기기(묶인 부품도 함께), 손잡이로 크기 조절, Del 로 지우기");
        Toggle("부품 그룹", v => view.ShowGroups = v, Color.FromArgb(30, 160, 140), "부품 그룹 테두리 표시, 그룹 부품을 누르면 그룹째 고르기 (끄면 하나씩). G 만들기, Shift+G 풀기, Ctrl+클릭 하나만");
        Toggle("연결 강조", v => view.ShowConnHi = v, null, "부품을 고르면 연결된 선(노랑)과 부품만 밝게. F2: 선택한 부품으로 화면 이동");
        mView.DropDownItems.Add(new ToolStripSeparator());
        menuSide = new ToolStripMenuItem("오른쪽 속성·기능 패널") { CheckOnClick = true, Checked = true, ToolTipText = "선택한 부품·배선·넷의 속성과 자주 쓰는 기능을 화면 오른쪽에 펼쳐 보여 줍니다", ShortcutKeyDisplayString = "F4" };
        menuSide.CheckedChanged += (_, _) => side.Visible = menuSide.Checked;
        mView.DropDownItems.Add(menuSide);
        MSep(mView);
        Item(mView, "사진처럼 보기 (실물 미리보기)…", (_, _) => ShowPhoto(), "공장에서 나온 보드처럼 그려 보기 (마스크 색·표면처리 고르기, PNG 저장)", "Ctrl+Shift+P");
        MSep(mView);
        Item(mView, "화면 맞춤", (_, _) => view.Fit(), null, "Home / F");
        Item(mView, "확대", (_, _) => view.ZoomBy(1.25), "고른 것이 없을 때 + 키", "+");
        Item(mView, "축소", (_, _) => view.ZoomBy(1 / 1.25), "고른 것이 없을 때 - 키", "-");
        Item(mView, "찾기 (부품 번호 · 값 · 넷)…", (_, _) => FindDialog(), "부품 번호(U5)·값(10K)·넷 이름(GND)을 적으면 그 자리로 가서 고릅니다", "Ctrl+F");
        Item(mView, "선택한 부품으로 화면 이동", (_, _) => { if (!view.GoToSelected()) stInfo.Text = "먼저 부품을 고르세요"; }, null, "F2");
        Item(mView, "활성 레이어 바꾸기 (TOP → BOTTOM → 부품)", (_, _) => view.CycleActive(), "클릭할 때 활성인 것을 먼저 고릅니다", "L");
        var mHelp = Menu("도움말", "사용설명서·단축키·버전");
        Item(mHelp, "사용설명서", (_, _) => ShowManual(), null, "F1");
        Item(mHelp, "단축키 표", (_, _) => ShowShortcuts(), null, "Shift+F1");
        Item(mHelp, "변경 내역 (버전)", (_, _) => ShowChangelog());
        B("화면맞춤", (_, _) => view.Fit(), "화면 맞춤 (Home / F)");
        Sep();
        lblActive = new ToolStripLabel("활성: TOP (L)   이동 1.27mm (H)") { ToolTipText = "L (또는 여기 클릭): 활성 TOP → BOTTOM → 부품. 클릭할 때 활성인 것(그 레이어 배선 / 부품)을 먼저 고릅니다.\nH: 부품 이동 한 칸 1.27mm ↔ 반 칸 0.635mm" };
        lblActive.Click += (_, _) => view.CycleActive();
        ts.Items.Add(lblActive);

        // 맨 오른쪽: .ypcb 파일 연결
        var mAssoc = new ToolStripDropDownButton(".ypcb 연결") { Alignment = ToolStripItemAlignment.Right, ToolTipText = ".ypcb 프로젝트 파일을 더블클릭하면 yPCBArtwork 로 열리게 연결하거나 해제합니다 (현재 사용자만, 관리자 권한 필요 없음)" };
        var miReg = new ToolStripMenuItem(".ypcb 파일을 yPCBArtwork 로 열기 (연결)");
        var miUnreg = new ToolStripMenuItem(".ypcb 연결 해제");
        miReg.Click += (_, _) => SetFileAssoc(true);
        miUnreg.Click += (_, _) => SetFileAssoc(false);
        mAssoc.DropDownItems.AddRange(new ToolStripItem[] { miReg, miUnreg });
        mAssoc.DropDownOpening += (_, _) => { bool on = FileAssoc.IsRegistered(); miReg.Checked = on; miReg.Enabled = !on; miUnreg.Enabled = on; };
        ts.Items.Add(mAssoc);

        // ---------- 좌측 탭 ----------
        TabPage Tab(string title, Control c) { var p = new TabPage(title); p.Controls.Add(c); tabs.TabPages.Add(p); return p; }
        rulesPage = Tab("설계규칙", grid); compPage = Tab("부품", compList); netPage = Tab("넷", netList); Tab("로그", logBox);
        grid.PropertyValueChanged += (_, _) => { RefreshAll(); view.Invalidate(); };
        // 목록 항목의 Tag = 부품/넷 인덱스 (정렬해도 보드 순서와 무관하게 찾음)
        compList.SelectedIndexChanged += (_, _) =>
        {
            if (syncingLists || board == null || compList.SelectedItems.Count == 0) return;
            int i = (int)compList.SelectedItems[0].Tag!; view.SelectOne(i); view.SelTrack = null;
            var c = board.Components[i]; view.CenterOn(c.X, c.Y);
        };
        compList.DoubleClick += (_, _) => ChangeFootprintDialog();
        netList.SelectedIndexChanged += (_, _) =>
        {
            if (syncingLists || board == null || netList.SelectedItems.Count == 0) return;
            view.SelNet = board.Nets[(int)netList.SelectedItems[0].Tag!].Id; view.Invalidate();
        };
        compList.ColumnClick += (_, e) => { if (compSortCol == e.Column) compSortDesc = !compSortDesc; else { compSortCol = e.Column; compSortDesc = false; } RefreshAll(); };
        netList.ColumnClick += (_, e) => { if (netSortCol == e.Column) netSortDesc = !netSortDesc; else { netSortCol = e.Column; netSortDesc = false; } RefreshAll(); };

        var split = new SplitContainer { Dock = DockStyle.Fill, FixedPanel = FixedPanel.Panel1, SplitterDistance = 300 };
        split.Panel1.Controls.Add(tabs);
        split.Panel2.Controls.Add(view);
        BuildSidePanel();
        SetMoveStep(LibSettings.Load().MoveStep, false);
        split.Panel2.Controls.Add(side);   // Dock=Right, view 는 Fill (나중에 넣은 Right 가 먼저 자리 잡음)
        split.Panel2.Controls.Add(BuildLeftBar());   // Dock=Left: 설계규칙 탭과 보드 화면 사이 도구 막대
        view.BringToFront();

        var status = new StatusStrip();
        status.Items.AddRange(new ToolStripItem[] { stCursor, stRoute, progress, stInfo });

        HideTipsOnDropDown(ts);
        Controls.Add(split); Controls.Add(ts); Controls.Add(status);
        Load += (_, _) => { split.SplitterDistance = 300; grid.ToolbarVisible = false; };
        // 잠금 해제·절전 복귀 때 키 입력 되살리기 (정적 이벤트라 닫을 때 꼭 해제)
        Microsoft.Win32.SystemEvents.SessionSwitch += OnSessionSwitch;
        Microsoft.Win32.SystemEvents.PowerModeChanged += OnPowerModeChanged;
        FormClosed += (_, _) => { Microsoft.Win32.SystemEvents.SessionSwitch -= OnSessionSwitch; Microsoft.Win32.SystemEvents.PowerModeChanged -= OnPowerModeChanged; };

        // ---------- 뷰 이벤트 ----------
        view.BeforeEdit += Snapshot;
        view.Measured += s => { stInfo.Text = s; Log("거리 재기: " + s); UpdateSidePanel(); };
        view.TextDoubleClicked += EditSelectedText;
        view.RegionResized += () => { if (regionAutoPlace) BeginInvoke(() => RegionPlaceAgain(false)); };
        view.PinSwapRequested += DoPinSwap;
        view.AutoConnectRequested += DoAutoConnect;
        // 화살표 이동: 누르고 있는 동안은 화면만 그리고, 멈추고 0.15초 뒤에 연결선·목록을 한 번 갱신
        var nudgeTimer = new System.Windows.Forms.Timer { Interval = 150 };
        nudgeTimer.Tick += (_, _) => { nudgeTimer.Stop(); RefreshAll(); };
        view.Nudged += () => { nudgeTimer.Stop(); nudgeTimer.Start(); };
        view.PinNetEditRequested += EditPinNet;
        view.CancelEdit += () => { if (undo.Count > 0) undo.Pop(); };
        view.BoardChanged += () => RefreshAll();
        view.SelectionChanged += () => { SyncSelection(); UpdateSidePanel(); };
        view.Info += s => stInfo.Text = s;
        view.Tidied += OnTidied;
        view.CursorMoved += (x, y) => stCursor.Text = $"X {x:F2} Y {y:F2} mm";
        view.ActiveLayerChanged += UpdateActiveLabel;
        view.ActiveLayerChanged += UpdateSidePanel;
        routeTimer.Tick += (_, _) => RouteTick();

        // 사용자 풋프린트 라이브러리
        try
        {
            FootprintLibrary.Current = FootprintLibrary.OpenDefault(Log);
            Log($"풋프린트 라이브러리: {FootprintLibrary.Current.Items.Count}개 ({FootprintLibrary.Current.FilePath})");
        }
        catch (Exception ex)
        {
            Log($"  ⚠ 풋프린트 라이브러리를 읽지 못했습니다: {ex.Message}");
            // 읽지 못한 파일을 덮어쓰지 않도록 다른 이름으로 저장
            FootprintLibrary.Current = new FootprintLibrary { FilePath = Path.ChangeExtension(FootprintLibrary.DefaultPath, ".new.ypfl") };
            FootprintLibrary.Current.AddStandard();
        }
        UpdateSortHeaders();
    }

    // ---------- 로그/상태 ----------
    void Log(string m) { logBox.AppendText(m + Environment.NewLine); }

    void RefreshAll()
    {
        SyncLeftBar();
        if (board == null) return;
        bool poured = board.Pours.Count > 0;
        btnPour.Text = poured ? "동박 제거" : "동박 채우기"; btnPour.Checked = poured;
        var rats = Connectivity.Compute(board);
        view.Rats = rats;
        syncingLists = true;
        int top = compList.TopItem?.Index ?? 0, ntop = netList.TopItem?.Index ?? 0;
        compList.BeginUpdate(); compList.Items.Clear();
        foreach (int ci in SortedComps())
        {
            var c = board.Components[ci];
            compList.Items.Add(new ListViewItem(new[] { c.Ref, c.Value, c.FpName + (c.FpGuessed ? " (추정)" : ""), c.Fp.Pads.Count.ToString() }) { Tag = ci });
        }
        SelectTag(compList, view.SelComp, false);
        compList.EndUpdate();
        netList.BeginUpdate(); netList.Items.Clear();
        foreach (int ni in SortedNets(rats))
        {
            var n = board.Nets[ni];
            bool ok = rats.NetDone.GetValueOrDefault(n.Id, true);
            var it = new ListViewItem(new[] { n.Name + (board.IsPowerNet(n) ? " ⚡" : ""), n.Pads.Count.ToString(), ok ? "완료" : "미완" }) { Tag = ni };
            it.UseItemStyleForSubItems = false;
            it.SubItems[2].ForeColor = ok ? Color.SeaGreen : Color.Crimson;
            netList.Items.Add(it);
        }
        SelectTag(netList, view.SelNet is int sn ? board.Nets.FindIndex(n => n.Id == sn) : null, false);
        netList.EndUpdate();
        // 다시 채워도 스크롤 위치 유지
        if (compList.Items.Count > 0) compList.TopItem = compList.Items[Math.Min(top, compList.Items.Count - 1)];
        if (netList.Items.Count > 0) netList.TopItem = netList.Items[Math.Min(ntop, netList.Items.Count - 1)];
        syncingLists = false;
        UpdateSortHeaders();
        double pct = rats.Total > 0 ? 100.0 * rats.Done / rats.Total : 100;
        stRoute.Text = $"연결 {rats.Done}/{rats.Total} ({pct:F1}%)  트랙 {board.Tracks.Count}  비아 {board.Vias.Count}" + (board.Pours.Count > 0 ? $"  동박 {board.Pours.Count}" : "");
        UpdateSidePanel();
        view.Invalidate();
    }
    // 메인 화면에서 고른 부품/넷을 왼쪽 목록에서도 선택
    void SyncSelection()
    {
        if (board == null) return;
        if (view.SelTrack != null) stInfo.Text = view.Describe();
        syncingLists = true;
        SelectTag(compList, view.SelComp, true);
        if (view.SelNet != null) SelectTag(netList, board.Nets.FindIndex(n => n.Id == view.SelNet), true);
        syncingLists = false;
        // 부품을 골랐는데 넷/로그 탭을 보고 있으면 부품 탭으로 (설계규칙 탭은 편집 중일 수 있어 그대로 둠)
        if (view.SelComp != null && tabs.SelectedTab != compPage && tabs.SelectedTab != rulesPage) tabs.SelectedTab = compPage;
    }

    static void SelectTag(ListView lv, int? tag, bool ensureVisible)
    {
        ListViewItem? hit = null;
        if (tag is int t and >= 0)
            foreach (ListViewItem it in lv.Items) if (it.Tag is int v && v == t) { hit = it; break; }
        foreach (ListViewItem it in lv.SelectedItems) if (it != hit) it.Selected = false;
        if (hit == null) return;
        hit.Selected = true; hit.Focused = true;
        if (ensureVisible) hit.EnsureVisible();
    }

    // ---------- 왼쪽 목록 정렬 ----------
    IEnumerable<int> SortedComps()
    {
        var cs = board!.Components;
        var idx = Enumerable.Range(0, cs.Count).ToList();
        if (compSortCol < 0) return idx;
        Comparison<int> byRef = (a, b) => NaturalCompare.Compare(cs[a].Ref, cs[b].Ref);
        Comparison<int> cmp = compSortCol switch
        {
            1 => (a, b) => NaturalCompare.Compare(cs[a].Value, cs[b].Value),
            2 => (a, b) => NaturalCompare.Compare(cs[a].FpName, cs[b].FpName),
            3 => (a, b) => cs[a].Fp.Pads.Count.CompareTo(cs[b].Fp.Pads.Count),
            _ => byRef
        };
        idx.Sort((a, b) => { int c = cmp(a, b); if (compSortDesc) c = -c; return c != 0 ? c : byRef(a, b); });
        return idx;
    }
    IEnumerable<int> SortedNets(ConnResult rats)
    {
        var ns = board!.Nets;
        var idx = Enumerable.Range(0, ns.Count).ToList();
        if (netSortCol < 0) return idx;
        Comparison<int> byName = (a, b) => NaturalCompare.Compare(ns[a].Name, ns[b].Name);
        Comparison<int> cmp = netSortCol switch
        {
            1 => (a, b) => ns[a].Pads.Count.CompareTo(ns[b].Pads.Count),
            2 => (a, b) => rats.NetDone.GetValueOrDefault(ns[a].Id, true).CompareTo(rats.NetDone.GetValueOrDefault(ns[b].Id, true)),   // 미완 먼저
            _ => byName
        };
        idx.Sort((a, b) => { int c = cmp(a, b); if (netSortDesc) c = -c; return c != 0 ? c : byName(a, b); });
        return idx;
    }
    void UpdateSortHeaders()
    {
        for (int i = 0; i < CompCols.Length; i++) compList.Columns[i].Text = CompCols[i] + (i == compSortCol ? (compSortDesc ? " ▼" : " ▲") : "");
        for (int i = 0; i < NetCols.Length; i++) netList.Columns[i].Text = NetCols[i] + (i == netSortCol ? (netSortDesc ? " ▼" : " ▲") : "");
    }

    void SetBoard(Board b, bool fit = true)
    {
        board = b; undo.Clear();
        view.Board = b; view.SwapFirst = null; view.DrcErrors.Clear(); view.ClearSelection();
        grid.SelectedObject = new BoardSettings(b);
        RefreshAll();
        if (fit) view.Fit();
    }

    void Snapshot() { if (board != null) { undo.Push(board.Serialize()); redo.Clear(); while (undo.Count > 40) TrimUndo(); } }
    void TrimUndo() { var arr = undo.ToArray(); undo.Clear(); for (int i = arr.Length - 2; i >= 0; i--) undo.Push(arr[i]); }
    void DoUndo()
    {
        if (undo.Count == 0 || router != null) return;
        if (board != null) redo.Push(board.Serialize());
        board = Board.Deserialize(undo.Pop());
        int? net = view.SelNet;
        view.Board = board; view.SwapFirst = null; view.ClearSelection(); view.SelNet = net;
        grid.SelectedObject = new BoardSettings(board);
        RefreshAll();
    }

    // ---------- 파일 ----------
    public void OpenFile(string path)
    {
        try
        {
            if (path.EndsWith(".ypcb", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            { SetBoard(Board.Deserialize(File.ReadAllText(path))); SetProjectPath(path); Log("프로젝트 열기: " + path); }
            else
            {
                LoadEdif(Edif.ReadFile(path), Path.GetFileName(path), path);
                // 새 프로젝트: 저장하면 처음엔 이름을 물음 (EDF 와 같은 폴더·이름 제안)
                SetProjectPath(null); saveSuggest = Path.ChangeExtension(path, ".ypcb");
            }
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "열기 실패", MessageBoxButtons.OK, MessageBoxIcon.Error); }
    }
    void OpenEdfDialog()
    {
        using var d = new OpenFileDialog { Filter = "EDIF netlist (*.edf;*.edn;*.edif;*.edo)|*.edf;*.edn;*.edif;*.edo|모든 파일|*.*", Title = "EDIF netlist 열기" };
        if (d.ShowDialog(this) == DialogResult.OK) OpenFile(d.FileName);
    }
    void OpenProjectDialog()
    {
        using var d = new OpenFileDialog { Filter = "yPCBArtwork 프로젝트 (*.ypcb)|*.ypcb|JSON|*.json" };
        if (d.ShowDialog(this) == DialogResult.OK) OpenFile(d.FileName);
    }
    public void LoadEdif(string text, string fname, string? path = null)
    {
        try
        {
            Cursor = Cursors.WaitCursor;
            var nl = Edif.Parse(text);
            if (nl.Components.Count == 0)
            {
                Cursor = Cursors.Default;
                MessageBox.Show(this, "EDIF 에서 부품을 찾지 못했습니다.\n\n" + string.Join("\n", nl.Warnings.Take(10)) +
                    "\n\nOrCAD Capture 에서 Tools ▸ Create Netlist ▸ EDIF 2 0 0 또는 File ▸ Export Design ▸ EDIF 로 다시 만들어 보세요.",
                    "부품 없음", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (EdifMerge.LacksValues(nl)) { Cursor = Cursors.Default; MergeCompanionEdf(nl, path); Cursor = Cursors.WaitCursor; }
            var b = Board.Create(nl);
            Log($"EDIF 로드: {fname} — 부품 {nl.Components.Count}, 넷 {nl.Nets.Count}");
            var warns = nl.Warnings.Concat(b.Warnings).ToList();
            foreach (var w in warns) Log("  ⚠ " + w);
            // 처음 열 때는 빠른 배치만 (정밀 배치·후보 비교는 '자동배치' 버튼)
            Placer.EffortOverride = 0;
            try { Placer.Place(b, true); } finally { Placer.EffortOverride = null; }
            Log($"빠른 자동배치 완료 ({b.Width}×{b.Height}mm) — 더 좋은 배치는 '자동배치' (정밀 배치·후보 비교, 몇 분 걸림)");
            SetBoard(b);
            Cursor = Cursors.Default;
            if (warns.Count > 0)
            {
                tabs.SelectedIndex = 3;
                stInfo.Text = $"경고 {warns.Count}건 — 로그 탭 참고";
                MessageBox.Show(this, $"부품 {nl.Components.Count}개, 넷 {nl.Nets.Count}개를 읽었습니다.\n\n확인할 사항:\n• " +
                    string.Join("\n• ", warns.Take(8)) + (warns.Count > 8 ? $"\n… 외 {warns.Count - 8}건 (로그 탭)" : ""),
                    "EDIF 로드", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }
        catch (Exception ex) { Cursor = Cursors.Default; MessageBox.Show(this, "EDIF 읽기 실패: " + ex.Message, "오류", MessageBoxButtons.OK, MessageBoxIcon.Error); Log("오류: " + ex); }
    }
    // OrCAD Create Netlist 의 .EDN 에는 Value / PCB Footprint 가 없으므로, 같은 회로의 .EDF(Export Design) 에서 가져옴
    void MergeCompanionEdf(Netlist nl, string? path)
    {
        string? edf = null;
        if (path != null)
        {
            var dir = Path.GetDirectoryName(Path.GetFullPath(path)) ?? ".";
            var stem = Path.GetFileNameWithoutExtension(path);
            edf = Directory.EnumerateFiles(dir, stem + ".*")
                .FirstOrDefault(f => f.EndsWith(".edf", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".edif", StringComparison.OrdinalIgnoreCase));
        }
        if (edf == null)
        {
            if (MessageBox.Show(this, "이 넷리스트(.EDN)에는 부품 값과 PCB Footprint 가 들어 있지 않습니다.\n\n" +
                    "같은 회로를 OrCAD 에서 File ▸ Export Design ▸ EDIF 로 만든 .EDF 파일을 고르면 값과 풋프린트를 가져옵니다.\n" +
                    "EDF 를 고르시겠습니까? (아니요: 핀 수로만 풋프린트를 추정)", "EDF 에서 값 가져오기",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) { Log("  EDN 만 사용 — 부품 값 없음"); return; }
            using var d = new OpenFileDialog { Filter = "OrCAD 회로도 EDIF (*.edf;*.edif)|*.edf;*.edif|모든 파일|*.*", Title = "같은 회로의 EDF 고르기" };
            if (path != null) d.InitialDirectory = Path.GetDirectoryName(Path.GetFullPath(path));
            if (d.ShowDialog(this) != DialogResult.OK) return;
            edf = d.FileName;
        }
        try
        {
            var src = Edif.Parse(Edif.ReadFile(edf));
            var r = EdifMerge.Merge(nl, src);
            Log($"값·풋프린트를 {Path.GetFileName(edf)} 에서 가져옴: 연결로 맞춤 {r.ByNets}, 여러 파트 부품 {r.ByParts}, RefDes 로 맞춤 {r.ByRef}, 못 찾음 {r.Unmatched}");
        }
        catch (Exception ex) { Log("EDF 읽기 실패: " + ex.Message); MessageBox.Show(this, "EDF 읽기 실패: " + ex.Message, "오류", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }

    /// <summary>지금 열려 있는 프로젝트 파일 (저장 = 여기에 덮어씀). null = 아직 저장 안 한 새 프로젝트</summary>
    string? projectPath;
    string? saveSuggest;
    void SetProjectPath(string? p)
    {
        try { if (p != null) p = Path.GetFullPath(p); } catch { }
        projectPath = p;
        if (p != null) saveSuggest = p;
        Text = p == null ? AppVersion.Title : $"{Path.GetFileName(p)} — {AppVersion.Title}";
    }

    /// <summary>저장: 열어 둔 파일에 그대로 덮어씀 (전 내용은 같은 이름 .bak 으로). 새 프로젝트면 다른 이름으로 저장</summary>
    void Save()
    {
        if (board == null) return;
        if (projectPath == null || !projectPath.EndsWith(".ypcb", StringComparison.OrdinalIgnoreCase)) { SaveAs(); return; }
        WriteProject(projectPath);
    }

    void SaveAs()
    {
        if (board == null) return;
        var sug = saveSuggest ?? board.Name + ".ypcb";
        if (!sug.EndsWith(".ypcb", StringComparison.OrdinalIgnoreCase)) sug = Path.ChangeExtension(sug, ".ypcb");
        using var d = new SaveFileDialog
        {
            Filter = "yPCBArtwork 프로젝트 (*.ypcb)|*.ypcb", Title = "다른 이름으로 저장",
            FileName = Path.GetFileName(sug), OverwritePrompt = true,
        };
        try { var dir = Path.GetDirectoryName(sug); if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir)) d.InitialDirectory = dir; } catch { }
        if (d.ShowDialog(this) != DialogResult.OK) return;
        if (WriteProject(d.FileName)) SetProjectPath(d.FileName);
    }

    /// <summary>파일 쓰기: 있던 파일은 이름.bak 으로 남기고, 임시 파일에 다 쓴 뒤 바꿔 넣음 (쓰다 끊겨도 원본이 깨지지 않게)</summary>
    bool WriteProject(string path)
    {
        try
        {
            string tmp = path + ".tmp", bak = Path.ChangeExtension(path, ".bak");
            File.WriteAllText(tmp, board!.Serialize());
            if (File.Exists(path)) File.Replace(tmp, path, bak, true);
            else File.Move(tmp, path);
            Log("프로젝트 저장: " + path + (File.Exists(bak) ? $"  (이전 내용 → {Path.GetFileName(bak)})" : ""));
            stInfo.Text = $"저장했습니다: {Path.GetFileName(path)}" + (File.Exists(bak) ? $"  (이전 내용은 {Path.GetFileName(bak)})" : "");
            return true;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "저장 실패: " + ex.Message, "저장", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
        }
    }
    void ExportGerber()
    {
        if (board == null) return;
        FinishRefs(false, "Gerber 출력 전");   // 보드 밖·겹친 번호 글자는 출력 전에 고침
        using var d = new SaveFileDialog { Filter = "ZIP (*.zip)|*.zip", FileName = board.Name + "_gerber.zip" };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        var files = Gerber.ExportAll(board);
        Gerber.WriteZip(files, d.FileName);
        Log("Gerber 출력: " + d.FileName + " (" + string.Join(", ", files.Keys) + ")");
        stInfo.Text = "Gerber 저장 완료";
    }

    // ---------- 명령 ----------
    void AutoPlace()
    {
        if (board == null || router != null) return;
        Snapshot();
        board.Tracks = board.Tracks.Where(t => t.Locked).ToList();
        board.Vias = board.Vias.Where(v => v.Locked).ToList();
        board.Pours.Clear();     // 부품이 옮겨지면 예전 동박은 맞지 않음
        var r = RunPlace(board, btnAutoSize.Checked);
        if (r == null) return;
        int nFixed = board.Components.Count(c => c.Locked);
        Log($"자동배치 완료 ({board.Width}×{board.Height}mm)" + (nFixed > 0 ? $", 수동 위치 {nFixed}개 고정" : "") + (r.Failed.Count > 0 ? " — 배치 실패: " + string.Join(", ", r.Failed) : ""));
        grid.Refresh(); RefreshAll(); view.Fit();
    }
    /// <summary>진행 창을 띄우고 보드 사본에서 자동배치 → 결과를 보드에 옮김. 오류면 null</summary>
    PlaceResult? RunPlace(Board target, bool autoSize)
    {
        using var d = new PlaceProgressDialog(target, autoSize);
        d.ShowDialog(this);
        if (d.Error != null) { Log("자동배치 오류: " + d.Error.Message); MessageBox.Show(this, "자동배치 오류: " + d.Error.Message, "자동배치"); return null; }
        d.CopyTo(target);
        foreach (var m in d.History) Log("  " + m);
        return d.Result;
    }

    // 채널 바꾸기 추천 → 고른 것을 보드에 적용 (실행취소 가능)
    void PinSwapSuggest()
    {
        if (board == null || router != null) return;
        using var d = new PinSwapDialog(board);
        if (d.ShowDialog(this) != DialogResult.OK || d.Chosen.Count == 0) return;
        Snapshot();
        foreach (var s in d.Chosen)
        {
            int n0 = board.SwapLog.Count;
            int removed = PinSwap.Apply(board, s);
            Journal(board.SwapLog.Skip(n0));
            Log($"채널 스왑 {s.Ref} ({s.Value}): {s.Before:0.0} → {s.After:0.0} mm, 핀 {s.Changes.Count}개" + (removed > 0 ? $", 배선 {removed}개 지움(다시 배선)" : ""));
            foreach (var ch in s.Changes) Log($"   {s.Ref}.{ch.Pin}: {board.NetName(ch.OldNet)} → {board.NetName(ch.NewNet)}");
        }
        board.Pours.Clear();
        Log("  회로도도 같은 내용으로 고치세요 (채널 스왑 창의 CSV 저장)");
        view.DrcErrors.Clear(); RefreshAll();
    }

    // ---------- 수동배선: 두 핀 사이만 자동배선 (A) ----------
    void DoAutoConnect(int ca, int pa, int cb, int pb)
    {
        if (board == null || router != null) return;
        Snapshot();
        Cursor = Cursors.WaitCursor;
        (bool ok, string msg, int nt, int nv) r;
        try { r = ManualRoute.AutoConnect(board, ca, pa, cb, pb); }
        finally { Cursor = Cursors.Default; }
        string who = $"{board.Components[ca].Ref}.{PinSwap.PinOfPad(board.Components[ca], pa)} → {board.Components[cb].Ref}.{PinSwap.PinOfPad(board.Components[cb], pb)}";
        if (!r.ok) { if (undo.Count > 0) undo.Pop(); stInfo.Text = $"자동 연결 {who}: {r.msg}"; view.Invalidate(); return; }
        Log($"자동 연결 {who} ({board.NetName(board.Components[ca].PadNet[pa])}): 트랙 {r.nt}개, 비아 {r.nv}개 (수동 배선으로 고정)");
        stInfo.Text = $"자동 연결 {who}: 트랙 {r.nt}개, 비아 {r.nv}개 — 고칠 선은 클릭해 선택 후 끌기, Del 로 지우기";
        RefreshAll(); view.Invalidate();
    }

    // ---------- 핀 스왑 ----------
    void DoPinSwap(int ca, int pa, int cb, int pb)
    {
        if (board == null || router != null) return;
        Snapshot();
        var r = PinSwap.SwapPads(board, ca, pa, cb, pb);
        if (r == null) { if (undo.Count > 0) undo.Pop(); stInfo.Text = "핀 스왑: 두 핀의 넷이 같아서 바꿀 것이 없습니다"; return; }
        var (rec, removed) = r.Value;
        Journal(new[] { rec });
        board.Pours.Clear();
        Log($"핀 스왑 {rec.RefA}.{rec.PinA} ({rec.NetA}) ↔ {rec.RefB}.{rec.PinB} ({rec.NetB})" + (removed > 0 ? $", 배선 {removed}개 지움(다시 배선)" : ""));
        stInfo.Text = $"핀 스왑 완료: {rec.RefA}.{rec.PinA} ↔ {rec.RefB}.{rec.PinB} (스왑 이력 {board.SwapLog.Count}건) — 회로도도 같게 고치세요";
        view.DrcErrors.Clear(); RefreshAll(); view.Invalidate();
    }

    sealed record NetItem(Net Net, string Text) { public override string ToString() => Text; }
    void EditPinNet(PadWorld p)
    {
        if (board == null || router != null) return;
        var pin = PinSwap.PinOfPad(p.Comp, p.Idx);
        var f = new Form { Text = $"핀 넷 바꾸기 — {p.Comp.Ref}.{pin} (지금: {board.NetName(p.Net)})", Size = new Size(420, 520), StartPosition = FormStartPosition.CenterParent, Font = Font, ShowInTaskbar = false, MinimizeBox = false, MaximizeBox = false };
        var filter = new TextBox { Dock = DockStyle.Top, PlaceholderText = "검색: 넷 이름 또는 핀 (예: TxD, J14.2)" };
        var list = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false };
        var nets = board.Nets.OrderBy(n => n.Name, StringComparer.OrdinalIgnoreCase).ToList();
        string Label(Net n) => $"{n.Name}   ({string.Join(", ", n.Pads.Take(4).Select(q => board.Components[q.Comp].Ref + "." + PinSwap.PinOfPad(board.Components[q.Comp], q.Pad)))}{(n.Pads.Count > 4 ? $" 외 {n.Pads.Count - 4}" : "")})";
        void Fill()
        {
            list.BeginUpdate(); list.Items.Clear();
            list.Items.Add("(연결 없음)");
            foreach (var n in nets)
            {
                var it = new NetItem(n, Label(n));
                if (filter.Text.Length == 0 || n.Name.Contains(filter.Text, StringComparison.OrdinalIgnoreCase)
                    || n.Pads.Any(q => (board.Components[q.Comp].Ref + "." + PinSwap.PinOfPad(board.Components[q.Comp], q.Pad)).Equals(filter.Text, StringComparison.OrdinalIgnoreCase)))
                    list.Items.Add(it);
            }
            list.EndUpdate();
        }
        f.Shown += (_, _) => filter.Focus();
        filter.TextChanged += (_, _) => Fill();
        var note = new Label { Dock = DockStyle.Top, Height = 52, Padding = new Padding(6), Text = "이 핀을 옮길 넷을 고르세요. 넷 이름이나 그 넷에 붙은 핀으로 찾습니다.\n바뀐 두 넷의 배선은 지워집니다(다시 배선). 회로도도 같게 고치세요." };
        var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 40, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(4) };
        var ok = new Button { Text = "바꾸기", AutoSize = true, DialogResult = DialogResult.OK };
        var cancel = new Button { Text = "취소", AutoSize = true, DialogResult = DialogResult.Cancel };
        bottom.Controls.AddRange(new Control[] { cancel, ok });
        f.AcceptButton = ok; f.CancelButton = cancel;
        list.DoubleClick += (_, _) => { if (list.SelectedItem != null) f.DialogResult = DialogResult.OK; };
        f.Controls.Add(list); f.Controls.Add(filter); f.Controls.Add(note); f.Controls.Add(bottom);
        Fill();
        var res = f.ShowDialog(this); var sel = list.SelectedItem; f.Dispose();
        if (res != DialogResult.OK || sel == null) return;
        int net = sel is NetItem ni ? ni.Net.Id : 0;
        Snapshot();
        var r = PinSwap.SetNet(board, p.CompIndex, p.Idx, net);
        if (r == null) { if (undo.Count > 0) undo.Pop(); stInfo.Text = "같은 넷이라 바꿀 것이 없습니다"; return; }
        var (rec, removed) = r.Value;
        Journal(new[] { rec });
        board.Pours.Clear();
        Log($"핀 넷 바꾸기 {rec.RefA}.{rec.PinA}: {rec.NetA} → {rec.NetB}" + (removed > 0 ? $", 배선 {removed}개 지움(다시 배선)" : ""));
        stInfo.Text = $"핀 넷 바꾸기 완료: {rec.RefA}.{rec.PinA} → {rec.NetB} — 회로도도 같게 고치세요";
        view.DrcErrors.Clear(); RefreshAll(); view.Invalidate();
    }

    // ---------- .ypcb 파일 연결 ----------
    void SetFileAssoc(bool on)
    {
        try
        {
            if (on) FileAssoc.Register(); else FileAssoc.Unregister();
            bool now = FileAssoc.IsRegistered();
            string msg = on
                ? (now ? ".ypcb 파일을 yPCBArtwork 로 연결했습니다.\n탐색기에서 .ypcb 파일을 더블클릭하면 이 프로그램으로 열립니다.\n\n※ Windows 에서 다른 프로그램을 기본 앱으로 골라 둔 적이 있으면 그것이 먼저 쓰일 수 있습니다. 그럴 때는 .ypcb 파일 우클릭 ▸ 연결 프로그램 ▸ 다른 앱 선택 ▸ yPCBArtwork ▸ '항상 이 앱 사용'을 고르세요."
                         : "연결을 등록했지만 확인되지 않았습니다.")
                : (now ? "연결 해제가 확인되지 않았습니다." : ".ypcb 파일 연결을 해제했습니다.");
            Log(on ? $".ypcb 연결: {Environment.ProcessPath}" : ".ypcb 연결 해제");
            MessageBox.Show(this, msg, ".ypcb 파일 연결", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex) { MessageBox.Show(this, "파일 연결 실패: " + ex.Message, ".ypcb 파일 연결", MessageBoxButtons.OK, MessageBoxIcon.Error); }
    }

    // ---------- 거버에서 배치 가져오기 ----------
    void ImportGerberPlacement()
    {
        if (board == null) { MessageBox.Show(this, "먼저 회로도(EDF)나 프로젝트를 여세요.", "거버에서 배치 가져오기"); return; }
        if (router != null) return;
        var files = new GerberImport.Files();
        var f = new Form { Text = "거버에서 배치 가져오기", Size = new Size(760, 330), StartPosition = FormStartPosition.CenterParent, Font = Font, ShowInTaskbar = false, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false };
        var info = new Label { Dock = DockStyle.Top, Height = 70, Padding = new Padding(6), Text = "예전 보드의 거버를 고르세요. 'TOP 동박'은 꼭 필요하고, 'BOTTOM 동박'은 비아로 이어진 연결을 찾는 데, 'TOP 솔더마스크'는 패드를 정확히 찾는 데 씁니다. 보드 외곽이 따로 없으면 동박·마스크의 외곽선을 찾아 씁니다.\r\n[거버 여러 개 고르기]로 한꺼번에 고르면 파일 이름(art001/art002/sm001, GTL/GBL/GTS 등)으로 자동으로 나눕니다." };
        var tbl = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 5, Padding = new Padding(6) };
        for (int i = 0; i < 4; i++) tbl.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
        tbl.RowStyles.Add(new RowStyle(SizeType.Percent, 100));   // 남는 높이는 빈 줄이 가져감 (마지막 줄이 늘어나지 않게)
        tbl.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 130)); tbl.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); tbl.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 70));
        var boxes = new TextBox[4];
        string[] names = { "TOP 동박 (필수)", "BOTTOM 동박", "TOP 솔더마스크", "보드 외곽 (선택)" };
        for (int i = 0; i < 4; i++)
        {
            int ii = i;
            tbl.Controls.Add(new Label { Text = names[i], Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft }, 0, i);
            boxes[i] = new TextBox { Dock = DockStyle.Fill };
            tbl.Controls.Add(boxes[i], 1, i);
            var bt = new Button { Text = "찾기…", AutoSize = true };
            bt.Click += (_, _) => { using var od = new OpenFileDialog { Filter = "거버 (*.pho;*.gbr;*.gtl;*.gbl;*.gts;*.ger;*.art)|*.pho;*.gbr;*.gtl;*.gbl;*.gts;*.ger;*.art|모든 파일|*.*", Title = names[ii] }; if (od.ShowDialog(f) == DialogResult.OK) boxes[ii].Text = od.FileName; };
            tbl.Controls.Add(bt, 2, i);
        }
        var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 42, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(4) };
        var ok = new Button { Text = "배치 찾기", AutoSize = true, DialogResult = DialogResult.OK };
        var cancel = new Button { Text = "취소", AutoSize = true, DialogResult = DialogResult.Cancel };
        var multi = new Button { Text = "거버 여러 개 고르기…", AutoSize = true };
        multi.Click += (_, _) =>
        {
            using var od = new OpenFileDialog { Multiselect = true, Filter = "모든 파일|*.*", Title = "거버 파일들 (TOP/BOTTOM 동박, TOP 솔더마스크)" };
            if (od.ShowDialog(f) != DialogResult.OK) return;
            var g = GerberImport.Guess(od.FileNames);
            if (g.TopCopper != "") boxes[0].Text = g.TopCopper;
            if (g.BottomCopper != "") boxes[1].Text = g.BottomCopper;
            if (g.TopMask != "") boxes[2].Text = g.TopMask;
            if (g.Outline != "") boxes[3].Text = g.Outline;
            if (g.TopCopper == "") MessageBox.Show(f, "파일 이름으로 TOP 동박을 알 수 없습니다. 칸마다 직접 골라 주세요.", "거버에서 배치 가져오기");
        };
        bottom.Controls.AddRange(new Control[] { cancel, ok, multi });
        f.AcceptButton = ok; f.CancelButton = cancel;
        f.Controls.Add(tbl); f.Controls.Add(info); f.Controls.Add(bottom);
        var dr = f.ShowDialog(this);
        files.TopCopper = boxes[0].Text.Trim(); files.BottomCopper = boxes[1].Text.Trim(); files.TopMask = boxes[2].Text.Trim(); files.Outline = boxes[3].Text.Trim();
        f.Dispose();
        if (dr != DialogResult.OK) return;
        if (!File.Exists(files.TopCopper)) { MessageBox.Show(this, "TOP 동박 거버 파일이 없습니다.", "거버에서 배치 가져오기"); return; }

        // 실행 (진행 창)
        var src = board.DeepClone();
        var cts = new CancellationTokenSource();
        var pf = new Form { Text = "거버에서 배치 찾는 중", Size = new Size(460, 140), StartPosition = FormStartPosition.CenterParent, Font = Font, ShowInTaskbar = false, FormBorderStyle = FormBorderStyle.FixedDialog, ControlBox = false };
        var pl = new Label { Dock = DockStyle.Fill, Padding = new Padding(8), Text = "거버 읽는 중…" };
        var pc = new Button { Text = "중지", Dock = DockStyle.Bottom, Height = 32 };
        pc.Click += (_, _) => cts.Cancel();
        pf.Controls.Add(pl); pf.Controls.Add(pc);
        GerberImport.Result? result = null; Exception? err = null;
        var task = Task.Run(() =>
        {
            try { result = GerberImport.Run(src, files, s => { try { pl.BeginInvoke(() => pl.Text = s); } catch { } }, cts.Token); }
            catch (Exception ex) { err = ex; }
        });
        task.ContinueWith(_ => { try { pf.BeginInvoke(() => pf.Close()); } catch { } });
        pf.ShowDialog(this); pf.Dispose();
        task.Wait();
        if (err is OperationCanceledException) { stInfo.Text = "거버에서 배치 가져오기: 중지함"; return; }
        if (err != null || result == null) { MessageBox.Show(this, "거버 읽기 실패: " + err?.Message, "오류", MessageBoxButtons.OK, MessageBoxIcon.Error); return; }

        var r = result;
        var lines = new List<string>(r.Log);
        lines.Add("");
        lines.Add($"보드 크기를 거버 외곽 {r.Width:0.##} × {r.Height:0.##} mm 로 바꾸고, 기존 배선·비아·동박은 지웁니다.");
        lines.Add("배치한 부품은 '고정'(밝은 흰색)으로 둡니다. 자동배치해도 움직이지 않습니다.");
        if (r.NewFootprints > 0) lines.Add($"풋프린트가 거버 패드와 달라 거버 패드 그대로 새로 만든 부품 {r.NewFootprints}개 (이름 끝 _GBR).");
        if (r.Unplaced.Count > 0) lines.Add("못 맞춘 부품 (보드 오른쪽 밖에 둠, 손으로 놓으세요): " + string.Join(", ", r.Unplaced));
        lines.Add("※ 같은 넷에 붙은 바이패스 콘덴서처럼 서로 바꿔도 되는 부품은 번호가 예전 보드와 다를 수 있습니다.");
        var sf = new Form { Text = "거버에서 배치 가져오기 — 결과", Size = new Size(820, 420), StartPosition = FormStartPosition.CenterParent, Font = Font, ShowInTaskbar = false };
        var box = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = true, Font = new Font("Malgun Gothic", 9), Text = string.Join("\r\n", lines) };
        var bp = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 40, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(4) };
        var ok2 = new Button { Text = "보드에 반영", AutoSize = true, DialogResult = DialogResult.OK, Enabled = r.Placed > 0 };
        var cancel2 = new Button { Text = "취소", AutoSize = true, DialogResult = DialogResult.Cancel };
        bp.Controls.AddRange(new Control[] { cancel2, ok2 });
        sf.CancelButton = cancel2; sf.Controls.Add(box); sf.Controls.Add(bp);
        sf.Shown += (_, _) => { box.SelectionStart = 0; box.SelectionLength = 0; ok2.Focus(); };
        var res2 = sf.ShowDialog(this); sf.Dispose();
        if (res2 != DialogResult.OK) return;
        Snapshot();
        board = r.Board;
        view.Board = board; view.SwapFirst = null; view.ClearSelection();
        grid.SelectedObject = new BoardSettings(board);
        view.DrcErrors.Clear(); RefreshAll(); view.Fit(); view.Invalidate();
        Log($"거버에서 배치 가져오기: {files.TopCopper}");
        foreach (var l in lines.Where(l => l.Length > 0)) Log("  " + l);
        stInfo.Text = $"거버 배치 반영: {r.Placed}개 배치, 못 맞춘 부품 {r.Unplaced.Count}개 (Ctrl+Z 로 되돌리기)";
    }

    // ---------- 회로도 다시 읽기 (배치 유지) ----------
    void ReloadNetlistDialog()
    {
        if (board == null) { OpenEdfDialog(); return; }
        if (router != null) return;
        using var d = new OpenFileDialog { Filter = "EDIF netlist (*.edf;*.edn;*.edif;*.edo)|*.edf;*.edn;*.edif;*.edo|모든 파일|*.*", Title = "고친 회로도 EDIF 고르기 (배치 유지)" };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        Netlist nl;
        try
        {
            nl = Edif.Parse(Edif.ReadFile(d.FileName));
            if (nl.Components.Count == 0) { MessageBox.Show(this, "EDIF 에서 부품을 찾지 못했습니다.", "회로도 다시 읽기"); return; }
            if (EdifMerge.LacksValues(nl)) MergeCompanionEdf(nl, d.FileName);
        }
        catch (Exception ex) { MessageBox.Show(this, "EDIF 읽기 실패: " + ex.Message, "오류", MessageBoxButtons.OK, MessageBoxIcon.Error); return; }
        var r = NetlistUpdate.Apply(board, nl);
        var lines = new List<string>();
        if (!r.Any) lines.Add("바뀐 연결이 없습니다." + (r.Renamed > 0 ? $" (넷 이름만 {r.Renamed}개 바뀜)" : ""));
        foreach (var c in r.Changes) lines.Add("넷  " + c);
        foreach (var a in r.AddedParts) lines.Add("새 부품  " + a + "  — 보드 오른쪽 밖에 놓음, 끌어다 배치하세요");
        foreach (var a in r.RemovedParts) lines.Add("없어진 부품  " + a);
        foreach (var a in r.FootprintChanged) lines.Add("풋프린트  " + a);
        lines.Add("");
        lines.Add($"배선: 트랙 {r.KeptTracks}개 유지, {r.RemovedTracks}개 지움(바뀐 넷). 동박은 다시 채우세요." + (r.Renamed > 0 ? $"  넷 이름 바뀜 {r.Renamed}개(연결 같음)" : ""));
        if (board.SwapLog.Count > 0) lines.Add("※ 회로도에 옮기지 않은 핀·채널 스왑은 회로도대로 되돌아갑니다 (위 목록에 나옴).");

        var f = new Form { Text = $"회로도 다시 읽기 — {Path.GetFileName(d.FileName)}", Size = new Size(820, 480), StartPosition = FormStartPosition.CenterParent, Font = Font, ShowInTaskbar = false };
        var box = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false, Font = new Font("Malgun Gothic", 9), Text = string.Join("\r\n", lines) };
        var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 40, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(4) };
        var ok = new Button { Text = "보드에 반영", AutoSize = true, DialogResult = DialogResult.OK, Enabled = r.Any || r.Renamed > 0 };
        var cancel = new Button { Text = "취소", AutoSize = true, DialogResult = DialogResult.Cancel };
        bottom.Controls.AddRange(new Control[] { cancel, ok });
        f.CancelButton = cancel;
        f.Controls.Add(box); f.Controls.Add(bottom);
        var res = f.ShowDialog(this); f.Dispose();
        if (res != DialogResult.OK) return;
        Snapshot();
        var nb = r.Board;
        var now = DateTime.Now;
        var recs = r.Changes.SelectMany(c => c.Added.Select(k => (k, c.NewName, c.OldName))).Select(t => new SwapRecord
        {
            Time = now, Kind = "회로도", RefA = t.k[..t.k.IndexOf('.')], PinA = t.k[(t.k.IndexOf('.') + 1)..], NetA = t.OldName, NetB = t.NewName
        }).ToList();
        nb.SwapLog.AddRange(recs);
        Journal(recs);
        board = nb;
        view.Board = board; view.SwapFirst = null; view.ClearSelection();
        grid.SelectedObject = new BoardSettings(board);
        view.DrcErrors.Clear(); RefreshAll(); view.Invalidate();
        Log($"회로도 다시 읽기: {d.FileName}");
        foreach (var l in lines.Where(l => l.Length > 0)) Log("  " + l);
        stInfo.Text = $"회로도 반영: 넷 변경 {r.Changes.Count}, 새 부품 {r.AddedParts.Count}, 없어진 부품 {r.RemovedParts.Count} (Ctrl+Z 로 되돌리기)";
    }

    /// <summary>메뉴 버튼을 눌러 펼치면 그 버튼 위에 떠 있던 툴팁을 바로 숨기고, 펼쳐 있는 동안은 툴팁을 띄우지 않음
    /// (툴팁이 펼친 메뉴를 가리지 않게). 하위 메뉴도 같음. 메뉴를 닫으면 툴팁이 다시 나옴</summary>
    static void HideTipsOnDropDown(ToolStrip strip)
    {
        var hooked = new HashSet<ToolStripItem>();
        void Hook(ToolStripItem it)
        {
            if (it is not ToolStripDropDownItem dd || !hooked.Add(dd)) return;
            dd.DropDownOpening += (_, _) =>
            {
                var owner = dd.Owner;
                if (owner == null || !owner.ShowItemToolTips) return;
                owner.ShowItemToolTips = false;   // 지금 떠 있는 툴팁을 바로 숨김
                void Restore(object? s, EventArgs e) { dd.DropDownClosed -= Restore; owner.ShowItemToolTips = true; }
                dd.DropDownClosed += Restore;
            };
            dd.DropDown.ItemAdded += (_, e) => Hook(e.Item);
            foreach (ToolStripItem sub in dd.DropDownItems) Hook(sub);
        }
        strip.ItemAdded += (_, e) => Hook(e.Item);
        foreach (ToolStripItem it in strip.Items) Hook(it);
    }

    // ---------- 회로도(ysch) 역반영 ----------
    string? lastSchPath;
    void SaveBackToSchematic()
    {
        if (board == null) { MessageBox.Show(this, "먼저 보드를 여세요", "회로도에 PCB 변경 저장"); return; }
        var guess = (lastSchPath != null && File.Exists(lastSchPath) ? lastSchPath : null) ?? SchBackAnnotate.GuessSchPath(projectPath, saveSuggest);
        using var d = new OpenFileDialog
        {
            Filter = "ySchCAD 회로도 (*.ysch)|*.ysch|모든 파일|*.*", Title = "PCB 변경을 옮길 회로도(ysch) 고르기",
            InitialDirectory = Path.GetDirectoryName(guess ?? saveSuggest ?? projectPath ?? "") ?? "", FileName = guess != null ? Path.GetFileName(guess) : ""
        };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        SchBackAnnotate.Result r;
        try { r = SchBackAnnotate.Run(board, File.ReadAllText(d.FileName)); }
        catch (Exception ex) { MessageBox.Show(this, "회로도 읽기 실패: " + ex.Message, "오류", MessageBoxButtons.OK, MessageBoxIcon.Error); return; }
        lastSchPath = d.FileName;

        var lines = r.Lines().ToList();
        lines.Add("");
        if (r.SwappedPins > 0) lines.Add($"핀 스왑은 배선을 그대로 두고 그 자리의 핀 번호·이름을 맞바꿉니다 (부품 전용 심볼 {r.VariantSymbols}개, 이름 끝에 ~부품번호).");
        if (r.Unresolved.Count > 0) lines.Add($"'직접 고칠 것' 은 회로도에서 배선을 고쳐야 합니다. 해당 부품 아래에 빨간 메모({NotePrefixText})를 넣었습니다.");
        var f = new Form { Text = $"회로도에 PCB 변경 저장 — {Path.GetFileName(d.FileName)}", Size = new Size(860, 480), StartPosition = FormStartPosition.CenterParent, Font = Font, ShowInTaskbar = false };
        var box = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false, Font = new Font("Malgun Gothic", 9), Text = string.Join("\r\n", lines) };
        var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 40, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(4) };
        var ok = new Button { Text = "새 회로도로 저장…", AutoSize = true, DialogResult = DialogResult.OK, Enabled = r.Any };
        var cancel = new Button { Text = r.Any ? "취소" : "닫기", AutoSize = true, DialogResult = DialogResult.Cancel };
        bottom.Controls.AddRange(new Control[] { cancel, ok });
        f.CancelButton = cancel; f.AcceptButton = ok;
        f.Controls.Add(box); f.Controls.Add(bottom);
        var res = f.ShowDialog(this); f.Dispose();
        if (res != DialogResult.OK) return;

        var dir = Path.GetDirectoryName(d.FileName) ?? "";
        var stem = Path.GetFileNameWithoutExtension(d.FileName);
        if (stem.EndsWith("_PCB", StringComparison.OrdinalIgnoreCase)) stem = stem[..^4];
        using var sd = new SaveFileDialog { Filter = "ySchCAD 회로도 (*.ysch)|*.ysch", Title = "PCB 변경을 반영한 회로도 저장", InitialDirectory = dir, FileName = stem + "_PCB.ysch", OverwritePrompt = true };
        if (sd.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            if (File.Exists(sd.FileName)) File.Copy(sd.FileName, sd.FileName + ".bak", true);   // 덮어쓰면 전 내용은 .bak
            File.WriteAllText(sd.FileName, r.Json, new System.Text.UTF8Encoding(false));
        }
        catch (Exception ex) { MessageBox.Show(this, "저장 실패: " + ex.Message, "오류", MessageBoxButtons.OK, MessageBoxIcon.Error); return; }
        lastSchPath = sd.FileName;
        Log($"회로도에 PCB 변경 저장: {d.FileName} → {sd.FileName}");
        foreach (var l in lines.Where(l => l.Length > 0)) Log("  " + l);
        stInfo.Text = $"회로도 저장: 풋프린트 {r.Footprints.Count}, 핀 스왑 {r.SwappedPins}핀, 직접 고칠 것 {r.Unresolved.Count} → {Path.GetFileName(sd.FileName)}";
    }
    const string NotePrefixText = SchBackAnnotate.NotePrefix + " …";

    /// <summary>스왑 이력은 프로젝트 파일 말고도 %APPDATA%\yPCBArtwork\swap-history.csv 에 계속 덧붙여 둠 (저장을 잊어도 남도록)</summary>
    public static string JournalPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "yPCBArtwork", "swap-history.csv");
    void Journal(IEnumerable<SwapRecord> recs)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(JournalPath)!);
            bool head = !File.Exists(JournalPath);
            var sb = new System.Text.StringBuilder(head ? "Time,Board,Kind,RefA,PinA,NetA_before,RefB,PinB,NetB_before\r\n" : "");
            foreach (var r in recs)
                sb.Append($"{r.Time:yyyy-MM-dd HH:mm:ss},{board?.Name},{r.Kind},{r.RefA},{r.PinA},{r.NetA},{r.RefB},{r.PinB},{r.NetB}\r\n");
            File.AppendAllText(JournalPath, sb.ToString(), new System.Text.UTF8Encoding(head));
        }
        catch (Exception ex) { Log("스왑 이력 파일에 쓰지 못함: " + ex.Message); }
    }

    void ShowSwapLog()
    {
        if (board == null) { MessageBox.Show(this, "먼저 보드를 여세요", "스왑 이력"); return; }
        var f = new Form { Text = $"스왑 이력 — {board.Name} ({board.SwapLog.Count}건)", Size = new Size(760, 440), StartPosition = FormStartPosition.CenterParent, Font = Font, ShowInTaskbar = false };
        var lv = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, GridLines = true };
        foreach (var (c, w) in new[] { ("시각", 130), ("종류", 50), ("부품", 70), ("핀", 50), ("바꾸기 전 넷", 130), ("부품", 70), ("핀", 50), ("바꾸기 전 넷 / 새 넷", 160) }) lv.Columns.Add(c, w);
        foreach (var r in board.SwapLog)
            lv.Items.Add(new ListViewItem(new[] { r.Time.ToString("yyyy-MM-dd HH:mm"), r.Kind, r.RefA, r.PinA, r.NetA, r.RefB, r.PinB, r.NetB }));
        var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 40, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(4) };
        var close = new Button { Text = "닫기", AutoSize = true }; close.Click += (_, _) => f.Close();
        var csv = new Button { Text = "CSV 저장…", AutoSize = true };
        csv.Click += (_, _) =>
        {
            using var d = new SaveFileDialog { Filter = "CSV (*.csv)|*.csv", FileName = board.Name + "_swap.csv" };
            if (d.ShowDialog(f) == DialogResult.OK) { File.WriteAllText(d.FileName, PinSwap.LogCsv(board.SwapLog), new System.Text.UTF8Encoding(true)); Log("스왑 이력 저장: " + d.FileName); }
        };
        var all = new Button { Text = "전체 기록 파일 열기", AutoSize = true };
        all.Click += (_, _) => { if (File.Exists(JournalPath)) Process.Start(new ProcessStartInfo(JournalPath) { UseShellExecute = true }); else MessageBox.Show(f, "아직 기록이 없습니다", "스왑 이력"); };
        bottom.Controls.AddRange(new Control[] { close, csv, all });
        var note = new Label { Dock = DockStyle.Top, Height = 36, Padding = new Padding(6), Text = "이 보드의 스왑 이력 (프로젝트 저장 시 함께 저장). 모든 보드의 기록은 " + JournalPath + " 에도 계속 쌓입니다." };
        f.Controls.Add(lv); f.Controls.Add(note); f.Controls.Add(bottom);
        f.ShowDialog(this); f.Dispose();
    }

    void Unroute()
    {
        if (board == null || router != null) return;
        var ans = MessageBox.Show(this, "수동(고정) 배선은 유지할까요?\n예 = 자동배선만 삭제, 아니오 = 전부 삭제", "배선 삭제", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
        if (ans == DialogResult.Cancel) return;
        Snapshot();
        bool keep = ans == DialogResult.Yes;
        board.Tracks = keep ? board.Tracks.Where(t => t.Locked).ToList() : new();
        board.Vias = keep ? board.Vias.Where(v => v.Locked).ToList() : new();
        board.Pours.Clear();
        view.DrcErrors.Clear(); RefreshAll();
    }
    // 부품 풋프린트 변경 (부품 탭 더블클릭). '모두 변경' 체크 상태는 다음에 열 때도 그대로
    bool fpChangeAll;
    void ChangeFootprintDialog()
    {
        if (board == null || router != null || compList.SelectedItems.Count == 0) return;
        int ci = (int)compList.SelectedItems[0].Tag!;
        var c = board.Components[ci];
        using var dlg = new Form { Text = $"{c.Ref} 풋프린트 변경", FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent,
            MinimizeBox = false, MaximizeBox = false, ClientSize = new Size(460, 170), Font = Font };
        var lbl = new Label { Left = 12, Top = 12, Width = 436, Height = 44,
            Text = $"Value: {c.Value}   핀: {c.Pins.Count}\n목록 위쪽은 사용자 라이브러리입니다. 직접 입력도 됩니다 (예: R1608, C2012, SOIC8, LQFP64P0.5, HDR1X4)" };
        // 사용자 라이브러리 → 자주 쓰는 자동 생성 이름 순
        var tb = new ComboBox { Left = 12, Top = 62, Width = 340, DropDownStyle = ComboBoxStyle.DropDown, MaxDropDownItems = 24 };
        void FillNames(string keep)
        {
            tb.Items.Clear();
            // 칩 부품은 mm 이름만 (C0805 대신 C2012)
            foreach (var f in FootprintLibrary.Current.AllItems())
                if (Footprints.ToMetric(f.Name) == f.Name || FootprintLibrary.Current.Find(Footprints.ToMetric(f.Name)) == null) tb.Items.Add(f.Name);
            foreach (var n in new[] { "R1608", "R2012", "R3216", "C1608", "C2012", "C3216", "SOD123", "SOT23", "SOT23-5", "SOT223", "SOIC8", "SOIC14", "TSSOP20", "LQFP64P0.5", "DIP8", "HDR1X4", "HDR2X5", "TO220", "RAD0.2", "AXIAL0.4" })
                if (FootprintLibrary.Current.Find(n) == null) tb.Items.Add(n);
            // 지금 쓰는 풋프린트를 목록에서 골라 둠 (목록에 없으면 맨 위에 넣어서)
            int idx = tb.FindStringExact(keep);
            if (idx < 0 && keep.Length > 0) { tb.Items.Insert(0, keep); idx = 0; }
            tb.SelectedIndex = idx;
            if (idx < 0) tb.Text = keep;
        }
        FillNames(Footprints.ToMetric(c.FpName));
        var edit = new Button { Text = "편집기…", Left = 360, Top = 61, Width = 88 };
        var all = new CheckBox { Left = 12, Top = 98, Width = 436, Text = $"같은 Value 와 풋프린트({Footprints.ToMetric(c.FpName)})인 부품 모두 변경", Checked = fpChangeAll };
        var ok = new Button { Text = "확인", DialogResult = DialogResult.OK, Left = 290, Top = 132, Width = 75 };
        var cancel = new Button { Text = "취소", DialogResult = DialogResult.Cancel, Left = 373, Top = 132, Width = 75 };
        edit.Click += (_, _) =>
        {
            using var ed = new FootprintEditorForm(FootprintLibrary.Current, tb.Text.Trim(), c.Ref);
            var res = ed.ShowDialog(dlg);
            FillNames(tb.Text.Trim());
            if (res == DialogResult.OK && ed.ChosenName != null) { tb.Text = ed.ChosenName; dlg.DialogResult = DialogResult.OK; }
        };
        dlg.Controls.AddRange(new Control[] { lbl, tb, edit, all, ok, cancel });
        dlg.AcceptButton = ok; dlg.CancelButton = cancel;
        dlg.Shown += (_, _) => { tb.Focus(); tb.SelectAll(); };
        var dr = dlg.ShowDialog(this);
        fpChangeAll = all.Checked;
        if (dr != DialogResult.OK || string.IsNullOrWhiteSpace(tb.Text)) return;
        Snapshot();
        var name = tb.Text.Trim();
        var targets = all.Checked
            ? Enumerable.Range(0, board.Components.Count).Where(i => board.Components[i].Value == c.Value && string.Equals(Footprints.ToMetric(board.Components[i].FpName), Footprints.ToMetric(c.FpName), StringComparison.OrdinalIgnoreCase)).ToList()
            : new List<int> { ci };
        foreach (int i in targets) { var w = board.ChangeFootprint(i, name); if (w != null) Log("  ⚠ " + w); }
        if (Footprints.TryMake(name) == null) Log($"  ⚠ '{name}' 은(는) 알려진 패키지 이름이 아니어서 핀 수로 일반 풋프린트를 만들었습니다");
        Log($"풋프린트 변경: {string.Join(", ", targets.Select(i => board.Components[i].Ref))} → {name} (기존 배선은 다시 배선하세요)");
        RefreshAll();
    }

    // 풋프린트 편집기 (툴바). 닫은 뒤, 저장한 풋프린트를 쓰는 보드 부품이 있으면 새 모양으로 바꿀지 묻는다
    void OpenFootprintEditor()
    {
        if (router != null) return;
        string? start = board != null && view.SelComp is int sc ? board.Components[sc].FpName : null;
        using var ed = new FootprintEditorForm(FootprintLibrary.Current, start);
        ed.ShowDialog(this);
        if (board == null || ed.SavedNames.Count == 0) return;
        var targets = Enumerable.Range(0, board.Components.Count).Where(i => ed.SavedNames.Contains(board.Components[i].FpName)).ToList();
        if (targets.Count == 0) return;
        var names = string.Join(", ", targets.Select(i => board.Components[i].FpName).Distinct(StringComparer.OrdinalIgnoreCase));
        if (MessageBox.Show(this, $"보드에 {names} 풋프린트를 쓰는 부품이 {targets.Count}개 있습니다.\n저장한 새 모양으로 바꿀까요? (해당 부품의 배선은 다시 해야 할 수 있습니다)",
                "풋프린트 갱신", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        Snapshot();
        foreach (int i in targets) { var w = board.ChangeFootprint(i, board.Components[i].FpName); if (w != null) Log("  ⚠ " + w); }
        Log($"풋프린트 갱신: {string.Join(", ", targets.Select(i => board.Components[i].Ref))}");
        RefreshAll();
    }

    void ApplyPreset(BoardPreset p)
    {
        if (board == null || router != null) return;
        Snapshot();
        var msg = p.Apply(board);
        board.Tracks = board.Tracks.Where(t => t.Locked).ToList();
        board.Vias = board.Vias.Where(v => v.Locked).ToList();
        board.Pours.Clear();
        var r = RunPlace(board, true) ?? new PlaceResult();
        Log($"보드 구성: {p.Name} → {msg}, 보드 {board.Width}×{board.Height}mm" + (r.Failed.Count > 0 ? " — 배치 실패: " + string.Join(", ", r.Failed) : ""));
        stInfo.Text = "보드 구성 적용됨 — 자동배선을 실행하세요";
        grid.Refresh(); RefreshAll(); view.Fit();
    }

    // 동박 채우기 ↔ 제거 토글
    void TogglePour()
    {
        if (board == null || router != null) return;
        if (board.Pours.Count == 0) { RefillPour(); return; }
        Snapshot();
        int n = board.Pours.Count;
        board.Pours.Clear();
        Log($"── 동박 제거 ({n}개) ── 다시 채우려면 [동박 채우기]");
        RefreshAll();
    }

    void RefillPour()
    {
        if (board == null || router != null) return;
        if (PourSpec.Parse(board).Count == 0) { MessageBox.Show(this, "설계규칙 탭의 '채우기 넷'에 GND:B 처럼 넷 이름을 적어 주세요 (보드에 있는 넷이어야 함).", "동박 채우기"); return; }
        Snapshot();
        Cursor = Cursors.WaitCursor;
        Log("── 동박 채우기 ──");
        PourFiller.Fill(board, Log);
        Cursor = Cursors.Default;
        RefreshAll();
    }

    void ToggleManual()
    {
        view.SetManualMode(!view.ManualMode);
        btnManual.Checked = view.ManualMode; UpdateSidePanel();
    }
    void RunDrc()
    {
        if (board == null) return;
        var errs = Drc.Run(board);
        view.DrcErrors = errs;
        var counts = errs.GroupBy(e => e.Type).Select(g => g.Key + ":" + g.Count());
        Log($"── DRC: 오류 {errs.Count}건 {string.Join(" ", counts)}");
        foreach (var e in errs.Take(200)) Log("  " + e);
        stInfo.Text = $"DRC 오류 {errs.Count}건 (로그 탭 참고)";
        tabs.SelectedIndex = 3;
        view.Invalidate();
    }

    // ---------- 자동배선 (UI 스레드에서 조금씩 실행 → 진행 상황 실시간 표시) ----------
    void StartRoute()
    {
        if (board == null || router != null) return;
        Snapshot();
        Log("── 자동배선 시작 ──");
        routeWatch = Stopwatch.StartNew();
        int tears = Teardrops.Remove(board);   // 티어드롭은 배선이 끝난 뒤 다시 넣음
        if (tears > 0) Log($"  티어드롭 {tears}개를 지우고 시작 (배선 뒤 배선 ▾ ▸ 티어드롭 넣기)");
        router = new Router(board, Log);
        routeTotal = Math.Max(1, router.Remaining);
        btnStop.Enabled = true; btnRoute.Enabled = false; progress.Visible = true; progress.Value = 0;
        routeTimer.Start();
    }
    void RouteTick()
    {
        if (router == null) { routeTimer.Stop(); return; }
        var t = Stopwatch.StartNew();
        while (!router.Done && t.ElapsedMilliseconds < 40) router.Step();
        double frac = (router.Iter - 1 + Math.Max(0, 1 - (double)router.Remaining / routeTotal)) / router.MaxIter;
        progress.Value = (int)Math.Clamp(frac * 100, 0, 100);
        stInfo.Text = $"반복 {router.Iter}/{router.MaxIter} · 대기 {router.Remaining} · 실패 {router.FailCount}";
        view.RoutingNet = router.Done ? null : router.Current?.Name;
        RefreshAll();
        if (router.Done)
        {
            Log($"소요 {routeWatch.Elapsed.TotalSeconds:F2}s");
            StopRoute();
            if (autoRefsAfterRoute) FinishRefs(true, "자동배선 끝");   // 마무리: 부품 번호 글자 정리
        }
    }
    void StopRoute()
    {
        routeTimer.Stop();
        if (router != null && !router.Done) Log("배선 중지됨");
        router = null; view.RoutingNet = null;
        btnStop.Enabled = false; btnRoute.Enabled = true; progress.Visible = false;
        RefreshAll();
    }

    void UpdateActiveLabel() =>
        lblActive.Text = "활성: " + (view.PartsActive ? "부품" : view.ActiveLayer == 0 ? "TOP" : "BOTTOM") + $" (L)   이동 {view.MoveStep}mm (H)";
    void SetPin1Snap(bool on, bool save = true)
    {
        view.Pin1Snap = on; menuPin1.Checked = on; UpdateSidePanel();
        if (save) { try { var s = LibSettings.Load(); s.Pin1Snap = on; s.Save(); } catch { } stInfo.Text = on ? "격자 맞춤: 1번 핀" : "격자 맞춤: 부품 중심"; }
    }
    /// <summary>이동 한 칸 바꾸기 (설정에 저장)</summary>
    void SetMoveStep(double st, bool save = true)
    {
        if (!BoardView.Steps.Contains(st)) st = 1.27;
        view.MoveStep = st;
        foreach (var it in menuSteps) it.Checked = (double)it.Tag! == st;
        UpdateActiveLabel(); UpdateSidePanel();
        if (save) { try { var s = LibSettings.Load(); s.MoveStep = st; s.Save(); } catch { } stInfo.Text = $"이동 한 칸: {BoardView.StepText(st)}  (H: 1.27 → 0.635 → 0.3175 → 0.254 차례로)"; }
    }
    void CycleMoveStep() { int i = Array.IndexOf(BoardView.Steps, view.MoveStep); SetMoveStep(BoardView.Steps[(i + 1) % BoardView.Steps.Length]); }

    // ---------- 키보드 ----------
    /// <summary>
    /// 보드 단축키를 받을지: 왼쪽 패널(설계규칙·부품·넷·로그)에서 글을 쓰거나 목록을 움직이는 중이 아니면 받음.
    /// 예전에는 화면(view)에 포커스가 있을 때만 받아서, 잠금·절전 뒤 포커스가 다른 데로 가면 키가 전부 먹통이 됐음.
    /// </summary>
    bool BoardKeys => board != null && (view.Focused || !tabs.ContainsFocus);

    protected override void OnActivated(EventArgs e)
    {
        base.OnActivated(e);
        RecoverInput();
    }
    /// <summary>창이 다시 활성화되거나 잠금 해제·절전 복귀 때: 남아 있던 끌기 상태를 버리고 화면에 포커스</summary>
    void RecoverInput()
    {
        view.ResetTransient();
        if (!tabs.ContainsFocus && !view.Focused) view.Focus();
    }
    void OnSessionSwitch(object? s, Microsoft.Win32.SessionSwitchEventArgs e)
    {
        if (e.Reason is Microsoft.Win32.SessionSwitchReason.SessionUnlock or Microsoft.Win32.SessionSwitchReason.ConsoleConnect or Microsoft.Win32.SessionSwitchReason.RemoteConnect)
            try { BeginInvoke(RecoverInput); } catch { }
    }
    void OnPowerModeChanged(object? s, Microsoft.Win32.PowerModeChangedEventArgs e)
    {
        if (e.Mode == Microsoft.Win32.PowerModes.Resume) try { BeginInvoke(RecoverInput); } catch { }
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        keyData = Kbd.Fix(keyData);   // 잠금·절전 뒤 Ctrl/Alt 가 눌린 채로 남은 것으로 오는 것 바로잡기
        if (keyData == (Keys.Control | Keys.Z)) { DoUndo(); return true; }
        if (keyData == (Keys.Control | Keys.Y)) { DoRedo(); return true; }
        if (keyData == (Keys.Control | Keys.Shift | Keys.O)) { OpenProjectDialog(); return true; }
        if (keyData == (Keys.Control | Keys.S)) { Save(); return true; }
        if (keyData == (Keys.Control | Keys.Shift | Keys.S)) { SaveAs(); return true; }
        if (keyData == (Keys.Control | Keys.O)) { OpenEdfDialog(); return true; }
        if (keyData == (Keys.Control | Keys.P)) { ShowPrint(); return true; }
        if (keyData == (Keys.Control | Keys.Shift | Keys.P)) { ShowPhoto(); return true; }
        if (keyData == (Keys.Control | Keys.Shift | Keys.E)) { ExportGlb(); return true; }
        if (keyData == (Keys.Control | Keys.F)) { FindDialog(); return true; }
        // 선택한 부품 화살표 이동: 한 칸(MoveStep), Shift = 0.254mm, Ctrl = 0.0254mm
        if (BoardKeys && !view.ManualMode)
        {
            var k = keyData & Keys.KeyCode;
            if (k is Keys.Left or Keys.Right or Keys.Up or Keys.Down)
            {
                // 길게 누르면 반복 입력이 쌓이는데, 키를 뗀 뒤 남은 입력은 버림 → 떼는 즉시 멈춤
                //  (처음 누른 것은 빨리 떼었어도 항상 한 칸 움직임 — 반복 입력만 검사)
                if (Kbd.IsRepeat(msg) && (!Kbd.Down(k) || Kbd.StaleRepeat(msg))) { Kbd.DropQueuedRepeats(msg.HWnd, k); return true; }
                Kbd.DropQueuedRepeats(msg.HWnd, k);   // 밀려 쌓인 반복은 버리고 지금 것 하나만
                double st = view.SelRef != null   // 부품 번호 글자만 골랐으면 글자를 잘게
                    ? (keyData.HasFlag(Keys.Control) || keyData.HasFlag(Keys.Shift) ? 0.05 : 0.254)
                    : keyData.HasFlag(Keys.Control) ? 0.0254 : keyData.HasFlag(Keys.Shift) ? 0.254 : view.MoveStep;
                double dx = k == Keys.Left ? -st : k == Keys.Right ? st : 0, dy = k == Keys.Up ? -st : k == Keys.Down ? st : 0;
                if (view.NudgeSelected(dx, dy)) return true;
            }
        }
        if (keyData == Keys.F1) { ShowManual(); return true; }
        if (keyData == (Keys.Shift | Keys.F1)) { ShowShortcuts(); return true; }
        // 작업 순서대로: F6 자동배치 → F7 자동배선 → F8 DRC → F9 Gerber, F11 다듬기
        if (board != null)
        {
            if (keyData == Keys.F6) { if (router == null) AutoPlace(); return true; }
            if (keyData == Keys.F7) { if (router != null) StopRoute(); else StartRoute(); SyncLeftBar(); return true; }
            if (keyData == Keys.F8) { RunDrc(); return true; }
            if (keyData == Keys.F9) { ExportGerber(); return true; }
            if (keyData == Keys.F11) { TidyCommand(); return true; }
            if (keyData == (Keys.Shift | Keys.F11)) { TidyAllCommand(); return true; }
        }
        if (keyData == Keys.F4) { menuSide.Checked = !menuSide.Checked; return true; }
        if (keyData == Keys.F2 && board != null) { if (!view.GoToSelected()) stInfo.Text = "F2: 먼저 부품을 고르세요 (화면 또는 부품 탭)"; return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!BoardKeys) return;
        if ((Kbd.Mods & (Keys.Control | Keys.Alt)) != 0) return;   // Ctrl/Alt 조합은 ProcessCmdKey 에서
        switch (e.KeyCode)
        {
            case Keys.R: if (e.Shift) stInfo.Text = view.RerouteSelected(); else view.RotateSelected(); break;
            case Keys.G: if (e.Shift) view.UngroupSelected(); else view.GroupSelected(); break;
            case Keys.N: if (!view.ToggleRefRotSelected()) stInfo.Text = "N: 먼저 부품을 고르세요 (번호 글자 가로/세로)"; break;
            case Keys.B: if (!view.FlipSelected()) stInfo.Text = "B: 먼저 부품을 고르세요 (TOP ↔ BOTTOM)"; break;
            case Keys.E: stInfo.Text = view.ExpandTrackSelection(); break;
            case Keys.T: AddSilkText(); break;
            case Keys.K: LockKey(); break;
            case Keys.Oemplus when view.SelectedSlot != null: case Keys.Add when view.SelectedSlot != null: view.ResizeSelectedSlot(0.1); break;
            case Keys.OemMinus when view.SelectedSlot != null: case Keys.Subtract when view.SelectedSlot != null: view.ResizeSelectedSlot(-0.1); break;
            // + / - : 고른 글자 크기 · 고른 배선 두께, 고른 것이 없으면 확대 / 축소
            case Keys.Oemplus: case Keys.Add: if (view.SelRef != null ? !view.ResizeSelectedRef(0.1) : !view.SetSelectedWidth(0.05, true)) view.ZoomBy(1.25); break;
            case Keys.OemMinus: case Keys.Subtract: if (view.SelRef != null ? !view.ResizeSelectedRef(-0.1) : !view.SetSelectedWidth(-0.05, true)) view.ZoomBy(1 / 1.25); break;
            case Keys.Delete: case Keys.Back:
                if (e.KeyCode == Keys.Back && view.UndoCutoutPoint()) break;
                DeleteSelected(); break;
            case Keys.U: CycleCutoutTool(); break;
            case Keys.O: ToggleSlotTool(); break;
            case Keys.Enter: if (!view.FinishCutoutPolygon()) return; break;
            case Keys.M: ToggleMeasure(); break;
            case Keys.L: view.CycleActive(); break;
            case Keys.F: case Keys.Home: view.Fit(); break;
            case Keys.A: if (!view.ManualMode || !view.AutoConnectAtCursor()) return; break;
            case Keys.H: CycleMoveStep(); break;
            case Keys.X: if (!view.MirrorSelected(true)) stInfo.Text = "X: 먼저 부품을 고르세요 (2개 이상)"; break;
            case Keys.Y: if (!view.MirrorSelected(false)) stInfo.Text = "Y: 먼저 부품을 고르세요 (2개 이상)"; break;
            case Keys.W: if (e.Shift) { if (!TrackWidthDialog()) stInfo.Text = "Shift+W: 먼저 배선(트랙)을 고르세요"; } else ToggleManual(); break;
            case Keys.V: view.ManualVia(); break;
            case Keys.S: if (!view.ManualMode && !view.PinSwapAtCursor()) stInfo.Text = "S: 핀 위에 마우스를 두고 누르세요 (핀 스왑)"; break;
            case Keys.Escape:
                if (view.TidyBoxMode) { view.SetTidyBox(false); SyncLeftBar(); break; }
                if (view.CancelPinSwap()) break;
                if (view.SlotTool) { view.SetSlotTool(false); UpdateSidePanel(); break; }
                if (view.CancelCutout()) { UpdateSidePanel(); break; }
                if (view.CancelPlaceText()) break;
                if (view.MeasureMode) { view.SetMeasureMode(false); UpdateSidePanel(); break; }
                if (view.InManualRoute) view.FinishManual();
                else if (view.ManualMode) ToggleManual();
                else view.ClearSelection();
                break;
            default: return;
        }
        e.Handled = true;
    }

    // 자동 검증용: 샘플을 배치/배선한 화면을 PNG 로 저장
    public void RenderSampleTo(string png)
    {
        LoadEdif(Samples.BlinkerEdf(), "blinker.edf (샘플)");
        Router.RouteAll(board!, Log);
        RefreshAll(); view.Fit();
        try
        {
            using var bmp = new Bitmap(ClientSize.Width, ClientSize.Height);
            DrawToBitmap(bmp, new Rectangle(Point.Empty, ClientSize));
            bmp.Save(png);
        }
        catch (Exception ex) { Log("PNG 저장 실패: " + ex.Message); }
    }
    void ShowPhoto()
    {
        if (board == null) { stInfo.Text = "먼저 보드를 여세요"; return; }
        using var f = new PhotoViewForm(board);
        if (Icon != null) f.Icon = Icon;
        f.ShowDialog(this);
    }
    void ShowPrint()
    {
        using var f = new PrintBoardForm(board);
        if (Icon != null) f.Icon = Icon;
        if (f.ShowDialog(this) == DialogResult.OK) Log("인쇄 보냄: " + board.Name);
    }

    void AddMountingHoles()
    {
        if (board == null || router != null) return;
        using var f = new MountingHoleForm(board);
        if (f.ShowDialog(this) != DialogResult.OK) return;
        Snapshot();
        if (f.RemoveOnly)
        {
            int k = MountingHoles.Remove(board);
            Log($"고정홀 {k}개 지움");
        }
        else
        {
            var o = f.Options;
            var refs = MountingHoles.Place(board, o);
            Log($"고정홀 넣음: {string.Join(", ", refs)} — Ø{o.Drill:0.##} {(o.Plated ? $"도금(링 Ø{o.Pad:0.##})" : "비도금")}, 모서리에서 {o.Margin:0.##} mm, 부품 금지 Ø{o.Keep:0.##}");
            stInfo.Text = $"고정홀 {refs.Count}개 넣음 (잠김). 이미 배선했다면 DRC 로 구멍 근처 트랙을 확인하세요. Ctrl+Z 로 되돌리기";
        }
        view.ClearSelection(); view.DrcErrors.Clear(); RefreshAll(); view.Invalidate();
    }

    void AlignToGrid()
    {
        if (board == null || router != null) return;
        var sel = view.SelectedComps();
        using var f = new AlignGridForm(sel.Count, view.Pin1Snap, view.MoveStep);
        if (f.ShowDialog(this) != DialogResult.OK) return;
        var list = (f.OnlySelected ? sel : Enumerable.Range(0, board.Components.Count))
            .Where(i => !MountingHoles.IsHole(board.Components[i]) && (f.IncludeLocked || !board.Components[i].Locked)).ToList();
        Snapshot();
        var (n, mx) = board.AlignToGrid(list, f.Step, f.Pin1);
        string msg = $"격자 {f.Step}mm 에 맞춤 ({(f.Pin1 ? "1번 핀" : "중심")} 기준): {list.Count}개 중 {n}개 옮김, 가장 크게 {mx:0.###}mm";
        Log(msg); stInfo.Text = msg + (board.Tracks.Count > 0 && n > 0 ? " — 배선이 어긋났을 수 있으니 DRC 로 확인 (Ctrl+Z 되돌리기)" : "");
        RefreshAll(); view.Invalidate();
    }

    /// <summary>T: 선택한 배선(선분/구간/넷) 두께 입력</summary>
    bool TrackWidthDialog()
    {
        var ts = view.SelectedTracks();
        if (board == null || ts.Count == 0) return false;
        var R = board.Rules;
        using var f = new Form { Text = "배선 두께", Font = Font, StartPosition = FormStartPosition.CenterParent, ShowInTaskbar = false, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, ClientSize = new Size(360, 170) };
        string what = view.TrackSelLevel switch { 1 => "핀 to 핀 구간", 2 => "넷 전체", _ => "선분" };
        f.Controls.Add(new Label { Text = $"{what}: 트랙 {ts.Count}개, 지금 {string.Join(", ", ts.Select(t => Math.Round(t.W, 3)).Distinct().OrderBy(w => w))} mm", Location = new Point(12, 12), AutoSize = true });
        f.Controls.Add(new Label { Text = "새 두께 (mm)", Location = new Point(12, 45), AutoSize = true });
        var box = new ComboBox { Location = new Point(110, 42), Width = 110, DropDownStyle = ComboBoxStyle.DropDown, ImeMode = ImeMode.Alpha, Text = Math.Round(ts[0].W, 3).ToString(System.Globalization.CultureInfo.InvariantCulture) };
        box.Items.AddRange(new object[] { R.TrackWidth.ToString(System.Globalization.CultureInfo.InvariantCulture), R.PowerWidth.ToString(System.Globalization.CultureInfo.InvariantCulture), "0.2", "0.3", "0.4", "0.5", "0.8", "1.0", "1.5", "2.0" });
        f.Controls.Add(box);
        f.Controls.Add(new Label { Text = $"신호 {R.TrackWidth} / 전원 {R.PowerWidth} (설계규칙)", Location = new Point(12, 78), AutoSize = true, ForeColor = Color.DimGray });
        var ok = new Button { Text = "바꾸기", Location = new Point(170, 120), Width = 85, DialogResult = DialogResult.OK };
        var cancel = new Button { Text = "취소", Location = new Point(262, 120), Width = 85, DialogResult = DialogResult.Cancel };
        f.Controls.AddRange(new Control[] { ok, cancel }); f.AcceptButton = ok; f.CancelButton = cancel;
        f.Shown += (_, _) => { box.Focus(); box.SelectAll(); };
        while (f.ShowDialog(this) == DialogResult.OK)
        {
            if (TextNorm.TryNum(box.Text, out var w) && w >= 0.1 && w <= 10) { view.SetSelectedWidth(w); stInfo.Text = view.Describe(); return true; }
            MessageBox.Show(this, "두께를 0.1 ~ 10 mm 사이 숫자로 적어 주세요.", "배선 두께");
        }
        return true;
    }

    void PowerGroupPlace()
    {
        if (board == null || router != null) return;
        using var f = new PowerGroupForm(board, btnAutoSize.Checked);
        if (f.ShowDialog(this) != DialogResult.OK) return;
        var order = f.Order; bool auto = f.AutoSize2; var vert = f.Vertical;
        Snapshot();
        board.Tracks = board.Tracks.Where(t => t.Locked).ToList();
        board.Vias = board.Vias.Where(v => v.Locked).ToList();
        board.Pours.Clear();
        using var d = new PlaceProgressDialog(board, auto, (w, rep, ct) => PowerGroups.Place(w, order, auto, vert, rep, ct), "전원별 묶어 배치");
        d.ShowDialog(this);
        if (d.Error != null) { Log("전원별 묶어 배치 오류: " + d.Error.Message); MessageBox.Show(this, "배치 오류: " + d.Error.Message, "전원별 묶어 배치"); return; }
        d.CopyTo(board);
        foreach (var m in d.History) Log("  " + m);
        var gs = PowerGroups.Classify(board, order);
        PowerGroups.Layout(board, gs, vert);
        PowerGroups.SaveRegions(board, gs); view.SelRegion = null;
        menuRegions.Checked = f.ShowRegions;
        Log($"전원별 묶어 배치 ({board.Width}×{board.Height}mm): " + string.Join(" → ", gs.Select(g => $"{g.Name} {g.Comps.Count}개")) + (d.Result.Failed.Count > 0 ? " — 못 놓음: " + string.Join(", ", d.Result.Failed) : ""));
        stInfo.Text = "전원별 묶어 배치 끝. 영역 이름표·테두리를 눌러 고르면 끌어 옮기기(부품도 함께)·손잡이로 크기 조절·Del 로 지우기";
        grid.Refresh(); RefreshAll(); view.Fit();
    }

}
