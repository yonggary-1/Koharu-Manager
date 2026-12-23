using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace KoharuManager.Core;

/// <summary>
/// 당근의 편집 글꼴 판단기(font-editorial)를 당근 밖에서 띄워 블록마다 글꼴·굵기를 고르게 한다.
/// 당근 설치 폴더는 읽기만 하고, 판단기가 쓰는 캐시만 cacheDir에 둔다.
/// 주고받기: 표준 입출력 JSON 줄. 쪽마다 observe, 끝에 choose 한 번, 그다음 shutdown(2026-12-16 시험).
/// </summary>
public static class CarrotJudge
{
    public sealed record JBlock(string Id, string Text, double X, double Y, double W, double H);
    public sealed record JPage(string Id, string Image, List<JBlock> Blocks);

    static readonly Regex JaChars = new(@"[ぁ-ヺ一-鿿]");

    /// <summary>
    /// 판단기에 넘길 블록: 당근의 원문 언어 "자동" 규칙과 같이 효과음이 아니고 글 블록이며, 원문에 가나·한자가 있는 것
    /// (이미 한국어인 원문, 기호만 있는 블록은 뺀다).
    /// </summary>
    public static bool Wants(BlockInfo b) =>
        !b.IsSfx && (b.Role is "" or "text") && b.Box != null && !string.IsNullOrWhiteSpace(b.Source)
        && JaChars.IsMatch(b.Source.Normalize(NormalizationForm.FormKC));

    /// <summary>판단기 위치: 당근 폴더 안 가장 새 판(이름 순 마지막).</summary>
    static (string Edition, string Models) Locate(string carrotDir)
    {
        var res = Path.Combine(carrotDir, "resources", "font-editorial");
        var edition = Directory.Exists(res)
            ? Directory.GetDirectories(res).Where(d => File.Exists(Path.Combine(d, "python", "python.exe"))).OrderBy(d => d, StringComparer.Ordinal).LastOrDefault()
            : null;
        var md = Path.Combine(carrotDir, "data", "models", "font-editorial");
        var models = Directory.Exists(md)
            ? Directory.GetDirectories(md).Where(d => File.Exists(Path.Combine(d, "model", "policy.json"))).OrderBy(d => d, StringComparer.Ordinal).LastOrDefault()
            : null;
        if (edition == null || models == null || !Directory.Exists(Path.Combine(carrotDir, "resources", "font-editorial-worker")))
            throw new InvalidOperationException("당근 폴더에서 글꼴 판단기를 찾지 못했습니다: " + carrotDir);
        return (edition, models);
    }

    /// <summary>쪽들을 보여 주고 블록마다 (글꼴 id, 당근 굵기)를 받는다.</summary>
    public static async Task<Dictionary<string, (string Font, int Weight)>> Run(string carrotDir, string cacheDir, IList<JPage> pages,
        Action<string>? say, CancellationToken ct)
    {
        var (edition, models) = Locate(carrotDir);
        Directory.CreateDirectory(cacheDir);
        var psi = new ProcessStartInfo(Path.Combine(edition, "python", "python.exe"))
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = new UTF8Encoding(false), StandardErrorEncoding = new UTF8Encoding(false),
        };
        foreach (var a in new[] { "-I", "-B", "-u", "-c",
                     "import runpy,sys; sys.path.insert(0,sys.argv.pop(1)); runpy.run_module('installed_worker',run_name='__main__')",
                     Path.Combine(carrotDir, "resources", "font-editorial-worker"), edition, Path.Combine(carrotDir, "resources", "f9"), cacheDir, models })
            psi.ArgumentList.Add(a);
        psi.Environment["MGT_EDITORIAL_FONT_VISION_DEVICE"] = "auto";
        psi.Environment["PYTHONIOENCODING"] = "utf-8";   // 오류 글(윈도 한국어 메시지 포함)을 UTF-8로 받는다
        foreach (var k in new[] { "OPENBLAS_NUM_THREADS", "OMP_NUM_THREADS", "MKL_NUM_THREADS" }) psi.Environment[k] = "1";

        using var p = Process.Start(psi) ?? throw new InvalidOperationException("글꼴 판단기를 띄우지 못했습니다.");
        var err = new Queue<string>();
        p.ErrorDataReceived += (_, e) => { if (e.Data != null) lock (err) { err.Enqueue(e.Data); while (err.Count > 20) err.Dequeue(); } };
        p.BeginErrorReadLine();
        string Tail() { lock (err) return string.Join("\n", err.TakeLast(6)); }
        int seq = 0;

        async Task<JsonNode> Ask(JsonObject cmd, TimeSpan limit)
        {
            var id = "r" + (++seq);
            cmd["id"] = id;
            await p.StandardInput.WriteLineAsync(cmd.ToJsonString());
            await p.StandardInput.FlushAsync();
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(limit);
            while (true)
            {
                string? line;
                try { line = await p.StandardOutput.ReadLineAsync(cts.Token); }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new TimeoutException("글꼴 판단기가 답하지 않습니다.\n" + Tail()); }
                if (line == null) throw new InvalidOperationException("글꼴 판단기가 멈췄습니다.\n" + Tail());
                JsonNode? m;
                try { m = JsonNode.Parse(line); } catch { continue; }   // JSON이 아닌 출력은 넘긴다
                if (m?["id"]?.GetValue<string>() != id) continue;
                if (m["ok"]?.GetValue<bool>() != true) throw new InvalidOperationException("글꼴 판단 실패: " + (m["error"]?.ToJsonString() ?? line));
                return m;
            }
        }

        try
        {
            var sw = Stopwatch.StartNew();
            for (int i = 0; i < pages.Count; i++)
            {
                var pg = pages[i];
                var blocks = new JsonArray(pg.Blocks.Select(b => (JsonNode)new JsonObject
                {
                    ["id"] = b.Id, ["sourceText"] = b.Text, ["bboxSpace"] = "normalized_1000",
                    ["bbox"] = new JsonObject { ["x"] = b.X, ["y"] = b.Y, ["w"] = b.W, ["h"] = b.H },
                }).ToArray());
                var page = new JsonObject { ["id"] = pg.Id, ["imagePath"] = pg.Image, ["blocks"] = blocks };
                // 첫 쪽은 모델을 읽느라 오래 걸린다
                await Ask(new JsonObject { ["type"] = "observe", ["pages"] = new JsonArray(page) }, TimeSpan.FromSeconds(i == 0 ? 300 : 120));
                say?.Invoke($"글꼴 판단: 쪽 보기 {i + 1}/{pages.Count} ({sw.Elapsed.TotalSeconds:0}초)");
            }
            say?.Invoke("글꼴 판단: 고르는 중");
            var r = await Ask(new JsonObject { ["type"] = "choose" }, TimeSpan.FromSeconds(600));
            var result = new Dictionary<string, (string, int)>();
            foreach (var c in r["choices"]?.AsArray() ?? new JsonArray())
            {
                var id = c?["id"]?.GetValue<string>();
                var font = c?["font"]?.GetValue<string>();
                if (id == null || font == null) continue;
                result[id] = (font, c!["weight"]?.GetValue<int>() ?? 400);
            }
            return result;
        }
        finally
        {
            try { await p.StandardInput.WriteLineAsync("{\"type\":\"shutdown\"}"); p.StandardInput.Close(); } catch { }
            try { if (!p.WaitForExit(5000)) p.Kill(true); } catch { }
        }
    }
}
