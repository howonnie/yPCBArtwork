// yPCBArtwork - 도면 치수 마법사
//  데이터시트 패키지 도면의 치수를 입력하면 FootprintGen 이 IPC-7351 기준으로 패드와 실크를 계산한다.
//  결과는 풋프린트 편집기로 가져가서 고친다.
using System.Globalization;
using YPcb.Core;

namespace YPcb.App;

public class FootprintWizardForm : Form
{
    readonly ComboBox familyBox = new() { Dock = DockStyle.Top, DropDownStyle = ComboBoxStyle.DropDownList };
    readonly ComboBox presetBox = new() { Dock = DockStyle.Top, DropDownStyle = ComboBoxStyle.DropDownList };
    readonly TextBox nameBox = new() { Dock = DockStyle.Top };
    readonly DataGridView grid = new()
    {
        Dock = DockStyle.Fill, AllowUserToAddRows = false, AllowUserToDeleteRows = false, AllowUserToResizeRows = false,
        RowHeadersVisible = false, SelectionMode = DataGridViewSelectionMode.CellSelect, MultiSelect = false,
        AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, BackgroundColor = SystemColors.Window, BorderStyle = BorderStyle.FixedSingle,
        EditMode = DataGridViewEditMode.EditOnEnter
    };
    readonly Label help = new() { Dock = DockStyle.Bottom, Height = 54, ForeColor = Color.DimGray };
    readonly Label warn = new() { Dock = DockStyle.Bottom, Height = 70, ForeColor = Color.Firebrick };
    readonly FootprintCanvas preview = new() { Dock = DockStyle.Fill };
    readonly Label info = new() { Dock = DockStyle.Bottom, Height = 22, ForeColor = Color.DimGray, TextAlign = ContentAlignment.MiddleLeft };
    readonly List<PackageSpec> presets = FootprintGen.Presets();
    PackageSpec spec = new();
    bool filling;

    public Footprint? Result { get; private set; }
    public PackageSpec? Spec { get; private set; }

    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public FootprintWizardForm(PackageSpec? start = null)
    {
        Text = "도면 치수로 풋프린트 만들기";
        Size = new Size(1100, 720);
        MinimumSize = new Size(860, 560);
        StartPosition = FormStartPosition.CenterParent;
        Font = new Font("Malgun Gothic", 9);

        // ---------- 왼쪽: 입력 ----------
        var left = new Panel { Dock = DockStyle.Left, Width = 420, Padding = new Padding(8) };
        foreach (var f in FootprintGen.FamilyNames) familyBox.Items.Add(f.Value);
        grid.Columns.Add("Sym", "도면 기호");
        grid.Columns.Add("Label", "항목");
        grid.Columns.Add("Val", "값 (mm)");
        grid.Columns["Sym"]!.ReadOnly = true; grid.Columns["Label"]!.ReadOnly = true;
        grid.Columns["Sym"]!.FillWeight = 60; grid.Columns["Label"]!.FillWeight = 120; grid.Columns["Val"]!.FillWeight = 70;
        grid.Columns["Sym"]!.DefaultCellStyle.Font = new Font("Consolas", 10, FontStyle.Bold);
        grid.Columns["Val"]!.DefaultCellStyle.BackColor = Color.FromArgb(255, 252, 230);
        grid.CellValueChanged += (_, e) => { if (!filling && e.RowIndex >= 0) ValueEdited(e.RowIndex); };
        grid.CurrentCellChanged += (_, _) => ShowHelp();

        Label Cap(string t) => new() { Dock = DockStyle.Top, Height = 22, Text = t, TextAlign = ContentAlignment.BottomLeft, Font = new Font(Font, FontStyle.Bold) };
        var gridBox = new Panel { Dock = DockStyle.Fill };
        gridBox.Controls.Add(grid);
        gridBox.Controls.Add(help);
        gridBox.Controls.Add(warn);
        left.Controls.Add(gridBox);
        left.Controls.Add(Cap("도면 치수 (데이터시트 Package Outline 의 nominal 값)"));
        left.Controls.Add(nameBox);
        left.Controls.Add(Cap("풋프린트 이름 (EDIF 의 PCB Footprint 와 같게 하면 자동으로 사용)"));
        left.Controls.Add(presetBox);
        left.Controls.Add(Cap("시작 값 (비슷한 표준 패키지에서 고른 뒤 도면 값으로 고치세요)"));
        left.Controls.Add(familyBox);
        left.Controls.Add(Cap("패키지 종류"));

        // ---------- 아래: 버튼 ----------
        var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 46, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(6) };
        var cancel = new Button { Text = "취소", Width = 90, Height = 30, DialogResult = DialogResult.Cancel };
        var ok = new Button { Text = "편집기로 가져가기", Width = 160, Height = 30, Font = new Font(Font, FontStyle.Bold) };
        ok.Click += (_, _) =>
        {
            grid.EndEdit();
            if (string.IsNullOrWhiteSpace(nameBox.Text)) { MessageBox.Show(this, "풋프린트 이름을 입력하세요.", Text); nameBox.Focus(); return; }
            spec.Name = nameBox.Text.Trim();
            var w = new List<string>();
            Result = FootprintGen.Build(spec, w); Spec = spec.Clone();
            DialogResult = DialogResult.OK; Close();
        };
        bottom.Controls.Add(cancel); bottom.Controls.Add(ok);
        AcceptButton = ok; CancelButton = cancel;

        info.Text = "패드는 IPC-7351 nominal 기준(걸윙 toe 0.45 / heel 0.25mm, 노리드 toe 0.3mm)으로 계산합니다. 1번 핀은 왼쪽 위, 반시계 방향";
        var rightBox = new Panel { Dock = DockStyle.Fill };
        rightBox.Controls.Add(preview); rightBox.Controls.Add(info);
        Controls.Add(rightBox); Controls.Add(left); Controls.Add(bottom);

        familyBox.SelectedIndexChanged += (_, _) => { if (!filling) FamilyChanged(); };
        presetBox.SelectedIndexChanged += (_, _) =>
        {
            if (filling || presetBox.SelectedIndex <= 0) return;
            var p = presets.Where(x => x.Family == CurFamily).ElementAt(presetBox.SelectedIndex - 1);
            LoadSpec(p.Clone());
        };
        nameBox.TextChanged += (_, _) => { if (!filling) spec.Name = nameBox.Text.Trim(); };
        Shown += (_, _) => preview.Fit();

        LoadSpec(start?.Clone() ?? presets.First(p => p.Name == "SOIC8").Clone());
    }

    PkgFamily CurFamily => FootprintGen.FamilyNames.Keys.ElementAt(Math.Max(0, familyBox.SelectedIndex));

    void FamilyChanged()
    {
        // 종류를 바꾸면 그 종류의 첫 표준 패키지 값으로 시작
        var p = presets.FirstOrDefault(x => x.Family == CurFamily);
        LoadSpec(p != null ? p.Clone() : new PackageSpec { Family = CurFamily, Name = "NEW" });
    }

    void LoadSpec(PackageSpec s)
    {
        spec = s;
        filling = true;
        familyBox.SelectedIndex = FootprintGen.FamilyNames.Keys.ToList().IndexOf(s.Family);
        presetBox.Items.Clear();
        presetBox.Items.Add("(고르기)");
        foreach (var p in presets.Where(x => x.Family == s.Family)) presetBox.Items.Add(p.Name);
        presetBox.SelectedIndex = 0;
        nameBox.Text = s.Name;
        grid.Rows.Clear();
        foreach (var p in FootprintGen.Params(s.Family)) grid.Rows.Add(p.Symbol, p.Label, s[p.Key].ToString("0.###", Inv));
        filling = false;
        Rebuild(true);
        ShowHelp();
    }

    void ValueEdited(int row)
    {
        var p = FootprintGen.Params(spec.Family)[row];
        var txt = Convert.ToString(grid.Rows[row].Cells["Val"].Value, Inv)?.Trim() ?? "";
        if (!TextNorm.TryNum(txt, out var v) || v < 0)
        {
            filling = true; grid.Rows[row].Cells["Val"].Value = spec[p.Key].ToString("0.###", Inv); filling = false;
            return;
        }
        double prevN = spec["N"];
        spec[p.Key] = v;
        // 이름이 'SOIC8' 처럼 핀 수로 끝나면 핀 수를 바꿀 때 이름도 따라 바꿈
        if (p.Key == "N")
        {
            var m = System.Text.RegularExpressions.Regex.Match(nameBox.Text.Trim(), @"^([A-Za-z]+-?)(\d+)(.*)$");
            if (m.Success && m.Groups[2].Value == prevN.ToString("0", Inv)) { filling = true; nameBox.Text = m.Groups[1].Value + v.ToString("0", Inv) + m.Groups[3].Value; spec.Name = nameBox.Text; filling = false; }
        }
        // 핀 수를 바꾸면 한 변 핀 수도 따라 바꿈 (DFN 처럼 두 변만 쓰던 경우는 N/2, 아니면 N/4)
        if (p.Key == "N" && FootprintGen.Params(spec.Family).Any(q => q.Key == "Ns"))
        {
            bool twoSided = prevN > 0 && Math.Abs(spec["Ns"] * 2 - prevN) < 1e-9;
            spec["Ns"] = twoSided ? Math.Floor(v / 2) : Math.Floor(v / 4);
            int ri = Array.FindIndex(FootprintGen.Params(spec.Family), q => q.Key == "Ns");
            filling = true; grid.Rows[ri].Cells["Val"].Value = spec["Ns"].ToString("0", Inv); filling = false;
        }
        Rebuild(false);
    }

    void Rebuild(bool fit)
    {
        var w = new List<string>();
        var fp = FootprintGen.Build(spec, w);
        preview.Fp = fp; preview.ClearSel();
        if (fit) preview.Fit(); else preview.Invalidate();
        warn.Text = w.Count == 0 ? "" : "확인할 점:\n• " + string.Join("\n• ", w);
        var b = fp.Courtyard;
        info.Text = $"패드 {fp.Pads.Count}개 · courtyard {b.X2 - b.X1:0.##} × {b.Y2 - b.Y1:0.##} mm · " +
                    (fp.Pads.Count > 0 ? $"1번 패드 {fp.Pads[0].W:0.##} × {fp.Pads[0].H:0.##} mm @ ({fp.Pads[0].X:0.###}, {fp.Pads[0].Y:0.###})" : "");
    }

    void ShowHelp()
    {
        var ps = FootprintGen.Params(spec.Family);
        int r = grid.CurrentCell?.RowIndex ?? -1;
        help.Text = r >= 0 && r < ps.Length ? $"{ps[r].Symbol} — {ps[r].Label}\n{ps[r].Help}" : "값 칸을 눌러 도면의 치수를 입력하세요 (mm).";
    }
}
