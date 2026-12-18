# Repeatable Windows benchmark protocol

Companion to [Phase 01](PHASE_01_BASELINE.md) and [master plan](MASTER_PLAN.md). The input generator and analyzer are implemented; this document specifies **measurements still to perform**, not results.

## Prepare a safe reference environment

Use a dedicated Windows test VM/account or an expendable field laptop with no survey work open, no production account and no customer files. Snapshot before installing. Pick x64 Windows 11 supported edition for the main benchmark; separately test supported Windows 10 editions if product policy allows. Keep OS build, RAM, CPU model/core count, SSD, GPU/driver, power plan, DPI, resolution, WebView2 runtime, background applications, build type and network conditions fixed across both builds. Use pseudonymous machine/configuration IDs, not hostnames, serials, user names or real file paths.

Record actual installer and SHA-256 (compare trusted published manifest separately), exe version, reference commit and build command. For the legacy source baseline use release build of pinned commit with matching Flutter/deps (not debug mode); existing CI uses NO_UPDATE_CHECK=true for test executable. Isolate installation and turn off auto updates in test profile; use offline runs to prevent background website actions. Confirm no legacy process is already running; exit normally, never forcibly terminate unsaved work. Do not benchmark an installed production user session.

## Workloads

| ID | Setup and endpoint | Sampling |
|---|---|---|
| cold-home | Fresh OS/login/cache condition fixed; launch to first completely interactive Home or login screen (separate scenarios); time-to-first-paint independently | At least 10 cold starts; 20+ for p95 |
| warm-home | Fully exit app, preserve files/OS cache; relaunch to same screen | 20+ runs |
| shell-idle | Home with cached feed, no active web view; wait fixed 30 seconds, record full process private working set and CPU | 20 sample windows |
| web-one / web-three | Same signed-in synthetic or staging profile, same routes, wait for network/render completion; record switch latency, browser child processes, peak/private working set, then close | 20+ runs, repeat open/close 20 cycles |
| point-import | Import each verified generated dataset with explicit EPSG:32643 and selected columns, count accepted rows; record elapsed, memory and errors | 20+ per size; if unsupported, mark N/A, not zero |
| export | Input same CSV and transformation/output options in both apps; time CPU/wall time, output size/hash or geometry comparison | 20+ per size; record output-validation result |
| ui-latency | Scroll/navigation/split view; use trace/input event + rendered frame; record frame-time and p95 | Fixed duration/profile; repeat |
| idle-tray | Close window with tray enabled, no updates due; capture 5 min CPU/memory | Fixed duration |
| install-cycle | Disposable VM only; actual trusted artifacts, same install state and network; verify exit, version, defaults and retained settings | Use existing smoke test, don't compare distinct product download speeds |
| native-engine | Only when engine exists; independently validated reference outputs and explicit tolerances before throughput tests | Collect in later phases |

Use Windows Performance Recorder/Analyzer, Task Manager or equivalent validated counters, and repeatable UI timestamps. For manual timings, document technique and measurement error; don't mix manual stopwatch and instrumented traces under the same configuration. Record private working set in MiB, not committed virtual address space; include verified process tree and shared WebView2 process scope separately. A new native framework alone does not guarantee improvement. Do not label a visible window as ready to interact unless input actually succeeds. Use identical network conditions for embedded modules; report network and rendering separately where possible.

## Samples and reporting

One JSON array per test run batch. Each sample has exactly the ten fields shown below. Use units consistently (ms, MiB, frames/s, rows/s, etc.) and dataset checksum or stable fixture ID in dataset. Build field must identify actual executable revision/config. All example values below are illustration ONLY; never include them in collected evidence.

```json
[
  {
    "machine": "field-laptop-01",
    "configuration": "win11-release-x64-offline-1080p",
    "build": "flutter-reference-actual-build-id",
    "scenario": "cold-home",
    "cache": "cold",
    "dataset": "none",
    "metric": "time-to-interaction",
    "unit": "ms",
    "run": 1,
    "value": 2345
  }
]
```

Use unique run numbers per identical group; keep separate OS/hardware/net/cache/scenario/datasets/builds/units separated. Summarize:

```powershell
python tool/winui_baseline.py summarize .\measured-samples.json
```

The analyzer returns n, min, median, nearest-rank p95, max and a flag for under 20 samples. It rejects duplicate runs, invalid/negative/nonfinite metrics, incomplete sample metadata. Compare only like-for-like groups; do not declare improvement based on unmatched builds or small samples. Record unsupported or failed scenarios separately (reason, reproduction and evidence); never turn failures into successful zero-time samples. Re-run accuracy and feature parity before comparing performance.

Record results with date, source hashes, release checksum, configuration and redacted evidence. Store only synthetic test fixtures or anonymous measurements in Git. Never upload live sessions, tokens, browser profiles, user paths, screenshots containing account data or customer coordinates. Preserve original sample JSON and benchmark tool version.
