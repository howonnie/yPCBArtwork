// yPCBArtwork - 채널 바꾸기(핀 스왑) 추천 창
//  245/573/TLP291-4 처럼 안쪽 채널이 같은 부품에서 꼬인 연결을 풀 채널 짝을 보여 주고,
//  회로도 변경 목록(CSV)을 저장하거나 보드에 바로 적용한다.
using YPcb.Core;

namespace YPcb.App;

public class PinSwapDialog : Form
{
    readonly Board board;
    readonly List<PinSwap.Suggestion> list;
    readonly ListView lv = new() { View = View.Details, FullRowSelect = true, CheckBoxes = true, HideSelection = false, Dock = DockStyle.Fill };
    readonly TextBox detail = new() { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false, Dock = DockStyle.Fill, Font = new Font("Consolas", 9) };
    /// <summary>적용하기로 고른 추천 (확인으로 닫았을 때)</summary>
    public List<PinSwap.Suggestion> Chosen = new();

    public PinSwapDialog(Board board)
    {
        this.board = board;
        list = PinSwap.Analyze(board);
        Text = "채널 바꾸기 추천 (꼬인 연결 풀기)";
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(900, 600);
        Font = new Font("Malgun Gothic", 9);

        var head = new Label
        {
            Dock = DockStyle.Top, Height = 54, Padding = new Padding(6),
            Text = "245 · 541 · 573 · 574 · 373 · 244 · 04/14 · 00/08/32/86 · TLP291-4/PC847 같은 부품은 안쪽 채널이 서로 같아서, 채널끼리 (입력과 출력을 함께) 바꿔도 동작이 같습니다.\n" +
                   "지금 배치에서 연결 길이가 가장 짧아지는 채널 짝입니다. 회로도를 이대로 고치면 꼬임이 풀립니다. 적용하면 바뀐 넷의 배선은 지워지므로 다시 배선하세요."
        };
        lv.Columns.Add("부품", 70); lv.Columns.Add("값", 160); lv.Columns.Add("종류", 230); lv.Columns.Add("지금 길이", 90, HorizontalAlignment.Right);
        lv.Columns.Add("바꾸면", 90, HorizontalAlignment.Right); lv.Columns.Add("줄어듦", 80, HorizontalAlignment.Right); lv.Columns.Add("바뀌는 핀", 70, HorizontalAlignment.Right); lv.Columns.Add("선 교차", 80, HorizontalAlignment.Right);
        foreach (var s in list)
            lv.Items.Add(new ListViewItem(new[] { s.Ref, s.Value, s.Kind, $"{s.Before:0.0} mm", $"{s.After:0.0} mm", $"{s.Gain:0.0} mm", s.Changes.Count.ToString(), $"{s.CrossBefore} → {s.CrossAfter}" }) { Tag = s, Checked = true });
        lv.SelectedIndexChanged += (_, _) => ShowDetail();

        var split = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, SplitterDistance = 240 };
        split.Panel1.Controls.Add(lv); split.Panel2.Controls.Add(detail);

        var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 44, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(4) };
        var close = new Button { Text = "닫기", Width = 90, Height = 30, DialogResult = DialogResult.Cancel };
        var apply = new Button { Text = "체크한 것 보드에 적용", AutoSize = true, Height = 30, Font = new Font(Font, FontStyle.Bold) };
        var csv = new Button { Text = "회로도 변경 목록 저장 (CSV)…", AutoSize = true, Height = 30 };
        apply.Click += (_, _) =>
        {
            Chosen = lv.CheckedItems.Cast<ListViewItem>().Select(i => (PinSwap.Suggestion)i.Tag!).ToList();
            if (Chosen.Count == 0) return;
            DialogResult = DialogResult.OK; Close();
        };
        csv.Click += (_, _) => SaveCsv();
        bottom.Controls.Add(close); bottom.Controls.Add(apply); bottom.Controls.Add(csv);
        apply.Enabled = csv.Enabled = list.Count > 0;
        CancelButton = close;

        Controls.Add(split); Controls.Add(head); Controls.Add(bottom);
        if (list.Count > 0) lv.Items[0].Selected = true;
        else detail.Text = "바꿀 것이 없습니다. 해당 부품이 없거나, 지금 연결이 이미 가장 짧습니다.\r\n\r\n" +
                           "찾는 부품: " + string.Join(", ", PinSwap.Kinds.Select(k => k.Name));
    }

    void ShowDetail()
    {
        if (lv.SelectedItems.Count == 0 || lv.SelectedItems[0].Tag is not PinSwap.Suggestion s) return;
        var lines = new List<string>
        {
            $"{s.Ref} ({s.Value}) — {s.Kind}",
            $"연결 길이 {s.Before:0.0} mm → {s.After:0.0} mm  ({s.Gain:0.0} mm 줄어듦),  연결선 교차 {s.CrossBefore} → {s.CrossAfter}",
            "",
            "회로도에서 이렇게 고치세요 (핀 번호: 지금 넷 → 바꿀 넷):",
        };
        lines.AddRange(s.Lines);
        lines.Add("");
        lines.Add("핀별:");
        lines.AddRange(s.Changes.Select(c => $"  {s.Ref}.{c.Pin,-3} {board.NetName(c.OldNet),-20} → {board.NetName(c.NewNet)}"));
        detail.Text = string.Join("\r\n", lines);
    }

    void SaveCsv()
    {
        var chosen = lv.CheckedItems.Cast<ListViewItem>().Select(i => (PinSwap.Suggestion)i.Tag!).ToList();
        if (chosen.Count == 0) chosen = list;
        using var d = new SaveFileDialog { Title = "회로도 변경 목록", Filter = "CSV (*.csv)|*.csv", FileName = "pinswap.csv" };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            // 엑셀에서 한글이 깨지지 않게 BOM 포함
            File.WriteAllText(d.FileName, PinSwap.ToCsv(board, chosen), new System.Text.UTF8Encoding(true));
            MessageBox.Show(this, $"{chosen.Count}개 부품, {chosen.Sum(s => s.Changes.Count)}개 핀을 저장했습니다.", "회로도 변경 목록");
        }
        catch (Exception ex) { MessageBox.Show(this, "저장 실패: " + ex.Message); }
    }
}
