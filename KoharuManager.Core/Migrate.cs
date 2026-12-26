namespace KoharuManager.Core;

/// <summary>
/// 데이터 파일(Koharu-Manager.data)이 생기기 전의 설정(settings.json)과 작업 폴더(work\&lt;열쇠&gt;\)를 데이터 파일로 옮겨 담는다.
/// 예전 파일은 지우지 않는다.
/// </summary>
public static class Migrate
{
    public sealed record Result(bool Settings, int Projects, int Found, List<string> Missing);

    public static Result Run(DataStore store, string legacySettings, string projectsDir)
    {
        bool hasSettings = File.Exists(legacySettings);
        var old = Settings.Load(legacySettings);
        if (hasSettings) store.Put(DataStore.SettingsName, old);
        int n = 0, found = 0; var missing = new List<string>();
        var root = old.WorkRoot;
        if (Directory.Exists(root))
        {
            foreach (var dir in Directory.GetDirectories(root))
            {
                var key = Path.GetFileName(dir);
                if (key.StartsWith('.')) continue;   // .webview 같은 것
                var legacy = Session.ReadLegacy(dir);
                if (legacy is not { } l) continue;
                Session.PutLegacy(store, key, l.Data, l.Undo);
                var bdir = Path.Combine(dir, "backups");
                if (Directory.Exists(bdir))
                    foreach (var f in Directory.GetFiles(bdir, "*.json").OrderBy(x => x, StringComparer.Ordinal).TakeLast(10))
                        store.PutText(DataStore.ProjectDir(key) + "backups/" + Path.GetFileName(f), File.ReadAllText(f));
                // 첫 쪽 id는 .khr 앞쪽(project 표의 쪽 목록)에 있다
                var file = Pipeline.FindProjectFile(projectsDir, key);
                var rec = new ProjectRecord
                {
                    Key = key, File = file ?? "", Pages = l.Data.Pages.Count,
                    Name = file != null ? Path.GetFileNameWithoutExtension(file) : "프로젝트 " + (key.Length > 8 ? key[..8] : key),
                    Saved = Directory.GetLastWriteTime(dir).ToString("s"),
                };
                store.PutProject(rec);
                n++;
                if (file != null) found++; else missing.Add(rec.Name);
            }
        }
        store.Flush();
        return new Result(hasSettings, n, found, missing);
    }

    /// <summary>매니저에서 마지막으로 연 프로젝트(연결할 때마다 Saved를 적는다). 없으면 null.</summary>
    public static ProjectRecord? LastOpened(DataStore store) =>
        store.Projects().Where(p => p.Saved.Length > 0).OrderByDescending(p => p.Saved, StringComparer.Ordinal).FirstOrDefault();

    /// <summary>파일이 있던 드라이브가 지금 없는지.</summary>
    public static bool DriveGone(string file) => Path.GetPathRoot(file) is { Length: > 0 } root && !Directory.Exists(root);

    /// <summary>
    /// 옮겨진 .khr을 파일 안의 id로 찾는다. 있던 폴더와 projects 폴더에서는 이름이 바뀐 것도 찾고,
    /// 저장 폴더와 그 바로 아래 폴더(번들 폴더)에서는 이름이 같은 파일만 본다(파일이 크고 많아 다 읽으면 오래 걸린다).
    /// 있던 드라이브가 없으면(뺐거나 문자가 바뀜) 저장 폴더만 본다: 켤 때마다 projects 폴더를 다 읽으면 느리다.
    /// </summary>
    public static string? FindMoved(string file, string id, string key, string projectsDir, string saveDir)
    {
        bool gone = DriveGone(file);
        foreach (var dir in new[] { Path.GetDirectoryName(file), projectsDir }.Where(d => !gone && !string.IsNullOrEmpty(d)).Distinct(StringComparer.OrdinalIgnoreCase))
            if ((Pipeline.FindProjectFile(dir!, id) ?? (key == id ? null : Pipeline.FindProjectFile(dir!, key))) is { } f) return f;
        if (saveDir.Length == 0 || !Directory.Exists(saveDir)) return null;
        try
        {
            return Directory.GetDirectories(saveDir).Prepend(saveDir).Select(d => Path.Combine(d, Path.GetFileName(file)))
                .FirstOrDefault(f => File.Exists(f) && (Pipeline.IsProject(f, id) || Pipeline.IsProject(f, key)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>
    /// 켤 때: 데이터 파일의 프로젝트 중 .khr 파일이 없어진 것. 같은 폴더나 Koharu projects 폴더에서 이름만 바뀐 것은 파일 안 id로 다시 찾아 기록을 고친다.
    /// 파일 위치를 한 번도 알아낸 적 없는 작업(예전 작업 폴더에서 옮겨 온 것)은 지워졌다고 할 수 없으므로 넣지 않는다:
    /// Koharu에서 그 프로젝트를 열고 [코하루 연결]을 누르면 위치가 기록된다.
    /// </summary>
    public static List<ProjectRecord> MissingProjects(DataStore store, string projectsDir, string saveDir = "")
    {
        var miss = new List<ProjectRecord>();
        bool changed = false;
        foreach (var rec in store.Projects())
        {
            if (rec.File.Length == 0 || File.Exists(rec.File)) continue;
            if (FindMoved(rec.File, rec.KoharuId, rec.Key, projectsDir, saveDir) is { } f)
            {
                rec.File = f; rec.Name = Path.GetFileNameWithoutExtension(f);
                store.PutProject(rec); changed = true;
            }
            else if (!DriveGone(rec.File)) miss.Add(rec);   // 외장 드라이브를 뺀 것은 지운 것이 아니다
        }
        if (changed) store.Flush();
        return miss;
    }
}
