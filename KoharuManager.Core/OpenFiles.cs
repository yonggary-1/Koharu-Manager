using System.Runtime.InteropServices;

namespace KoharuManager.Core;

/// <summary>
/// 어떤 파일을 어느 프로그램이 쥐고 있는지 윈도(Restart Manager)에 묻는다.
/// Koharu MCP는 열린 .khr 파일 경로를 주지 않으므로, projects 폴더의 .khr 중 Koharu가 쥔 것을 찾는 데 쓴다.
/// </summary>
public static class OpenFiles
{
    [StructLayout(LayoutKind.Sequential)]
    struct UniqueProcess { public int ProcessId; public System.Runtime.InteropServices.ComTypes.FILETIME StartTime; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct ProcessInfo
    {
        public UniqueProcess Process;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string AppName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string ServiceName;
        public int AppType; public int AppStatus; public int SessionId;
        [MarshalAs(UnmanagedType.Bool)] public bool Restartable;
    }

    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)] static extern int RmStartSession(out uint handle, int flags, string key);
    [DllImport("rstrtmgr.dll")] static extern int RmEndSession(uint handle);
    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    static extern int RmRegisterResources(uint handle, uint nFiles, string[] files, uint nApps, UniqueProcess[]? apps, uint nServices, string[]? services);
    [DllImport("rstrtmgr.dll")]
    static extern int RmGetList(uint handle, out uint needed, ref uint count, [In, Out] ProcessInfo[]? info, ref uint reasons);

    /// <summary>파일을 쥔 프로세스 번호들. 못 물으면 빈 목록.</summary>
    public static List<int> Holders(string path)
    {
        var res = new List<int>();
        if (!OperatingSystem.IsWindows() || RmStartSession(out var h, 0, Guid.NewGuid().ToString()) != 0) return res;
        try
        {
            if (RmRegisterResources(h, 1, new[] { path }, 0, null, 0, null) != 0) return res;
            uint need = 0, n = 0, why = 0;
            RmGetList(h, out need, ref n, null, ref why);
            if (need == 0) return res;
            var arr = new ProcessInfo[need]; n = need;
            if (RmGetList(h, out need, ref n, arr, ref why) != 0) return res;
            for (int i = 0; i < n; i++) res.Add(arr[i].Process.ProcessId);
        }
        finally { RmEndSession(h); }
        return res;
    }

    static bool IsKoharu(int pid)
    {
        try { return string.Equals(System.Diagnostics.Process.GetProcessById(pid).ProcessName, "koharu", StringComparison.OrdinalIgnoreCase); }
        catch { return false; }
    }

    // ---------- Koharu가 연 파일을 직접 묻기 ----------
    // Koharu는 열린 프로젝트의 파일 경로를 바깥에 알려 주지 않고, 프로젝트는 Koharu의 projects 폴더 밖(바탕 화면 등)에도 있다.
    // 그래서 koharu 프로세스가 쥔 파일 핸들을 윈도에 물어 .khr을 찾는다(같은 사용자 프로세스라 관리자 권한은 필요 없다).

    [StructLayout(LayoutKind.Sequential)]
    struct HandleEntry
    {
        public IntPtr Object; public IntPtr UniqueProcessId; public IntPtr HandleValue;
        public uint GrantedAccess; public ushort CreatorBackTraceIndex; public ushort ObjectTypeIndex;
        public uint HandleAttributes; public uint Reserved;
    }

    [DllImport("ntdll.dll")] static extern int NtQuerySystemInformation(int cls, IntPtr buf, int len, out int ret);
    [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool DuplicateHandle(IntPtr srcProc, IntPtr src, IntPtr dstProc, out IntPtr dst, uint access, bool inherit, uint options);
    [DllImport("kernel32.dll")] static extern uint GetFileType(IntPtr h);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern uint GetFinalPathNameByHandle(IntPtr h, System.Text.StringBuilder buf, uint len, uint flags);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr CreateFile(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

    /// <summary>폴더의 실제 경로: 정션·심볼릭 링크·subst 드라이브를 풀고, 연결한 네트워크 드라이브는 \\서버\공유로 준다. 알아내지 못하면 받은 그대로.</summary>
    public static string RealDir(string dir)
    {
        if (!OperatingSystem.IsWindows()) return dir;
        var h = CreateFile(dir, 0, 7, IntPtr.Zero, 3, 0x02000000, IntPtr.Zero);   // 읽지 않고 이름만, 모두 공유, 있는 것만, 폴더 열기
        if (h == new IntPtr(-1)) return dir;
        try
        {
            var sb = new System.Text.StringBuilder(1024);
            uint n = GetFinalPathNameByHandle(h, sb, (uint)sb.Capacity, 0);
            return n == 0 || n >= sb.Capacity ? dir : Plain(sb.ToString());
        }
        finally { CloseHandle(h); }
    }

    static string Plain(string p) => p.StartsWith(@"\\?\UNC\") ? @"\\" + p[8..] : p.StartsWith(@"\\?\") ? p[4..] : p;

    /// <summary>koharu 프로세스들이 쥔 .khr 파일들(전체 경로). 못 물으면(또는 5초 안에 끝나지 않으면) 빈 목록.</summary>
    public static List<string> KoharuHeldProjects()
    {
        var t = Task.Run(HeldProjectsCore);
        return t.Wait(TimeSpan.FromSeconds(5)) ? t.Result : new List<string>();
    }

    static List<string> HeldProjectsCore()
    {
        var res = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!OperatingSystem.IsWindows()) return res.ToList();
        var pids = System.Diagnostics.Process.GetProcessesByName("koharu").Select(p => p.Id).ToHashSet();
        if (pids.Count == 0) return res.ToList();
        int len = 1 << 22; IntPtr buf = IntPtr.Zero;
        try
        {
            while (true)
            {
                buf = Marshal.AllocHGlobal(len);
                int st = NtQuerySystemInformation(64, buf, len, out int need);   // SystemExtendedHandleInformation
                if (st == 0) break;
                Marshal.FreeHGlobal(buf); buf = IntPtr.Zero;
                if (st != unchecked((int)0xC0000004) || len > (1 << 30)) return res.ToList();   // 길이 모자람이 아니면 포기
                len = Math.Max(len * 2, need + (1 << 20));
            }
            long count = Marshal.ReadIntPtr(buf).ToInt64();
            int size = Marshal.SizeOf<HandleEntry>(), head = IntPtr.Size * 2;
            var procs = new Dictionary<int, IntPtr>();
            var me = GetCurrentProcess();
            var sb = new System.Text.StringBuilder(1024);
            try
            {
                for (long i = 0; i < count; i++)
                {
                    var e = Marshal.PtrToStructure<HandleEntry>(buf + head + (int)(i * size));
                    int pid = (int)e.UniqueProcessId.ToInt64();
                    if (!pids.Contains(pid)) continue;
                    if (!procs.TryGetValue(pid, out var ph)) procs[pid] = ph = OpenProcess(0x0040, false, pid);   // PROCESS_DUP_HANDLE
                    if (ph == IntPtr.Zero) continue;
                    if (!DuplicateHandle(ph, e.HandleValue, me, out var dup, 0, false, 2)) continue;   // DUPLICATE_SAME_ACCESS
                    try
                    {
                        if (GetFileType(dup) != 1) continue;   // 디스크 파일만(파이프는 이름을 물으면 멈출 수 있다)
                        sb.Clear();
                        uint n = GetFinalPathNameByHandle(dup, sb, (uint)sb.Capacity, 0);
                        if (n == 0 || n >= sb.Capacity) continue;
                        var p = Plain(sb.ToString());
                        if (p.EndsWith(".khr", StringComparison.OrdinalIgnoreCase)) res.Add(p);
                    }
                    finally { CloseHandle(dup); }
                }
            }
            finally { foreach (var ph in procs.Values) if (ph != IntPtr.Zero) CloseHandle(ph); }
        }
        catch { }
        finally { if (buf != IntPtr.Zero) Marshal.FreeHGlobal(buf); }
        return res.ToList();
    }

    /// <summary>파일을 Koharu가 쥐고 있는지.</summary>
    public static bool HeldByKoharu(string path) => Holders(path).Any(IsKoharu);

    /// <summary>projectsDir의 .khr 중 Koharu가 쥐고 있는 파일들(보통 하나).</summary>
    public static List<string> KoharuOpen(string projectsDir)
    {
        if (!Directory.Exists(projectsDir)) return new();
        // "*.khr"은 .khr-wal도 고르므로 끝을 다시 본다
        return Directory.GetFiles(projectsDir, "*.khr").Where(f => f.EndsWith(".khr", StringComparison.OrdinalIgnoreCase)).Where(HeldByKoharu).ToList();
    }
}
