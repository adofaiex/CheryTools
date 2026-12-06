using System;
using System.Collections.Generic;
using System.IO;

namespace CheryTools.LogInspector.Preview
{
    internal sealed class LogIssue
    {
        internal string TitleZh = string.Empty;
        internal string TitleEn = string.Empty;
        internal string AdviceZh = string.Empty;
        internal string AdviceEn = string.Empty;
        internal string Evidence = string.Empty;
    }

    internal sealed class LogReport
    {
        internal string Path = string.Empty;
        internal bool Exists;
        internal long Size;
        internal DateTime Modified;
        internal int TotalLines;
        internal int ExceptionCount;
        internal int CheryToolsExceptions;
        internal readonly List<LogIssue> Issues = new List<LogIssue>();
        internal readonly List<string> Blocks = new List<string>();
        internal string Error = string.Empty;
    }

    // Reads the tail of a log and turns it into something a player can act on: how many exceptions
    // there are, which ones come from CheryTools, and a short list of known failure patterns with
    // advice. Only the last few megabytes are read so huge Player.log files stay cheap.
    internal static class LogAnalyzer
    {
        private const long MaxBytes = 8L * 1024 * 1024;
        private const int MaxBlocks = 40;

        private sealed class Rule
        {
            internal string Pattern;
            internal string TitleZh;
            internal string TitleEn;
            internal string AdviceZh;
            internal string AdviceEn;
        }

        private static readonly Rule[] Rules =
        {
            new Rule { Pattern = "Could not load file or assembly 'CheryTools.Sonnet.Contracts'",
                TitleZh = "缺少 Contracts 程序集", TitleEn = "Contracts assembly missing",
                AdviceZh = "发布包没有完整解压。把整包解压到 Mods\\CheryTools，确认 CheryTools.Sonnet.Contracts.dll 与 Framework DLL 在同一目录。",
                AdviceEn = "The release was not unpacked completely. Extract the whole package into Mods\\CheryTools and keep CheryTools.Sonnet.Contracts.dll next to the Framework DLL." },
            new Rule { Pattern = "Could not load file or assembly 'ImGui.NET'",
                TitleZh = "缺少 ImGui.NET.dll", TitleEn = "ImGui.NET.dll missing",
                AdviceZh = "发布包里的运行库没解压全，请重新完整解压，不要只覆盖部分文件。",
                AdviceEn = "Runtime libraries from the package are missing. Re-extract the whole package instead of copying single files." },
            new Rule { Pattern = "DllNotFoundException",
                TitleZh = "原生 DLL 缺失", TitleEn = "Native DLL missing",
                AdviceZh = "通常是 cimgui.dll 不在 Mods\\CheryTools 根目录。检查该文件是否存在。",
                AdviceEn = "Usually cimgui.dll is missing from the Mods\\CheryTools root. Check that the file exists." },
            new Rule { Pattern = "UnauthorizedAccessException",
                TitleZh = "文件访问被拒绝", TitleEn = "Access denied",
                AdviceZh = "游戏目录或存档文件只读、被杀毒软件锁定，或者从受限权限的进程启动。以管理员身份启动游戏，或解除只读。",
                AdviceEn = "The game folder or a save file is read-only, locked by antivirus, or the process is sandboxed. Run the game as administrator or clear the read-only flag." },
            new Rule { Pattern = "UnityModManager",
                TitleZh = "UnityModManager 相关问题", TitleEn = "UnityModManager issue",
                AdviceZh = "确认使用最新版 UMM；旧版（例如 0.25.5）无法正确加载 CheryTools。",
                AdviceEn = "Make sure UnityModManager is up to date; old builds (e.g. 0.25.5) cannot load CheryTools correctly." },
            new Rule { Pattern = "third-party",
                TitleZh = "第三方模块被拦截", TitleEn = "Third-party module blocked",
                AdviceZh = "日志里出现该提示说明有 DLL 不被信任。要么在框架设置里允许第三方模块并重启，要么把它移出 Modules 目录。",
                AdviceEn = "A DLL was not trusted. Either allow third-party modules in the framework settings and restart, or move it out of the Modules folder." },
            new Rule { Pattern = "NullReferenceException",
                TitleZh = "空引用异常", TitleEn = "Null reference",
                AdviceZh = "这是模组内部错误。请附上这段日志和 CheryTools 版本号反馈。",
                AdviceEn = "This is an internal mod error. Report it together with this log excerpt and the CheryTools version." },
            new Rule { Pattern = "MissingMethodException",
                TitleZh = "游戏版本不匹配", TitleEn = "Game version mismatch",
                AdviceZh = "游戏版本与模组不兼容。CheryTools 支持 3.3.1（r148）和 3.4.0（r150）。",
                AdviceEn = "The game version is not compatible. CheryTools supports 3.3.1 (r148) and 3.4.0 (r150)." }
        };

        internal static LogReport Analyze(string path)
        {
            var report = new LogReport { Path = path ?? string.Empty };
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path))
                {
                    report.Error = "file-not-found";
                    return report;
                }
                var info = new FileInfo(path);
                report.Exists = true;
                report.Size = info.Length;
                report.Modified = info.LastWriteTime;
                string text = ReadTail(path);
                string[] lines = text.Split('\n');
                report.TotalLines = lines.Length;

                bool seenRule = false;
                var ruleFlags = new bool[Rules.Length];
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i];
                    if (line.Length == 0) continue;
                    if (!IsExceptionLine(line)) continue;
                    report.ExceptionCount++;
                    var block = new System.Text.StringBuilder();
                    for (int k = i; k < lines.Length && k < i + 10; k++)
                    {
                        string part = lines[k].TrimEnd('\r');
                        if (part.Length == 0) break;
                        block.AppendLine(part);
                    }
                    string blockText = block.ToString();
                    bool cherryTools = blockText.IndexOf("CheryTools", StringComparison.OrdinalIgnoreCase) >= 0
                        || blockText.IndexOf("Sonnet", StringComparison.OrdinalIgnoreCase) >= 0;
                    if (cherryTools) report.CheryToolsExceptions++;
                    if (report.Blocks.Count < MaxBlocks) report.Blocks.Add(blockText);
                    for (int r = 0; r < Rules.Length; r++)
                    {
                        if (ruleFlags[r] || !cherryTools) continue;
                        if (blockText.IndexOf(Rules[r].Pattern, StringComparison.OrdinalIgnoreCase) < 0) continue;
                        ruleFlags[r] = true;
                        report.Issues.Add(new LogIssue
                        {
                            TitleZh = Rules[r].TitleZh, TitleEn = Rules[r].TitleEn,
                            AdviceZh = Rules[r].AdviceZh, AdviceEn = Rules[r].AdviceEn,
                            Evidence = FirstLine(blockText)
                        });
                        seenRule = true;
                    }
                    i += 9;
                }
                if (!seenRule && report.CheryToolsExceptions > 0)
                {
                    // An error we do not recognise: say so plainly instead of leaving the player with
                    // an unexplained stack trace.
                    report.Issues.Add(new LogIssue
                    {
                        TitleZh = "遇到了问题，无法加载（未识别的报错）",
                        TitleEn = "CheryTools hit an unrecognised error",
                        AdviceZh = "日志里有 CheryTools 相关异常，但没有匹配到已知原因。请把下面的原始片段和 CheryTools 版本号一起反馈。",
                        AdviceEn = "The log contains a CheryTools exception that matches no known cause. Report the raw block below together with the CheryTools version.",
                        Evidence = report.Blocks.Count > 0 ? FirstLine(report.Blocks[0]) : string.Empty
                    });
                }
            }
            catch (Exception ex)
            {
                report.Error = ex.GetBaseException().Message;
            }
            return report;
        }

        private static bool IsExceptionLine(string line)
        {
            // Only real exception headers count: matching any line that merely mentions "failed" made
            // normal status lines such as "0 failed, 0 blocked" look like errors.
            return line.IndexOf("Exception", StringComparison.Ordinal) >= 0
                || line.IndexOf("error CS", StringComparison.Ordinal) >= 0;
        }

        private static string FirstLine(string block)
        {
            int newline = block.IndexOf('\n');
            string first = newline > 0 ? block.Substring(0, newline) : block;
            return first.Trim();
        }

        private static string ReadTail(string path)
        {
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                long length = stream.Length;
                long start = length > MaxBytes ? length - MaxBytes : 0;
                stream.Seek(start, SeekOrigin.Begin);
                using (var reader = new StreamReader(stream, System.Text.Encoding.UTF8, true))
                    return reader.ReadToEnd();
            }
        }
    }
}
