using System.Runtime.InteropServices;
using System.Text.Json.Nodes;

namespace KoharuManager.Core;

/// <summary>당근 글꼴의 굵기 하나: 당근 굵기, 당근 app.asar 안 파일, DirectWrite 가족 이름·굵기·굵기 이름(Koharu가 보는 이름), 파일 전체 이름.</summary>
public sealed record CarrotFace(int CarrotWeight, string Asset, string Family, int Weight, string FaceName, string FullName);

/// <summary>당근 한국어 글꼴 하나(당근 글꼴 판단기의 답 범위).</summary>
public sealed record CarrotFont(string Id, string Label, CarrotFace[] Faces);

/// <summary>
/// 당근(CarrotMangaTranslator)의 한국어 글꼴 목록, 설치 검사, 설치.
/// 가족 이름·굵기는 글꼴 파일의 name 표가 아니라 DirectWrite가 보는 값이다(2026-12-16, 당근 판 파일로 확인).
/// 굵기 칸의 예: 나눔명조 Bold 파일은 DirectWrite에서 600, 서울남산 B 파일은 가족 이름 "SeoulNamsan B"에 굵기 400.
/// </summary>
public static class CarrotFonts
{
    public static readonly CarrotFont[] All =
    {
        new("mongtori", "그리운 몽토리체", new CarrotFace[] {
            new(400, "mongtori.ttf", "Griun Mongtori", 400, "Regular", "Griun Mongtori Rg") }),
        new("chosun-gungseo", "조선궁서체", new CarrotFace[] {
            new(400, "chosun-gungseo.ttf", "조선궁서체", 400, "Regular", "조선궁서체") }),
        new("griun-pol-sensibility", "그리운 경찰감성체", new CarrotFace[] {
            new(400, "griun-pol-sensibility.ttf", "Griun PolSensibility", 400, "Regular", "Griun PolSensibility Rg") }),
        new("nanum-gothic", "나눔고딕", new CarrotFace[] {
            new(300, "nanum-gothic-light.ttf", "NanumGothic", 300, "Light", "NanumGothic Light"),
            new(400, "nanum-gothic-regular.ttf", "NanumGothic", 400, "Regular", "NanumGothic"),
            new(700, "nanum-gothic-bold.ttf", "NanumGothic", 600, "Bold", "NanumGothicBold"),
            new(800, "nanum-gothic-extra-bold.ttf", "NanumGothic", 800, "ExtraBold", "NanumGothicExtraBold") }),
        new("nanum-myeongjo", "나눔명조", new CarrotFace[] {
            new(400, "nanum-myeongjo-regular.ttf", "NanumMyeongjo", 400, "Regular", "NanumMyeongjo"),
            new(700, "nanum-myeongjo-bold.ttf", "NanumMyeongjo", 600, "Bold", "NanumMyeongjoBold"),
            new(800, "nanum-myeongjo-extra-bold.ttf", "NanumMyeongjo", 800, "ExtraBold", "NanumMyeongjoExtraBold") }),
        new("nanum-barun-gothic", "나눔바른고딕", new CarrotFace[] {
            new(200, "nanum-barun-gothic-ultra-light.ttf", "NanumBarunGothic", 300, "UltraLight", "NanumBarunGothic UltraLight"),
            new(300, "nanum-barun-gothic-light.ttf", "NanumBarunGothic", 300, "Light", "NanumBarunGothic Light"),
            new(400, "nanum-barun-gothic-regular.ttf", "NanumBarunGothic", 400, "Regular", "NanumBarunGothic"),
            new(700, "nanum-barun-gothic-bold.ttf", "NanumBarunGothic", 600, "Bold", "NanumBarunGothic Bold") }),
        new("seoul-namsan", "서울남산체", new CarrotFace[] {
            new(300, "seoul-namsan-light.ttf", "SeoulNamsan", 300, "L", "SeoulNamsan L"),
            new(400, "seoul-namsan-regular.ttf", "SeoulNamsan", 400, "M", "SeoulNamsan M"),
            new(700, "seoul-namsan-bold.ttf", "SeoulNamsan B", 400, "B", "SeoulNamsan B"),
            new(800, "seoul-namsan-extra-bold.ttf", "SeoulNamsan EB", 400, "EB", "SeoulNamsan EB") }),
        new("seoul-namsan-vertical", "서울남산체 세로", new CarrotFace[] {
            new(400, "seoul-namsan-vertical.ttf", "SeoulNamsan vert", 400, "vert", "SeoulNamsan vert") }),
        new("seoul-hangang", "서울한강체", new CarrotFace[] {
            new(300, "seoul-hangang-light.ttf", "SeoulHangang", 300, "L", "SeoulHangang L"),
            new(400, "seoul-hangang-regular.ttf", "SeoulHangang", 400, "M", "SeoulHangang M"),
            new(700, "seoul-hangang-bold.ttf", "SeoulHangang B", 400, "B", "SeoulHangang B"),
            new(800, "seoul-hangang-extra-bold.ttf", "SeoulHangang EB", 400, "EB", "SeoulHangang EB") }),
        new("dohyeon", "배민 도현체", new CarrotFace[] {
            new(400, "ko/dohyeon.ttf", "BM DoHyeon", 400, "Regular", "BM DoHyeon") }),
        new("ridi-batang", "리디바탕", new CarrotFace[] {
            new(400, "ko/ridi-batang.otf", "RIDIBatang", 400, "Regular", "RIDIBatang") }),
        new("cafe24-gowoonbam", "카페24 고운밤", new CarrotFace[] {
            new(400, "ko/cafe24-gowoonbam.ttf", "Cafe24 Oneprettynight", 400, "Regular", "카페24 고운밤") }),
        new("start-over", "나눔손글씨 다시 시작해", new CarrotFace[] {
            new(400, "ko/start-over.ttf", "Nanum DaSiSiJagHae", 400, "Regular", "Nanum DaSiSiJagHae") }),
        new("jua", "배민 주아체", new CarrotFace[] {
            new(400, "ko/jua.ttf", "BM JUA_TTF", 400, "Regular", "BM JUA") }),
        new("gaegu", "개구쟁이체", new CarrotFace[] {
            new(300, "ko/gaegu-light.ttf", "Gaegu", 300, "Light", "Gaegu Light"),
            new(400, "ko/gaegu-regular.ttf", "Gaegu", 400, "Regular", "Gaegu Regular"),
            new(700, "ko/gaegu-bold.ttf", "Gaegu", 700, "Bold", "Gaegu Bold") }),
        new("black-han-sans", "검은고딕(Black Han Sans)", new CarrotFace[] {
            new(400, "ko/black-han-sans.ttf", "Black Han Sans", 400, "Regular", "Black Han Sans Regular") }),
        new("gasoek-one", "가석원(Gasoek One)", new CarrotFace[] {
            new(400, "ko/gasoek-one.ttf", "Gasoek One", 400, "Regular", "Gasoek One Regular") }),
        new("nanum-brush-script", "나눔손글씨 붓", new CarrotFace[] {
            new(400, "ko/nanum-brush-script.ttf", "Nanum Brush Script", 400, "Regular", "Nanum Brush Script") }),
        new("kkubulim", "배민 꾸불림체", new CarrotFace[] {
            new(400, "ko/kkubulim.ttf", "BM kkubulim TTF", 400, "Regular", "BM kkubulim TTF") }),
        new("geummyeon-seongsil", "상상토끼 금면성실", new CarrotFace[] {
            new(400, "ko/geummyeon-seongsil.ttf", "상상토끼 금면성실", 400, "Regular", "SSFaithfulness") }),
        new("shilla-culture", "신라문화체", new CarrotFace[] {
            new(500, "ko/shilla-medium.ttf", "Shilla_Culture(M)", 500, "Medium", "Shilla_Culture(M) Medium"),
            new(700, "ko/shilla-bold.ttf", "Shilla_Culture(B)", 700, "Bold", "Shilla_Culture(B) Bold") }),
    };

    /// <summary>판단기 답(글꼴 id, 당근 굵기)에 맞는 굵기. 같은 굵기가 없으면 가장 가까운 굵기.</summary>
    public static CarrotFace? Face(string id, int weight)
    {
        var f = All.FirstOrDefault(x => x.Id == id);
        return f?.Faces.OrderBy(x => Math.Abs(x.CarrotWeight - weight)).FirstOrDefault();
    }

    public static string Label(string id) => All.FirstOrDefault(x => x.Id == id)?.Label ?? id;

    // ---- 당근 폴더 ----

    /// <summary>당근 설치 폴더: 설정 값이 맞으면 그것, 아니면 내려받기 폴더의 CarrotMangaTranslator. 못 찾으면 null.</summary>
    public static string? FindDir(string? configured)
    {
        var tries = new List<string>();
        if (!string.IsNullOrWhiteSpace(configured)) tries.Add(configured);
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        tries.Add(Path.Combine(home, "Downloads", "CarrotMangaTranslator"));
        tries.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "CarrotMangaTranslator"));
        return tries.FirstOrDefault(IsCarrotDir);
    }

    public static bool IsCarrotDir(string dir) => File.Exists(Path.Combine(dir, "resources", "app.asar"));

    // ---- 설치 검사 ----

    /// <summary>
    /// 굵기 하나의 설치 상태. installed: 이 글꼴이 있음. other: 같은 가족 이름·굵기의 다른 판 글꼴이 있음(Koharu는 그것을 씀).
    /// missing: 없음. File은 Koharu가 쓸 파일(폭 재기용), Other는 같은 이름·굵기로 겹치는 다른 파일.
    /// </summary>
    public sealed record Status(CarrotFont Font, CarrotFace Face, string State, string File, string Other);

    public static List<Status> Check(bool update = false)
    {
        var byFamily = new Dictionary<string, List<DWriteFonts.Face>>(StringComparer.OrdinalIgnoreCase);
        var list = new List<Status>();
        foreach (var font in All)
            foreach (var face in font.Faces)
            {
                if (!byFamily.TryGetValue(face.Family, out var faces)) byFamily[face.Family] = faces = DWriteFonts.Family(face.Family, update);
                list.Add(StatusOf(font, face, faces));
            }
        return list;
    }

    static Status StatusOf(CarrotFont font, CarrotFace face, List<DWriteFonts.Face> faces)
    {
        var same = faces.Where(x => x.Weight == face.Weight).ToList();
        var mine = same.FirstOrDefault(x => string.Equals(x.FaceName, face.FaceName, StringComparison.OrdinalIgnoreCase));
        var other = same.FirstOrDefault(x => x != mine);
        if (mine != null) return new Status(font, face, "installed", mine.File, other?.File ?? "");
        if (other != null) return new Status(font, face, "other", other.File, "");
        return new Status(font, face, "missing", "", "");
    }

    /// <summary>
    /// 판단기 답을 Koharu에 넘길 가족 이름·굵기와 폭을 잴 파일로 바꾼다. 설치되지 않았으면 null.
    /// </summary>
    public static (string Family, int Weight, string File)? Resolve(string id, int weight)
    {
        var face = Face(id, weight);
        if (face == null) return null;
        lock (ResolveCache)
        {
            var key = face.Family + "|" + face.Weight + "|" + face.FaceName;
            if (!ResolveCache.TryGetValue(key, out var r))
            {
                var s = StatusOf(All.First(x => x.Id == id), face, DWriteFonts.Family(face.Family));
                r = s.State == "missing" || string.IsNullOrEmpty(s.File) ? null : (face.Family, face.Weight, s.File);
                ResolveCache[key] = r;
            }
            return r;
        }
    }
    static readonly Dictionary<string, (string, int, string)?> ResolveCache = new();
    public static void ForgetResolved() { lock (ResolveCache) ResolveCache.Clear(); }

    /// <summary>설정 화면용 목록: 글꼴마다 굵기별 상태.</summary>
    public static JsonArray ToJson(List<Status> st) => new(All.Select(f => (JsonNode)new JsonObject
    {
        ["id"] = f.Id, ["label"] = f.Label,
        ["faces"] = new JsonArray(st.Where(s => s.Font == f).Select(s => (JsonNode)new JsonObject
        {
            ["weight"] = s.Face.CarrotWeight, ["family"] = s.Face.Family, ["dwWeight"] = s.Face.Weight, ["face"] = s.Face.FaceName,
            ["state"] = s.State, ["file"] = s.File, ["other"] = s.Other,
        }).ToArray()),
    }).ToArray());

    // ---- 설치 ----

    /// <summary>사용자 글꼴 폴더(시험 때는 KOHARU_MANAGER_FONT_DIR).</summary>
    public static string FontDir => Environment.GetEnvironmentVariable("KOHARU_MANAGER_FONT_DIR") is { Length: > 0 } d ? d
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "Windows", "Fonts");
    static bool TestInstall => Environment.GetEnvironmentVariable("KOHARU_MANAGER_FONT_DIR") is { Length: > 0 };
    static string RegKey => Environment.GetEnvironmentVariable("KOHARU_MANAGER_FONT_REG") is { Length: > 0 } k ? k
        : @"Software\Microsoft\Windows NT\CurrentVersion\Fonts";

    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] static extern int AddFontResourceW(string file);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr SendMessageTimeoutW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam, uint flags, uint timeout, out IntPtr result);

    /// <summary>
    /// 없는 굵기를 이 사용자 계정에 설치한다(관리자 권한 없이): 당근 app.asar에서 꺼내 사용자 글꼴 폴더에 "carrot-파일이름"으로 두고
    /// HKCU 글꼴 목록에 올린 뒤 바뀐 것을 알린다. 이미 켜 둔 Koharu는 다시 켜야 새 글꼴을 본다.
    /// </summary>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public static (int Installed, List<string> Errors) Install(string carrotDir, IEnumerable<CarrotFace> faces)
    {
        var asar = Path.Combine(carrotDir, "resources", "app.asar");
        var dir = FontDir;
        Directory.CreateDirectory(dir);
        int done = 0;
        var errors = new List<string>();
        using var reg = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(RegKey, true);
        foreach (var face in faces)
        {
            try
            {
                var bytes = Asar.Read(asar, "out/renderer/assets/fonts/" + face.Asset);
                var path = Path.Combine(dir, "carrot-" + Path.GetFileName(face.Asset));
                if (!File.Exists(path) || new FileInfo(path).Length != bytes.Length) File.WriteAllBytes(path, bytes);
                var kind = face.Asset.EndsWith(".otf", StringComparison.OrdinalIgnoreCase) ? "OpenType" : "TrueType";
                reg.SetValue($"{face.FullName} ({kind})", path);
                if (!TestInstall) AddFontResourceW(path);
                done++;
            }
            catch (Exception e) { errors.Add($"{face.Family} {face.FaceName}: {e.Message}"); }
        }
        if (done > 0 && !TestInstall) SendMessageTimeoutW((IntPtr)0xffff, 0x001D, IntPtr.Zero, IntPtr.Zero, 2, 1000, out _);   // WM_FONTCHANGE
        ForgetResolved();
        return (done, errors);
    }
}

/// <summary>Electron app.asar에서 파일 하나를 읽는다(읽기만).</summary>
public static class Asar
{
    public static byte[] Read(string asar, string path)
    {
        using var fs = File.OpenRead(asar);
        var head = new byte[16];
        fs.ReadExactly(head);
        int hsize = BitConverter.ToInt32(head, 4), jlen = BitConverter.ToInt32(head, 12);
        var json = new byte[jlen];
        fs.ReadExactly(json);
        JsonNode? node = JsonNode.Parse(json);
        foreach (var part in path.Split('/', StringSplitOptions.RemoveEmptyEntries)) node = node?["files"]?[part];
        if (node?["offset"] is not JsonNode off || node["size"] is not JsonNode sz) throw new FileNotFoundException("app.asar 안에 없음", path);
        if (node["unpacked"]?.GetValue<bool>() == true) return File.ReadAllBytes(Path.Combine(asar + ".unpacked", path.Replace('/', '\\')));
        long offset = 8 + hsize + long.Parse(off.ToString());
        var buf = new byte[sz.GetValue<long>()];
        fs.Position = offset;
        fs.ReadExactly(buf);
        return buf;
    }
}
