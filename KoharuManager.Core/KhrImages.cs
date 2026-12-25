using System.Runtime.InteropServices;
using System.Text;

namespace KoharuManager.Core;

/// <summary>
/// Koharu 프로젝트 파일(.khr, SQLite)에서 쪽 원본 그림을 꺼낸다. 쪽의 background.file(해시)이 blobs 표의 열쇠다
/// (2026-12-17 확인: 15쪽은 2040×2880 WebP). Windows에 들어 있는 winsqlite3.dll을 쓴다(따로 받는 것 없음).
/// Koharu가 쥐고 있는 파일을 건드리지 않게, 파일과 -wal을 사본으로 떠서 읽는다.
/// </summary>
public static class KhrImages
{
    const string Lib = "winsqlite3";
    [DllImport(Lib)] static extern int sqlite3_open_v2(byte[] filename, out IntPtr db, int flags, IntPtr vfs);
    [DllImport(Lib)] static extern int sqlite3_close(IntPtr db);
    [DllImport(Lib)] static extern int sqlite3_prepare_v2(IntPtr db, byte[] sql, int n, out IntPtr stmt, IntPtr tail);
    [DllImport(Lib)] static extern int sqlite3_bind_text(IntPtr stmt, int i, byte[] text, int n, IntPtr destructor);
    [DllImport(Lib)] static extern int sqlite3_step(IntPtr stmt);
    [DllImport(Lib)] static extern IntPtr sqlite3_column_blob(IntPtr stmt, int col);
    [DllImport(Lib)] static extern int sqlite3_column_bytes(IntPtr stmt, int col);
    [DllImport(Lib)] static extern int sqlite3_finalize(IntPtr stmt);

    static byte[] Z(string s) => Encoding.UTF8.GetBytes(s + "\0");

    /// <summary>프로젝트 파일(-wal 포함)을 dir에 사본으로 뜬다. 사본 경로를 돌려준다.</summary>
    public static string CopyProject(string file, string dir)
    {
        Directory.CreateDirectory(dir);
        var copy = Path.Combine(dir, "project.khr");
        foreach (var sfx in new[] { "", "-wal", "-shm" })
        {
            var dst = copy + sfx;
            if (File.Exists(dst)) File.Delete(dst);
            if (File.Exists(file + sfx))
            {
                // Koharu가 열어 둔 파일도 읽을 수 있게 공유 읽기로 복사
                using var src = new FileStream(file + sfx, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var o = File.Create(dst);
                src.CopyTo(o);
            }
        }
        return copy;
    }

    /// <summary>사본 프로젝트에서 해시들의 그림 바이트를 읽는다. 없는 해시는 빠진다.</summary>
    public static Dictionary<string, byte[]> Read(string copy, IEnumerable<string> hashes)
    {
        var res = new Dictionary<string, byte[]>();
        if (sqlite3_open_v2(Z(copy), out var db, 2 /* READWRITE: 사본이라 -wal을 읽으려면 쓰기로 연다 */, IntPtr.Zero) != 0)
        {
            sqlite3_close(db);
            throw new InvalidOperationException("프로젝트 파일 사본을 열지 못했습니다");
        }
        try
        {
            if (sqlite3_prepare_v2(db, Z("select bytes from blobs where hash = ?1"), -1, out var st, IntPtr.Zero) != 0)
                throw new InvalidOperationException("프로젝트 파일에 그림 표가 없습니다(Koharu 형식이 바뀌었을 수 있음)");
            try
            {
                foreach (var h in hashes.Distinct())
                {
                    if (h == null) continue;
                    sqlite3_bind_text(st, 1, Z(h), -1, new IntPtr(-1));
                    if (sqlite3_step(st) == 100)
                    {
                        int n = sqlite3_column_bytes(st, 0);
                        var p = sqlite3_column_blob(st, 0);
                        var b = new byte[n];
                        if (n > 0) Marshal.Copy(p, b, 0, n);
                        res[h] = b;
                    }
                    ResetStmt(st);
                }
            }
            finally { sqlite3_finalize(st); }
        }
        finally { sqlite3_close(db); }
        return res;
    }

    [DllImport(Lib)] static extern int sqlite3_reset(IntPtr stmt);
    static void ResetStmt(IntPtr st) => sqlite3_reset(st);

    /// <summary>그림 바이트의 확장자(Koharu import가 알아보게).</summary>
    public static string Ext(byte[] b)
    {
        if (b.Length > 12 && b[0] == 'R' && b[1] == 'I' && b[2] == 'F' && b[3] == 'F' && b[8] == 'W' && b[9] == 'E' && b[10] == 'B' && b[11] == 'P') return ".webp";
        if (b.Length > 4 && b[0] == 0x89 && b[1] == 'P' && b[2] == 'N' && b[3] == 'G') return ".png";
        if (b.Length > 3 && b[0] == 0xFF && b[1] == 0xD8) return ".jpg";
        if (b.Length > 12 && b[4] == 'f' && b[5] == 't' && b[6] == 'y' && b[7] == 'p') return ".avif";
        if (b.Length > 2 && b[0] == 0xFF && b[1] == 0x0A) return ".jxl";
        if (b.Length > 12 && b[4] == 'J' && b[5] == 'X' && b[6] == 'L') return ".jxl";
        return ".png";
    }
}
