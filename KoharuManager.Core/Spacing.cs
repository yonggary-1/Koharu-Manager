namespace KoharuManager.Core;

/// <summary>
/// 원문 조판의 장평·자간 재기. 원문 글자 칸을 OCR 글자와 하나씩 짝지어, 같은 글자를 표준 전각 일본어 글꼴로 그렸을 때와 견준다.
///   장평 = (원문 잉크 폭 ÷ 기준 글자 잉크 폭) ÷ (원문 잉크 높이 ÷ 기준 글자 잉크 높이)
///   자간 = 원문 글자 사이 거리 ÷ 원문 글자 크기 − 1 (붙여 짠 전각이면 0)
/// 번역 글꼴의 가나로 견주지 않는다: 한글 글꼴에는 가나만 좁게 그린 것이 있어(맑은 고딕) 한글까지 넓어진다.
/// 글자 수와 찾은 칸 수가 똑같은 블록만 잰다(어긋나면 다른 글자끼리 견주게 됨).
/// </summary>
public static class Spacing
{
    /// <summary>글자 상자(글자 크기 1 기준, 위가 양수).</summary>
    public readonly record struct GBox(double X0, double X1, double Y0, double Y1, double Adv)
    {
        public double W => X1 - X0; public double H => Y1 - Y0; public double Cx => (X0 + X1) / 2; public double Cy => (Y0 + Y1) / 2;
    }

    /// <summary>원문 글자 하나: 잉크 폭·높이(픽셀)와 기준 글자 상자, 글자 방향 가운데 자리. Line이 −1이면 견주지 않는 글자.</summary>
    public readonly record struct Cell(int Line, double W, double H, double C, GBox G, bool Han = false);
    public sealed record Block(bool Vertical, List<Cell> Cells);

    /// <summary>
    /// 잰 결과. Track: 명목 자간(글꼴마다 전각 칸 안에 글자를 그리는 크기가 달라 −0.05쯤 치우친다, 참고용). Gap: 한자 사이에 보이는 빈틈(글자 크기 1 기준).
    /// Em: 원문 글자 크기(쪽 그림 픽셀). Glyphs 0은 못 잰 것.
    /// </summary>
    public sealed record Fit(double Sx, double Track, double Gap, double Em, int Glyphs, int Blocks);

    /// <summary>기준 글꼴(Windows에 늘 있는 전각 일본어 글꼴 순서).</summary>
    public static readonly (string File, int Index)[] RefFonts =
        { (@"C:\Windows\Fonts\YuGothR.ttc", 0), (@"C:\Windows\Fonts\YuGothM.ttc", 0), (@"C:\Windows\Fonts\msgothic.ttc", 0), (@"C:\Windows\Fonts\batang.ttc", 0) };

    const string SmallKana = "ぁぃぅぇぉっゃゅょゎァィゥェォッャュョヮヵヶ";
    static bool Kana(char c) => c is >= 'ぁ' and <= 'ゖ' or >= 'ァ' and <= 'ヺ';
    static bool Han(char c) => c is >= '一' and <= '鿿' or >= '㐀' and <= '䶿';
    /// <summary>견줄 글자: 가나(작은 가나 뺌)와 한자.</summary>
    static bool Full(char c) => (Kana(c) && !SmallKana.Contains(c)) || Han(c);

    static double Med(IEnumerable<double> v)
    {
        var a = v.Where(x => !double.IsNaN(x)).ToList(); a.Sort(); int n = a.Count;
        return n == 0 ? double.NaN : n % 2 == 1 ? a[n / 2] : (a[n / 2 - 1] + a[n / 2]) / 2;
    }

    /// <summary>블록 상자를 쪽 그림에서 잘라 글자 칸을 기준 글자와 짝짓는다. 못 짝지으면 null.</summary>
    public static Block? Read(byte[] page, int pw, int ph, double bx, double by, double bw, double bh, string text, Func<char, GBox?> box)
    {
        var chars = text.Where(c => !char.IsWhiteSpace(c)).ToArray();
        if (chars.Length < 3 || FontDna.ScriptOf(text) == "latin") return null;
        int x0 = Math.Clamp((int)Math.Floor(bx) - 2, 0, pw), y0 = Math.Clamp((int)Math.Floor(by) - 2, 0, ph);
        int x1 = Math.Clamp((int)Math.Ceiling(bx + bw) + 2, 0, pw), y1 = Math.Clamp((int)Math.Ceiling(by + bh) + 2, 0, ph);
        int cw = x1 - x0, ch = y1 - y0;
        if (cw < 6 || ch < 6) return null;
        bool vertical = ch >= cw * 0.8;
        var crop = new byte[cw * ch];
        for (int y = 0; y < ch; y++) Buffer.BlockCopy(page, (y0 + y) * pw + x0, crop, y * cw, cw);
        var lines = new List<List<(int M0, int M1, int S0, int S1)>>();
        FontDna.SourceStrips(crop, cw, ch, vertical, false, out int n, lines);
        if (n != chars.Length) return null;
        if (vertical) lines.Reverse();   // 세로쓰기는 오른쪽 줄부터 읽는다
        // 테두리가 어두운 상자(어두운 바탕 흰 글자)는 SourceStrips처럼 뒤집어 본다
        double bs = 0; int bn = 0;
        for (int x = 0; x < cw; x++) { bs += crop[x] + crop[(ch - 1) * cw + x]; bn += 2; }
        for (int y = 0; y < ch; y++) { bs += crop[y * cw] + crop[y * cw + cw - 1]; bn += 2; }
        bool inv = bs / bn < 128;
        double Dark(int x, int y) => x < 0 || y < 0 || x >= cw || y >= ch ? 0 : (inv ? crop[y * cw + x] : 255 - crop[y * cw + x]) / 255.0;
        // 잉크 끝을 픽셀보다 잘게: 끝 줄의 가장 진한 값이 절반을 지나는 자리. 흑백으로 끊어 재면 번진 테두리만큼 글자가 커진다.
        (double A, double B) Edge(int a0, int a1, int b0, int b1, bool alongX)
        {
            double D(int a) { double m = 0; for (int b = b0; b < b1; b++) m = Math.Max(m, alongX ? Dark(a, b) : Dark(b, a)); return m; }
            double Cross(int from, int step)
            {
                double prev = D(from - step);
                for (int a = from; a >= a0 - 1 && a <= a1; a += step)
                {
                    double v = D(a);
                    if (v >= 0.5) return a + 0.5 - step * (v > prev && prev < 0.5 ? (v - 0.5) / (v - prev) : 0.5);
                    prev = v;
                }
                return double.NaN;
            }
            return (Cross(a0 - 1, 1), Cross(a1, -1));
        }
        var cells = new List<Cell>();
        int i = 0;
        for (int l = 0; l < lines.Count; l++)
            foreach (var (m0, m1, s0, s1) in lines[l])
            {
                char c = chars[i++];
                if (!Full(c) || box(c) is not { } g) { cells.Add(new Cell(-1, 0, 0, 0, default)); continue; }
                var (xa, xb) = vertical ? Edge(m0, m1, s0, s1, true) : Edge(s0, s1, m0, m1, true);
                var (ya, yb) = vertical ? Edge(s0, s1, m0, m1, false) : Edge(m0, m1, s0, s1, false);
                if (double.IsNaN(xa + xb + ya + yb) || xb <= xa || yb <= ya) { cells.Add(new Cell(-1, 0, 0, 0, default)); continue; }
                cells.Add(new Cell(l, xb - xa, yb - ya, vertical ? (ya + yb) / 2 : (xa + xb) / 2, g, Han(c)));
            }
        return cells.Count(c => c.Line >= 0) >= 3 ? new Block(vertical, cells) : null;
    }

    static (double Ew, double Eh) Size(Block b)
    {
        var big = b.Cells.Where(c => c.Line >= 0 && c.G.W >= 0.5 && c.G.H >= 0.5).ToList();   // 작은 획은 오차가 크게 드러나 뺀다
        return big.Count < 3 ? (double.NaN, double.NaN) : (Med(big.Select(c => c.W / c.G.W)), Med(big.Select(c => c.H / c.G.H)));
    }

    /// <summary>블록들을 모아 장평·자간을 하나로 정한다. 글자가 minGlyphs보다 적으면 null.</summary>
    public static Fit? Solve(IReadOnlyList<Block> blocks, int minGlyphs = 30)
    {
        var sx = new List<double>(); var tr = new List<double>(); var em = new List<double>(); int glyphs = 0, used = 0;
        foreach (var b in blocks)
        {
            var (ew, eh) = Size(b);
            if (double.IsNaN(ew)) continue;
            used++;
            double e = b.Vertical ? eh : ew;
            int n = b.Cells.Count(c => c.Line >= 0); glyphs += n;
            for (int k = 0; k < n; k++) { sx.Add(ew / eh); em.Add(e); }     // 글자 수로 무게를 준 가운데 값
            for (int k = 1; k < b.Cells.Count; k++)
            {
                Cell p = b.Cells[k - 1], q = b.Cells[k];
                if (p.Line < 0 || p.Line != q.Line) continue;
                double rp = b.Vertical ? -p.G.Cy : p.G.Cx, rq = b.Vertical ? -q.G.Cy : q.G.Cx;
                tr.Add((q.C - p.C) / e - (rq - rp) - 1);
            }
        }
        if (glyphs < minGlyphs || tr.Count < minGlyphs / 2) return null;
        double t = Med(tr);
        // 빈틈은 한자로 본다: 가나는 칸 안에 작게 그려 빈틈이 원래 넓어, 가나까지 넣으면 칸을 꽉 채우는 한글이 10% 안팎 벌어진다.
        var han = blocks.SelectMany(b => b.Cells.Where(c => c.Line >= 0 && c.Han && c.G.W >= 0.6 && c.G.H >= 0.6).Select(c => b.Vertical ? c.G.H : c.G.W)).ToList();
        double ink = han.Count >= 5 ? han.Average() : 0.91;
        return new Fit(Med(sx), t, 1 + t - ink, Med(em), glyphs, used);
    }

    // ---- 번역 글꼴에 먹일 값 (MinerU fit_width_spacing.py의 fit과 같은 규칙)
    /// <summary>장평을 바꿔도 되는 범위와, 이보다 작은 차이는 재기 오차로 보고 100%로 두는 폭.</summary>
    public const double MinSx = 0.85, MaxSx = 1.10, SxDead = 0.015, MaxTrack = 0.15;
    const string Hangul = "가각간갈감갑강같개거걸것게겠결경계고곳공과관교구국군그근금기길김까께꼭끝나난날남내너네년녀노누눈느는능니님다단달당대더데도동되된두들때또라람랑래러런럼렇로르른를름리린마만말맞맡매머먹면명모몰못무문물미바반받발방밤버벌별보복본부분불비빠사산살상새생서선설성세소속손수순술스습시식신실싶아안알았앞야약어언얼없에여역연열영예오온올와왜요용우운원위유으은을음응의이인일입있자작잘장재저적전점정제조좀종좋주준중지진집짜찮참찾처천철체초최추출치친카키타터통트특파편포표품피필하학한할함합해했행현형호혼화확회후흐히힘";
    static readonly Dictionary<string, (double Gap, double Tight)?> HangulGap = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>한글 글자 사이 빈틈의 평균과, 글자끼리 닿기 직전의 빈틈(좌우 여백 하위 5% 합). 한글이 모자라면 null.</summary>
    static (double Gap, double Tight)? GapOf(FontDna.Renderer rd, string file, int index)
    {
        lock (HangulGap)
        {
            var key = file + "#" + index;
            if (HangulGap.TryGetValue(key, out var v)) return v;
            var bx = Hangul.Select(c => rd.Box(file, index, c)).Where(b => b != null).Select(b => b!.Value).ToList();
            if (bx.Count < 100) return HangulGap[key] = null;
            double P5(IEnumerable<double> x) { var a = x.OrderBy(z => z).ToList(); return a[(int)(0.05 * (a.Count - 1))]; }
            return HangulGap[key] = (bx.Average(b => b.Adv - b.W), P5(bx.Select(b => b.X0)) + P5(bx.Select(b => b.Adv - b.X1)));
        }
    }

    /// <summary>이 글꼴에 쓸 장평과 자간(글자 크기 1 기준, 쪽에서 보이는 값). 글자끼리 닿기 전까지만 좁힌다. 벌리는 값은 글자가 작아지지 않는 블록만 쓴다(Typeset.Plan).</summary>
    public static (double Sx, double Track) ForFont(Fit? fit, FontDna.Renderer rd, string file, int index)
    {
        if (fit == null || fit.Glyphs == 0 || GapOf(rd, file, index) is not var (gap, tight)) return (1, 0);
        double sx = Math.Round(Math.Clamp(fit.Sx, MinSx, MaxSx), 2);
        if (Math.Abs(fit.Sx - 1) < SxDead) sx = 1;
        double tr = fit.Gap - sx * gap, least = 0.01 - sx * tight;
        if (tr < least) tr = Math.Min(0, least);
        return (sx, Math.Round(Math.Min(tr, MaxTrack), 3));
    }
}
