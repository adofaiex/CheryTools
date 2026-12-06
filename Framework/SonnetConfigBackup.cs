using System;
using System.IO;
using System.IO.Compression;
using static CheryTools.Sonnet.Shared.SonnetText;

namespace CheryTools.Sonnet.Framework
{
    // One-click backup of every settings file the framework and its modules write: Framework.xml plus
    // the Modules\*.xml / *.json living next to the module DLLs. It writes a timestamped zip under
    // Backups\ so the button needs no save dialog and cannot overwrite an earlier backup.
    internal static class SonnetConfigBackup
    {
        internal static string LastStatus = string.Empty;

        private static readonly string[] Extensions = { ".xml", ".json" };

        internal static void Export()
        {
            try
            {
                string root = SonnetMain.FrameworkDirectory;
                if (string.IsNullOrEmpty(root))
                {
                    LastStatus = L("找不到模组目录", "Module directory not found");
                    return;
                }
                string backupDir = Path.Combine(root, "Backups");
                Directory.CreateDirectory(backupDir);
                string archivePath = Path.Combine(backupDir,
                    "CheryTools_Configs_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".zip");
                int count = 0;
                using (var archive = ZipFile.Open(archivePath, ZipArchiveMode.Create))
                {
                    count += AddFile(archive, Path.Combine(root, "Framework.xml"), "Framework.xml");
                    string modules = Path.Combine(root, "Modules");
                    if (Directory.Exists(modules))
                    {
                        foreach (string file in Directory.GetFiles(modules))
                        {
                            if (!IsSettingsFile(file)) continue;
                            count += AddFile(archive, file, "Modules/" + Path.GetFileName(file));
                        }
                    }
                }
                LastStatus = L("已导出 ", "Exported ") + count + L(" 个配置文件：", " settings file(s) to: ") + archivePath;
                SonnetMain.Logger?.Info("[Backup] " + archivePath);
            }
            catch (Exception ex)
            {
                LastStatus = L("导出失败：", "Export failed: ") + ex.GetBaseException().Message;
                SonnetMain.Logger?.Warning("[Backup] " + ex);
            }
        }

        private static bool IsSettingsFile(string path)
        {
            string extension = Path.GetExtension(path);
            for (int i = 0; i < Extensions.Length; i++)
                if (string.Equals(extension, Extensions[i], StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        private static int AddFile(ZipArchive archive, string path, string entryName)
        {
            if (!File.Exists(path)) return 0;
            try
            {
                ZipArchiveEntry entry = archive.CreateEntry(entryName, CompressionLevel.Optimal);
                using (Stream target = entry.Open())
                using (Stream source = File.OpenRead(path))
                    source.CopyTo(target);
                return 1;
            }
            catch
            {
                return 0;
            }
        }
    }
}
