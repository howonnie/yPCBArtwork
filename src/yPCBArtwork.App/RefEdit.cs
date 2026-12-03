// yPCBArtwork - 레퍼런스(부품 번호) 글자 자동 정리
using YPcb.Core;

namespace YPcb.App;

public partial class MainForm
{
    static double refH = RefText.DefaultH, refMinH = 0.7;
    static bool refVert = true, refInside = true;

    /// <summary>설정 창 → 전체 또는 선택한 부품의 레퍼런스 자동 위치</summary>
    void AutoRefs()
    {
        if (board == null) return;
        var sel = view.SelectedComps();
        using var f = new Form
        {
            Text = "레퍼런스 자동 정리", Font = new Font("Malgun Gothic", 9), StartPosition = FormStartPosition.CenterParent, ShowInTaskbar = false,
            FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, ClientSize = new Size(420, 268),
        };
        int y = 14;
        Label L(string t, int x, int yy, int w = 390) { var l = new Label { Text = t, Left = x, Top = yy, Width = w, AutoSize = false, Height = 20 }; f.Controls.Add(l); return l; }
        var lb = L("부품 번호 글자를 다른 부품·패드·비아·다른 글자에 가리지 않는 자리로 옮깁니다.\n배선 위는 되도록 피하고, 부품 바깥 가까운 곳(위 → 오른쪽 → 아래 → 왼쪽)을 먼저 찾습니다.", 14, y); lb.Height = 38; y += 46;
        var rAll = new RadioButton { Text = $"전체 부품 ({board.Components.Count}개)", Left = 14, Top = y, AutoSize = true, Checked = sel.Count < 2 };
        var rSel = new RadioButton { Text = $"선택한 부품만 ({sel.Count}개)", Left = 200, Top = y, AutoSize = true, Enabled = sel.Count > 0, Checked = sel.Count >= 2 };
        f.Controls.AddRange(new Control[] { rAll, rSel }); y += 32;
        L("글자 높이 (mm)", 14, y + 3, 110);
        var tH = new TextBox { Left = 126, Top = y, Width = 50, Text = $"{refH:0.##}", ImeMode = ImeMode.Alpha };
        L("자리 없으면 최소", 196, y + 3, 110);
        var tMin = new TextBox { Left = 310, Top = y, Width = 50, Text = $"{refMinH:0.##}", ImeMode = ImeMode.Alpha };
        f.Controls.AddRange(new Control[] { tH, tMin }); y += 32;
        var cV = new CheckBox { Text = "세로 글자 허용 (좁은 곳)", Left = 14, Top = y, AutoSize = true, Checked = refVert };
        var cI = new CheckBox { Text = "바깥에 자리가 없으면 부품 위 (패드는 피함)", Left = 14, Top = y + 26, AutoSize = true, Checked = refInside };
        f.Controls.AddRange(new Control[] { cV, cI }); y += 64;
        var ok = new Button { Text = "정리", Left = 230, Top = y, Width = 84, DialogResult = DialogResult.OK };
        var cancel = new Button { Text = "취소", Left = 322, Top = y, Width = 84, DialogResult = DialogResult.Cancel };
        f.Controls.AddRange(new Control[] { ok, cancel }); f.AcceptButton = ok; f.CancelButton = cancel;
        if (f.ShowDialog(this) != DialogResult.OK) return;
        if (!TextNorm.TryNum(tH.Text, out var h) || !TextNorm.TryNum(tMin.Text, out var mh) || h < 0.3 || h > 5 || mh < 0.3 || mh > h)
        { MessageBox.Show(this, "글자 높이는 0.3 ~ 5 mm, 최소 높이는 0.3 mm 이상이고 글자 높이 이하로 적어 주세요.", "레퍼런스 자동 정리"); return; }
        refH = h; refMinH = mh; refVert = cV.Checked; refInside = cI.Checked;
        RunAutoRefs(rSel.Checked ? sel : null);
    }

    static bool autoRefsAfterRoute = true;
    void SetAutoRefsAfterRoute(bool on, bool save = true)
    {
        autoRefsAfterRoute = on; menuAutoRefsRoute.Checked = on;
        if (save) { try { var s = LibSettings.Load(); s.AutoRefsAfterRoute = on; s.Save(); } catch { } stInfo.Text = on ? "자동배선이 끝나면 번호 글자를 자동 정리합니다" : "자동배선 뒤 번호 글자 자동 정리 끔"; }
    }

    /// <summary>
    /// 아트웍 마무리 글자 정리. all = 전체 다시 놓기 (자동배선 끝), false = 문제 있는 글자만 (검사·Gerber 출력 전).
    /// 보드 밖 글자는 안으로, 부품 몸체 밖에 가로 우선, 서로·패드·비아와 안 겹치게. 자리가 없으면 세로·작게
    /// </summary>
    void FinishRefs(bool all, string why)
    {
        if (board == null || board.Components.Count == 0) return;
        if (!all && RefText.Check(board).Count == 0) { if (why == "검사") stInfo.Text = "부품 번호 글자 검사: 문제 없음"; return; }
        Snapshot();
        var (r, left) = RefText.Finish(board, all, new RefText.Options { H = refH, MinH = Math.Min(refMinH, refH), AllowVertical = refVert, AllowInside = refInside });
        string msg = $"부품 번호 글자 정리 ({why}" + (all ? ", 전체" : r != null ? $", 문제 글자 {r.Outside + r.Inside + r.Failed.Count}개" : "") + "): "
            + (r != null ? r + " · " : "") + "남은 문제: " + RefText.Describe(board, left);
        Log(msg);
        stInfo.Text = msg + "  Ctrl+Z 되돌리기";
        RefreshAll(); view.Invalidate();
    }

    void AutoRefsFor(List<int> comps) { if (board != null && comps.Count > 0) RunAutoRefs(comps); }

    void RunAutoRefs(List<int>? comps)
    {
        if (board == null) return;
        Snapshot();
        var r = RefText.AutoPlace(board, comps, new RefText.Options { H = refH, MinH = Math.Min(refMinH, refH), AllowVertical = refVert, AllowInside = refInside });
        string who = comps == null ? "전체" : comps.Count == 1 ? board.Components[comps[0]].Ref : $"선택 {comps.Count}개";
        Log($"레퍼런스 자동 정리 ({who}): " + r);
        stInfo.Text = $"레퍼런스 자동 정리 ({who}): {r}" + (r.Failed.Count > 0 ? " — 자리 없는 글자는 그대로 둠 (부품을 고르고 글자를 끌어 옮기기)" : "") + "  Ctrl+Z 되돌리기";
        RefreshAll(); view.Invalidate();
    }

    void SetRefHeight(string text)
    {
        if (board == null) return;
        if (!TextNorm.TryNum(text, out var h) || h < 0.3 || h > 5) { stInfo.Text = "글자 높이는 0.3 ~ 5 mm"; return; }
        Snapshot();
        foreach (int i in view.SelectedComps())
        {
            var c = board.Components[i]; var (x, y, _, _, r) = RefText.Box(c);
            RefText.SetWorld(c, x, y, r, h);
        }
        RefreshAll(); view.Invalidate();
    }
}
