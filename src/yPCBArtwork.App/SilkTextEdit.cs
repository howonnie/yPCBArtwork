// yPCBArtwork - 실크 글자 넣기·고치기, 거리 재기
using YPcb.Core;

namespace YPcb.App;

public partial class MainForm
{
    static double lastTextH = 1.5;
    static int lastTextRot;
    static bool lastTextBottom;

    /// <summary>글자 내용·높이·회전 창. null = 취소</summary>
    SilkText? SilkTextDialog(SilkText? cur)
    {
        using var f = new Form
        {
            Text = cur == null ? "실크 글자 넣기" : "실크 글자 고치기", Font = new Font("Malgun Gothic", 9), StartPosition = FormStartPosition.CenterParent,
            ShowInTaskbar = false, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false, ClientSize = new Size(420, 196),
        };
        int y = 14;
        f.Controls.Add(new Label { Text = "글자", Left = 14, Top = y + 3, AutoSize = true });
        var tb = new TextBox { Left = 90, Top = y, Width = 310, Text = cur?.Text ?? "", ImeMode = ImeMode.Alpha };
        f.Controls.Add(tb); y += 32;
        f.Controls.Add(new Label { Text = "높이 (mm)", Left = 14, Top = y + 3, AutoSize = true });
        var th = new TextBox { Left = 90, Top = y, Width = 60, Text = $"{cur?.H ?? lastTextH:0.###}", ImeMode = ImeMode.Alpha };
        f.Controls.Add(new Label { Text = "회전", Left = 180, Top = y + 3, AutoSize = true });
        var rot = new ComboBox { Left = 220, Top = y, Width = 70, DropDownStyle = ComboBoxStyle.DropDownList };
        rot.Items.AddRange(new object[] { "0", "90", "180", "270" }); rot.SelectedItem = (cur?.Rot ?? lastTextRot).ToString();
        f.Controls.Add(new Label { Text = "면", Left = 310, Top = y + 3, AutoSize = true });
        var side = new ComboBox { Left = 330, Top = y, Width = 80, DropDownStyle = ComboBoxStyle.DropDownList };
        side.Items.AddRange(new object[] { "TOP", "BOTTOM" }); side.SelectedIndex = (cur?.Bottom ?? lastTextBottom) ? 1 : 0;
        f.Controls.AddRange(new Control[] { th, rot, side }); y += 32;
        var note = new Label { Text = "실크 글꼴: 영문(대문자로 나옴)·숫자·기호 - + _ . , / ( ) [ ] : = % # * < > ! ? ~ '\r\n한글 등 다른 글자는 실크에 나오지 않습니다. 선 굵기는 높이에 맞춰 (최소 0.15mm).", Left = 14, Top = y, Width = 396, Height = 40, ForeColor = Color.DimGray };
        f.Controls.Add(note); y += 48;
        var ok = new Button { Text = cur == null ? "놓을 자리 고르기" : "적용", Left = 196, Top = y, Width = 120, DialogResult = DialogResult.OK };
        var cancel = new Button { Text = "취소", Left = 324, Top = y, Width = 80, DialogResult = DialogResult.Cancel };
        f.Controls.AddRange(new Control[] { ok, cancel }); f.AcceptButton = ok; f.CancelButton = cancel;
        while (true)
        {
            if (f.ShowDialog(this) != DialogResult.OK) return null;
            var text = tb.Text.Trim();
            var bad = text.Where(c => !Gerber.HasGlyph(c)).Distinct().ToList();
            if (text.Length == 0) { MessageBox.Show(this, "글자를 적어 주세요.", f.Text); continue; }
            if (!TextNorm.TryNum(th.Text, out var h) || h < 0.5 || h > 20) { MessageBox.Show(this, "높이는 0.5 ~ 20 mm 사이 숫자로 적어 주세요.", f.Text); continue; }
            if (bad.Count > 0 && MessageBox.Show(this, $"실크 글꼴에 없는 글자는 빠집니다: {string.Join(" ", bad)}\n그대로 쓸까요?", f.Text, MessageBoxButtons.YesNo) != DialogResult.Yes) continue;
            lastTextH = h; lastTextRot = int.Parse((string)rot.SelectedItem!); lastTextBottom = side.SelectedIndex == 1;
            return new SilkText { Text = text, H = Math.Round(h, 3), Rot = lastTextRot, Bottom = lastTextBottom, X = cur?.X ?? 0, Y = cur?.Y ?? 0 };
        }
    }

    void AddSilkText()
    {
        if (board == null) return;
        if (view.ManualMode) ToggleManual();
        var t = SilkTextDialog(null);
        if (t != null) view.BeginPlaceText(t);
    }

    void EditSelectedText()
    {
        if (board == null || view.SelectedText is not SilkText cur) { stInfo.Text = "먼저 실크 글자를 클릭해 고르세요"; return; }
        var t = SilkTextDialog(cur);
        if (t == null) return;
        Snapshot();
        cur.Text = t.Text; cur.H = t.H; cur.Rot = t.Rot; cur.Bottom = t.Bottom;
        RefreshAll(); view.Invalidate();
    }

    void ToggleMeasure()
    {
        if (board == null) return;
        if (view.ManualMode) ToggleManual();
        view.CancelPlaceText();
        view.SetMeasureMode(!view.MeasureMode);
        UpdateSidePanel();
    }
}
