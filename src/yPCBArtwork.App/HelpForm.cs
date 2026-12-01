// yPCBArtwork - 도움말 창 (ySchCAD 도움말 창과 같은 모양)
//  마크다운(docs/사용설명서.md 등)을 제목·목록·표·굵은 글씨·키 표시·팁 상자로 꾸며 보여 줌.
//  왼쪽 목차를 누르면 그 절로 이동, 위 찾기 칸에서 Enter = 다음 찾기, Esc = 닫기.
using System.Text.RegularExpressions;

namespace YPcb.App;

public sealed class HelpForm : Form
{
    const string FontName = "맑은 고딕";
    readonly RichTextBox box = new() { Dock = DockStyle.Fill, ReadOnly = true, BorderStyle = BorderStyle.None, BackColor = Color.White, DetectUrls = false, WordWrap = true, ScrollBars = RichTextBoxScrollBars.Vertical, HideSelection = false };
    readonly ListBox toc = new() { Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, IntegralHeight = false, Font = new Font(FontName, 9.5f) };
    readonly TextBox find = new() { Dock = DockStyle.Top, PlaceholderText = "찾기 (Enter: 다음)", ImeMode = ImeMode.Hangul };
    readonly List<int> tocPos = new();
    int lastFind;

    static readonly Color HeadC = Color.FromArgb(25, 60, 120), Head3C = Color.FromArgb(40, 85, 155), TextC = Color.FromArgb(30, 30, 30),
        KeyFg = Color.FromArgb(130, 30, 30), KeyBg = Color.FromArgb(236, 240, 246), RuleC = Color.FromArgb(170, 180, 195),
        TblHead = Color.FromArgb(218, 228, 242), TblOdd = Color.FromArgb(247, 249, 252), TipBg = Color.FromArgb(255, 248, 220), TipFg = Color.FromArgb(110, 80, 0);

    public HelpForm(string title, string md)
    {
        Text = title;
        Size = new Size(1040, 800); StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false; ShowInTaskbar = false; KeyPreview = true;
        var split = new SplitContainer { Dock = DockStyle.Fill, FixedPanel = FixedPanel.Panel1, SplitterWidth = 4 };
        var tocHead = new Label { Text = "목차", Dock = DockStyle.Top, Height = 30, Font = new Font(FontName, 10.5f, FontStyle.Bold), ForeColor = HeadC, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(8, 0, 0, 0) };
        split.Panel1.Controls.Add(toc); split.Panel1.Controls.Add(tocHead);
        split.Panel1.BackColor = Color.FromArgb(244, 246, 250); toc.BackColor = split.Panel1.BackColor;
        var pad = new Panel { Dock = DockStyle.Fill, Padding = new Padding(20, 10, 6, 6), BackColor = Color.White };
        pad.Controls.Add(box);
        var right = new Panel { Dock = DockStyle.Fill };
        right.Controls.Add(pad); right.Controls.Add(find);
        split.Panel2.Controls.Add(right);
        var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 40, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(6) };
        var close = new Button { Text = "닫기", Width = 90 };
        close.Click += (_, _) => Close();
        bottom.Controls.Add(close); CancelButton = close;
        Controls.Add(split); Controls.Add(bottom);
        Load += (_, _) => { split.SplitterDistance = 230; box.Select(0, 0); box.ScrollToCaret(); };
        toc.SelectedIndexChanged += (_, _) => GoTo(toc.SelectedIndex);
        // 목차 항목: 큰 절은 굵게
        toc.DrawMode = DrawMode.OwnerDrawFixed; toc.ItemHeight = 22;
        toc.DrawItem += (_, e) =>
        {
            if (e.Index < 0) return;
            e.DrawBackground();
            var s = (string)toc.Items[e.Index];
            bool sub = s.StartsWith(" ");
            using var f = new Font(FontName, sub ? 9f : 9.5f, sub ? FontStyle.Regular : FontStyle.Bold);
            var col = (e.State & DrawItemState.Selected) != 0 ? SystemColors.HighlightText : sub ? Color.FromArgb(60, 70, 90) : HeadC;
            TextRenderer.DrawText(e.Graphics, s.Trim(), f, new Rectangle(e.Bounds.X + (sub ? 20 : 6), e.Bounds.Y, e.Bounds.Width - 20, e.Bounds.Height), col, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        };
        find.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Enter || find.Text.Length == 0) return;
            e.SuppressKeyPress = true;
            int at = box.Find(find.Text, lastFind, RichTextBoxFinds.None);
            if (at < 0 && lastFind > 0) at = box.Find(find.Text, 0, RichTextBoxFinds.None);
            if (at >= 0) { box.Select(at, find.Text.Length); box.ScrollToCaret(); lastFind = at + find.Text.Length; }
            else System.Media.SystemSounds.Beep.Play();
        };
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) Close(); else if (e.KeyCode == Keys.F && e.Control) { find.Focus(); find.SelectAll(); } };
        FormClosed += (_, _) => Dispose();
        Render(md);
    }

    void GoTo(int i)
    {
        if (i < 0 || i >= tocPos.Count) return;
        // 끝으로 갔다가 돌아오면 그 줄이 화면 맨 위에 옴
        box.Select(box.TextLength, 0); box.ScrollToCaret();
        box.Select(tocPos[i], 0); box.ScrollToCaret();
    }

    // ---------------- 간단한 마크다운 → 서식 ----------------
    void Render(string md)
    {
        box.Clear();
        var lines = md.Replace("\r\n", "\n").Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            var l = lines[i].TrimEnd();
            if (l.TrimStart().StartsWith("|"))
            {
                var rows = new List<string[]>();
                while (i < lines.Length && lines[i].TrimStart().StartsWith("|")) { rows.Add(SplitRow(lines[i])); i++; }
                i--;
                Table(rows);
                continue;
            }
            if (l.StartsWith("# ")) { Para(l[2..], 18f, FontStyle.Bold, HeadC, 0, 4); continue; }
            if (l.StartsWith("## ")) { Space(8); AddToc(l[3..], false); Para(l[3..], 14f, FontStyle.Bold, HeadC, 0, 2); Rule(); continue; }
            if (l.StartsWith("### ")) { Space(4); AddToc(l[4..], true); Para(l[4..], 11.5f, FontStyle.Bold, Head3C, 0, 1); continue; }
            if (l.StartsWith("#### ")) { Space(2); Para(l[5..], 10.5f, FontStyle.Bold, Head3C, 0, 1); continue; }
            if (Regex.IsMatch(l, @"^\s*(---+|\*\*\*+)\s*$")) { Rule(); continue; }
            if (l.StartsWith(">"))
            {
                // 팁 상자: > 로 시작하는 줄들을 한 덩어리로
                var tip = new List<string>();
                while (i < lines.Length && lines[i].StartsWith(">")) { tip.Add(lines[i].TrimStart('>').Trim()); i++; }
                i--;
                Tip(tip);
                continue;
            }
            var m = Regex.Match(l, @"^(\s*)([-*]|\d+\.)\s+(.*)$");
            if (m.Success)
            {
                int indent = 18 + m.Groups[1].Value.Length * 9;
                string mark = m.Groups[2].Value is "-" or "*" ? (m.Groups[1].Value.Length > 0 ? "◦" : "•") : m.Groups[2].Value;
                Para(m.Groups[3].Value, 10f, FontStyle.Regular, TextC, indent, 1, mark);
                continue;
            }
            if (l.Trim().Length == 0) { Space(3); continue; }
            Para(l, 10f, FontStyle.Regular, TextC, 0, 1);
        }
    }

    static string[] SplitRow(string line)
    {
        var t = line.Trim();
        if (t.StartsWith("|")) t = t[1..];
        if (t.EndsWith("|")) t = t[..^1];
        return t.Split('|').Select(c => c.Trim()).ToArray();
    }

    void AddToc(string title, bool sub)
    {
        tocPos.Add(box.TextLength);
        toc.Items.Add((sub ? "  " : "") + title.Replace("**", "").Replace("`", ""));
    }

    void Space(int px)
    {
        box.SelectionStart = box.TextLength; box.SelectionFont = new Font(FontName, px);
        box.SelectionIndent = 0; box.SelectionHangingIndent = 0; box.SelectionBullet = false; box.SelectionBackColor = Color.White;
        box.AppendText("\n");
    }

    void Rule()
    {
        box.SelectionStart = box.TextLength; box.SelectionFont = new Font(FontName, 4f);
        box.SelectionColor = RuleC; box.SelectionIndent = 0; box.SelectionHangingIndent = 0; box.SelectionBackColor = Color.White;
        box.AppendText(new string('─', 130) + "\n");
    }

    /// <summary>한 문단. mark 가 있으면 들여쓴 목록 (• 또는 1.)</summary>
    void Para(string text, float size, FontStyle st, Color c, int indent, int after, string? mark = null)
    {
        box.SelectionStart = box.TextLength;
        box.SelectionIndent = indent; box.SelectionHangingIndent = mark != null ? 16 : 0; box.SelectionBullet = false;
        if (mark != null) { Run(mark + "\t", size, mark.Length > 1 ? FontStyle.Bold : FontStyle.Regular, mark.Length > 1 ? HeadC : c, null); box.SelectionTabs = new[] { indent + 16 }; }
        Inline(text, size, st, c, null);
        box.AppendText("\n");
    }

    /// <summary>> 팁 상자: 연한 노랑 배경, ※ 표시</summary>
    void Tip(List<string> lines)
    {
        Space(2);
        for (int k = 0; k < lines.Count; k++)
        {
            box.SelectionStart = box.TextLength;
            box.SelectionIndent = 14; box.SelectionHangingIndent = 22; box.SelectionBullet = false; box.SelectionTabs = new[] { 36 };
            Run(k == 0 ? " ※\t" : " \t", 10f, FontStyle.Regular, TipFg, TipBg);
            Inline(lines[k] + " ", 10f, FontStyle.Regular, TipFg, TipBg);
            box.AppendText("\n");
        }
        Space(2);
    }

    void Run(string s, float size, FontStyle st, Color c, Color? bg)
    {
        box.SelectionStart = box.TextLength; box.SelectionLength = 0;
        box.SelectionFont = new Font(FontName, size, st); box.SelectionColor = c;
        box.SelectionBackColor = bg ?? Color.White;
        box.AppendText(s);
    }

    /// <summary>**굵게**, `키/파일 이름` 처리</summary>
    void Inline(string text, float size, FontStyle st, Color c, Color? bg)
    {
        foreach (Match m in Regex.Matches(text, @"\*\*(.+?)\*\*|`(.+?)`|[^*`]+|[*`]"))
        {
            if (m.Groups[1].Success) Run(m.Groups[1].Value, size, st | FontStyle.Bold, c, bg);
            else if (m.Groups[2].Success) Run(" " + m.Groups[2].Value + " ", size - 0.5f, st | FontStyle.Bold, KeyFg, KeyBg);
            else Run(m.Value, size, st, c, bg);
        }
    }

    static string Plain(string s) => s.Replace("**", "").Replace("`", "  ");

    /// <summary>
    /// | 머리 | … | 표: 첫 줄은 머리(진한 배경), |---| 줄은 건너뜀, 줄마다 번갈아 배경.
    /// 칸은 탭 위치로 맞추고, 마지막 칸은 길면 그 칸 안에서 줄바꿈.
    /// </summary>
    void Table(List<string[]> rows)
    {
        rows = rows.Where(r => !r.All(c => Regex.IsMatch(c, @"^:?-+:?$"))).ToList();
        if (rows.Count == 0) return;
        int ncol = rows.Max(r => r.Length);
        var widths = new int[ncol];
        using (var f = new Font(FontName, 9.5f, FontStyle.Bold))
            for (int c = 0; c < ncol - 1; c++)
            {
                int w = rows.Max(r => c < r.Length ? TextRenderer.MeasureText(Plain(r[c]), f).Width : 0) + 18;
                widths[c] = Math.Clamp(w, 60, c == 0 ? 230 : 170);
            }
        var tabs = new List<int>(); int x = 16;
        for (int c = 0; c < ncol - 1; c++) { x += widths[c]; tabs.Add(x); }
        int hang = x - 16;
        Space(2);
        for (int r = 0; r < rows.Count; r++)
        {
            bool head = r == 0;
            box.SelectionStart = box.TextLength;
            box.SelectionIndent = 16; box.SelectionHangingIndent = hang; box.SelectionBullet = false;
            box.SelectionTabs = tabs.ToArray();
            var cells = rows[r];
            var bg = head ? TblHead : (r % 2 == 0 ? TblOdd : Color.White);
            for (int c = 0; c < ncol; c++)
            {
                string cell = c < cells.Length ? cells[c] : "";
                bool last = c == ncol - 1;
                if (head) Run(Plain(cell) + (last ? "" : "\t"), 9.5f, FontStyle.Bold, HeadC, bg);
                else if (c == 0) { Inline(cell, 9.5f, FontStyle.Bold, KeyFg, bg); if (!last) Run("\t", 9.5f, FontStyle.Regular, TextC, bg); }
                else { Inline(cell, 9.5f, FontStyle.Regular, TextC, bg); if (!last) Run("\t", 9.5f, FontStyle.Regular, TextC, bg); }
            }
            box.AppendText("\n");
        }
        Space(4);
    }
}
