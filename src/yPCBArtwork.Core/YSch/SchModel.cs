// ySchCAD 1.7.0 의 Core/Model.cs 사본 (회로도 역반영용, 고치지 말고 ySchCAD 와 맞춰 갱신)
// ySchCAD - 회로도 데이터 모델
// 좌표 단위: 1 = 0.01 inch (10 mil). 기본 그리드 10 = 0.1 inch (OrCAD 와 같은 100 mil 그리드)
using System.Text.Json.Serialization;

namespace YSch.Core;

public enum PinType { Passive, Input, Output, Bidir, Power, OpenCollector, Tristate, NoConnect }

/// <summary>심볼 핀. (X,Y) 는 연결점(핀 끝), (DX,DY) 는 끝에서 몸체 쪽 방향 단위벡터</summary>
public class PinDef
{
    public string Number = "", Name = "";
    public int X, Y, DX = 1, DY, Length = 30;
    public PinType Type = PinType.Passive;
    public bool Hidden;      // 숨은 전원핀: 핀 이름과 같은 넷에 자동 연결 (OrCAD 방식)
    public bool Dot, Clock;  // 반전 원, 클럭 삼각형
    public PinDef Clone() => (PinDef)MemberwiseClone();
}

public enum ShapeKind { Line, Rect, Circle, Arc, Polygon, Text }

/// <summary>심볼 그림 요소 (심볼 로컬 좌표)</summary>
public class Shape
{
    public ShapeKind Kind;
    public List<int> P = new();          // Line/Polygon: x0,y0,x1,y1,…  Rect: x1,y1,x2,y2  Circle/Arc: cx,cy  Text: x,y
    public int R;                        // Circle/Arc 반지름, Text 글자 크기
    public float Start, Sweep;           // Arc 각도 (도, y 아래 방향 기준 시계방향 +)
    public bool Fill;
    public string Text = "";
    public Shape Clone() => new() { Kind = Kind, P = P.ToList(), R = R, Start = Start, Sweep = Sweep, Fill = Fill, Text = Text };
}

public class SymbolDef
{
    public string Name = "", Prefix = "U", DefaultValue = "", DefaultFootprint = "", Category = "기타", Description = "";
    public List<PinDef> Pins = new();
    public List<Shape> Shapes = new();
    public bool ShowPinNumbers = true, ShowPinNames = true;
    public int RefX, RefY = -20, ValX, ValY = 20;   // RefDes / Value 글자 기준점 (로컬)
    // 멀티 파트 (OrCAD 의 U1A/U1B, 저항 어레이 RA1A~RA1D): 같은 Package 의 섹션들이 한 RefDes 를 나눠 씀
    public string Package = "";
    public int Section, SectionCount = 1;
    [System.Text.Json.Serialization.JsonIgnore] public bool IsMulti => SectionCount > 1 && Package.Length > 0;
    public SymbolDef Clone() => new()
    {
        Name = Name, Prefix = Prefix, DefaultValue = DefaultValue, DefaultFootprint = DefaultFootprint, Category = Category, Description = Description,
        Pins = Pins.Select(p => p.Clone()).ToList(), Shapes = Shapes.Select(s => s.Clone()).ToList(),
        ShowPinNumbers = ShowPinNumbers, ShowPinNames = ShowPinNames, RefX = RefX, RefY = RefY, ValX = ValX, ValY = ValY,
        Package = Package, Section = Section, SectionCount = SectionCount
    };

    /// <summary>로컬 좌표 외곽 (핀 포함)</summary>
    public Rect Bounds()
    {
        var r = Rect.Empty;
        foreach (var p in Pins) { r = r.Add(p.X, p.Y); r = r.Add(p.X + p.DX * p.Length, p.Y + p.DY * p.Length); }
        foreach (var s in Shapes)
        {
            if (s.Kind is ShapeKind.Circle or ShapeKind.Arc) { r = r.Add(s.P[0] - s.R, s.P[1] - s.R); r = r.Add(s.P[0] + s.R, s.P[1] + s.R); }
            else if (s.Kind == ShapeKind.Text) { r = r.Add(s.P[0], s.P[1]); }
            else for (int i = 0; i + 1 < s.P.Count; i += 2) r = r.Add(s.P[i], s.P[i + 1]);
        }
        return r.IsEmpty ? new Rect(-10, -10, 10, 10) : r;
    }
}

public record struct Rect(int X1, int Y1, int X2, int Y2)
{
    public static readonly Rect Empty = new(int.MaxValue, int.MaxValue, int.MinValue, int.MinValue);
    public bool IsEmpty => X1 > X2;
    public Rect Add(int x, int y) => new(Math.Min(X1, x), Math.Min(Y1, y), Math.Max(X2, x), Math.Max(Y2, y));
    public Rect Union(Rect o) => o.IsEmpty ? this : IsEmpty ? o : new(Math.Min(X1, o.X1), Math.Min(Y1, o.Y1), Math.Max(X2, o.X2), Math.Max(Y2, o.Y2));
    public Rect Inflate(int d) => new(X1 - d, Y1 - d, X2 + d, Y2 + d);
    public bool Contains(int x, int y) => x >= X1 && x <= X2 && y >= Y1 && y <= Y2;
    public bool Contains(Rect o) => o.X1 >= X1 && o.X2 <= X2 && o.Y1 >= Y1 && o.Y2 <= Y2;
    public bool Intersects(Rect o) => o.X1 <= X2 && o.X2 >= X1 && o.Y1 <= Y2 && o.Y2 >= Y1;
    public int W => X2 - X1;
    public int H => Y2 - Y1;
}

/// <summary>회전(0~3, 90° 단위) + 좌우반전 + 이동</summary>
public readonly record struct Xform(int X, int Y, int Rot, bool Mirror)
{
    public (int x, int y) Vec(int x, int y)
    {
        if (Mirror) x = -x;
        for (int i = 0; i < (Rot & 3); i++) (x, y) = (-y, x);
        return (x, y);
    }
    public (int x, int y) Pt(int x, int y) { var v = Vec(x, y); return (v.x + X, v.y + Y); }
    public (double x, double y) PtD(double x, double y)
    {
        if (Mirror) x = -x;
        for (int i = 0; i < (Rot & 3); i++) (x, y) = (-y, x);
        return (x + X, y + Y);
    }
}

// ---------------- 회로도 객체 ----------------

public abstract class SchItem
{
    [JsonIgnore] public bool Selected;
}

public class Part : SchItem
{
    public string Symbol = "", Ref = "", Value = "", Footprint = "";
    public int X, Y, Rot;
    public bool Mirror;
    public Dictionary<string, string> Props = new();
    // 사용자가 옮긴 RefDes/Value 글자 위치 (부품 원점 기준, 화면 좌표). null 이면 심볼 기본 위치
    public int[]? RefPos, ValPos;
    public bool HideValue, HideRef;
    public bool? ShowPinNumbers, ShowPinNames;   // null 이면 심볼 설정을 따름 (부품마다 핀 번호/이름 숨기기)
    [JsonIgnore] public Xform Xf => new(X, Y, Rot, Mirror);
    public string Prefix => new string(Ref.TakeWhile(c => !char.IsDigit(c) && c != '?').ToArray());
}

public class Wire : SchItem
{
    public int X1, Y1, X2, Y2;
    public Wire() { }
    public Wire(int x1, int y1, int x2, int y2) { X1 = x1; Y1 = y1; X2 = x2; Y2 = y2; }
    [JsonIgnore] public bool IsPoint => X1 == X2 && Y1 == Y2;
    /// <summary>점이 선분 위에 있는지 (끝점 포함)</summary>
    public bool OnSegment(int x, int y)
    {
        if (X1 == X2) return x == X1 && y >= Math.Min(Y1, Y2) && y <= Math.Max(Y1, Y2);
        if (Y1 == Y2) return y == Y1 && x >= Math.Min(X1, X2) && x <= Math.Max(X1, X2);
        // 사선: 정확히 직선 위 (정수 외적 0) + 범위
        long cr = (long)(X2 - X1) * (y - Y1) - (long)(Y2 - Y1) * (x - X1);
        return cr == 0 && x >= Math.Min(X1, X2) && x <= Math.Max(X1, X2) && y >= Math.Min(Y1, Y2) && y <= Math.Max(Y1, Y2);
    }
    public double Dist(double x, double y) => Geo.SegDist(x, y, X1, Y1, X2, Y2);
}

/// <summary>넷 라벨 (Net Alias). 같은 이름은 모든 페이지에서 하나의 넷</summary>
public class NetLabel : SchItem
{
    public string Name = "";
    public int X, Y, Rot;   // Rot 0: 글자가 점 오른쪽 위, 1: 위쪽(세로), 2: 왼쪽, 3: 아래
}

public enum PowerStyle { Bar, Arrow, Circle, Ground, Signal, Earth }

/// <summary>전원/접지 심볼. 이름이 곧 전역 넷 이름</summary>
public class PowerPort : SchItem
{
    public string Name = "VCC";
    public PowerStyle Style = PowerStyle.Bar;
    public int X, Y, Rot;   // Rot 0: 위로 (접지는 아래로)
}

/// <summary>오프페이지 커넥터: 같은 이름은 모든 페이지에서 하나의 넷</summary>
public class OffPage : SchItem
{
    public string Name = "";
    public int X, Y;
    public bool Left;       // 화살표 방향
}

/// <summary>계층 포트 방향 (OrCAD Hierarchical Port 모양)</summary>
public enum PortDir { Bidir, Input, Output, Passive }

/// <summary>계층 포트 (OrCAD Hierarchical Port).
/// 이 페이지를 가리키는 계층 블록이 있으면 그 블록의 같은 이름 핀과 연결,
/// 없으면 오프페이지처럼 같은 이름끼리 전역으로 연결</summary>
public class HierPort : SchItem
{
    public string Name = "";
    public int X, Y;
    public bool Left;       // 몸체가 연결점의 왼쪽에 있음 (오른쪽 핀에 붙는 포트)
    public PortDir Dir = PortDir.Bidir;
}

/// <summary>계층 블록 핀: 블록 왼쪽(Right=false) 또는 오른쪽 변, 위에서 Off 만큼 아래</summary>
public class BlockPin
{
    public string Name = "";
    public bool Right;
    public int Off = 10;
    public PortDir Dir = PortDir.Bidir;
}

/// <summary>계층 블록 (OrCAD Hierarchical Block): 다른 페이지(하위 회로)를 사각형으로 대표.
/// 핀은 그 페이지의 계층 포트와 이름으로 연결</summary>
public class HierBlock : SchItem
{
    public string Name = "", Page = "";
    public int X, Y, W = 120, H = 60;       // 왼쪽 위 (X,Y)
    public List<BlockPin> Pins = new();
    public (int x, int y) PinPt(BlockPin p) => (p.Right ? X + W : X, Y + p.Off);
}

public class NoConnect : SchItem { public int X, Y; }

public class Junction : SchItem { public int X, Y; }

public class TextNote : SchItem
{
    public string Text = "";
    public int X, Y, Size = 10;
    public int Color;      // ARGB, 0 = 기본 (검정)
}

/// <summary>도면 그림 (OrCAD 의 블록 테두리 사각형, 선, 호 같은 주석 그림). 연결과는 무관</summary>
public class Drawing : SchItem
{
    public ShapeKind Kind = ShapeKind.Rect;
    public List<int> P = new();
    public int R;
    public float Start, Sweep;
    public int Color;      // ARGB, 0 = 기본 (검정)
    public float Width = 1;
}

public class Sheet
{
    public string Name = "PAGE1";
    public List<Part> Parts = new();
    public List<Wire> Wires = new();
    public List<NetLabel> Labels = new();
    public List<PowerPort> Powers = new();
    public List<OffPage> OffPages = new();
    public List<HierPort> Ports = new();
    public List<HierBlock> Blocks = new();
    public List<NoConnect> NoConnects = new();
    public List<Junction> Junctions = new();   // 수동 접점 (교차 와이어 잇기)
    public List<TextNote> Texts = new();
    public List<Drawing> Drawings = new();
    public TitleBlock? Title;      // 이 페이지만의 표제란 (null 이면 설계 표제란). 파일 합치기로 가져온 페이지는 원래 표제란을 가짐

    public IEnumerable<SchItem> AllItems() =>
        Parts.Cast<SchItem>().Concat(Wires).Concat(Labels).Concat(Powers).Concat(OffPages).Concat(Ports).Concat(Blocks).Concat(NoConnects).Concat(Junctions).Concat(Texts).Concat(Drawings);
}

public class TitleBlock
{
    public string Title = "", Company = "", DocNo = "", Revision = "1.0", Author = "", Date = "";
    public TitleBlock Copy() => (TitleBlock)MemberwiseClone();
}

public class Schematic
{
    public string Format = "ySchCAD", Name = "untitled";
    public int Version = 2;   // 2: 끝점 4개가 만나는 십자는 접점(J)이 있어야 연결
    public int PageW = 1100, PageH = 850;   // 기본 A 크기 가로 (11 x 8.5 inch)
    public TitleBlock Title = new();
    public TitleBlock TitleOf(Sheet sh) => sh.Title ?? Title;
    public List<Sheet> Sheets = new() { new Sheet() };
    /// <summary>설계 캐시: 사용한 심볼 사본 (파일만으로 열리도록)</summary>
    public Dictionary<string, SymbolDef> Cache = new();

    public SymbolDef? Sym(string name) => Cache.TryGetValue(name, out var s) ? s : null;

    /// <summary>화면/표에 보이는 번호: 멀티 파트면 섹션 글자를 붙임 (RA1 + A → RA1A)</summary>
    public string RefText(Part p) => Sym(p.Symbol) is { IsMulti: true } s ? p.Ref + MultiPart.Letter(s.Section) : p.Ref;

    public IEnumerable<(Sheet sheet, Part part)> AllParts() => Sheets.SelectMany(s => s.Parts.Select(p => (s, p)));

    /// <summary>부품 핀의 화면 좌표</summary>
    public IEnumerable<(PinDef pin, int x, int y)> PinsOf(Part p)
    {
        var s = Sym(p.Symbol);
        if (s == null) yield break;
        var xf = p.Xf;
        foreach (var pin in s.Pins) { var q = xf.Pt(pin.X, pin.Y); yield return (pin, q.x, q.y); }
    }
}

public static class Geo
{
    public static double SegDist(double px, double py, double x1, double y1, double x2, double y2)
    {
        double dx = x2 - x1, dy = y2 - y1, l2 = dx * dx + dy * dy;
        double t = l2 == 0 ? 0 : Math.Clamp(((px - x1) * dx + (py - y1) * dy) / l2, 0, 1);
        double ex = x1 + t * dx - px, ey = y1 + t * dy - py;
        return Math.Sqrt(ex * ex + ey * ey);
    }
    public static int Snap(double v, int grid) => (int)Math.Round(v / grid) * grid;
}
