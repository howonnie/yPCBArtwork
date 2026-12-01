// yPCBArtwork - 전원별 묶어 배치 설정 창: 묶을 전원과 우선순위, 미리보기
using YPcb.Core;

namespace YPcb.App;

public class PowerGroupForm : Form
{
    readonly Board board;
    readonly CheckedListBox list = new() { CheckOnClick = true, IntegralHeight = false };
    readonly ListBox preview = new() { IntegralHeight = false };
    readonly List<Net> items = new();
    public List<int> Order => list.CheckedIndices.Cast<int>().OrderBy(i => i).Select(i => items[i].Id).ToList();
    public bool AutoSize2 => autoSize.Checked;
    public bool? Vertical => dirBox.SelectedIndex switch { 1 => true, 2 => false, _ => null };
    public bool ShowRegions => showRegions.Checked;
    readonly CheckBox autoSize, showRegions;
    readonly ComboBox dirBox;

    public PowerGroupForm(Board b, bool autoSizeDefault)
    {
        board = b;
        Text = "전원별 묶어 배치"; Font = new Font("Malgun Gothic", 9); StartPosition = FormStartPosition.CenterParent; ShowInTaskbar = false;
        FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false; ClientSize = new Size(600, 440);
        Controls.Add(new Label
        {
            Text = "위에서부터 차례로, 그 전원에 연결된 부품을 한 묶음으로 모읍니다. 앞 묶음에 들어간 부품은 뒤 묶음에서 빠집니다.\r\n" +
                   "어느 전원에도 안 붙은 부품은 '나머지'. 묶음마다 보드의 한 영역에 모아 배치합니다 (고정 부품은 그대로).",
            Location = new Point(12, 10), Size = new Size(576, 40)
        });
        Controls.Add(new Label { Text = "전원 (체크 = 묶음, 순서 = 우선순위)", Location = new Point(12, 56), AutoSize = true, Font = new Font(Font, FontStyle.Bold) });
        list.Location = new Point(12, 78); list.Size = new Size(230, 250);
        Controls.Add(list);
        var up = new Button { Text = "▲ 위로", Location = new Point(250, 78), Width = 70 };
        var down = new Button { Text = "▼ 아래로", Location = new Point(250, 110), Width = 70 };
        Controls.AddRange(new Control[] { up, down });
        Controls.Add(new Label { Text = "묶음 미리보기", Location = new Point(330, 56), AutoSize = true, Font = new Font(Font, FontStyle.Bold) });
        preview.Location = new Point(330, 78); preview.Size = new Size(258, 250);
        Controls.Add(preview);

        // 저장된 순서가 있으면 그 순서·체크, 없으면 전압 낮은 순 모두 체크
        var cand = PowerGroups.Candidates(b);
        var saved = PowerGroups.OrderFromRules(b);
        bool hasSaved = b.Rules.PowerGroupOrder.Trim().Length > 0;
        foreach (var id in saved) { var n = cand.FirstOrDefault(c => c.Id == id) ?? b.NetById(id); if (n != null && !items.Contains(n)) items.Add(n); }
        foreach (var n in cand) if (!items.Contains(n)) items.Add(n);
        for (int i = 0; i < items.Count; i++) list.Items.Add($"{items[i].Name}  (핀 {items[i].Pads.Count})", !hasSaved || saved.Contains(items[i].Id));

        void Move(int d)
        {
            int i = list.SelectedIndex, j = i + d;
            if (i < 0 || j < 0 || j >= items.Count) return;
            bool ci = list.GetItemChecked(i), cj = list.GetItemChecked(j);
            (items[i], items[j]) = (items[j], items[i]);
            var ti = list.Items[i]; list.Items[i] = list.Items[j]; list.Items[j] = ti;
            list.SetItemChecked(i, cj); list.SetItemChecked(j, ci);
            list.SelectedIndex = j; UpdatePreview();
        }
        up.Click += (_, _) => Move(-1); down.Click += (_, _) => Move(1);
        list.ItemCheck += (_, _) => BeginInvoke(UpdatePreview);

        int y = 340;
        Controls.Add(new Label { Text = "영역 나누기", Location = new Point(12, y + 3), AutoSize = true });
        dirBox = new ComboBox { Location = new Point(90, y), Width = 200, DropDownStyle = ComboBoxStyle.DropDownList };
        dirBox.Items.AddRange(new object[] { "자동 (정사각형에 가깝게)", "왼쪽 → 오른쪽 먼저", "위 → 아래 먼저" });
        dirBox.SelectedIndex = 0; Controls.Add(dirBox);
        autoSize = new CheckBox { Text = "보드크기 자동", Location = new Point(310, y + 2), AutoSize = true, Checked = autoSizeDefault }; Controls.Add(autoSize);
        showRegions = new CheckBox { Text = "배치 뒤 묶음 영역 표시", Location = new Point(420, y + 2), AutoSize = true, Checked = true }; Controls.Add(showRegions);
        Controls.Add(new Label { Text = "기존 배선은 지워집니다 (잠근 배선은 남음). Ctrl+Z 로 되돌립니다.", Location = new Point(12, y + 32), AutoSize = true, ForeColor = Color.DimGray });
        var ok = new Button { Text = "배치", Location = new Point(410, 400), Width = 85, DialogResult = DialogResult.OK, Font = new Font(Font, FontStyle.Bold) };
        var cancel = new Button { Text = "취소", Location = new Point(503, 400), Width = 85, DialogResult = DialogResult.Cancel };
        Controls.AddRange(new Control[] { ok, cancel }); AcceptButton = ok; CancelButton = cancel;
        FormClosing += (_, e) =>
        {
            if (DialogResult == DialogResult.OK && Order.Count == 0) { MessageBox.Show(this, "전원을 하나 이상 체크하세요.", Text); e.Cancel = true; return; }
            if (DialogResult == DialogResult.OK) board.Rules.PowerGroupOrder = string.Join(",", Order.Select(id => board.NetName(id)));
        };
        UpdatePreview();
    }

    void UpdatePreview()
    {
        var gs = PowerGroups.Classify(board, Order);
        preview.BeginUpdate(); preview.Items.Clear();
        int k = 1;
        foreach (var g in gs)
            preview.Items.Add($"{k++}. {g.Name}: 부품 {g.Comps.Count}개  " + string.Join(" ", g.Comps.Take(6).Select(i => board.Components[i].Ref)) + (g.Comps.Count > 6 ? " …" : ""));
        int fixedN = board.Components.Count(c => c.Locked || c.BoardOnly);
        if (fixedN > 0) preview.Items.Add($"(고정 부품 {fixedN}개는 그대로)");
        preview.EndUpdate();
    }
}
