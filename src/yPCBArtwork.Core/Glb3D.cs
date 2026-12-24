// yPCBArtwork - 부품 실장 3D 모델 내보내기 (GLB = glTF 2.0 바이너리)
//  보드 + 실장된 부품을 한 파일(.glb)로 저장한다. Windows "3D 뷰어", Blender, 웹 뷰어(gltf-viewer 등),
//  FreeCAD·Fusion 같은 도구에서 바로 열린다.
//  - 기판: 보드 외곽(둥근 모서리)을 두께만큼 세운 판. 윗면/아랫면은 사진처럼 보기와 같은 방식으로 그린 그림(텍스처):
//    솔더마스크(맨 기판 / 동박 위), 드러난 패드(ENIG·HASL·OSP), 실크(부품 번호 포함), 구멍·컷아웃·슬롯은 뚫림(투명)
//  - 도금 구멍·비아는 안쪽 금속 벽, 비도금 구멍은 기판색 벽
//  - 부품: 3D 모델 파일이 없으므로 풋프린트 이름·부품 번호·패드 배치로 몸체를 만든다
//    칩 저항(검정 + 주석 전극)·칩 콘덴서(갈색)·인덕터·탄탈·LED·다이오드(띠), SOT/SOIC/TSSOP/QFP(검정 몸체 + 갈매기 다리),
//    QFN/DFN(다리 없음), 전해 콘덴서(알루미늄 원통), 크리스털(금속 뚜껑), 핀 헤더(검정 + 금 핀), 단자대(초록), 와퍼(아이보리),
//    USB-C(금속 셸), 릴레이(박스), DIP(검정 + 다리), 그 밖은 코트야드 크기 상자. 스루홀 핀은 반대 면으로 조금 나옴
//  - BOTTOM 부품은 보드 아래에 뒤집혀 붙는다
//  좌표: glTF 는 Y 가 위, 단위 m. 보드 중심이 원점, 보드 윗면 = 위(+Y), 보드의 아래쪽(y 증가) = +Z.
//  부품마다 노드 하나 (이름 = 부품 번호, extras 에 값·풋프린트) → Blender 등에서 부품별로 고르기 가능.
using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace YPcb.Core;

public class GlbOptions
{
    /// <summary>솔더마스크 색 0 초록, 1 검정, 2 파랑, 3 빨강, 4 흰색, 5 보라, 6 노랑</summary>
    public int Mask;
    /// <summary>표면처리 0 금도금(ENIG), 1 납(HASL), 2 구리(OSP)</summary>
    public int Finish;
    /// <summary>실크 0 자동(흰색·노랑 마스크면 검정), 1 흰색, 2 검정</summary>
    public int Silk;
    /// <summary>기판 두께 mm</summary>
    public double Thickness = 1.6;
    /// <summary>부품 몸체 넣기 (false = 맨 보드만)</summary>
    public bool Components = true;
    /// <summary>기판 그림 해상도 상한 (px/mm). 실제는 긴 변이 4096 px 를 넘지 않게 줄임</summary>
    public double MaxScale = 20;

    public static readonly string[] MaskNames = { "초록", "검정", "파랑", "빨강", "흰색", "보라", "노랑" };
    public static readonly string[] FinishNames = { "금도금 (ENIG)", "납 (HASL)", "구리 (OSP)" };
    public static readonly string[] SilkNames = { "자동", "흰색", "검정" };

    public bool BlackSilk => Silk == 2 || Silk == 0 && (Mask == 4 || Mask == 6);

    /// <summary>명령줄 낱말: green/black/…, enig/hasl/osp, whitesilk/blacksilk, nocomp, t=1.0. 모르면 false</summary>
    public bool TrySet(string word)
    {
        string w = word.Trim().ToLowerInvariant();
        string[] me = { "green", "black", "blue", "red", "white", "purple", "yellow" };
        for (int i = 0; i < me.Length; i++) if (w == me[i] || w == MaskNames[i]) { Mask = i; return true; }
        if (w is "enig" or "gold") { Finish = 0; return true; }
        if (w is "hasl" or "tin") { Finish = 1; return true; }
        if (w is "osp" or "copper") { Finish = 2; return true; }
        if (w is "whitesilk") { Silk = 1; return true; }
        if (w is "blacksilk") { Silk = 2; return true; }
        if (w is "nocomp" or "bare") { Components = false; return true; }
        if (w.StartsWith("t=") && double.TryParse(w[2..], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var t) && t > 0.1 && t < 10) { Thickness = t; return true; }
        return false;
    }
}

public static class Glb3D
{
    /// <summary>보드를 GLB 로 저장. 반환: 부품 몸체 수, 삼각형 수</summary>
    public static (int parts, int tris) Save(Board b, string path, GlbOptions? o = null)
    {
        var bytes = Build(b, o ?? new GlbOptions(), out int parts, out int tris);
        File.WriteAllBytes(path, bytes);
        return (parts, tris);
    }

    public static byte[] Build(Board b, GlbOptions o) => Build(b, o, out _, out _);

    // ───────────────────────── 재질 ─────────────────────────
    enum M { BoardTop, BoardBot, Edge, Plated, Body, Ceramic, ResTop, CapBody, Tin, Gold, Alu, Sleeve, Green, Ivory, Blue, Ferrite, Mark, Band, Tant, TantBand, LedBase, Lens, Shell, BeigeR, Count }

    static (string name, float r, float g, float b, float metal, float rough) MatDef(M m, GlbOptions o) => m switch
    {
        M.BoardTop => ("board_top", 1, 1, 1, 0, 0.45f),
        M.BoardBot => ("board_bottom", 1, 1, 1, 0, 0.45f),
        M.Edge => ("fr4_edge", 0.62f, 0.58f, 0.40f, 0, 0.8f),
        M.Plated => ("plated_hole", o.Finish == 2 ? 0.80f : o.Finish == 1 ? 0.78f : 0.86f, o.Finish == 2 ? 0.50f : o.Finish == 1 ? 0.79f : 0.68f, o.Finish == 2 ? 0.32f : o.Finish == 1 ? 0.80f : 0.36f, 1, 0.35f),
        M.Body => ("ic_body", 0.035f, 0.035f, 0.04f, 0, 0.65f),
        M.Ceramic => ("res_ceramic", 0.92f, 0.92f, 0.90f, 0, 0.6f),
        M.ResTop => ("res_coat", 0.06f, 0.06f, 0.06f, 0, 0.5f),
        M.CapBody => ("mlcc", 0.55f, 0.45f, 0.30f, 0, 0.6f),
        M.Tin => ("tin", 0.80f, 0.81f, 0.82f, 1, 0.3f),
        M.Gold => ("gold", 0.90f, 0.72f, 0.33f, 1, 0.25f),
        M.Alu => ("aluminium", 0.82f, 0.84f, 0.86f, 1, 0.3f),
        M.Sleeve => ("cap_sleeve", 0.08f, 0.09f, 0.14f, 0, 0.4f),
        M.Green => ("terminal_green", 0.10f, 0.45f, 0.20f, 0, 0.55f),
        M.Ivory => ("wafer_ivory", 0.92f, 0.89f, 0.80f, 0, 0.6f),
        M.Blue => ("relay_blue", 0.10f, 0.28f, 0.62f, 0, 0.45f),
        M.Ferrite => ("ferrite", 0.20f, 0.20f, 0.21f, 0, 0.7f),
        M.Mark => ("pin1_mark", 0.55f, 0.55f, 0.55f, 0, 0.6f),
        M.Band => ("diode_band", 0.78f, 0.78f, 0.78f, 0, 0.5f),
        M.Tant => ("tantalum", 0.85f, 0.62f, 0.12f, 0, 0.5f),
        M.TantBand => ("tantalum_band", 0.45f, 0.25f, 0.05f, 0, 0.5f),
        M.LedBase => ("led_base", 0.95f, 0.95f, 0.93f, 0, 0.5f),
        M.Lens => ("led_lens", 0.95f, 0.85f, 0.55f, 0, 0.15f),
        M.Shell => ("metal_shell", 0.75f, 0.76f, 0.78f, 1, 0.35f),
        M.BeigeR => ("axial_res", 0.80f, 0.70f, 0.50f, 0, 0.6f),
        _ => ("x", 1, 0, 1, 0, 1),
    };

    // ───────────────────────── 메시 모음 ─────────────────────────
    sealed class Part
    {
        public readonly List<float> P = new(), N = new(), T = new();
        public readonly List<int> I = new();
        public int VCount => P.Count / 3;
    }

    /// <summary>노드 하나 (이름 + 재질별 메시 조각)</summary>
    sealed class Node
    {
        public string Name = "";
        public JsonObject? Extras;
        public readonly Dictionary<int, Part> Parts = new();
        public Part Of(int mat) { if (!Parts.TryGetValue(mat, out var p)) Parts[mat] = p = new Part(); return p; }
        public int Tris => Parts.Values.Sum(p => p.I.Count / 3);
    }

    readonly struct V3
    {
        public readonly double X, Y, Z;
        public V3(double x, double y, double z) { X = x; Y = y; Z = z; }
        public static V3 operator -(V3 a, V3 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static V3 operator +(V3 a, V3 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static V3 operator *(V3 a, double k) => new(a.X * k, a.Y * k, a.Z * k);
        public static V3 Cross(V3 a, V3 b) => new(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
        public static double Dot(V3 a, V3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
        public V3 Norm() { double l = Math.Sqrt(X * X + Y * Y + Z * Z); return l < 1e-12 ? new V3(0, 1, 0) : new V3(X / l, Y / l, Z / l); }
    }

    /// <summary>
    /// 면 그리기. 입력은 "보드 좌표"(x 오른쪽, y 아래 mm, z 기판 아랫면에서 위로 mm) → glTF (m, Y 위) 로 바꿔 넣음.
    /// 바깥 방향(outward)을 함께 주면 감는 방향을 자동으로 맞춤.
    /// </summary>
    sealed class Emit
    {
        readonly double cx, cy;
        public Emit(double w, double h) { cx = w / 2; cy = h / 2; }
        public V3 G(V3 p) => new((p.X - cx) * 0.001, p.Z * 0.001, (p.Y - cy) * 0.001);
        static V3 GN(V3 n) => new V3(n.X, n.Z, n.Y).Norm();

        /// <summary>볼록 다각형 면 (평면 법선)</summary>
        public void Face(Part part, IList<V3> pts, V3 outward, IList<(double u, double v)>? uv = null)
        {
            if (pts.Count < 3) return;
            var g = pts.Select(G).ToArray();
            var n = GN(outward);
            var fn = V3.Cross(g[1] - g[0], g[2] - g[0]);
            for (int k = 3; k < g.Length && V3.Dot(fn, fn) < 1e-20; k++) fn = V3.Cross(g[1] - g[0], g[k] - g[0]);
            bool flip = V3.Dot(fn, n) < 0;
            int b0 = part.VCount;
            for (int i = 0; i < g.Length; i++)
            {
                part.P.Add((float)g[i].X); part.P.Add((float)g[i].Y); part.P.Add((float)g[i].Z);
                part.N.Add((float)n.X); part.N.Add((float)n.Y); part.N.Add((float)n.Z);
                if (uv != null) { part.T.Add((float)uv[i].u); part.T.Add((float)uv[i].v); }
            }
            for (int i = 1; i + 1 < g.Length; i++)
            {
                if (flip) { part.I.Add(b0); part.I.Add(b0 + i + 1); part.I.Add(b0 + i); }
                else { part.I.Add(b0); part.I.Add(b0 + i); part.I.Add(b0 + i + 1); }
            }
        }

        /// <summary>사각형 띠 (꼭짓점마다 법선 — 원통 옆면용)</summary>
        public void Quad(Part part, V3 a, V3 b, V3 c, V3 d, V3 na, V3 nb)
        {
            var g = new[] { G(a), G(b), G(c), G(d) };
            var n = new[] { GN(na), GN(nb), GN(nb), GN(na) };
            var fn = V3.Cross(g[1] - g[0], g[2] - g[0]);
            bool flip = V3.Dot(fn, n[0] + n[1]) < 0;
            int b0 = part.VCount;
            for (int i = 0; i < 4; i++)
            {
                part.P.Add((float)g[i].X); part.P.Add((float)g[i].Y); part.P.Add((float)g[i].Z);
                part.N.Add((float)n[i].X); part.N.Add((float)n[i].Y); part.N.Add((float)n[i].Z);
            }
            int[] idx = flip ? new[] { 0, 2, 1, 0, 3, 2 } : new[] { 0, 1, 2, 0, 2, 3 };
            foreach (int k in idx) part.I.Add(b0 + k);
        }
    }

    /// <summary>부품 좌표계(풋프린트 좌표 x,y + 부품 면에서 위로 z) → 보드 좌표</summary>
    sealed class Local
    {
        readonly Component c; readonly double top;
        public Local(Component c, double thick) { this.c = c; top = thick; }
        public V3 P(double x, double y, double z)
        {
            var (dx, dy) = Board.Xf(c, x, y);
            return new V3(c.X + dx, c.Y + dy, c.Bottom ? -z : top + z);
        }
        public V3 N(double x, double y, double z)
        {
            var (dx, dy) = Board.Xf(c, x, y);
            return new V3(dx, dy, c.Bottom ? -z : z);
        }
    }

    sealed class Ctx
    {
        public Emit E = null!;
        public Local L = null!;
        public Node Node = null!;
        public Part this[M m] => Node.Of((int)m);

        public void Box(M m, double x1, double y1, double x2, double y2, double z1, double z2)
        {
            if (x2 < x1) (x1, x2) = (x2, x1);
            if (y2 < y1) (y1, y2) = (y2, y1);
            if (x2 - x1 < 1e-4 || y2 - y1 < 1e-4 || z2 - z1 < 1e-4) return;
            var p = this[m];
            V3 P(double x, double y, double z) => L.P(x, y, z);
            E.Face(p, new[] { P(x1, y1, z2), P(x2, y1, z2), P(x2, y2, z2), P(x1, y2, z2) }, L.N(0, 0, 1));
            E.Face(p, new[] { P(x1, y1, z1), P(x2, y1, z1), P(x2, y2, z1), P(x1, y2, z1) }, L.N(0, 0, -1));
            E.Face(p, new[] { P(x1, y1, z1), P(x2, y1, z1), P(x2, y1, z2), P(x1, y1, z2) }, L.N(0, -1, 0));
            E.Face(p, new[] { P(x1, y2, z1), P(x2, y2, z1), P(x2, y2, z2), P(x1, y2, z2) }, L.N(0, 1, 0));
            E.Face(p, new[] { P(x1, y1, z1), P(x1, y2, z1), P(x1, y2, z2), P(x1, y1, z2) }, L.N(-1, 0, 0));
            E.Face(p, new[] { P(x2, y1, z1), P(x2, y2, z1), P(x2, y2, z2), P(x2, y1, z2) }, L.N(1, 0, 0));
        }

        /// <summary>세운 원통 (z 축)</summary>
        public void Cyl(M m, double cx, double cy, double r, double z1, double z2, int seg = 24, bool topCap = true, bool botCap = true, M? capMat = null)
        {
            if (r < 1e-3 || z2 - z1 < 1e-4) return;
            var p = this[m];
            var ring = Enumerable.Range(0, seg).Select(i => { double a = 2 * Math.PI * i / seg; return (Math.Cos(a), Math.Sin(a)); }).ToArray();
            for (int i = 0; i < seg; i++)
            {
                var (c0, s0) = ring[i]; var (c1, s1) = ring[(i + 1) % seg];
                E.Quad(p, L.P(cx + r * c0, cy + r * s0, z1), L.P(cx + r * c1, cy + r * s1, z1), L.P(cx + r * c1, cy + r * s1, z2), L.P(cx + r * c0, cy + r * s0, z2),
                    L.N(c0, s0, 0), L.N(c1, s1, 0));
            }
            var cp = this[capMat ?? m];
            if (topCap) E.Face(cp, ring.Select(q => L.P(cx + r * q.Item1, cy + r * q.Item2, z2)).ToArray(), L.N(0, 0, 1));
            if (botCap) E.Face(p, ring.Select(q => L.P(cx + r * q.Item1, cy + r * q.Item2, z1)).ToArray(), L.N(0, 0, -1));
        }

        /// <summary>누운 원통 (축이 x 방향(alongX) 또는 y 방향), 중심 높이 zc</summary>
        public void CylH(M m, double a1, double a2, double c, double zc, double r, bool alongX, int seg = 20)
        {
            if (r < 1e-3 || Math.Abs(a2 - a1) < 1e-4) return;
            var p = this[m];
            V3 Pt(double a, double ang) { double u = r * Math.Cos(ang), z = zc + r * Math.Sin(ang); return alongX ? L.P(a, c + u, z) : L.P(c + u, a, z); }
            V3 Nr(double ang) { double u = Math.Cos(ang), z = Math.Sin(ang); return alongX ? L.N(0, u, z) : L.N(u, 0, z); }
            for (int i = 0; i < seg; i++)
            {
                double t0 = 2 * Math.PI * i / seg, t1 = 2 * Math.PI * (i + 1) / seg;
                E.Quad(p, Pt(a1, t0), Pt(a1, t1), Pt(a2, t1), Pt(a2, t0), Nr(t0), Nr(t1));
            }
            var cap1 = Enumerable.Range(0, seg).Select(i => Pt(a1, 2 * Math.PI * i / seg)).ToArray();
            var cap2 = Enumerable.Range(0, seg).Select(i => Pt(a2, 2 * Math.PI * i / seg)).ToArray();
            double s = Math.Sign(a2 - a1);
            E.Face(p, cap1, alongX ? L.N(-s, 0, 0) : L.N(0, -s, 0));
            E.Face(p, cap2, alongX ? L.N(s, 0, 0) : L.N(0, s, 0));
        }
    }

    // ───────────────────────── 만들기 ─────────────────────────
    static byte[] Build(Board b, GlbOptions o, out int partCount, out int triCount)
    {
        double T = o.Thickness;
        var emit = new Emit(b.Width, b.Height);
        var nodes = new List<Node>();

        // 기판 그림 (윗면, 아랫면)
        double scale = Math.Max(2, Math.Min(o.MaxScale, 4096 / Math.Max(1, Math.Max(b.Width, b.Height))));
        var tex = new[] { BoardImage(b, o, 0, scale), BoardImage(b, o, 1, scale) };

        var bn = new Node { Name = "PCB " + (string.IsNullOrEmpty(b.Name) ? "board" : b.Name) };
        bn.Extras = new JsonObject { ["width_mm"] = b.Width, ["height_mm"] = b.Height, ["thickness_mm"] = T, ["layers"] = b.Rules.Layers };
        BoardMesh(b, o, emit, bn, T);
        nodes.Add(bn);

        partCount = 0;
        if (o.Components)
            foreach (var c in b.Components)
            {
                if (c.Fp.Pads.Count == 0) continue;
                var n = new Node { Name = c.Ref };
                n.Extras = new JsonObject { ["ref"] = c.Ref, ["value"] = c.Value, ["footprint"] = c.FpName, ["side"] = c.Bottom ? "bottom" : "top", ["rot"] = c.Rot };
                var ctx = new Ctx { E = emit, L = new Local(c, T), Node = n };
                try { Body(c, ctx, T); } catch { }
                if (n.Parts.Count > 0) { nodes.Add(n); partCount++; }
            }
        triCount = nodes.Sum(n => n.Tris);
        return Write(nodes, tex, o, b);
    }

    static void BoardMesh(Board b, GlbOptions o, Emit e, Node n, double T)
    {
        var outline = b.OutlinePts(16);
        var top = outline.Select(p => new V3(p.x, p.y, T)).ToArray();
        var bot = outline.Select(p => new V3(p.x, p.y, 0)).ToArray();
        var uv = outline.Select(p => (p.x / b.Width, p.y / b.Height)).ToArray();
        e.Face(n.Of((int)M.BoardTop), top, new V3(0, 0, 1), uv);
        e.Face(n.Of((int)M.BoardBot), bot, new V3(0, 0, -1), uv);
        var edge = n.Of((int)M.Edge);
        double mx = b.Width / 2, my = b.Height / 2;
        void Walls(IList<(double x, double y)> pts, bool hole, M mat)
        {
            double ccx = pts.Average(p => p.x), ccy = pts.Average(p => p.y);
            for (int i = 0; i < pts.Count; i++)
            {
                var a = pts[i]; var c = pts[(i + 1) % pts.Count];
                if (Math.Abs(a.x - c.x) + Math.Abs(a.y - c.y) < 1e-6) continue;
                double nx = c.y - a.y, ny = -(c.x - a.x);
                double rx = (a.x + c.x) / 2 - ccx, ry = (a.y + c.y) / 2 - ccy;
                if ((nx * rx + ny * ry < 0) != hole) { nx = -nx; ny = -ny; }   // 바깥 외곽: 중심에서 멀어지는 쪽, 구멍: 구멍 중심 쪽
                e.Face(n.Of((int)mat), new[] { new V3(a.x, a.y, 0), new V3(c.x, c.y, 0), new V3(c.x, c.y, T), new V3(a.x, a.y, T) }, new V3(nx, ny, 0));
            }
        }
        Walls(outline, false, M.Edge);
        foreach (var k in b.Cutouts) if (!k.Keepout && k.Valid) Walls(k.Outline(48), true, M.Edge);
        // 구멍 벽
        var ctx = new Ctx { E = e, Node = n };
        void Tube(M mat, double x, double y, double d, int seg)
        {
            var ring = new List<(double, double)>();
            for (int i = 0; i < seg; i++) { double a = 2 * Math.PI * i / seg; ring.Add((x + d / 2 * Math.Cos(a), y + d / 2 * Math.Sin(a))); }
            Walls(ring, true, mat);
        }
        foreach (var p in b.AllPads())
        {
            if (p.Smd || p.Drill <= 0) continue;
            if (Gerber.SlotOf(p) != null) continue;
            Tube(Gerber.IsNpth(p) ? M.Edge : M.Plated, p.X, p.Y, p.Drill, p.Drill > 1.5 ? 24 : 12);
        }
        foreach (var v in b.Vias) Tube(M.Plated, v.X, v.Y, v.Drill, 8);
        foreach (var sl in b.Slots.Where(s => s.Valid && s.IsRound)) Tube(sl.Plated ? M.Plated : M.Edge, sl.X1, sl.Y1, sl.W, 24);
    }

    // ───────────────────────── 부품 몸체 ─────────────────────────
    static readonly Regex Metric = new(@"(?<![0-9.])(0402|0603|1005|1608|2012|2016|2520|3216|3225|3528|4532|5025|5750|6032|6332|7343)(?![0-9])", RegexOptions.Compiled);
    static readonly Regex ElecName = new(@"^(\d+(?:\.\d+)?)PI", RegexOptions.Compiled);

    static string Prefix(string r) { int i = 0; while (i < r.Length && char.IsLetter(r[i])) i++; return r[..i].ToUpperInvariant(); }

    static void Body(Component c, Ctx k, double T)
    {
        string fp = (string.IsNullOrEmpty(c.FpName) ? c.Fp.Name : c.FpName).ToUpperInvariant();
        string pre = Prefix(c.Ref);
        char rp = pre.Length > 0 ? pre[0] : '?';
        var pads = c.Fp.Pads;
        bool anyTht = pads.Any(p => !p.Smd && p.Drill > 0);
        bool allNpth = pads.All(p => !p.Smd && p.Drill > 0 && Math.Max(p.W, p.H) <= p.Drill + 1e-6);
        if (allNpth) return;   // 기구 구멍
        double px1 = pads.Min(p => p.X - p.W / 2), px2 = pads.Max(p => p.X + p.W / 2);
        double py1 = pads.Min(p => p.Y - p.H / 2), py2 = pads.Max(p => p.Y + p.H / 2);
        var cy = c.Fp.Courtyard;
        bool cyOk = cy.X2 - cy.X1 > 0.3 && cy.Y2 - cy.Y1 > 0.3;
        var val = (c.Value ?? "").ToUpperInvariant();

        // THT 핀 꼬리 (반대 면으로 1.2mm)
        if (anyTht)
            foreach (var p in pads.Where(p => !p.Smd && p.Drill > 0 && Math.Max(p.W, p.H) > p.Drill + 1e-6))
            {
                double s = Math.Min(0.64, p.Drill * 0.65) / 2;
                k.Box(M.Tin, p.X - s, p.Y - s, p.X + s, p.Y + s, -T - 1.2, 0.05);
            }

        if (pads.Count == 1) { if (anyTht) return; return; }   // 테스트 포인트·한 핀

        // ── 전해 콘덴서 ──
        var em = ElecName.Match(fp);
        if (em.Success || fp.Contains("ELEC") || fp.StartsWith("CP") || fp.Contains("CAPAE") ||
            (rp == 'C' && anyTht && pads.Count == 2 && cyOk && Math.Abs((cy.X2 - cy.X1) - (cy.Y2 - cy.Y1)) < 1.0 && cy.X2 - cy.X1 > 4.5))
        {
            double d = em.Success ? double.Parse(em.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture)
                                  : cyOk ? Math.Min(cy.X2 - cy.X1, cy.Y2 - cy.Y1) - 0.5 : Math.Max(px2 - px1, py2 - py1);
            d = Math.Clamp(d, 3, 18);
            double ccx = (px1 + px2) / 2, ccy = (py1 + py2) / 2;
            double h = anyTht ? (d <= 5 ? 11 : d <= 8 ? 11.5 : d * 1.6) : (d <= 5 ? 5.4 : d <= 6.3 ? 5.8 : d <= 8 ? 6.5 : 10.5);
            double z0 = 0;
            if (!anyTht) { double s = d / 2 + 0.15; k.Box(M.Body, ccx - s, ccy - s, ccx + s, ccy + s, 0, 0.5); z0 = 0.5; }
            else z0 = 0.4;
            k.Cyl(M.Sleeve, ccx, ccy, d / 2, z0, h - 0.25, 32, false, false);
            k.Cyl(M.Alu, ccx, ccy, d / 2 * 0.93, h - 0.25, h, 32);
            // - 쪽 띠 (마지막 패드 쪽 = 음극으로 봄)
            var neg = pads.Count >= 2 ? pads[^1] : pads[0];
            double ang = Math.Atan2(neg.Y - ccy, neg.X - ccx);
            double bx = ccx + Math.Cos(ang) * d / 2 * 0.98, by = ccy + Math.Sin(ang) * d / 2 * 0.98;
            k.Cyl(M.Band, bx, by, d * 0.12, z0 + 0.3, h - 0.3, 10);
            return;
        }

        // ── 크리스털 ──
        if (rp == 'Y' || rp == 'X' && fp.Contains("XTAL") || fp.Contains("XTAL") || fp.Contains("CRYSTAL") || fp.StartsWith("ABM") || fp.Contains("HC49") || fp.Contains("OSC"))
        {
            if (anyTht)
            {
                var r = cyOk ? cy : new RectD(px1 - 1, py1 - 2, px2 + 1, py2 + 2);
                k.Box(M.Shell, r.X1 + 0.2, r.Y1 + 0.2, r.X2 - 0.2, r.Y2 - 0.2, 0.3, 3.6);
            }
            else
            {
                k.Box(M.Ceramic, px1 + 0.05, py1 + 0.05, px2 - 0.05, py2 - 0.05, 0, 0.45);
                k.Box(M.Shell, px1 + 0.35, py1 + 0.35, px2 - 0.35, py2 - 0.35, 0.45, 0.95);
            }
            return;
        }

        // ── 커넥터 ──
        bool usb = fp.Contains("USB") || fp.Contains("TYPE-C") || fp.Contains("TYPEC");
        bool hdr = fp.StartsWith("HDR") || fp.Contains("PINHD") || fp.Contains("PIN_HEADER") || fp.Contains("HEADER");
        bool term = fp.StartsWith("ECH") || fp.Contains("EHDV") || fp.Contains("TERM") || fp.StartsWith("KF") || fp.StartsWith("TB") || fp.Contains("SCREW");
        bool wafer = fp.StartsWith("SMW") || fp.StartsWith("SMAW") || fp.Contains("JST") || fp.StartsWith("XH") || fp.StartsWith("PH") || fp.Contains("MOLEX") || fp.Contains("WAFER") || fp.StartsWith("YW") || fp.StartsWith("12505");
        bool dsub = fp.Contains("DSUB") || fp.StartsWith("DB") || fp.Contains("D-SUB");
        bool rj = fp.StartsWith("RJ");
        if (usb || dsub || rj)
        {
            var r = cyOk ? cy : new RectD(px1 - 0.5, py1 - 0.5, px2 + 0.5, py2 + 0.5);
            double h = usb ? 3.2 : rj ? 13 : 12.5;
            if (dsub) { k.Box(M.Body, r.X1, r.Y1, r.X2, r.Y2, 0, 6); k.Box(M.Shell, r.X1 - 0.2, r.Y1, r.X2 + 0.2, r.Y1 + 0.6, 0, h); }
            else k.Box(usb ? M.Shell : M.Shell, r.X1 + 0.1, r.Y1 + 0.1, r.X2 - 0.1, r.Y2 - 0.1, usb && !anyTht ? 0.05 : 0, h);
            return;
        }
        if (hdr || term || wafer)
        {
            double pitch = Pitch(pads);
            double m = pitch / 2;
            var pr = new RectD(pads.Min(p => p.X) - m, pads.Min(p => p.Y) - m, pads.Max(p => p.X) + m, pads.Max(p => p.Y) + m);
            if (hdr)
            {
                k.Box(M.Body, pr.X1, pr.Y1, pr.X2, pr.Y2, 0, 2.5);
                foreach (var p in pads) k.Box(M.Gold, p.X - 0.32, p.Y - 0.32, p.X + 0.32, p.Y + 0.32, 2.5, 8.5);
                return;
            }
            var r = cyOk ? cy : pr;
            // 핀 줄 방향으로는 패드 범위 + 반 피치, 직각 방향은 코트야드
            bool rowX = pads.Max(p => p.X) - pads.Min(p => p.X) >= pads.Max(p => p.Y) - pads.Min(p => p.Y);
            double x1 = rowX ? pr.X1 : r.X1, x2 = rowX ? pr.X2 : r.X2, y1 = rowX ? r.Y1 : pr.Y1, y2 = rowX ? r.Y2 : pr.Y2;
            if (term)
            {
                double h = pitch >= 4.5 ? 10 : 8.5;
                k.Box(M.Green, x1, y1, x2, y2, 0, h);
                foreach (var p in pads) k.Cyl(M.Tin, p.X, p.Y, pitch * 0.3, h, h + 0.05, 16);
            }
            else
            {
                double h = pitch >= 3 ? 7 : pitch >= 2.4 ? 5.5 : 4.2;
                k.Box(M.Ivory, x1, y1, x2, y2, 0, h);
                foreach (var p in pads) k.Box(M.Tin, p.X - 0.25, p.Y - 0.25, p.X + 0.25, p.Y + 0.25, h, h + 0.02);
            }
            return;
        }
        if (rp == 'K' || fp.Contains("RELAY") || fp.StartsWith("AGN") || fp.StartsWith("HK") || fp.StartsWith("G5") || fp.StartsWith("G6"))
        {
            var r = cyOk ? cy : new RectD(px1 - 1, py1 - 1, px2 + 1, py2 + 1);
            double dim = Math.Max(r.X2 - r.X1, r.Y2 - r.Y1);
            double h = fp.StartsWith("HK") ? 12 : fp.StartsWith("AGN") ? 9 : Math.Clamp(dim * 0.6, 5, 15);
            k.Box(fp.StartsWith("HK") ? M.Blue : M.Body, r.X1 + 0.1, r.Y1 + 0.1, r.X2 - 0.1, r.Y2 - 0.1, 0.3, h);
            return;
        }

        // ── 2단자 SMD ──
        if (pads.Count == 2 && !anyTht) { TwoPad(c, k, fp, pre, val); return; }

        // ── 스루홀 ──
        if (anyTht) { Tht(c, k, fp, pre, val, cyOk ? cy : new RectD(px1 - 0.8, py1 - 0.8, px2 + 0.8, py2 + 0.8)); return; }

        // ── 다핀 SMD (IC·트랜지스터·저항 어레이) ──
        Ic(c, k, fp, pre);
    }

    static double Pitch(List<PadDef> pads)
    {
        double best = double.MaxValue;
        for (int i = 0; i < pads.Count; i++)
            for (int j = i + 1; j < pads.Count; j++)
            {
                double d = Math.Max(Math.Abs(pads[i].X - pads[j].X), Math.Abs(pads[i].Y - pads[j].Y));
                if (d > 0.3 && d < best) best = d;
            }
        return best == double.MaxValue ? 2.54 : Math.Min(best, 10);
    }

    static void TwoPad(Component c, Ctx k, string fp, string pre, string val)
    {
        var a = c.Fp.Pads[0]; var b = c.Fp.Pads[1];
        bool alongX = Math.Abs(b.X - a.X) >= Math.Abs(b.Y - a.Y);
        double ccx = (a.X + b.X) / 2, ccy = (a.Y + b.Y) / 2;
        // 축 방향 좌표로: s = 축, t = 직각
        double Sa(PadDef p) => alongX ? p.X : p.Y;
        double Ext(PadDef p) => alongX ? p.W : p.H;   // 축 방향 패드 길이
        double Crs(PadDef p) => alongX ? p.H : p.W;   // 직각 방향 패드 폭
        double outer = Math.Abs(Sa(b) - Sa(a)) + (Ext(a) + Ext(b)) / 2;
        double inner = Math.Max(0.1, Math.Abs(Sa(b) - Sa(a)) - (Ext(a) + Ext(b)) / 2);
        double cross = Math.Max(Crs(a), Crs(b));
        char rp = pre.Length > 0 ? pre[0] : '?';

        double L, W;
        var mm = Metric.Match(fp);
        if (mm.Success) { string s = mm.Value; L = int.Parse(s[..2]) / 10.0; W = int.Parse(s[2..]) / 10.0; }
        else { L = Math.Max(inner + 0.4, outer * 0.68); W = cross * 0.9; }
        // 이름 크기가 패드와 너무 다르면 (inch 코드 등) 패드에 맞춤
        if (L > outer * 1.1 || L < inner) { L = Math.Max(inner + 0.4, outer * 0.68); W = cross * 0.9; }

        void Box(M m, double s1, double s2, double t1, double t2, double z1, double z2)
        {
            if (alongX) k.Box(m, ccx + s1, ccy + t1, ccx + s2, ccy + t2, z1, z2);
            else k.Box(m, ccx + t1, ccy + s1, ccx + t2, ccy + s2, z1, z2);
        }
        double hl = L / 2, hw = W / 2;
        // 극성 쪽: 'K','C','-' 이름 패드 또는 1번 패드
        var pol = c.Fp.Pads.FirstOrDefault(p => p.Name is "K" or "C" or "KA" or "CATHODE") ?? a;
        double polS = Sa(pol) - (alongX ? ccx : ccy);
        double ps = polS < 0 ? -1 : 1;

        bool diode = fp.StartsWith("SOD") || fp.StartsWith("SMA") || fp.StartsWith("SMB") || fp.StartsWith("SMC") || fp.Contains("DO-214") || fp.Contains("DO214") || fp.Contains("MELF") || fp.StartsWith("SMBJ") || fp.StartsWith("SMAJ");
        bool led = fp.Contains("LED") || pre == "LED" || val.Contains("LED");
        bool tant = fp.StartsWith("TT") || fp.StartsWith("TAN") || fp.Contains("TANT") || (rp == 'C' && (fp.StartsWith("CASE") || fp.StartsWith("EIA")));
        if (diode || (rp == 'D' && !led))
        {
            double h; double bodyL; double bodyW;
            if (fp.StartsWith("SOD123")) { bodyL = 2.7; bodyW = 1.6; h = 1.15; }
            else if (fp.StartsWith("SOD323")) { bodyL = 1.7; bodyW = 1.25; h = 0.95; }
            else if (fp.StartsWith("SOD523")) { bodyL = 1.2; bodyW = 0.8; h = 0.6; }
            else if (fp.StartsWith("SMC") || fp.Contains("DO-214AB") || fp.Contains("DO214AB")) { bodyL = 6.9; bodyW = 5.9; h = 2.3; }
            else if (fp.StartsWith("SMB") || fp.Contains("DO-214AA") || fp.Contains("DO214AA")) { bodyL = 4.3; bodyW = 3.6; h = 2.3; }
            else if (fp.StartsWith("SMA") || fp.Contains("DO-214AC") || fp.Contains("DO214AC")) { bodyL = 4.3; bodyW = 2.6; h = 2.2; }
            else { bodyL = Math.Max(inner + 0.5, outer * 0.6); bodyW = Math.Min(cross * 1.2, outer * 0.6); h = Math.Clamp(bodyW * 0.75, 0.6, 2.4); }
            if (bodyL > outer) bodyL = outer * 0.75;
            if (bodyL < inner) bodyL = inner + 0.3;
            double bh = bodyL / 2, bw = bodyW / 2;
            Box(M.Body, -bh, bh, -bw, bw, 0.05, h);
            // 캐소드 띠
            double b1 = ps * bh * 0.55, b2 = ps * bh * 0.82;
            Box(M.Band, Math.Min(b1, b2), Math.Max(b1, b2), -bw * 0.98, bw * 0.98, h - 0.01, h + 0.02);
            // 다리: 몸체 끝 → 패드
            foreach (var p in new[] { a, b })
            {
                double sc = Sa(p) - (alongX ? ccx : ccy);
                double sg = Math.Sign(sc), lw = Math.Min(Crs(p) * 0.6, bodyW * 0.6) / 2;
                double inS = sg * bh * 0.9, outS = sc + sg * Ext(p) * 0.25;
                if (sg * outS > sg * inS) Box(M.Tin, Math.Min(inS, outS), Math.Max(inS, outS), -lw, lw, 0, 0.18);
            }
            return;
        }
        if (led)
        {
            double h = Math.Clamp(W * 0.6, 0.5, 1.0);
            Box(M.LedBase, -hl, hl, -hw, hw, 0, h * 0.45);
            Box(M.Lens, -hl * 0.92, hl * 0.92, -hw * 0.92, hw * 0.92, h * 0.45, h);
            Box(M.Tin, -hl, -hl * 0.8, -hw, hw, 0, h * 0.45 + 0.01);
            Box(M.Tin, hl * 0.8, hl, -hw, hw, 0, h * 0.45 + 0.01);
            double m1 = ps * hl * 0.6, m2 = ps * hl * 0.8;   // 극성 표시 (초록 점 대신 진한 띠)
            Box(M.TantBand, Math.Min(m1, m2), Math.Max(m1, m2), -hw * 0.9, hw * 0.9, h, h + 0.01);
            return;
        }
        if (tant)
        {
            double h = Math.Clamp(W * 1.0, 1.2, 3.0);
            Box(M.Tant, -hl * 0.88, hl * 0.88, -hw, hw, 0.05, h);
            double b1 = ps * hl * 0.55, b2 = ps * hl * 0.8;   // + 쪽 띠
            Box(M.TantBand, Math.Min(b1, b2), Math.Max(b1, b2), -hw * 0.98, hw * 0.98, h - 0.01, h + 0.02);
            Box(M.Tin, -hl, -hl * 0.75, -hw * 0.6, hw * 0.6, 0, 0.12);
            Box(M.Tin, hl * 0.75, hl, -hw * 0.6, hw * 0.6, 0, 0.12);
            return;
        }
        bool isR = fp.StartsWith("R") || (rp == 'R' && !fp.StartsWith("C") && !fp.StartsWith("L"));
        bool isL = fp.StartsWith("L") || (rp == 'L' && !fp.StartsWith("C") && !fp.StartsWith("R")) || rp == 'B' && fp.StartsWith("B");
        bool isF = fp.StartsWith("F") || rp == 'F';
        double cap = Math.Min(0.5, L * 0.18);
        if (isR)
        {
            double h = Math.Clamp(W * 0.36, 0.3, 0.65);
            Box(M.Ceramic, -hl + cap * 0.5, hl - cap * 0.5, -hw, hw, 0, h - 0.04);
            Box(M.ResTop, -hl + cap, hl - cap, -hw * 0.96, hw * 0.96, h - 0.04, h);
            Box(M.Tin, -hl, -hl + cap, -hw, hw, 0, h + 0.01);
            Box(M.Tin, hl - cap, hl, -hw, hw, 0, h + 0.01);
            return;
        }
        if (isF)
        {
            double h = Math.Clamp(W * 0.55, 0.4, 2.5);
            Box(M.Ivory, -hl + cap, hl - cap, -hw, hw, 0, h);
            Box(M.Tin, -hl, -hl + cap, -hw, hw, 0, h + 0.01);
            Box(M.Tin, hl - cap, hl, -hw, hw, 0, h + 0.01);
            return;
        }
        double ch = isL ? Math.Clamp(W * 0.8, 0.5, 3.2) : Math.Clamp(W * 0.75, 0.45, 2.0);
        Box(isL ? M.Ferrite : M.CapBody, -hl + cap, hl - cap, -hw, hw, 0, ch);
        Box(M.Tin, -hl, -hl + cap, -hw, hw, 0, ch);
        Box(M.Tin, hl - cap, hl, -hw, hw, 0, ch);
    }

    static void Ic(Component c, Ctx k, string fp, string pre)
    {
        var pads = c.Fp.Pads;
        double ex1 = pads.Min(p => p.X), ex2 = pads.Max(p => p.X), ey1 = pads.Min(p => p.Y), ey2 = pads.Max(p => p.Y);
        const double tol = 0.3;
        // 패드 쪽 정하기: 0 왼 1 오 2 위 3 아래, -1 가운데(방열 패드 등)
        int SideOf(PadDef p)
        {
            double dL = p.X - ex1, dR = ex2 - p.X, dT = p.Y - ey1, dB = ey2 - p.Y;
            if (ex2 - ex1 < 0.01) { dL = dR = 1e9; }
            if (ey2 - ey1 < 0.01) { dT = dB = 1e9; }
            if (p.W > p.H * 1.1) { double m = Math.Min(dL, dR); return m < tol ? (dL <= dR ? 0 : 1) : -1; }
            if (p.H > p.W * 1.1) { double m = Math.Min(dT, dB); return m < tol ? (dT <= dB ? 2 : 3) : -1; }
            double mn = Math.Min(Math.Min(dL, dR), Math.Min(dT, dB));
            if (mn >= tol) return -1;
            return mn == dL ? 0 : mn == dR ? 1 : mn == dT ? 2 : 3;
        }
        var side = pads.Select(SideOf).ToArray();
        bool noLead = fp.Contains("QFN") || fp.Contains("DFN") || fp.Contains("SON") || fp.Contains("LGA") || fp.Contains("BGA") || fp.Contains("LLP");
        double ox1 = pads.Min(p => p.X - p.W / 2), ox2 = pads.Max(p => p.X + p.W / 2), oy1 = pads.Min(p => p.Y - p.H / 2), oy2 = pads.Max(p => p.Y + p.H / 2);
        double bx1, bx2, by1, by2;
        if (noLead) { bx1 = ox1 + 0.05; bx2 = ox2 - 0.05; by1 = oy1 + 0.05; by2 = oy2 - 0.05; }
        else
        {
            var sp = Enumerable.Range(0, 4).Select(s => pads.Where((p, i) => side[i] == s).ToList()).ToArray();
            var mid = pads.Where((p, i) => side[i] == -1).ToList();
            double ccx = (ex1 + ex2) / 2, ccy = (ey1 + ey2) / 2;
            bool hasLR = sp[0].Count + sp[1].Count > 0, hasTB = sp[2].Count + sp[3].Count > 0;
            // 패드 줄이 있는 쪽은 패드 안쪽 끝, 없는 쪽(핀 줄 방향)은 패드 범위 + 여유
            double Inner(int s)
            {
                var l = sp[s];
                if (l.Count > 0) return s switch { 0 => l.Max(p => p.X + p.W / 2), 1 => l.Min(p => p.X - p.W / 2), 2 => l.Max(p => p.Y + p.H / 2), _ => l.Min(p => p.Y - p.H / 2) };
                // 반대쪽에만 줄이 있으면: 그쪽의 가운데 패드(SOT223 탭 등) 안쪽 끝, 없으면 바깥 끝
                var m = s switch { 0 => mid.Where(p => p.X < ccx).ToList(), 1 => mid.Where(p => p.X > ccx).ToList(), 2 => mid.Where(p => p.Y < ccy).ToList(), _ => mid.Where(p => p.Y > ccy).ToList() };
                if (m.Count > 0) return s switch { 0 => m.Max(p => p.X + p.W / 2), 1 => m.Min(p => p.X - p.W / 2), 2 => m.Max(p => p.Y + p.H / 2), _ => m.Min(p => p.Y - p.H / 2) };
                return s switch { 0 => ox1, 1 => ox2, 2 => oy1, _ => oy2 };
            }
            if (hasLR) { bx1 = Inner(0); bx2 = Inner(1); }
            else { bx1 = ox1 - 0.25; bx2 = ox2 + 0.25; }
            if (hasTB) { by1 = Inner(2); by2 = Inner(3); }
            else { by1 = oy1 - 0.25; by2 = oy2 + 0.25; }
            // 한쪽 줄만 있는 축(SOT23: 위 2 / 아래 1)도 Inner 가 처리. 너무 얇으면 넓힘
            if (bx2 - bx1 < 0.6) { double m = (bx1 + bx2) / 2; bx1 = m - 0.4; bx2 = m + 0.4; }
            if (by2 - by1 < 0.6) { double m = (by1 + by2) / 2; by1 = m - 0.4; by2 = m + 0.4; }
        }
        double bw = bx2 - bx1, bl = by2 - by1, small = Math.Min(bw, bl);
        double h = fp switch
        {
            _ when fp.Contains("SOT223") || fp.Contains("SOT-223") => 1.7,
            _ when fp.Contains("SOT89") => 1.5,
            _ when fp.Contains("SOT") || fp.Contains("SC70") || fp.Contains("SC-70") => 1.1,
            _ when fp.Contains("TSSOP") || fp.Contains("MSOP") || fp.Contains("SSOP") || fp.Contains("TSOP") => 1.1,
            _ when fp.Contains("QFP") => 1.5,
            _ when noLead => 0.85,
            _ when fp.Contains("TLP") => 2.3,
            _ when fp.Contains("DPAK") || fp.Contains("TO252") || fp.Contains("TO-252") => 2.3,
            _ when fp.Contains("SOIC") || fp.StartsWith("SO") => 1.6,
            _ when fp.StartsWith("RA") => 0.5,
            _ => Math.Clamp(small * 0.3, 0.8, 2.5),
        };
        bool resArray = fp.StartsWith("RA") || pre == "RA" || pre == "RN";
        double z0 = noLead || resArray ? 0 : 0.1;
        if (resArray)
        {
            k.Box(M.Ceramic, bx1, by1, bx2, by2, 0, h - 0.04);
            k.Box(M.ResTop, bx1 + 0.05, by1 + 0.05, bx2 - 0.05, by2 - 0.05, h - 0.04, h);
            for (int i = 0; i < pads.Count; i++)
            {
                var p = pads[i];
                k.Box(M.Tin, Math.Max(p.X - p.W / 2, ox1), Math.Max(p.Y - p.H / 2, oy1), Math.Min(p.X + p.W / 2, ox2), Math.Min(p.Y + p.H / 2, oy2), 0, 0.08);
            }
            return;
        }
        k.Box(M.Body, bx1, by1, bx2, by2, z0, h);
        // 1번 핀 표시 (4핀 이상)
        if (pads.Count >= 4)
        {
            var p1 = pads.FirstOrDefault(p => p.Name == "1") ?? pads[0];
            double r = Math.Clamp(small * 0.08, 0.15, 0.5), ins = r * 1.8;
            double mx = Math.Clamp(p1.X, bx1 + ins, bx2 - ins), my = Math.Clamp(p1.Y, by1 + ins, by2 - ins);
            if (bx2 - bx1 > 2 * ins && by2 - by1 > 2 * ins) k.Cyl(M.Mark, mx, my, r, h, h + 0.015, 16);
        }
        if (noLead)
        {
            // 옆면에 보이는 패드 끝 (주석)
            for (int i = 0; i < pads.Count; i++)
            {
                if (side[i] < 0) continue;
                var p = pads[i];
                k.Box(M.Tin, p.X - p.W / 2, p.Y - p.H / 2, p.X + p.W / 2, p.Y + p.H / 2, 0, 0.06);
            }
            return;
        }
        // 갈매기 다리: 몸체 옆 (중간 높이) → 바깥으로 → 패드로 내려옴
        double zl = Math.Min(h * 0.45, 0.7), th = 0.15;
        for (int i = 0; i < pads.Count; i++)
        {
            int s = side[i]; var p = pads[i];
            bool hor = s is 0 or 1;
            if (s < 0)
            {
                // 가운데 패드: 몸체 밖으로 나온 부분만 탭으로
                double tx1 = p.X - p.W / 2, tx2 = p.X + p.W / 2, ty1 = p.Y - p.H / 2, ty2 = p.Y + p.H / 2;
                if (ty1 > by2 - 0.01 || ty2 < by1 + 0.01 || tx1 > bx2 - 0.01 || tx2 < bx1 + 0.01) k.Box(M.Tin, tx1 + 0.1, ty1 + 0.1, tx2 - 0.1, ty2 - 0.1, 0, 0.12);
                else
                {
                    if (ty2 > by2) k.Box(M.Tin, tx1 + 0.15, by2, tx2 - 0.15, ty2 - 0.2, 0, 0.12);
                    if (ty1 < by1) k.Box(M.Tin, tx1 + 0.15, ty1 + 0.2, tx2 - 0.15, by1, 0, 0.12);
                    if (tx2 > bx2) k.Box(M.Tin, bx2, ty1 + 0.15, tx2 - 0.2, ty2 - 0.15, 0, 0.12);
                    if (tx1 < bx1) k.Box(M.Tin, tx1 + 0.2, ty1 + 0.15, bx1, ty2 - 0.15, 0, 0.12);
                }
                continue;
            }
            double cross = hor ? p.H : p.W, len = hor ? p.W : p.H;
            double lw = Math.Min(cross * 0.7, 0.5) / 2;
            double pc = hor ? p.X : p.Y, sg = s is 0 or 2 ? -1 : 1;
            double edge = s switch { 0 => bx1, 1 => bx2, 2 => by1, _ => by2 };
            double footIn = pc - sg * len * 0.3, footOut = pc + sg * len * 0.3;
            if (sg * (footIn - edge) < 0.15) footIn = edge + sg * 0.15;
            if (sg * (footOut - footIn) <= 0.05) continue;
            double t = hor ? p.Y : p.X;
            void LB(double a1, double a2, double z1, double z2)
            {
                if (hor) k.Box(M.Tin, Math.Min(a1, a2), t - lw, Math.Max(a1, a2), t + lw, z1, z2);
                else k.Box(M.Tin, t - lw, Math.Min(a1, a2), t + lw, Math.Max(a1, a2), z1, z2);
            }
            LB(footIn, footOut, 0, th);                                  // 발
            LB(footIn - sg * th, footIn, 0, zl + th / 2);                 // 세운 부분
            LB(edge, footIn, zl - th / 2, zl + th / 2);                  // 몸체에서 나온 부분
        }
    }

    static void Tht(Component c, Ctx k, string fp, string pre, string val, RectD r)
    {
        var pads = c.Fp.Pads;
        char rp = pre.Length > 0 ? pre[0] : '?';
        bool led = fp.Contains("LED") || pre == "LED";
        if (pads.Count == 2)
        {
            var a = pads[0]; var b = pads[1];
            bool alongX = Math.Abs(b.X - a.X) >= Math.Abs(b.Y - a.Y);
            double span = alongX ? Math.Abs(b.X - a.X) : Math.Abs(b.Y - a.Y);
            double ccx = (a.X + b.X) / 2, ccy = (a.Y + b.Y) / 2;
            if (led)
            {
                double d = Math.Clamp(Math.Min(r.X2 - r.X1, r.Y2 - r.Y1), 3, 10);
                k.Cyl(M.Lens, ccx, ccy, d / 2 + 0.4, 1.0, 2.0, 24);
                k.Cyl(M.Lens, ccx, ccy, d / 2, 2.0, 2.0 + d * 1.1, 24);
                return;
            }
            if ((rp == 'R' || rp == 'D') && span >= 5)
            {
                // 누운 축형 부품 (저항·다이오드)
                double len = rp == 'R' ? Math.Min(span - 2.5, 6.3) : Math.Min(span - 2.5, 5.2);
                double rad = rp == 'R' ? 1.15 : 1.35, zc = rad + 0.3;
                double c0 = alongX ? ccy : ccx, s0 = alongX ? ccx : ccy;
                k.CylH(rp == 'R' ? M.BeigeR : M.Body, s0 - len / 2, s0 + len / 2, c0, zc, rad, alongX);
                if (rp == 'D')
                {
                    double ps = ((alongX ? a.X : a.Y) < s0) ? -1 : 1;
                    k.CylH(M.Band, s0 + ps * len * 0.3, s0 + ps * len * 0.42, c0, zc, rad + 0.02, alongX);
                }
                // 다리
                double lw = 0.3;
                foreach (var p in new[] { a, b })
                {
                    double ps = alongX ? p.X : p.Y, sg = Math.Sign(ps - s0);
                    double e = s0 + sg * len / 2;
                    if (alongX) { k.Box(M.Tin, Math.Min(e, ps), c0 - lw, Math.Max(e, ps) + lw * sg * 0, c0 + lw, zc - lw, zc + lw); k.Box(M.Tin, ps - lw, c0 - lw, ps + lw, c0 + lw, 0, zc + lw); }
                    else { k.Box(M.Tin, c0 - lw, Math.Min(e, ps), c0 + lw, Math.Max(e, ps), zc - lw, zc + lw); k.Box(M.Tin, c0 - lw, ps - lw, c0 + lw, ps + lw, 0, zc + lw); }
                }
                return;
            }
            if (rp == 'C')
            {
                // 필름/세라믹 콘덴서: 작은 상자
                k.Box(M.Blue, r.X1 + 0.3, r.Y1 + 0.3, r.X2 - 0.3, r.Y2 - 0.3, 0.5, Math.Clamp(Math.Max(r.X2 - r.X1, r.Y2 - r.Y1), 4, 12));
                return;
            }
        }
        if (fp.Contains("DIP") || (rp == 'U' && pads.Count >= 6 && pads.Count % 2 == 0))
        {
            var xs = pads.Select(p => Math.Round(p.X, 1)).Distinct().OrderBy(v => v).ToList();
            var ys = pads.Select(p => Math.Round(p.Y, 1)).Distinct().OrderBy(v => v).ToList();
            bool colsX = xs.Count == 2;   // 두 열이 x 로 나뉨
            if (colsX || ys.Count == 2)
            {
                double gap = colsX ? xs[1] - xs[0] : ys[1] - ys[0];
                double inset = Math.Min(0.64, gap * 0.1);
                double a1 = (colsX ? xs[0] : ys[0]) + inset, a2 = (colsX ? xs[1] : ys[1]) - inset;
                double l1 = (colsX ? pads.Min(p => p.Y) : pads.Min(p => p.X)) - 1.0, l2 = (colsX ? pads.Max(p => p.Y) : pads.Max(p => p.X)) + 1.0;
                double h = 3.8;
                if (colsX) k.Box(M.Body, a1, l1, a2, l2, 0.5, h); else k.Box(M.Body, l1, a1, l2, a2, 0.5, h);
                foreach (var p in pads)
                {
                    bool left = colsX ? p.X < (xs[0] + xs[1]) / 2 : p.Y < (ys[0] + ys[1]) / 2;
                    double e = colsX ? (left ? a1 : a2) : (left ? a1 : a2);
                    if (colsX) { k.Box(M.Tin, Math.Min(p.X, e), p.Y - 0.25, Math.Max(p.X, e), p.Y + 0.25, 1.3, 1.55); k.Box(M.Tin, p.X - 0.25, p.Y - 0.25, p.X + 0.25, p.Y + 0.25, 0, 1.55); }
                    else { k.Box(M.Tin, p.X - 0.25, Math.Min(p.Y, e), p.X + 0.25, Math.Max(p.Y, e), 1.3, 1.55); k.Box(M.Tin, p.X - 0.25, p.Y - 0.25, p.X + 0.25, p.Y + 0.25, 0, 1.55); }
                }
                var p1 = pads.FirstOrDefault(p => p.Name == "1") ?? pads[0];
                double mx = colsX ? Math.Clamp(p1.X, a1 + 0.9, a2 - 0.9) : Math.Clamp(p1.X, l1 + 0.9, l2 - 0.9);
                double my = colsX ? Math.Clamp(p1.Y, l1 + 0.9, l2 - 0.9) : Math.Clamp(p1.Y, a1 + 0.9, a2 - 0.9);
                k.Cyl(M.Mark, mx, my, 0.45, h, h + 0.015, 16);
                return;
            }
        }
        // 그 밖의 스루홀: 코트야드 상자
        double dim = Math.Min(r.X2 - r.X1, r.Y2 - r.Y1);
        double hh = Math.Clamp(dim * 0.6, 2, 12);
        k.Box(M.Body, r.X1 + 0.15, r.Y1 + 0.15, r.X2 - 0.15, r.Y2 - 0.15, 0.3, hh);
    }

    // ───────────────────────── 기판 그림 ─────────────────────────
    static (byte r, byte g, byte b) C(int r, int g, int b) => ((byte)r, (byte)g, (byte)b);
    static ((byte r, byte g, byte b) bare, (byte r, byte g, byte b) cu) MaskTone(int m) => m switch
    {
        1 => (C(17, 18, 20), C(38, 40, 44)),
        2 => (C(10, 36, 96), C(30, 70, 146)),
        3 => (C(122, 16, 20), C(168, 38, 36)),
        4 => (C(214, 216, 212), C(234, 235, 231)),
        5 => (C(56, 20, 80), C(92, 46, 122)),
        6 => (C(190, 158, 18), C(220, 192, 58)),
        _ => (C(13, 76, 38), C(40, 128, 58)),
    };
    static (byte r, byte g, byte b) MetalTone(int f) => f switch { 1 => C(200, 203, 208), 2 => C(204, 126, 82), _ => C(222, 182, 98) };

    /// <summary>한 면(0 TOP, 1 BOTTOM)의 그림: 보드 좌표 그대로 (위에서 내려다본 방향). 알파 0 = 구멍·보드 밖</summary>
    static byte[] BoardImage(Board b, GlbOptions o, int side, double s)
    {
        int w = Math.Max(4, (int)Math.Ceiling(b.Width * s)), h = Math.Max(4, (int)Math.Ceiling(b.Height * s));
        var board = new Mask(w, h, s); var cu = new Mask(w, h, s); var open = new Mask(w, h, s);
        var hole = new Mask(w, h, s); var via = new Mask(w, h, s); var silk = new Mask(w, h, s);
        board.Polygon(b.OutlinePts(32));
        foreach (var k in b.Cutouts) if (!k.Keepout && k.Valid) hole.Polygon(k.Outline(72));
        var pads = b.AllPads();
        double mm = b.Rules.MaskMargin;
        foreach (var q in b.Pours.Where(q => q.Layer == side))
        {
            foreach (var r in q.Rects) cu.Rect((r[0] - 0.5) * q.G, (r[1] - 0.5) * q.G, (r[2] + 0.5) * q.G, (r[3] + 0.5) * q.G);
            foreach (var sp in q.Spokes ?? new()) cu.Capsule(sp[0], sp[1], sp[2], sp[3], sp[4]);
        }
        foreach (var t in b.Tracks.Where(t => t.Layer == side)) cu.Capsule(t.X1, t.Y1, t.X2, t.Y2, t.W);
        foreach (var p in pads)
        {
            if (!p.OnLayer(side)) continue;
            if (!Gerber.IsNpth(p)) cu.Pad(p.X, p.Y, p.W, p.H, p.Shape);
            open.Pad(p.X, p.Y, Math.Max(0.01, p.W + 2 * mm), Math.Max(0.01, p.H + 2 * mm), p.Shape);
            if (!p.Smd && p.Drill > 0)
            {
                if (Gerber.SlotOf(p) is { } sl) hole.Capsule(sl.x1, sl.y1, sl.x2, sl.y2, p.Drill);
                else hole.Capsule(p.X, p.Y, p.X, p.Y, p.Drill);
            }
        }
        foreach (var v in b.Vias) { cu.Capsule(v.X, v.Y, v.X, v.Y, v.D); via.Capsule(v.X, v.Y, v.X, v.Y, v.Drill); }
        foreach (var sl in b.Slots.Where(sl => sl.Valid))
        {
            if (sl.Plated) cu.Capsule(sl.X1, sl.Y1, sl.X2, sl.Y2, 2 * sl.OuterR);
            open.Capsule(sl.X1, sl.Y1, sl.X2, sl.Y2, 2 * sl.OuterR + 2 * mm);
            hole.Capsule(sl.X1, sl.Y1, sl.X2, sl.Y2, sl.W);
        }
        Gerber.Silk(b, (x1, y1, x2, y2, lw) => silk.Capsule(x1, y1, x2, y2, lw), (cx, cy, d) => silk.Capsule(cx, cy, cx, cy, d), side);

        var (bare, cuc) = MaskTone(o.Mask);
        var metal = MetalTone(o.Finish);
        var silkc = o.BlackSilk ? C(30, 30, 30) : C(238, 238, 230);
        var fr4 = C(176, 160, 110);
        var px = new byte[w * h * 4];
        for (int i = 0; i < w * h; i++)
        {
            int j = i * 4;
            if (!board.M[i] || hole.M[i]) { px[j] = 0; px[j + 1] = 0; px[j + 2] = 0; px[j + 3] = 0; continue; }
            (byte r, byte g, byte b) col;
            if (open.M[i]) col = cu.M[i] ? metal : fr4;
            else if (silk.M[i]) col = silkc;
            else if (via.M[i]) col = ((byte)(cuc.r * 0.6), (byte)(cuc.g * 0.6), (byte)(cuc.b * 0.6));
            else col = cu.M[i] ? cuc : bare;
            px[j] = col.r; px[j + 1] = col.g; px[j + 2] = col.b; px[j + 3] = 255;
        }
        return Png(w, h, px);
    }

    /// <summary>흑백 래스터 (화소 중심이 도형 안이면 칠함)</summary>
    sealed class Mask
    {
        public readonly bool[] M; readonly int w, h; readonly double s;
        public Mask(int w, int h, double s) { this.w = w; this.h = h; this.s = s; M = new bool[w * h]; }

        public void Rect(double x1, double y1, double x2, double y2)
        {
            int i1 = Math.Max(0, (int)Math.Ceiling(x1 * s - 0.5)), i2 = Math.Min(w - 1, (int)Math.Floor(x2 * s - 0.5));
            int j1 = Math.Max(0, (int)Math.Ceiling(y1 * s - 0.5)), j2 = Math.Min(h - 1, (int)Math.Floor(y2 * s - 0.5));
            for (int j = j1; j <= j2; j++) for (int i = i1; i <= i2; i++) M[j * w + i] = true;
        }

        public void Capsule(double x1, double y1, double x2, double y2, double wd)
        {
            double r = Math.Max(wd / 2, 0.5 / s);
            double r2 = r * r;
            int i1 = Math.Max(0, (int)Math.Floor((Math.Min(x1, x2) - r) * s)), i2 = Math.Min(w - 1, (int)Math.Ceiling((Math.Max(x1, x2) + r) * s));
            int j1 = Math.Max(0, (int)Math.Floor((Math.Min(y1, y2) - r) * s)), j2 = Math.Min(h - 1, (int)Math.Ceiling((Math.Max(y1, y2) + r) * s));
            double dx = x2 - x1, dy = y2 - y1, ll = dx * dx + dy * dy;
            for (int j = j1; j <= j2; j++)
            {
                double y = (j + 0.5) / s;
                for (int i = i1; i <= i2; i++)
                {
                    double x = (i + 0.5) / s;
                    double t = ll < 1e-12 ? 0 : Math.Clamp(((x - x1) * dx + (y - y1) * dy) / ll, 0, 1);
                    double ex = x - x1 - t * dx, ey = y - y1 - t * dy;
                    if (ex * ex + ey * ey <= r2) M[j * w + i] = true;
                }
            }
        }

        public void Pad(double x, double y, double pw, double ph, PadShape sh)
        {
            if (sh == PadShape.Rect) { Rect(x - pw / 2, y - ph / 2, x + pw / 2, y + ph / 2); return; }
            if (sh == PadShape.Circle || Math.Abs(pw - ph) < 1e-6) { Capsule(x, y, x, y, Math.Min(pw, ph)); return; }
            double d = Math.Min(pw, ph), half = Math.Abs(pw - ph) / 2;
            if (pw > ph) Capsule(x - half, y, x + half, y, d); else Capsule(x, y - half, x, y + half, d);
        }

        /// <summary>다각형 (짝홀 규칙 스캔라인)</summary>
        public void Polygon(IList<(double x, double y)> pts)
        {
            if (pts.Count < 3) return;
            var xs = new List<double>();
            int j1 = Math.Max(0, (int)Math.Floor(pts.Min(p => p.y) * s)), j2 = Math.Min(h - 1, (int)Math.Ceiling(pts.Max(p => p.y) * s));
            for (int j = j1; j <= j2; j++)
            {
                double y = (j + 0.5) / s;
                xs.Clear();
                for (int i = 0; i < pts.Count; i++)
                {
                    var a = pts[i]; var b = pts[(i + 1) % pts.Count];
                    if ((a.y <= y && b.y > y) || (b.y <= y && a.y > y)) xs.Add(a.x + (y - a.y) / (b.y - a.y) * (b.x - a.x));
                }
                xs.Sort();
                for (int k = 0; k + 1 < xs.Count; k += 2)
                {
                    int i1 = Math.Max(0, (int)Math.Ceiling(xs[k] * s - 0.5)), i2 = Math.Min(w - 1, (int)Math.Floor(xs[k + 1] * s - 0.5));
                    for (int i = i1; i <= i2; i++) M[j * w + i] = true;
                }
            }
        }
    }

    // ───────────────────────── PNG ─────────────────────────
    static readonly uint[] CrcTable = Enumerable.Range(0, 256).Select(n =>
    {
        uint c = (uint)n;
        for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
        return c;
    }).ToArray();

    static uint Crc(byte[] data, int off, int len, uint crc = 0xFFFFFFFFu)
    {
        for (int i = 0; i < len; i++) crc = CrcTable[(crc ^ data[off + i]) & 0xFF] ^ (crc >> 8);
        return crc;
    }

    /// <summary>RGBA 8비트 PNG (행 필터 Sub)</summary>
    public static byte[] Png(int w, int h, byte[] rgba)
    {
        var raw = new byte[(w * 4 + 1) * h];
        for (int y = 0; y < h; y++)
        {
            int ro = y * (w * 4 + 1), so = y * w * 4;
            raw[ro] = 1;   // Sub
            for (int x = 0; x < w * 4; x++)
                raw[ro + 1 + x] = (byte)(rgba[so + x] - (x >= 4 ? rgba[so + x - 4] : 0));
        }
        byte[] z;
        using (var ms = new MemoryStream())
        {
            using (var zs = new ZLibStream(ms, CompressionLevel.Optimal, true)) zs.Write(raw, 0, raw.Length);
            z = ms.ToArray();
        }
        using var o = new MemoryStream();
        o.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        void Chunk(string type, byte[] data)
        {
            var len = new byte[4]; BE(len, 0, (uint)data.Length); o.Write(len);
            var td = new byte[4 + data.Length];
            Encoding.ASCII.GetBytes(type).CopyTo(td, 0); data.CopyTo(td, 4);
            o.Write(td);
            var crc = new byte[4]; BE(crc, 0, Crc(td, 0, td.Length) ^ 0xFFFFFFFFu); o.Write(crc);
        }
        var ihdr = new byte[13];
        BE(ihdr, 0, (uint)w); BE(ihdr, 4, (uint)h); ihdr[8] = 8; ihdr[9] = 6; ihdr[10] = 0; ihdr[11] = 0; ihdr[12] = 0;
        Chunk("IHDR", ihdr); Chunk("IDAT", z); Chunk("IEND", Array.Empty<byte>());
        return o.ToArray();
    }
    static void BE(byte[] a, int i, uint v) { a[i] = (byte)(v >> 24); a[i + 1] = (byte)(v >> 16); a[i + 2] = (byte)(v >> 8); a[i + 3] = (byte)v; }

    // ───────────────────────── GLB 쓰기 ─────────────────────────
    static byte[] Write(List<Node> nodes, byte[][] tex, GlbOptions o, Board b)
    {
        var bin = new MemoryStream();
        var views = new JsonArray(); var accs = new JsonArray(); var meshes = new JsonArray(); var jnodes = new JsonArray();
        int View(byte[] data, int? target)
        {
            while (bin.Length % 4 != 0) bin.WriteByte(0);
            var v = new JsonObject { ["buffer"] = 0, ["byteOffset"] = bin.Length, ["byteLength"] = data.Length };
            if (target != null) v["target"] = target;
            bin.Write(data);
            views.Add(v);
            return views.Count - 1;
        }
        int Acc(int view, int comp, int count, string type, float[]? min = null, float[]? max = null)
        {
            var a = new JsonObject { ["bufferView"] = view, ["componentType"] = comp, ["count"] = count, ["type"] = type };
            if (min != null) a["min"] = new JsonArray(min.Select(x => (JsonNode)x).ToArray());
            if (max != null) a["max"] = new JsonArray(max.Select(x => (JsonNode)x).ToArray());
            accs.Add(a);
            return accs.Count - 1;
        }
        static byte[] F(List<float> l) { var r = new byte[l.Count * 4]; Buffer.BlockCopy(l.ToArray(), 0, r, 0, r.Length); return r; }
        static byte[] U(List<int> l) { var r = new byte[l.Count * 4]; Buffer.BlockCopy(l.ToArray(), 0, r, 0, r.Length); return r; }
        if (!BitConverter.IsLittleEndian) throw new NotSupportedException("big-endian");

        var used = new SortedSet<int>();
        foreach (var n in nodes) foreach (var k in n.Parts.Keys) used.Add(k);
        var matIndex = new Dictionary<int, int>();
        var mats = new JsonArray();
        foreach (int m in used)
        {
            var (name, r, g, bb, metal, rough) = MatDef((M)m, o);
            var pbr = new JsonObject { ["baseColorFactor"] = new JsonArray(r, g, bb, 1f), ["metallicFactor"] = metal, ["roughnessFactor"] = rough };
            var mo = new JsonObject { ["name"] = name, ["pbrMetallicRoughness"] = pbr };
            if ((M)m is M.BoardTop or M.BoardBot)
            {
                pbr["baseColorTexture"] = new JsonObject { ["index"] = (M)m == M.BoardTop ? 0 : 1 };
                mo["alphaMode"] = "MASK"; mo["alphaCutoff"] = 0.5;
            }
            if ((M)m is M.Edge or M.Plated) mo["doubleSided"] = true;
            matIndex[m] = mats.Count;
            mats.Add(mo);
        }

        var children = new JsonArray();
        foreach (var n in nodes)
        {
            var prims = new JsonArray();
            foreach (var (m, p) in n.Parts.OrderBy(kv => kv.Key))
            {
                if (p.I.Count == 0) continue;
                int vc = p.VCount;
                float[] mn = { float.MaxValue, float.MaxValue, float.MaxValue }, mx = { float.MinValue, float.MinValue, float.MinValue };
                for (int i = 0; i < vc; i++) for (int a = 0; a < 3; a++) { float v = p.P[i * 3 + a]; if (v < mn[a]) mn[a] = v; if (v > mx[a]) mx[a] = v; }
                var attrs = new JsonObject
                {
                    ["POSITION"] = Acc(View(F(p.P), 34962), 5126, vc, "VEC3", mn, mx),
                    ["NORMAL"] = Acc(View(F(p.N), 34962), 5126, vc, "VEC3"),
                };
                if (p.T.Count == vc * 2) attrs["TEXCOORD_0"] = Acc(View(F(p.T), 34962), 5126, vc, "VEC2");
                int ia = Acc(View(U(p.I), 34963), 5125, p.I.Count, "SCALAR");
                prims.Add(new JsonObject { ["attributes"] = attrs, ["indices"] = ia, ["material"] = matIndex[m], ["mode"] = 4 });
            }
            if (prims.Count == 0) continue;
            meshes.Add(new JsonObject { ["name"] = n.Name, ["primitives"] = prims });
            var jn = new JsonObject { ["name"] = n.Name, ["mesh"] = meshes.Count - 1 };
            if (n.Extras != null) jn["extras"] = n.Extras;
            jnodes.Add(jn);
            children.Add(jnodes.Count - 1);
        }
        // 맨 위 노드 (보드 이름)
        jnodes.Add(new JsonObject { ["name"] = string.IsNullOrEmpty(b.Name) ? "board" : b.Name, ["children"] = children });
        int root = jnodes.Count - 1;

        var images = new JsonArray();
        foreach (var t in tex) images.Add(new JsonObject { ["bufferView"] = View(t, null), ["mimeType"] = "image/png" });
        while (bin.Length % 4 != 0) bin.WriteByte(0);

        var gltf = new JsonObject
        {
            ["asset"] = new JsonObject { ["version"] = "2.0", ["generator"] = AppVersion.Title },
            ["scene"] = 0,
            ["scenes"] = new JsonArray(new JsonObject { ["name"] = b.Name, ["nodes"] = new JsonArray(root) }),
            ["nodes"] = jnodes,
            ["meshes"] = meshes,
            ["materials"] = mats,
            ["textures"] = new JsonArray(new JsonObject { ["sampler"] = 0, ["source"] = 0 }, new JsonObject { ["sampler"] = 0, ["source"] = 1 }),
            ["images"] = images,
            ["samplers"] = new JsonArray(new JsonObject { ["magFilter"] = 9729, ["minFilter"] = 9987, ["wrapS"] = 33071, ["wrapT"] = 33071 }),
            ["accessors"] = accs,
            ["bufferViews"] = views,
            ["buffers"] = new JsonArray(new JsonObject { ["byteLength"] = bin.Length }),
        };
        var json = Encoding.UTF8.GetBytes(gltf.ToJsonString());
        int jlen = (json.Length + 3) & ~3;
        var binArr = bin.ToArray();
        using var o2 = new MemoryStream();
        var bw = new BinaryWriter(o2);
        bw.Write(0x46546C67u); bw.Write(2u); bw.Write((uint)(12 + 8 + jlen + 8 + binArr.Length));
        bw.Write((uint)jlen); bw.Write(0x4E4F534Au); bw.Write(json); for (int i = json.Length; i < jlen; i++) bw.Write((byte)0x20);
        bw.Write((uint)binArr.Length); bw.Write(0x004E4942u); bw.Write(binArr);
        bw.Flush();
        return o2.ToArray();
    }
}
