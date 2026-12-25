using System.Diagnostics;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace KoharuManager.Core;

/// <summary>
/// 직접 짠 번역 엔진. llama-server의 /v1/chat/completions에 바로 묻는다.
/// - 대화 기록을 쌓지 않는다. 요청마다 [앞 내용 몇 줄 + 번역할 말풍선 묶음] 하나.
/// - 묶음은 쪽 경계를 지켜 몇 줄씩. 서버 슬롯 수만큼 동시에 보낸다.
/// - 답은 JSON 스키마(문법 제약)로 받아 말풍선 번호와 줄이 어긋나지 않게 한다.
/// - 빈 번역, 원문 그대로, 가나·한자가 남은 줄은 한 줄씩 다시 묻는다.
/// </summary>
public sealed class Engine
{
    readonly Settings _s;
    readonly HttpClient _http = new() { Timeout = TimeSpan.FromMinutes(10) };
    StreamWriter? _log;
    readonly object _logLock = new();
    public int Requests, Retries, PromptTokens, OutputTokens;

    public Engine(Settings s) => _s = s;

    sealed record Chunk(int Start, int Count);
    public sealed record Line(string Source, int Page);

    public const string SystemPrompt = """
        너는 일본 만화의 대사를 한국어로 옮기는 번역가다.
        입력의 [번역할 말풍선]은 JSON 객체다. 키는 말풍선 번호, 값은 OCR로 읽은 일본어 원문이다.
        같은 키에 한국어 번역만 넣은 JSON 객체 하나로만 답한다(코드 블록, 머리말, 설명 없이).

        지킬 것:
        - 말풍선 하나는 하나로 옮긴다. 다른 말풍선과 합치거나 나누지 않고, 빈칸으로 두지 않는다.
        - 원문, 읽는 법, 설명, 괄호 병기를 덧붙이지 않는다. 일본어 글자(가나·한자)를 남기지 않는다.
        - 인물마다 말투(반말·존댓말·사투리 느낌)를 원문대로 살리고, 앞 내용과 이어지게 한다.
        - …, ！, ？, 〜 같은 문장 부호의 느낌은 살리되, 원문에 없는 기호는 더하지 않는다.
        - 효과음·의성어·의태어는 짧은 한국어 소리말로 옮긴다.
        - 사람·땅 이름은 일본어 발음대로 한글로 적는다.
        - OCR이 잘못 읽은 듯한 글자는 앞뒤 흐름으로 가장 그럴듯한 뜻을 골라 옮긴다.
        - [앞 내용]은 흐름을 잡는 데만 쓰고 번역하지 않는다.
        """;

    static readonly Regex Kana = new(@"[ぁ-ゖァ-ヺ]");
    static readonly Regex Kanji = new(@"[一-鿿]");
    static readonly Regex Hangul = new(@"[가-힣]");

    /// <summary>번역 결과가 의심스러운 이유. 괜찮으면 null.</summary>
    public static string? Suspect(string src, string dst)
    {
        bool srcJa = Kana.IsMatch(src) || Kanji.IsMatch(src);
        if (!srcJa) return null;
        if (string.IsNullOrWhiteSpace(dst)) return "빈 번역";
        if (dst.Trim() == src.Trim()) return "원문 그대로";
        if (Kana.IsMatch(dst)) return "가나 남음";
        if (Kanji.IsMatch(dst) && !Hangul.IsMatch(dst)) return "한자만";
        return null;
    }

    List<GlossaryItem> _glossary = new();
    string _extra = "";
    /// <summary>User: 사용자가 정한 용어(번역어가 빠지면 다시 묻는다). 아니면 이름 정하기·설정 파일에서 온 것.</summary>
    sealed record GlossaryItem(string Src, string Dst, string Info, bool User = false);

    /// <summary>작품 메모와 작품 용어집(세션에 적힌 것). Translate 전에 넣는다.</summary>
    public string Memo { get; set; } = "";
    public List<GlossEntry> WorkGlossary { get; set; } = new();
    /// <summary>같은 번들의 앞 파일에서 정한 이름 표기. 용어집에 없는 것만 쓰고, 빠져도 다시 묻지 않는다.</summary>
    public List<GlossEntry> SeedNames { get; set; } = new();

    /// <summary>사용자 용어집 가운데 원문에 들었는데 번역어가 빠진 것.</summary>
    string? MissingTerm(string src, string dst)
    {
        foreach (var g in _glossary)
            if (g.User && src.Contains(g.Src) && !dst.Contains(g.Dst)) return $"용어 빠짐: {g.Src} → {g.Dst}";
        return null;
    }

    string? Problem(string src, string dst) => Suspect(src, dst) ?? MissingTerm(src, dst);

    void LoadExtras()
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(_s.PromptFile) && File.Exists(_s.PromptFile)) parts.Add(File.ReadAllText(_s.PromptFile).Trim());
        if (!string.IsNullOrWhiteSpace(Memo)) parts.Add(Memo.Trim());
        _extra = string.Join("\n", parts.Where(p => p.Length > 0));
        _glossary = WorkGlossary.Where(g => g.Src.Length > 0 && g.Dst.Length > 0)
            .Select(g => new GlossaryItem(g.Src, g.Dst, g.Info, true)).ToList();
        foreach (var g in SeedNames)
            if (g.Src.Length > 0 && g.Dst.Length > 0 && !_glossary.Any(x => x.Src == g.Src)) _glossary.Add(new(g.Src, g.Dst, "이름"));
        if (string.IsNullOrWhiteSpace(_s.GlossaryFile) || !File.Exists(_s.GlossaryFile)) return;
        if (JsonNode.Parse(File.ReadAllText(_s.GlossaryFile)) is not JsonArray arr) return;
        foreach (var g in arr)
        {
            var src = g?["src"]?.GetValue<string>(); var dst = g?["dst"]?.GetValue<string>();
            if (!string.IsNullOrEmpty(src) && !string.IsNullOrEmpty(dst) && !_glossary.Any(x => x.Src == src))
                _glossary.Add(new(src, dst, g?["info"]?.GetValue<string>() ?? ""));
        }
    }

    /// <summary>
    /// 원문 글자 수가 고르게 나뉘도록 묶는다. 묶음 수는 서버 슬롯 수의 배수로 해서
    /// 마지막 차례에 슬롯 몇 개만 오래 도는 일을 줄인다. 묶음 사이 흐름은 [앞 내용]이 잇는다.
    /// </summary>
    List<Chunk> MakeChunks(IReadOnlyList<Line> lines)
    {
        if (_s.ChunkChars <= 0) return MakeChunksByPage(lines);
        int slots = Math.Max(1, _s.Parallel);
        long total = lines.Sum(l => (long)Math.Max(1, l.Source.Length));
        int n = (int)Math.Ceiling(total / (double)(slots * _s.ChunkChars)) * slots;
        n = Math.Max(1, Math.Min(n, lines.Count));
        double target = total / (double)n;
        var chunks = new List<Chunk>();
        int start = 0; double acc = 0, goal = target;
        for (int i = 0; i < lines.Count; i++)
        {
            acc += Math.Max(1, lines[i].Source.Length);
            bool last = i == lines.Count - 1;
            if (last || (acc >= goal && chunks.Count < n - 1) || i + 1 - start >= Math.Max(1, _s.ChunkLines))
            {
                chunks.Add(new Chunk(start, i + 1 - start));
                start = i + 1;
                goal = target * (chunks.Count + 1);
            }
        }
        return chunks;
    }

    /// <summary>쪽 경계를 지키며 줄을 묶는다(ChunkChars가 0일 때). 한 쪽이 너무 길면 그 쪽만 나눈다.</summary>
    /// <summary>고른 줄만 묶는다: 붙어 있는 번호끼리 한 묶음, 묶음이 길면 ChunkLines로 자른다.</summary>
    List<Chunk> MakeOnlyChunks(IReadOnlySet<int> only)
    {
        var chunks = new List<Chunk>();
        var idx = only.OrderBy(x => x).ToList();
        int max = Math.Max(1, _s.ChunkLines);
        for (int i = 0; i < idx.Count;)
        {
            int j = i;
            while (j + 1 < idx.Count && idx[j + 1] == idx[j] + 1 && j + 1 - i < max) j++;
            chunks.Add(new Chunk(idx[i], j - i + 1));
            i = j + 1;
        }
        return chunks;
    }

    /// <summary>지난 번역에서 정한 이름(names.json의 names). 없으면 null.</summary>
    public static Dictionary<string, string>? LoadNames(string dir)
    {
        try
        {
            var p = Path.Combine(dir, "names.json");
            if (!File.Exists(p)) return null;
            var o = JsonNode.Parse(File.ReadAllText(p))?["names"]?.AsObject();
            return o?.ToDictionary(kv => kv.Key, kv => kv.Value?.GetValue<string>() ?? "").Where(kv => kv.Value.Length > 0).ToDictionary(kv => kv.Key, kv => kv.Value);
        }
        catch { return null; }
    }

    List<Chunk> MakeChunksByPage(IReadOnlyList<Line> lines)
    {
        var chunks = new List<Chunk>();
        int i = 0, max = Math.Max(1, _s.ChunkLines);
        while (i < lines.Count)
        {
            int start = i, page = lines[i].Page;
            // 우선 이 쪽 전체
            int end = i;
            while (end < lines.Count && lines[end].Page == page) end++;
            if (end - start > max) end = start + max;
            else
            {
                // 다음 쪽들도 통째로 들어가면 붙인다
                while (end < lines.Count)
                {
                    int next = end, p2 = lines[end].Page;
                    while (next < lines.Count && lines[next].Page == p2) next++;
                    if (next - start > max) break;
                    end = next;
                }
            }
            chunks.Add(new Chunk(start, end - start));
            i = end;
        }
        return chunks;
    }

    string UserMessage(IReadOnlyList<Line> lines, int start, int count, int after = 0)
    {
        var sb = new StringBuilder();
        int ctxN = Math.Max(0, _s.ContextLines);
        int c0 = Math.Max(0, start - ctxN);
        if (c0 < start)
        {
            sb.AppendLine("[앞 내용]");
            for (int k = c0; k < start; k++) sb.AppendLine(lines[k].Source);
            sb.AppendLine();
        }
        var body = string.Concat(Enumerable.Range(start, count).Select(k => lines[k].Source));
        var hits = _glossary.Where(g => body.Contains(g.Src)).ToList();
        if (hits.Count > 0)
        {
            sb.AppendLine("[용어집: 원문에 이 말이 있으면 반드시 이 번역어를 쓴다]");
            foreach (var g in hits) sb.AppendLine($"{g.Src} → {g.Dst}" + (g.Info.Length > 0 ? $" ({g.Info})" : ""));
            sb.AppendLine();
        }
        sb.AppendLine("[번역할 말풍선]");
        var obj = new JsonObject();
        for (int k = 0; k < count; k++) obj[(k + 1).ToString()] = lines[start + k].Source;
        sb.AppendLine(obj.ToJsonString(Settings.Json));
        if (after > 0)
        {
            sb.AppendLine();
            sb.AppendLine("[뒤 내용]");
            for (int k = start + count; k < Math.Min(lines.Count, start + count + after); k++) sb.AppendLine(lines[k].Source);
        }
        return sb.ToString();
    }

    static JsonObject Schema(int n)
    {
        var props = new JsonObject();
        var req = new JsonArray();
        for (int k = 1; k <= n; k++) { props[k.ToString()] = new JsonObject { ["type"] = "string" }; req.Add(k.ToString()); }
        return new JsonObject { ["type"] = "object", ["properties"] = props, ["required"] = req, ["additionalProperties"] = false };
    }

    async Task<List<string>> Ask(string user, int n, CancellationToken ct)
    {
        var sys = _extra.Length > 0 ? SystemPrompt + "\n[작품 메모: 반드시 따른다]\n" + _extra : SystemPrompt;
        var content = await Chat(sys, user, 256 + n * 160, _s.JsonSchema ? Schema(n) : null, ct);
        var outv = new List<string>();
        JsonObject? o = null;
        try { o = JsonNode.Parse(StripFence(content)) as JsonObject; } catch { }
        for (int k = 1; k <= n; k++) outv.Add(o?[k.ToString()]?.GetValue<string>()?.Trim() ?? "");
        return outv;
    }

    public const string NamesPrompt = """
        아래는 일본 만화 한 권에서 여러 번 나온 낱말들과, 그 낱말이 나온 대사 한 줄씩이다.
        이 가운데 이름(사람·동물·요괴·무리·땅·건물·가게·기술·물건의 고유명사)만 골라 한국어 표기를 하나씩 정한다.
        흔한 낱말, 효과음, 감탄사, 호칭(さん, 様 같은 것)만 있는 것은 뺀다.
        사람·땅 이름은 일본어 발음대로 한글로 적는다. 다만 한국 독자에게 이미 굳은 표기가 있으면 그것을 쓴다.
        {"낱말": "한국어 표기"} 꼴의 JSON 객체 하나로만 답한다(코드 블록, 설명 없이).
        """;

    static readonly Regex KataRun = new(@"[ァ-ヺー]{2,}");
    static readonly Regex KanjiRun = new(@"[一-鿿々]{2,6}");

    /// <summary>원문 전체에서 이름 후보를 모아 모델에게 표기를 정하게 한다. 결과는 용어집에 더한다.</summary>
    async Task<Dictionary<string, string>> NamePass(IReadOnlyList<Line> lines, string dir, CancellationToken ct)
    {
        var count = new Dictionary<string, int>();
        var example = new Dictionary<string, string>();
        foreach (var l in lines)
        {
            var seen = new HashSet<string>();
            foreach (Match m in KataRun.Matches(l.Source).Concat(KanjiRun.Matches(l.Source)))
            {
                var w = m.Value;
                if (w.Trim('ー').Length < 2 || !seen.Add(w)) continue;
                count[w] = count.GetValueOrDefault(w) + 1;
                if (!example.TryGetValue(w, out var ex) || (l.Source.Length < ex.Length && l.Source.Length >= 4)) example[w] = l.Source;
            }
        }
        var cands = count.Where(kv => kv.Value >= _s.NameMinCount && !_glossary.Any(g => g.Src == kv.Key))
            .OrderByDescending(kv => kv.Value).Take(_s.NameMaxCandidates).Select(kv => kv.Key).ToList();
        if (cands.Count == 0) return new();
        var sb = new StringBuilder();
        foreach (var w in cands)
        {
            var ex = example[w];
            if (ex.Length > 50) { int at = Math.Max(0, ex.IndexOf(w) - 20); ex = ex.Substring(at, Math.Min(50, ex.Length - at)); }
            sb.AppendLine($"{w}\t{ex}");
        }
        var content = await Chat(NamesPrompt, sb.ToString(), 3000, null, ct);
        var names = new Dictionary<string, string>();
        try
        {
            if (JsonNode.Parse(StripFence(content)) is JsonObject o)
                foreach (var (k, v) in o)
                {
                    var dst = v?.GetValue<string>()?.Trim() ?? "";
                    if (cands.Contains(k) && dst.Length > 0 && !Kana.IsMatch(dst) && !Kanji.IsMatch(dst)) names[k] = dst;
                }
        }
        catch { }
        File.WriteAllText(Path.Combine(dir, "names.json"), new JsonObject
        {
            ["candidates"] = new JsonArray(cands.Select(c => (JsonNode)$"{c} ({count[c]})").ToArray()),
            ["names"] = JsonSerializer.SerializeToNode(names, Settings.Json),
        }.ToJsonString(Settings.Json));
        return names;
    }

    async Task<string> Chat(string sys, string user, int maxTokens, JsonObject? schema, CancellationToken ct) =>
        (await Send(sys, user, maxTokens, schema, ct)).Text;

    /// <summary>지시문 하나만 묻는다(용어집 만들기). 답이 maxTokens에서 끊겼으면 null: 같은 말을 되풀이한 답이다.</summary>
    public async Task<string?> AskOnce(string prompt, int maxTokens, CancellationToken ct)
    {
        var (text, cut) = await Send(null, prompt, maxTokens, null, ct);
        return cut ? null : text;
    }

    async Task<(string Text, bool Cut)> Send(string? sys, string user, int maxTokens, JsonObject? schema, CancellationToken ct)
    {
        var messages = new JsonArray();
        if (sys != null) messages.Add(new JsonObject { ["role"] = "system", ["content"] = sys });
        messages.Add(new JsonObject { ["role"] = "user", ["content"] = user });
        var body = new JsonObject
        {
            ["model"] = "pick",
            ["messages"] = messages,
            ["temperature"] = _s.Temperature,
            ["max_tokens"] = maxTokens,
        };
        if (schema != null)
            body["response_format"] = new JsonObject
            {
                ["type"] = "json_schema",
                ["json_schema"] = new JsonObject { ["name"] = "answer", ["schema"] = schema },
            };
        var sw = Stopwatch.StartNew();
        using var res = await _http.PostAsync($"http://127.0.0.1:{_s.Port}/v1/chat/completions",
            new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"), ct);
        var text = await res.Content.ReadAsStringAsync(ct);
        Interlocked.Increment(ref Requests);
        if (!res.IsSuccessStatusCode) throw new InvalidOperationException($"서버 오류 {(int)res.StatusCode}: {text[..Math.Min(300, text.Length)]}");
        var j = JsonNode.Parse(text)!;
        var content = j["choices"]?[0]?["message"]?["content"]?.GetValue<string>() ?? "";
        Interlocked.Add(ref PromptTokens, j["usage"]?["prompt_tokens"]?.GetValue<int>() ?? 0);
        Interlocked.Add(ref OutputTokens, j["usage"]?["completion_tokens"]?.GetValue<int>() ?? 0);
        lock (_logLock) _log?.WriteLine(new JsonObject { ["ms"] = sw.ElapsedMilliseconds, ["user"] = user, ["answer"] = content }.ToJsonString());
        return (content, j["choices"]?[0]?["finish_reason"]?.GetValue<string>() == "length");
    }

    static string StripFence(string s)
    {
        s = s.Trim();
        if (s.StartsWith("```")) { int a = s.IndexOf('\n'); int b = s.LastIndexOf("```"); if (a > 0 && b > a) s = s[(a + 1)..b]; }
        int l = s.IndexOf('{'), r = s.LastIndexOf('}');
        return l >= 0 && r > l ? s[l..(r + 1)] : s;
    }

    /// <summary>
    /// 줄을 번역한다. 서버는 이미 떠 있어야 한다. only를 주면 그 번호의 줄만 번역하고(나머지는 ""),
    /// 다른 줄은 앞뒤 문맥으로만 쓴다. 이때 이름은 같은 폴더의 지난 번역(names.json)에서 정한 것을 그대로 쓴다.
    /// </summary>
    public async Task<List<string>> Translate(IReadOnlyList<Line> lines, string dir, Action<string>? progress, CancellationToken ct, IReadOnlySet<int>? only = null)
    {
        Directory.CreateDirectory(dir);
        LoadExtras();
        var t0 = Stopwatch.StartNew();
        string sfx = only == null ? "" : "-partial";
        int total = only?.Count ?? lines.Count;
        _log = new StreamWriter(Path.Combine(dir, $"engine-log{sfx}.jsonl"), false, new UTF8Encoding(false)) { AutoFlush = true };
        try
        {
            var saved = only == null ? null : LoadNames(dir);
            if (saved != null)
            {
                foreach (var (k, v) in saved) if (!_glossary.Any(g => g.Src == k)) _glossary.Add(new GlossaryItem(k, v, "이름"));
                progress?.Invoke($"지난 번역의 이름 {saved.Count}개 씀");
            }
            else if (_s.AutoNames)
            {
                progress?.Invoke("이름 정하는 중");
                try
                {
                    var names = await NamePass(lines, dir, ct);
                    foreach (var (k, v) in names) _glossary.Add(new GlossaryItem(k, v, "이름"));
                    progress?.Invoke($"이름 {names.Count}개 정함");
                }
                catch (Exception e) when (e is not OperationCanceledException) { progress?.Invoke("이름 정하기 실패: " + e.Message); }
            }
            var result = new string[lines.Count];
            var chunks = only == null ? MakeChunks(lines) : MakeOnlyChunks(only);
            int after = only == null ? 0 : 2;
            int done = 0;
            using var gate = new SemaphoreSlim(Math.Max(1, _s.Parallel));
            await Task.WhenAll(chunks.Select(async c =>
            {
                await gate.WaitAsync(ct);
                try
                {
                    List<string> outv;
                    try { outv = await Ask(UserMessage(lines, c.Start, c.Count, after), c.Count, ct); }
                    catch (Exception e) when (e is not OperationCanceledException) { outv = Enumerable.Repeat("", c.Count).ToList(); lock (_logLock) _log?.WriteLine($"{{\"error\":{JsonSerializer.Serialize(e.Message)}}}"); }
                    for (int k = 0; k < c.Count; k++) result[c.Start + k] = outv[k];
                }
                finally { gate.Release(); }
                progress?.Invoke($"{Interlocked.Add(ref done, c.Count)}/{total}");
            }));

            // 의심 줄(용어집 번역어가 빠진 줄 포함)은 한 줄씩, 앞뒤 내용을 붙여 다시 묻는다
            var bad = Enumerable.Range(0, lines.Count).Where(i => (only == null || only.Contains(i)) && Problem(lines[i].Source, result[i]) != null).ToList();
            int rdone = 0;
            await Task.WhenAll(bad.Select(async i =>
            {
                await gate.WaitAsync(ct);
                try
                {
                    Interlocked.Increment(ref Retries);
                    var before = Problem(lines[i].Source, result[i]);
                    var again = (await Ask(UserMessage(lines, i, 1, 3), 1, ct))[0];
                    var now = Problem(lines[i].Source, again);
                    lock (_logLock) _log?.WriteLine(new JsonObject { ["retry"] = i, ["why"] = before, ["was"] = result[i], ["now"] = again, ["still"] = now }.ToJsonString());
                    if (now == null || (before is "빈 번역" or "원문 그대로" && again.Length > 0 && again != lines[i].Source)) result[i] = again;
                }
                catch (Exception e) when (e is not OperationCanceledException) { }
                finally { gate.Release(); }
                progress?.Invoke($"다시 묻기 {Interlocked.Increment(ref rdone)}/{bad.Count}");
            }));

            for (int i = 0; i < result.Length; i++) result[i] ??= "";
            File.AppendAllText(Path.Combine(dir, $"time{sfx}.txt"), $"{t0.Elapsed.TotalSeconds:F1}\n");
            File.WriteAllText(Path.Combine(dir, $"engine-stats{sfx}.json"), new JsonObject
            {
                ["seconds"] = Math.Round(t0.Elapsed.TotalSeconds, 1), ["lines"] = total, ["chunks"] = chunks.Count,
                ["requests"] = Requests, ["retried"] = Retries, ["promptTokens"] = PromptTokens, ["outputTokens"] = OutputTokens,
                ["stillSuspect"] = Enumerable.Range(0, lines.Count).Count(i => Suspect(lines[i].Source, result[i]) != null),
                ["stillMissingTerm"] = Enumerable.Range(0, lines.Count).Count(i => MissingTerm(lines[i].Source, result[i]) != null),
                ["memo"] = Memo, ["glossary"] = _glossary.Count(g => g.User),
            }.ToJsonString(Settings.Json));
            await File.WriteAllLinesAsync(Path.Combine(dir, $"result{sfx}.txt"), result, new UTF8Encoding(false), ct);
            return result.ToList();
        }
        finally { lock (_logLock) { _log?.Dispose(); _log = null; } }
    }
}
