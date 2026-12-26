using System.Buffers.Binary;
using System.Text;
using SharpCompress.Archives.Rar;
using SharpCompress.Readers;

namespace KoharuManager.Core;

/// <summary>쪽이 보여 주는 그림 파일과, 긴 그림을 나눈 쪽이면 그 자리.</summary>
public sealed record PageCut(string File, double X, double Y, double W, double H);

/// <summary>
/// 압축 파일 안 하위 폴더(사용자 지시 2026-12-26). 코하루는 폴더를 포함한 이름 순서로 쪽을 넣지만 쪽 이름에는 파일 이름만 남기고,
/// 내보낼 때는 모든 쪽을 한 폴더에 쓴다. 원본의 목록을 코하루와 같은 순서로 세워 쪽 이름과 맞춰 보면 쪽마다 어느 폴더에 있었는지 안다.
/// 그림을 고르는 규칙, 이름을 읽는 법, 순서는 코하루 0.128.0(import.rs)과 그것이 쓰는 zip 9.10, rars 0.13, alphanumeric-sort 1.5.8을 따른다.
/// </summary>
public static class SourceFolders
{
    /// <summary>압축 파일 안 그림 하나. Folder는 하위 폴더(맨 위면 빈 글), Name은 코하루가 쪽 이름으로 쓰는 글.</summary>
    public sealed record Member(string Folder, string Name);

    static readonly string[] Images = { ".png", ".apng", ".jpg", ".jpeg", ".jfif", ".webp", ".avif", ".jxl" };
    static readonly string[] Zips = { ".zip", ".cbz" }, Rars = { ".rar", ".cbr" };
    /// <summary>파일 고르기 창에 보일 형식.</summary>
    public const string DialogFilter = "압축 파일|*.zip;*.cbz;*.rar;*.cbr";

    public static bool IsArchive(string path) => Zips.Concat(Rars).Contains(Path.GetExtension(path).ToLowerInvariant());

    /// <summary>압축 파일 안 그림을 코하루가 쪽으로 넣는 순서대로. 목록만 읽고 그림은 풀지 않는다.</summary>
    public static List<Member> Read(string file)
    {
        var shown = new Dictionary<string, string>(StringComparer.Ordinal);   // 코하루가 깨뜨려 읽는 이름 → 바로 읽은 이름
        var names = (Rars.Contains(Path.GetExtension(file).ToLowerInvariant()) ? RarNames(file) : ZipNames(file, shown)).Where(IsPage).ToList();
        names.Sort(Compare);
        return names.Select(n => new Member(FolderOf(shown.GetValueOrDefault(n, n)), Stem(n))).ToList();
    }

    static ushort U16(ReadOnlySpan<byte> b, int at) => BinaryPrimitives.ReadUInt16LittleEndian(b[at..]);
    static uint U32(ReadOnlySpan<byte> b, int at) => BinaryPrimitives.ReadUInt32LittleEndian(b[at..]);
    static long I64(ReadOnlySpan<byte> b, int at) => BinaryPrimitives.ReadInt64LittleEndian(b[at..]);

    /// <summary>
    /// zip 끝의 목록(중앙 디렉터리)에서 이름만 읽는다. 닷넷의 ZipArchive는 이름이 두 벌일 때 쓰는 유니코드 이름 칸(0x7075)을 보지 않아,
    /// 코하루와 이름이나 순서가 달라질 수 있다.
    /// </summary>
    static List<string> ZipNames(string file, Dictionary<string, string> shown)
    {
        using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var tail = new byte[(int)Math.Min(fs.Length, 65535 + 22 + 20)];   // 맨 끝 기록 22바이트 + 설명글 + ZIP64 위치 20바이트
        long tailAt = fs.Length - tail.Length;
        fs.Position = tailAt; fs.ReadExactly(tail);
        int e = tail.Length - 22;
        while (e >= 0 && (U32(tail, e) != 0x06054b50 || e + 22 + U16(tail, e + 20) > tail.Length)) e--;
        if (e < 0) throw new InvalidDataException("zip 파일의 목록을 찾지 못했습니다");
        long end = tailAt + e, size = U32(tail, e + 12);
        if (e >= 20 && U32(tail, e - 20) == 0x07064b50)   // ZIP64(4GB나 65,535개를 넘는 것)
        {
            var rec = new byte[56];
            fs.Position = end = I64(tail, e - 12); fs.ReadExactly(rec);
            if (U32(rec, 0) != 0x06064b50) throw new InvalidDataException("ZIP64 목록을 찾지 못했습니다");
            size = I64(rec, 40);
        }
        if (size < 0 || size > end || size > 1 << 30) throw new InvalidDataException("zip 파일의 목록이 잘못됐습니다");
        var dir = new byte[size];
        fs.Position = end - size; fs.ReadExactly(dir);
        var names = new List<string>();
        for (int p = 0; p + 46 <= dir.Length && U32(dir, p) == 0x02014b50;)
        {
            int name = U16(dir, p + 28), extra = U16(dir, p + 30);
            names.Add(ZipName(dir.AsSpan(p + 46, name).ToArray(), dir.AsSpan(p + 46 + name, extra), shown));
            p += 46 + name + extra + U16(dir, p + 32);
        }
        return names.Distinct(StringComparer.Ordinal).ToList();   // 이름이 똑같은 항목은 코하루도 하나로 친다
    }

    static readonly Encoding Utf8 = new UTF8Encoding(false, true), Dos = CodePagesEncodingProvider.Instance.GetEncoding(437)!;
    static string? Try(Encoding e, byte[] b) { try { return e.GetString(b); } catch (DecoderFallbackException) { return null; } }
    static Encoding Strict(int page) => CodePagesEncodingProvider.Instance.GetEncoding(page, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback)!;

    /// <summary>
    /// zip 안 이름을 코하루처럼 읽는다: 유니코드 이름 칸이 있고 맞으면 그것, 아니면 UTF-8, 그것도 안 되면 CP437.
    /// CP437로 읽은 이름은 글자가 깨지므로, 폴더 이름에 쓸 바른 글을 shown에 적어 둔다.
    /// </summary>
    static string ZipName(byte[] raw, ReadOnlySpan<byte> extra, Dictionary<string, string> shown)
    {
        while (extra.Length >= 4 && 4 + U16(extra, 2) <= extra.Length)
        {
            int len = U16(extra, 2);
            if (U16(extra, 0) == 0x7075 && len > 5 && U32(extra, 5) == Crc32(raw) && Try(Utf8, extra.Slice(9, len - 5).ToArray()) is { } full) return full;
            extra = extra[(4 + len)..];
        }
        if (Try(Utf8, raw) is { } u) return u;
        var s = Dos.GetString(raw);
        shown[s] = (Korean(raw) ? Try(Strict(949), raw) : null) ?? Try(Strict(932), raw) ?? Try(Strict(949), raw) ?? s;
        return s;
    }

    /// <summary>영문이 아닌 글자가 모두 완성형 한글(KS X 1001 가~힝)인지. 일본어(Shift_JIS)를 949로 읽으면 드문 한글이 되므로 바이트 범위로 가린다.</summary>
    static bool Korean(byte[] b)
    {
        for (int i = 0; i < b.Length; i++)
            if (b[i] >= 128 && (b[i] is < 0xB0 or > 0xC8 || ++i >= b.Length || b[i] is < 0xA1 or > 0xFE)) return false;
        return true;
    }

    static uint Crc32(byte[] b)
    {
        uint c = ~0u;
        foreach (var x in b) { c ^= x; for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? c >> 1 ^ 0xEDB88320 : c >> 1; }
        return ~c;
    }

    static List<string> RarNames(string file)
    {
        // SharpCompress는 폴더 사이를 늘 '\'로 준다. 코하루는 파일에 적힌 대로 읽으므로 RAR5는 '/'다. 순서가 달라질 수 있어 맞춘다
        var head = new byte[8];
        using (var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) fs.ReadAtLeast(head, 8, false);
        bool rar5 = head.AsSpan().SequenceEqual(new byte[] { 0x52, 0x61, 0x72, 0x21, 0x1A, 0x07, 0x01, 0x00 });
        using var rar = RarArchive.Open(file, new ReaderOptions());
        return rar.Entries.Where(e => !e.IsDirectory && !string.IsNullOrEmpty(e.Key)).Select(e => rar5 ? e.Key!.Replace('\\', '/') : e.Key!).ToList();
    }

    static readonly char[] Slashes = { '/', '\\' };

    /// <summary>코하루가 쪽으로 넣는 그림인지. 맥이 남긴 __MACOSX 폴더와 ._ 파일은 뺀다.</summary>
    static bool IsPage(string name)
    {
        var parts = name.Split(Slashes);
        var last = parts[^1]; int dot = last.LastIndexOf('.');
        return dot > 0 && Images.Contains(last[dot..].ToLowerInvariant()) && !last.StartsWith("._", StringComparison.Ordinal)
            && !parts.SkipLast(1).Any(p => p.Equals("__MACOSX", StringComparison.OrdinalIgnoreCase));
    }

    static string Stem(string name) { var last = name.Split(Slashes)[^1]; return last[..last.LastIndexOf('.')]; }

    /// <summary>폴더 부분을 윈도 폴더로 쓸 수 있게 고친다. "."과 ".."은 빼므로 내보낼 폴더 밖으로 나가지 않는다.</summary>
    static string FolderOf(string name) =>
        string.Join('\\', name.Split(Slashes).SkipLast(1).Where(p => p.Trim() is not ("" or "." or "..")).Select(Bundles.SafeName));

    /// <summary>
    /// 쪽마다 있던 폴더(쪽 id → 폴더). 장 수와 이름이 처음부터 끝까지 같을 때만 주고, 하나라도 다르면 null.
    /// 긴 그림을 나눈 쪽들은 원본 한 장이다. pages는 지금 코하루의 쪽 순서.
    /// </summary>
    public static Dictionary<string, string>? Match(List<Member> members, IReadOnlyList<PageInfo> pages)
    {
        var res = new Dictionary<string, string>();
        int m = -1; PageCut? last = null;
        foreach (var p in pages)
        {
            if (!Continues(last, p.Cut)) m++;
            if (m >= members.Count || members[m].Name != p.Name) return null;
            res[p.Id] = members[m].Folder;
            last = p.Cut;
        }
        return m == members.Count - 1 ? res : null;
    }

    /// <summary>코하루가 내보낼 때 한 장으로 잇는 쪽인지: 같은 그림에서 바로 아래를 이은 자리(export.rs continues).</summary>
    static bool Continues(PageCut? a, PageCut? b) => a != null && b != null && a.File == b.File && a.X == b.X && a.W == b.W && a.Y + a.H == b.Y;

    /// <summary>
    /// alphanumeric-sort 1.5.8의 compare_str: 숫자는 값으로 견주고, 값이 같으면 앞의 0이 많은 쪽이 뒤다(끝까지 같을 때만).
    /// 그 밖의 글자는 유니코드 번호로 견주되, 숫자 바로 뒤에서 한쪽만 U+00FF를 넘으면 거꾸로다("第1章"이 "第1-2章"보다 앞).
    /// </summary>
    public static int Compare(string a, string b)
    {
        int[] x = a.EnumerateRunes().Select(r => r.Value).ToArray(), y = b.EnumerateRunes().Select(r => r.Value).ToArray();
        static bool Digit(int[] s, int i) => i < s.Length && s[i] is >= '0' and <= '9';
        int i = 0, j = 0, zeros = 0; bool number = false;
        while (true)
        {
            if (i >= x.Length) return j < y.Length ? -1 : zeros;
            if (j >= y.Length) return 1;
            if (Digit(x, i) && Digit(y, j))
            {
                int i0 = i, j0 = j;
                while (i < x.Length && x[i] == '0') i++;
                while (j < y.Length && y[j] == '0') j++;
                int lead = (i - i0).CompareTo(j - j0), i1 = i, j1 = j;
                while (Digit(x, i)) i++;
                while (Digit(y, j)) j++;
                if (i - i1 != j - j1) return (i - i1).CompareTo(j - j1);
                for (int k = 0; k < i - i1; k++) if (x[i1 + k] != y[j1 + k]) return x[i1 + k].CompareTo(y[j1 + k]);
                number = true;
                if (zeros == 0) zeros = lead;
            }
            else
            {
                if (x[i] != y[j]) { int c = x[i].CompareTo(y[j]); return number && (x[i] > 255) != (y[j] > 255) ? -c : c; }
                number = false; i++; j++;
            }
        }
    }
}
