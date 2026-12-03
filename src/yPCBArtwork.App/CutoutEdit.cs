// yPCBArtwork - 보드 안쪽 컷아웃: 메뉴·단축키(U)·숫자로 넣기
using YPcb.Core;

namespace YPcb.App;

public partial class MainForm
{
    void StartCutout(CutTool t)
    {
        if (board == null) { stInfo.Text = "먼저 보드를 여세요"; return; }
        if (view.ManualMode) ToggleManual();
        view.SetCutoutTool(view.CutoutTool == t ? CutTool.None : t);
        UpdateSidePanel(); view.Focus();
    }

    /// <summary>U: 사각형 → 원 → 다각형 → 끝</summary>
    void CycleCutoutTool()
    {
        if (view.CutoutTool == CutTool.None) BoardView.NewKeepout = false;   // U 로 새로 시작하면 구멍(컷아웃)
        var next = view.CutoutTool switch { CutTool.None => CutTool.Rect, CutTool.Rect => CutTool.Circle, CutTool.Circle => CutTool.Polygon, _ => CutTool.None };
        if (view.ManualMode && next != CutTool.None) ToggleManual();
        view.SetCutoutTool(next);
        UpdateSidePanel();
    }

    void ClearCutouts()
    {
        if (board == null || !board.Cutouts.Any(k => !k.Keepout)) { stInfo.Text = "지울 컷아웃이 없습니다"; return; }
        Snapshot();
        int n = board.Cutouts.RemoveAll(k => !k.Keepout);   // 금지 영역은 남김
        view.SelCutout = null;
        stInfo.Text = $"컷아웃 {n}개를 지웠습니다 (Ctrl+Z 로 되돌리기)";
        RefreshAll(); UpdateSidePanel(); view.Invalidate();
    }

    static int lastCutShape;

    /// <summary>모양·치수를 적어 컷아웃 넣기</summary>
    void AddCutoutByNumbers()
    {
        if (board == null) { stInfo.Text = "먼저 보드를 여세요"; return; }
        using var f = new Form
        {
            Text = "컷아웃 숫자로 넣기", Font = new Font("Malgun Gothic", 9), StartPosition = FormStartPosition.CenterParent,
            ShowInTaskbar = false, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, ClientSize = new Size(440, 300),
        };
        int y = 14;
        f.Controls.Add(new Label { Text = "모양", Left = 14, Top = y + 3, AutoSize = true });
        var shape = new ComboBox { Left = 100, Top = y, Width = 120, DropDownStyle = ComboBoxStyle.DropDownList };
        shape.Items.AddRange(new object[] { "사각형", "원", "다각형" }); shape.SelectedIndex = lastCutShape;
        f.Controls.Add(shape); y += 34;
        double cx = Math.Round(board.Width / 2, 2), cy = Math.Round(board.Height / 2, 2);
        TextBox Box(string label, string val, int x, int yy, int w = 70)
        {
            f.Controls.Add(new Label { Text = label, Left = x, Top = yy + 3, AutoSize = true });
            var tb = new TextBox { Left = x + 70, Top = yy, Width = w, Text = val, ImeMode = ImeMode.Alpha };
            f.Controls.Add(tb); return tb;
        }
        var bx = Box("X (mm)", F(cx - 2.5), 14, y); var by = Box("Y (mm)", F(cy - 1.5), 220, y); int yRow2 = y + 30;
        var bw = Box("가로", "5", 14, yRow2); var bh = Box("세로", "3", 220, yRow2);
        var bd = Box("지름", "3", 14, yRow2);
        var pts = new TextBox { Left = 14, Top = y + 20, Width = 410, Height = 120, Multiline = true, ScrollBars = ScrollBars.Vertical, ImeMode = ImeMode.Alpha,
            Text = $"{F(cx - 3)},{F(cy + 2)}\r\n{F(cx + 3)},{F(cy + 2)}\r\n{F(cx)},{F(cy - 3)}" };
        var ptsLabel = new Label { Text = "꼭짓점: 한 줄에 x,y 하나씩 (mm, 3개 이상)", Left = 14, Top = y, AutoSize = true };
        f.Controls.AddRange(new Control[] { pts, ptsLabel });
        var note = new Label { Left = 14, Top = 210, Width = 410, Height = 40, ForeColor = Color.DimGray };
        f.Controls.Add(note);
        void Sync()
        {
            int s = shape.SelectedIndex;
            foreach (var c in new Control[] { bw, bh }) c.Visible = s == 0;
            bd.Visible = s == 1;
            foreach (Control c in f.Controls)
                if (c is Label l && (l.Text == "가로" || l.Text == "세로")) l.Visible = s == 0;
                else if (c is Label l2 && l2.Text == "지름") l2.Visible = s == 1;
                else if (c is Label l3 && (l3.Text == "X (mm)" || l3.Text == "Y (mm)")) l3.Visible = s != 2;
            bx.Visible = by.Visible = s != 2;
            pts.Visible = ptsLabel.Visible = s == 2;
            note.Text = s == 0 ? "X, Y = 왼쪽 위 모서리. 보드 원점은 왼쪽 위, Y 는 아래로." : s == 1 ? "X, Y = 원의 중심. 보드 원점은 왼쪽 위, Y 는 아래로." : "보드 원점은 왼쪽 위, Y 는 아래로. 마지막 점은 첫 점과 이어집니다.";
            note.Top = s == 2 ? 196 : 120;
        }
        shape.SelectedIndexChanged += (_, _) => Sync();
        var ok = new Button { Text = "넣기", Left = 248, Top = 258, Width = 90, DialogResult = DialogResult.OK };
        var cancel = new Button { Text = "취소", Left = 344, Top = 258, Width = 80, DialogResult = DialogResult.Cancel };
        f.Controls.AddRange(new Control[] { ok, cancel }); f.AcceptButton = null; f.CancelButton = cancel;
        Sync();
        while (true)
        {
            if (f.ShowDialog(this) != DialogResult.OK) return;
            Cutout? k = null;
            int s = shape.SelectedIndex;
            if (s == 0 && TextNorm.TryNum(bx.Text, out var x) && TextNorm.TryNum(by.Text, out var yy) && TextNorm.TryNum(bw.Text, out var w) && TextNorm.TryNum(bh.Text, out var h) && w > 0 && h > 0)
                k = Cutout.Rect(x, yy, x + w, yy + h);
            else if (s == 1 && TextNorm.TryNum(bx.Text, out var x2) && TextNorm.TryNum(by.Text, out var y2) && TextNorm.TryNum(bd.Text, out var d) && d > 0)
                k = Cutout.Circle(x2, y2, d / 2);
            else if (s == 2 && Cutout.ParsePoints(pts.Text) is List<double[]> pl)
                k = new Cutout { Shape = CutoutShape.Polygon, Pts = pl };
            if (k == null || !k.Valid) { MessageBox.Show(this, "숫자와 크기를 확인해 주세요 (크기 > 0, 다각형은 꼭짓점 3개 이상).", f.Text); continue; }
            var bb = k.Bounds();
            if ((bb.X1 < 0 || bb.Y1 < 0 || bb.X2 > board.Width || bb.Y2 > board.Height) &&
                MessageBox.Show(this, "컷아웃이 보드 밖으로 나갑니다. 그래도 넣을까요?", f.Text, MessageBoxButtons.YesNo) != DialogResult.Yes) continue;
            lastCutShape = s;
            k.RoundAll();
            Snapshot();
            k.Keepout = BoardView.NewKeepout;
            board.Cutouts.Add(k);
            view.SelectCutout(board.Cutouts.Count - 1);
            stInfo.Text = $"컷아웃 {board.Cutouts.Count} 추가: {k}";
            RefreshAll(); view.Invalidate();
            return;
        }
    }
}
