// yPCBArtwork - 보드 데이터 모델
// 좌표: mm, 원점 = 보드 좌상단, y 아래 방향 (Gerber 출력 시 뒤집음)
// 레이어: 0 = TOP, 1 = BOTTOM
using System.Text.Json;
using System.Text.Json.Serialization;

namespace YPcb.Core;

public enum PadShape { Rect, Circle, Oval }

public class PadDef
{
    public string Name = "";
    public double X, Y, W, H, Drill;
    public PadShape Shape;
    public bool Smd;
}

public struct RectD
{
    public double X1, Y1, X2, Y2;
    public RectD(double x1, double y1, double x2, double y2) { X1 = x1; Y1 = y1; X2 = x2; Y2 = y2; }
    public readonly bool Contains(double x, double y) => x >= X1 && x <= X2 && y >= Y1 && y <= Y2;
}

/// <summary>실크 글자: 가운데 (X, Y), 높이 H mm, 회전 0/90/180/270</summary>
public class SilkText
{
    public string Text = "";
    public double X, Y, H = 1.5;
    public int Rot;
    /// <summary>BOTTOM 실크에 넣음 (아래에서 읽도록 거울 글자)</summary>
    public bool Bottom;
}

/// <summary>배치 영역: 사각형 + 묶인 부품 (Ref). 영역을 옮기면 묶인 부품도 함께 움직임</summary>
public class PlaceRegion
{
    public string Name = "";
    public string Net = "";            // 전원 넷 이름 ("" = 나머지)
    public double X1, Y1, X2, Y2;
    public List<string> Refs = new();
    [JsonIgnore] public RectD Rect { get => new(X1, Y1, X2, Y2); set { X1 = Math.Round(value.X1, 4); Y1 = Math.Round(value.Y1, 4); X2 = Math.Round(value.X2, 4); Y2 = Math.Round(value.Y2, 4); } }
}

public class Footprint
{
    public string Name = "";
    public List<PadDef> Pads = new();
    public List<double[]> Silk = new();   // [x1,y1,x2,y2]
    // 실크 원/원호: [중심x, 중심y, 반지름, 시작각°, 회전각°] (y 아래 방향 좌표 기준이라 양의 각도 = 화면에서 시계 방향, 360 = 원)
    public List<double[]> Arcs = new();
    public RectD Courtyard;

    /// <summary>실크 전체를 선분으로 (원호는 잘게 나눔) — 화면/Gerber/외곽 계산용</summary>
    public IEnumerable<double[]> SilkLines()
    {
        foreach (var s in Silk) yield return s;
        foreach (var a in Arcs ?? new())
            foreach (var s in ArcSegments(a[0], a[1], a[2], a[3], a[4])) yield return s;
    }

    public static IEnumerable<double[]> ArcSegments(double cx, double cy, double r, double startDeg, double sweepDeg)
    {
        int n = Math.Max(4, (int)Math.Ceiling(Math.Abs(sweepDeg) / 360 * (r < 0.5 ? 16 : 48)));
        double a0 = startDeg * Math.PI / 180, da = sweepDeg * Math.PI / 180 / n;
        for (int i = 0; i < n; i++)
        {
            double t0 = a0 + da * i, t1 = a0 + da * (i + 1);
            yield return new[] { cx + r * Math.Cos(t0), cy + r * Math.Sin(t0), cx + r * Math.Cos(t1), cy + r * Math.Sin(t1) };
        }
    }
}

public class Component
{
    public string Ref = "", Value = "", FpName = "";
    public Footprint Fp = new();
    public Dictionary<string, string> PinMap = new();      // 회로도 핀 → 패드 이름
    public int[] PadNet = Array.Empty<int>();
    public List<string> Pins = new();                       // 회로도 핀 (물리 번호)
    public Dictionary<string, int> PinNet = new();          // 회로도 핀 → 넷 id
    public bool FpGuessed;                                  // PCB Footprint 속성이 없어 추정함
    public double X, Y;
    public int Rot;
    public bool Locked;
    /// <summary>BOTTOM 면에 실장 (위에서 볼 때 풋프린트 좌우 뒤집힘, SMD 패드·실크는 BOTTOM 레이어)</summary>
    public bool Bottom;
    /// <summary>회로도에 없는 보드 전용 부품 (고정홀 등). 회로도 다시 읽기 때 그대로 남김</summary>
    public bool BoardOnly;
    /// <summary>레퍼런스 글자 위치: 부품 원점에서 글자 가운데까지 (부품 좌표계, 부품과 함께 돎). null = 기본 (부품 왼쪽 위 바깥)</summary>
    public double? RefDx, RefDy;
    /// <summary>레퍼런스 글자 방향 (보드 기준 0 = 가로, 90 = 세로, 아래에서 위로 읽음)</summary>
    public int RefRot;
    /// <summary>레퍼런스 글자 높이 mm (0 = 기본 1.0)</summary>
    public double RefH;
}

/// <summary>스왑 이력 한 줄: 두 핀의 넷을 맞바꿈 (채널 스왑은 핀 하나씩 넷이 바뀐 기록)</summary>
public class SwapRecord
{
    public DateTime Time;
    public string Kind = "핀";                 // "핀", "채널", "넷"(핀 넷 바꾸기), "회로도"(다시 읽기)
    public string RefA = "", PinA = "", NetA = "";   // 바꾸기 전 A 핀의 넷
    public string RefB = "", PinB = "", NetB = "";   // 바꾸기 전 B 핀의 넷 (채널 스왑은 B 없음, NetB = 새 넷)
    public override string ToString() => Kind == "핀"
        ? $"{Time:yyyy-MM-dd HH:mm}  {RefA}.{PinA} ({NetA}) ↔ {RefB}.{PinB} ({NetB})"
        : $"{Time:yyyy-MM-dd HH:mm}  {Kind}  {RefA}.{PinA}: {NetA} → {NetB}";
}

public class PadRef
{
    public int Comp, Pad;
    public PadRef() { }
    public PadRef(int comp, int pad) { Comp = comp; Pad = pad; }
}

public class Net
{
    public int Id;
    public string Name = "";
    public List<PadRef> Pads = new();
}

public class Track
{
    public int Net, Layer;
    public double X1, Y1, X2, Y2, W;
    public bool Locked, Auto;
    /// <summary>티어드롭 (패드·비아로 들어가는 트랙 끝을 넓히는 보조 트랙). 티어드롭 넣기/지우기·자동배선·다듬기가 다시 만듦</summary>
    public bool Tear;
}

public class Via
{
    public int Net;
    public double X, Y, D, Drill;
    public bool Locked, Auto;
}

public class Rules
{
    public double NeckWidth = 0.2;   // 파인피치 패드 주변(1.2mm)에서 자동으로 줄이는 트랙폭
    public double TrackWidth = 0.254, PowerWidth = 0.6, Clearance = 0.2, ViaDia = 0.6, ViaDrill = 0.3;   // 10/8mil, 비아 0.6 (이전 YPC8 아트웍 실측)
    public double Grid = 0.254, EdgeClear = 0.5, ViaCost = 25, BendCost = 2;
    public int Layers = 2, Passes = 6, Iterations = 4;   // Layers: 1(BOTTOM 단면) / 2 / 4 (TOP, IN1, IN2, BOTTOM — 내층은 평면 전용)
    public double PlaceArea = 1.8;      // 자동 보드 크기: 부품 면적(+채널)의 몇 배
    public double PlaceSpacing = 1.0;   // 부품 간 배선 채널 배율
    public bool PlaceRows = true;       // 자동배치: 비슷한 회로(같은 부품 + 같은 종류 이웃, 3개 이상)를 일렬로
    public double PlaceEffort = 20;     // 자동배치: 후보 하나의 정밀 배치(담금질)에 쓸 시간(초), 0 = 건너뜀
    public bool PlaceRoles = true;      // 자동배치: 커넥터 전용·채널·풀업·바이패스 부품을 붙을 핀 옆에, CPU 핀 방향 고려
    public int PlaceTrials = 4;         // 자동배치: 만들어 볼 배치 후보 수 — 빠른 시험 배선으로 가장 잘 배선되는 것을 고름
    public string PowerNets = "GND,VCC,VIN,VDD,VSS,+5V,+3V3,+3.3V,+12V,AGND,DGND";
    /// <summary>전원별 묶어 배치: 묶을 전원 넷 이름 (우선순위 순, 쉼표). 비우면 자동</summary>
    public string PowerGroupOrder = "";
    // 동박 채우기: "넷:레이어" (T=TOP, B=BOTTOM). 비우면 사용 안 함
    public string PourNets = "GND:B";
    public double PourClearance = 0.3;
    public double PourBias = 0;
    public bool PourExclude = false;   // true: pour 넷은 트랙 배선에서 빼고 평면으로 연결 / false: 트랙으로도 배선한 뒤 남는 공간을 채움
    public bool ThermalRelief = true;  // 동박 채우기: 자기 넷 패드를 써멀 릴리프(둘레 비움 + 십자 스포크 4개)로 연결 / false: 통째로 덮음
    public double ThermalGap = 0;      // 써멀 패드 둘레 간격 (0 = 동박 여유와 같게)
    public double ThermalSpoke = 0.3;  // 써멀 스포크 폭 (패드보다 넓으면 패드 짧은 변으로 줄임)
    public bool PourFanout = false;    // SMD 패드 → 비아로 평면까지 내리기   // pour 레이어를 다른 넷이 쓸 때의 추가 비용 (평면을 덜 쪼개도록)
    // ── 제조 · 출력 (v0.18.0) ──
    public double CornerRadius = 0;    // 보드 네 모서리 둥글게 (반지름 mm, 0 = 직각)
    public double MaskMargin = 0.1;    // 솔더마스크 열림: 패드보다 한쪽으로 이만큼 크게 (mm)
    public double PasteMargin = 0;     // 솔더 페이스트(메탈 마스크): SMD 패드보다 한쪽으로 이만큼 크게 (음수 = 작게)
    public double TearLength = 1.0;    // 티어드롭 길이: 패드 가장자리에서 패드 폭 × 이 값 (최대 2mm)
    public double TearWidth = 0.9;     // 티어드롭 폭: 패드 폭 × 이 값
    public Rules Clone() => (Rules)MemberwiseClone();
}

/// <summary>부품 패드의 절대 좌표/크기 (런타임 계산값)</summary>
public class PadWorld
{
    public double X, Y, W, H, Drill;
    public PadShape Shape;
    public bool Smd;
    public string Name = "";
    public int Net;
    public Component Comp = null!;
    public int CompIndex, Idx;
    /// <summary>SMD 패드가 놓인 면 (0 TOP, 1 BOTTOM)</summary>
    public int Side;
    /// <summary>레이어 L 의 동박에 이 패드가 있는가 (관통 패드는 모든 층, SMD 는 자기 면만)</summary>
    public bool OnLayer(int L) => !Smd || L == Side;
}

public class Board
{
    public string Name = "untitled";
    public double Width = 60, Height = 40;
    public Rules Rules = new();
    public List<Component> Components = new();
    public List<Net> Nets = new();
    public List<Track> Tracks = new();
    public List<Via> Vias = new();
    public List<Pour> Pours = new();
    /// <summary>핀 스왑·채널 스왑 이력 (프로젝트 파일에 함께 저장, 회로도 역반영용)</summary>
    public List<SwapRecord> SwapLog = new();
    /// <summary>배치 영역 (전원별 묶어 배치가 만든 묶음 영역. 옮기기·크기 조절·지우기 가능, 프로젝트에 저장)</summary>
    public List<PlaceRegion> Regions = new();
    /// <summary>실크 글자 (TOP 실크, 부품 번호와 같은 선 글꼴)</summary>
    public List<SilkText> Texts = new();
    /// <summary>부품 그룹 (함께 고르고 이동·회전). 프로젝트에 저장</summary>
    public List<PartGroup> Groups = new();
    /// <summary>보드 안쪽 컷아웃 (사각형·원·다각형 구멍). 배선·동박·배치 금지, Gerber 외곽(GKO)에 출력. 프로젝트에 저장</summary>
    public List<Cutout> Cutouts = new();
    /// <summary>슬롯홀 (길쭉한 구멍·둥근 구멍, 도금/비도금). 배선·동박·배치 금지, Gerber 드릴에 G85 슬롯. 프로젝트에 저장</summary>
    public List<SlotHole> Slots = new();
    [JsonIgnore] public List<string> Warnings = new();

    /// <summary>둥근 모서리(Rules.CornerRadius)로 잘려 나가는 네 귀퉁이 조각 (계산값, 저장 안 함)</summary>
    public List<Cutout> CornerCutouts()
    {
        var o = new List<Cutout>();
        double r = Math.Min(Rules.CornerRadius, Math.Min(Width, Height) / 2);
        if (r < 0.05) return o;
        const int n = 16;
        foreach (var (cx, cy, kx, ky) in new[] { (r, r, 0.0, 0.0), (Width - r, r, Width, 0.0), (Width - r, Height - r, Width, Height), (r, Height - r, 0.0, Height) })
        {
            var pts = new List<(double, double)> { (kx, ky) };
            double a0 = Math.Atan2(ky - cy, kx - cx);   // 모서리 방향 ±45°
            for (int i = 0; i <= n; i++) { double a = a0 - Math.PI / 4 + Math.PI / 2 * i / n; pts.Add((cx + r * Math.Cos(a), cy + r * Math.Sin(a))); }
            var k = Cutout.Polygon(pts); k.Corner = true; k.Label = "둥근 모서리";
            o.Add(k);
        }
        return o;
    }
    /// <summary>동박·배선이 피해야 할 모든 '컷아웃': 사용자 컷아웃 + 금지 영역 + 둥근 모서리 조각</summary>
    public List<Cutout> CopperCutouts()
    {
        var c = CornerCutouts();
        if (c.Count == 0) return Cutouts ?? new();
        c.InsertRange(0, Cutouts ?? new());
        return c;
    }
    /// <summary>부품·글자가 피해야 할 컷아웃: 구멍(사용자 컷아웃) + 둥근 모서리 조각 (금지 영역은 동박만 금지라 빠짐)</summary>
    public List<Cutout> PlaceCutouts() => CopperCutouts().Where(k => !k.Keepout).ToList();
    /// <summary>보드 외곽 윤곽 (둥근 모서리 반영, 시계 방향 꼭짓점). 화면·인쇄·Gerber 용</summary>
    public List<(double x, double y)> OutlinePts(int seg = 16)
    {
        double r = Math.Min(Rules.CornerRadius, Math.Min(Width, Height) / 2);
        if (r < 0.05) return new() { (0, 0), (Width, 0), (Width, Height), (0, Height) };
        var o = new List<(double, double)>();
        foreach (var (cx, cy, a0) in new[] { (r, r, Math.PI), (Width - r, r, -Math.PI / 2), (Width - r, Height - r, 0.0), (r, Height - r, Math.PI / 2) })
            for (int i = 0; i <= seg; i++) { double a = a0 + Math.PI / 2 * i / seg; o.Add((cx + r * Math.Cos(a), cy + r * Math.Sin(a))); }
        return o;
    }

    // ---------- 생성 ----------
    public static Board Create(Netlist? nl, Rules? rules = null)
    {
        var b = new Board { Rules = rules?.Clone() ?? new Rules() };
        if (nl == null) return b;
        b.Name = nl.Design;
        var byRef = new Dictionary<string, Component>();
        int guessed = 0;
        foreach (var c in nl.Components)
        {
            int np = Footprints.EffectivePins(c.Pins);
            bool guess = string.IsNullOrWhiteSpace(c.Footprint);
            var fpName = guess ? Footprints.Guess(c.Ref, c.Value, np) : c.Footprint.Trim();
            var fp = Footprints.Make(fpName, np);
            if (guess) guessed++;
            var comp = new Component
            {
                Ref = c.Ref, Value = c.Value, FpName = fpName, FpGuessed = guess,
                Fp = fp, PinMap = Footprints.MapPins(fp, c.Pins), PadNet = new int[fp.Pads.Count], Pins = c.Pins.ToList()
            };
            if (c.Pins.Count > fp.Pads.Count) b.Warnings.Add($"{c.Ref}: 핀({c.Pins.Count}) > 패드({fp.Pads.Count}) - 일부 핀 누락");
            b.Components.Add(comp);
            byRef.TryAdd(c.Ref, comp);
        }
        if (guessed > 0) b.Warnings.Add($"PCB Footprint 속성이 없는 부품 {guessed}개 → Value/RefDes/핀 수로 풋프린트 추정 (부품 탭에서 더블클릭해 변경)");
        foreach (var n in nl.Nets)
        {
            var net = new Net { Id = b.Nets.Count + 1, Name = n.Name };
            foreach (var nd in n.Nodes)
            {
                if (!byRef.TryGetValue(nd.Ref, out var comp)) { b.Warnings.Add($"넷 {n.Name}: 부품 {nd.Ref} 없음"); continue; }
                comp.PinNet[nd.Pin] = net.Id;
                comp.PinMap.TryGetValue(nd.Pin, out var padName);
                int idx = comp.Fp.Pads.FindIndex(p => p.Name == padName);
                if (idx < 0) { b.Warnings.Add($"넷 {n.Name}: {nd.Ref}.{nd.Pin} 패드 없음"); continue; }
                comp.PadNet[idx] = net.Id;
                net.Pads.Add(new PadRef(b.Components.IndexOf(comp), idx));
            }
            b.Nets.Add(net);
        }
        return b;
    }

    /// <summary>부품 풋프린트 교체 (핀-넷 연결 유지, 해당 부품의 기존 배선은 사용자가 재배선)</summary>
    public string? ChangeFootprint(int ci, string fpName)
    {
        var comp = Components[ci];
        var pins = comp.Pins.Count > 0 ? comp.Pins : comp.PinMap.Keys.ToList();
        int np = Footprints.EffectivePins(pins);
        var fp = Footprints.Make(fpName, np);
        // 핀→넷 (예전 프로젝트 호환: PinNet 없으면 PadNet 에서 복원)
        var pinNet = new Dictionary<string, int>(comp.PinNet);
        if (pinNet.Count == 0)
            foreach (var kv in comp.PinMap)
            {
                int pi = comp.Fp.Pads.FindIndex(p => p.Name == kv.Value);
                if (pi >= 0 && comp.PadNet[pi] != 0) pinNet[kv.Key] = comp.PadNet[pi];
            }
        foreach (var n in Nets) n.Pads.RemoveAll(p => p.Comp == ci);
        comp.Fp = fp; comp.FpName = fpName; comp.FpGuessed = false;
        comp.PinMap = Footprints.MapPins(fp, pins);
        comp.PadNet = new int[fp.Pads.Count];
        comp.PinNet = pinNet;
        string? warn = pins.Count > fp.Pads.Count ? $"{comp.Ref}: 핀({pins.Count}) > 패드({fp.Pads.Count}) - 일부 핀 누락" : null;
        foreach (var kv in pinNet)
        {
            if (!comp.PinMap.TryGetValue(kv.Key, out var padName)) continue;
            int idx = fp.Pads.FindIndex(p => p.Name == padName);
            if (idx < 0) continue;
            comp.PadNet[idx] = kv.Value;
            NetById(kv.Value)?.Pads.Add(new PadRef(ci, idx));
        }
        return warn;
    }

    // ---------- 조회 ----------
    public bool IsPowerNet(Net n)
    {
        var list = Rules.PowerNets.ToUpperInvariant().Split(new[] { ',', ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
        return Array.IndexOf(list, n.Name.ToUpperInvariant()) >= 0;
    }
    public Net? NetById(int id) => id >= 1 && id <= Nets.Count ? Nets[id - 1] : null;
    public string NetName(int id) => NetById(id)?.Name ?? "(없음)";
    public double NetWidth(int netId)
    {
        var n = NetById(netId);
        return n != null && IsPowerNet(n) ? Rules.PowerWidth : Rules.TrackWidth;
    }

    public static (double, double) RotPt(double x, double y, int rot) => (((rot % 360) + 360) % 360) switch
    {
        90 => (-y, x),
        180 => (-x, -y),
        270 => (y, -x),
        _ => (x, y)
    };

    /// <summary>부품 좌표계 점 → 부품 원점 기준 보드 방향 (BOTTOM 부품은 좌우 뒤집은 뒤 회전)</summary>
    public static (double, double) Xf(Component c, double x, double y) => RotPt(c.Bottom ? -x : x, y, c.Rot);
    /// <summary>Xf 의 역변환 (보드 방향 → 부품 좌표계)</summary>
    public static (double, double) InvXf(Component c, double x, double y)
    {
        var (lx, ly) = RotPt(x, y, -c.Rot);
        return (c.Bottom ? -lx : lx, ly);
    }

    /// <summary>부품을 TOP ↔ BOTTOM 으로 뒤집음 (원점·회전 유지, 붙은 배선은 그대로 — 다시 배선 필요)</summary>
    public void FlipSide(int ci)
    {
        var c = Components[ci];
        c.Bottom = !c.Bottom;
        if (c.RefDx is double dx) c.RefDx = -dx;   // 글자도 부품과 함께 거울처럼
    }

    /// <summary>1번 핀 패드 번호: 이름이 "1" 인 패드, 없으면 첫 패드 (패드 없으면 -1)</summary>
    public static int Pin1Index(Component c)
    {
        if (c.Fp.Pads.Count == 0) return -1;
        int i = c.Fp.Pads.FindIndex(p => p.Name == "1");
        return i >= 0 ? i : 0;
    }

    /// <summary>부품 원점(중심)에서 1번 핀 중심까지 (회전 반영)</summary>
    public (double dx, double dy) Pin1Offset(int ci)
    {
        var c = Components[ci];
        int i = Pin1Index(c);
        if (i < 0) return (0, 0);
        var w = PadWorld(ci, i);
        return (w.X - c.X, w.Y - c.Y);
    }

    /// <summary>원점을 (x, y) 근처에 두되 1번 핀이 st 격자 위에 오도록 맞춘 원점 위치</summary>
    public (double x, double y) SnapPin1(int ci, double x, double y, double st)
    {
        var (ox, oy) = Pin1Offset(ci);
        return (Round4(Math.Round((x + ox) / st) * st - ox), Round4(Math.Round((y + oy) / st) * st - oy));
    }
    static double Round4(double v) => Math.Round(v * 10000) / 10000;

    /// <summary>이미 놓인 부품을 st 격자에 맞춤 (pin1: 1번 핀 기준, 아니면 중심). 옮긴 개수와 가장 크게 옮긴 거리</summary>
    public (int moved, double maxShift) AlignToGrid(IEnumerable<int> comps, double st, bool pin1)
    {
        int n = 0; double mx = 0;
        foreach (int ci in comps)
        {
            var c = Components[ci];
            var (x, y) = pin1 ? SnapPin1(ci, c.X, c.Y, st) : (Round4(Math.Round(c.X / st) * st), Round4(Math.Round(c.Y / st) * st));
            double d = Math.Max(Math.Abs(x - c.X), Math.Abs(y - c.Y));
            if (d < 1e-6) continue;
            c.X = x; c.Y = y; n++; mx = Math.Max(mx, d);
        }
        return (n, mx);
    }

    public PadWorld PadWorld(int ci, int i)
    {
        var comp = Components[ci];
        var p = comp.Fp.Pads[i];
        var (rx, ry) = Xf(comp, p.X, p.Y);
        bool swap = comp.Rot % 180 != 0;
        return new PadWorld
        {
            X = comp.X + rx, Y = comp.Y + ry, W = swap ? p.H : p.W, H = swap ? p.W : p.H,
            Shape = p.Shape, Drill = p.Drill, Smd = p.Smd, Name = p.Name, Net = comp.PadNet[i], Comp = comp, CompIndex = ci, Idx = i, Side = comp.Bottom ? 1 : 0
        };
    }

    public List<PadWorld> AllPads()
    {
        var o = new List<PadWorld>();
        for (int c = 0; c < Components.Count; c++)
            for (int i = 0; i < Components[c].Fp.Pads.Count; i++) o.Add(PadWorld(c, i));
        return o;
    }

    public static RectD Courtyard(Component comp)
    {
        var cy = comp.Fp.Courtyard;
        var (ax, ay) = Xf(comp, cy.X1, cy.Y1);
        var (bx, by) = Xf(comp, cy.X2, cy.Y2);
        return new RectD(comp.X + Math.Min(ax, bx), comp.Y + Math.Min(ay, by), comp.X + Math.Max(ax, bx), comp.Y + Math.Max(ay, by));
    }

    // ---------- 저장/불러오기 ----------
    static readonly JsonSerializerOptions JsonOpt = new()
    {
        IncludeFields = true, WriteIndented = false,
        Converters = { new JsonStringEnumConverter() }
    };
    class ProjectFile { public string Format = "yPCBArtwork"; public int Version = 1; public Board? Board; }

    public string Serialize() => JsonSerializer.Serialize(new ProjectFile { Board = this }, JsonOpt);
    public static Board Deserialize(string text)
    {
        var o = JsonSerializer.Deserialize<ProjectFile>(text, JsonOpt);
        if (o == null || o.Format != "yPCBArtwork" || o.Board == null) throw new InvalidDataException("yPCBArtwork 프로젝트 파일이 아닙니다");
        return o.Board;
    }
    public Board DeepClone() => Deserialize(Serialize());
}
