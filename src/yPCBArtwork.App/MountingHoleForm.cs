// yPCBArtwork - 모서리 고정홀 넣기 창
using YPcb.Core;

namespace YPcb.App;

public class MountingHoleForm : Form
{
    public MountingHoles.Options Options { get; } = new();
    public bool RemoveOnly { get; private set; }

    public MountingHoleForm(Board b)
    {
        Text = "모서리 고정홀"; Font = new Font("Malgun Gothic", 9); StartPosition = FormStartPosition.CenterParent; ShowInTaskbar = false;
        FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false; ClientSize = new Size(470, 360);
        var o = Options;
        int y = 12;
        Label L(string t, int x, int yy, bool bold = false) { var l = new Label { Text = t, Location = new Point(x, yy + 3), AutoSize = true }; if (bold) l.Font = new Font(Font, FontStyle.Bold); Controls.Add(l); return l; }
        TextBox T(string v, int x, int yy, int w = 70) { var t = new TextBox { Text = v, Location = new Point(x, yy), Width = w, ImeMode = ImeMode.Alpha }; Controls.Add(t); return t; }

        L("구멍 지름 (mm)", 12, y);
        var drill = new ComboBox { Location = new Point(150, y), Width = 90, DropDownStyle = ComboBoxStyle.DropDown, ImeMode = ImeMode.Alpha, Text = "3.2" };
        drill.Items.AddRange(new object[] { "2.2", "2.7", "3.2", "3.5", "4.3" });
        Controls.Add(drill);
        L("M2=2.2  M2.5=2.7  M3=3.2  M4=4.3", 250, y).ForeColor = Color.DimGray; y += 32;
        L("모서리에서 구멍 중심까지 (mm)", 12, y); var margin = T("4", 220, y); y += 32;
        L("부품 금지 지름 (mm)", 12, y); var keep = T("6.5", 220, y); L("나사 머리·와셔 자리, 실크 원", 300, y).ForeColor = Color.DimGray; y += 34;

        var plated = new CheckBox { Text = "도금 구멍 (동박 링)", Location = new Point(12, y), AutoSize = true }; Controls.Add(plated);
        L("링 바깥 지름 (mm)", 200, y); var pad = T("6", 320, y); pad.Enabled = false;
        plated.CheckedChanged += (_, _) => pad.Enabled = plated.Checked; y += 26;
        L("끄면 비도금(NPTH): 동박 없이 구멍만, 드릴은 -NPTH.DRL 파일로 나갑니다.", 30, y).ForeColor = Color.DimGray; y += 32;

        L("넣을 모서리", 12, y, true); y += 24;
        CheckBox C(string t, int x, int yy) { var c = new CheckBox { Text = t, Checked = true, Location = new Point(x, yy), AutoSize = true }; Controls.Add(c); return c; }
        var tl = C("왼쪽 위", 24, y); var tr = C("오른쪽 위", 130, y); y += 24;
        var bl = C("왼쪽 아래", 24, y); var br = C("오른쪽 아래", 130, y); y += 32;

        int had = b.Components.Count(MountingHoles.IsHole);
        L(had > 0 ? $"지금 고정홀 {had}개가 있습니다. 넣으면 새 설정으로 바뀝니다." : $"보드 {b.Width:0.##} × {b.Height:0.##} mm. 구멍은 잠긴 부품 H1~H4 로 들어갑니다.", 12, y).ForeColor = Color.FromArgb(40, 60, 120);
        y += 34;

        var ok = new Button { Text = "넣기", Location = new Point(200, y), Width = 80 };
        var del = new Button { Text = "구멍 지우기", Location = new Point(12, y), AutoSize = true, Enabled = had > 0 };
        var cancel = new Button { Text = "취소", Location = new Point(290, y), Width = 80, DialogResult = DialogResult.Cancel };
        Controls.AddRange(new Control[] { ok, del, cancel });
        AcceptButton = ok; CancelButton = cancel;
        del.Click += (_, _) => { RemoveOnly = true; DialogResult = DialogResult.OK; };
        ok.Click += (_, _) =>
        {
            bool N(Control c, string what, double min, double max, out double v)
            {
                if (TextNorm.TryNum(c.Text, out v) && v >= min && v <= max) return true;
                MessageBox.Show(this, $"{what} 을(를) {min}~{max} 사이 숫자로 적어 주세요.", Text); c.Focus(); return false;
            }
            if (!N(drill, "구멍 지름", 0.5, 10, out var d) || !N(margin, "모서리 거리", 0.5, Math.Min(b.Width, b.Height) / 2, out var m) || !N(keep, "부품 금지 지름", 0, 30, out var k)) return;
            double p = 0;
            if (plated.Checked && !N(pad, "링 바깥 지름", d + 0.2, 30, out p)) return;
            if (!tl.Checked && !tr.Checked && !bl.Checked && !br.Checked) { MessageBox.Show(this, "모서리를 하나 이상 고르세요.", Text); return; }
            o.Drill = d; o.Margin = m; o.Keep = k; o.Plated = plated.Checked; if (o.Plated) o.Pad = p;
            o.TL = tl.Checked; o.TR = tr.Checked; o.BL = bl.Checked; o.BR = br.Checked;
            DialogResult = DialogResult.OK;
        };
    }
}
