// yPCBArtwork - 슬롯홀: 메뉴·단축키(O)·숫자로 넣기
using YPcb.Core;

namespace YPcb.App;

public partial class MainForm
{
    void ToggleSlotTool()
    {
        if (board == null) { stInfo.Text = "먼저 보드를 여세요"; return; }
        if (view.ManualMode) ToggleManual();
        view.SetSlotTool(!view.SlotTool);
        UpdateSidePanel(); view.Focus();
    }

    void ClearSlots()
    {
        if (board == null || board.Slots.Count == 0) { stInfo.Text = "지울 슬롯홀이 없습니다"; return; }
        Snapshot();
        int n = board.Slots.Count;
        board.Slots.Clear(); view.SelSlot = null;
        stInfo.Text = $"슬롯홀 {n}개를 지웠습니다 (Ctrl+Z 로 되돌리기)";
        RefreshAll(); UpdateSidePanel(); view.Invalidate();
    }

    /// <summary>가운데·길이·폭·각도·도금을 적어 슬롯홀 넣기</summary>
    void AddSlotByNumbers()
    {
        if (board == null) { stInfo.Text = "먼저 보드를 여세요"; return; }
        using var f = new Form
        {
            Text = "슬롯홀 숫자로 넣기", Font = new Font("Malgun Gothic", 9), StartPosition = FormStartPosition.CenterParent,
            ShowInTaskbar = false, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, ClientSize = new Size(400, 230),
        };
        TextBox Box(string label, string val, int x, int y)
        {
            f.Controls.Add(new Label { Text = label, Left = x, Top = y + 3, AutoSize = true });
            var tb = new TextBox { Left = x + 80, Top = y, Width = 80, Text = val, ImeMode = ImeMode.Alpha };
            f.Controls.Add(tb); return tb;
        }
        var bx = Box("가운데 X", F(Math.Round(board.Width / 2, 2)), 14, 14); var by = Box("가운데 Y", F(Math.Round(board.Height / 2, 2)), 200, 14);
        var bw = Box("폭 (mm)", F(BoardView.SlotW), 14, 46); var bl = Box("길이 (mm)", F(Math.Max(BoardView.SlotW, 3)), 200, 46);
        var ba = Box("각도 (°)", "0", 14, 78);
        var plated = new CheckBox { Text = "도금 (PTH)", Left = 14, Top = 112, AutoSize = true, Checked = BoardView.SlotPlated };
        var br = Box("링 폭 (mm)", F(BoardView.SlotRing), 200, 110);
        f.Controls.Add(plated);
        f.Controls.Add(new Label { Text = "길이 = 끝에서 끝까지 (둥근 끝 포함). 길이 = 폭이면 둥근 구멍.\r\n각도 0 = 가로, 90 = 세로. 보드 원점은 왼쪽 위, Y 는 아래로.", Left = 14, Top = 144, Width = 380, Height = 36, ForeColor = Color.DimGray });
        var ok = new Button { Text = "넣기", Left = 210, Top = 190, Width = 90, DialogResult = DialogResult.OK };
        var cancel = new Button { Text = "취소", Left = 306, Top = 190, Width = 80, DialogResult = DialogResult.Cancel };
        f.Controls.AddRange(new Control[] { ok, cancel }); f.AcceptButton = ok; f.CancelButton = cancel;
        while (true)
        {
            if (f.ShowDialog(this) != DialogResult.OK) return;
            if (!TextNorm.TryNum(bx.Text, out var x) || !TextNorm.TryNum(by.Text, out var y) || !TextNorm.TryNum(bw.Text, out var w) || !TextNorm.TryNum(bl.Text, out var l)
                || !TextNorm.TryNum(ba.Text, out var a) || !TextNorm.TryNum(br.Text, out var ring) || w < 0.1 || l < w - 1e-9 || ring < 0)
            { MessageBox.Show(this, "숫자를 확인해 주세요 (폭 ≥ 0.1, 길이 ≥ 폭, 링 폭 ≥ 0).", f.Text); continue; }
            BoardView.SlotW = Math.Round(w, 3); BoardView.SlotPlated = plated.Checked; BoardView.SlotRing = Math.Round(ring, 3);
            var s = SlotHole.FromCenter(x, y, l, w, a, plated.Checked, ring);
            Snapshot();
            board.Slots.Add(s);
            view.SelectSlot(board.Slots.Count - 1);
            stInfo.Text = $"슬롯홀 {board.Slots.Count} 추가: {s}";
            RefreshAll(); view.Invalidate();
            return;
        }
    }
}
