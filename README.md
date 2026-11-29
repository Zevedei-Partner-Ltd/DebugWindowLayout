<p align="center">
  <img src="material/Icon_Transparent_m.png" width="128" alt="Debug Window Layout icon">
</p>

# Debug Window Layout

[![GitHub Release](https://img.shields.io/github/v/release/Zevedei-Partner-Ltd/DebugWindowLayout)](https://github.com/Zevedei-Partner-Ltd/DebugWindowLayout/releases)
[![Static Badge](https://img.shields.io/badge/Visual_Studio_Marketplace-Download-Green)](https://marketplace.visualstudio.com/items?itemName=ZevedeiPartnerLtd.debugwindowlayout)
[![Static Badge](https://vsmarketplacebadges.dev/version/ZevedeiPartnerLtd.debugwindowlayout.svg)](https://marketplace.visualstudio.com/items?itemName=ZevedeiPartnerLtd.debugwindowlayout)

[![Static Badge](https://vsmarketplacebadges.dev/installs/ZevedeiPartnerLtd.debugwindowlayout.svg)](https://marketplace.visualstudio.com/items?itemName=ZevedeiPartnerLtd.debugwindowlayout)
[![Static Badge](https://vsmarketplacebadges.dev/rating/ZevedeiPartnerLtd.debugwindowlayout.svg)](https://marketplace.visualstudio.com/items?itemName=ZevedeiPartnerLtd.debugwindowlayout)


A small in-process Visual Studio VSIX that automatically arranges windows belonging to processes currently being debugged.

Separate VSIX packages target Visual Studio 2019 16.11 and Visual Studio 2022/2026. The projects share the same source code but use the SDK and installation targets appropriate for each Visual Studio version.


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
- Moves/restores windows with Win32 `SetWindowPos`.
- Supports multiple monitors and normalized custom bounds.
- Stores configuration per solution in `.vsdebuglayout.json`.

## Build

Prerequisites on Windows:

1. Visual Studio 2026 (or 2022) with the **Visual Studio extension development** workload.
2. .NET Framework 4.8 targeting pack.

Run from PowerShell to build both release packages:

```powershell
.\build.ps1
```

The script locates Visual Studio/MSBuild through `vswhere`, checks that both project and VSIX manifest versions match, and copies both packages to the root `publish` directory:

- Visual Studio 2022/2026: `publish\DebugWindowLayout.vsix`
- Visual Studio 2019 16.11: `publish\DebugWindowLayout.VS2019.vsix`

Install the package matching the target IDE. `build-and-install.ps1` builds both packages and opens the 2022/2026 VSIX installer. Alternatively, open `DebugWindowLayout.sln` and build Release, or use `build.cmd` from a **Developer Command Prompt for VS 2026**; these build only the 2022/2026 package and do not copy it to `publish`.

To build only the Visual Studio 2019 package, run full MSBuild with restore from a Visual Studio Developer Command Prompt:

```powershell
msbuild src\DebugWindowLayout.VS2019\DebugWindowLayout.VS2019.csproj /restore /t:Rebuild /p:Configuration=Release
```

## Test the extension

Open the solution and press F5. Visual Studio starts an Experimental Instance with the extension installed.

In the experimental instance, open your normal multi-project solution and start debugging. Verify installation, the Extensions submenu, and window arrangement separately in Visual Studio 2019, 2022, and 2026 when changing compatibility.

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

## Windows Terminal caveat

If several debugged consoles are tabs inside one Windows Terminal top-level window, Windows exposes only that one top-level HWND for moving. The extension can move the Terminal window, but it cannot independently place its individual tabs. For four independently positioned consoles, launch them as separate external console windows.

## Source layout

- `DebugWindowLayoutPackage.cs` — VSIX package, debugger event and commands.
- `DebugWindowLayoutController.cs` — retry loop, process collection, layout assignment.
- `WindowManager.cs` — HWND discovery and moving.
- `MonitorManager.cs` — monitor enumeration and `DISPLAYn` mapping.
- `LayoutConfig.cs` — solution-local JSON configuration.
