using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using Interop.UIAutomationClient;
using Microsoft.Win32;

namespace RoundedTB
{
    /// <summary>
    /// Writes a one-shot text report of everything that decides how the taskbar region is built:
    /// Windows build, monitors and their DPI, taskbar registry values, every taskbar's rects as
    /// RoundedTB tracks them and as they read right now, the XAML elements the app list is measured
    /// from, the settings file and the end of the log. Meant to be attached to an issue as is.
    ///
    /// The file is expected to be posted publicly, so window titles and UI Automation names are left
    /// out, taskbar button app ids are replaced by numbers, only the folder name of RoundedTB's own
    /// path is kept, and the user profile path and the user name are masked.
    /// </summary>
    public static class Diagnostics
    {
        private const int LogTailLines = 300;
        private const int MaxXamlDepth = 3;
        private const int MaxXamlElements = 200;

        [DllImport("shcore.dll")]
        private static extern int GetDpiForMonitor(IntPtr hmonitor, int dpiType, out uint dpiX, out uint dpiY);

        /// <summary>Builds the report and saves it next to the log. Returns the file path.</summary>
        public static string Save(MainWindow mw)
        {
            string report = Build(mw);
            string folder = Path.GetDirectoryName(mw.logPath);
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, $"rtb-diagnostics-{DateTime.Now:yyyyMMdd-HHmmss}.txt");
            File.WriteAllText(path, report, new UTF8Encoding(false));
            Logger.Info($"Saved diagnostics to {Path.GetFileName(path)}");
            return path;
        }

        public static string Build(MainWindow mw)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("RoundedTB diagnostics");
            sb.AppendLine($"Generated: {DateTime.Now:yyyy-MM-dd HH:mm:ss zzz}");

            Section(sb, "Environment", () => AppendEnvironment(sb, mw));
            Section(sb, "Taskbar registry values", () => AppendRegistry(sb));
            Section(sb, "Monitors", () => AppendMonitors(sb));
            Section(sb, "Taskbars", () => AppendTaskbars(sb, mw));
            Section(sb, "Settings file", () => AppendSettingsFile(sb, mw));
            Section(sb, $"Log (last {LogTailLines} lines)", () =>
            {
                foreach (string line in Logger.Tail(LogTailLines))
                {
                    sb.AppendLine(line);
                }
            });

            return MaskUserProfile(sb.ToString());
        }

        /// <summary>Runs one part of the report; a failure is written into the report instead of losing the rest.</summary>
        private static void Section(StringBuilder sb, string title, Action fill)
        {
            sb.AppendLine();
            sb.AppendLine($"== {title}");
            try
            {
                fill();
            }
            catch (Exception ex)
            {
                sb.AppendLine($"(failed: {ex.GetType().Name}: {ex.Message})");
            }
        }

        private static void AppendEnvironment(StringBuilder sb, MainWindow mw)
        {
            string exePath = Environment.ProcessPath ?? Assembly.GetExecutingAssembly().Location;
            // Only the folder name is useful (release folders carry the build name); the rest of the path is private.
            sb.AppendLine($"RoundedTB: ...\\{Path.GetFileName(Path.GetDirectoryName(exePath))}\\{Path.GetFileName(exePath)}");
            if (File.Exists(exePath))
            {
                sb.AppendLine($"Built: {File.GetLastWriteTimeUtc(exePath):yyyy-MM-dd HH:mm} UTC");
            }
            sb.AppendLine($".NET: {Environment.Version}, {(Environment.Is64BitProcess ? "64-bit" : "32-bit")}");

            using (RegistryKey key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
            {
                sb.AppendLine($"Windows: {key?.GetValue("ProductName")} {key?.GetValue("DisplayVersion")}, " +
                    $"build {key?.GetValue("CurrentBuild")}.{key?.GetValue("UBR")}");
            }
            sb.AppendLine($"Is Windows 11 (as detected): {mw.isWindows11}");
            sb.AppendLine($"Log level: {Logger.MinLevel} ({Logger.LevelSource})");
            sb.AppendLine($"TranslucentTB running: {Interaction.IsTranslucentTBRunning()}");
        }

        private static void AppendRegistry(StringBuilder sb)
        {
            const string advanced = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
            string[] advancedValues =
            {
                "TaskbarAl", "TaskbarDa", "TaskbarMn", "ShowTaskViewButton", "TaskbarSi", "TaskbarGlomLevel",
                "MMTaskbarEnabled", "MMTaskbarMode", "MMTaskbarGlomLevel", "TaskbarSmallIcons",
            };
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(advanced))
            {
                foreach (string name in advancedValues)
                {
                    sb.AppendLine($"{name}: {FormatRegistryValue(key?.GetValue(name))}");
                }
            }
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Search"))
            {
                sb.AppendLine($"SearchboxTaskbarMode: {FormatRegistryValue(key?.GetValue("SearchboxTaskbarMode"))}");
            }
            using (RegistryKey key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\StuckRects3"))
            {
                string autoHide = key?.GetValue("Settings") is byte[] bytes && bytes.Length > 8 ? ((bytes[8] & 0x01) != 0).ToString() : "(not set)";
                sb.AppendLine($"Windows auto-hide: {autoHide}");
            }
            sb.AppendLine($"Taskbar centred (as RoundedTB reads it): {Taskbar.CheckIfCentred()}");
        }

        private static string FormatRegistryValue(object value)
        {
            return value switch
            {
                null => "(not set)",
                byte[] bytes => BitConverter.ToString(bytes),
                _ => value.ToString(),
            };
        }

        private static void AppendMonitors(StringBuilder sb)
        {
            foreach (MonitorStuff.DisplayInfo display in MonitorStuff.GetDisplays())
            {
                MonitorStuff.MONITORINFO info = new MonitorStuff.MONITORINFO();
                info.cbSize = (uint)Marshal.SizeOf(info);
                MonitorStuff.GetMonitorInfo(display.Handle, ref info);
                bool primary = (info.dwFlags & 1) != 0;

                string dpi = GetDpiForMonitor(display.Handle, 0, out uint dpiX, out _) == 0
                    ? $"{dpiX} ({dpiX * 100 / 96}%)"
                    : "unknown";
                sb.AppendLine($"{(primary ? "primary  " : "secondary")} monitor {Taskbar.FormatRect(display.MonitorArea)}, " +
                    $"work area {Taskbar.FormatRect(display.WorkArea)}, DPI {dpi}");
            }
        }

        private static void AppendTaskbars(StringBuilder sb, MainWindow mw)
        {
            List<Types.Taskbar> taskbars = SnapshotTaskbars(mw);
            if (taskbars.Count == 0)
            {
                sb.AppendLine("(RoundedTB is not tracking any taskbar)");
                return;
            }

            IUIAutomation uia = new CUIAutomation();
            Dictionary<string, string> appIds = new Dictionary<string, string>();   // shared, so an app keeps its number on every taskbar
            try
            {
                for (int i = 0; i < taskbars.Count; i++)
                {
                    // One taskbar going away mid-read must not cost the report the others.
                    try
                    {
                        AppendTaskbar(sb, mw, uia, appIds, i, taskbars[i]);
                    }
                    catch (Exception ex)
                    {
                        sb.AppendLine($"(taskbar {i} failed: {ex.GetType().Name}: {ex.Message})");
                    }
                }
            }
            finally
            {
                Marshal.ReleaseComObject(uia);
            }
        }

        /// <summary>The worker thread replaces and edits this list; copy it, retrying if it changes under us.</summary>
        private static List<Types.Taskbar> SnapshotTaskbars(MainWindow mw)
        {
            for (int attempt = 0; attempt < 5; attempt++)
            {
                try
                {
                    return mw.taskbarDetails?.ToList() ?? new List<Types.Taskbar>();
                }
                catch (InvalidOperationException)
                {
                    System.Threading.Thread.Sleep(20);
                }
            }
            return new List<Types.Taskbar>();
        }

        private static void AppendTaskbar(StringBuilder sb, MainWindow mw, IUIAutomation uia, Dictionary<string, string> appIds, int index, Types.Taskbar tracked)
        {
            sb.AppendLine();
            sb.AppendLine($"-- Taskbar {index} ({(tracked.IsSecondary ? "secondary" : "main")})");
            sb.AppendLine($"Scale factor: {tracked.ScaleFactor}, ignored: {tracked.Ignored}");
            sb.AppendLine($"Windows: taskbar {DescribeWindow(tracked.TaskbarHwnd)}, tray {DescribeWindow(tracked.TrayHwnd)}, app list {DescribeWindow(tracked.AppListHwnd)}");
            sb.AppendLine($"Rects in use:  {Taskbar.DescribeRects(tracked)}");

            // Read everything again now, the same way the loop does, but with our own UI Automation objects.
            LocalPInvoke.GetWindowRect(tracked.TaskbarHwnd, out LocalPInvoke.RECT taskbarRect);
            LocalPInvoke.GetWindowRect(tracked.TrayHwnd, out LocalPInvoke.RECT trayRect);
            LocalPInvoke.GetWindowRect(tracked.AppListHwnd, out LocalPInvoke.RECT appListWindowRect);
            sb.AppendLine($"App list window rect now: {Taskbar.FormatRect(appListWindowRect)}");

            IUIAutomationElement frame = null;
            LocalPInvoke.RECT? xamlRect = null;
            try
            {
                frame = Types.AppListXaml.GetTaskbarFrameElement(tracked.TaskbarHwnd, uia, forDiagnostics: true);
                if (frame == null)
                {
                    sb.AppendLine("XAML TaskbarFrame: not found");
                }
                else
                {
                    sb.AppendLine("XAML TaskbarFrame children (AutomationId | class | control type | rect | offscreen):");
                    int count = 0;
                    xamlRect = AppendXamlTree(sb, uia, appIds, frame, 1, ref count);
                }
            }
            finally
            {
                if (frame != null)
                {
                    Marshal.ReleaseComObject(frame);
                }
            }

            Types.Taskbar now = new Types.Taskbar
            {
                TaskbarHwnd = tracked.TaskbarHwnd,
                TaskbarRect = taskbarRect,
                TrayRect = trayRect,
                AppListRect = xamlRect ?? appListWindowRect,
                AppListRectFromXaml = xamlRect != null,
            };
            sb.AppendLine($"Rects now:     {Taskbar.DescribeRects(now)}");

            int gap = now.TrayRect.Left - now.AppListRect.Right;
            bool wholeTaskbar = !mw.activeSettings.IsDynamic || (gap <= tracked.ScaleFactor * 25 && gap > 0 && now.TrayRect.Left != 0);
            string outcome;
            if (wholeTaskbar)
            {
                outcome = mw.activeSettings.IsDynamic ? $"whole taskbar, app list reaches the tray (gap {gap})" : "whole taskbar, dynamic mode is off";
            }
            else if (Taskbar.CheckDynamicUpdateIsValid(tracked, now, out string rejectReason))
            {
                outcome = $"dynamic, gap {gap}";
            }
            else
            {
                outcome = $"rejected ({rejectReason}), the rects in use are kept";
            }
            sb.AppendLine($"Loop decision for the rects now: {outcome}");
        }

        /// <summary>
        /// Lists the XAML tree under the TaskbarFrame a few levels deep, and returns the app list extent
        /// measured from its direct children the same way <see cref="Types.AppListXaml.GetWindowRect"/> does.
        /// </summary>
        private static LocalPInvoke.RECT? AppendXamlTree(StringBuilder sb, IUIAutomation uia, Dictionary<string, string> appIds, IUIAutomationElement parent, int depth, ref int count)
        {
            IUIAutomationCondition all = uia.CreateTrueCondition();
            IUIAutomationElementArray children = parent.FindAll(TreeScope.TreeScope_Children, all);
            Marshal.ReleaseComObject(all);

            LocalPInvoke.RECT? extent = null;
            try
            {
                for (int i = 0; i < children.Length; i++)
                {
                    if (count >= MaxXamlElements)
                    {
                        sb.AppendLine($"{new string(' ', depth * 2)}(stopped after {MaxXamlElements} elements)");
                        break;
                    }
                    count++;

                    IUIAutomationElement child = children.GetElement(i);
                    try
                    {
                        tagRECT r = child.CurrentBoundingRectangle;
                        string automationId = child.CurrentAutomationId;
                        sb.AppendLine($"{new string(' ', depth * 2)}{MaskAppId(automationId, appIds)} | {child.CurrentClassName} | {child.CurrentControlType} | " +
                            $"[{r.left},{r.top} - {r.right},{r.bottom}] | {child.CurrentIsOffscreen}");

                        if (depth == 1 && automationId != "WidgetsButton")
                        {
                            extent = extent == null
                                ? new LocalPInvoke.RECT { Left = r.left, Top = r.top, Right = r.right, Bottom = r.bottom }
                                : new LocalPInvoke.RECT
                                {
                                    Left = Math.Min(extent.Value.Left, r.left),
                                    Top = extent.Value.Top,
                                    Right = Math.Max(extent.Value.Right, r.right),
                                    Bottom = extent.Value.Bottom,
                                };
                        }

                        if (depth < MaxXamlDepth)
                        {
                            AppendXamlTree(sb, uia, appIds, child, depth + 1, ref count);
                        }
                    }
                    finally
                    {
                        Marshal.ReleaseComObject(child);
                    }
                }
            }
            finally
            {
                Marshal.ReleaseComObject(children);
            }
            return extent;
        }

        /// <summary>
        /// Taskbar buttons carry "Appid: &lt;app id or exe path&gt;", which says what the user has installed
        /// and where. Only the fact that a button is there matters, so each app becomes "Appid: app N".
        /// The test windows of the measuring script keep their ids.
        /// </summary>
        private static string MaskAppId(string automationId, Dictionary<string, string> appIds)
        {
            const string prefix = "Appid: ";
            if (automationId == null || !automationId.StartsWith(prefix, StringComparison.Ordinal)
                || automationId.StartsWith(prefix + "RoundedTB.Test.", StringComparison.Ordinal))
            {
                return automationId;
            }
            if (!appIds.TryGetValue(automationId, out string masked))
            {
                masked = $"{prefix}app {appIds.Count + 1}";
                appIds[automationId] = masked;
            }
            return masked;
        }

        private static string DescribeWindow(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero)
            {
                return "(none)";
            }
            StringBuilder className = new StringBuilder(256);
            LocalPInvoke.GetClassName(hwnd, className, className.Capacity);
            bool alive = LocalPInvoke.IsWindow(hwnd);
            return $"{hwnd.ToInt64():X} {className}{(alive ? "" : " (gone)")}";
        }

        private static void AppendSettingsFile(StringBuilder sb, MainWindow mw)
        {
            sb.AppendLine(File.Exists(mw.configPath) ? File.ReadAllText(mw.configPath) : "(no settings file)");
        }

        private static string MaskUserProfile(string text)
        {
            string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (string.IsNullOrEmpty(profile))
            {
                return text;
            }
            text = text.Replace(profile, "%USERPROFILE%", StringComparison.OrdinalIgnoreCase)
                .Replace(profile.Replace('\\', '/'), "%USERPROFILE%", StringComparison.OrdinalIgnoreCase);

            // The user name also turns up in paths outside the profile (other drives, the log), so mask it too.
            // Very short names are left alone: they would also match ordinary words.
            string user = Environment.UserName;
            if (!string.IsNullOrEmpty(user) && user.Length >= 3)
            {
                text = text.Replace(user, "%USERNAME%", StringComparison.OrdinalIgnoreCase);
            }
            return text;
        }
    }
}
