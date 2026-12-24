using System.IO.Compression;
using System.Text.Json.Nodes;

namespace KoharuManager.Core;

/// <summary>
/// 프로젝트의 파일을 차례로 번역한다(사용자 지시 2026-12-24): 파일마다 코하루 프로젝트를 만들고, 쪽을 불러오고, 일괄 번역과 [코하루에 반영]까지 한 뒤 다음 파일로 간다.
/// 코하루의 바깥 명령(MCP)에는 프로젝트 만들기가 없다. 코하루를 끄고 이름만 맞춘 빈 zip을 넘겨 켜면 그 이름의 빈 프로젝트가 열린다
/// (0.128.0: 열린 프로젝트가 없을 때 받은 파일의 이름으로 만들고, 빈 zip이라 쪽은 들어가지 않음). 쪽은 MCP import로 넣어 오류를 답으로 받는다.
/// </summary>
public sealed class Batch
{
    public sealed record Report(int Done, int Failed, List<string> Errors, string? Warning);

    readonly Pipeline _p;
    readonly DataStore _store;
    readonly string _exe;
    /// <summary>파일 하나의 상태가 바뀔 때마다(프로젝트 id).</summary>
    public Action<string>? Changed { get; set; }
    /// <summary>진행 상황 글.</summary>
    public Action<string>? Say { get; set; }

    public Batch(Pipeline p, string koharuExe) { _p = p; _store = p.Store; _exe = koharuExe; }

    /// <summary>코하루를 켜거나 프로젝트를 여는 단계의 실패. 이어서 두 번 나면 배치를 멈춘다.</summary>
    sealed class OpenFailed : InvalidOperationException { public OpenFailed(string m, Exception e) : base(m, e) { } }

    /// <summary>끝나지 않은 파일을 차례로 번역한다. redo면 끝난 파일도 다시 번역한다(고른 것은 지워짐). 다 끝나면 코하루를 끈다.</summary>
    public async Task<Report> Run(string groupId, bool redo, CancellationToken ct)
    {
        _p.CheckModels();
        var todo = Groups.Get(_store, groupId).Items.Where(i => redo || i.State != "done").Select(i => i.Id).ToList();
        if (todo.Count == 0) throw new InvalidOperationException("번역할 파일이 없습니다. 파일을 넣거나 [끝난 파일도 다시 번역]을 켜세요");
        _p.Close();   // 열어 둔 작업은 저장하고 닫는다
        int done = 0, openFails = 0;
        var errors = new List<string>(); string? warning = null;
        try
        {
            for (int n = 0; n < todo.Count; n++)
            {
                var it = Set(groupId, todo[n], i => { i.State = "running"; i.Error = ""; });
                _p.Prefix = $"[{n + 1}/{todo.Count}] {it.Name} · ";
                try
                {
                    ct.ThrowIfCancellationRequested();
                    await OpenItem(it, change => Set(groupId, it.Id, change), false, ct);
                    openFails = 0;
                    await _p.EnsureSame(ct);
                    var stamp = Groups.Stamp(Groups.Get(_store, groupId));
                    if (await _p.StartAll(redo, ct) is { } w) errors.Add($"{it.Name}: {w}");
                    if (Groups.Get(_store, groupId).CollectNames) Groups.AddNames(_store, groupId, _p.LastNames());
                    await _p.EnsureSame(ct);
                    await _p.Apply(ct);
                    _p.Close();
                    Set(groupId, it.Id, i => { i.State = "done"; i.DoneAt = DateTime.Now.ToString("s"); i.Stamp = stamp; });
                    done++;
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    _p.Close(); Set(groupId, it.Id, i => i.State = "stopped");
                    throw;
                }
                catch (Exception e)
                {
                    _p.Close(); Set(groupId, it.Id, i => { i.State = "failed"; i.Error = e.Message; });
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

    /// <summary>
    /// 프로젝트 없이 파일 하나만 번역한다(사용자 지시 2026-12-24): 코하루에 작업을 만들고 일괄 번역까지 한다. 고르기는 사용자가 하므로 반영하거나 코하루를 끄지 않는다.
    /// 같은 이름의 작업이 이미 있으면 쪽을 더하거나 번역하지 않고 그 작업을 열기만 한다(Existed).
    /// </summary>
    public async Task<(Koharu.ProjectSummary P, bool Existed, string? Warning)> RunOne(string path, CancellationToken ct)
    {
        _p.CheckModels();
        var it = Groups.Expand(new[] { path }).FirstOrDefault() ?? throw new InvalidOperationException("번역할 수 있는 파일이 아닙니다: " + path);
        _p.Close();
        _p.Prefix = it.Name + " · ";
        try
        {
            if (await OpenItem(it, change => { change(it); return it; }, true, ct)) return (_p.Project!, true, null);
            await _p.EnsureSame(ct);
            var warn = await _p.StartAll(false, ct);
            return (await Koharu.Summary(_p.K, ct), false, warn);
        }
        catch { _p.Close(); throw; }
        finally { _p.Prefix = ""; }
    }

    /// <summary>이미 만든 작업 하나를 코하루에서 열고 매니저에 연결한다.</summary>
    public async Task<Koharu.ProjectSummary> OpenWork(string groupId, string itemId, CancellationToken ct)
    {
        var it = Groups.Get(_store, groupId).Items.FirstOrDefault(i => i.Id == itemId) ?? throw new InvalidOperationException("프로젝트에 없는 파일입니다");
        if (it.Key.Length == 0) throw new InvalidOperationException("아직 번역하지 않은 파일입니다. [배치 실행]을 먼저 하세요");
        if (!File.Exists(it.File)) throw new InvalidOperationException("코하루에서 이 작업이 삭제되었거나 이름이 바뀌었습니다: " + it.Name);
        _p.Close();
        await OpenKhr(it, ct);
        return await _p.Connect(ct);
    }

    WorkItem Set(string groupId, string itemId, Action<WorkItem> change)
    {
        var it = Groups.EditItem(_store, groupId, itemId, change);
        Changed?.Invoke(groupId);
        return it;
    }

    /// <summary>
    /// 파일의 코하루 프로젝트를 열고(없으면 만들고) 쪽이 없으면 불러온 뒤 매니저에 연결한다. set은 파일 정보를 고쳐 저장한다.
    /// 이 파일의 것이 아닌 같은 이름의 작업이 있으면 오류, openSame이면 그것을 연다. 그렇게 연 작업에 쪽이 있었으면 true.
    /// </summary>
    async Task<bool> OpenItem(WorkItem it, Func<Action<WorkItem>, WorkItem> set, bool openSame, CancellationToken ct)
    {
        int pages; bool same = false;
        if (it.File.Length > 0 && File.Exists(it.File)) pages = await Guard(() => OpenKhr(it, ct));
        else
        {
            if (!File.Exists(it.Source) && !Directory.Exists(it.Source)) throw new InvalidOperationException("원본을 찾지 못했습니다: " + it.Source);
            var khr = Path.Combine(_p.ProjectsDir, it.Name + ".khr");
            // 여기 덧붙이면 남의 작업에 쪽이 두 벌 들어간다
            same = File.Exists(khr);
            if (same && !openSame) throw new InvalidOperationException("코하루에 같은 이름의 작업이 이미 있어 건너뛰었습니다");
            it = set(i => { i.File = khr; i.Key = ""; i.Pages = 0; });
            pages = await Guard(() => same ? OpenKhr(it, ct) : Create(it, ct));
        }
        if (pages == 0)
        {
            Say?.Invoke("쪽 불러오는 중");
            var paths = new JsonArray(Groups.ImportPaths(it).Select(p => (JsonNode)p).ToArray());
            await _p.K.CallText("import", new JsonObject { ["paths"] = paths }, 1800, ct);
        }
        var s = await _p.Connect(ct);
        set(i => { i.Key = s.Key; i.Pages = s.Pages; });
        return same && pages > 0;
    }

    static async Task<T> Guard<T>(Func<Task<T>> open)
    {
        try { return await open(); }
        catch (Exception e) when (e is not OperationCanceledException) { throw new OpenFailed(e.Message, e); }
    }

    /// <summary>코하루를 끄고 이름만 맞춘 빈 zip으로 켜 새 프로젝트를 만든다. 쪽 수(늘 0)를 돌려준다.</summary>
    async Task<int> Create(WorkItem it, CancellationToken ct)
    {
        var dir = Path.Combine(DataStore.CacheRoot, "new");
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
        Directory.CreateDirectory(dir);
        var zip = Path.Combine(dir, it.Name + ".zip");
        using (ZipFile.Open(zip, ZipArchiveMode.Create)) { }
        await Restart(zip, ct);
        var p = await WaitOpen(it, ct);
        if (p.Pages > 0) throw new InvalidOperationException("새로 만든 작업에 쪽이 이미 있어 멈췄습니다");
        return 0;
    }

    /// <summary>만든 .khr을 연다. 코하루가 켜져 있고 어느 작업인지 알면 그 창에서 바꿔 열고, 아니면 껐다 켠다. 쪽 수를 돌려준다.</summary>
    async Task<int> OpenKhr(WorkItem it, CancellationToken ct)
    {
        Say?.Invoke("코하루에서 작업 여는 중");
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

    /// <summary>코하루에 이 작업이 열리기를 기다린다. 다른 프로젝트가 열려 있으면 끝까지 기다린 뒤 오류.</summary>
    async Task<Koharu.ProjectSummary> WaitOpen(WorkItem it, CancellationToken ct)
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
                    // 열쇠를 아직 모르는 새 작업: 코하루가 쥔 파일로 확인한다(못 물으면 빈 목록)
                    var held = OpenFiles.KoharuHeldProjects();
                    if (held.Count == 0 || held.Contains(it.File, StringComparer.OrdinalIgnoreCase)) return p;
                }
            }
            if (DateTime.Now > until) throw new InvalidOperationException("코하루에서 작업이 열리지 않습니다: " + it.Name);
            await Task.Delay(500, ct);
        }
    }
}
