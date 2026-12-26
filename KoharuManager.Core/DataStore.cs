using System.IO.Compression;
using System.Text;
using System.Text.Json;

namespace KoharuManager.Core;

/// <summary>Koharu Manager가 작업한 Koharu 프로젝트 하나의 기록(projects.json).</summary>
public sealed class ProjectRecord
{
    /// <summary>Koharu Manager 안에서 쓰는 열쇠: Koharu 프로젝트 첫 쪽 id.</summary>
    public string Key { get; set; } = "";
    /// <summary>Koharu 프로젝트 id(.khr 안 project 표의 id).</summary>
    public string KoharuId { get; set; } = "";
    /// <summary>.khr 파일 전체 경로. 모르면 빈 문자열.</summary>
    public string File { get; set; } = "";
    /// <summary>화면에 보일 이름(.khr 파일 이름에서 확장자를 뺀 것).</summary>
    public string Name { get; set; } = "";
    public int Pages { get; set; }
    /// <summary>쪽을 불러온 원본 폴더나 파일. 매니저가 불러온 것만 안다.</summary>
    public string Source { get; set; } = "";
    /// <summary>마지막으로 데이터 파일에 저장한 때.</summary>
    public string Saved { get; set; } = "";
}

/// <summary>
/// 실행 파일 옆 데이터 파일 하나(Koharu-Manager.data, zip 형식)에 설정과 프로젝트별 작업을 모두 둔다(2026-12-16 사용자 결정).
/// 안의 항목: settings.json, projects.json, projects/&lt;열쇠&gt;/session.json·undo.json·backups/*.json.
/// 열 때 전부 메모리로 읽고, Flush 때 임시 파일에 다 쓴 뒤 바꿔치기한다(쓰다 꺼져도 앞 파일이 남는다).
/// 쪽 그림 같은 Koharu에서 다시 받을 수 있는 사본은 여기 두지 않는다(CacheRoot).
/// </summary>
public sealed class DataStore
{
    public string Path { get; }
    readonly Dictionary<string, byte[]> _items = new(StringComparer.Ordinal);
    readonly object _lock = new();

    DataStore(string path) { Path = path; }

    public static DataStore Open(string path)
    {
        var s = new DataStore(path);
        if (System.IO.File.Exists(path))
        {
            using var zip = ZipFile.OpenRead(path);
            foreach (var e in zip.Entries)
            {
                if (e.FullName.EndsWith('/')) continue;
                using var st = e.Open();
                using var ms = new MemoryStream();
                st.CopyTo(ms);
                s._items[e.FullName] = ms.ToArray();
            }
        }
        return s;
    }

    public bool Exists => System.IO.File.Exists(Path);

    /// <summary>쪽 그림·미리 보기·번역 기록처럼 다시 만들 수 있는 사본을 두는 곳(임시 폴더).</summary>
    public static string CacheRoot => System.IO.Path.Combine(System.IO.Path.GetTempPath(), "KoharuManager");

    public string? GetText(string name)
    {
        lock (_lock) return _items.TryGetValue(name, out var b) ? Encoding.UTF8.GetString(b) : null;
    }

    public T? Get<T>(string name) where T : class
    {
        var t = GetText(name);
        return t == null ? null : JsonSerializer.Deserialize<T>(t, Settings.Json);
    }

    public void PutText(string name, string text) { lock (_lock) _items[name] = Encoding.UTF8.GetBytes(text); }

    public void Put<T>(string name, T value) => PutText(name, JsonSerializer.Serialize(value, Settings.Json));

    public IReadOnlyList<string> Names(string prefix)
    {
        lock (_lock) return _items.Keys.Where(k => k.StartsWith(prefix, StringComparison.Ordinal)).OrderBy(k => k, StringComparer.Ordinal).ToList();
    }

    public void Remove(string name) { lock (_lock) _items.Remove(name); }

    public void RemovePrefix(string prefix)
    {
        lock (_lock) foreach (var k in _items.Keys.Where(k => k.StartsWith(prefix, StringComparison.Ordinal)).ToList()) _items.Remove(k);
    }

    /// <summary>메모리의 내용을 데이터 파일에 쓴다.</summary>
    public void Flush()
    {
        lock (_lock)
        {
            var dir = System.IO.Path.GetDirectoryName(Path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var tmp = Path + ".tmp";
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write))
            using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
            {
                foreach (var (name, bytes) in _items.OrderBy(kv => kv.Key, StringComparer.Ordinal))
                {
                    var e = zip.CreateEntry(name, CompressionLevel.Fastest);
                    using var st = e.Open();
                    st.Write(bytes, 0, bytes.Length);
                }
            }
            System.IO.File.Move(tmp, Path, true);
        }
    }

    // ---------- 설정 ----------
    public const string SettingsName = "settings.json";

    /// <summary>데이터 파일 안 설정. 없으면 기본값. 바꿀 때마다 Settings.Save()가 여기에 쓰고 파일에 저장한다.</summary>
    public Settings LoadSettings()
    {
        var s = Get<Settings>(SettingsName) ?? new Settings();
        s.Typeset.EnsureDefaults();
        s.AttachStore(this);
        return s;
    }

    // ---------- 프로젝트 목록 ----------
    public const string ProjectsName = "projects.json";
    public static string ProjectDir(string key) => $"projects/{key}/";

    public List<ProjectRecord> Projects() => Get<List<ProjectRecord>>(ProjectsName) ?? new();

    public ProjectRecord? Project(string key) => Projects().FirstOrDefault(p => p.Key == key);

    public void PutProject(ProjectRecord rec)
    {
        lock (_lock)
        {
            var list = Projects();
            list.RemoveAll(p => p.Key == rec.Key);
            list.Add(rec);
            Put(ProjectsName, list.OrderBy(p => p.Name, StringComparer.CurrentCulture).ToList());
        }
    }

    /// <summary>프로젝트 기록과 그 작업을 모두 지운다(파일에는 Flush 때 반영).</summary>
    public void DropProject(string key)
    {
        lock (_lock)
        {
            var list = Projects();
            list.RemoveAll(p => p.Key == key);
            Put(ProjectsName, list);
            RemovePrefix(ProjectDir(key));
        }
    }
}
