// STM32 USB I/O 보드 PCB 생성 (yPCBArtwork Core: EDIF → 배치 → 자동배선 → .ypcb)
using YPcb.Core;

string edf = args[0], outPath = args[1], partsLib = args[2];
double effort = args.Length > 3 ? double.Parse(args[3]) : 20;

// ---- 풋프린트 라이브러리: 기본 + 선호 부품 라이브러리(parts-library) + 이 보드 전용 ----
var lib = new FootprintLibrary();
lib.AddStandard();
foreach (var f in FootprintLibrary.Load(partsLib).Items) lib.Put(f);
foreach (var f in Custom.All()) lib.Put(f);
FootprintLibrary.Current = lib;

var nl = Edif.Parse(Edif.ReadFile(edf));
foreach (var w in nl.Warnings) Console.WriteLine("EDIF ⚠ " + w);
var rules = new Rules
{
    PowerNets = "GND,+5V,3.3V,USB_VBUS,PWR_IN,PWR_F,RL1_COM,RL1_NO,RL1_NC,RL2_COM,RL2_NO,RL2_NC,RL3_COM,RL3_NO,RL3_NC",
    PourNets = "GND:B",
    PlaceEffort = effort,
    PlaceTrials = 4,
    CornerRadius = 2,
    Iterations = 8, Passes = 10, ViaCost = 18, Grid = 0.127,
};
var b = Board.Create(nl, rules);
b.Name = "STM32_USB_IO";
foreach (var w in b.Warnings) Console.WriteLine("BOARD ⚠ " + w);
Console.WriteLine("풋프린트: " + string.Join(", ", b.Components.GroupBy(c => c.FpName).Select(g => $"{g.Key}×{g.Count()}")));
foreach (var c in b.Components.Where(c => c.FpGuessed)) Console.WriteLine($"  추정 풋프린트 {c.Ref} → {c.FpName}");

// ---- 보드 크기와 커넥터 위치 (고정) ----
b.Width = 140; b.Height = 100;
void Fix(string r, double x, double y, int rot)
{
    var c = b.Components.First(c => c.Ref == r);
    c.X = x; c.Y = y; c.Rot = rot; c.Locked = true;
}
// 아래 변: 전원, RS232, USB-C (커넥터 앞면이 보드 밖(아래)을 향함)
Fix("J1", 22, 90, 0);
Fix("J9", 60, 93, 0);
Fix("J3", 104, 95.6, 0);
Fix("U3", 104, 86, 0);     // USB ESD: 커넥터 바로 옆
Fix("D3", 116, 93, 0);     // USB VBUS OR 다이오드: 커넥터 옆
// 위 변: 입력 단자대, 릴레이 출력 단자대
Fix("J4", 20, 5, 180);
Fix("J5", 38, 5, 180);
Fix("J6", 76, 6, 180);
Fix("J7", 97, 6, 180);
Fix("J8", 118, 6, 180);
// 왼쪽 변: SWD
Fix("J2", 5, 50, 90);
MountingHoles.Place(b, new MountingHoles.Options { Margin = 4 });

var pr = Placer.Place(b, false);
Console.WriteLine($"배치: 보드 {b.Width}x{b.Height}mm, 실패 {pr.Failed.Count} {string.Join(",", pr.Failed)}");
var r = Router.RouteAll(b, m => { if (!m.StartsWith("  ")) Console.WriteLine("  " + m); });
var con = Connectivity.Compute(b);
Console.WriteLine($"배선: {con.Done}/{con.Total} ({100.0 * con.Done / Math.Max(1, con.Total):F1}%), 트랙 {b.Tracks.Count}, 비아 {b.Vias.Count}");
var drc = Drc.Run(b);
Console.WriteLine("DRC: " + string.Join(" ", drc.GroupBy(e => e.Type).Select(g => g.Key + ":" + g.Count())));
foreach (var e in drc.Take(40)) Console.WriteLine("  " + e);
File.WriteAllText(outPath, b.Serialize());
Console.WriteLine("저장: " + outPath);

static class Custom
{
    static PadDef Th(string n, double x, double y, double d, double drill, bool sq = false) =>
        new() { Name = n, X = Math.Round(x, 3), Y = Math.Round(y, 3), W = d, H = d, Drill = drill, Shape = sq ? PadShape.Rect : PadShape.Circle };

    static Footprint Make(string name, List<PadDef> pads, double x1, double y1, double x2, double y2, double ox, double oy)
    {
        // KiCad 좌표(1번 핀 원점) → 몸체 가운데 원점
        foreach (var p in pads) { p.X = Math.Round(p.X - ox, 3); p.Y = Math.Round(p.Y - oy, 3); }
        x1 -= ox; x2 -= ox; y1 -= oy; y2 -= oy;
        var fp = new Footprint { Name = name, Pads = pads };
        fp.Silk.AddRange(FootprintLibrary.SilkRect(Math.Round(x1, 3), Math.Round(y1, 3), Math.Round(x2, 3), Math.Round(y2, 3)));
        FootprintGen.ClipSilk(fp);
        FootprintLibrary.UpdateCourtyard(fp);
        return fp;
    }

    public static IEnumerable<Footprint> All()
    {
        // USB-C 16핀 Korean Hroparts TYPE-C-31-M-12 (KiCad USB_C_Receptacle_HRO_TYPE-C-31-M-12). 앞면(플러그 입구) = +y
        // 16핀 제품: GND/VBUS 패드는 A·B 공용 (A1=B12, A4=B9, A9=B4, A12=B1) → 패드 하나에 A 이름. 실드 다리는 타원 패드(슬롯 구멍)
        PadDef Sm(string n, double x, double w) => new() { Name = n, X = x, Y = -4.045, W = w, H = 1.45, Shape = PadShape.Rect, Smd = true };
        PadDef Sh(string n, double x, double y, double h) => new() { Name = n, X = x, Y = y, W = 1.0, H = h, Drill = 0.6, Shape = PadShape.Oval };
        var usb = new List<PadDef>
        {
            Sm("A1", -3.25, 0.6), Sm("A4", -2.45, 0.6), Sm("B8", -1.75, 0.3), Sm("A5", -1.25, 0.3), Sm("B7", -0.75, 0.3), Sm("A6", -0.25, 0.3),
            Sm("A7", 0.25, 0.3), Sm("B6", 0.75, 0.3), Sm("A8", 1.25, 0.3), Sm("B5", 1.75, 0.3), Sm("A9", 2.45, 0.6), Sm("A12", 3.25, 0.6),
            Sh("S1", -4.32, -3.13, 2.1), Sh("S2", 4.32, -3.13, 2.1), Sh("S3", -4.32, 1.05, 1.6), Sh("S4", 4.32, 1.05, 1.6),
            new() { Name = "H1", X = -2.89, Y = -2.6, W = 0.65, H = 0.65, Drill = 0.65, Shape = PadShape.Circle },
            new() { Name = "H2", X = 2.89, Y = -2.6, W = 0.65, H = 0.65, Drill = 0.65, Shape = PadShape.Circle },
        };
        yield return Make("USBC_16P", usb, -4.47, -3.65, 4.47, 3.65, 0, 0);

        // Songle/Sanyou SRD 릴레이 (KiCad Relay_SPDT_SANYOU_SRD_Series_Form_C): 1 COM, 2/5 코일, 3 NO, 4 NC
        var rl = new List<PadDef>
        {
            Th("1", 0, 0, 3, 1.3, true), Th("2", 1.95, 6.05, 2.5, 1.0), Th("3", 14.15, 6.05, 3, 1.3), Th("4", 14.2, -6, 3, 1.3), Th("5", 1.95, -5.95, 2.5, 1.0),
        };
        yield return Make("SRD-05VDC-SL-C", rl, -1.3, -7.7, 18.3, 7.7, 8.5, 0);

        // D-SUB 9 암(F) 직각 (KiCad DSUB-9_Socket_Horizontal_P2.77x2.84mm_EdgePinOffset7.70mm). 앞면 = +y, 보드 끝은 y = 10.54 (플랜지)
        var db = new List<PadDef>
        {
            Th("1", 0, 0, 1.6, 1.0, true), Th("2", -2.77, 0, 1.6, 1.0), Th("3", -5.54, 0, 1.6, 1.0), Th("4", -8.31, 0, 1.6, 1.0), Th("5", -11.08, 0, 1.6, 1.0),
            Th("6", -1.385, 2.84, 1.6, 1.0), Th("7", -4.155, 2.84, 1.6, 1.0), Th("8", -6.925, 2.84, 1.6, 1.0), Th("9", -9.695, 2.84, 1.6, 1.0),
            Th("10", -18.04, 1.42, 4, 3.2), Th("11", 6.96, 1.42, 4, 3.2),
        };
        yield return Make("DSUB9-F-RA", db, -20.965, -1.8, 9.885, 10.54, -5.54, 4.37);
    }
}
