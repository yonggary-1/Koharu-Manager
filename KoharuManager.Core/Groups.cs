using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace KoharuManager.Core;

/// <summary>프로젝트에 넣은 파일 하나. 배치 실행이 이것으로 코하루 프로젝트(작업)를 하나 만든다.</summary>
public sealed class WorkItem
{
    public string Id { get; set; } = "";
    /// <summary>작업 이름 = 코하루 프로젝트 이름(폴더 이름이나 확장자를 뗀 파일 이름).</summary>
    public string Name { get; set; } = "";
    /// <summary>넣은 폴더나 파일의 전체 경로.</summary>
    public string Source { get; set; } = "";
    /// <summary>folder, archive, pdf, image.</summary>
    public string Kind { get; set; } = "";
    /// <summary>만든 코하루 프로젝트의 첫 쪽 id(작업 열쇠). 아직 없으면 빈 문자열.</summary>
    public string Key { get; set; } = "";
    /// <summary>만든 .khr 파일. 만들기 직전에 적으므로, 이 파일이 있으면 매니저가 만든 것이다.</summary>
    public string File { get; set; } = "";
    /// <summary>빈 문자열(아직), running, done, failed, stopped.</summary>
    public string State { get; set; } = "";
    public string Error { get; set; } = "";
    public int Pages { get; set; }
    public string DoneAt { get; set; } = "";
    /// <summary>끝났을 때 쓴 프로젝트 메모·용어집의 표시(Groups.Stamp). 지금 것과 다르면 용어집이 바뀐 것이다.</summary>
    public string Stamp { get; set; } = "";
}

/// <summary>매니저의 프로젝트: 여러 파일을 묶어 차례로 번역하고 메모·용어집을 함께 쓴다(사용자 지시 2026-12-24).</summary>
public sealed class WorkGroup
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
    public List<WorkItem> Items { get; set; } = new();
}

/// <summary>데이터 파일의 groups.json에 둔 프로젝트들.</summary>
public static class Groups
{
    public const string FileName = "groups.json";
    static readonly object Lock = new();

    public static List<WorkGroup> All(DataStore store) => store.Get<List<WorkGroup>>(FileName) ?? new();

    public static WorkGroup Get(DataStore store, string id) =>
        All(store).FirstOrDefault(g => g.Id == id) ?? throw new InvalidOperationException("없는 프로젝트입니다. 목록을 다시 여세요");

    /// <summary>이 작업이 든 프로젝트. 없으면 null.</summary>
    public static WorkGroup? Of(DataStore store, string key) =>
        key.Length == 0 ? null : All(store).FirstOrDefault(g => g.Items.Any(i => i.Key == key));

    public static WorkGroup New(DataStore store, string name)
    {
        var g = new WorkGroup { Id = Guid.NewGuid().ToString("N"), Name = name.Trim().Length > 0 ? name.Trim() : "새 프로젝트", Created = DateTime.Now.ToString("s") };
        lock (Lock) { var all = All(store); all.Add(g); store.Put(FileName, all); store.Flush(); }
        return g;
    }

    /// <summary>프로젝트 하나를 읽어 고치고 데이터 파일에 저장한다. 고친 프로젝트를 돌려준다.</summary>
    public static WorkGroup Edit(DataStore store, string id, Action<WorkGroup> change)
    {
        lock (Lock)
        {
            var all = All(store);
            var g = all.FirstOrDefault(x => x.Id == id) ?? throw new InvalidOperationException("없는 프로젝트입니다. 목록을 다시 여세요");
            change(g);
            store.Put(FileName, all); store.Flush();
            return g;
        }
    }

    public static WorkItem EditItem(DataStore store, string id, string item, Action<WorkItem> change)
    {
        WorkItem? it = null;
        Edit(store, id, g => { it = g.Items.FirstOrDefault(x => x.Id == item) ?? throw new InvalidOperationException("프로젝트에 없는 파일입니다"); change(it); });
        return it!;
    }

    /// <summary>프로젝트(묶음)만 지운다. 만든 작업과 코하루 프로젝트, 원본 파일은 그대로 둔다.</summary>
    public static void Drop(DataStore store, string id)
    {
        lock (Lock) { var all = All(store); all.RemoveAll(g => g.Id == id); store.Put(FileName, all); store.Flush(); }
    }

    /// <summary>지금 메모·용어집의 표시. 끝난 파일이 옛 용어집으로 번역됐는지 가려낸다.</summary>
    public static string Stamp(WorkGroup g) =>
        g.Memo.Trim().Length == 0 && g.Glossary.Count == 0 ? "-"
            : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(g.Memo.Trim() + "\n\0" + Session.GlossaryText(g.Glossary))))[..16];

    /// <summary>
    /// 번역에 쓸 메모·용어집·이름: 프로젝트 것에 작업 것을 더한다. 같은 원문이 있으면 작업 것을 쓴다.
    /// 이름 모음에서는 용어집에 있는 원문을 뺀다.
    /// </summary>
    public static (string Memo, List<GlossEntry> Glossary, List<GlossEntry> Names) Merge(WorkGroup? g, string memo, List<GlossEntry> glossary)
    {
        if (g == null) return (memo, glossary, new());
        var own = glossary.Select(x => x.Src).ToHashSet();
        var all = glossary.Concat(g.Glossary.Where(x => !own.Contains(x.Src))).ToList();
        var known = all.Select(x => x.Src).ToHashSet();
        return (string.Join("\n", new[] { g.Memo.Trim(), memo.Trim() }.Where(x => x.Length > 0)), all, g.Names.Where(x => !known.Contains(x.Src)).ToList());
    }

    /// <summary>새로 정한 이름을 프로젝트에 모은다. 이미 있는 원문(용어집·이름)은 바꾸지 않는다. 더한 수.</summary>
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
    /// 넣을 폴더·파일을 작업 단위로 편다. 그림이 바로 든 폴더는 작업 하나, 폴더 안의 압축 파일·PDF는 하나씩 따로 작업이고, 아래 폴더도 같은 규칙이다.
    /// </summary>
    public static List<WorkItem> Expand(IEnumerable<string> paths)
    {
        var res = new List<WorkItem>();
        void Add(string path, string kind, string name) =>
            res.Add(new WorkItem { Id = Guid.NewGuid().ToString("N"), Name = SafeName(name), Source = path, Kind = kind });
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
    /// 프로젝트에 더한다. 이미 있는 경로는 건너뛴다. 이름이 겹치면(여러 작품의 "01" 폴더) 윗폴더 이름을 앞에 붙이고, 그래도 겹치면 번호를 붙인다. 더한 수.
    /// </summary>
    public static int AddItems(WorkGroup g, IEnumerable<WorkItem> items)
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

    /// <summary>코하루의 import에 넘길 경로. 폴더에 압축 파일·PDF가 섞여 있으면 그림만 넘긴다(폴더째 넘기면 그것까지 한 작업에 들어감).</summary>
    public static List<string> ImportPaths(WorkItem it)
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
