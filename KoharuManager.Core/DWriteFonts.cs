using System.Runtime.InteropServices;

namespace KoharuManager.Core;

/// <summary>
/// DirectWrite의 시스템 글꼴 목록을 읽는다. Koharu(fontique)도 이 목록의 가족 이름·굵기로 글꼴을 찾으므로,
/// 글꼴 파일 안의 이름(name 표)이 아니라 여기서 보이는 이름이 Koharu에 넘길 이름이다.
/// </summary>
public static unsafe class DWriteFonts
{
    /// <summary>가족 안의 글꼴 하나: 굵기(100~900), 굵기 이름(en-us, 없으면 첫 언어), 파일 경로(모르면 "").</summary>
    public sealed record Face(int Weight, string FaceName, string File);

    [DllImport("dwrite.dll")] static extern int DWriteCreateFactory(int type, in Guid iid, out IntPtr factory);

    static readonly Guid IidFactory = new("b859ee5a-d838-4b5b-a2e8-1adc7d93db48");       // IDWriteFactory
    static readonly Guid IidLocalLoader = new("b2d9f3ec-c9fe-4a11-a2ec-d86208f7c0a2");   // IDWriteLocalFontFileLoader
    static IntPtr _factory;
    static readonly object Gate = new();

    static void* M(IntPtr o, int i) => (*(void***)o)[i];
    static void Rel(IntPtr o) { if (o != IntPtr.Zero) ((delegate* unmanaged[Stdcall]<IntPtr, uint>)M(o, 2))(o); }
    static void Ck(int hr) { if (hr < 0) Marshal.ThrowExceptionForHR(hr); }

    static IntPtr Factory()
    {
        if (_factory == IntPtr.Zero) { Ck(DWriteCreateFactory(0, IidFactory, out var f)); _factory = f; }
        return _factory;
    }

    /// <summary>
    /// 가족 이름(어느 언어의 이름이든, 대소문자 무시)으로 찾은 글꼴들. 흉내 낸 굵게·기울임과 기울인 글꼴은 뺀다.
    /// update면 방금 설치한 글꼴까지 다시 읽는다. 없는 가족이면 빈 목록.
    /// </summary>
    public static List<Face> Family(string name, bool update = false)
    {
        var list = new List<Face>();
        if (string.IsNullOrWhiteSpace(name)) return list;
        lock (Gate)
        {
            var f = Factory();
            IntPtr col = IntPtr.Zero, fam = IntPtr.Zero;
            try
            {
                Ck(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int, int>)M(f, 3))(f, &col, update ? 1 : 0));   // GetSystemFontCollection
                uint index; int exists;
                fixed (char* p = name) Ck(((delegate* unmanaged[Stdcall]<IntPtr, char*, uint*, int*, int>)M(col, 5))(col, p, &index, &exists));   // FindFamilyName
                if (exists == 0) return list;
                Ck(((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)M(col, 4))(col, index, &fam));   // GetFontFamily
                uint n = ((delegate* unmanaged[Stdcall]<IntPtr, uint>)M(fam, 4))(fam);   // GetFontCount
                for (uint i = 0; i < n; i++)
                {
                    IntPtr font = IntPtr.Zero;
                    try
                    {
                        Ck(((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)M(fam, 5))(fam, i, &font));   // GetFont
                        int sims = ((delegate* unmanaged[Stdcall]<IntPtr, int>)M(font, 10))(font);   // GetSimulations
                        int style = ((delegate* unmanaged[Stdcall]<IntPtr, int>)M(font, 6))(font);   // GetStyle (0 보통)
                        if (sims != 0 || style != 0) continue;
                        int weight = ((delegate* unmanaged[Stdcall]<IntPtr, int>)M(font, 4))(font);   // GetWeight
                        IntPtr names = IntPtr.Zero;
                        Ck(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)M(font, 8))(font, &names));   // GetFaceNames
                        string face;
                        try { face = Pick(names); } finally { Rel(names); }
                        list.Add(new Face(weight, face, FilePath(font)));
                    }
                    finally { Rel(font); }
                }
            }
            finally { Rel(fam); Rel(col); }
        }
        return list;
    }

    /// <summary>설치된 글꼴 하나(FontDNA 후보): Koharu에 넘길 가족 이름·굵기, 굵기 이름, 파일, 모음 파일 안 번호.</summary>
    public sealed record SysFace(string Family, int Weight, string FaceName, string File, int Index);

    /// <summary>
    /// DirectWrite가 보는 설치 글꼴 전부(Windows 글꼴 폴더 + 사용자 글꼴 폴더). 흉내 낸 굵게·기울임, 기울인 글꼴, 로컬 파일이 아닌 글꼴은 뺀다.
    /// 가변 글꼴은 이름 붙은 굵기마다 따로 나온다(같은 파일·같은 번호).
    /// </summary>
    public static List<SysFace> All(bool update = false)
    {
        var list = new List<SysFace>();
        lock (Gate)
        {
            var f = Factory();
            IntPtr col = IntPtr.Zero;
            try
            {
                Ck(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int, int>)M(f, 3))(f, &col, update ? 1 : 0));   // GetSystemFontCollection
                uint nf = ((delegate* unmanaged[Stdcall]<IntPtr, uint>)M(col, 3))(col);   // GetFontFamilyCount
                for (uint fi = 0; fi < nf; fi++)
                {
                    IntPtr fam = IntPtr.Zero, fnames = IntPtr.Zero;
                    try
                    {
                        if (((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)M(col, 4))(col, fi, &fam) < 0) continue;   // GetFontFamily
                        if (((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)M(fam, 6))(fam, &fnames) < 0) continue;   // GetFamilyNames
                        var family = Pick(fnames);
                        uint n = ((delegate* unmanaged[Stdcall]<IntPtr, uint>)M(fam, 4))(fam);   // GetFontCount
                        for (uint i = 0; i < n; i++)
                        {
                            IntPtr font = IntPtr.Zero, names = IntPtr.Zero;
                            try
                            {
                                if (((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)M(fam, 5))(fam, i, &font) < 0) continue;   // GetFont
                                int sims = ((delegate* unmanaged[Stdcall]<IntPtr, int>)M(font, 10))(font);
                                int style = ((delegate* unmanaged[Stdcall]<IntPtr, int>)M(font, 6))(font);
                                if (sims != 0 || style != 0) continue;
                                int weight = ((delegate* unmanaged[Stdcall]<IntPtr, int>)M(font, 4))(font);
                                if (((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)M(font, 8))(font, &names) < 0) continue;
                                var (file, index) = FileAndIndex(font);
                                if (file == "") continue;
                                list.Add(new SysFace(family, weight, Pick(names), file, index));
                            }
                            finally { Rel(names); Rel(font); }
                        }
                    }
                    finally { Rel(fnames); Rel(fam); }
                }
            }
            finally { Rel(col); }
        }
        return list;
    }

    static (string File, int Index) FileAndIndex(IntPtr font)
    {
        IntPtr face = IntPtr.Zero;
        try
        {
            if (((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)M(font, 13))(font, &face) < 0) return ("", 0);   // CreateFontFace
            uint index = ((delegate* unmanaged[Stdcall]<IntPtr, uint>)M(face, 5))(face);   // GetIndex
            return (FilePath(font), (int)index);
        }
        catch { return ("", 0); }
        finally { Rel(face); }
    }

    /// <summary>이름 목록에서 en-us 이름, 없으면 첫 이름.</summary>
    static string Pick(IntPtr ls)
    {
        uint n = ((delegate* unmanaged[Stdcall]<IntPtr, uint>)M(ls, 3))(ls);   // GetCount
        if (n == 0) return "";
        uint idx; int exists;
        fixed (char* loc = "en-us") Ck(((delegate* unmanaged[Stdcall]<IntPtr, char*, uint*, int*, int>)M(ls, 4))(ls, loc, &idx, &exists));   // FindLocaleName
        if (exists == 0) idx = 0;
        uint len;
        Ck(((delegate* unmanaged[Stdcall]<IntPtr, uint, uint*, int>)M(ls, 7))(ls, idx, &len));   // GetStringLength
        var buf = new char[len + 1];
        fixed (char* b = buf) Ck(((delegate* unmanaged[Stdcall]<IntPtr, uint, char*, uint, int>)M(ls, 8))(ls, idx, b, len + 1));   // GetString
        return new string(buf, 0, (int)len);
    }

    /// <summary>글꼴의 파일 경로(로컬 파일이 아니면 "").</summary>
    static string FilePath(IntPtr font)
    {
        IntPtr face = IntPtr.Zero, file = IntPtr.Zero, loader = IntPtr.Zero, local = IntPtr.Zero;
        try
        {
            if (((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)M(font, 13))(font, &face) < 0) return "";   // CreateFontFace
            uint n = 1;
            if (((delegate* unmanaged[Stdcall]<IntPtr, uint*, IntPtr*, int>)M(face, 4))(face, &n, &file) < 0 || file == IntPtr.Zero) return "";   // GetFiles(첫 파일)
            void* key; uint size;
            if (((delegate* unmanaged[Stdcall]<IntPtr, void**, uint*, int>)M(file, 3))(file, &key, &size) < 0) return "";   // GetReferenceKey
            if (((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)M(file, 4))(file, &loader) < 0) return "";   // GetLoader
            if (Marshal.QueryInterface(loader, in IidLocalLoader, out local) < 0) return "";
            uint len;
            if (((delegate* unmanaged[Stdcall]<IntPtr, void*, uint, uint*, int>)M(local, 4))(local, key, size, &len) < 0) return "";   // GetFilePathLengthFromKey
            var buf = new char[len + 1];
            fixed (char* b = buf)
                if (((delegate* unmanaged[Stdcall]<IntPtr, void*, uint, char*, uint, int>)M(local, 5))(local, key, size, b, len + 1) < 0) return "";   // GetFilePathFromKey
            return new string(buf, 0, (int)len);
        }
        catch { return ""; }
        finally { Rel(local); Rel(loader); Rel(file); Rel(face); }
    }
}
