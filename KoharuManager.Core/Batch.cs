using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;

namespace KoharuManager.Core;

/// <summary>
/// 번들의 파일을 차례로 번역한다(사용자 지시 2026-12-24): 파일마다 코하루 프로젝트를 만들고, 쪽을 불러오고, 일괄 번역과 [코하루에 반영]까지 한 뒤 다음 파일로 간다.
/// 코하루의 바깥 명령(MCP)에는 프로젝트 만들기가 없다. 코하루를 끄고 이름만 맞춘 빈 zip을 넘겨 켜면 그 이름의 빈 프로젝트가 열린다
/// (0.128.0: 열린 프로젝트가 없을 때 받은 파일의 이름으로 만들고, 빈 zip이라 쪽은 들어가지 않음). 쪽은 MCP import로 넣어 오류를 답으로 받는다.
/// </summary>
public sealed class Batch
{
    public sealed record Report(int Done, int Failed, List<string> Errors, string? Warning);

    readonly Pipeline _p;
    readonly DataStore _store;
    readonly string _exe;
    /// <summary>파일 하나의 상태가 바뀔 때마다(번들 id).</summary>
    public Action<string>? Changed { get; set; }
    /// <summary>진행 상황 글.</summary>
    public Action<string>? Say { get; set; }

    public Batch(Pipeline p, string koharuExe) { _p = p; _store = p.Store; _exe = koharuExe; }

    /// <summary>코하루를 켜거나 프로젝트를 여는 단계의 실패. 이어서 두 번 나면 배치를 멈춘다.</summary>
    sealed class OpenFailed : InvalidOperationException { public OpenFailed(string m, Exception e) : base(m, e) { } }

    /// <summary>끝나지 않은 파일을 차례로 번역한다. redo면 끝난 파일도 다시 번역한다(고른 것은 지워짐). 다 끝나면 코하루를 끈다.</summary>
    public async Task<Report> Run(string bundleId, bool redo, CancellationToken ct)
    {
        _p.CheckModels();
        var todo = Bundles.Get(_store, bundleId).Items.Where(i => redo || i.State != "done").Select(i => i.Id).ToList();
        if (todo.Count == 0) throw new InvalidOperationException("번역할 파일이 없습니다. 파일을 넣거나 [끝난 파일도 다시 번역]을 켜세요");
        if (Bundles.Get(_store, bundleId).Items.Any(i => todo.Contains(i.Id) && !File.Exists(i.File))) NewDir(null);   // 저장 폴더가 없어졌으면 시작하기 전에 알린다
        _p.Close();   // 열어 둔 프로젝트는 저장하고 닫는다
        int done = 0, openFails = 0;
        var errors = new List<string>(); string? warning = null;
        try
        {
            for (int n = 0; n < todo.Count; n++)
            {
                var it = Set(bundleId, todo[n], i => { i.State = "running"; i.Error = ""; });
                _p.Prefix = $"[{n + 1}/{todo.Count}] {it.Name} · ";
                try
                {
                    ct.ThrowIfCancellationRequested();
                    await OpenItem(it, change => Set(bundleId, it.Id, change), bundleId, ct);
                    openFails = 0;
                    await _p.EnsureSame(ct);
                    var stamp = Bundles.Stamp(Bundles.Get(_store, bundleId));
                    if (await _p.StartAll(redo, ct) is { } w) errors.Add($"{it.Name}: {w}");
                    if (Bundles.Get(_store, bundleId).CollectNames) Bundles.AddNames(_store, bundleId, _p.LastNames());
                    await _p.EnsureSame(ct);
                    await _p.Apply(ct);
                    _p.Close();
                    Set(bundleId, it.Id, i => { i.State = "done"; i.DoneAt = DateTime.Now.ToString("s"); i.Stamp = stamp; });
                    done++;
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    _p.Close(); Set(bundleId, it.Id, i => i.State = "stopped");
                    throw;
                }
                catch (Exception e)
                {
                    _p.Close(); Set(bundleId, it.Id, i => { i.State = "failed"; i.Error = e.Message; });
                    errors.Add($"{it.Name}: {e.Message}");
                    if (e is OpenFailed && ++openFails >= 2) { warning = "코하루를 두 번 이어서 열지 못해 멈췄습니다."; break; }
                }
            }
            // 다 끝나면 저장하고 코하루를 끈다. 코하루는 고칠 때마다 .khr에 저장하므로 따로 저장할 것은 없다
            _p.Prefix = "";
            if (warning == null)
                try { Say?.Invoke("코하루 끄는 중"); await KoharuApp.Close(TimeSpan.FromSeconds(60), ct); }
                catch (InvalidOperationException e) { warning = e.Message; }
        }
        finally { _p.Prefix = ""; _store.Flush(); }
        return new Report(done, errors.Count, errors, warning);
    }

    public sealed record SourceReport(int Files, int Lines, List<string> Errors, string? Warning);

    /// <summary>번들에 든 모든 파일의 원문을 텍스트 파일 하나로 내보낸다(LinguaGacha에서 용어집을 만들 때). 멈추면 파일을 쓰지 않는다.</summary>
    public async Task<SourceReport> ExportSource(string bundleId, string path, CancellationToken ct)
    {
        var (r, text) = await ReadSource(bundleId, ct);
        if (r.Lines > 0) await File.WriteAllTextAsync(path, text, ct);
        return r;
    }

    /// <summary>용어집 만들기의 결과: 원문을 읽은 보고, 새 용어와 표기가 갈려 사용자가 고를 것(화면의 makeGlossary가 준 대로), 답을 못 받은 원문 줄 수.</summary>
    public sealed record GlossaryReport(SourceReport Source, JsonNode? Result);

    /// <summary>
    /// 번들의 용어집을 만든다(사용자 결정 2026-12-24 "매니저에 넣어"). 모든 파일의 원문을 읽고 첫 번역 모델의 서버를 띄운 뒤,
    /// 화면의 makeGlossary(ui\glossary.js)에 넘긴다. think(원문 줄, 모델에 묻는 함수) → makeGlossary의 결과. 서버는 끝나거나 멈추면 내린다.
    /// </summary>
    public async Task<GlossaryReport> MakeGlossary(string bundleId, Func<string[], Func<string, CancellationToken, Task<string?>>, Task<JsonNode?>> think, CancellationToken ct)
    {
        _p.CheckModels();
        var (r, text) = await ReadSource(bundleId, ct);
        if (r.Lines == 0) return new GlossaryReport(r, null);
        // 코하루가 켜져 있으면 모델을 내리게 한다(그래픽 메모리). 꺼져 있으면 그냥 넘어간다
        if (KoharuApp.IsRunning()) try { await _p.K.CallText("unload", new JsonObject(), 120, ct); } catch (Exception) when (!ct.IsCancellationRequested) { }
        var model = _p.S.Models[0];
        Say?.Invoke($"{model.Name}: 서버 띄우는 중");
        var dir = Path.Combine(DataStore.CacheRoot, "glossary"); Directory.CreateDirectory(dir);
        var server = await new Translator(_p.S).StartServer(model, Path.Combine(dir, "llama-server.log"), ct);
        try
        {
            var engine = new Engine(_p.S);
            using var gate = new SemaphoreSlim(Math.Max(1, _p.S.Parallel));
            async Task<string?> Ask(string prompt, CancellationToken c)
            {
                await gate.WaitAsync(c);
                try { return await engine.AskOnce(prompt, 3000, c); }
                finally { gate.Release(); }
            }
            return new GlossaryReport(r, await think(text.Split('\n', StringSplitOptions.RemoveEmptyEntries), Ask));
        }
        finally { Translator.StopServer(server); }
    }

    /// <summary>
    /// 번들에 든 모든 파일의 원문을 모은다. 원문을 아직 읽지 않은 파일은 코하루 프로젝트를 만들어 글자 찾기·OCR까지 하고(번역은 하지 않음),
    /// 그러느라 코하루를 켰으면 끝난 뒤 끈다. 읽지 못한 파일은 빼고 Errors에 적는다.
    /// </summary>
    async Task<(SourceReport Report, string Text)> ReadSource(string bundleId, CancellationToken ct)
    {
        var items = Bundles.Get(_store, bundleId).Items;
        if (items.Count == 0) throw new InvalidOperationException("번들에 파일이 없습니다");
        if (items.Any(i => ReadAlready(i) == null && !File.Exists(i.File))) NewDir(null);
        _p.Close();   // 열어 둔 프로젝트는 저장하고 닫는다
        int files = 0, lines = 0, openFails = 0; bool opened = false;
        var errors = new List<string>(); string? warning = null; var text = new StringBuilder();
        try
        {
            for (int n = 0; n < items.Count; n++)
            {
                var it = items[n]; var before = it.State;
                _p.Prefix = $"[{n + 1}/{items.Count}] {it.Name} · ";
                try
                {
                    ct.ThrowIfCancellationRequested();
                    var s = ReadAlready(it);
                    if (s == null)
                    {
                        opened = true;
                        it = Set(bundleId, it.Id, i => { i.State = "reading"; i.Error = ""; });
                        await OpenItem(it, change => Set(bundleId, it.Id, change), bundleId, ct);
                        openFails = 0;
                        await _p.EnsureSame(ct);
                        await _p.ReadSource(ct);
                        _p.Close();
                        it = Set(bundleId, it.Id, i => i.State = before == "done" ? before : "read");
                        s = ReadAlready(it) ?? throw new InvalidOperationException("읽은 원문이 없습니다");
                    }
                    lines += AddSource(text, s); files++;
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    _p.Close(); Set(bundleId, it.Id, i => { if (i.State == "reading") i.State = before is "running" or "reading" ? "stopped" : before; });
                    throw;
                }
                catch (Exception e)
                {
                    _p.Close(); Set(bundleId, it.Id, i => { i.State = before == "done" ? before : "failed"; i.Error = e.Message; });
                    errors.Add($"{it.Name}: {e.Message}");
                    if (e is OpenFailed && ++openFails >= 2) { warning = "코하루를 두 번 이어서 열지 못해 멈췄습니다."; break; }
                }
            }
            _p.Prefix = "";
            if (opened && warning == null)
                try { Say?.Invoke("코하루 끄는 중"); await KoharuApp.Close(TimeSpan.FromSeconds(60), ct); }
                catch (InvalidOperationException e) { warning = e.Message; }
        }
        finally { _p.Prefix = ""; _store.Flush(); }
        return (new SourceReport(files, lines, errors, warning), text.ToString());
    }

    /// <summary>원문을 아직 읽지 않아 코하루를 켜야 하는 파일 수.</summary>
    public int Unread(string bundleId) => Bundles.Get(_store, bundleId).Items.Count(i => ReadAlready(i) == null);

    /// <summary>이 파일의 원문을 전에 읽어 두었으면 그 작업, 아니면 null.</summary>
    Session? ReadAlready(BundleItem it) =>
        it.Key.Length > 0 && Session.TryLoad(_store, it.Key) is { } s && s.Data.Blocks.Count > 0 ? s : null;

    /// <summary>번역할 블록의 원문을 한 줄에 하나씩, 쪽 사이는 빈 줄로 적는다(빠진 효과음·번역 안 하는 쪽 제외). 적은 줄 수.</summary>
    static int AddSource(StringBuilder text, Session s)
    {
        int n = 0;
        foreach (var page in s.Data.Blocks.Where(b => !s.Skipped(b) && !s.PageSkipped(b.Page)).GroupBy(b => b.Page))
        {
            int had = n;
            foreach (var b in page)
            {
                // 블록 안 줄바꿈: 가나·한자는 그냥 잇고, 로마자 낱말 사이는 띄운다
                var src = b.Source.Trim();
                var line = System.Text.RegularExpressions.Regex.Replace(src, @"\s*[\r\n]+\s*", m => src[m.Index - 1] < 0x250 ? " " : "");
                if (line.Length == 0) continue;
                text.Append(line).Append('\n'); n++;
            }
            if (n > had) text.Append('\n');
        }
        return n;
    }

    /// <summary>
    /// 번들 없이 파일 하나만 번역한다(사용자 지시 2026-12-24): 코하루에 프로젝트를 만들고 일괄 번역까지 한다. 고르기는 사용자가 하므로 반영하거나 코하루를 끄지 않는다.
    /// 같은 이름의 프로젝트가 이미 있으면 쪽을 더하거나 번역하지 않고 그 프로젝트를 열기만 한다(Existed).
    /// </summary>
    public async Task<(Koharu.ProjectSummary P, bool Existed, string? Warning)> RunOne(string path, CancellationToken ct)
    {
        _p.CheckModels();
        var it = Bundles.Expand(new[] { path }).FirstOrDefault() ?? throw new InvalidOperationException("번역할 수 있는 파일이 아닙니다: " + path);
        _p.Close();
        _p.Prefix = it.Name + " · ";
        try
        {
            if (await OpenItem(it, change => { change(it); return it; }, null, ct)) return (_p.Project!, true, null);
            await _p.EnsureSame(ct);
            var warn = await _p.StartAll(false, ct);
            return (await Koharu.Summary(_p.K, ct), false, warn);
        }
        catch { _p.Close(); throw; }
        finally { _p.Prefix = ""; }
    }

    /// <summary>이미 만든 프로젝트 하나를 코하루에서 열고 매니저에 연결한다.</summary>
    public async Task<Koharu.ProjectSummary> OpenWork(string bundleId, string itemId, CancellationToken ct)
    {
        var it = Bundles.Get(_store, bundleId).Items.FirstOrDefault(i => i.Id == itemId) ?? throw new InvalidOperationException("번들에 없는 파일입니다");
        if (it.Key.Length == 0) throw new InvalidOperationException("아직 번역하지 않은 파일입니다. [배치 실행]을 먼저 하세요");
        it = Refind(it, change => Set(bundleId, it.Id, change));
        if (!File.Exists(it.File)) throw new InvalidOperationException("프로젝트 파일을 찾지 못했습니다. 지웠거나 다른 곳으로 옮겼거나 이름을 바꿨습니다: " + it.File);
        _p.Close();
        await OpenKhr(it, ct);
        return await _p.Connect(ct);
    }

    BundleItem Set(string bundleId, string itemId, Action<BundleItem> change)
    {
        var it = Bundles.EditItem(_store, bundleId, itemId, change);
        Changed?.Invoke(bundleId);
        return it;
    }

    /// <summary>
    /// 파일의 코하루 프로젝트를 열고(없으면 만들고) 쪽이 없으면 불러온 뒤 매니저에 연결한다. set은 파일 정보를 고쳐 저장한다.
    /// 이 파일의 것이 아닌 같은 이름의 프로젝트가 있으면 오류, 번들 없이 파일 하나만 번역할 때(bundleId가 null)는 그것을 연다. 그렇게 연 프로젝트에 쪽이 있었으면 true.
    /// </summary>
    async Task<bool> OpenItem(BundleItem it, Func<Action<BundleItem>, BundleItem> set, string? bundleId, CancellationToken ct)
    {
        int pages; bool same = false, openSame = bundleId == null;
        it = Refind(it, set);
        if (it.File.Length > 0 && File.Exists(it.File)) pages = await Guard(() => OpenKhr(it, ct));
        else
        {
            if (!File.Exists(it.Source) && !Directory.Exists(it.Source)) throw new InvalidOperationException("원본을 찾지 못했습니다: " + it.Source);
            var dir = NewDir(bundleId);
            var khr = Path.Combine(dir, it.Name + ".khr");
            // 여기 덧붙이면 남의 프로젝트에 쪽이 두 벌 들어간다
            same = File.Exists(khr);
            if (same && !openSame) throw new InvalidOperationException("같은 이름의 프로젝트가 이미 있어 건너뛰었습니다: " + khr);
            // .khr만 지우고 남은 -wal에 새 프로젝트를 놓으면 옛 내용이 섞일 수 있다
            if (!same && Sidecars.FirstOrDefault(x => File.Exists(khr + x)) is { } left) throw new InvalidOperationException("같은 이름의 예전 프로젝트에서 남은 파일이 있습니다. 옮기거나 지운 뒤 다시 하세요: " + khr + left);
            // 코하루가 긴 경로를 여는지 알 수 없어, 윈도의 보통 한도(259자)를 넘으면 만들지 않는다
            if (!SamePath(dir, _p.ProjectsDir) && (khr + Sidecars[0]).Length > 259) throw new InvalidOperationException("저장할 경로가 너무 깁니다. 더 짧은 저장 폴더를 고르거나 번들 이름을 줄이세요: " + khr);
            it = set(i => { i.File = khr; i.Key = ""; i.Pages = 0; });
            pages = await Guard(() => same ? OpenKhr(it, ct) : Create(it, ct));
        }
        bool import = pages == 0;
        if (import)
        {
            Say?.Invoke("쪽 불러오는 중");
            var paths = new JsonArray(Bundles.ImportPaths(it).Select(p => (JsonNode)p).ToArray());
            await _p.K.CallText("import", new JsonObject { ["paths"] = paths }, 1800, ct);
        }
        var s = await _p.Connect(ct);
        set(i => { i.Key = s.Key; i.Pages = s.Pages; });
        if (import) await _p.Imported(it.Source, ct);
        return same && pages > 0;
    }

    static async Task<T> Guard<T>(Func<Task<T>> open)
    {
        try { return await open(); }
        catch (Exception e) when (e is not OperationCanceledException) { throw new OpenFailed(e.Message, e); }
    }

    /// <summary>코하루가 .khr 옆에 두는 파일. 코하루를 꺼도 -wal에 최신 내용이 남아 있으므로 늘 .khr과 함께 다닌다.</summary>
    static readonly string[] Sidecars = { "-wal", "-shm" };

    /// <summary>
    /// 만들어 둔 프로젝트가 적어 둔 자리에 없으면 옮긴 곳을 찾아 고친다(같은 폴더, projects, 저장 폴더와 그 바로 아래 폴더).
    /// 드라이브가 빠져 있으면 오류: 없어진 것으로 보고 새로 만들면 먼저 번역한 것과 연결이 끊긴다.
    /// </summary>
    BundleItem Refind(BundleItem it, Func<Action<BundleItem>, BundleItem> set)
    {
        if (it.File.Length == 0 || File.Exists(it.File) || it.Key.Length == 0) return it;   // 열쇠가 없으면 만들다 만 것
        var known = _store.Project(it.Key)?.File ?? "";   // 코하루에서 열고 연결하면 여기에 새 자리가 적힌다
        var found = File.Exists(known) ? known : Migrate.FindMoved(it.File, it.Key, it.Key, _p.ProjectsDir, _p.S.SaveDir);
        if (found != null)
        {
            Say?.Invoke("적어 둔 자리에 없어 다른 곳에서 찾은 프로젝트를 씁니다: " + found);
            return set(i => i.File = found);
        }
        // 드라이브 문자가 바뀌었을 수 있어 먼저 찾아 보고, 없을 때만 멈춘다
        if (Migrate.DriveGone(it.File)) throw new InvalidOperationException("이 프로젝트를 저장한 드라이브가 연결되어 있지 않습니다. 연결한 뒤 다시 하거나, 프로젝트를 코하루에서 열고 [코하루 연결]을 누르세요: " + it.File);
        return it;
    }

    /// <summary>
    /// 새 프로젝트를 둘 폴더. 설정의 저장 폴더를 정했으면 그 안의 번들 이름 폴더(번들이 없으면 저장 폴더 바로 안), 아니면 코하루의 projects.
    /// 저장 폴더가 없어졌으면(드라이브를 뺌) 새로 만들지 않고 오류. 이미 만든 프로젝트는 만든 자리에 그대로 둔다.
    /// </summary>
    string NewDir(string? bundleId)
    {
        var root = _p.S.SaveDir;
        if (root.Length == 0) return _p.ProjectsDir;
        if (Migrate.DriveGone(root)) throw new InvalidOperationException("저장 폴더가 있는 드라이브가 연결되어 있지 않습니다. 연결한 뒤 다시 하거나, 설정(⚙)의 [저장 폴더]에서 다시 고르세요: " + root);
        if (!Directory.Exists(root)) throw new InvalidOperationException("저장 폴더를 찾지 못했습니다. 설정(⚙)의 [저장 폴더]에서 다시 고르세요: " + root);
        return bundleId == null ? root : Path.Combine(root, Bundles.SafeName(Bundles.Get(_store, bundleId).Name));
    }

    /// <summary>
    /// 저장 폴더로 쓸 수 있는지 보고 실제 경로를 돌려준다. 안 되면 까닭을 오류로 알린다.
    /// SQLite의 WAL 방식(코하루 프로젝트)은 네트워크 파일 시스템을 지원하지 않는다. 링크 폴더(정션 등)는 실제 폴더로 바꾼다:
    /// 코하루가 연 파일은 실제 경로로 확인하므로, 링크 경로로 적어 두면 같은 파일인지 알 수 없다.
    /// </summary>
    public static string CheckSaveDir(string dir)
    {
        if (!Path.IsPathFullyQualified(dir) || !Directory.Exists(dir)) throw new InvalidOperationException("폴더를 찾지 못했습니다: " + dir);
        dir = OpenFiles.RealDir(dir);
        if (dir.StartsWith(@"\\") || new DriveInfo(Path.GetPathRoot(dir)!).DriveType == DriveType.Network)
            throw new InvalidOperationException("네트워크 드라이브(NAS)에는 저장할 수 없습니다. 코하루 프로젝트 파일의 저장 방식이 네트워크 드라이브를 지원하지 않습니다: " + dir);
        try { using var f = new FileStream(Path.Combine(dir, Path.GetRandomFileName()), FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new InvalidOperationException("이 폴더에는 파일을 만들 수 없습니다: " + dir); }
        return dir;
    }

    static bool SamePath(string a, string b) => string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)), StringComparison.OrdinalIgnoreCase);

    /// <summary>새 프로젝트를 it.File 자리에 만들고 코하루에서 연다. 쪽 수(늘 0)를 돌려준다.</summary>
    async Task<int> Create(BundleItem it, CancellationToken ct)
    {
        if (SamePath(Path.GetDirectoryName(it.File)!, _p.ProjectsDir)) return await CreateIn(it, ct);
        // 코하루는 새 프로젝트를 projects 폴더에만 만든다(0.128.0 소스 library.rs). 다른 곳에 둘 때는 빈 프로젝트를 만들어 바로 옮기고 거기서 연다:
        // 이름은 파일 이름에서만 오고, 여는 곳은 어디든 된다. projects에 있는 같은 이름의 프로젝트가 대신 열리지 않게 겹치지 않는 이름으로 만든다.
        Directory.CreateDirectory(Path.GetDirectoryName(it.File)!);
        var made = new BundleItem { Name = "새 프로젝트 " + Guid.NewGuid().ToString("N")[..8] };
        made.File = Path.Combine(_p.ProjectsDir, made.Name + ".khr");
        try
        {
            await CreateIn(made, ct);
            Say?.Invoke("저장 폴더로 옮기는 중");
            await KoharuApp.Close(TimeSpan.FromSeconds(60), ct);
            MoveProject(made.File, it.File);
        }
        catch { await DropMade(made.File); throw; }
        return await OpenKhr(it, ct);
    }

    /// <summary>꺼진 코하루의 프로젝트를 옮긴다. .khr을 맨 나중에 옮겨, 도중에 실패하면 옮긴 자리에 .khr이 생기지 않는다.</summary>
    static void MoveProject(string from, string to)
    {
        var moved = new List<string>();
        try
        {
            foreach (var x in Sidecars.Append(""))
                if (File.Exists(from + x)) { File.Move(from + x, to + x); moved.Add(to + x); }
        }
        catch
        {
            foreach (var f in moved) try { File.Delete(f); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            throw;
        }
    }

    /// <summary>옮기지 못했거나 멈췄을 때, 방금 만든 빈 프로젝트를 projects 폴더에서 치운다. 코하루가 그것을 열어 두었으면 먼저 끈다. 못 치워도 넘어간다.</summary>
    static async Task DropMade(string file)
    {
        try
        {
            if (KoharuApp.IsRunning())
            {
                // 켜지는 도중에 멈췄으면 코하루가 이제 막 만들 참이다. 잠깐 기다려 본다
                bool Held() => OpenFiles.KoharuHeldProjects().Contains(file, StringComparer.OrdinalIgnoreCase);
                for (var until = DateTime.Now.AddSeconds(12); KoharuApp.IsRunning() && !Held(); await Task.Delay(500))
                    if (DateTime.Now > until) return;
                if (KoharuApp.IsRunning()) await KoharuApp.Close(TimeSpan.FromSeconds(20), CancellationToken.None);
            }
            foreach (var x in Sidecars.Append("")) File.Delete(file + x);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException) { }
    }

    /// <summary>코하루를 끄고 이름만 맞춘 빈 zip으로 켜 projects 폴더에 새 프로젝트를 만든다. 쪽 수(늘 0)를 돌려준다.</summary>
    async Task<int> CreateIn(BundleItem it, CancellationToken ct)
    {
        var dir = Path.Combine(DataStore.CacheRoot, "new");
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
        Directory.CreateDirectory(dir);
        var zip = Path.Combine(dir, it.Name + ".zip");
        using (ZipFile.Open(zip, ZipArchiveMode.Create)) { }
        await Restart(zip, ct);
        var p = await WaitOpen(it, ct);
        if (p.Pages > 0) throw new InvalidOperationException("새로 만든 프로젝트에 쪽이 이미 있어 멈췄습니다");
        return 0;
    }

    /// <summary>만든 .khr을 연다. 코하루가 켜져 있고 어느 프로젝트인지 알면 그 창에서 바꿔 열고, 아니면 껐다 켠다. 쪽 수를 돌려준다.</summary>
    async Task<int> OpenKhr(BundleItem it, CancellationToken ct)
    {
        Say?.Invoke("코하루에서 프로젝트 여는 중");
        if (it.Key.Length > 0 && KoharuApp.IsRunning()) KoharuApp.Open(_exe, it.File);
        else await Restart(it.File, ct);
        return (await WaitOpen(it, ct)).Pages;
    }

    async Task Restart(string file, CancellationToken ct)
    {
        if (KoharuApp.IsRunning()) { Say?.Invoke("코하루 끄는 중"); await KoharuApp.Close(TimeSpan.FromSeconds(60), ct); }
        if (!await KoharuApp.EnsureRunning(_exe, _p.K, Say, ct, file: file))
            throw new InvalidOperationException("코하루가 다른 곳에서 먼저 켜졌습니다. 다시 실행하세요");
    }

    /// <summary>코하루에 이 프로젝트가 열리기를 기다린다. 다른 프로젝트가 열려 있으면 끝까지 기다린 뒤 오류.</summary>
    async Task<Koharu.ProjectSummary> WaitOpen(BundleItem it, CancellationToken ct)
    {
        var until = DateTime.Now.AddSeconds(90);
        while (true)
        {
            Koharu.ProjectSummary? p = null;
            try { p = await Koharu.Summary(_p.K, ct); }
            catch (Exception e) when (e is InvalidOperationException or HttpRequestException) { }
            if (p != null)
            {
                if (it.Key.Length > 0) { if (p.Key == it.Key) return p; }
                else
                {
                    // 열쇠를 아직 모르는 새 프로젝트: 코하루가 쥔 파일로 확인한다(못 물으면 빈 목록)
                    var held = OpenFiles.KoharuHeldProjects();
                    if (held.Count == 0 || held.Contains(it.File, StringComparer.OrdinalIgnoreCase)) return p;
                }
            }
            if (DateTime.Now > until) throw new InvalidOperationException("코하루에서 프로젝트가 열리지 않습니다: " + it.Name);
            await Task.Delay(500, ct);
        }
    }
}
