// yPCBArtwork - 풋프린트 라이브러리 관리 창
//  - 내 라이브러리 파일 위치 (기본: 실행 폴더의 footprints.ypfl, 원하는 폴더로 옮길 수 있음)
//  - 외부 라이브러리 (.ypfl, 읽기 전용) 추가/빼기/순서 — 내 라이브러리에 없는 이름을 위에서부터 찾음
//  - 백업에서 되살리기, 내가 만든 것만 내보내기
//  설정은 %APPDATA%\yPCBArtwork\libraries.json 에 있어 프로그램을 새 버전으로 바꿔도 남는다
using System.Diagnostics;
using YPcb.Core;

namespace YPcb.App;

public class LibraryManagerForm : Form
{
    readonly FootprintLibrary lib;
    readonly Label mainPath = new() { AutoSize = false, Height = 22, Dock = DockStyle.Top, Font = new Font("Consolas", 9) };
    readonly Label mainInfo = new() { AutoSize = false, Height = 22, Dock = DockStyle.Top, ForeColor = Color.DimGray };
    readonly ListView extList = new() { View = View.Details, FullRowSelect = true, HideSelection = false, Dock = DockStyle.Fill, MultiSelect = false };

    public LibraryManagerForm(FootprintLibrary lib)
    {
        this.lib = lib;
        Text = "풋프린트 라이브러리 관리";
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(760, 540);
        MinimumSize = new Size(640, 460);
        Font = new Font("Malgun Gothic", 9);

        // ---------- 내 라이브러리 ----------
        var mainBox = new GroupBox { Text = "내 라이브러리 (직접 만든 풋프린트를 저장하는 파일)", Dock = DockStyle.Top, Height = 150, Padding = new Padding(8) };
        var mainBtns = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 36, FlowDirection = FlowDirection.LeftToRight };
        Button Btn(string t, EventHandler h, string tip = "")
        {
            var b = new Button { Text = t, AutoSize = true, Height = 28 };
            b.Click += h;
            if (tip.Length > 0) new ToolTip().SetToolTip(b, tip);
            return b;
        }
        mainBtns.Controls.Add(Btn("폴더 열기", (_, _) => ShowInExplorer(lib.FilePath)));
        mainBtns.Controls.Add(Btn("위치 바꾸기…", (_, _) => MoveMain(), "예: D:\\PCB\\라이브러리\\footprints.ypfl — 프로그램 폴더와 따로 두면 새 버전으로 바꿔도 그대로 씁니다"));
        mainBtns.Controls.Add(Btn("실행 폴더로 되돌리기", (_, _) => ResetMain()));
        mainBtns.Controls.Add(Btn("백업에서 되살리기…", (_, _) => RestoreBackup()));
        mainBtns.Controls.Add(Btn("내가 만든 것만 내보내기…", (_, _) => ExportMine(), "기본 풋프린트와 다른 것(새로 만들었거나 고친 것)만 파일 하나로"));
        var hint = new Label
        {
            Dock = DockStyle.Top, Height = 34, ForeColor = Color.SteelBlue,
            Text = "저장할 때마다 %APPDATA%\\yPCBArtwork 에 사본과 날짜별 백업을 남깁니다. 새 버전을 다른 폴더에 풀어도 마지막 사본을 가져오고,\n" +
                   "다른 폴더(위치 바꾸기)에 두면 어느 버전이든 같은 파일을 씁니다."
        };
        mainBox.Controls.Add(hint); mainBox.Controls.Add(mainBtns); mainBox.Controls.Add(mainInfo); mainBox.Controls.Add(mainPath);

        // ---------- 외부 라이브러리 ----------
        var extBox = new GroupBox { Text = "외부 라이브러리 (읽기 전용 · 내 라이브러리에 없는 이름을 위에서부터 찾음)", Dock = DockStyle.Fill, Padding = new Padding(8) };
        extList.Columns.Add("파일", 170); extList.Columns.Add("개수", 60, HorizontalAlignment.Right); extList.Columns.Add("위치", 440);
        var extBtns = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 38, FlowDirection = FlowDirection.LeftToRight };
        extBtns.Controls.Add(Btn("추가…", (_, _) => AddExternal(), "회사 공용 라이브러리나 다른 사람이 내보낸 .ypfl 파일"));
        extBtns.Controls.Add(Btn("빼기", (_, _) => RemoveExternal()));
        extBtns.Controls.Add(Btn("위로", (_, _) => MoveExternal(-1)));
        extBtns.Controls.Add(Btn("아래로", (_, _) => MoveExternal(1)));
        extBtns.Controls.Add(Btn("다시 읽기", (_, _) => { lib.LoadExternals(ExtPaths()); RefreshAll(); }, "외부 파일이 바뀌었을 때"));
        extBtns.Controls.Add(Btn("내 라이브러리로 복사", (_, _) => CopyToMine(), "고르는 외부 라이브러리의 풋프린트를 내 라이브러리에 넣음 (고쳐 쓰려면)"));
        extBox.Controls.Add(extList); extBox.Controls.Add(extBtns);

        var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 42, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(4) };
        var close = new Button { Text = "닫기", Width = 90, Height = 30, DialogResult = DialogResult.OK };
        bottom.Controls.Add(close);
        bottom.Controls.Add(new Label { AutoSize = true, Padding = new Padding(0, 8, 20, 0), ForeColor = Color.Gray, Text = "설정: " + LibSettings.SettingsPath });
        CancelButton = close;

        Controls.Add(extBox); Controls.Add(mainBox); Controls.Add(bottom);
        RefreshAll();
    }

    List<string> ExtPaths() => lib.Externals.Select(e => e.FilePath!).ToList();

    void SaveSettings(Action<LibSettings> change)
    {
        var s = LibSettings.Load();
        change(s);
        try { s.Save(); } catch (Exception ex) { MessageBox.Show(this, "설정 저장 실패: " + ex.Message); }
    }

    void RefreshAll()
    {
        int mine = lib.Items.Count(f => !FootprintLibrary.IsStandard(f));
        mainPath.Text = lib.FilePath ?? FootprintLibrary.DefaultPath;
        mainInfo.Text = $"풋프린트 {lib.Items.Count}개 — 이 중 직접 만들었거나 고친 것 {mine}개, 나머지는 기본 풋프린트";
        extList.BeginUpdate(); extList.Items.Clear();
        foreach (var e in lib.Externals)
            extList.Items.Add(new ListViewItem(new[] { Path.GetFileName(e.FilePath ?? ""), e.Items.Count.ToString(), e.FilePath ?? "" }));
        extList.EndUpdate();
    }

    static void ShowInExplorer(string? path)
    {
        try
        {
            if (path != null && File.Exists(path)) Process.Start("explorer.exe", $"/select,\"{path}\"");
            else if (path != null) Process.Start("explorer.exe", $"\"{Path.GetDirectoryName(path)}\"");
        }
        catch { }
    }

    void SaveMain()
    {
        try { lib.Save(); } catch (Exception ex) { MessageBox.Show(this, "라이브러리 파일 저장 실패: " + ex.Message, "저장", MessageBoxButtons.OK, MessageBoxIcon.Error); }
    }

    // 내 라이브러리를 다른 파일로: 그 파일이 이미 있으면 그것을 쓰고(지금 것 중 없는 이름은 더함), 없으면 지금 것을 저장
    void MoveMain()
    {
        using var d = new SaveFileDialog
        {
            Title = "내 라이브러리 위치", Filter = "yPCBArtwork 풋프린트 라이브러리 (*.ypfl)|*.ypfl", FileName = "footprints.ypfl",
            OverwritePrompt = false, InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
        };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        var target = d.FileName;
        if (string.Equals(Path.GetFullPath(target), Path.GetFullPath(lib.FilePath ?? ""), StringComparison.OrdinalIgnoreCase)) return;
        try
        {
            if (File.Exists(target))
            {
                var ans = MessageBox.Show(this, $"{target}\n에 라이브러리가 이미 있습니다.\n\n예 = 그 파일을 쓰고, 지금 라이브러리에만 있는 풋프린트를 더함\n아니오 = 지금 라이브러리로 덮어씀",
                    "위치 바꾸기", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
                if (ans == DialogResult.Cancel) return;
                if (ans == DialogResult.Yes)
                {
                    var other = FootprintLibrary.Load(target);
                    other.MergeMissing(lib);
                    lib.Items = other.Items;
                }
            }
            lib.Save(target);
            SaveSettings(s => s.MainPath = target);
            RefreshAll();
            MessageBox.Show(this, $"이제부터 내 라이브러리는\n{target}\n입니다. 새 버전 프로그램에서도 이 파일을 씁니다.", "위치 바꾸기");
        }
        catch (Exception ex) { MessageBox.Show(this, "실패: " + ex.Message, "위치 바꾸기", MessageBoxButtons.OK, MessageBoxIcon.Error); }
    }

    void ResetMain()
    {
        var def = FootprintLibrary.DefaultPath;
        if (string.Equals(Path.GetFullPath(def), Path.GetFullPath(lib.FilePath ?? ""), StringComparison.OrdinalIgnoreCase)) return;
        if (MessageBox.Show(this, $"내 라이브러리를 실행 폴더로 되돌릴까요?\n{def}\n(지금 내용을 그 파일에 저장합니다)", "되돌리기", MessageBoxButtons.YesNo) != DialogResult.Yes) return;
        try { lib.Save(def); SaveSettings(s => s.MainPath = null); RefreshAll(); }
        catch (Exception ex) { MessageBox.Show(this, "실패: " + ex.Message); }
    }

    void RestoreBackup()
    {
        Directory.CreateDirectory(FootprintLibrary.BackupDir);
        using var d = new OpenFileDialog { Title = "백업에서 되살리기", Filter = "yPCBArtwork 풋프린트 라이브러리 (*.ypfl)|*.ypfl", InitialDirectory = FootprintLibrary.BackupDir };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            var bak = FootprintLibrary.Load(d.FileName);
            var ans = MessageBox.Show(this, $"백업에 {bak.Items.Count}개가 있습니다.\n\n예 = 지금 라이브러리에 없는 것만 더함\n아니오 = 같은 이름도 백업 것으로 바꿈",
                "백업에서 되살리기", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
            if (ans == DialogResult.Cancel) return;
            int n;
            if (ans == DialogResult.Yes) n = lib.MergeMissing(bak);
            else { n = bak.Items.Count; foreach (var f in bak.Items) lib.Put(f); }
            SaveMain(); RefreshAll();
            MessageBox.Show(this, $"{n}개를 되살렸습니다.", "백업에서 되살리기");
        }
        catch (Exception ex) { MessageBox.Show(this, "실패: " + ex.Message, "백업에서 되살리기", MessageBoxButtons.OK, MessageBoxIcon.Error); }
    }

    void ExportMine()
    {
        var mine = lib.Items.Where(f => !FootprintLibrary.IsStandard(f)).ToList();
        if (mine.Count == 0) { MessageBox.Show(this, "직접 만들었거나 고친 풋프린트가 없습니다.", "내보내기"); return; }
        using var d = new SaveFileDialog { Title = "내가 만든 풋프린트 내보내기", Filter = "yPCBArtwork 풋프린트 라이브러리 (*.ypfl)|*.ypfl", FileName = "my-footprints.ypfl" };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            var o = new FootprintLibrary();
            foreach (var f in mine) o.Put(f);
            File.WriteAllText(d.FileName, o.Serialize());
            MessageBox.Show(this, $"{mine.Count}개를 내보냈습니다:\n{string.Join(", ", mine.Take(30).Select(f => f.Name))}{(mine.Count > 30 ? " …" : "")}", "내보내기");
        }
        catch (Exception ex) { MessageBox.Show(this, "실패: " + ex.Message); }
    }

    void AddExternal()
    {
        using var d = new OpenFileDialog { Title = "외부 라이브러리 추가", Filter = "yPCBArtwork 풋프린트 라이브러리 (*.ypfl)|*.ypfl|JSON|*.json", Multiselect = true };
        if (d.ShowDialog(this) != DialogResult.OK) return;
        var paths = ExtPaths();
        foreach (var f in d.FileNames)
        {
            if (string.Equals(Path.GetFullPath(f), Path.GetFullPath(lib.FilePath ?? ""), StringComparison.OrdinalIgnoreCase)) { MessageBox.Show(this, "내 라이브러리 파일은 외부로 추가할 수 없습니다."); continue; }
            if (paths.Any(p => string.Equals(p, f, StringComparison.OrdinalIgnoreCase))) continue;
            try { FootprintLibrary.Load(f); paths.Add(f); }
            catch (Exception ex) { MessageBox.Show(this, $"{f}\n읽기 실패: {ex.Message}", "외부 라이브러리", MessageBoxButtons.OK, MessageBoxIcon.Error); }
        }
        ApplyExternal(paths);
    }

    void ApplyExternal(List<string> paths)
    {
        lib.LoadExternals(paths);
        SaveSettings(s => s.External = paths);
        RefreshAll();
    }

    int SelIndex => extList.SelectedIndices.Count > 0 ? extList.SelectedIndices[0] : -1;

    void RemoveExternal()
    {
        int i = SelIndex; if (i < 0) return;
        var paths = ExtPaths(); paths.RemoveAt(i);
        ApplyExternal(paths);
    }

    void MoveExternal(int dir)
    {
        int i = SelIndex, j = i + dir;
        var paths = ExtPaths();
        if (i < 0 || j < 0 || j >= paths.Count) return;
        (paths[i], paths[j]) = (paths[j], paths[i]);
        ApplyExternal(paths);
        extList.Items[j].Selected = true;
    }

    void CopyToMine()
    {
        int i = SelIndex;
        if (i < 0) { MessageBox.Show(this, "외부 라이브러리를 고르세요."); return; }
        var ext = lib.Externals[i];
        int dup = ext.Items.Count(f => lib.FindOwn(f.Name) != null);
        var ans = dup == 0 ? DialogResult.Yes : MessageBox.Show(this, $"내 라이브러리에 같은 이름이 {dup}개 있습니다.\n\n예 = 없는 것만 복사\n아니오 = 같은 이름도 외부 것으로 바꿈",
            "내 라이브러리로 복사", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
        if (ans == DialogResult.Cancel) return;
        int n;
        if (ans == DialogResult.Yes) n = lib.MergeMissing(ext);
        else { n = ext.Items.Count; foreach (var f in ext.Items) lib.Put(f); }
        SaveMain(); RefreshAll();
        MessageBox.Show(this, $"{n}개를 복사했습니다.", "내 라이브러리로 복사");
    }
}
