// yPCBArtwork - 사용자 풋프린트 라이브러리
//  풋프린트 편집기에서 그린 풋프린트(패드 + 실크)를 JSON 파일 하나에 모아 저장한다.
//  Footprints.Make / TryMake 가 이름을 찾을 때 라이브러리를 파라메트릭 생성기보다 먼저 본다.
//  단위: mm, 원점: 부품 중심
using System.Text.Json;
using System.Text.Json.Serialization;

namespace YPcb.Core;

public class FootprintLibrary
{
    public List<Footprint> Items = new();
    [JsonIgnore] public string? FilePath;
    /// <summary>외부 라이브러리(읽기 전용): 이 라이브러리에 없는 이름을 차례로 찾음</summary>
    [JsonIgnore] public List<FootprintLibrary> Externals = new();
    /// <summary>true 면 저장할 때 %APPDATA% 에 사본과 날짜별 백업도 남김 (프로그램의 내 라이브러리만)</summary>
    [JsonIgnore] public bool Backup;

    /// <summary>프로그램 전체에서 쓰는 라이브러리 (앱 시작 시 기본 파일에서 읽음)</summary>
    public static FootprintLibrary Current = new();

    /// <summary>기본 라이브러리 파일: 실행 파일과 같은 폴더</summary>
    public static string DefaultPath => Path.Combine(AppContext.BaseDirectory, "footprints.ypfl");
    /// <summary>실행 폴더에 쓸 수 없을 때(예: Program Files) 쓰는 위치. 예전 버전도 여기에 저장했음</summary>
    public static string AppDataPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "yPCBArtwork", "footprints.ypfl");

    static bool CanWriteDir(string dir)
    {
        try
        {
            var probe = Path.Combine(dir, ".ypcb_write_test");
            File.WriteAllText(probe, ""); File.Delete(probe);
            return true;
        }
        catch { return false; }
    }

    /// <summary>
    /// 프로그램 시작 시 라이브러리 열기
    ///  - 실행 폴더의 footprints.ypfl 을 쓴다 (쓸 수 없는 폴더면 %APPDATA%)
    ///  - 실행 폴더에 없고 예전 위치(%APPDATA%)에 있으면 그것을 옮겨 온다
    ///  - 처음이면 기본 풋프린트(SOIC, LQFP, QFN, 칩 R/C …)로 채운다
    /// </summary>
    public static FootprintLibrary OpenDefault(Action<string>? log = null)
    {
        var set = LibSettings.Load();
        string path = !string.IsNullOrWhiteSpace(set.MainPath) ? set.MainPath!
            : CanWriteDir(AppContext.BaseDirectory) ? DefaultPath : AppDataPath;
        FootprintLibrary lib;
        bool changed = false;
        if (File.Exists(path))
        {
            lib = Load(path);
            // 다른 폴더의 새 버전에서 만든 풋프린트가 사본(%APPDATA%)에만 있으면 되살림
            if (path != AppDataPath && File.Exists(AppDataPath) && File.GetLastWriteTimeUtc(AppDataPath) > File.GetLastWriteTimeUtc(path).AddSeconds(5))
            {
                int n = lib.MergeMissing(Load(AppDataPath));
                if (n > 0) { log?.Invoke($"최근 사본({AppDataPath})에만 있던 풋프린트 {n}개를 되살렸습니다"); changed = true; }
            }
        }
        else if (path != AppDataPath && File.Exists(AppDataPath))
        {
            // 새 폴더에 프로그램을 풀었을 때: 마지막으로 저장한 사본에서 가져옴
            lib = Load(AppDataPath);
            log?.Invoke($"풋프린트 라이브러리를 마지막 사본에서 가져왔습니다: {AppDataPath} → {path}");
            changed = true;
        }
        else { lib = new FootprintLibrary(); changed = true; }
        lib.Backup = true;
        lib.FilePath = path;
        int added = lib.AddStandard();
        if (added > 0) { log?.Invoke($"기본 풋프린트 {added}개를 라이브러리에 넣었습니다"); changed = true; }
        int upgraded = lib.UpgradeStandard();
        if (upgraded > 0) { log?.Invoke($"예전 기본 풋프린트 {upgraded}개를 새 기준(YPC20A·DUTCHCOFFEE 거버) 모양으로 바꿨습니다 (직접 고친 것은 그대로)"); changed = true; }
        if (changed)
            try { lib.Save(path); } catch (Exception ex) { log?.Invoke("  ⚠ 라이브러리 저장 실패: " + ex.Message); }
        else WriteBackups(path, lib.Serialize());   // 시작할 때마다 사본을 최신으로 (다른 폴더에 새 버전을 풀어도 이어 씀)
        lib.LoadExternals(set.External, log);
        return lib;
    }

    /// <summary>설정에 등록된 외부 라이브러리 파일들을 읽음 (없는 파일은 건너뜀)</summary>
    public void LoadExternals(IEnumerable<string> paths, Action<string>? log = null)
    {
        Externals.Clear();
        foreach (var p in paths)
        {
            try
            {
                if (!File.Exists(p)) { log?.Invoke($"  ⚠ 외부 라이브러리 파일이 없습니다: {p}"); continue; }
                var e = Load(p); Externals.Add(e);
                log?.Invoke($"외부 풋프린트 라이브러리: {e.Items.Count}개 ({p})");
            }
            catch (Exception ex) { log?.Invoke($"  ⚠ 외부 라이브러리를 읽지 못했습니다: {p} — {ex.Message}"); }
        }
    }

    /// <summary>other 에만 있는 이름을 추가. 추가한 개수 (같은 이름은 그대로 둠)</summary>
    public int MergeMissing(FootprintLibrary other)
    {
        int n = 0;
        foreach (var f in other.Items) if (Items.All(x => Key(x.Name) != Key(f.Name))) { Put(f); n++; }
        return n;
    }

    /// <summary>기본 풋프린트와 똑같은가 (아니면 사용자가 만들었거나 고친 것)</summary>
    public static bool IsStandard(Footprint fp)
    {
        standardJson ??= FootprintGen.Standard().GroupBy(f => Key(f.Name)).ToDictionary(g => g.Key, g => JsonSerializer.Serialize(g.First(), JsonOpt));
        return standardJson.TryGetValue(Key(fp.Name), out var j) && j == JsonSerializer.Serialize(fp, JsonOpt);
    }
    static Dictionary<string, string>? standardJson;

    /// <summary>날짜별 백업 폴더 (%APPDATA%\yPCBArtwork\backup)</summary>
    public static string BackupDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "yPCBArtwork", "backup");

    /// <summary>기본 풋프린트 중 라이브러리에 없는 이름만 추가. 추가한 개수</summary>
    public int AddStandard()
    {
        int n = 0;
        foreach (var f in FootprintGen.Standard())
            if (FindOwn(f.Name) == null) { Put(f); n++; }
        return n;
    }

    /// <summary>
    /// v0.18.0 까지의 기본 풋프린트를 그대로 쓰고 있으면(사용자가 고치지 않았으면) 지금 기본 모양으로 바꿈. 바꾼 개수.
    /// 예전 기본 모양은 지문(Ypc20Footprints.OldStandardHashes)으로 알아봄 — 직접 고친 풋프린트는 지문이 달라 그대로 둠
    /// </summary>
    public int UpgradeStandard()
    {
        int n = 0;
        var std = FootprintGen.Standard().GroupBy(f => Key(f.Name)).ToDictionary(g => g.Key, g => g.First());
        foreach (var it in Items.ToList())
            if (std.TryGetValue(Key(it.Name), out var nf) && Ypc20Footprints.OldStandardHashes.Contains(Ypc20Footprints.Hash(it)) && Ypc20Footprints.Hash(nf) != Ypc20Footprints.Hash(it))
            { Put(nf); n++; }
        return n;
    }

    static string Key(string name) => name.Trim().ToUpperInvariant();

    public Footprint? Find(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        var k = Key(name);
        return Items.FirstOrDefault(f => Key(f.Name) == k)
            ?? Externals.Select(e => e.Items.FirstOrDefault(f => Key(f.Name) == k)).FirstOrDefault(f => f != null);
    }

    /// <summary>이 라이브러리에만 있는 것 (외부 라이브러리 제외)</summary>
    public Footprint? FindOwn(string? name) =>
        string.IsNullOrWhiteSpace(name) ? null : Items.FirstOrDefault(f => Key(f.Name) == Key(name));

    /// <summary>내 라이브러리 + 외부 라이브러리 (같은 이름은 앞의 것만)</summary>
    public IEnumerable<Footprint> AllItems()
    {
        var seen = new HashSet<string>();
        foreach (var f in Items.Concat(Externals.SelectMany(e => e.Items)))
            if (seen.Add(Key(f.Name))) yield return f;
    }

    /// <summary>같은 이름이 있으면 교체, 없으면 추가 (사본을 저장)</summary>
    public void Put(Footprint fp)
    {
        var copy = Clone(fp);
        int i = Items.FindIndex(f => Key(f.Name) == Key(fp.Name));
        if (i >= 0) Items[i] = copy; else Items.Add(copy);
        Items.Sort((a, b) => NaturalCompare.Compare(a.Name, b.Name));
    }

    public bool Remove(string name) => Items.RemoveAll(f => Key(f.Name) == Key(name)) > 0;

    // ---------- 저장/불러오기 ----------
    static readonly JsonSerializerOptions JsonOpt = new()
    {
        IncludeFields = true, WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };
    class LibFile { public string Format = "yPCBArtwork-footprints"; public int Version = 1; public List<Footprint> Footprints = new(); }

    public string Serialize() => JsonSerializer.Serialize(new LibFile { Footprints = Items }, JsonOpt);

    public static FootprintLibrary Deserialize(string text)
    {
        var o = JsonSerializer.Deserialize<LibFile>(text, JsonOpt);
        if (o == null || o.Format != "yPCBArtwork-footprints") throw new InvalidDataException("yPCBArtwork 풋프린트 라이브러리 파일이 아닙니다");
        var lib = new FootprintLibrary();
        foreach (var f in o.Footprints) { f.Pads ??= new(); f.Silk ??= new(); f.Arcs ??= new(); lib.Put(f); }
        return lib;
    }

    public static FootprintLibrary Load(string path)
    {
        var lib = Deserialize(File.ReadAllText(path));
        lib.FilePath = path;
        return lib;
    }

    /// <summary>파일이 없으면 빈 라이브러리 (경로는 기억해 두어 첫 저장 때 만든다)</summary>
    public static FootprintLibrary LoadOrEmpty(string path) =>
        File.Exists(path) ? Load(path) : new FootprintLibrary { FilePath = path };

    public void Save(string? path = null)
    {
        path ??= FilePath ?? DefaultPath;
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var text = Serialize();
        File.WriteAllText(path, text);
        FilePath = path;
        if (Backup) WriteBackups(path, text);
    }

    // 프로그램을 새 폴더에 풀거나 파일을 지워도 되살릴 수 있게: %APPDATA% 사본 + 날짜별 백업(최근 30개)
    static void WriteBackups(string path, string text)
    {
        try
        {
            if (!string.Equals(Path.GetFullPath(path), Path.GetFullPath(AppDataPath), StringComparison.OrdinalIgnoreCase))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(AppDataPath)!);
                File.WriteAllText(AppDataPath, text);
            }
            Directory.CreateDirectory(BackupDir);
            File.WriteAllText(Path.Combine(BackupDir, $"footprints-{DateTime.Now:yyyyMMdd}.ypfl"), text);
            foreach (var old in Directory.GetFiles(BackupDir, "footprints-*.ypfl").OrderByDescending(f => f).Skip(30)) File.Delete(old);
        }
        catch { /* 백업 실패는 저장을 막지 않음 */ }
    }

    // ---------- 풋프린트 도우미 ----------
    public static Footprint Clone(Footprint fp) => new()
    {
        Name = fp.Name,
        Pads = fp.Pads.Select(p => new PadDef { Name = p.Name, X = p.X, Y = p.Y, W = p.W, H = p.H, Drill = p.Drill, Shape = p.Shape, Smd = p.Smd }).ToList(),
        Silk = fp.Silk.Select(s => (double[])s.Clone()).ToList(),
        Arcs = (fp.Arcs ?? new()).Select(a => (double[])a.Clone()).ToList(),
        Courtyard = fp.Courtyard
    };

    /// <summary>패드와 실크를 감싸는 courtyard (+0.5mm, 자동배치 간격 계산용)</summary>
    public static void UpdateCourtyard(Footprint fp, double margin = 0.5)
    {
        double x1 = double.MaxValue, y1 = double.MaxValue, x2 = double.MinValue, y2 = double.MinValue;
        void Add(double x, double y) { x1 = Math.Min(x1, x); x2 = Math.Max(x2, x); y1 = Math.Min(y1, y); y2 = Math.Max(y2, y); }
        foreach (var p in fp.Pads) { Add(p.X - p.W / 2, p.Y - p.H / 2); Add(p.X + p.W / 2, p.Y + p.H / 2); }
        foreach (var s in fp.SilkLines()) { Add(s[0], s[1]); Add(s[2], s[3]); }
        if (x1 > x2) { x1 = y1 = -0.5; x2 = y2 = 0.5; }
        fp.Courtyard = new RectD(x1 - margin, y1 - margin, x2 + margin, y2 + margin);
    }

    /// <summary>사각형 실크 → 선 4개</summary>
    public static IEnumerable<double[]> SilkRect(double x1, double y1, double x2, double y2) => new[]
    {
        new[] { x1, y1, x2, y1 }, new[] { x2, y1, x2, y2 }, new[] { x2, y2, x1, y2 }, new[] { x1, y2, x1, y1 }
    };

    /// <summary>라운드 사각형 실크 → 직선 4개 + 모서리 1/4 원호 4개 (r 은 짧은 변의 절반까지)</summary>
    public static (List<double[]> lines, List<double[]> arcs) SilkRoundRect(double x1, double y1, double x2, double y2, double r)
    {
        if (x1 > x2) (x1, x2) = (x2, x1);
        if (y1 > y2) (y1, y2) = (y2, y1);
        r = Math.Max(0, Math.Min(r, Math.Min(x2 - x1, y2 - y1) / 2));
        double R(double v) => Math.Round(v, 4);
        var lines = new List<double[]>();
        if (x2 - x1 - 2 * r > 1e-6) { lines.Add(new[] { R(x1 + r), R(y1), R(x2 - r), R(y1) }); lines.Add(new[] { R(x2 - r), R(y2), R(x1 + r), R(y2) }); }
        if (y2 - y1 - 2 * r > 1e-6) { lines.Add(new[] { R(x2), R(y1 + r), R(x2), R(y2 - r) }); lines.Add(new[] { R(x1), R(y2 - r), R(x1), R(y1 + r) }); }
        var arcs = new List<double[]>();
        if (r > 1e-6)
        {
            // 각도: y 아래 방향 기준 (0° = 오른쪽, 90° = 아래)
            arcs.Add(new[] { R(x2 - r), R(y1 + r), R(r), 270, 90 });   // 오른쪽 위
            arcs.Add(new[] { R(x2 - r), R(y2 - r), R(r), 0, 90 });     // 오른쪽 아래
            arcs.Add(new[] { R(x1 + r), R(y2 - r), R(r), 90, 90 });    // 왼쪽 아래
            arcs.Add(new[] { R(x1 + r), R(y1 + r), R(r), 180, 90 });   // 왼쪽 위
        }
        return (lines, arcs);
    }

    /// <summary>
    /// 칩 콘덴서 실크 (YPC20A 보드의 C 실크 모양): 모서리를 둥글린 외곽 + 두 패드 사이 가운데 세로선.
    /// sx, sy = 외곽 반폭·반높이. 가운데 선은 패드 높이만큼 (패드에서 0.2mm 이상 떨어지게 패드 사이가 좁으면 뺌)
    /// </summary>
    public static void CapSilk(Footprint fp, double sx, double sy)
    {
        double r = Math.Round(Math.Min(0.4, sy * 0.6), 3);
        var (lines, arcs) = SilkRoundRect(-sx, -sy, sx, sy, r);
        fp.Silk.AddRange(lines); fp.Arcs.AddRange(arcs);
        var pads = fp.Pads.Where(p => p.Smd).ToList();
        if (pads.Count == 2)
        {
            double gap = Math.Abs(pads[1].X - pads[0].X) - (pads[0].W + pads[1].W) / 2;
            double h = Math.Round(Math.Max(pads[0].H, pads[1].H) / 2, 3);
            if (gap >= 0.4) fp.Silk.Add(new[] { 0, -h, 0, h });
        }
    }

    // ---------- 극성 표시 (v0.19.2) ----------
    //  실크 선에는 굵기가 없으므로(Gerber 0.15mm) 굵은 선은 0.1mm 간격 평행선 3줄 = 약 0.35mm 막대로 그림
    const double ThickStep = 0.1;

    static double Rd(double v) => Math.Round(v, 3);

    /// <summary>굵은 세로선: x 에서 dir 쪽(+1 오른쪽 / -1 왼쪽)으로 3줄</summary>
    public static void ThickVLine(Footprint fp, double x, double y1, double y2, int dir)
    {
        for (int i = 0; i < 3; i++) fp.Silk.Add(new[] { Rd(x + dir * i * ThickStep), Rd(y1), Rd(x + dir * i * ThickStep), Rd(y2) });
    }

    /// <summary>+ 기호 (가로·세로 선, 반 길이 s)</summary>
    public static void PlusSign(Footprint fp, double x, double y, double s)
    {
        fp.Silk.Add(new[] { Rd(x - s), Rd(y), Rd(x + s), Rd(y) });
        fp.Silk.Add(new[] { Rd(x), Rd(y - s), Rd(x), Rd(y + s) });
    }

    /// <summary>2단자 패드(1 = 왼쪽, 2 = 오른쪽) 사이의 빈 폭 절반 (패드 안쪽 끝까지 거리)</summary>
    static double InnerHalfGap(Footprint fp)
    {
        var pads = fp.Pads.OrderBy(p => p.X).ToList();
        if (pads.Count < 2) return 0;
        return Math.Min(-(pads[0].X + pads[0].W / 2), pads[^1].X - pads[^1].W / 2);
    }

    /// <summary>
    /// 다이오드 실크 (SOD123·SOD323·SMA·SMB·SMC·LED 칩): 1번 = A(왼쪽), 2번 = K(오른쪽).
    /// 외곽 사각형 — K 쪽 세로선은 굵게, A 쪽은 가는 선. 두 패드 사이에 다이오드 기호(▶|, 막대도 굵게).
    /// sx, sy = 외곽 반폭·반높이. 패드와 0.2mm 이상 떨어지지 않는 선은 잘라 냄
    /// </summary>
    public static void DiodeSilk(Footprint fp, double sx, double sy)
    {
        fp.Silk.Add(new[] { Rd(-sx), Rd(-sy), Rd(sx), Rd(-sy) });
        fp.Silk.Add(new[] { Rd(-sx), Rd(sy), Rd(sx), Rd(sy) });
        fp.Silk.Add(new[] { Rd(-sx), Rd(-sy), Rd(-sx), Rd(sy) });   // A 쪽: 가는 선
        ThickVLine(fp, sx, -sy, sy, +1);                            // K 쪽: 굵은 선 (바깥으로 두께)
        double g = InnerHalfGap(fp) - 0.25;                         // 기호를 넣을 수 있는 반폭
        double a = Math.Min(g, 0.8), b = Math.Min(sy - 0.25, a * 1.1);
        if (a < 0.25 || b < 0.2) return;
        a = Rd(a); b = Rd(b);
        // ▶ (A → K) + 막대
        fp.Silk.Add(new[] { -a, -b, -a, b });
        fp.Silk.Add(new[] { -a, -b, a, 0 });
        fp.Silk.Add(new[] { -a, b, a, 0 });
        fp.Silk.Add(new[] { a, -b, a, b });
        fp.Silk.Add(new[] { Rd(a - 0.08), Rd(-b), Rd(a - 0.08), Rd(b) });
    }

    /// <summary>
    /// 탄탈 콘덴서 실크: 1번 = +(왼쪽). 외곽 사각형 — + 쪽 세로선은 굵게, - 쪽은 가는 선, 두 패드 사이 + 쪽에 + 기호
    /// (패드 사이가 좁으면 + 기호는 1번 패드 위 외곽 밖)
    /// </summary>
    public static void TantalSilk(Footprint fp, double sx, double sy)
    {
        fp.Silk.Add(new[] { Rd(-sx), Rd(-sy), Rd(sx), Rd(-sy) });
        fp.Silk.Add(new[] { Rd(-sx), Rd(sy), Rd(sx), Rd(sy) });
        fp.Silk.Add(new[] { Rd(sx), Rd(-sy), Rd(sx), Rd(sy) });     // - 쪽: 가는 선
        ThickVLine(fp, -sx, -sy, sy, -1);                           // + 쪽: 굵은 선 (바깥으로 두께)
        double g = InnerHalfGap(fp), s = Math.Min(0.35, (g - 0.25) / 2);
        if (s >= 0.15) PlusSign(fp, -g + 0.25 + s, 0, s);
        else
        {
            var p1 = fp.Pads.OrderBy(p => p.X).First();
            PlusSign(fp, p1.X, -sy - 0.6, 0.35);
        }
    }

    /// <summary>
    /// 1번 핀 점을 놓을 자리: 실크 외곽(사각 범위) 안쪽에서 1번 패드에 가장 가까운 곳 (패드·실크 선과 겹치지 않게).
    /// 실크가 없거나 자리가 없으면 null. r = 점 반지름
    /// </summary>
    public static (double X, double Y)? InnerPin1Spot(Footprint fp, double r)
    {
        var lines = fp.SilkLines().ToList();
        if (lines.Count == 0 || fp.Pads.Count == 0) return null;
        double x1 = lines.Min(l => Math.Min(l[0], l[2])), x2 = lines.Max(l => Math.Max(l[0], l[2]));
        double y1 = lines.Min(l => Math.Min(l[1], l[3])), y2 = lines.Max(l => Math.Max(l[1], l[3]));
        var pw = fp.Pads.Select(q => new PadWorld { X = q.X, Y = q.Y, W = q.W, H = q.H, Shape = q.Shape }).ToList();
        var p1 = fp.Pads[0];
        double m = r + 0.15, st = Math.Max(0.05, Math.Max(x2 - x1, y2 - y1) / 200);
        var pts = new List<(double x, double y, double d)>();
        for (double x = x1 + m; x <= x2 - m + 1e-9; x += st)
            for (double y = y1 + m; y <= y2 - m + 1e-9; y += st)
                pts.Add((x, y, (x - p1.X) * (x - p1.X) + (y - p1.Y) * (y - p1.Y)));
        foreach (var (x, y, _) in pts.OrderBy(t => t.d))
        {
            if (pw.Any(p => Geom.PadSegDist(p, x, y, x, y) < r + 0.2)) continue;
            if (lines.Any(l => SegPtDist(l, x, y) < r + 0.15)) continue;
            return (Rd(x), Rd(y));
        }
        return null;
    }

    static double SegPtDist(double[] l, double x, double y)
    {
        double dx = l[2] - l[0], dy = l[3] - l[1], len2 = dx * dx + dy * dy;
        double t = len2 < 1e-12 ? 0 : Math.Clamp(((x - l[0]) * dx + (y - l[1]) * dy) / len2, 0, 1);
        double px = l[0] + t * dx - x, py = l[1] + t * dy - y;
        return Math.Sqrt(px * px + py * py);
    }

    /// <summary>풋프린트에 이미 1번 핀 점(작은 원)이나 극성 표시가 있는지 — 있으면 Gerber 에서 따로 점을 찍지 않음</summary>
    public static bool HasPin1Mark(Footprint fp) =>
        (fp.Arcs ?? new()).Any(a => a[2] <= 0.4 && Math.Abs(a[4]) >= 359);

    /// <summary>원 실크 → 선분 (Gerber/화면 모두 선으로 처리)</summary>
    public static IEnumerable<double[]> SilkCircle(double cx, double cy, double r, int seg = 32)
    {
        for (int i = 0; i < seg; i++)
        {
            double a0 = 2 * Math.PI * i / seg, a1 = 2 * Math.PI * (i + 1) / seg;
            yield return new[] { Math.Round(cx + r * Math.Cos(a0), 4), Math.Round(cy + r * Math.Sin(a0), 4), Math.Round(cx + r * Math.Cos(a1), 4), Math.Round(cy + r * Math.Sin(a1), 4) };
        }
    }

    // ---------- 템플릿 (편집기의 '새로 만들기') ----------
    //  metric 코드 → [패드 중심간격, 패드 폭, 패드 높이, 몸체 길이, 몸체 폭]  (IPC-7351 nominal 근사)
    public static readonly Dictionary<string, double[]> ChipSizes = new()
    {
        ["1005"] = new[] { 1.0, 0.6, 0.6, 1.0, 0.5 },
        ["1608"] = new[] { 1.6, 0.9, 0.95, 1.6, 0.8 },
        ["2012"] = new[] { 2.032, 1.016, 1.27, 2.0, 1.25 },     // YPC20A 거버 기준 (2026-12-06)
        ["3216"] = new[] { 2.794, 1.27, 2.032, 3.2, 1.6 },      // YPC20A 거버 기준
        ["3225"] = new[] { 3.302, 1.524, 2.794, 3.2, 2.5 },     // DUTCHCOFFEE 거버 기준
    };

    public static readonly string[] TemplateNames =
    {
        "칩 저항 2012", "세라믹 콘덴서 2012", "칩 저항 1608", "세라믹 콘덴서 1608", "칩 저항 3216", "세라믹 콘덴서 3216", "칩 저항 1005", "세라믹 콘덴서 1005", "빈 풋프린트"
    };

    /// <summary>
    /// 템플릿 풋프린트
    ///  - 칩 저항: 패드를 둘러싸는 사각형 실크
    ///  - 세라믹 콘덴서: 위/아래 가로선 실크 (양 끝 패드 쪽은 열어 둠)
    /// </summary>
    public static Footprint Template(string template)
    {
        var code = ChipSizes.Keys.FirstOrDefault(template.Contains);
        if (code == null) { var e = new Footprint { Name = "NEW" }; UpdateCourtyard(e); return e; }
        bool cap = template.Contains("콘덴서");
        var d = ChipSizes[code];
        double sp = d[0], pw = d[1], ph = d[2];
        var fp = new Footprint
        {
            Name = (cap ? "C" : "R") + code,
            Pads = new()
            {
                new PadDef { Name = "1", X = -sp / 2, Y = 0, W = pw, H = ph, Shape = PadShape.Rect, Smd = true },
                new PadDef { Name = "2", X = sp / 2, Y = 0, W = pw, H = ph, Shape = PadShape.Rect, Smd = true },
            }
        };
        // 실크는 패드에서 0.25mm 이상 떨어지게 (실크가 패드 위에 인쇄되지 않도록)
        double sx = Math.Round(sp / 2 + pw / 2 + 0.25, 2), sy = Math.Round(Math.Max(ph / 2, d[4] / 2) + 0.25, 2);
        if (cap) CapSilk(fp, sx, sy);
        else fp.Silk.AddRange(SilkRect(-sx, -sy, sx, sy));
        UpdateCourtyard(fp);
        return fp;
    }
}

/// <summary>
/// 라이브러리 설정 (%APPDATA%\yPCBArtwork\libraries.json — 프로그램을 새 버전으로 바꿔도 남음)
///  MainPath: 내 라이브러리 파일 위치 (비우면 실행 폴더의 footprints.ypfl)
///  External: 외부 라이브러리 파일들 (읽기 전용, 순서대로 찾음)
/// </summary>
public class LibSettings
{
    public string? MainPath;
    public List<string> External = new();
    /// <summary>부품을 끌거나 화살표로 옮길 때 1번 핀을 격자에 맞춤 (끄면 부품 중심을 맞춤)</summary>
    public bool Pin1Snap = true;
    /// <summary>부품 이동 한 칸 (mm): 1.27 / 0.635 / 0.3175 / 0.254</summary>
    public double MoveStep = 1.27;
    /// <summary>자동배선이 끝나면 부품 번호 글자를 자동으로 정리 (보드 밖 → 안, 부품 바깥, 겹침 없이)</summary>
    public bool AutoRefsAfterRoute = true;

    public static string SettingsPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "yPCBArtwork", "libraries.json");
    static readonly JsonSerializerOptions Opt = new() { IncludeFields = true, WriteIndented = true };

    public static LibSettings Load()
    {
        try { if (File.Exists(SettingsPath)) return JsonSerializer.Deserialize<LibSettings>(File.ReadAllText(SettingsPath), Opt) ?? new(); }
        catch { }
        return new();
    }
    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
        File.WriteAllText(SettingsPath, JsonSerializer.Serialize(this, Opt));
    }
}

/// <summary>R2 &lt; R10 처럼 숫자를 숫자로 비교하는 정렬 (RefDes 정렬용)</summary>
public static class NaturalCompare
{
    public static int Compare(string? a, string? b)
    {
        a ??= ""; b ??= "";
        int i = 0, j = 0;
        while (i < a.Length && j < b.Length)
        {
            if (char.IsDigit(a[i]) && char.IsDigit(b[j]))
            {
                int si = i, sj = j;
                while (i < a.Length && char.IsDigit(a[i])) i++;
                while (j < b.Length && char.IsDigit(b[j])) j++;
                var na = a[si..i].TrimStart('0'); var nb = b[sj..j].TrimStart('0');
                if (na.Length != nb.Length) return na.Length.CompareTo(nb.Length);
                int c = string.CompareOrdinal(na, nb);
                if (c != 0) return c;
            }
            else
            {
                int c = char.ToUpperInvariant(a[i]).CompareTo(char.ToUpperInvariant(b[j]));
                if (c != 0) return c;
                i++; j++;
            }
        }
        return (a.Length - i).CompareTo(b.Length - j);
    }
}
