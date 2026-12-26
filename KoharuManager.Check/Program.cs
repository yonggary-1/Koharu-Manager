// 화면 없이 핵심 처리를 차례로 점검한다. 사용: KoharuManager.Check <settings.json> <단계...>
// 단계: read translate(전부 다시) translate-new(번역 없는 블록만) refresh(원문 다시 읽기) startall find preview zoom apply verify
using KoharuManager.Core;

if (args[0] == "models")
{
    // KoharuManager.Check models <Koharu 폴더>: PC에서 찾은 번역 모델 목록
    var sw0 = System.Diagnostics.Stopwatch.StartNew();
    var (found, sources) = ModelScan.Find(args[1]);
    foreach (var s in sources) Console.WriteLine($"[{s.Program}] {(s.Installed ? "설치됨" : "없음")} {s.Folder}");
    foreach (var m in found) Console.WriteLine($"{m.Name}\t{m.Arch}\t{m.Size / 1e9:F1} GB\t{m.File}");
    Console.WriteLine($"{found.Count}개, {sw0.Elapsed.TotalSeconds:F1}초");
    return;
}

if (args[0] == "fontdna-check")
{
    // KoharuManager.Check fontdna-check <glyphdna.onnx> <fontmatch-golden.json>: 파이썬 참조 구현과 같은 값을 내는지
    using var eng = new FontDna.Engine(args[1]);
    using var rd = new FontDna.Renderer();
    var (worst, bad, mine) = FontDna.Check(eng, rd, args[2]);
    Console.WriteLine($"FreeType {rd.Version()}, 모델 {eng.ModelSha256[..12]}");
    Console.WriteLine(mine);
    Console.WriteLine($"가장 낮은 cos {worst:F5} " + (bad.Count == 0 ? "같음" : "다름"));
    foreach (var b in bad) Console.WriteLine("  " + b);
    return;
}
if (args[0] == "fontdna-list")
{
    // KoharuManager.Check fontdna-list <모델> <fontmatch-words.json> <fonts.json> <색인 출력>: 글꼴 목록 파일로 후보 색인을 만들어 시험
    var swT = System.Diagnostics.Stopwatch.StartNew();
    using var eng = new FontDna.Engine(args[1]);
    using var rd = new FontDna.Renderer();
    var words = FontDna.LoadWords(args[2]);
    var fonts = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(args[3]))!.AsArray()
        .Select(f => new FontDna.FaceIn((string)f!["file"]!, 0, (string)f["family"]!, (string)f["style"]!, null)).ToList();
    var idx = FontDna.BuildIndex(eng, rd, fonts, @"C:\", words, args[4], Console.WriteLine);
    Console.WriteLine($"색인 {idx.Faces.Count}개 {swT.Elapsed.TotalSeconds:F1}초");
    string Fam(string s) => s.ToLowerInvariant().Replace(" cjk", "").Replace(" light", "").Replace(" cb", "");
    var q = new Dictionary<string, string[]>
    {
        ["latin"] = new[] { "Bridge", "silver moon", "Kingdom", "forest path", "Number", "golden key" },
        ["kana"] = new[] { "おやすみ", "古い地図", "テレビ番組", "海へ行こう", "少し待って", "雨が降る" },
    };
    foreach (var (sc, qs) in q)
    {
        int n = 0, ok1 = 0, okf = 0; var wrong = new List<string>();
        foreach (var f in fonts)
        {
            var rs = FontDna.EmbedText(eng, rd, f.File, 0, qs);
            if (rs.Count == 0) continue;
            var c = FontDna.Rank(rs, sc, idx, f.Family, 3, wCos: 1.0, wCat: 0.0).Candidates[0]; n++;
            if (c.Family == f.Family && c.Style == f.Style) ok1++;
            if (Fam(c.Family) == Fam(f.Family)) okf++; else wrong.Add($"{f.Family} {f.Style} → {c.Family} {c.Style}");
        }
        Console.WriteLine($"{sc}: 글꼴 {n}개, 묶음(낱말 6개) 정확 {100.0 * ok1 / n:F0}%, 같은 가족 {100.0 * okf / n:F0}%");
        foreach (var w in wrong) Console.WriteLine("   틀림: " + w);
    }
    Console.WriteLine($"전체 {swT.Elapsed.TotalSeconds:F1}초");
    return;
}
if (args[0] == "fontdna-sys")
{
    // KoharuManager.Check fontdna-sys <모델> <fontmatch-words.json> <색인 출력>: 이 PC 설치 글꼴(한글 있는 것)로 후보 색인
    var swS = System.Diagnostics.Stopwatch.StartNew();
    using var eng = new FontDna.Engine(args[1]);
    using var rd = new FontDna.Renderer();
    var faces = FontDna.SystemCandidates(rd);
    Console.WriteLine($"한글 있는 설치 글꼴 {faces.Count}개 ({swS.Elapsed.TotalSeconds:F1}초)");
    foreach (var g in faces.GroupBy(f => f.Family)) Console.WriteLine($"  {g.Key}: " + string.Join(", ", g.Select(f => $"{f.Weight}{(f.Instance != null ? "v" + f.Instance : "")}")));
    var idx = FontDna.BuildIndex(eng, rd, faces, Environment.GetFolderPath(Environment.SpecialFolder.Fonts), FontDna.LoadWords(args[2]), args[3], Console.WriteLine);
    Console.WriteLine($"색인 {idx.Faces.Count}개, 한글 {idx.Faces.Count(f => f.Scripts["hangul"] != null)}, 가나 {idx.Faces.Count(f => f.Scripts["kana"] != null)}, 한자 {idx.Faces.Count(f => f.Scripts["han"] != null)}, 영문 {idx.Faces.Count(f => f.Scripts["latin"] != null)} · {swS.Elapsed.TotalSeconds:F1}초");
    return;
}
if (args[0] == "fontdna-judge")
{
    // KoharuManager.Check fontdna-judge <모델> <색인> <session.json> <쪽 그림 폴더> <결과 폴더> [그림 남길 블록 수]
    var swJ = System.Diagnostics.Stopwatch.StartNew();
    using var eng = new FontDna.Engine(args[1]);
    var idx = FontDna.HangulOnly(FontDna.Index.FromJson(File.ReadAllText(args[2])));
    var ses = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(args[3]))!;
    Directory.CreateDirectory(args[5]);
    int keep = args.Length > 6 ? int.Parse(args[6]) : 0, kept = 0, judged = 0, total = 0;
    var carrot = ses["carrotFonts"]?.AsObject();
    var pagesN = ses["pages"]!.AsArray(); var blocks = ses["blocks"]!.AsArray();
    var lines = new List<string>();
    var tally = new Dictionary<string, int>();
    var scores = new List<FontDna.BlockScores>();
    foreach (var pg in pagesN)
    {
        int pi = (int)pg!["index"]!; var imgPath = Path.Combine(args[4], (string)pg["image"]!);
        if (!File.Exists(imgPath)) continue;
        var (px, pw, ph) = FontDna.LoadGray(imgPath);
        double sx = pw / (double)pg["width"]!, sy = ph / (double)pg["height"]!;
        foreach (var b in blocks.Where(b => (int)b!["page"]! == pi))
        {
            var src = (string)b!["source"]!; var bx = b["box"]; if (bx == null || string.IsNullOrWhiteSpace(src)) continue;
            total++;
            double X = (double)bx["x"]! * sx, Y = (double)bx["y"]! * sy, W = (double)bx["w"]! * sx, H = (double)bx["h"]! * sy;
            var r = FontDna.BlockResult(eng, px, pw, ph, X, Y, W, H, src, 3, out int gl, out bool vert);
            var cid = (string)b["id"]!;
            var cv = carrot?[cid]?.ToString() ?? "";
            if (r == null) { lines.Add($"{pi}\t{b["no"]}\t-\t{gl}\t{src}\t{cv}"); continue; }
            judged++;
            var sc = FontDna.ScriptOf(src) ?? "han";
            var rk = FontDna.Rank(new[] { r }, sc, idx, top: int.MaxValue);
            var area = (string?)b["area"] ?? "";
            scores.Add(new FontDna.BlockScores(cid, area is "" or "balloon" ? "balloon" : "other", gl, rk.Candidates, r.Emb));
            var top = rk.Candidates.Take(3).Select(c => $"{c.Family} {c.Weight} {(c.Cos?.ToString("F3") ?? "x")}/{c.Score:F3}");
            var t0 = rk.Candidates.Count > 0 ? $"{rk.Candidates[0].Family} {rk.Candidates[0].Weight}" : "-";
            tally[t0] = tally.GetValueOrDefault(t0) + 1;
            lines.Add($"{pi}\t{b["no"]}\t{(vert ? "세로" : "가로")}\t{gl}\t{src}\t{cv}\t{string.Join(" | ", top)}\tcat {string.Join(",", r.Cat.Select(x => x.ToString("F2")))} bold {r.Bold:F2}");
            if (kept < keep)
            {
                // 판단에 넣은 낱말 그림을 남긴다(눈으로 확인용)
                int x0 = Math.Max(0, (int)X - 2), y0 = Math.Max(0, (int)Y - 2), x1 = Math.Min(pw, (int)Math.Ceiling(X + W) + 2), y1 = Math.Min(ph, (int)Math.Ceiling(Y + H) + 2);
                var crop = new byte[(x1 - x0) * (y1 - y0)];
                for (int y = 0; y < y1 - y0; y++) Buffer.BlockCopy(px, (y0 + y) * pw + x0, crop, y * (x1 - x0), x1 - x0);
                var strips = FontDna.SourceStrips(crop, x1 - x0, y1 - y0, vert, sc == "latin", out _);
                void Png(string p, byte[] g, int gw, int gh)
                {
                    using var bm = new System.Drawing.Bitmap(gw, gh);
                    for (int y = 0; y < gh; y++) for (int x = 0; x < gw; x++) { int v = g[y * gw + x]; bm.SetPixel(x, y, System.Drawing.Color.FromArgb(v, v, v)); }
                    bm.Save(p, System.Drawing.Imaging.ImageFormat.Png);
                }
                Png(Path.Combine(args[5], $"b{pi:D3}-{b["no"]}-crop.png"), crop, x1 - x0, y1 - y0);
                for (int k = 0; k < strips.Count; k++) Png(Path.Combine(args[5], $"b{pi:D3}-{b["no"]}-w{k}.png"), strips[k].Px, strips[k].W, strips[k].H);
                kept++;
            }
        }
    }
    File.WriteAllLines(Path.Combine(args[5], "judge.tsv"), lines);
    var same = double.Parse(Environment.GetEnvironmentVariable("FD_SAME") ?? "0", System.Globalization.CultureInfo.InvariantCulture);
    var (pickD, leadD) = FontDna.Decide(scores, sameStyle: same);
    var byId = scores.ToDictionary(s => s.Id);
    var noById = blocks.ToDictionary(b => (string)b!["id"]!, b => $"{b!["page"]}-{b["no"]}");
    foreach (var kv in leadD)
    {
        var mem = pickD.Where(p => p.Value == kv.Value || (p.Value.File == kv.Value.File && p.Value.Index == kv.Value.Index && p.Value.Instance == kv.Value.Instance)).Select(p => p.Key).ToList();
        Console.WriteLine($"대표[{kv.Key}] {kv.Value.Family} {kv.Value.Weight} · 블록 {mem.Count} · 예: {string.Join(" ", mem.Take(8).Select(m => noById[m]))}");
    }
    Console.WriteLine($"대표와 다른 글꼴을 쓴 블록 {pickD.Count(p => leadD.Values.All(l => l.File + l.Index + l.Instance != p.Value.File + p.Value.Index + p.Value.Instance))}/{pickD.Count}");
    File.WriteAllLines(Path.Combine(args[5], "pick.tsv"), pickD.Select(p => $"{noById[p.Key]}\t{p.Value.Family} {p.Value.Weight}"));
    foreach (var g in pickD.GroupBy(p => $"{p.Value.Family} {p.Value.Weight}").OrderByDescending(g => g.Count())) Console.WriteLine($"  최종 {g.Key}: {g.Count()}");
    Console.WriteLine($"블록 {total}개 중 판단 {judged}개 · {swJ.Elapsed.TotalSeconds:F1}초");
    foreach (var kv in tally.OrderByDescending(k => k.Value).Take(15)) Console.WriteLine($"  {kv.Key}: {kv.Value}");
    return;
}
if (args[0] == "spacing-truth")
{
    // 장평·자간을 아는 합성 그림(세로쓰기, 3배로 그려 줄임)으로 재기 확인
    using var rdT = new FontDna.Renderer();
    var texts = new[] { "今日はとても天気がいいですね", "これから海へ行きましょうか", "先生に見つかったら大変だ", "そんな話は聞いていないけど", "明日の朝まで待ってください", "本当に来てくれてありがとう" };
    foreach (var (fam, st) in new[] { ("Yu Gothic", System.Drawing.FontStyle.Bold), ("Yu Mincho", System.Drawing.FontStyle.Regular), ("MS Gothic", System.Drawing.FontStyle.Regular), ("BIZ UDPMincho Medium", System.Drawing.FontStyle.Regular) })
    {
        using var test = new System.Drawing.Font(fam, 10, st); if (test.Name != fam) { Console.WriteLine($"{fam}: 없음"); continue; }
        foreach (double px0 in new[] { 14.0, 20.0, 28.0 })
            foreach (var (sxT, trT) in new[] { (1.0, 0.0), (0.9, 0.0), (1.0, 0.08), (1.0, -0.05), (0.92, 0.05) })
            {
                var all = new List<Spacing.Block>();
                foreach (var t in texts)
                {
                    const int K = 3; double e = px0 * K, step = e * (1 + trT); int W = (int)(e * 2.4), H = (int)(step * t.Length + e * 1.6);
                    using var bm = new System.Drawing.Bitmap(W, H);
                    using (var g = System.Drawing.Graphics.FromImage(bm))
                    {
                        g.Clear(System.Drawing.Color.White); g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                        var ff = test.FontFamily; float asc = (float)(e * ff.GetCellAscent(st) / ff.GetEmHeight(st));
                        for (int i = 0; i < t.Length; i++)
                        {
                            using var gp = new System.Drawing.Drawing2D.GraphicsPath();
                            gp.AddString(t[i].ToString(), ff, (int)st, (float)e, new System.Drawing.PointF(0, 0), System.Drawing.StringFormat.GenericTypographic);
                            using var m = new System.Drawing.Drawing2D.Matrix((float)sxT, 0, 0, 1, (float)(e * 0.7), (float)(e * 0.8 + i * step) - (asc - (float)e * 0.88f)); gp.Transform(m);
                            g.FillPath(System.Drawing.Brushes.Black, gp);
                        }
                    }
                    int w = W / K, h = H / K; using var sm = new System.Drawing.Bitmap(w, h);
                    using (var g = System.Drawing.Graphics.FromImage(sm)) { g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic; g.DrawImage(bm, 0, 0, w, h); }
                    var gray = new byte[w * h]; for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) gray[y * w + x] = sm.GetPixel(x, y).G;
                    var r = Spacing.Read(gray, w, h, 2, 2, w - 4, h - 4, t, c => rdT.Box(Spacing.RefFonts[0].File, Spacing.RefFonts[0].Index, c)); if (r != null) all.Add(r);
                }
                var f = Spacing.Solve(all);
                Console.WriteLine($"{fam,-22} {px0}px 참값 장평 {sxT:F2} 자간 {trT:+0.00;-0.00;0.00} -> " + (f == null ? $"못 잼(블록 {all.Count}/6)" : $"장평 {f.Sx:F3} ({f.Sx - sxT:+0.000;-0.000}) 빈틈−참자간 {f.Gap - trT:F3} 자간 {f.Track:+0.000;-0.000} 블록 {all.Count}/6"));
            }
    }
    return;
}
if (args[0] == "spacing")
{
    // KoharuManager.Check spacing <Koharu-Manager.data | session.json> <쪽 그림 폴더 뿌리(프로젝트키\\pages)> : 프로젝트마다 원문 장평·자간
    using var rdS = new FontDna.Renderer();
    var sess = new List<(string Key, string Json)>();
    if (args[1].EndsWith(".data")) { using var z = System.IO.Compression.ZipFile.OpenRead(args[1]); foreach (var e in z.Entries.Where(e => e.Name == "session.json")) { using var r = new StreamReader(e.Open()); sess.Add((e.FullName.Split('/')[1], r.ReadToEnd())); } }
    else sess.Add((Path.GetFileName(Path.GetDirectoryName(Path.GetFullPath(args[1])))!, File.ReadAllText(args[1])));
    foreach (var (key, js) in sess)
    {
        var dir = Path.Combine(args[2], key, "pages"); if (!Directory.Exists(dir) || (args.Length > 3 && !key.StartsWith(args[3]))) continue;
        var ses = System.Text.Json.Nodes.JsonNode.Parse(js)!; var bl = ses["blocks"]!.AsArray();
        foreach (var (rf, ri) in Spacing.RefFonts.Take(1))
        {
            var all = new List<Spacing.Block>(); int tot = 0; string size = "";
            foreach (var pg in ses["pages"]!.AsArray())
            {
                var ip = Path.Combine(dir, (string)pg!["image"]!); if (!File.Exists(ip)) continue;
                var (px, pw, ph) = FontDna.LoadGray(ip); size = $"{pw}x{ph}"; double sx = pw / (double)pg["width"]!, sy = ph / (double)pg["height"]!;
                foreach (var b in bl.Where(b => (int)b!["page"]! == (int)pg["index"]!))
                {
                    var bx = b!["box"]; var src = (string?)b["source"] ?? ""; if (bx == null || src == "") continue; tot++;
                    var r = Spacing.Read(px, pw, ph, (double)bx["x"]! * sx, (double)bx["y"]! * sy, (double)bx["w"]! * sx, (double)bx["h"]! * sy, src, c => rdS.Box(rf, ri, c));
                    if (r != null) all.Add(r);
                }
            }
            var f = Spacing.Solve(all);
            // 믿을 만한지: 블록을 반으로 나눠 따로 잰 값
            var h1 = Spacing.Solve(all.Where((_, i) => i % 2 == 0).ToList(), 10); var h2 = Spacing.Solve(all.Where((_, i) => i % 2 == 1).ToList(), 10);
            Console.WriteLine($"{key[..8]} {size} {Path.GetFileName(rf)} 블록 {all.Count}/{tot} " + (f == null ? "못 잼" : $"글자 {f.Glyphs} 크기 {f.Em:F1}px 장평 {f.Sx:F3} 자간 {f.Track:F3} | 반쪽씩 장평 {h1?.Sx:F3}/{h2?.Sx:F3} 자간 {h1?.Track:F3}/{h2?.Track:F3}"));
            var line = $"  빈틈 {f?.Gap:F3} |";
            foreach (var (n, ff) in new[] { ("명품명조", "CREMA_MYUNGJO2B.ttf"), ("남산장체", "SeoulNamsanB.ttf"), ("Noto Serif", "NotoSerifKR-VF.ttf"), ("맑은고딕B", "malgunbd.ttf"), ("굴림", "gulim.ttc") })
            { var (sx1, tr1) = Spacing.ForFont(f, rdS, @"C:\Windows\Fonts\" + ff, 0); line += $" {n} {sx1:P0} {tr1 * 100:+0.0;-0.0;0}%"; }
            Console.WriteLine(line);
        }
    }
    return;
}
if (args[0] == "fontdna-render")
{
    // KoharuManager.Check fontdna-render <글꼴> <얼굴 번호> <낱말> <출력.pgm>: 그린 그림과 전처리 뒤 그림(…-prep.pgm)을 남긴다
    using var rd = new FontDna.Renderer();
    var g = rd.Render(args[1], int.Parse(args[2]), args[3], out int w, out int h);
    void Pgm(string p, byte[] px, int pw, int ph) { using var fs = File.Create(p); var head = System.Text.Encoding.ASCII.GetBytes($"P5\n{pw} {ph}\n255\n"); fs.Write(head); fs.Write(px, 0, pw * ph); }
    Pgm(args[4], g, w, h);
    Console.WriteLine($"{w}x{h}");
    return;
}
if (args[0] == "fonts")
{
    // KoharuManager.Check fonts [update]: 당근 글꼴 굵기별 설치 상태(DirectWrite가 보는 이름으로)
    var sw1 = System.Diagnostics.Stopwatch.StartNew();
    var st = CarrotFonts.Check(args.Length > 1 && args[1] == "update");
    foreach (var s in st) Console.WriteLine($"{s.Font.Id}\t{s.Face.CarrotWeight}\t{s.Face.Family} {s.Face.Weight} ({s.Face.FaceName})\t{s.State}\t{s.File}\t{s.Other}");
    Console.WriteLine($"{st.Count}개: 설치됨 {st.Count(s => s.State == "installed")}, 다른 판 {st.Count(s => s.State == "other")}, 없음 {st.Count(s => s.State == "missing")} ({sw1.ElapsedMilliseconds}ms)");
    Console.WriteLine("당근 폴더: " + CarrotFonts.FindDir(""));
    return;
}
if (args[0] == "fontinstall")
{
    // KoharuManager.Check fontinstall [굵기 개수]: 없는 굵기를 설치(시험은 KOHARU_MANAGER_FONT_DIR·KOHARU_MANAGER_FONT_REG로 다른 곳에)
    var dir0 = CarrotFonts.FindDir("") ?? throw new InvalidOperationException("당근 폴더 없음");
    var miss = CarrotFonts.Check().Where(s => s.State == "missing").Select(s => s.Face).ToList();
    if (args.Length > 1) miss = miss.Take(int.Parse(args[1])).ToList();
    var sw1 = System.Diagnostics.Stopwatch.StartNew();
    var (n, errs) = CarrotFonts.Install(dir0, miss);
    Console.WriteLine($"설치 {n}/{miss.Count} ({sw1.ElapsedMilliseconds}ms) → {CarrotFonts.FontDir}");
    foreach (var e in errs) Console.WriteLine("실패: " + e);
    return;
}

// 첫 인자: 데이터 파일(.data) 또는 예전 settings.json(그 옆 Koharu-Manager.data를 쓰고, 없으면 settings.json과 work\를 옮겨 담는다)
// Koharu projects 폴더는 환경 변수 KOHARU_PROJECTS, 없으면 지금 폴더의 projects
var projectsDir = Environment.GetEnvironmentVariable("KOHARU_PROJECTS") is { Length: > 0 } pd ? pd : "projects";
var dataPath = args[0].EndsWith(".data", StringComparison.OrdinalIgnoreCase) ? args[0] : Path.Combine(Path.GetDirectoryName(Path.GetFullPath(args[0]))!, "Koharu-Manager.data");
var store = DataStore.Open(dataPath);
if (!store.Exists)
{
    var mr = Migrate.Run(store, args[0].EndsWith(".json", StringComparison.OrdinalIgnoreCase) ? args[0] : "", projectsDir);
    Console.WriteLine($"데이터 파일 새로 만듦: {dataPath} (설정 {(mr.Settings ? "옮김" : "없음")}, 프로젝트 {mr.Projects}개, 파일 찾음 {mr.Found}, 못 찾음 {string.Join(", ", mr.Missing)})");
}
var settings = store.LoadSettings();
var pipe = new Pipeline(settings, store) { ProjectsDir = projectsDir };
pipe.Progress += (stage, msg) => Console.WriteLine($"{DateTime.Now:HH:mm:ss} [{stage}] {msg}");
var ct = CancellationToken.None;
var sw = System.Diagnostics.Stopwatch.StartNew();
void T(string s) => Console.WriteLine($"{DateTime.Now:HH:mm:ss} == {s} ({sw.Elapsed.TotalSeconds:F1}초)");

if (args[1] == "own")
{
    // Koharu 없이: KoharuManager.Check <settings> own <세션 폴더> <모델 번호...>  → 직접 짠 엔진으로 번역해 CLI 결과와 비교
    var sess = Session.TryLoad(store, args[2]) ?? throw new Exception("데이터 파일에 없는 프로젝트: " + args[2]);
    var data = sess.Data;
    var src = data.Blocks.Select(b => new Engine.Line(Translator.ToLine(b.Source), b.Page)).ToList();
    var tr = new Translator(settings);
    foreach (var mi in args.Skip(3).Select(int.Parse))
    {
        var model = settings.Models[mi - 1];
        var dir = Path.Combine(sess.Dir, "runs", mi.ToString());
        System.Diagnostics.Process? server = null;
        sw.Restart();
        try
        {
            server = await tr.StartServer(model, Path.Combine(dir, "llama-server-own.log"), ct);
            T($"{model.Name}: 서버 준비");
            sw.Restart();
            var eng = new Engine(settings);
            int last = -1;
            var res = await eng.Translate(src, Path.Combine(dir, "own"), p2 => { if (p2.StartsWith("다시") || Environment.TickCount / 20000 != last) { last = Environment.TickCount / 20000; Console.WriteLine($"{DateTime.Now:HH:mm:ss} {p2}"); } }, ct);
            T($"{model.Name}: 엔진 끝, 요청 {eng.Requests}, 다시 물음 {eng.Retries}, 입력 토큰 {eng.PromptTokens}, 출력 토큰 {eng.OutputTokens}");
            var cli = data.Blocks.Select(b => data.Candidates.TryGetValue(b.Id, out var c) ? c[mi - 1] : "").ToList();
            int Count(IList<string> r, string why) => Enumerable.Range(0, src.Count).Count(i => Engine.Suspect(src[i].Source, r[i]) == why);
            foreach (var why in new[] { "빈 번역", "원문 그대로", "가나 남음", "한자만" })
                Console.WriteLine($"   {why}: 엔진 {Count(res, why)}, CLI {Count(cli, why)}");
            Console.WriteLine($"   CLI와 같은 줄: {Enumerable.Range(0, src.Count).Count(i => res[i] == cli[i])}");
            var tsv = new System.Text.StringBuilder("쪽\t번호\t원문\tCLI\t엔진\n");
            for (int i = 0; i < src.Count; i++)
                tsv.Append($"{data.Blocks[i].Page + 1}\t{data.Blocks[i].No}\t{src[i].Source}\t{cli[i].Replace('\t', ' ')}\t{res[i].Replace('\t', ' ')}\n");
            File.WriteAllText(Path.Combine(dir, "own", "compare.tsv"), tsv.ToString(), new System.Text.UTF8Encoding(true));
        }
        finally { Translator.StopServer(server); }
    }
    return;
}

// offline=<세션 폴더>: Koharu 없이 세션만 열고 이어지는 단계(work=, translate, report=)를 돈다
if (args[1].StartsWith("offline="))
{
    pipe.OpenSession(args[1][8..]);
    T($"세션만 엶: 블록 {pipe.Session!.Data.Blocks.Count}");
}
else
{
    var p = await pipe.Connect(ct);
    T($"연결: Koharu {pipe.K.ServerVersion}, {p.Pages}쪽, 블록 {p.Blocks}, 번역됨 {p.Translated}, 세션 {pipe.Session!.Data.Stage}");
    T($"프로젝트: 「{pipe.Record?.Name}」 파일 {pipe.Record?.File} (열쇠 {pipe.Session.Key}, Koharu id {pipe.Record?.KoharuId})");
}
foreach (var step in args.Skip(1).Where(a => !a.StartsWith("offline=")))
{
    sw.Restart();
    switch (step)
    {
        case "held":
        {
            var sw2 = System.Diagnostics.Stopwatch.StartNew();
            var held = OpenFiles.KoharuHeldProjects();
            T($"Koharu가 쥔 .khr {held.Count}개 ({sw2.ElapsedMilliseconds}ms): " + string.Join(", ", held));
            break;
        }
        case var sf when sf.StartsWith("setfile="):
        {
            // 시험용: 프로젝트 기록의 파일 경로를 바꾼다(setfile=<열쇠>|<경로>)
            var parts2 = sf[8..].Split('|');
            var rec = store.Project(parts2[0])!; rec.File = parts2[1]; store.PutProject(rec); store.Flush();
            T($"기록 경로 바꿈: {rec.Name} → {rec.File}");
            break;
        }
        case "missing":
        {
            var miss = Migrate.MissingProjects(store, projectsDir);
            T($"데이터 파일 프로젝트 {store.Projects().Count}개, 파일 없는 것 {miss.Count}개: " + string.Join(", ", miss.Select(m => $"{m.Name}({m.Key[..8]})")));
            foreach (var r in store.Projects()) Console.WriteLine($"   {r.Name} | {r.File} | 쪽 {r.Pages} | 저장 {r.Saved}");
            break;
        }
        case var dk when dk.StartsWith("drop="):
            store.DropProject(dk[5..]); store.Flush();
            T($"지움: {dk[5..]}, 남은 프로젝트 {store.Projects().Count}개, 남은 항목 {store.Names("projects/").Count}개");
            break;
        case "same":
            try { await pipe.EnsureSame(ct); T("같은 프로젝트: 통과"); }
            catch (Exception e) { T("멈춤: " + e.Message); }
            break;
        case "connect":
        {
            var before = pipe.Session?.Key;
            var p2 = await pipe.Connect(ct);
            T($"다시 연결: 앞 {before?[..8]} → 지금 {pipe.Session!.Key[..8]} 「{pipe.Record?.Name}」 {p2.Pages}쪽, 세션 {pipe.Session.Data.Stage}, 후보 {pipe.Session.Data.Candidates.Count}");
            break;
        }
        case var pf when pf.StartsWith("pause="):
        {
            // 바깥에서 Koharu 프로젝트를 바꾼 뒤 그 파일을 만들 때까지 기다린다
            T("기다림: " + pf[6..]);
            while (!File.Exists(pf[6..])) await Task.Delay(500);
            break;
        }
        case "read":
            await pipe.ReadBlocks(ct);
            var d = pipe.Session!.Data;
            T($"읽기: 쪽 {d.Pages.Count}, 블록 {d.Blocks.Count}, 상자 있음 {d.Blocks.Count(b => b.Box != null)}, 쪽 크기 {d.Pages[10].Width}x{d.Pages[10].Height}, 그림 {Directory.GetFiles(pipe.Session.PagesDir).Length}개");
            break;
        case "refresh":
        {
            var r = await pipe.ReadFresh(ct);
            T($"원문 다시 읽기: 바뀜 {r.Changed}, 새 블록 {r.Added}, 없어짐 {r.Removed}, 지워질 고른 것 {r.Lost}");
            T($"적용: 후보를 지운 블록 {pipe.ApplyFresh()}개, 후보 있는 블록 {pipe.Session!.Data.Candidates.Count}, 고른 것 {pipe.Session.Data.Choices.Count}");
            break;
        }
        case "pending":
        {
            var (tr0, need0, full0, ch0) = pipe.Pending();
            T($"번역 전 확인: 번역됨 {tr0}, 새로 번역할 블록 {need0}, 전부 다시 {full0}, 고른 것 {ch0}");
            break;
        }
        case "simrefresh":
        {
            // Koharu 없이 원문 다시 읽기를 흉내 낸다: 고른 것이 있는 블록 하나의 원문을 바꾸고, 하나를 없애고, 새 블록 하나를 더한다
            var ses = pipe.Session!; var dd = ses.Data;
            var fresh = System.Text.Json.JsonSerializer.Deserialize<List<BlockInfo>>(System.Text.Json.JsonSerializer.Serialize(dd.Blocks, Settings.Json), Settings.Json)!;
            var live = fresh.Where(b => !ses.Skipped(b) && !ses.PageSkipped(b.Page)).ToList();
            var chg = live.FirstOrDefault(b => dd.Choices.ContainsKey(b.Id)) ?? live[10];
            chg.Source = "ここはどこだ…？";
            var gone = live.First(b => b.Id != chg.Id && !dd.Choices.ContainsKey(b.Id) && b.Page > chg.Page);
            fresh.Remove(gone);
            var near = live.First(b => b.Page > gone.Page);
            var add = System.Text.Json.JsonSerializer.Deserialize<BlockInfo>(System.Text.Json.JsonSerializer.Serialize(near, Settings.Json), Settings.Json)!;
            add.Id = "sim-new-1"; add.Source = "お前、誰だ？";
            fresh.Insert(fresh.IndexOf(fresh.First(b => b.Id == near.Id)) + 1, add);
            T($"흉내: 바꾼 블록 {chg.Id}({chg.Page + 1}쪽), 없앤 블록 {gone.Id}({gone.Page + 1}쪽), 새 블록 {add.Id}({add.Page + 1}쪽)");
            var ri = pipe.UseFresh(fresh);
            T($"비교: 바뀜 {ri.Changed}, 새 블록 {ri.Added}, 없어짐 {ri.Removed}, 지워질 고른 것 {ri.Lost}");
            int nb = dd.Candidates.Count, nc = dd.Choices.Count;
            T($"적용: 후보를 지운 블록 {pipe.ApplyFresh()}개, 후보 {nb}→{ses.Data.Candidates.Count}, 고른 것 {nc}→{ses.Data.Choices.Count}, 블록 {ses.Data.Blocks.Count}");
            break;
        }
        case "startall":
            await pipe.StartAll(false, ct);
            T($"일괄 번역 끝: 블록 {pipe.Session!.Data.Blocks.Count}, 고른 것 {pipe.Session.Data.Choices.Count}");
            break;
        case "translate-new":
        case "translate":
            await pipe.TranslateAll(step == "translate", ct);
            var c = pipe.Session!.Data.Candidates;
            T($"번역: 블록 {c.Count}, 모델별 빈 번역 " + string.Join(", ", Enumerable.Range(0, settings.Models.Count).Select(i => c.Values.Count(v => string.IsNullOrWhiteSpace(v[i])))));
            T("모든 후보 같은 블록 " + c.Values.Count(v => v.All(x => x == v[0])));
            break;
        case "find":
        {
            var s = pipe.Session!;
            var hits = s.Find("스승", "translation", false, "사부");
            T($"찾기 '스승': {hits.Count}블록");
            foreach (var h in hits.Take(3)) Console.WriteLine($"   {h.Page + 1}쪽 #{h.No} [{string.Join(",", h.Where)}] {h.Text} → {h.After}");
            if (hits.Count > 0)
            {
                var n = s.Replace("스승", "사부", false, hits.Select(h => h.Block), "점검");
                T($"바꾸기 {n}블록, 되돌리기 {s.UndoCount}");
                T($"되돌림: {s.Undo()}, 다시 찾기 {s.Find("스승", "translation", false).Count}블록");
            }
            var src = s.Find("師匠", "source", false);
            T($"원문 찾기 '師匠': {src.Count}블록");
            var diff = s.Data.Blocks.Where(b => s.Data.Candidates[b.Id].Distinct().Count() > 1).Take(2).ToList();
            if (diff.Count == 2)
            {
                s.SetChoice(diff[0].Id, 1, null);
                s.SetChoice(diff[1].Id, 0, "직접 고친 점검 문장");
                T($"선택: {diff[0].Page + 1}쪽 #{diff[0].No} → 2번, {diff[1].Page + 1}쪽 #{diff[1].No} → 직접 고침");
            }
            break;
        }
        case "preview":
            T("미리 보기 그림: " + await pipe.PreviewPage(10, ct));
            break;
        case "zoom":
            T("크게 보기: " + await pipe.Zoom(pipe.Session!.Data.Blocks.First(b => b.Page == 10 && b.Box != null).Id, true, ct));
            break;
        case var xf when xf.StartsWith("exportfolder="):
        {
            // 시험 exportfolder=<내보낼 폴더>|<프로젝트 폴더>|<프로젝트 id>: Koharu 없이 폴더·zip 이름만 정해 봄
            var parts = xf[13..].Split('|');
            var xsw = System.Diagnostics.Stopwatch.StartNew();
            T($"폴더: {Pipeline.ExportTarget(parts[0], parts[1], parts[2], "")} / zip: {Pipeline.ExportTarget(parts[0], parts[1], parts[2], ".zip")} ({xsw.ElapsedMilliseconds}ms)");
            break;
        }
        case var ex when ex.StartsWith("export="):
        {
            // 시험 export=<none|folder|zip>|<내보낼 폴더>|<프로젝트 폴더>
            var parts = ex[7..].Split('|');
            var done = await pipe.ExportProject(parts[1], parts[0], 92, parts[2], ct);
            T($"내보내기({parts[0]}): 반영 {done.Changed}블록, {done.Files}개, 폴더 {done.Folders}개 → {done.Path} {done.Note}");
            break;
        }
        case "apply":
            { var (an, ac) = await pipe.Apply(ct); T($"반영: {an}블록, 글자 지우기 {ac}블록"); }
            break;
        case "verify":
        {
            var s = pipe.Session!;
            var finals = s.Finals();
            var cur = await Koharu.CurrentBlocks(pipe.K, s.Data.Pages.Select(x => x.Id), ct);
            var bad = finals.Count(f => !cur.TryGetValue(f.Key, out var v) || v.Original != f.Value);
            var visBad = s.Data.Blocks.Count(b => cur.TryGetValue(b.Id, out var v) && v.Visible == s.Hidden(b));
            T($"확인: 블록 {finals.Count}, 글이 Koharu와 다른 것 {bad}, 보이기·숨기기가 다른 것 {visBad}, 숨긴 블록 {cur.Values.Count(v => !v.Visible)}");
            break;
        }
        case var ro when ro.StartsWith("reocr="):
        {
            // 시험 reocr=<쪽 번호(0부터)>: 그 쪽만 Koharu에서 글자 찾기·OCR을 다시 한다(글자 지우기는 안 함). Koharu [실행]을 누른 것과 같은 상태를 만든다
            var pid = pipe.Session!.Data.Pages[int.Parse(ro[6..])].Id;
            await pipe.K.RunAndWait(new System.Text.Json.Nodes.JsonObject { ["pages"] = new System.Text.Json.Nodes.JsonArray(pid) }, new[] { "detect", "recognize" }, null, ct);
            T($"{int.Parse(ro[6..]) + 1}쪽 글자 찾기·OCR 다시 함");
            break;
        }
        case var pv when pv.StartsWith("preview="):
            T("미리 보기 그림: " + await pipe.PreviewPage(int.Parse(pv[8..]), ct));
            break;
        case var lk when lk.StartsWith("looks="):
        {
            // looks=<쪽 번호(0부터)>: 그 쪽 블록의 지금 Koharu 모양 값(읽기만)
            int pi = int.Parse(lk[6..]);
            var cur3 = await Koharu.CurrentBlocks(pipe.K, new[] { pipe.Session!.Data.Pages[pi].Id }, ct);
            foreach (var b in pipe.Session.Data.Blocks.Where(x => x.Page == pi))
                if (cur3.TryGetValue(b.Id, out var v)) Console.WriteLine($"#{b.No} {b.Area} [{v.Original.Replace('\n', '/')}] {v.Look?.ToJsonString()}");
            break;
        }
        case "reinit":
        {
            // 시험: 무효한 연결 번호를 들고 다시 연결한다(Koharu를 다시 켠 뒤 [코하루 연결]와 같은 상황)
            typeof(KoharuClient).GetField("_session", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(pipe.K, "stale-session-0000");
            await pipe.K.Init(ct);
            T($"무효한 번호로 다시 연결: 됨, Koharu {pipe.K.ServerVersion}");
            break;
        }
        case var ly when ly.StartsWith("layer="):
        {
            // layer=<쪽 번호>,<블록 번호>: 그 블록의 get_layer 원문(읽기만)
            var pr = ly[6..].Split(',');
            var bb = pipe.Session!.Data.Blocks.First(x => x.Page == int.Parse(pr[0]) && x.No == int.Parse(pr[1]));
            var lj = await pipe.K.CallJson("get_layer", new System.Text.Json.Nodes.JsonObject { ["layer"] = bb.Id }, 60, ct);
            Console.WriteLine(lj.ToJsonString());
            break;
        }
        case var pg when pg.StartsWith("page="):
        {
            // page=<쪽 번호>: get_page 원문(읽기만)
            var pj = await pipe.K.CallJson("get_page", new System.Text.Json.Nodes.JsonObject { ["page"] = pipe.Session!.Data.Pages[int.Parse(pg[5..])].Id }, 60, ct);
            Console.WriteLine(pj.ToJsonString());
            break;
        }
        case var db when db.StartsWith("dropblock="):
        {
            // 시험 dropblock=<쪽>/<번호>: Koharu가 못 찾은 것처럼 그 블록을 Koharu와 세션에서 없앤다. 원문 상자를 찍는다
            var pp = db[10..].Split('/'); int dpi = int.Parse(pp[0]), dno = int.Parse(pp[1]);
            var dd = pipe.Session!.Data; var b = dd.Blocks.First(x => x.Page == dpi && x.No == dno);
            await pipe.K.CallText("edit", new System.Text.Json.Nodes.JsonObject { ["label"] = "시험: 블록 없앰", ["ops"] = new System.Text.Json.Nodes.JsonArray(
                new System.Text.Json.Nodes.JsonObject { ["op"] = "remove_layer", ["layer"] = b.Id }) }, 60, ct);
            dd.Blocks.Remove(b); dd.Candidates.Remove(b.Id); dd.Choices.Remove(b.Id);
            int dn = 1; foreach (var x in dd.Blocks.Where(x => x.Page == dpi)) x.No = dn++;
            pipe.Session.Save();
            T($"{dpi + 1}쪽 #{dno} 없앰: 원문[{b.Source}] 상자 {b.Box?.X},{b.Box?.Y},{b.Box?.W},{b.Box?.H}");
            break;
        }
        case var ab when ab.StartsWith("addblock="):
        {
            // 시험 addblock=<쪽>|x,y,w,h|v 또는 h|원문(비우면 OCR)
            var pp = ab[9..].Split('|'); var r = pp[1].Split(',').Select(double.Parse).ToArray();
            var nb = await pipe.AddBlock(int.Parse(pp[0]), new Box { X = r[0], Y = r[1], W = r[2], H = r[3] }, pp[2] == "v", pp.Length > 3 && pp[3].Length > 0 ? pp[3] : null, ct);
            var dd = pipe.Session!.Data;
            T($"블록 넣음: #{nb.No} 원문[{nb.Source}] 말풍선[{nb.Balloon ?? "-"}] 영역 {nb.Area} 빼기 {pipe.Session.Skipped(nb)}");
            Console.WriteLine("   그 쪽 순서: " + string.Join(" / ", dd.Blocks.Where(x => x.Page == nb.Page).Select(x => $"#{x.No}{x.Source}")));
            break;
        }
        case var ss when ss.StartsWith("setsource="):
        {
            // 시험 setsource=<쪽>/<번호>|원문
            var pp = ss[10..].Split('|'); var q = pp[0].Split('/');
            var b = pipe.Session!.Data.Blocks.First(x => x.Page == int.Parse(q[0]) && x.No == int.Parse(q[1]));
            var nb = await pipe.SetSource(b.Id, pp[1], ct);
            var back = await pipe.K.CallJson("get_layer", new System.Text.Json.Nodes.JsonObject { ["layer"] = b.Id }, 60, ct);
            T($"원문 고침: 세션[{nb.Source}] Koharu[{back["source"]?["content"]?.ToJsonString()}] 후보 남음 {pipe.Session.Data.Candidates.ContainsKey(b.Id)}");
            break;
        }
        case var ra when ra.StartsWith("removeadded="):
        {
            var q = ra[12..].Split('/');
            var b = pipe.Session!.Data.Blocks.First(x => x.Page == int.Parse(q[0]) && x.No == int.Parse(q[1]));
            await pipe.RemoveAdded(b.Id, ct);
            var cur = await Koharu.CurrentBlocks(pipe.K, new[] { pipe.Session.Data.Pages[b.Page].Id }, ct);
            T($"넣은 블록 지움: Koharu에 남음 {cur.ContainsKey(b.Id)}, 세션에 남음 {pipe.Session.Data.Blocks.Any(x => x.Id == b.Id)}, 넣은 목록 {pipe.Session.Data.Added.Count}");
            break;
        }
        case var sb when sb.StartsWith("setbox="):
        {
            // 시험 setbox=<쪽 번호>: 그 쪽 번역 틀을 원문 글자 상자(box)로 바꾼다(사용자 화면에서 본 좁은 상자 틀 상태 재현)
            int spi = int.Parse(sb[7..]);
            var sops = new List<System.Text.Json.Nodes.JsonObject>();
            foreach (var b in pipe.Session!.Data.Blocks.Where(x => x.Page == spi && x.Box != null))
                sops.Add(new System.Text.Json.Nodes.JsonObject
                {
                    ["op"] = "update_layer", ["layer"] = b.Id,
                    ["patch"] = new System.Text.Json.Nodes.JsonObject { ["translation"] = new System.Text.Json.Nodes.JsonObject {
                        ["frame"] = new System.Text.Json.Nodes.JsonObject { ["path"] = null, ["box"] = new System.Text.Json.Nodes.JsonObject {
                            ["bounds"] = new System.Text.Json.Nodes.JsonObject { ["x"] = b.Box!.X, ["y"] = b.Box.Y, ["width"] = b.Box.W, ["height"] = b.Box.H },
                            ["fit"] = "none", ["anchor"] = "center" } } } },
                });
            await Koharu.Ops(pipe.K, sops, "시험: 상자 틀", 200, ct);
            T($"{spi + 1}쪽 {sops.Count}블록 틀을 원문 상자로 바꿈");
            break;
        }
        case "verify2":
        {
            var s2 = pipe.Session!;
            var cur2 = await Koharu.CurrentBlocks(pipe.K, s2.Data.Pages.Select(x => x.Id), ct);
            string N(string t) => new string(t.Where(ch => !char.IsWhiteSpace(ch)).ToArray());
            int same = 0, diff = 0, miss = 0, koharuEq = 0; var ex = new List<string>();
            foreach (var b in s2.Data.Blocks)
            {
                if (!cur2.TryGetValue(b.Id, out var v)) { miss++; continue; }
                var want = s2.Selected(b.Id);
                if (N(v.Original) == N(want)) same++;
                else { diff++; if (ex.Count < 4) ex.Add($"{b.Page + 1}쪽 #{b.No} 원문[{b.Source}] 세션[{want}] Koharu[{v.Original.Replace('\n', ' ')}]"); }
            }
            T($"공백 빼고 비교: 같음 {same}, 다름 {diff}, Koharu에 없음 {miss}");
            foreach (var e in ex) Console.WriteLine("   " + e);
            break;
        }
        case var w when w.StartsWith("work="):
        {
            // work=<json 파일>: {"memo": "...", "glossary": "원문 → 번역어\n...", "skipSfx": true}
            var j = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(w[5..]))!;
            var wd = pipe.Session!.Data;
            wd.Memo = j["memo"]?.GetValue<string>() ?? "";
            wd.Glossary = Session.ParseGlossary(j["glossary"]?.GetValue<string>() ?? "");
            wd.SkipSfx = j["skipSfx"]?.GetValue<bool>() ?? true;
            pipe.Session.Save();
            T($"작품 설정: 메모 {wd.Memo.Length}자, 용어 {wd.Glossary.Count}개 ({string.Join(", ", wd.Glossary.Select(g => g.Src + "→" + g.Dst))}), 효과음 빼기 {wd.SkipSfx}, 빠지는 블록 {wd.Blocks.Count(b => pipe.Session.Skipped(b))}/{wd.Blocks.Count}");
            break;
        }
        case var r when r.StartsWith("report="):
        {
            // report=<찾을 원문>,<기대 번역어>,<나오면 안 될 말>
            var parts = r[7..].Split(',');
            var s = pipe.Session!; var wd = s.Data;
            var hits = wd.Blocks.Where(b => b.Source.Contains(parts[0]) && !s.Skipped(b)).ToList();
            for (int m = 0; m < wd.Models.Count; m++)
            {
                int good = hits.Count(b => wd.Candidates[b.Id][m].Contains(parts[1]));
                int badw = hits.Count(b => wd.Candidates[b.Id][m].Contains(parts[2]));
                T($"{wd.Models[m]}: '{parts[0]}' 든 블록 {hits.Count}, '{parts[1]}' 있음 {good}, '{parts[2]}' 있음 {badw}");
                foreach (var b in hits.Where(b => !wd.Candidates[b.Id][m].Contains(parts[1])).Take(5))
                    Console.WriteLine($"   빠짐 {b.Page + 1}쪽 #{b.No}: {b.Source} → {wd.Candidates[b.Id][m]}");
            }
            var skipped = wd.Blocks.Where(b => s.Skipped(b)).ToList();
            T($"빠진 블록 {skipped.Count}개 (말풍선 밖 {wd.Blocks.Count(b => !b.InBalloon)}), 빈 후보가 아닌 것 {skipped.Count(b => wd.Candidates[b.Id].Any(x => x.Length > 0))}");
            foreach (var b in skipped.Take(12)) Console.WriteLine($"   {b.Page + 1}쪽 #{b.No} [{b.Area}] {b.Source}");
            break;
        }
        case var sp when sp.StartsWith("skippages="):
        {
            // skippages=3,5: 그 쪽(1부터)을 번역 안 함으로
            var s = pipe.Session!;
            s.Data.SkipPages.Clear();
            foreach (var n in sp[10..].Split(',', StringSplitOptions.RemoveEmptyEntries)) s.SetPageSkip(int.Parse(n) - 1, true);
            T($"번역 안 하는 쪽 {s.Data.SkipPages.Count}개: {sp[10..]}, 그 쪽 블록 {s.Data.Blocks.Count(b => s.PageSkipped(b.Page))}");
            break;
        }
        case "reset":
        {
            // 리셋: 블록·후보·선택을 비우고 메모·용어집·효과음 설정·번역 안 하는 쪽은 남는지
            var s = pipe.Session!;
            var before = $"단계 {s.Data.Stage}, 블록 {s.Data.Blocks.Count}, 후보 {s.Data.Candidates.Count}, 선택 {s.Data.Choices.Count}, 되돌리기 {s.UndoCount}";
            s.Clear();
            s.Flush();
            var again = Session.TryLoad(DataStore.Open(store.Path), s.Key)!.Data;
            T($"리셋 전: {before}");
            T($"리셋 뒤(파일 다시 읽음): 단계 '{again.Stage}', 쪽 {again.Pages.Count}, 블록 {again.Blocks.Count}, 후보 {again.Candidates.Count}, 선택 {again.Choices.Count} · 메모 {again.Memo.Length}자, 용어 {again.Glossary.Count}, 효과음 빼기 {again.SkipSfx}, 번역 안 하는 쪽 {again.SkipPages.Count}, 프로젝트 키 {again.ProjectKey}");
            break;
        }
        case "skipreport":
        {
            // 번역 뒤: 번역 안 하는 쪽 블록에 후보가 생겼는지, 다른 쪽은 후보가 있는지
            var s = pipe.Session!; var wd = s.Data;
            var inSkip = wd.Blocks.Where(b => s.PageSkipped(b.Page)).ToList();
            var other = wd.Blocks.Where(b => !s.PageSkipped(b.Page) && !s.Skipped(b)).ToList();
            T($"번역 안 하는 쪽 블록 {inSkip.Count}개 중 후보 있는 것 {inSkip.Count(b => wd.Candidates[b.Id].Any(x => x.Length > 0))} · 다른 쪽 번역 대상 {other.Count}개 중 후보 있는 것 {other.Count(b => wd.Candidates[b.Id].Any(x => x.Length > 0))}");
            break;
        }
        case "applyskip":
        {
            // 반영 앞뒤로 Koharu를 읽어: 번역 안 하는 쪽은 글·보이기가 그대로인지, 다른 쪽은 선택과 같은지
            var s = pipe.Session!;
            var ids = s.Data.Pages.Select(x => x.Id).ToList();
            var before = await Koharu.CurrentBlocks(pipe.K, ids, ct);
            var n = await pipe.Apply(ct);
            var after = await Koharu.CurrentBlocks(pipe.K, ids, ct);
            var finals = s.Finals();
            var skipB = s.Data.Blocks.Where(b => s.PageSkipped(b.Page)).ToList();
            int skipChanged = skipB.Count(b => before.TryGetValue(b.Id, out var x) && after.TryGetValue(b.Id, out var y) && (x.Original != y.Original || x.Visible != y.Visible));
            var rest = s.Data.Blocks.Where(b => !s.PageSkipped(b.Page)).ToList();
            int restBad = rest.Count(b => !after.TryGetValue(b.Id, out var y) || y.Original != finals[b.Id] || y.Visible == s.Hidden(b));
            int skipDiffersFromPick = skipB.Count(b => after.TryGetValue(b.Id, out var y) && y.Original != s.Selected(b.Id));
            T($"반영 {n}블록 · 번역 안 하는 쪽 블록 {skipB.Count}개 중 바뀐 것 {skipChanged} (고른 글과 다른 채 남은 것 {skipDiffersFromPick}) · 다른 쪽 {rest.Count}개 중 선택과 다른 것 {restBad}");
            break;
        }
        case var cu when cu.StartsWith("customs="):
        {
            // customs=<json>: {"블록 ID": "직접 고친 글", ...}
            var j = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(cu[8..]))!.AsObject();
            foreach (var (id, v) in j) pipe.Session!.SetChoice(id, 0, v!.GetValue<string>());
            T($"직접 고친 글 {j.Count}개 넣음");
            break;
        }
        case var ty when ty.StartsWith("typeset="):
            pipe.SetTypeset(ty[8..]);
            T("식자 방식: " + ty[8..]);
            break;
        case var tf when tf.StartsWith("font="):
            pipe.SetTypesetFont(tf[5..]);
            T("식자 글꼴: " + tf[5..]);
            break;
        case var pv when pv.StartsWith("previewp="):
        {
            // previewp=<쪽(1부터)>:<저장 그림>
            var parts = pv[9..].Split(':', 2);
            var name = await pipe.PreviewPage(int.Parse(parts[0]) - 1, ct);
            if (parts.Length > 1) File.Copy(Path.Combine(pipe.Session!.PagesDir, name), parts[1], true);
            T($"{parts[0]}쪽 미리 보기 → {(parts.Length > 1 ? parts[1] : name)}");
            break;
        }
        case var lk when lk.StartsWith("looks="):
        {
            // looks=<쪽(1부터)>: Koharu에 들어간 블록 모양(크기·글꼴·틀)과 글
            var s = pipe.Session!; int pi = int.Parse(lk[6..]) - 1;
            var (_, bl) = await Koharu.ReadPage(pipe.K, pi, s.Data.Pages[pi].Id, ct);
            T($"{pi + 1}쪽 블록 {bl.Count}개 (남겨 둔 원래 모양 {s.Data.KoharuLook.Count}개)");
            foreach (var b in bl)
            {
                var ch = b.Look?["style"]?["chars"]; var fr = b.Look?["frame"];
                var f = fr?["path"] ?? fr?["box"];
                Console.WriteLine($"   #{b.No} [{b.Area}] 원문 {b.SrcSize} → 크기 {ch?["size"]} 글꼴 {ch?["family"]} {ch?["weight"]} 틀 {(fr?["path"] != null ? "path" : "box")} fit {f?["fit"]} inset {f?["inset"]} | {b.Original.Replace("\n", " / ")}");
            }
            break;
        }
        case "judge":
        case "judgeall":
        {
            var n = await pipe.JudgeFonts(step == "judgeall", ct);
            var (wanted, judged, by) = pipe.CarrotSummary();
            T($"글꼴 판단 {n}블록 · 판단할 블록 {wanted}, 판단됨 {judged}");
            foreach (var x in by) Console.WriteLine($"   {CarrotFonts.Label(x.Font)} {x.Weight}: {x.Count} → {(CarrotFonts.Resolve(x.Font, x.Weight) is { } r ? $"{r.Family} {r.Weight} {r.File}" : "설치 안 됨")}");
            break;
        }
        case var cs when cs.StartsWith("carrotset="):
        {
            // carrotset=<블록 ID>|<글꼴 id:굵기>: 글꼴 판단을 손으로 넣는다(시험용)
            var parts = cs[10..].Split('|', 2);
            pipe.Session!.Data.CarrotFonts[parts[0]] = parts[1];
            pipe.Session.Save();
            T($"글꼴 판단 넣음: {parts[0]} = {parts[1]}");
            break;
        }
        case "tools":
        {
            var t = await pipe.K.ListTools(ct);
            File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "koharu-tools.json"), t);
            var ops = System.Text.RegularExpressions.Regex.Matches(t, "\"const\":\"([a-z_]+)\"").Select(m => m.Groups[1].Value).Distinct();
            T("edit 작업들: " + string.Join(", ", ops));
            break;
        }
    }
}
// 끝: 프로젝트 작업을 데이터 파일에 쓴다
pipe.Session?.Flush();
