using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace GameSlim
{
    public class Game
    {
        public string Name, Folder, Source; // Folder: 폴더 또는 파일 하나의 경로
    }

    // 설치된 게임을 런처 기록에서 찾는다
    public static class GameFinder
    {
        static readonly string SavedList = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GameSlim", "folders.txt");

        public static List<Game> FindAll()
        {
            var all = new List<Game>();
            foreach (Func<IEnumerable<Game>> finder in new Func<IEnumerable<Game>>[] { Steam, Epic, Gog, Riot, Saved })
            {
                try { all.AddRange(finder()); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                catch (System.Security.SecurityException) { }
            }
            return all.Where(g => Directory.Exists(g.Folder) || File.Exists(g.Folder))
                .GroupBy(g => Engine.Norm(g.Folder), StringComparer.OrdinalIgnoreCase)
                .Select(g => g.First()).OrderBy(g => g.Name).ToList();
        }

        static string Vdf(string text, string key)
        {
            var m = Regex.Match(text, "\"" + key + "\"\\s+\"((?:[^\"\\\\]|\\\\.)*)\"", RegexOptions.IgnoreCase);
            return m.Success ? Regex.Replace(m.Groups[1].Value, @"\\(.)", "$1") : null;
        }

        static IEnumerable<Game> Steam()
        {
            var list = new List<Game>();
            string steam = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string;
            if (steam == null) return list;
            var libs = new List<string> { steam };
            string vdf = Path.Combine(steam, @"steamapps\libraryfolders.vdf");
            if (File.Exists(vdf))
                foreach (Match m in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\""))
                    libs.Add(m.Groups[1].Value.Replace(@"\\", @"\"));
            foreach (string lib in libs)
            {
                string apps = Path.Combine(lib, "steamapps");
                if (!Directory.Exists(apps)) continue;
                foreach (string acf in Directory.GetFiles(apps, "appmanifest_*.acf"))
                {
                    string t = File.ReadAllText(acf), dir = Vdf(t, "installdir");
                    if (string.IsNullOrEmpty(dir)) continue;
                    list.Add(new Game { Name = Vdf(t, "name") ?? dir, Folder = Path.Combine(apps, "common", dir), Source = "Steam" });
                }
            }
            return list;
        }

        static string Json(string text, string key)
        {
            var m = Regex.Match(text, "\"" + key + "\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"");
            return m.Success ? Regex.Unescape(m.Groups[1].Value.Replace("\\/", "/")) : null;
        }

        static IEnumerable<Game> Epic()
        {
            var list = new List<Game>();
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"Epic\EpicGamesLauncher\Data\Manifests");
            if (!Directory.Exists(dir)) return list;
            foreach (string f in Directory.GetFiles(dir, "*.item"))
            {
                string t = File.ReadAllText(f), loc = Json(t, "InstallLocation");
                if (!string.IsNullOrEmpty(loc))
                    list.Add(new Game { Name = Json(t, "DisplayName") ?? Path.GetFileName(loc), Folder = loc, Source = "Epic" });
            }
            return list;
        }

        static IEnumerable<Game> Gog()
        {
            var list = new List<Game>();
            using (var root = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\GOG.com\Games"))
            {
                if (root == null) return list;
                foreach (string id in root.GetSubKeyNames())
                    using (var k = root.OpenSubKey(id))
                    {
                        string p = k.GetValue("path") as string;
                        if (!string.IsNullOrEmpty(p))
                            list.Add(new Game { Name = k.GetValue("gameName") as string ?? Path.GetFileName(p), Folder = p, Source = "GOG" });
                    }
            }
            return list;
        }

        static IEnumerable<Game> Riot()
        {
            var list = new List<Game>();
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"Riot Games\Metadata");
            if (!Directory.Exists(dir)) return list;
            foreach (string f in Directory.GetFiles(dir, "*.product_settings.yaml", SearchOption.AllDirectories))
            {
                var m = Regex.Match(File.ReadAllText(f), "product_install_full_path:\\s*\"([^\"]+)\"");
                if (!m.Success) continue;
                string p = m.Groups[1].Value.Replace('/', '\\').TrimEnd('\\');
                string name = Path.GetFileName(p);
                if (name.Equals("live", StringComparison.OrdinalIgnoreCase)) name = Path.GetFileName(Path.GetDirectoryName(p));
                list.Add(new Game { Name = name, Folder = p, Source = "Riot" });
            }
            return list;
        }

        static IEnumerable<Game> Saved()
        {
            if (!File.Exists(SavedList)) return new Game[0];
            return File.ReadAllLines(SavedList).Where(l => l.Trim().Length > 0)
                .Select(l => new Game { Name = Path.GetFileName(l.TrimEnd('\\')), Folder = l, Source = "직접 추가" }).ToList();
        }

        public static void Save(IEnumerable<string> folders)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SavedList));
            File.WriteAllLines(SavedList, folders, Encoding.UTF8);
        }
    }
}
