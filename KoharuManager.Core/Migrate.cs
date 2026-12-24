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
                    Name = file != null ? Path.GetFileNameWithoutExtension(file) : "Koharu 프로젝트 " + (key.Length > 8 ? key[..8] : key),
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

    /// <summary>
    /// 켤 때: 데이터 파일의 프로젝트 중 .khr 파일이 없어진 것. 같은 폴더나 Koharu projects 폴더에서 이름만 바뀐 것은 파일 안 id로 다시 찾아 기록을 고친다.
    /// 파일 위치를 한 번도 알아낸 적 없는 작업(예전 작업 폴더에서 옮겨 온 것)은 지워졌다고 할 수 없으므로 넣지 않는다:
    /// Koharu에서 그 프로젝트를 열고 [코하루 연결]을 누르면 위치가 기록된다.
    /// </summary>
    public static List<ProjectRecord> MissingProjects(DataStore store, string projectsDir)
    {
        var miss = new List<ProjectRecord>();
        bool changed = false;
        foreach (var rec in store.Projects())
        {
            if (rec.File.Length == 0 || File.Exists(rec.File)) continue;
            string? f = null;
            foreach (var dir in new[] { Path.GetDirectoryName(rec.File), projectsDir }.Where(d => !string.IsNullOrEmpty(d)).Distinct())
                if ((f = Pipeline.FindProjectFile(dir!, rec.KoharuId) ?? Pipeline.FindProjectFile(dir!, rec.Key)) != null) break;
            if (f != null)
            {
                rec.File = f; rec.Name = Path.GetFileNameWithoutExtension(f);
                store.PutProject(rec); changed = true;
            }
            else miss.Add(rec);
        }
        if (changed) store.Flush();
        return miss;
    }
}
