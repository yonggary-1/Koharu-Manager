using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace KoharuManager.Core;

public sealed class Box
{
    public double X { get; set; }
    public double Y { get; set; }
    public double W { get; set; }
    public double H { get; set; }
}

public sealed class PageInfo
{
    public int Index { get; set; }
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public double Width { get; set; }
    public double Height { get; set; }
    /// <summary>원본 스캔 그림 파일 이름(작업 폴더 안 pages\).</summary>
    public string Image { get; set; } = "";
    /// <summary>코하루에서 막 읽었을 때만 있다: 어느 그림의 어느 자리인지(SourceFolders).</summary>
    [System.Text.Json.Serialization.JsonIgnore] public PageCut? Cut { get; set; }
}

public sealed class BlockInfo
{
    public string Id { get; set; } = "";
    public int Page { get; set; }
    /// <summary>쪽 안 번호(1부터). 화면의 상자 번호.</summary>
    public int No { get; set; }
    public string Source { get; set; } = "";
    public Box? Box { get; set; }
    /// <summary>준비할 때 Koharu에 들어 있던 번역.</summary>
    public string Original { get; set; } = "";
    /// <summary>Koharu가 놓은 자리: balloon(말풍선 안), panel(칸 안 말풍선 밖), page(칸 밖). 빈 값은 옛 세션(말풍선으로 본다).</summary>
    public string Area { get; set; } = "";
    /// <summary>준비할 때 Koharu에서 이 블록이 보였는지.</summary>
    public bool Visible { get; set; } = true;
    /// <summary>Koharu가 정한 역할: text 또는 sfx(Koharu 설정의 의성어를 켰을 때 효과음 블록).</summary>
    public string Role { get; set; } = "";
    public bool InBalloon => Area is "" or "balloon";
    /// <summary>Koharu가 잰 원문 글자 크기(px, 식자 계산용).</summary>
    public double SrcSize { get; set; }
    /// <summary>읽은 때의 번역 모양 {style, frame}(저장하지 않음, 반영 때만 씀).</summary>
    [System.Text.Json.Serialization.JsonIgnore] public JsonNode? Look { get; set; }
    /// <summary>이 블록 하나만 든 말풍선의 ID(말풍선에 블록이 여럿이거나 말풍선 밖이면 null). 저장하지 않음, 반영 때만 씀.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public string? Balloon { get; set; }
    /// <summary>이 블록을 품은 말풍선의 경계 상자(말풍선 밖이면 null). 저장하지 않음.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public Box? BalloonBox { get; set; }
    /// <summary>블록을 품은 말풍선 층 ID(블록이 여럿인 말풍선이어도). 말풍선 틀을 블록마다 나눌 때 쓴다.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public string? BalloonLayer { get; set; }

    static readonly Regex Punct = new(@"[!?！？…。、,.♡♥]");
    static readonly Regex KataOnly = new(@"^[ァ-ヺー・゙-゜]+$");
    static readonly Regex KanaOnly = new(@"^[ぁ-ゖァ-ヺー〜~゙-゜]+$");

    /// <summary>
    /// 효과음 꼴인지: 문장 부호 없이 한 글자 조각이거나, 6자 이하의 가타카나만,
    /// 또는 っ·ー로 끝나거나 ー가 들었거나 같은 글자가 이어지는 가나 소리말(ぬうう, わーっ).
    /// 말풍선 밖 블록에만 쓴다. 말풍선 밖이라도 문장은 효과음이 아니다(Koharu가 말풍선을 놓친 대사·해설).
    /// </summary>
    public static bool LooksLikeSfx(string text)
    {
        var s = Regex.Replace(text, @"\s", "");
        if (s.Length == 0) return true;
        if (Punct.IsMatch(s)) return false;
        if (s.Trim('ー', 'ｰ', '〜', '~').Length <= 1) return true;
        if (s.Length > 6) return false;
        if (KataOnly.IsMatch(s)) return true;
        if (!KanaOnly.IsMatch(s)) return false;
        if ("っッー〜~".Contains(s[^1]) || s.Contains('ー')) return true;
        for (int i = 0; i + 1 < s.Length; i++) if (s[i] == s[i + 1]) return true;
        return false;
    }

    /// <summary>문장 기호만 있는지: 글자·숫자가 하나도 없는 원문(…, ！？, ーー). 빈 원문은 아니다.</summary>
    public bool IsMarks
    {
        get
        {
            bool any = false;
            foreach (var r in Source.EnumerateRunes())
            {
                if (System.Text.Rune.IsWhiteSpace(r)) continue;
                if (r.Value is not ('ー' or 'ｰ') && (System.Text.Rune.IsLetter(r) || System.Text.Rune.IsNumber(r))) return false;
                any = true;
            }
            return any;
        }
    }

    /// <summary>한국에서 쓰지 않는 문장 기호 → 한국에서 쓰는 기호. 전각 기호(！？（）)는 표 없이 반각으로 바꾼다.</summary>
    static readonly Dictionary<char, string> MarkTable = new()
    {
        ['。'] = ".", ['｡'] = ".", ['、'] = ",", ['､'] = ",", ['・'] = "·", ['･'] = "·", ['…'] = "...", ['⋯'] = "...", ['‥'] = "..",
        ['〜'] = "~", ['ー'] = "―", ['ｰ'] = "―", ['—'] = "―", ['─'] = "―", ['「'] = "“", ['」'] = "”", ['｢'] = "“", ['｣'] = "”", ['『'] = "‘", ['』'] = "’", ['〝'] = "“", ['〞'] = "”", ['〟'] = "”",
        ['‼'] = "!!", ['⁇'] = "??", ['⁈'] = "?!", ['⁉'] = "!?", ['❗'] = "!", ['❕'] = "!", ['❓'] = "?", ['❔'] = "?", ['\u3000'] = " ",
    };

    /// <summary>문장 기호만 있는 원문의 번역: 한국에서 쓰지 않는 기호만 한국에서 쓰는 기호로 바꾸고 나머지는 그대로 둔다(모델에 묻지 않음).</summary>
    public static string KoreanMarks(string source)
    {
        var s = new System.Text.StringBuilder();
        foreach (var c in source.Replace("\r", "").Replace("\n", "").Trim())
        {
            if (MarkTable.TryGetValue(c, out var to)) s.Append(to);
            else if (c is >= '！' and <= '～') s.Append((char)(c - 0xFEE0));
            else if (c != '\uFE0F') s.Append(c);   // 그림 글자 표시 부호는 뺀다
        }
        return s.ToString();
    }

    static readonly Regex Marks = new(@"[\s\p{P}\p{S}ー〜～ｰ]+");
    static readonly Regex Repeat = new(@"(.)\1+");

    /// <summary>
    /// 감탄사·기합·신음·비명 꼴인지: 문장 부호·물결표·장음을 빼고 이어지는 같은 글자를 하나로 세었을 때 가나만 3자 이하(あっ, はぁ, きゃあああ).
    /// 짧은 보통 말(でも, はい)도 조금 섞인다. 식자의 세로쓰기 판단에만 쓴다.
    /// </summary>
    public static bool LooksLikeCry(string text)
    {
        var s = Repeat.Replace(Marks.Replace(text, ""), "$1");
        return s.Length is > 0 and <= 3 && s.All(c => c is >= 'ぁ' and <= 'ゖ' or >= 'ァ' and <= 'ヺ');
    }

    /// <summary>번역에서 뺄 효과음: Koharu가 효과음으로 분류했거나, 말풍선 밖에서 효과음 꼴인 것.</summary>
    public bool IsSfx => Role is "sfx" or "onomatopoeia" || (!InBalloon && LooksLikeSfx(Source));
}

/// <summary>작품 용어집 한 줄: 원문 → 번역어 (설명).</summary>
public sealed class GlossEntry
{
    public string Src { get; set; } = "";
    public string Dst { get; set; } = "";
    public string Info { get; set; } = "";
}

/// <summary>블록 하나의 선택: 후보 번호(0부터) 또는 직접 고친 글.</summary>
public sealed class Choice
{
    public int Pick { get; set; }
    public string? Custom { get; set; }
}

public sealed class SessionData
{
    public string ProjectKey { get; set; } = "";
    public string Created { get; set; } = "";
    public List<string> Models { get; set; } = new();
    public List<PageInfo> Pages { get; set; } = new();
    public List<BlockInfo> Blocks { get; set; } = new();
    /// <summary>블록 ID → 모델 순서대로의 번역 후보.</summary>
    public Dictionary<string, List<string>> Candidates { get; set; } = new();
    public Dictionary<string, Choice> Choices { get; set; } = new();
    /// <summary>준비 단계: ocr(원문 확인 기다림), translated(고르기 가능).</summary>
    public string Stage { get; set; } = "";
    /// <summary>효과음(말풍선 밖의 짧은 소리말·글자 조각, Koharu가 효과음으로 분류한 것)은 번역하지 않고 원래 그림을 남긴다.</summary>
    public bool SkipSfx { get; set; } = true;
    /// <summary>문장 기호만 있는 블록도 번역할지. 기본은 빼고, 윗줄 [문장기호 번역]을 누른 동안만 넣는다(사용자 지시 2026-12-25).</summary>
    public bool TranslateMarks { get; set; }
    /// <summary>블록마다 손으로 정한 것: true면 뺀다, false면 넣는다. 없으면 TranslateMarks·SkipSfx를 따른다.</summary>
    public Dictionary<string, bool> SkipOverride { get; set; } = new();
    /// <summary>작품 메모: 번역 지시로 모든 요청에 넣는다(예: 화자 ボク는 남자아이).</summary>
    public string Memo { get; set; } = "";
    /// <summary>작품 용어집: 그 원문이 든 묶음마다 넣고, 번역어가 빠지면 다시 묻는다.</summary>
    public List<GlossEntry> Glossary { get; set; } = new();
    /// <summary>번역하지 않는 쪽(쪽 ID). 번역에 보내지 않고, 반영할 때 Koharu의 그 쪽은 건드리지 않는다.</summary>
    public List<string> SkipPages { get; set; } = new();
    /// <summary>식자 방식: koharu(Koharu가 맞춤), carrot100, carrot80, uniform(쪽 크기 맞춤), uniformfill(+ 넓은 말풍선 채우기). Typeset.cs.</summary>
    public string Typeset { get; set; } = "uniformfill";
    /// <summary>식자 글꼴 묶음 Id(settings.json typeset.fonts).</summary>
    public string TypesetFont { get; set; } = "crema";
    /// <summary>마지막으로 보던 쪽(0부터). 다시 열면 이 쪽에서 이어서 고른다.</summary>
    public int LastPage { get; set; }
    /// <summary>블록 ID → 말풍선 경로(get_layer로 받은 것, 식자 계산용).</summary>
    public Dictionary<string, string> Shapes { get; set; } = new();
    /// <summary>식자를 바꾸기 전 Koharu의 번역 모양 {style, frame}(JSON). "koharu"로 돌아갈 때 되돌린다.</summary>
    public Dictionary<string, string> KoharuLook { get; set; } = new();
    /// <summary>Koharu Manager가 Koharu에 글자 지우기(inpaint)를 시킨 블록 ID. 반영·내보내기 때 여기 없는 블록만 지운다.</summary>
    public List<string> Cleaned { get; set; } = new();
    /// <summary>Koharu Manager로 손으로 넣은 블록 ID → 그린 상자(쪽 픽셀). 글자 지우기를 이 상자로 하고, 이 블록만 지울 수 있다.</summary>
    public Dictionary<string, Box> Added { get; set; } = new();
    /// <summary>블록 ID → 당근 글꼴 판단기가 고른 "글꼴 id:당근 굵기"(예 nanum-myeongjo:700). 식자 글꼴 "당근 판단"이 쓴다.</summary>
    public Dictionary<string, string> CarrotFonts { get; set; } = new();
    /// <summary>블록 ID → FontDNA가 고른 글꼴 "가족 이름\t굵기\t파일\t모음 번호"("-"는 판단 못 함). 식자 글꼴 "FontDNA 판단"이 쓴다.</summary>
    public Dictionary<string, string> FontDnaFonts { get; set; } = new();
    /// <summary>원문에서 잰 장평·빈틈(Spacing.cs). "*"는 프로젝트 전체, 그 밖은 FontDnaFonts 값마다. 비우면 다음 식자 때 다시 잰다.</summary>
    public Dictionary<string, Spacing.Fit> SourceSpacing { get; set; } = new();
    /// <summary>마지막 식자에서 시작 크기 하한(StartFloor) 아래로 줄여 놓은 블록과 그 크기. 화면에 빨간 상자로 보인다.</summary>
    public Dictionary<string, int> TypesetSmall { get; set; } = new();
    /// <summary>블록 ID → 손으로 정한 번역 쓰기 방향("horizontal"·"vertical"). 없으면 식자 계산이 정한다(사용자 지시 2026-12-23).</summary>
    public Dictionary<string, string> Directions { get; set; } = new();
    /// <summary>마지막 식자 계산이 (손으로 정한 것과 상관없이) 세로쓰기로 정한 블록. 화면의 가로/세로 단추가 지금 방향을 아는 데 쓴다.</summary>
    public List<string> TypesetVertical { get; set; } = new();
    /// <summary>블록 ID → Koharu에 마지막으로 써 넣었거나 읽은 번역. [코하루에서 읽어오기]가 Koharu에서 고친 글을 가려내는 기준(사용자 지시 2026-12-24).</summary>
    public Dictionary<string, WrittenText> Written { get; set; } = new();
    /// <summary>번역 틀을 사용자가 Koharu에서 바꾼 블록. 말풍선 외곽선으로 다시 만들지 않고 그 틀을 그대로 쓴다.</summary>
    public List<string> KoharuFrames { get; set; } = new();
    /// <summary>블록 ID → 세로 글을 놓으려고 매니저가 Koharu에 보낸 상자(마지막 둘: 쓰다가 멈춰도 알아보게). 이 상자가 아니면 사용자가 옮긴 것이다.</summary>
    public Dictionary<string, List<Box>> VerticalBoxes { get; set; } = new();
}

/// <summary>일괄 바꾸기 되돌리기용: 바꾸기 전 블록의 후보와 직접 고친 글.</summary>
public sealed class UndoStep
{
    public string Label { get; set; } = "";
    public Dictionary<string, List<string>> Candidates { get; set; } = new();
    public Dictionary<string, string?> Customs { get; set; } = new();
}

public sealed class FindHit
{
    public string Block { get; set; } = "";
    public int Page { get; set; }
    public int No { get; set; }
    /// <summary>맞은 곳이 있는 글: 원문이면 -2, 직접 고친 글이면 -1, 아니면 후보 번호.</summary>
    public List<int> Where { get; set; } = new();
    public string Text { get; set; } = "";
    public string After { get; set; } = "";
}

/// <summary>
/// Koharu 프로젝트 하나의 Koharu Manager 작업. 데이터 파일(DataStore) 안 projects/&lt;열쇠&gt;/에 둔다.
/// Save()는 메모리의 데이터 파일 내용만 고치고, Flush()가 파일에 쓴다(프로젝트를 바꿀 때, 끌 때, 오래 걸리는 작업이 끝날 때, [저장]).
/// 쪽 그림·번역 기록은 다시 받을 수 있는 사본이라 임시 폴더(Dir)에 둔다.
/// </summary>
public sealed class Session
{
    public SessionData Data { get; private set; } = new();
    /// <summary>Koharu 프로젝트 첫 쪽 id.</summary>
    public string Key { get; }
    /// <summary>사본 폴더(임시 폴더 아래 KoharuManager\&lt;열쇠&gt;): 쪽 그림, 미리 보기, 번역 기록.</summary>
    public string Dir { get; }
    readonly DataStore _store;
    readonly List<UndoStep> _undo = new();

    public Session(DataStore store, string key)
    {
        _store = store; Key = key;
        Dir = Path.Combine(DataStore.CacheRoot, key);
        Directory.CreateDirectory(Dir); Directory.CreateDirectory(PagesDir);
    }

    public string PagesDir => Path.Combine(Dir, "pages");
    string Prefix => DataStore.ProjectDir(Key);

    public static Session? TryLoad(DataStore store, string key)
    {
        var data = store.Get<SessionData>(DataStore.ProjectDir(key) + "session.json");
        if (data == null) return null;
        var s = new Session(store, key) { Data = data };
        s._undo.AddRange(store.Get<List<UndoStep>>(DataStore.ProjectDir(key) + "undo.json") ?? new());
        return s;
    }

    /// <summary>예전 작업 폴더(session.json, undo.json)를 읽는다. 데이터 파일로 옮겨 담을 때만 쓴다.</summary>
    public static (SessionData Data, List<UndoStep> Undo)? ReadLegacy(string dir)
    {
        var f = Path.Combine(dir, "session.json");
        if (!File.Exists(f)) return null;
        var data = JsonSerializer.Deserialize<SessionData>(File.ReadAllText(f), Settings.Json) ?? new SessionData();
        var u = Path.Combine(dir, "undo.json");
        var undo = File.Exists(u) ? JsonSerializer.Deserialize<List<UndoStep>>(File.ReadAllText(u), Settings.Json) ?? new() : new List<UndoStep>();
        return (data, undo);
    }

    /// <summary>예전 작업을 데이터 파일에 그대로 넣는다(옮겨 담기).</summary>
    public static void PutLegacy(DataStore store, string key, SessionData data, List<UndoStep> undo)
    {
        store.Put(DataStore.ProjectDir(key) + "session.json", data);
        store.Put(DataStore.ProjectDir(key) + "undo.json", undo);
    }

    /// <summary>반영 전 번역 같은 백업을 데이터 파일에 넣는다. 프로젝트마다 최근 10개만 남긴다.</summary>
    public void PutBackup(string name, object value)
    {
        _store.Put(Prefix + "backups/" + name, value);
        var all = _store.Names(Prefix + "backups/");
        foreach (var old in all.Take(Math.Max(0, all.Count - 10))) _store.Remove(old);
    }

    /// <summary>새로 읽은 내용으로 바꾼다. 작품 메모·용어집·효과음 빼기 설정·번역 안 하는 쪽은 이어 쓴다.</summary>
    public void Reset(SessionData data)
    {
        data.Memo = Data.Memo; data.Glossary = Data.Glossary; data.SkipSfx = Data.SkipSfx; data.TranslateMarks = Data.TranslateMarks;
        KeepVertical(data);
        data.Typeset = Data.Typeset; data.TypesetFont = Data.TypesetFont; data.KoharuLook = Data.KoharuLook;
        data.Cleaned = Data.Cleaned; data.CarrotFonts = Data.CarrotFonts; data.FontDnaFonts = Data.FontDnaFonts;
        data.SkipPages = Data.SkipPages.Where(id => data.Pages.Any(p => p.Id == id)).ToList();
        Data = data; _undo.Clear(); Save();
    }

    /// <summary>Koharu에 남아 있는 세로 글 상자와 그 말풍선 모양을 이어 쓴다. 없으면 그 상자를 원래 틀로 잘못 본다.</summary>
    void KeepVertical(SessionData to)
    {
        to.VerticalBoxes = Data.VerticalBoxes;
        foreach (var id in Data.VerticalBoxes.Keys)
            if (Data.Shapes.TryGetValue(id, out var p)) to.Shapes.TryAdd(id, p);
    }

    /// <summary>
    /// 리셋: 읽은 블록·번역 후보·선택·되돌리기를 모두 비우고 준비 전 상태로 돌린다.
    /// 작품 메모·용어집·효과음 빼기 설정·번역 안 하는 쪽은 남긴다. Koharu 프로젝트는 건드리지 않는다.
    /// </summary>
    public void Clear()
    {
        var fresh = new SessionData
        {
            ProjectKey = Data.ProjectKey, Memo = Data.Memo, Glossary = Data.Glossary,
            SkipSfx = Data.SkipSfx, TranslateMarks = Data.TranslateMarks, SkipPages = Data.SkipPages,
            Typeset = Data.Typeset, TypesetFont = Data.TypesetFont, KoharuLook = Data.KoharuLook,
            Cleaned = Data.Cleaned, // 리셋해도 Koharu의 글자 지운 결과는 그대로 남는다
            CarrotFonts = Data.CarrotFonts,   // 글꼴 판단은 Koharu 블록에 붙은 것이라 남긴다
            FontDnaFonts = Data.FontDnaFonts,
        };
        KeepVertical(fresh);
        Data = fresh;
        _undo.Clear();
        Save();
    }

    /// <summary>이 쪽을 번역하지 않는지.</summary>
    public bool PageSkipped(int pageIndex) =>
        pageIndex >= 0 && pageIndex < Data.Pages.Count && Data.SkipPages.Contains(Data.Pages[pageIndex].Id);

    public void SetPageSkip(int pageIndex, bool skip)
    {
        var id = Data.Pages[pageIndex].Id;
        Data.SkipPages.Remove(id);
        if (skip) Data.SkipPages.Add(id);
        Save();
    }

    /// <summary>이 블록을 번역에서 빼는지(문장 기호만 있거나 효과음이거나 손으로 뺀 것).</summary>
    public bool Skipped(BlockInfo b) =>
        Data.SkipOverride.TryGetValue(b.Id, out var s) ? s : b.IsMarks ? !Data.TranslateMarks : Data.SkipSfx && b.IsSfx;

    /// <summary>문장 기호만 있는 블록을 번역할지 정한다([문장기호 번역]). 넣으면 번역도 바로 채운다.</summary>
    public void SetMarks(bool on) { Data.TranslateMarks = on; FillMarks(); Save(); }

    /// <summary>번역에 넣은 기호 블록 가운데 번역이 없는 것을 채운다. 모델에 묻지 않고 기호 표로 바꾼다. 긴 작업이 읽는 중일 수 있어 새 사전으로 바꿔 넣는다.</summary>
    public void FillMarks()
    {
        int n = Data.Models.Count;
        if (Data.Stage != "translated" || n == 0) return;
        var need = Data.Blocks.Where(b => b.IsMarks && !Skipped(b)
            && !(Data.Candidates.TryGetValue(b.Id, out var c) && c.Count == n && c.Any(t => !string.IsNullOrWhiteSpace(t)))).ToList();
        if (need.Count == 0) return;
        var all = new Dictionary<string, List<string>>(Data.Candidates);
        foreach (var b in need) all[b.Id] = Enumerable.Repeat(BlockInfo.KoreanMarks(b.Source), n).ToList();
        Data.Candidates = all;
    }

    /// <summary>Koharu에서 숨길 블록: 빠졌고 직접 고친 글도 없는 것.</summary>
    public bool Hidden(BlockInfo b) =>
        Skipped(b) && !(Data.Choices.TryGetValue(b.Id, out var c) && c.Custom != null);

    public void SetSkip(string block, bool? skip)
    {
        if (skip == null) Data.SkipOverride.Remove(block); else Data.SkipOverride[block] = skip.Value;
        FillMarks();
        Save();
    }

    /// <summary>번역 쓰기 방향을 손으로 정한다. null이면 자동(식자 계산)으로 돌린다. 긴 작업이 읽는 중일 수 있어 새 사전으로 바꿔 넣는다.</summary>
    public void SetDirection(string block, string? dir) => SetDirections(new[] { block }, dir);

    /// <summary>여러 블록의 쓰기 방향을 한꺼번에 정한다(한 번만 저장).</summary>
    public void SetDirections(IEnumerable<string> blocks, string? dir)
    {
        if (dir is not (null or "horizontal" or "vertical")) throw new ArgumentException("모르는 쓰기 방향: " + dir);
        var next = new Dictionary<string, string>(Data.Directions);
        foreach (var block in blocks) { if (dir == null) next.Remove(block); else next[block] = dir; }
        Data.Directions = next;
        Save();
    }

    /// <summary>"원문 → 번역어 (설명)" 또는 "원문=번역어" 꼴의 줄들을 용어집으로 읽는다.</summary>
    public static List<GlossEntry> ParseGlossary(string text)
    {
        var list = new List<GlossEntry>();
        foreach (var raw in text.Replace("\r", "").Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith("#")) continue;
            var m = Regex.Match(line, @"^(.+?)\s*(?:→|->|=|\t)\s*(.+?)\s*(?:[(（](.*)[)）])?$");
            if (!m.Success) continue;
            list.Add(new GlossEntry { Src = m.Groups[1].Value.Trim(), Dst = m.Groups[2].Value.Trim(), Info = m.Groups[3].Value.Trim() });
        }
        return list;
    }

    public static string GlossaryText(IEnumerable<GlossEntry> list) =>
        string.Join("\n", list.Select(g => $"{g.Src} → {g.Dst}" + (g.Info.Length > 0 ? $" ({g.Info})" : "")));

    readonly object _lock = new();
    /// <summary>지금 상태를 데이터 파일 내용(메모리)에 넣는다. 파일에는 Flush 때 쓴다.</summary>
    public void Save()
    {
        lock (_lock)
        {
            _store.Put(Prefix + "session.json", Data);
            _store.Put(Prefix + "undo.json", _undo);
        }
    }

    /// <summary>지금 상태를 데이터 파일에 쓴다.</summary>
    public void Flush()
    {
        Save();
        _store.Flush();
    }

    public int UndoCount => _undo.Count;

    /// <summary>되돌리기 기록을 비운다(원문 다시 읽기로 블록이 바뀐 뒤).</summary>
    public void ClearUndo() { lock (_lock) _undo.Clear(); }

    /// <summary>블록에 지금 고른 글.</summary>
    public string Selected(string block)
    {
        var c = Data.Choices.TryGetValue(block, out var ch) ? ch : new Choice();
        if (c.Custom != null) return c.Custom;
        var list = Data.Candidates.TryGetValue(block, out var l) ? l : new List<string>();
        return c.Pick >= 0 && c.Pick < list.Count ? list[c.Pick] : "";
    }

    public void SetChoice(string block, int pick, string? custom)
    {
        if (custom != null && custom.Length == 0) custom = null; // 비우면 후보로 돌아감
        if (custom == null && pick == 0) Data.Choices.Remove(block);
        else Data.Choices[block] = new Choice { Pick = pick, Custom = custom };
        Save();
    }

    static Regex MakeRegex(string query, bool regex) =>
        new(regex ? query : Regex.Escape(query), RegexOptions.CultureInvariant);

    /// <summary>찾기. field: "translation"(후보와 직접 고친 글) 또는 "source".</summary>
    public List<FindHit> Find(string query, string field, bool regex, string? replacement = null)
    {
        var hits = new List<FindHit>();
        if (string.IsNullOrEmpty(query)) return hits;
        var re = MakeRegex(query, regex);
        foreach (var b in Data.Blocks)
        {
            var hit = new FindHit { Block = b.Id, Page = b.Page, No = b.No };
            if (field == "source")
            {
                if (re.IsMatch(b.Source)) { hit.Where.Add(-2); hit.Text = b.Source; }
            }
            else
            {
                var cands = Data.Candidates.TryGetValue(b.Id, out var l) ? l : new List<string>();
                for (int i = 0; i < cands.Count; i++) if (re.IsMatch(cands[i])) hit.Where.Add(i);
                if (Data.Choices.TryGetValue(b.Id, out var ch) && ch.Custom != null && re.IsMatch(ch.Custom)) hit.Where.Add(-1);
                if (hit.Where.Count > 0)
                {
                    var sel = Selected(b.Id);
                    hit.Text = re.IsMatch(sel) ? sel : (hit.Where[0] >= 0 ? cands[hit.Where[0]] : sel);
                    if (replacement != null) hit.After = re.Replace(hit.Text, regex ? replacement : replacement.Replace("$", "$$"));
                }
            }
            if (hit.Where.Count > 0) hits.Add(hit);
        }
        return hits;
    }

    /// <summary>체크한 블록에서 모든 후보와 직접 고친 글에 바꾸기를 적용한다. 바뀐 블록 수.</summary>
    public int Replace(string query, string replacement, bool regex, IEnumerable<string> blocks, string label)
    {
        var re = MakeRegex(query, regex);
        var repl = regex ? replacement : replacement.Replace("$", "$$");
        var step = new UndoStep { Label = label };
        int changed = 0;
        foreach (var id in blocks.Distinct())
        {
            bool any = false;
            if (Data.Candidates.TryGetValue(id, out var cands))
            {
                var before = cands.ToList();
                for (int i = 0; i < cands.Count; i++)
                {
                    var n = re.Replace(cands[i], repl);
                    if (n != cands[i]) { cands[i] = n; any = true; }
                }
                if (any) step.Candidates[id] = before;
            }
            if (Data.Choices.TryGetValue(id, out var ch) && ch.Custom != null)
            {
                var n = re.Replace(ch.Custom, repl);
                if (n != ch.Custom) { step.Customs[id] = ch.Custom; ch.Custom = n; any = true; }
            }
            if (any) changed++;
        }
        if (changed > 0) { _undo.Add(step); Save(); }
        return changed;
    }

    /// <summary>마지막 일괄 바꾸기를 되돌린다. 되돌린 이름, 없으면 null.</summary>
    public string? Undo()
    {
        if (_undo.Count == 0) return null;
        var step = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        foreach (var (id, list) in step.Candidates) Data.Candidates[id] = list;
        foreach (var (id, custom) in step.Customs)
            if (Data.Choices.TryGetValue(id, out var ch)) ch.Custom = custom;
        Save();
        return step.Label;
    }

    /// <summary>Koharu에 넣을 최종 번역(블록 ID → 글). 숨길 블록과 번역 안 하는 쪽은 준비 때 번역을 그대로 둔다.</summary>
    public Dictionary<string, string> Finals() =>
        Data.Blocks.ToDictionary(b => b.Id, b => Hidden(b) || PageSkipped(b.Page) ? b.Original : Selected(b.Id));
}
