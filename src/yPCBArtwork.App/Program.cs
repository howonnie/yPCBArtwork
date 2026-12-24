using YPcb.Core;
namespace YPcb.App;

static class Program
{
    // 사용법: yPCBArtwork.exe [파일.edf | 파일.ypcb]
    //         yPCBArtwork.exe --render-sample out.png   (샘플 배선 화면을 PNG 로 저장 후 종료)
    //         yPCBArtwork.exe --photo 보드.ypcb out.png [green|black|blue|red|white|purple|yellow] [enig|hasl|osp] [top|bottom|both] [horizontal|vertical] [px/mm]
    //             (사진처럼 보기 그림을 PNG 로 저장 후 종료, 창 없음)
    //         yPCBArtwork.exe --glb 보드.ypcb out.glb [green|black|…] [enig|hasl|osp] [whitesilk|blacksilk] [nocomp] [t=1.6]
    //             (부품 실장 3D 모델을 GLB 로 저장 후 종료, 창 없음)
    [STAThread]
    static void Main(string[] rawArgs)
    {
        var args = CleanArgs(rawArgs);
        if (args.Length >= 3 && args[0] == "--photo") { RenderPhoto(args); return; }
        if (args.Length >= 3 && args[0] == "--glb") { ExportGlb(args); return; }
        bool render = args.Length == 2 && args[0] == "--render-sample";
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => Report(e.Exception, !render);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Report(e.ExceptionObject as Exception, false);
        try
        {
            ApplicationConfiguration.Initialize();
            WideInput.Register();   // 전각 숫자(한글 입력기 전각 모드)도 숫자로 읽기
            var form = new MainForm();
            if (render) form.Shown += (_, _) => { form.RenderSampleTo(args[1]); if (File.Exists(args[1])) form.Close(); };
            else if (args.Length > 0 && File.Exists(args[0])) form.Shown += (_, _) => form.OpenFile(args[0]);
            Application.Run(form);
        }
        catch (Exception ex) { Report(ex, !render); }
    }

    static void RenderPhoto(string[] args)
    {
        try
        {
            var b = Board.Deserialize(File.ReadAllText(args[1]));
            var o = new PhotoOptions(); double scale = 0;
            foreach (var a in args.Skip(3))
                if (!o.TrySet(a) && double.TryParse(a, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v)) scale = v;
            if (scale <= 0) scale = PhotoRender.FitScale(b, o, 1.0e7, 40);
            using var bmp = PhotoRender.Render(b, o, scale);
            bmp.Save(args[2], System.Drawing.Imaging.ImageFormat.Png);
        }
        catch (Exception ex) { Report(ex, false); }
    }

    static void ExportGlb(string[] args)
    {
        try
        {
            var b = Board.Deserialize(File.ReadAllText(args[1]));
            var o = new GlbOptions();
            foreach (var a in args.Skip(3)) o.TrySet(a);
            Glb3D.Save(b, args[2], o);
        }
        catch (Exception ex) { Report(ex, false); }
    }

    // 일부 실행 방식(8.3 짧은 경로 등)에서는 실행 파일 자신의 경로가 첫 인수로 들어온다 → 제거
    static string[] CleanArgs(string[] args)
    {
        if (args.Length == 0) return args;
        try
        {
            var self = Environment.ProcessPath;
            if (args[0].EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
                (self != null && string.Equals(Path.GetFullPath(args[0]), Path.GetFullPath(self), StringComparison.OrdinalIgnoreCase)))
                return args.Skip(1).ToArray();
        }
        catch { }
        return args;
    }

    // 예기치 못한 오류: 실행 폴더에 yPCBArtwork_error.log 기록
    static void Report(Exception? ex, bool show)
    {
        var text = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {ex}\n";
        try { File.AppendAllText(Path.Combine(AppContext.BaseDirectory, "yPCBArtwork_error.log"), text); } catch { }
        if (show) MessageBox.Show(ex?.Message ?? "알 수 없는 오류", "yPCBArtwork 오류", MessageBoxButtons.OK, MessageBoxIcon.Error);
    }
}
