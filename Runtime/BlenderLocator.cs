using System;
using System.IO;
using System.Linq;
using UnityEngine;

namespace Doris.BlenderRender
{
    public static class BlenderLocator
    {
        public static string Find(string configuredPath)
        {
            if (!string.IsNullOrEmpty(configuredPath) && File.Exists(configuredPath))
                return configuredPath;

            var env = Environment.GetEnvironmentVariable("BLENDER_PATH");
            if (!string.IsNullOrEmpty(env) && File.Exists(env))
                return env;

            switch (Application.platform)
            {
                case RuntimePlatform.WindowsPlayer:
                case RuntimePlatform.WindowsEditor:
                    foreach (var pf in new[]
                    {
                        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)
                    })
                    {
                        if (string.IsNullOrEmpty(pf)) continue;
                        var root = Path.Combine(pf, "Blender Foundation");
                        if (!Directory.Exists(root)) continue;
                        var best = Directory.GetDirectories(root, "Blender*")
                            .Select(d => (dir: d, ver: ParseVersion(Path.GetFileName(d))))
                            .OrderByDescending(x => x.ver)
                            .Select(x => Path.Combine(x.dir, "blender.exe"))
                            .FirstOrDefault(File.Exists);
                        if (best != null) return best;
                    }
                    var steam = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                        "Steam", "steamapps", "common", "Blender", "blender.exe");
                    if (File.Exists(steam)) return steam;
                    break;

                case RuntimePlatform.OSXPlayer:
                case RuntimePlatform.OSXEditor:
                    foreach (var p in new[]
                    {
                        "/Applications/Blender.app/Contents/MacOS/Blender",
                        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Personal), "Applications/Blender.app/Contents/MacOS/Blender")
                    })
                        if (File.Exists(p)) return p;
                    break;

                default:
                    foreach (var p in new[] { "/usr/bin/blender", "/usr/local/bin/blender", "/snap/bin/blender" })
                        if (File.Exists(p)) return p;
                    break;
            }

            var path = Environment.GetEnvironmentVariable("PATH") ?? "";
            var exe = Application.platform == RuntimePlatform.WindowsPlayer || Application.platform == RuntimePlatform.WindowsEditor
                ? "blender.exe"
                : "blender";
            foreach (var dir in path.Split(Path.PathSeparator))
            {
                try
                {
                    var candidate = Path.Combine(dir.Trim(), exe);
                    if (File.Exists(candidate)) return candidate;
                }
                catch (ArgumentException)
                {
                }
            }
            return null;
        }

        public static string DescribeVersion(string blenderExe)
        {
            if (string.IsNullOrEmpty(blenderExe))
                return null;
            var folder = Path.GetFileName(Path.GetDirectoryName(blenderExe)) ?? "";
            var v = ParseVersion(folder);
            return v.Major > 0 ? $"Blender {v.Major}.{v.Minor}" : "Blender";
        }

        static Version ParseVersion(string folderName)
        {
            var digits = new string(folderName.SkipWhile(c => !char.IsDigit(c)).ToArray());
            return Version.TryParse(digits, out var v) ? v : new Version(0, 0);
        }
    }
}
