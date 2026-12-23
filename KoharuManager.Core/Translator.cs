using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Text;
using System.Text.Json.Nodes;

namespace KoharuManager.Core;

/// <summary>모델마다 번역용 llama-server를 띄우고 끈다. 번역은 Engine이 한다.</summary>
public sealed class Translator
{
    readonly Settings _s;
    public Translator(Settings s) => _s = s;

    static bool PortBusy(int port) =>
        IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(e => e.Port == port);

    /// <summary>시험용 서버를 띄운다. 이 도구가 띄운 프로세스만 돌려준다(끌 때 이것만 끈다).</summary>
    public async Task<Process> StartServer(ModelEntry m, string logPath, CancellationToken ct)
    {
        if (!File.Exists(_s.LlamaServer)) throw new FileNotFoundException("llama-server가 없음", _s.LlamaServer);
        if (!File.Exists(m.File)) throw new FileNotFoundException($"{m.Name} 모델 파일이 없음", m.File);
        if (PortBusy(_s.Port)) throw new InvalidOperationException($"{_s.Port}번 포트를 이미 다른 프로그램이 쓰고 있음");
        var psi = new ProcessStartInfo(_s.LlamaServer)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardError = true, RedirectStandardOutput = true,
        };
        foreach (var a in new[] { "-m", m.File, "--host", "127.0.0.1", "--port", _s.Port.ToString(), "-c", _s.Context.ToString(), "-np", _s.Parallel.ToString() })
            psi.ArgumentList.Add(a);
        foreach (var a in SplitArgs(_s.ServerArgs + " " + m.ExtraArgs)) psi.ArgumentList.Add(a);
        var p = Process.Start(psi) ?? throw new InvalidOperationException("llama-server를 띄우지 못함");
        var log = new StreamWriter(logPath, false, new UTF8Encoding(false)) { AutoFlush = true };
        p.ErrorDataReceived += (_, e) => { if (e.Data != null) lock (log) log.WriteLine(e.Data); };
        p.OutputDataReceived += (_, e) => { if (e.Data != null) lock (log) log.WriteLine(e.Data); };
        p.Exited += (_, _) => { lock (log) log.Dispose(); };
        p.EnableRaisingEvents = true;
        p.BeginErrorReadLine(); p.BeginOutputReadLine();
        // 준비를 기다리는 사이 멈춤·실패하면 띄운 서버를 내린다(2026-12-17: 서버가 뜨는 도중 번역을 멈추면 서버가 남아
        // 다음 번역이 "포트를 이미 다른 프로그램이 쓰고 있음"으로 실패했다. 부르는 쪽은 서버를 받지 못해 내릴 수 없음).
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
            var until = DateTime.Now.AddMinutes(6);
            while (DateTime.Now < until)
            {
                ct.ThrowIfCancellationRequested();
                if (p.HasExited) throw new InvalidOperationException($"llama-server가 꺼짐(종료 코드 {p.ExitCode}). 기록: {logPath}");
                try
                {
                    var j = JsonNode.Parse(await http.GetStringAsync($"http://127.0.0.1:{_s.Port}/health", ct));
                    if (j?["status"]?.GetValue<string>() == "ok") return p;
                }
                catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested) { }
                await Task.Delay(1500, ct);
            }
            throw new TimeoutException("llama-server가 6분 안에 준비되지 않음");
        }
        catch { StopServer(p); throw; }
    }

    public static void StopServer(Process? p)
    {
        if (p == null) return;
        try { if (!p.HasExited) { p.Kill(true); p.WaitForExit(10000); } } catch { }
    }

    static IEnumerable<string> SplitArgs(string s) => s.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>블록 원문을 줄로 바꾼다. 줄바꿈은 빼고 이어 붙인다(일본어는 띄어쓰기가 없음).</summary>
    public static string ToLine(string source) => source.Replace("\r", "").Replace("\n", "").Trim();

}
