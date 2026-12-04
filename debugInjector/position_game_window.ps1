param(
    [Parameter(Mandatory = $true)][long]$NotBeforeUtcTicks,
    [ValidateRange(1, 120)][int]$TimeoutSeconds = 60
)

$ErrorActionPreference = "Stop"
$gameRoot = Split-Path -Parent (Split-Path -Parent (Split-Path -Parent $PSScriptRoot))
$expectedExecutable = [IO.Path]::GetFullPath((Join-Path $gameRoot "SOVIET64.exe"))

# Desktop-window operations only; this helper never launches or injects the game.
Add-Type -TypeDefinition @'
using System;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace WorldOverhaul.DebugWindow {
    public sealed class Placement {
        public IntPtr Window;
        public int Left, Top, Width, Height, TargetLeft;
        public string Key {
            get { return Window + ":" + Left + ":" + Top + ":" + Width + ":" + Height; }
        }
    }

    public static class Native {
        [StructLayout(LayoutKind.Sequential)]
        private struct Rect { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)]
        private struct MonitorInfo {
            public int Size;
            public Rect Monitor, Work;
            public uint Flags;
        }
        [DllImport("user32.dll")] private static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr window);
        [DllImport("user32.dll")] private static extern bool IsZoomed(IntPtr window);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out Rect rect);
        [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
        [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr window, uint attribute, out Rect rect, int size);
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);

        public static Placement Read(IntPtr window, uint expectedProcessId) {
            // Keep DWM bounds, monitor work area and window coordinates in physical pixels.
            IntPtr previous = SetThreadDpiAwarenessContext(new IntPtr(-4));
            try {
                uint owner;
                GetWindowThreadProcessId(window, out owner);
                if (owner != expectedProcessId || !IsWindowVisible(window) ||
                    IsIconic(window) || IsZoomed(window)) return null;
                Rect outer;
                if (!GetWindowRect(window, out outer)) return null;
                var monitor = new MonitorInfo();
                monitor.Size = Marshal.SizeOf(typeof(MonitorInfo));
                if (!GetMonitorInfo(MonitorFromWindow(window, 2), ref monitor)) return null;
                // Leave fullscreen windows alone, including borderless fullscreen.
                if (outer.Left <= monitor.Monitor.Left && outer.Top <= monitor.Monitor.Top &&
                    outer.Right >= monitor.Monitor.Right && outer.Bottom >= monitor.Monitor.Bottom) return null;
                if (outer.Right <= outer.Left || outer.Bottom <= outer.Top) return null;
                Rect visible;
                int inset = DwmGetWindowAttribute(window, 9, out visible, Marshal.SizeOf(typeof(Rect))) == 0
                    ? visible.Left - outer.Left : 0;
                return new Placement {
                    Window = window, Left = outer.Left, Top = outer.Top,
                    Width = outer.Right - outer.Left, Height = outer.Bottom - outer.Top,
                    TargetLeft = monitor.Work.Left - inset
                };
            } finally {
                if (previous != IntPtr.Zero) SetThreadDpiAwarenessContext(previous);
            }
        }

        public static void Move(Placement placement, uint expectedProcessId) {
            IntPtr previous = SetThreadDpiAwarenessContext(new IntPtr(-4));
            try {
                uint owner;
                GetWindowThreadProcessId(placement.Window, out owner);
                if (owner != expectedProcessId) throw new InvalidOperationException("Window owner changed.");
                // NOSIZE | NOZORDER | NOACTIVATE | ASYNCWINDOWPOS. Never wait on a paused debugger thread.
                if (!SetWindowPos(placement.Window, IntPtr.Zero, placement.TargetLeft, placement.Top, 0, 0, 0x4015))
                    throw new Win32Exception(Marshal.GetLastWin32Error());
            } finally {
                if (previous != IntPtr.Zero) SetThreadDpiAwarenessContext(previous);
            }
        }
    }
}
'@

$timer = [Diagnostics.Stopwatch]::StartNew()
$targetProcess = $null
$lastKey = $null
$stableSince = 0L
$requested = $null
try {
    while ($timer.Elapsed.TotalSeconds -lt $TimeoutSeconds) {
        if ($null -eq $targetProcess) {
            foreach ($candidate in [Diagnostics.Process]::GetProcessesByName("SOVIET64")) {
                $keep = $false
                try {
                    if ($candidate.StartTime.ToUniversalTime().Ticks -ge $NotBeforeUtcTicks -and
                        [string]::Equals($candidate.MainModule.FileName, $expectedExecutable,
                            [StringComparison]::OrdinalIgnoreCase)) {
                        if ($null -ne $targetProcess) {
                            throw "Multiple new game processes match the development installation."
                        }
                        $targetProcess = $candidate
                        $keep = $true
                    }
                } catch [ComponentModel.Win32Exception] {
                    # A process may exit or become inaccessible during enumeration.
                } catch [InvalidOperationException] {
                } finally {
                    if (-not $keep) { $candidate.Dispose() }
                }
            }
        }
        if ($null -ne $targetProcess) {
            if ($targetProcess.HasExited) {
                Write-Output "Game exited before window placement completed."
                exit 0
            }
            $targetProcess.Refresh()
            $placement = [WorldOverhaul.DebugWindow.Native]::Read(
                $targetProcess.MainWindowHandle, [uint32]$targetProcess.Id)
            if ($null -ne $requested) {
                if ($null -ne $placement -and $placement.Window -eq $requested.Window -and
                    $placement.Left -eq $requested.TargetLeft -and $placement.Top -eq $requested.Top -and
                    $placement.Width -eq $requested.Width -and $placement.Height -eq $requested.Height) {
                    Write-Output "Moved development game window to its monitor's left work-area edge; size and vertical position preserved."
                    exit 0
                }
            } elseif ($null -ne $placement) {
                if ($placement.Key -ne $lastKey) {
                    $lastKey = $placement.Key
                    $stableSince = $timer.ElapsedMilliseconds
                } elseif ($timer.ElapsedMilliseconds - $stableSince -ge 1000) {
                    [WorldOverhaul.DebugWindow.Native]::Move($placement, [uint32]$targetProcess.Id)
                    $requested = $placement
                }
            } else {
                $lastKey = $null
            }
        }
        Start-Sleep -Milliseconds 250
    }
    Write-Output "Window placement timed out: no eligible window or no confirmed move. Game launch is unaffected."
    exit 1
} finally {
    if ($null -ne $targetProcess) { $targetProcess.Dispose() }
}
