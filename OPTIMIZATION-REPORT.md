# OrthoStreamXP optimization report

**Optimized by Claude (Anthropic's AI)**, working in Claude Code; tested and flown by
[saaantiqz](https://github.com/saaantiqz). This is an unofficial fork of
[flysimdev/OrthoStreamXP](https://github.com/flysimdev/OrthoStreamXP), not affiliated with it. Every number below was
measured; anything estimated or not measured is marked as such.

Branch `perf/optimization`, based on `main` at 440d815 (v2.1.0). Measured on one PC: Windows 11, i5-10400F (12 logical CPUs), 16 GB single-channel DDR4-3200, RX 9060 XT, .NET 10.0.15,
`encoder-workers = 4` (the default).

## Summary

- **Textures build about a third faster on the CPU, with byte-identical output.** Every stage's output has the same
  SHA-256 before and after, so resolution, colours, sharpening, mipmaps and BC1 blocks are unchanged.
- **A downloaded tile is no longer fully decoded twice.** The check that rejects error pages and truncated files now
  decodes a JPEG at 1/8 size, which still reads every compressed byte.
- **Less temporary memory:** a 2048 → 4096 px resize no longer allocates a 96 MB scratch picture, and tile decoding no
  longer allocates a 256 KB native bitmap per tile.
- **Much less RAM held between X-Plane's reads.** A finished texture's mip levels no longer stay in RAM once they are
  safely on disk and no file handle has them open. In a 120-texture test the app's managed heap went from 544 MB to
  38 MB and its private memory from 850 MB to 83 MB, with the same bytes served (see *RAM* below).
- **Adaptive memory levels:** when Windows runs short of RAM (88 % load or less than 1.5 GB free), OrthoStreamXP lets
  go of the build pictures it keeps idle and builds fewer textures *ahead* of the aircraft at once. Textures X-Plane is
  waiting for are never held back.
- Tests: 705 of 705 passed before the changes; 751 of 751 pass after, including 46 new tests that compare each optimized
  routine against a copy of the original code or check the new memory behaviour.

## Measured results

Medians of two alternating runs each (original, optimized, original, optimized) of `benchmarks/OrthoStreamXP.Benchmarks`.
Raw data: `benchmarks/results/`.

| Metric | Original | Optimized | Change | Output |
|---|---:|---:|---:|---|
| Build a 4096 px texture, end to end (CPU) | 562 ms | 376 ms | **−33 %** | identical |
| Build a 2048 px texture, end to end (CPU) | 455 ms | 294 ms | **−35 %** | identical |
| Sustained: 20 builds of 4096 px, 2 at a time | 1.76 textures/s | 2.66 textures/s | **+51 %** | identical |
| GC pause time over those 20 builds | 145 ms | 102 ms | −30 % | — |
| Tile download check (per tile) | 0.677 ms | 0.178 ms | **−74 %** | same accept/reject |
| Tile decode (per 256 px JPEG) | 0.691 ms | 0.598 ms | −13 % | identical |
| Sharpening, 4096 px | 83.0 ms | 51.1 ms | **−38 %** | identical |
| BC1 encode of one 4096 px level (compression) | 79.2 ms | 69.8 ms | −12 % | identical |
| Mipmaps + BC1, full 4096 px chain | 128.7 ms | 114.8 ms | −11 % | identical |
| Bicubic 2048 → 4096: time | 85.6 ms | 81.8 ms | within noise | identical |
| Bicubic 2048 → 4096: memory allocated | 144 MB | 48 MB (the result itself) | **−96 MB per resize** | identical |
| Peak working set, sustained test | ~500 MB | ~494 MB | no meaningful change | — |

A rerun after the RAM changes (one run, `benchmarks/results/optimized-3.csv`) gave the same hashes for every stage.

How to read these:
- **End to end** means tiles served from memory: check, decode, stitch, sharpen, mipmaps, BC1. In flight the download
  adds its own time on top. These numbers show the CPU cost, which competes with X-Plane for the same 6 cores.
- **Peak RAM** in this test is mostly the 74 MB-per-build pictures the pool keeps on purpose, so it didn't move. The
  memory gains are temporary allocations and GC work, not the steady size.

## RAM

### Where a texture's memory goes (tile lifecycle)

| Stage | What's in RAM | Size | How long |
|---|---|---|---|
| Download | Encoded JPEG tiles in the tile cache | capped at 256 MB in all; **139 MB peak** measured | while builds are running; emptied when idle |
| Decode | One 256 px tile at a time per thread (pinned 256 KB buffer) | a few MB in all | reused, never freed |
| Stitch, resize, sharpen | The texture as RGB, plus a brightness copy for sharpening | 4096 px: 48 MB + 16 MB | the build; then kept idle in the build pool (≤ 60 s) |
| Mipmaps + BC1 | The two smaller levels in turn, plus the BC1 chain | 4096 px: 15 MB + 11 MB | the build |
| Served | The BC1 mip chain held by the streamer | up to 512 MB **per scenery package** | original: until evicted by the budget; **now: only while a file handle has it open, or while it isn't yet on disk** |
| On disk | The DDS in the cache | — | kept, never deleted by these changes |

The streamer's chains were the largest holder, and the one that grew with flight time: each package could keep up to
512 MB of BC1 data that was also on disk, already read by X-Plane and no longer needed in RAM.

### Measured (RAM scenario)

`dotnet run --project benchmarks/OrthoStreamXP.Benchmarks -c Release -- --ram`: 120 textures of 2048 px are built ahead
of the aircraft, then 120 are opened, read whole and closed, as X-Plane does. Raw output:
`benchmarks/results/ram-scenario.txt`.

| After… | Metric | Original | Optimized |
|---|---|---:|---:|
| 120 built ahead | Mip levels held in RAM | 320 MB | **0 MB** |
| | Managed heap (after a full GC) | 446 MB | **40 MB** |
| | Private memory, right after the burst | 964 MB | 563 MB |
| 120 read and closed | Mip levels held in RAM | 509 MB | **0 MB** |
| | Managed heap (after a full GC) | 544 MB | **38 MB** |
| | Private memory | 850 MB | **83 MB** |
| | Time for the phase | 23.4 s | 16.1 s |
| either | Tile cache at its largest | 139 MB | 139 MB (unchanged) |

Every texture read back from disk was compared byte for byte with the one built (test
`Levels_read_again_from_disk_are_the_same_bytes`).

How to read these: *private memory right after the burst* is the build work in flight (pictures of builds running at
once) before the GC hands memory back to Windows; it is the short-lived peak, not what the app keeps. The steady figure
is the last row.

### What changed for RAM

| File | Change | Why it's safe |
|---|---|---|
| `Scenery/Streaming/TextureStreamer.cs`, `StreamedTexture.cs`, `Scenery/FileSystem/SceneryFileSystem.cs` | The file system tells the streamer when a texture is opened and closed. When the last handle closes, or a build ahead finishes with none open, the chain is dropped from RAM **if** the DDS is already complete on disk. The next read loads it from disk as before. | Kept whenever the disk copy would not be the same (a lower-detail stand-in, or a level not yet written). Tested: re-read is byte-identical, a texture open is kept, the last close drops it, a base-only chain stays. |
| `Textures/Sharpening.cs`, `TextureBuilder.cs` | Sharpening's brightness picture (16 MB at 4096 px) comes from the build pool instead of the shared array pool, which kept it for the life of the process. | Same pixels (tested). The pool lets it go after 60 s idle or at once at High memory. |
| `Textures/Scheduling/WeightedPriorityGate.cs`, `MemoryPressureMonitor.cs`, `MountSession.cs` | At High memory, at most 2 textures are built ahead of the aircraft at once; at Critical, 1. | Only builds *ahead* are limited; a texture X-Plane has asked for is never queued behind this. Never shuts the gate (minimum 1). |
| `TextureStreamer.PooledBytes`, `MountSession.cs` | The build pool's size counts the brightness picture too. | The pool may now keep one 4096 px build's pictures idle (79 MB instead of 63 MB), still let go after 60 s. |

### Left as it was, on purpose

- **Tile cache (256 MB cap):** kept. When a provider lacks a tile, the texture is made from a parent tile already in the
  cache, so a smaller cache could mean blurrier patches. It peaked at 139 MB in the test and empties when builds stop.
  After a flight, `tiles_reused` in `builds-*.csv` shows how much it saves.
- **The 512 MB streamer budget per package:** kept as the upper bound. With drop-on-close it is now only reached when
  X-Plane really has that many textures open at once.
- **Resolution, mipmaps, BC1, sharpening, coverage, the disk cache:** not touched. Nothing is deleted from the cache.

## In flight (2.1.0-perf), and the fix in 2.1.0-perf2

A real flight near EDDB (Dynamic quality, kubilus1 Europe, 16 GB) showed what the RAM scenario missed. The app held
about 2.2 GB, not 0.1 GB. Its log, after a full collection: .NET heap 1.6–1.9 GB, of which **0.6–1.0 GB was free gaps in
the large-object heap**, plus about 0.4 GB of texture levels made from the low-zoom base (kept by design: they aren't on
disk). The memory monitor had let go of about 4 GB of build pictures during the flight, at every check while builds
were running; each next build then allocated new ones, and nothing ever compacted the gaps.

| Flight segment (5 s samples) | X-Plane total | X-Plane in RAM (avg / min) | Free RAM | Whole system |
|---|---:|---:|---:|---:|
| Baseline, default scenery, no photos | 17.8 GB | 7.9 / 7.5 GB | 0.76 GB | 30.4 GB |
| OrthoStreamXP 2.1.0-perf, cruise | 18.7 GB | 5.0 / 2.3 GB | 1.74 GB | 34.7 GB |
| OrthoStreamXP 2.1.0-perf, approach and landing | 19.8 GB | 4.5 / 2.9 GB | 1.60 GB | 36.2 GB |

Sampled every 5 s from Windows' performance counters (the raw logs are not included). Graphics settings were raised during the ortho flight, so it's not a
strict like-for-like comparison.

Changes in 2.1.0-perf2 (`MemoryPressureMonitor`, `BuildBufferPool.Trim(idleFor)`, `TextureStreamer.ReleaseUnused`):
- At High or Critical, only build pictures idle for 10 s or more are let go. Pictures builds pass round stay.
- At High or Critical, at most every 10 s, every texture X-Plane has no handle open on lets its RAM levels go, including
  those from the low-zoom base. They are read from disk or made again byte for byte when asked for (tested).
- At High or Critical, when the heap has more than 256 MB of gaps, a blocking compacting collection returns them to
  Windows, at most once a minute. The pause length on a 1.5–2 GB heap was **not measured**; the log notes each one.
- Expected: the app's memory in a flight like this from about 2 GB to around 0.5 GB. **Not yet measured in flight.**

## 2.1.1-perf3 in flight, and 2.1.2-perf4

10 nm final to EDDB 06R with 2.1.1-perf3 (Dynamic, same graphics as the perf flight): about 30 FPS. The app held
0.3–0.9 GB private (working set 250–650 MB). X-Plane kept 6.4 GB in RAM on average (lowest 5.6 GB), against 4.5 GB
(lowest 2.9 GB) on the perf approach. The log showed the heap compacted 3 times, with the live heap 60–70 MB afterwards.

- **2.1.1-perf3:** a build marked -perf no longer offers the project's releases, which would replace it.
- **2.1.2-perf4:** when Windows is short of memory, the downloaded-tile store (up to 256 MB) keeps only its newest
  32 MB. Tiles asked for again are read from the base or downloaded again, the same picture (tested). Its size now
  appears in the log's load line. **Not yet flown.**

What's left is mostly not the app's to give: its code and runtime, and X-Plane's own ~19 GB.

## Not measured

- **Download throughput and network latency:** depend on Bing/Esri and your connection. Nothing in the networking was
  changed, so there's nothing to compare.
- **WinFsp / filesystem read latency as X-Plane sees it:** needs a flight. The read path was reviewed and not changed.
  It already copies straight into WinFsp's buffer and logs on a background thread.
- **RAM and stutter during a real flight, and the memory monitor in action:** needs X-Plane running. In particular,
  how long X-Plane keeps texture files open decides how much of the RAM gain above shows up in flight; it was not
  observed here. Compare your
  Flight report (and the `Windows memory high` lines in the log) on a flight before and after.
- **Cache lookups:** the tile cache key change (below) removes one string allocation per lookup. It wasn't timed on its
  own; its effect is too small to separate from noise.
- **VRAM:** OrthoStreamXP never touches the GPU. X-Plane uploads the DDS files itself.

## What changed and why

| File | Change | Why it's safe |
|---|---|---|
| `Textures/Images.cs` | `CheckTile` decodes a JPEG at 1/8 size (PNG still at full size). | libjpeg still entropy-decodes every block, so truncated and damaged files still fail. Tested: truncated JPEG and PNG, error page. |
| `Textures/Images.cs` | A 256 px tile decodes into a per-thread pinned RGBA buffer instead of a new native `SKBitmap`; RGBA → RGB uses a 16-byte shuffle. | Same Skia call and alpha type. Tested against Skia's own pixels and the scalar copy. |
| `Textures/Images.cs` | Bicubic resize works in bands of 64 output rows, each with a small pooled float buffer, instead of one float picture of the whole image. | Identical float expressions in the same order. Tested against the original on six sizes, including shrinking and top-rows-only. |
| `Textures/Sharpening.cs` | Horizontal and vertical blur 8 pixels at a time (`Vector256<int>`). The 64-bit `(d·a + 2²⁷) >> 28` is split exactly into 32-bit lanes. | Pure integer math, so the result is exact; proof in the code comment. Tested against the original on six sizes, 1×1 to 257×131. |
| `Textures/Dds/IspcBc1.cs` | RGB → RGBA before ISPC: four pixels per shuffle. | Same bytes; covered by the existing BC1 tests and the benchmark hashes. |
| `Textures/Tiles/TileSource.cs` | Tile cache and in-flight keys are `(zoom, x, y)` tuples instead of `"z/x/y"` strings. | Same keys, no allocation. |
| `Textures/BuildBufferPool.cs` | `Trim()` lets every kept (idle) picture go. | Pictures in use are never touched. |
| `Infrastructure/MemoryPressureMonitor.cs` (new), `Mounting/MountSession.cs`, `Tuning/FlightFacts.cs` | Checks Windows' memory every 2 s (one `GlobalMemoryStatusEx` call). See below. | No quality setting is touched. |

### Memory-pressure levels

| Level | When | What OrthoStreamXP does |
|---|---|---|
| Normal | below 80 % load | Nothing new: idle build pictures go after 60 s, as before. |
| Moderate | 80 % load | Logged only. |
| High | 88 % load, or under 1.5 GB free | Lets go of every idle kept build picture at each check (up to 79 MB at 4096 px). At most 2 textures built ahead at once. |
| Critical | 94 % load, or under 768 MB free | As High, at most 1 built ahead at once, and asks the GC to return that memory: non-blocking, at most once per 30 s. |

A level drops only once the load is 3 points below its threshold, so it doesn't flap. Level changes and the total freed
appear in the log.

## Considered and left as they were

- **Already well optimized, no change needed:**
  - BC1 refinement already runs on AVX2.
  - Downloads already share one `HttpClient` with pooled connections, merge duplicate requests for the same tile, and
    stop retrying after a bounded number of attempts.
  - The WinFsp read path is zero-copy.
  - `ConserveMemory=5` already compacts the large-object heap.
  - The publish build already uses ReadyToRun.
- **Server GC:** rejected. It uses noticeably more memory per core, the opposite of what a 16 GB machine running
  X-Plane needs.
- **Native AOT:** rejected. It doesn't work with WPF.
- **GPU texture compression:** rejected. It would add a GPU dependency and take GPU time from X-Plane. BC1 on the CPU is
  now about 70 ms per 4096 px level, far less than downloading the texture's 256 tiles.
- **Decoding opaque JPEGs without premultiplying:** tried and measured. No change (0.601 vs 0.602 ms), so reverted.
- **X-Plane performance mode:** the app already detects X-Plane (`XPlaneWatch`), measures its CPU and memory during
  flights, and recommends settings afterwards (`Tuning/`). The new memory monitor covers the live memory side. Throttling
  scenery work while X-Plane is busy would make missing scenery more likely, so it wasn't added.

## Known trade-offs

- The resize of X-Plane's 32-row header reads now runs on one thread instead of up to four. That's about 18 source rows,
  well under a millisecond either way.
- Each thread that decodes tiles keeps a 256 KB pinned buffer. With the default 8 download workers plus the thread pool,
  that's a few MB in total, in exchange for no native allocation per tile.

## Build and install

You need the .NET 10 SDK and WinFsp with its Developer part. From the repository
root (inside a deep folder, use a short junction as described in `benchmarks/README.md`):

```powershell
dotnet build OrthoStreamXP.slnx -c Release
dotnet test --solution OrthoStreamXP.slnx -c Release
.\build-installer.ps1 -Version 2.1.0-perf
```

`build-installer.ps1` writes the MSI and portable zip to `artifacts\releases`. Your `orthostreamxp.ini`, cache and
scenery are untouched: the installer ships only the example settings.
