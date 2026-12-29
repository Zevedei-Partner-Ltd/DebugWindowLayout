using EnvDTE;
using EnvDTE80;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace DebugWindowLayout
{
    internal sealed class DebugWindowLayoutController
    {
        private readonly AsyncPackage _package;
        private readonly DTE2 _dte;
        private bool _arrangeLoopRunning;
        private bool _arrangeAgain;
        private bool _nextArrangeRequiresAutoEnabled;
        private bool _nextArrangeBringsToFront;
        private int _arrangeGeneration;

        public DebugWindowLayoutController(AsyncPackage package, DTE2 dte)
        {
            _package = package;
            _dte = dte;
        }

        public void ScheduleAutoArrange()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            StartArrangeLoop(requireAutoEnabled: true, bringToFront: false);
        }

        public void ArrangeNow()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            StartArrangeLoop(requireAutoEnabled: false, bringToFront: true);
        }

        public void ShiftWindows()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            _arrangeGeneration++;
            _arrangeAgain = false;
            _package.JoinableTaskFactory.RunAsync(async delegate
            {
                try
                {
                    await ShiftWindowsAsync();
                }
                catch (Exception ex)
                {
                    await ShowMessageAsync("Could not shift debug windows:\n" + ex.Message);
                }
            }).FileAndForget("DebugWindowLayout/ShiftWindows");
        }

        public void OpenConfig()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            _package.JoinableTaskFactory.RunAsync(async delegate
            {
                try
                {
                    var configPath = await GetConfigPathAsync();
                    if (configPath == null)
                    {
                        await ShowMessageAsync("Open a solution first.");
                        return;
                    }

                    if (!File.Exists(configPath))
                    {
                        var processes = await GetDebuggedProcessesAsync();
                        var config = CreateStarterConfig(processes);
                        config.Save(configPath);
                    }

                    await _package.JoinableTaskFactory.SwitchToMainThreadAsync();
                    VsShellUtilities.OpenDocument(_package, configPath);
                }
                catch (Exception ex)
                {
                    await ShowMessageAsync("Could not open the layout config:\n" + ex.Message);
                }
            }).FileAndForget("DebugWindowLayout/OpenConfig");
        }

        /// <summary>
        /// Adds rules for all currently debugged program windows to the existing config
        /// without touching rules that are already present.
        /// </summary>
        public void CaptureWindows()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            _package.JoinableTaskFactory.RunAsync(async delegate
            {
                try
                {
                    await CaptureWindowsAsync();
                }
                catch (Exception ex)
                {
                    await ShowMessageAsync("Could not capture debug windows:\n" + ex.Message);
                }
            }).FileAndForget("DebugWindowLayout/CaptureWindows");
        }

        private void StartArrangeLoop(bool requireAutoEnabled, bool bringToFront)
        {
            ThreadHelper.ThrowIfNotOnUIThread();

            if (_arrangeAgain)
            {
                _nextArrangeRequiresAutoEnabled &= requireAutoEnabled;
                _nextArrangeBringsToFront |= bringToFront;
            }
            else
            {
                _nextArrangeRequiresAutoEnabled = requireAutoEnabled;
                _nextArrangeBringsToFront = bringToFront;
            }

            if (_arrangeLoopRunning)
            {
                _arrangeAgain = true;
                return;
            }

            _arrangeLoopRunning = true;
            _package.JoinableTaskFactory.RunAsync(async delegate
            {
                try
                {
                    do
                    {
                        _arrangeAgain = false;
                        await ArrangeWithRetriesAsync(_nextArrangeRequiresAutoEnabled, _nextArrangeBringsToFront, _arrangeGeneration);
                    }
                    while (_arrangeAgain);
                }
                catch (Exception ex)
                {
                    await ShowMessageAsync("Debug Window Layout failed:\n" + ex.Message);
                }
                finally
                {
                    _arrangeLoopRunning = false;
                }
            }).FileAndForget("DebugWindowLayout/ArrangeLoop");
        }

        private async Task ArrangeWithRetriesAsync(bool requireAutoEnabled, bool bringToFront, int generation)
        {
            var configPath = await GetConfigPathAsync();
            if (generation != _arrangeGeneration)
                return;

            var config = LayoutConfig.LoadOrDefault(configPath);

            if (!config.Enabled || (requireAutoEnabled && !config.AutoArrangeOnDebug))
                return;

            var stableIterations = 0;
            var lastFoundCount = -1;

            for (var attempt = 0; attempt < config.RetryCount && generation == _arrangeGeneration; attempt++)
            {
                var processes = await GetDebuggedProcessesAsync();
                if (generation != _arrangeGeneration)
                    return;

                if (processes.Count > 0)
                {
                    var foundCount = ArrangeOnce(processes, config, bringToFront);

                    if (foundCount > 0 && foundCount == lastFoundCount)
                        stableIterations++;
                    else
                        stableIterations = 0;

                    lastFoundCount = foundCount;

                    var expectedCount = config.Rules != null && config.Rules.Count > 0
                        ? config.Rules.Count
                        : processes.Count;

                    // Only stop early when every expected debug window has appeared and the set is stable.
                    if (foundCount >= expectedCount && stableIterations >= 2)
                        break;
                }

                await Task.Delay(config.RetryMilliseconds);
            }
        }

        private int ArrangeOnce(IReadOnlyList<DebugProcessInfo> processes, LayoutConfig config, bool bringToFront)
        {
            var monitors = MonitorManager.GetMonitors();
            if (monitors.Count == 0)
                return 0;

            var windows = WindowManager.EnumerateVisibleWindows();
            if (config.Rules != null && config.Rules.Count > 0)
                return ArrangeRules(processes, windows, monitors, config, bringToFront);

            return ArrangeAutoGrid(processes, windows, monitors, config, bringToFront);
        }

        private int ArrangeRules(
            IReadOnlyList<DebugProcessInfo> processes,
            IReadOnlyList<WindowInfo> windows,
            IReadOnlyList<MonitorInfo> monitors,
            LayoutConfig config,
            bool bringToFront)
        {
            var assigned = new HashSet<IntPtr>();
            var placements = new List<RulePlacement>();

            foreach (var rule in config.Rules)
            {
                var window = WindowManager.FindForRule(rule, processes, windows, assigned);
                if (window == null)
                    continue;

                var monitor = MonitorManager.SelectMonitor(monitors, rule.Monitor ?? config.TargetMonitor);
                var area = config.UseWorkingArea ? monitor.WorkingArea : monitor.Bounds;
                var normalized = (rule.Bounds?.Clamp() ?? ZoneToBounds(rule.Zone)).Clamp();

                assigned.Add(window.Handle);
                placements.Add(new RulePlacement
                {
                    Window = window,
                    Area = area,
                    Bounds = normalized,
                    // Rules pointing at the same zone on the same monitor share that zone.
                    ShareKey = (monitor.DeviceName ?? monitor.Handle.ToString()) + "|" + BoundsKey(normalized)
                });
            }

            return ApplyPlacements(placements, config, bringToFront);
        }

        private int ApplyPlacements(List<RulePlacement> placements, LayoutConfig config, bool bringToFront)
        {
            var moved = 0;

            foreach (var group in placements.GroupBy(p => p.ShareKey, StringComparer.Ordinal))
            {
                var sharing = group.ToList();
                if (sharing.Count == 1)
                {
                    if (MoveWindow(sharing[0], sharing[0].Bounds, config, bringToFront))
                        moved++;
                    continue;
                }

                var first = sharing[0];
                var zonePixels = ToPixelBounds(first.Area, first.Bounds, config.Margin);
                // Landscape areas are tiled from left to right, portrait areas from top to bottom.
                var cells = SplitZone(first.Bounds, sharing.Count, zonePixels.Width >= zonePixels.Height);

                for (var i = 0; i < sharing.Count; i++)
                {
                    if (MoveWindow(sharing[i], cells[i], config, bringToFront))
                        moved++;
                }
            }

            return moved;
        }

        private static bool MoveWindow(RulePlacement placement, NormalizedBounds bounds, LayoutConfig config, bool bringToFront)
        {
            var target = ToPixelBounds(placement.Area, bounds, config.Margin);
            return WindowManager.MoveWindow(placement.Window, target, config.RestoreBeforeMove, bringToFront);
        }

        private int ArrangeAutoGrid(
            IReadOnlyList<DebugProcessInfo> processes,
            IReadOnlyList<WindowInfo> windows,
            IReadOnlyList<MonitorInfo> monitors,
            LayoutConfig config,
            bool bringToFront)
        {
            var debugWindows = WindowManager.MatchWindowsToProcesses(processes, windows)
                .Select(m => m.Window)
                .ToList();
            if (debugWindows.Count == 0)
                return 0;

            var monitor = MonitorManager.SelectMonitor(monitors, config.TargetMonitor);
            var area = config.UseWorkingArea ? monitor.WorkingArea : monitor.Bounds;
            var cells = BuildGrid(debugWindows.Count);

            for (var i = 0; i < debugWindows.Count; i++)
            {
                var target = ToPixelBounds(area, cells[i], config.Margin);
                WindowManager.MoveWindow(debugWindows[i], target, config.RestoreBeforeMove, bringToFront);
            }

            return debugWindows.Count;
        }

        private async Task<IReadOnlyList<DebugProcessInfo>> GetDebuggedProcessesAsync()
        {
            await _package.JoinableTaskFactory.SwitchToMainThreadAsync();
            var result = new List<DebugProcessInfo>();

            try
            {
                foreach (EnvDTE.Process process in _dte.Debugger.DebuggedProcesses)
                {
                    var name = WindowManager.NormalizeProcessName(process.Name);
                    if (string.IsNullOrWhiteSpace(name))
                    {
                        try { name = System.Diagnostics.Process.GetProcessById(process.ProcessID).ProcessName; }
                        catch { }
                    }

                    if (!string.IsNullOrWhiteSpace(name))
                    {
                        result.Add(new DebugProcessInfo
                        {
                            ProcessId = process.ProcessID,
                            Name = name
                        });
                    }
                }
            }
            catch
            {
                // Debugger state can change while enumerating. The retry loop will try again.
            }

            return result
                .GroupBy(p => p.ProcessId)
                .Select(g => g.First())
                .ToList();
        }

        private async Task<string> GetConfigPathAsync()
        {
            await _package.JoinableTaskFactory.SwitchToMainThreadAsync();
            return LayoutConfigStorage.GetConfigPath(_dte);
        }

        private LayoutConfig CreateStarterConfig(IReadOnlyList<DebugProcessInfo> processes)
        {
            var config = new LayoutConfig();
            var unique = processes.Select(p => p.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

            if (unique.Count == 1)
            {
                config.Rules.Add(new LayoutRule { Process = unique[0], Zone = LayoutZone.Full });
            }
            else if (unique.Count == 2)
            {
                config.Rules.Add(new LayoutRule { Process = unique[0], Zone = LayoutZone.Left });
                config.Rules.Add(new LayoutRule { Process = unique[1], Zone = LayoutZone.Right });
            }
            else if (unique.Count > 0)
            {
                var grid = BuildGrid(unique.Count);
                for (var i = 0; i < unique.Count; i++)
                {
                    config.Rules.Add(new LayoutRule
                    {
                        Process = unique[i],
                        Bounds = grid[i]
                    });
                }
            }

            return config;
        }

        private async Task ShiftWindowsAsync()
        {
            var processes = await GetDebuggedProcessesAsync();
            if (processes.Count == 0)
            {
                await ShowMessageAsync("No debugged processes found. Start debugging first.");
                return;
            }

            var configPath = await GetConfigPathAsync();
            var config = LayoutConfig.LoadOrDefault(configPath);
            var monitors = MonitorManager.GetMonitors();
            if (monitors.Count < 2)
            {
                await ShowMessageAsync("At least two monitors are required to shift debug windows.");
                return;
            }

            var windows = WindowManager.EnumerateVisibleWindows();
            var selected = new List<WindowInfo>();
            var assigned = new HashSet<IntPtr>();
            foreach (var rule in config.Rules)
            {
                var window = WindowManager.FindForRule(rule, processes, windows, assigned);
                if (window != null && assigned.Add(window.Handle))
                    selected.Add(window);
            }

            foreach (var match in WindowManager.MatchWindowsToProcesses(processes, windows, assigned))
            {
                if (assigned.Add(match.Window.Handle))
                    selected.Add(match.Window);
            }

            if (selected.Count == 0)
            {
                await ShowMessageAsync("No visible windows of the debugged processes were found.");
                return;
            }

            var failed = 0;
            foreach (var window in selected)
            {
                if (NativeMethods.IsIconic(window.Handle))
                    NativeMethods.ShowWindow(window.Handle, NativeMethods.SW_RESTORE);

                var source = MonitorManager.GetMonitorForWindow(monitors, window.Handle);
                var index = -1;
                for (var i = 0; i < monitors.Count; i++)
                {
                    if (monitors[i].Handle == source.Handle)
                    {
                        index = i;
                        break;
                    }
                }

                if (index < 0 || !WindowManager.TryGetVisibleBounds(window.Handle, out var rect))
                {
                    failed++;
                    continue;
                }

                var destination = monitors[(index + 1) % monitors.Count];
                var sourceArea = config.UseWorkingArea ? source.WorkingArea : source.Bounds;
                var targetArea = config.UseWorkingArea ? destination.WorkingArea : destination.Bounds;
                if (sourceArea.Width <= 0 || sourceArea.Height <= 0 || targetArea.Width <= 0 || targetArea.Height <= 0)
                {
                    failed++;
                    continue;
                }

                var target = new Rect
                {
                    Left = targetArea.Left + (int)Math.Round((double)(rect.Left - sourceArea.Left) * targetArea.Width / sourceArea.Width),
                    Top = targetArea.Top + (int)Math.Round((double)(rect.Top - sourceArea.Top) * targetArea.Height / sourceArea.Height),
                    Right = targetArea.Left + (int)Math.Round((double)(rect.Right - sourceArea.Left) * targetArea.Width / sourceArea.Width),
                    Bottom = targetArea.Top + (int)Math.Round((double)(rect.Bottom - sourceArea.Top) * targetArea.Height / sourceArea.Height)
                };
                if (!WindowManager.MoveWindow(window, target, restoreBeforeMove: true))
                    failed++;
            }

            if (failed > 0)
                await ShowMessageAsync("Could not shift " + failed + " of " + selected.Count + " debug window(s).");
        }

        private async Task CaptureWindowsAsync()
        {
            var configPath = await GetConfigPathAsync();
            if (configPath == null)
            {
                await ShowMessageAsync("Open a solution first.");
                return;
            }

            var processes = await GetDebuggedProcessesAsync();
            if (processes.Count == 0)
            {
                await ShowMessageAsync("No debugged processes found. Start debugging first, then capture again.");
                return;
            }

            await _package.JoinableTaskFactory.SwitchToMainThreadAsync();

            var monitors = MonitorManager.GetMonitors();
            if (monitors.Count == 0)
            {
                await ShowMessageAsync("No monitors could be enumerated.");
                return;
            }

            var windows = WindowManager.EnumerateVisibleWindows();
            var config = LayoutConfig.LoadOrDefault(configPath);

            // Windows already matched by existing rules keep their rule and are never duplicated.
            var covered = new HashSet<IntPtr>();
            foreach (var rule in config.Rules)
            {
                var matched = WindowManager.FindForRule(rule, processes, windows, covered);
                if (matched != null)
                    covered.Add(matched.Handle);
            }

            var matches = WindowManager.MatchWindowsToProcesses(processes, windows, covered);

            var added = new List<string>();
            foreach (var match in matches)
            {
                var rule = BuildRuleFromWindow(match, config, monitors);
                if (rule != null)
                {
                    config.Rules.Add(rule);
                    added.Add(match.Process.Name);
                }
            }

            if (added.Count == 0)
            {
                await ShowMessageAsync(config.Rules.Count > 0
                    ? "Every debugged window is already covered by the existing rules. Nothing was changed."
                    : "No visible windows of the debugged processes were found.");
                return;
            }

            config.Save(configPath);
            RefreshOptionsPage();
            await ShowMessageAsync(
                "Added " + added.Count + " rule(s): " + string.Join(", ", added.Distinct(StringComparer.OrdinalIgnoreCase)) + ".\n" +
                "Existing rules were kept unchanged.");
        }

        /// <summary>
        /// Reloads the cached options page instance (if any) so it immediately shows the captured rules.
        /// Must be called on the UI thread.
        /// </summary>
        private void RefreshOptionsPage()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (_package.GetDialogPage(typeof(DebugWindowLayoutOptionsPage)) is DebugWindowLayoutOptionsPage page)
                page.LoadSettingsFromStorage();
        }

        private static LayoutRule BuildRuleFromWindow(
            ProcessWindowMatch match,
            LayoutConfig config,
            IReadOnlyList<MonitorInfo> monitors)
        {
            var window = match.Window;
            if (!WindowManager.TryGetVisibleBounds(window.Handle, out var rect))
                return null;

            var monitor = MonitorManager.GetMonitorForWindow(monitors, window.Handle)
                ?? MonitorManager.SelectMonitor(monitors, config.TargetMonitor);
            if (monitor == null)
                return null;

            var area = config.UseWorkingArea ? monitor.WorkingArea : monitor.Bounds;
            if (area.Width <= 0 || area.Height <= 0)
                return null;

            // Inverse of the placement math so re-applying the rule reproduces the captured rectangle.
            var bounds = ToNormalizedBounds(area, rect, config.Margin);
            if (bounds == null)
                return null;

            var rule = new LayoutRule
            {
                Process = match.Process.Name,
                Bounds = bounds
            };

            // Only pin the monitor explicitly when it differs from the global target monitor.
            if (monitor.DisplayNumber.HasValue && monitor.DisplayNumber.Value != config.TargetMonitor)
                rule.Monitor = monitor.DisplayNumber.Value;

            return rule;
        }

        private static List<NormalizedBounds> BuildGrid(int count)
        {
            var result = new List<NormalizedBounds>();
            if (count <= 0)
                return result;

            var columns = (int)Math.Ceiling(Math.Sqrt(count));
            var rows = (int)Math.Ceiling((double)count / columns);
            var cellWidth = 1.0 / columns;
            var cellHeight = 1.0 / rows;

            for (var i = 0; i < count; i++)
            {
                var column = i % columns;
                var row = i / columns;
                result.Add(new NormalizedBounds
                {
                    X = column * cellWidth,
                    Y = row * cellHeight,
                    Width = cellWidth,
                    Height = cellHeight
                });
            }

            return result;
        }

        private static NormalizedBounds ZoneToBounds(LayoutZone zone)
        {
            switch (zone)
            {
                case LayoutZone.Left: return B(0, 0, .5, 1);
                case LayoutZone.Right: return B(.5, 0, .5, 1);
                case LayoutZone.Top: return B(0, 0, 1, .5);
                case LayoutZone.Bottom: return B(0, .5, 1, .5);
                case LayoutZone.TopLeft: return B(0, 0, .5, .5);
                case LayoutZone.TopRight: return B(.5, 0, .5, .5);
                case LayoutZone.BottomLeft: return B(0, .5, .5, .5);
                case LayoutZone.BottomRight: return B(.5, .5, .5, .5);
                default: return B(0, 0, 1, 1);
            }
        }

        private static NormalizedBounds B(double x, double y, double width, double height) =>
            new NormalizedBounds { X = x, Y = y, Width = width, Height = height };

        /// <summary>
        /// Splits a zone that several windows share. The tiles run side by side when the zone is
        /// wider than tall (landscape display) and stack top to bottom when it is taller than wide.
        /// </summary>
        private static List<NormalizedBounds> SplitZone(NormalizedBounds zone, int count, bool sideBySide)
        {
            var cells = new List<NormalizedBounds>();
            if (count <= 1)
            {
                cells.Add(zone);
                return cells;
            }

            var longSide = (int)Math.Ceiling(Math.Sqrt(count));
            var shortSide = (int)Math.Ceiling((double)count / longSide);
            var columns = sideBySide ? longSide : shortSide;
            var rows = sideBySide ? shortSide : longSide;

            for (var i = 0; i < count; i++)
            {
                var column = i % columns;
                var row = i / columns;
                cells.Add(new NormalizedBounds
                {
                    X = zone.X + zone.Width * column / columns,
                    Y = zone.Y + zone.Height * row / rows,
                    Width = zone.Width / columns,
                    Height = zone.Height / rows
                });
            }

            return cells;
        }

        private static string BoundsKey(NormalizedBounds bounds) =>
            string.Format(
                CultureInfo.InvariantCulture,
                "{0:0.####},{1:0.####},{2:0.####},{3:0.####}",
                bounds.X,
                bounds.Y,
                bounds.Width,
                bounds.Height);

        /// <summary>
        /// Converts normalized bounds of an area into pixels. The configured margin is the spacing
        /// the user expects to see: it is kept between neighbouring windows and between a window
        /// and the edge of the area. Every cell therefore reserves half of it on each side, inside
        /// an area that is already inset by the other half.
        /// </summary>
        private static Rect ToPixelBounds(Rect area, NormalizedBounds normalized, int margin)
        {
            normalized = normalized.Clamp();
            var half = SpacingHalf(area, margin);
            var innerLeft = area.Left + half;
            var innerTop = area.Top + half;
            var innerWidth = area.Width - 2 * half;
            var innerHeight = area.Height - 2 * half;

            var left = (int)Math.Round(innerLeft + innerWidth * normalized.X + half);
            var top = (int)Math.Round(innerTop + innerHeight * normalized.Y + half);
            var right = (int)Math.Round(innerLeft + innerWidth * (normalized.X + normalized.Width) - half);
            var bottom = (int)Math.Round(innerTop + innerHeight * (normalized.Y + normalized.Height) - half);

            return new Rect
            {
                Left = left,
                Top = top,
                Right = Math.Max(left + 100, right),
                Bottom = Math.Max(top + 80, bottom)
            };
        }

        /// <summary>
        /// Half of the configured spacing, never large enough to collapse the target area.
        /// </summary>
        private static double SpacingHalf(Rect area, int margin)
        {
            var limit = Math.Min(area.Width, area.Height) / 4.0;
            return Math.Max(0, Math.Min(margin / 2.0, limit));
        }

        /// <summary>
        /// Inverse of <see cref="ToPixelBounds"/>: turns a captured visible rectangle back into
        /// normalized bounds so re-applying the rule reproduces the captured position and size.
        /// </summary>
        private static NormalizedBounds ToNormalizedBounds(Rect area, Rect rect, int margin)
        {
            var half = SpacingHalf(area, margin);
            var innerLeft = area.Left + half;
            var innerTop = area.Top + half;
            var innerWidth = area.Width - 2 * half;
            var innerHeight = area.Height - 2 * half;
            if (innerWidth <= 0 || innerHeight <= 0)
                return null;

            return new NormalizedBounds
            {
                X = (rect.Left - half - innerLeft) / innerWidth,
                Y = (rect.Top - half - innerTop) / innerHeight,
                Width = (rect.Width + 2 * half) / innerWidth,
                Height = (rect.Height + 2 * half) / innerHeight
            }.Clamp();
        }

        private sealed class RulePlacement
        {
            public WindowInfo Window { get; set; }
            public Rect Area { get; set; }
            public NormalizedBounds Bounds { get; set; }
            public string ShareKey { get; set; }
        }

        private async Task ShowMessageAsync(string message)
        {
            await _package.JoinableTaskFactory.SwitchToMainThreadAsync();
            VsShellUtilities.ShowMessageBox(
                _package,
                message,
                "Debug Window Layout",
                OLEMSGICON.OLEMSGICON_INFO,
                OLEMSGBUTTON.OLEMSGBUTTON_OK,
                OLEMSGDEFBUTTON.OLEMSGDEFBUTTON_FIRST);
        }
    }
}
