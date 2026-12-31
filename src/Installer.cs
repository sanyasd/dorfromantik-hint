// DorfromantikHint one-file installer (C# 5, .NET Framework, winexe).
// Embeds the plugin DLL and a known-good BepInEx 5 Mono bundle (core + Doorstop +
// winhttp + unstripped_corlib for Dorfromantik's stripped Mono runtime).
// Run from ANY directory: finds the game via Steam registry / libraryfolders.vdf,
// or asks the user for the folder containing Dorfromantik.exe.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using Microsoft.Win32;

static class Installer
{
    const string Title = "Dorfromantik Hint — установщик";

    static string forcedDir;
    static bool silent;

    [STAThread]
    static int Main(string[] args)
    {
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--silent") silent = true;
            else if (args[i] == "--dir" && i + 1 < args.Length) { forcedDir = args[i + 1]; i++; }
        }
        try
        {
            string gameDir = forcedDir ?? FindGameDir();
            if (gameDir == null)
            {
                if (!silent)
                    MessageBox.Show("Не удалось найти папку Dorfromantik.\nНужна папка, в которой лежит Dorfromantik.exe.",
                        Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return 1;
            }
            if (Process.GetProcessesByName("Dorfromantik").Length > 0)
            {
                if (!silent)
                    MessageBox.Show("Dorfromantik запущена.\nЗакройте игру и запустите установщик ещё раз.",
                        Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return 2;
            }

            bool hasBepInEx = File.Exists(Path.Combine(gameDir, "winhttp.dll"))
                && File.Exists(Path.Combine(gameDir, "doorstop_config.ini"))
                && File.Exists(Path.Combine(gameDir, @"BepInEx\core\BepInEx.Preloader.dll"))
                && Directory.Exists(Path.Combine(gameDir, "unstripped_corlib"));

            if (!hasBepInEx)
                ExtractZipResource("bepinex_bundle.zip", gameDir);

            string pluginDir = Path.Combine(gameDir, @"BepInEx\plugins\DorfromantikHint");
            Directory.CreateDirectory(pluginDir);
            string pluginPath = Path.Combine(pluginDir, "DorfromantikHint.dll");
            WriteResourceToFile("PluginDll", pluginPath);

            if (!silent)
                MessageBox.Show("Готово: плагин установлен.\n\n" + pluginPath
                    + "\n\nЗапускайте Dorfromantik. Подсказки: G — метки 1..9, H — показать метки, Z — прогноз для клетки под курсором, J — вкл/выкл.",
                    Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return 0;
        }
        catch (Exception e)
        {
            if (!silent)
                MessageBox.Show("Ошибка установки:\n" + e.Message, Title, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 3;
        }
    }

    static string FindGameDir()
    {
        // 1) next to the installer / current working directory
        string[] local = { AppDomain.CurrentDomain.BaseDirectory, Environment.CurrentDirectory };
        for (int i = 0; i < local.Length; i++)
        {
            string d = local[i];
            if (string.IsNullOrEmpty(d)) continue;
            if (File.Exists(Path.Combine(d, "Dorfromantik.exe"))) return d;
            string sub = Path.Combine(d, @"steamapps\common\Dorfromantik");
            if (File.Exists(Path.Combine(sub, "Dorfromantik.exe"))) return sub;
        }

        // 2) Steam registry (HKCU / HKLM WOW6432Node), then libraryfolders.vdf
        List<string> steamRoots = new List<string>();
        try
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam"))
            {
                if (k != null)
                {
                    object v = k.GetValue("SteamPath");
                    if (v != null) steamRoots.Add(v.ToString());
                }
            }
        }
        catch (Exception) { }
        try
        {
            using (RegistryKey k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\Valve\Steam"))
            {
                if (k != null)
                {
                    object v = k.GetValue("InstallPath");
                    if (v != null) steamRoots.Add(v.ToString());
                }
            }
        }
        catch (Exception) { }

        List<string> libs = new List<string>();
        for (int i = 0; i < steamRoots.Count; i++)
        {
            string root = steamRoots[i].Replace('/', '\\').TrimEnd('\\');
            libs.Add(root);
            string vdf = Path.Combine(root, @"steamapps\libraryfolders.vdf");
            try
            {
                if (File.Exists(vdf))
                {
                    string text = File.ReadAllText(vdf);
                    MatchCollection ms = Regex.Matches(text, "\"path\"\\s*\"([^\"]+)\"");
                    for (int m = 0; m < ms.Count; m++)
                    {
                        string p = ms[m].Groups[1].Value.Replace("\\\\", "\\").Replace('/', '\\');
                        if (!libs.Contains(p)) libs.Add(p);
                    }
                    // old libraryfolders.vdf format: "1" "D:\\SteamLibrary"
                    string[] lines = text.Split('\n');
                    for (int l = 0; l < lines.Length; l++)
                    {
                        Match old = Regex.Match(lines[l], "\"\\d+\"\\s*\"([^\"]+)\"");
                        if (old.Success)
                        {
                            string p = old.Groups[1].Value.Replace("\\\\", "\\").Replace('/', '\\');
                            if (p.Length > 2 && p[1] == ':' && !libs.Contains(p)) libs.Add(p);
                        }
                    }
                }
            }
            catch (Exception) { }
        }
        for (int i = 0; i < libs.Count; i++)
        {
            string cand = Path.Combine(libs[i], @"steamapps\common\Dorfromantik");
            if (File.Exists(Path.Combine(cand, "Dorfromantik.exe"))) return cand;
        }

        // 3) ask the user
        while (true)
        {
            using (FolderBrowserDialog dlg = new FolderBrowserDialog())
            {
                dlg.Description = "Выберите папку с Dorfromantik.exe (Steam → Dorfromantik → Управление → Показать локальные файлы)";
                dlg.ShowNewFolderButton = false;
                if (dlg.ShowDialog() != DialogResult.OK) return null;
                string dir = dlg.SelectedPath;
                if (File.Exists(Path.Combine(dir, "Dorfromantik.exe"))) return dir;
                string sub = Path.Combine(dir, @"steamapps\common\Dorfromantik");
                if (File.Exists(Path.Combine(sub, "Dorfromantik.exe"))) return sub;
                MessageBox.Show("В этой папке нет Dorfromantik.exe.", Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
    }

    static Stream OpenResource(string name)
    {
        Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream(name);
        if (s == null) throw new Exception("Встроенный ресурс не найден: " + name);
        return s;
    }

    static void WriteResourceToFile(string name, string path)
    {
        using (Stream s = OpenResource(name))
        using (FileStream fs = File.Create(path))
            s.CopyTo(fs);
    }

    static void ExtractZipResource(string name, string destDir)
    {
        using (Stream s = OpenResource(name))
        using (ZipArchive za = new ZipArchive(s, ZipArchiveMode.Read))
        {
            foreach (ZipArchiveEntry e in za.Entries)
            {
                if (e.FullName.EndsWith("/") || e.FullName.EndsWith("\\")) continue;
                string rel = e.FullName.Replace('/', Path.DirectorySeparatorChar);
                string outPath = Path.Combine(destDir, rel);
                string dir = Path.GetDirectoryName(outPath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                if (File.Exists(outPath)) continue; // keep existing files/configs
                using (Stream es = e.Open())
                using (FileStream fs = File.Create(outPath))
                    es.CopyTo(fs);
            }
        }
    }
}
