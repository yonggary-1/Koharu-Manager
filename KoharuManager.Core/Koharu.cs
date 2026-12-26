using System.Text.Json.Nodes;

namespace KoharuManager.Core;

/// <summary>Koharu 프로젝트를 읽고(쪽·블록·원문·위치), 번역을 써 넣는다.</summary>
public static class Koharu
{
    /// <summary>Key는 첫 쪽 id(작업 폴더 이름), Id는 Koharu 프로젝트 id(.khr 파일 안 project 표의 id).</summary>
    public sealed record ProjectSummary(string Key, int Pages, int Blocks, int Translated, List<(string id, string name, int blocks)> PageList, string Id = "");

    public static async Task<ProjectSummary> Summary(KoharuClient k, CancellationToken ct = default)
    {
        var p = await k.CallJson("get_project", new JsonObject(), 60, ct);
        var pages = p["pages"] as JsonArray ?? new JsonArray();
        var list = new List<(string, string, int)>();
        int blocks = 0, translated = 0;
        foreach (var pg in pages)
        {
            int b = Int(pg?["texts"] ?? pg?["blocks"]), t = Int(pg?["translated"]);
            blocks += b; translated += t;
            list.Add((pg?["id"]?.GetValue<string>() ?? "", pg?["name"]?.GetValue<string>() ?? "", b));
        }
        var key = list.Count > 0 ? list[0].Item1 : "";
        return new ProjectSummary(key, list.Count, blocks, translated, list, p["id"]?.GetValue<string>() ?? "");
    }

    static int Int(JsonNode? n)
    {
        if (n == null) return 0;
        if (n is JsonValue v && v.TryGetValue<int>(out var i)) return i;
        if (n is JsonArray a) return a.Count;
        return 0;
    }

    static string Plain(JsonNode? text)
    {
        if (text == null) return "";
        if (text is JsonValue v && v.TryGetValue<string>(out var s)) return s;
        if (text["content"] is JsonArray content)
            return string.Concat(content.Select(c => c?["insert"]?.GetValue<string>() ?? ""));
        if (text["text"] is JsonValue tv && tv.TryGetValue<string>(out var t)) return t;
        return "";
    }

    /// <summary>x·y·width·height를 가진 첫 객체(너비 우선)를 상자로 읽는다.</summary>
    static Box? FindBox(JsonNode? node)
    {
        var queue = new Queue<JsonNode?>();
        queue.Enqueue(node);
        while (queue.Count > 0)
        {
            var n = queue.Dequeue();
            if (n is JsonObject o)
            {
                if (TryNum(o["x"], out var x) && TryNum(o["y"], out var y) && TryNum(o["width"], out var w) && TryNum(o["height"], out var h))
                    return new Box { X = x, Y = y, W = w, H = h };
                foreach (var (key, val) in o)
                    if (key is not ("translation" or "content" or "style")) queue.Enqueue(val);
            }
            else if (n is JsonArray a) foreach (var v in a) queue.Enqueue(v);
        }
        return null;
    }

    static bool TryNum(JsonNode? n, out double d)
    {
        d = 0;
        return n is JsonValue v && (v.TryGetValue(out d) || (v.TryGetValue<int>(out var i) && (d = i) == i));
    }

    /// <summary>쪽 하나의 블록을 읽는 순서대로.</summary>
    public static async Task<(PageInfo page, List<BlockInfo> blocks)> ReadPage(KoharuClient k, int index, string id, CancellationToken ct = default)
    {
        var pg = await k.CallJson("get_page", new JsonObject { ["page"] = id }, 60, ct);
        var info = new PageInfo { Index = index, Id = id, Name = pg["name"]?.GetValue<string>() ?? "" };
        var size = pg["size"] ?? pg;
        if (TryNum(size["width"], out var w)) info.Width = w;
        if (TryNum(size["height"], out var h)) info.Height = h;
        if (pg["background"] is JsonObject bg && bg["region"] is { } r && TryNum(r["x"], out var rx) && TryNum(r["y"], out var ry) && TryNum(r["width"], out var rw) && TryNum(r["height"], out var rh))
            info.Cut = new PageCut(bg["file"]?.ToString() ?? "", rx, ry, rw, rh);
        var blocks = new List<BlockInfo>();
        // area: 블록을 품은 가장 가까운 묶음(balloon·panel), 없으면 page
        // balloon: 블록 하나만 든 말풍선의 ID(번역 틀을 말풍선 외곽선으로 바꿀 때 씀)
        static int CountBlocks(JsonNode? l) =>
            l?["children"] is JsonArray c ? c.Sum(x => (x?["kind"]?.GetValue<string>() == "block" ? 1 : 0) + CountBlocks(x)) : 0;
        Box? BoundsOf(JsonNode? l)
        {
            var b = l?["bounds"];
            return b != null && TryNum(b["x"], out var x) && TryNum(b["y"], out var y) && TryNum(b["width"], out var w) && TryNum(b["height"], out var h)
                ? new Box { X = x, Y = y, W = w, H = h } : null;
        }
        void Walk(JsonNode? layer, string area, string? balloon, Box? balloonBox, string? balloonLayer)
        {
            if (layer == null) return;
            var kind = layer["kind"]?.GetValue<string>();
            if (kind == "block")
            {
                var src = layer["source"];
                var tr = layer["translation"];
                TryNum(src?["style"]?["chars"]?["size"], out var srcSize);
                blocks.Add(new BlockInfo
                {
                    Id = layer["id"]?.GetValue<string>() ?? "",
                    Page = index,
                    No = blocks.Count + 1,
                    Source = Plain(src),
                    Original = Plain(layer["translation"]),
                    Box = FindBox(src) ?? FindBox(layer),
                    Area = area,
                    Role = layer["role"]?.GetValue<string>() ?? "",
                    Visible = layer["visible"] is not JsonValue v || !v.TryGetValue<bool>(out var vis) || vis,
                    SrcSize = srcSize,
                    Look = new JsonObject { ["style"] = tr?["style"]?.DeepClone(), ["frame"] = tr?["frame"]?.DeepClone(), ["direction"] = tr?["direction"]?.DeepClone(), ["transform"] = tr?["transform"]?.DeepClone() },
                    Balloon = balloon,
                    BalloonBox = balloonBox,
                    BalloonLayer = balloonLayer,
                });
            }
            var next = kind is "balloon" or "panel" ? kind : area;
            var nextBalloon = kind == "balloon" ? (CountBlocks(layer) == 1 ? layer["id"]?.GetValue<string>() : null) : kind == "panel" ? null : balloon;
            var nextBox = kind == "balloon" ? BoundsOf(layer) : kind == "panel" ? null : balloonBox;
            var nextLayer = kind == "balloon" ? layer["id"]?.GetValue<string>() : kind == "panel" ? null : balloonLayer;
            if (layer["children"] is JsonArray ch) foreach (var c in ch) Walk(c, next, nextBalloon, nextBox, nextLayer);
        }
        if (pg["layers"] is JsonArray layers) foreach (var l in layers) Walk(l, "page", null, null, null);
        return (info, blocks);
    }

    /// <summary>지금 Koharu에 들어 있는 블록(블록 ID → 번역·보임).</summary>
    public static async Task<Dictionary<string, BlockInfo>> CurrentBlocks(KoharuClient k, IEnumerable<string> pageIds, CancellationToken ct = default)
    {
        var d = new Dictionary<string, BlockInfo>();
        int i = 0;
        foreach (var id in pageIds)
        {
            var (_, blocks) = await ReadPage(k, i++, id, ct);
            foreach (var b in blocks) d[b.Id] = b;
        }
        return d;
    }

    /// <summary>몇 쪽만 다시 읽는다. 쪽 번호(0부터, 전체 쪽 기준)를 함께 받아 블록의 Page를 맞게 매긴다.</summary>
    public static async Task<Dictionary<string, BlockInfo>> PagesBlocks(KoharuClient k, IEnumerable<(int index, string id)> pages, CancellationToken ct = default)
    {
        var d = new Dictionary<string, BlockInfo>();
        foreach (var (index, id) in pages)
        {
            var (_, blocks) = await ReadPage(k, index, id, ct);
            foreach (var b in blocks) d[b.Id] = b;
        }
        return d;
    }

    /// <summary>지금 Koharu에 들어 있는 번역(블록 ID → 글).</summary>
    public static async Task<Dictionary<string, string>> CurrentTranslations(KoharuClient k, IEnumerable<string> pageIds, CancellationToken ct = default) =>
        (await CurrentBlocks(k, pageIds, ct)).ToDictionary(x => x.Key, x => x.Value.Original);

    /// <summary>블록을 보이거나 숨긴다. 숨긴 블록은 번역 글과 글자 지운 자리가 함께 빠져 원래 그림이 보인다.</summary>
    public static async Task SetVisible(KoharuClient k, IReadOnlyList<(string block, bool visible)> items, string label, CancellationToken ct = default)
    {
        for (int i = 0; i < items.Count; i += 200)
        {
            var part = items.Skip(i).Take(200).ToList();
            var ops = new JsonArray(part.Select(x => (JsonNode)new JsonObject
            {
                ["op"] = "update_layer", ["layer"] = x.block, ["patch"] = new JsonObject { ["visible"] = x.visible },
            }).ToArray());
            await k.CallText("edit", new JsonObject { ["label"] = label, ["ops"] = ops }, 300, ct);
        }
    }

    /// <summary>블록의 말풍선 경로(번역 틀이 path일 때). 없으면 빈 문자열.</summary>
    /// <summary>말풍선의 외곽선(SVG 경로). 없으면 빈 문자열.</summary>
    public static async Task<string> BalloonOutline(KoharuClient k, string balloon, CancellationToken ct = default)
    {
        var l = await k.CallJson("get_layer", new JsonObject { ["layer"] = balloon }, 60, ct);
        return l["outline"] is JsonValue v && v.TryGetValue<string>(out var s) ? s : "";
    }

    public static async Task<string> FramePath(KoharuClient k, string block, CancellationToken ct = default)
    {
        var l = await k.CallJson("get_layer", new JsonObject { ["layer"] = block }, 60, ct);
        return l["translation"]?["frame"]?["path"]?["path"] is JsonValue v && v.TryGetValue<string>(out var s) ? s : "";
    }

    /// <summary>edit 작업들을 chunk개씩 묶어 보낸다.</summary>
    public static async Task Ops(KoharuClient k, IReadOnlyList<JsonObject> ops, string label, int chunk = 200, CancellationToken ct = default)
    {
        for (int i = 0; i < ops.Count; i += chunk)
            await k.CallText("edit", new JsonObject { ["label"] = label, ["ops"] = new JsonArray(ops.Skip(i).Take(chunk).Select(o => (JsonNode)o.DeepClone()).ToArray()) }, 300, ct);
    }

    /// <summary>번역을 블록에 써 넣는다(set_text). 한 번에 chunk개씩 edit으로 묶는다.</summary>
    public static async Task Write(KoharuClient k, IReadOnlyList<(string block, string text)> items, string label, Action<int, int>? progress = null, int chunk = 200, CancellationToken ct = default)
    {
        for (int i = 0; i < items.Count; i += chunk)
        {
            var part = items.Skip(i).Take(chunk).ToList();
            var ops = new JsonArray(part.Select(x => (JsonNode)new JsonObject { ["op"] = "set_text", ["layer"] = x.block, ["text"] = x.text }).ToArray());
            await k.CallText("edit", new JsonObject { ["label"] = label, ["ops"] = ops }, 300, ct);
            progress?.Invoke(Math.Min(i + chunk, items.Count), items.Count);
        }
    }
}
