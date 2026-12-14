# WallSwitch 1.0.1 checks

Tested on Windows x64 with two 1920 × 1080 displays. One screen was left of the primary display. These results describe this machine and workload.

## Interface and library

- Reviewed the library, queue, settings, display map, duplicate dialog, profiles, workspace and Studio screenshots. Checked control bounds and overlaps at the 720 × 480 minimum and window sizes simulating 100% to 200% scaling. Checked all six settings tabs at minimum size. Physical mixed-DPI testing is still open.
- Exercised the queue on an independent display and on synced screens, including persistence, clearing, replacement and return to an ordered playlist. Saving through the editor kept ordered mode. Tested removal from history and shuffle state.
- Checked duplicate matches by path, name and contents, cancellation, replacement links, undo, damaged-library recovery, reduced motion and countdown visibility.

## Playback

All 11 library MP4s and five additional AV1, GIF, HEVC, MKV and WebM samples produced thumbnails and nonblack frame samples with playback advancing. FFmpeg and FFprobe were available. This was a short playback check, not a full decode of every file.

Both display timers advanced independently. The shared handoff kept outgoing surfaces opaque and Glass opacity nondecreasing over 48 sampled frames. Failed changes retained the prior surface. The reconnect check simulated removal and rediscovery in the app.

## Accelerated scrolling and switching

Each x64 run switched wallpapers 100 times during continuous scrolling in a 1,000-card test view. The test repeats paths and uses a separate test host. The measurements below are dispatcher timer intervals, not video frame times. Both runs finished with 30 cards materialized and no test wallpaper layers left.

| Build | Scroll samples | Intervals over 100 ms | Longest | Working set at switch 100 | After cleanup | Handles after cleanup |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Packaged x64 | 1,300 | 9 | 157 ms | 371 MiB | 358 MiB | 1,251 |
| Reinstalled x64 | 1,327 | 16 | 151 ms | 363 MiB | 350 MiB | 1,258 |

Occasional input delays remain during this workload. These measurements do not establish idle memory requirements or long-term performance.

## Distribution

- Matched the previous x64 MSI against the public 1.0.0 digest before upgrading. Verified registration, payload hashes, shortcut target, installed app checks, uninstall cleanup and library preservation.
- Checked the version and platform fields in all three MSI packages. Verified the executable architecture and every ZIP entry against the staged files. Native ARM64 and 32-bit runtime tests remain open.
- The executable file version is 1.0.1.0. The .NET informational version includes the parent revision because packaging ran before the release commit. Use the v1.0.1 tag for source and SHA256SUMS.txt for binary hashes.

Reproduction steps are in [the release guide](../RELEASE.md).
