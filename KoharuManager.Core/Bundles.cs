using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace KoharuManager.Core;

/// <summary>번들에 넣은 파일 하나. 배치 실행이 이것으로 코하루 프로젝트를 하나 만든다.</summary>
public sealed class BundleItem
{
    public string Id { get; set; } = "";
    /// <summary>코하루 프로젝트 이름(폴더 이름이나 확장자를 뗀 파일 이름).</summary>
    public string Name { get; set; } = "";
    /// <summary>넣은 폴더나 파일의 전체 경로.</summary>
    public string Source { get; set; } = "";
    /// <summary>folder, archive, pdf, image.</summary>
    public string Kind { get; set; } = "";
    /// <summary>만든 코하루 프로젝트의 첫 쪽 id(프로젝트 열쇠). 아직 없으면 빈 문자열.</summary>
    public string Key { get; set; } = "";
    /// <summary>만든 .khr 파일. 만들기 직전에 적으므로, 이 파일이 있으면 매니저가 만든 것이다.</summary>
    public string File { get; set; } = "";
    /// <summary>빈 문자열(아직), reading(원문 읽는 중), read(원문만 읽음), running, done, failed, stopped.</summary>
    public string State { get; set; } = "";
    public string Error { get; set; } = "";
    public int Pages { get; set; }
    public string DoneAt { get; set; } = "";
    /// <summary>끝났을 때 쓴 번들 메모·용어집의 표시(Bundles.Stamp). 지금 것과 다르면 용어집이 바뀐 것이다.</summary>
    public string Stamp { get; set; } = "";
}

/// <summary>매니저의 번들: 여러 파일을 묶어 차례로 번역하고 메모·용어집을 함께 쓴다(사용자 지시 2026-12-24).</summary>
public sealed class Bundle
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Created { get; set; } = "";
    public string Memo { get; set; } = "";
    /// <summary>모든 파일에 쓰는 용어집. 번역어가 빠지면 다시 묻는다.</summary>
    public List<GlossEntry> Glossary { get; set; } = new();
    /// <summary>번역하며 정한 이름 표기. 다음 파일에도 같은 표기를 쓰게 넘긴다(꼭 지키게 하지는 않음).</summary>
    public List<GlossEntry> Names { get; set; } = new();
    public bool CollectNames { get; set; } = true;
    public List<BundleItem> Items { get; set; } = new();
}

/// <summary>
/// 번들은 데이터 파일 옆 bundle 폴더에 하나씩 파일로 저장한다: bundle\번들 이름.json(사용자 지시 2026-12-24).
/// 파일이 하나도 없는 번들은 만들지 않는다(사용자 지시): 화면이 빈 창만 열어 두고, 첫 파일을 넣을 때 Create를 부른다.
/// </summary>
public static class Bundles
{
    public const string FolderName = "bundle";
    /// <summary>0.5가 데이터 파일 안에 두던 이름. MoveOld가 옮기고 지운다.</summary>
    const string OldName = "groups.json";
    static readonly object Lock = new();

    static string Folder(DataStore store) => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(store.Path))!, FolderName);

    /// <summary>폴더의 번들 파일과 내용, 만든 순서. 읽지 못하는 파일은 건너뛰고 그대로 둔다.</summary>
    static List<(string File, Bundle B)> Read(DataStore store)
    {
        var dir = Folder(store); var res = new List<(string, Bundle)>();
        if (!Directory.Exists(dir)) return res;
        foreach (var f in Directory.GetFiles(dir, "*.json"))
            try { if (JsonSerializer.Deserialize<Bundle>(File.ReadAllText(f), Settings.Json) is { Id.Length: > 0 } b) res.Add((f, b)); }
            catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { }
        return res.OrderBy(x => x.Item2.Created, StringComparer.Ordinal).ToList();
    }

    /// <summary>번들 이름의 파일에 쓴다. 같은 이름의 다른 번들이 있으면 이름 뒤에 번호를 붙인다. old는 이 번들의 지금 파일(이름이 바뀌면 지움).</summary>
    static void Write(DataStore store, Bundle b, string? old)
    {
        var dir = Folder(store); Directory.CreateDirectory(dir);
        string At(string name) => Path.Combine(dir, SafeName(name) + ".json");
        bool Same(string f) => string.Equals(f, old, StringComparison.OrdinalIgnoreCase);
        var name = b.Name.Trim().Length > 0 ? b.Name.Trim() : "새 번들";
        b.Name = name;
        for (int k = 2; File.Exists(At(b.Name)) && !Same(At(b.Name)); k++) b.Name = $"{name} ({k})";
        var file = At(b.Name); var tmp = file + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(b, Settings.Json));   // 다 쓴 뒤 바꿔치기한다(쓰다 꺼져도 앞 파일이 남음)
        File.Move(tmp, file, true);
        if (old != null && !Same(file)) File.Delete(old);
    }

    public static List<Bundle> All(DataStore store) { lock (Lock) return Read(store).Select(x => x.B).ToList(); }

    public static Bundle Get(DataStore store, string id) =>
        All(store).FirstOrDefault(b => b.Id == id) ?? throw new InvalidOperationException("없는 번들입니다. 목록을 다시 여세요");

    /// <summary>이 프로젝트가 든 번들. 없으면 null.</summary>
    public static Bundle? Of(DataStore store, string key) =>
        key.Length == 0 ? null : All(store).FirstOrDefault(b => b.Items.Any(i => i.Key == key));

    /// <summary>번들을 만든다. fill이 이름과 파일을 채운다. 파일이 없으면 만들지 않는다.</summary>
    public static Bundle Create(DataStore store, Action<Bundle> fill)
    {
        var b = new Bundle { Id = Guid.NewGuid().ToString("N"), Created = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss.fff") };
        fill(b);
        if (b.Items.Count == 0) throw new InvalidOperationException("파일이 없는 번들은 만들지 않습니다");
        lock (Lock) Write(store, b, null);
        return b;
    }

    /// <summary>번들 하나를 읽어 고치고 그 파일에 저장한다. 고친 번들을 돌려준다.</summary>
    public static Bundle Edit(DataStore store, string id, Action<Bundle> change)
    {
        lock (Lock)
        {
            var (file, b) = Read(store).FirstOrDefault(x => x.B.Id == id);
            if (b == null) throw new InvalidOperationException("없는 번들입니다. 목록을 다시 여세요");
            change(b);
            Write(store, b, file);
            return b;
        }
    }

    /// <summary>0.5가 데이터 파일 안에 저장한 것을 bundle 폴더로 옮긴다. 파일도 메모·용어집·이름도 없는 빈 것은 버린다.</summary>
    public static void MoveOld(DataStore store)
    {
        if (store.Get<List<Bundle>>(OldName) is not { } old) return;
        lock (Lock)
        {
            var have = Read(store).Select(x => x.B.Id).ToHashSet();   // 옮기다 꺼졌으면 남은 것만
            foreach (var b in old.Where(b => b.Items.Count + b.Glossary.Count + b.Names.Count > 0 || b.Memo.Trim().Length > 0))
                if (have.Add(b.Id)) Write(store, b, null);
        }
        store.Remove(OldName); store.Flush();
    }

    public static BundleItem EditItem(DataStore store, string id, string item, Action<BundleItem> change)
    {
        BundleItem? it = null;
        Edit(store, id, g => { it = g.Items.FirstOrDefault(x => x.Id == item) ?? throw new InvalidOperationException("번들에 없는 파일입니다"); change(it); });
        return it!;
    }

    /// <summary>번들만 지운다. 만든 코하루 프로젝트와 그 번역, 원본 파일은 그대로 둔다.</summary>
    public static void Drop(DataStore store, string id)
    {
        lock (Lock) foreach (var (file, _) in Read(store).Where(x => x.B.Id == id)) File.Delete(file);
    }

    /// <summary>지금 메모·용어집의 표시. 끝난 파일이 옛 용어집으로 번역됐는지 가려낸다.</summary>
    public static string Stamp(Bundle g) =>
        g.Memo.Trim().Length == 0 && g.Glossary.Count == 0 ? "-"
            : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(g.Memo.Trim() + "\n\0" + Session.GlossaryText(g.Glossary))))[..16];

    /// <summary>
    /// 번역에 쓸 메모·용어집·이름: 번들 것에 프로젝트 것을 더한다. 같은 원문이 있으면 프로젝트 것을 쓴다.
    /// 이름 모음에서는 용어집에 있는 원문을 뺀다.
    /// </summary>
    public static (string Memo, List<GlossEntry> Glossary, List<GlossEntry> Names) Merge(Bundle? g, string memo, List<GlossEntry> glossary)
    {
        if (g == null) return (memo, glossary, new());
        var own = glossary.Select(x => x.Src).ToHashSet();
        var all = glossary.Concat(g.Glossary.Where(x => !own.Contains(x.Src))).ToList();
        var known = all.Select(x => x.Src).ToHashSet();
        return (string.Join("\n", new[] { g.Memo.Trim(), memo.Trim() }.Where(x => x.Length > 0)), all, g.Names.Where(x => !known.Contains(x.Src)).ToList());
    }

    /// <summary>새로 정한 이름을 번들에 모은다. 이미 있는 원문(용어집·이름)은 바꾸지 않는다. 더한 수.</summary>
    public static int AddNames(DataStore store, string id, IReadOnlyDictionary<string, string> names)
    {
        int n = 0;
        Edit(store, id, g =>
        {
            var known = g.Glossary.Concat(g.Names).Select(x => x.Src).ToHashSet();
            foreach (var (src, dst) in names) if (known.Add(src)) { g.Names.Add(new GlossEntry { Src = src, Dst = dst }); n++; }
        });
        return n;
    }

    // ---------- 용어집 들여오기: LinguaGacha에서 만든 파일, [용어집 만들기]의 결과 ----------
    static string Line(string s) => string.Join(' ', s.Split(new[] { '\r', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

    /// <summary>
    /// LinguaGacha에서 내보낸 용어집(.json)을 읽는다: [{"src","dst","info"}] 또는 {"원문":"번역어"}. 원문이 겹치면 앞의 것을 쓴다.
    /// 번역어가 빈 항목과, "원문 → 번역어 (설명)" 한 줄로 적었다 다시 읽으면 달라지는 항목은 뺀다(Skipped).
    /// </summary>
    public static (List<GlossEntry> Entries, int Skipped) ReadGlossary(string file)
    {
        static string Text(JsonElement e, string name) =>
            e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
        var raw = new List<(string Src, string Dst, string Info)>();
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(file));
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Array)
                foreach (var e in root.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.Object)) raw.Add((Text(e, "src"), Text(e, "dst"), Text(e, "info")));
            else if (root.ValueKind == JsonValueKind.Object)
                foreach (var p in root.EnumerateObject().Where(p => p.Value.ValueKind == JsonValueKind.String)) raw.Add((p.Name, p.Value.GetString()!, ""));
        }
        catch (JsonException) { }
        raw.RemoveAll(r => Line(r.Src).Length == 0);
        if (raw.Count == 0) throw new InvalidOperationException("LinguaGacha에서 내보낸 용어집(.json)이 아니거나 비어 있습니다: " + Path.GetFileName(file));
        return Clean(raw);
    }

    /// <summary>용어집 칸에 적을 수 있는 항목만 남긴다: 한 줄로 펴고, 원문이 겹치면 앞의 것을 쓰고, 번역어가 비었거나 적었다 다시 읽으면 달라지는 것은 뺀다(Skipped).</summary>
    public static (List<GlossEntry> Entries, int Skipped) Clean(IEnumerable<(string Src, string Dst, string Info)> raw)
    {
        var res = new List<GlossEntry>(); var seen = new HashSet<string>(); int skipped = 0;
        foreach (var (src, dst, info) in raw)
        {
            var g = new GlossEntry { Src = Line(src), Dst = Line(dst), Info = Line(info) };
            if (!seen.Add(g.Src)) continue;
            if (g.Dst.Length > 0 && Session.ParseGlossary(Session.GlossaryText(new[] { g })) is [var back] && (back.Src, back.Dst, back.Info) == (g.Src, g.Dst, g.Info)) res.Add(g);
            else skipped++;
        }
        return (res, skipped);
    }

    /// <summary>용어집에 더한다. 이미 있는 원문의 번역어가 다르면 replace일 때만 바꾼다. 더한 수, 바꾼 수.</summary>
    public static (int Added, int Changed) AddGlossary(Bundle b, IEnumerable<GlossEntry> entries, bool replace)
    {
        int added = 0, changed = 0;
        foreach (var e in entries)
        {
            var old = b.Glossary.FirstOrDefault(x => x.Src == e.Src);
            if (old == null) { b.Glossary.Add(e); added++; }
            else if (old.Dst != e.Dst) { if (replace) { old.Dst = e.Dst; old.Info = e.Info; changed++; } }
            else if (old.Info.Length == 0) old.Info = e.Info;
        }
        return (added, changed);
    }

    // ---------- 넣은 폴더·파일 ----------
    static readonly string[] Images = { ".png", ".jpg", ".jpeg", ".webp", ".avif", ".jxl" };
    static readonly string[] Archives = { ".zip", ".cbz", ".rar", ".cbr" };
    /// <summary>파일 고르기 창에 보일 형식(코하루가 읽는 것).</summary>
    public static string DialogFilter => "만화 파일|" + string.Join(";", Archives.Append(".pdf").Concat(Images).Select(e => "*" + e));

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)] static extern int StrCmpLogicalW(string a, string b);
    /// <summary>탐색기와 같은 이름 순서(2화가 10화보다 앞).</summary>
    static readonly Comparer<string> Natural = Comparer<string>.Create((a, b) => OperatingSystem.IsWindows() ? StrCmpLogicalW(a, b) : string.CompareOrdinal(a, b));

    static string KindOf(string file)
    {
        var name = Path.GetFileName(file); var e = Path.GetExtension(file).ToLowerInvariant();
        if (name.StartsWith("._")) return "";   // 맥이 남긴 파일
        return Archives.Contains(e) ? "archive" : e == ".pdf" ? "pdf" : Images.Contains(e) ? "image" : "";
    }

    /// <summary>
    /// 넣을 폴더·파일을 프로젝트 단위로 편다. 그림이 바로 든 폴더는 프로젝트 하나, 폴더 안의 압축 파일·PDF는 하나씩 따로 프로젝트고, 아래 폴더도 같은 규칙이다.
    /// </summary>
    public static List<BundleItem> Expand(IEnumerable<string> paths)
    {
        var res = new List<BundleItem>();
        void Add(string path, string kind, string name) =>
            res.Add(new BundleItem { Id = Guid.NewGuid().ToString("N"), Name = SafeName(name), Source = path, Kind = kind });
        void Walk(string dir)
        {
            var files = Directory.GetFiles(dir).OrderBy(f => f, Natural).ToList();
            if (files.Any(f => KindOf(f) == "image")) Add(dir, "folder", new DirectoryInfo(dir).Name);
            foreach (var f in files) if (KindOf(f) is "archive" or "pdf") Add(f, KindOf(f), Path.GetFileNameWithoutExtension(f));
            foreach (var d in Directory.GetDirectories(dir).OrderBy(d => d, Natural))
                if (Path.GetFileName(d) != "__MACOSX") Walk(d);
        }
        foreach (var p in paths)
        {
            var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(p));
            if (Directory.Exists(full)) Walk(full);
            else if (File.Exists(full) && KindOf(full) is { Length: > 0 } k) Add(full, k, Path.GetFileNameWithoutExtension(full));
        }
        return res;
    }

    /// <summary>
    /// 번들에 더한다. 이미 있는 경로는 건너뛴다. 이름이 겹치면(여러 작품의 "01" 폴더) 윗폴더 이름을 앞에 붙이고, 그래도 겹치면 번호를 붙인다. 더한 수.
    /// </summary>
    public static int AddItems(Bundle g, IEnumerable<BundleItem> items)
    {
        var have = g.Items.Select(i => i.Source).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var names = g.Items.Select(i => i.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        int n = 0;
        foreach (var it in items)
        {
            if (!have.Add(it.Source)) continue;
            if (names.Contains(it.Name) && Path.GetFileName(Path.GetDirectoryName(it.Source) ?? "") is { Length: > 0 } parent) it.Name = SafeName($"{parent} - {it.Name}");
            var name = it.Name;
            for (int k = 2; names.Contains(it.Name); k++) it.Name = $"{name} ({k})";
            names.Add(it.Name); g.Items.Add(it); n++;
        }
        return n;
    }

    /// <summary>코하루의 import에 넘길 경로. 폴더에 압축 파일·PDF가 섞여 있으면 그림만 넘긴다(폴더째 넘기면 그것까지 한 프로젝트에 들어감).</summary>
    public static List<string> ImportPaths(BundleItem it)
    {
        if (it.Kind != "folder") return new() { it.Source };
        var files = Directory.GetFiles(it.Source);
        if (!files.Any(f => KindOf(f) is "archive" or "pdf")) return new() { it.Source };
        return files.Where(f => KindOf(f) == "image").OrderBy(f => f, Natural).ToList();
    }

    static readonly System.Text.RegularExpressions.Regex Reserved = new(@"^(con|prn|aux|nul|com\d|lpt\d)(\..*)?$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>코하루가 프로젝트 이름으로 받는 글로 고친다: 파일 이름에 못 쓰는 글자를 빼고, UTF-8 240바이트를 넘으면 뒤를 자른다(코하루 한도 255바이트).</summary>
    public static string SafeName(string name)
    {
        var bad = Path.GetInvalidFileNameChars();
        var s = new string(name.Where(c => !bad.Contains(c) && !char.IsControl(c)).ToArray());
        var sb = new StringBuilder(); int len = 0;
        foreach (var r in s.EnumerateRunes()) { if ((len += r.Utf8SequenceLength) > 240) break; sb.Append(r.ToString()); }
        s = sb.ToString().Trim().TrimEnd('.', ' ');
        if (s.Length == 0) s = "이름 없음";
        return Reserved.IsMatch(s) ? "_" + s : s;
    }
}
