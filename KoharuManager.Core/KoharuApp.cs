using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace KoharuManager.Core;

/// <summary>
/// Koharu 프로그램 끄기·열기와 설정 파일(~/.koharu/config.toml)의 감지기 임곗값.
/// Koharu는 설정 파일을 켤 때 한 번만 읽는다(2026-12-17 시험: 켠 채로 파일만 0.6 → 0.3으로 바꾸면 15쪽 블록 2개 그대로,
/// 다시 켜면 6개). 바깥 명령(MCP)에는 설정을 바꾸는 명령이 없다. Koharu 설정 화면에서 바꾸면 바로 쓰이고 이 파일에도 바로 저장되므로,
/// 다시 스캔은 KoharuUi로 설정 화면을 조작하고 이 파일은 결과 확인에만 쓴다(SetTextThreshold는 지금 쓰지 않음). Close·Open은 배치 실행(Batch)이 쓴다.
/// [코하루 연결]은 Koharu가 꺼져 있으면 EnsureRunning으로 켠다(사용자 지시 2026-12-24).
/// </summary>
public static class KoharuApp
{
    public static string ConfigPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".koharu", "config.toml");

    /// <summary>설정 파일의 글자 감지 임곗값(text). 없으면 null.</summary>
    public static double? TextThreshold()
    {
        if (!File.Exists(ConfigPath)) return null;
        var lines = File.ReadAllLines(ConfigPath);
        bool inSec = false;
        foreach (var l in lines)
        {
            var t = l.Trim();
            if (t.StartsWith('[')) { inSec = t == "[pipeline.detector.thresholds]"; continue; }
            if (inSec && Regex.Match(t, @"^text\s*=\s*([0-9.eE+-]+)") is { Success: true } m
                && double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var v)) return v;
        }
        return null;
    }

    /// <summary>글자 감지 임곗값을 바꿔 쓴다. 바꾸기 전 파일 내용을 돌려준다(되돌릴 때 씀, 파일이 없었으면 null).</summary>
    public static string? SetTextThreshold(double v)
    {
        if (v <= 0 || v >= 1) throw new ArgumentOutOfRangeException(nameof(v), "임곗값은 0과 1 사이여야 함");
        string? old = File.Exists(ConfigPath) ? File.ReadAllText(ConfigPath) : null;
        var val = v.ToString("0.###", CultureInfo.InvariantCulture);
        var lines = (old ?? "").Replace("\r\n", "\n").Split('\n').ToList();
        int sec = lines.FindIndex(l => l.Trim() == "[pipeline.detector.thresholds]");
        if (sec < 0)
        {
            if (lines.Count > 0 && lines[^1].Length > 0) lines.Add("");
            lines.Add("[pipeline.detector.thresholds]"); lines.Add($"text = {val}");
        }
        else
        {
            int i = sec + 1, at = -1;
            for (; i < lines.Count && !lines[i].TrimStart().StartsWith('['); i++)
                if (Regex.IsMatch(lines[i].Trim(), @"^text\s*=")) { at = i; break; }
            if (at >= 0) lines[at] = $"text = {val}";
            else lines.Insert(sec + 1, $"text = {val}");
        }
        Directory.CreateDirectory(Path.GetDirectoryName(ConfigPath)!);
        File.WriteAllText(ConfigPath, string.Join("\n", lines), new UTF8Encoding(false));
        return old;
    }

    /// <summary>설정 파일을 SetTextThreshold 전 내용으로 되돌린다.</summary>
    public static void RestoreConfig(string? old)
    {
        if (old == null) { try { File.Delete(ConfigPath); } catch { } return; }
        File.WriteAllText(ConfigPath, old, new UTF8Encoding(false));
    }

    /// <summary>창이 있는 Koharu 본 프로세스들(하위 렌더러 등 제외).</summary>
    static List<Process> Mains() => Process.GetProcessesByName("koharu").Where(p => { try { return p.MainWindowHandle != IntPtr.Zero; } catch { return false; } }).ToList();

    /// <summary>켜진 Koharu의 실행 파일 경로. 꺼져 있으면 null.</summary>
    public static string? RunningExe()
    {
        foreach (var p in Mains()) { try { if (p.MainModule?.FileName is { } f) return f; } catch { } }
        return null;
    }

    /// <summary>
    /// Koharu에 창 닫기를 보내고 모든 Koharu 프로세스가 꺼지기를 기다린다(억지로 끄지 않음). 안 꺼지면 오류.
    /// 윈도가 알려 주는 "주 창"은 따로 뜬 "Koharu pet" 창일 수 있고, 그 창에 닫기를 보내면 꺼지지 않는다(0.128.0에서 확인, 2026-12-24). 그래서 본 창을 찾아 보낸다.
    /// </summary>
    public static async Task Close(TimeSpan wait, CancellationToken ct)
    {
        var until = DateTime.Now + wait; var sent = IntPtr.Zero;
        while (Process.GetProcessesByName("koharu").Length > 0)
        {
            var h = KoharuUi.MainWindow();   // 막 켜지는 중이면 창이 늦게 뜬다
            if (h != IntPtr.Zero && h != sent) { KoharuUi.CloseWindow(h); sent = h; }
            if (DateTime.Now > until) throw new InvalidOperationException("Koharu가 꺼지지 않았습니다. Koharu에 저장을 묻는 창 등이 떠 있는지 보고 다시 하세요.");
            await Task.Delay(300, ct);
        }
    }

    /// <summary>
    /// Koharu에 연결한다. 꺼져 있으면 exe를 켜고 연결될 때까지 기다린다. 새로 켰으면 true.
    /// 이미 켜져 있으면(막 켜지는 중일 수 있음) 잠깐만 기다리고, 끝내 연결되지 않으면 오류. Koharu를 두 번 켜지 않는다.
    /// file을 주면 새로 켤 때 그 파일을 넘긴다.
    /// </summary>
    public static async Task<bool> EnsureRunning(string exe, KoharuClient k, Action<string>? say, CancellationToken ct,
        int startWaitSec = 120, int runningWaitSec = 20, string? file = null)
    {
        async Task<bool> Try()
        {
            try { await k.Init(ct); return true; }
            catch (Exception e) when (e is HttpRequestException or InvalidOperationException || e is OperationCanceledException && !ct.IsCancellationRequested) { return false; }
        }
        if (await Try()) return false;
        bool started = false;
        if (!IsRunning())
        {
            if (!File.Exists(exe)) throw new InvalidOperationException($"Koharu 실행 파일이 없습니다: {exe}");
            say?.Invoke("Koharu를 켜는 중");
            try { using var p = Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(exe)!, Arguments = file == null ? "" : "\"" + file + "\"" }); }
            catch (System.ComponentModel.Win32Exception e) { throw new InvalidOperationException("Koharu를 켜지 못했습니다: " + e.Message); }
            started = true;
        }
        else say?.Invoke("Koharu가 연결을 받기를 기다리는 중");
        var begin = DateTime.Now; var seen = begin;
        while (true)
        {
            await Task.Delay(500, ct);
            if (await Try()) return started;
            if (IsRunning()) seen = DateTime.Now;
            else if ((DateTime.Now - seen).TotalSeconds > 15) throw new InvalidOperationException("Koharu가 켜지다가 꺼졌습니다. Koharu를 직접 켜 보세요.");
            if ((DateTime.Now - begin).TotalSeconds > (started ? startWaitSec : runningWaitSec))
                throw new InvalidOperationException(started ? "Koharu를 켰지만 연결되지 않습니다. Koharu 창이 다 뜬 뒤 [코하루 연결]을 다시 누르세요."
                    : "Koharu가 켜져 있지만 연결되지 않습니다. Koharu를 껐다 켠 뒤 다시 하세요.");
        }
    }

    public static bool IsRunning()
    {
        var ps = Process.GetProcessesByName("koharu");
        foreach (var p in ps) p.Dispose();
        return ps.Length > 0;
    }

    /// <summary>Koharu로 프로젝트 파일을 연다.</summary>
    public static void Open(string exe, string projectFile)
    {
        var psi = new ProcessStartInfo(exe) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(exe)!, Arguments = "\"" + projectFile + "\"" };
        Process.Start(psi);
    }
}
