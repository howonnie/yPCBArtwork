// yPCBArtwork - 왼쪽 도구 막대 (설계규칙 탭과 보드 화면 사이): 자주 쓰는 기능을 아이콘으로
//  ySchCAD 의 세로 도구 막대와 같은 모양. 아이콘에 마우스를 올리면 이름과 단축키가 보입니다.
using YPcb.Core;

namespace YPcb.App;

public partial class MainForm
{
    ToolStrip leftBar = null!;
    readonly List<(ToolStripButton btn, Func<bool> on)> leftChecks = new();
    readonly List<(ToolStripButton btn, Func<bool> enabled)> leftEnables = new();
    readonly Stack<string> redo = new();

    ToolStrip BuildLeftBar()
    {
        var ts = new ToolStrip
        {
            Dock = DockStyle.Left, LayoutStyle = ToolStripLayoutStyle.VerticalStackWithOverflow, GripStyle = ToolStripGripStyle.Hidden,
            ImageScalingSize = new Size(24, 24), Padding = new Padding(2, 4, 2, 4), RenderMode = ToolStripRenderMode.System,
            BackColor = Color.FromArgb(243, 245, 248), ShowItemToolTips = true, CanOverflow = true
        };
        ToolStripButton B(string icon, string name, string key, Action a, string? more = null, Func<bool>? on = null, Func<bool>? enabled = null)
        {
            var b = new ToolStripButton { Image = ToolIcons.Get(icon), DisplayStyle = ToolStripItemDisplayStyle.Image, AutoSize = false, Size = new Size(32, 30), Margin = new Padding(1, 1, 1, 1),
                ToolTipText = name + (key.Length > 0 ? $"  ({key})" : "") + (more != null ? "\n" + more : "") };
            b.Click += (_, _) => { a(); if (board != null) view.Focus(); SyncLeftBar(); };
            if (on != null) leftChecks.Add((b, on));
            if (enabled != null) leftEnables.Add((b, enabled));
            ts.Items.Add(b); return b;
        }
        void Sep() => ts.Items.Add(new ToolStripSeparator());
        bool Has() => board != null;

        // 파일
        B("open", "EDF 열기", "Ctrl+O", OpenEdfDialog, "OrCAD 에서 만든 EDIF 넷리스트(.edf/.edn)를 엽니다. 프로젝트(.ypcb)는 Ctrl+Shift+O");
        B("save", "저장", "Ctrl+S", Save, "열어 둔 .ypcb 에 덮어씀 (전 내용은 .bak)", enabled: Has);
        B("undo", "되돌리기", "Ctrl+Z", DoUndo, enabled: () => undo.Count > 0 && router == null);
        B("redo", "다시 실행", "Ctrl+Y", DoRedo, enabled: () => redo.Count > 0 && router == null);
        Sep();
        // 보기
        B("fit", "화면 맞춤", "Home / F", () => view.Fit(), enabled: Has);
        B("zoomin", "확대", "+ (고른 것이 없을 때) / 휠", () => view.ZoomBy(1.25), enabled: Has);
        B("zoomout", "축소", "- (고른 것이 없을 때) / 휠", () => view.ZoomBy(1 / 1.25), enabled: Has);
        B("layer", "활성 레이어 바꾸기", "L", () => view.CycleActive(), "TOP → BOTTOM → 부품. 클릭할 때 활성인 것을 먼저 고릅니다", enabled: Has);
        Sep();
        // 배치·배선
        B("place", "자동배치", "F6", AutoPlace, "고정(K)한 부품은 그대로 두고 배치합니다", enabled: () => Has() && router == null);
        B("route", "자동배선 / 중지", "F7", () => { if (router != null) StopRoute(); else StartRoute(); }, "배선 중에 다시 누르면 중지", on: () => router != null, enabled: Has);
        B("manual", "수동배선", "W", ToggleManual, "패드 클릭 → 클릭으로 꺾기 → V 비아 → A 흰 핀까지 자동 → 더블클릭/Esc 끝", on: () => view.ManualMode, enabled: Has);
        B("tidy", "배선 다듬기", "F11", TidyCommand, "고른 배선(핀 to 핀 구간)을 0/45/90° 로 반듯하게, 계단·지그재그·쓸모없는 비아·꼬리 정리.\n아무것도 안 골랐으면 다듬을 구역을 끌어서 고릅니다. Shift+F11 = 보드 전체", on: () => view.TidyBoxMode, enabled: Has);
        B("reroute", "구간 다시 배선", "Shift+R", () => stInfo.Text = view.RerouteSelected(), "고른 배선의 두 핀 사이만 지우고 다시 자동배선", enabled: () => Has() && view.SelTrack != null);
        B("delete", "지우기 (배선·비아·글자…)", "Del", DeleteSelected, "고른 배선 구간·비아·실크 글자·영역·컷아웃·슬롯홀", enabled: Has);
        Sep();
        // 부품
        B("rotate", "회전 (우로 90°)", "R", () => view.RotateSelected(), enabled: () => Has() && view.SelComp != null);
        B("flip", "TOP ↔ BOTTOM 면 바꾸기", "B", () => { if (!view.FlipSelected()) stInfo.Text = "먼저 부품을 고르세요"; }, enabled: () => Has() && view.SelComp != null);
        B("lock", "고정 / 잠금", "K", LockKey, "부품: 자동배치가 안 옮김. 배선: 자동배선이 안 바꿈", enabled: Has);
        Sep();
        // 검사·출력
        B("measure", "거리 재기", "M", ToggleMeasure, on: () => view.MeasureMode, enabled: Has);
        B("drc", "DRC 검사", "F8", RunDrc, enabled: Has);
        B("pour", "동박 채우기 / 제거", "", TogglePour, "설계규칙 '채우기 넷' (기본 GND:B)", on: () => board != null && board.Pours.Count > 0, enabled: () => Has() && router == null);
        B("gerber", "Gerber 출력", "F9", ExportGerber, "제조용 ZIP (GTL/GBL/GTS/GBS/GTO/GKO/DRL)", enabled: Has);
        Sep();
        B("help", "사용설명서", "F1", ShowManual, "단축키 표는 Shift+F1");
        HideTipsOnDropDown(ts);
        leftBar = ts;
        return ts;
    }

    /// <summary>도구 막대 버튼의 눌림·사용 가능 상태를 지금 상태에 맞춤</summary>
    void SyncLeftBar()
    {
        if (leftBar == null) return;
        foreach (var (b, on) in leftChecks) b.Checked = on();
        foreach (var (b, en) in leftEnables) b.Enabled = en();
    }

    /// <summary>Del: 고른 비아 → 슬롯 → 컷아웃 → 글자 → 영역 → 배선 순서로 지움</summary>
    void DeleteSelected()
    {
        if (view.DeleteSelectedVia()) return;
        if (!view.DeleteSelectedSlot() && !view.DeleteSelectedCutout() && !view.DeleteSelectedText() && !view.DeleteSelectedRegion()) view.DeleteSelectedTrack();
    }

    /// <summary>F11 다듬기: 고른 배선·비아가 있으면 그것을, 없으면 구역 고르기 시작 (다시 누르면 취소)</summary>
    void TidyCommand()
    {
        if (board == null || router != null) return;
        if (view.TidyBoxMode) { view.SetTidyBox(false); SyncLeftBar(); return; }
        if (view.ManualMode) ToggleManual();
        if (view.MeasureMode) ToggleMeasure();
        if (!view.TidySelected()) view.SetTidyBox(true);
        SyncLeftBar();
    }

    /// <summary>Shift+F11: 보드 전체 다듬기</summary>
    void TidyAllCommand()
    {
        if (board == null || router != null) return;
        if (MessageBox.Show(this, "보드의 모든 배선을 다듬을까요?\n\n· 0/45/90° 가 아닌 선분, 계단·지그재그를 반듯하게\n· 90° 꺾임을 45° 로 깎기\n· 쓸모없는 비아, 허공에 끝난 짧은 꼬리, 겹친 트랙 지우기\n\n연결과 간격 규칙은 지금보다 나빠지지 않게 합니다. Ctrl+Z 로 되돌릴 수 있습니다.",
            "배선 다듬기 (보드 전체)", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
        Cursor = Cursors.WaitCursor;
        try { view.TidyAll(); } finally { Cursor = Cursors.Default; }
    }

    void OnTidied(string msg)
    {
        stInfo.Text = msg; Log(msg);
        if (board != null && board.Pours.Count > 0 && msg.Contains("→"))
        {
            // 배선 모양이 바뀌었으니 동박을 다시 채움 (옛 배선 자리에 맞춰 깎인 동박이 새 배선과 겹치지 않게)
            int before = undo.Count;
            RefillPour();
            if (undo.Count > before) undo.Pop();   // 다듬기와 한 번에 되돌리도록 스냅샷은 하나만
            Log("  동박을 다시 채움 (배선 모양이 바뀌어서)");
        }
        RefreshAll(); UpdateSidePanel();
    }

    void DoRedo()
    {
        if (redo.Count == 0 || router != null || board == null) return;
        undo.Push(board.Serialize());
        board = Board.Deserialize(redo.Pop());
        int? net = view.SelNet;
        view.Board = board; view.SwapFirst = null; view.ClearSelection(); view.SelNet = net;
        grid.SelectedObject = new BoardSettings(board);
        RefreshAll();
        stInfo.Text = "다시 실행 (Ctrl+Y)";
    }
}
