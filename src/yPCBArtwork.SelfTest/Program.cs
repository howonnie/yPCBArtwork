// yPCBArtwork 자체 테스트: 샘플/계층 EDIF/저장 왕복/Gerber ZIP/자동배선 스트레스
//   dotnet run --project src/yPCBArtwork.SelfTest [-- --quick]
using System.Diagnostics;
using System.IO.Compression;
using YPcb.Core;

Console.OutputEncoding = System.Text.Encoding.UTF8;
int failures = 0;
void Check(bool ok, string what) { Console.WriteLine((ok ? "  [OK]   " : "  [FAIL] ") + what); if (!ok) failures++; }
bool quick = args.Contains("--quick");
// 정밀 배치(담금질)·후보 비교는 시간이 걸리므로 일반 테스트에서는 끄고, 아래 [5g] 에서 따로 확인
Placer.EffortOverride = 0;

// 실제 EDIF 파일 진단:  --edif <경로>
int ei = Array.IndexOf(args, "--edif");
if (ei >= 0 && ei + 1 < args.Length)
{
    var t0 = Stopwatch.StartNew();
    var rn = Edif.Parse(Edif.ReadFile(args[ei + 1]));
    Console.WriteLine($"파싱 {t0.ElapsedMilliseconds}ms: 부품 {rn.Components.Count}, 넷 {rn.Nets.Count} (2핀 이상 {rn.Nets.Count(n => n.Nodes.Count >= 2)})");
    foreach (var w in rn.Warnings) Console.WriteLine("  ⚠ " + w);
    Console.WriteLine("  부품 예: " + string.Join(", ", rn.Components.Take(25).Select(c => $"{c.Ref}({c.Value},{c.Pins.Count}p)")));
    Console.WriteLine("  큰 넷: " + string.Join(", ", rn.Nets.OrderByDescending(n => n.Nodes.Count).Take(12).Select(n => $"{n.Name}:{n.Nodes.Count}")));
    // 규칙 덮어쓰기: --set PourBias=3 --set PourNets=GND:B,3.3V:T
    var rules = new Rules();
    for (int ai = 0; ai < args.Length - 1; ai++)
        if (args[ai] == "--set")
        {
            var kv = args[ai + 1].Split('=', 2);
            var f = typeof(Rules).GetField(kv[0]) ?? throw new ArgumentException("규칙 없음: " + kv[0]);
            f.SetValue(rules, Convert.ChangeType(kv[1], f.FieldType, System.Globalization.CultureInfo.InvariantCulture));
            Console.WriteLine($"  규칙 {kv[0]} = {kv[1]}");
        }
    var eb = Board.Create(rn, rules);
    { var (pg0, pp0) = BoardPreset.PickPlaneNets(eb); Console.WriteLine($"  평면 후보 (4층 프리셋): IN1={pg0?.Name}({pg0?.Pads.Count}), IN2={pp0?.Name}({pp0?.Pads.Count})"); }
    foreach (var w in eb.Warnings.Take(30)) Console.WriteLine("  ⚠ " + w);
    Console.WriteLine("  풋프린트: " + string.Join(", ", eb.Components.GroupBy(c => c.FpName).OrderByDescending(g => g.Count()).Take(20).Select(g => $"{g.Key}×{g.Count()}")));
    t0.Restart(); var epr = Placer.Place(eb, true);
    Console.WriteLine($"배치 {t0.ElapsedMilliseconds}ms: 보드 {eb.Width}x{eb.Height}mm, 실패 {epr.Failed.Count}");
    if (!args.Contains("--no-route"))
    {
        bool verbose = args.Contains("--verbose");
        t0.Restart(); var er = Router.RouteAll(eb, m => { if (verbose || !m.StartsWith("  ")) Console.WriteLine("  " + m); });
        var ec = Connectivity.Compute(eb);
        Console.WriteLine($"배선 {t0.ElapsedMilliseconds}ms: {ec.Done}/{ec.Total} ({100.0 * ec.Done / Math.Max(1, ec.Total):F1}%), 트랙 {eb.Tracks.Count}, 비아 {eb.Vias.Count}");
        // pour 넷 진단: 미연결 지점이 어떤 상황인지
        foreach (var sp in PourSpec.Parse(eb))
        {
            var pn = eb.NetById(sp.Net)!;
            var allp = eb.AllPads().Where(p => p.Net == sp.Net).ToList();
            var rats = ec.Rats.Where(r => r.Net == sp.Net).ToList();
            var viasN = eb.Vias.Where(v => v.Net == sp.Net).ToList();
            int smd = allp.Count(p => p.Smd), smdNoVia = allp.Count(p => p.Smd && !viasN.Any(v => Math.Abs(v.X - p.X) + Math.Abs(v.Y - p.Y) < 3.5));
            var isl = eb.Pours.Where(q => q.Net == sp.Net).Select(q => q.CellCount).OrderByDescending(c => c).ToList();
            Console.WriteLine($"  [{pn.Name}] 패드 {allp.Count} (SMD {smd}, 근처 비아 없는 SMD {smdNoVia}), 비아 {viasN.Count}, 동박 영역 {isl.Count} (셀: {string.Join(",", isl.Take(8))}), 미연결 {rats.Count}");
        }
        var ed = Drc.Run(eb);
        Console.WriteLine("DRC: " + string.Join(" ", ed.GroupBy(e => e.Type).Select(g => g.Key + ":" + g.Count())));
        foreach (var e in ed.Where(e => e.Type != "unrouted").Take(10)) Console.WriteLine("  " + e);
    }
    var outp = args.SkipWhile(a => a != "--save").Skip(1).FirstOrDefault();
    if (outp != null) { File.WriteAllText(outp, eb.Serialize()); Console.WriteLine("저장: " + outp); }
    return 0;
}

// 1) 샘플
Console.WriteLine("== 샘플 (555 블링커)");
var nl = Edif.Parse(Samples.BlinkerEdf());
Check(nl.Components.Count == 17 && nl.Nets.Count == 14, $"EDIF 파싱: 부품 {nl.Components.Count}, 넷 {nl.Nets.Count}");
Check(nl.Warnings.Count == 0, "경고 없음 " + string.Join("; ", nl.Warnings));
{   // [5aa] OrCAD 넷 별칭: (net (rename VCC (stringDisplay "/VCC" ...)) ...) → 표시 이름 /VCC
    var al = Edif.Parse(Samples.BlinkerEdf().Replace("(net VCC", "(net (rename VCC (stringDisplay \"/VCC\" (display PARTREFERENCE)))"));
    Check(al.Nets.Count == nl.Nets.Count && al.Nets.Any(n => n.Name == "/VCC") && !al.Nets.Any(n => n.Name == "VCC"), "[5aa] EDIF 넷 별칭 stringDisplay → /VCC");
}
var b = Board.Create(nl);
Check(b.Warnings.Count == 0, "핀-패드 매핑 " + string.Join("; ", b.Warnings));
var led = b.Components.First(c => c.Ref == "LED1");
Check(led.PinMap["A"] == "1" && led.PinMap["K"] == "2", "LED A/K → 1/2");
var sw = Stopwatch.StartNew();
var pr = Placer.Place(b, true);
Check(pr.Failed.Count == 0, $"자동배치 {b.Width}x{b.Height}mm ({sw.ElapsedMilliseconds}ms)");
sw.Restart();
var r = Router.RouteAll(b, m => Console.WriteLine("     " + m));
var con = Connectivity.Compute(b);
Check(con.Done == con.Total, $"자동배선 {con.Done}/{con.Total} ({sw.ElapsedMilliseconds}ms), 트랙 {b.Tracks.Count}, 비아 {b.Vias.Count}");
var drc = Drc.Run(b);
Check(drc.Count == 0, "DRC 오류 " + drc.Count + " " + string.Join("; ", drc.Take(5)));

// 1b) 동박 채우기 (기본 규칙 GND:B)
var gndId = b.Nets.First(n => n.Name == "GND").Id;
Check(b.Pours.Count > 0 && b.Pours.All(q => q.Net == gndId && q.Layer == 1), $"GND 동박(BOTTOM) 생성: 영역 {b.Pours.Count}개, 셀 {b.Pours.Sum(q => q.CellCount)}");
Check(con.NetDone[gndId], "GND 넷 연결 완료 (트랙 + 동박, 기본 혼합 모드)");
var bpl = Board.Create(nl, new Rules { PourExclude = true, PourFanout = true, PourBias = 0.5 }); Placer.Place(bpl, true); Router.RouteAll(bpl);
var cpl = Connectivity.Compute(bpl);
int gpl = bpl.Nets.First(n => n.Name == "GND").Id;
Check(cpl.Done == cpl.Total && bpl.Vias.Any(v => v.Net == gpl) && Drc.Run(bpl).Count == 0,
    $"평면 전용 모드: GND 를 동박 + fanout 비아로 연결 {cpl.Done}/{cpl.Total}, DRC 0");
{   // [5ac] 써멀 릴리프: GND 패드는 둘레가 비고 십자 스포크로만 연결, 끄면 통째로 덮음
    var th = bpl; int gth = gpl;
    var gp = th.AllPads().Where(p => p.Net == gth && p.OnLayer(1)).ToList();
    double half = th.Rules.Grid * 0.71;
    // 패드 둘레(간격 + 셀 반대각선 안)에 동박 셀이 하나라도 있으면 덮인 것
    double tg = Math.Max(th.Rules.PourClearance, th.Rules.Clearance);
    bool covered = th.Pours.Where(q => q.Net == gth && q.Layer == 1).Any(q => gp.Any(p =>
    {
        int i0 = (int)Math.Floor((p.X - p.W / 2 - tg) / q.G), i1 = (int)Math.Ceiling((p.X + p.W / 2 + tg) / q.G);
        int j0 = (int)Math.Floor((p.Y - p.H / 2 - tg) / q.G), j1 = (int)Math.Ceiling((p.Y + p.H / 2 + tg) / q.G);
        for (int j = j0; j <= j1; j++) for (int i = i0; i <= i1; i++)
            if (q.ContainsCell(i, j) && Geom.PadSegDist(p, i * q.G, j * q.G, i * q.G, j * q.G) - half < tg - 1e-6) return true;
        return false;
    }));
    int nsp = th.Pours.Sum(q => q.Spokes.Count);
    bool cross = th.Pours.SelectMany(q => q.Spokes).All(s => Math.Abs(s[0] - s[2]) < 1e-9 || Math.Abs(s[1] - s[3]) < 1e-9);
    Check(!covered && nsp >= gp.Count && cross, $"[5ac] 써멀 릴리프: GND 패드 {gp.Count}개 둘레 비움, 십자 스포크 {nsp}개");
    var cth = Connectivity.Compute(th);
    Check(cth.NetDone[gth] && Drc.Run(th).Count == 0, "[5ac] 써멀 스포크로 GND 연결 완료, DRC 0 (스포크 간격 검사 포함)");
    var gb = Gerber.ExportAll(th).First(kv => kv.Key.EndsWith(".GBL")).Value;
    Check(gb.Contains("G36*") && gb.Split('\n').Count(l => l.EndsWith("D01*")) >= nsp, "[5ac] Gerber BOTTOM 에 스포크 선 출력");
    var tj = Board.Deserialize(th.Serialize());
    Check(tj.Pours.Sum(q => q.Spokes.Count) == nsp, "[5ac] 스포크 저장/불러오기");
    var off = th.DeepClone(); off.Rules.ThermalRelief = false; PourFiller.Fill(off);
    Check(off.Pours.All(q => q.Spokes.Count == 0) && off.Pours.Any(q => gp.Any(p => q.ContainsPt(p.X, p.Y))), "[5ac] 써멀 끔: 패드를 동박으로 덮음 (예전 방식)");
}
var gtlFiles = Gerber.ExportAll(b);
Check(gtlFiles.First(kv => kv.Key.EndsWith(".GBL")).Value.Contains("G36*"), "Gerber BOTTOM 에 동박 영역(G36/G37) 출력");
var bp = Board.Create(nl, new Rules { PourNets = "" }); Placer.Place(bp, true); Router.RouteAll(bp);
var cp = Connectivity.Compute(bp);
Check(bp.Pours.Count == 0 && cp.Done == cp.Total, $"동박 끔 (채우기 넷 비움): 트랙만으로 {cp.Done}/{cp.Total}");

// 1c) 4층: 내층 GND/VCC 평면
var b4 = Board.Create(nl, new Rules { Layers = 4, PourNets = "GND:1,VCC:2" }); Placer.Place(b4, true); Router.RouteAll(b4);
var c4 = Connectivity.Compute(b4);
int g4 = b4.Nets.First(n => n.Name == "GND").Id, v4 = b4.Nets.First(n => n.Name == "VCC").Id;
Check(c4.Done == c4.Total && Drc.Run(b4).Count == 0, $"4층 배선 {c4.Done}/{c4.Total}, DRC 0");
Check(b4.Pours.Any(q => q.Net == g4 && q.Layer == PourSpec.IN1) && b4.Pours.Any(q => q.Net == v4 && q.Layer == PourSpec.IN2)
      && !b4.Tracks.Any(t => t.Net == g4 && t.Auto && !b4.Vias.Any(v => v.Net == g4)), "4층: GND→IN1, VCC→IN2 평면 + 비아 연결");
var f4 = Gerber.ExportAll(b4);
Check(f4.Keys.Any(k => k.EndsWith(".G2L")) && f4.Keys.Any(k => k.EndsWith(".G3L")) && f4.First(kv => kv.Key.EndsWith(".GBL")).Value.Contains("Copper,L4,Bot"),
      "4층 Gerber: G2L/G3L 내층 + GBL=L4");

// 1d) 보드 구성 프리셋: 평면 넷 자동 선택
var bpr = Board.Create(nl);
var (pg, pp) = BoardPreset.PickPlaneNets(bpr);
var pmsg = BoardPreset.All.First(x => x.Layers == 4 && x.Spacing == 1.5).Apply(bpr);
Check(pg?.Name == "GND" && pp?.Name == "VCC" && bpr.Rules.Layers == 4 && bpr.Rules.PourNets == "GND:1,VCC:2" && bpr.Rules.PlaceSpacing == 1.5, "프리셋: " + pmsg);
var lp = new Board(); lp.Nets.AddRange(new[] { "3.3V", "+24V", "E24V", "24G", "PGND", "D5", "VBUS" }.Select((n, i) => new Net { Id = i + 1, Name = n }));
Check(new[] { "24G", "PGND" }.All(n => BoardPreset.LooksGround(lp.Nets.First(x => x.Name == n))) &&
      new[] { "3.3V", "+24V", "E24V", "VBUS" }.All(n => BoardPreset.LooksPower(lp, lp.Nets.First(x => x.Name == n))) &&
      !BoardPreset.LooksPower(lp, lp.Nets.First(x => x.Name == "D5")), "접지/전원 넷 이름 판별 (3.3V, +24V, E24V, 24G, PGND)");

// 2) 저장 왕복
var b2 = Board.Deserialize(b.Serialize());
var c2 = Connectivity.Compute(b2);
Check(c2.Done == con.Done && b2.Tracks.Count == b.Tracks.Count, "프로젝트 저장/불러오기 왕복");

// 3) Gerber ZIP
var zipPath = Path.Combine(Path.GetTempPath(), "ypcb_selftest.zip");
Gerber.WriteZip(Gerber.ExportAll(b), zipPath);
using (var z = ZipFile.OpenRead(zipPath))
{
    var names = z.Entries.Select(e => e.Name).ToList();
    Check(names.Count == 8 + (b.AllPads().Any(p => p.Smd && p.Side == 0) ? 1 : 0) + (b.AllPads().Any(p => p.Smd && p.Side == 1) ? 1 : 0) && names.Any(n => n.EndsWith(".GTL")) && names.Any(n => n.EndsWith(".DRL")), "Gerber ZIP: " + string.Join(", ", names));
    using var sr = new StreamReader(z.Entries.First(e => e.Name.EndsWith(".GTL")).Open());
    var gtl = sr.ReadToEnd();
    Check(gtl.Contains("%FSLAX46Y46*%") && gtl.TrimEnd().EndsWith("M02*"), "GTL 헤더/종료");
}

// 4b) 채널 바꾸기 추천: 245 의 A/B 가 커넥터와 거꾸로 이어져 꼬인 경우
{
    var swNl = new Netlist();
    swNl.Components.Add(new NlComponent { Ref = "U1", Value = "74HC245", Footprint = "TSSOP20", Pins = Enumerable.Range(1, 20).Select(i => i.ToString()).ToList() });
    swNl.Components.Add(new NlComponent { Ref = "J1", Value = "HDR", Footprint = "HDR1X8", Pins = Enumerable.Range(1, 8).Select(i => i.ToString()).ToList() });
    swNl.Components.Add(new NlComponent { Ref = "J2", Value = "HDR", Footprint = "HDR1X8", Pins = Enumerable.Range(1, 8).Select(i => i.ToString()).ToList() });
    for (int i = 0; i < 8; i++)
    {
        swNl.Nets.Add(new NlNet { Name = $"A{i}", Nodes = { new NlNode { Ref = "J1", Pin = (i + 1).ToString() }, new NlNode { Ref = "U1", Pin = (2 + 7 - i).ToString() } } });
        swNl.Nets.Add(new NlNet { Name = $"B{i}", Nodes = { new NlNode { Ref = "J2", Pin = (i + 1).ToString() }, new NlNode { Ref = "U1", Pin = (18 - (7 - i)).ToString() } } });
    }
    var sb = Board.Create(swNl); sb.Width = 60; sb.Height = 40;
    void At(string rf, double x, double y, int rot) { var cc = sb.Components.First(c => c.Ref == rf); cc.X = x; cc.Y = y; cc.Rot = rot; }
    At("U1", 30, 20, 0);
    var u1 = sb.Components.First(c => c.Ref == "U1");
    // 커넥터를 245 양쪽 핀 줄과 같은 방향으로 (1번 핀 = 2번 핀 쪽)
    var a0 = sb.PadWorld(0, u1.Fp.Pads.FindIndex(p => p.Name == "2")); var a7 = sb.PadWorld(0, u1.Fp.Pads.FindIndex(p => p.Name == "9"));
    foreach (var (jr, x) in new[] { ("J1", 8.0), ("J2", 52.0) })
        foreach (int rot in new[] { 0, 90, 180, 270 })
        {
            At(jr, x, 20, rot);
            var jc = sb.Components.First(c => c.Ref == jr); int ji = sb.Components.IndexOf(jc);
            var p1 = sb.PadWorld(ji, 0); var p8 = sb.PadWorld(ji, 7);
            if (Math.Sign(Math.Round(p8.Y - p1.Y, 3)) == Math.Sign(Math.Round(a7.Y - a0.Y, 3)) && Math.Abs(p8.X - p1.X) < 1e-6) break;
        }
    var sug = PinSwap.Analyze(sb);
    Check(sug.Count == 1 && sug[0].Ref == "U1" && sug[0].After < sug[0].Before - 20, $"채널 스왑: 꼬인 245 찾음 {(sug.Count > 0 ? $"{sug[0].Before:0.0}→{sug[0].After:0.0}mm" : "없음")}");
    if (sug.Count == 1)
    {
        PinSwap.Apply(sb, sug[0]);
        string NetAt(string pin) => sb.NetName(u1.PadNet[u1.Fp.Pads.FindIndex(p => p.Name == pin)]);
        Check(Enumerable.Range(0, 8).All(i => NetAt((2 + i).ToString()) == $"A{i}" && NetAt((18 - i).ToString()) == $"B{i}") && PinSwap.Analyze(sb).Count == 0
              && sb.Nets.All(n => n.Pads.Count == 2), "채널 스왑 적용: A/B 짝을 함께 옮겨 꼬임이 풀림");
        Check(PinSwap.ToCsv(sb, sug).Split('\n').Length > 8, "채널 스왑 회로도 변경 목록(CSV)");
        Check(sb.SwapLog.Count == sug[0].Changes.Count && sb.SwapLog.All(r => r.Kind == "채널"), "채널 스왑도 스왑 이력에 남음");
        // 핀 스왑: 두 핀의 넷을 맞바꾸고 이력에 남김, 프로젝트 저장/불러오기에 유지
        int pa = u1.Fp.Pads.FindIndex(p => p.Name == "2"), pb = u1.Fp.Pads.FindIndex(p => p.Name == "3");
        int ji0 = sb.Components.IndexOf(u1), na = u1.PadNet[pa], nb = u1.PadNet[pb], n0 = sb.SwapLog.Count;
        var psw = PinSwap.SwapPads(sb, ji0, pa, ji0, pb);
        var rb = Board.Deserialize(sb.Serialize());
        Check(psw != null && u1.PadNet[pa] == nb && u1.PadNet[pb] == na && sb.NetById(na)!.Pads.Any(p => p.Comp == ji0 && p.Pad == pb)
              && !sb.NetById(na)!.Pads.Any(p => p.Comp == ji0 && p.Pad == pa) && u1.PinNet["2"] == nb
              && rb.SwapLog.Count == n0 + 1 && rb.SwapLog[^1].PinA == "2" && rb.SwapLog[^1].NetB == sb.NetName(nb)
              && PinSwap.SwapPads(sb, ji0, pa, ji0, pa) == null && PinSwap.LogCsv(sb.SwapLog).Contains(",핀,U1,2,"),
              "핀 스왑: U1.2 ↔ U1.3 넷 맞바꿈, 이력 저장·불러오기 유지");
    }
    Check(PinSwap.KindOf(new Component { Value = "TLP291-4", Fp = Footprints.Make("SOP16", 16) })?.Groups[0].Length == 4
          && PinSwap.KindOf(new Component { Value = "74HCT573PW", Fp = Footprints.Make("TSSOP20", 20) }) != null
          && PinSwap.KindOf(new Component { Value = "74LVC245A", Fp = Footprints.Make("TSSOP20", 20) }) != null
          && PinSwap.KindOf(new Component { Value = "10K", Fp = Footprints.Make("R2012", 2) }) == null, "채널 스왑 대상 부품 인식 (TLP291-4, 74HCT573PW, 74LVC245A)");
}

// 4) 고정(수동) 배선이 있는 경우
var b3 = Board.Create(nl); Placer.Place(b3, true);
var r4 = b3.Components.FindIndex(c => c.Ref == "R4");
var p = b3.PadWorld(r4, 0);
// 손으로 그은 배선: 패드에서 아래/위/왼/오른쪽 중 DRC 에 걸리지 않는 방향으로 짧게 + 비아 + 꺾기
foreach (var (dx, dy) in new[] { (0.0, 4.572), (0.0, -4.572), (-4.572, 0.0), (4.572, 0.0) })
{
    double vx = p.X + dx, vy = p.Y + dy, ex = vx + (dx == 0 ? -3.048 : 0), ey = vy + (dy == 0 ? -3.048 : 0);
    b3.Tracks.Add(new Track { Net = p.Net, Layer = 0, X1 = p.X, Y1 = p.Y, X2 = vx, Y2 = vy, W = 0.3, Locked = true });
    b3.Vias.Add(new Via { Net = p.Net, X = vx, Y = vy, D = 0.8, Drill = 0.4, Locked = true });
    b3.Tracks.Add(new Track { Net = p.Net, Layer = 1, X1 = vx, Y1 = vy, X2 = ex, Y2 = ey, W = 0.3, Locked = true });
    if (Drc.Run(b3).All(e => e.Type == "unrouted")) break;
    b3.Tracks.Clear(); b3.Vias.Clear();
}
Router.RouteAll(b3);
var c3 = Connectivity.Compute(b3);
Check(c3.Done == c3.Total && Drc.Run(b3).Count == 0 && b3.Tracks.Count(t => t.Locked) == 2, $"고정 배선 포함 배선 {c3.Done}/{c3.Total}" + string.Concat(Drc.Run(b3).Take(3).Select(e => $" [{e.Type} {e.Msg}]")));

// 5) 계층 EDIF
const string H = """
(edif H (edifVersion 2 0 0) (edifLevel 0) (keywordMap (keywordLevel 0))
(library L (edifLevel 0) (technology (numberDefinition))
 (cell R (cellType GENERIC) (view NETLIST (viewType NETLIST) (interface (port (rename &1 "1") (direction INOUT)) (port (rename &2 "2") (direction INOUT)))))
 (cell SUB (cellType GENERIC) (view NETLIST (viewType NETLIST) (interface (port IN (direction INPUT)) (port OUT (direction OUTPUT)))
   (contents (instance (rename &R1 "R1") (viewRef NETLIST (cellRef R (libraryRef L))) (property PCB_FOOTPRINT (string "R0805")))
     (net IN (joined (portRef IN) (portRef &1 (instanceRef &R1))))
     (net OUT (joined (portRef OUT) (portRef &2 (instanceRef &R1)))))))
 (cell TOP (cellType GENERIC) (view NETLIST (viewType NETLIST) (interface)
   (contents (instance S1 (viewRef NETLIST (cellRef SUB (libraryRef L))))
     (instance S2 (viewRef NETLIST (cellRef SUB (libraryRef L))))
     (instance (rename &J1 "J1") (viewRef NETLIST (cellRef R (libraryRef L))) (property (rename PCB_FOOTPRINT "PCB Footprint") (string "HDR1X2")))
     (net (rename A "A%45%1") (joined (portRef &1 (instanceRef &J1)) (portRef IN (instanceRef S1))))
     (net MID (joined (portRef OUT (instanceRef S1)) (portRef IN (instanceRef S2))))
     (net B (joined (portRef OUT (instanceRef S2)) (portRef &2 (instanceRef &J1))))))))
(design TOP (cellRef TOP (libraryRef L))))
""";
var hn = Edif.Parse(H);
var nets = string.Join(" ", hn.Nets.Select(n => n.Name + "=" + string.Join(",", n.Nodes.Select(x => x.Ref + "." + x.Pin))));
Check(hn.Components.Count == 3 && nets.Contains("A-1=") && nets.Contains("S1_R1.2") && nets.Contains("S2_R1.1"), "계층 평탄화: " + nets);

// 5b) OrCAD 회로도 EDIF (cap2edi): page, R?, 중복 RefDes, 멀티섹션, 페이지 포트, Net Name, 80컬럼 줄바꿈
const string S = """
(EDIF(rename SCH "SCH")(EDIFVersion 2 0 0)(EDIFLevel 0)(library(rename LIB "LIB")(EDIFLevel 0)
(cell(rename R_1 "R_1")(cellType GENERIC)(view(rename NORMAL "Normal")(viewType SCHEMATIC)(interface(port(rename &1 "1")(designator "1"))(port(rename &2 "2")(designator "2")))))
(cell(rename OPTO "OPTO")(cellType GENERIC)(view(rename NORMAL "Normal")(viewType SCHEMATIC)(interface(port(rename A "A")(designator ""))(port(rename C "C")(designator "")))))
(cell(rename TITLE "TITLE")(cellType GENERIC)(view(rename NORMAL "Normal")(viewType GRAPHIC)(interface))))
(library(rename DES "DES")(EDIFLevel 0)(cell(rename TOP "TOP")(cellType GENERIC)(view(rename NORMAL "Normal")(viewType SCHEMATIC)(interface)(contents
(page(rename P1 "P1")
 (portImplementation(rename &3_46_3V "3.3V"))
 (instance(rename T0 "T0")(viewRef NORMAL(cellRef TITLE(libraryRef LIB))))
 (instance(rename I1 "I1")(viewRef NORMAL(cellRef R_1(libraryRef LIB)))(designator(stringDisplay "R?"))(property(rename VALUE "Value")(string "1
0K"))(property(rename PCB_32_FOOTPRINT "PCB Footprint")(string "")))
 (instance(rename I2 "I2")(viewRef NORMAL(cellRef R_1(libraryRef LIB)))(designator(stringDisplay "R5"))(property(rename VALUE "Value")(string "1K")))
 (instance(rename I3 "I3")(viewRef NORMAL(cellRef R_1(libraryRef LIB)))(designator(stringDisplay "R5"))(property(rename VALUE "Value")(string "2K")))
 (instance(rename I4 "I4")(viewRef NORMAL(cellRef OPTO(libraryRef LIB)))(designator(stringDisplay "PC1A"))(property(rename DESIGNATOR "Designator")(string "A"))
   (portInstance A(designator "1")(property(rename NET_32_NAME "Net Name")(string "SIG")))(portInstance C(designator "2")(property(rename NET_32_NAME "Net Name")(string "GND"))))
 (instance(rename I5 "I5")(viewRef NORMAL(cellRef OPTO(libraryRef LIB)))(designator(stringDisplay "PC1B"))(property(rename DESIGNATOR "Designator")(string "B"))
   (portInstance A(designator "3")(property(rename NET_32_NAME "Net Name")(string "SIG")))(portInstance C(designator "4")(property(rename NET_32_NAME "Net Name")(string "GND"))))
 (net(rename N100 "N100")(joined(portRef &1(instanceRef I1))(portRef &3_46_3V)))
 (net(rename N200 "N200")(joined(portRef &1(instanceRef I2))(portRef &1(instanceRef I3))))
 (net(rename SIG "SIG")(joined(portRef &2(instanceRef I1))(portRef A(instanceRef I4)))))
(page(rename P2 "P2")
 (portImplementation(rename &3_46_3V "3.3V"))
 (instance(rename J1 "J1")(viewRef NORMAL(cellRef R_1(libraryRef LIB)))(designator(stringDisplay "J1")))
 (net(rename N300 "N300")(joined(portRef &1(instanceRef J1))(portRef &3_46_3V)))
 (net(rename N301 "N301")(joined(portRef &2(instanceRef J1))(portRef &2(instanceRef I2)))))))))
(design TOP(cellRef TOP(libraryRef DES))))
""";
var sn = Edif.Parse(S);
string Nets(Netlist nl) => string.Join(" ", nl.Nets.OrderBy(n => n.Name).Select(n => n.Name + "=" + string.Join(",", n.Nodes.Select(x => x.Ref + "." + x.Pin).OrderBy(x => x))));
var refs = string.Join(",", sn.Components.Select(c => c.Ref).OrderBy(x => x));
var snn = Nets(sn);
Console.WriteLine("     부품: " + refs + "  넷: " + snn);
Check(refs == "J1,PC1,R5,R6,R7", "회로도 EDIF: 그래픽 제외, R?·중복 RefDes 자동 번호, 섹션 병합 (" + refs + ")");
var pc1 = sn.Components.First(c => c.Ref == "PC1");
Check(pc1.Pins.Count == 4 && Footprints.EffectivePins(pc1.Pins) == 4, "멀티섹션 PC1 핀 1~4 병합: " + string.Join(",", pc1.Pins));
Check(sn.Components.Any(c => c.Value == "10K"), "80컬럼에서 끊긴 문자열 복원 (\"1\\n0K\" → 10K)");
Check(snn.Contains("3.3V=J1.1,R6.1") || snn.Contains("3.3V=J1.1,R7.1"), "페이지 포트(3.3V)로 페이지 간 연결");
Check(snn.Contains("GND=PC1.2,PC1.4") && System.Text.RegularExpressions.Regex.IsMatch(snn, @"SIG=PC1\.1,PC1\.3,R\d\.2"), "Net Name 속성 + 페이지 넷 병합 (SIG, GND)");
var sbd = Board.Create(sn);
Check(sbd.Components.All(c => c.FpGuessed) && sbd.Components.First(c => c.Ref == "J1").FpName.StartsWith("HDR"), "빈 PCB Footprint → 추정 (" + string.Join(", ", sbd.Components.Select(c => c.Ref + ":" + c.FpName)) + ")");
int pcIdx = sbd.Components.FindIndex(c => c.Ref == "PC1");
sbd.ChangeFootprint(pcIdx, "DIP4");
var c5 = Connectivity.Compute(sbd);
Check(sbd.Components[pcIdx].FpName == "DIP4" && sbd.Nets.First(n => n.Name == "GND").Pads.Count == 2, "풋프린트 변경 후 넷 연결 유지");

// 5c) 사용자 풋프린트 라이브러리
Console.WriteLine("== 풋프린트 라이브러리");
var r2012 = FootprintLibrary.Template("칩 저항 2012");
var c2012 = FootprintLibrary.Template("세라믹 콘덴서 2012");
Check(r2012.Name == "R2012" && r2012.Pads.Count == 2 && r2012.Pads.All(q => q.Smd) && Math.Abs(r2012.Pads[1].X - r2012.Pads[0].X - 2.032) < 1e-9 && r2012.Silk.Count == 4,
      "템플릿: 칩 저항 2012 (YPC20A 거버 기준 패드 1.016×1.27mm, 중심간격 2.032mm, 사각형 실크)");
Check(c2012.Name == "C2012" && c2012.Arcs.Count == 4 && c2012.Silk.Count == 5 && c2012.Silk.Any(s => s[0] == 0 && s[2] == 0), "템플릿: 세라믹 콘덴서 2012 (둥근 외곽 + 가운데 세로선 실크)");
bool silkOffPads = new[] { r2012, c2012 }.All(f => f.Silk.All(s => f.Pads.All(q =>
    Geom.PadSegDist(new PadWorld { X = q.X, Y = q.Y, W = q.W, H = q.H, Shape = q.Shape }, s[0], s[1], s[2], s[3]) >= 0.2)));
Check(silkOffPads, "템플릿 실크가 패드에서 0.2mm 이상 떨어짐");
var myFp = FootprintLibrary.Clone(c2012);
myFp.Name = "MYCAP2012"; myFp.Pads[0].W = 1.2;
myFp.Silk.AddRange(FootprintLibrary.SilkCircle(-1.9, 0, 0.15, 8));
FootprintLibrary.UpdateCourtyard(myFp);
var libPath = Path.Combine(Path.GetTempPath(), "ypcb_selftest.ypfl");
var lib0 = new FootprintLibrary(); lib0.Put(r2012); lib0.Put(myFp); lib0.Save(libPath);
var lib1 = FootprintLibrary.Load(libPath);
Check(lib1.Items.Count == 2 && lib1.Find("mycap2012")?.Pads[0].W == 1.2 && lib1.Find("MYCAP2012")!.Silk.Count == 13, "라이브러리 저장/불러오기 왕복 (이름 대소문자 무시)");
var savedLib = FootprintLibrary.Current;
FootprintLibrary.Current = lib1;
try
{
    var fpm = Footprints.Make("MYCAP2012", 2);
    fpm.Pads[0].W = 9;   // 사본이어야 함
    Check(lib1.Find("MYCAP2012")!.Pads[0].W == 1.2 && Footprints.Make("MyCap2012", 2).Silk.Count == 13, "Footprints.Make 가 라이브러리 풋프린트의 사본을 돌려줌");
    var lb = Board.Create(nl);
    int ci1 = lb.Components.FindIndex(c => c.Fp.Pads.Count == 2);
    var oldNets = lb.Components[ci1].PadNet.OrderBy(x => x).ToArray();
    lb.ChangeFootprint(ci1, "MYCAP2012");
    Check(lb.Components[ci1].Fp.Silk.Count == 13 && lb.Components[ci1].PadNet.OrderBy(x => x).SequenceEqual(oldNets), "부품에 라이브러리 풋프린트 적용 후 넷 유지");
    var lb2 = Board.Deserialize(lb.Serialize());
    Check(lb2.Components[ci1].Fp.Name == "MYCAP2012" && lb2.Components[ci1].Fp.Silk.Count == 13, "프로젝트 파일에 풋프린트 모양이 함께 저장됨");
}
finally { FootprintLibrary.Current = savedLib; }
// 외부 라이브러리: 내 라이브러리에 없는 이름만 외부에서, 같은 이름은 내 것이 우선
{
    var extPath = Path.Combine(Path.GetTempPath(), "ypcb_selftest_ext.ypfl");
    var ext = new FootprintLibrary(); var ef = FootprintLibrary.Clone(myFp); ef.Name = "EXTONLY"; ext.Put(ef);
    var shadow = FootprintLibrary.Clone(myFp); shadow.Pads[0].W = 3.3; ext.Put(shadow); ext.Save(extPath);
    var mine = FootprintLibrary.Load(libPath);
    mine.LoadExternals(new[] { extPath, extPath + ".none" });
    Check(mine.Find("extonly") != null && mine.FindOwn("EXTONLY") == null && mine.Find("MYCAP2012")!.Pads[0].W == 1.2 && mine.AllItems().Count() == 3,
        "외부 라이브러리: 없는 이름만 외부에서 찾고 같은 이름은 내 것 우선");
    int merged = mine.MergeMissing(ext);
    Check(merged == 1 && mine.FindOwn("EXTONLY") != null && mine.FindOwn("MYCAP2012")!.Pads[0].W == 1.2, "MergeMissing: 없는 것만 더함");
    var stdLib = new FootprintLibrary(); stdLib.AddStandard();
    var changed = FootprintLibrary.Clone(stdLib.Items[0]); changed.Pads[0].W += 0.1;
    Check(stdLib.Items.All(FootprintLibrary.IsStandard) && !FootprintLibrary.IsStandard(changed) && !FootprintLibrary.IsStandard(myFp), "기본 풋프린트 / 직접 만든 것 구분");
}
var sorted = new[] { "R10", "C2", "R2", "R1", "U10", "U9", "C10" }.OrderBy(x => x, Comparer<string>.Create(NaturalCompare.Compare)).ToArray();
Check(string.Join(",", sorted) == "C2,C10,R1,R2,R10,U9,U10", "RefDes 자연 정렬: " + string.Join(",", sorted));

// 5d) 도면 치수 → 풋프린트 (IPC-7351), 기본 풋프린트, 원호/라운드 사각형
Console.WriteLine("== 도면 치수 풋프린트");
var std = FootprintGen.Standard();
Check(std.Count >= 60 && new[] { "SOIC8", "TSSOP20", "LQFP64", "LQFP100", "QFN32", "DIP8", "R2012", "C0805", "SOT23", "HDR1X4" }.All(n => std.Any(f => f.Name == n)),
      $"기본 풋프린트 {std.Count}개 (SOIC/TSSOP/LQFP/QFN/DIP/칩/SOT/헤더)");
double RectGap(PadDef a, PadDef b) => Math.Max(Math.Abs(a.X - b.X) - (a.W + b.W) / 2, Math.Abs(a.Y - b.Y) - (a.H + b.H) / 2);
var tight = std.Where(f => f.Pads.Count > 1).Select(f => (f.Name, gap: f.Pads.SelectMany((a, i) => f.Pads.Skip(i + 1).Where(b => (a.X != b.X || a.Y != b.Y) && !(a.Drill > 0 && a.W == a.Drill) && !(b.Drill > 0 && b.W == b.Drill)).Select(b => RectGap(a, b))).DefaultIfEmpty(9).Min()))   // 같은 자리 패드(USB-C A1/B12 등)는 일부러 겹침
               .Where(t => t.gap < 0.199).ToList();
Check(tight.Count == 0, "기본 풋프린트 패드 사이 0.2mm 이상 " + string.Join(", ", tight.Select(t => $"{t.Name}:{t.gap:0.###}")));
var silkHit = std.Where(f => f.SilkLines().Any(s => f.Pads.Any(q =>
    Geom.PadSegDist(new PadWorld { X = q.X, Y = q.Y, W = q.W, H = q.H, Shape = q.Shape }, s[0], s[1], s[2], s[3]) < 0.15))).Select(f => f.Name).ToList();
Check(silkHit.Count == 0, "기본 풋프린트 실크가 패드에 닿지 않음 " + string.Join(", ", silkHit));
var so8 = std.First(f => f.Name == "SOIC8");
Check(Math.Abs(so8.Pads[0].W - 1.778) < 0.01 && Math.Abs(so8.Pads[0].H - 0.762) < 0.01 && Math.Abs(so8.Pads[4].X - so8.Pads[0].X - 6.096) < 0.01 && so8.Pads[0].Y < so8.Pads[3].Y && so8.Pads[4].X > 0 && so8.Pads[4].Y > 0,
      $"SOIC8 랜드 = YPC20A 거버 (1.778×0.762, 간격 6.096): {so8.Pads[0].W}×{so8.Pads[0].H}, {so8.Pads[4].X - so8.Pads[0].X:0.##}, 1번 왼쪽 위·5번 오른쪽 아래");
var lq = std.First(f => f.Name == "LQFP64");
Check(lq.Pads.Count == 64 && lq.Pads[0].X < 0 && lq.Pads[0].Y < 0 && lq.Pads[16].Y > 0 && lq.Pads[32].X > 0 && lq.Pads[48].Y < 0 && Math.Abs(lq.Pads[1].Y - lq.Pads[0].Y - 0.5) < 1e-9,
      "LQFP64: 64패드, 0.5mm, 1번 왼쪽 위에서 반시계");
var qw = new List<string>();
var qfn = FootprintGen.Build(new PackageSpec(PkgFamily.Qfn, "MYQFN", ("N", 20), ("Ns", 5), ("e", 0.5), ("D", 4), ("E", 4), ("b", 0.25), ("Lp", 0.4), ("D2", 2.6), ("E2", 2.6)), qw);
Check(qfn.Pads.Count == 21 && qfn.Pads[20].Name == "21" && qfn.Pads[20].W == 2.6 && qw.Any(w => w.Contains("21")), "QFN 노출 패드 = 21번 패드, 안내 문구");
var dfn = FootprintGen.Build(new PackageSpec(PkgFamily.Qfn, "DFN8", ("N", 8), ("Ns", 4), ("e", 0.5), ("D", 2), ("E", 2), ("b", 0.25), ("Lp", 0.35), ("D2", 0), ("E2", 0)));
Check(dfn.Pads.Count == 8 && dfn.Pads.Take(4).All(q => q.X < 0) && dfn.Pads.Skip(4).All(q => q.X > 0), "DFN8 (두 변만)");
var badW = new List<string>();
FootprintGen.Build(new PackageSpec(PkgFamily.Soic, "BAD", ("N", 7), ("e", 1.27), ("E", 6), ("Lp", 0.8)), badW);
Check(badW.Count > 0, "잘못된 치수 경고: " + string.Join("; ", badW));
var (rl, ra) = FootprintLibrary.SilkRoundRect(-2, -1, 2, 1, 0.5);
var rr = new Footprint { Silk = rl, Arcs = ra };
var rpts = rr.SilkLines().SelectMany(s => new[] { (s[0], s[1]), (s[2], s[3]) }).ToList();
Check(rl.Count == 4 && ra.Count == 4 && rpts.All(p => Math.Abs(p.Item1) <= 2 + 1e-9 && Math.Abs(p.Item2) <= 1 + 1e-9) && rpts.Any(p => Math.Abs(p.Item1 - 2) < 1e-6 && Math.Abs(p.Item2) <= 0.5 + 1e-9),
      "라운드 사각형 = 직선 4 + 모서리 원호 4, 외곽 안쪽");
var arcFp = FootprintLibrary.Clone(so8); arcFp.Name = "ARCTEST"; arcFp.Arcs.Add(new[] { 1.0, 2.0, 0.5, 90, -180 });
var alib = new FootprintLibrary(); alib.Put(arcFp);
var alib2 = FootprintLibrary.Deserialize(alib.Serialize());
Check(alib2.Find("ARCTEST")!.Arcs.Count == arcFp.Arcs.Count && alib2.Find("ARCTEST")!.Arcs[^1][4] == -180, "원호 저장/불러오기 (음수 각 = 반시계)");
var oldJson = "{\"Format\":\"yPCBArtwork-footprints\",\"Version\":1,\"Footprints\":[{\"Name\":\"OLD\",\"Pads\":[{\"Name\":\"1\",\"X\":0,\"Y\":0,\"W\":1,\"H\":1,\"Drill\":0,\"Shape\":\"Rect\",\"Smd\":true}],\"Silk\":[]}]}";
Check(FootprintLibrary.Deserialize(oldJson).Find("OLD")!.Arcs.Count == 0, "원호 없는 예전 라이브러리 파일 읽기");
// 기본 라이브러리를 켠 상태에서 샘플/스트레스 배선 (패드 모양이 바뀌어도 DRC 0)
var keepLib = FootprintLibrary.Current;
FootprintLibrary.Current = new FootprintLibrary(); FootprintLibrary.Current.AddStandard();
try
{
    var sbL = Board.Create(nl);
    Check(sbL.Components.First(c => c.FpName == "SOIC14").Fp.Pads[0].W == std.First(f => f.Name == "SOIC14").Pads[0].W, "EDIF 의 SOIC14 가 기본 라이브러리 풋프린트로 생성됨");
    Placer.Place(sbL, true); Router.RouteAll(sbL);
    var scL = Connectivity.Compute(sbL);
    Check(scL.Done == scL.Total && Drc.Run(sbL).Count == 0, $"기본 라이브러리로 샘플 배선 {scL.Done}/{scL.Total}, DRC 0");
    var stL = Board.Create(StressNetlist(7)); Placer.Place(stL, true); Router.RouteAll(stL, null, 1);
    var sdL = Drc.Run(stL).Where(e => e.Type != "unrouted").ToList();
    var ccL = Connectivity.Compute(stL);
    Check(sdL.Count == 0, $"기본 라이브러리로 스트레스 배선 {ccL.Done}/{ccL.Total}, DRC 클리어런스 {sdL.Count} " + string.Join("; ", sdL.Take(3)));
    Check(Footprints.Guess("U1", "MCU", 48) == "LQFP48", "핀 48개 IC 추정 → 라이브러리 LQFP48");
    var ech = FootprintLibrary.Current.Find("ECH350V-03");
    Check(ech != null && ech.Pads.Count == 3 && Math.Abs(ech.Pads[1].X - ech.Pads[0].X - 3.5) < 1e-9 && ech.Pads.All(p => !p.Smd && p.Drill > 1.3)
          && Math.Abs(ech.Courtyard.X2 - ech.Courtyard.X1 - (3.5 * 2 + 4.3 + 1.0)) < 1e-6, "ECH350V-03: 3핀, 3.5mm 피치, 몸체 3.5(P-1)+4.3");
    Check(Enumerable.Range(2, 7).All(n => FootprintLibrary.Current.Find($"ECH350V-{n:00}")?.Pads.Count == n), "ECH350V-02 ~ 08");
    var smw = FootprintLibrary.Current.Find("SMW250-04");
    Check(Enumerable.Range(2, 7).All(n => FootprintLibrary.Current.Find($"SMW250-{n:00}")?.Pads.Count == n) && smw != null && Math.Abs(smw.Pads[3].X - smw.Pads[0].X - 7.5) < 1e-6, "SMW250-02 ~ 08: 2.5mm 피치");
    var abm = Footprints.Make("ABM3-8.000MHZ-D2Y-T", 2);
    Check(abm.Pads.Count == 2 && abm.Pads.All(q => q.Smd) && Math.Abs(abm.Pads[1].X - abm.Pads[0].X - 4.7) < 1e-6 && Footprints.Guess("Y1", "ABM3-8.000MHZ-D2Y-T", 2).StartsWith("ABM3"), "ABM3-8.000MHZ-D2Y-T: 2패드 4.7mm 간격 (YPC20A 거버)");
    var lqh = Footprints.Make("LQH3NPN2R2MJ0", 2);
    Check(lqh.Pads.Count == 2 && lqh.Pads.All(q => q.Smd && q.W == 1.4 && q.H == 3.0) && Math.Abs(lqh.Pads[1].X - lqh.Pads[0].X - 2.2) < 1e-6
          && Footprints.Guess("L1", "LQH3NPN2R2MJ0", 2).StartsWith("LQH3NP"), "LQH3NPN2R2MJ0: 2패드 1.4×3.0, 중심 2.2mm");
    var ec = FootprintLibrary.Current.Find("6.3PI");
    Check(ec != null && Math.Abs(ec.Pads[1].X - ec.Pads[0].X - 5.842) < 1e-9 && ec.Pads[0].H == 1.778
          && new[] { "4PI", "5PI", "8PI", "10PI" }.All(n => FootprintLibrary.Current.Find(n) != null), "전해콘덴서 4/5/6.3/8/10파이 (6.3: YPC20A 거버 패드 4.064×1.778, 간격 5.842)");
    Check(new[] { "TT3216", "TT3528", "TT6032", "TT7343", "TT7361" }.All(n => FootprintLibrary.Current.Find(n)?.Pads.Count == 2)
          && Math.Abs(FootprintLibrary.Current.Find("TT3528")!.Pads[0].H - 3.048) < 1e-9, "탄탈 3216/3528/6032/7343/7361 (3528 = DUTCHCOFFEE 거버 패드 폭 3.048)");
    Check(Footprints.Guess("C12", "2.2uF/TT/C3216", 2) == "TT3216" && Footprints.Guess("C37", "10uF/10V/TT/3216", 2) == "TT3216"
          && Footprints.Guess("C1", "10uF/C3216", 2) == "C3216", "Value 의 TT/C3216 → 탄탈 TT3216 (TT 없으면 칩 C3216)");
    var usbc = FootprintLibrary.Current.Find("USBC_16P");
    Check(usbc != null && usbc.Pads.Count == 22 && usbc.Pads.Count(p => p.Smd) == 16 && Footprints.Guess("CN1", "USBC_16P", 16) == "USBC_16P"
          && usbc.Pads.First(p => p.Name == "8").X == -0.25 && usbc.Pads.First(p => p.Name == "10").X == 0.75, "USB-C 16핀 (HRO TYPE-C-31-M-12): SMD 16 + 쉴드 슬롯 4 + 고정홀 2, A6=-0.25 / B6=0.75");
    Check(Enumerable.Range(2, 4).All(n => FootprintLibrary.Current.Find($"5EHDVC-{n:00}P")?.Pads.Count == n) && Footprints.Guess("J22", "5EHDVC(2P)", 2) == "5EHDVC-02P"
          && Footprints.Guess("J1", "ECH350V(3P)", 3) == "ECH350V-03", "5EHDVC-02P~05P, Value '5EHDVC(2P)' / 'ECH350V(3P)' → 라이브러리");
    {
        var unl = new Netlist();
        unl.Components.Add(new NlComponent { Ref = "CN1", Value = "USBC_16P", Footprint = "", Pins = Enumerable.Range(1, 16).Select(i => i.ToString()).ToList() });
        unl.Components.Add(new NlComponent { Ref = "R1", Value = "5.1K", Footprint = "", Pins = new() { "1", "2" } });
        unl.Nets.Add(new NlNet { Name = "GND", Nodes = new() { new() { Ref = "CN1", Pin = "1" }, new() { Ref = "CN1", Pin = "2" }, new() { Ref = "CN1", Pin = "15" }, new() { Ref = "CN1", Pin = "16" }, new() { Ref = "R1", Pin = "2" } } });
        unl.Nets.Add(new NlNet { Name = "CC1", Nodes = new() { new() { Ref = "CN1", Pin = "6" }, new() { Ref = "R1", Pin = "1" } } });
        var ub = Board.Create(unl); Placer.Place(ub, true);
        var gf = Gerber.ExportAll(ub);
        var drl = gf.First(k => k.Key.EndsWith(".DRL") && !k.Key.Contains("NPTH")).Value;
        var npth = gf.FirstOrDefault(k => k.Key.EndsWith("-NPTH.DRL")).Value ?? "";
        Check(ub.Components[0].FpName == "USBC_16P" && drl.Split('\n').Count(l => l.Contains("G85")) == 4 && npth.Contains("T1C0.650") && npth.Split('\n').Count(l => l.StartsWith("X")) == 2,
              "USB-C Gerber: 쉴드 슬롯 4개(G85), 비도금 Ø0.65 구멍 2개는 -NPTH.DRL");
        var ud = Drc.Run(ub).Where(e => e.Type != "unrouted").ToList();
        Check(ud.Count == 0, "USB-C 부품 DRC (같은 넷 겹친 패드 허용) " + string.Join("; ", ud.Take(3)));
    }
    Check(Footprints.Guess("C29", "E/C 100uF/10V/6.3pi", 2) == "6.3PI" && Footprints.Guess("J9", "ECH350V-03", 3) == "ECH350V-03", "Value 의 6.3pi / ECH350V-03 → 라이브러리 풋프린트");
}
finally { FootprintLibrary.Current = keepLib; }

Check(Footprints.ToMetric("C0805") == "C2012" && Footprints.ToMetric("R1206") == "R3216" && Footprints.ToMetric("LED0805") == "LED2012" && Footprints.ToMetric("SOIC8") == "SOIC8"
      && Footprints.Guess("C1", "0.1uF", 2) == "C2012" && Footprints.Guess("R1", "10K", 2) == "R2012", "칩 이름 mm 표기 (C0805 → C2012), 추정도 mm 이름");

// 5h) 회로도 다시 읽기 (배치 유지): C4.1 을 CTRL → VCC 로 옮긴 회로도, N1 은 이름만 바뀜
{
    var ob = Board.Create(Edif.Parse(Samples.BlinkerEdf()));
    Placer.Place(ob, true);
    ob.Components.First(c => c.Ref == "J1").Locked = true;
    int ledA = ob.Nets.First(n => n.Name == "LED_A").Id, ctrl = ob.Nets.First(n => n.Name == "CTRL").Id;
    ob.Tracks.Add(new Track { Net = ledA, X1 = 1, Y1 = 1, X2 = 2, Y2 = 1, W = 0.25 });
    ob.Tracks.Add(new Track { Net = ctrl, X1 = 1, Y1 = 2, X2 = 2, Y2 = 2, W = 0.25 });
    var nl2 = Edif.Parse(Samples.BlinkerEdf());
    var cn = nl2.Nets.First(n => n.Name == "CTRL"); var node = cn.Nodes.First(x => x.Ref == "C4");
    cn.Nodes.Remove(node); nl2.Nets.First(n => n.Name == "VCC").Nodes.Add(node);
    nl2.Nets.First(n => n.Name == "N1").Name = "N1X";
    var ur = NetlistUpdate.Apply(ob, nl2);
    var nb = ur.Board;
    bool posKept = ob.Components.All(c => nb.Components.First(x => x.Ref == c.Ref) is var d && d.X == c.X && d.Y == c.Y && d.Rot == c.Rot && d.Locked == c.Locked);
    var vcc = ur.Changes.FirstOrDefault(c => c.NewName == "VCC"); var ct = ur.Changes.FirstOrDefault(c => c.NewName == "CTRL");
    Check(posKept && ur.Changes.Count == 2 && vcc != null && vcc.Added.SequenceEqual(new[] { "C4.1" }) && ct != null && ct.Removed.SequenceEqual(new[] { "C4.1" })
          && nb.Tracks.Count == 1 && nb.NetName(nb.Tracks[0].Net) == "LED_A" && ur.KeptTracks == 1 && ur.RemovedTracks == 1 && ur.Renamed == 1
          && ur.AddedParts.Count == 0 && ur.RemovedParts.Count == 0,
          $"회로도 다시 읽기: 배치 유지, 바뀐 넷 2개(C4.1 CTRL→VCC), 그대로인 넷 배선 유지 ({string.Join(" / ", ur.Changes)})");
    var c4p = nb.Components.First(c => c.Ref == "C4");
    int pi1 = c4p.Fp.Pads.FindIndex(p => PinSwap.PinOfPad(c4p, c4p.Fp.Pads.IndexOf(p)) == "1");
    var rsn = PinSwap.SetNet(nb, nb.Components.IndexOf(c4p), pi1, nb.Nets.First(n => n.Name == "CTRL").Id);
    Check(rsn != null && nb.NetName(c4p.PadNet[pi1]) == "CTRL" && nb.SwapLog[^1].Kind == "넷" && nb.SwapLog[^1].NetA == "VCC"
          && nb.Nets.First(n => n.Name == "VCC").Pads.All(p => !(p.Comp == nb.Components.IndexOf(c4p) && p.Pad == pi1)), "핀 넷 바꾸기: C4.1 VCC → CTRL, 이력 남음");
}

// 5i) 수동배선 보조: 두 핀 사이만 자동배선, 트랙 끌어서 고치기
{
    var mb = Board.Create(Edif.Parse(Samples.BlinkerEdf()));
    Placer.Place(mb, true);
    var vcc = mb.NetById(mb.Nets.First(n => n.Name == "VCC").Id)!;
    var (a, c) = (vcc.Pads[0], vcc.Pads[1]);
    var ar = ManualRoute.AutoConnect(mb, a.Comp, a.Pad, c.Comp, c.Pad);
    var third = vcc.Pads[2];
    Check(ar.ok && ManualRoute.Connected(mb, vcc.Id, a.Comp, a.Pad, c.Comp, c.Pad) && !ManualRoute.Connected(mb, vcc.Id, a.Comp, a.Pad, third.Comp, third.Pad)
          && mb.Tracks.All(t => t.Locked && t.Net == vcc.Id) && !ManualRoute.AutoConnect(mb, a.Comp, a.Pad, c.Comp, c.Pad).ok
          && Drc.Run(mb).Count(e => e.Type is "clearance" or "edge") == 0,
          $"수동배선 A: VCC 두 핀만 자동 연결 (트랙 {ar.tracks}, 비아 {ar.vias}), 나머지 VCC 핀은 그대로, 다시 하면 '이미 연결'");
    // 끌기: 두 선분이 이어진 점을 옮기면 둘 다 따라감
    var t1 = new Track { Net = 1, Layer = 0, X1 = 10, Y1 = 10, X2 = 20, Y2 = 10, W = 0.25 };
    var t2 = new Track { Net = 1, Layer = 0, X1 = 20, Y1 = 10, X2 = 20, Y2 = 20, W = 0.25 };
    var db = new Board(); db.Tracks.Add(t1); db.Tracks.Add(t2);
    var dg = ManualRoute.BeginDrag(db, t1, 19.9, 10, 0.5);
    ManualRoute.DragTo(dg, 1.27, 0); ManualRoute.EndDrag(db, dg);
    var dg2 = ManualRoute.BeginDrag(db, t2, 21.27, 15, 0.5);
    ManualRoute.DragTo(dg2, 2, 0); ManualRoute.EndDrag(db, dg2);
    bool Near(double u, double v) => Math.Abs(u - v) < 1e-9;
    Check(Near(t1.X2, 23.27) && Near(t2.X1, 23.27) && Near(t2.X2, 22) && t1.X1 == 10 && t2.Y2 == 20, "트랙 끌기: 끝점 이동·선분 이동 때 이어진 선분이 따라감");
}

// 5f) 수동 위치(고정) 부품은 자동배치가 옮기지 않고 피함
{
    var fb = Board.Create(Edif.Parse(Samples.BlinkerEdf()));
    Placer.Place(fb, true);
    var fc = fb.Components[0];
    fc.Locked = true; fc.X = 6; fc.Y = 6; fc.Rot = 90;
    Placer.Place(fb, true);
    var fr = Board.Courtyard(fc);
    bool clear = fb.Components.Where(c => c != fc).All(c => { var r = Board.Courtyard(c); return r.X1 >= fr.X2 || r.X2 <= fr.X1 || r.Y1 >= fr.Y2 || r.Y2 <= fr.Y1; });
    Check(fc.X == 6 && fc.Y == 6 && fc.Rot == 90 && clear, "수동 위치 부품은 자동배치 후에도 자리·각도 그대로, 다른 부품이 겹치지 않음");
    fc.X = 400; fc.Y = 300;
    Placer.Place(fb, true);
    Check(fb.Width >= 400 && fb.Height >= 300, $"보드 밖의 수동 위치 부품을 포함하도록 보드 크기 자동 ({fb.Width}×{fb.Height})");
}

// 5g) 정밀 배치 + 후보 비교: 겹침 없음, 수동 위치 그대로, 넷 길이가 빠른 배치보다 길지 않음
Console.WriteLine("\n[5g] 정밀 배치 + 후보 비교");
{
    double Hpwl(Board bb) => bb.Nets.Where(n => !bb.IsPowerNet(n) && n.Pads.Count >= 2).Sum(n =>
    {
        var ps = n.Pads.Select(p => bb.PadWorld(p.Comp, p.Pad)).ToList();
        return ps.Max(p => p.X) - ps.Min(p => p.X) + ps.Max(p => p.Y) - ps.Min(p => p.Y);
    });
    var qb = Board.Create(StressNetlist(7));
    Placer.Place(qb, true);
    var fixC = qb.Components[0]; fixC.Locked = true;
    double fx = fixC.X, fy = fixC.Y; int frot = fixC.Rot;
    Placer.Place(qb, false);
    double h0 = Hpwl(qb);
    var msgs = new List<string>();
    Placer.EffortOverride = 2; Placer.TrialsOverride = 2;
    sw.Restart();
    try { Placer.Place(qb, false, 2, m => msgs.Add(m)); }
    finally { Placer.EffortOverride = 0; Placer.TrialsOverride = null; }
    long am = sw.ElapsedMilliseconds;
    double h1 = Hpwl(qb);
    var rs = qb.Components.Select(Board.Courtyard).ToList();
    int ov = 0;
    for (int i = 0; i < rs.Count; i++) for (int j = i + 1; j < rs.Count; j++)
        if (rs[i].X1 < rs[j].X2 && rs[j].X1 < rs[i].X2 && rs[i].Y1 < rs[j].Y2 && rs[j].Y1 < rs[i].Y2) ov++;
    bool inside = rs.All(r => r.X1 >= 0 && r.Y1 >= 0 && r.X2 <= qb.Width && r.Y2 <= qb.Height);
    Console.WriteLine($"     넷 길이 {h0:0} → {h1:0} mm, {am}ms, " + msgs.LastOrDefault());
    Check(ov == 0 && inside, $"정밀 배치 후 겹침 {ov}개, 보드 안 {inside}");
    Check(fixC.X == fx && fixC.Y == fy && fixC.Rot == frot, "정밀 배치도 수동 위치 부품은 그대로");
    Check(h1 <= h0 * 1.05, $"정밀 배치 넷 길이가 빠른 배치보다 길지 않음 ({h0:0} → {h1:0})");
    Check(msgs.Any(m => m.StartsWith("후보 2/2")) && msgs.Any(m => m.StartsWith("배치 끝")), "후보 2개를 시험 배선으로 비교");
    var cts = new CancellationTokenSource(300);
    Placer.EffortOverride = 30; Placer.TrialsOverride = 3;
    sw.Restart();
    try { Placer.Place(qb, false, 2, null, cts.Token); }
    finally { Placer.EffortOverride = 0; Placer.TrialsOverride = null; }
    Check(sw.ElapsedMilliseconds < 8000, $"중지하면 곧 끝남 ({sw.ElapsedMilliseconds}ms)");
}

// 5e) .EDN(값 없음) + .EDF(RefDes 낡음) 합치기
Console.WriteLine("\n[5e] EDN + EDF 합치기");
{
    var src = Edif.Parse(Samples.BlinkerEdf());
    var edn = Edif.Parse(Samples.BlinkerEdf());
    Check(!EdifMerge.LacksValues(edn), "EDF 는 값이 있음");
    var rename = edn.Components.Select((c, i) => (c.Ref, New: "Z" + (i + 1))).ToDictionary(x => x.Ref, x => x.New);
    foreach (var c in edn.Components) { c.Ref = rename[c.Ref]; c.Value = c.Cell; c.Footprint = ""; }
    foreach (var n in edn.Nets) foreach (var nd in n.Nodes) nd.Ref = rename.GetValueOrDefault(nd.Ref, nd.Ref);
    Check(EdifMerge.LacksValues(edn), "값·풋프린트 없는 넷리스트 감지");
    var mr = EdifMerge.Merge(edn, src);
    var srcByNew = src.Components.ToDictionary(c => rename[c.Ref]);
    int ok = edn.Components.Count(c => c.Value == srcByNew[c.Ref].Value && c.Footprint == srcByNew[c.Ref].Footprint);
    Check(ok == edn.Components.Count, $"RefDes 가 달라도 연결로 값·풋프린트 복원 {ok}/{edn.Components.Count} (연결 {mr.ByNets}, 못 찾음 {mr.Unmatched})");
}

// 5j) 거버에서 배치 가져오기: 배치·배선한 보드를 거버로 내보낸 뒤, 배치 안 한 보드에 다시 읽어 같은 자리에 같은 넷이 오는지
{
    var ob = Board.Create(Edif.Parse(Samples.BlinkerEdf()));
    Placer.Place(ob, true); Router.RouteAll(ob, null, 1);
    var gf = Gerber.ExportAll(ob);
    var dir = Path.Combine(Path.GetTempPath(), "ypcb-gerber-test"); Directory.CreateDirectory(dir);
    foreach (var (k, v) in gf) File.WriteAllText(Path.Combine(dir, k), v);
    var files = GerberImport.Guess(Directory.GetFiles(dir));
    var nb0 = Board.Create(Edif.Parse(Samples.BlinkerEdf()));
    var gr = GerberImport.Run(nb0, files, null, default, 1);
    // 패드마다: 새 보드에서 그 자리의 넷 == 원래 보드에서 그 자리의 넷
    var oldAt = ob.AllPads().ToList();
    int same = 0, tot = 0;
    foreach (var gpw in gr.Board.AllPads().Where(x => x.Comp.Locked))
    {
        tot++;
        var q = oldAt.FirstOrDefault(o => Math.Abs(o.X - gpw.X) < 0.05 && Math.Abs(o.Y - gpw.Y) < 0.05);
        if (q != null && ob.NetName(q.Net) == gr.Board.NetName(gpw.Net)) same++;
    }
    Check(files.TopCopper != "" && files.TopMask != "" && files.Outline != "" && Math.Abs(gr.Width - ob.Width) < 0.01 && Math.Abs(gr.Height - ob.Height) < 0.01
          && gr.Placed >= ob.Components.Count - 1 && tot > 0 && same == tot,
          $"거버에서 배치 가져오기: 외곽 {gr.Width}x{gr.Height}, 배치 {gr.Placed}/{ob.Components.Count}, 같은 자리 같은 넷 패드 {same}/{tot}");
}

// 5k) 전각 숫자 입력 (한글 입력기 전각 모드)
{
    bool wa = TextNorm.TryNum("\uFF11\uFF12\uFF0E\uFF15", out var v1) && v1 == 12.5;          // １２．５
    bool wb = TextNorm.TryNum("\uFF0D\uFF10\uFF0E\uFF12", out var v2) && v2 == -0.2;         // －０．２
    bool wc = TextNorm.Ascii("\uFF27\uFF2E\uFF24\uFF1A\uFF22") == "GND:B" && TextNorm.Ascii("가나 0.3") == "가나 0.3";
    Check(wa && wb && wc, "전각 숫자·글자를 ASCII 로 바꿔 읽기 (１２．５ → 12.5, ＧＮＤ：Ｂ → GND:B)");
}

// 6) 스트레스 (무작위 넷 연결 최악 조건)
foreach (int seed in quick ? new[] { 7 } : new[] { 7, 11 })
{
    Console.WriteLine($"== 스트레스 seed {seed}");
    var sb = Board.Create(StressNetlist(seed));
    sw.Restart(); Placer.Place(sb, true); long pm = sw.ElapsedMilliseconds;
    sw.Restart(); Router.RouteAll(sb, null, quick ? 1 : null); long rm = sw.ElapsedMilliseconds;
    var sc = Connectivity.Compute(sb);
    var sd = Drc.Run(sb).Where(e => e.Type != "unrouted").ToList();
    Console.WriteLine($"     보드 {sb.Width}x{sb.Height}, 배치 {pm}ms, 배선 {rm}ms, 연결 {sc.Done}/{sc.Total} ({100.0 * sc.Done / sc.Total:F1}%), 트랙 {sb.Tracks.Count}, 비아 {sb.Vias.Count}");
    Check(sd.Count == 0, "스트레스 DRC 클리어런스 오류 " + sd.Count + " " + string.Join("; ", sd.Take(3)));
}

// 5l) 모서리 고정홀: 네 귀퉁이 비도금, 거버 NPTH 드릴, 저장·회로도 다시 읽기 뒤에도 유지, 자동배치가 피해 감
{
    var hb = Board.Create(Edif.Parse(Samples.BlinkerEdf()));
    hb.Width = 40; hb.Height = 30;
    var hrefs = MountingHoles.Place(hb, new MountingHoles.Options { Drill = 3.2, Margin = 4, Keep = 6.5 });
    var hc = hb.Components.Where(MountingHoles.IsHole).ToList();
    bool corners = hc.Count == 4 && hc.Any(c => c.X == 4 && c.Y == 4) && hc.Any(c => c.X == 36 && c.Y == 26) && hc.All(c => c.Locked && c.PadNet.All(n => n == 0));
    var hfiles = Gerber.ExportAll(hb);
    var npth = hfiles.FirstOrDefault(kv => kv.Key.Contains("NPTH")).Value ?? "";
    int npthHits = npth.Split('\n').Count(l => l.StartsWith("X"));
    Check(corners && hrefs.SequenceEqual(new[] { "H1", "H2", "H3", "H4" }) && npthHits >= 4, $"고정홀 4개 (H1~H4, 잠김, 넷 없음), NPTH 드릴 {npthHits}개");
    Placer.Place(hb, true);
    bool clear = hb.Components.Where(c => !MountingHoles.IsHole(c)).All(c =>
    {
        var r = Board.Courtyard(c);
        return hc.All(h => Math.Max(r.X1 - h.X, Math.Max(h.X - r.X2, Math.Max(r.Y1 - h.Y, h.Y - r.Y2))) > 3.25 - 0.3);
    });
    var hb2 = Board.Deserialize(hb.Serialize());
    var ur2 = NetlistUpdate.Apply(hb2, Edif.Parse(Samples.BlinkerEdf()));
    var kept = ur2.Board.Components.Where(MountingHoles.IsHole).ToList();
    Check(clear && kept.Count == 4 && ur2.RemovedParts.Count == 0 && kept.All(c => c.Locked) && kept.First(c => c.Ref == "H4").X == 36, "자동배치가 구멍을 피함, 저장·회로도 다시 읽기 뒤에도 구멍 유지");
    var pl = MountingHoles.Place(hb, new MountingHoles.Options { Drill = 2.7, Margin = 3, Plated = true, Pad = 5, TR = false });
    var pc = hb.Components.Where(MountingHoles.IsHole).ToList();
    Check(pc.Count == 3 && pc.All(c => c.Fp.Pads[0].W == 5 && c.Fp.Pads[0].Drill == 2.7) && !Gerber.IsNpth(hb.PadWorld(hb.Components.IndexOf(pc[0]), 0)) && MountingHoles.Remove(hb) == 3 && !hb.Components.Any(MountingHoles.IsHole),
          "고정홀 다시 넣기(도금 Ø2.7, 3곳), 지우기");
}

// 5m) 1번 핀 격자 맞춤: SOIC8(1.27 피치) 중심은 격자 밖, 1번 핀은 격자 위. 회전해도 1번 핀 기준
{
    var sb = Board.Create(Edif.Parse(Samples.BlinkerEdf()));
    int si = sb.Components.FindIndex(c => c.Fp.Pads.Count >= 8 && c.Fp.Pads.Any(p => p.Smd));
    if (si < 0) { sb.Components[0].Fp = Footprints.Make("SOIC8", 8); sb.Components[0].PadNet = new int[8]; si = 0; }
    var sc = sb.Components[si];
    bool OnGrid(double v, double st) => Math.Abs(v / st - Math.Round(v / st)) < 1e-6;
    bool allOk = true; string why = "";
    foreach (int rot in new[] { 0, 90, 180, 270 })
    {
        sc.Rot = rot;
        (sc.X, sc.Y) = sb.SnapPin1(si, 20.3, 15.1, 1.27);
        var p1 = sb.PadWorld(si, Board.Pin1Index(sc));
        if (!OnGrid(p1.X, 1.27) || !OnGrid(p1.Y, 1.27) || Math.Abs(sc.X - 20.3) > 0.64 || Math.Abs(sc.Y - 15.1) > 0.64) { allOk = false; why = $"rot {rot}: 1번 핀 ({p1.X:0.###},{p1.Y:0.###})"; }
    }
    (sc.X, sc.Y) = sb.SnapPin1(si, 10, 10, 0.635);
    var q1 = sb.PadWorld(si, Board.Pin1Index(sc));
    Check(allOk && OnGrid(q1.X, 0.635) && OnGrid(q1.Y, 0.635), $"1번 핀 격자 맞춤: {sc.Ref} ({sc.FpName}) 4방향 회전 모두 1번 핀이 1.27 격자 위, 반 칸 0.635 도 맞음 {why}");
}

// 5n) 이미 놓인 부품 격자에 맞추기
{
    var ab = Board.Create(Edif.Parse(Samples.BlinkerEdf()));
    Placer.Place(ab, true);
    foreach (var c in ab.Components) { c.X += 0.31; c.Y -= 0.17; }
    var (an, amx) = ab.AlignToGrid(Enumerable.Range(0, ab.Components.Count), 1.27, true);
    bool g1 = Enumerable.Range(0, ab.Components.Count).All(i => { var p = ab.PadWorld(i, Board.Pin1Index(ab.Components[i])); return Math.Abs(p.X / 1.27 - Math.Round(p.X / 1.27)) < 1e-6 && Math.Abs(p.Y / 1.27 - Math.Round(p.Y / 1.27)) < 1e-6; });
    var (bn, _) = ab.AlignToGrid(Enumerable.Range(0, ab.Components.Count), 0.635, false);
    bool g2 = ab.Components.All(c => Math.Abs(c.X / 0.635 - Math.Round(c.X / 0.635)) < 1e-6);
    var (cn2, _) = ab.AlignToGrid(Enumerable.Range(0, ab.Components.Count), 0.635, false);
    Check(g1 && an > 0 && amx <= 0.636 && g2 && cn2 == 0, $"격자에 맞추기: 1번 핀 1.27 ({an}개, 최대 {amx:0.###}mm), 중심 0.635, 다시 하면 0개");
}

// 5o) 배선 편집: 핀 to 핀 구간 찾기, 두께, 삭제, 구간 다시 배선
{
    var eb = Board.Create(Edif.Parse(Samples.BlinkerEdf()));
    Placer.Place(eb, true);
    Router.RouteAll(eb, _ => { });
    int spans = 0, p2p = 0, bad = 0;
    TrackEdit.Span? pick = null;
    foreach (var t in eb.Tracks.Take(60).ToList())
    {
        var s = TrackEdit.PinToPin(eb, t);
        spans++;
        if (s.Tracks.Any(x => x.Net != t.Net) || !s.Tracks.Contains(t)) bad++;
        if (s.EndPads.Count == 2) { p2p++; if (pick == null && s.Tracks.Count >= 2 && s.EndPads[0].CompIndex != s.EndPads[1].CompIndex) pick = s; }
    }
    Check(bad == 0 && p2p > spans / 3 && pick != null, $"핀 to 핀 구간 찾기: {spans}개 중 양 끝 핀 {p2p}개, 넷 섞임 0" + (pick != null ? $" (예: {pick.EndPads[0].Comp.Ref}.{pick.EndPads[0].Name} ↔ {pick.EndPads[1].Comp.Ref}.{pick.EndPads[1].Name}, 트랙 {pick.Tracks.Count}개, {pick.Length:0.#}mm)" : ""));
    if (pick != null)
    {
        TrackEdit.SetWidth(pick.Tracks, 0.5);
        bool wOk = pick.Tracks.All(t => t.W == 0.5);
        var a = pick.EndPads[0]; var c = pick.EndPads[1]; int net = pick.Tracks[0].Net;
        bool before = ManualRoute.Connected(eb, net, a.CompIndex, a.Idx, c.CompIndex, c.Idx);
        var copy = eb.DeepClone();
        var cspan = TrackEdit.PinToPin(copy, copy.Tracks[eb.Tracks.IndexOf(pick.Tracks[0])]);
        TrackEdit.Delete(copy, cspan);
        bool afterDel = ManualRoute.Connected(copy, net, a.CompIndex, a.Idx, c.CompIndex, c.Idx);
        var (ok, msg) = TrackEdit.Reroute(eb, pick);
        bool afterRe = ManualRoute.Connected(eb, net, a.CompIndex, a.Idx, c.CompIndex, c.Idx);
        Check(wOk && before && !afterDel && afterRe, $"구간 두께 0.5, 삭제하면 끊김, 다시 배선하면 이어짐 ({(ok ? msg : "다시 배선 실패: " + msg)})");
    }
}

// 5p) 전원별 묶어 배치: 우선순위 묶기(앞 묶음 부품 제외), 영역 나누기, 겹침 없음
{
    var pb = Board.Create(Edif.Parse(Samples.BlinkerEdf()));
    var cand = PowerGroups.Candidates(pb);
    var order = cand.Select(n => n.Id).ToList();
    var gs = PowerGroups.Classify(pb, order);
    bool disjoint = gs.SelectMany(g => g.Comps).Count() == gs.SelectMany(g => g.Comps).Distinct().Count() && gs.Sum(g => g.Comps.Count) == pb.Components.Count(c => !c.Locked && !c.BoardOnly);
    bool firstAll = gs.Count > 0 && gs[0].Net != 0 && pb.NetById(gs[0].Net)!.Pads.Select(p => p.Comp).Distinct().All(ci => gs[0].Comps.Contains(ci));
    var pgr = PowerGroups.Place(pb, order, true);
    var cs = pb.Components; int ov = 0;
    for (int i = 0; i < cs.Count; i++) for (int j = i + 1; j < cs.Count; j++) { var a = Board.Courtyard(cs[i]); var c = Board.Courtyard(cs[j]); if (a.X1 < c.X2 - 1e-6 && c.X1 < a.X2 - 1e-6 && a.Y1 < c.Y2 - 1e-6 && c.Y1 < a.Y2 - 1e-6) ov++; }
    bool inside = cs.All(c => { var q = Board.Courtyard(c); return q.X1 >= -0.01 && q.Y1 >= -0.01 && q.X2 <= pb.Width + 0.01 && q.Y2 <= pb.Height + 0.01; });
    Check(disjoint && firstAll && pgr.Failed.Count == 0 && ov == 0 && inside, $"전원별 묶어 배치: 전원 후보 {string.Join(",", cand.Select(n => n.Name))}, 묶음 {string.Join(" → ", gs.Select(g => g.Name + " " + g.Comps.Count))}, 겹침 {ov}, 실패 {pgr.Failed.Count}");
    // 5q) 영역: 저장/불러오기, 묶인 부품과 함께 이동, 크기 키운 뒤 영역 안 다시 배치, 지우기
    {
        var gs2 = PowerGroups.Classify(pb, order); PowerGroups.Layout(pb, gs2);
        PowerGroups.SaveRegions(pb, gs2);
        var rb = Board.Deserialize(pb.Serialize());
        bool saved = rb.Regions.Count == gs2.Count && rb.Regions[0].Refs.Count == gs2[0].Comps.Count && Math.Abs(rb.Regions[0].X2 - gs2[0].Region.X2) < 1e-3;
        var rg = rb.Regions[0]; var mem = PowerGroups.Members(rb, rg);
        var before = mem.Select(i => (rb.Components[i].X, rb.Components[i].Y)).ToList();
        int other = Enumerable.Range(0, rb.Components.Count).First(i => !mem.Contains(i)); double ox0 = rb.Components[other].X;
        PowerGroups.MoveRegion(rb, rg, 2.54, -1.27);
        bool moved = mem.Select((i, k) => Math.Abs(rb.Components[i].X - before[k].X - 2.54) < 1e-6 && Math.Abs(rb.Components[i].Y - before[k].Y + 1.27) < 1e-6).All(v => v)
            && Math.Abs(rb.Components[other].X - ox0) < 1e-9 && Math.Abs(rg.X1 - gs2[0].Region.X1 - 2.54) < 1e-3;
        PowerGroups.MoveRegion(rb, rg, -2.54, 1.27);
        rg.X2 += 10; rg.Y2 += 5; rb.Width += 10; rb.Height += 5;
        var pir = PowerGroups.PlaceInRegion(rb, rg);
        bool inReg = mem.All(i => { var q = Board.Courtyard(rb.Components[i]); return q.X1 >= rg.X1 - 0.01 && q.X2 <= rg.X2 + 0.01 && q.Y1 >= rg.Y1 - 0.01 && q.Y2 <= rg.Y2 + 0.01; });
        var cs2 = rb.Components; int ov2 = 0;
        for (int i = 0; i < cs2.Count; i++) for (int j = i + 1; j < cs2.Count; j++) { var a = Board.Courtyard(cs2[i]); var c = Board.Courtyard(cs2[j]); if (a.X1 < c.X2 - 1e-6 && c.X1 < a.X2 - 1e-6 && a.Y1 < c.Y2 - 1e-6 && c.Y1 < a.Y2 - 1e-6) ov2++; }
        rb.Regions.RemoveAt(0);
        bool del = Board.Deserialize(rb.Serialize()).Regions.Count == gs2.Count - 1;
        Check(saved && moved && pir.Failed.Count == 0 && inReg && ov2 == 0 && del, $"묶음 영역: 저장 {saved}, 부품과 함께 이동 {moved}, 키운 영역 안 다시 배치 (실패 {pir.Failed.Count}, 영역 안 {inReg}, 겹침 {ov2}), 지우기 {del}");
    }
    Check(Math.Abs(PowerGroups.Volt("+3V3") - 3.3) < 1e-9 && PowerGroups.Volt("E24V") == 24 && PowerGroups.Volt("VCC") == 4 && PowerGroups.Volt("+5V") == 5, "전원 이름에서 전압 읽기 (+3V3, E24V, VCC, +5V)");
}

// 5s) 고친 영역대로 전체 다시 배치: 영역을 다시 나누지 않고, 넓힌 영역 안에 묶인 부품이 들어감, 겹침 0
{
    var ab = Board.Create(Edif.Parse(Samples.BlinkerEdf()));
    var ord = PowerGroups.Candidates(ab).Select(n => n.Id).ToList();
    PowerGroups.Place(ab, ord, true);
    var ags = PowerGroups.Classify(ab, ord); PowerGroups.Layout(ab, ags); PowerGroups.SaveRegions(ab, ags);
    // 보드를 오른쪽으로 10mm 넓히고 마지막 영역을 그만큼 키움
    ab.Width += 10; var last = ab.Regions[^1]; last.X2 += 10;
    var before = ab.Regions.Select(rg => rg.Rect).ToList();
    var ar = PowerGroups.PlaceAllRegions(ab);
    bool same = ab.Regions.Select(rg => rg.Rect).Zip(before).All(p => Math.Abs(p.First.X1 - p.Second.X1) + Math.Abs(p.First.X2 - p.Second.X2) + Math.Abs(p.First.Y1 - p.Second.Y1) + Math.Abs(p.First.Y2 - p.Second.Y2) < 1e-9);
    int aout = 0;
    foreach (var rg in ab.Regions) foreach (int i in PowerGroups.Members(ab, rg)) { var q = Board.Courtyard(ab.Components[i]); if (!ab.Components[i].Locked && (q.X1 < rg.X1 - 0.6 || q.X2 > rg.X2 + 0.6 || q.Y1 < rg.Y1 - 0.6 || q.Y2 > rg.Y2 + 0.6)) aout++; }
    var acs = ab.Components; int aov = 0;
    for (int i = 0; i < acs.Count; i++) for (int j = i + 1; j < acs.Count; j++) { var a = Board.Courtyard(acs[i]); var c = Board.Courtyard(acs[j]); if (a.X1 < c.X2 - 1e-6 && c.X1 < a.X2 - 1e-6 && a.Y1 < c.Y2 - 1e-6 && c.Y1 < a.Y2 - 1e-6) aov++; }
    Check(same && ar.Failed.Count == 0 && aout == 0 && aov == 0, $"고친 영역대로 다시 배치: 영역 그대로 {same}, 영역 밖 {aout}, 겹침 {aov}, 실패 {ar.Failed.Count}");
}

// 5t) 실크 글자 (저장·거버·회전 상자), 패드 사이 간격
{
    var tb = Board.Create(Edif.Parse(Samples.BlinkerEdf()));
    Placer.Place(tb, true);
    int n0 = 0; Gerber.Silk(tb, (a, b2, c, d, w) => n0++, (x, y, d) => { });
    tb.Texts.Add(new SilkText { Text = "V1.0 TEST", X = 10, Y = 5, H = 2, Rot = 0 });
    tb.Texts.Add(new SilkText { Text = "IN", X = 5, Y = 10, H = 1.5, Rot = 90 });
    int n1 = 0; double wmax = 0; Gerber.Silk(tb, (a, b2, c, d, w) => { n1++; wmax = Math.Max(wmax, w); }, (x, y, d) => { });
    var back = Board.Deserialize(tb.Serialize());
    bool saved = back.Texts.Count == 2 && back.Texts[0].Text == "V1.0 TEST" && back.Texts[1].Rot == 90 && Math.Abs(back.Texts[0].H - 2) < 1e-9;
    var r0 = RefText.Rect(tb.Texts[0]); var r1 = RefText.Rect(tb.Texts[1]);
    bool box = r0.X2 - r0.X1 > r0.Y2 - r0.Y1 && r1.Y2 - r1.Y1 > r1.X2 - r1.X1
        && RefText.Segments(tb.Texts[1]).All(s => s[0] >= r1.X1 - 1e-9 && s[0] <= r1.X2 + 1e-9 && s[1] >= r1.Y1 - 1e-9 && s[1] <= r1.Y2 + 1e-9);
    var rr180 = RefText.TextRect("AB", 0, 0, 1, 180);
    bool rot180 = RefText.Segs("AB", 0, 0, 1, 180).All(s => s[0] >= rr180.X1 - 1e-9 && s[0] <= rr180.X2 + 1e-9 && s[1] >= rr180.Y1 - 1e-9 && s[1] <= rr180.Y2 + 1e-9);
    var pa = new PadWorld { X = 0, Y = 0, W = 1, H = 1, Shape = PadShape.Rect }; var pb2 = new PadWorld { X = 2.54, Y = 0, W = 1.6, H = 1.6, Shape = PadShape.Circle };
    var pc = new PadWorld { X = 0, Y = 3, W = 1, H = 2, Shape = PadShape.Rect };
    double g1 = Geom.PadPadGap(pa, pb2), g2 = Geom.PadPadGap(pa, pc);
    bool gap = Math.Abs(g1 - (2.54 - 0.5 - 0.8)) < 1e-6 && Math.Abs(g2 - 1.5) < 1e-6;
    Check(n1 > n0 && wmax >= 0.24 - 1e-9 && saved && box && rot180 && gap && Gerber.HasGlyph('v') && !Gerber.HasGlyph('가'),
        $"실크 글자: 거버 선 {n0}→{n1}, 굵기 {wmax:0.###}, 저장 {saved}, 세로·180° 상자 {box}/{rot180}, 패드 간격 {g1:0.###}/{g2:0.###}");
}

// 5r) 레퍼런스 자동 정리: 글자가 다른 부품 외곽·패드·다른 글자와 겹치지 않음, 저장, 부품과 함께 이동, 세로 글자 선분
{
    var rb = Board.Create(Edif.Parse(Samples.BlinkerEdf()));
    Placer.Place(rb, true);
    var rres = RefText.AutoPlace(rb);
    var pads = rb.AllPads(); int bad = 0;
    for (int i = 0; i < rb.Components.Count; i++)
    {
        var lr = RefText.Rect(rb.Components[i]); bool hit = false;
        for (int j = 0; j < rb.Components.Count; j++)
        {
            if (j == i) continue;
            var cy = Board.Courtyard(rb.Components[j]); var q = RefText.Rect(rb.Components[j]);
            if ((lr.X1 < cy.X2 && cy.X1 < lr.X2 && lr.Y1 < cy.Y2 && cy.Y1 < lr.Y2) || (lr.X1 < q.X2 && q.X1 < lr.X2 && lr.Y1 < q.Y2 && q.Y1 < lr.Y2)) hit = true;
        }
        foreach (var pd in pads) if (lr.X1 < pd.X + pd.W / 2 && pd.X - pd.W / 2 < lr.X2 && lr.Y1 < pd.Y + pd.H / 2 && pd.Y - pd.H / 2 < lr.Y2) hit = true;
        if (lr.X1 < 0 || lr.Y1 < 0 || lr.X2 > rb.Width || lr.Y2 > rb.Height) hit = true;
        if (hit && !rres.Failed.Contains(rb.Components[i].Ref)) bad++;
    }
    var c0 = rb.Components[0]; var b0 = RefText.Box(c0);
    var back = Board.Deserialize(rb.Serialize()).Components[0];
    bool saved = back.RefDx == c0.RefDx && back.RefDy == c0.RefDy && back.RefRot == c0.RefRot;
    c0.X += 2.54; bool follows = Math.Abs(RefText.Box(c0).x - b0.x - 2.54) < 1e-9; c0.X -= 2.54;
    var tc = new Component { Ref = "R1", X = 10, Y = 10 }; RefText.SetWorld(tc, 10, 10, 90);
    var rect = RefText.Rect(tc);
    bool vert = RefText.Segments(tc).All(s => s.Min() >= Math.Min(rect.X1, rect.Y1) - 1e-9 && s[0] >= rect.X1 - 1e-9 && s[0] <= rect.X2 + 1e-9 && s[1] >= rect.Y1 - 1e-9 && s[1] <= rect.Y2 + 1e-9) && rect.Y2 - rect.Y1 > rect.X2 - rect.X1;
    Check(bad == 0 && rres.Failed.Count == 0 && saved && follows && vert, $"레퍼런스 자동 정리: {rres}, 겹침 {bad}, 저장 {saved}, 부품 따라 이동 {follows}, 세로 글자 {vert}");
}

Console.WriteLine("\n[5ab] 아트웍 마무리: 부품 번호 글자 정리 (보드 밖 → 안, 부품 바깥, 겹침 없음)");
{
    var fb = Board.Create(Edif.Parse(Samples.BlinkerEdf()));
    Placer.Place(fb, true); Router.RouteAll(fb, null, 1);
    // 글자를 일부러 보드 밖·한 곳에 몰아 겹치게
    for (int i = 0; i < fb.Components.Count; i++) RefText.SetWorld(fb.Components[i], i % 2 == 0 ? -4 : fb.Width + 3, -2 + 0.3 * i, 0);
    var before = RefText.Check(fb);
    var (r1, left1) = RefText.Finish(fb, true);
    int Cnt(Dictionary<int, RefText.Issue> m, RefText.Issue f) => m.Values.Count(v => (v & f) != 0);
    bool ok1 = Cnt(before, RefText.Issue.OffBoard) == fb.Components.Count && Cnt(left1, RefText.Issue.OffBoard) == 0 && Cnt(left1, RefText.Issue.OverLabel) == 0
        && Cnt(left1, RefText.Issue.InBody) == 0 && Cnt(left1, RefText.Issue.OverSilk) == 0 && r1!.MovedIn == fb.Components.Count;
    Check(ok1, $"[5ab] 블링커: 전 {RefText.Describe(fb, before)} → {r1} → {RefText.Describe(fb, left1)}");
    // 문제 글자만: 하나만 밖으로 → 그것만 옮기고 나머지는 그대로
    var keep = fb.Components.Select(c => (c.RefDx, c.RefDy)).ToList();
    RefText.SetWorld(fb.Components[1], -3, -3, 0);
    var (r2, left2) = RefText.Finish(fb, false);
    bool same = Enumerable.Range(0, fb.Components.Count).Where(i => i != 1).All(i => fb.Components[i].RefDx == keep[i].RefDx && fb.Components[i].RefDy == keep[i].RefDy);
    Check(r2 != null && r2.MovedIn == 1 && left2.Count == 0 && same, $"[5ab] 문제 글자만 고치기: {r2}, 나머지 그대로 {same}");
    // 빽빽한 실제 보드 (YPC8): 보드 밖·글자 겹침 0, 줄이거나 세우기 허용
    string? yp = new[] { "examples/YPC8-gerber-placement.ypcb", "../../../../../examples/YPC8-gerber-placement.ypcb" }.FirstOrDefault(File.Exists);
    if (yp != null)
    {
        var yb = Board.Deserialize(File.ReadAllText(yp));
        var sw5 = System.Diagnostics.Stopwatch.StartNew();
        var yb0 = RefText.Check(yb);
        var (r3, left3) = RefText.Finish(yb, true);
        Check(Cnt(left3, RefText.Issue.OffBoard) == 0 && Cnt(left3, RefText.Issue.OverLabel) == 0,
            $"[5ab] YPC8 ({yb.Components.Count}개): 전 {RefText.Describe(yb, yb0)} → {r3} → {RefText.Describe(yb, left3)} ({sw5.ElapsedMilliseconds}ms)");
    }
}

Console.WriteLine("\n[5ad] 부품 실장 3D 모델 (GLB) 내보내기");
{
    var gb = Board.Create(nl); Placer.Place(gb, true);
    int gfi = gb.Components.FindIndex(c => c.Fp.Pads.Count >= 2 && c.Fp.Pads.All(p => p.Smd));
    gb.FlipSide(gfi >= 0 ? gfi : gb.Components.FindIndex(c => c.Fp.Pads.Count >= 2));
    var glb = Glb3D.Build(gb, new GlbOptions());
    uint U32(int o) => BitConverter.ToUInt32(glb, o);
    bool head = glb.Length > 100 && U32(0) == 0x46546C67u && U32(4) == 2 && U32(8) == glb.Length && U32(16) == 0x4E4F534Au;
    int jl = (int)U32(12);
    var js = System.Text.Json.Nodes.JsonNode.Parse(System.Text.Encoding.UTF8.GetString(glb, 20, jl))!;
    bool bin = U32(20 + jl + 4) == 0x004E4942u && U32(20 + jl) == (uint)js["buffers"]![0]!["byteLength"]!.GetValue<long>();
    var names = js["nodes"]!.AsArray().Select(n => (string?)n!["name"]).ToHashSet();
    int bodies = gb.Components.Count(c => names.Contains(c.Ref));
    bool imgs = js["images"]!.AsArray().Count == 2;
    // 모든 accessor 가 버퍼 안
    long blen = js["buffers"]![0]!["byteLength"]!.GetValue<long>();
    bool inside = js["bufferViews"]!.AsArray().All(v => v!["byteOffset"]!.GetValue<long>() + v!["byteLength"]!.GetValue<long>() <= blen && v!["byteOffset"]!.GetValue<long>() % 4 == 0);
    // BOTTOM 부품은 보드 아래 (Y < 0)
    var botRef = gb.Components.First(c => c.Bottom).Ref;
    int bi = js["nodes"]!.AsArray().Select((n, i) => (n, i)).First(t => (string?)t.n!["name"] == botRef).i;
    int mi = js["nodes"]![bi]!["mesh"]!.GetValue<int>();
    bool under = js["meshes"]![mi]!["primitives"]!.AsArray().All(pr => js["accessors"]![pr!["attributes"]!["POSITION"]!.GetValue<int>()]!["max"]![1]!.GetValue<float>() <= (gfi >= 0 ? 0.0001f : 0.003f));
    var bare = Glb3D.Build(gb, new GlbOptions { Components = false });
    Check(head && bin && imgs && inside && under && bodies == gb.Components.Count(c => c.Fp.Pads.Count > 0) && bare.Length < glb.Length,
        $"[5ad] GLB {glb.Length / 1024} KB: 머리 {head}, BIN {bin}, 그림 2 {imgs}, 버퍼 안 {inside}, 부품 노드 {bodies}/{gb.Components.Count}, BOTTOM 부품 아래 {under}, 맨 보드 {bare.Length / 1024} KB");
}

Console.WriteLine("\n[5u] 부품 TOP ↔ BOTTOM 뒤집기");
{
    var fb = Board.Create(nl); Placer.Place(fb, true);
    int fi = fb.Components.FindIndex(c => c.Fp.Pads.Count >= 2 && c.Fp.Pads.All(p => p.Smd) && Math.Abs(c.Fp.Pads[0].X) > 0.1);
    var fc = fb.Components[fi]; int rot0 = fc.Rot; fc.Rot = 90;
    var before = Enumerable.Range(0, fc.Fp.Pads.Count).Select(i => fb.PadWorld(fi, i)).ToList();
    var silkBefore = new List<double[]>(); Gerber.Silk(fb, (x1, y1, x2, y2, w) => silkBefore.Add(new[] { x1, y1, x2, y2 }), (x, y, d) => { }, -1);
    fb.FlipSide(fi);
    var after = Enumerable.Range(0, fc.Fp.Pads.Count).Select(i => fb.PadWorld(fi, i)).ToList();
    // 회전 90: 로컬 x → 보드 y. 뒤집으면 로컬 x 가 반대 → 보드 y 가 부품 원점 기준 반대
    bool mirrored = before.Zip(after).All(t => Math.Abs((t.First.Y - fc.Y) + (t.Second.Y - fc.Y)) < 1e-9 && Math.Abs(t.First.X - t.Second.X) < 1e-9 && t.Second.Side == 1 && t.Second.OnLayer(1) && !t.Second.OnLayer(0));
    var cyA = Board.Courtyard(fc); bool cyOk = after.All(p => cyA.Contains(p.X, p.Y));
    var back = Board.Deserialize(fb.Serialize());
    bool saved = back.Components[fi].Bottom && back.PadWorld(fi, 0).Side == 1;
    var gf = Gerber.ExportAll(fb);

    bool gbo = gf.Keys.Any(k => k.EndsWith(".GBO")) && gf.First(kv => kv.Key.EndsWith(".GBO")).Value.Contains("D01");
    int topSilk = 0, botSilk = 0; Gerber.Silk(fb, (a1, a2, a3, a4, w) => topSilk++, (x, y, d) => { }, 0); Gerber.Silk(fb, (a1, a2, a3, a4, w) => botSilk++, (x, y, d) => { }, 1);
    Check(mirrored && cyOk && saved && gbo && botSilk > 0 && topSilk + botSilk == silkBefore.Count, $"{fc.Ref} 뒤집기: 패드 거울·BOTTOM 면 {mirrored}, 외곽 {cyOk}, 저장 {saved}, GBO {gbo}, 실크 TOP {topSilk} / BOTTOM {botSilk}");
    fc.Rot = rot0;   // 회전은 원래대로 (90° 로 돌리면 이웃과 겹칠 수 있음)
    // 반쯤 BOTTOM 으로 옮긴 보드도 배선·DRC 가 맞아야 함
    for (int i = 0; i < fb.Components.Count; i += 3) if (i != fi && fb.Components[i].Fp.Pads.All(p => p.Smd)) fb.FlipSide(i);
    fb.Tracks.Clear(); fb.Vias.Clear();
    Router.RouteAll(fb);
    var fcn = Connectivity.Compute(fb); var fd = Drc.Run(fb);
    Check(fcn.Done == fcn.Total && fd.Count == 0, $"BOTTOM 부품 {fb.Components.Count(c => c.Bottom)}개 섞인 보드 배선 {fcn.Done}/{fcn.Total}, DRC {fd.Count} " + string.Join("; ", fd.Take(3)));
    // BOTTOM SMD 패드에는 BOTTOM 트랙이 붙고, TOP 트랙 끝이 BOTTOM SMD 패드에서 끝나지 않음
    var botPads = fb.Components.Select((c, i) => (c, i)).Where(t => t.c.Bottom).SelectMany(t => Enumerable.Range(0, t.c.Fp.Pads.Count).Select(k => fb.PadWorld(t.i, k))).Where(p => p.Net != 0).ToList();
    int botHit = botPads.Count(p => fb.Tracks.Any(tr => tr.Layer == 1 && tr.Net == p.Net && Geom.PadSegDist(p, tr.X1, tr.Y1, tr.X2, tr.Y2) <= tr.W / 2));
    int topEnd = botPads.Count(p => fb.Tracks.Any(tr => tr.Layer == 0 && tr.Net == p.Net && (Geom.PadSegDist(p, tr.X1, tr.Y1, tr.X1, tr.Y1) <= 0 || Geom.PadSegDist(p, tr.X2, tr.Y2, tr.X2, tr.Y2) <= 0)));
    fc.Rot = 90; fb.FlipSide(fi); bool undo = !fc.Bottom && fb.PadWorld(fi, 0).Side == 0 && Math.Abs(fb.PadWorld(fi, 0).Y - before[0].Y) < 1e-9;
    // 실크 글자 TOP / BOTTOM: BOTTOM 글자는 GBO 에만, 거울 글자
    var tb2 = Board.Create(nl); Placer.Place(tb2, true);
    tb2.Texts.Add(new SilkText { Text = "TOPX", X = 10, Y = 10, H = 2 }); tb2.Texts.Add(new SilkText { Text = "BOTX", X = 20, Y = 10, H = 2, Bottom = true });
    int nT = 0, nB = 0; Gerber.Silk(tb2, (a1, a2, a3, a4, w) => { if (w > 0.2) nT++; }, (x, y, d) => { }, 0); Gerber.Silk(tb2, (a1, a2, a3, a4, w) => { if (w > 0.2) nB++; }, (x, y, d) => { }, 1);
    var tg = Gerber.ExportAll(tb2);
    var tback = Board.Deserialize(tb2.Serialize());
    var plain = RefText.Segs("BOTX", 20, 10, 2, 0).ToList(); var mir = RefText.Segments(tb2.Texts[1]).ToList();
    bool mirOk = plain.Zip(mir).All(t => Math.Abs(t.First[0] + t.Second[0] - 40) < 1e-9 && Math.Abs(t.First[1] - t.Second[1]) < 1e-9);
    Check(nT > 0 && nB > 0 && tg.Keys.Any(k => k.EndsWith(".GBO")) && tback.Texts[1].Bottom && !tback.Texts[0].Bottom && mirOk,
        $"실크 글자 면 구분: TOP 선 {nT}, BOTTOM 선 {nB}, GBO {tg.Keys.Any(k => k.EndsWith(".GBO"))}, 저장 {tback.Texts[1].Bottom}, 거울 {mirOk}");
    Check(botHit > 0 && topEnd == 0 && undo, $"BOTTOM SMD 패드 {botPads.Count}개 중 BOTTOM 트랙 연결 {botHit}, TOP 트랙이 끝나는 패드 {topEnd}, 다시 뒤집으면 원래대로 {undo}");
}

Console.WriteLine("\n[5v] 부품 그룹");
{
    var gb = Board.Create(nl); Placer.Place(gb, true);
    int I(string r) => gb.Components.FindIndex(c => c.Ref == r);
    int g1 = PartGroups.Make(gb, new[] { I("R1"), I("R2"), I("C1") });
    bool made = g1 == 0 && gb.Groups[0].Name == "G1" && PartGroups.Members(gb, 0).Count == 3;
    var ex = PartGroups.Expand(gb, new[] { I("R2") });
    bool expand = ex.Count == 3 && ex.Contains(I("R1")) && ex.Contains(I("C1"));
    bool whole = PartGroups.WholeGroup(gb, ex) == 0 && PartGroups.WholeGroup(gb, new[] { I("R1"), I("R2") }) < 0;
    var (ag, an) = PartGroups.Add(gb, new[] { I("R1"), I("R2"), I("C1"), I("R3") }, I("R1"));
    bool added = ag == 0 && an == 1 && gb.Groups[0].Refs.Count == 4;
    int g2 = PartGroups.Make(gb, new[] { I("R3"), I("C2") });   // R3 는 G1 에서 빠져 새 그룹으로
    bool moved = gb.Groups.Count == 2 && !gb.Groups[0].Refs.Contains("R3") && gb.Groups[1].Refs.Contains("R3") && gb.Groups[1].Name == "G2";
    int rm = PartGroups.Remove(gb, new[] { I("C2") });   // G2 는 1개만 남아 없어짐
    bool removed = rm == 1 && gb.Groups.Count == 1;
    var back = Board.Deserialize(gb.Serialize());
    bool saved = back.Groups.Count == 1 && back.Groups[0].Refs.Count == 3;
    var upd = NetlistUpdate.Apply(gb, nl).Board!;
    bool keep = upd.Groups.Count == 1 && upd.Groups[0].Refs.SequenceEqual(gb.Groups[0].Refs) && !ReferenceEquals(upd.Groups[0], gb.Groups[0]);
    int un = PartGroups.Ungroup(gb, new[] { I("R1") });
    Check(made && expand && whole && added && moved && removed && saved && keep && un == 1 && gb.Groups.Count == 0,
        $"그룹 만들기 {made}, 그룹째 고르기 {expand}, 전체 판정 {whole}, 추가 {added}, 다른 그룹으로 옮김 {moved}, 빼기 {removed}, 저장 {saved}, 회로도 다시 읽기 유지 {keep}, 풀기 {un}");
}

Console.WriteLine("\n[5w] 회로도(ysch) 역반영: 핀 스왑·풋프린트");
{
    var sym = new YSch.Core.SymbolDef { Name = "IC4", Prefix = "U" };
    for (int i = 0; i < 4; i++) sym.Pins.Add(new YSch.Core.PinDef { Number = (i + 1).ToString(), Name = "P" + (char)('A' + i), X = 0, Y = i * 10 });
    var rs = new YSch.Core.SymbolDef { Name = "RES", Prefix = "R" };
    rs.Pins.Add(new YSch.Core.PinDef { Number = "1", Name = "1", X = 0, Y = 0 }); rs.Pins.Add(new YSch.Core.PinDef { Number = "2", Name = "2", X = 0, Y = 30 });
    var sch = new YSch.Core.Schematic();
    sch.Cache["IC4"] = sym; sch.Cache["RES"] = rs;
    var sh = sch.Sheets[0];
    sh.Parts.Add(new YSch.Core.Part { Symbol = "IC4", Ref = "U1", Footprint = "HDR1X4", X = 100, Y = 100 });
    sh.Parts.Add(new YSch.Core.Part { Symbol = "RES", Ref = "R1", Footprint = "R2012", X = 300, Y = 100 });
    for (int i = 0; i < 4; i++) sh.Labels.Add(new YSch.Core.NetLabel { Name = "S" + (i + 1), X = 100, Y = 100 + i * 10 });
    sh.Labels.Add(new YSch.Core.NetLabel { Name = "S1", X = 300, Y = 100 }); sh.Labels.Add(new YSch.Core.NetLabel { Name = "S2", X = 300, Y = 130 });
    string ysch = System.Text.Json.JsonSerializer.Serialize(sch, YSch.Core.SchIO.Json);
    var bnl = new Netlist();
    bnl.Components.Add(new NlComponent { Ref = "U1", Footprint = "HDR1X4", Pins = new() { "1", "2", "3", "4" } });
    bnl.Components.Add(new NlComponent { Ref = "R1", Footprint = "R2012", Pins = new() { "1", "2" } });
    for (int i = 1; i <= 4; i++) bnl.Nets.Add(new NlNet { Name = "S" + i, Nodes = new() { new NlNode { Ref = "U1", Pin = i.ToString() } } });
    bnl.Nets[0].Nodes.Add(new NlNode { Ref = "R1", Pin = "1" }); bnl.Nets[1].Nodes.Add(new NlNode { Ref = "R1", Pin = "2" });
    var bb = Board.Create(bnl);
    var same = SchBackAnnotate.Run(bb, ysch);
    int u = bb.Components.FindIndex(c => c.Ref == "U1");
    int Pad(string pin) => bb.Components[u].Fp.Pads.FindIndex(pd => PinSwap.PinOfPad(bb.Components[u], bb.Components[u].Fp.Pads.IndexOf(pd)) == pin);
    PinSwap.SwapPads(bb, u, Pad("1"), u, Pad("2"));
    PinSwap.SetNet(bb, u, Pad("4"), bb.Nets.First(n => n.Name == "S3").Id);
    bb.ChangeFootprint(bb.Components.FindIndex(c => c.Ref == "R1"), "R3216");
    var ba = SchBackAnnotate.Run(bb, ysch);
    var outSch = YSch.Core.SchIO.Deserialize(ba.Json);
    var scon = YSch.Core.Netlister.Build(outSch);
    var up = outSch.Sheets[0].Parts[0];
    string NetOfPin(string num) => scon.NetOf(up, outSch.Sym(up.Symbol)!.Pins.First(pp => pp.Number == num))!.Name;
    bool bnets = NetOfPin("1") == "S2" && NetOfPin("2") == "S1" && NetOfPin("3") == "S3";
    bool variant = up.Symbol == "IC4~U1" && outSch.Cache.ContainsKey("IC4") && outSch.Sym("IC4~U1")!.Pins[0].Name == "PB";
    bool fp = outSch.Sheets[0].Parts[1].Footprint == "R3216" && ba.Footprints.Count == 1;
    bool note = ba.Unresolved.Count == 1 && ba.Unresolved[0].StartsWith("U1.4") && outSch.Sheets[0].Texts.Count(t => t.Text.StartsWith(SchBackAnnotate.NotePrefix)) == 1;
    var again = SchBackAnnotate.Run(bb, ba.Json);
    bool idem = again.SwappedPins == 0 && again.Footprints.Count == 0 && again.Unresolved.Count == 1 && again.Notes == 0;
    PinSwap.SwapPads(bb, u, Pad("1"), u, Pad("2"));   // 스왑을 되돌리면 원래 심볼로
    var back = SchBackAnnotate.Run(bb, ba.Json);
    bool revert = YSch.Core.SchIO.Deserialize(back.Json).Sheets[0].Parts[0].Symbol == "IC4" && back.SwappedPins == 2;
    Check(!same.Any && ba.SwappedPins == 2 && bnets && variant && fp && note && idem && revert,
        $"변경 없음 {!same.Any}, 스왑 핀 {ba.SwappedPins}, 넷 {bnets}, 전용 심볼 {variant}, 풋프린트 {fp}, 못 옮긴 것 메모 {note}, 다시 해도 그대로 {idem}, 되돌리면 원래 심볼 {revert}");
}

Console.WriteLine("\n[5x] 보드 안쪽 컷아웃 (사각형·원·다각형)");
{
    var kb = Board.Create(nl); Placer.Place(kb, true);
    kb.Width += 14; kb.Height += 10;   // 컷아웃 자리만큼 키움
    double cx = kb.Width / 2, cy = kb.Height / 2;
    kb.Cutouts.Add(Cutout.Circle(cx, cy, 2.5));
    kb.Cutouts.Add(Cutout.Rect(3, cy - 1.5, 9, cy + 1.5));
    kb.Cutouts.Add(Cutout.Polygon(new[] { (kb.Width - 9.0, 3.0), (kb.Width - 3.0, 3.0), (kb.Width - 6.0, 8.0) }));
    var kr = Placer.Place(kb, false);
    bool noOverlap = kb.Components.All(c => !Cutout.RectHits(kb.Cutouts, Board.Courtyard(c), 0.01));
    Check(kr.Failed.Count == 0 && noOverlap, $"자동배치가 컷아웃을 피함 (실패 {kr.Failed.Count}, 걸친 부품 {kb.Components.Count(c => Cutout.RectHits(kb.Cutouts, Board.Courtyard(c), 0.01))})");
    Router.RouteAll(kb);
    var kc = Connectivity.Compute(kb);
    double ec = kb.Rules.EdgeClear - 1e-3;
    double minT = kb.Tracks.Count == 0 ? 99 : kb.Tracks.Min(t => kb.Cutouts.Min(k => k.SegDist(t.X1, t.Y1, t.X2, t.Y2)) - t.W / 2);
    double minV = kb.Vias.Count == 0 ? 99 : kb.Vias.Min(v => kb.Cutouts.Min(k => k.Dist(v.X, v.Y)) - v.D / 2);
    Check(minT >= ec && minV >= ec, $"자동배선이 컷아웃 둘레 {kb.Rules.EdgeClear}mm 를 비움 (트랙 최소 {minT:F3}, 비아 최소 {minV:F3}mm), 배선 {kc.Done}/{kc.Total}");
    bool pourOk = kb.Pours.All(q => kb.Cutouts.All(k =>
    {
        var bb = k.Bounds(); int hit = 0;
        for (double y = bb.Y1; y <= bb.Y2; y += 0.1) for (double x = bb.X1; x <= bb.X2; x += 0.1) if (k.Contains(x, y) && q.ContainsPt(x, y)) hit++;
        return hit == 0;
    }));
    Check(kb.Pours.Count > 0 && pourOk, $"동박 채우기가 컷아웃 안을 채우지 않음 (동박 영역 {kb.Pours.Count})");
    var kd = Drc.Run(kb);
    Check(!kd.Any(e => e.Msg.Contains("컷아웃")), "DRC: 컷아웃 관련 오류 없음 " + string.Join("; ", kd.Where(e => e.Msg.Contains("컷아웃")).Take(3)));
    var kb2 = kb.DeepClone();
    kb2.Tracks.Add(new Track { Net = 1, Layer = 0, X1 = cx - 4, Y1 = cy, X2 = cx + 4, Y2 = cy, W = 0.25 });
    kb2.Components[0].X = cx; kb2.Components[0].Y = cy;
    var pq = kb2.Pours.First(); var pc = pq.Rects.OrderByDescending(r => (r[2] - r[0]) * (r[3] - r[1])).First();
    double pxm = (pc[0] + pc[2]) / 2.0 * pq.G, pym = (pc[1] + pc[3]) / 2.0 * pq.G;
    kb2.Cutouts.Add(Cutout.Rect(pxm - 0.5, pym - 0.5, pxm + 0.5, pym + 0.5));   // 이미 채운 동박 위에 새 컷아웃
    var kd2 = Drc.Run(kb2);
    Check(kd2.Any(e => e.Type == "edge" && e.Msg.Contains("컷아웃")) && kd2.Any(e => e.Type == "placement" && e.Msg.Contains("컷아웃")) && kd2.Any(e => e.Msg.StartsWith("동박(")),
        "DRC: 컷아웃을 지나는 트랙·걸친 부품·컷아웃 안에 남은 동박을 잡음");
    var kl = Board.Deserialize(kb.Serialize());
    Check(kl.Cutouts.Count == 3 && kl.Cutouts[0].Shape == CutoutShape.Circle && Math.Abs(kl.Cutouts[0].R - 2.5) < 1e-9 && kl.Cutouts[2].Pts.Count == 3 && kl.Cutouts[1].Shape == CutoutShape.Rect,
        "저장 왕복 (.ypcb): 컷아웃 3개 모양·치수 그대로");
    var oldK = Board.Deserialize(new Board().Serialize().Replace(",\"Cutouts\":[]", ""));
    Check(oldK.Cutouts != null && oldK.Cutouts.Count == 0, "컷아웃 없는 예전 프로젝트 파일도 열림");
    var gk = Gerber.ExportAll(kb).First(kv => kv.Key.EndsWith(".GKO")).Value;
    int lines = gk.Split('\n').Count(l => l.EndsWith("D01*"));
    Check(lines > 4 + 4 + 3 + 30, $"Gerber GKO 에 컷아웃 윤곽 출력 (선 {lines}개)");
    var pk = kb.Cutouts[2].Clone(); int vi = pk.InsertVertex(kb.Width - 6, 3.0); pk.MoveHandle(pk, vi, kb.Width - 6, 2.0);
    Check(pk.Pts.Count == 4 && Math.Abs(pk.Pts[vi][1] - 2.0) < 1e-9 && Cutout.ParsePoints(pk.PointsText())!.Count == 4, "다각형 꼭짓점 넣기·옮기기·글 왕복");
}

Console.WriteLine("\n[5y] 슬롯홀 (도금 / 비도금)");
{
    var sb = Board.Create(nl); Placer.Place(sb, true);
    sb.Width += 12; sb.Height += 8;
    double cx = sb.Width / 2, cy = sb.Height / 2;
    sb.Slots.Add(SlotHole.FromCenter(cx, cy, 6, 1.2, 0));                         // 비도금 가로 슬롯
    sb.Slots.Add(SlotHole.FromCenter(4, cy, 4, 1.0, 90, plated: true, ring: 0.4));   // 도금 세로 슬롯
    sb.Slots.Add(SlotHole.FromCenter(sb.Width - 4, 4, 3.2, 3.2, 0));             // 비도금 둥근 구멍 3.2
    var sr = Placer.Place(sb, false);
    bool noOv = sb.Components.All(c => !SlotHole.RectHits(sb.Slots, Board.Courtyard(c), 0.01));
    Check(sr.Failed.Count == 0 && noOv, $"자동배치가 슬롯홀을 피함 (실패 {sr.Failed.Count})");
    Router.RouteAll(sb);
    var sc = Connectivity.Compute(sb);
    double SlotGap(SlotHole h, double d) => d - (h.Plated ? h.OuterR : h.W / 2);
    double minN = double.MaxValue, minP = double.MaxValue;
    foreach (var h in sb.Slots)
    {
        foreach (var t in sb.Tracks) { double g = SlotGap(h, h.SegCenterDist(t.X1, t.Y1, t.X2, t.Y2)) - t.W / 2; if (h.Plated) minP = Math.Min(minP, g); else minN = Math.Min(minN, g); }
        foreach (var v in sb.Vias) { double g = SlotGap(h, h.CenterDist(v.X, v.Y)) - v.D / 2; if (h.Plated) minP = Math.Min(minP, g); else minN = Math.Min(minN, g); }
    }
    Check(minN >= sb.Rules.EdgeClear - 1e-3 && minP >= sb.Rules.Clearance - 1e-3, $"자동배선 간격: 비도금 {minN:F3} ≥ {sb.Rules.EdgeClear}, 도금 링 {minP:F3} ≥ {sb.Rules.Clearance} mm, 배선 {sc.Done}/{sc.Total}");
    var sd = Drc.Run(sb);
    Check(!sd.Any(e => e.Msg.Contains("슬롯홀")), "DRC: 슬롯홀 관련 오류 없음 (동박 채우기 포함) " + string.Join("; ", sd.Where(e => e.Msg.Contains("슬롯홀")).Take(3)));
    var sb2 = sb.DeepClone();
    sb2.Tracks.Add(new Track { Net = 1, Layer = 0, X1 = cx, Y1 = cy - 3, X2 = cx, Y2 = cy + 3, W = 0.25 });
    sb2.Slots.Add(SlotHole.FromCenter(sb2.Components[0].X, sb2.Components[0].Y, 2, 1, 0));
    var sd2 = Drc.Run(sb2);
    Check(sd2.Any(e => e.Type == "edge" && e.Msg.Contains("슬롯홀 1")) && sd2.Any(e => e.Type == "placement" && e.Msg.Contains("슬롯홀 4")), "DRC: 슬롯홀을 지나는 트랙·걸친 부품을 잡음");
    var sl = Board.Deserialize(sb.Serialize());
    Check(sl.Slots.Count == 3 && sl.Slots[1].Plated && Math.Abs(sl.Slots[1].Ring - 0.4) < 1e-9 && Math.Abs(sl.Slots[0].Length - 6) < 1e-6 && Math.Abs(sl.Slots[1].Angle - 90) < 1e-6 && sl.Slots[2].IsRound,
        "저장 왕복 (.ypcb): 슬롯 3개 위치·폭·길이·각도·도금 그대로");
    var gf = Gerber.ExportAll(sb);
    string npth = gf.FirstOrDefault(kv => kv.Key.EndsWith("-NPTH.DRL")).Value ?? "", pth = gf.First(kv => kv.Key.EndsWith(".DRL") && !kv.Key.EndsWith("-NPTH.DRL")).Value;
    Check(npth.Contains("G85") && npth.Contains("C1.200") && npth.Contains("C3.200") && pth.Contains("G85") && pth.Contains("C1.000"),
        "Gerber 드릴: 비도금 슬롯·구멍은 -NPTH.DRL (G85), 도금 슬롯은 DRL (G85)");
    Check(gf.First(kv => kv.Key.EndsWith(".GTL")).Value.Contains("C,1.8000") && gf.First(kv => kv.Key.EndsWith(".GTS")).Value.Contains("C,1.4000"),
        "Gerber: 도금 슬롯 동박 링 (1.0 + 2×0.4), 마스크 열기");
}

Console.WriteLine("\n[5z] 핀 사이 통로 (격자에 안 맞게 놓인 2.54mm 헤더)");
{
    // 2x20 헤더가 보드 높이를 거의 다 막고 있어서, 왼쪽 R1 → 오른쪽 R2 는 핀 사이로만 지나갈 수 있음.
    // 헤더 중심을 0.254mm 격자에서 반 칸(0.127) 어긋나게 (핀 사이 가운데도 반 칸 어긋남) → 예전에는 핀 사이 가운데에 격자선이 없어서 실패
    var chNl = new Netlist { Design = "channel" };
    List<string> P(int n) => Enumerable.Range(1, n).Select(i => i.ToString()).ToList();
    chNl.Components.Add(new NlComponent { Ref = "J1", Value = "HDR", Footprint = "HDR2X20", Pins = P(40) });
    chNl.Components.Add(new NlComponent { Ref = "R1", Value = "1k", Footprint = "R0805", Pins = P(2) });
    chNl.Components.Add(new NlComponent { Ref = "R2", Value = "1k", Footprint = "R0805", Pins = P(2) });
    chNl.Nets.Add(new NlNet { Name = "S1", Nodes = { new NlNode { Ref = "R1", Pin = "2" }, new NlNode { Ref = "R2", Pin = "1" } } });
    for (int i = 1; i <= 20; i++)   // 헤더 핀은 왼쪽 줄·오른쪽 줄끼리 이어진 넷 (장애물 + 자기 배선)
        chNl.Nets.Add(new NlNet { Name = "H" + i, Nodes = { new NlNode { Ref = "J1", Pin = (2 * i - 1).ToString() }, new NlNode { Ref = "J1", Pin = (2 * i).ToString() } } });
    Board Make(double hx, double hy)
    {
        var hb = Board.Create(chNl); hb.Width = 40; hb.Height = 51.6;   // 헤더 위아래로는 못 돌아감
        void At(string rf, double x, double y) { var cc = hb.Components.First(c => c.Ref == rf); cc.X = x; cc.Y = y; cc.Rot = 0; cc.Locked = true; }
        At("J1", hx, hy); At("R1", 6.096, hy + 1.27); At("R2", 33.782, hy + 1.27);   // 저항은 격자 위
        hb.Rules.PourNets = "";
        return hb;
    }
    int S1Rats(Board bb) => Connectivity.Compute(bb).Rats.Count(rt => bb.NetName(rt.Net) == "S1");
    bool keep = Router.PinChannels;
    try
    {
        Router.PinChannels = false;
        var off = Make(20.193, 25.781); Router.RouteAll(off, _ => { });
        Router.PinChannels = true;
        var on = Make(20.193, 25.781); var ron = Router.RouteAll(on, _ => { });
        var dOn = Drc.Run(on);
        Check(S1Rats(off) > 0, $"예전 방식(통로선 끔): 어긋난 헤더 핀 사이를 못 지나감 (S1 미연결 {S1Rats(off)})");
        Check(ron.ChannelLines > 0 && S1Rats(on) == 0, $"통로선 켬: 핀 사이로 지나감 (통로선 {ron.ChannelLines}개, S1 미연결 {S1Rats(on)})");
        Check(!dOn.Any(e => e.Type == "clearance"), "DRC: 핀 사이 트랙 클리어런스 오류 없음 " + string.Join("; ", dOn.Where(e => e.Type == "clearance").Take(3)));
        // 헤더 핀 줄을 가로지르는 트랙은 두 핀 사이 정가운데 (y = 핀 + 1.27)
        var j1 = on.AllPads().Where(p => p.Comp.Ref == "J1").ToList();
        double px1 = j1.Min(p => p.X), px2 = j1.Max(p => p.X);
        var cross = on.Tracks.Where(t => on.NetName(t.Net) == "S1" && Math.Abs(t.Y1 - t.Y2) < 1e-9 && Math.Min(t.X1, t.X2) <= px1 && Math.Max(t.X1, t.X2) >= px2).ToList();
        bool mid = cross.Count > 0 && cross.All(t => j1.Any(p => Math.Abs(t.Y1 - (p.Y + 1.27)) < 1e-6));
        Check(mid, $"S1 이 헤더 두 줄을 한 번에 가로지르는 직선 트랙 = 핀 사이 정가운데 ({string.Join(", ", cross.Select(t => t.Y1.ToString("0.###")))})");
        // 격자에 맞게 놓은 헤더: 원래 격자선으로 지나가므로 통로선을 더하지 않음, 그래도 연결
        var al = Make(20.32, 25.908); var ral = Router.RouteAll(al, _ => { });
        Check(ral.ChannelLines == 0 && S1Rats(al) == 0, $"격자에 맞춘 헤더: 통로선 0개로 그대로 지나감 (통로선 {ral.ChannelLines}, S1 미연결 {S1Rats(al)})");
        // 같은 보드를 저장했다 다시 불러와 다시 배선해도 같은 결과 (통로선은 패드 위치로만 정해짐)
        var chRl = Board.Deserialize(on.Serialize()); var chRr = Router.RouteAll(chRl, _ => { });
        Check(chRr.ChannelLines == ron.ChannelLines && S1Rats(chRl) == 0, "저장 왕복 후 다시 배선해도 같은 통로선, 연결 유지");
    }
    finally { Router.PinChannels = keep; }
}

// 배선 다듬기 (F11): 손으로 그린 계단 배선 → 0/45/90° 로 반듯하게, 쓸모없는 비아 지우기, 연결·간격 유지
Console.WriteLine("== 배선 다듬기 (TrackTidy)");
{
    var bt = b.DeepClone();
    int Clr(Board x) => Drc.Run(x).Count(e => e.Type != "unrouted");
    int Unrouted(Board x) => Connectivity.Compute(x).Rats.Count;
    // 패드 2개짜리 신호 넷 하나를 골라 배선을 지우고 계단 모양으로 다시 그림 (TOP)
    var net2 = bt.Nets.Where(n => n.Pads.Count == 2 && !bt.IsPowerNet(n)).OrderByDescending(n =>
    { var a = bt.PadWorld(n.Pads[0].Comp, n.Pads[0].Pad); var c = bt.PadWorld(n.Pads[1].Comp, n.Pads[1].Pad); return Math.Abs(a.X - c.X) + Math.Abs(a.Y - c.Y); }).First();
    var pa = bt.PadWorld(net2.Pads[0].Comp, net2.Pads[0].Pad); var pb = bt.PadWorld(net2.Pads[1].Comp, net2.Pads[1].Pad);
    bt.Tracks.RemoveAll(t => t.Net == net2.Id); bt.Vias.RemoveAll(v => v.Net == net2.Id);
    int n = 8; double sx = (pb.X - pa.X) / n, sy = (pb.Y - pa.Y) / n;
    var pts = new List<(double x, double y)> { (pa.X, pa.Y) };
    for (int i = 0; i < n; i++) { var (x, y) = pts[^1]; pts.Add((x + sx, y)); pts.Add((x + sx, y + sy)); }
    pts[^1] = (pb.X, pb.Y);
    var mine = new List<Track>();
    for (int i = 0; i + 1 < pts.Count; i++) { var t = new Track { Net = net2.Id, Layer = 0, W = 0.254, X1 = pts[i].x, Y1 = pts[i].y, X2 = pts[i + 1].x, Y2 = pts[i + 1].y, Locked = true }; bt.Tracks.Add(t); mine.Add(t); }
    // 계단 가운데에 쓸모없는 비아 (TOP 트랙만 닿음)
    var mid = pts[pts.Count / 2];
    bt.Vias.Add(new Via { Net = net2.Id, X = mid.x, Y = mid.y, D = 0.6, Drill = 0.3 });
    // 겹친 트랙 하나
    bt.Tracks.Add(new Track { Net = net2.Id, Layer = 0, W = 0.254, X1 = pts[0].x, Y1 = pts[0].y, X2 = pts[1].x, Y2 = pts[1].y });
    int clr0 = Clr(bt), un0 = Unrouted(bt), tr0 = bt.Tracks.Count(t => t.Net == net2.Id);
    var res = TrackTidy.Tidy(bt, bt.Tracks.Where(t => t.Net == net2.Id).ToList(), bt.Vias.Where(v => v.Net == net2.Id).ToList());
    var after = bt.Tracks.Where(t => t.Net == net2.Id).ToList();
    Check(res.Changed && after.Count < tr0, $"계단 배선 다듬기 ({net2.Name} {pa.Comp.Ref}.{pa.Name}↔{pb.Comp.Ref}.{pb.Name}): {res.Summary()}");
    Check(after.All(TrackTidy.IsOctilinear), $"다듬은 뒤 모든 선분이 0/45/90° (선분 {after.Count}개)");
    Check(!bt.Vias.Any(v => v.Net == net2.Id) && res.ViasRemoved == 1, "한쪽 레이어에만 닿은 비아 지움");
    Check(res.Duplicates >= 1, $"겹친 트랙 지움 ({res.Duplicates})");
    Check(ManualRoute.Connected(bt, net2.Id, pa.CompIndex, pa.Idx, pb.CompIndex, pb.Idx) && Unrouted(bt) == un0, "다듬은 뒤에도 두 핀이 이어져 있음, 미연결 수 그대로");
    Check(Clr(bt) <= clr0, $"간격 오류가 늘지 않음 ({clr0} → {Clr(bt)})");
    Check(after.All(t => t.Locked), "수동(잠금) 배선은 다듬은 뒤에도 잠금 유지");
    // 다른 배선이 없는 보드에서는 계단이 몇 토막으로 줄어듦 (곧게 펴기)
    var be = bt.DeepClone();
    be.Tracks.RemoveAll(t => t.Net == net2.Id); be.Vias.Clear(); be.Tracks.RemoveAll(t => t.Net != net2.Id);
    foreach (var (x, y, x2, y2) in pts.Zip(pts.Skip(1), (p, q) => (p.x, p.y, q.x, q.y))) be.Tracks.Add(new Track { Net = net2.Id, Layer = 0, W = 0.254, X1 = x, Y1 = y, X2 = x2, Y2 = y2 });
    int ce = Clr(be);
    var re = TrackTidy.Tidy(be, be.Tracks.ToList());
    Check(be.Tracks.Count <= 6 && be.Tracks.All(TrackTidy.IsOctilinear) && Clr(be) <= ce, $"막힌 데 없으면 계단 {pts.Count - 1}토막 → {be.Tracks.Count}토막: {re.Summary()}");
    var again = TrackTidy.Tidy(bt, after);
    Check(!again.Changed, "한 번 더 다듬으면 바뀌는 것 없음: " + again.Summary());

    // 스루홀 패드 위 비아는 지움
    var th = bt.AllPads().First(p => !p.Smd && p.Net != 0);
    bt.Vias.Add(new Via { Net = th.Net, X = th.X, Y = th.Y, D = 0.6, Drill = 0.3 });
    var vr = TrackTidy.Tidy(bt, new List<Track>(), new[] { bt.Vias[^1] });
    Check(vr.ViasRemoved == 1, $"스루홀 패드({th.Comp.Ref}.{th.Name}) 위 비아 지움");

    // 0/45/90° 가 아닌 선분 하나 → 고침 (또는 막혔으면 그대로)
    var bo = b.DeepClone();
    var net3 = bo.NetById(net2.Id)!;
    bo.Tracks.RemoveAll(t => t.Net == net3.Id); bo.Vias.RemoveAll(v => v.Net == net3.Id);
    bo.Tracks.Add(new Track { Net = net3.Id, Layer = 0, W = 0.254, X1 = pa.X, Y1 = pa.Y, X2 = pb.X, Y2 = pb.Y });
    int clr3 = Clr(bo);
    var r3 = TrackTidy.Tidy(bo, bo.Tracks.Where(t => t.Net == net3.Id).ToList());
    Check(Clr(bo) <= clr3 && ManualRoute.Connected(bo, net3.Id, pa.CompIndex, pa.Idx, pb.CompIndex, pb.Idx), $"비뚤어진 선분 다듬기: {r3.Summary()}, 간격 오류 {clr3} → {Clr(bo)}");

    // 자동배선 보드 전체 다듬기: 간격 오류·미연결이 늘지 않음
    var ba = b.DeepClone();
    int ca = Clr(ba), ua = Unrouted(ba);
    var rAll = TrackTidy.TidyAll(ba);
    if (ba.Pours.Count > 0) PourFiller.Fill(ba);
    Check(Clr(ba) <= ca && Unrouted(ba) <= ua, $"보드 전체 다듬기: {rAll.Summary()} — 간격 오류 {ca} → {Clr(ba)}, 미연결 {ua} → {Unrouted(ba)}");
}

Console.WriteLine("\n[6a~6f] v0.18.0 일반 PCB 기능 (티어드롭·페이스트·BOM/CPL·금지 영역·둥근 모서리)");
{
    // 샘플 보드를 스루홀 위주로 키워 배선
    var tb = Board.Create(Edif.Parse(Samples.BlinkerEdf())); tb.Rules.PourNets = "";
    Placer.Place(tb, true); Router.RouteAll(tb);
    int clr0 = Drc.Run(tb).Count(e => e.Type is "clearance" or "edge");
    var c0 = Connectivity.Compute(tb);
    // [6a] 티어드롭
    var tr = Teardrops.Add(tb);
    int nTear = tb.Tracks.Count(t => t.Tear);
    var c1 = Connectivity.Compute(tb);
    int clr1 = Drc.Run(tb).Count(e => e.Type is "clearance" or "edge");
    Check(nTear > 0 && tr.Pads + tr.Vias > 0, $"[6a] {tr.Summary()}");
    Check(c1.Done == c0.Done && clr1 <= clr0, $"[6a] 티어드롭 뒤 연결 {c0.Done} → {c1.Done}, 간격 오류 {clr0} → {clr1}");
    Check(tb.Tracks.Where(t => t.Tear).All(t => tb.AllPads().Any(p => p.Net == t.Net && Geom.PadSegDist(p, t.X1, t.Y1, t.X1, t.Y1) <= 0) || tb.Vias.Any(v => v.Net == t.Net && Math.Sqrt((v.X - t.X1) * (v.X - t.X1) + (v.Y - t.Y1) * (v.Y - t.Y1)) <= v.D / 2)),
        "[6a] 티어드롭 보조 트랙은 모두 자기 넷 패드·비아 안에서 시작");
    var tr2 = Teardrops.Add(tb);
    Check(tb.Tracks.Count(t => t.Tear) == nTear && tr2.Removed == nTear, "[6a] 다시 넣으면 예전 것을 지우고 같은 수로 새로 만듦");
    Check(Board.Deserialize(tb.Serialize()).Tracks.Count(t => t.Tear) == nTear, "[6a] 티어드롭 저장/불러오기");
    var td = tb.DeepClone(); var rTidy = TrackTidy.TidyAll(td);
    Check(td.Tracks.All(t => !t.Tear) && rTidy.TearsRemoved == nTear, "[6a] 보드 전체 다듬기는 티어드롭을 먼저 지움");
    Check(Teardrops.Remove(tb) == nTear && tb.Tracks.All(t => !t.Tear), "[6a] 티어드롭 지우기");
    // 파인피치(0.3mm 폭 패드)에는 안 넣음
    var fp = new Board { Width = 20, Height = 20 };
    fp.Nets.Add(new Net { Id = 1, Name = "A" });
    var fc = new Component { Ref = "U1", FpName = "X", X = 10, Y = 10, Fp = new Footprint { Pads = { new PadDef { Name = "1", W = 0.3, H = 1.5, Smd = true } }, Courtyard = new RectD(-1, -1, 1, 1) }, PadNet = new[] { 1 } };
    fp.Components.Add(fc); fp.Nets[0].Pads.Add(new PadRef(0, 0));
    fp.Tracks.Add(new Track { Net = 1, Layer = 0, X1 = 10, Y1 = 10, X2 = 10, Y2 = 4, W = 0.254 });
    Check(Teardrops.Add(fp).Tracks == 0, "[6a] 좁은 패드(트랙 폭과 비슷)에는 티어드롭 안 넣음");
    fc.Fp.Pads[0].W = 1.6; fc.Fp.Pads[0].H = 1.6; fc.Fp.Pads[0].Shape = PadShape.Circle;
    var big = Teardrops.Add(fp);
    Check(big.Pads == 1 && fp.Tracks.Where(t => t.Tear).All(t => t.Y2 < 10 - 0.8 && t.Y2 >= 10 - 0.8 - 2.01), $"[6a] 둥근 1.6mm 패드: 티어드롭 {big.Tracks}개, 패드 위쪽 트랙 위에서 끝남");

    // [6b] 솔더 페이스트 레이어
    var g = Gerber.ExportAll(tb);
    bool anySmdTop = tb.AllPads().Any(p => p.Smd && p.Side == 0);
    Check(!anySmdTop || (g.Keys.Any(k => k.EndsWith(".GTP")) && g.First(kv => kv.Key.EndsWith(".GTP")).Value.Contains("Paste,Top")), "[6b] SMD 패드가 있으면 GTP(상면 페이스트) 출력");
    var sm = new Board { Width = 20, Height = 20 }; sm.Nets.Add(new Net { Id = 1, Name = "A" });
    sm.Components.Add(new Component { Ref = "R1", FpName = "X", X = 5, Y = 5, Fp = new Footprint { Pads = { new PadDef { Name = "1", W = 1, H = 0.8, Smd = true }, new PadDef { Name = "2", X = 3, W = 1.6, H = 1.6, Drill = 0.9, Shape = PadShape.Circle } }, Courtyard = new RectD(-1, -1, 4, 1) }, PadNet = new[] { 1, 1 } });
    sm.Rules.PasteMargin = -0.05;
    var gs = Gerber.ExportAll(sm);
    var gtp = gs.First(kv => kv.Key.EndsWith(".GTP")).Value;
    Check(gtp.Contains("R,0.9000X0.7000") && !gtp.Contains("C,1.6") && !gs.Keys.Any(k => k.EndsWith(".GBP")), "[6b] 페이스트는 SMD 패드만, 여유 -0.05 반영 (1×0.8 → 0.9×0.7), BOTTOM SMD 없으면 GBP 없음");
    sm.Rules.MaskMargin = 0.05;
    Check(Gerber.ExportAll(sm).First(kv => kv.Key.EndsWith(".GTS")).Value.Contains("R,1.1000X0.9000"), "[6b] 솔더마스크 여유 설정 (0.05 → 1.1×0.9)");

    // [6c] BOM / CPL
    var bom = Assembly.BomCsv(tb); var cplTxt = Assembly.CplCsv(tb);
    int nParts = Assembly.Parts(tb).Count();
    var bomQty = bom.Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Skip(1).Sum(l => int.Parse(System.Text.RegularExpressions.Regex.Match(l, @",(\d+),(Top|Bottom|Top\+Bottom)$").Groups[1].Value));
    Check(bom.StartsWith("Comment,Designator,Footprint,Quantity") && bomQty == nParts, $"[6c] BOM: 부품 {nParts}개 = 수량 합 {bomQty}, {Assembly.BomRows(tb).Count}줄");
    Check(cplTxt.Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Length == nParts + 1 && cplTxt.Contains("Mid X") && cplTxt.Contains("mm,Top,"), "[6c] CPL: 부품마다 한 줄 (Designator, Mid X/Y mm, Layer, Rotation)");
    var rc = new Component { Ref = "Q1", Rot = 90 };
    Check(Assembly.CplRotation(rc) == 270 && Assembly.CplRotation(new Component { Rot = 0 }) == 0, "[6c] CPL 회전: 화면 시계 방향 90° → 반시계 표준 270°");
    var refsSorted = Assembly.BomRows(tb).SelectMany(r => r.refs).ToList();
    Check(string.Compare(Assembly.NaturalKey("R2"), Assembly.NaturalKey("R10"), StringComparison.Ordinal) < 0, "[6c] 부품 번호 자연 정렬 (R2 < R10)");
    var tmp = Path.Combine(Path.GetTempPath(), "ypcb_asm_test.csv");
    var wrote = Assembly.Write(tb, tmp);
    Check(wrote.Count == 2 && wrote.All(File.Exists) && File.ReadAllBytes(wrote[0])[0] == 0xEF, "[6c] BOM·CPL 파일 쓰기 (UTF-8 BOM 포함)");
    foreach (var w in wrote) File.Delete(w);

    // [6d] 동박 금지 영역: 배선·동박이 피하고, 부품은 허용, Gerber 외곽에 안 나감
    var kb = Board.Create(Edif.Parse(Samples.BlinkerEdf())); kb.Rules.PourNets = "GND:B";
    Placer.Place(kb, true);
    var ko = Cutout.Rect(kb.Width * 0.35, kb.Height * 0.3, kb.Width * 0.65, kb.Height * 0.7); ko.Keepout = true;
    kb.Cutouts.Add(ko);
    Router.RouteAll(kb); PourFiller.Fill(kb);
    double m = kb.Rules.EdgeClear - 1e-3;
    // 금지 영역 안·가장자리에 놓인 패드로 들어가는 배선은 어쩔 수 없음 → 그 패드에서 2mm 안의 트랙은 빼고 봄
    var padsIn = kb.AllPads().Where(p => ko.PadDist(p) < m + 0.5).ToList();
    bool NearPadIn(Track t) => padsIn.Any(p => p.Net == t.Net && (Math.Abs(p.X - t.X1) + Math.Abs(p.Y - t.Y1) < 2.5 || Math.Abs(p.X - t.X2) + Math.Abs(p.Y - t.Y2) < 2.5));
    bool trkOut = kb.Tracks.All(t => NearPadIn(t) || ko.SegDist(t.X1, t.Y1, t.X2, t.Y2) - t.W / 2 >= m) && kb.Vias.All(v => ko.Dist(v.X, v.Y) - v.D / 2 >= m);
    bool pourOut = kb.Pours.All(q => q.Rects.All(r => { for (int j = r[1]; j <= r[3]; j++) for (int i = r[0]; i <= r[2]; i++) if (ko.Dist(i * q.G, j * q.G) < m) return false; return true; }));
    Check(trkOut && pourOut, $"[6d] 금지 영역: 트랙·비아·동박 채우기가 들어가지 않음 (영역 안 패드 {padsIn.Count}개로 가는 배선만 예외)");
    var placeErr = Drc.Run(kb).Where(e => e.Type == "placement" && e.Msg.Contains("금지")).ToList();
    Check(placeErr.Count == 0 && !Cutout.RectHits(kb.Cutouts, new RectD(ko.X1 + 1, ko.Y1 + 1, ko.X1 + 2, ko.Y1 + 2), 0.5), "[6d] 금지 영역 안 부품은 허용 (DRC placement 없음, 배치 충돌 아님)");
    var gko = Gerber.ExportAll(kb).First(kv => kv.Key.EndsWith(".GKO")).Value;
    Check(gko.Split('\n').Count(l => l.EndsWith("D01*")) == 4, "[6d] 금지 영역은 Gerber 외곽(GKO)에 안 나감");
    var kt = new Track { Net = kb.Nets[0].Id, Layer = 0, X1 = (ko.X1 + ko.X2) / 2, Y1 = ko.Y1 + 1, X2 = (ko.X1 + ko.X2) / 2, Y2 = ko.Y2 - 1, W = 0.25 };
    kb.Tracks.Add(kt);
    Check(Drc.Run(kb).Any(e => e.Type == "edge" && e.Msg.Contains("금지 영역")), "[6d] 금지 영역 안 트랙은 DRC 'edge' 오류");
    kb.Tracks.Remove(kt);
    Check(Board.Deserialize(kb.Serialize()).Cutouts.Single().Keepout, "[6d] 금지 영역 저장/불러오기");

    // [6e] 둥근 모서리
    var rb = Board.Create(Edif.Parse(Samples.BlinkerEdf())); rb.Rules.PourNets = "GND:B"; rb.Rules.CornerRadius = 3;
    Placer.Place(rb, true); Router.RouteAll(rb); PourFiller.Fill(rb);
    double Rr = 3; var cc = new[] { (Rr, Rr), (rb.Width - Rr, Rr), (rb.Width - Rr, rb.Height - Rr), (Rr, rb.Height - Rr) };
    bool InCornerZone(double x, double y, double need) => cc.Any(c => Math.Abs(x - c.Item1) >= 0 && ((x < Rr && y < Rr && c == cc[0]) || (x > rb.Width - Rr && y < Rr && c == cc[1]) || (x > rb.Width - Rr && y > rb.Height - Rr && c == cc[2]) || (x < Rr && y > rb.Height - Rr && c == cc[3])) && Math.Sqrt((x - c.Item1) * (x - c.Item1) + (y - c.Item2) * (y - c.Item2)) > Rr - need);
    bool pourOk = rb.Pours.All(q => q.Rects.All(r => { for (int j = r[1]; j <= r[3]; j++) for (int i = r[0]; i <= r[2]; i++) if (InCornerZone(i * q.G, j * q.G, rb.Rules.EdgeClear - 0.01)) return false; return true; }));
    Check(rb.CornerCutouts().Count == 4 && pourOk, "[6e] 둥근 모서리 R3: 동박이 둥근 외곽 여유를 지킴");
    Check(!Drc.Run(rb).Any(e => e.Msg.Contains("둥근 모서리") && e.Type != "edge") && Drc.Run(rb).Count(e => e.Type is "edge" or "placement") == 0, "[6e] 둥근 모서리 보드 DRC 외곽·배치 오류 0");
    var gk = Gerber.ExportAll(rb).First(kv => kv.Key.EndsWith(".GKO")).Value;
    Check(gk.Split('\n').Count(l => l.EndsWith("D01*")) > 40 && !gk.Contains("X0Y0D") && !gk.Contains("X0Y0"), "[6e] GKO 외곽: 원호를 선분으로 (꼭짓점 (0,0) 없음)");
    var op = rb.OutlinePts();
    Check(op.All(p => p.x >= -1e-9 && p.y >= -1e-9 && p.x <= rb.Width + 1e-9 && p.y <= rb.Height + 1e-9) && !op.Any(p => p.x < 1e-6 && p.y < 1e-6), "[6e] 외곽 점은 보드 안, 모서리 점 없음");
    var pc = new Component { Ref = "X1", X = 1.2, Y = 1.2, Fp = new Footprint { Courtyard = new RectD(-0.5, -0.5, 0.5, 0.5) } };
    Check(Cutout.RectHits(rb.CopperCutouts(), Board.Courtyard(pc), 0.5) && !Cutout.RectHits(rb.Cutouts, Board.Courtyard(pc), 0.5), "[6e] 모서리 조각 안 부품은 배치 충돌");
    Check(Board.Deserialize(rb.Serialize()).Rules.CornerRadius == 3 && Board.Deserialize(rb.Serialize()).Cutouts.Count == 0, "[6e] 반지름 저장, 모서리 조각은 저장 안 함");
}

// [6f] YPC20A·DUTCHCOFFEE 거버 기준 기본 풋프린트 (2026-12-06)
{
    Console.WriteLine("[6f] 거버 기준 기본 풋프린트");
    var yStd = FootprintGen.Standard();
    Footprint YG(string n) => yStd.First(f => f.Name == n);
    var yR = YG("R2012");
    Check(yR.Pads.Count == 2 && Math.Abs(yR.Pads[1].X - yR.Pads[0].X - 2.032) < 1e-6 && yR.Pads[0].W == 1.016 && yR.Pads[0].H == 1.27, "[6f] R2012 = 패드 1.016 × 1.27, 간격 2.032");
    Check(Math.Abs(YG("TT3216").Pads[1].X - YG("TT3216").Pads[0].X - 2.794) < 1e-6 && YG("C1206").Pads[0].H == 2.032, "[6f] 3216 = 패드 1.27 × 2.032, 간격 2.794");
    var ySo = YG("SOIC8");
    Check(ySo.Pads.Count == 8 && Math.Abs(ySo.Pads[7].X - ySo.Pads[0].X - 6.096) < 1e-6 && ySo.Pads[0].Shape == PadShape.Oval, "[6f] SOIC8 열 간격 6.096, 둥근 끝 패드");
    var yQ = YG("LQFP100");
    Check(yQ.Pads.Count == 100 && Math.Abs(yQ.Pads[50].X - yQ.Pads[0].X - 16.2) < 1e-6 && yQ.Pads[0].Y < yQ.Pads[1].Y, "[6f] LQFP100 패드 줄 간격 16.2, 1번 왼쪽 위에서 아래로");
    Check(YG("QFN24").Pads.Count == 25 && YG("SOIC8-EP").Pads.Count == 9 && YG("HTSSOP16").Pads.Count == 17, "[6f] 노출 패드 (QFN24 25번, SOIC8-EP 9번, HTSSOP16 17번)");
    Check(YG("DB9M").Pads.Count == 11 && YG("DB26HD").Pads.Count == 28 && YG("RJ45-RT7-114AAG1A").Pads.Count == 16 && YG("HDR2X20").Pads.Count == 40, "[6f] 커넥터 핀 수 (DB9M, DB26HD, RJ45, HDR2X20)");
    Check(yStd.GroupBy(f => f.Name.ToUpperInvariant()).All(g => g.Count() == 1), "[6f] 기본 풋프린트 이름 중복 없음");
    var ySave = FootprintLibrary.Current;
    FootprintLibrary.Current = new FootprintLibrary(); FootprintLibrary.Current.AddStandard();
    Check(Footprints.Guess("U14", "TLP290", 4) == "SO4" && Footprints.Guess("PC1", "AQY212S", 4) == "SOP4" && Footprints.Guess("U10", "A4950E/SO8", 9) == "SOIC8-EP"
        && Footprints.Guess("Q2", "S8550/SOT-23", 3) == "SOT23-BCE" && Footprints.Guess("U2", "AT24C04/SO-08", 8) == "SOIC8" && Footprints.Guess("J3", "5EHDRC(2P)", 2) == "5EHDRC-02P"
        && Footprints.Guess("P1", "CONNECTOR DB9M", 9) == "DB9M" && Footprints.Guess("R1", "10K", 2) == "R2012", "[6f] 값으로 풋프린트 추정 (TLP290 → SO4, A4950E → SOIC8-EP, SO-08 → SOIC8 …)");
    var yAl = Footprints.TryMake("SOT-23");
    Check(yAl != null && yAl.Pads.Count == 3 && Math.Abs(yAl.Pads[0].H - 1.397) < 1e-6, "[6f] 'SOT-23' 표기도 라이브러리 SOT23 모양");
    // 예전 기본(v0.18.0) 그대로인 것만 새 모양으로: 지문이 맞는 예전 R2012 는 바뀌고, 직접 고친 SOIC8 은 그대로
    var yUp = new FootprintLibrary(); yUp.AddStandard();
    var yMine = FootprintLibrary.Clone(yUp.Find("SOIC8")!); yMine.Pads[0].W = 2.5; yUp.Put(yMine);
    int yN = yUp.UpgradeStandard();
    Check(yN == 0 && yUp.Find("SOIC8")!.Pads[0].W == 2.5, "[6f] 직접 고친 풋프린트는 바꾸지 않음");
    Check(new[] { "C0402", "C0603", "C0805", "C1005", "C1206", "C1608", "C2012", "C3216" }.All(n => YG(n).Arcs.Count == 4 && YG(n).Silk.Any(s => s[0] == 0 && s[2] == 0 && s[1] < 0 && s[3] > 0)),
          "[6f] 칩 콘덴서 실크 = 둥근 외곽 + 가운데 선 (C0402~C3216)");
    // v0.19.2 극성 표시: 1번 점은 몸체 안쪽, 다이오드 K·탄탈 + 쪽 굵은 선(3줄), 기호
    {
        int VLines(Footprint f, Func<double, bool> at) => f.Silk.Count(q => Math.Abs(q[0] - q[2]) < 1e-9 && Math.Abs(q[1] - q[3]) > 0.3 && at(q[0]));
        double PadL(Footprint f) => f.Pads.Min(q => q.X - q.W / 2);
        double PadR(Footprint f) => f.Pads.Max(q => q.X + q.W / 2);
        bool HasPlus(Footprint f) => f.Silk.Any(h => Math.Abs(h[1] - h[3]) < 1e-9 && f.Silk.Any(v => Math.Abs(v[0] - v[2]) < 1e-9 && Math.Abs(v[0] - (h[0] + h[2]) / 2) < 0.003 && Math.Abs((v[1] + v[3]) / 2 - h[1]) < 0.003 && Math.Abs(Math.Abs(v[1] - v[3]) - Math.Abs(h[0] - h[2])) < 0.003));
        var dio = new[] { "SOD123", "SOD323", "SMA", "SMB", "SMC", "LED2012" };
        Check(dio.All(n => { var f = YG(n); return VLines(f, x => x > PadR(f)) >= 3 && VLines(f, x => x < PadL(f)) == 1 && f.Silk.Count(q => q[0] > PadL(f) && q[2] < PadR(f) && q[0] < 0 && q[2] > 0) >= 2; }),
              "[6f] 다이오드 실크: K 쪽 굵은 선(3줄), A 쪽 가는 선, 패드 사이 ▶| 기호 (SOD123·SOD323·SMA·SMB·SMC·LED2012)");
        var tt = new[] { "TT3216", "TT3528", "TT6032", "TT7343", "TT7361" };
        Check(tt.All(n => { var f = YG(n); return VLines(f, x => x < PadL(f)) >= 3 && VLines(f, x => x > PadR(f)) == 1 && HasPlus(f); }),
              "[6f] 탄탈 실크: + 쪽 굵은 선(3줄), - 쪽 가는 선, '+' 기호");
        Check(new[] { "4PI", "5PI", "6.3PI", "8PI", "10PI" }.All(n => { var f = YG(n); double top = f.Silk.Min(q => Math.Min(q[1], q[3])); return HasPlus(f) && f.Silk.Where(q => Math.Abs(q[1] - q[3]) < 1e-9 && q[0] != q[2]).Any(q => q[1] > top + 0.1 && q[0] < 0); }),
              "[6f] 전해 콘덴서 '+' 기호는 몸체 안쪽");
        bool DotInside(Footprint f)
        {
            var d = f.Arcs.Where(a => a[2] <= 0.4 && a[4] >= 359).ToList();
            double x1 = f.Silk.Min(q => Math.Min(q[0], q[2])), x2 = f.Silk.Max(q => Math.Max(q[0], q[2])), y1 = f.Silk.Min(q => Math.Min(q[1], q[3])), y2 = f.Silk.Max(q => Math.Max(q[1], q[3]));
            return d.Count == 1 && d[0][0] > x1 && d[0][0] < x2 && d[0][1] > y1 && d[0][1] < y2;
        }
        Check(new[] { "SOIC8", "TSSOP16", "SO4", "SOIC8-EP", "SOT23-5", "SOT23-6", "SC70-5", "QFN24" }.All(n => DotInside(YG(n))), "[6f] 1번 핀 점은 몸체 실크 안쪽 (SOIC8·TSSOP16·SO4·SOT23-5·SC70-5·QFN24 …)");
        Check(new[] { "R2012", "C2012", "R1608", "C1005", "L2012", "SOD123", "TT3216", "6.3PI" }.All(n => Gerber.Pin1Spot(YG(n)) == null) && Gerber.Pin1Spot(YG("SOIC8")) == null && Gerber.Pin1Spot(YG("SOT23")) is { } s23
              && YG("R2012").Arcs.All(a => a[2] > 0.4), "[6f] 방향 없는 2단자(R·C·L)는 1번 점 없음, 점이 있는 풋프린트는 Gerber 가 또 찍지 않음, SOT23 은 안쪽에 찍음");
    }
    FootprintLibrary.Current = ySave;
}

Console.WriteLine(failures == 0 ? "\n전체 통과" : $"\n실패 {failures}건");
return failures == 0 ? 0 : 1;

static Netlist StressNetlist(int seed)
{
    long s = seed;
    double Rnd() { s = s * 16807 % 2147483647; return s / 2147483647.0; }
    List<string> Pins(int n) => Enumerable.Range(1, n).Select(i => i.ToString()).ToList();
    var nl = new Netlist { Design = "stress" };
    for (int i = 1; i <= 6; i++) nl.Components.Add(new NlComponent { Ref = "U" + i, Value = "IC", Footprint = "SOIC14", Pins = Pins(14) });
    nl.Components.Add(new NlComponent { Ref = "U7", Value = "MCU", Footprint = "TQFP32", Pins = Pins(32) });
    for (int i = 1; i <= 20; i++) nl.Components.Add(new NlComponent { Ref = "R" + i, Value = "1k", Footprint = "R0603", Pins = Pins(2) });
    for (int i = 1; i <= 10; i++) nl.Components.Add(new NlComponent { Ref = "C" + i, Value = "100n", Footprint = "C0603", Pins = Pins(2) });
    nl.Components.Add(new NlComponent { Ref = "J1", Value = "H", Footprint = "HDR1X10", Pins = Pins(10) });
    nl.Components.Add(new NlComponent { Ref = "J2", Value = "H", Footprint = "HDR2X5", Pins = Pins(10) });
    var gnd = new NlNet { Name = "GND" }; var vcc = new NlNet { Name = "VCC" };
    for (int i = 1; i <= 6; i++) { gnd.Nodes.Add(new NlNode { Ref = "U" + i, Pin = "7" }); vcc.Nodes.Add(new NlNode { Ref = "U" + i, Pin = "14" }); }
    for (int i = 1; i <= 10; i++) { gnd.Nodes.Add(new NlNode { Ref = "C" + i, Pin = "2" }); vcc.Nodes.Add(new NlNode { Ref = "C" + i, Pin = "1" }); }
    nl.Nets.Add(gnd); nl.Nets.Add(vcc);
    var used = new HashSet<string>(nl.Nets.SelectMany(n => n.Nodes.Select(x => x.Ref + "." + x.Pin)));
    var free = nl.Components.SelectMany(c => c.Pins.Select(p => new NlNode { Ref = c.Ref, Pin = p })).Where(x => !used.Contains(x.Ref + "." + x.Pin)).ToList();
    for (int i = free.Count - 1; i > 0; i--) { int j = (int)Math.Floor(Rnd() * (i + 1)); (free[i], free[j]) = (free[j], free[i]); }
    int k = 0, ni = 1;
    while (k < free.Count - 1 && ni <= 80) { int n = 2 + (int)Math.Floor(Rnd() * 3); nl.Nets.Add(new NlNet { Name = "S" + ni++, Nodes = free.Skip(k).Take(n).ToList() }); k += n; }
    return nl;
}
