using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace KoharuManager.Core;

/// <summary>찾은 번역 모델 하나.</summary>
public sealed class FoundModel
{
    /// <summary>내려받은 프로그램: Koharu, LM Studio, Ollama, Lemonade.</summary>
    public string Program { get; set; } = "";
    /// <summary>화면 이름: "프로그램-모델 구분자".</summary>
    public string Name { get; set; } = "";
    public string File { get; set; } = "";
    public long Size { get; set; }
    /// <summary>gguf 안의 general.architecture.</summary>
    public string Arch { get; set; } = "";
}

/// <summary>
/// PC에서 Koharu·LM Studio·Ollama·Lemonade가 내려받은 gguf 모델을 찾는다.
/// 글을 만드는 모델만 남긴다(gguf 머리에 &lt;arch&gt;.context_length가 있는 것). mmproj(그림 읽는 부분)·그림 모델(flux 등)은 뺀다.
/// 나뉜 파일(-00001-of-00003)은 첫 조각 하나로 친다.
/// 순서: Koharu 먼저, 그다음 프로그램 이름 순.
/// </summary>
public static class ModelScan
{
    static readonly Regex SplitPart = new(@"-(\d{5})-of-(\d{5})$", RegexOptions.IgnoreCase);
    static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    static string Local => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    /// <summary>설치된 프로그램과 그 모델 폴더(찾은 순서, 화면 알림용).</summary>
    public sealed record Source(string Program, bool Installed, string Folder);

    public static (List<FoundModel> models, List<Source> sources) Find(string koharuDir)
    {
        var sources = new List<Source>();
        var found = new List<FoundModel>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void AddDir(string program, string dir)
        {
            if (!Directory.Exists(dir)) return;
            foreach (var f in SafeFiles(dir, "*.gguf")) AddFile(program, f, null);
        }
        void AddFile(string program, string path, string? name)
        {
            var full = Path.GetFullPath(path);
            if (!seen.Add(full)) return;
            var stem = Path.GetFileNameWithoutExtension(full);
            if (stem.StartsWith("mmproj", StringComparison.OrdinalIgnoreCase)) return;
            var sm = SplitPart.Match(stem);
            if (sm.Success && sm.Groups[1].Value != "00001") return;
            var arch = TextModelArch(full);
            if (arch == null) return;
            long size = 0;
            try
            {
                size = new FileInfo(full).Length;
                if (sm.Success)
                {
                    var head = full[..^(sm.Value.Length + ".gguf".Length)];
                    size = 0;
                    for (int i = 1; i <= int.Parse(sm.Groups[2].Value); i++)
                    {
                        var part = $"{head}-{i:D5}-of-{sm.Groups[2].Value}.gguf";
                        if (System.IO.File.Exists(part)) size += new FileInfo(part).Length;
                    }
                }
            }
            catch { }
            var label = name ?? (sm.Success ? stem[..^sm.Value.Length] : stem);
            // 파일 이름이 model-Q4_K_M처럼 뭉뚱그린 것이면 저장소 폴더 이름을 앞에 쓴다
            var gm = GenericName.Match(label);
            if (name == null && gm.Success) label = Repo(full) + gm.Groups[2].Value;
            found.Add(new FoundModel { Program = program, Name = label, File = full, Size = size, Arch = arch });
        }

        // 1. Koharu: <koharu>\store\huggingface\models\<org>--<repo>\snapshots\<hash>\*.gguf
        var kStore = Path.Combine(koharuDir, "store", "huggingface", "models");
        sources.Add(new Source("Koharu", true, kStore));
        AddDir("Koharu", kStore);

        // 2. LM Studio: .lmstudio\settings.json의 downloadsFolder, 없으면 .lmstudio\models
        var lmData = Path.Combine(Home, ".lmstudio");
        bool lmInst = System.IO.File.Exists(Path.Combine(Local, "Programs", "LM Studio", "LM Studio.exe")) || Directory.Exists(lmData);
        var lmDir = Path.Combine(lmData, "models");
        try
        {
            var dl = JsonNode.Parse(System.IO.File.ReadAllText(Path.Combine(lmData, "settings.json")))?["downloadsFolder"]?.GetValue<string>();
            if (!string.IsNullOrWhiteSpace(dl)) lmDir = dl;
        }
        catch { }

        // 3. Ollama: OLLAMA_MODELS 또는 .ollama\models. manifests의 모델 층 → blobs\sha256-…
        var olDir = Environment.GetEnvironmentVariable("OLLAMA_MODELS");
        if (string.IsNullOrWhiteSpace(olDir)) olDir = Path.Combine(Home, ".ollama", "models");
        bool olInst = System.IO.File.Exists(Path.Combine(Local, "Programs", "Ollama", "ollama.exe")) || Directory.Exists(olDir);

        // 4. Lemonade: .cache\lemonade\config.json의 models_dir("auto"면 Hugging Face 캐시)와 extra_models_dir
        var leCfg = Path.Combine(Home, ".cache", "lemonade", "config.json");
        bool leInst = System.IO.File.Exists(Path.Combine(Local, "lemonade_server", "bin", "LemonadeServer.exe")) || System.IO.File.Exists(leCfg);
        string leDir = HfHubCache(), leExtra = "";
        try
        {
            var c = JsonNode.Parse(System.IO.File.ReadAllText(leCfg));
            var md = c?["models_dir"]?.GetValue<string>();
            if (!string.IsNullOrWhiteSpace(md) && md != "auto") leDir = md;
            leExtra = c?["extra_models_dir"]?.GetValue<string>() ?? "";
        }
        catch { }

        // Koharu 다음은 프로그램 이름 순(대소문자 무시): Lemonade, LM Studio, Ollama
        var others = new List<(string name, bool inst, Action scan, string folder)>
        {
            ("LM Studio", lmInst, () => AddDir("LM Studio", lmDir), lmDir),
            ("Ollama", olInst, () => ScanOllama(olDir, AddFile), olDir),
            ("Lemonade", leInst, () => AddDir("Lemonade", leDir), leDir),
        };
        others.Sort((a, b) => string.Compare(a.name, b.name, StringComparison.OrdinalIgnoreCase));
        foreach (var o in others)
        {
            sources.Add(new Source(o.name, o.inst, o.folder));
            if (o.inst) o.scan();
        }
        // Lemonade의 추가 폴더는 다른 프로그램 폴더(지금은 LM Studio models)를 가리키기도 한다.
        // 그 프로그램에서 이미 찾은 파일은 그 프로그램 이름으로 두고, 남은 것만 Lemonade로 친다.
        if (leInst && leExtra.Length > 0) AddDir("Lemonade", leExtra);

        // 한 프로그램 안에서 이름이 겹치면 상위 폴더 이름을 붙여 가른다
        foreach (var g in found.GroupBy(m => (m.Program, m.Name)).Where(g => g.Count() > 1))
            foreach (var m in g) m.Name = $"{Owner(m.File)}/{m.Name}";

        int Rank(string p) => p == "Koharu" ? 0 : 1;
        var ordered = found
            .OrderBy(m => Rank(m.Program))
            .ThenBy(m => m.Program, StringComparer.OrdinalIgnoreCase)
            .ThenBy(m => m.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        foreach (var m in ordered) m.Name = $"{m.Program}-{m.Name}";
        return (ordered, sources);
    }

    static readonly Regex GenericName = new(@"^(ggml-)?model([-.].*)?$", RegexOptions.IgnoreCase);

    /// <summary>gguf 파일이 든 저장소 이름(org--repo 꼴이면 repo, 아니면 바로 위 폴더).</summary>
    static string Repo(string file)
    {
        var dir = new DirectoryInfo(Path.GetDirectoryName(file)!);
        for (var d = dir; d != null; d = d.Parent)
            if (d.Name.Contains("--")) return d.Name.Split("--")[^1];
        return dir.Name;
    }

    /// <summary>gguf 파일의 위 폴더 가운데 모델 저장소를 가리키는 이름(Koharu·Hugging Face는 org--repo의 org).</summary>
    static string Owner(string file)
    {
        var dir = new DirectoryInfo(Path.GetDirectoryName(file)!);
        for (var d = dir; d != null; d = d.Parent)
            if (d.Name.Contains("--")) return d.Name.Replace("models--", "").Split("--")[0];
        return dir.Name;
    }

    static string HfHubCache()
    {
        var hub = Environment.GetEnvironmentVariable("HF_HUB_CACHE");
        if (!string.IsNullOrWhiteSpace(hub)) return hub;
        var home = Environment.GetEnvironmentVariable("HF_HOME");
        return Path.Combine(string.IsNullOrWhiteSpace(home) ? Path.Combine(Home, ".cache", "huggingface") : home, "hub");
    }

    static void ScanOllama(string dir, Action<string, string, string?> add)
    {
        var man = Path.Combine(dir, "manifests");
        if (!Directory.Exists(man)) return;
        foreach (var f in SafeFiles(man, "*"))
        {
            try
            {
                var layers = JsonNode.Parse(System.IO.File.ReadAllText(f))?["layers"]?.AsArray();
                var digest = layers?.FirstOrDefault(l => l?["mediaType"]?.GetValue<string>() == "application/vnd.ollama.image.model")?["digest"]?.GetValue<string>();
                if (digest == null) continue;
                var blob = Path.Combine(dir, "blobs", digest.Replace(':', '-'));
                if (!System.IO.File.Exists(blob)) continue;
                // manifests\<등록처>\<이름공간>\<모델>\<태그> → 모델:태그 (library 이름공간은 뺀다)
                var parts = Path.GetRelativePath(man, f).Split(Path.DirectorySeparatorChar);
                var tag = parts[^1];
                var model = string.Join("/", parts[1..^1].Where(p => p != "library"));
                add("Ollama", blob, $"{model}:{tag}");
            }
            catch { }
        }
    }

    static IEnumerable<string> SafeFiles(string dir, string pattern)
    {
        try
        {
            return Directory.EnumerateFiles(dir, pattern, new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = 0 }).ToList();
        }
        catch { return Array.Empty<string>(); }
    }

    /// <summary>글을 만드는 모델이면 architecture 이름, 아니면 null. gguf 머리의 키·값만 읽는다.</summary>
    public static string? TextModelArch(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 16);
            using var r = new BinaryReader(fs, Encoding.UTF8);
            if (r.ReadUInt32() != 0x46554747) return null; // "GGUF"
            r.ReadUInt32(); r.ReadUInt64();
            var kvCount = r.ReadUInt64();
            string? arch = null;
            var keys = new HashSet<string>();
            for (ulong i = 0; i < kvCount && i < 4096; i++)
            {
                var key = ReadStr(r);
                var type = r.ReadUInt32();
                if (key == "general.architecture" && type == 8) arch = ReadStr(r);
                else Skip(r, type);
                keys.Add(key);
                if (arch != null && keys.Contains(arch + ".context_length")) return arch;
            }
            return null;
        }
        catch { return null; }
    }

    static string ReadStr(BinaryReader r)
    {
        var n = r.ReadUInt64();
        if (n > 1 << 20) throw new InvalidDataException();
        return Encoding.UTF8.GetString(r.ReadBytes((int)n));
    }

    static void Skip(BinaryReader r, uint type)
    {
        switch (type)
        {
            case 0: case 1: case 7: r.BaseStream.Seek(1, SeekOrigin.Current); break;
            case 2: case 3: r.BaseStream.Seek(2, SeekOrigin.Current); break;
            case 4: case 5: case 6: r.BaseStream.Seek(4, SeekOrigin.Current); break;
            case 10: case 11: case 12: r.BaseStream.Seek(8, SeekOrigin.Current); break;
            case 8: r.BaseStream.Seek((long)r.ReadUInt64(), SeekOrigin.Current); break;
            case 9:
            {
                var t = r.ReadUInt32();
                var n = r.ReadUInt64();
                long fixedSize = t switch { 0 or 1 or 7 => 1, 2 or 3 => 2, 4 or 5 or 6 => 4, 10 or 11 or 12 => 8, _ => 0 };
                if (fixedSize > 0) r.BaseStream.Seek(fixedSize * (long)n, SeekOrigin.Current);
                else for (ulong i = 0; i < n; i++) Skip(r, t);
                break;
            }
            default: throw new InvalidDataException("gguf 값 종류 모름: " + type);
        }
    }
}
