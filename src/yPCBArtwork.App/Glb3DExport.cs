// yPCBArtwork - v0.21.0 부품 실장 3D 모델(GLB) 내보내기: 설정 창 + 메뉴 동작
//  계산은 Core/Glb3D.cs. 여기서는 마스크 색·표면처리·실크·두께·부품 넣기를 고르고 파일로 저장한 뒤 열어 볼 수 있게 한다.
using System.Diagnostics;
using YPcb.Core;

namespace YPcb.App;

public class GlbExportForm : Form
{
    public readonly GlbOptions Options = new();
    static GlbOptions last = new();   // 창을 다시 열 때 지난 선택 유지
    readonly ComboBox cMask, cFinish, cSilk;
    readonly NumericUpDown nThick;
    readonly CheckBox chkComp, chkOpen;
    public bool OpenAfter => chkOpen.Checked;
    static bool lastOpen = true;

    public GlbExportForm(Board b)
    {
        Text = "3D 모델 내보내기 (GLB, 부품 실장)";
        FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent; AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(12);
        var t = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Dock = DockStyle.Fill };
        void Row(string label, Control c) { t.Controls.Add(new Label { Text = label, AutoSize = true, Margin = new Padding(0, 7, 8, 0) }); t.Controls.Add(c); }
        ComboBox Combo(string[] items, int sel)
        {
            var cb = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 160 };
            cb.Items.AddRange(items); cb.SelectedIndex = Math.Clamp(sel, 0, items.Length - 1);
            return cb;
        }
        cMask = Combo(GlbOptions.MaskNames, last.Mask);
        cFinish = Combo(GlbOptions.FinishNames, last.Finish);
        cSilk = Combo(GlbOptions.SilkNames, last.Silk);
        nThick = new NumericUpDown { Minimum = 0.4M, Maximum = 3.2M, DecimalPlaces = 1, Increment = 0.2M, Value = (decimal)Math.Clamp(last.Thickness, 0.4, 3.2), Width = 80 };
        chkComp = new CheckBox { Text = "부품 넣기 (끄면 맨 보드만)", Checked = last.Components, AutoSize = true, Margin = new Padding(0, 6, 0, 0) };
        chkOpen = new CheckBox { Text = "저장한 뒤 열기 (Windows 3D 뷰어 등)", Checked = lastOpen, AutoSize = true };
        Row("솔더마스크 색", cMask);
        Row("표면처리 (패드)", cFinish);
        Row("실크 색", cSilk);
        Row("기판 두께 (mm)", nThick);
        t.Controls.Add(new Label()); t.Controls.Add(chkComp);
        t.Controls.Add(new Label()); t.Controls.Add(chkOpen);
        int nComp = b.Components.Count(c => c.Fp.Pads.Count > 0), nBot = b.Components.Count(c => c.Bottom && c.Fp.Pads.Count > 0);
        var info = new Label
        {
            AutoSize = true, MaximumSize = new Size(420, 0), ForeColor = Color.DimGray, Margin = new Padding(0, 10, 0, 6),
            Text = $"보드 {b.Width:0.##} × {b.Height:0.##} mm, 부품 {nComp}개" + (nBot > 0 ? $" (BOTTOM {nBot})" : "") + ".\n" +
                   "부품 몸체는 풋프린트 이름·부품 번호·패드 배치로 만듭니다 (칩 R·C·L, SOT·SOIC·QFP, 전해 콘덴서, 커넥터, 헤더 …). " +
                   "GLB 는 Windows 3D 뷰어, Blender, 웹 glTF 뷰어, 기구 CAD 에서 열립니다. 부품마다 이름(R1, U3 …)이 붙어 있습니다."
        };
        t.Controls.Add(info); t.SetColumnSpan(info, 2);
        var bar = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Fill };
        var ok = new Button { Text = "저장…", DialogResult = DialogResult.OK, AutoSize = true };
        var cancel = new Button { Text = "취소", DialogResult = DialogResult.Cancel, AutoSize = true };
        bar.Controls.Add(cancel); bar.Controls.Add(ok);
        t.Controls.Add(bar); t.SetColumnSpan(bar, 2);
        Controls.Add(t);
        AcceptButton = ok; CancelButton = cancel;
        FormClosing += (_, _) =>
        {
            if (DialogResult != DialogResult.OK) return;
            Options.Mask = cMask.SelectedIndex; Options.Finish = cFinish.SelectedIndex; Options.Silk = cSilk.SelectedIndex;
            Options.Thickness = (double)nThick.Value; Options.Components = chkComp.Checked;
            last = new GlbOptions { Mask = Options.Mask, Finish = Options.Finish, Silk = Options.Silk, Thickness = Options.Thickness, Components = Options.Components };
            lastOpen = chkOpen.Checked;
        };
    }
}

public partial class MainForm
{
    void ExportGlb()
    {
        if (board == null) { stInfo.Text = "먼저 보드를 여세요"; return; }
        using var f = new GlbExportForm(board);
        if (Icon != null) f.Icon = Icon;
        if (f.ShowDialog(this) != DialogResult.OK) return;
        string stem = string.Join("_", (string.IsNullOrEmpty(board.Name) ? "board" : board.Name).Split(Path.GetInvalidFileNameChars()));
        using var d = new SaveFileDialog { Title = "3D 모델 저장 (GLB)", Filter = "glTF 바이너리 (*.glb)|*.glb", FileName = stem + "_3D.glb", OverwritePrompt = true };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            Cursor = Cursors.WaitCursor;
            var sw = Stopwatch.StartNew();
            var (parts, tris) = Glb3D.Save(board, d.FileName, f.Options);
            long kb = new FileInfo(d.FileName).Length / 1024;
            Log($"3D 모델(GLB) 저장: {d.FileName} — 부품 {parts}개, 삼각형 {tris:N0}개, {kb:N0} KB ({sw.ElapsedMilliseconds} ms)");
            stInfo.Text = $"3D 모델 저장 완료 (부품 {parts}개)";
            if (f.OpenAfter)
                try { Process.Start(new ProcessStartInfo(d.FileName) { UseShellExecute = true }); }
                catch (Exception ex) { Log("GLB 열기 실패 (연결된 프로그램 없음?): " + ex.Message); }
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "3D 모델 저장 실패", MessageBoxButtons.OK, MessageBoxIcon.Error); }
        finally { Cursor = Cursors.Default; }
    }
}
