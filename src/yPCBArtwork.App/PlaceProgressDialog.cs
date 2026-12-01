// yPCBArtwork - 자동배치 진행 창
//  정밀 배치·후보 비교는 몇 분 걸릴 수 있으므로 보드 사본에서 백그라운드로 돌리고,
//  진행 상황을 보여 주며 중지하면 그때까지 가장 좋은 배치를 씀.
using YPcb.Core;

namespace YPcb.App;

public class PlaceProgressDialog : Form
{
    readonly Board work;
    readonly bool autoSize;
    readonly CancellationTokenSource cts = new();
    readonly Label status = new() { Dock = DockStyle.Top, Height = 40, Padding = new Padding(6), AutoEllipsis = true };
    readonly ListBox history = new() { Dock = DockStyle.Fill, IntegralHeight = false };
    readonly Label clock = new() { Dock = DockStyle.Left, Width = 140, TextAlign = ContentAlignment.MiddleLeft };
    readonly Button stop = new() { Text = "중지 (지금까지 최고 사용)", AutoSize = true, Height = 30 };
    readonly System.Windows.Forms.Timer timer = new() { Interval = 250 };
    readonly System.Diagnostics.Stopwatch sw = new();
    string last = "준비 중…";
    readonly List<string> pending = new();
    public PlaceResult Result = new();
    public Exception? Error;
    /// <summary>배치가 끝난 보드 사본 (원래 보드에 위치를 옮겨 담을 때 씀)</summary>
    public Board Work => work;
    /// <summary>후보별 결과 문구 (로그용)</summary>
    public List<string> History => history.Items.Cast<string>().ToList();

    readonly Func<Board, Action<string>, CancellationToken, PlaceResult>? run;
    /// <summary>run: 보통 자동배치 대신 할 배치 (예: 전원별 묶어 배치)</summary>
    public PlaceProgressDialog(Board board, bool autoSize, Func<Board, Action<string>, CancellationToken, PlaceResult> run, string title) : this(board, autoSize)
    {
        this.run = run; Text = title;
    }
    public PlaceProgressDialog(Board board, bool autoSize)
    {
        work = board.DeepClone();
        this.autoSize = autoSize;
        var R = board.Rules;
        Text = "자동배치";
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(560, 300);
        Font = new Font("Malgun Gothic", 9);
        FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false;
        var head = new Label
        {
            Dock = DockStyle.Top, Height = 38, Padding = new Padding(6),
            Text = $"배치 후보 {Math.Max(1, R.PlaceTrials)}개 × 정밀 배치 {R.PlaceEffort:0}초 — 후보마다 시험 배선을 해서 가장 잘 배선되는 배치를 고릅니다.\n" +
                   "시간은 보드 설정의 '배치 후보 수'·'정밀 배치 시간'으로 바꿀 수 있습니다."
        };
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 40, Padding = new Padding(6, 4, 6, 4) };
        stop.Dock = DockStyle.Right;
        stop.Click += (_, _) => { stop.Enabled = false; stop.Text = "마무리 중…"; cts.Cancel(); };
        bottom.Controls.Add(clock); bottom.Controls.Add(stop);
        Controls.Add(history); Controls.Add(status); Controls.Add(head); Controls.Add(bottom);
        timer.Tick += (_, _) => Flush();
    }

    void Report(string m)
    {
        lock (pending)
        {
            last = m;
            if (m.StartsWith("후보") && m.Contains("시험 배선") || m.StartsWith("배치 끝") || m.StartsWith("영역에") || m.StartsWith("못 놓은") || (m.StartsWith("[") && m.Contains("배치 끝"))) pending.Add(m);
        }
    }

    void Flush()
    {
        lock (pending)
        {
            status.Text = last;
            foreach (var m in pending) history.Items.Add(m);
            if (pending.Count > 0) history.TopIndex = Math.Max(0, history.Items.Count - 1);
            pending.Clear();
        }
        clock.Text = $"경과 {sw.Elapsed:m\\:ss}";
    }

    protected override async void OnShown(EventArgs e)
    {
        base.OnShown(e);
        sw.Start(); timer.Start();
        try { Result = await Task.Run(() => run != null ? run(work, Report, cts.Token) : Placer.Place(work, autoSize, 2, Report, cts.Token)); }
        catch (Exception ex) { Error = ex; }
        timer.Stop(); Flush();
        DialogResult = Error == null ? DialogResult.OK : DialogResult.Abort;
        Close();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        // 창 닫기(X)는 중지와 같게: 계산이 끝날 때까지 기다림
        if (timer.Enabled) { e.Cancel = true; stop.PerformClick(); return; }
        base.OnFormClosing(e);
    }

    /// <summary>원래 보드에 배치 결과(부품 위치·회전, 보드 크기)를 옮겨 담음</summary>
    public void CopyTo(Board board)
    {
        board.Width = work.Width; board.Height = work.Height;
        for (int i = 0; i < board.Components.Count && i < work.Components.Count; i++)
        {
            var a = board.Components[i]; var b = work.Components[i];
            a.X = b.X; a.Y = b.Y; a.Rot = b.Rot;
        }
    }
}
