// SPDX-License-Identifier: GPL-3.0-only
// Koharu Manager, Copyright (C) 2026 yonggary-1
// Adapted from the text-layout code of CarrotMangaTranslator 3.11.1 by ucx0204 (GPL-3.0-only),
// https://github.com/ucx0204/CarrotMangaTranslator. Ported to C# and modified since 2026-12-15.
// This program comes with ABSOLUTELY NO WARRANTY. See the LICENSE file.

using System.Text;
using System.Text.RegularExpressions;

namespace KoharuManager.Core;

/// <summary>식자 계산에 쓰는 글꼴·여백 값(settings.json의 typeset).</summary>
public sealed class TypesetSettings
{
    /// <summary>말풍선 안 글꼴(Koharu에 넘길 이름)과 폭을 잴 글꼴 파일.</summary>
    public string BalloonFamily { get; set; } = "Noto Serif KR";
    public string BalloonFile { get; set; } = @"C:\Windows\Fonts\NotoSerifKR-VF.ttf";
    /// <summary>말풍선 밖 글꼴.</summary>
    public string OtherFamily { get; set; } = "Noto Sans KR";
    public string OtherFile { get; set; } = @"C:\Windows\Fonts\NotoSansKR-VF.ttf";
    public int Weight { get; set; } = 500;
    /// <summary>말풍선 안쪽 여백 비율(당근 기본 0.12, 사용자 지시로 0.05 — 2026-12-17).</summary>
    public double Padding { get; set; } = 0.05;
    /// <summary>번역 글꼴의 장평·자간을 원문에서 잰 값에 맞춘다(Spacing.cs, 사용자 지시 2026-12-23).</summary>
    public bool MatchSpacing { get; set; } = true;
    /// <summary>저장된 설정을 새 기본값으로 올린 단계. 1: 여백 0.12 → 0.05.</summary>
    public int Rev { get; set; }
    public double LineHeight { get; set; } = 1.18;
    /// <summary>Koharu가 잰 원문 글자 크기를 실제 원문 글자 높이로 바꾸는 배율(Koharu 값이 작게 나와 1.4).</summary>
    public double SourceScale { get; set; } = 1.4;
    public int MinSize { get; set; } = 10;
    /// <summary>크기를 찾기 시작하는 값의 하한. 원문 크기가 작게 재져도 이 크기부터 들어가는지 본다(사용자 지시 2026-12-17).</summary>
    public int StartFloor { get; set; } = 40;

    /// <summary>화면에서 고르는 글꼴 묶음. 세션의 TypesetFont가 이 Id를 가리킨다.</summary>
    public List<FontSet> Fonts { get; set; } = new()
    {
        new() { Id = "crema", Label = "명품명조 + 남산 장체 (추천)", BalloonFamily = "THELuxMj2B", BalloonFile = @"C:\Windows\Fonts\CREMA_MYUNGJO2B.ttf",
                OtherFamily = "SeoulNamsan CB", OtherFile = @"C:\Windows\Fonts\SeoulNamsanB.ttf", Weight = 400 },
        new() { Id = "noto", Label = "Noto 명조 + 고딕", BalloonFamily = "Noto Serif KR", BalloonFile = @"C:\Windows\Fonts\NotoSerifKR-VF.ttf",
                OtherFamily = "Noto Sans KR", OtherFile = @"C:\Windows\Fonts\NotoSansKR-VF.ttf", Weight = 500 },
        new() { Id = "namsan", Label = "모두 남산 장체", BalloonFamily = "SeoulNamsan CB", BalloonFile = @"C:\Windows\Fonts\SeoulNamsanB.ttf",
                OtherFamily = "SeoulNamsan CB", OtherFile = @"C:\Windows\Fonts\SeoulNamsanB.ttf", Weight = 400 },
        new() { Id = "carrot", Label = "당근 판단 (판단 못 한 블록은 명품명조 + 남산 장체)", Carrot = true,
                BalloonFamily = "THELuxMj2B", BalloonFile = @"C:\Windows\Fonts\CREMA_MYUNGJO2B.ttf",
                OtherFamily = "SeoulNamsan CB", OtherFile = @"C:\Windows\Fonts\SeoulNamsanB.ttf", Weight = 400 },
        new() { Id = "fontdna", Label = "FontDNA 판단: 원문 글자와 닮은 설치 글꼴 (판단 못 한 블록은 명품명조 + 남산 장체)", FontDna = true,
                BalloonFamily = "THELuxMj2B", BalloonFile = @"C:\Windows\Fonts\CREMA_MYUNGJO2B.ttf",
                OtherFamily = "SeoulNamsan CB", OtherFile = @"C:\Windows\Fonts\SeoulNamsanB.ttf", Weight = 400 },
    };

    /// <summary>예전에 저장한 설정에 없는 기본 글꼴 묶음(당근 판단)을 더한다.</summary>
    public void EnsureDefaults()
    {
        if (!Fonts.Any(f => f.Carrot)) Fonts.Add(new TypesetSettings().Fonts.First(f => f.Carrot));
        if (!Fonts.Any(f => f.FontDna)) Fonts.Add(new TypesetSettings().Fonts.First(f => f.FontDna));
        if (Rev < 1) { if (Math.Abs(Padding - 0.12) < 1e-9) Padding = 0.05; Rev = 1; }   // 예전 기본 여백을 새 기본으로
    }

    /// <summary>고른 글꼴 묶음을 입힌 사본. 모르는 Id면 위의 글꼴 값을 그대로 쓴다.</summary>
    public TypesetSettings For(string? fontId)
    {
        var f = Fonts.FirstOrDefault(x => x.Id == fontId);
        var t = (TypesetSettings)MemberwiseClone();
        if (f == null) return t;
        t.BalloonFamily = f.BalloonFamily; t.BalloonFile = f.BalloonFile;
        t.OtherFamily = f.OtherFamily; t.OtherFile = f.OtherFile; t.Weight = f.Weight;
        return t;
    }
}

/// <summary>식자 글꼴 묶음: 말풍선 안 글꼴과 말풍선 밖 글꼴.</summary>
public sealed class FontSet
{
    public string Id { get; set; } = "";
    public string Label { get; set; } = "";
    public string BalloonFamily { get; set; } = "";
    public string BalloonFile { get; set; } = "";
    public string OtherFamily { get; set; } = "";
    public string OtherFile { get; set; } = "";
    public int Weight { get; set; } = 400;
    /// <summary>당근 판단: 블록마다 당근 글꼴 판단기가 고른 글꼴(CarrotFonts)을 쓰고, 판단이 없거나 설치되지 않은 블록만 위 글꼴을 쓴다.</summary>
    public bool Carrot { get; set; }
    /// <summary>FontDNA 판단: 블록마다 원문 글자 모양과 닮은 설치 글꼴(FontDnaFonts)을 쓰고, 판단이 없는 블록만 위 글꼴을 쓴다.</summary>
    public bool FontDna { get; set; }
}

/// <summary>고른 글꼴에 모양이 없는 글자가 든 블록에 대신 쓸 글꼴. 앞에서부터 그 글을 모두 그릴 수 있는 것을 쓴다.</summary>
public static class FallbackFonts
{
    // Noto 명조 500이 THE명품명조2B와 획 굵기가 가장 비슷하다
    static readonly (string Family, int Weight, string File)[] Serif = { ("Noto Serif KR", 500, @"C:\Windows\Fonts\NotoSerifKR-VF.ttf"), ("Batang", 400, @"C:\Windows\Fonts\batang.ttc") };
    static readonly (string Family, int Weight, string File)[] Sans = { ("Noto Sans KR", 500, @"C:\Windows\Fonts\NotoSansKR-VF.ttf"), ("Malgun Gothic", 400, @"C:\Windows\Fonts\malgun.ttf") };

    /// <summary>글을 모두 그릴 수 있는 설치 글꼴. 말풍선 안은 명조, 밖은 고딕부터 본다. 없으면 null.</summary>
    public static (string Family, int Weight, string File)? For(string text, bool balloon)
    {
        foreach (var f in balloon ? Serif.Concat(Sans) : Sans.Concat(Serif))
            if (File.Exists(f.File) && FontMetrics.Load(f.File).Blanks(text).Length == 0) return f;
        return null;
    }
}

/// <summary>TTF 글꼴 파일에서 글자 폭과 한글 잉크 높이만 읽는다(OS 무관, 커닝 없음).</summary>
public sealed class FontMetrics
{
    readonly byte[] _b;
    readonly ushort[] _adv;
    readonly int _upem, _cmap, _cmapFmt, _glyf, _loca, _locFmt;
    readonly Dictionary<int, int> _glyphCache = new();
    /// <summary>한글 글자 잉크 높이 / 글꼴 크기.</summary>
    public double InkRatio { get; }

    static readonly Dictionary<string, FontMetrics> Cache = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>글꼴 파일(모음 파일 .ttc면 index번째 글꼴)의 폭 정보.</summary>
    public static FontMetrics Load(string file, int index = 0)
    {
        lock (Cache)
        {
            var key = index == 0 ? file : file + "#" + index;
            if (!Cache.TryGetValue(key, out var f))
            {
                if (!File.Exists(file)) throw new FileNotFoundException("식자 글꼴 파일이 없음 (설정 typeset)", file);
                Cache[key] = f = new FontMetrics(File.ReadAllBytes(file), index);
            }
            return f;
        }
    }

    int U16(int o) => (_b[o] << 8) | _b[o + 1];
    short S16(int o) => (short)U16(o);
    uint U32(int o) => (uint)((_b[o] << 24) | (_b[o + 1] << 16) | (_b[o + 2] << 8) | _b[o + 3]);

    FontMetrics(byte[] b, int index = 0)
    {
        _b = b;
        var t = new Dictionary<string, int>();
        // 모음 파일(ttcf)이면 index번째 글꼴의 표 목록에서 읽는다(표 위치는 파일 처음부터 센 값)
        int dir = Encoding.ASCII.GetString(b, 0, 4) == "ttcf" ? (int)U32(12 + 4 * index) : 0;
        int n = U16(dir + 4);
        for (int i = 0; i < n; i++) { int r = dir + 12 + 16 * i; t[Encoding.ASCII.GetString(b, r, 4)] = (int)U32(r + 8); }
        int head = t["head"];
        _upem = U16(head + 18);
        int locFmt = S16(head + 50);
        int numGlyphs = U16(t["maxp"] + 4);
        int nh = U16(t["hhea"] + 34);
        _adv = new ushort[numGlyphs];
        for (int g = 0; g < numGlyphs; g++) _adv[g] = (ushort)U16(t["hmtx"] + 4 * Math.Min(g, nh - 1));
        int cm = t["cmap"], subs = U16(cm + 2);
        for (int i = 0; i < subs; i++)
        {
            int pid = U16(cm + 4 + 8 * i), eid = U16(cm + 6 + 8 * i), off = cm + (int)U32(cm + 8 + 8 * i), fmt = U16(off);
            if (fmt == 12 && (pid == 3 && eid == 10 || pid == 0)) { _cmap = off; _cmapFmt = 12; }
            else if (fmt == 4 && _cmapFmt != 12 && (pid == 3 && eid == 1 || pid == 0)) { _cmap = off; _cmapFmt = 4; }
        }
        InkRatio = 0.95;
        if (t.TryGetValue("glyf", out var glyf) && t.TryGetValue("loca", out var loca))
        {
            (_glyf, _loca, _locFmt) = (glyf, loca, locFmt);
            int top = int.MinValue, bot = int.MaxValue;
            foreach (var c in "가나다라마바사아자차카타파하")
            {
                int g = Glyph(c);
                int o0 = locFmt == 0 ? U16(loca + 2 * g) * 2 : (int)U32(loca + 4 * g);
                int o1 = locFmt == 0 ? U16(loca + 2 * g + 2) * 2 : (int)U32(loca + 4 * g + 4);
                if (g == 0 || o1 <= o0) continue;
                bot = Math.Min(bot, S16(glyf + o0 + 4)); top = Math.Max(top, S16(glyf + o0 + 8));
            }
            if (top > bot) InkRatio = (top - bot) / (double)_upem;
        }
    }

    int Glyph(int cp)
    {
        if (_glyphCache.TryGetValue(cp, out var g)) return g;
        g = 0;
        if (_cmapFmt == 12)
        {
            uint groups = U32(_cmap + 12);
            for (int i = 0; i < groups; i++)
            {
                int o = _cmap + 16 + 12 * i;
                uint s = U32(o), e = U32(o + 4);
                if (cp >= s && cp <= e) { g = (int)(U32(o + 8) + (cp - s)); break; }
            }
        }
        else if (_cmapFmt == 4 && cp <= 0xFFFF)
        {
            int segX2 = U16(_cmap + 6);
            for (int i = 0; i < segX2 / 2; i++)
            {
                int end = U16(_cmap + 14 + 2 * i);
                if (cp > end) continue;
                int start = U16(_cmap + 16 + segX2 + 2 * i);
                if (cp < start) break;
                int delta = S16(_cmap + 16 + 2 * segX2 + 2 * i);
                int roAt = _cmap + 16 + 3 * segX2 + 2 * i, ro = U16(roAt);
                if (ro == 0) g = (cp + delta) & 0xFFFF;
                else { g = U16(roAt + ro + 2 * (cp - start)); if (g != 0) g = (g + delta) & 0xFFFF; }
                break;
            }
        }
        if (g >= _adv.Length) g = 0;
        _glyphCache[cp] = g;
        return g;
    }

    /// <summary>
    /// 글자표에는 있는데 모양이 비어 있는 글자(보이지 않음). Koharu는 글꼴에 있는 글자로 알고 다른 글꼴로 바꾸지 않아 빈칸이 된다.
    /// THE명품명조2B는 KS X 1001에 없는 한글 8,822자(큥 등)가 크기 0인 점 하나로만 되어 있다(2026-12-24). 표에 아예 없는 글자는 Koharu가 다른 글꼴로 그리므로 세지 않는다.
    /// </summary>
    public bool Blank(int cp)
    {
        if (_glyf == 0 || cp is 0x3164 or 0x115F or 0x1160 or 0xFFA0) return false;   // 윤곽선 표가 없는 글꼴은 알 수 없다. 원래 안 보이는 한글 채움 글자는 뺀다
        var s = char.ConvertFromUtf32(cp);
        if (!char.IsLetterOrDigit(s, 0) && !char.IsPunctuation(s, 0) && !char.IsSymbol(s, 0)) return false;
        lock (_glyphCache)
        {
            int g = Glyph(cp);
            if (g == 0) return false;
            int o0 = _locFmt == 0 ? U16(_loca + 2 * g) * 2 : (int)U32(_loca + 4 * g);
            int o1 = _locFmt == 0 ? U16(_loca + 2 * g + 2) * 2 : (int)U32(_loca + 4 * g + 4);
            if (o1 <= o0) return true;
            int at = _glyf + o0;   // 윤곽선 테두리: 왼쪽 +2, 아래 +4, 오른쪽 +6, 위 +8
            return S16(at + 6) <= S16(at + 2) || S16(at + 8) <= S16(at + 4);
        }
    }

    /// <summary>글에서 이 글꼴로는 보이지 않는 글자(겹치지 않게).</summary>
    public string Blanks(string text) => string.Concat(text.EnumerateRunes().Where(r => Blank(r.Value)).Distinct());

    /// <summary>글자 폭(글꼴 크기 1 기준). 글꼴에 없는 글자는 전각 폭으로 본다.</summary>
    public double Advance(int cp)
    {
        lock (_glyphCache)
        {
            int g = Glyph(cp);
            return g == 0 ? 1.0 : _adv[g] / (double)_upem;
        }
    }
}

/// <summary>
/// 블록 글자 크기와 줄바꿈을 Koharu 밖에서 정한다.
/// CarrotMangaTranslator 3.11.1(https://github.com/ucx0204/CarrotMangaTranslator, GPL-3.0-only)의 식자 방식을
/// 2026-12-15부터 C#으로 옮기고 고친 것이다(쪽 크기 맞춤, 넓은 말풍선 채우기, 세로쓰기 전환, 장평·자간 등을 더함).
/// koharu: 손대지 않음(Koharu가 상자에 맞춤). carrot100: 줄이지 않고 끊음. carrot80: 끊지 않으려고 80%까지만 줄임.
/// uniform: 쪽 대사 기준 크기에 맞추고, 들어가지 않으면 줄이지 않고 끊음(2026-12-15 사용자 기준).
/// uniformfill: uniform 뒤에 여유 있는 말풍선만 기준의 115%(적어도 +2px)까지 키움. 끊김·낱말 조각이 늘면 키우지 않음.
/// </summary>
public static class Typeset
{
    public static readonly string[] Modes = { "koharu", "carrot100", "carrot80", "uniform", "uniformfill" };

    public abstract record Shape;
    public sealed record Poly(List<(double X, double Y)> Pts) : Shape;
    public sealed record Rect(double X, double Y, double W, double H) : Shape;

    public sealed class Item
    {
        public string Id = "";
        public bool Balloon;
        public double Src;
        public string Text = "";
        public Shape Shape = null!;
        /// <summary>이 블록만의 글꼴(당근·FontDNA 판단). File이 있으면 묶음 글꼴 대신 이 가족 이름·굵기·파일을 쓴다.</summary>
        public string? Family, File;
        public int Weight;
        /// <summary>File이 모음 파일(.ttc)일 때 그 안의 글꼴 번호.</summary>
        public int FileIndex;
        /// <summary>장평(1이 원래 폭)과 자간(글자 크기 1 기준, 장평을 먹인 뒤 쪽에서 보이는 값). 가로쓰기 폭 계산에 들어간다.</summary>
        public double Sx = 1, Track;
        /// <summary>손으로 정한 쓰기 방향: true 세로, false 가로, null이면 자동.</summary>
        public bool? Force;
        /// <summary>원문 상자가 세로로 긴 블록(높이가 폭보다 큼). 이런 블록만 가로와 세로를 견준다.</summary>
        public bool Tall;
        /// <summary>원문이 감탄사·기합·신음·비명 무리인지. 세로로 긴 블록이면 견주지 않고 세로로 놓는다.</summary>
        public bool Cry;
        /// <summary>자동으로 정했다면 세로쓰기였을지(Force와 상관없이).</summary>
        internal bool AutoVertical;
        /// <summary>원문 글자 상자의 가운데(쪽 좌표). 세로 글을 여기에 놓는다. 사용자가 Koharu에서 틀을 바꾼 블록은 비워 두고 틀 가운데를 쓴다.</summary>
        public (double X, double Y)? Center;
        internal FontMetrics F = null!;
        internal int Size;
        internal Result? Res;
        internal bool Vertical;
        /// <summary>세로 글을 놓을 자리(쪽 좌표 상자). 말풍선 모양 안에서 정한 것만 있다.</summary>
        internal Box? At;
        /// <summary>가로로 놓을 때 쓴 크기 상한(원문 크기 시작값, 쪽 대사 기준 크기, 채우기 상한). 세로도 여기서 시작한다.</summary>
        internal int Cap;
    }

    public sealed record Result(int Splits, int Fragments, double Cost, List<string> Lines);
    /// <summary>Vertical: 세로쓰기(Text의 줄바꿈은 세로줄 나눔, 오른쪽 줄부터).</summary>
    public sealed record Placed(string Id, string Text, int Size, string Family, bool Balloon, int Weight, bool Vertical = false, double Sx = 1, double Track = 0, bool AutoVertical = false, Box? At = null);

    /// <summary>가로로 놓은 크기가 이보다 작으면 좁은 곳에 억지로 넣은 것으로 보고 세로쓰기로 바꾼다(사용자 기준 2026-12-17).</summary>
    public const int VerticalBelowSize = 40;
    /// <summary>모든 줄이 두 글자 이하로 끊기고 문장부호를 뺀 글자가 이보다 많으면 세로쓰기로 바꾼다(사용자 기준 2026-12-17).</summary>
    public const int VerticalOverLetters = 4;

    // ---- 경로 → 다각형 ----
    static readonly Regex PathTok = new(@"[MLCQZHVmlcqzhv]|-?\d+(?:\.\d+)?(?:[eE][-+]?\d+)?");

    /// <summary>SVG 경로(절대 좌표 M·L·H·V·C·Q·Z)를 다각형으로. 못 읽으면 null.</summary>
    public static List<(double, double)>? PathPolygon(string d)
    {
        var toks = PathTok.Matches(d).Select(m => m.Value).ToList();
        var pts = new List<(double, double)>();
        int i = 0; char cmd = ' ';
        (double x, double y) cur = (0, 0), start = (0, 0);
        double Num() => double.Parse(toks[i++], System.Globalization.CultureInfo.InvariantCulture);
        try
        {
            while (i < toks.Count)
            {
                if (char.IsLetter(toks[i][0])) cmd = toks[i++][0];
                switch (cmd)
                {
                    case 'M': cur = (Num(), Num()); start = cur; pts.Add(cur); cmd = 'L'; break;
                    case 'L': cur = (Num(), Num()); pts.Add(cur); break;
                    case 'H': cur = (Num(), cur.y); pts.Add(cur); break;
                    case 'V': cur = (cur.x, Num()); pts.Add(cur); break;
                    case 'C':
                    {
                        var p1 = (x: Num(), y: Num()); var p2 = (x: Num(), y: Num()); var p3 = (x: Num(), y: Num());
                        for (int k = 1; k <= 8; k++)
                        {
                            double t = k / 8.0, a = 1 - t;
                            pts.Add((a * a * a * cur.x + 3 * a * a * t * p1.x + 3 * a * t * t * p2.x + t * t * t * p3.x,
                                     a * a * a * cur.y + 3 * a * a * t * p1.y + 3 * a * t * t * p2.y + t * t * t * p3.y));
                        }
                        cur = p3; break;
                    }
                    case 'Q':
                    {
                        var p1 = (x: Num(), y: Num()); var p2 = (x: Num(), y: Num());
                        for (int k = 1; k <= 8; k++)
                        {
                            double t = k / 8.0, a = 1 - t;
                            pts.Add((a * a * cur.x + 2 * a * t * p1.x + t * t * p2.x, a * a * cur.y + 2 * a * t * p1.y + t * t * p2.y));
                        }
                        cur = p2; break;
                    }
                    case 'Z': case 'z': cur = start; if (i < toks.Count && !char.IsLetter(toks[i][0])) return null; break;
                    default: return null;   // 상대 좌표 등은 읽지 않음
                }
            }
        }
        catch (Exception) { return null; }
        return pts.Count >= 3 ? pts : null;
    }

    /// <summary>다각형을 반평면 a·x + b·y + c >= 0 쪽만 남기고 자른다(Sutherland–Hodgman).</summary>
    public static List<(double, double)> ClipHalf(List<(double, double)> pts, double a, double b, double c)
    {
        var res = new List<(double, double)>();
        for (int i = 0; i < pts.Count; i++)
        {
            var p = pts[i]; var q = pts[(i + 1) % pts.Count];
            double fp = a * p.Item1 + b * p.Item2 + c, fq = a * q.Item1 + b * q.Item2 + c;
            if (fp >= 0) res.Add(p);
            if ((fp >= 0) != (fq >= 0))
            {
                double t = fp / (fp - fq);
                res.Add((p.Item1 + (q.Item1 - p.Item1) * t, p.Item2 + (q.Item2 - p.Item2) * t));
            }
        }
        return res;
    }

    /// <summary>
    /// 말풍선 외곽선이 다른 말풍선 상자 r을 품거나 겹칠 때(Koharu가 붙은 말풍선을 하나로 잡은 경우), 원문 글자 상자 src의
    /// 반대쪽에 있는 r 쪽을 잘라 낸다. r이 원문 글자 상자와 겹치면 어느 쪽인지 몰라 그대로 둔다.
    /// </summary>
    public static List<(double, double)> ClipAway(List<(double, double)> pts, Box r, Box src, double gap = 4)
    {
        if (r.Y >= src.Y + src.H - 2) return ClipHalf(pts, 0, -1, r.Y - gap);             // r이 아래: y <= r.Y - gap
        if (r.Y + r.H <= src.Y + 2) return ClipHalf(pts, 0, 1, -(r.Y + r.H + gap));       // r이 위
        if (r.X >= src.X + src.W - 2) return ClipHalf(pts, -1, 0, r.X - gap);             // r이 오른쪽
        if (r.X + r.W <= src.X + 2) return ClipHalf(pts, 1, 0, -(r.X + r.W + gap));       // r이 왼쪽
        // 원문 글자 상자가 다른 말풍선 상자에 조금 걸친 경우(2026-12-16, 3쪽: 아래 말풍선 위끝 478이 원문 아래끝 498보다 위라
        // 위 네 줄이 모두 빠져 자르지 않았고, 글이 아래 말풍선으로 흘렀다). 가운데끼리 어느 쪽으로 더 떨어졌는지로 방향을 정하고,
        // 원문 글자는 자르지 않게 자르는 선을 원문 상자 끝까지만 들인다.
        double dx = (r.X + r.W / 2) - (src.X + src.W / 2), dy = (r.Y + r.H / 2) - (src.Y + src.H / 2);
        if (Math.Abs(dy) / Math.Max(1, src.H) >= Math.Abs(dx) / Math.Max(1, src.W))
            return dy > 0 ? ClipHalf(pts, 0, -1, Math.Max(r.Y - gap, src.Y + src.H))          // r이 아래
                          : ClipHalf(pts, 0, 1, -Math.Min(r.Y + r.H + gap, src.Y));            // r이 위
        return dx > 0 ? ClipHalf(pts, -1, 0, Math.Max(r.X - gap, src.X + src.W))              // r이 오른쪽
                      : ClipHalf(pts, 1, 0, -Math.Min(r.X + r.W + gap, src.X));                // r이 왼쪽
    }

    /// <summary>
    /// 블록이 여럿인 말풍선을 블록마다 나눈다(2026-12-17, 10쪽 "い...妹とか": 말풍선에 블록이 둘이라 외곽선 틀을 못 쓰고
    /// 원문 글자 상자 64×231을 틀로 써 28px이 됨). 같은 말풍선의 다른 블록 글자 상자 other와 내 글자 상자 me 사이 가운데 선에서
    /// other 쪽을 잘라 낸다. 방향은 가운데끼리 어느 쪽으로 더 떨어졌는지(상자 크기에 견줘)로 정한다.
    /// </summary>
    public static List<(double, double)> ClipBetween(List<(double, double)> pts, Box other, Box me, double gap = 4)
    {
        double mx = me.X + me.W / 2, my = me.Y + me.H / 2, ox = other.X + other.W / 2, oy = other.Y + other.H / 2;
        double dx = ox - mx, dy = oy - my;
        if (Math.Abs(dy) / Math.Max(1, me.H) >= Math.Abs(dx) / Math.Max(1, me.W))
        {
            if (dy > 0) { double m = other.Y >= me.Y + me.H ? (me.Y + me.H + other.Y) / 2 : (my + oy) / 2; return ClipHalf(pts, 0, -1, m - gap / 2); }
            else { double m = other.Y + other.H <= me.Y ? (other.Y + other.H + me.Y) / 2 : (my + oy) / 2; return ClipHalf(pts, 0, 1, -(m + gap / 2)); }
        }
        if (dx > 0) { double m = other.X >= me.X + me.W ? (me.X + me.W + other.X) / 2 : (mx + ox) / 2; return ClipHalf(pts, -1, 0, m - gap / 2); }
        else { double m = other.X + other.W <= me.X ? (other.X + other.W + me.X) / 2 : (mx + ox) / 2; return ClipHalf(pts, 1, 0, -(m + gap / 2)); }
    }

    /// <summary>
    /// 블록이 여럿인 말풍선을 나눈 몫을 내 글자 상자 근처로 묶는다: 좌우로 나눴으면 위아래를, 위아래로 나눴으면 좌우를
    /// 내 글자 상자에서 긴 변의 frac만큼 넓힌 곳까지만 남긴다(2026-12-17 7쪽 "こっちは男なんだから": Koharu 말풍선 모양이
    /// 인물 머리까지 품어 좌우로 나눈 몫의 윗부분이 말풍선 밖이었고, 글이 그리로 올라가 그림을 덮음).
    /// </summary>
    public static List<(double, double)> ClipNear(List<(double, double)> pts, IEnumerable<Box> others, Box me, double frac = 0.25)
    {
        double m = frac * Math.Max(me.W, me.H);     // 세로쓰기 원문 상자는 좁고 길다: 짧은 변 기준이면 폭이 원문 줄 폭에 묶여 다시 작아짐(10쪽)
        bool side = false, stack = false;
        foreach (var o in others)
        {
            double dx = (o.X + o.W / 2) - (me.X + me.W / 2), dy = (o.Y + o.H / 2) - (me.Y + me.H / 2);
            if (Math.Abs(dy) / Math.Max(1, me.H) >= Math.Abs(dx) / Math.Max(1, me.W)) stack = true; else side = true;
        }
        if (side)
        {
            pts = ClipHalf(pts, 0, 1, -(me.Y - m));
            if (pts.Count >= 3) pts = ClipHalf(pts, 0, -1, me.Y + me.H + m);
        }
        if (stack && pts.Count >= 3)
        {
            pts = ClipHalf(pts, 1, 0, -(me.X - m));
            if (pts.Count >= 3) pts = ClipHalf(pts, -1, 0, me.X + me.W + m);
        }
        return pts;
    }

    /// <summary>v 높이에서 다각형 안쪽인 구간들(왼쪽부터).</summary>
    static List<(double Lo, double Hi)> Inside(List<(double U, double V)> pts, double v)
    {
        var xs = new List<double>();
        for (int i = 0; i < pts.Count; i++)
        {
            var (u0, v0) = pts[i]; var (u1, v1) = pts[(i + 1) % pts.Count];
            if ((v0 > v) != (v1 > v)) xs.Add(u0 + (v - v0) / (v1 - v0) * (u1 - u0));
        }
        xs.Sort();
        var r = new List<(double, double)>();
        for (int i = 0; i + 1 < xs.Count; i += 2) r.Add((xs[i], xs[i + 1]));
        return r;
    }

    /// <summary>
    /// 원문 글자 상자가 말풍선 한쪽에 쏠려 있고 반대쪽이 넓게 비었으면, 비어 보이는 쪽에 Koharu가 못 찾은 글이 있는 것으로 보고 잘라 낸다
    /// (사용자 지적 2026-12-25 "설명해 줘": 말풍선의 네 줄 가운데 왼쪽 한 줄만 찾아, 번역이 말풍선 한가운데 원문 위에 겹침).
    /// 세로로 긴 원문은 좌우, 가로로 긴 원문은 위아래만 본다. 자를 것이 없으면 받은 목록을 그대로 돌려준다.
    /// </summary>
    public static List<(double, double)> ClipSide(List<(double, double)> pts, Box b)
    {
        bool tall = b.H > b.W;
        double start = tall ? b.Y : b.X, len = tall ? b.H : b.W, at = tall ? b.X : b.Y, wide = tall ? b.W : b.H;
        List<(double U, double V)> q = pts.Select(p => tall ? (p.Item1, p.Item2) : (p.Item2, p.Item1)).ToList();
        var lows = new List<double>(); var highs = new List<double>();
        for (int i = 0; i < 5; i++)     // 꼬리 하나에 끌리지 않게 다섯 곳에서 재어 가운데값을 쓴다
            foreach (var (lo, hi) in Inside(q, start + len * (0.1 + 0.2 * i)))
                if (lo <= at + wide / 2 && at + wide / 2 <= hi) { lows.Add(lo); highs.Add(hi); }
        if (lows.Count < 3) return pts;
        double l = at - Median(lows), r = Median(highs) - at - wide, near = Math.Max(Math.Min(l, r), 0), far = Math.Max(l, r);
        if (far <= wide * 0.9 || far <= near * 2.5 + 20) return pts;
        double m = Math.Max(near, wide * 0.25), cut = l > r ? at - m : at + wide + m;
        double sign = l > r ? 1 : -1;
        var res = tall ? ClipHalf(pts, sign, 0, -sign * cut) : ClipHalf(pts, 0, sign, -sign * cut);
        return res.Count >= 3 ? res : pts;
    }

    /// <summary>SVG 경로의 x 좌표만 a·x + c로 바꾼다(장평을 먹인 글 층의 틀). 절대 좌표 M·L·H·V·C·Q·Z가 아니면 null.</summary>
    public static string? MapPathX(string d, double a, double c)
    {
        var sb = new StringBuilder(); char cmd = ' '; int k = 0;
        foreach (Match m in PathTok.Matches(d))
        {
            if (char.IsLetter(m.Value[0])) { cmd = m.Value[0]; k = 0; if (!"MLHVCQZz".Contains(cmd)) return null; if (sb.Length > 0) sb.Append(' '); sb.Append(cmd); continue; }
            double v = double.Parse(m.Value, System.Globalization.CultureInfo.InvariantCulture);
            bool x = cmd == 'H' || (cmd != 'V' && k % 2 == 0); k++;
            sb.Append(' ').Append((x ? a * v + c : v).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture));
        }
        return sb.Length > 0 ? sb.ToString() : null;
    }

    /// <summary>다각형을 SVG 경로로(정수 좌표).</summary>
    public static string ToPath(List<(double, double)> pts) =>
        "M" + string.Join(" L", pts.Select(p => $"{Math.Round(p.Item1)},{Math.Round(p.Item2)}")) + " Z";

    /// <summary>다각형을 상자 가운데 기준으로 s배.</summary>
    public static List<(double X, double Y)> Scale(List<(double, double)> pts, double s)
    {
        double x0 = pts.Min(p => p.Item1), x1 = pts.Max(p => p.Item1), y0 = pts.Min(p => p.Item2), y1 = pts.Max(p => p.Item2);
        double cx = (x0 + x1) / 2, cy = (y0 + y1) / 2;
        return pts.Select(p => (cx + (p.Item1 - cx) * s, cy + (p.Item2 - cy) * s)).ToList();
    }

    static (double lo, double hi)? CrossAt(List<(double X, double Y)> pts, double y)
    {
        double lo = double.MaxValue, hi = double.MinValue; int n = 0;
        for (int i = 0; i < pts.Count; i++)
        {
            var (x1, y1) = pts[i]; var (x2, y2) = pts[(i + 1) % pts.Count];
            if ((y1 > y) != (y2 > y) && Math.Abs(y2 - y1) > 1e-9)
            {
                double x = x1 + (y - y1) / (y2 - y1) * (x2 - x1);
                lo = Math.Min(lo, x); hi = Math.Max(hi, x); n++;
            }
        }
        return n >= 2 ? (lo, hi) : null;
    }

    /// <summary>
    /// 줄 하나의 폭: 줄 가운데 높이에서 잰 말풍선 폭(사용자 지시 2026-12-17). 전에는 줄 높이 안에서 가장 좁은 곳의 폭을 써서
    /// 둥근 말풍선이 실제보다 좁게 잡혔다. 줄 위끝·아래끝이 말풍선 밖이면(줄이 말풍선을 벗어나면) 쓰지 않는다.
    /// </summary>
    /// <param name="whole">세로쓰기 글자를 키울 때: 글자 폭 전체에서 말풍선 안쪽인 길이를 쓴다. 열이 이 길이를 넘으면 Koharu가 글을 가운데가 아닌
    /// 곳에 놓아 말풍선 밖으로 나간다(2026-12-24 실측: 같은 글이 62px까지는 가운데, 66px부터 40px 위로 튐).</param>
    static double? BandWidth(List<(double X, double Y)> pts, double y0, double y1, bool whole = false)
    {
        if (CrossAt(pts, y0 + (y1 - y0) * 0.02) == null || CrossAt(pts, y0 + (y1 - y0) * 0.98) == null) return null;
        if (whole)
        {
            double lo = double.MinValue, hi = double.MaxValue;
            for (int i = 0; i <= 12; i++)
            {
                if (CrossAt(pts, y0 + (y1 - y0) * (0.02 + 0.08 * i)) is not { } c) return null;
                lo = Math.Max(lo, c.lo); hi = Math.Min(hi, c.hi);
            }
            return hi > lo ? hi - lo : null;
        }
        var r = CrossAt(pts, (y0 + y1) / 2);
        return r != null && r.Value.hi > r.Value.lo ? r.Value.hi - r.Value.lo : null;
    }

    static double BodyCenter(List<(double X, double Y)> pts, double y0, double y1)
    {
        double a = 0, m = 0;
        for (double y = y0; y < y1; y += 1)
        {
            var r = CrossAt(pts, y + 0.5);
            if (r != null) { double w = r.Value.hi - r.Value.lo; a += w; m += w * (y + 0.5); }
        }
        return a > 0 ? m / a : (y0 + y1) / 2;
    }

    /// <summary>
    /// 줄 수마다 줄별 폭 목록(줄 수 오름차순). 당근 slot 계산을 바탕으로 하되, n줄이 차지하는 높이를
    /// 글자 높이(em) + (n−1)×줄 간격으로 잰다(사용자 지시 2026-12-17). 전에는 n×줄 간격이라 첫 줄 위·끝 줄 아래의
    /// 줄 간격 여분(0.18em)까지 요구해, 한 줄짜리도 글자 크기의 1.18배 공간이 있어야 들어갔다.
    /// </summary>
    static List<double[]> SlotPlans(Shape shape, double lh, double em, int maxLines, bool whole = false)
    {
        var plans = new List<double[]>();
        int Fit(double h) => h < em ? 0 : (int)Math.Floor((h - em) / lh + 1e-9) + 1;
        if (shape is Rect r)
        {
            int nMax = Math.Min(maxLines, Fit(r.H * 0.96));
            for (int n = 1; n <= nMax; n++) plans.Add(Enumerable.Repeat(r.W * 0.94, n).ToArray());
            return plans;
        }
        var pts = ((Poly)shape).Pts;
        double top = pts.Min(p => p.Y), bot = pts.Max(p => p.Y);
        int max = Math.Min(maxLines, Fit(bot - top));
        double bc = BodyCenter(pts, top, bot);
        var centers = new[] { bc, (top + bot) / 2, bc - lh / 2, bc + lh / 2 }.Distinct().ToArray();
        for (int n = 1; n <= max; n++)
            foreach (var c in centers)
            {
                double hn = em + (n - 1) * lh;
                double y0 = c - hn / 2;
                if (y0 < top - 1e-6 || y0 + hn > bot + 1e-6) continue;
                var slots = new double[n]; bool ok = true;
                for (int k = 0; k < n && ok; k++)
                {
                    var w = BandWidth(pts, y0 + k * lh, y0 + k * lh + em, whole);
                    if (w == null) ok = false; else slots[k] = w.Value;
                }
                if (ok) plans.Add(slots);
            }
        return plans;
    }

    // ---- 줄 나누기(당근 yje와 같은 기준) ----
    const string Close = ")]}>»”’,.!?:;」』）］｝〉》】〕〗〙〛、。，．！？：；…~～";
    const string Open = "([{<«“‘「『（［｛〈《【〔〖〘〚";

    static bool Letter(int cp) => Rune.IsLetterOrDigit(new Rune(cp));
    static bool Space(int cp) => Rune.IsWhiteSpace(new Rune(cp));

    /// <summary>
    /// 줄마다 하나씩 slots 폭에 맞춰 나눈다. 비교 순서: 낱말 끊김 수, 한 글자 줄 수, 줄 길이 고르기.
    /// 글 안의 줄바꿈(\n)은 꼭 지킨다.
    /// </summary>
    static Result? Wrap(int[] g, double[] adv, double size, double[] slots, double lh, bool split)
    {
        int n = g.Length, L = slots.Length;
        var pre = new double[n + 1];
        for (int i = 0; i < n; i++) pre[i + 1] = pre[i] + adv[i] * size;
        double Width(int s, int e) { while (e > s && Space(g[e - 1])) e--; return e > s ? pre[e] - pre[s] : 0; }
        bool WordB(int i) => i == n || (i > 0 && Space(g[i - 1]));
        int content = g.Count(Letter);
        double ideal = Width(0, n) / L;
        bool Allows(int e)
        {
            if (WordB(e)) return true;
            if (!split) return false;
            if (Space(g[e]) || Space(g[e - 1])) return false;
            if (Close.Contains((char)g[e]) && !g.Skip(e).All(c => Close.Contains((char)c))) return false;
            if (Open.Contains((char)g[e - 1])) return false;
            return true;
        }
        bool Splits(int e) => e < n && !WordB(e) && Letter(g[e - 1]) && Letter(g[e]);
        bool Fragment(int s, int e)
        {
            if (L <= 1 || content == 0) return false;
            int k = 0; for (int i = s; i < e; i++) if (Letter(g[i])) k++;
            return k == 0 || (content > 4 && k <= 1);
        }
        var memo = new Dictionary<(int, int), (int sp, int fr, double cost, List<(int, int)> r)?>();
        (int sp, int fr, double cost, List<(int, int)> r)? Solve(int li, int s)
        {
            while (s < n && Space(g[s])) s++;
            if (li == L) return s == n ? (0, 0, 0.0, new List<(int, int)>()) : null;
            if (n - s < L - li) return null;
            if (memo.TryGetValue((li, s), out var m)) return m;
            (int sp, int fr, double cost, List<(int, int)> r)? best = null;
            bool sawBreak = false, hasLetter = false;
            for (int e = s + 1; e <= n; e++)
            {
                int c = g[e - 1];
                if (sawBreak && !Space(c)) break;      // 글 안의 줄바꿈은 넘지 않음
                if (c == '\n') sawBreak = true;
                if (Letter(c)) hasLetter = true;
                double w = Width(s, e);
                if (w > slots[li] + 1e-6) break;
                if (!Allows(e) || (!hasLetter && content > 0)) continue;   // 문장부호만 있는 줄 금지(글 전체가 "......!"처럼 문장부호뿐이면 허용)
                var rest = Solve(li + 1, e);
                if (rest == null) continue;
                var v = rest.Value;
                double d = (w - ideal) / Math.Max(1, lh);
                var cand = (v.sp + (Splits(e) ? 1 : 0), v.fr + (Fragment(s, e) ? 1 : 0), v.cost + d * d, v.r);
                if (best == null || Less(cand, best.Value)) best = (cand.Item1, cand.Item2, cand.Item3, new List<(int, int)> { (s, e) }.Concat(v.r).ToList());
            }
            memo[(li, s)] = best;
            return best;
        }
        static bool Less((int, int, double, List<(int, int)>) a, (int, int, double, List<(int, int)>) b) =>
            a.Item1 != b.Item1 ? a.Item1 < b.Item1 : a.Item2 != b.Item2 ? a.Item2 < b.Item2 : a.Item3 < b.Item3;
        var res = Solve(0, 0);
        if (res == null) return null;
        var lines = res.Value.r.Select(x => string.Concat(g.Skip(x.Item1).Take(x.Item2 - x.Item1).Select(cp => char.ConvertFromUtf32(cp))).Replace("\n", " ").Trim()).ToList();
        return new Result(res.Value.sp, res.Value.fr, res.Value.cost, lines);
    }

    static bool Better(Result a, Result b) =>
        a.Splits != b.Splits ? a.Splits < b.Splits : a.Fragments != b.Fragments ? a.Fragments < b.Fragments
        : a.Lines.Count != b.Lines.Count ? a.Lines.Count < b.Lines.Count : a.Cost < b.Cost;

    /// <summary>
    /// 세로쓰기 계산용으로 모양을 돌린다: (x, y) → (y, −x). 돌린 모양의 가로줄이 원래 모양의 세로줄이 되고,
    /// 위 줄부터 차례가 원래 모양의 오른쪽 세로줄부터 차례와 같다.
    /// </summary>
    static Shape Turn(Shape s) => s switch
    {
        Rect r => new Rect(r.Y, -(r.X + r.W), r.H, r.W),
        Poly p => new Poly(p.Pts.Select(q => (q.Y, -q.X)).ToList()),
        _ => s,
    };

    static Result? LayoutAt(Item it, int size, bool split, double lineHeight, bool vertical = false, bool whole = false)
    {
        var g = it.Text.EnumerateRunes().Select(r => r.Value).Where(c => c != '\r').ToArray();
        if (g.Length == 0) return null;
        // 세로쓰기는 글자마다 한 칸(1em)씩 내려간다고 본다(한글은 세로 높이가 1em). 점·쉼표는 Koharu가 짧게 그리므로
        // (시험 그림에서 "..."가 한 글자보다 짧음) 글꼴의 가로 폭만큼만 잡는다.
        var adv = g.Select(c => c == '\n' ? 0 : !vertical ? it.F.Advance(c) * it.Sx + it.Track : c is '.' or ',' or '·' or '・' ? it.F.Advance(c) : 1.0).ToArray();
        double lh = size * lineHeight;
        Result? best = null;
        foreach (var slots in SlotPlans(vertical ? Turn(it.Shape) : it.Shape, lh, size, g.Count(c => !Space(c)), whole))
        {
            if (best != null && best.Splits == 0 && best.Fragments == 0 && slots.Length > best.Lines.Count) break;
            var r = Wrap(g, adv, size, slots, lh, split);
            if (r != null && (best == null || Better(r, best))) best = r;
        }
        return best;
    }

    /// <summary>세로 글을 쪽 대사 크기(가운데값)의 몇 배까지 키울지. 원문 글자 크기가 더 크면 그 크기까지(사용자 지시 2026-12-25).</summary>
    public const double VerticalTalk = 1.5;
    /// <summary>글자 폭 가운데 실제로 잉크가 있는 몫. 세로줄이 말풍선 안에 드는지 볼 때 쓴다.</summary>
    const double ColumnInk = 0.9;

    /// <summary>낱말들을 n줄로 나누되 가장 긴 줄이 가장 짧게.</summary>
    static List<string> Partition(string[] words, int n, Func<string, double> length)
    {
        int m = words.Length;
        var best = new double[n + 1, m + 1]; var from = new int[n + 1, m + 1];
        for (int k = 0; k <= n; k++) for (int j = 0; j <= m; j++) best[k, j] = double.MaxValue;
        best[0, 0] = 0;
        for (int k = 1; k <= n; k++)
            for (int j = k; j <= m; j++)
                for (int i = k - 1; i < j; i++)
                {
                    if (best[k - 1, i] == double.MaxValue) continue;
                    double v = Math.Max(best[k - 1, i], length(string.Join(' ', words, i, j - i)));
                    if (v < best[k, j]) (best[k, j], from[k, j]) = (v, i);
                }
        var lines = new List<string>();
        for (int k = n, j = m; k > 0; j = from[k, j], k--) lines.Insert(0, string.Join(' ', words, from[k, j], j - from[k, j]));
        return lines;
    }

    /// <summary>세로로 놓은 줄의 길이(글자 크기 1 기준). 점·쉼표·띄어쓰기는 글꼴의 가로 폭만큼, 나머지는 한 칸(실제 Koharu 그림에서 잰 것과 맞음).</summary>
    static double ColumnLength(Item it, string s) => s.EnumerateRunes().Sum(r => r.Value is '.' or ',' or '·' or '・' or ' ' ? it.F.Advance(r.Value) : 1.0);

    /// <summary>
    /// 세로 글의 가운데(사용자 지시 2026-12-25 "위치와 크기를 별개로 계산해"): 원문 글자 상자의 가운데로 고정하고 글자 크기나 글 길이에 따라 옮기지 않는다.
    /// 사용자가 Koharu에서 옮긴 틀처럼 원문 상자를 기준으로 삼지 않는 블록은 틀의 무게중심(꼬리에 끌리지 않음).
    /// </summary>
    static (double X, double Y) ColumnCenter(Item it)
    {
        if (it.Center is { } c) return c;
        if (it.Shape is Rect r) return (r.X + r.W / 2, r.Y + r.H / 2);
        var pts = ((Poly)it.Shape).Pts;
        double area = 0, x = 0, y = 0;
        for (int i = 0; i < pts.Count; i++)
        {
            var (ax, ay) = pts[i]; var (bx, by) = pts[(i + 1) % pts.Count]; double k = ax * by - bx * ay;
            area += k; x += (ax + bx) * k; y += (ay + by) * k;
        }
        return Math.Abs(area) < 1 ? (pts.Average(p => p.X), pts.Average(p => p.Y)) : (x / (3 * area), y / (3 * area));
    }

    /// <summary>
    /// 정한 자리만 한 상자. Koharu에 말풍선 모양 대신 이것을 틀로 보낸다: 말풍선 모양을 보내면 Koharu가 다시 재어
    /// 가운데가 아닌 곳에 놓거나 줄을 더 끊는다(사용자 지적 "좋았어", "유카리스 킥!!!"). 글보다 반 칸 길게: 딱 맞으면 줄을 다시 끊을 수 있다.
    /// </summary>
    static Box ColumnBox(Item it, int size, List<string> lines, double lineHeight)
    {
        var (x, y) = ColumnCenter(it);
        double w = Math.Ceiling(lines.Count * size * lineHeight) + 2, h = Math.Ceiling((lines.Max(l => ColumnLength(it, l)) + 0.5) * size);
        return new Box { X = Math.Round(x - w / 2, 1), Y = Math.Round(y - h / 2, 1), W = w, H = h };
    }

    /// <summary>
    /// 정한 자리에서 세로줄마다 글자 폭 전체가 말풍선 안에 드는 가장 큰 크기와 줄 나눔을 찾는다. 글을 키우는 데만 쓴다:
    /// 넘친다고 줄이지 않는다(Koharu가 잡은 말풍선 모양은 실제보다 작을 때가 많다, 사용자 지적 2026-12-25).
    /// 견주는 값: 크기 × 줄 하나 늘 때마다 0.93 × 한 글자 줄마다 0.85 × 낱말을 끊으면 0.8.
    /// </summary>
    static (int Size, Result R)? GrowColumns(Item it, Result old, int cap, int min, double lineHeight)
    {
        List<(double X, double Y)>? pts = it.Shape switch
        {
            Poly p => p.Pts,
            Rect r => new() { (r.X + r.W * 0.02, r.Y + r.H * 0.03), (r.X + r.W * 0.98, r.Y + r.H * 0.03), (r.X + r.W * 0.98, r.Y + r.H * 0.97), (r.X + r.W * 0.02, r.Y + r.H * 0.97) },
            _ => null,
        };
        if (pts == null || pts.Count < 3) return null;
        static int Letters(string s) => s.EnumerateRunes().Count(r => Letter(r.Value));
        static int Lone(List<string> lines)
        {
            if (lines.Count < 2) return 0;
            int all = lines.Sum(Letters);
            return all == 0 ? 0 : lines.Count(l => Letters(l) is var k && (k == 0 || (all > 4 && k <= 1)));
        }
        var cands = new List<(List<string> Lines, int Splits)>();
        if (it.Text.Contains('\n'))    // 글에 줄바꿈을 직접 넣었으면 그대로
            cands.Add((it.Text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList(), 0));
        else
        {
            var words = it.Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            for (int n = 1; n <= Math.Min(6, words.Length); n++) cands.Add((Partition(words, n, s => ColumnLength(it, s)), 0));
        }
        cands.Add((old.Lines, old.Splits));

        var (gx, gy) = ColumnCenter(it);
        List<(double U, double V)> turned = pts.Select(p => (p.Y, p.X)).ToList();
        // 세로줄이 자리 가운데에서 위아래로 half씩 뻗어도 말풍선 안인지(줄 폭의 일곱 곳에서 잰다)
        bool Holds(double x0, double x1, double half)
        {
            for (int i = 0; i < 7; i++)
                if (!Inside(turned, x0 + (x1 - x0) * (0.02 + 0.16 * i)).Any(a => a.Lo <= gy - half && a.Hi >= gy + half)) return false;
            return true;
        }
        bool Fits(double[] len, int size)
        {
            for (int i = 0; i < len.Length; i++)
            {
                double cx = gx + ((len.Length - 1) / 2.0 - i) * size * lineHeight;
                if (!Holds(cx - size * ColumnInk / 2, cx + size * ColumnInk / 2, Math.Max(0, len[i] - 0.1) * size / 2)) return false;
            }
            return true;
        }

        (double Score, int Size, Result R)? win = null;
        foreach (var (lines, splits) in cands)
        {
            if (lines.Count == 0) continue;
            var len = lines.Select(l => ColumnLength(it, l)).ToArray(); int lone = Lone(lines);
            double m = Math.Pow(0.93, lines.Count - 1) * Math.Pow(0.85, lone) * (splits > 0 ? 0.8 : 1);
            for (int s = cap; s >= min; s--)
            {
                if (win != null && s * m <= win.Value.Score) break;
                if (!Fits(len, s)) continue;
                win = (s * m, s, new Result(splits, lone, 0, lines));
                break;
            }
        }
        return win is { } v ? (v.Size, v.R) : null;
    }

    /// <summary>한 쪽의 블록들에 크기·줄바꿈을 정한다.</summary>
    public static List<Placed> Plan(IList<Item> items, string mode, TypesetSettings ts, bool vertical = true)
    {
        var fb = FontMetrics.Load(ts.BalloonFile);
        var fo = FontMetrics.Load(ts.OtherFile);
        foreach (var it in items) it.F = it.File != null ? FontMetrics.Load(it.File, it.FileIndex) : it.Balloon ? fb : fo;
        // 자간을 벌리는 값은 빼고 크기를 정한 뒤, 맨 끝에서 그 크기 그대로 들어가는 블록만 벌린다(사용자 결정 2026-12-23: 벌려서 글자가 작아지면 안 됨).
        var wide = items.Where(it => it.Track > 0).Select(it => (it, it.Track)).ToList();
        foreach (var (it, _) in wide) it.Track = 0;
        int Start(Item it) => Math.Clamp(Math.Max(ts.StartFloor, (int)Math.Round((it.Src > 0 ? it.Src : 16) * ts.SourceScale / it.F.InkRatio * 1.06)), 4, 200);
        Result? At(Item it, int s, bool split) => LayoutAt(it, s, split, ts.LineHeight);

        // Koharu가 원문 크기를 잘못 재는 일이 있다(2026-12-17, "サイテー" 10 — 같은 쪽 대사는 33~39라 "최악"이 작게 나옴).
        // 말풍선 대사의 원문 크기가 쪽 중앙값의 절반에 못 미치면 잘못 잰 것으로 보고 쪽 중앙값을 쓴다.
        double pageSrc = Median(items.Where(i => i.Balloon && i.Src > 0).Select(i => i.Src));
        foreach (var it in items)
            if (it.Balloon && it.Src > 0 && pageSrc > 0 && it.Src < pageSrc * 0.5) it.Src = pageSrc;

        // 당근 selectNaturalBreakCandidate: 끊기 허용으로 가장 큰 크기(기준)를 구하고,
        // carrot80은 끊지 않는 안을 기준의 80%(최소 12px)까지 찾는다. 못 찾으면 기준 크기에서 끊는다.
        foreach (var it in items)
        {
            it.Size = ts.MinSize; it.Res = null;
            int start = it.Cap = Math.Max(Start(it), ts.MinSize);   // "..."처럼 원문 잉크가 작아 시작 크기가 최소보다 작으면 한 번도 재지 못하고 놓지 못함
            (int s, Result r)? b = null;
            for (int s = start; s >= ts.MinSize; s--) { var r = At(it, s, true); if (r != null) { b = (s, r); break; } }
            if (b == null) continue;
            (it.Size, it.Res) = b.Value;
            if (mode == "carrot100" || (b.Value.r.Splits == 0 && b.Value.r.Fragments == 0)) continue;
            int floor = Math.Max(12, (int)Math.Ceiling(b.Value.s * 0.8));
            for (int s = b.Value.s; s >= floor; s--) { var r = At(it, s, false); if (r != null) { (it.Size, it.Res) = (s, r); break; } }
        }

        var dlg = items.Where(i => i.Balloon && i.Src > 0 && i.Res != null).ToList();
        if (mode is "uniform" or "uniformfill" && dlg.Count > 0)
        {
            // 보통 대사 무리: 원문 크기가 쪽 하위 30% 값의 1.6배 이하(넘으면 외침으로 보고 뺌)
            var srcs = dlg.Select(i => i.Src).OrderBy(x => x).ToList();
            double baseSrc = srcs[(int)(0.3 * (srcs.Count - 1))];
            var group = dlg.Where(i => i.Src <= baseSrc * 1.6).ToList();
            int NoSplitMax(Item it) { for (int s = Start(it); s >= ts.MinSize; s--) if (At(it, s, false) != null) return s; return ts.MinSize; }
            int T = (int)Math.Round(Median(group.Select(NoSplitMax)));
            foreach (var it in group)
                for (int s = it.Cap = T; s >= ts.MinSize; s--)   // 기준 크기부터: 끊기는 최소로, 끊어도 안 들어갈 때만 줄임
                {
                    var r = At(it, s, true);
                    if (r != null) { (it.Size, it.Res) = (s, r); break; }
                }
            if (mode == "uniformfill")
            {
                // 넓은 말풍선 채우기: 기준 크기에서 놓은 줄보다 끊김·조각이 늘지 않는 가장 큰 크기로 키운다.
                int cap = Math.Max(T + 2, (int)Math.Round(T * 1.15));
                foreach (var it in group)
                {
                    it.Cap = cap;
                    if (it.Res == null || it.Size < T) continue;
                    for (int s = cap; s > it.Size; s--)
                    {
                        var r = At(it, s, true);
                        if (r != null && r.Splits <= it.Res.Splits && r.Fragments <= it.Res.Fragments) { (it.Size, it.Res) = (s, r); break; }
                    }
                }
            }
        }
        else if (mode is "carrot80" or "carrot100" && dlg.Count >= 4)
        {
            // 당근 쪽 대사 크기 맞추기(rS 단순판): 원문 크기 ±20% 무리가 4개 이상이면 그 중앙값으로(15% 안쪽만)
            double medSrc = Median(dlg.Select(i => i.Src));
            foreach (var it in dlg)
            {
                if (it.Src < medSrc / 1.2 || it.Src > medSrc * 1.2) continue;
                var group = dlg.Where(o => o.Src >= it.Src / 1.2 && o.Src <= it.Src * 1.2).ToList();
                if (group.Count < 4) continue;
                int m = (int)Math.Round(Median(group.Select(o => (double)o.Size)));
                if (m == it.Size || Math.Abs(m - it.Size) > Math.Max(2, (int)Math.Round(it.Size * 0.15))) continue;
                var r = At(it, m, mode == "carrot100");
                if (r != null && r.Splits <= it.Res!.Splits) (it.Size, it.Res) = (m, r);
            }
        }

        // 세로쓰기 전환. 원문 상자가 세로로 긴 블록은 가로와 세로를 같은 크기 상한(Cap, 적어도 시작 크기 하한 40)으로 놓아 보고 견준다(PrefersVertical, 사용자 기준 2026-12-23).
        // 가로로 놓은 결과가 좁은 곳에 억지로 넣은 꼴이면 상자 모양과 상관없이 세로로 다시 놓는다(NeedsVertical, 2026-12-17). 이때 세로가 더 작아지면 가로 그대로 둔다.
        // 손으로 방향을 정한 블록은 그 방향을 따른다(사용자 지시 2026-12-23).
        // 세로로 정한 블록은 자리와 크기를 따로 정한다(2026-12-25). 자리는 원문 글자 상자 가운데로 고정(ColumnBox). 크기는 들어가는 한 원문 글자 크기까지 키운 뒤(2026-12-23),
        // 그 자리에서 더 키워도 말풍선 안이면 쪽 대사 크기의 VerticalTalk배까지 키운다(GrowColumns). 넘친다고 줄이지는 않는다. 원문 크기까지 키울 때는 키우느라 끊김·조각·줄이 늘거나, 열이 글자 폭 전체에서 잰 말풍선 안쪽을 넘으면 키우지 않는다.
        double talk = Median(items.Where(i => i.Balloon && i.Res != null).Select(i => (double)i.Size));
        foreach (var it in items)
        {
            if (!vertical || it.Res == null) continue;
            bool narrow = NeedsVertical(it), needs = !it.Tall && narrow;
            if (!needs && !it.Tall && it.Force != true) continue;
            int full = Math.Max(Math.Max(Start(it), it.Cap), ts.MinSize);
            (int s, Result r)? b = null;
            for (int s = needs ? full : Math.Max(Math.Max(it.Cap, ts.StartFloor), ts.MinSize); s >= ts.MinSize; s--) { var r = LayoutAt(it, s, true, ts.LineHeight, true); if (r != null) { b = (s, r); break; } }
            if (b == null) continue;
            var (bs, br) = b.Value;
            if (mode != "carrot100" && (br.Splits > 0 || br.Fragments > 0))
            {
                int floor = Math.Max(12, (int)Math.Ceiling(bs * 0.8));
                for (int s = bs; s >= floor; s--) { var r = LayoutAt(it, s, false, ts.LineHeight, true); if (r != null) { (bs, br) = (s, r); break; } }
            }
            it.AutoVertical = (narrow && bs >= it.Size) || (it.Tall && PrefersVertical(it, bs, br));
            if (!(it.Force ?? it.AutoVertical)) continue;
            for (int s = full; s > bs; s--)
            {
                var r = LayoutAt(it, s, true, ts.LineHeight, true, whole: true);
                if (r != null && r.Splits <= br.Splits && r.Fragments <= br.Fragments && r.Lines.Count <= br.Lines.Count) { (bs, br) = (s, r); break; }
            }
            if (GrowColumns(it, br, Math.Max(full, (int)Math.Round(talk * VerticalTalk)), ts.MinSize, ts.LineHeight) is { } grown && grown.Size > bs) (bs, br) = grown;
            (it.Size, it.Res, it.Vertical) = (bs, br, true);
            if (it.Shape is Poly) it.At = ColumnBox(it, bs, br.Lines, ts.LineHeight);
        }

        // 자간 벌리기: 크기는 그대로 두고, 낱말 끊김·조각이 늘거나 세로쓰기로 바꿀 꼴이 되면 벌리지 않는다.
        foreach (var (it, track) in wide)
        {
            if (it.Vertical || it.Res == null) continue;
            var old = it.Res; bool narrow = NeedsVertical(it);
            it.Track = track;
            var r = At(it, it.Size, true);
            if (r != null && r.Splits <= old.Splits && r.Fragments <= old.Fragments) { it.Res = r; if (narrow || !NeedsVertical(it)) continue; }
            (it.Track, it.Res) = (0, old);
        }

        return items.Select(it => new Placed(it.Id, it.Res != null ? string.Join("\n", it.Res.Lines) : it.Text, it.Size,
            it.File != null ? it.Family! : it.Balloon ? ts.BalloonFamily : ts.OtherFamily, it.Balloon, it.File != null ? it.Weight : ts.Weight, it.Vertical, it.Vertical ? 1 : it.Sx, it.Vertical ? 0 : it.Track, it.AutoVertical, it.At)).ToList();
    }

    /// <summary>세로 글자가 가로보다 작아져도 세로로 놓는 한도(가로 크기에 대한 비율). 가로로 놓으면 낱말이 끊길 때만 쓴다.</summary>
    public const double VerticalShrink = 0.8;

    /// <summary>
    /// 원문 상자가 세로로 긴 블록을 세로로 놓을지(사용자 기준 2026-12-23). 가로 결과(it)와 같은 크기 상한으로 놓아 본 세로 결과(size, v)를 견준다.
    /// 감탄사 무리는 세로. ① 줄넘김이 없어지거나 1회로 줄고 글자가 작아지지 않으면 세로. ② 글자가 커지고 줄넘김이 늘지 않으면 세로.
    /// ③ ①처럼 줄지만 글자가 작아지면, 가로에서 낱말이 끊기고 세로 크기가 가로의 80% 이상일 때만 세로. 나머지는 가로.
    /// </summary>
    static bool PrefersVertical(Item it, int size, Result v)
    {
        if (it.Cry) return true;
        int hb = it.Res!.Lines.Count - 1, vb = v.Lines.Count - 1;
        bool fewer = vb < hb && vb <= 1;
        if (size >= it.Size) return fewer || (size > it.Size && vb <= hb);
        return fewer && it.Res.Splits > 0 && size >= it.Size * VerticalShrink;
    }

    /// <summary>
    /// 가로 결과를 세로쓰기로 바꿀지(원문 상자 모양과 상관없음). ① 크기가 VerticalBelowSize 미만, ② 모든 줄이 두 글자 이하로 끊기고(여러 줄)
    /// 문장부호·띄어쓰기를 뺀 글자가 VerticalOverLetters보다 많음.
    /// </summary>
    static bool NeedsVertical(Item it)
    {
        if (it.Size < VerticalBelowSize) return true;
        static int Letters(string s) => s.EnumerateRunes().Count(r => Letter(r.Value));
        var lines = it.Res!.Lines;
        return lines.Count >= 2 && lines.All(l => Letters(l) <= 2) && lines.Sum(Letters) > VerticalOverLetters;
    }

    static double Median(IEnumerable<double> xs)
    {
        var a = xs.OrderBy(x => x).ToList();
        if (a.Count == 0) return 0;
        return a.Count % 2 == 1 ? a[a.Count / 2] : (a[a.Count / 2 - 1] + a[a.Count / 2]) / 2;
    }
    static double Median(IEnumerable<int> xs) => Median(xs.Select(x => (double)x));
}
