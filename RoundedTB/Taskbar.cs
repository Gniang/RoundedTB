using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Win32;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using Newtonsoft.Json;
using System.Runtime.InteropServices;
using Interop.UIAutomationClient;


namespace RoundedTB
{
    class Taskbar
    {
        /// <summary>
        /// Checks if the taskbar is centred.
        /// </summary>
        /// <returns>
        /// A bool indicating if the taskbar is centred.
        /// </returns>
        public static bool CheckIfCentred()
        {
            // TaskbarAl is only written once the user changes alignment; a missing value means centred on Windows 11.
            bool defaultValue = Environment.OSVersion.Version.Build >= 22000;
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey("Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced"))
                {
                    if (key?.GetValue("TaskbarAl") is int val)
                    {
                        return val == 1;
                    }
                }
            }
            catch (Exception)
            {
            }
            return defaultValue;
        }

        /// <summary>
        /// Compares two taskbars' rects to see if they've changed
        /// </summary>
        /// <returns>
        /// a bool indicating if the taskbar's, applist's, and tray's rects rects have changed.
        /// </returns>
        public static bool TaskbarRefreshRequired(Types.Taskbar currentTB, Types.Taskbar newTB, bool isDynamic)
        {
            // REMINDER: newTB will only have rect & hwnd info. Everything else will be null.


            bool taskbarRectChanged = true;
            bool appListRectChanged = true;
            bool trayRectChanged = true;

            if (
                currentTB.TaskbarRect.Left == newTB.TaskbarRect.Left &&
                currentTB.TaskbarRect.Top == newTB.TaskbarRect.Top &&
                currentTB.TaskbarRect.Right == newTB.TaskbarRect.Right &&
                currentTB.TaskbarRect.Bottom == newTB.TaskbarRect.Bottom)
            {
                taskbarRectChanged = false;
            }
            if (
                currentTB.AppListRect.Left == newTB.AppListRect.Left &&
                currentTB.AppListRect.Top == newTB.AppListRect.Top &&
                currentTB.AppListRect.Right == newTB.AppListRect.Right &&
                currentTB.AppListRect.Bottom == newTB.AppListRect.Bottom)
            {
                appListRectChanged = false;
            }
            if (
                (currentTB.TrayRect.Left + 5 >= newTB.TrayRect.Left && currentTB.TrayRect.Left - 5 <= newTB.TrayRect.Left) &&
                currentTB.TrayRect.Top == newTB.TrayRect.Top &&
                currentTB.TrayRect.Right == newTB.TrayRect.Right &&
                currentTB.TrayRect.Bottom == newTB.TrayRect.Bottom)
            {
                trayRectChanged = false;
            }

            if (isDynamic && (taskbarRectChanged || appListRectChanged || trayRectChanged))
            {
                return true;
            }
            else if (!isDynamic && taskbarRectChanged)
            {
                return true;
            }
            else
            {
                return false;
            }
        }

        /// <summary>
        /// Gets the rects of the three components of the taskbar from their respective handles.
        /// </summary>
        /// <returns>
        /// a partial Taskbar containing just rects and handles.
        /// </returns>
        public static Types.Taskbar GetQuickTaskbarRects(IntPtr taskbarHwnd, IntPtr trayHwnd, IntPtr appListHwnd, Types.AppListXaml appListXaml)
        {
            LocalPInvoke.GetWindowRect(taskbarHwnd, out LocalPInvoke.RECT taskbarRectCheck);
            LocalPInvoke.GetWindowRect(trayHwnd, out LocalPInvoke.RECT trayRectCheck);
            LocalPInvoke.GetWindowRect(appListHwnd, out LocalPInvoke.RECT appListRectCheck);

            LocalPInvoke.RECT? r = appListXaml?.GetWindowRect();
            if (r != null)
            {
                appListRectCheck = r.Value;
            }

            return new Types.Taskbar()
            {
                AppListXaml = appListXaml,
                TaskbarHwnd = taskbarHwnd,
                TrayHwnd = trayHwnd,
                AppListHwnd = appListHwnd,
                TaskbarRect = taskbarRectCheck,
                TrayRect = trayRectCheck,
                AppListRect = appListRectCheck,
                AppListRectFromXaml = r != null
            };
        }

        /// <summary>
        /// Resets the specified taskbar.
        /// </summary>
        public static void ResetTaskbar(Types.Taskbar taskbar, Types.Settings settings)
        {
            ForgetShape(taskbar.TaskbarHwnd);
            LocalPInvoke.SetWindowRgn(taskbar.TaskbarHwnd, IntPtr.Zero, true);
            LocalPInvoke.SetLayeredWindowAttributes(taskbar.TaskbarHwnd, 0, 255, LocalPInvoke.LWA_ALPHA);
            int style = LocalPInvoke.GetWindowLong(taskbar.TaskbarHwnd, LocalPInvoke.GWL_EXSTYLE).ToInt32();
            if ((style & LocalPInvoke.WS_EX_LAYERED) == LocalPInvoke.WS_EX_LAYERED)
            {
                LocalPInvoke.SetWindowLong(taskbar.TaskbarHwnd, LocalPInvoke.GWL_EXSTYLE, LocalPInvoke.GetWindowLong(taskbar.TaskbarHwnd, LocalPInvoke.GWL_EXSTYLE).ToInt32() ^ LocalPInvoke.WS_EX_LAYERED);
            }
            style = LocalPInvoke.GetWindowLong(taskbar.TaskbarHwnd, LocalPInvoke.GWL_EXSTYLE).ToInt32();
            if ((style & LocalPInvoke.WS_EX_TRANSPARENT) == LocalPInvoke.WS_EX_TRANSPARENT)
            {
                LocalPInvoke.SetWindowLong(taskbar.TaskbarHwnd, LocalPInvoke.GWL_EXSTYLE, LocalPInvoke.GetWindowLong(taskbar.TaskbarHwnd, LocalPInvoke.GWL_EXSTYLE).ToInt32() ^ LocalPInvoke.WS_EX_TRANSPARENT);
            }

            if (settings.CompositionCompat)
            {
                Interaction.UpdateTranslucentTB(taskbar.TaskbarHwnd);
            }
        }

        /// <summary>
        /// Creates a basic region for a specific taskbar and applies it.
        /// </summary>
        /// <returns>
        /// a bool indicating success.
        /// </returns>
        public static bool UpdateSimpleTaskbar(Types.Taskbar taskbar, Types.Settings settings)
        {
            IntPtr region = IntPtr.Zero;
            try
            {
                // Create an effective region to be applied to the taskbar
                Types.EffectiveRegion taskbarEffectiveRegion = new Types.EffectiveRegion
                {
                    CornerRadius = Convert.ToInt32(settings.SimpleTaskbarLayout.CornerRadius * taskbar.ScaleFactor),
                    Top = Convert.ToInt32(settings.SimpleTaskbarLayout.MarginTop * taskbar.ScaleFactor),
                    Left = Convert.ToInt32(settings.SimpleTaskbarLayout.MarginLeft * taskbar.ScaleFactor),
                    Width = Convert.ToInt32(taskbar.TaskbarRect.Right - taskbar.TaskbarRect.Left - (settings.SimpleTaskbarLayout.MarginRight * taskbar.ScaleFactor)) + 1,
                    Height = Convert.ToInt32(taskbar.TaskbarRect.Bottom - taskbar.TaskbarRect.Top - (settings.SimpleTaskbarLayout.MarginBottom * taskbar.ScaleFactor)) + 1
                };

                region = LocalPInvoke.CreateRoundRectRgn(taskbarEffectiveRegion.Left, taskbarEffectiveRegion.Top, taskbarEffectiveRegion.Width, taskbarEffectiveRegion.Height, taskbarEffectiveRegion.CornerRadius, taskbarEffectiveRegion.CornerRadius);
                ApplyShape(taskbar.TaskbarHwnd, region);
                if (settings.CompositionCompat)
                {
                    Interaction.UpdateTranslucentTB(taskbar.TaskbarHwnd);
                }
                return true;
            }
            catch (Exception)
            {
                return false;
            }
            finally
            {
                LocalPInvoke.DeleteObject(region);
            }
        }

        // Debug log for auto-hide experiments.
        private static readonly System.Diagnostics.Stopwatch debugClock = System.Diagnostics.Stopwatch.StartNew();
        public static void AutoHideLog(string message)
        {
            try
            {
                System.IO.File.AppendAllText(System.IO.Path.Combine(MainWindow.settingsFolder, "autohide-debug.log"),
                    $"{DateTime.Now:HH:mm:ss.fff} {debugClock.ElapsedMilliseconds,8}ms [t{Environment.CurrentManagedThreadId}] {message}{Environment.NewLine}");
            }
            catch (Exception) { }
        }

        private enum AutoHideState { Shown, Sliding, Hidden }

        // Shape per taskbar, without the auto-hide strip.
        private static readonly Dictionary<IntPtr, IntPtr> shapes = new();
        private static readonly Dictionary<IntPtr, AutoHideState> autoHideStates = new();
        // Rect at the last region change; SetWindowRgn raises the same event.
        private static readonly Dictionary<IntPtr, LocalPInvoke.RECT> lastRects = new();
        private static LocalPInvoke.WinEventDelegate taskbarMovedCallback;
        private static IntPtr taskbarMovedHook = IntPtr.Zero;

        private static int VisibleHeight(LocalPInvoke.RECT rect, out int height)
        {
            height = rect.Bottom - rect.Top;
            int screenBottom = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point(rect.Left, rect.Top)).Bounds.Bottom;
            return screenBottom - rect.Top;
        }

        // Visible height of a fully hidden taskbar, or 0.
        private static int AutoHiddenStripHeight(LocalPInvoke.RECT rect)
        {
            int visible = VisibleHeight(rect, out int height);
            return visible > 0 && visible * 16 <= height ? visible : 0;
        }

        public static bool IsAutoHidden(LocalPInvoke.RECT rect)
        {
            return AutoHiddenStripHeight(rect) != 0;
        }

        // True while auto-hide slides the taskbar.
        public static bool IsSliding(LocalPInvoke.RECT rect)
        {
            int visible = VisibleHeight(rect, out int height);
            return visible > 0 && visible < height && !IsAutoHidden(rect);
        }

        // Explorer can drop the strip when auto-hide is toggled.
        public static bool AutoHideStripIsMissing(IntPtr hwnd, LocalPInvoke.RECT rect)
        {
            int visible = AutoHiddenStripHeight(rect);
            if (visible == 0)
            {
                return false;
            }
            IntPtr region = LocalPInvoke.CreateRectRgn(0, 0, 0, 0);
            IntPtr uncovered = LocalPInvoke.CreateRectRgn(0, 0, rect.Right - rect.Left, visible);
            try
            {
                if (LocalPInvoke.GetWindowRgn(hwnd, region) == 0)
                {
                    return false;
                }
                // 1 = NULLREGION
                return LocalPInvoke.CombineRgn(uncovered, uncovered, region, 4) != 1;
            }
            finally
            {
                LocalPInvoke.DeleteObject(region);
                LocalPInvoke.DeleteObject(uncovered);
            }
        }

        // Shape plus the on-screen strip when hidden; shape alone otherwise.
        private static IntPtr RegionFor(IntPtr shape, LocalPInvoke.RECT rect, out AutoHideState state)
        {
            int visible = VisibleHeight(rect, out int height);
            IntPtr region = LocalPInvoke.CreateRectRgn(0, 0, 0, 0);
            LocalPInvoke.CombineRgn(region, shape, IntPtr.Zero, 5);
            int strip = AutoHiddenStripHeight(rect);
            if (strip != 0)
            {
                state = AutoHideState.Hidden;
                IntPtr add = LocalPInvoke.CreateRectRgn(0, 0, rect.Right - rect.Left, strip);
                LocalPInvoke.CombineRgn(region, region, add, 2);
                LocalPInvoke.DeleteObject(add);
            }
            else if (visible > 0 && visible < height)
            {
                state = AutoHideState.Sliding;
            }
            else
            {
                state = AutoHideState.Shown;
            }
            return region;
        }

        // Applies the shape for the taskbar's current position.
        private static void ApplyShape(IntPtr hwnd, IntPtr shape)
        {
            lock (shapes)
            {
                if (shapes.Remove(hwnd, out IntPtr old))
                {
                    LocalPInvoke.DeleteObject(old);
                }
                IntPtr copy = LocalPInvoke.CreateRectRgn(0, 0, 0, 0);
                LocalPInvoke.CombineRgn(copy, shape, IntPtr.Zero, 5);
                shapes[hwnd] = copy;

                LocalPInvoke.GetWindowRect(hwnd, out LocalPInvoke.RECT rect);
                IntPtr region = RegionFor(copy, rect, out AutoHideState state);
                autoHideStates[hwnd] = state;
                lastRects[hwnd] = rect;
                long t0 = debugClock.ElapsedMilliseconds;
                // The system owns the region after this call.
                LocalPInvoke.SetWindowRgn(hwnd, region, true);
                AutoHideLog($"build {hwnd} top={rect.Top} state={state} SetWindowRgn took {debugClock.ElapsedMilliseconds - t0}ms");
            }
        }

                private static void ForgetShape(IntPtr hwnd)
        {
            lock (shapes)
            {
                if (shapes.Remove(hwnd, out IntPtr old))
                {
                    LocalPInvoke.DeleteObject(old);
                }
                autoHideStates.Remove(hwnd);
                lastRects.Remove(hwnd);
            }
        }

        private static uint hookedProcess;

        // Re-applies the shape when explorer moves the taskbar.
        public static void WatchTaskbarMoves(IntPtr taskbarHwnd)
        {
            Application.Current?.Dispatcher.BeginInvoke(new Action(() =>
            {
                LocalPInvoke.GetWindowThreadProcessId(taskbarHwnd, out uint pid);
                if (pid == 0 || (taskbarMovedHook != IntPtr.Zero && pid == hookedProcess))
                {
                    return;
                }
                StopWatchingTaskbarMoves();
                lock (shapes)
                {
                    foreach (IntPtr shape in shapes.Values)
                    {
                        LocalPInvoke.DeleteObject(shape);
                    }
                    shapes.Clear();
                    autoHideStates.Clear();
                    lastRects.Clear();
                }
                taskbarMovedCallback ??= OnTaskbarMoved;
                taskbarMovedHook = LocalPInvoke.SetWinEventHook(LocalPInvoke.EVENT_OBJECT_LOCATIONCHANGE, LocalPInvoke.EVENT_OBJECT_LOCATIONCHANGE, IntPtr.Zero, taskbarMovedCallback, pid, 0, LocalPInvoke.WINEVENT_OUTOFCONTEXT);
                hookedProcess = pid;
                AutoHideLog($"hook installed for pid {pid}: {taskbarMovedHook}");
            }));
        }

        public static void StopWatchingTaskbarMoves()
        {
            if (taskbarMovedHook != IntPtr.Zero)
            {
                LocalPInvoke.UnhookWinEvent(taskbarMovedHook);
                taskbarMovedHook = IntPtr.Zero;
            }
        }

        private static void OnTaskbarMoved(IntPtr hook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
        {
            if (idObject != 0)
            {
                return;
            }
            lock (shapes)
            {
                if (!shapes.TryGetValue(hwnd, out IntPtr shape))
                {
                    return;
                }
                LocalPInvoke.GetWindowRect(hwnd, out LocalPInvoke.RECT rect);
                if (lastRects.TryGetValue(hwnd, out LocalPInvoke.RECT before) &&
                    before.Left == rect.Left && before.Top == rect.Top && before.Right == rect.Right && before.Bottom == rect.Bottom)
                {
                    return;
                }
                lastRects[hwnd] = rect;
                IntPtr region = RegionFor(shape, rect, out AutoHideState state);
                autoHideStates.TryGetValue(hwnd, out AutoHideState last);
                if (state == last && state != AutoHideState.Hidden)
                {
                    AutoHideLog($"hook {hwnd} top={rect.Top} {last}->{state} skipped");
                    LocalPInvoke.DeleteObject(region);
                    return;
                }
                autoHideStates[hwnd] = state;
                long t0 = debugClock.ElapsedMilliseconds;
                // The system owns the region after this call.
                LocalPInvoke.SetWindowRgn(hwnd, region, true);
                LocalPInvoke.GetWindowRect(hwnd, out LocalPInvoke.RECT after);
                AutoHideLog($"hook {hwnd} top={rect.Top} {last}->{state} event@{time} start@{t0}ms SetWindowRgn took {debugClock.ElapsedMilliseconds - t0}ms, top after={after.Top}");
            }
        }

        /// <summary>
        /// Creates a dynamic region for a specific taskbar and applies it.
        /// </summary>
        /// <returns>
        /// a bool indicating success.
        /// </returns>
        public static bool UpdateDynamicTaskbar(Types.Taskbar taskbar, Types.Settings settings)
        {
            IntPtr workingRegion = IntPtr.Zero;
            IntPtr trayRegion = IntPtr.Zero;
            IntPtr widgetsRegion = IntPtr.Zero;
            IntPtr clockRegion = IntPtr.Zero;
            try
            {
                int centredDistanceFromEdge = 0;

                // Create an effective region to be applied to the taskbar for the applist
                Types.EffectiveRegion taskbarEffectiveRegion = new Types.EffectiveRegion
                {
                    CornerRadius = Convert.ToInt32(settings.DynamicAppListLayout.CornerRadius * taskbar.ScaleFactor),
                    Top = Convert.ToInt32(settings.DynamicAppListLayout.MarginTop * taskbar.ScaleFactor),
                    Left = Convert.ToInt32(settings.DynamicAppListLayout.MarginLeft * taskbar.ScaleFactor),
                    Width = Convert.ToInt32(taskbar.TaskbarRect.Right - taskbar.TaskbarRect.Left - (settings.DynamicAppListLayout.MarginRight * taskbar.ScaleFactor)) + 1,
                    Height = Convert.ToInt32(taskbar.TaskbarRect.Bottom - taskbar.TaskbarRect.Top - (settings.DynamicAppListLayout.MarginBottom * taskbar.ScaleFactor)) + 1
                };

                // Create an effective region to be applied to the taskbar for the applist
                Types.EffectiveRegion centredEffectiveRegion = new Types.EffectiveRegion
                {
                    CornerRadius = Convert.ToInt32(settings.DynamicAppListLayout.CornerRadius * taskbar.ScaleFactor),
                    Top = Convert.ToInt32(settings.DynamicAppListLayout.MarginTop * taskbar.ScaleFactor),
                    Left = Convert.ToInt32(settings.DynamicAppListLayout.MarginRight * taskbar.ScaleFactor) - 1,
                    Width = Convert.ToInt32(taskbar.TaskbarRect.Right - taskbar.TaskbarRect.Left - (settings.DynamicAppListLayout.MarginRight * taskbar.ScaleFactor)) + 1,
                    Height = Convert.ToInt32(taskbar.TaskbarRect.Bottom - taskbar.TaskbarRect.Top - (settings.DynamicAppListLayout.MarginBottom * taskbar.ScaleFactor)) + 1
                };

                // Create an effective region to be applied to the taskbar for the tray
                Types.EffectiveRegion trayEffectiveRegion = new Types.EffectiveRegion
                {
                    CornerRadius = Convert.ToInt32(settings.DynamicTrayLayout.CornerRadius * taskbar.ScaleFactor),
                    Top = Convert.ToInt32(settings.DynamicTrayLayout.MarginTop * taskbar.ScaleFactor),
                    Left = Convert.ToInt32((settings.DynamicTrayLayout.MarginLeft * taskbar.ScaleFactor) - (3 * taskbar.ScaleFactor)), // Add extra margin for taskbar left as there's no "padding" provided by Windows and always looks weird as soon as you trim it otherwise.
                    Width = Convert.ToInt32(taskbar.TaskbarRect.Right - taskbar.TaskbarRect.Left - (settings.DynamicTrayLayout.MarginRight * taskbar.ScaleFactor)) + 1,
                    Height = Convert.ToInt32(taskbar.TaskbarRect.Bottom - taskbar.TaskbarRect.Top - (settings.DynamicTrayLayout.MarginBottom * taskbar.ScaleFactor)) + 1
                };

                Types.EffectiveRegion widgetsEffectiveRegion = new Types.EffectiveRegion
                {
                    CornerRadius = Convert.ToInt32(settings.DynamicWidgetsLayout.CornerRadius * taskbar.ScaleFactor),
                    Top = Convert.ToInt32(settings.DynamicWidgetsLayout.MarginTop * taskbar.ScaleFactor),
                    Left = Convert.ToInt32(settings.DynamicWidgetsLayout.MarginLeft * taskbar.ScaleFactor),
                    Width = Convert.ToInt32(settings.WidgetsWidth * taskbar.ScaleFactor - (settings.DynamicWidgetsLayout.MarginRight * taskbar.ScaleFactor)) + 1,
                    Height = Convert.ToInt32(taskbar.TaskbarRect.Bottom - taskbar.TaskbarRect.Top - (settings.DynamicWidgetsLayout.MarginBottom * taskbar.ScaleFactor)) + 1
                };


                Types.EffectiveRegion secondaryClockRegion = new Types.EffectiveRegion
                {
                    CornerRadius = Convert.ToInt32(settings.DynamicSecondaryClockLayout.CornerRadius * taskbar.ScaleFactor),
                    Top = Convert.ToInt32(settings.DynamicSecondaryClockLayout.MarginTop * taskbar.ScaleFactor),
                    Left = (taskbar.TaskbarRect.Right - taskbar.TaskbarRect.Left) - settings.ClockWidth - Convert.ToInt32(settings.DynamicSecondaryClockLayout.MarginLeft * taskbar.ScaleFactor),
                    Width = Convert.ToInt32(settings.ClockWidth * taskbar.ScaleFactor - (settings.DynamicSecondaryClockLayout.MarginRight * taskbar.ScaleFactor)) + 1,
                    Height = Convert.ToInt32(taskbar.TaskbarRect.Bottom - taskbar.TaskbarRect.Top - (settings.DynamicSecondaryClockLayout.MarginBottom * taskbar.ScaleFactor)) + 1
                };

                centredDistanceFromEdge = taskbar.TaskbarRect.Right - taskbar.AppListRect.Right - Convert.ToInt32(2 * taskbar.ScaleFactor);

                // If on Windows 10, add an extra 20 logical pixels for the grabhandle
                if (!settings.IsWindows11)
                {
                    centredDistanceFromEdge -= Convert.ToInt32(20 * taskbar.ScaleFactor);
                }

                // Create region for if the taskbar is centred by take the right-to-right distance (centredDistanceFromEdge) off from both sides, as well as the margin
                if (settings.IsCentred)
                {
                    int centredLeft = centredDistanceFromEdge + centredEffectiveRegion.Left;

                    // If the app list doesn't fit, Windows pushes it left of centre; don't clip Start/Search.
                    if (taskbar.AppListRectFromXaml)
                    {
                        int measuredLeft = taskbar.AppListRect.Left - taskbar.TaskbarRect.Left - Convert.ToInt32(2 * taskbar.ScaleFactor) + centredEffectiveRegion.Left;
                        centredLeft = Math.Min(centredLeft, Math.Max(measuredLeft, taskbarEffectiveRegion.Left));
                    }

                    workingRegion = LocalPInvoke.CreateRoundRectRgn(
                        centredLeft,
                        centredEffectiveRegion.Top,
                        centredEffectiveRegion.Width - centredDistanceFromEdge,
                        centredEffectiveRegion.Height,
                        centredEffectiveRegion.CornerRadius,
                        centredEffectiveRegion.CornerRadius
                        );
                }

                // Create a region for if the taskbar is left-aligned, right-to-right distance (centredDistanceFromEdge) off from the right-hand side, as well as the margin
                else
                {

                    workingRegion = LocalPInvoke.CreateRoundRectRgn(
                        taskbarEffectiveRegion.Left,
                        taskbarEffectiveRegion.Top,
                        taskbarEffectiveRegion.Width - centredDistanceFromEdge,
                        taskbarEffectiveRegion.Height,
                        taskbarEffectiveRegion.CornerRadius,
                        taskbarEffectiveRegion.CornerRadius
                        );
                }

                if (settings.ShowSecondaryClock && taskbar.IsSecondary)
                {
                    clockRegion = LocalPInvoke.CreateRoundRectRgn(
                        secondaryClockRegion.Left,
                        secondaryClockRegion.Top,
                        secondaryClockRegion.Width + secondaryClockRegion.Left,
                        secondaryClockRegion.Height,
                        secondaryClockRegion.CornerRadius,
                        secondaryClockRegion.CornerRadius
                        );
                    LocalPInvoke.CombineRgn(workingRegion, clockRegion, workingRegion, 2);
                }

                // If the user has it enabled and the tray handle isn't null, create a region for the system tray and merge it with the taskbar region
                if (settings.ShowTray && taskbar.TrayHwnd != IntPtr.Zero)
                {
                    trayRegion = LocalPInvoke.CreateRoundRectRgn(
                        (taskbar.TrayRect.Left - taskbar.TaskbarRect.Left) - trayEffectiveRegion.Left,
                        trayEffectiveRegion.Top,
                        trayEffectiveRegion.Width,
                        trayEffectiveRegion.Height,
                        trayEffectiveRegion.CornerRadius,
                        trayEffectiveRegion.CornerRadius
                        );

                    LocalPInvoke.CombineRgn(workingRegion, trayRegion, workingRegion, 2);
                }

                if (settings.ShowWidgets)
                {
                    widgetsRegion = LocalPInvoke.CreateRoundRectRgn(
                        widgetsEffectiveRegion.Left,
                        widgetsEffectiveRegion.Top,
                        widgetsEffectiveRegion.Width,
                        widgetsEffectiveRegion.Height,
                        widgetsEffectiveRegion.CornerRadius,
                        widgetsEffectiveRegion.CornerRadius
                        );
                    LocalPInvoke.CombineRgn(workingRegion, widgetsRegion, workingRegion, 2);
                }


                // Apply the final region to the taskbar
                ApplyShape(taskbar.TaskbarHwnd, workingRegion);
                if (settings.CompositionCompat)
                {
                    Interaction.UpdateTranslucentTB(taskbar.TaskbarHwnd);
                }

                return true;
            }
            catch (Exception)
            {
                return false;
            }
            finally
            {
                LocalPInvoke.DeleteObject(clockRegion);
                LocalPInvoke.DeleteObject(widgetsRegion);
                LocalPInvoke.DeleteObject(trayRegion);
                LocalPInvoke.DeleteObject(workingRegion);
            }

        }

        /// <summary>
        /// Checks if there are any new taskbars, or if any taskbars are no longer present.
        /// </summary>
        /// <returns>
        /// a bool indicating success.
        /// </returns>
        public static bool TaskbarCountOrHandleChanged(int taskbarCount, IntPtr mainTaskbarHandle)
        {
            List<IntPtr> currentTaskbars = new List<IntPtr>();
            bool otherTaskbarsExist = true;
            IntPtr hwndPrevious = IntPtr.Zero;
            currentTaskbars.Add(LocalPInvoke.FindWindowExA(IntPtr.Zero, hwndPrevious, "Shell_TrayWnd", null));

            if (currentTaskbars[0] == IntPtr.Zero)
            {
                return false;
            }

            if (currentTaskbars[0] != mainTaskbarHandle)
            {
                return true;
            }

            while (otherTaskbarsExist)
            {
                IntPtr hwndCurrent = LocalPInvoke.FindWindowExA(IntPtr.Zero, hwndPrevious, "Shell_SecondaryTrayWnd", null);
                hwndPrevious = hwndCurrent;

                if (hwndCurrent == IntPtr.Zero)
                {
                    otherTaskbarsExist = false;
                }
                else
                {
                    currentTaskbars.Add(hwndCurrent);
                }
            }
            if (currentTaskbars.Count != taskbarCount)
            {
                return true;
            }
            return false;
        }

        /// <summary>
        /// Checks if the provided update is valid.
        /// </summary>
        /// <returns>
        /// A bool indicating if the update is valid.
        /// </returns>
        public static bool CheckDynamicUpdateIsValid(Types.Taskbar currentTB, Types.Taskbar newTB)
        {
            // REMINDER: newTB will only have rect & hwnd info. Everything else will be null.

            // Check if either of the supplied taskbars are null
            if (currentTB == null || newTB == null)
            {
                return false;
            }

            // Check if the taskbar handles are different
            if (currentTB.TaskbarHwnd != newTB.TaskbarHwnd)
            {
                return false;
            }

            // Get width of app list. Not strictly necessary as the applist is always measured from the left but doing so just in case
            int newAppListWidth = newTB.AppListRect.Right - newTB.AppListRect.Left;
            int currentAppListWidth = currentTB.AppListRect.Right - currentTB.AppListRect.Left;

            if (newTB.AppListRect.Right >= newTB.TrayRect.Left && newTB.TrayRect.Left != 0)
            {
                return false;
            }

            if (newAppListWidth == newTB.TrayRect.Left && newTB.TrayRect.Left != 0)
            {
                return false;
            }

            if (newAppListWidth <= 20 * currentTB.ScaleFactor && newAppListWidth != 0)
            {
                return false;
            }

            if (newAppListWidth >= newTB.TaskbarRect.Right - newTB.TaskbarRect.Left && newAppListWidth != 0)
            {
                return false;
            }

            Debug.WriteLine($"Old width: {currentAppListWidth}\nNew width: {newAppListWidth}");
            return true;
        }


        /// <summary>Get AppList handle for win23h2 and later. </summary>
        public static Types.AppListXaml GetAppListSince23H2(IntPtr hwndTaskbarMain)
        {
            return new Types.AppListXaml(hwndTaskbarMain);
        }


        /// <summary>
        /// Collects information on any currently-present taskbars.
        /// </summary>
        /// <returns>
        /// A list of taskbars populated with information about their size, handles etc.
        /// </returns>
        public static List<Types.Taskbar> GenerateTaskbarInfo(bool isWindows11)
        {
            List<Types.Taskbar> retVal = new List<Types.Taskbar>();

            IntPtr hwndMain = LocalPInvoke.FindWindowExA(IntPtr.Zero, IntPtr.Zero, "Shell_TrayWnd", null); // Find main taskbar
            WatchTaskbarMoves(hwndMain);
            LocalPInvoke.GetWindowRect(hwndMain, out LocalPInvoke.RECT rectMain); // Get the RECT of the main taskbar
            IntPtr hrgnMain = IntPtr.Zero; // Set recovery region to IntPtr.Zero
            IntPtr hwndTray = LocalPInvoke.FindWindowExA(hwndMain, IntPtr.Zero, "TrayNotifyWnd", null); // Get handle to the main taskbar's tray
            LocalPInvoke.GetWindowRect(hwndTray, out LocalPInvoke.RECT rectTray); // Get the RECT for the main taskbar's tray
            IntPtr hwndAppList = LocalPInvoke.FindWindowExA(LocalPInvoke.FindWindowExA(hwndMain, IntPtr.Zero, "ReBarWindow32", null), IntPtr.Zero, "MSTaskSwWClass", null); // Get the handle to the main taskbar's app list
            LocalPInvoke.GetWindowRect(hwndAppList, out LocalPInvoke.RECT rectAppList);// Get the RECT for the main taskbar's app list
            Types.AppListXaml appList = GetAppListSince23H2(hwndMain);

            retVal.Add(new Types.Taskbar
            {
                AppListXaml = appList,
                TaskbarHwnd = hwndMain,
                TrayHwnd = hwndTray,
                AppListHwnd = hwndAppList,
                TaskbarRect = rectMain,
                TrayRect = rectTray,
                AppListRect = rectAppList,
                RecoveryHrgn = hrgnMain,
                ScaleFactor = Convert.ToDouble(LocalPInvoke.GetDpiForWindow(hwndMain)) / 96.00,
                TaskbarRes = $"{rectMain.Right - rectMain.Left} x {rectMain.Bottom - rectMain.Top}",
                Ignored = false,
                IsSecondary = false,
            });
            int style = LocalPInvoke.GetWindowLong(hwndMain, LocalPInvoke.GWL_EXSTYLE).ToInt32();
            if ((style & LocalPInvoke.WS_EX_LAYERED) != LocalPInvoke.WS_EX_LAYERED)
            {
                LocalPInvoke.SetWindowLong(hwndMain, LocalPInvoke.GWL_EXSTYLE, LocalPInvoke.GetWindowLong(hwndMain, LocalPInvoke.GWL_EXSTYLE).ToInt32() ^ LocalPInvoke.WS_EX_LAYERED);
                LocalPInvoke.SetLayeredWindowAttributes(hwndMain, 0, 255, LocalPInvoke.LWA_ALPHA);
            }




            bool i = true;
            IntPtr hwndPrevious = IntPtr.Zero;
            while (i)
            {
                IntPtr hwndCurrent = LocalPInvoke.FindWindowExA(IntPtr.Zero, hwndPrevious, "Shell_SecondaryTrayWnd", null);
                hwndPrevious = hwndCurrent;

                if (hwndCurrent == IntPtr.Zero)
                {
                    i = false;
                }
                else
                {
                    LocalPInvoke.GetWindowRect(hwndCurrent, out LocalPInvoke.RECT rectCurrent);
                    LocalPInvoke.GetWindowRgn(hwndCurrent, out IntPtr hrgnCurrent);
                    IntPtr hwndSecTray = IntPtr.Zero;
                    if (isWindows11)
                    {
                        IntPtr imd = LocalPInvoke.FindWindowExA(hwndCurrent, IntPtr.Zero, "Windows.UI.Composition.DesktopWindowContentBridge", null);
                        hwndSecTray = LocalPInvoke.FindWindowExA(hwndCurrent, imd, "Windows.UI.Composition.DesktopWindowContentBridge", null);
                    }
                    else
                    {
                        hwndSecTray = LocalPInvoke.FindWindowExA(hwndCurrent, IntPtr.Zero, "TrayNotifyWnd", null); // Get handle to this secondary taskbar's tray
                    }
                    LocalPInvoke.GetWindowRect(hwndSecTray, out LocalPInvoke.RECT rectSecTray); // Get the RECT for this secondary taskbar's tray
                    IntPtr hwndWorkerW = LocalPInvoke.FindWindowExA(hwndCurrent, IntPtr.Zero, "WorkerW", null);
                    IntPtr hwndSecAppList = IntPtr.Zero;
                    // windows 11 22H2 has multiple WorkerW handles.
                    while (hwndWorkerW != IntPtr.Zero)
                    {
                        hwndSecAppList = LocalPInvoke.FindWindowExA(hwndWorkerW, IntPtr.Zero, "MSTaskListWClass", null); // Get the handle to the main taskbar's app list
                        if (hwndSecAppList != IntPtr.Zero)
                        {
                            break;
                        }
                        hwndWorkerW = LocalPInvoke.FindWindowExA(hwndCurrent, hwndWorkerW, "WorkerW", null);
                    }
                    LocalPInvoke.GetWindowRect(hwndSecAppList, out LocalPInvoke.RECT rectSecAppList);// Get the RECT for this secondary taskbar's app list
                    Types.AppListXaml appListSec = GetAppListSince23H2(hwndCurrent);
                    retVal.Add(new Types.Taskbar
                    {
                        AppListXaml = appListSec,
                        TaskbarHwnd = hwndCurrent,
                        TrayHwnd = hwndSecTray,
                        AppListHwnd = hwndSecAppList,
                        TaskbarRect = rectCurrent,
                        TrayRect = rectSecTray,
                        AppListRect = rectSecAppList,
                        RecoveryHrgn = hrgnCurrent,
                        ScaleFactor = Convert.ToDouble(LocalPInvoke.GetDpiForWindow(hwndCurrent)) / 96.00,
                        TaskbarRes = $"{rectCurrent.Right - rectCurrent.Left} x {rectCurrent.Bottom - rectCurrent.Top}",
                        Ignored = false,
                        IsSecondary = true,
                    });
                    style = LocalPInvoke.GetWindowLong(hwndCurrent, LocalPInvoke.GWL_EXSTYLE).ToInt32();
                    if ((style & LocalPInvoke.WS_EX_LAYERED) != LocalPInvoke.WS_EX_LAYERED)
                    {
                        LocalPInvoke.SetWindowLong(hwndCurrent, LocalPInvoke.GWL_EXSTYLE, LocalPInvoke.GetWindowLong(hwndCurrent, LocalPInvoke.GWL_EXSTYLE).ToInt32() ^ LocalPInvoke.WS_EX_LAYERED);
                        LocalPInvoke.SetLayeredWindowAttributes(hwndCurrent, 0, 255, LocalPInvoke.LWA_ALPHA);
                    }
                }
            }

            //foreach (var tb in retVal)
            //{
            //    TaskbarShouldBeFilled(tb.TaskbarHwnd);
            //}
            return retVal;
        }

        /// <summary>
        /// Checks if the given taskbar should be filled to the edge of the screen.
        /// </summary>
        /// <returns>
        /// A bool indicating whether or not the taskbar needs to be filled.
        /// </returns>
        public static bool TaskbarShouldBeFilled(IntPtr taskbarHwnd, Types.Settings settings)
        {
            bool retVal = false;

            if (settings.FillOnMaximise)
            {
                // Attempt to check for if alt+tab/task switcher is open (Windows 11 only)
                IntPtr topHwnd = LocalPInvoke.WindowFromPoint(new LocalPInvoke.POINT() { x = 0, y = 0 });
                StringBuilder windowClass = new StringBuilder(1024);
                try
                {
                    LocalPInvoke.GetClassName(topHwnd, windowClass, 1024);

                    if (windowClass.ToString() == "XamlExplorerHostIslandWindow" && settings.FillOnTaskSwitch)
                    {
                        return true;
                    }
                }
                catch (Exception) { }

                List<IntPtr> windowList = Interaction.GetTopLevelWindows();
                foreach (IntPtr windowHwnd in windowList)
                {
                    if (LocalPInvoke.IsWindowVisible(windowHwnd))
                    {
                        if (LocalPInvoke.MonitorFromWindow(taskbarHwnd, 2) == LocalPInvoke.MonitorFromWindow(windowHwnd, 2))
                        {
                            LocalPInvoke.DwmGetWindowAttribute(windowHwnd, LocalPInvoke.DWMWINDOWATTRIBUTE.Cloaked, out bool isCloaked, 0x4);
                            if (!isCloaked)
                            {
                                LocalPInvoke.WINDOWPLACEMENT lpwndpl = new LocalPInvoke.WINDOWPLACEMENT();
                                LocalPInvoke.GetWindowPlacement(windowHwnd, ref lpwndpl);
                                if (lpwndpl.ShowCmd == LocalPInvoke.ShowWindowCommands.ShowMaximized)
                                {
                                    retVal = true;
                                }
                            }
                        }
                    }
                }
            }

            return retVal;
        }

        /// <summary>
        /// Sets the appbar properties of the taskbar.
        /// </summary>
        public static void SetTaskbarState(LocalPInvoke.AppBarStates option, IntPtr hwnd)
        {
            LocalPInvoke.APPBARDATA msgData = new LocalPInvoke.APPBARDATA();
            msgData.cbSize = (uint)Marshal.SizeOf(msgData);
            msgData.hWnd = hwnd;
            msgData.lParam = (int)option;
            LocalPInvoke.SHAppBarMessage(LocalPInvoke.ABM.SetState, ref msgData);
        }


    }
}
