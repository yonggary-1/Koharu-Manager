using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace KoharuManager.Core;

/// <summary>
/// Koharu 설정 화면을 대신 조작해 감지기 글자 임곗값을 바꾼다(2026-12-17 사용자 지시 "설정 직접 조작").
/// Koharu 설정 화면에서 바꾼 값은 Koharu를 다시 켜지 않아도 다음 감지부터 쓰이고 설정 파일에도 바로 저장된다
/// (시험: 0.3으로 바꾸자 15쪽 원본 감지 블록 2 → 6). 바깥 명령(MCP)에는 설정 명령이 없어서 화면을 조작한다.
///
/// Koharu 창은 Chromium을 화면 밖에서 그려 붙이는 방식이라 Windows 접근성(UI Automation)으로 단추를 찾을 수 없다.
/// 그래서 창을 PrintWindow로 찍어 Windows 내장 글자 인식(OCR, 두 배 확대)으로 글자 위치를 찾고,
/// 실제 마우스·키보드를 쓰지 않고 창에 클릭·키 메시지(PostMessage)를 보낸다. 원격 데스크톱 화면이 꺼져 있어도 된다.
/// 결과는 설정 파일(~/.koharu/config.toml)의 값으로 확인하고, 임곗값 줄 말고 다른 설정이 바뀌면 오류로 멈춘다.
/// 글자 인식은 Windows PowerShell 하나를 띄워 두고 쓴다(Windows에 들어 있는 것만 씀).
/// </summary>
public sealed class KoharuUi : IDisposable
{
    public sealed record OcrLine(string Text, int X, int Y, int W, int H)
    {
        public string N => Text.Replace(" ", "");
    }

    readonly IntPtr _h;
    readonly Process _ps;
    readonly bool _wasMin;
    readonly WINDOWPLACEMENT _place; // 처음 창 배치(최소화·최대화 상태 포함). 끝날 때 그대로 돌려놓는다
    bool _leftEditor;
    int _cw, _ch;
    readonly Action<string>? _say;

    KoharuUi(IntPtr h, Process ps, bool wasMin, WINDOWPLACEMENT place, Action<string>? say) { _h = h; _ps = ps; _wasMin = wasMin; _place = place; _say = say; }

    const string Script = """
param([string]$tmp)
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.Encoding]::UTF8
try {
  Add-Type -AssemblyName System.Drawing
  Add-Type -AssemblyName System.Runtime.WindowsRuntime
  Add-Type @"
using System; using System.Runtime.InteropServices;
public static class KU {
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
  [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr dc, uint f);
  [DllImport("user32.dll")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr c);
}
"@
  $null = [Windows.Media.Ocr.OcrEngine, Windows.Foundation, ContentType = WindowsRuntime]
  $null = [Windows.Graphics.Imaging.BitmapDecoder, Windows.Foundation, ContentType = WindowsRuntime]
  $null = [Windows.Storage.StorageFile, Windows.Storage, ContentType = WindowsRuntime]
  $null = [Windows.Globalization.Language, Windows.Globalization, ContentType = WindowsRuntime]
  $asTask = ([System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object { $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1' })[0]
  function Await($op, $t) { $task = $asTask.MakeGenericMethod($t).Invoke($null, @($op)); $task.Wait(); $task.Result }
  $eng = [Windows.Media.Ocr.OcrEngine]::TryCreateFromLanguage([Windows.Globalization.Language]::new('ko'))
  if ($eng -eq $null) { $eng = [Windows.Media.Ocr.OcrEngine]::TryCreateFromUserProfileLanguages() }
  if ($eng -eq $null) { throw 'Windows 글자 인식(OCR) 엔진이 없습니다. Windows 설정 → 언어에서 한국어 언어 팩을 설치하세요' }
} catch { "ERR`t" + $_.Exception.Message.Replace("`n", ' '); 'END'; exit 1 }
'READY'
[Console]::Out.Flush()
while (($cmd = [Console]::In.ReadLine()) -ne $null) {
  try {
    $h = [IntPtr][int64]$cmd
    # 화면 배율: 찍기는 실제 화소(배율 인식)로 해야 창 전체가 들어오고, Koharu는 클릭 좌표를 배율로 나눈 값으로 받는다.
    # 그래서 배율 모름으로 잰 크기(lw)와 실제 화소 크기(w)의 비(k)로 글자 위치를 나눠 배율 100% 좌표로 돌려준다.
    [void][KU]::SetThreadDpiAwarenessContext([IntPtr]-1)
    $r = New-Object KU+RECT; [void][KU]::GetClientRect($h, [ref]$r); $lw = $r.R - $r.L; $lh = $r.B - $r.T
    [void][KU]::SetThreadDpiAwarenessContext([IntPtr]-4)
    $r = New-Object KU+RECT; [void][KU]::GetClientRect($h, [ref]$r)
    $w = $r.R - $r.L; $hh = $r.B - $r.T
    if ($lw -lt 200 -or $lh -lt 200) { throw "Koharu 창이 너무 작거나 최소화돼 있습니다 ($lw x $lh)" }
    $k = $w / $lw; $u = if ($k -ge 1.5) { 1 } else { 2 }; $d = $u * $k
    $bmp = New-Object System.Drawing.Bitmap $w, $hh
    $g = [System.Drawing.Graphics]::FromImage($bmp); $dc = $g.GetHdc()
    [void][KU]::PrintWindow($h, $dc, 3)
    $g.ReleaseHdc($dc); $g.Dispose()
    $big = New-Object System.Drawing.Bitmap ($w * $u), ($hh * $u)
    $g2 = [System.Drawing.Graphics]::FromImage($big); $g2.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g2.DrawImage($bmp, 0, 0, $w * $u, $hh * $u); $g2.Dispose(); $bmp.Dispose()
    $big.Save($tmp, [System.Drawing.Imaging.ImageFormat]::Png); $big.Dispose()
    $f = Await ([Windows.Storage.StorageFile]::GetFileFromPathAsync($tmp)) ([Windows.Storage.StorageFile])
    $s = Await ($f.OpenAsync([Windows.Storage.FileAccessMode]::Read)) ([Windows.Storage.Streams.IRandomAccessStream])
    $dec = Await ([Windows.Graphics.Imaging.BitmapDecoder]::CreateAsync($s)) ([Windows.Graphics.Imaging.BitmapDecoder])
    $sb = Await ($dec.GetSoftwareBitmapAsync()) ([Windows.Graphics.Imaging.SoftwareBitmap])
    $res = Await ($eng.RecognizeAsync($sb)) ([Windows.Media.Ocr.OcrResult])
    $sb.Dispose(); $s.Dispose()
    "SIZE`t$lw`t$lh"
    foreach ($l in $res.Lines) {
      $x1 = 1e9; $y1 = 1e9; $x2 = 0; $y2 = 0
      foreach ($wd in @($l.Words)) { $b = $wd.BoundingRect; $x1 = [Math]::Min($x1, $b.X); $y1 = [Math]::Min($y1, $b.Y); $x2 = [Math]::Max($x2, $b.X + $b.Width); $y2 = [Math]::Max($y2, $b.Y + $b.Height) }
      "L`t" + $l.Text.Replace("`t", ' ') + "`t" + [int]($x1 / $d) + "`t" + [int]($y1 / $d) + "`t" + [int](($x2 - $x1) / $d) + "`t" + [int](($y2 - $y1) / $d)
    }
  } catch { "ERR`t" + $_.Exception.Message.Replace("`n", ' ') }
  'END'
  [Console]::Out.Flush()
}
""";

    /// <summary>켜진 Koharu의 창을 잡고 글자 인식기를 띄운다.</summary>
    public static async Task<KoharuUi> Start(string workDir, Action<string>? say, CancellationToken ct)
    {
        var h = MainWindow();
        if (h == IntPtr.Zero) throw new InvalidOperationException("Koharu 창을 찾지 못했습니다. Koharu가 켜져 있는지 보세요");
        var place = new WINDOWPLACEMENT { length = Marshal.SizeOf<WINDOWPLACEMENT>() };
        GetWindowPlacement(h, ref place);
        bool wasMin = IsIconic(h);
        Directory.CreateDirectory(workDir);
        var script = Path.Combine(workDir, "koharu-ocr.ps1");
        File.WriteAllText(script, Script, new UTF8Encoding(true));
        var psi = new ProcessStartInfo("powershell.exe")
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
        };
        foreach (var a in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", script, "-tmp", Path.Combine(workDir, "koharu-ocr.png") })
            psi.ArgumentList.Add(a);
        var ps = Process.Start(psi) ?? throw new InvalidOperationException("Windows PowerShell을 띄우지 못했습니다");
        _ = ps.StandardError.ReadToEndAsync();
        var ui = new KoharuUi(h, ps, wasMin, place, say);
        try
        {
            var first = await ui.ReadLine(TimeSpan.FromSeconds(40), ct);
            if (first == null || !first.StartsWith("READY"))
                throw new InvalidOperationException("글자 인식기를 띄우지 못했습니다: " + (first?.Replace("ERR\t", "") ?? "응답 없음"));
        }
        catch { ui.Dispose(); throw; }
        return ui;
    }

    async Task<string?> ReadLine(TimeSpan wait, CancellationToken ct)
    {
        var t = _ps.StandardOutput.ReadLineAsync(ct).AsTask();
        if (await Task.WhenAny(t, Task.Delay(wait, ct)) != t) throw new TimeoutException("글자 인식기가 응답하지 않습니다");
        return await t;
    }

    /// <summary>Koharu 창을 찍어 글자 줄과 위치(창 안 좌표)를 읽는다.</summary>
    public async Task<List<OcrLine>> Ocr(CancellationToken ct)
    {
        // 최소화돼 있으면 활성화하지 않고 되살린다(찍을 수 있게). 처음 배치는 Finish에서 돌려놓는다
        if (IsIconic(_h)) { ShowWindow(_h, 4 /* SW_SHOWNOACTIVATE */); await Task.Delay(1000, ct); }
        await _ps.StandardInput.WriteLineAsync(_h.ToInt64().ToString(CultureInfo.InvariantCulture));
        await _ps.StandardInput.FlushAsync();
        var res = new List<OcrLine>();
        string? err = null;
        while (true)
        {
            var l = await ReadLine(TimeSpan.FromSeconds(30), ct) ?? throw new InvalidOperationException("글자 인식기가 꺼졌습니다");
            if (l == "END") break;
            var p = l.Split('\t');
            if (p[0] == "ERR") err = p.Length > 1 ? p[1] : "알 수 없는 오류";
            else if (p[0] == "SIZE" && p.Length >= 3) { _cw = int.Parse(p[1]); _ch = int.Parse(p[2]); }
            else if (p[0] == "L" && p.Length >= 6)
                res.Add(new OcrLine(p[1], int.Parse(p[2]), int.Parse(p[3]), int.Parse(p[4]), int.Parse(p[5])));
        }
        if (err != null) throw new InvalidOperationException("Koharu 창 읽기 실패: " + err);
        return res;
    }

    static bool IsBack(OcrLine l) => l.X < 200 && l.N.Contains("돌아가기");
    static OcrLine? Detector(List<OcrLine> ls) => ls.FirstOrDefault(l => l.X > 200 && l.N.StartsWith("감지기") && l.N.Length <= 4);

    /// <summary>설정 → 파이프라인으로 가서 감지기 [고급]을 펼친 화면의 글자 줄을 돌려준다.</summary>
    async Task<List<OcrLine>> OpenDetectorAdvanced(CancellationToken ct)
    {
        var ls = await Ocr(ct);
        if (!ls.Any(IsBack))
        {
            // 편집 화면: 왼쪽 아래 톱니바퀴(설정)
            _say?.Invoke("Koharu 설정 화면 여는 중");
            Click(16, _ch - 18);
            await Task.Delay(1200, ct);
            ls = await Ocr(ct);
            if (!ls.Any(IsBack)) throw new InvalidOperationException("Koharu 설정 화면을 열지 못했습니다. Koharu가 편집 화면에 있고 다른 창(대화 상자)이 떠 있지 않은지 보세요");
            _leftEditor = true;
        }
        var nav = ls.FirstOrDefault(l => l.X < 200 && l.N.Contains("파이프"))
            ?? throw new InvalidOperationException("Koharu 설정의 [파이프라인] 메뉴를 찾지 못했습니다");
        Click(nav.X + nav.W / 2, nav.Y + nav.H / 2);
        await Task.Delay(1000, ct);
        ls = await Ocr(ct);
        var det = Detector(ls) ?? throw new InvalidOperationException("Koharu 설정 → 파이프라인에서 [감지기]를 찾지 못했습니다");
        if (!ls.Any(l => l.Y > det.Y && l.N.Contains("마스크")))
        {
            // [고급] 접힘: [서체 감지] 줄 아래 69px(글자 인식이 [고급] 글자는 잘 못 읽어 위치로 누름)
            var font = ls.FirstOrDefault(l => l.Y > det.Y && l.X > det.X + 10 && l.X < det.X + 80 && l.N.Contains("감지") && !l.N.Contains("감지기") && l.N.Length <= 6)
                ?? throw new InvalidOperationException("Koharu 감지기 설정에서 [서체 감지] 줄을 찾지 못했습니다");
            Click(det.X + 48, font.Y + 69);
            await Task.Delay(1200, ct);
            ls = await Ocr(ct);
            det = Detector(ls) ?? throw new InvalidOperationException("Koharu 설정 → 파이프라인에서 [감지기]를 찾지 못했습니다");
            if (!ls.Any(l => l.Y > det.Y && l.N.Contains("마스크")))
                throw new InvalidOperationException("Koharu 감지기 [고급]을 펼치지 못했습니다");
        }
        return ls;
    }

    static bool Same(double? a, double? b) => a == null ? b == null : b != null && Math.Abs(a.Value - b.Value) < 0.0005;

    /// <summary>설정 파일에서 글자 임곗값 줄만 뺀 내용(다른 설정이 바뀌지 않았나 볼 때 씀).</summary>
    static string Others()
    {
        try { return string.Join("\n", File.ReadAllLines(KoharuApp.ConfigPath).Where(l => !System.Text.RegularExpressions.Regex.IsMatch(l.Trim(), @"^text\s*="))); }
        catch { return ""; }
    }

    /// <summary>
    /// [텍스트 임곗값] 칸의 가운데(창 안 좌표). 그 줄 높이는 왼쪽 [임곗값] 줄이나 오른쪽 칸 이름 줄(텍스트·의성어 임곗값)로,
    /// 가로는 오른쪽 칸 이름 중 왼쪽 것이나 감지기 [모델] 상자 글자 위치로 정한다(글자 인식이 칸 이름을 틀리게 읽을 때가 있음).
    /// 2560 창: 왼쪽 [임곗값] (1021,600), 칸 이름 (1361,599), 모델 글자 (1373,294), 칸 가운데 (1454,632). 1024 창도 같은 간격.
    /// </summary>
    static (int x, int y)? FindThresholdField(List<OcrLine> ls)
    {
        var det = Detector(ls);
        if (det == null) return null;
        var mask = ls.FirstOrDefault(l => l.Y > det.Y && l.N.Contains("마스크"));
        if (mask == null) return null;
        bool InRow(OcrLine l) => l.Y > mask.Y + 45 && l.Y < mask.Y + 110;
        var left = ls.Where(l => InRow(l) && l.X < det.X + 80 && (l.N.Contains("값") || l.N.StartsWith("임"))).OrderBy(l => l.Y).FirstOrDefault();
        var right = ls.Where(l => InRow(l) && l.X > det.X + 200 && !System.Text.RegularExpressions.Regex.IsMatch(l.N, @"^[0-9.,?]+$") && l.N.Length >= 3).ToList();
        int? rowY = left?.Y ?? (right.Count > 0 ? right.Min(l => l.Y) : null);
        if (rowY == null) return null;
        // 가로: 감지기 [모델] 상자 글자 위치가 먼저(오른쪽 [의성어 임곗값] 칸을 잘못 누르지 않게), 없으면 칸 이름 중 왼쪽 것
        var model = ls.FirstOrDefault(l => l.Y > det.Y + 40 && l.Y < det.Y + 110 && l.X > det.X + 200);
        var labels = right.Where(l => Math.Abs(l.Y - rowY.Value) <= 8).OrderBy(l => l.X).ToList();
        int? lx;
        if (model != null)
        {
            lx = model.X - 11;
            var near = labels.FirstOrDefault(l => Math.Abs(l.X - lx.Value) <= 40);
            if (near != null) lx = near.X;
        }
        else lx = labels.FirstOrDefault()?.X;
        if (lx == null) return null;
        return (lx.Value + 90, rowY.Value + 33);
    }

    /// <summary>글자 임곗값을 v로 바꾼다(null이면 칸을 비워 Koharu 기본값). 설정 파일로 확인한다.</summary>
    public async Task SetTextThreshold(double? v, CancellationToken ct)
    {
        if (v is { } x && (x <= 0 || x >= 1)) throw new ArgumentOutOfRangeException(nameof(v), "임곗값은 0과 1 사이여야 함");
        if (Same(KoharuApp.TextThreshold(), v)) return;
        var others = Others();
        var text = v is { } vv ? vv.ToString("0.###", CultureInfo.InvariantCulture) : "";
        for (int attempt = 1; ; attempt++)
        {
            var ls = await OpenDetectorAdvanced(ct);
            (int x, int y)? field = null;
            for (int look = 0; look < 3 && field == null; look++)
            {
                if (look > 0) { await Task.Delay(700, ct); ls = await Ocr(ct); } // [고급]이 펼쳐지는 중일 수 있음
                field = FindThresholdField(ls);
            }
            if (field is not { } f) throw new InvalidOperationException("Koharu 감지기 [임곗값] 칸을 찾지 못했습니다");
            int fx = f.x, fy = f.y;
            if (fy > _ch - 10) throw new InvalidOperationException("Koharu 창이 낮아 임곗값 칸이 보이지 않습니다. Koharu 창을 키워 주세요");
            _say?.Invoke($"Koharu 글자 임곗값을 {(text == "" ? "기본값" : text)}(으)로 바꾸는 중");
            Click(fx, fy);
            await Task.Delay(300, ct);
            Keys(new[] { 0x23 /* End */ }.Concat(Enumerable.Repeat(0x08 /* Backspace */, 16)).ToArray());
            await Task.Delay(200, ct);
            Type(text);
            var until = DateTime.Now.AddSeconds(4);
            while (!Same(KoharuApp.TextThreshold(), v) && DateTime.Now < until) await Task.Delay(250, ct);
            if (Others() != others)
                throw new InvalidOperationException("Koharu 설정에서 임곗값 말고 다른 값이 바뀌었습니다. Koharu 설정 → 파이프라인을 확인하세요");
            if (Same(KoharuApp.TextThreshold(), v)) return;
            if (attempt >= 2)
                throw new InvalidOperationException($"Koharu 글자 임곗값을 {(text == "" ? "기본값" : text)}(으)로 바꾸지 못했습니다(지금 설정 파일 값 {KoharuApp.TextThreshold()?.ToString("0.###", CultureInfo.InvariantCulture) ?? "기본값"})");
        }
    }

    /// <summary>편집 화면에서 설정으로 왔으면 [편집기로 돌아가기]를 누른다(창 배치는 그대로).</summary>
    public async Task BackToEditor(CancellationToken ct)
    {
        if (_leftEditor)
        {
            var ls = await Ocr(ct);
            var back = ls.FirstOrDefault(IsBack);
            if (back != null) Click(back.X + back.W / 2, back.Y + back.H / 2);
            else Click(80, 73);
            await Task.Delay(600, ct);
            _leftEditor = false;
        }
    }

    /// <summary>편집 화면으로 돌리고, 최소화돼 있던 창은 처음 배치(최대화 여부 포함)로 다시 최소화한다.</summary>
    public async Task Finish(CancellationToken ct)
    {
        try
        {
            if (_leftEditor)
            {
                var ls = await Ocr(ct);
                var back = ls.FirstOrDefault(IsBack);
                if (back != null) Click(back.X + back.W / 2, back.Y + back.H / 2);
                else Click(80, 73);
                await Task.Delay(600, ct);
                _leftEditor = false;
            }
        }
        finally
        {
            if (_wasMin)
            {
                var p = _place;
                p.showCmd = 7; // SW_SHOWMINNOACTIVE: 최소화로, 활성화하지 않고. 최대화로 돌아갈지는 처음 배치 그대로
                SetWindowPlacement(_h, ref p);
            }
        }
    }

    public void Dispose()
    {
        try { _ps.StandardInput.Close(); } catch { }
        try { if (!_ps.WaitForExit(2000)) _ps.Kill(true); } catch { }
        _ps.Dispose();
    }

    // ---------- 창 찾기와 메시지 보내기 ----------
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern uint MapVirtualKey(uint c, uint t);
    [DllImport("user32.dll")] static extern short VkKeyScan(char c);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
    [StructLayout(LayoutKind.Sequential)] struct WINDOWPLACEMENT { public int length, flags, showCmd; public POINT ptMin, ptMax; public RECT rcNormal; }
    [DllImport("user32.dll")] static extern bool GetWindowPlacement(IntPtr h, ref WINDOWPLACEMENT p);
    [DllImport("user32.dll")] static extern bool SetWindowPlacement(IntPtr h, ref WINDOWPLACEMENT p);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);

    delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc f, IntPtr l);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);

    /// <summary>Koharu 본 창(Tauri Window). 최소화되면 프로세스의 "주 창"이 다른 숨은 창(Koharu-sic)으로 잡혀서 모든 창을 훑는다.</summary>
    public static IntPtr MainWindow()
    {
        var pids = new HashSet<uint>();
        foreach (var p in Process.GetProcessesByName("koharu")) { try { pids.Add((uint)p.Id); } catch { } }
        IntPtr found = IntPtr.Zero;
        EnumWindows((h, _) =>
        {
            GetWindowThreadProcessId(h, out var pid);
            if (!pids.Contains(pid) || !IsWindowVisible(h)) return true;
            var sb = new StringBuilder(128); GetClassName(h, sb, 128);
            if (sb.ToString() == "Tauri Window") { found = h; return false; }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    /// <summary>창에 닫기를 보낸다(사용자가 X를 누른 것과 같음).</summary>
    public static void CloseWindow(IntPtr h) => PostMessage(h, 0x0010, IntPtr.Zero, IntPtr.Zero);

    static IntPtr XY(int x, int y) => (IntPtr)(((y & 0xFFFF) << 16) | (x & 0xFFFF));

    [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr c);

    /// <summary>창 좌표(배율 100% 기준, 글자 인식이 돌려준 값)로 클릭. 화면 배율이 100%가 아니면 Windows가 배율 인식 프로그램이
    /// 보낸 마우스 좌표를 한 번 더 줄여 Koharu에 넘기므로, 보내는 동안만 이 스레드를 배율 모름으로 둔다.</summary>
    void Click(int x, int y)
    {
        var old = SetThreadDpiAwarenessContext((IntPtr)(-1));
        try
        {
            PostMessage(_h, 0x0200, IntPtr.Zero, XY(x, y)); Thread.Sleep(80);
            PostMessage(_h, 0x0201, (IntPtr)1, XY(x, y)); Thread.Sleep(60);
            PostMessage(_h, 0x0202, IntPtr.Zero, XY(x, y)); Thread.Sleep(60);
        }
        finally { if (old != IntPtr.Zero) SetThreadDpiAwarenessContext(old); }
    }

    static (IntPtr down, IntPtr up) KeyL(int vk)
    {
        long sc = MapVirtualKey((uint)vk, 0);
        long ext = vk is >= 0x21 and <= 0x28 or 0x2D or 0x2E ? 1L << 24 : 0;
        long down = 1 | (sc << 16) | ext;
        return ((IntPtr)down, (IntPtr)(down | 0xC0000000L));
    }

    void Keys(int[] vks)
    {
        foreach (var vk in vks)
        {
            var (d, u) = KeyL(vk);
            PostMessage(_h, 0x0100, (IntPtr)vk, d); Thread.Sleep(30);
            PostMessage(_h, 0x0101, (IntPtr)vk, u); Thread.Sleep(30);
        }
    }

    void Type(string s)
    {
        foreach (var ch in s)
        {
            int vk = VkKeyScan(ch) & 0xFF;
            var (d, u) = KeyL(vk);
            // 키 누름과 글자를 붙여 보내야 Koharu가 글자를 받는다(글자 메시지만 보내면 들어가지 않음)
            PostMessage(_h, 0x0100, (IntPtr)vk, d);
            PostMessage(_h, 0x0102, (IntPtr)ch, d);
            PostMessage(_h, 0x0101, (IntPtr)vk, u);
            Thread.Sleep(40);
        }
    }
}
