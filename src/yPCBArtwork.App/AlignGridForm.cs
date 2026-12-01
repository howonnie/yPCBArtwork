// yPCBArtwork - 이미 놓인 부품을 격자에 맞추기 창
using YPcb.Core;

namespace YPcb.App;

public class AlignGridForm : Form
{
    public double Step => BoardView.Steps[Math.Max(0, Array.FindIndex(rs, r => r.Checked))];
    public bool Pin1 => pin1.Checked;
    public bool OnlySelected => rSel.Checked;
    public bool IncludeLocked => locked.Checked;
    readonly RadioButton[] rs;
    readonly RadioButton rSel;
    readonly CheckBox pin1, locked;

    public AlignGridForm(int selCount, bool pin1Default, double step)
    {
        Text = "격자에 맞추기"; Font = new Font("Malgun Gothic", 9); StartPosition = FormStartPosition.CenterParent; ShowInTaskbar = false;
        FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false; ClientSize = new Size(430, 324);
        int y = 12;
        Label L(string t, bool bold = false) { var l = new Label { Text = t, Location = new Point(12, y), AutoSize = true }; if (bold) l.Font = new Font(Font, FontStyle.Bold); Controls.Add(l); return l; }
        L("격자", true); y += 22;
        var g1 = new Panel { Location = new Point(20, y), Size = new Size(400, 48) };
        rs = BoardView.Steps.Select((st, i) => new RadioButton { Text = BoardView.StepText(st), Location = new Point(i % 2 * 180, i / 2 * 24), AutoSize = true, Checked = st == step }).ToArray();
        if (!rs.Any(r => r.Checked)) rs[0].Checked = true;
        g1.Controls.AddRange(rs); Controls.Add(g1); y += 56;
        L("기준점", true); y += 22;
        pin1 = new CheckBox { Text = "1번 핀을 격자 위에 (끄면 부품 중심)", Location = new Point(20, y), AutoSize = true, Checked = pin1Default }; Controls.Add(pin1); y += 32;
        L("대상", true); y += 22;
        var g2 = new Panel { Location = new Point(20, y), Size = new Size(400, 24) };
        rSel = new RadioButton { Text = $"선택한 부품 ({selCount}개)", Location = new Point(0, 0), AutoSize = true, Checked = selCount > 0, Enabled = selCount > 0 };
        var rAll = new RadioButton { Text = "모든 부품", Location = new Point(160, 0), AutoSize = true, Checked = selCount == 0 };
        g2.Controls.AddRange(new Control[] { rSel, rAll }); Controls.Add(g2); y += 28;
        locked = new CheckBox { Text = "고정(잠긴) 부품도 맞춤 (고정홀은 빼고)", Location = new Point(20, y), AutoSize = true, Checked = true }; Controls.Add(locked); y += 32;
        L("부품만 움직이고 배선은 그대로라, 이미 배선한 보드는 패드와 트랙이 어긋날 수 있습니다.\r\n맞춘 뒤 DRC 로 확인하거나 다시 배선하세요. Ctrl+Z 로 되돌립니다.").ForeColor = Color.DimGray; y += 44;
        var ok = new Button { Text = "맞추기", Location = new Point(240, y), Width = 85, DialogResult = DialogResult.OK };
        var cancel = new Button { Text = "취소", Location = new Point(332, y), Width = 85, DialogResult = DialogResult.Cancel };
        Controls.AddRange(new Control[] { ok, cancel }); AcceptButton = ok; CancelButton = cancel;
    }
}
