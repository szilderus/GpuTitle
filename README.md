# GPU Title

A Windows Forms monitor that reads Windows GPU Engine performance counters and matches adapter LUIDs to DXGI adapter names. It lists active processes and optionally appends the busiest GPU to their visible window titles.

App useful with system with two graphics cards - for example Intel + Nvidia RTX. When RTX is not used in any of the app power usage should be lower as it is inactive (idle) and should consume much less energy from battery.

But the issue is that current windows + nvidia drivers manages dedicated card in strange way resulting in simple desktop apps starting with rtx - which is not desired. App will show you card used by the app above the window or will try to append gpu to windows title.




## Run

Install the .NET 8 SDK on Windows, then run from the repository root.

```powershell
dotnet run --project .\GpuTitle.csproj
```

The monitor refreshes GPU activity every two seconds. A small, click-through badge follows the focused window near its top edge. It shows the last detected GPU or “GPU unknown” until activity is observed. While the battery is charging, “Charging” replaces the enabled discharge and remaining-time readings; with remaining time enabled, an estimated time until full is also shown when capacity and charging rate are available. This estimate assumes the current charging rate continues and can change as charging slows. The battery percentage remains separately configurable. On maximized windows the badge sits at the top center. The optional “Hide overlay after 10 seconds” setting hides the badge after ten seconds and shows it again when focus changes to another window or the focused window moves or resizes. Moving or resizing restarts the ten-second countdown.

The GPU Title window also puts the focused app and GPU in its own title, which can appear on its taskbar button when Windows shows taskbar labels. Minimizing or closing the monitor hides it to the notification area while monitoring continues. Double-click the tray icon or use its menu to show the monitor; the menu also lets you toggle the badge or title changes, or exit.

Windows only permits a taskbar overlay on a button belonging to the calling application. GPU Title cannot add an overlay to another app’s taskbar button through the supported taskbar API. App grouping and taskbar label settings affect how the monitor’s own title appears.

Appending GPU names to other window titles remains available as an optional setting and is off by default.

## Notes

- GPU labels use DXGI enumeration order. The number can differ from Task Manager's GPU numbering.
- Usage is the busiest individual engine for each process and adapter, sampled from Windows performance counters. Idle engines below 0.1% are omitted.
- Window title changes depend on application behavior and Windows integrity permissions. Some apps draw their own title bars, overwrite titles, or group taskbar buttons. Elevated windows may reject changes.
- A process can use multiple GPUs. The monitor lists each active adapter and uses the busiest one in the title.
- GPU activity from child processes is attributed to the nearest ancestor with a visible window. This helps with browsers and other multi-process apps. Shared processes and unusual process trees can still produce incomplete or ambiguous results.
- Window labels retain the last observed GPU while the window remains open, including when it is idle. A new active sample can change the label.
- GPU performance counters require a compatible Windows graphics driver. If unavailable, the status line shows the PDH error.
