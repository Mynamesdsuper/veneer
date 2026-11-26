# perf

Measures a Veneer run from outside, so the measurement does not change what it measures. Once a second it reads
Veneer (and its watchdog, when the taskbar is hidden): CPU, working set, private memory, handles, GDI objects and
USER objects.

```powershell
dotnet build src/Veneer.App -c Release
dotnet build tools/perf -c Release
$perf = "tools/perf/bin/Release/net10.0-windows10.0.22621.0/perf.exe"
$app  = "src/Veneer.App/bin/Release/net10.0-windows10.0.22621.0/Veneer.App.exe"

& $perf idle   --app $app --home $env:TEMP\veneer-perf --minutes 10 --hide-taskbar
& $perf stress --app $app --home $env:TEMP\veneer-perf --minutes 15 --hide-taskbar
```

- **idle**: Veneer runs and nothing else happens. Use the PC as little as possible meanwhile: every window you open
  makes Veneer work.
- **stress**: test windows open, minimize, restore and close without a pause (6 at a time, each in its own process,
  about 3 s each), so the dock and the active-app module keep following. Do not use the PC meanwhile: the test
  windows take the foreground.

What it does to the PC:

- `--home` must be a sandbox folder (your real `%APPDATA%\Veneer` is refused). The tool writes `windows.json` there
  with wallpaper, accent and light/dark mode left to Windows, so a run changes none of them.
- Without `--hide-taskbar`, Veneer starts with `--keep-taskbar`. With it, the taskbar is hidden as in normal use and
  comes back when Veneer exits (or through the watchdog).
- Veneer ends itself with `--quit-after`, through its normal exit path. The tool never kills it.

Output in `artifacts/perf/<mode>-<time>/` (or `--out`): `veneer.csv`, `watchdog.csv` and `summary.md` with the PC,
the CPU average, a trend table and the stall lines from Veneer's log.

**Verdict.** For each counter, the average of minutes 2-3 (after start-up) is compared with the average of the last
3 minutes. Handles, GDI and USER objects may grow by 5% or 20, whichever is more; private memory by 10%. The
working set is shown but not judged, because Windows trims it on its own. Runs shorter than 6 minutes get no trend
verdict. Exit code 0 means flat, no stall and a normal exit; 1 means a problem; 2 means bad arguments.

CPU is the share of the whole machine (all logical processors), as Task Manager shows it.

**When private memory "grows".** From outside, garbage that .NET has not collected yet looks the same as a leak.
To tell them apart, run a Debug build with the `gc` self-test step: arguments after `--` go to Veneer.

```powershell
& $perf stress --app src/Veneer.App/bin/Debug/net10.0-windows10.0.22621.0/Veneer.App.exe --home $env:TEMP\veneer-perf `
    --minutes 12 -- --self-test "wait:120,gc,wait:300,gc,wait:270,gc"
```

Each `gc` forces a full collection and logs the managed heap and the private memory. If both stay flat between the
checkpoints, there is no leak.
