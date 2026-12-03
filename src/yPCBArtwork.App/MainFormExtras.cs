// yPCBArtwork - v0.18.0 일반 PCB 기능: 티어드롭, 조립 파일(BOM·좌표), 동박 금지 영역, 찾기(Ctrl+F)
using YPcb.Core;

namespace YPcb.App;

public partial class MainForm
{
    // ---------- 티어드롭 ----------
    void AddTeardrops()
    {
        if (board == null || router != null) return;
        if (board.Tracks.Count(t => !t.Tear) == 0) { stInfo.Text = "티어드롭: 배선이 없습니다 (먼저 배선하세요)"; return; }
        Snapshot();
        Cursor = Cursors.WaitCursor;
        try
        {
            var r = Teardrops.Add(board);
            Log("── " + r.Summary() + " ──");
            stInfo.Text = r.Summary();
            if (board.Pours.Count > 0) { PourFiller.Fill(board, Log); Log("  동박을 다시 채움 (티어드롭 자리 반영)"); }
        }
        finally { Cursor = Cursors.Default; }
        RefreshAll(); view.Invalidate();
    }

    void RemoveTeardrops()
    {
        if (board == null || router != null) return;
        int n = Teardrops.Count(board);
        if (n == 0) { stInfo.Text = "티어드롭이 없습니다"; return; }
        Snapshot();
        Teardrops.Remove(board);
        if (board.Pours.Count > 0) PourFiller.Fill(board, Log);
        Log($"티어드롭 지움 (보조 트랙 {n}개)"); stInfo.Text = $"티어드롭 {n}개 지움";
        RefreshAll(); view.Invalidate();
    }

    // ---------- 조립 파일 ----------
    void ExportAssembly()
    {
        if (board == null) return;
        var parts = Assembly.Parts(board).ToList();
        if (parts.Count == 0) { stInfo.Text = "조립할 부품이 없습니다"; return; }
        using var d = new SaveFileDialog { Title = "조립 파일 (BOM · 부품 좌표) 저장", Filter = "CSV (*.csv)|*.csv", FileName = board.Name + "_BOM.csv" };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            var files = Assembly.Write(board, d.FileName);
            int lines = Assembly.BomRows(board).Count;
            Log($"조립 파일: {string.Join(", ", files)} (부품 {parts.Count}개, BOM {lines}줄" + (parts.Any(c => c.Bottom) ? ", BOTTOM 부품 있음" : "") + ")");
            stInfo.Text = $"BOM · 부품 좌표 저장 완료 (부품 {parts.Count}개)";
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "조립 파일 저장 실패", MessageBoxButtons.OK, MessageBoxIcon.Error); }
    }

    // ---------- 동박 금지 영역 ----------
    void StartKeepout(CutTool t)
    {
        BoardView.NewKeepout = true;
        StartCutout(t);
    }
    void StartHoleCutout(CutTool t)
    {
        BoardView.NewKeepout = false;
        StartCutout(t);
    }
    void ClearKeepouts()
    {
        if (board == null) return;
        int n = board.Cutouts.Count(k => k.Keepout);
        if (n == 0) { stInfo.Text = "금지 영역이 없습니다"; return; }
        Snapshot();
        board.Cutouts.RemoveAll(k => k.Keepout);
        view.SelCutout = null;
        stInfo.Text = $"금지 영역 {n}개 지움"; RefreshAll(); view.Invalidate();
    }

    // ---------- 찾기 (Ctrl+F) ----------
    void FindDialog()
    {
        if (board == null) { stInfo.Text = "먼저 보드를 여세요"; return; }
        using var f = new Form
        {
            Text = "찾기 — 부품 번호 · 값 · 넷 이름", StartPosition = FormStartPosition.CenterParent, ClientSize = new Size(420, 360),
            FormBorderStyle = FormBorderStyle.SizableToolWindow, KeyPreview = true, ShowInTaskbar = false, Font = Font
        };
        var tb = new TextBox { Dock = DockStyle.Top, ImeMode = ImeMode.Alpha, PlaceholderText = "예: U5, 10K, GND (앞부분만 적어도 됨)" };
        var lb = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false };
        var tip = new Label { Dock = DockStyle.Bottom, Height = 34, ForeColor = Color.Gray, Text = "Enter / 더블클릭 = 그 자리로 이동하고 고르기, Esc = 닫기. 넷은 그 넷만 밝게 보여 줍니다" };
        f.Controls.Add(lb); f.Controls.Add(tb); f.Controls.Add(tip);
        var items = new List<(string text, int comp, int net)>();
        void Fill()
        {
            var q = TextNorm.Ascii(tb.Text).Trim();
            items.Clear(); lb.BeginUpdate(); lb.Items.Clear();
            bool Hit(string s) => q.Length == 0 || s.Contains(q, StringComparison.OrdinalIgnoreCase);
            int Rank(string s) => s.Equals(q, StringComparison.OrdinalIgnoreCase) ? 0 : s.StartsWith(q, StringComparison.OrdinalIgnoreCase) ? 1 : 2;
            var cs = Enumerable.Range(0, board.Components.Count).Where(i => Hit(board.Components[i].Ref) || Hit(board.Components[i].Value))
                .OrderBy(i => Rank(board.Components[i].Ref)).ThenBy(i => Assembly.NaturalKey(board.Components[i].Ref), StringComparer.Ordinal).Take(300);
            foreach (int i in cs) { var c = board.Components[i]; items.Add(($"부품  {c.Ref}   {c.Value}   [{c.FpName}]{(c.Bottom ? "  BOTTOM" : "")}", i, 0)); }
            foreach (var n in board.Nets.Where(n => Hit(n.Name)).OrderBy(n => Rank(n.Name)).ThenBy(n => Assembly.NaturalKey(n.Name), StringComparer.Ordinal).Take(300))
                items.Add(($"넷    {n.Name}   (핀 {n.Pads.Count})", -1, n.Id));
            foreach (var it in items) lb.Items.Add(it.text);
            if (lb.Items.Count > 0) lb.SelectedIndex = 0;
            lb.EndUpdate();
        }
        void Go()
        {
            int k = lb.SelectedIndex; if (k < 0 || k >= items.Count) return;
            var (_, ci, net) = items[k];
            if (ci >= 0)
            {
                view.ClearSelection(); view.SelectOne(ci); view.GoToSelected();
                stInfo.Text = $"찾음: {board.Components[ci].Ref} ({board.Components[ci].Value})";
            }
            else
            {
                view.ClearSelection(); view.SelNet = net;
                var pads = board.AllPads().Where(p => p.Net == net).ToList();
                if (pads.Count > 0) view.CenterOn((pads.Min(p => p.X) + pads.Max(p => p.X)) / 2, (pads.Min(p => p.Y) + pads.Max(p => p.Y)) / 2);
                stInfo.Text = $"넷 {board.NetName(net)} 강조 (빈 곳 클릭 또는 Esc 로 풀기)";
            }
            UpdateSidePanel(); view.Invalidate(); f.Close();
        }
        tb.TextChanged += (_, _) => Fill();
        lb.DoubleClick += (_, _) => Go();
        f.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Escape) { f.Close(); e.Handled = true; }
            else if (e.KeyCode == Keys.Enter) { Go(); e.Handled = true; e.SuppressKeyPress = true; }
            else if (e.KeyCode is Keys.Down or Keys.Up && tb.Focused && lb.Items.Count > 0)
            {
                lb.SelectedIndex = Math.Clamp(lb.SelectedIndex + (e.KeyCode == Keys.Down ? 1 : -1), 0, lb.Items.Count - 1);
                e.Handled = true;
            }
        };
        Fill();
        f.Shown += (_, _) => tb.Focus();
        f.ShowDialog(this);
    }
}
