using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace KoharuManager.Core;

/// <summary>Koharu MCP(Streamable HTTP) 호출. 답은 JSON 한 덩어리 또는 SSE `data:` 줄로 온다.</summary>
public sealed class KoharuClient : IDisposable
{
    readonly HttpClient _http = new() { Timeout = Timeout.InfiniteTimeSpan };
    readonly string _url;
    string? _session;
    long _id = 1;

    public KoharuClient(string url) => _url = url;

    public void Dispose() => _http.Dispose();

    async Task<(string body, HttpResponseMessage res)> Post(string json, TimeSpan timeout, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        var req = new HttpRequestMessage(HttpMethod.Post, _url)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        if (_session != null) req.Headers.Add("Mcp-Session-Id", _session);
        var res = await _http.SendAsync(req, cts.Token);
        var bytes = await res.Content.ReadAsByteArrayAsync(cts.Token);
        return (Encoding.UTF8.GetString(bytes), res);
    }

    public async Task Init(CancellationToken ct = default)
    {
        // 예전 연결 번호를 붙여 보내면 다시 켠 Koharu는 모르는 번호라 404로 답한다(프로젝트를 바꾸거나 Koharu를 다시 켠 뒤 [코하루 프로젝트 열기])
        _session = null;
        var init = new JsonObject
        {
            ["jsonrpc"] = "2.0", ["id"] = _id++, ["method"] = "initialize",
            ["params"] = new JsonObject
            {
                ["protocolVersion"] = "2025-06-18",
                ["capabilities"] = new JsonObject(),
                ["clientInfo"] = new JsonObject { ["name"] = "koharu-manager", ["version"] = "0.3" },
            },
        };
        var (body, res) = await Post(init.ToJsonString(), TimeSpan.FromSeconds(15), ct);
        if (!res.IsSuccessStatusCode) throw new InvalidOperationException($"Koharu MCP 연결 실패: {(int)res.StatusCode}");
        if (res.Headers.TryGetValues("Mcp-Session-Id", out var v)) _session = v.FirstOrDefault();
        var info = ParseMessage(body);
        ServerVersion = info?["result"]?["serverInfo"]?["version"]?.GetValue<string>() ?? "";
        await Post("{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}", TimeSpan.FromSeconds(15), ct);
    }

    /// <summary>Koharu가 알려 준 판(예: 0.117.4). 모르면 빈 문자열.</summary>
    public string ServerVersion { get; private set; } = "";

    static JsonNode? ParseMessage(string body)
    {
        var t = body.TrimStart();
        if (t.StartsWith('{')) return JsonNode.Parse(t);
        JsonNode? last = null;
        foreach (var line in body.Split('\n'))
        {
            var l = line.TrimEnd('\r');
            if (l.StartsWith("data: {")) last = JsonNode.Parse(l[6..]);
        }
        return last;
    }

    /// <summary>도구를 불러 result.content 배열을 돌려준다.</summary>
    public async Task<JsonArray> Call(string name, JsonObject args, int timeoutSec = 120, CancellationToken ct = default)
    {
        if (_session == null) await Init(ct);
        var msg = new JsonObject
        {
            ["jsonrpc"] = "2.0", ["id"] = _id++, ["method"] = "tools/call",
            ["params"] = new JsonObject { ["name"] = name, ["arguments"] = args },
        };
        var (body, res) = await Post(msg.ToJsonString(), TimeSpan.FromSeconds(timeoutSec), ct);
        if (!res.IsSuccessStatusCode || string.IsNullOrWhiteSpace(body))
        {
            // 오래 쉬면 Koharu가 MCP 세션을 버린다: 다시 연결해 한 번 더 묻는다.
            _session = null;
            await Init(ct);
            msg["id"] = _id++;
            (body, res) = await Post(msg.ToJsonString(), TimeSpan.FromSeconds(timeoutSec), ct);
            if (!res.IsSuccessStatusCode) throw new InvalidOperationException($"{name}: Koharu가 {(int)res.StatusCode}로 답함");
        }
        var j = ParseMessage(body) ?? throw new InvalidOperationException($"{name}: 빈 답");
        if (j["error"] is JsonNode err) throw new InvalidOperationException($"{name}: {err.ToJsonString()}");
        var result = j["result"];
        if (result?["isError"]?.GetValue<bool>() == true)
            throw new InvalidOperationException($"{name}: {Text(result["content"] as JsonArray)}");
        return result?["content"] as JsonArray ?? new JsonArray();
    }

    /// <summary>tools/list 답 원문(점검용).</summary>
    public async Task<string> ListTools(CancellationToken ct = default)
    {
        if (_session == null) await Init(ct);
        var (body, _) = await Post(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = _id++, ["method"] = "tools/list" }.ToJsonString(), TimeSpan.FromSeconds(30), ct);
        return ParseMessage(body)?.ToJsonString() ?? body;
    }

    static string Text(JsonArray? content) =>
        string.Join("\n", (content ?? new JsonArray()).Select(c => c?["type"]?.GetValue<string>() == "text" ? c["text"]?.GetValue<string>() : null).Where(s => s != null));

    public async Task<string> CallText(string name, JsonObject args, int timeoutSec = 120, CancellationToken ct = default) =>
        Text(await Call(name, args, timeoutSec, ct));

    public async Task<JsonNode> CallJson(string name, JsonObject args, int timeoutSec = 120, CancellationToken ct = default) =>
        JsonNode.Parse(await CallText(name, args, timeoutSec, ct)) ?? throw new InvalidOperationException($"{name}: JSON이 아님");

    /// <summary>쪽 그림(원본 스캔 또는 그린 모습). 그림 바이트와 MIME 형식.</summary>
    public async Task<(byte[] data, string mime)> View(string page, bool original, (double x, double y, double w, double h)? region = null, CancellationToken ct = default)
    {
        var args = new JsonObject { ["page"] = page, ["original"] = original };
        if (region is { } r) args["region"] = new JsonObject { ["x"] = r.x, ["y"] = r.y, ["width"] = r.w, ["height"] = r.h };
        var content = await Call("view", args, 120, ct);
        foreach (var c in content)
            if (c?["type"]?.GetValue<string>() == "image")
                return (Convert.FromBase64String(c["data"]!.GetValue<string>()), c["mimeType"]?.GetValue<string>() ?? "image/png");
        throw new InvalidOperationException("view: 그림이 없음");
    }

    /// <summary>run을 시작하고 끝날 때까지 wait로 따라간다. 진행은 progress로 알린다.</summary>
    public async Task RunAndWait(JsonNode target, string[] stages, Action<string>? progress = null, CancellationToken ct = default)
    {
        var args = new JsonObject { ["target"] = target.DeepClone(), ["stages"] = new JsonArray(stages.Select(s => (JsonNode)s).ToArray()) };
        var ans = await CallText("run", args, 120, ct);
        var m = System.Text.RegularExpressions.Regex.Match(ans, @"\d+");
        if (!m.Success) throw new InvalidOperationException($"run: 실행 번호가 없음: {ans}");
        long run = long.Parse(m.Value);
        int steps = 0, done = 0;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            var w = await CallText("wait", new JsonObject { ["run"] = run }, 90, ct);
            string? end = null;
            try
            {
                if (JsonNode.Parse(w) is JsonArray events)
                {
                    done = 0;
                    foreach (var e in events)
                    {
                        var kind = e?["kind"]?.GetValue<string>();
                        if (kind == "queued") steps = e?["steps"]?.GetValue<int>() ?? steps;
                        else if (kind is "finished" or "failed") done++;
                        else if (kind == "ended")
                        {
                            var outcome = e?["outcome"];
                            end = outcome?["kind"]?.GetValue<string>() == "done" ? "done" : (outcome?.ToJsonString() ?? "ended");
                        }
                    }
                }
            }
            catch (JsonException)
            {
                if (System.Text.RegularExpressions.Regex.IsMatch(w, @"\b(done|failed|stopped)\b")) end = w;
            }
            progress?.Invoke(steps > 0 ? $"{done}/{steps}" : "…");
            if (end != null)
            {
                if (end != "done") throw new InvalidOperationException($"Koharu 실행이 끝나지 않음: {end}");
                return;
            }
        }
    }
}
