using System;
using System.Collections.Generic;
using System.IO;
using CheryTools.Sonnet.Contracts;
using CheryTools.Sonnet.Shared;
using ImGuiNET;
using UnityEngine;
using NumVector2 = System.Numerics.Vector2;
using NumVector4 = System.Numerics.Vector4;
using static CheryTools.Sonnet.Shared.SonnetText;

namespace CheryTools.LogInspector.Preview
{
    // Reads Player.log / UMM Log.txt (or any log the player picks) and reports the CheryTools errors
    // found in it together with advice for the common failure patterns.
    public sealed class LogInspectorModule : ICheryModule
    {
        private const string TabMain = "main";
        private IModuleLogger _logger;
        private LogReport _report;
        private string _source = string.Empty;
        private bool _scanned;

        public ModuleMetadata Metadata { get; } = new ModuleMetadata(
            "log.inspector", "日志检测", "1.0.0", "工具", new NumVector4(0.55f, 0.80f, 0.45f, 1f))
        {
            NavigationTitle = "日志检测",
            NavigationTitleEn = "Log Inspector"
        };

        public IReadOnlyList<ModuleTab> Tabs { get; } = new List<ModuleTab>
        {
            new ModuleTab(TabMain, "日志分析", "Log analysis")
        };

        public void Initialize(ModuleContext context)
        {
            _logger = context.Logger;
            _logger?.Info(L("日志检测模块已加载", "Log inspector loaded"));
        }

        public void Update() { }

        public void Shutdown() { }

        public void Draw(ModuleUiContext context)
        {
            if (!_scanned)
            {
                _scanned = true;
                string gameLog = GameLogPath();
                if (File.Exists(gameLog)) Analyze(gameLog);
            }

            ImGui.TextUnformatted(L("日志来源", "Log source"));
            ImGui.Separator();
            DrawPathRow(L("游戏日志 Player.log", "Game log (Player.log)"), GameLogPath());
            DrawPathRow(L("UMM 日志 Log.txt", "UMM log (Log.txt)"), UmmLogPath());
            if (ImGui.Button(L("分析游戏日志", "Analyze game log"))) Analyze(GameLogPath());
            ImGui.SameLine();
            if (ImGui.Button(L("分析 UMM 日志", "Analyze UMM log"))) Analyze(UmmLogPath());
            ImGui.SameLine();
            if (ImGui.Button(L("选择其他日志文件…", "Choose another log…")))
            {
                string picked = ModernFileDialog.ShowOpenFileDialog(
                    L("选择日志文件", "Choose a log file"),
                    L("日志文件 (*.log;*.txt)|*.log;*.txt|所有文件 (*.*)|*.*", "Log files (*.log;*.txt)|*.log;*.txt|All files (*.*)|*.*"),
                    GameObjectRoot());
                if (!string.IsNullOrEmpty(picked)) Analyze(picked);
            }

            ImGui.Spacing();
            ImGui.TextUnformatted(L("分析结果", "Result"));
            ImGui.Separator();
            if (_report == null)
            {
                ImGui.TextDisabled(L("还没有分析任何日志。", "No log analyzed yet."));
                return;
            }
            DrawReport(_report);
        }

        private static void DrawPathRow(string label, string path)
        {
            bool exists = !string.IsNullOrEmpty(path) && File.Exists(path);
            ImGui.TextDisabled(label);
            ImGui.SameLine(0f, 12f);
            ImGui.PushStyleColor(ImGuiCol.Text, exists ? new NumVector4(0.55f, 0.85f, 0.55f, 1f) : new NumVector4(0.85f, 0.55f, 0.45f, 1f));
            ImGui.TextUnformatted(SonnetWidgets.Plain(exists ? Path.GetFileName(path) : L("未找到", "not found")));
            ImGui.PopStyleColor();
            if (exists)
            {
                var info = new FileInfo(path);
                ImGui.SameLine(0f, 12f);
                ImGui.TextDisabled(FormatSize(info.Length) + "  " + info.LastWriteTime.ToString("yyyy-MM-dd HH:mm:ss"));
            }
            if (ImGui.IsItemHovered() && !string.IsNullOrEmpty(path)) ImGui.SetTooltip(SonnetWidgets.Plain(path));
        }

        private void DrawReport(LogReport report)
        {
            if (!report.Exists)
            {
                ImGui.TextColored(new NumVector4(0.95f, 0.55f, 0.45f, 1f), L("找不到日志文件：", "Log file not found: ") + report.Path);
                return;
            }
            if (!string.IsNullOrEmpty(report.Error))
            {
                ImGui.TextColored(new NumVector4(0.95f, 0.55f, 0.45f, 1f), L("读取失败：", "Read failed: ") + report.Error);
                return;
            }
            ImGui.TextUnformatted(SonnetWidgets.Plain(Path.GetFileName(report.Path) + "   " + FormatSize(report.Size) + "   " + report.Modified.ToString("yyyy-MM-dd HH:mm:ss")));
            ImGui.TextUnformatted(L("行数：", "Lines: ") + report.TotalLines + L("    异常条目：", "    exceptions: ")
                + report.ExceptionCount + L("    其中 CheryTools 相关：", "    CheryTools-related: ") + report.CheryToolsExceptions);
            if (report.CheryToolsExceptions == 0 && report.Issues.Count == 0)
            {
                ImGui.TextColored(new NumVector4(0.55f, 0.85f, 0.55f, 1f), L("日志里没有发现 CheryTools 的报错。", "No CheryTools errors found in this log."));
            }
            for (int i = 0; i < report.Issues.Count; i++)
            {
                LogIssue issue = report.Issues[i];
                ImGui.Spacing();
                ImGui.TextColored(new NumVector4(0.95f, 0.65f, 0.35f, 1f), SonnetWidgets.Plain(L(issue.TitleZh, issue.TitleEn)));
                ImGui.TextWrapped(SonnetWidgets.Plain(L(issue.AdviceZh, issue.AdviceEn)));
                ImGui.TextDisabled(SonnetWidgets.Plain(issue.Evidence));
            }
            if (report.Blocks.Count > 0)
            {
                ImGui.Spacing();
                ImGui.TextUnformatted(L("原始错误片段", "Raw error blocks"));
                ImGui.SameLine();
                if (ImGui.SmallButton(L("复制全部", "Copy all")))
                {
                    var builder = new System.Text.StringBuilder();
                    for (int i = 0; i < report.Blocks.Count; i++) builder.AppendLine(report.Blocks[i]);
                    ImGui.SetClipboardText(builder.ToString());
                }
                ImGui.BeginChild("##LogBlocks", new NumVector2(0f, 260f), ImGuiChildFlags.Borders);
                for (int i = 0; i < report.Blocks.Count; i++)
                {
                    ImGui.TextUnformatted(SonnetWidgets.Plain(report.Blocks[i].TrimEnd('\n')));
                    ImGui.Separator();
                }
                ImGui.EndChild();
            }
        }

        private void Analyze(string path)
        {
            _source = path ?? string.Empty;
            _report = LogAnalyzer.Analyze(_source);
            if (_logger != null && _report.Exists)
                _logger.Info(L("日志分析完成：", "Log analysis finished: ") + _source
                    + L(" 异常 ", " exceptions ") + _report.ExceptionCount);
        }

        private static string FormatSize(long bytes)
        {
            if (bytes < 1024) return bytes + " B";
            if (bytes < 1024 * 1024) return (bytes / 1024f).ToString("F1") + " KB";
            return (bytes / (1024f * 1024f)).ToString("F1") + " MB";
        }

        private static string GameLogPath()
        {
            try
            {
                string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                string root = Path.GetFullPath(Path.Combine(local, "..", "LocalLow", "7th Beat Games", "A Dance of Fire and Ice"));
                return Path.Combine(root, "Player.log");
            }
            catch { return string.Empty; }
        }

        private static string UmmLogPath()
        {
            try { return Path.Combine(Application.dataPath, "Managed", "UnityModManager", "Log.txt"); }
            catch { return string.Empty; }
        }

        private static string GameObjectRoot()
        {
            try { return Path.GetFullPath(Path.Combine(Application.dataPath, "..")); }
            catch { return string.Empty; }
        }
    }
}
