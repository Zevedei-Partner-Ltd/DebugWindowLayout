<p align="center">
  <picture>
        <img src="material/Icon_Transparent_m.png" width="128" alt="Debug Window Layout icon" />
  </picture>
  <h1 align="center">Debug Window Layout</h1>
  <p align="center">
     <a href="https://github.com/Zevedei-Partner-Ltd/DebugWindowLayout/releases"><img src="https://img.shields.io/github/v/release/Zevedei-Partner-Ltd/DebugWindowLayout" alt="Release" /><a/>
     <a href="https://marketplace.visualstudio.com/items?itemName=ZevedeiPartnerLtd.debugwindowlayout"><img src="https://img.shields.io/badge/Visual_Studio-2022/2026-Green" alt="Release" /><a/>
     <a href="https://marketplace.visualstudio.com/items?itemName=ZevedeiPartnerLtd.debugwindowlayout"><img src="https://img.shields.io/badge/Visual_Studio_Marketplace-Download-Green" alt="Release" /><a/>
     <a href="https://marketplace.visualstudio.com/items?itemName=ZevedeiPartnerLtd.debugwindowlayout"><img src="https://vsmarketplacebadges.dev/version/ZevedeiPartnerLtd.debugwindowlayout.svg" alt="Release" /><a/>
     
    
   <br/>
   <p align="center">
       <a href="https://marketplace.visualstudio.com/items?itemName=ZevedeiPartnerLtd.debugwindowlayout"><img src="https://vsmarketplacebadges.dev/installs/ZevedeiPartnerLtd.debugwindowlayout.svg" alt="Release" /><a/>
       <a href="https://marketplace.visualstudio.com/items?itemName=ZevedeiPartnerLtd.debugwindowlayout"><img src="https://vsmarketplacebadges.dev/rating/ZevedeiPartnerLtd.debugwindowlayout.svg" alt="Release" /><a/>
       <a href="https://zevedei.uk"><img src="https://img.shields.io/badge/We_are-Zevedei_and_Partner_Ltd-blue" alt="Release" /><a/>
   </p>
  </p>
</p>
<br />


![Markup](material/markup_2.png)


## Overview

A small in-process Visual Studio VSIX that automatically arranges windows belonging to processes currently being debugged.

It targets the stable Visual Studio 17.x SDK API surface. Visual Studio 2026 supports 17.x extension APIs and accepts a VSIX installation target with lower bound `17.0`, so the same extension can run in Visual Studio 2022 and Visual Studio 2026.

## Screenshots


![Screenshot](material/Screenshots/image__3.png)

![Screenshot](material/Screenshots/image__4.png)


## Plugin functionality

The **Debug Window Layout** plugin helps when debugging multiple processes in Visual Studio:

- When Visual Studio enters run mode, currently debugged processes are detected automatically.
- Related windows are matched by process ID; for console windows, the extension also uses visible window title matching (fallback for `conhost/OpenConsole`).
- Windows are arranged across monitors and zones based on rules from `.vsdebuglayout.json`.
- If no configuration exists, an automatic grid layout is generated.
- `Extensions > Debug Window Layout > Open Config` opens the configuration file directly in Visual Studio and stores it as formatted (beautified) JSON.

## What it does

- Hooks the debugger `OnEnterRunMode` event.
- Reads all `DTE.Debugger.DebuggedProcesses` PIDs.
- Finds top-level windows owned by those PIDs.
- For console apps, also falls back to matching the visible window title, because the actual HWND may be owned by `conhost.exe` / OpenConsole instead of the debugged EXE.
- Moves/restores windows with Win32 `SetWindowPos`, compensating the invisible resize border so the drawn window frame lands on the target.
- Supports multiple monitors and normalized custom bounds.
- Stores configuration per solution in `.vsdebuglayout.json`.

## Build

Prerequisites on Windows:

1. Visual Studio 2026 (or 2022) with the **Visual Studio extension development** workload.
2. .NET Framework 4.8 targeting pack.

Then either open `DebugWindowLayout.sln` and build Release, or run from PowerShell:

```powershell
.\build.ps1
```

`build.ps1` locates the installed Visual Studio/MSBuild through `vswhere` and copies the package to `publish\DebugWindowLayout_<version>.vsix` (for example `publish\DebugWindowLayout_1.1.1.vsix`), so each build keeps a version-stamped artifact. To build and immediately open the VSIX installer:

```powershell
.\build-and-install.ps1
```

Alternatively use `build.cmd` from a **Developer Command Prompt for VS 2026**. The VSIX is produced under `src\DebugWindowLayout\bin\Release\`.

## Test the extension

Open the solution and press F5. Visual Studio starts an Experimental Instance with the extension installed.

In the experimental instance, open your normal multi-project solution and start debugging.

## Usage

The extension adds these commands in a dedicated submenu under **Extensions**:

- `Debug Window Layout: Arrange Now`
- `Debug Window Layout: Move Windows to Next Monitor`
- `Debug Window Layout: Capture Active Windows`
- `Debug Window Layout: Open Config`

When debugging starts, the extension automatically tries to arrange the visible windows.

### Move windows to the next monitor

Choose `Extensions > Debug Window Layout > Move Windows to Next Monitor` while debugging to move each matched window to the next available display, ordered by Windows display number. The last display wraps around to the first. Each window keeps its position and size relative to the monitor's working area (or full bounds when `useWorkingArea` is disabled), scaling to the destination display. Minimized and maximized windows are restored. At least two displays are required.

This is temporary and does not change `.vsdebuglayout.json`; `Arrange Now` reapplies the configured layout. A pending automatic arrange is stopped so it does not undo the move.

### No config file

If `.vsdebuglayout.json` doesn't exist, all matched debug windows are arranged as an automatic grid on `DISPLAY2`. If only one display is available, it falls back to an available display.

### Generate a starter config

Start your four processes, then choose:

`Extensions > Debug Window Layout > Open Config`

If the config file doesn't exist yet, it is generated from the processes currently being debugged. The generated rules are assigned to a grid automatically.

`Open Config` opens `.vsdebuglayout.json` directly inside Visual Studio. The file content is stored in formatted (beautified) JSON for easier editing.

### Capture the current window layout

Arrange the debug windows manually the way you want them, then choose:

`Extensions > Debug Window Layout > Capture Active Windows`

This records the current position and size of every visible window of the debugged processes as a new rule (including the monitor it sits on) and appends those rules to `.vsdebuglayout.json`. Existing rules are never modified or removed — windows that are already covered by a rule are skipped, so capturing twice does not create duplicates.

## Recommended console setup

Classic console windows can be owned by `conhost/OpenConsole`, not by your service process. For deterministic matching, give every service a unique console title:

```csharp
Console.Title = "Gateway";
```

and configure both the process and title:

```json
{
  "process": "Gateway",
  "titleContains": "Gateway",
  "zone": "TopLeft"
}
```

For your four-service example:

```json
{
  "enabled": true,
  "autoArrangeOnDebug": true,
  "targetMonitor": 2,
  "margin": 8,
  "rules": [
    { "process": "Gateway",        "titleContains": "Gateway",        "zone": "TopLeft" },
    { "process": "OrderService",   "titleContains": "OrderService",   "zone": "TopRight" },
    { "process": "PaymentService", "titleContains": "PaymentService", "zone": "BottomLeft" },
    { "process": "Worker",         "titleContains": "Worker",         "zone": "BottomRight" }
  ]
}
```

Supported zones:

`Full`, `Left`, `Right`, `Top`, `Bottom`, `TopLeft`, `TopRight`, `BottomLeft`, `BottomRight`.

### Sharing a zone

Several rules may point at the same zone on the same monitor — for example two services that both
belong to `BottomLeft`. Those windows divide the zone instead of stacking on top of each other. The
tiling follows the orientation of the zone: on a landscape monitor the windows are placed side by
side, on a portrait monitor they are stacked from top to bottom. More than three windows in one zone
are arranged in a compact grid (two columns for a landscape zone, two rows for a portrait one).

```json
{
  "rules": [
    { "process": "PaymentService", "zone": "BottomLeft" },
    { "process": "Worker",         "zone": "BottomLeft" }
  ]
}
```

Two rules with identical `bounds` share that rectangle the same way.

A rule can override the monitor:

```json
{ "process": "Worker", "monitor": 3, "zone": "Full" }
```

Or use arbitrary normalized coordinates:

```json
{
  "process": "Gateway",
  "monitor": 2,
  "bounds": { "x": 0.0, "y": 0.0, "width": 0.66, "height": 1.0 }
}
```

`monitor` and `targetMonitor` are intended to correspond to Windows `DISPLAY1`, `DISPLAY2`, etc.

### Spacing between windows

`margin` is the visible spacing in pixels: it is kept between neighbouring windows *and* between a window and the edge of its monitor area. With `"margin": 8`, two windows in adjacent zones sit 8 px apart and the outer windows sit 8 px from the monitor edge — the value is never doubled between two windows.

Windows draws the visible frame a few pixels inside the rectangle that `GetWindowRect` reports, because that rect includes an invisible resize border. The extension measures that border per window through `DWMWA_EXTENDED_FRAME_BOUNDS` and compensates for it, so `SetWindowPos` positions what you actually see and `"margin": 0` really is edge to edge.

Spacing values are physical screen pixels, so the same number looks smaller on a display scaled to 150 % or 200 %.

### If spacing changes have no effect

From version 1.1.1 on, `margin` is the visible gap described above; earlier builds inset every window on all four sides, which doubled the spacing between two windows and left a gap even with `"margin": 0`. A Visual Studio instance that still has an older VSIX installed keeps that old behaviour, no matter what the source says. Rebuild and reinstall the extension (`.\build.ps1` then `.\build-and-install.ps1`, or press F5 for the experimental instance) and check the installed version under **Extensions > Manage Extensions**.

## Windows Terminal caveat

If several debugged consoles are tabs inside one Windows Terminal top-level window, Windows exposes only that one top-level HWND for moving. The extension can move the Terminal window, but it cannot independently place its individual tabs. For four independently positioned consoles, launch them as separate external console windows.

## Source layout

- `DebugWindowLayoutPackage.cs` — VSIX package, debugger event and commands.
- `DebugWindowLayoutController.cs` — retry loop, process collection, layout assignment.
- `WindowManager.cs` — HWND discovery and moving.
- `MonitorManager.cs` — monitor enumeration and `DISPLAYn` mapping.
- `LayoutConfig.cs` — solution-local JSON configuration.
