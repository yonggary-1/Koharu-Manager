using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using FreeTypeSharp;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace KoharuManager.Core;

/// <summary>
/// FontDNA 글꼴 맞추기 (규격 fontmatch-v1). 원문 글자 그림을 보고 가진 글꼴 가운데 가장 닮은 글꼴을 고른다.
/// 로컬 모델 glyphdna.onnx만 쓴다. 파이썬 참조 구현과
/// 같은 값을 내야 하며, fontmatch-golden.json으로 확인한다(KoharuManager.Check fontdna-check).
/// 글꼴 그리기는 Pillow와 같은 FreeType(기본 힌팅, 회색조)으로, 축소는 Pillow LANCZOS를 그대로 옮겼다.
/// </summary>
public static class FontDna
{
    public const string Spec = "fontmatch-v1";
    const int Ink = 160, Pad = 4, H = 40, MaxW = 320;
    public const int RenderPx = 64, MinWords = 6;
    public static readonly string[] Cats = { "serif", "sans-serif", "display", "handwriting", "monospace" };
    public static readonly string[] Scripts = { "latin", "kana", "han", "hangul" };

    // ------------------------------------------------------------ 문자 가리기
    /// <summary>가나가 한 글자라도 있으면 kana, 아니면 한자·한글·로마자 중 많은 쪽. 없으면 null.</summary>
    public static string? ScriptOf(string text)
    {
        int k = 0, h = 0, g = 0, l = 0;
        foreach (var ch in text)
        {
            int o = ch;
            if (o is >= 0x3040 and <= 0x30FF or >= 0x31F0 and <= 0x31FF or >= 0xFF66 and <= 0xFF9F) k++;
            else if (o is >= 0x4E00 and <= 0x9FFF or >= 0x3400 and <= 0x4DBF or >= 0xF900 and <= 0xFAFF) h++;
            else if (o is >= 0xAC00 and <= 0xD7A3 or >= 0x1100 and <= 0x11FF or >= 0x3130 and <= 0x318F) g++;
            else if (ch is >= 'A' and <= 'Z' or >= 'a' and <= 'z') l++;
        }
        if (k > 0) return "kana";
        // 파이썬 max((h,"han"),(g,"hangul"),(l,"latin"))과 같게: 같은 수면 이름이 뒤인 쪽
        var best = new[] { (h, "han"), (g, "hangul"), (l, "latin") }.OrderBy(x => x.Item1).ThenBy(x => x.Item2, StringComparer.Ordinal).Last();
        return best.Item1 > 0 ? best.Item2 : null;
    }

    // ------------------------------------------------------------ 전처리 (규격 3.2)
    /// <summary>모델 입력 하나: 높이 40 × 너비 W(8의 배수) 값.</summary>
    public sealed record Prep(float[] Img, int W);

    /// <summary>흑백 낱말 그림(한 줄에 w칸, 흰 바탕·검은 글자) → 모델 입력. 잉크가 없으면 null. 테두리 평균이 128 미만이면 뒤집는다.</summary>
    public static Prep? Preprocess(byte[] gray, int w, int h)
    {
        if (w <= 0 || h <= 0 || gray.Length < w * h) return null;
        double bs = 0; int bn = 0;
        for (int x = 0; x < w; x++) { bs += gray[x] + gray[(h - 1) * w + x]; bn += 2; }
        for (int y = 0; y < h; y++) { bs += gray[y * w] + gray[y * w + w - 1]; bn += 2; }
        bool inv = bs / bn < 128;
        var a = inv ? gray.Take(w * h).Select(v => (byte)(255 - v)).ToArray() : gray;
        int x0 = int.MaxValue, x1 = -1, y0 = int.MaxValue, y1 = -1;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                if (a[y * w + x] < Ink) { if (x < x0) x0 = x; if (x > x1) x1 = x; if (y < y0) y0 = y; if (y > y1) y1 = y; }
        if (x1 < 0) return null;
        y0 = Math.Max(0, y0 - Pad); y1 = Math.Min(h, y1 + Pad + 1);
        x0 = Math.Max(0, x0 - Pad); x1 = Math.Min(w, x1 + Pad + 1);
        int cw = x1 - x0, ch = y1 - y0;
        var crop = new byte[cw * ch];
        for (int y = 0; y < ch; y++) Buffer.BlockCopy(a, (y0 + y) * w + x0, crop, y * cw, cw);
        int rw = Math.Max(8, Math.Min(MaxW, (int)Math.Round((double)cw * H / ch, MidpointRounding.ToEven)));
        var r = Lanczos(crop, cw, ch, rw, H);
        int W = Math.Min(MaxW, (rw + 7) / 8 * 8);
        // 파이썬(numpy float32)과 같게: /255 뒤 평균·표준편차로 맞춤
        var f = new float[rw * H];
        for (int i = 0; i < f.Length; i++) f[i] = r[i] / 255f;
        double mean = 0; foreach (var v in f) mean += v; mean /= f.Length;
        double var_ = 0; foreach (var v in f) var_ += (v - mean) * (v - mean); var_ /= f.Length;
        float m = (float)mean, sd = (float)Math.Sqrt(var_) + 1e-4f, mx = float.MinValue;
        for (int i = 0; i < f.Length; i++) { f[i] = (f[i] - m) / sd; if (f[i] > mx) mx = f[i]; }
        var img = new float[H * W];
        Array.Fill(img, mx);   // 늘어난 오른쪽은 흰 바탕 값
        for (int y = 0; y < H; y++) Array.Copy(f, y * rw, img, y * W, rw);
        return new Prep(img, W);
    }

    // ---- Pillow Resample.c(ImagingResample, LANCZOS, 8비트 회색)를 C#으로 옮김. 저작권 표시는 THIRD_PARTY_NOTICES.md
    const int PrecisionBits = 32 - 8 - 2;

    static double Sinc(double x) { if (x == 0.0) return 1.0; x *= Math.PI; return Math.Sin(x) / x; }
    static double LanczosF(double x) => x >= -3.0 && x < 3.0 ? Sinc(x) * Sinc(x / 3) : 0.0;

    static (int ksize, int[] bounds, int[] kk) Coeffs(int inSize, double in0, double in1, int outSize)
    {
        double scale = (in1 - in0) / outSize, filterscale = scale < 1.0 ? 1.0 : scale;
        double support = 3.0 * filterscale;
        int ksize = (int)Math.Ceiling(support) * 2 + 1;
        var pre = new double[outSize * ksize];
        var bounds = new int[outSize * 2];
        for (int xx = 0; xx < outSize; xx++)
        {
            double center = in0 + (xx + 0.5) * scale, ww = 0.0, ss = 1.0 / filterscale;
            int xmin = (int)(center - support + 0.5); if (xmin < 0) xmin = 0;
            int xmax = (int)(center + support + 0.5); if (xmax > inSize) xmax = inSize; xmax -= xmin;
            int k = xx * ksize, x;
            for (x = 0; x < xmax; x++) { double wv = LanczosF((x + xmin - center + 0.5) * ss); pre[k + x] = wv; ww += wv; }
            for (x = 0; x < xmax; x++) if (ww != 0.0) pre[k + x] /= ww;
            for (; x < ksize; x++) pre[k + x] = 0;
            bounds[xx * 2] = xmin; bounds[xx * 2 + 1] = xmax;
        }
        var kk = new int[pre.Length];
        for (int i = 0; i < pre.Length; i++)
            kk[i] = pre[i] < 0 ? (int)(-0.5 + pre[i] * (1 << PrecisionBits)) : (int)(0.5 + pre[i] * (1 << PrecisionBits));
        return (ksize, bounds, kk);
    }

    static byte Clip8(long v) => v >= (1L << PrecisionBits << 8) ? (byte)255 : v <= 0 ? (byte)0 : (byte)(v >> PrecisionBits);

    /// <summary>Pillow Image.resize((dw, dh), LANCZOS)와 같은 결과(8비트 회색).</summary>
    public static byte[] Lanczos(byte[] src, int sw, int sh, int dw, int dh)
    {
        var (kh, bh, kkh) = Coeffs(sw, 0, sw, dw);
        var (kv, bv, kkv) = Coeffs(sh, 0, sh, dh);
        bool needH = dw != sw, needV = dh != sh;
        int yFirst = bv[0], yLast = bv[dh * 2 - 2] + bv[dh * 2 - 1];
        byte[] cur = src; int cw = sw, chh = sh;
        if (needH)
        {
            for (int i = 0; i < dh; i++) bv[i * 2] -= yFirst;
            int th = yLast - yFirst;
            var tmp = new byte[dw * th];
            for (int yy = 0; yy < th; yy++)
                for (int xx = 0; xx < dw; xx++)
                {
                    int xmin = bh[xx * 2], xmax = bh[xx * 2 + 1], k = xx * kh;
                    long ss0 = 1L << (PrecisionBits - 1);
                    int row = (yy + yFirst) * sw + xmin;
                    for (int x = 0; x < xmax; x++) ss0 += src[row + x] * (long)kkh[k + x];
                    tmp[yy * dw + xx] = Clip8(ss0);
                }
            cur = tmp; cw = dw; chh = th;
        }
        if (!needV) return cur;
        var outp = new byte[dw * dh];
        for (int yy = 0; yy < dh; yy++)
        {
            int k = yy * kv, ymin = bv[yy * 2], ymax = bv[yy * 2 + 1];
            for (int xx = 0; xx < dw; xx++)
            {
                long ss0 = 1L << (PrecisionBits - 1);
                for (int y = 0; y < ymax; y++) ss0 += cur[(y + ymin) * cw + xx] * (long)kkv[k + y];
                outp[yy * dw + xx] = Clip8(ss0);
            }
        }
        return outp;
    }

    // ------------------------------------------------------------ 모델
    /// <summary>낱말 하나(또는 여러 개 평균)의 결과. Emb는 길이 1.</summary>
    public sealed class Result
    {
        public double[] Emb = Array.Empty<double>();
        public double[] Cat = Array.Empty<double>();
        public double Bold, Italic, Conf;
        public int N = 1;
    }

    static double Sig(double v) => 1.0 / (1.0 + Math.Exp(-Math.Clamp(v, -60, 60)));

    static double[] Softmax(float[] v)
    {
        double mx = v.Max(); var e = v.Select(x => Math.Exp(x - mx)).ToArray(); double s = e.Sum();
        return e.Select(x => x / s).ToArray();
    }

    static double[] Unit(double[] v)
    {
        double n = Math.Sqrt(v.Sum(x => x * x)); n = Math.Max(n, 1e-8);
        return v.Select(x => x / n).ToArray();
    }

    public static double Dot(double[] a, double[] b) { double s = 0; for (int i = 0; i < a.Length; i++) s += a[i] * b[i]; return s; }

    public sealed class Engine : IDisposable
    {
        readonly InferenceSession _sess;
        readonly string[] _outs;
        readonly object _gate = new();
        public string ModelSha256 { get; }

        static bool _resolver;

        /// <summary>
        /// 모델 실행 라이브러리(onnxruntime.dll)를 nativeDir에서 읽게 한다(Koharu Manager는 실행 파일을 작게 두려고 모델 폴더에 둔다).
        /// 그 폴더에 없으면 기본 위치(실행 파일 옆)에서 찾는다. 처음 한 번만 정한다.
        /// </summary>
        public static void UseNativeDir(string nativeDir)
        {
            lock (typeof(Engine))
            {
                if (_resolver) return;
                _resolver = true;
                NativeLibrary.SetDllImportResolver(typeof(InferenceSession).Assembly, (name, asm, path) =>
                {
                    var p = Path.Combine(nativeDir, name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ? name : name + ".dll");
                    return File.Exists(p) ? NativeLibrary.Load(p) : IntPtr.Zero;
                });
            }
        }

        public Engine(string modelPath)
        {
            ModelSha256 = FileSha256(modelPath);
            var o = new SessionOptions();
            o.AppendExecutionProvider_CPU();
            _sess = new InferenceSession(modelPath, o);
            _outs = _sess.OutputNames.ToArray();   // emb, style, cat, conf, script 차례
        }

        /// <summary>그림 한 장씩 넣는다(여러 장 묶을 때 채움 방식은 규격에서 정하지 않음). p가 null이면 null.</summary>
        public Result? Embed(Prep? p)
        {
            if (p == null) return null;
            var img = new DenseTensor<float>(p.Img, new[] { 1, 1, H, p.W });
            var cols = new DenseTensor<long>(new long[] { p.W / 8 }, new[] { 1 });
            lock (_gate)
            {
                using var r = _sess.Run(new[] { NamedOnnxValue.CreateFromTensor("img", img), NamedOnnxValue.CreateFromTensor("cols", cols) });
                float[] Get(int i) => r.First(x => x.Name == _outs[i]).AsEnumerable<float>().ToArray();
                var emb = Get(0); var style = Get(1); var cat = Get(2); var conf = Get(3);
                return new Result
                {
                    Emb = Unit(emb.Select(x => (double)x).ToArray()), Cat = Softmax(cat),
                    Bold = Sig(style[0]), Italic = Sig(style[1]), Conf = Sig(conf[0])
                };
            }
        }

        public void Dispose() => _sess.Dispose();
    }

    /// <summary>낱말 여러 개를 하나로: 특징값 평균 뒤 길이 1, 나머지는 평균. 하나도 없으면 null.</summary>
    public static Result? Mean(IEnumerable<Result?> results)
    {
        var rs = results.Where(r => r != null).Select(r => r!).ToList();
        if (rs.Count == 0) return null;
        int d = rs[0].Emb.Length, c = rs[0].Cat.Length;
        var e = new double[d]; var ca = new double[c];
        foreach (var r in rs) { for (int i = 0; i < d; i++) e[i] += r.Emb[i]; for (int i = 0; i < c; i++) ca[i] += r.Cat[i]; }
        for (int i = 0; i < d; i++) e[i] /= rs.Count;
        for (int i = 0; i < c; i++) ca[i] /= rs.Count;
        return new Result { Emb = Unit(e), Cat = ca, Bold = rs.Average(r => r.Bold), Italic = rs.Average(r => r.Italic), Conf = rs.Average(r => r.Conf), N = rs.Count };
    }

    // ------------------------------------------------------------ 후보 글꼴 그리기 (Pillow ImageFont.truetype + ImageDraw.text와 같게)
    /// <summary>FreeType으로 낱말을 그린다. 한 번에 한 실에서만 쓴다(안에서 잠금).</summary>
    public sealed unsafe class Renderer : IDisposable
    {
        FT_LibraryRec_* _lib;
        readonly Dictionary<(string, int), IntPtr> _faces = new();
        readonly object _gate = new();

        public Renderer()
        {
            FT_LibraryRec_* lib;
            Ck(FT.FT_Init_FreeType(&lib));
            _lib = lib;
        }

        public string Version()
        {
            int a, b, c; FT.FT_Library_Version(_lib, &a, &b, &c); return $"{a}.{b}.{c}";
        }

        static void Ck(FT_Error e) { if (e != FT_Error.FT_Err_Ok) throw new InvalidOperationException("FreeType 오류 " + e); }

        FT_FaceRec_* Face(string path, int index)
        {
            if (_faces.TryGetValue((path, index), out var p)) return (FT_FaceRec_*)p;
            var bytes = Encoding.UTF8.GetBytes(path + "\0");
            FT_FaceRec_* f;
            fixed (byte* b = bytes) Ck(FT.FT_New_Face(_lib, b, index, &f));
            Ck(FT.FT_Set_Pixel_Sizes(f, 0, RenderPx));
            _faces[(path, index)] = (IntPtr)f;
            return f;
        }

        /// <summary>낱말의 글자(빈칸 빼고)가 모두 글꼴에 있는가(유니코드 cmap 기준).</summary>
        public bool HasChars(string path, int index, string text)
        {
            lock (_gate)
            {
                var f = Face(path, index);
                foreach (var cp in CodePoints(text))
                    if (!char.IsWhiteSpace(char.ConvertFromUtf32(cp), 0) && FT.FT_Get_Char_Index(f, (UIntPtr)(uint)cp) == 0) return false;
                return true;
            }
        }

        static IEnumerable<int> CodePoints(string s)
        {
            for (int i = 0; i < s.Length; i++) { int cp = char.ConvertToUtf32(s, i); if (char.IsHighSurrogate(s[i])) i++; yield return cp; }
        }

        /// <summary>가변 글꼴의 이름 붙은 굵기(번호 1부터, FreeType 이름). 가변 글꼴이 아니면 빈 목록.</summary>
        public List<(int No, string Style)> NamedInstances(string path, int index)
        {
            lock (_gate)
            {
                var f = Face(path, index);
                int n = (int)(((long)f->style_flags >> 16) & 0x7FFF);
                var list = new List<(int, string)>();
                for (int i = 1; i <= n; i++)
                {
                    var fi = Face(path, (i << 16) | index);
                    list.Add((i, fi->style_name == null ? "" : Marshal.PtrToStringUTF8((IntPtr)fi->style_name) ?? ""));
                }
                return list;
            }
        }

        /// <summary>글자 윤곽 상자와 폭(글자 크기 1 기준). 글꼴에 없거나 빈 글자면 null.</summary>
        public Spacing.GBox? Box(string path, int index, int cp)
        {
            lock (_gate)
            {
                var f = Face(path, index);
                uint g = FT.FT_Get_Char_Index(f, (UIntPtr)(uint)cp);
                if (g == 0 || FT.FT_Load_Glyph(f, g, FT_LOAD.FT_LOAD_NO_SCALE) != FT_Error.FT_Err_Ok) return null;
                double u = f->units_per_EM; var m = f->glyph->metrics;
                double x = (long)m.horiBearingX / u, top = (long)m.horiBearingY / u, w = (long)m.width / u, h = (long)m.height / u;
                return w <= 0 || h <= 0 ? null : new Spacing.GBox(x, x + w, top - h, top, (long)m.horiAdvance / u);
            }
        }

        static int Pixel(long v) => (int)((v + 63) >> 6);

        /// <summary>
        /// 흰 바탕에 검게 그린 흑백 그림. 파이썬 render_word와 같은 캔버스(글자 크기×(글자 수+2), 글자 크기×2+32)에
        /// (16,16)을 윗선 기준으로 그린다. 자르기는 Preprocess가 한다.
        /// </summary>
        public byte[] Render(string path, int index, string text, out int w, out int h, int px = RenderPx)
        {
            lock (_gate)
            {
                var f = Face(path, index);
                w = px * (text.Length + 2); h = px * 2 + 32;
                var mask = new byte[w * h];
                bool kern = ((long)f->face_flags & (1 << 6)) != 0;   // FT_FACE_FLAG_KERNING
                int baseline = 16 + Pixel((long)f->size->metrics.ascender);
                long pen = 0; uint last = 0;
                var cps = CodePoints(text).ToList();
                // 1) 배치(파이썬 basic layout): 앞 글자 advance에 커닝을 더한다
                var idx = new uint[cps.Count]; var adv = new long[cps.Count];
                for (int i = 0; i < cps.Count; i++)
                {
                    idx[i] = FT.FT_Get_Char_Index(f, (UIntPtr)(uint)cps[i]);
                    if (kern && last != 0 && idx[i] != 0)
                    {
                        FT_Vector_ d;
                        if (FT.FT_Get_Kerning(f, last, idx[i], FT_Kerning_Mode_.FT_KERNING_DEFAULT, &d) == FT_Error.FT_Err_Ok)
                            adv[i - 1] += Pixel((long)d.x);
                    }
                    Ck(FT.FT_Load_Glyph(f, idx[i], FT_LOAD.FT_LOAD_DEFAULT));
                    adv[i] = (long)f->glyph->metrics.horiAdvance;
                    last = idx[i];
                }
                // 2) 그리기: 글리프마다 회색조로 그려 큰 값을 남긴다
                for (int i = 0; i < cps.Count; i++)
                {
                    Ck(FT.FT_Load_Glyph(f, idx[i], FT_LOAD.FT_LOAD_DEFAULT));
                    var slot = f->glyph;
                    if (slot->format != FT_Glyph_Format_.FT_GLYPH_FORMAT_BITMAP) Ck(FT.FT_Render_Glyph(slot, FT_Render_Mode_.FT_RENDER_MODE_NORMAL));
                    var bm = slot->bitmap;
                    int ox = 16 + Pixel(pen) + slot->bitmap_left, oy = baseline - slot->bitmap_top;
                    for (int y = 0; y < bm.rows; y++)
                    {
                        int ty = oy + y; if (ty < 0 || ty >= h) continue;
                        byte* row = bm.buffer + y * bm.pitch;
                        for (int x = 0; x < bm.width; x++)
                        {
                            int tx = ox + x; if (tx < 0 || tx >= w) continue;
                            byte v = bm.pixel_mode == FT_Pixel_Mode_.FT_PIXEL_MODE_MONO ? ((row[x >> 3] & (0x80 >> (x & 7))) != 0 ? (byte)255 : (byte)0) : row[x];
                            ref byte t = ref mask[ty * w + tx];
                            if (t < v) t = v;
                        }
                    }
                    pen += adv[i];
                }
                for (int i = 0; i < mask.Length; i++) mask[i] = (byte)(255 - mask[i]);
                return mask;
            }
        }

        public void Dispose()
        {
            lock (_gate)
            {
                foreach (var p in _faces.Values) FT.FT_Done_Face((FT_FaceRec_*)p);
                _faces.Clear();
                if (_lib != null) { FT.FT_Done_FreeType(_lib); _lib = null; }
            }
        }
    }

    /// <summary>글꼴에 글자가 다 있는 낱말만 그려 결과 목록을 돌려준다.</summary>
    public static List<Result?> EmbedText(Engine eng, Renderer rd, string path, int index, IEnumerable<string> words)
    {
        var list = new List<Result?>();
        foreach (var wd in words)
        {
            if (!rd.HasChars(path, index, wd)) continue;
            var g = rd.Render(path, index, wd, out int w, out int h);
            list.Add(eng.Embed(Preprocess(g, w, h)));
        }
        return list;
    }

    // ------------------------------------------------------------ 후보 색인 (규격 3.4)
    public static string FileSha256(string path)
    {
        using var s = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(s)).ToLowerInvariant();
    }

    /// <summary>문자별 기준 낱말(fontmatch-words.json).</summary>
    public static Dictionary<string, List<string>> LoadWords(string path) => ParseWords(File.ReadAllText(path));

    /// <summary>실행 파일 안에 넣어 둔 공통 기준 낱말.</summary>
    public static Dictionary<string, List<string>> BuiltinWords()
    {
        using var s = typeof(FontDna).Assembly.GetManifestResourceStream("FontDnaWords.json") ?? throw new InvalidOperationException("기준 낱말이 실행 파일에 없음");
        using var r = new StreamReader(s);
        return ParseWords(r.ReadToEnd());
    }

    static Dictionary<string, List<string>> ParseWords(string json)
    {
        var j = JsonNode.Parse(json)!.AsObject();
        return Scripts.ToDictionary(s => s, s => j[s]!.AsArray().Select(x => (string)x!).ToList());
    }

    /// <summary>파이썬 json.dumps(..., ensure_ascii=False, sort_keys=True)와 같은 글을 만들어 지문을 낸다.</summary>
    public static string WordsSha256(Dictionary<string, List<string>> words)
    {
        var sb = new StringBuilder("{");
        bool first = true;
        foreach (var k in Scripts.OrderBy(x => x, StringComparer.Ordinal))
        {
            if (!first) sb.Append(", "); first = false;
            sb.Append('"').Append(k).Append("\": [");
            sb.Append(string.Join(", ", words[k].Select(PyStr)));
            sb.Append(']');
        }
        sb.Append('}');
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString()))).ToLowerInvariant();
    }

    static string PyStr(string s)
    {
        var sb = new StringBuilder("\"");
        foreach (var c in s)
        {
            if (c == '"') sb.Append("\\\""); else if (c == '\\') sb.Append("\\\\");
            else if (c == '\n') sb.Append("\\n"); else if (c == '\r') sb.Append("\\r"); else if (c == '\t') sb.Append("\\t");
            else if (c == '\b') sb.Append("\\b"); else if (c == '\f') sb.Append("\\f");
            else if (c < 0x20) sb.Append($"\\u{(int)c:x4}"); else sb.Append(c);
        }
        return sb.Append('"').ToString();
    }

    /// <summary>후보 글꼴 하나(색인 만들 때 넘기는 것).</summary>
    public sealed record FaceIn(string File, int Index, string Family, string Style, int? Weight, int? Instance = null);

    /// <summary>FreeType에 넘길 번호: 가변 글꼴의 이름 붙은 굵기(1부터)는 위 16비트, 모음 파일 안 번호는 아래 16비트.</summary>
    public static int FtIndex(int index, int? instance) => ((instance ?? 0) << 16) | index;

    /// <summary>색인의 한 문자 기준값.</summary>
    public sealed class Ref { public double[] Emb = Array.Empty<double>(); public double[] Cat = Array.Empty<double>(); public double Bold, Italic; public int N; }

    public sealed class IndexFace
    {
        public string File = "", Sha256 = "", Family = "", Style = "";
        public int Index; public int? Weight, Instance;
        public Dictionary<string, Ref?> Scripts = new();
    }

    public sealed class Index
    {
        public string Spec = FontDna.Spec, ModelSha256 = "", WordsSha256 = "";
        public List<IndexFace> Faces = new();

        public string ToJson()
        {
            var faces = new JsonArray();
            foreach (var f in Faces)
            {
                var sc = new JsonObject();
                foreach (var s in FontDna.Scripts)
                {
                    f.Scripts.TryGetValue(s, out var r);
                    sc[s] = r == null ? null : new JsonObject
                    {
                        ["emb"] = B64(r.Emb), ["cat"] = new JsonArray(r.Cat.Select(x => (JsonNode)Math.Round(x, 5)).ToArray()),
                        ["bold"] = Math.Round(r.Bold, 5), ["italic"] = Math.Round(r.Italic, 5), ["n"] = r.N
                    };
                }
                faces.Add(new JsonObject
                {
                    ["file"] = f.File, ["index"] = f.Index, ["instance"] = f.Instance, ["sha256"] = f.Sha256,
                    ["family"] = f.Family, ["style"] = f.Style, ["weight"] = f.Weight, ["scripts"] = sc
                });
            }
            var o = new JsonObject { ["spec"] = Spec, ["model_sha256"] = ModelSha256, ["words_sha256"] = WordsSha256, ["faces"] = faces };
            return o.ToJsonString(new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        }

        public static Index FromJson(string text)
        {
            var o = JsonNode.Parse(text)!.AsObject();
            var idx = new Index { Spec = (string?)o["spec"] ?? "", ModelSha256 = (string?)o["model_sha256"] ?? "", WordsSha256 = (string?)o["words_sha256"] ?? "" };
            foreach (var fn in o["faces"]!.AsArray())
            {
                var f = new IndexFace
                {
                    File = (string)fn!["file"]!, Index = (int)fn["index"]!, Sha256 = (string?)fn["sha256"] ?? "",
                    Family = (string?)fn["family"] ?? "", Style = (string?)fn["style"] ?? "", Weight = (int?)fn["weight"],
                    Instance = fn["instance"] is JsonValue iv && iv.TryGetValue<int>(out var inst) ? inst : null
                };
                var sc = fn["scripts"]?.AsObject();
                foreach (var s in FontDna.Scripts)
                {
                    var r = sc?[s];
                    f.Scripts[s] = r == null ? null : new Ref
                    {
                        Emb = UnB64((string)r["emb"]!), Cat = r["cat"]!.AsArray().Select(x => (double)x!).ToArray(),
                        Bold = (double)r["bold"]!, Italic = (double)r["italic"]!, N = (int)r["n"]!
                    };
                }
                idx.Faces.Add(f);
            }
            return idx;
        }
    }

    static string B64(double[] v)
    {
        var b = new byte[v.Length * 4];
        for (int i = 0; i < v.Length; i++) BitConverter.TryWriteBytes(b.AsSpan(i * 4), (float)v[i]);
        return Convert.ToBase64String(b);
    }

    static double[] UnB64(string s)
    {
        var b = Convert.FromBase64String(s);
        var v = new double[b.Length / 4];
        for (int i = 0; i < v.Length; i++) v[i] = BitConverter.ToSingle(b, i * 4);
        return v;
    }

    /// <summary>
    /// 후보 색인을 만든다. 같은 판(규격·모델·기준 낱말)의 예전 색인이 있으면 file+index+sha256이 같은 후보는 다시 재지 않는다.
    /// file은 baseDir 안이면 상대 경로, 밖이면 절대 경로로 적는다.
    /// </summary>
    public static Index BuildIndex(Engine eng, Renderer rd, IList<FaceIn> faces, string baseDir, Dictionary<string, List<string>> words,
        string? outPath = null, Action<string>? say = null, CancellationToken ct = default)
    {
        var idx = new Index { ModelSha256 = eng.ModelSha256, WordsSha256 = WordsSha256(words) };
        var old = new Dictionary<(string, int, int, string), IndexFace>();
        if (outPath != null && File.Exists(outPath))
        {
            try
            {
                var prev = Index.FromJson(File.ReadAllText(outPath));
                if (prev.Spec == idx.Spec && prev.ModelSha256 == idx.ModelSha256 && prev.WordsSha256 == idx.WordsSha256)
                    foreach (var f in prev.Faces) old[(f.File, f.Index, f.Instance ?? 0, f.Sha256)] = f;
            }
            catch { old.Clear(); }
        }
        var baseFull = Path.GetFullPath(baseDir).TrimEnd('\\') + "\\";
        for (int i = 0; i < faces.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var fi = faces[i];
            var full = Path.IsPathRooted(fi.File) ? fi.File : Path.Combine(baseDir, fi.File);
            var rel = Path.GetFullPath(full).StartsWith(baseFull, StringComparison.OrdinalIgnoreCase) ? Path.GetFullPath(full)[baseFull.Length..] : full;
            var sha = FileSha256(full);
            if (old.TryGetValue((rel, fi.Index, fi.Instance ?? 0, sha), out var keep))
            {
                keep.Family = fi.Family; keep.Style = fi.Style; keep.Weight = fi.Weight;   // 이름은 지금 목록을 따른다
                idx.Faces.Add(keep); continue;
            }
            var e = new IndexFace { File = rel, Index = fi.Index, Instance = fi.Instance, Sha256 = sha, Family = fi.Family, Style = fi.Style, Weight = fi.Weight };
            foreach (var sc in Scripts)
            {
                Result? m;
                try { m = Mean(EmbedText(eng, rd, full, FtIndex(fi.Index, fi.Instance), words[sc])); }
                catch (Exception ex) { say?.Invoke($"건너뜀 {rel}: {ex.Message}"); m = null; }
                e.Scripts[sc] = m == null || m.N < MinWords ? null : new Ref { Emb = m.Emb, Cat = m.Cat, Bold = m.Bold, Italic = m.Italic, N = m.N };
            }
            idx.Faces.Add(e);
            if ((i + 1) % 20 == 0) say?.Invoke($"색인 {i + 1}/{faces.Count}");
        }
        if (outPath != null) File.WriteAllText(outPath, idx.ToJson());
        return idx;
    }

    // ------------------------------------------------------------ 비교 (규격 3.5, 결과 3.6)
    public sealed class Candidate
    {
        public string Family = "", Style = "", File = ""; public int Index; public int? Weight, Instance;
        public bool SameScript; public double? Cos, CosWords; public double CatAgree, BoldDiff, Score;
    }

    public sealed class RankResult
    {
        public string Group = ""; public string? Script; public int Words;
        public Result? Source; public List<Candidate> Candidates = new();
    }

    /// <summary>
    /// 원문 묶음(낱말 결과 목록)을 후보 색인과 비교한다. 같은 문자 기준값이 있으면 score = wCos·cos + wCat·cat_agree,
    /// 없으면 same_script=false, score = wCat·cat_agree − 0.5·bold_diff(뒤로 감). sourceWords를 주면 같은 낱말 비교(cos_words)도 계산한다.
    /// </summary>
    public static RankResult Rank(IEnumerable<Result?> wordResults, string script, Index idx, string group = "", int top = 10,
        string? baseDir = null, Engine? eng = null, Renderer? rd = null, IList<string>? sourceWords = null, double wCos = 0.7, double wCat = 0.3)
    {
        var src = Mean(wordResults);
        var res = new RankResult { Group = group, Script = script };
        if (src == null) return res;
        res.Words = src.N; res.Source = src;
        var cands = new List<Candidate>();
        foreach (var e in idx.Faces)
        {
            e.Scripts.TryGetValue(script, out var rf);
            var catRef = rf ?? Scripts.Select(s => e.Scripts.GetValueOrDefault(s)).FirstOrDefault(v => v != null);
            if (catRef == null) continue;
            double catAgree = Dot(src.Cat, catRef.Cat), boldDiff = Math.Abs(src.Bold - catRef.Bold);
            var c = new Candidate
            {
                Family = e.Family, Style = e.Style, Weight = e.Weight, File = e.File, Index = e.Index, Instance = e.Instance, SameScript = rf != null,
                CatAgree = Math.Round(catAgree, 4), BoldDiff = Math.Round(boldDiff, 4)
            };
            if (rf != null) { c.Cos = Math.Round(Dot(src.Emb, rf.Emb), 4); c.Score = Math.Round(wCos * c.Cos.Value + wCat * catAgree, 4); }
            else c.Score = Math.Round(wCat * catAgree - 0.5 * boldDiff, 4);
            cands.Add(c);
        }
        res.Candidates = cands.OrderBy(c => !c.SameScript).ThenByDescending(c => c.Score).Take(top).ToList();
        if (sourceWords != null && eng != null && rd != null && baseDir != null)
            foreach (var c in res.Candidates)
            {
                var p = Path.IsPathRooted(c.File) ? c.File : Path.Combine(baseDir, c.File);
                var m = Mean(EmbedText(eng, rd, p, FtIndex(c.Index, c.Instance), sourceWords));
                if (m != null) c.CosWords = Math.Round(Dot(src.Emb, m.Emb), 4);
            }
        return res;
    }

    // ------------------------------------------------------------ Koharu Manager: 설치 글꼴 후보
    /// <summary>
    /// 이 PC의 설치 글꼴 가운데 한글이 있는 것(결과를 한국어로 찍으므로). 이름·굵기는 DirectWrite가 보는 것(Koharu에 넘길 값).
    /// 가변 글꼴은 이름 붙은 굵기를 FreeType 굵기 번호(instance)로 맞춘다. 같은 파일·번호·굵기는 한 번만.
    /// </summary>
    public static List<FaceIn> SystemCandidates(Renderer rd, bool update = false)
    {
        var list = new List<FaceIn>();
        var seen = new HashSet<(string, int, int)>();
        foreach (var f in DWriteFonts.All(update))
        {
            if (f.Family.StartsWith('@') || !File.Exists(f.File)) continue;
            try
            {
                if (!rd.HasChars(f.File, f.Index, "가나다한글")) continue;
                int? inst = null;
                var named = rd.NamedInstances(f.File, f.Index);
                if (named.Count > 0)
                {
                    string Key(string s) => new string(s.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
                    var hit = named.FirstOrDefault(n => Key(n.Style) == Key(f.FaceName));
                    if (hit.No > 0) inst = hit.No;
                }
                if (!seen.Add((f.File.ToLowerInvariant(), f.Index, inst ?? (named.Count > 0 ? -f.Weight : 0)))) continue;
                list.Add(new FaceIn(f.File, f.Index, f.Family, f.FaceName, f.Weight, inst));
            }
            catch { /* 읽을 수 없는 글꼴은 뺀다 */ }
        }
        return list;
    }

    /// <summary>한글 기준값이 있는 후보만 남긴 색인(결과를 한국어로 찍을 수 있는 글꼴).</summary>
    public static Index HangulOnly(Index idx) => new()
    {
        Spec = idx.Spec, ModelSha256 = idx.ModelSha256, WordsSha256 = idx.WordsSha256,
        Faces = idx.Faces.Where(f => f.Scripts.GetValueOrDefault("hangul") != null).ToList()
    };

    // ------------------------------------------------------------ Koharu Manager: 원문 블록 → 낱말 그림
    /// <summary>그림 파일(JPEG·PNG 등)을 흑백으로 읽는다(Pillow L 변환과 같은 비중).</summary>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public static (byte[] Px, int W, int H) LoadGray(string path)
    {
        using var src = new System.Drawing.Bitmap(path);
        using var bmp = new System.Drawing.Bitmap(src.Width, src.Height, System.Drawing.Imaging.PixelFormat.Format24bppRgb);
        using (var g = System.Drawing.Graphics.FromImage(bmp)) g.DrawImage(src, 0, 0, src.Width, src.Height);
        var rect = new System.Drawing.Rectangle(0, 0, bmp.Width, bmp.Height);
        var data = bmp.LockBits(rect, System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format24bppRgb);
        try
        {
            int w = bmp.Width, h = bmp.Height, stride = data.Stride;
            var row = new byte[stride]; var px = new byte[w * h];
            for (int y = 0; y < h; y++)
            {
                Marshal.Copy(data.Scan0 + y * stride, row, 0, stride);
                for (int x = 0; x < w; x++)
                {
                    int b = row[x * 3], gg = row[x * 3 + 1], r = row[x * 3 + 2];
                    px[y * w + x] = (byte)((r * 19595 + gg * 38470 + b * 7471 + 0x8000) >> 16);
                }
            }
            return (px, w, h);
        }
        finally { bmp.UnlockBits(data); }
    }

    /// <summary>낱말 그림 하나(흰 바탕·검은 글자).</summary>
    public sealed record Strip(byte[] Px, int W, int H);

    static List<(int A, int B)> Runs(int[] prof, int from, int to)
    {
        var r = new List<(int, int)>(); int s = -1;
        for (int i = from; i < to; i++)
        {
            if (prof[i] > 0) { if (s < 0) s = i; }
            else if (s >= 0) { r.Add((s, i)); s = -1; }
        }
        if (s >= 0) r.Add((s, to));
        return r;
    }

    static List<(int A, int B)> Merge(List<(int A, int B)> runs, int maxGap)
    {
        var o = new List<(int A, int B)>();
        foreach (var r in runs)
            if (o.Count > 0 && r.A - o[^1].B <= maxGap) o[^1] = (o[^1].A, r.B); else o.Add(r);
        return o;
    }

    /// <summary>
    /// 원문 블록 그림(흑백, 블록 상자로 자른 것)을 FontDNA에 넣을 가로 낱말 그림들로 바꾼다.
    /// 세로쓰기: 세로줄을 찾고(가는 루비 줄은 뺌) 줄마다 글자 칸으로 나눠, 칸을 가로로 늘어놓은 뒤 5칸씩 끊는다.
    /// 가로 일본어도 같은 방식, 로마자는 글줄에서 낱말 사이 빈칸으로 끊는다. glyphs: 찾은 글자 칸(로마자는 낱말 글자 폭 합으로 어림) 수.
    /// </summary>
    public static List<Strip> SourceStrips(byte[] gray, int w, int h, bool vertical, bool latin, out int glyphs, List<List<(int M0, int M1, int S0, int S1)>>? lineCells = null)
    {
        glyphs = 0;
        var outp = new List<Strip>();
        if (w < 4 || h < 4) return outp;
        double bs = 0; int bn = 0;
        for (int x = 0; x < w; x++) { bs += gray[x] + gray[(h - 1) * w + x]; bn += 2; }
        for (int y = 0; y < h; y++) { bs += gray[y * w] + gray[y * w + w - 1]; bn += 2; }
        var a = bs / bn < 128 ? gray.Select(v => (byte)(255 - v)).ToArray() : gray;
        bool IsInk(int x, int y) => a[y * w + x] < Ink;
        // 가로쓰기는 그림을 돌려 세로쓰기와 같은 방식으로 본다: 줄(main) 방향과 글자 방향(along)
        int mainN = vertical ? w : h, alongN = vertical ? h : w;
        bool At(int m, int s) => vertical ? IsInk(m, s) : IsInk(s, m);
        var mprof = new int[mainN];
        for (int m = 0; m < mainN; m++) for (int s = 0; s < alongN; s++) if (At(m, s)) mprof[m]++;
        // 줄 사이 틈: 잡티·말풍선 선이 틈을 메우지 않도록 가장 진한 줄의 3% 이하는 빈 것으로 본다
        int thr = Math.Max(0, (int)(mprof.Max() * 0.03));
        for (int m = 0; m < mainN; m++) if (mprof[m] <= thr) mprof[m] = 0;
        var lines = Runs(mprof, 0, mainN);
        if (lines.Count == 0) return outp;
        int maxW = lines.Max(r => r.B - r.A);
        lines = Merge(lines, Math.Max(1, (int)(maxW * 0.12))).Where(r => r.B - r.A >= maxW * 0.55).ToList();
        if (lines.Count == 0) return outp;
        int em = lines.Max(r => r.B - r.A);
        var cells = new List<(int M0, int M1, int S0, int S1)>();   // 글자 칸(줄 방향 범위, 글자 방향 범위)
        var words = new List<List<(int M0, int M1, int S0, int S1)>>();
        foreach (var ln in lines)
        {
            var sprof = new int[alongN];
            for (int s = 0; s < alongN; s++) for (int m = ln.A; m < ln.B; m++) if (At(m, s)) sprof[s]++;
            var runs = Runs(sprof, 0, alongN);
            if (latin)
            {
                // 로마자: 글자 사이 작은 틈은 잇고, 낱말 사이 큰 틈(글줄 높이의 0.3배 넘음)에서 끊는다
                foreach (var wd in Merge(runs, Math.Max(1, (int)(em * 0.3))))
                    if (wd.B - wd.A >= em * 0.5) { words.Add(new() { (ln.A, ln.B, wd.A, wd.B) }); glyphs += Math.Max(1, (int)Math.Round((wd.B - wd.A) / (em * 0.6))); }
                continue;
            }
            int lineW = ln.B - ln.A, first = cells.Count;
            for (int i = 0; i < runs.Count;)
            {
                int st = runs[i].A, en = runs[i].B, j = i + 1;
                while (j < runs.Count && runs[j].B - st <= lineW * 1.15) { en = runs[j].B; j++; }
                // 맞붙은 글자(틈 없이 긴 덩어리)는 같은 길이로 나눈다
                int parts = en - st > lineW * 1.6 ? (int)Math.Round((en - st) / (double)lineW) : 1;
                for (int p = 0; p < parts; p++)
                {
                    int s0 = st + (en - st) * p / parts, s1 = st + (en - st) * (p + 1) / parts;
                    // 칸 안 잉크 상자
                    int m0 = int.MaxValue, m1 = -1, t0 = int.MaxValue, t1 = -1;
                    for (int s = s0; s < s1; s++) for (int m = ln.A; m < ln.B; m++)
                            if (At(m, s)) { if (m < m0) m0 = m; if (m > m1) m1 = m; if (s < t0) t0 = s; if (s > t1) t1 = s; }
                    if (m1 >= 0) cells.Add((m0, m1 + 1, t0, t1 + 1));
                }
                i = j;
            }
            lineCells?.Add(cells.Skip(first).ToList());   // 장평·자간 재기(Spacing)가 줄마다 칸을 쓴다
        }
        if (!latin)
        {
            glyphs = cells.Count;
            for (int i = 0; i < cells.Count; i += 5) words.Add(cells.Skip(i).Take(5).ToList());
            if (words.Count > 1 && words[^1].Count < 3) { words[^2].AddRange(words[^1]); words.RemoveAt(words.Count - 1); }
        }
        foreach (var wd in words)
        {
            if (latin)
            {
                // 글줄 조각을 그대로(가로쓰기 그림에서 자름)
                var (m0, m1, s0, s1) = wd[0];
                int x0 = vertical ? m0 : s0, x1 = vertical ? m1 : s1, y0 = vertical ? s0 : m0, y1 = vertical ? s1 : m1;
                x0 = Math.Max(0, x0 - 2); y0 = Math.Max(0, y0 - 2); x1 = Math.Min(w, x1 + 2); y1 = Math.Min(h, y1 + 2);
                int sw = x1 - x0, sh = y1 - y0; var px = new byte[sw * sh];
                for (int y = 0; y < sh; y++) Buffer.BlockCopy(a, (y0 + y) * w + x0, px, y * sw, sw);
                outp.Add(new Strip(px, sw, sh));
                continue;
            }
            // 일본어: 칸마다 글자를 전각 칸(em) 가운데에 놓아 가로로 늘어놓는다(가로로 그린 글꼴과 같은 꼴)
            int cellW = (int)Math.Round(em * 1.08), pad = em / 4, H2 = cellW + 2 * pad;
            int W2 = wd.Sum(c => Math.Max(cellW, (vertical ? c.M1 - c.M0 : c.S1 - c.S0) + 2)) + 2 * pad;
            var img = new byte[W2 * H2]; Array.Fill(img, (byte)255);
            int cx = pad;
            foreach (var (m0, m1, s0, s1) in wd)
            {
                // 칸 그림: 가로 = 줄 방향(세로쓰기에선 x), 세로 = 글자 방향(세로쓰기에선 y)
                int gw = vertical ? m1 - m0 : s1 - s0, gh = vertical ? s1 - s0 : m1 - m0;
                int slot = Math.Max(cellW, gw + 2);
                int ox = cx + (slot - gw) / 2, oy = pad + (cellW - gh) / 2;
                for (int y = 0; y < gh; y++)
                    for (int x = 0; x < gw; x++)
                    {
                        int sx = vertical ? m0 + x : s0 + x, sy = vertical ? s0 + y : m0 + y;
                        int tx = ox + x, ty = oy + y;
                        if (tx < 0 || ty < 0 || tx >= W2 || ty >= H2) continue;
                        byte v = a[sy * w + sx];
                        if (v < img[ty * W2 + tx]) img[ty * W2 + tx] = v;
                    }
                cx += slot;
            }
            outp.Add(new Strip(img, W2, H2));
        }
        return outp;
    }

    /// <summary>원문 글에서 글자 칸이 될 글자 수(빈칸 뺌).</summary>
    public static int ExpectedGlyphs(string text) => text.Count(c => !char.IsWhiteSpace(c));

    /// <summary>
    /// 블록 하나를 판단할 원문 결과: 낱말 그림마다 특징값을 내 평균한다. 글자 칸이 minGlyphs보다 적거나,
    /// 일본어인데 찾은 칸 수가 원문 글자 수와 크게 어긋나면(망점 바탕·테두리 글자처럼 나누기에 실패한 것) null.
    /// </summary>
    public static Result? BlockResult(Engine eng, byte[] page, int pw, int ph, double bx, double by, double bw, double bh, string text, int minGlyphs, out int glyphs, out bool vertical)
    {
        var script = ScriptOf(text);
        bool latin = script == "latin";
        int x0 = Math.Clamp((int)Math.Floor(bx) - 2, 0, pw), y0 = Math.Clamp((int)Math.Floor(by) - 2, 0, ph);
        int x1 = Math.Clamp((int)Math.Ceiling(bx + bw) + 2, 0, pw), y1 = Math.Clamp((int)Math.Ceiling(by + bh) + 2, 0, ph);
        vertical = !latin && (y1 - y0) >= (x1 - x0) * 0.8;
        glyphs = 0;
        int cw = x1 - x0, ch = y1 - y0;
        if (cw < 6 || ch < 6) return null;
        var crop = new byte[cw * ch];
        for (int y = 0; y < ch; y++) Buffer.BlockCopy(page, (y0 + y) * pw + x0, crop, y * cw, cw);
        var strips = SourceStrips(crop, cw, ch, vertical, latin, out glyphs);
        if (glyphs < minGlyphs) return null;
        int expect = ExpectedGlyphs(text);
        if (!latin && expect > 0 && (glyphs < expect * 0.6 || glyphs > expect * 1.6 + 2)) return null;
        return Mean(strips.Select(s => eng.Embed(Preprocess(s.Px, s.W, s.H))));
    }

    // ------------------------------------------------------------ Koharu Manager: 화 단위로 모아 정하기
    /// <summary>판단할 블록 하나: 묶음(말풍선 글 / 그 밖), 글자 칸 수, 후보 전부의 점수.</summary>
    public sealed record BlockScores(string Id, string Group, int Glyphs, List<Candidate> Cands, double[]? Src = null);

    /// <summary>
    /// 블록마다 글꼴을 정한다. 묶음마다 대표 글꼴(글자 칸 수로 무게를 준 점수 합이 가장 큰 후보)을 정하고,
    /// 블록 자신의 1위가 대표 글꼴보다 margin 넘게 높고 글자 칸이 minOwn 이상일 때만 그 블록의 1위를 쓴다.
    /// 돌려주는 값: 블록 ID → 고른 후보. 대표 글꼴: 묶음 → 후보.
    /// </summary>
    public static (Dictionary<string, Candidate> Pick, Dictionary<string, Candidate> Lead) Decide(IList<BlockScores> blocks, double margin = 0.04, int minOwn = 8, double sameStyle = 0)
    {
        static string Key(Candidate c) => $"{c.File}|{c.Index}|{c.Instance}";
        var pick = new Dictionary<string, Candidate>();
        var lead = new Dictionary<string, Candidate>();
        var groups = sameStyle > 0 ? Cluster(blocks.Where(b => b.Cands.Count > 0 && b.Src != null).ToList(), sameStyle)
            : blocks.Where(b => b.Cands.Count > 0).GroupBy(b => b.Group).Select(g => (g.Key, g.ToList())).ToList();
        foreach (var (gkey, glist) in groups)
        {
            var g = glist;
            var sum = new Dictionary<string, (Candidate C, double S)>();
            foreach (var b in g)
                foreach (var c in b.Cands)
                {
                    var k = Key(c);
                    sum[k] = (sum.TryGetValue(k, out var v) ? v.C : c, (sum.TryGetValue(k, out var v2) ? v2.S : 0) + c.Score * b.Glyphs);
                }
            // 같은 점수(가나·한자가 같은 고정폭 "Che" 글꼴 등)는 이름이 짧은 쪽
            var best = sum.Values.OrderByDescending(v => Math.Round(v.S, 6)).ThenBy(v => v.C.Family.Length).First().C;
            lead[gkey] = best;
            foreach (var b in g)
            {
                var own = b.Cands[0];
                var mine = b.Cands.FirstOrDefault(c => Key(c) == Key(best));
                bool keepOwn = sameStyle <= 0 && b.Glyphs >= minOwn && (mine == null || own.Score - mine.Score > margin);
                pick[b.Id] = keepOwn ? own : best;
            }
        }
        return (pick, lead);
    }

    /// <summary>
    /// 원문 모양이 비슷한 블록끼리 묶는다(같은 화 안 같은 글꼴로 보이는 블록). 글자 칸이 많은 블록부터 차례로,
    /// 묶음 중심과의 cos가 sameStyle 이상이면 그 묶음에 넣고 아니면 새 묶음. 글자 칸 8개 미만 블록만 든 묶음은 가장 가까운 큰 묶음에 합친다.
    /// </summary>
    static List<(string Key, List<BlockScores> List)> Cluster(List<BlockScores> blocks, double sameStyle)
    {
        var cl = new List<(double[] Sum, List<BlockScores> L)>();
        foreach (var b in blocks.OrderByDescending(b => b.Glyphs))
        {
            int bi = -1; double bc = -1;
            for (int i = 0; i < cl.Count; i++) { double c = Dot(Unit(cl[i].Sum), b.Src!); if (c > bc) { bc = c; bi = i; } }
            if (bi >= 0 && bc >= sameStyle) { for (int k = 0; k < b.Src!.Length; k++) cl[bi].Sum[k] += b.Src[k] * b.Glyphs; cl[bi].L.Add(b); }
            else cl.Add((b.Src!.Select(v => v * b.Glyphs).ToArray(), new List<BlockScores> { b }));
        }
        var big = cl.Where(c => c.L.Sum(b => b.Glyphs) >= 8).ToList();
        if (big.Count == 0) big = cl.Take(1).ToList();
        foreach (var c in cl.Except(big).ToList())
            foreach (var b in c.L)
            {
                var near = big.OrderByDescending(x => Dot(Unit(x.Sum), b.Src!)).First();
                near.L.Add(b);
            }
        return big.Select((c, i) => ($"style{i + 1}", c.L)).ToList();
    }

    // ------------------------------------------------------------ 일치 시험 (규격 5절 1번)
    public static readonly (string File, int Index)[] GoldenFonts = { (@"C:\Windows\Fonts\YuGothR.ttc", 0), (@"C:\Windows\Fonts\batang.ttc", 0), (@"C:\Windows\Fonts\malgun.ttf", 0) };
    public static readonly string[] GoldenWords = { "Hello", "Typography", "ありがとう", "東京大学", "안녕하세요" };

    /// <summary>fontmatch-golden.json과 비교: (가장 낮은 cos, 다른 것 목록, 이쪽 값 JSON).</summary>
    public static (double Worst, List<string> Bad, string Mine) Check(Engine eng, Renderer rd, string goldenPath)
    {
        var gold = JsonNode.Parse(File.ReadAllText(goldenPath))!["rows"]!.AsArray();
        var mine = new JsonArray();
        double worst = 1.0; var bad = new List<string>();
        foreach (var g in gold)
        {
            var font = (string)g!["font"]!; int index = (int)g["index"]!; var word = (string)g["word"]!;
            var path = GoldenFonts.First(f => Path.GetFileName(f.File) == font).File;
            if (!rd.HasChars(path, index, word)) { bad.Add($"{font} {word}: 글자 없음"); continue; }
            var px = rd.Render(path, index, word, out int w, out int h);
            var pr = Preprocess(px, w, h)!;
            var r = eng.Embed(pr)!;
            var ge = Unit(g["emb"]!.AsArray().Select(x => (double)x!).ToArray());
            double c = Dot(ge, r.Emb);
            worst = Math.Min(worst, c);
            int gw = (int)g["width"]!;
            if (c < 0.999 || pr.W != gw) bad.Add($"{font} {word}: cos {c:F5}, 너비 {pr.W}/{gw}");
            mine.Add(new JsonObject { ["font"] = font, ["word"] = word, ["width"] = pr.W, ["cos"] = Math.Round(c, 6), ["bold"] = Math.Round(r.Bold, 4), ["gold_bold"] = (double)g["bold"]! });
        }
        return (worst, bad, mine.ToJsonString(new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
    }
}
