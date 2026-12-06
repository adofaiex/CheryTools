using System;
using System.IO;
using UnityEngine;

namespace CheryTools.Sonnet.Shared
{
    // Drop-in replacement for new Font(path) that also accepts .ttc/.otc font collections: the
    // collection is unpacked once (see SonnetFontCollection) into a cached standalone .ttf before
    // Unity's importer sees it, because that importer only reads single-font files.
    internal static class SonnetFontLoader
    {
        internal static Font Load(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
            if (!IsCollection(path)) return new Font(path);
            string standalone = UnpackFirstFont(path);
            return new Font(string.IsNullOrEmpty(standalone) ? path : standalone);
        }

        internal static bool IsCollection(string path)
        {
            try
            {
                string extension = Path.GetExtension(path ?? string.Empty);
                if (string.Equals(extension, ".ttc", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(extension, ".otc", StringComparison.OrdinalIgnoreCase)) return true;
                using (var stream = File.OpenRead(path))
                {
                    var header = new byte[4];
                    if (stream.Read(header, 0, 4) < 4) return false;
                    return header[0] == (byte)'t' && header[1] == (byte)'t'
                        && header[2] == (byte)'c' && header[3] == (byte)'f';
                }
            }
            catch { return false; }
        }

        private static string UnpackFirstFont(string path)
        {
            try
            {
                string cache = CacheDirectory();
                if (string.IsNullOrEmpty(cache)) return null;
                var info = new FileInfo(path);
                string name = Path.GetFileNameWithoutExtension(path) ?? "font";
                foreach (char invalid in Path.GetInvalidFileNameChars()) name = name.Replace(invalid, '_');
                string target = Path.Combine(cache,
                    name + "_" + info.Length.ToString() + "_" + info.LastWriteTimeUtc.Ticks.ToString() + ".ttf");
                if (File.Exists(target)) return target;
                byte[] unpacked = SonnetFontCollection.ExtractFirstFont(File.ReadAllBytes(path));
                if (unpacked == null) return null;
                Directory.CreateDirectory(cache);
                File.WriteAllBytes(target, unpacked);
                return target;
            }
            catch { return null; }
        }

        private static string CacheDirectory()
        {
            string root = null;
            try { root = Application.temporaryCachePath; }
            catch { root = null; }
            if (string.IsNullOrEmpty(root)) root = Path.GetTempPath();
            return string.IsNullOrEmpty(root) ? null : Path.Combine(root, "CheryToolsFonts");
        }
    }
}
