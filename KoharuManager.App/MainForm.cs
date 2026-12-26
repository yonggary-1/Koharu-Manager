using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using KoharuManager.Core;

namespace KoharuManager.App;

/// <summary>창 껍데기: WebView2에 화면(ui\)을 띄우고, 화면의 요청을 핵심 처리(KoharuManager.Core)로 넘긴다.</summary>
public sealed class MainForm : Form
{
    readonly WebView2 _web = new() { Dock = DockStyle.Fill };
    readonly Settings _settings;
    readonly DataStore _store;
    /// <summary>데이터 파일을 처음 만들며 예전 설정·작업을 옮겨 담은 결과(화면에 한 번 알린다).</summary>
    readonly Migrate.Result? _migrated;
    readonly Pipeline _pipe;
    CancellationTokenSource? _job;

    static readonly JsonSerializerOptions J = Settings.Json;
    /// <summary>번역 모델은 3개까지 고른다.</summary>
    const int MaxModels = 3;

    /// <summary>Koharu 설치 폴더(koharu.exe가 있는 곳, 이 실행 파일의 폴더).</summary>
    readonly string _koharuDir;
    List<FoundModel>? _found;

    public MainForm(string koharuDir)
    {
        _koharuDir = koharuDir;
        Text = "Koharu Manager " + typeof(MainForm).Assembly.GetName().Version?.ToString(2);
        using (var ico = typeof(MainForm).Assembly.GetManifestResourceStream("app.ico"))
            if (ico != null) Icon = new Icon(ico);
        Width = 1600; Height = 1000;
        // 이보다 작으면 안쪽 창의 버튼과 글 칸이 다 들어가지 않는다(사용자 지시 2026-12-25). 윈도 화면 배율만큼 키운다
        MinimumSize = SizeFromClientSize(LogicalToDeviceUnits(new Size(900, 640)));
        StartPosition = FormStartPosition.CenterScreen;
        Controls.Add(_web);
        var baseDir = HomeDir();
        // 설정과 프로젝트별 작업은 실행 파일 옆 데이터 파일 하나에 둔다(2026-12-16 사용자 결정)
        var exeDir = Path.GetDirectoryName(Environment.ProcessPath) ?? AppContext.BaseDirectory;
        var dataFile = Path.Combine(exeDir, "Koharu-Manager.data");
        // 예전 이름(KoharuPick)으로 쓰던 데이터 파일이 있으면 처음 한 번 복사해 이어 쓴다(예전 파일은 그대로 둔다)
        var oldData = Path.Combine(exeDir, "KoharuPick.data");
        if (!File.Exists(dataFile) && File.Exists(oldData)) File.Copy(oldData, dataFile);
        _store = DataStore.Open(dataFile);
        if (!_store.Exists)
            _migrated = Migrate.Run(_store, Path.Combine(baseDir, "settings.json"), ProjectsDir);
        try { Bundles.MoveOld(_store); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }   // 못 옮기면 다음에 켤 때 다시 한다
        _settings = _store.LoadSettings();
        _pipe = new Pipeline(_settings, _store) { ProjectsDir = ProjectsDir };
        _pipe.Progress += (stage, msg) => Post(new JsonObject { ["event"] = "progress", ["stage"] = stage, ["msg"] = msg });
        Load += async (_, _) => await InitWeb(baseDir);
        FormClosing += OnClosing;
    }

    bool _closeReady;

    /// <summary>
    /// 창을 닫을 때: 작업 중이면 멈추고 닫을지 묻는다. 화면에서 치던 글과 보던 쪽을 저장한 뒤 닫는다.
    /// </summary>
    async void OnClosing(object? sender, FormClosingEventArgs e)
    {
        if (_closeReady) { _job?.Cancel(); return; }
        if (_job != null && MessageBox.Show(this, "작업이 진행 중입니다. 멈추고 닫을까요?\n(고른 것과 직접 고친 글은 저장돼 있습니다)",
                "Koharu Manager", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
        { e.Cancel = true; return; }
        e.Cancel = true; _closeReady = true;
        try
        {
            if (_web.CoreWebView2 != null)
            {
                await _web.CoreWebView2.ExecuteScriptAsync("window.flushBeforeClose && window.flushBeforeClose()");
                await Task.Delay(500);   // 화면이 보낸 저장 요청을 처리할 틈
            }
        }
        catch { }
        // 끌 때 지금 프로젝트 작업을 데이터 파일에 저장한다
        try { _pipe.Session?.Flush(); } catch { }
        Close();
    }

    string ProjectsDir => Path.Combine(_koharuDir, "projects");

    /// <summary>JPG를 나눠 넣을 하위 폴더에 이미 파일이 있을 때 그대로 내보낼지 묻는다(작업 스레드에서 부름).</summary>
    bool AskOverwrite(IReadOnlyList<string> folders) => Invoke(() => MessageBox.Show(this,
        "고른 폴더 안의 다음 하위 폴더에 이미 파일이 있습니다. 이름이 같은 파일은 새로 내보낸 것으로 바뀝니다.\n\n"
        + string.Join("\n", folders.Take(8)) + (folders.Count > 8 ? $"\n… 모두 {folders.Count}개" : "") + "\n\n계속할까요?",
        "JPG 내보내기", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes);

    // 파일·폴더 고르기 창이 마지막 폴더를 용도마다 따로 기억하게 하는 번호(윈도가 이 번호로 저장한다).
    // 없으면 윈도가 프로그램 하나로 묶어 기억해, 내보낸 뒤 불러오기를 누르면 내보낸 폴더가 나온다(사용자 지적 2026-12-24). 번호를 바꾸면 기억이 지워진다.
    static readonly Guid LoadDialog = new("6b1f0d52-3c0e-4a57-9d2b-5f0f3a7c1e01");
    static readonly Guid ExportDialog = new("6b1f0d52-3c0e-4a57-9d2b-5f0f3a7c1e02");
    static readonly Guid CarrotDialog = new("6b1f0d52-3c0e-4a57-9d2b-5f0f3a7c1e03");
    static readonly Guid SaveDialog = new("6b1f0d52-3c0e-4a57-9d2b-5f0f3a7c1e05");
    static readonly Guid GlossaryDialog = new("6b1f0d52-3c0e-4a57-9d2b-5f0f3a7c1e04");   // LinguaGacha와 주고받는 원문·용어집

    /// <summary>
    /// 화면(ui\)과 화면 엔진 저장소가 있는 곳. 실행 파일이 koharu.exe 옆에 있으면 그 아래 Koharu-Manager,
    /// 아니면(빌드 폴더에서 바로 켤 때) 실행 파일 폴더. 예전 settings.json도 여기서 찾아 데이터 파일로 옮긴다.
    /// </summary>
    static string HomeDir()
    {
        var exeDir = Path.GetDirectoryName(Environment.ProcessPath) ?? AppContext.BaseDirectory;
        var tool = Path.Combine(exeDir, "Koharu-Manager");
        return Directory.Exists(Path.Combine(tool, "ui")) ? tool : exeDir;
    }

    async Task InitWeb(string baseDir)
    {
        // 화면 엔진 저장소(화면의 작은 기억: 쪽 목록 열림 등). 예전 work\.webview가 있으면 옮겨 쓴다.
        var web = Path.Combine(baseDir, "webview");
        var oldWeb = Path.Combine(baseDir, "work", ".webview");
        if (!Directory.Exists(web) && Directory.Exists(oldWeb)) try { Directory.Move(oldWeb, web); } catch { }
        var env = await CoreWebView2Environment.CreateAsync(null, web);
        await _web.EnsureCoreWebView2Async(env);
        var cw = _web.CoreWebView2;
        Directory.CreateDirectory(DataStore.CacheRoot);
        cw.SetVirtualHostNameToFolderMapping("manager.ui", Path.Combine(baseDir, "ui"), CoreWebView2HostResourceAccessKind.Allow);
        cw.SetVirtualHostNameToFolderMapping("manager.work", DataStore.CacheRoot, CoreWebView2HostResourceAccessKind.Allow);
        cw.Settings.AreDefaultContextMenusEnabled = true;
        cw.Settings.IsZoomControlEnabled = false;
        cw.WebMessageReceived += async (_, e) => await OnMessage(e.WebMessageAsJson, Dropped(e));
        cw.Navigate("https://manager.ui/index.html");
    }

    void Post(JsonNode msg)
    {
        var json = msg.ToJsonString(J);
        if (InvokeRequired) BeginInvoke(() => _web.CoreWebView2?.PostWebMessageAsJson(json));
        else _web.CoreWebView2?.PostWebMessageAsJson(json);
    }

    static JsonNode? ToNode(object? o) => o == null ? null : JsonSerializer.SerializeToNode(o, J);

    /// <summary>화면에 떨군 파일·폴더의 전체 경로(화면은 이름만 알고 경로는 모른다).</summary>
    static string[] Dropped(CoreWebView2WebMessageReceivedEventArgs e) =>
        e.AdditionalObjects?.OfType<CoreWebView2File>().Select(f => f.Path).Where(p => p.Length > 0).ToArray() ?? Array.Empty<string>();

    /// <summary>떨군 것의 경로(OnMessage가 넣음).</summary>
    static string[] Paths(JsonObject a) => a["paths"] is JsonArray p ? p.Select(x => x!.GetValue<string>()).ToArray() : Array.Empty<string>();

    async Task OnMessage(string json, string[] dropped)
    {
        var msg = JsonNode.Parse(json)!;
        var id = msg["id"]?.GetValue<int>() ?? 0;
        var cmd = msg["cmd"]?.GetValue<string>() ?? "";
        var a = msg["args"] as JsonObject ?? new JsonObject();
        try
        {
            if (dropped.Length > 0) a["paths"] = ToNode(dropped);
            var result = await Dispatch(cmd, a);
            Post(new JsonObject { ["id"] = id, ["ok"] = true, ["result"] = result });
        }
        catch (OperationCanceledException)
        {
            Post(new JsonObject { ["id"] = id, ["ok"] = false, ["error"] = "멈춤" });
        }
        catch (Exception e)
        {
            Post(new JsonObject { ["id"] = id, ["ok"] = false, ["error"] = e.Message });
        }
    }

    /// <summary>
    /// 오래 걸리는 일은 한 번에 하나만. 멈춤 버튼은 이것을 취소한다.
    /// same이면 먼저 Koharu에 열린 프로젝트가 Koharu Manager에서 연 것과 같은지 보고, 다르면 아무것도 하지 않는다.
    /// 끝나면 프로젝트 작업을 데이터 파일에 저장한다(번역·반영 같은 긴 작업의 결과를 잃지 않게).
    /// </summary>
    async Task<JsonNode?> Long(Func<CancellationToken, Task<JsonNode?>> work, bool same = true)
    {
        if (_job != null) throw new InvalidOperationException("다른 작업이 진행 중");
        _job = new CancellationTokenSource();
        try
        {
            var ct = _job.Token;
            return await Task.Run(async () =>
            {
                if (same) await _pipe.EnsureSame(ct);
                try { return await work(ct); }
                finally { try { _pipe.Session?.Flush(); } catch { } }
            });
        }
        finally { _job.Dispose(); _job = null; }
    }

    Session S => _pipe.Session ?? throw new InvalidOperationException("먼저 프로젝트를 열어야 함");

    /// <summary>설정 화면의 당근 글꼴 칸: 당근 폴더, 굵기별 설치 상태, 이 프로젝트의 글꼴 판단 현황.</summary>
    JsonObject CarrotInfo(List<CarrotFonts.Status> st)
    {
        var o = new JsonObject
        {
            ["dir"] = CarrotFonts.FindDir(_settings.CarrotDir), ["fontDir"] = CarrotFonts.FontDir,
            ["fonts"] = CarrotFonts.ToJson(st), ["missing"] = st.Count(s => s.State == "missing"),
        };
        if (_pipe.Session != null)
        {
            var (wanted, judged, by) = _pipe.CarrotSummary();
            o["wanted"] = wanted; o["judged"] = judged;
            o["byFont"] = new JsonArray(by.Select(x => (JsonNode)new JsonObject
                { ["label"] = CarrotFonts.Label(x.Font), ["weight"] = x.Weight, ["count"] = x.Count }).ToArray());
        }
        return o;
    }

    /// <summary>설정 화면의 FontDNA 칸: 모델·후보 색인 상태, 이 프로젝트의 판단 현황.</summary>
    JsonObject FontDnaInfo()
    {
        var (model, path, faces, kana, han, built) = _pipe.FontDnaState();
        var o = new JsonObject
        {
            ["model"] = model, ["modelPath"] = _pipe.FontDnaModel, ["indexPath"] = path, ["faces"] = faces, ["kana"] = kana, ["han"] = han,
            ["built"] = built?.ToString("yyyy-MM-dd HH:mm"),
        };
        if (_pipe.Session != null)
        {
            var (wanted, judged, by) = _pipe.FontDnaSummary();
            o["wanted"] = wanted; o["judged"] = judged;
            o["byFont"] = new JsonArray(by.Select(x => (JsonNode)new JsonObject { ["label"] = x.Family, ["weight"] = x.Weight, ["count"] = x.Count }).ToArray());
        }
        return o;
    }

    string WorkUrl(string file) =>
        $"https://manager.work/{Uri.EscapeDataString(_pipe.Project!.Key)}/pages/{Uri.EscapeDataString(file)}";

    /// <summary>연 프로젝트의 요약([코하루 연결]과 번들의 [열기]가 화면에 돌려주는 것).</summary>
    JsonNode Connected(Koharu.ProjectSummary p)
    {
        var d = _pipe.Session!.Data;
        return new JsonObject
        {
            ["koharu"] = _pipe.K.ServerVersion, ["pages"] = p.Pages, ["blocks"] = p.Blocks, ["translated"] = p.Translated,
            ["stage"] = d.Stage, ["sessionBlocks"] = d.Blocks.Count, ["models"] = ToNode(d.Models),
            ["name"] = _pipe.Record?.Name ?? "", ["file"] = _pipe.Record?.File ?? "", ["bundle"] = Bundles.Of(_store, p.Key)?.Name,
        };
    }

    static JsonNode OneNode(string path) => new JsonObject { ["path"] = path, ["name"] = Path.GetFileName(path) };

    static string Bid(JsonObject a) => a["id"]!.GetValue<string>();
    /// <summary>번들을 고치는 요청: 배치 실행 같은 긴 작업 중에는 받지 않는다.</summary>
    void Idle() { if (_job != null) throw new InvalidOperationException("다른 작업이 진행 중: 끝나거나 멈춘 뒤 고치세요"); }
    string BidIdle(JsonObject a) { Idle(); return Bid(a); }

    /// <summary>번들 창에 적은 이름·메모·용어집을 번들에 넣는다.</summary>
    static void FillBundle(Bundle b, JsonObject a)
    {
        if (a["name"]?.GetValue<string>().Trim() is { Length: > 0 } nm) b.Name = nm;
        b.Memo = a["memo"]?.GetValue<string>() ?? "";
        b.Glossary = Session.ParseGlossary(a["glossary"]?.GetValue<string>() ?? "");
        b.Names = Session.ParseGlossary(a["names"]?.GetValue<string>() ?? "");
        b.CollectNames = a["collect"]?.GetValue<bool>() ?? true;
    }

    /// <summary>화면에 보낼 번들. full이면 메모·용어집·파일 목록까지.</summary>
    JsonObject BundleNode(Bundle g, bool full)
    {
        var stamp = Bundles.Stamp(g);
        var o = new JsonObject { ["id"] = g.Id, ["name"] = g.Name, ["total"] = g.Items.Count, ["done"] = g.Items.Count(i => i.State == "done") };
        if (!full) return o;
        o["memo"] = g.Memo; o["glossary"] = Session.GlossaryText(g.Glossary); o["names"] = Session.GlossaryText(g.Names); o["collect"] = g.CollectNames;
        o["items"] = new JsonArray(g.Items.Select(i => (JsonNode)new JsonObject
        {
            ["id"] = i.Id, ["name"] = i.Name, ["source"] = i.Source, ["kind"] = i.Kind, ["pages"] = i.Pages, ["error"] = i.Error,
            // 매니저가 도중에 꺼져 "번역 중"으로 남은 것은 멈춘 것이다
            ["state"] = i.State is "running" or "reading" && _job == null ? "stopped" : i.State,
            ["stale"] = i.State == "done" && i.Stamp != stamp, ["made"] = i.Key.Length > 0,
        }).ToArray());
        return o;
    }

    /// <summary>번들에 파일을 넣는다. id가 없으면(새 번들 창) 이때 번들을 만든다. 넣을 것을 찾지 못하면 아무것도 만들지 않는다.</summary>
    async Task<JsonNode> AddToBundle(JsonObject a, string[] paths)
    {
        var items = await Task.Run(() => Bundles.Expand(paths));
        Idle();
        if (items.Count == 0) return new JsonObject { ["found"] = 0, ["added"] = 0 };
        int n = 0;
        var o = BundleNode(a["id"] == null
            ? Bundles.Create(_store, b => { FillBundle(b, a); n = Bundles.AddItems(b, items); })
            : Bundles.Edit(_store, Bid(a), b => n = Bundles.AddItems(b, items)), true);
        o["found"] = items.Count; o["added"] = n;
        return o;
    }

    Batch NewBatch() => new(_pipe, Path.Combine(_koharuDir, "koharu.exe"))
    {
        Changed = id => Post(new JsonObject { ["event"] = "bundle", ["bundle"] = BundleNode(Bundles.Get(_store, id), true) }),
        Say = m => Post(new JsonObject { ["event"] = "progress", ["stage"] = "batch", ["msg"] = _pipe.Prefix + m }),
    };

    /// <summary>[용어집 만들기]가 도는 동안의 모델 요청 통로. 거르기·검수·나누기는 화면의 makeGlossary(ui\glossary.js)가 한다.</summary>
    sealed record Thinking(Func<string, CancellationToken, Task<string?>> Ask, TaskCompletionSource<JsonNode?> Done, CancellationToken Ct);
    volatile Thinking? _think;

    /// <summary>원문을 화면에 넘기고 결과를 기다린다. 화면은 glossaryAsk로 묻고 glossaryDone으로 끝낸다. 멈추면 바로 그만둔다.</summary>
    async Task<JsonNode?> Think(List<GlossEntry> have, string[] lines, Func<string, CancellationToken, Task<string?>> ask, CancellationToken ct)
    {
        var done = new TaskCompletionSource<JsonNode?>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var stop = ct.Register(() => done.TrySetCanceled(ct));
        _think = new Thinking(ask, done, ct);
        try
        {
            Post(new JsonObject
            {
                ["event"] = "glossary", ["lines"] = ToNode(lines), ["have"] = ToNode(have),
                ["source"] = _settings.SourceLanguage, ["target"] = _settings.TargetLanguage,
            });
            return await done.Task;
        }
        finally { _think = null; }
    }

    /// <summary>모델에 여러 개를 한꺼번에 묻는다. id → 답. 답을 받지 못한 것은 뺀다.</summary>
    async Task<JsonNode> GlossaryAsk(JsonArray requests, string say)
    {
        var t = _think ?? throw new OperationCanceledException();
        var res = new JsonObject(); int done = 0;
        void Tell() => Post(new JsonObject { ["event"] = "progress", ["stage"] = "batch", ["msg"] = $"{say} {done}/{requests.Count}" });
        Tell();
        await Task.WhenAll(requests.Select(async q =>
        {
            string? text = null;
            try { text = await t.Ask(q!["prompt"]!.GetValue<string>(), t.Ct); }
            catch (Exception) when (!t.Ct.IsCancellationRequested) { }   // 이 요청만 버린다(화면이 나눠서 다시 묻는다)
            done++;   // 화면 스레드에서만 돌아온다
            if (text != null) res[q!["id"]!.GetValue<string>()] = text;
            Tell();
        }));
        return res;
    }

    async Task<JsonNode?> Dispatch(string cmd, JsonObject a)
    {
        switch (cmd)
        {
            case "init":
            {
                // 켤 때: 데이터 파일의 프로젝트 중 Koharu 프로젝트 파일이 없어진 것을 알려 지울지 묻게 한다
                var missing = await Task.Run(() => Migrate.MissingProjects(_store, ProjectsDir, _settings.SaveDir));
                var last = Migrate.LastOpened(_store)?.Key;   // 마지막으로 연 프로젝트가 지워졌으면 화면이 따로 알린다(사용자 지시 2026-12-24)
                return new JsonObject
                {
                    ["prevKeys"] = ToNode(_settings.PrevKeys),
                    ["nextKeys"] = ToNode(_settings.NextKeys),
                    ["pageSkipKeys"] = ToNode(_settings.PageSkipKeys),
                    ["rescanKeys"] = ToNode(_settings.RescanKeys),
                    ["addBlockKeys"] = ToNode(_settings.AddBlockKeys),
                    ["models"] = ToNode(_settings.Models.Select(m => m.Name)),
                    ["dataFile"] = _store.Path,
                    ["saveDir"] = _settings.SaveDir, ["projectsDir"] = ProjectsDir,
                    ["version"] = typeof(MainForm).Assembly.GetName().Version?.ToString(2) ?? "",
                    ["missing"] = ToNode(missing.Select(m => new { m.Key, m.Name, m.File, m.Saved, Last = m.Key == last })),
                    ["migrated"] = _migrated == null ? null : ToNode(new { _migrated.Settings, _migrated.Projects, _migrated.Found, _migrated.Missing }),
                };
            }
            case "dropProjects":
            {
                if (_job != null) throw new InvalidOperationException("다른 작업이 진행 중");
                var keys = a["keys"]!.AsArray().Select(x => x!.GetValue<string>()).Where(k => k != _pipe.Session?.Key).ToList();
                foreach (var k in keys)
                {
                    _store.DropProject(k);
                    try { Directory.Delete(Path.Combine(DataStore.CacheRoot, k), true); } catch { }
                }
                _store.Flush();
                return keys.Count;
            }
            case "connect":
                return await Long(async ct =>
                {
                    // Koharu가 꺼져 있으면 켠다. 연결은 됐는데 열린 프로젝트가 없으면 오류가 아니라 안내로 돌려준다
                    var started = await KoharuApp.EnsureRunning(Path.Combine(_koharuDir, "koharu.exe"), _pipe.K,
                        m => Post(new JsonObject { ["event"] = "progress", ["stage"] = "read", ["msg"] = m }), ct);
                    Koharu.ProjectSummary p;
                    try { p = await _pipe.Connect(ct); }
                    catch (NoProjectException) { return new JsonObject { ["noProject"] = true, ["started"] = started }; }
                    return Connected(p);
                }, same: false);
            // ---------- 번들 없이 파일 하나만 번역 ----------
            case "pickOne":
            {
                using var dlg = new OpenFileDialog { Title = "번역할 파일", ClientGuid = LoadDialog, Filter = Bundles.DialogFilter };
                return dlg.ShowDialog(this) == DialogResult.OK ? OneNode(dlg.FileName) : null;
            }
            case "dropOne":   // 여러 개를 떨구면 번역할 수 있는 것 중 첫째만
            {
                var paths = Paths(a);
                var first = await Task.Run(() => paths.Select(p => Bundles.Expand(new[] { p }).FirstOrDefault()).FirstOrDefault(i => i != null));
                return OneNode((first ?? throw new InvalidOperationException("번역할 수 있는 파일이 아닙니다. 압축 파일·PDF·그림을 넣으세요")).Source);
            }
            case "koharuOn": return KoharuApp.IsRunning();
            case "oneRun":
                return await Long(async ct =>
                {
                    var (p, existed, warning) = await NewBatch().RunOne(a["path"]!.GetValue<string>(), ct);
                    var o = Connected(p).AsObject();
                    o["existed"] = existed; o["warning"] = warning;
                    return o;
                }, same: false);
            // ---------- 번들(여러 파일 묶음, Bundles.cs)과 배치 실행(Batch.cs) ----------
            case "bundles": return new JsonArray(Bundles.All(_store).Select(g => (JsonNode)BundleNode(g, false)).ToArray());
            case "bundle": return BundleNode(Bundles.Get(_store, Bid(a)), true);
            case "bundleSave":
                return BundleNode(Bundles.Edit(_store, BidIdle(a), b => FillBundle(b, a)), true);
            case "bundleDrop": Bundles.Drop(_store, BidIdle(a)); return null;
            case "bundleRemove":
                return BundleNode(Bundles.Edit(_store, BidIdle(a), g => g.Items.RemoveAll(i => i.Id == a["item"]!.GetValue<string>())), true);
            case "bundleAddFolder":
            {
                Idle();
                using var dlg = new FolderBrowserDialog { Description = "번들에 넣을 폴더", ClientGuid = LoadDialog, UseDescriptionForTitle = true };
                return dlg.ShowDialog(this) == DialogResult.OK ? await AddToBundle(a, new[] { dlg.SelectedPath }) : null;
            }
            case "bundleAddFiles":
            {
                Idle();
                using var dlg = new OpenFileDialog { Title = "번들에 넣을 파일", ClientGuid = LoadDialog, Multiselect = true, Filter = Bundles.DialogFilter };
                return dlg.ShowDialog(this) == DialogResult.OK ? await AddToBundle(a, dlg.FileNames) : null;
            }
            case "bundleAddDropped":   // 번들 창에 떨군 폴더·파일(사용자 지시 2026-12-25)
                Idle();
                return await AddToBundle(a, Paths(a));
            case "bundleRun":
                return await Long(async ct =>
                {
                    var r = await NewBatch().Run(Bid(a), a["redo"]?.GetValue<bool>() ?? false, ct);
                    return new JsonObject { ["done"] = r.Done, ["errors"] = ToNode(r.Errors), ["warning"] = r.Warning };
                }, same: false);
            // [용어집 만들기](사용자 결정 2026-12-24 "매니저에 넣어"): 원문 읽기 → 모델로 만들기 → 번들 용어집에 더하기까지 한 번에. 적어 둔 용어는 바꾸지 않는다
            case "bundleUnread": return NewBatch().Unread(Bid(a));
            case "bundleGlossaryMake":
            {
                var id = BidIdle(a);
                return await Long(async ct =>
                {
                    var r = await NewBatch().MakeGlossary(id, (lines, ask) => Think(Bundles.Get(_store, id).Glossary, lines, ask, ct), ct);
                    var (list, skipped) = Bundles.Clean((r.Result?["entries"]?.AsArray() ?? new JsonArray()).Select(e =>
                        (e!["src"]!.GetValue<string>(), e["dst"]!.GetValue<string>(), e["info"]?.GetValue<string>() ?? "")));
                    int added = 0;
                    if (list.Count > 0) Bundles.Edit(_store, id, b => (added, _) = Bundles.AddGlossary(b, list, false));
                    return new JsonObject
                    {
                        ["added"] = added, ["skipped"] = skipped, ["failed"] = r.Result?["failed"]?.GetValue<int>() ?? 0, ["asks"] = r.Result?["asks"]?.DeepClone() ?? new JsonArray(),
                        ["files"] = r.Source.Files, ["lines"] = r.Source.Lines, ["errors"] = ToNode(r.Source.Errors), ["warning"] = r.Source.Warning,
                    };
                }, same: false);
            }
            case "glossaryAsk": return await GlossaryAsk(a["requests"]!.AsArray(), a["say"]?.GetValue<string>() ?? "");
            case "glossaryDone":
                if (a["error"]?.GetValue<string>() is { } why) _think?.Done.TrySetException(new InvalidOperationException(why));
                else _think?.Done.TrySetResult(a["result"]?.DeepClone());
                return null;
            case "bundleGlossaryFix":   // 표기가 갈려 물은 것 중 사용자가 고른 것. dst가 비면 지운다
                return BundleNode(Bundles.Edit(_store, BidIdle(a), b =>
                {
                    foreach (var f in a["fixes"]!.AsArray())
                    {
                        string src = f!["src"]!.GetValue<string>(), dst = f["dst"]!.GetValue<string>();
                        if (dst.Length == 0) b.Glossary.RemoveAll(x => x.Src == src);
                        else if (b.Glossary.FirstOrDefault(x => x.Src == src) is { } e) e.Dst = dst;
                        else b.Glossary.Add(new GlossEntry { Src = src, Dst = dst });
                    }
                }), true);
            // LinguaGacha에서 만들 때: 원문을 내보내고, 만든 용어집을 들여온다
            case "bundleSourcePath":
            {
                using var dlg = new SaveFileDialog
                {
                    Title = "LinguaGacha에 넣을 원문을 저장할 곳", ClientGuid = GlossaryDialog, Filter = "텍스트 파일|*.txt", DefaultExt = "txt",
                    FileName = Bundles.SafeName(Bundles.Get(_store, BidIdle(a)).Name) + ".txt",
                };
                return dlg.ShowDialog(this) == DialogResult.OK ? dlg.FileName : null;
            }
            case "bundleSource":
                return await Long(async ct =>
                {
                    var r = await NewBatch().ExportSource(Bid(a), a["path"]!.GetValue<string>(), ct);
                    return new JsonObject { ["files"] = r.Files, ["lines"] = r.Lines, ["errors"] = ToNode(r.Errors), ["warning"] = r.Warning };
                }, same: false);
            case "bundleGlossary":   // 고른 파일을 읽어 보여 줄 것만 돌려준다(아직 바꾸지 않음)
            {
                var b = Bundles.Get(_store, BidIdle(a));
                using var dlg = new OpenFileDialog { Title = "LinguaGacha에서 내보낸 용어집", ClientGuid = GlossaryDialog, Filter = "용어집|*.json" };
                if (dlg.ShowDialog(this) != DialogResult.OK) return null;
                var (list, skipped) = Bundles.ReadGlossary(dlg.FileName);
                var mine = b.Glossary.GroupBy(x => x.Src).ToDictionary(x => x.Key, x => x.First().Dst);
                return new JsonObject
                {
                    ["text"] = Session.GlossaryText(list), ["count"] = list.Count, ["skipped"] = skipped,
                    ["differ"] = new JsonArray(list.Where(e => mine.TryGetValue(e.Src, out var d) && d != e.Dst)
                        .Select(e => (JsonNode)new JsonObject { ["src"] = e.Src, ["mine"] = mine[e.Src], ["dst"] = e.Dst }).ToArray()),
                };
            }
            case "bundleGlossaryAdd":
            {
                int added = 0, changed = 0;
                var o = BundleNode(Bundles.Edit(_store, BidIdle(a), b =>
                    (added, changed) = Bundles.AddGlossary(b, Session.ParseGlossary(a["text"]!.GetValue<string>()), a["replace"]?.GetValue<bool>() ?? false)), true);
                o["added"] = added; o["changed"] = changed;
                return o;
            }
            case "bundleOpen":
                return await Long(async ct => Connected(await NewBatch().OpenWork(Bid(a), a["item"]!.GetValue<string>(), ct)), same: false);
            case "pending":
            {
                var (translated, need, full, choices) = _pipe.Pending();
                return new JsonObject { ["translated"] = translated, ["need"] = need, ["full"] = full, ["choices"] = choices };
            }
            case "startAll":
                return await Long(async ct => { var warn = await _pipe.StartAll(a["all"]?.GetValue<bool>() ?? false, ct); return new JsonObject { ["warning"] = warn }; });
            case "closeProject":
                if (_job != null) throw new InvalidOperationException("다른 작업이 진행 중: 멈춘 뒤 닫으세요");
                return _pipe.Close();
            case "refreshRead":
                return await Long(async ct =>
                {
                    var r = await _pipe.ReadFresh(ct);
                    return new JsonObject
                    {
                        ["any"] = r.Any, ["changed"] = r.Changed, ["added"] = r.Added, ["removed"] = r.Removed, ["lost"] = r.Lost,
                        ["texts"] = r.Texts, ["dirs"] = r.Dirs, ["boxes"] = r.Boxes, ["asks"] = JsonSerializer.SerializeToNode(r.Asks, J),
                    };
                });
            case "refreshApply": return _pipe.ApplyFresh(a["koharu"]?.AsArray().Select(x => x!.GetValue<string>()).ToHashSet());
            case "addBlock":
                return await Long(async ct =>
                {
                    var bx = a["box"]!;
                    var b = await _pipe.AddBlock(a["page"]!.GetValue<int>(),
                        new Box { X = bx["x"]!.GetValue<double>(), Y = bx["y"]!.GetValue<double>(), W = bx["w"]!.GetValue<double>(), H = bx["h"]!.GetValue<double>() },
                        a["vertical"]?.GetValue<bool>() ?? true, a["text"]?.GetValue<string>(), ct);
                    return new JsonObject { ["id"] = b.Id, ["source"] = b.Source };
                });
            case "setSource":
                return await Long(async ct =>
                {
                    var b = await _pipe.SetSource(a["block"]!.GetValue<string>(), a["text"]!.GetValue<string>(), ct);
                    return new JsonObject { ["id"] = b.Id, ["source"] = b.Source };
                });
            case "rescanInfo":
                return new JsonObject { ["threshold"] = KoharuApp.TextThreshold(), ["config"] = KoharuApp.ConfigPath };
            case "rescan":
                return await Long(async ct =>
                {
                    var pages = a["pages"] is JsonArray pa ? pa.Select(x => x!.GetValue<int>()).ToList() : null;
                    var r = await _pipe.Rescan(a["threshold"]!.GetValue<double>(), pages, ct);
                    return new JsonObject { ["found"] = r.Found, ["added"] = r.Added, ["overlap"] = r.Overlap, ["missed"] = r.Missed,
                        ["ids"] = new JsonArray(r.AddedIds.Select(x => (JsonNode)x).ToArray()), ["warning"] = r.Warning };
                });
            case "removeAdded":
                return await Long(async ct => { await _pipe.RemoveAdded(a["block"]!.GetValue<string>(), ct); return null; });
            case "refreshDrop": _pipe.DropFresh(); return null;
            case "cancel": _job?.Cancel(); return null;
            case "reset":
                if (_job != null) throw new InvalidOperationException("다른 작업이 진행 중: 멈춘 뒤 리셋하세요");
                S.Clear();
                return null;
            case "data":
            {
                S.FillMarks();   // 새로 넣거나 원문이 바뀐 기호 블록
                var d = S.Data;
                var o = JsonSerializer.SerializeToNode(d, J)!.AsObject();
                foreach (var k in new[] { "written", "koharuFrames", "shapes", "koharuLook", "verticalBoxes" }) o.Remove(k);   // 화면이 쓰지 않는 것
                foreach (var pg in o["pages"]!.AsArray()) pg!["url"] = WorkUrl(pg["image"]!.GetValue<string>());
                var byId = d.Blocks.ToDictionary(b => b.Id);
                foreach (var bn in o["blocks"]!.AsArray())
                {
                    var b = byId[bn!["id"]!.GetValue<string>()];
                    bn["skipped"] = S.Skipped(b); bn["inBalloon"] = b.InBalloon; bn["isSfx"] = b.IsSfx; bn["isMarks"] = b.IsMarks;
                }
                o["undo"] = S.UndoCount;
                o["typesetFonts"] = new JsonArray(_settings.Typeset.Fonts.Select(f => (JsonNode)new JsonObject { ["id"] = f.Id, ["label"] = f.Label }).ToArray());
                return o;
            }
            case "save":
                // 쪽을 넘길 때는 메모리에만, [저장]·끄기 직전에는(flush) 데이터 파일까지
                if (a["page"] is JsonNode lastPg) S.Data.LastPage = lastPg.GetValue<int>();
                if (a["flush"]?.GetValue<bool>() == true) S.Flush(); else S.Save();
                return null;
            case "choose":
                S.SetChoice(a["block"]!.GetValue<string>(), a["pick"]?.GetValue<int>() ?? 0, a["custom"]?.GetValue<string>());
                return null;
            case "find":
                return ToNode(S.Find(a["q"]?.GetValue<string>() ?? "", a["field"]?.GetValue<string>() ?? "translation",
                    a["regex"]?.GetValue<bool>() ?? false, a["repl"]?.GetValue<string>()));
            case "replace":
            {
                var blocks = a["blocks"]!.AsArray().Select(x => x!.GetValue<string>()).ToList();
                var q = a["q"]!.GetValue<string>(); var r = a["repl"]?.GetValue<string>() ?? "";
                var n = S.Replace(q, r, a["regex"]?.GetValue<bool>() ?? false, blocks, $"{q} → {r}");
                return new JsonObject { ["changed"] = n, ["undo"] = S.UndoCount };
            }
            case "undo":
                return new JsonObject { ["label"] = S.Undo(), ["undo"] = S.UndoCount };
            case "work":
            {
                var d = S.Data;
                return new JsonObject
                {
                    ["memo"] = d.Memo, ["glossary"] = Session.GlossaryText(d.Glossary), ["skipSfx"] = d.SkipSfx,
                    ["bundle"] = Bundles.Of(_store, S.Key)?.Name,
                    ["blocks"] = d.Blocks.Count, ["outside"] = d.Blocks.Count(b => !b.InBalloon), ["sfx"] = d.Blocks.Count(b => b.IsSfx),["skipped"] = d.Blocks.Count(b => S.Skipped(b)),
                };
            }
            case "saveWork":
            {
                var d = S.Data;
                d.Memo = a["memo"]?.GetValue<string>() ?? "";
                d.Glossary = Session.ParseGlossary(a["glossary"]?.GetValue<string>() ?? "");
                d.SkipSfx = a["skipSfx"]?.GetValue<bool>() ?? true;
                S.Save();
                return new JsonObject { ["glossary"] = d.Glossary.Count, ["skipped"] = d.Blocks.Count(b => S.Skipped(b)) };
            }
            case "skip":
            {
                var v = a["skip"];
                S.SetSkip(a["block"]!.GetValue<string>(), v == null || v.GetValueKind() == JsonValueKind.Null ? null : v.GetValue<bool>());
                return null;
            }
            case "marks":
                // [문장기호 번역]: 문장 기호만 있는 블록을 번역에 넣거나 다시 뺀다
                S.SetMarks(a["on"]!.GetValue<bool>());
                return null;
            case "direction":
                // 번역 쓰기 방향을 손으로 정함(없으면 자동)
                S.SetDirection(a["block"]!.GetValue<string>(), a["dir"]?.GetValue<string>());
                return null;
            case "directions":
                // [모두 세로로]·[모두 가로로]: 여러 블록의 방향을 한꺼번에 정함(없으면 자동)
                S.SetDirections(a["blocks"]!.AsArray().Select(x => x!.GetValue<string>()), a["dir"]?.GetValue<string>());
                return null;
            case "preview":
                return await Long(async ct => (JsonNode)WorkUrl(await _pipe.PreviewPage(a["page"]!.GetValue<int>(), ct)));
            case "zoom":
                return await Long(async ct => (JsonNode)WorkUrl(await _pipe.Zoom(a["block"]!.GetValue<string>(), a["original"]?.GetValue<bool>() ?? true, ct)));
            case "apply":
                return await Long(async ct => { var (n, c) = await _pipe.Apply(ct); return (JsonNode)new JsonObject { ["changed"] = n, ["cleaned"] = c }; });
            case "export":
                return await Long(async ct =>
                {
                    var r = await _pipe.ExportProject(a["dest"]!.GetValue<string>(), a["mode"]?.GetValue<string>() ?? "none",
                        a["quality"]?.GetValue<int>() ?? 92, ProjectsDir, ct, a["source"]?.GetValue<string>(), AskOverwrite);
                    return new JsonObject { ["path"] = r.Path, ["files"] = r.Files, ["changed"] = r.Changed, ["folders"] = r.Folders, ["note"] = r.Note };
                });
            case "exportAsk": return _pipe.AskSource();   // 원본 압축 파일을 물어야 하는지(하위 폴더 복원)
            case "pickSource":
            {
                using var dlg = new OpenFileDialog { Title = "이 프로젝트를 만든 원본 압축 파일", ClientGuid = LoadDialog, Filter = SourceFolders.DialogFilter };
                return dlg.ShowDialog(this) == DialogResult.OK ? dlg.FileName : null;
            }
            case "legalText":
            {
                // 설정의 라이선스 칸: 함께 넣은 라이선스 전문과 다른 저작물 고지를 보여 준다
                var file = a["what"]?.GetValue<string>() switch { "license" => "LICENSE", "notices" => "THIRD_PARTY_NOTICES.md", _ => throw new ArgumentException("모르는 항목") };
                var path = Path.Combine(HomeDir(), file);
                return File.Exists(path) ? await File.ReadAllTextAsync(path) : throw new InvalidOperationException("파일을 찾지 못했습니다: " + path);
            }
            case "pickFolder":
            {
                using var dlg = new FolderBrowserDialog { Description = "JPG를 내보낼 폴더", ClientGuid = ExportDialog, UseDescriptionForTitle = true };
                return dlg.ShowDialog(this) == DialogResult.OK ? dlg.SelectedPath : null;
            }
            case "models":
            {
                // PC에서 번역 모델 찾기(Koharu 먼저, 그다음 프로그램 이름 순)
                var (found, sources) = await Task.Run(() => ModelScan.Find(_koharuDir));
                _found = found;
                return new JsonObject
                {
                    ["found"] = ToNode(found.Select(m => new { m.Program, m.Name, m.File, m.Size })),
                    ["sources"] = ToNode(sources),
                    ["selected"] = ToNode(_settings.Models.Select(m => new { m.Name, m.File, Missing = !File.Exists(m.File) })),
                    ["max"] = MaxModels,
                };
            }
            case "saveModels":
            {
                // 고른 순서대로 3개까지. 이미 있던 모델은 서버 추가 인자(ExtraArgs)를 이어 쓴다.
                var files = a["files"]!.AsArray().Select(x => x!.GetValue<string>()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                if (files.Count > MaxModels) throw new InvalidOperationException($"번역 모델은 {MaxModels}개까지 고를 수 있음");
                var list = new List<ModelEntry>();
                foreach (var f in files)
                {
                    var old = _settings.Models.FirstOrDefault(m => string.Equals(m.File, f, StringComparison.OrdinalIgnoreCase));
                    var fm = _found?.FirstOrDefault(m => string.Equals(m.File, f, StringComparison.OrdinalIgnoreCase));
                    if (fm == null && old == null) throw new InvalidOperationException("찾은 모델 목록에 없는 파일: " + f);
                    list.Add(new ModelEntry
                    {
                        Name = fm?.Name ?? old!.Name, Program = fm?.Program ?? old!.Program, File = f, ExtraArgs = old?.ExtraArgs ?? "",
                    });
                }
                _settings.Models = list;
                _settings.Save();
                return ToNode(list.Select(m => m.Name));
            }
            case "typeset":
                if (_job != null) throw new InvalidOperationException("다른 작업이 진행 중: 끝난 뒤 바꾸세요");
                _pipe.SetTypeset(a["mode"]!.GetValue<string>());
                return null;
            case "typesetSmall":
                return new JsonObject { ["small"] = ToNode(S.Data.TypesetSmall), ["vertical"] = ToNode(S.Data.TypesetVertical), ["kept"] = _pipe.Kept.Count };
            case "carrotFonts":
            {
                bool update = a["update"]?.GetValue<bool>() ?? false;
                return CarrotInfo(await Task.Run(() => CarrotFonts.Check(update)));
            }
            case "installCarrotFonts":
            {
                if (_job != null) throw new InvalidOperationException("다른 작업이 진행 중: 끝난 뒤 설치하세요");
                var dir = CarrotFonts.FindDir(_settings.CarrotDir) ?? throw new InvalidOperationException("당근(CarrotMangaTranslator) 폴더를 찾지 못했습니다.");
                var (n, errors, st) = await Task.Run(() =>
                {
                    var miss = CarrotFonts.Check().Where(s => s.State == "missing").Select(s => s.Face).ToList();
                    var (n, errors) = CarrotFonts.Install(dir, miss);
                    return (n, errors, CarrotFonts.Check(true));
                });
                var o = CarrotInfo(st);
                o["installed"] = n; o["errors"] = ToNode(errors);
                return o;
            }
            case "pickCarrotDir":
            {
                using var dlg = new FolderBrowserDialog { Description = "당근(CarrotMangaTranslator) 설치 폴더", ClientGuid = CarrotDialog, UseDescriptionForTitle = true };
                if (dlg.ShowDialog(this) != DialogResult.OK) return null;
                if (!CarrotFonts.IsCarrotDir(dlg.SelectedPath))
                    throw new InvalidOperationException("당근 폴더가 아닙니다(resources\\app.asar가 없음): " + dlg.SelectedPath);
                _settings.CarrotDir = dlg.SelectedPath; _settings.Save();
                return dlg.SelectedPath;
            }
            // 새 프로젝트를 둘 폴더(사용자 지시 2026-12-26). 고르기만 하고, 설정 창의 [저장]을 누르면 saveDir로 정한다. 빈 글이면 코하루의 projects 폴더
            case "pickSaveDir":
            {
                using var dlg = new FolderBrowserDialog { Description = "새 프로젝트를 저장할 폴더", ClientGuid = SaveDialog, UseDescriptionForTitle = true };
                if (dlg.ShowDialog(this) != DialogResult.OK) return null;
                return Batch.CheckSaveDir(dlg.SelectedPath);
            }
            case "saveDir":
            {
                if (_job != null) throw new InvalidOperationException("다른 작업이 진행 중: 저장 폴더는 끝난 뒤 바꾸세요");
                var dir = a["dir"]!.GetValue<string>();
                if (dir.Length > 0) dir = Batch.CheckSaveDir(dir);
                _settings.SaveDir = dir; _settings.Save();
                return dir;
            }
            case "spacing":
            {
                // 장평·자간 맞추기 켬/끔(on이 있으면 저장)과 이 프로젝트에서 잰 값. remeasure면 다음 식자 때 다시 잰다.
                if (a["on"] != null || a["remeasure"] != null)
                {
                    if (_job != null) throw new InvalidOperationException("다른 작업이 진행 중: 끝난 뒤 바꾸세요");
                    if (a["on"] is { } on) { _settings.Typeset.MatchSpacing = on.GetValue<bool>(); _settings.Save(); }
                    if (a["remeasure"] != null && _pipe.Session != null) { S.Data.SourceSpacing.Clear(); S.Save(); }
                }
                var o = new JsonObject { ["on"] = _settings.Typeset.MatchSpacing, ["open"] = _pipe.Session != null };
                if (_pipe.Session != null && S.Data.SourceSpacing.TryGetValue("*", out var f))
                { o["glyphs"] = f.Glyphs; o["sx"] = f.Sx; o["gap"] = f.Gap; }
                return o;
            }
            case "fontDna":
                return FontDnaInfo();
            case "fontDnaIndex":
                return await Long(async ct => { await _pipe.FontDnaIndex(true, ct); return FontDnaInfo(); }, same: false);
            case "judgeFontDna":
                return await Long(async ct => (JsonNode)await _pipe.JudgeFontDna(ct));
            case "judgeFonts":
                return await Long(async ct => (JsonNode)await _pipe.JudgeFonts(true, ct));
            case "typesetFont":
                if (_job != null) throw new InvalidOperationException("다른 작업이 진행 중: 끝난 뒤 바꾸세요");
                _pipe.SetTypesetFont(a["id"]!.GetValue<string>());
                return null;
            case "pageSkip":
            {
                S.SetPageSkip(a["page"]!.GetValue<int>(), a["skip"]!.GetValue<bool>());
                return ToNode(S.Data.SkipPages);
            }
            case "saveKeys":
            {
                List<string> Keys(string name) => a[name]!.AsArray().Select(x => x!.GetValue<string>()).ToList();
                _settings.PrevKeys = Keys("prevKeys"); _settings.NextKeys = Keys("nextKeys");
                _settings.PageSkipKeys = Keys("pageSkipKeys"); _settings.RescanKeys = Keys("rescanKeys"); _settings.AddBlockKeys = Keys("addBlockKeys");
                _settings.Save();
                return null;
            }
            default:
                throw new InvalidOperationException("모르는 요청: " + cmd);
        }
    }
}
