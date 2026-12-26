using System.Text.Json;
using System.Text.Json.Serialization;

namespace KoharuManager.Core;

/// <summary>후보 모델 하나: 화면에 보일 이름(설치 프로그램-모델 구분자)과 llama-server로 띄울 gguf 파일.</summary>
public sealed class ModelEntry
{
    public string Name { get; set; } = "";
    /// <summary>모델을 내려받은 프로그램(Koharu, LM Studio, Ollama, Lemonade).</summary>
    public string Program { get; set; } = "";
    public string File { get; set; } = "";
    /// <summary>이 모델만 더 줄 llama-server 인자.</summary>
    public string ExtraArgs { get; set; } = "";
}

/// <summary>설정. 실행 파일 옆 데이터 파일(Koharu-Manager.data, DataStore) 안에 두고, 바꿀 때마다 저장한다.
/// 데이터 파일이 없던 때의 settings.json은 처음 켤 때 데이터 파일로 옮겨 담는다(Migrate).</summary>
public sealed class Settings
{
    public string KoharuMcpUrl { get; set; } = "http://127.0.0.1:7878/mcp";
    public string LlamaServer { get; set; } = "";
    public int Port { get; set; } = 8090;
    public int Context { get; set; } = 65536;
    public int Parallel { get; set; } = 8;
    public string ServerArgs { get; set; } = "-ngl 99 --jinja --reasoning-budget 0 --cache-ram 0";
    /// <summary>번역 엔진(Engine.cs): 한 번에 보낼 최대 줄 수, 앞 내용 줄 수, 온도.</summary>
    public int ChunkLines { get; set; } = 40;
    /// <summary>묶음 하나의 원문 글자 수 목표. 0이면 쪽 단위로 묶는다.</summary>
    public int ChunkChars { get; set; } = 400;
    public int ContextLines { get; set; } = 6;
    public double Temperature { get; set; } = 0.1;
    /// <summary>답을 JSON 스키마 문법으로 묶을지. 묶으면 형식은 확실하지만 생성이 느려진다.</summary>
    public bool JsonSchema { get; set; } = false;
    /// <summary>번역 전에 원문 전체에서 이름 후보를 모아 표기를 먼저 정할지, 후보 기준(나온 줄 수)과 최대 개수.</summary>
    public bool AutoNames { get; set; } = true;
    public int NameMinCount { get; set; } = 3;
    public int NameMaxCandidates { get; set; } = 120;
    public string SourceLanguage { get; set; } = "JA";
    public string TargetLanguage { get; set; } = "KO";
    public string PromptFile { get; set; } = "";
    public string GlossaryFile { get; set; } = "";
    public List<ModelEntry> Models { get; set; } = new();
    public List<string> PrevKeys { get; set; } = new() { "ArrowLeft", "KeyQ" };
    public List<string> NextKeys { get; set; } = new() { "ArrowRight", "KeyE", "Space" };
    /// <summary>[이 쪽 번역 안 함]·[다시 스캔]·[글자 블록 추가] 단축키. 처음에는 비어 있고 설정에서 정한다(사용자 지시 2026-12-23).</summary>
    public List<string> PageSkipKeys { get; set; } = new();
    public List<string> RescanKeys { get; set; } = new();
    public List<string> AddBlockKeys { get; set; } = new();
    /// <summary>예전 작업 폴더(settings.json 옆 work). 데이터 파일로 옮겨 담을 때만 읽는다.</summary>
    public string WorkDir { get; set; } = "work";
    /// <summary>식자(글자 크기·줄바꿈) 계산 값. 방식 선택은 프로젝트마다 세션에 둔다.</summary>
    public TypesetSettings Typeset { get; set; } = new();
    /// <summary>당근(CarrotMangaTranslator) 설치 폴더. 비면 내려받기 폴더에서 찾는다. 당근의 글꼴 판단기와 글꼴 파일을 읽기만 한다.</summary>
    public string CarrotDir { get; set; } = "";
    /// <summary>새로 만드는 코하루 프로젝트(.khr)를 둘 폴더. 번들은 그 안에 번들 이름 폴더를 만들어 둔다(사용자 지시 2026-12-26). 비면 코하루의 projects 폴더.</summary>
    public string SaveDir { get; set; } = "";

    [JsonIgnore] public string Path { get; private set; } = "";

    public static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static Settings Load(string path)
    {
        var s = File.Exists(path)
            ? JsonSerializer.Deserialize<Settings>(File.ReadAllText(path), Json) ?? new Settings()
            : new Settings();
        s.Path = path;
        s.Typeset.EnsureDefaults();
        return s;
    }

    [JsonIgnore] DataStore? _store;

    /// <summary>데이터 파일에 붙인다: 이 뒤로 Save()는 데이터 파일에 쓴다.</summary>
    public void AttachStore(DataStore store) => _store = store;

    public void Save()
    {
        if (_store != null) { _store.Put(DataStore.SettingsName, this); _store.Flush(); }
        else File.WriteAllText(Path, JsonSerializer.Serialize(this, Json));
    }

    /// <summary>작업 폴더의 절대 경로(상대 경로면 settings.json 옆).</summary>
    public string WorkRoot => System.IO.Path.IsPathRooted(WorkDir)
        ? WorkDir
        : System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Path) ?? ".", WorkDir);
}
