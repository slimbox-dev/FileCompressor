using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Threading;
using GameSlim;

[assembly: TargetFramework(".NETFramework,Version=v4.7.2")]

// 사용법: EngineTest.exe <새로 만들 시험 폴더>
static class EngineTest
{
    static int fails;
    static void Check(string name, bool ok)
    {
        Console.WriteLine((ok ? "[통과] " : "[실패] ") + name);
        if (!ok) fails++;
    }

    static string Sha(string p)
    {
        using (var s = SHA256.Create()) using (var f = File.OpenRead(p)) return BitConverter.ToString(s.ComputeHash(f));
    }

    static Dictionary<string, string> Snapshot(string dir)
    {
        return Engine.Scan(dir, CancellationToken.None).Files.ToDictionary(f => f.Path,
            f => Sha(f.Path) + File.GetLastWriteTimeUtc(f.Path).Ticks + (File.GetAttributes(f.Path) & ~FileAttributes.Archive)); // Archive: NTFS가 켜는 백업용 표시, 실행과 무관
    }

    static bool Same(Dictionary<string, string> a, Dictionary<string, string> b)
    {
        return a.Count == b.Count && a.All(x => b.ContainsKey(x.Key) && b[x.Key] == x.Value);
    }

    static double ReadSpeed(string path) // MB/s, 캐시를 거치지 않음
    {
        var buf = new byte[1 << 20]; long total = 0; int n;
        var sw = Stopwatch.StartNew();
        using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, (FileOptions)0x20000000))
            while ((n = f.Read(buf, 0, buf.Length)) > 0) total += n;
        return total / 1048576.0 / sw.Elapsed.TotalSeconds;
    }

    static int Main(string[] args)
    {
        string dir = args[0];
        if (Directory.Exists(dir)) { Console.WriteLine("이미 있는 폴더입니다."); return 2; }
        Directory.CreateDirectory(dir);
        string sys = Environment.SystemDirectory;
        string exe = Path.Combine(dir, "game.exe"), big = Path.Combine(dir, "data.pak"), rnd = Path.Combine(dir, "video.bin");
        string ro = Path.Combine(dir, "readonly.dat"), busy = Path.Combine(dir, "busy.dat"), log = Path.Combine(dir, "game.log");
        string deep = dir; while (deep.Length < 300) deep = Path.Combine(deep, "긴 폴더 이름 long folder name");
        Directory.CreateDirectory(@"\\?\" + deep);
        string lng = Path.Combine(deep, "asset.dat");

        File.Copy(Path.Combine(sys, "PING.EXE"), exe);
        // 압축 여지가 있는 실제 데이터 약 400MB
        using (var o = File.Create(big))
            foreach (string f in Directory.GetFiles(sys, "*.dll"))
            {
                try { var b = File.ReadAllBytes(f); o.Write(b, 0, b.Length); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                if (o.Length > 400L << 20) break;
            }
        var r = new byte[20 << 20]; new Random(1).NextBytes(r); File.WriteAllBytes(rnd, r);
        var text = Enumerable.Range(0, 1 << 20).Select(i => (byte)(i / 100)).ToArray();
        foreach (string p in new[] { ro, busy, log }) File.WriteAllBytes(p, text);
        File.WriteAllBytes(@"\\?\" + lng, text);
        foreach (string p in new[] { exe, big, ro }) File.SetLastWriteTimeUtc(p, new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc));
        File.SetAttributes(ro, FileAttributes.ReadOnly);

        var original = Snapshot(dir);
        ReadSpeed(big);
        double plain = new[] { ReadSpeed(big), ReadSpeed(big), ReadSpeed(big) }.Max();
        Console.WriteLine("압축 전 읽기 속도 {0:0} MB/s", plain);

        foreach (Algo a in new[] { Algo.Xpress4K, Algo.Xpress8K, Algo.Xpress16K, Algo.Lzx })
        {
            JobResult j;
            var sw = Stopwatch.StartNew();
            using (File.Open(busy, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))
                j = Engine.Compress(Engine.Scan(dir, CancellationToken.None), a, true, (x, y, z) => { }, CancellationToken.None);
            sw.Stop();
            foreach (string e in j.Errors) Console.WriteLine("   " + e);
            var s = Engine.Scan(dir, CancellationToken.None);
            ReadSpeed(big);
            double v = new[] { ReadSpeed(big), ReadSpeed(big), ReadSpeed(big) }.Max();
            Console.WriteLine("{0}: {1:0}MB -> {2:0}MB, 작업 {3:0.0}초, 읽기 {4:0} MB/s", a, s.Size / 1048576.0, s.OnDisk / 1048576.0, sw.Elapsed.TotalSeconds, v);
            Check(a + " 실제로 압축됨", Engine.GetAlgo(big) == a && Engine.GetAlgo(exe) == a && s.OnDisk < s.Size * 0.9);
            Check(a + " 내용/수정 날짜/속성 그대로", Same(original, Snapshot(dir)));
            Check(a + " 사용 중 파일은 건드리지 않음", j.InUse == 1 && Engine.GetAlgo(busy) == null);
            Check(a + " 읽기 전용, 긴 경로 처리", Engine.GetAlgo(ro) == a && s.Files.Any(f => f.Path == lng && f.OnDisk < f.Size));
            Check(a + " 줄지 않는 파일과 로그 제외", Engine.GetAlgo(rnd) == null && Engine.GetAlgo(log) == null);
            Check(a + " 다른 오류 없음", j.Failed == 0 && j.Denied == 0);
        }

        using (var p = Process.Start(new ProcessStartInfo(exe, "-n 3 127.0.0.1") { UseShellExecute = false, RedirectStandardOutput = true }))
        {
            Check("압축된 exe가 실행되고, 실행 중임을 감지", Engine.RunningProgram(dir) == "game.exe");
            p.StandardOutput.ReadToEnd(); p.WaitForExit();
            Check("압축된 exe 정상 종료", p.ExitCode == 0);
        }

        // 게임 업데이트처럼 압축된 파일을 고쳐 쓰기
        using (var f = File.Open(big, FileMode.Open, FileAccess.ReadWrite)) { f.Position = 12345; f.WriteByte(77); }
        using (var f = File.OpenRead(big)) { f.Position = 12345; Check("압축된 파일도 수정 가능", f.ReadByte() == 77); }
        original = Snapshot(dir);

        var cts = new CancellationTokenSource(); cts.Cancel();
        Check("중지 동작", Engine.Compress(Engine.Scan(dir, CancellationToken.None), Algo.Xpress4K, true, (x, y, z) => { }, cts.Token).Done == 0);

        Engine.Compress(Engine.Scan(dir, CancellationToken.None), Algo.Xpress8K, true, (x, y, z) => { }, CancellationToken.None);
        var back = Engine.Restore(Engine.Scan(dir, CancellationToken.None), (x, y, z) => { }, CancellationToken.None);
        var end = Engine.Scan(dir, CancellationToken.None);
        Check("원래대로 되돌리기", back.Done > 0 && back.Failed == 0 && end.Files.All(f => Engine.GetAlgo(f.Path) == null) && end.OnDisk >= end.Size && Same(original, Snapshot(dir)));

        Check("시스템/광범위 폴더 거부", new[] { @"C:\", @"C:\Windows", @"C:\Windows\System32", @"C:\Program Files", @"C:\Users", Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) }
            .All(p => Engine.CheckPath(p) != null));
        Check("일반 폴더 허용", Engine.CheckPath(dir) == null);

        // 파일 하나만 골라 압축: 로그처럼 폴더 압축에서 빠지는 종류도 되고, 옆 파일은 그대로여야 한다
        Check("낱개 파일 허용, 시스템 파일 거부", Engine.CheckPath(log) == null && Engine.CheckPath(Path.Combine(sys, "shell32.dll")) != null);
        foreach (string one in new[] { log, lng })
        {
            Engine.Compress(Engine.Scan(one, CancellationToken.None), Algo.Xpress8K, true, (x, y, z) => { }, CancellationToken.None);
            var all = Engine.Scan(dir, CancellationToken.None);
            Check("고른 파일만 압축: " + Path.GetFileName(one), all.Files.All(f => (f.OnDisk < f.Size) == (f.Path == one)) && Same(original, Snapshot(dir)));
            Engine.Restore(Engine.Scan(one, CancellationToken.None), (x, y, z) => { }, CancellationToken.None);
            Check("고른 파일 되돌리기: " + Path.GetFileName(one), Engine.Scan(one, CancellationToken.None).OnDisk >= text.Length && Same(original, Snapshot(dir)));
        }

        File.SetAttributes(ro, FileAttributes.Normal);
        Directory.Delete(@"\\?\" + dir, true);
        Console.WriteLine(fails == 0 ? "모두 통과" : fails + "개 실패");
        return fails;
    }
}
