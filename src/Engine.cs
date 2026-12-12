using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace GameSlim
{
    // 값은 Windows WOF API에 정의된 알고리즘 번호
    public enum Algo { Xpress4K = 0, Lzx = 1, Xpress8K = 2, Xpress16K = 3 }

    public class FileItem
    {
        public string Path;
        public long Size;     // 원래 크기
        public long OnDisk;   // 실제 차지하는 크기
        public bool Plain;    // 일반 파일 (링크, 클라우드, 암호화, NTFS 압축 파일이 아님)
    }

    public class ScanResult
    {
        public List<FileItem> Files = new List<FileItem>();
        public long Size, OnDisk;
        public bool DirectStorage;
        public int Unreadable;
        public bool SingleFile;   // 사용자가 직접 고른 파일 하나
        public int Unsupported;   // 클라우드, 링크, 암호화 등 압축할 수 없는 파일 수
    }

    public class JobResult
    {
        public int Done, Skipped, InUse, Denied, Failed;
        public bool Cancelled, DiskFull;
        public bool DriveUnsupported; // 드라이브가 Windows 파일 압축(WOF)을 지원하지 않음
        public ConcurrentQueue<string> Errors = new ConcurrentQueue<string>();
    }

    public static class Engine
    {
        // 이보다 작은 파일은 디스크 할당 단위 때문에 줄어들지 않는다
        const long MinSize = 8192;
        // 5% 이상 줄지 않으면 압축하지 않는다 (해제 부담만 생김)
        const double MaxUsefulRatio = 0.95;

        // 게임이 실행 중에 자주 고쳐 쓰는 파일: 쓰는 순간 압축이 풀리므로 제외
        static readonly HashSet<string> Mutable = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        { ".log", ".sav", ".save", ".ini", ".cfg", ".db", ".sqlite", ".tmp", ".dmp", ".vhd", ".vhdx" };

        #region Windows API
        const uint GENERIC_READ = 0x80000000, FILE_WRITE_ATTRIBUTES = 0x100;
        const uint FSCTL_DELETE_EXTERNAL_BACKING = 0x90314;
        const int WOF_PROVIDER_FILE = 2;

        [StructLayout(LayoutKind.Sequential)]
        struct WofInfo { public uint Algorithm; public uint Flags; }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern SafeFileHandle CreateFileW(string name, uint access, FileShare share, IntPtr sec, FileMode mode, uint flags, IntPtr template);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern uint GetCompressedFileSizeW(string name, out uint high);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool DeviceIoControl(SafeFileHandle h, uint code, IntPtr inBuf, int inLen, IntPtr outBuf, int outLen, out int ret, IntPtr ov);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool GetFileTime(SafeFileHandle h, out long c, out long a, out long w);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool SetFileTime(SafeFileHandle h, ref long c, ref long a, ref long w);
        [DllImport("kernel32.dll")]
        static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
        [DllImport("kernel32.dll")]
        static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        static extern bool QueryFullProcessImageNameW(IntPtr h, uint flags, StringBuilder name, ref int size);
        [DllImport("WofUtil.dll")]
        static extern int WofSetFileDataLocation(SafeFileHandle h, uint provider, ref WofInfo info, uint len);
        [DllImport("WofUtil.dll", CharSet = CharSet.Unicode)]
        static extern int WofIsExternalFile(string path, out bool external, out uint provider, out WofInfo info, ref uint len);
        #endregion

        static string Long(string p) { return p.StartsWith(@"\\") ? p : @"\\?\" + p; }

        static long DiskSize(string path)
        {
            uint high, low = GetCompressedFileSizeW(Long(path), out high);
            if (low == 0xFFFFFFFF && Marshal.GetLastWin32Error() != 0) return -1;
            return ((long)high << 32) | low;
        }

        // 압축된 파일이면 알고리즘, 아니면 null
        public static Algo? GetAlgo(string path)
        {
            bool ext; uint prov; WofInfo info; uint len = 8;
            int hr = WofIsExternalFile(path, out ext, out prov, out info, ref len);
            if (hr != 0 || !ext || prov != WOF_PROVIDER_FILE) return null;
            return (Algo)info.Algorithm;
        }

        // 문제가 있으면 이유를, 괜찮으면 null을 돌려준다
        public static string CheckPath(string folder)
        {
            if (!Directory.Exists(folder) && !File.Exists(folder)) return "파일이나 폴더를 찾을 수 없습니다.";
            string f = Norm(folder);
            if (f.StartsWith(@"\\")) return "네트워크 폴더는 지원하지 않습니다.";
            string root = System.IO.Path.GetPathRoot(f);
            if (f.Length <= root.Length) return "드라이브 전체는 선택할 수 없습니다. 안쪽 폴더나 파일을 골라 주세요.";

            string win = Norm(Environment.GetFolderPath(Environment.SpecialFolder.Windows));
            if (Inside(f, win)) return "Windows 시스템 파일은 압축할 수 없습니다.";
            var tooBroad = new[] {
                win,
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            };
            foreach (string b in tooBroad)
                if (b.Length > 0 && Inside(Norm(b), f)) return "범위가 너무 넓은 폴더입니다. 더 안쪽 폴더나 파일을 골라 주세요.";

            try
            {
                if (new DriveInfo(root).DriveFormat != "NTFS")
                    return "NTFS 드라이브에서만 쓸 수 있습니다. (현재: " + new DriveInfo(root).DriveFormat + ")";
            }
            catch (IOException) { return "드라이브 정보를 읽을 수 없습니다."; }
            return null;
        }

        public static string Norm(string p) { return System.IO.Path.GetFullPath(p).TrimEnd('\\'); }

        public static bool Inside(string child, string parent)
        {
            return (child + "\\").StartsWith(parent + "\\", StringComparison.OrdinalIgnoreCase);
        }

        // 폴더 안에서 실행 중인 프로그램 이름 (없으면 null)
        public static string RunningProgram(string folder)
        {
            string f = Norm(folder);
            foreach (Process p in Process.GetProcesses())
                using (p)
                {
                    IntPtr h = OpenProcess(0x1000, false, p.Id); // QUERY_LIMITED_INFORMATION
                    if (h == IntPtr.Zero) continue;
                    var sb = new StringBuilder(32768); int n = sb.Capacity;
                    bool ok = QueryFullProcessImageNameW(h, 0, sb, ref n);
                    CloseHandle(h);
                    if (ok && Inside(sb.ToString(), f)) return System.IO.Path.GetFileName(sb.ToString());
                }
            return null;
        }

        public static ScanResult Scan(string folder, CancellationToken ct)
        {
            var r = new ScanResult();
            var stack = new Stack<string>();
            const FileAttributes special = FileAttributes.ReparsePoint | FileAttributes.Compressed | FileAttributes.Encrypted
                | FileAttributes.SparseFile | FileAttributes.Offline | (FileAttributes)0x400000 /* 클라우드 전용 */;
            Action<FileInfo, string> addFile = (e, path) =>
            {
                long size = e.Length, disk = DiskSize(path);
                if (disk < 0) disk = size;
                bool plain = (e.Attributes & special) == 0;
                if (!plain) r.Unsupported++;
                r.Files.Add(new FileItem { Path = path, Size = size, OnDisk = disk, Plain = plain });
                r.Size += size; r.OnDisk += disk;
            };
            folder = Norm(folder);
            if (File.Exists(Long(folder)))
            {
                r.SingleFile = true;
                addFile(new FileInfo(Long(folder)), folder);
                return r;
            }
            stack.Push(folder);
            while (stack.Count > 0)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    foreach (var e in new DirectoryInfo(Long(stack.Pop())).EnumerateFileSystemInfos())
                    {
                        ct.ThrowIfCancellationRequested();
                        string path = e.FullName.StartsWith(@"\\?\") ? e.FullName.Substring(4) : e.FullName;
                        if ((e.Attributes & FileAttributes.Directory) != 0)
                        {
                            // 다른 곳을 가리키는 연결 폴더는 따라가지 않는다
                            if ((e.Attributes & FileAttributes.ReparsePoint) == 0) stack.Push(path);
                            continue;
                        }
                        addFile((FileInfo)e, path);
                        if (e.Name.Equals("dstorage.dll", StringComparison.OrdinalIgnoreCase)) r.DirectStorage = true;
                    }
                }
                catch (UnauthorizedAccessException) { r.Unreadable++; }
                catch (IOException) { r.Unreadable++; }
            }
            return r;
        }

        static SafeFileHandle Open(string path)
        {
            // 쓰기 공유를 막아, 작업하는 동안 다른 프로그램이 파일을 바꾸지 못하게 한다
            var h = CreateFileW(Long(path), GENERIC_READ | FILE_WRITE_ATTRIBUTES, FileShare.Read, IntPtr.Zero, FileMode.Open, 0x08000000, IntPtr.Zero);
            if (h.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error());
            return h;
        }

        static void RemoveCompression(SafeFileHandle h)
        {
            int n;
            if (!DeviceIoControl(h, FSCTL_DELETE_EXTERNAL_BACKING, IntPtr.Zero, 0, IntPtr.Zero, 0, out n, IntPtr.Zero))
            {
                int err = Marshal.GetLastWin32Error();
                if (err != 342) throw new Win32Exception(err); // 342: 원래 압축되지 않은 파일
            }
        }

        static byte[] Hash(FileStream fs, CancellationToken ct)
        {
            fs.Position = 0;
            using (var sha = SHA256.Create())
            {
                var buf = new byte[1 << 20]; int n;
                while ((n = fs.Read(buf, 0, buf.Length)) > 0)
                {
                    ct.ThrowIfCancellationRequested();
                    sha.TransformBlock(buf, 0, n, null, 0);
                }
                sha.TransformFinalBlock(buf, 0, 0);
                return sha.Hash;
            }
        }

        // 일부만 뽑아 압축해 보고 줄어들 만한 파일인지 판단한다
        static bool LooksCompressible(FileStream fs)
        {
            const int block = 65536, samples = 24;
            var buf = new byte[block];
            long read = 0, packed = 0;
            long step = Math.Max(block, fs.Length / samples);
            for (long pos = 0; pos < fs.Length; pos += step)
            {
                fs.Position = pos;
                int n = fs.Read(buf, 0, block);
                if (n == 0) break;
                using (var ms = new MemoryStream())
                {
                    using (var d = new DeflateStream(ms, CompressionLevel.Fastest, true)) d.Write(buf, 0, n);
                    packed += Math.Min(n, ms.Length);
                }
                read += n;
            }
            return read > 0 && (double)packed / read < MaxUsefulRatio;
        }

        // true: 압축함, false: 건너뜀
        static bool CompressOne(FileItem f, Algo algo, bool verify, CancellationToken ct)
        {
            Algo? now = GetAlgo(f.Path);
            if (now == algo) return false;
            using (var h = Open(f.Path))
            using (var fs = new FileStream(h, FileAccess.Read, 65536, false))
            {
                if (now == null && !LooksCompressible(fs)) return false;
                long c, a, w;
                if (!GetFileTime(h, out c, out a, out w)) throw new Win32Exception(Marshal.GetLastWin32Error());
                byte[] before = verify ? Hash(fs, ct) : null;
                ct.ThrowIfCancellationRequested();
                try
                {
                    if (now != null) RemoveCompression(h);
                    var info = new WofInfo { Algorithm = (uint)algo };
                    int hr = WofSetFileDataLocation(h, WOF_PROVIDER_FILE, ref info, 8);
                    if (hr == unchecked((int)0x80070158)) return false; // 압축 이득이 없음
                    if (hr == unchecked((int)0x80070001)) throw new DriveNotSupportedException();
                    if (hr != 0) throw new Win32Exception(hr & 0xFFFF);

                    if (verify && !before.SequenceEqual(Hash(fs, CancellationToken.None)))
                    {
                        RemoveCompression(h);
                        bool restored = before.SequenceEqual(Hash(fs, CancellationToken.None));
                        throw new InvalidDataException(restored
                            ? "검증에 실패해 원래 상태로 되돌렸습니다."
                            : "검증에 실패했습니다. 게임 런처에서 파일 무결성 검사를 해 주세요.");
                    }
                    if (DiskSize(f.Path) > f.Size * MaxUsefulRatio) { RemoveCompression(h); return false; }
                    return true;
                }
                finally { SetFileTime(h, ref c, ref a, ref w); }
            }
        }

        static bool RestoreOne(FileItem f)
        {
            if (GetAlgo(f.Path) == null) return false;
            using (var h = Open(f.Path))
            {
                long c, a, w;
                if (!GetFileTime(h, out c, out a, out w)) throw new Win32Exception(Marshal.GetLastWin32Error());
                try { RemoveCompression(h); }
                finally { SetFileTime(h, ref c, ref a, ref w); }
                return true;
            }
        }

        public static JobResult Compress(ScanResult scan, Algo algo, bool verify, Action<long, long, string> progress, CancellationToken ct)
        {
            var files = scan.Files.Where(f => f.Plain && f.Size >= MinSize
                && (scan.SingleFile || !Mutable.Contains(System.IO.Path.GetExtension(f.Path)))); // 직접 고른 파일은 종류를 가리지 않는다
            return Run(files, f => CompressOne(f, algo, verify, ct), progress, ct);
        }

        public static JobResult Restore(ScanResult scan, Action<long, long, string> progress, CancellationToken ct)
        {
            return Run(scan.Files.Where(f => f.Plain), RestoreOne, progress, ct);
        }

        // 되돌리는 데 더 필요한 공간
        public static long RestoreSpace(ScanResult scan)
        {
            return scan.Files.Where(f => f.Plain).Sum(f => Math.Max(0, f.Size - f.OnDisk));
        }

        class DriveNotSupportedException : Exception { }

        // Windows 오류 번호. 없으면 0
        static int ErrorCode(Exception ex)
        {
            var w = ex as Win32Exception;
            if (w != null) return w.NativeErrorCode;
            return (ex.HResult & 0xFFFF0000) == 0x80070000 ? ex.HResult & 0xFFFF : 0;
        }

        // Windows 오류를 쉬운 말로 바꾼다. 모르는 오류는 찾아볼 수 있게 번호를 함께 보여 준다
        public static string Explain(int code, string message)
        {
            switch (code)
            {
                case 0: return message;
                case 2: case 3: return "파일을 찾을 수 없습니다.";
                case 5: return "파일을 바꿀 권한이 없습니다.";
                case 19: return "쓰기 금지된 드라이브입니다.";
                case 21: case 55: case 433: case 1167: return "드라이브 연결이 끊겼습니다. 연결을 확인해 주세요.";
                case 23: case 1117: case 1392: case 1393: return "드라이브에서 파일을 제대로 읽지 못했습니다. 드라이브 속성 > 도구 > 오류 검사를 해 주세요.";
                case 32: case 33: case 1224: return "다른 프로그램이 쓰고 있는 파일입니다.";
                case 112: return "디스크 공간이 부족합니다.";
                default: return "처리하지 못했습니다. (Windows 오류 " + code + ": " + message + ")";
            }
        }

        static JobResult Run(IEnumerable<FileItem> source, Func<FileItem, bool> work, Action<long, long, string> progress, CancellationToken ct)
        {
            // 작은 파일부터 처리해서 큰 파일에 필요한 임시 공간을 먼저 확보한다
            var files = source.OrderBy(f => f.Size).ToList();
            long total = files.Sum(f => f.Size), done = 0;
            var r = new JobResult();
            var opt = new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Math.Min(8, Environment.ProcessorCount / 2)) };
            Parallel.ForEach(Partitioner.Create(files, EnumerablePartitionerOptions.NoBuffering), opt, (f, state) =>
            {
                if (ct.IsCancellationRequested || r.DiskFull || r.DriveUnsupported) { state.Stop(); return; }
                progress(Interlocked.Read(ref done), total, f.Path);
                try
                {
                    if (work(f)) Interlocked.Increment(ref r.Done); else Interlocked.Increment(ref r.Skipped);
                }
                catch (OperationCanceledException) { }
                catch (DriveNotSupportedException) { r.DriveUnsupported = true; } // 나머지 파일도 모두 같은 이유로 실패하므로 멈춘다
                catch (Exception ex)
                {
                    int code = ErrorCode(ex);
                    switch (code)
                    {
                        case 2: case 3: Interlocked.Increment(ref r.Skipped); break; // 그사이 지워진 파일
                        case 5: Interlocked.Increment(ref r.Denied); break;
                        case 32: case 33: case 1224: Interlocked.Increment(ref r.InUse); break;
                        case 112: r.DiskFull = true; break;
                        default: Interlocked.Increment(ref r.Failed); break;
                    }
                    r.Errors.Enqueue(f.Path + " : " + Explain(code, ex.Message));
                }
                progress(Interlocked.Add(ref done, f.Size), total, f.Path);
            });
            r.Cancelled = ct.IsCancellationRequested;
            return r;
        }
    }
}
