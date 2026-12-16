// STM32 LAN I/O 보드 PCB 생성 (yPCBArtwork Core: EDIF → 배치 → 자동배선 → .ypcb)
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
    PowerNets = "GND,+5V,3.3V,AVDD,PWR_IN,PWR_F,RL1_COM,RL1_NO,RL1_NC,RL2_COM,RL2_NO,RL2_NC,RL3_COM,RL3_NO,RL3_NC",
    PourNets = "GND:B",
    PlaceEffort = effort,
    PlaceTrials = 4,
    CornerRadius = 2,
    Iterations = 8, Passes = 10, ViaCost = 18,
};
var b = Board.Create(nl, rules);
b.Name = "STM32_LAN_IO";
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
// 아래 변: 전원, RS232, LAN (커넥터 앞면이 보드 밖(아래)을 향함)
Fix("J1", 22, 90, 0);
Fix("J9", 60, 93, 0);
Fix("J3", 104, 88, 0);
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
        // Hanrun HR911105A (KiCad RJ45_Hanrun_HR911105A_Horizontal 패드 좌표). 앞면(플러그 입구) = +y
        var rj = new List<PadDef>
        {
            Th("1", 0, 0, 1.5, 0.89, true), Th("2", 1.26, -2.54, 1.5, 0.89), Th("3", 2.54, 0, 1.5, 0.89), Th("4", 3.8, -2.54, 1.5, 0.89),
            Th("5", 5.08, 0, 1.5, 0.89), Th("6", 6.34, -2.54, 1.5, 0.89), Th("7", 7.62, 0, 1.5, 0.89), Th("8", 8.88, -2.54, 1.5, 0.89),
            Th("9", -2.185, 11.26, 1.5, 1.02), Th("10", 0.355, 11.26, 1.5, 1.02), Th("11", 8.525, 11.26, 1.5, 1.02), Th("12", 11.065, 11.26, 1.5, 1.02),
            Th("13", -3.305, 3.31, 2.5, 1.63), Th("14", 12.185, 3.31, 2.5, 1.63),
            Th("H1", -1.275, 6.36, 3.25, 3.25), Th("H2", 10.155, 6.36, 3.25, 3.25),
        };
        yield return Make("HR911105A", rj, -3.58, -4.04, 12.46, 17.26, 4.44, 6.61);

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
