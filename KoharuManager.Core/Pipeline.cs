using System.Diagnostics;
using System.Text.Json.Nodes;

namespace KoharuManager.Core;

/// <summary>준비(읽기·OCR·그림·번역), 쪽 미리 보기, 반영, 내보내기를 묶는다.</summary>
public sealed class Pipeline
{
    public Settings S { get; }
    public KoharuClient K { get; }
    public Session? Session { get; private set; }
    public Koharu.ProjectSummary? Project { get; private set; }

    /// <summary>진행 알림(단계 이름, 내용).</summary>
    public event Action<string, string>? Progress;
    void Say(string stage, string msg) => Progress?.Invoke(stage, Prefix + msg);
    /// <summary>진행 알림 앞에 붙일 글(배치 실행의 몇 번째 파일인지).</summary>
    public string Prefix { get; set; } = "";

    /// <summary>설정과 프로젝트별 작업을 둔 데이터 파일.</summary>
    public DataStore Store { get; }
    /// <summary>Koharu의 projects 폴더(.khr 파일들). 열린 프로젝트 파일 이름을 찾는 데 쓴다.</summary>
    public string ProjectsDir { get; set; } = "";
    /// <summary>지금 연 프로젝트의 기록(이름·파일).</summary>
    public ProjectRecord? Record { get; private set; }
    /// <summary>
    /// 당근 글꼴 판단기의 캐시 폴더(판단기가 꺼내 쓰는 라이브러리 사본, 지워도 다시 만든다).
    /// 판단기가 이 아래 긴 이름의 파일을 만들므로 짧은 경로여야 한다(길면 윈도 경로 한도 260자를 넘어 판단기가 멈춤).
    /// </summary>
    public string CarrotCache { get; set; } = Path.Combine(DataStore.CacheRoot, "carrot");

    public Pipeline(Settings s, DataStore store) { S = s; Store = store; K = new KoharuClient(s.KoharuMcpUrl); }

    /// <summary>Koharu에 지금 열린 프로젝트: 요약과 이름·파일. 연결이 끊겼으면(Koharu를 다시 켬) 다시 잇는다.</summary>
    public async Task<(Koharu.ProjectSummary P, ProjectRecord Rec)> Peek(CancellationToken ct = default)
    {
        await K.Init(ct);
        Koharu.ProjectSummary p;
        try { p = await Koharu.Summary(K, ct); }
        catch (InvalidOperationException e) when (e.Message.Contains("no project is open")) { throw new NoProjectException(); }
        if (p.Pages == 0) throw new NoProjectException();
        return (p, RecordFor(p));
    }

    /// <summary>프로젝트 기록: 데이터 파일에 있던 것에 지금 찾은 파일·이름을 덮는다.</summary>
    ProjectRecord RecordFor(Koharu.ProjectSummary p)
    {
        var rec = Store.Project(p.Key) ?? new ProjectRecord { Key = p.Key };
        rec.KoharuId = p.Id.Length > 0 ? p.Id : rec.KoharuId;
        rec.Pages = p.Pages;
        // Koharu가 쥔 .khr을 윈도에 묻는다(프로젝트가 어느 폴더에 있든). 여럿이면 이 프로젝트 id가 든 것.
        // 못 물으면 Koharu projects 폴더에서 id로 찾고, 그래도 없으면 예전에 알던 파일.
        var held = OpenFiles.KoharuHeldProjects();
        var file = held.Count == 1 ? held[0]
            : held.FirstOrDefault(h => FindProjectFile(Path.GetDirectoryName(h)!, rec.KoharuId) is { } f && string.Equals(f, h, StringComparison.OrdinalIgnoreCase))
              ?? FindProjectFile(ProjectsDir, rec.KoharuId) ?? (System.IO.File.Exists(rec.File) ? rec.File : null);
        if (file != null) { rec.File = file; rec.Name = Path.GetFileNameWithoutExtension(file); }
        if (rec.Name.Length == 0) rec.Name = "프로젝트 " + (p.Key.Length > 8 ? p.Key[..8] : p.Key);
        return rec;
    }

    /// <summary>
    /// 지금 Koharu에 열린 프로젝트를 연다. 앞서 연 프로젝트가 있으면 그 작업을 데이터 파일에 저장한 뒤 바꾼다.
    /// 쪽 그림 사본이 없으면(임시 폴더가 비워졌거나 처음 옮겨 온 작업) Koharu에서 다시 받는다.
    /// </summary>
    public async Task<Koharu.ProjectSummary> Connect(CancellationToken ct = default)
    {
        var (p, rec) = await Peek(ct);
        if (Session != null) { Session.Flush(); Say("read", $"「{Record?.Name}」 작업을 저장했습니다"); }
        Session = null; Record = null; Project = null;
        Project = p;
        Session = Session.TryLoad(Store, p.Key) ?? new Session(Store, p.Key);
        Record = rec;
        rec.Saved = DateTime.Now.ToString("s");
        Store.PutProject(rec);
        Session.Flush();
        await EnsureImages(ct);
        return p;
    }

    /// <summary>프로젝트 닫기: 작업을 데이터 파일에 저장하고 연 프로젝트가 없는 상태로 돌아간다. Koharu는 건드리지 않는다. 닫은 프로젝트 이름.</summary>
    public string Close()
    {
        var name = Record?.Name ?? "";
        Session?.Flush();
        Session = null; Record = null; Project = null; _fresh = null;
        return name;
    }

    /// <summary>세션에 있는 쪽 그림 사본이 없으면 Koharu에서 원본 그림을 다시 받는다.</summary>
    async Task EnsureImages(CancellationToken ct)
    {
        var d = Need.Data;
        var miss = d.Pages.Where(pg => !string.IsNullOrEmpty(pg.Image) && !System.IO.File.Exists(Path.Combine(Need.PagesDir, pg.Image))).ToList();
        for (int i = 0; i < miss.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var (img, _) = await K.View(miss[i].Id, true, null, ct);
            await System.IO.File.WriteAllBytesAsync(Path.Combine(Need.PagesDir, miss[i].Image), img, ct);
            Say("read", $"쪽 그림 받기 {i + 1}/{miss.Count}");
        }
    }

    /// <summary>
    /// Koharu를 건드리기 전에: 지금 Koharu에 열린 프로젝트가 Koharu Manager에서 연 프로젝트와 같은지 본다.
    /// 다르면 아무것도 하지 않고 멈춘다(다른 프로젝트에 써 넣지 않게).
    /// </summary>
    public async Task EnsureSame(CancellationToken ct)
    {
        var mine = Need.Key;
        Koharu.ProjectSummary p;
        try { p = await Koharu.Summary(K, ct); }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            try { await K.Init(ct); p = await Koharu.Summary(K, ct); }   // Koharu를 다시 켜 연결 번호가 바뀐 경우
            catch (Exception e2) when (e2 is not OperationCanceledException)
            { throw new InvalidOperationException("Koharu에 연결할 수 없습니다. 코하루를 켜고 프로젝트를 연 뒤 다시 하세요. (" + e2.Message + ")"); }
        }
        if (p.Key == mine) return;
        var other = p.Pages == 0 ? "열린 프로젝트 없음" : $"「{RecordFor(p).Name}」";
        throw new InvalidOperationException($"코하루에 다른 프로젝트({other})가 열려 있어 멈췄습니다. "
            + $"Koharu에서 「{Record?.Name}」을 다시 열거나, [프로젝트 닫기]를 누른 뒤 [코하루 연결]을 눌러 바꾸세요.");
    }

    Session Need => Session ?? throw new InvalidOperationException("먼저 프로젝트를 열어야 함");

    /// <summary>Koharu 없이 데이터 파일의 작업만 연다(점검용).</summary>
    public void OpenSession(string key) => Session = Session.TryLoad(Store, key) ?? throw new InvalidOperationException("데이터 파일에 없는 프로젝트: " + key);

    /// <summary>글자 찾기와 OCR을 프로젝트 전체에 돌린다(이미 있던 블록은 바뀐다).</summary>
    public async Task RunOcr(CancellationToken ct)
    {
        Say("ocr", "글자 찾기·OCR 시작");
        await K.RunAndWait("project", new[] { "detect", "recognize" }, p => Say("ocr", $"글자 찾기·OCR {p}"), ct);
        Project = await Koharu.Summary(K, ct);
        Say("ocr", "글자 찾기·OCR 끝");
    }

    /// <summary>쪽·블록·원문을 읽고 원본 그림을 받는다. 번역 전 상태로 세션을 새로 만든다.</summary>
    public async Task ReadBlocks(CancellationToken ct)
    {
        var p = Project ?? throw new InvalidOperationException("프로젝트를 먼저 열어야 함");
        var data = new SessionData { ProjectKey = p.Key, Created = DateTime.Now.ToString("s"), Models = S.Models.Select(m => m.Name).ToList(), Stage = "ocr" };
        for (int i = 0; i < p.PageList.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var (page, blocks) = await Koharu.ReadPage(K, i, p.PageList[i].id, ct);
            var (img, mime) = await K.View(page.Id, true, null, ct);
            page.Image = $"{i:D4}" + (mime.Contains("jpeg") ? ".jpg" : mime.Contains("webp") ? ".webp" : ".png");
            await File.WriteAllBytesAsync(Path.Combine(Need.PagesDir, page.Image), img, ct);
            data.Pages.Add(page);
            data.Blocks.AddRange(blocks);
            Say("read", $"쪽 읽기 {i + 1}/{p.PageList.Count}");
        }
        // 처음 읽은 Koharu 번역을 기준으로 남긴다: 이 뒤에 Koharu에서 고친 글을 알아본다
        foreach (var b in data.Blocks.Where(b => !string.IsNullOrWhiteSpace(b.Original))) data.Written[b.Id] = new WrittenText { Text = b.Original, Dir = DirOf(b) };
        Need.Reset(data);
    }

    static string DirOf(BlockInfo b) => Str(b.Look?["direction"]) ?? "";

    /// <summary>
    /// 일괄 번역: Koharu 프로젝트에 블록이 없으면 글자 찾기·OCR, 세션에 원문이 없으면 쪽·원문 읽기,
    /// 그다음 번역이 없는 블록을 번역한다. all이면 모든 블록을 다시 번역한다(고른 것은 지워짐).
    /// </summary>
    public async Task<string?> StartAll(bool all, CancellationToken ct)
    {
        await ReadSource(ct);
        CheckModels();   // 모델이 없으면 글자 지우기를 기다리게 하지 않고 바로 알린다
        var warn = await CleanBeforeTranslate(ct);
        await TranslateAll(all, ct);
        return warn;
    }

    /// <summary>원문까지만 준비한다: Koharu 프로젝트에 블록이 없으면 글자 찾기·OCR, 세션에 원문이 없으면 쪽·원문 읽기. 이미 읽은 것은 그대로 둔다.</summary>
    public async Task ReadSource(CancellationToken ct)
    {
        Project = await Koharu.Summary(K, ct);   // 연결한 뒤 Koharu에서 OCR을 했을 수 있으니 다시 센다
        if (Project.Blocks == 0)
        {
            await RunOcr(ct);
            if (Project!.Blocks == 0) throw new InvalidOperationException("글자 찾기·OCR 뒤에도 블록이 없음");
        }
        if (Need.Data.Pages.Count == 0) await ReadBlocks(ct);
    }

    /// <summary>
    /// 번역하기 전에 Koharu에서 원문 글자를 지워 둔다(사용자 지시 2026-12-23): 번역이 끝나고 [번역본]을 누르면 처음부터 글자가 지워진 그림이 보인다.
    /// 번역 서버를 띄우기 전에 하므로 메모리를 나눠 쓰지 않는다. 지우기에 실패해도 번역은 이어 가고, 남은 블록은 번역본 보기나 [코하루에 반영] 때 다시 지운다. 알릴 글, 없으면 null.
    /// </summary>
    async Task<string?> CleanBeforeTranslate(CancellationToken ct)
    {
        try
        {
            await CleanMissing(Need.Data.Blocks.ToDictionary(b => b.Id), "clean", ct);
            return null;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            var m = "글자 지우기를 못 했습니다(번역본 보기나 [코하루에 반영] 때 다시 합니다): " + e.Message;
            Say("clean", m);
            return m;
        }
    }

    /// <summary>모델에 번역시킬 블록(빠진 블록·번역 안 하는 쪽 제외), 순서대로. 문장 기호만 있는 블록은 넣었어도 모델에 묻지 않는다(Session.FillMarks).</summary>
    List<BlockInfo> Todo() => Need.Data.Blocks.Where(b => !b.IsMarks && !Need.Skipped(b) && !Need.PageSkipped(b.Page)).ToList();

    /// <summary>모델 구성이 바뀌었거나 아직 번역 전이면 전부 다시 번역해야 한다.</summary>
    bool MustFull()
    {
        var d = Need.Data;
        return d.Stage != "translated" || !d.Models.SequenceEqual(S.Models.Select(m => m.Name));
    }

    /// <summary>후보가 없는(또는 모두 빈) 블록의 번호(todo 기준).</summary>
    HashSet<int> Missing(List<BlockInfo> todo)
    {
        var d = Need.Data; int n = S.Models.Count;
        return Enumerable.Range(0, todo.Count).Where(i =>
            !d.Candidates.TryGetValue(todo[i].Id, out var c) || c.Count != n || c.All(string.IsNullOrWhiteSpace)).ToHashSet();
    }

    /// <summary>일괄 번역 전 확인용: 번역됐는지, 새로 번역할 블록 수, 전부 다시 해야 하는지, 지워질 고른 것 수.</summary>
    public (bool translated, int need, bool full, int choices) Pending()
    {
        var d = Need.Data;
        if (d.Pages.Count == 0) return (false, 0, true, 0);
        var todo = Todo();
        bool full = MustFull();
        return (d.Stage == "translated", full ? todo.Count : Missing(todo).Count, full, d.Choices.Count);
    }

    /// <summary>
    /// 코하루에서 읽어오기 결과(아직 바꾸지 않음). Changed·Added·Removed: 원문이 바뀐·새·없어진 블록. Lost: 원문이 바뀌거나 없어져 지워질 고른 것.
    /// Texts: 묻지 않고 가져올 번역문. Dirs: 쓰기 방향. Boxes: 상자나 번역 틀을 옮긴 블록. Asks: 어느 쪽을 쓸지 물을 번역문.
    /// </summary>
    public sealed record RefreshInfo(int Changed, int Added, int Removed, int Lost, int Texts, int Dirs, int Boxes, List<EditAsk> Asks)
    {
        public bool Any => Changed + Added + Removed + Texts + Dirs + Boxes + Asks.Count > 0;
    }

    sealed class Fresh
    {
        public List<BlockInfo> Blocks = new();
        /// <summary>사용자가 Koharu에서 바꾼 번역 틀(쪽 좌표 경로, 상자로 바꿨으면 빈 글).</summary>
        public Dictionary<string, string> Frames = new();
        public HashSet<string> Drop = new();
        public Dictionary<string, string> Texts = new();
        public Dictionary<string, string> Dirs = new();
        public List<EditAsk> Asks = new();
    }
    Fresh? _fresh;

    /// <summary>Koharu의 지금 상태를 다시 읽어 세션과 비교만 한다(아직 바꾸지 않음). 쪽 그림은 그대로.</summary>
    public async Task<RefreshInfo> ReadFresh(CancellationToken ct)
    {
        var d = Need.Data;
        var fresh = new List<BlockInfo>();
        var frames = new Dictionary<string, string>();
        foreach (var page in d.Pages)
        {
            ct.ThrowIfCancellationRequested();
            var (_, blocks) = await Koharu.ReadPage(K, page.Index, page.Id, ct);
            fresh.AddRange(blocks);
            // 식자 계산은 한 번 받은 번역 틀을 세션에 두고 쓰므로, Koharu에서 틀을 옮기거나 바꿨는지 따로 본다
            foreach (var b in blocks.Where(b => b.Look?["frame"]?["box"] is JsonObject && d.Shapes.ContainsKey(b.Id) && !OurBox(b))) frames[b.Id] = "";   // 경로 틀을 상자로 바꾸거나 세로 글 상자를 옮김
            foreach (var b in blocks.Where(b => b.Look?["frame"]?["path"] is JsonObject && d.Shapes.ContainsKey(b.Id)))
            {
                var p = await Koharu.FramePath(K, b.Id, ct);
                if (p.Length == 0) continue;
                if (OurSx(b.Look?["transform"]) is var (s, c) && s != 1) p = Typeset.MapPathX(p, s, c) ?? p;   // 장평을 먹인 틀은 쪽 좌표로
                if (!SameShape(p, d.Shapes[b.Id])) frames[b.Id] = p;
            }
            Say("read", $"Koharu 다시 읽기 {page.Index + 1}/{d.Pages.Count}");
        }
        return UseFresh(fresh, frames);
    }

    /// <summary>두 경로가 같은 모양인지. 장평을 먹였다 풀 때의 반올림(1px 안쪽)은 같은 것으로 본다.</summary>
    static bool SameShape(string a, string b)
    {
        if (a == b) return true;
        var p = Typeset.PathPolygon(a); var q = Typeset.PathPolygon(b);
        return p != null && q != null && p.Count == q.Count && p.Zip(q).All(x => Math.Abs(x.First.Item1 - x.Second.Item1) <= 1 && Math.Abs(x.First.Item2 - x.Second.Item2) <= 1);
    }

    /// <summary>지금 번역 틀이 세로 글을 놓으려고 매니저가 보낸 상자 그대로인지. 그러면 식자 계산은 상자 대신 말풍선 모양(Shapes)을 쓴다.</summary>
    bool OurBox(BlockInfo b) => b.Look?["frame"]?["box"]?["bounds"] is JsonObject r && Need.Data.Shapes.ContainsKey(b.Id)
        && Need.Data.VerticalBoxes.TryGetValue(b.Id, out var sent) && sent.Any(x => SameBox(x, ToBox(r)));

    static Box ToBox(JsonNode r) => new() { X = Num(r["x"]), Y = Num(r["y"]), W = Num(r["width"]), H = Num(r["height"]) };

    static bool SameBox(Box? a, Box? b) => a == null || b == null ? a == b
        : Math.Abs(a.X - b.X) < 1 && Math.Abs(a.Y - b.Y) < 1 && Math.Abs(a.W - b.W) < 1 && Math.Abs(a.H - b.H) < 1;

    /// <summary>사용자가 Koharu에서 고친 번역문(식자 줄바꿈을 걷어 낸 것). 고치지 않았거나, 매니저에서 고른 글과 같으면 null.</summary>
    static string? EditedText(BlockInfo now, WrittenText w, string mine)
    {
        if (!now.Visible || !KoharuEdits.Edited(now.Original, w)) return null;
        var got = KoharuEdits.Unwrap(now.Original, w.Text, w.Base);
        return got == mine || (KoharuEdits.SameWords(got, mine) && !got.Contains('\n')) ? null : got;
    }

    /// <summary>사용자가 Koharu에서 바꾼 쓰기 방향. 바꾸지 않았거나 매니저에서도 그 방향으로 정했으면 null.</summary>
    string? EditedDir(BlockInfo now, WrittenText w)
    {
        var dir = DirOf(now);
        bool changed = now.Visible && w.Dir.Length > 0 && (dir is "horizontal" or "vertical") && dir != w.Dir;
        return changed && Need.Data.Directions.GetValueOrDefault(now.Id) != dir ? dir : null;
    }

    /// <summary>다시 읽은 블록 목록을 받아 두고 비교 결과를 낸다(ApplyFresh 전).</summary>
    public RefreshInfo UseFresh(List<BlockInfo> blocks, Dictionary<string, string>? frames = null)
    {
        var d = Need.Data;
        var f = _fresh = new Fresh { Blocks = blocks, Frames = frames ?? new() };
        var old = d.Blocks.ToDictionary(b => b.Id);
        var ids = blocks.Select(b => b.Id).ToHashSet();
        var changed = blocks.Where(b => old.TryGetValue(b.Id, out var o) && o.Source != b.Source).Select(b => b.Id).ToHashSet();
        int added = blocks.Count(b => !old.ContainsKey(b.Id));
        f.Drop = changed.Concat(old.Keys.Where(id => !ids.Contains(id))).ToHashSet();
        int boxes = 0;
        foreach (var b in blocks)
        {
            old.TryGetValue(b.Id, out var o);
            if (o != null && (!SameBox(o.Box, b.Box) || f.Frames.ContainsKey(b.Id))) boxes++;
            if (Need.PageSkipped(b.Page) || string.IsNullOrWhiteSpace(b.Original)) continue;   // 번역 안 하는 쪽은 Koharu 것을 그대로 둔다
            string mine = Need.Selected(b.Id);
            if (!d.Written.TryGetValue(b.Id, out var w))
            {
                // 써 넣은 기록이 없는 블록(이 기능이 없던 때의 작업, Koharu에서 새로 만든 블록): 아는 글이 아니면 묻는다
                if (o != null && Need.Skipped(b)) continue;
                var known = (d.Candidates.GetValueOrDefault(b.Id) ?? new()).Append(mine).Append(o?.Original ?? "");
                if (known.Any(k => KoharuEdits.SameWords(k, b.Original))) continue;
                var text = o == null ? b.Original : KoharuEdits.Unwrap(b.Original, null, mine);
                bool custom = d.Choices.TryGetValue(b.Id, out var c) && c.Custom != null;
                f.Asks.Add(new EditAsk(b.Id, b.Page, b.No, b.Source, text, mine, o == null ? "new" : "unknown", o != null && !custom));
                continue;
            }
            if (EditedDir(b, w) is { } dir) f.Dirs[b.Id] = dir;
            if (EditedText(b, w, mine) is not { } got) continue;
            if (mine == w.Base || changed.Contains(b.Id)) f.Texts[b.Id] = got;   // 원문이 바뀐 블록의 매니저 글은 어차피 지워진다
            else f.Asks.Add(new EditAsk(b.Id, b.Page, b.No, b.Source, got, mine, "both", true));
        }
        int lost = d.Choices.Keys.Count(f.Drop.Contains);
        return new RefreshInfo(changed.Count, added, f.Drop.Count - changed.Count, lost, f.Texts.Count, f.Dirs.Count, boxes, f.Asks);
    }

    /// <summary>
    /// 다시 읽은 것을 세션에 넣는다. 원문이 그대로인 블록의 후보·고른 것·직접 고친 글은 남기고, 원문이 바뀌었거나 없어진 블록의 것만 지운다.
    /// useKoharu: 물어본 블록(Asks) 가운데 Koharu 글을 쓸 것. 나머지는 매니저 글을 두고, 다음 반영 때 Koharu에 써 넣는다. 지운 블록 수.
    /// </summary>
    public int ApplyFresh(IReadOnlyCollection<string>? useKoharu = null)
    {
        var f = _fresh ?? throw new InvalidOperationException("다시 읽은 것이 없음");
        _fresh = null;
        var d = Need.Data;
        d.Blocks = f.Blocks;
        foreach (var id in f.Drop) { d.Candidates.Remove(id); d.Choices.Remove(id); if (d.Directions.ContainsKey(id)) Need.SetDirection(id, null); }
        var texts = new Dictionary<string, string>(f.Texts);
        foreach (var a in f.Asks.Where(a => useKoharu?.Contains(a.Id) == true)) texts[a.Id] = a.Koharu;
        foreach (var (id, text) in texts)
        {
            int same = d.Candidates.TryGetValue(id, out var c) ? c.IndexOf(text) : -1;   // 후보와 같은 글이면 그 후보를 고른다
            int pick = d.Choices.TryGetValue(id, out var ch) ? ch.Pick : 0;
            Need.SetChoice(id, same >= 0 ? same : pick, same >= 0 ? null : text);
        }
        foreach (var (id, dir) in f.Dirs) Need.SetDirection(id, dir);
        foreach (var (id, p) in f.Frames) { d.VerticalBoxes.Remove(id); if (p.Length == 0) d.Shapes.Remove(id); else d.Shapes[id] = p; if (!d.KoharuFrames.Contains(id)) d.KoharuFrames.Add(id); }
        var live = f.Blocks.Select(b => b.Id).ToHashSet();
        foreach (var id in d.Written.Keys.Where(id => !live.Contains(id)).ToList()) d.Written.Remove(id);
        d.KoharuFrames.RemoveAll(id => !live.Contains(id));
        foreach (var id in d.VerticalBoxes.Keys.Where(id => !live.Contains(id)).ToList()) d.VerticalBoxes.Remove(id);
        // 지금 Koharu 글을 새 기준으로 남긴다: 다음에는 이 뒤에 고친 것만 가져온다
        foreach (var b in f.Blocks)
            if (!string.IsNullOrWhiteSpace(b.Original)) d.Written[b.Id] = new WrittenText { Text = b.Original, Base = Need.Selected(b.Id), Dir = DirOf(b) };
        if (f.Drop.Count + texts.Count > 0) Need.ClearUndo();   // 지운 블록이나 가져온 글을 덮는 되돌리기를 막는다
        Need.Save();
        return f.Drop.Count;
    }

    public void DropFresh() => _fresh = null;

    /// <summary>
    /// Koharu가 못 찾은 글자: 사용자가 그린 상자(쪽 픽셀)로 블록을 만들고, 원문을 주지 않았으면 그 블록만 OCR 한다.
    /// 상자 가운데를 품은 빈 말풍선이 있으면 그 안에, 없으면 쪽 맨 위에 넣는다. 세션에도 넣어 번역할 수 있게 한다.
    /// </summary>
    public async Task<BlockInfo> AddBlock(int pageIndex, Box box, bool vertical, string? text, CancellationToken ct)
    {
        var d = Need.Data;
        var page = d.Pages[pageIndex];
        var pg = await K.CallJson("get_page", new JsonObject { ["page"] = page.Id }, 60, ct);
        var layers = pg["layers"] as JsonArray ?? new JsonArray();
        double cx = box.X + box.W / 2, cy = box.Y + box.H / 2;
        static int Blocks(JsonNode? l) => l?["children"] is JsonArray c ? c.Sum(x => (x?["kind"]?.GetValue<string>() == "block" ? 1 : 0) + Blocks(x)) : 0;
        static double Num(JsonNode? n) => n is JsonValue v ? (v.TryGetValue<double>(out var x) ? x : v.TryGetValue<int>(out var i) ? i : 0) : 0;
        JsonNode? balloon = null;
        void Find(JsonNode? l)
        {
            if (l == null || balloon != null) return;
            if (l["kind"]?.GetValue<string>() == "balloon" && l["bounds"] is JsonObject b && Blocks(l) == 0
                && cx >= Num(b["x"]) && cx <= Num(b["x"]) + Num(b["width"]) && cy >= Num(b["y"]) && cy <= Num(b["y"]) + Num(b["height"]))
            { balloon = l; return; }
            if (l["children"] is JsonArray ch) foreach (var c in ch) Find(c);
        }
        foreach (var l in layers) Find(l);
        var source = new JsonObject
        {
            ["content"] = text ?? "",
            ["frame"] = new JsonObject { ["box"] = new JsonObject { ["bounds"] = new JsonObject {
                ["x"] = Math.Round(box.X), ["y"] = Math.Round(box.Y), ["width"] = Math.Round(box.W), ["height"] = Math.Round(box.H) } } },
            ["direction"] = vertical ? "vertical" : "horizontal",
        };
        var op = new JsonObject
        {
            ["op"] = "add_layer", ["id"] = "$new", ["page"] = page.Id,
            ["index"] = balloon != null ? (balloon["children"] as JsonArray)?.Count ?? 0 : layers.Count,
            ["layer"] = new JsonObject { ["kind"] = "block", ["role"] = "text", ["source"] = source },
        };
        if (balloon != null) op["parent"] = balloon["id"]!.GetValue<string>();
        Say("addblock", "Koharu에 블록 만드는 중");
        var ans = await K.CallJson("edit", new JsonObject { ["label"] = "Koharu Manager: 글자 블록 추가", ["ops"] = new JsonArray(op) }, 60, ct);
        var id = (ans["created"] as JsonArray)?.FirstOrDefault(c => c?["label"]?.GetValue<string>() == "new")?["id"]?.GetValue<string>()
            ?? throw new InvalidOperationException("Koharu가 만든 블록 ID를 주지 않음: " + ans.ToJsonString());
        d.Added[id] = new Box { X = box.X, Y = box.Y, W = box.W, H = box.H };
        d.SkipOverride[id] = false;   // 손으로 넣은 블록은 효과음 꼴이어도 번역한다
        Need.Save();
        if (string.IsNullOrWhiteSpace(text))
            await K.RunAndWait(new JsonObject { ["blocks"] = new JsonArray((JsonNode)id) }, new[] { "recognize" }, p => Say("addblock", "OCR " + p), ct);
        // 그 쪽을 다시 읽어 새 블록만 읽는 순서 자리에 끼운다(다른 블록은 세션 것을 그대로 둔다)
        var (_, fresh) = await Koharu.ReadPage(K, pageIndex, page.Id, ct);
        int at = fresh.FindIndex(f => f.Id == id);
        var nb = at >= 0 ? fresh[at] : throw new InvalidOperationException("만든 블록을 다시 읽지 못함");
        var known = d.Blocks.Where(b => b.Page == pageIndex).Select(b => b.Id).ToHashSet();
        var prev = fresh.Take(at).LastOrDefault(f => known.Contains(f.Id));
        int pos = prev != null ? d.Blocks.FindIndex(b => b.Id == prev.Id) + 1
            : d.Blocks.FindIndex(b => b.Page >= pageIndex) is var p0 && p0 >= 0 ? p0 : d.Blocks.Count;
        d.Blocks.Insert(pos, nb);
        Renumber(pageIndex);
        Need.Save();
        Say("addblock", nb.Source.Length > 0 ? "블록 추가: " + nb.Source : "블록 추가: OCR이 글자를 읽지 못함");
        return nb;
    }

    /// <summary>다시 스캔 결과: 찾은 블록, 넣은 블록, 기존 블록과 겹쳐 뺀 블록, 이번 스캔에서 안 잡힌 기존 블록, 알림(되돌리기 실패 등).</summary>
    public sealed record RescanResult(int Found, int Added, int Overlap, int Missed, List<string> AddedIds, string? Warning = null);

    /// <summary>
    /// 다시 스캔(2026-12-17 사용자 요청, 같은 날 "설정 직접 조작"으로 바꿈): Koharu 감지기 임곗값을 바꿔 글자를 다시 찾고,
    /// 기존 블록과 겹치지 않는 새 블록만 넣는다. Koharu는 끄지 않는다.
    /// ① 프로젝트 파일 사본에서 고른 쪽의 원본 그림을 꺼내고, ② Koharu 설정 화면을 대신 조작해 임곗값을 바꾸고(KoharuUi),
    /// ③ 원본 그림을 임시 쪽으로 넣어 감지·OCR 한 뒤 블록을 읽고 임시 쪽을 지운다. 감지를 원래 쪽에 돌리면 그 쪽 블록을
    /// 통째로 새로 만들어(손으로 넣은 블록·고른 번역이 사라짐) 임시 쪽을 쓴다. ④ 임곗값을 원래대로 되돌린다(실패·멈춤 때도).
    /// 겹치지 않는 블록은 [글자 블록 추가]와 같은 길로 넣는다. 원래 쪽의 기존 블록과 작업은 건드리지 않는다.
    /// </summary>
    public async Task<RescanResult> Rescan(double threshold, List<int>? pageIndexes, CancellationToken ct)
    {
        var d = Need.Data;
        var file = Record?.File ?? "";
        if (!System.IO.File.Exists(file)) throw new InvalidOperationException("코하루 프로젝트 파일(.khr)을 찾지 못했습니다. [코하루 연결]을 한 번 누른 뒤 다시 하세요.");
        if (threshold <= 0 || threshold >= 1) throw new InvalidOperationException("임곗값은 0과 1 사이로 넣으세요");
        var pages = (pageIndexes ?? Enumerable.Range(0, d.Pages.Count).ToList()).Where(i => i >= 0 && i < d.Pages.Count).Distinct().ToList();
        if (pages.Count == 0) throw new InvalidOperationException("다시 스캔할 쪽이 없습니다");
        var dir = Path.Combine(Need.Dir, "rescan");
        try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { }
        Directory.CreateDirectory(dir);

        // ① 원본 그림
        Say("rescan", $"원본 그림 꺼내는 중 ({pages.Count}쪽)");
        var hash = new Dictionary<int, string>();
        foreach (var i in pages)
        {
            var pj = await K.CallJson("get_page", new JsonObject { ["page"] = d.Pages[i].Id }, 60, ct);
            hash[i] = pj["background"]?["file"]?.GetValue<string>() ?? throw new InvalidOperationException($"{i + 1}쪽의 원본 그림 정보가 없습니다");
        }
        var copy = KhrImages.CopyProject(file, dir);
        var bytes = KhrImages.Read(copy, hash.Values);
        foreach (var sfx in new[] { "", "-wal", "-shm" }) { try { System.IO.File.Delete(copy + sfx); } catch { } }
        var lost = pages.Where(i => !bytes.ContainsKey(hash[i])).ToList();
        if (lost.Count > 0) throw new InvalidOperationException("프로젝트 파일에서 원본 그림을 찾지 못한 쪽: " + string.Join(", ", lost.Select(i => i + 1))
            + ". 코하루에서 프로젝트를 다시 연 뒤 다시 하세요");
        // 원본 그림은 따로 폴더에 쪽 순서대로 이름을 붙여 둔다(Koharu import는 폴더 안 파일을 이름 순서로 넣는다)
        var imgDir = Path.Combine(dir, "pages");
        Directory.CreateDirectory(imgDir);
        pages.Sort();
        foreach (var i in pages)
        {
            var b = bytes[hash[i]];
            System.IO.File.WriteAllBytes(Path.Combine(imgDir, $"p{i + 1:0000}{KhrImages.Ext(b)}"), b);
        }

        var found = new Dictionary<int, List<BlockInfo>>();
        var temp = new Dictionary<int, string>();
        var extra = new List<string>();
        // 원래 임곗값은 파일에 적어 둔다: 되돌리기에 실패했으면 다음 다시 스캔 때 이 값으로 되돌린다(바뀐 값을 원래 값으로 잘못 알지 않게)
        var origFile = Path.Combine(Path.GetTempPath(), "KoharuManager", "koharu-threshold-orig.txt");
        double? old = KoharuApp.TextThreshold();
        try
        {
            if (System.IO.File.Exists(origFile))
            {
                var t = System.IO.File.ReadAllText(origFile).Trim();
                old = t == "default" ? null : double.Parse(t, System.Globalization.CultureInfo.InvariantCulture);
            }
            else
            {
                Directory.CreateDirectory(Path.GetDirectoryName(origFile)!);
                System.IO.File.WriteAllText(origFile, old?.ToString("R", System.Globalization.CultureInfo.InvariantCulture) ?? "default");
            }
        }
        catch { }
        string? warn = null;
        using var ui = await KoharuUi.Start(dir, s => Say("rescan", s), ct);
        HashSet<string>? before = null; // 임시 쪽을 넣기 전 쪽 목록: 넣는 도중 멈춰도 새로 생긴 쪽을 찾아 지운다
        bool running = false;
        try
        {
            // ② 임곗값 바꾸기
            await ui.SetTextThreshold(threshold, ct);
            // ③ 임시 쪽에서 감지·OCR
            before = await PageIds(ct);
            Say("rescan", $"원본 {pages.Count}쪽을 임시 쪽으로 넣는 중");
            var r = await K.CallJson("import", new JsonObject { ["paths"] = new JsonArray(imgDir) }, 600, ct);
            var add = (r["pages"]?["added"] as JsonArray)?.Select(x => x!.GetValue<string>()).ToList() ?? new();
            if (add.Count != pages.Count) { extra.AddRange(add); throw new InvalidOperationException($"원본 {pages.Count}쪽이 임시 쪽 {add.Count}개로 들어갔습니다"); }
            for (int k = 0; k < pages.Count; k++) temp[pages[k]] = add[k];
            await ui.BackToEditor(ct); // 감지하는 동안 Koharu는 편집 화면으로
            Say("rescan", $"임곗값 {threshold:0.###}로 글자 찾기·OCR ({pages.Count}쪽)");
            running = true;
            await K.RunAndWait(new JsonObject { ["pages"] = new JsonArray(pages.Select(i => (JsonNode)temp[i]).ToArray()) },
                new[] { "detect", "recognize" }, p => Say("rescan", "글자 찾기·OCR " + p), ct);
            running = false;
            foreach (var i in pages)
            {
                var (_, blocks) = await Koharu.ReadPage(K, i, temp[i], ct);
                found[i] = blocks;
            }
        }
        finally
        {
            using var back = new CancellationTokenSource(TimeSpan.FromMinutes(2));
            if (running) { try { await K.CallJson("stop", new JsonObject(), 60, back.Token); } catch { } } // 멈춤: 임시 쪽 감지 멈추기
            var rm = temp.Values.Concat(extra).ToList();
            if (before != null)
            {
                try { rm.AddRange((await PageIds(back.Token)).Where(id => !before.Contains(id))); } catch { }
                rm = rm.Distinct().ToList();
            }
            if (rm.Count > 0)
            {
                Say("rescan", "임시 쪽 지우는 중");
                try
                {
                    await K.CallJson("edit", new JsonObject
                    {
                        ["label"] = "Koharu Manager 다시 스캔 임시 쪽 지우기",
                        ["ops"] = new JsonArray(rm.Select(id => (JsonNode)new JsonObject { ["op"] = "remove_page", ["page"] = id }).ToArray()),
                    }, 120, back.Token);
                }
                catch (Exception e) { warn = $"임시 쪽 {rm.Count}개를 지우지 못했습니다(프로젝트 끝에 있음, Koharu에서 지우세요): {e.Message}"; }
            }
            if (!KoharuUiSame(KoharuApp.TextThreshold(), old))
            {
                Say("rescan", "Koharu 임곗값 되돌리는 중");
                try { await ui.SetTextThreshold(old, back.Token); }
                catch (Exception e)
                {
                    var w = $"Koharu 글자 임곗값을 원래 값({old?.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) ?? "기본값"})으로 되돌리지 못했습니다. Koharu 설정 → 파이프라인 → 감지기 → 고급에서 되돌리세요: {e.Message}";
                    warn = warn == null ? w : warn + " / " + w;
                }
            }
            try { await ui.Finish(back.Token); } catch { }
            if (KoharuUiSame(KoharuApp.TextThreshold(), old)) { try { System.IO.File.Delete(origFile); } catch { } }
            if (warn != null) Say("rescan", warn);
        }

        // 겹치지 않는 새 블록만 넣는다: 기존 블록(먼저 넣은 새 블록 포함)과 겹친 넓이가 작은 상자의 10% 이상이면 겹친 것으로 본다
        static double Inter(Box a, Box b) =>
            Math.Max(0, Math.Min(a.X + a.W, b.X + b.W) - Math.Max(a.X, b.X)) * Math.Max(0, Math.Min(a.Y + a.H, b.Y + b.H) - Math.Max(a.Y, b.Y));
        static bool Overlaps(Box a, Box b) => Inter(a, b) >= 0.1 * Math.Min(a.W * a.H, b.W * b.H);
        int total = 0, overlap = 0, missed = 0;
        var added = new List<string>();
        foreach (var i in pages)
        {
            var have = d.Blocks.Where(b => b.Page == i && b.Box != null).Select(b => b.Box!).ToList();
            var news = found[i].Where(b => b.Box != null).ToList();
            total += news.Count;
            missed += have.Count(h => !news.Any(n => Overlaps(h, n.Box!)));
            foreach (var nb in news)
            {
                if (have.Any(h => Overlaps(h, nb.Box!))) { overlap++; continue; }
                Say("rescan", $"{i + 1}쪽 새 블록 넣는 중: {nb.Source}");
                var b = await AddBlock(i, nb.Box!, nb.Box!.H >= nb.Box.W, string.IsNullOrWhiteSpace(nb.Source) ? null : nb.Source, ct);
                added.Add(b.Id);
                have.Add(nb.Box!);
            }
        }
        Say("rescan", $"다시 스캔 끝: 찾은 블록 {total}, 넣은 블록 {added.Count}, 기존 블록과 겹쳐 뺀 블록 {overlap}");
        return new RescanResult(total, added.Count, overlap, missed, added, warn);
    }

    /// <summary>Koharu 프로젝트의 쪽 id 목록.</summary>
    async Task<HashSet<string>> PageIds(CancellationToken ct)
    {
        var pj = await K.CallJson("get_project", new JsonObject(), 60, ct);
        return ((pj["pages"] as JsonArray) ?? new JsonArray()).Select(p => p?["id"]?.GetValue<string>()).Where(s => s != null).Select(s => s!).ToHashSet();
    }

    static bool KoharuUiSame(double? a, double? b) => a == null ? b == null : b != null && Math.Abs(a.Value - b.Value) < 0.0005;

    /// <summary>Koharu가 켜지고 이 프로젝트(첫 쪽 id가 key)가 열리기를 기다린다(3분).</summary>
    async Task WaitOpen(string key, CancellationToken ct)
    {
        var until = DateTime.Now.AddMinutes(3);
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                await K.Init(ct);
                var p = await Koharu.Summary(K, ct);
                if (p.Key == key) return;
            }
            catch (Exception e) when (e is not OperationCanceledException) { }
            if (DateTime.Now > until) throw new InvalidOperationException("코하루가 3분 안에 프로젝트를 열지 못했습니다");
            await Task.Delay(1000, ct);
        }
    }

    void Renumber(int pageIndex)
    {
        int n = 1;
        foreach (var b in Need.Data.Blocks.Where(b => b.Page == pageIndex)) b.No = n++;
    }

    /// <summary>블록의 원문을 직접 고친다(Koharu에도 써 넣음). 원문이 바뀌면 그 블록의 후보·고른 것은 지운다.</summary>
    public async Task<BlockInfo> SetSource(string id, string text, CancellationToken ct)
    {
        var d = Need.Data;
        var b = d.Blocks.FirstOrDefault(x => x.Id == id) ?? throw new InvalidOperationException("블록 없음: " + id);
        await K.CallText("edit", new JsonObject { ["label"] = "Koharu Manager: 원문 고침", ["ops"] = new JsonArray(new JsonObject {
            ["op"] = "update_layer", ["layer"] = id, ["patch"] = new JsonObject { ["source"] = new JsonObject { ["content"] = text } } }) }, 60, ct);
        if (b.Source != text) { b.Source = text; d.Candidates.Remove(id); d.Choices.Remove(id); Need.ClearUndo(); }
        Need.Save();
        return b;
    }

    /// <summary>Koharu Manager로 넣은 블록을 Koharu와 세션에서 지운다.</summary>
    public async Task RemoveAdded(string id, CancellationToken ct)
    {
        var d = Need.Data;
        if (!d.Added.ContainsKey(id)) throw new InvalidOperationException("Koharu Manager로 넣은 블록만 지울 수 있음");
        try
        {
            await K.CallText("edit", new JsonObject { ["label"] = "Koharu Manager: 넣은 블록 지움", ["ops"] = new JsonArray(new JsonObject { ["op"] = "remove_layer", ["layer"] = id }) }, 60, ct);
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            // Koharu에서 이미 없어졌으면(되돌리기 등) 세션에서만 지운다
            bool gone;
            try { await K.CallText("get_layer", new JsonObject { ["layer"] = id }, 60, ct); gone = false; } catch (Exception) { gone = true; }
            if (!gone) throw;
        }
        var b = d.Blocks.FirstOrDefault(x => x.Id == id);
        d.Blocks.RemoveAll(x => x.Id == id);
        d.Added.Remove(id); d.Candidates.Remove(id); d.Choices.Remove(id); d.SkipOverride.Remove(id);
        d.Cleaned.Remove(id); d.Shapes.Remove(id); d.KoharuLook.Remove(id); d.TypesetVertical.Remove(id); d.VerticalBoxes.Remove(id);
        if (d.Directions.ContainsKey(id)) Need.SetDirection(id, null);
        if (b != null) Renumber(b.Page);
        Need.ClearUndo();
        Need.Save();
    }

    /// <summary>손으로 넣은 블록의 글자 지우기: 그린 상자(조금 넓혀)를 칠해 그 블록의 cleanup 층에 지운다.</summary>
    async Task CleanArea(string id, string tag, CancellationToken ct)
    {
        var d = Need.Data;
        var box = d.Added[id];
        var b = d.Blocks.First(x => x.Id == id);
        var page = d.Pages[b.Page];
        var layer = await K.CallJson("get_layer", new JsonObject { ["layer"] = id }, 60, ct);
        var cleanup = layer["cleanup"]?["id"]?.GetValue<string>() ?? throw new InvalidOperationException("블록의 cleanup 층이 없음: " + id);
        const int pad = 4;
        int x0 = Math.Max(0, (int)Math.Floor(box.X) - pad), y0 = Math.Max(0, (int)Math.Floor(box.Y) - pad);
        int x1 = (int)Math.Ceiling(box.X + box.W) + pad, y1 = (int)Math.Ceiling(box.Y + box.H) + pad;
        if (page.Width > 0) x1 = Math.Min(x1, (int)page.Width);
        if (page.Height > 0) y1 = Math.Min(y1, (int)page.Height);
        int w = x1 - x0, h = y1 - y0;
        if (w <= 0 || h <= 0) return;
        var px = new JsonArray();
        for (int i = 0; i < w * h; i++) px.Add(255);
        var target = new JsonObject { ["area"] = new JsonObject {
            ["page"] = page.Id,
            ["area"] = new JsonObject { ["rect"] = new JsonObject { ["x"] = x0, ["y"] = y0, ["width"] = w, ["height"] = h }, ["pixels"] = px },
            // Koharu 새 판(2026-12)은 결과 둘 곳을 onto로 받는다(예전 layer 칸은 규격 오류)
            ["onto"] = new JsonObject { ["layer"] = cleanup } } };
        await K.RunAndWait(target, new[] { "inpaint" }, p => Say(tag, $"글자 지우기(넣은 블록 #{b.No}) {p}"), ct);
    }

    public void CheckModels()
    {
        if (S.Models.Count == 0) throw new InvalidOperationException("설정에서 번역 모델을 고르세요");
        foreach (var m in S.Models)
            if (!File.Exists(m.File)) throw new FileNotFoundException($"모델 파일이 없음: {m.Name}", m.File);
    }

    /// <summary>모델마다 서버를 띄워 번역 엔진(Engine.cs)으로 번역하고 후보를 채운다.
    /// all이 아니고 모델 구성이 그대로면 후보가 없는 블록만 번역하고, 나머지 후보·고른 것은 둔다.</summary>
    public async Task TranslateAll(bool all, CancellationToken ct)
    {
        var d = Need.Data;
        CheckModels();
        // 빠진 블록(효과음 등)과 번역 안 하는 쪽은 번역하지 않는다
        var todo = Todo();
        bool full = all || MustFull();
        var need = full ? Enumerable.Range(0, todo.Count).ToHashSet() : Missing(todo);
        if (need.Count == 0) { Need.FillMarks(); Need.Save(); Say("translate", "새로 번역할 블록이 없음"); return; }
        Say("translate", full
            ? $"번역할 블록 {todo.Count}개, 뺀 블록 {d.Blocks.Count - todo.Count}개 (번역 안 하는 쪽 {d.SkipPages.Count}개)"
            : $"번역이 없는 블록 {need.Count}개만 번역 (앞뒤 문맥은 함께 보냄)");
        var tr = new Translator(S);
        Say("translate", "Koharu 모델 내리기");
        try { await K.CallText("unload", new JsonObject(), 120, ct); } catch { }
        // 이 프로젝트가 든 번들이 있으면 그 메모·용어집·이름도 함께 쓴다(사용자 지시 2026-12-24)
        var (memo, glossary, names) = Bundles.Merge(Bundles.Of(Store, Need.Key), d.Memo, d.Glossary);
        var engLines = todo.Select(b => new Engine.Line(Translator.ToLine(b.Source), b.Page)).ToList();
        var results = new List<List<string>>();
        for (int m = 0; m < S.Models.Count; m++)
        {
            var model = S.Models[m];
            var dir = Path.Combine(Need.Dir, "runs", $"{m + 1}");
            Directory.CreateDirectory(dir);
            Process? server = null;
            try
            {
                Say("translate", $"[{m + 1}/{S.Models.Count}] {model.Name}: 서버 띄우는 중");
                server = await tr.StartServer(model, Path.Combine(dir, "llama-server.log"), ct);
                var sw = Stopwatch.StartNew();
                Action<string> prog = p => Say("translate", $"[{m + 1}/{S.Models.Count}] {model.Name}: 번역 {p}");
                var outLines = await new Engine(S) { Memo = memo, WorkGlossary = glossary, SeedNames = names }.Translate(engLines, Path.Combine(dir, "own"), prog, ct, full ? null : need);
                results.Add(outLines);
                Say("translate", $"[{m + 1}/{S.Models.Count}] {model.Name}: 끝 {sw.Elapsed.TotalSeconds:F0}초");
            }
            finally { Translator.StopServer(server); }
        }
        d.Models = S.Models.Select(x => x.Name).ToList();
        if (full) { d.Candidates.Clear(); d.Choices.Clear(); }
        foreach (var b in d.Blocks)
            if (!d.Candidates.TryGetValue(b.Id, out var c) || c.Count != results.Count) d.Candidates[b.Id] = results.Select(_ => "").ToList();
        foreach (var i in need)
            d.Candidates[todo[i].Id] = results.Select(r => r[i]).ToList();
        d.Stage = "translated";
        Need.FillMarks();
        Need.Save();
    }

    /// <summary>마지막 번역에서 첫 모델이 정한 이름 표기.</summary>
    public Dictionary<string, string> LastNames() => Engine.LoadNames(Path.Combine(Need.Dir, "runs", "1", "own")) ?? new();

    /// <summary>한 쪽의 선택을 Koharu에 써 넣고 그린 모습을 받는다. 그림 파일 이름.</summary>
    public async Task<string> PreviewPage(int pageIndex, CancellationToken ct)
    {
        var d = Need.Data;
        var page = d.Pages[pageIndex];
        var (_, now) = await Koharu.ReadPage(K, pageIndex, page.Id, ct);
        await CleanMissing(now.ToDictionary(b => b.Id), "preview", ct);   // 아직 안 지운 글자(예전 작업, 새로 넣은 블록)를 지우고 보여 준다
        await WriteBlocks(d.Blocks.Where(b => b.Page == pageIndex).ToList(), now.ToDictionary(b => b.Id), $"번역 고르기 미리 보기 {pageIndex + 1}쪽", null, ct);
        var (img, mime) = await K.View(page.Id, false, null, ct);
        var name = $"preview-{pageIndex:D4}-{DateTime.Now:HHmmss}" + (mime.Contains("jpeg") ? ".jpg" : ".png");
        foreach (var old in Directory.GetFiles(Need.PagesDir, $"preview-{pageIndex:D4}-*")) try { File.Delete(old); } catch { }
        await File.WriteAllBytesAsync(Path.Combine(Need.PagesDir, name), img, ct);
        return name;
    }

    /// <summary>블록 부분을 크게 본 그림 파일 이름.</summary>
    public async Task<string> Zoom(string blockId, bool original, CancellationToken ct)
    {
        var d = Need.Data;
        var b = d.Blocks.First(x => x.Id == blockId);
        var page = d.Pages[b.Page];
        (double, double, double, double)? region = null;
        if (b.Box is { } box)
        {
            double pad = Math.Max(40, Math.Max(box.W, box.H) * 0.4);
            double x = Math.Max(0, box.X - pad), y = Math.Max(0, box.Y - pad);
            double w = box.W + pad * 2, h = box.H + pad * 2;
            if (page.Width > 0) w = Math.Min(w, page.Width - x);
            if (page.Height > 0) h = Math.Min(h, page.Height - y);
            region = (x, y, w, h);
        }
        var (img, mime) = await K.View(page.Id, original, region, ct);
        var name = $"zoom-{(original ? "o" : "t")}" + (mime.Contains("jpeg") ? ".jpg" : ".png");
        await File.WriteAllBytesAsync(Path.Combine(Need.PagesDir, name), img, ct);
        return name;
    }

    /// <summary>모든 선택을 Koharu에 써 넣는다. 덮어쓰기 전 번역은 backups\에 남긴다. 바꾼 블록 수.</summary>
    /// <summary>반영: 선택을 Koharu에 써 넣고, 아직 글자를 지우지 않은 블록은 글자 지우기까지 한다. (바꾼 블록, 글자 지운 블록)</summary>
    public async Task<(int Changed, int Cleaned)> Apply(CancellationToken ct)
    {
        var d = Need.Data;
        Say("apply", "Koharu의 지금 번역 읽는 중");
        var current = await Koharu.CurrentBlocks(K, d.Pages.Select(p => p.Id), ct);
        // 덮어쓰기 전 Koharu 번역을 데이터 파일 안 이 프로젝트 backups/에 남긴다(최근 10개)
        Need.PutBackup($"before-apply-{DateTime.Now:yyyyMMdd-HHmmss}.json",
            current.ToDictionary(x => x.Key, x => new { text = x.Value.Original, visible = x.Value.Visible }));
        var n = await WriteBlocks(d.Blocks, current, "번역 고르기 반영", (a, t) => Say("apply", $"써 넣기 {a}/{t}"), ct);
        int c = await CleanMissing(current, "apply", ct);
        Say("apply", $"코하루에 반영 끝: {n}블록" + (c > 0 ? $", 글자 지우기 {c}블록" : ""));
        return (n, c);
    }

    /// <summary>
    /// 아직 글자를 지우지 않은 블록만 Koharu에 글자 지우기(inpaint)를 시킨다. Koharu의 [실행]은 글자 찾기·OCR부터 다시 하므로 쓰지 않는다.
    /// 번역 안 하는 쪽(Koharu 그대로 둠)과 숨긴 블록(지운 자리도 안 보임)은 건너뛴다. 지운 블록 수.
    /// </summary>
    async Task<int> CleanMissing(IReadOnlyDictionary<string, BlockInfo> current, string tag, CancellationToken ct)
    {
        var d = Need.Data;
        var done = new HashSet<string>(d.Cleaned);
        var ids = d.Blocks.Where(b => current.ContainsKey(b.Id) && !done.Contains(b.Id) && !Need.PageSkipped(b.Page) && !Need.Hidden(b))
            .Select(b => b.Id).ToList();
        if (ids.Count == 0) return 0;
        Say(tag, $"글자 지우기 시작: {ids.Count}블록");
        // 손으로 넣은 블록은 Koharu의 글자 자리(mask)가 비어 있어 블록 지우기가 듣지 않으므로 그린 상자로 따로 지운다
        var normal = ids.Where(i => !d.Added.ContainsKey(i)).ToList();
        if (normal.Count > 0)
            await K.RunAndWait(new JsonObject { ["blocks"] = new JsonArray(normal.Select(i => (JsonNode)i).ToArray()) }, new[] { "inpaint" },
                p => Say(tag, $"글자 지우기 {p}"), ct);
        d.Cleaned.AddRange(normal);
        foreach (var id in ids.Where(d.Added.ContainsKey)) { await CleanArea(id, tag, ct); d.Cleaned.Add(id); }   // 도중에 멈춰도 끝난 것은 다시 지우지 않게
        Need.Save();
        return ids.Count;
    }

    /// <summary>
    /// 블록들의 선택을 Koharu에 맞춘다: 번역 글을 쓰고, 빠진 블록은 숨기고(원래 그림이 보이게),
    /// 다시 넣은 블록은 보이게 한다. 바꾼 블록 수.
    /// </summary>
    async Task<int> WriteBlocks(IReadOnlyList<BlockInfo> blocks, IReadOnlyDictionary<string, BlockInfo> current, string label, Action<int, int>? progress, CancellationToken ct)
    {
        Kept.Clear();
        var want = new Dictionary<string, string>();
        var vis = new List<(string, bool)>();
        var cleaned = new HashSet<string>(Need.Data.Cleaned);
        foreach (var b in blocks)
        {
            if (!current.TryGetValue(b.Id, out var cur)) continue;
            if (Need.PageSkipped(b.Page))
            {
                // 번역 안 하는 쪽은 Koharu에 있는 그대로 둔다. 다만 번역 전에 글자만 지워 둔 블록은 빈 말풍선으로 남으므로 숨겨 원래 그림을 보인다
                // (쪽을 다시 번역에 넣으면 아래에서 보이게 된다)
                if (cur.Visible && string.IsNullOrWhiteSpace(cur.Original) && cleaned.Contains(b.Id)) vis.Add((b.Id, false));
                continue;
            }
            bool hide = Need.Hidden(b);
            if (!hide)
            {
                // Koharu에서 고쳤는데 아직 [코하루에서 읽어오기]로 가져오지 않은 글은 덮지 않고 둔다(2026-12-24)
                if (Need.Data.Written.TryGetValue(b.Id, out var wr) && (EditedText(cur, wr, Need.Selected(b.Id)) != null || EditedDir(cur, wr) != null))
                { Kept.Add(b.Id); continue; }
                want[b.Id] = Need.Selected(b.Id);
            }
            if (cur.Visible == hide) vis.Add((b.Id, !hide));
        }
        var chosen = new Dictionary<string, string>(want);   // 줄바꿈을 넣기 전의 고른 글
        // 번역이 없던 블록: Koharu는 글을 처음 쓸 때 원문의 틀·쓰기 방향(일본어는 세로)·모양으로 번역을 만든다.
        // 틀을 알아야 식자를 하므로 먼저 글을 써서 번역을 만들고 그 쪽들을 다시 읽는다.
        var bare = want.Keys.Where(id => current[id].Look?["frame"] is null || current[id].Look?["frame"] is JsonValue).ToList();
        if (bare.Count > 0)
        {
            foreach (var id in bare) NoteWrite(id, want[id], want[id], current[id].Original);
            Need.Save();
            await Koharu.Write(K, bare.Select(id => (id, want[id])).ToList(), label + " (번역 만들기)", progress, 200, ct);
            // 쪽 번호를 지켜 다시 읽는다(CurrentBlocks는 받은 쪽을 0부터 다시 번호 매겨, 일부 쪽만 읽으면 다른 쪽 블록이 된다)
            var re = await Koharu.PagesBlocks(K, bare.Select(id => current[id].Page).Distinct().Where(p => p >= 0 && p < Need.Data.Pages.Count)
                .Select(p => (p, Need.Data.Pages[p].Id)), ct);
            var merged = new Dictionary<string, BlockInfo>(current);
            foreach (var kv in re) merged[kv.Key] = kv.Value;
            current = merged;
        }
        // 말풍선 하나에 블록 하나인데 번역 틀이 원문 글자 상자(box)인 블록: 위에서처럼 Koharu Manager가 만든 번역은 원문의 좁은
        // 세로 글자 상자를 틀로 이어받아, 가로로 쓰면 한두 글자씩 끊기고 작아진다. Koharu가 직접 번역할 때처럼 말풍선 외곽선을 틀(path)로 쓴다.
        // Koharu가 붙은 말풍선을 하나로 잡아 외곽선이 다른 말풍선을 품는 일이 있다(8쪽: 위 말풍선이 아래 말풍선까지 품어 글이 넘침):
        // 그런 말풍선은 다른 말풍선 쪽을 잘라 낸 모양을 틀로 쓴다(Koharu가 넣어 둔 말풍선 틀이어도).
        static double Overlap(Box a, Box b) =>
            Math.Max(0, Math.Min(a.X + a.W, b.X + b.W) - Math.Max(a.X, b.X)) * Math.Max(0, Math.Min(a.Y + a.H, b.Y + b.H) - Math.Max(a.Y, b.Y));
        static bool Same(Box a, Box b) => a.X == b.X && a.Y == b.Y && a.W == b.W && a.H == b.H;
        var balloonsByPage = current.Values.Where(b => b.BalloonBox != null).GroupBy(b => b.Page)
            .ToDictionary(g => g.Key, g => g.Select(b => b.BalloonBox!).DistinctBy(x => (x.X, x.Y, x.W, x.H)).ToList());
        List<Box> Others(BlockInfo b) => b.BalloonBox == null ? new() : balloonsByPage[b.Page]
            .Where(o => !Same(o, b.BalloonBox) && Overlap(o, b.BalloonBox) > 0.15 * o.W * o.H).ToList();
        // 블록이 여럿인 말풍선(Balloon 없음, BalloonLayer 있음)의 상자 틀 블록도 말풍선 외곽선을 블록 사이 가운데 선으로 나눠 틀로 쓴다.
        var mates = current.Values.Where(b => b.BalloonLayer != null && b.Box != null).GroupBy(b => b.BalloonLayer!).ToDictionary(g => g.Key, g => g.ToList());
        bool Multi(BlockInfo b) => b.Balloon == null && b.BalloonLayer != null && mates.TryGetValue(b.BalloonLayer, out var m) && m.Count > 1;
        bool Framed(BlockInfo b) => b.Look?["frame"]?["path"] is JsonObject || OurBox(b);   // 말풍선 모양이 틀이거나, 그 안에 매니저가 세로 글 상자를 놓은 것
        var toPath = want.Keys.Where(id => !Need.Data.KoharuFrames.Contains(id) && (current[id].Balloon != null || Multi(current[id])) && current[id].Box != null
            && ((current[id].Look?["frame"]?["box"] is JsonObject && !OurBox(current[id])) || (current[id].Balloon != null && Framed(current[id]) && Others(current[id]).Count > 0)
                || (current[id].Balloon == null && Framed(current[id]) && Need.Data.Shapes.ContainsKey(id)))).ToList();   // 나눠 만든 틀은 다시 계산(바뀐 것만 보냄)
        var framed = new List<string>();
        if (toPath.Count > 0)
        {
            var fops = new List<JsonObject>();
            foreach (var id in toPath)
            {
                var b = current[id];
                bool ours = OurBox(b), wasBox = !ours && b.Look?["frame"]?["box"] is JsonObject;
                var outline = await Koharu.BalloonOutline(K, b.Balloon ?? b.BalloonLayer!, ct);
                var poly = string.IsNullOrEmpty(outline) ? null : Typeset.PathPolygon(outline);
                if (poly == null) continue;
                foreach (var o in Others(b)) poly = Typeset.ClipAway(poly, o, b.Box!);
                if (b.Balloon == null)
                {
                    foreach (var o in mates[b.BalloonLayer!].Where(o => o.Id != b.Id)) { poly = Typeset.ClipBetween(poly, o.Box!, b.Box!); if (poly.Count < 3) break; }
                    if (poly.Count >= 3) poly = Typeset.ClipNear(poly, mates[b.BalloonLayer!].Where(o => o.Id != b.Id).Select(o => o.Box!), b.Box!);
                }
                if (poly.Count < 3) continue;
                if (b.Balloon != null) poly = Typeset.ClipSide(poly, b.Box!);
                var path = Typeset.ToPath(poly);
                if (!wasBox && Need.Data.Shapes.TryGetValue(id, out var old) && old == path) continue;   // 이미 잘라 낸 틀
                Need.Data.Shapes[id] = path;             // 식자 계산이 쓰는 말풍선 모양
                if (ours) continue;                      // Koharu의 틀은 세로 글 상자: 식자 계산이 새 모양으로 다시 정한다
                framed.Add(id);
                Need.Data.KoharuLook.Remove(id);         // 상자 틀은 Koharu 원래 모양이 아니다: 말풍선 틀을 원래 모양으로 다시 남기게
                fops.Add(new JsonObject
                {
                    ["op"] = "update_layer", ["layer"] = id,
                    ["patch"] = new JsonObject
                    {
                        ["translation"] = new JsonObject
                        {
                            // Koharu는 보낸 틀을 지금 틀에 합친 뒤 키가 하나인지 본다: 상자 틀이면 box를 null로 지우고 path를 넣는다
                            ["frame"] = wasBox
                                ? new JsonObject { ["box"] = null, ["path"] = new JsonObject { ["path"] = path, ["inset"] = 0.125, ["fit"] = "best", ["anchor"] = "center" } }
                                : new JsonObject { ["path"] = new JsonObject { ["path"] = path } },
                            // 틀은 쪽 좌표로 쓴다: 전에 먹인 장평이 있으면 함께 푼다(식자 계산이 다시 먹임)
                            ["transform"] = OurSx(b.Look?["transform"]) is var (os, _) && os != 1 ? Affine(1, 0) : b.Look?["transform"]?.DeepClone() ?? Affine(1, 0),
                        },
                    },
                });
            }
            if (fops.Count > 0)
            {
                await Koharu.Ops(K, fops, label + " (말풍선 틀)", 200, ct);
                Need.Save();
                var re = await Koharu.PagesBlocks(K, fops.Select(o => current[o["layer"]!.GetValue<string>()].Page).Distinct()
                    .Where(p => p >= 0 && p < Need.Data.Pages.Count).Select(p => (p, Need.Data.Pages[p].Id)), ct);
                var merged = new Dictionary<string, BlockInfo>(current);
                foreach (var kv in re) merged[kv.Key] = kv.Value;
                current = merged;
            }
        }
        // 식자: 고른 방식으로 크기·줄바꿈을 정하고(want의 글에 줄바꿈이 들어감), 바꿀 모양을 모은다
        var looks = await TypesetOps(want, current, ct);
        // 한국어는 가로쓰기: 세로로 남은 번역은 가로로 바꾼다(식자 방식과 상관없이). 식자 계산이 세로쓰기로 정한 블록은 뺀다.
        // 식자 계산을 거치지 않은 블록(Koharu가 맞춤, 틀을 모름)은 손으로 정한 방향만 따른다.
        foreach (var id in want.Keys)
        {
            if (_vertical.Contains(id)) continue;
            string dir = !_planned.Contains(id) && Need.Data.Directions.GetValueOrDefault(id) == "vertical" ? "vertical" : "horizontal";
            if (Str(current[id].Look?["direction"]) != dir)
                looks.Add(new JsonObject { ["op"] = "update_layer", ["layer"] = id, ["patch"] = new JsonObject { ["translation"] = new JsonObject { ["direction"] = dir } } });
        }
        var texts = want.Where(x => current[x.Key].Original != x.Value).Select(x => (x.Key, x.Value)).ToList();
        foreach (var (id, text) in texts) NoteWrite(id, text, chosen[id], current[id].Original);
        foreach (var o in looks) if (Need.Data.Written.TryGetValue(Str(o["layer"]) ?? "", out var lw)) lw.Dir = "";   // 방향은 다 쓴 뒤에 적는다
        Need.Save();
        if (texts.Count > 0) await Koharu.Write(K, texts, label, progress, 200, ct);
        if (looks.Count > 0) await Koharu.Ops(K, looks, label + " (식자)", 200, ct);
        if (vis.Count > 0) await Koharu.SetVisible(K, vis, label + " (블록 보이기·숨기기)", ct);
        foreach (var (id, text) in want)
            if (string.IsNullOrWhiteSpace(text)) Need.Data.Written.Remove(id);
            else Need.Data.Written[id] = new WrittenText { Text = text, Base = chosen[id], Dir = _vertical.Contains(id) || (!_planned.Contains(id) && Need.Data.Directions.GetValueOrDefault(id) == "vertical") ? "vertical" : "horizontal" };
        Need.Save();
        return texts.Select(x => x.Key).Union(vis.Select(x => x.Item1)).Union(looks.Select(o => o["layer"]!.GetValue<string>())).Union(framed).Count();
    }

    /// <summary>마지막 써 넣기에서 Koharu에서 고친 글이라 덮지 않고 둔 블록.</summary>
    public List<string> Kept { get; } = new();

    /// <summary>써 넣기 직전에 기록한다. 쓰는 도중에 멈춰도 새 글과 쓰기 전 글을 모두 알아, 매니저가 쓴 글을 Koharu에서 고친 것으로 잘못 보지 않는다.</summary>
    void NoteWrite(string id, string text, string chosen, string before)
    {
        Need.Data.Written[id] = new WrittenText { Text = text, Base = chosen, Prev = before };
    }

    /// <summary>
    /// 식자 방식(세션 Typeset)에 따라 블록 모양을 바꿀 edit 작업을 만든다.
    /// koharu: 전에 바꾼 블록만 원래 모양으로 되돌린다. 다른 방식: 쪽마다 크기·줄바꿈을 계산해 want의 글을 줄바꿈 넣은 글로 바꾸고,
    /// 글꼴·크기를 고정(틀 fit none, 여백 0)한다. 처음 바꾸는 블록은 원래 모양을 세션(KoharuLook)에 남긴다.
    /// </summary>
    /// <summary>마지막 식자 계산에서 세로쓰기로 정한 블록.</summary>
    readonly HashSet<string> _vertical = new();
    /// <summary>마지막 식자 계산이 모양을 정한 블록.</summary>
    readonly HashSet<string> _planned = new();

    async Task<List<JsonObject>> TypesetOps(Dictionary<string, string> want, IReadOnlyDictionary<string, BlockInfo> current, CancellationToken ct)
    {
        var d = Need.Data;
        var ops = new List<JsonObject>();
        _vertical.Clear(); _planned.Clear();
        bool dirty = d.TypesetVertical.RemoveAll(want.ContainsKey) > 0;   // 이번에 계산하는 블록 것은 아래에서 다시 채운다
        if (!Typeset.Modes.Contains(d.Typeset) || d.Typeset == "koharu")
        {
            foreach (var id in want.Keys)
                if (d.KoharuLook.TryGetValue(id, out var js))
                {
                    ops.Add(new JsonObject { ["op"] = "update_layer", ["layer"] = id, ["patch"] = new JsonObject { ["translation"] = RestoreLook(JsonNode.Parse(js), d.Shapes.GetValueOrDefault(id), current[id].Look?["frame"]?["box"] is JsonObject) } });
                    d.KoharuLook.Remove(id); d.VerticalBoxes.Remove(id); dirty = true;
                }
            if (dirty) Need.Save();
            return ops;
        }
        var ts = S.Typeset.For(d.TypesetFont);
        var fset = S.Typeset.Fonts.FirstOrDefault(f => f.Id == d.TypesetFont);
        // 기본으로 뺀 기호 블록("..." 등)도 쪽 글자 크기를 정할 때는 함께 센다(Koharu에는 보내지 않음).
        // 세지 않으면 [문장기호 번역]을 켜고 끌 때마다 같은 쪽 다른 글의 크기와 방향이 바뀐다
        var pagesNow = want.Keys.Select(id => current[id].Page).ToHashSet();
        var ghosts = current.Values.Where(b => b.IsMarks && pagesNow.Contains(b.Page) && !want.ContainsKey(b.Id) && !d.SkipOverride.ContainsKey(b.Id)).ToList();
        var counted = want.Keys.Concat(ghosts.Select(b => b.Id)).ToList();
        var carrot = fset?.Carrot == true ? await CarrotFor(counted, ct) : null;
        var dna = fset?.FontDna == true ? await FontDnaFor(counted, ct) : null;
        var spacing = S.Typeset.MatchSpacing ? await SpacingFor(dna != null, ct) : null;
        foreach (var page in counted.Select(id => current[id]).GroupBy(b => b.Page))
        {
            var items = new List<Typeset.Item>();
            var reshaped = new HashSet<string>();   // 말풍선 모양을 잘라 내 틀을 다시 보낼 블록
            foreach (var b in page)
            {
                bool ghost = !want.TryGetValue(b.Id, out var text);
                if (ghost) text = BlockInfo.KoreanMarks(b.Source);
                if (string.IsNullOrWhiteSpace(text)) continue;
                var frame = b.Look?["frame"];
                Typeset.Shape? shape = null;
                bool framed = frame?["path"] is JsonObject || OurBox(b);
                if (framed)
                {
                    if (!d.Shapes.TryGetValue(b.Id, out var p))
                    {
                        p = await Koharu.FramePath(K, b.Id, ct);
                        if (OurSx(b.Look?["transform"]) is var (fs, fc) && fs != 1) p = Typeset.MapPathX(p, fs, fc) ?? p;   // 장평을 먹인 틀은 쪽 좌표로
                        d.Shapes[b.Id] = p; dirty = true;
                    }
                    var poly = Typeset.PathPolygon(p);
                    if (poly != null && b.Balloon != null && b.Box != null && !d.KoharuFrames.Contains(b.Id))
                    {
                        // 말풍선의 글 가운데 한쪽 줄만 찾은 것이면 그 줄 자리만 쓴다
                        var cut = Typeset.ClipSide(poly, b.Box);
                        if (!ReferenceEquals(cut, poly))
                        {
                            poly = cut; d.Shapes[b.Id] = Typeset.ToPath(cut); reshaped.Add(b.Id); dirty = true;
                            Say("apply", $"{b.Page + 1}쪽 #{b.No}: 말풍선에 찾지 못한 글이 있는 것 같습니다. 찾은 글 자리에만 번역을 놓습니다([글자 블록 추가]로 나머지를 넣으세요)");
                        }
                    }
                    if (poly != null) shape = new Typeset.Poly(Typeset.Scale(poly, 1 - ts.Padding));
                }
                else if (frame?["box"]?["bounds"] is JsonObject bb && Num(bb["width"]) > 0)
                {
                    var (bs, bc) = OurSx(b.Look?["transform"]) ?? (1, 0);
                    shape = new Typeset.Rect(Num(bb["x"]) * bs + bc, Num(bb["y"]), Num(bb["width"]) * bs, Num(bb["height"]));
                }
                else if (ghost && b.Box is { } gb)   // 아직 번역이 없어 틀도 없다: 넣으면 쓰게 될 말풍선 모양으로 센다
                {
                    var poly = b.Balloon != null ? Typeset.PathPolygon(await Koharu.BalloonOutline(K, b.Balloon, ct)) : null;
                    shape = poly != null ? new Typeset.Poly(Typeset.Scale(Typeset.ClipSide(poly, gb), 1 - ts.Padding)) : new Typeset.Rect(gb.X, gb.Y, gb.W, gb.H);
                }
                if (shape == null) continue;   // 틀을 모르면 Koharu에 맡긴다
                var item = new Typeset.Item { Id = b.Id, Balloon = b.InBalloon, Src = b.SrcSize, Text = text, Shape = shape,
                    Tall = b.Box is { } bx && bx.H > bx.W, Cry = BlockInfo.LooksLikeCry(b.Source) };
                if (carrot != null && carrot.TryGetValue(b.Id, out var cf)) (item.Family, item.Weight, item.File) = cf;
                if (dna != null && dna.TryGetValue(b.Id, out var df)) (item.Family, item.Weight, item.File, item.FileIndex) = df;
                // 이 글꼴로는 보이지 않는 글자(명품명조의 큥 등)가 있으면 그 블록만 나오는 글꼴로 바꾼다(사용자 지적 2026-12-24)
                var blanks = FontMetrics.Load(item.File ?? (b.InBalloon ? ts.BalloonFile : ts.OtherFile), item.File != null ? item.FileIndex : 0).Blanks(text);
                if (blanks.Length > 0)
                {
                    if (FallbackFonts.For(text, b.InBalloon) is { } alt)
                    {
                        (item.Family, item.Weight, item.File) = alt; item.FileIndex = 0;
                        Say("apply", $"{b.Page + 1}쪽 #{b.No}: 글꼴에 모양이 없는 글자({blanks})가 있어 {alt.Family}로 바꿈");
                    }
                    else Say("apply", $"{b.Page + 1}쪽 #{b.No}: 글꼴에 모양이 없는 글자({blanks})가 있지만 대신 쓸 글꼴이 없음");
                }
                // 장평·자간: 원문에서 잰 값을 이 블록이 쓸 글꼴에 맞춘다. 사용자가 Koharu에서 돌리거나 늘인 글은 변형을 건드리지 않게 자간만 맞춘다.
                if (spacing != null)
                {
                    (item.Sx, item.Track) = spacing(b.Id, item.File ?? (b.InBalloon ? ts.BalloonFile : ts.OtherFile), item.File != null ? item.FileIndex : 0);
                    if (OurSx(b.Look?["transform"]) == null || (framed && Typeset.MapPathX(d.Shapes[b.Id], 1, 0) == null))
                        item.Sx = 1;
                }
                if (b.Box is { } sb && !d.KoharuFrames.Contains(b.Id) && OurSx(b.Look?["transform"]) != null) item.Center = (sb.X + sb.W / 2, sb.Y + sb.H / 2);
                if (d.Directions.TryGetValue(b.Id, out var fd)) item.Force = fd == "vertical";
                items.Add(item);
            }
            if (items.Count == 0) continue;
            foreach (var p in Typeset.Plan(items, d.Typeset, ts))
            {
                if (!want.ContainsKey(p.Id)) continue;   // 크기 계산에만 센 기호 블록
                want[p.Id] = p.Text;
                _planned.Add(p.Id);
                if (p.Vertical) _vertical.Add(p.Id);
                if (p.AutoVertical) { d.TypesetVertical.Add(p.Id); dirty = true; }
                if (p.Size < ts.StartFloor) { if (!d.TypesetSmall.TryGetValue(p.Id, out var ps) || ps != p.Size) { d.TypesetSmall[p.Id] = p.Size; dirty = true; } }
                else if (d.TypesetSmall.Remove(p.Id)) dirty = true;
                string dir = p.Vertical ? "vertical" : "horizontal";
                var look = current[p.Id].Look!;
                // 말풍선 모양 안의 세로 글은 정한 자리(p.At)만 한 상자를 틀로 보내고, 가로로 돌아가면 말풍선 모양으로 되돌린다
                bool isPath = look["frame"]?["path"] is JsonObject, ours = OurBox(current[p.Id]);
                bool sameF = p.At != null ? ours && SameBox(ToBox(look["frame"]!["box"]!["bounds"]!), p.At) : !ours && !reshaped.Contains(p.Id);
                var fr = look["frame"]?[isPath ? "path" : "box"];
                var ch = look["style"]?["chars"];
                // 장평은 글 층의 변형으로 먹인다(Koharu에 장평 값이 없음): 틀 가운데 cx를 지키며 가로만 Sx배, 틀은 거꾸로 늘려 쪽에서는 그대로 보이게 한다.
                // 자간은 Koharu tracking(글자 크기의 1/1000, 변형을 먹기 전 값)
                var was = OurSx(look["transform"]);
                var shapeP = items.First(i => i.Id == p.Id).Shape;
                double cx = shapeP is Typeset.Rect rr ? rr.X + rr.W / 2 : (((Typeset.Poly)shapeP).Pts.Min(q => q.X) + ((Typeset.Poly)shapeP).Pts.Max(q => q.X)) / 2;
                double tc = Math.Round((1 - p.Sx) * cx, 2), trk = Math.Round(p.Track / p.Sx * 1000);
                bool sameT = was == null || (Math.Abs(was.Value.Sx - p.Sx) < 1e-6 && Math.Abs(was.Value.C - tc) < 1);
                double nowTrk = Num(ch?["tracking"]); if (double.IsNaN(nowTrk)) nowTrk = 0;
                if (sameF && sameT && nowTrk == trk && Num(ch?["size"]) == p.Size && Str(ch?["family"]) == p.Family && Num(ch?["weight"]) == p.Weight
                    && Str(fr?["fit"]) == "none" && (!isPath || Num(fr?["inset"]) == 0) && Num(look["style"]?["line_height"]) == ts.LineHeight && Str(look["direction"]) == dir)
                    continue;   // 이미 그 모양
                if (!d.KoharuLook.ContainsKey(p.Id)) { d.KoharuLook[p.Id] = look.ToJsonString(); dirty = true; }
                string Mapped() => p.Sx == 1 ? d.Shapes[p.Id] : Typeset.MapPathX(d.Shapes[p.Id], 1 / p.Sx, -tc / p.Sx) ?? d.Shapes[p.Id];
                if (p.At != null)   // 앞서 보낸 상자도 하나 남긴다: 쓰다가 멈추면 Koharu에는 그것이 있다
                {
                    d.VerticalBoxes[p.Id] = (ours ? new[] { ToBox(look["frame"]!["box"]!["bounds"]!) } : Array.Empty<Box>()).Append(p.At).ToList(); dirty = true;
                }
                var frameNew = p.At is { } at
                    ? new JsonObject { ["box"] = new JsonObject { ["bounds"] = new JsonObject { ["x"] = at.X, ["y"] = at.Y, ["width"] = at.W, ["height"] = at.H }, ["fit"] = "none", ["anchor"] = "center" } }
                    : isPath || ours
                    ? new JsonObject { ["path"] = new JsonObject { ["inset"] = 0, ["fit"] = "none", ["anchor"] = "center" } }
                    : new JsonObject { ["box"] = new JsonObject { ["fit"] = "none", ["anchor"] = "center" } };
                // Koharu는 보낸 틀을 지금 틀에 합친 뒤 키가 하나인지 본다: 틀 종류를 바꿀 때는 앞의 것을 null로 지운다
                if (p.At != null && isPath) frameNew["path"] = null;
                if (p.At == null && ours) frameNew["box"] = null;
                if (p.At == null && (!sameT || !sameF))
                {
                    if (isPath || ours) frameNew["path"]!["path"] = Mapped();
                    else if (shapeP is Typeset.Rect r0) frameNew["box"]!["bounds"] = new JsonObject { ["x"] = Math.Round((r0.X - tc) / p.Sx, 2), ["y"] = r0.Y, ["width"] = Math.Round(r0.W / p.Sx, 2), ["height"] = r0.H };
                }
                ops.Add(new JsonObject
                {
                    ["op"] = "update_layer", ["layer"] = p.Id,
                    ["patch"] = new JsonObject
                    {
                        ["translation"] = new JsonObject
                        {
                            ["style"] = new JsonObject
                            {
                                ["chars"] = new JsonObject { ["family"] = p.Family, ["weight"] = p.Weight, ["size"] = p.Size, ["tracking"] = trk == 0 ? null : trk },
                                ["line_height"] = ts.LineHeight, ["align"] = "center",
                            },
                            ["frame"] = frameNew,
                            ["direction"] = dir,
                        },
                    },
                });
                if (!sameT) ops[^1]["patch"]!["translation"]!["transform"] = Affine(p.Sx, tc);
            }
        }
        if (dirty) Need.Save();
        return ops;
    }

    static JsonArray Affine(double sx, double c) => new(new JsonArray(sx, 0.0, c), new JsonArray(0.0, 1.0, 0.0));

    /// <summary>글 층의 변형이 그대로이거나 Koharu Manager가 먹인 장평([[s,0,c],[0,1,0]])이면 (s, c), 사용자가 돌리거나 늘인 것이면 null.</summary>
    static (double Sx, double C)? OurSx(JsonNode? t)
    {
        if (t is not JsonArray r || r.Count == 0) return (1, 0);
        double At(int i, int j) => r.Count > i && r[i] is JsonArray a && a.Count > j ? Num(a[j]) : double.NaN;
        if (r.Count > 2 && (At(2, 0) != 0 || At(2, 1) != 0 || At(2, 2) != 1)) return null;
        double s = At(0, 0), c = At(0, 2);
        if (At(0, 1) != 0 || At(1, 0) != 0 || At(1, 1) != 1 || At(1, 2) != 0 || !(s >= Spacing.MinSx - 1e-6 && s <= Spacing.MaxSx + 1e-6)) return null;
        return s == 1 && c != 0 ? null : (s, c);
    }

    /// <summary>
    /// 원문 장평·빈틈을 재고(한 번 재면 세션에 남긴다), 블록과 글꼴을 받아 그 글꼴에 쓸 (장평, 자간)을 주는 함수를 돌려준다.
    /// FontDNA 판단이면 원문 글꼴 묶음마다 재고, 글자가 모자란 묶음은 프로젝트 전체 값을 쓴다.
    /// </summary>
    public async Task<Func<string, string, int, (double Sx, double Track)>> SpacingFor(bool byDna, CancellationToken ct)
    {
        var d = Need.Data;
        var keys = new List<string> { "*" };
        if (byDna) keys.AddRange(d.FontDnaFonts.Values.Where(v => v != "-").Distinct());
        lock (DnaGate) _dnaRender ??= new FontDna.Renderer();
        var rd = _dnaRender;
        if (keys.Any(k => !d.SourceSpacing.ContainsKey(k)))
        {
            Say("apply", "원문 장평·자간 재는 중");
            await EnsureImages(ct);
            var reads = new System.Collections.Concurrent.ConcurrentBag<(string Id, Spacing.Block B)>();
            var rf = Spacing.RefFonts.FirstOrDefault(f => System.IO.File.Exists(f.File));
            if (rf.File != null)
                await Task.Run(() => Parallel.ForEach(d.Pages, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = ct }, pg =>
                {
                    var blocks = d.Blocks.Where(b => b.Page == pg.Index && DnaWants(b)).ToList();
                    var img = Path.Combine(Need.PagesDir, pg.Image);
                    if (blocks.Count == 0 || pg.Width <= 0 || pg.Height <= 0 || string.IsNullOrEmpty(pg.Image) || !System.IO.File.Exists(img)) return;
                    var (px, pw, ph) = FontDna.LoadGray(img);
                    double sx = pw / pg.Width, sy = ph / pg.Height;
                    foreach (var b in blocks)
                        if (Spacing.Read(px, pw, ph, b.Box!.X * sx, b.Box.Y * sy, b.Box.W * sx, b.Box.H * sy, b.Source, c => rd.Box(rf.File, rf.Index, c)) is { } r) reads.Add((b.Id, r));
                }), ct);
            var all = reads.OrderBy(r => r.Id, StringComparer.Ordinal).ToList();
            foreach (var k in keys)
                d.SourceSpacing[k] = Spacing.Solve(all.Where(r => k == "*" || (d.FontDnaFonts.TryGetValue(r.Id, out var v) && v == k)).Select(r => r.B).ToList()) ?? new Spacing.Fit(1, 0, 0, 0, 0, 0);
            Need.Save();
            var f0 = d.SourceSpacing["*"];
            Say("apply", f0.Glyphs == 0 ? "원문 장평·자간: 잴 수 있는 글자가 모자라 글꼴 원래 값을 씁니다" : $"원문 장평 {f0.Sx:P0}, 글자 사이 빈틈 {f0.Gap:P0} (글자 {f0.Glyphs}개로 잼)");
        }
        var whole = d.SourceSpacing["*"];
        return (id, file, index) =>
        {
            var f = byDna && d.FontDnaFonts.TryGetValue(id, out var v) && d.SourceSpacing.TryGetValue(v, out var g) && g.Glyphs > 0 ? g : whole;
            try { return Spacing.ForFont(f, rd, file, index); } catch (InvalidOperationException) { return (1, 0); }
        };
    }

    /// <summary>
    /// 식자 글꼴 "당근 판단"일 때 블록마다 쓸 글꼴(Koharu에 넘길 가족 이름·굵기, 폭 잴 파일).
    /// 판단이 없는 블록이 있으면 먼저 판단기를 돌린다. 판단된 글꼴이 설치되지 않은 블록은 빼고(묶음 글꼴을 씀) 알린다.
    /// </summary>
    async Task<Dictionary<string, (string Family, int Weight, string File)>> CarrotFor(IEnumerable<string> ids, CancellationToken ct)
    {
        var d = Need.Data;
        var byId = d.Blocks.ToDictionary(b => b.Id);
        var list = ids.ToList();
        if (list.Any(id => !d.CarrotFonts.ContainsKey(id) && byId.TryGetValue(id, out var b) && CarrotJudge.Wants(b)))
            await JudgeFonts(false, ct);
        var map = new Dictionary<string, (string, int, string)>();
        var notInstalled = new SortedSet<string>();
        foreach (var id in list)
        {
            if (!d.CarrotFonts.TryGetValue(id, out var v) || ParseCarrot(v) is not var (font, w)) continue;
            var r = CarrotFonts.Resolve(font, w);
            if (r == null) { notInstalled.Add($"{CarrotFonts.Label(font)} {w}"); continue; }
            map[id] = r.Value;
        }
        if (notInstalled.Count > 0)
            Say("apply", $"설치되지 않은 당근 글꼴({string.Join(", ", notInstalled)})의 블록은 기본 글꼴로 놓습니다. 설정에서 설치하세요.");
        return map;
    }

    /// <summary>"글꼴 id:굵기" → (id, 굵기). 판단기가 답하지 않은 블록("-")은 null.</summary>
    public static (string Font, int Weight)? ParseCarrot(string v)
    {
        int i = v.LastIndexOf(':');
        return i > 0 && int.TryParse(v[(i + 1)..], out var w) ? (v[..i], w) : null;
    }

    /// <summary>
    /// 당근 글꼴 판단기로 이 프로젝트 블록들의 글꼴을 고른다. all이면 모두 다시, 아니면 판단이 없는 블록만 채운다.
    /// 판단기는 작품 전체를 보고 고르므로 쪽은 늘 모두 보여 준다. 판단한 블록 수를 돌려준다.
    /// </summary>
    public async Task<int> JudgeFonts(bool all, CancellationToken ct)
    {
        var d = Need.Data;
        var dir = CarrotFonts.FindDir(S.CarrotDir)
            ?? throw new InvalidOperationException("당근(CarrotMangaTranslator) 폴더를 찾지 못했습니다. 설정의 당근 글꼴에서 폴더를 고르세요.");
        await EnsureImages(ct);
        var pages = new List<CarrotJudge.JPage>();
        foreach (var pg in d.Pages)
        {
            var img = Path.Combine(Need.PagesDir, pg.Image);
            if (pg.Width <= 0 || pg.Height <= 0 || string.IsNullOrEmpty(pg.Image) || !System.IO.File.Exists(img)) continue;
            var blocks = d.Blocks.Where(b => b.Page == pg.Index && CarrotJudge.Wants(b))
                .Select(b => new CarrotJudge.JBlock(b.Id, b.Source,
                    b.Box!.X / pg.Width * 1000, b.Box.Y / pg.Height * 1000, b.Box.W / pg.Width * 1000, b.Box.H / pg.Height * 1000)).ToList();
            if (blocks.Count > 0) pages.Add(new CarrotJudge.JPage(pg.Id, img, blocks));
        }
        if (pages.Count == 0) { Say("judge", "글꼴 판단: 판단할 블록이 없습니다(가나·한자 원문 블록만 판단합니다)"); return 0; }
        Say("judge", $"글꼴 판단: 당근 판단기를 띄웁니다 ({pages.Count}쪽, {pages.Sum(p => p.Blocks.Count)}블록)");
        var r = await CarrotJudge.Run(dir, CarrotCache, pages, m => Say("judge", m), ct);
        int n = 0;
        foreach (var b in pages.SelectMany(p => p.Blocks))
        {
            if (!all && d.CarrotFonts.TryGetValue(b.Id, out var old) && old != "-") continue;
            d.CarrotFonts[b.Id] = r.TryGetValue(b.Id, out var c) ? $"{c.Font}:{c.Weight}" : "-";
            if (r.ContainsKey(b.Id)) n++;
        }
        Need.Save();
        Say("judge", $"글꼴 판단 끝: {n}블록");
        return n;
    }

    /// <summary>글꼴 판단 현황: 판단할 블록 수, 판단된 블록 수, 글꼴·굵기별 블록 수(많은 순).</summary>
    public (int Wanted, int Judged, List<(string Font, int Weight, int Count)> ByFont) CarrotSummary()
    {
        var d = Need.Data;
        var wanted = d.Blocks.Where(CarrotJudge.Wants).Select(b => b.Id).ToList();
        var got = wanted.Select(id => d.CarrotFonts.TryGetValue(id, out var v) ? ParseCarrot(v) : null).Where(x => x != null).Select(x => x!.Value).ToList();
        var by = got.GroupBy(x => x).Select(g => (g.Key.Font, g.Key.Weight, g.Count())).OrderByDescending(x => x.Item3).ToList();
        return (wanted.Count, got.Count, by);
    }

    // ------------------------------------------------------------ FontDNA 판단 (식자 글꼴 "FontDNA 판단")
    /// <summary>FontDNA 모델 폴더(Koharu-Manager.exe 옆 Koharu-Manager-models): glyphdna.onnx와 모델 실행 라이브러리.</summary>
    public string FontDnaDir { get; set; } = OldOr("Koharu-Manager-models", "KoharuPick-models", "glyphdna.onnx");
    /// <summary>후보 글꼴 색인(Koharu-Manager.exe 옆). 설치 글꼴이 바뀌면 바뀐 것만 다시 잰다.</summary>
    public string FontDnaIndexPath { get; set; } = Path.Combine(ExeDir, "Koharu-Manager-fontdna-index.json");
    /// <summary>실행 파일 옆 폴더. 새 이름 폴더에 그 파일이 없고 예전 이름(KoharuPick) 폴더에 있으면 예전 폴더를 쓴다.</summary>
    static string OldOr(string name, string oldName, string file) =>
        !System.IO.File.Exists(Path.Combine(ExeDir, name, file)) && System.IO.File.Exists(Path.Combine(ExeDir, oldName, file))
            ? Path.Combine(ExeDir, oldName) : Path.Combine(ExeDir, name);
    static string ExeDir => Path.GetDirectoryName(Environment.ProcessPath) ?? AppContext.BaseDirectory;
    public string FontDnaModel => Path.Combine(FontDnaDir, "glyphdna.onnx");

    static FontDna.Engine? _dnaEngine;
    static FontDna.Renderer? _dnaRender;
    static FontDna.Index? _dnaIndex;
    static readonly object DnaGate = new();

    (FontDna.Engine, FontDna.Renderer) Dna()
    {
        lock (DnaGate)
        {
            if (!System.IO.File.Exists(FontDnaModel))
                throw new InvalidOperationException($"FontDNA 모델이 없습니다: {FontDnaModel}");
            FontDna.Engine.UseNativeDir(FontDnaDir);
            _dnaEngine ??= new FontDna.Engine(FontDnaModel);
            _dnaRender ??= new FontDna.Renderer();
            return (_dnaEngine, _dnaRender);
        }
    }

    /// <summary>판단할 블록: 효과음이 아닌 글 블록이고, 원문에 가나·한자·로마자·한글이 있는 것.</summary>
    public static bool DnaWants(BlockInfo b) =>
        !b.IsSfx && (b.Role is "" or "text") && b.Box != null && !string.IsNullOrWhiteSpace(b.Source) && FontDna.ScriptOf(b.Source) != null;

    /// <summary>후보 색인을 만든다(rebuild면 설치 글꼴 목록을 새로 읽는다). 같은 글꼴 파일은 예전 값을 다시 쓴다.</summary>
    public Task<FontDna.Index> FontDnaIndex(bool rebuild, CancellationToken ct) => Task.Run(() =>
    {
        lock (DnaGate)
        {
            if (!rebuild && _dnaIndex != null) return _dnaIndex;
            var (eng, rd) = Dna();
            if (!rebuild && System.IO.File.Exists(FontDnaIndexPath))
            {
                try
                {
                    var old = FontDna.Index.FromJson(System.IO.File.ReadAllText(FontDnaIndexPath));
                    if (old.ModelSha256 == eng.ModelSha256 && old.WordsSha256 == FontDna.WordsSha256(FontDna.BuiltinWords()) && old.Faces.Count > 0)
                        return _dnaIndex = old;
                }
                catch { }
            }
            Say("judge", "FontDNA: 설치 글꼴을 읽는 중");
            var faces = FontDna.SystemCandidates(rd, rebuild);
            Say("judge", $"FontDNA: 한글이 있는 설치 글꼴 {faces.Count}개로 후보 색인을 만드는 중");
            var fontsDir = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
            _dnaIndex = FontDna.BuildIndex(eng, rd, faces, fontsDir, FontDna.BuiltinWords(), FontDnaIndexPath, m => Say("judge", "FontDNA: " + m), ct);
            return _dnaIndex;
        }
    }, ct);

    /// <summary>
    /// FontDNA로 이 프로젝트 블록들의 글꼴을 고른다. 원문 모양이 비슷한 블록끼리 묶어 묶음마다 한 글꼴로 정하므로 늘 모든 블록을 다시 본다.
    /// 판단한 블록 수를 돌려준다.
    /// </summary>
    public async Task<int> JudgeFontDna(CancellationToken ct)
    {
        var d = Need.Data;
        await EnsureImages(ct);
        var idx = FontDna.HangulOnly(await FontDnaIndex(false, ct));
        if (idx.Faces.Count == 0) throw new InvalidOperationException("한글이 있는 설치 글꼴이 없습니다.");
        var fontsDir = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
        var (eng, _) = Dna();
        var scores = new List<FontDna.BlockScores>();
        var wanted = d.Blocks.Where(DnaWants).ToList();
        if (wanted.Count == 0) { Say("judge", "FontDNA: 판단할 블록이 없습니다"); return 0; }
        int done = 0;
        await Task.Run(() =>
        {
            foreach (var pg in d.Pages)
            {
                ct.ThrowIfCancellationRequested();
                var blocks = wanted.Where(b => b.Page == pg.Index).ToList();
                var img = Path.Combine(Need.PagesDir, pg.Image);
                if (blocks.Count == 0 || pg.Width <= 0 || pg.Height <= 0 || string.IsNullOrEmpty(pg.Image) || !System.IO.File.Exists(img)) continue;
                var (px, pw, ph) = FontDna.LoadGray(img);
                double sx = pw / pg.Width, sy = ph / pg.Height;
                foreach (var b in blocks)
                {
                    var r = FontDna.BlockResult(eng, px, pw, ph, b.Box!.X * sx, b.Box.Y * sy, b.Box.W * sx, b.Box.H * sy, b.Source, 3, out int gl, out _);
                    if (r == null) continue;
                    var rk = FontDna.Rank(new[] { r }, FontDna.ScriptOf(b.Source) ?? "han", idx, top: int.MaxValue);
                    scores.Add(new FontDna.BlockScores(b.Id, b.InBalloon ? "balloon" : "other", gl, rk.Candidates, r.Emb));
                }
                done++;
                if (done % 10 == 0) Say("judge", $"FontDNA: 쪽 {done}/{d.Pages.Count}");
            }
        }, ct);
        var (pick, lead) = FontDna.Decide(scores, sameStyle: 0.85);
        d.SourceSpacing.Clear();   // 묶음이 바뀌므로 장평·자간도 다시 잰다
        foreach (var b in wanted)
            d.FontDnaFonts[b.Id] = pick.TryGetValue(b.Id, out var c)
                ? $"{c.Family}\t{c.Weight ?? 400}\t{(Path.IsPathRooted(c.File) ? c.File : Path.Combine(fontsDir, c.File))}\t{c.Index}"
                : "-";
        Need.Save();
        Say("judge", $"FontDNA 판단 끝: {pick.Count}/{wanted.Count}블록, 묶음 {lead.Count}개 ({string.Join(", ", lead.Values.Select(l => $"{l.Family} {l.Weight}").Distinct())})");
        return pick.Count;
    }

    /// <summary>"가족\t굵기\t파일\t번호" → 값. 판단 못 한 블록("-")은 null.</summary>
    public static (string Family, int Weight, string File, int Index)? ParseDna(string v)
    {
        var p = v.Split('\t');
        return p.Length == 4 && int.TryParse(p[1], out var w) && int.TryParse(p[3], out var i) ? (p[0], w, p[2], i) : null;
    }

    /// <summary>식자 글꼴 "FontDNA 판단"일 때 블록마다 쓸 글꼴. 판단이 없는 블록이 있으면 먼저 판단한다. 글꼴 파일이 없어진 블록은 뺀다.</summary>
    async Task<Dictionary<string, (string Family, int Weight, string File, int Index)>> FontDnaFor(IEnumerable<string> ids, CancellationToken ct)
    {
        var d = Need.Data;
        var byId = d.Blocks.ToDictionary(b => b.Id);
        var list = ids.ToList();
        if (list.Any(id => !d.FontDnaFonts.ContainsKey(id) && byId.TryGetValue(id, out var b) && DnaWants(b)))
            await JudgeFontDna(ct);
        var map = new Dictionary<string, (string, int, string, int)>();
        var gone = new SortedSet<string>();
        foreach (var id in list)
        {
            if (!d.FontDnaFonts.TryGetValue(id, out var v) || ParseDna(v) is not var (fam, w, file, i)) continue;
            if (!System.IO.File.Exists(file)) { gone.Add(fam); continue; }
            map[id] = (fam, w, file, i);
        }
        if (gone.Count > 0) Say("apply", $"FontDNA가 고른 글꼴({string.Join(", ", gone)}) 파일이 없어 그 블록은 기본 글꼴로 놓습니다. 설정에서 다시 판단하세요.");
        return map;
    }

    /// <summary>FontDNA 판단 현황: 판단할 블록 수, 판단된 블록 수, 글꼴·굵기별 블록 수(많은 순).</summary>
    public (int Wanted, int Judged, List<(string Family, int Weight, int Count)> ByFont) FontDnaSummary()
    {
        var d = Need.Data;
        var wanted = d.Blocks.Where(DnaWants).Select(b => b.Id).ToList();
        var got = wanted.Select(id => d.FontDnaFonts.TryGetValue(id, out var v) ? ParseDna(v) : null).Where(x => x != null).Select(x => x!.Value).ToList();
        var by = got.GroupBy(x => (x.Family, x.Weight)).Select(g => (g.Key.Family, g.Key.Weight, g.Count())).OrderByDescending(x => x.Item3).ToList();
        return (wanted.Count, got.Count, by);
    }

    /// <summary>후보 색인 현황(설정 화면): 모델 유무, 색인 파일, 후보 수(한글 있는 것), 가나·한자 기준값이 있는 후보 수.</summary>
    public (bool Model, string IndexPath, int Faces, int Kana, int Han, DateTime? Built) FontDnaState()
    {
        int n = 0, k = 0, h = 0; DateTime? built = null;
        if (System.IO.File.Exists(FontDnaIndexPath))
        {
            built = System.IO.File.GetLastWriteTime(FontDnaIndexPath);
            try
            {
                var idx = FontDna.HangulOnly(_dnaIndex ?? FontDna.Index.FromJson(System.IO.File.ReadAllText(FontDnaIndexPath)));
                n = idx.Faces.Count; k = idx.Faces.Count(f => f.Scripts.GetValueOrDefault("kana") != null); h = idx.Faces.Count(f => f.Scripts.GetValueOrDefault("han") != null);
            }
            catch { }
        }
        return (System.IO.File.Exists(FontDnaModel), FontDnaIndexPath, n, k, h, built);
    }

    /// <summary>남겨 둔 Koharu 모양으로 되돌리는 패치(없던 값은 null로 지워 Koharu 기본값으로).</summary>
    static JsonObject RestoreLook(JsonNode? look, string? pagePath, bool nowBox)
    {
        var st = look?["style"]; var fr = look?["frame"];
        var t = new JsonObject
        {
            ["style"] = new JsonObject
            {
                ["chars"] = new JsonObject
                {
                    ["family"] = st?["chars"]?["family"]?.DeepClone(), ["weight"] = st?["chars"]?["weight"]?.DeepClone(), ["size"] = st?["chars"]?["size"]?.DeepClone(),
                    ["tracking"] = st?["chars"]?["tracking"]?.DeepClone(),
                },
                ["line_height"] = st?["line_height"]?.DeepClone(), ["align"] = st?["align"]?.DeepClone(),
            },
        };
        if (fr?["path"] is JsonObject p)
            t["frame"] = new JsonObject { ["path"] = new JsonObject { ["inset"] = p["inset"]?.DeepClone(), ["fit"] = p["fit"]?.DeepClone(), ["anchor"] = p["anchor"]?.DeepClone() } };
        else if (fr?["box"] is JsonObject bx)
            t["frame"] = new JsonObject { ["box"] = new JsonObject { ["fit"] = bx["fit"]?.DeepClone(), ["anchor"] = bx["anchor"]?.DeepClone() } };
        if (nowBox && fr?["path"] is JsonObject) t["frame"]!["box"] = null;   // 세로 글 상자를 지우고 말풍선 틀로
        // 장평을 풀고 틀을 쪽 좌표로 되돌린다
        t["transform"] = look?["transform"]?.DeepClone() ?? Affine(1, 0);
        if (fr?["path"] is JsonObject && !string.IsNullOrEmpty(pagePath)) t["frame"]!["path"]!["path"] = pagePath;
        else if (fr?["box"]?["bounds"] is JsonObject b0) t["frame"]!["box"]!["bounds"] = b0.DeepClone();
        return t;
    }

    static double Num(JsonNode? n) =>
        n is JsonValue v && (v.TryGetValue<double>(out var d) || (v.TryGetValue<int>(out var i) && (d = i) == i)) ? d : double.NaN;
    static string? Str(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    /// <summary>식자 방식을 바꾼다(다음 반영·미리 보기부터).</summary>
    public void SetTypeset(string mode)
    {
        if (!Typeset.Modes.Contains(mode)) throw new InvalidOperationException("모르는 식자 방식: " + mode);
        Need.Data.Typeset = mode; Need.Save();
    }

    /// <summary>식자 글꼴 묶음을 바꾼다(다음 반영·미리 보기부터).</summary>
    public void SetTypesetFont(string id)
    {
        if (!S.Typeset.Fonts.Any(f => f.Id == id)) throw new InvalidOperationException("모르는 글꼴 묶음: " + id);
        Need.Data.TypesetFont = id; Need.Save();
    }

    /// <summary>내보낸 결과. Folders는 나눠 쓴 하위 폴더 수(한 폴더에 썼으면 0), Note는 사용자에게 알릴 것.</summary>
    public sealed record Exported(string Path, int Files, int Changed, int Folders, string? Note);

    // ---------- 원본 압축 파일의 하위 폴더(SourceFolders.cs) ----------
    string FoldersName => DataStore.ProjectDir(Need.Key) + "folders.json";

    /// <summary>쪽 id → 원본 압축 파일에서 있던 하위 폴더. 폴더가 하나뿐인 원본이면 빈 표, 아직 알아내지 못했으면 null.</summary>
    Dictionary<string, string>? Folders() => Store.Get<Dictionary<string, string>>(FoldersName);

    /// <summary>쪽을 막 불러온 뒤에 부른다: 원본을 적어 두고, 압축 파일이면 쪽마다 있던 폴더를 적어 둔다. 알아내지 못해도 넘어간다(내보낼 때 다시 해 본다).</summary>
    public async Task Imported(string source, CancellationToken ct)
    {
        if (Record is { } rec) { rec.Source = source; Store.PutProject(rec); }
        if (!File.Exists(source) || !SourceFolders.IsArchive(source)) return;
        try { await LearnFolders(source, false, ct); }
        catch (Exception) when (!ct.IsCancellationRequested) { }
    }

    /// <summary>원본 압축 파일의 목록과 지금 쪽을 맞춰 쪽마다 있던 폴더를 적어 둔다. 못 하면 까닭. picked는 사용자가 고른 파일(폴더가 하나뿐이어도 이 프로젝트의 원본이 맞는지 본다).</summary>
    async Task<string?> LearnFolders(string source, bool picked, CancellationToken ct)
    {
        List<SourceFolders.Member> members;
        try { members = await Task.Run(() => SourceFolders.Read(source), ct); }
        catch (Exception e) when (e is not OperationCanceledException) { return "원본 압축 파일의 목록을 읽지 못했습니다: " + e.Message; }
        bool many = members.Select(m => m.Folder).Distinct(StringComparer.OrdinalIgnoreCase).Count() > 1;
        var map = new Dictionary<string, string>();
        if (many || picked)
        {
            Say("read", "원본의 폴더 구조와 맞추는 중");
            var list = (await Koharu.Summary(K, ct)).PageList; var pages = new List<PageInfo>();
            foreach (var pg in list) pages.Add((await Koharu.ReadPage(K, pages.Count, pg.id, ct)).page);
            if (SourceFolders.Match(members, pages) is not { } found) return "쪽 수·이름·순서가 원본 압축 파일과 다릅니다";
            if (many) map = found;
        }
        Store.Put(FoldersName, map);
        return null;
    }

    /// <summary>이 프로젝트를 만든 원본 경로. 불러올 때 적은 것, 없으면 번들에 든 것, 모르면 빈 글.</summary>
    string KnownSource() => Record?.Source is { Length: > 0 } s ? s : Bundles.Of(Store, Need.Key)?.Items.First(i => i.Key == Need.Key).Source ?? "";

    /// <summary>
    /// 내보내기 전에 원본 압축 파일을 사용자에게 물어야 하는지: "missing" 원본이 있던 자리에 없음, "unknown" 원본을 모르는데 떨어진 쪽끼리 이름이 같아
    /// 여러 폴더가 합쳐진 것으로 보임, 빈 글이면 묻지 않는다.
    /// </summary>
    public string AskSource()
    {
        if (Folders() != null) return "";
        if (KnownSource() is { Length: > 0 } src) return SourceFolders.IsArchive(src) && !File.Exists(src) && !Directory.Exists(src) ? "missing" : "";
        var seen = new HashSet<string>(); var last = "";
        foreach (var name in Need.Data.Pages.Select(p => p.Name).Where(n => n.Length > 0))
        {
            if (name != last && !seen.Add(name)) return "unknown";   // 이어진 같은 이름은 긴 그림을 나눈 쪽이다
            last = name;
        }
        return "";
    }

    /// <summary>내보내기 전에 쪽마다 있던 폴더를 알아낸다. 한 폴더에 내보내게 되면 그 까닭. 사용자가 고른 파일이 이 프로젝트의 원본이 아니면 오류.</summary>
    async Task<string?> FindFolders(string? picked, CancellationToken ct)
    {
        if (Folders() != null) return null;
        var src = picked ?? KnownSource();
        if (!SourceFolders.IsArchive(src) || !File.Exists(src)) return null;
        await EnsureSame(ct);
        if (await LearnFolders(src, picked != null, ct) is not { } why) return null;
        if (picked != null) throw new InvalidOperationException("고른 압축 파일로 폴더 구조를 알 수 없어 내보내지 않았습니다. " + why);
        return "하위 폴더로 나누지 못해 한 폴더에 내보냈습니다. " + why;
    }

    /// <summary>
    /// JPG 내보내기. mode: "none" destRoot에 바로, "folder" destRoot 안에 프로젝트 이름 폴더를 만들어 그 안에, "zip" destRoot에 프로젝트 이름 zip 하나.
    /// 같은 이름의 폴더·파일이 있으면 이름 뒤에 _yyyy-MM-dd_HH-mm-ss를 붙인다. 내보내기 전에 반영부터 한다(바뀐 것이 없으면 0블록).
    /// 이름은 연결할 때 알아낸 .khr 파일 이름. 그 파일을 모르면 projectsDir의 .khr에서 프로젝트 id를 찾아 그 파일 이름을 쓴다.
    /// 원본 압축 파일에 하위 폴더가 여럿이면 그 폴더 그대로 나눠 쓴다. source는 원본을 몰라 사용자가 고른 압축 파일(AskSource).
    /// 바로 내보낼 때 그 하위 폴더에 이미 파일이 있으면(풀어 둔 원본일 수 있다) overwrite에 폴더 이름들을 주고 묻는다. false면 내보내지 않는다.
    /// </summary>
    public async Task<Exported> ExportProject(string destRoot, string mode, int quality, string projectsDir, CancellationToken ct, string? source = null, Func<IReadOnlyList<string>, bool>? overwrite = null)
    {
        if (mode is not ("none" or "folder" or "zip")) throw new ArgumentException("모르는 내보내기 방식: " + mode);
        var note = await FindFolders(source, ct);
        if (mode == "none" && overwrite != null && Folders() is { } map)
        {
            var used = map.Values.Where(f => f.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)
                .Where(f => Path.Combine(destRoot, f) is var d && Directory.Exists(d) && Directory.EnumerateFiles(d).Any()).ToList();
            if (used.Count > 0 && !overwrite(used)) throw new InvalidOperationException("내보내지 않았습니다. 다른 폴더를 고르거나 저장 방식을 바꾸세요.");
        }
        var (changed, _) = await Apply(ct);
        async Task<Exported> Out(string path, string dir)
        {
            var (n, folders, loose) = await ExportJpg(dir, quality, ct);
            if (loose > 0) note = $"원본 압축 파일에 없던 {loose}쪽은 하위 폴더 밖에 넣었습니다";
            return new Exported(path, n, changed, folders, note);
        }
        if (mode == "none") return await Out(destRoot, destRoot);
        if (mode == "folder")
        {
            var folder = ExportTarget(destRoot, projectsDir, Project?.Id ?? "", "", OpenName());
            return await Out(folder, folder);
        }
        var zip = ExportTarget(destRoot, projectsDir, Project?.Id ?? "", ".zip", OpenName());
        var tmp = Path.Combine(Path.GetTempPath(), "Koharu-Manager-export-" + Guid.NewGuid().ToString("N"));
        try
        {
            var done = await Out(zip, tmp);
            Say("export", "zip 파일 만드는 중");
            var part = zip + ".part";
            if (File.Exists(part)) File.Delete(part);
            System.IO.Compression.ZipFile.CreateFromDirectory(tmp, part, System.IO.Compression.CompressionLevel.Fastest, false);
            File.Move(part, zip);
            return done;
        }
        finally { try { if (Directory.Exists(tmp)) Directory.Delete(tmp, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    }

    /// <summary>연결한 프로젝트의 파일 이름(확장자 뺌). 파일 자리를 모르면 null. projects 폴더 밖(저장 폴더)에 있어도 안다.</summary>
    string? OpenName() => Record is { File.Length: > 0 } r && System.IO.File.Exists(r.File) ? Path.GetFileNameWithoutExtension(r.File) : null;

    /// <summary>destRoot\프로젝트 이름+ext, 같은 이름의 폴더나 파일이 있으면 destRoot\프로젝트 이름_yyyy-MM-dd_HH-mm-ss+ext.</summary>
    public static string ExportTarget(string destRoot, string projectsDir, string id, string ext, string? known = null)
    {
        var name = SafeName(known ?? FindProjectName(projectsDir, id) ?? "") is { Length: > 0 } nm ? nm : "프로젝트 " + (id.Length > 8 ? id[..8] : id);
        var path = Path.Combine(destRoot, name + ext);
        if (Directory.Exists(path) || File.Exists(path)) path = Path.Combine(destRoot, $"{name}_{DateTime.Now:yyyy-MM-dd_HH-mm-ss}{ext}");
        return path;
    }

    /// <summary>projectsDir의 .khr(또는 그 -wal) 안에서 프로젝트 id를 찾아 파일 이름(확장자 뺌)을 준다. 여럿이면 가장 최근에 쓴 것, 없으면 null.</summary>
    public static string? FindProjectName(string projectsDir, string id) =>
        FindProjectFile(projectsDir, id) is { } f ? Path.GetFileNameWithoutExtension(f) : null;

    /// <summary>projectsDir의 .khr(또는 그 -wal) 안에서 글(프로젝트 id나 첫 쪽 id)을 찾아 파일 전체 경로를 준다. 여럿이면 가장 최근에 쓴 것.</summary>
    public static string? FindProjectFile(string projectsDir, string id)
    {
        if (string.IsNullOrEmpty(id) || !Directory.Exists(projectsDir)) return null;
        DateTime Last(FileInfo f) { var w = new FileInfo(f.FullName + "-wal"); return w.Exists && w.LastWriteTime > f.LastWriteTime ? w.LastWriteTime : f.LastWriteTime; }
        var hits = new List<FileInfo>();
        foreach (var f in new DirectoryInfo(projectsDir).GetFiles("*.khr"))
        {
            if (!f.Name.EndsWith(".khr", StringComparison.OrdinalIgnoreCase)) continue;   // "*.khr"은 .khr-wal도 고른다
            if (IsProject(f.FullName, id)) hits.Add(f);
        }
        return hits.OrderByDescending(Last).Select(h => h.FullName).FirstOrDefault();
    }

    /// <summary>이 .khr이 그 프로젝트인지: 글(프로젝트 id나 첫 쪽 id)이 파일 안에 있는지 본다. 읽지 못하면 false.</summary>
    public static bool IsProject(string khr, string id)
    {
        if (string.IsNullOrEmpty(id)) return false;
        var pat = System.Text.Encoding.ASCII.GetBytes(id);
        try
        {
            // id는 project 표에 있어 파일 앞쪽(64KB 안)에 있다. 새 프로젝트는 아직 -wal에만 있을 수 있다.
            return FileHas(khr, pat, 4L << 20) || (System.IO.File.Exists(khr + "-wal") && FileHas(khr + "-wal", pat, long.MaxValue));
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    static bool FileHas(string file, byte[] pat, long limit)
    {
        using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16);
        var buf = new byte[(1 << 20) + pat.Length];
        int keep = 0; long read = 0;
        while (read < limit)
        {
            int n = fs.Read(buf, keep, buf.Length - keep);
            if (n <= 0) return false;
            read += n;
            int len = keep + n;
            if (buf.AsSpan(0, len).IndexOf(pat) >= 0) return true;
            keep = Math.Min(pat.Length - 1, len);
            Buffer.BlockCopy(buf, len - keep, buf, 0, keep);
        }
        return false;
    }

    /// <summary>폴더 이름에 못 쓰는 글자를 _로 바꾸고 끝의 점·공백을 뗀다.</summary>
    static string SafeName(string s)
    {
        var bad = Path.GetInvalidFileNameChars();
        var t = new string(s.Select(c => bad.Contains(c) ? '_' : c).ToArray()).Trim().TrimEnd('.', ' ');
        return t;
    }

    /// <summary>
    /// 아직 안 지운 블록의 글자를 지운 뒤 JPG로 내보낸다. 원본의 하위 폴더를 알면 폴더마다 코하루의 내보내기를 한 번씩 부른다
    /// (한 번에 하나만 되고, 이름이 겹칠 때 붙는 -1은 부를 때마다 새로 센다). 내보낸 파일 수, 나눈 폴더 수, 원본에 없던 쪽 수.
    /// </summary>
    async Task<(int Files, int Folders, int Loose)> ExportJpg(string dest, int quality, CancellationToken ct)
    {
        var current = await Koharu.CurrentBlocks(K, Need.Data.Pages.Select(p => p.Id), ct);
        await CleanMissing(current, "export", ct);
        async Task<int> One(string dir, IEnumerable<string>? pages)
        {
            Directory.CreateDirectory(dir);
            var args = new JsonObject
            {
                ["destination"] = dir,
                ["format"] = new JsonObject { ["images"] = new JsonObject { ["jpeg"] = new JsonObject { ["quality"] = quality } } },
            };
            if (pages != null) args["pages"] = new JsonArray(pages.Select(p => (JsonNode)p).ToArray());
            var ans = await K.CallText("export", args, 1800, ct);
            try { return (JsonNode.Parse(ans) as JsonArray)?.Count ?? 0; } catch { return 0; }
        }
        int n = 0, folders = 0, loose = 0;
        if (Folders() is { Count: > 0 } map)
        {
            var ids = (await Koharu.Summary(K, ct)).PageList.Select(p => p.id).ToList();
            loose = ids.Count(id => !map.ContainsKey(id));
            // 윈도는 폴더 이름의 대소문자를 가리지 않는다. 같은 폴더가 되는 것은 한 번에 내보내야 서로 덮어쓰지 않는다
            var groups = ids.GroupBy(id => map.GetValueOrDefault(id, ""), StringComparer.OrdinalIgnoreCase).ToList();
            folders = groups.Count(g => g.Key.Length > 0);
            for (int i = 0; i < groups.Count; i++)
            {
                Say("export", $"JPG 내보내는 중 · 폴더 {i + 1}/{groups.Count}");
                n += await One(Path.Combine(dest, groups[i].Key), groups[i]);
            }
        }
        else
        {
            Say("export", "JPG 내보내는 중");
            n = await One(dest, null);
        }
        Say("export", $"내보내기 끝: {n}개");
        return (n, folders, loose);
    }
}

/// <summary>Koharu에 연결됐지만 열린 프로젝트가 없거나 쪽이 없다.</summary>
public sealed class NoProjectException : InvalidOperationException
{
    public NoProjectException() : base("코하루에 열린 프로젝트가 없거나 쪽이 없습니다") { }
}
