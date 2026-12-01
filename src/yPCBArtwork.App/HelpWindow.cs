// yPCBArtwork - 도움말: 사용설명서(docs/사용설명서.md 를 실행 파일에 넣어 둠)·단축키 표·변경 내역 창
using YPcb.Core;

namespace YPcb.App;

public partial class MainForm
{
    /// <summary>단축키 한 곳 정리 (단축키 표 창과 사용설명서가 같은 내용)</summary>
    public static readonly (string Group, string Key, string What)[] Shortcuts =
    {
        ("파일", "Ctrl+O", "EDF 열기"),
        ("파일", "Ctrl+S / Ctrl+Shift+S", "저장 / 다른 이름으로 저장"),
        ("파일", "Ctrl+P", "인쇄"),
        ("파일", "Ctrl+Z", "되돌리기"),
        ("부품", "R", "회전 (우로 90°, 여러 개면 묶음째)"),
        ("부품", "B", "TOP ↔ BOTTOM 면 바꾸기 (Bottom)"),
        ("부품", "X / Y", "좌우 / 상하 대칭 이동 (2개 이상)"),
        ("부품", "K", "고정 켜기/끄기 — 자동배치가 안 옮김 (locK). 배선을 골랐으면 배선 잠금"),
        ("부품", "G / Shift+G", "그룹 만들기 / 그룹 풀기 (Group)"),
        ("부품", "N", "부품 번호 글자 가로 / 세로 (Number)"),
        ("부품", "화살표", "이동 한 칸 (Shift 0.254mm, Ctrl 0.0254mm)"),
        ("부품", "H", "이동 한 칸 바꾸기 1.27 → 0.635 → 0.3175 → 0.254mm"),
        ("선택", "클릭 / Shift+클릭", "고르기 / 더하기·빼기 (그룹 부품은 그룹째)"),
        ("선택", "Ctrl+클릭", "그룹 안의 부품 하나만"),
        ("선택", "빈 곳 끌기", "상자 안 부품 모두 고르기"),
        ("선택", "Esc", "선택 풀기 · 하던 일 취소"),
        ("배선", "W", "수동배선 모드 (Wire)"),
        ("배선", "V", "(수동배선 중) 비아 + 레이어 전환 (Via)"),
        ("배선", "A", "(수동배선 중) 흰 핀까지 자동 연결 (Auto)"),
        ("배선", "E", "고른 배선 넓히기: 선분 → 핀 to 핀 → 넷 (Expand)"),
        ("배선", "T / + / -", "고른 배선 두께 (Thickness) / 0.05mm 굵게·가늘게"),
        ("배선", "Shift+R", "고른 구간 다시 배선 (Reroute)"),
        ("배선", "Del", "고른 배선·글자·영역·컷아웃·슬롯홀 지우기"),
        ("배선", "S", "핀 스왑 (마우스 아래 핀, Swap)"),
        ("실크", "Shift+T", "실크 글자 넣기 (Text)"),
        ("컷아웃", "U", "보드 안쪽 컷아웃 그리기: 사각형 → 원 → 다각형 → 끝 (cUtout)"),
        ("컷아웃", "Enter / Backspace", "(다각형 그리는 중) 닫기 / 마지막 점 빼기"),
        ("컷아웃", "더블클릭", "(고른 다각형) 변 = 꼭짓점 넣기, 꼭짓점 = 빼기"),
        ("컷아웃", "화살표 / Del", "고른 컷아웃 옮기기 / 지우기"),
        ("슬롯홀", "O", "슬롯홀 그리기 켜기/끄기 (slOt) — 끝에서 끝까지 끌기, 클릭만 = 둥근 구멍"),
        ("슬롯홀", "+ / -", "고른 슬롯홀 폭 0.1mm 넓게 / 좁게"),
        ("슬롯홀", "화살표 / Del", "고른 슬롯홀 옮기기 / 지우기"),
        ("도구", "D", "DRC 검사"),
        ("도구", "M", "거리 재기 (Measure)"),
        ("보기", "L", "활성 레이어 TOP → BOTTOM → 부품 (Layer)"),
        ("보기", "F", "화면 맞춤 (Fit)"),
        ("보기", "F2", "고른 부품으로 화면 이동"),
        ("보기", "F4", "오른쪽 패널 숨기기 / 보이기"),
        ("보기", "휠 / 오른쪽·가운데 끌기", "확대·축소 / 화면 이동"),
        ("도움말", "F1", "사용설명서"),
    };

    /// <summary>K: 배선을 골랐으면 배선 잠금, 부품이면 고정</summary>
    void LockKey()
    {
        if (view.SelTrack != null) { if (!view.ToggleLockSelected()) stInfo.Text = "K: 먼저 배선이나 부품을 고르세요"; return; }
        if (view.ToggleFixedSelected()) RefreshAll();
        else stInfo.Text = "K: 먼저 부품이나 배선을 고르세요";
    }

    static string Resource(string name)
    {
        try
        {
            using var s = typeof(MainForm).Assembly.GetManifestResourceStream(name);
            if (s == null) return "";
            using var r = new StreamReader(s); return r.ReadToEnd();
        }
        catch { return ""; }
    }

    void ShowManual() => ShowDoc("yPCBArtwork 사용설명서", Resource("YPcb.App.Manual.md"));
    void ShowChangelog() => ShowDoc("yPCBArtwork 변경 내역", Resource("YPcb.App.CHANGELOG.md"));
    void ShowShortcuts()
    {
        var sb = new System.Text.StringBuilder("# 단축키\n\n");
        foreach (var g in Shortcuts.GroupBy(s => s.Group))
        {
            sb.Append("## ").Append(g.Key).Append('\n');
            foreach (var s in g) sb.Append("| ").Append(s.Key).Append(" | ").Append(s.What).Append(" |\n");
            sb.Append('\n');
        }
        ShowDoc("yPCBArtwork 단축키", sb.ToString());
    }

    /// <summary>마크다운을 간단히 꾸며 읽기 전용 창으로 (제목 굵게, 표는 두 칸, 목록 점)</summary>
    void ShowDoc(string title, string md)
    {
        if (md.Length == 0) md = "# " + title + "\n\n내용을 찾지 못했습니다. 소스의 docs 폴더를 보세요.";
        var f = new Form { Text = title, Size = new Size(860, 760), StartPosition = FormStartPosition.Manual, Location = new Point(Left + Math.Max(0, (Width - 860) / 2), Top + Math.Max(0, (Height - 760) / 2)), ShowInTaskbar = false, MinimizeBox = false, Icon = Icon };
        var find = new TextBox { Dock = DockStyle.Top, PlaceholderText = "찾기 (Enter: 다음)", ImeMode = ImeMode.Hangul };
        var rt = new RichTextBox { Dock = DockStyle.Fill, ReadOnly = true, BackColor = Color.White, BorderStyle = BorderStyle.None, Font = new Font("Malgun Gothic", 10), DetectUrls = false, Padding = new Padding(10) };
        f.Controls.Add(rt); f.Controls.Add(find);
        var bold = new Font("Malgun Gothic", 10, FontStyle.Bold);
        var h1 = new Font("Malgun Gothic", 16, FontStyle.Bold);
        var h2 = new Font("Malgun Gothic", 13, FontStyle.Bold);
        var h3 = new Font("Malgun Gothic", 11, FontStyle.Bold);
        var mono = new Font("Malgun Gothic", 10, FontStyle.Bold);   // 표 첫 칸·코드 (한글이 섞여 Consolas 대신)
        void Add(string t, Font? font = null, Color? col = null)
        {
            rt.SelectionStart = rt.TextLength; rt.SelectionLength = 0;
            rt.SelectionFont = font ?? rt.Font; rt.SelectionColor = col ?? Color.FromArgb(30, 30, 30);
            rt.AppendText(t);
        }
        // **굵게**, `코드` 만 꾸밈
        void Inline(string t, Font? baseFont = null)
        {
            int i = 0;
            while (i < t.Length)
            {
                int b = t.IndexOf("**", i, StringComparison.Ordinal), c = t.IndexOf('`', i);
                int n = b < 0 ? c : c < 0 ? b : Math.Min(b, c);
                if (n < 0) { Add(t[i..], baseFont); break; }
                Add(t[i..n], baseFont);
                if (n == b) { int e = t.IndexOf("**", n + 2, StringComparison.Ordinal); if (e < 0) { Add(t[n..], baseFont); break; } Add(t[(n + 2)..e], bold); i = e + 2; }
                else { int e = t.IndexOf('`', n + 1); if (e < 0) { Add(t[n..], baseFont); break; } Add(t[(n + 1)..e], mono, Color.FromArgb(150, 40, 40)); i = e + 1; }
            }
        }
        foreach (var raw in md.Replace("\r", "").Split('\n'))
        {
            var line = raw.TrimEnd();
            if (line.StartsWith("# ")) Add(line[2..] + "\n", h1, Color.FromArgb(30, 60, 120));
            else if (line.StartsWith("## ")) Add("\n" + line[3..] + "\n", h2, Color.FromArgb(30, 70, 140));
            else if (line.StartsWith("### ")) Add(line[4..] + "\n", h3, Color.FromArgb(40, 80, 150));
            else if (line.StartsWith("|"))
            {
                var cells = line.Trim('|').Split('|').Select(x => x.Trim()).ToArray();
                if (cells.All(x => x.Length > 0 && x.All(ch => ch == '-' || ch == ':'))) continue;   // 표 구분선
                Add("   "); Inline(cells[0].PadRight(Math.Max(cells[0].Length, 1)), mono);
                if (cells.Length > 1) { Add("    "); Inline(string.Join("  ·  ", cells.Skip(1))); }
                Add("\n");
            }
            else if (line.TrimStart().StartsWith("- "))
            {
                int ind = line.Length - line.TrimStart().Length;
                Add(new string(' ', 2 + ind) + "• "); Inline(line.TrimStart()[2..]); Add("\n");
            }
            else { Inline(line); Add("\n"); }
        }
        rt.SelectionStart = 0; rt.ScrollToCaret();
        int last = 0;
        find.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Enter || find.Text.Length == 0) return;
            e.SuppressKeyPress = true;
            int at = rt.Find(find.Text, last, RichTextBoxFinds.None);
            if (at < 0 && last > 0) at = rt.Find(find.Text, 0, RichTextBoxFinds.None);
            if (at >= 0) { rt.Select(at, find.Text.Length); rt.ScrollToCaret(); last = at + find.Text.Length; rt.Focus(); find.Focus(); }
        };
        f.KeyPreview = true;
        f.KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) f.Close(); };
        f.FormClosed += (_, _) => f.Dispose();
        f.Show(this);
    }
}
