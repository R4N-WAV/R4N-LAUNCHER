# 4 Audio Launcher 2.0.0-beta.2: evidence

Launcher run `52403454164` on a GitHub-hosted Windows Server 2025 machine **without a graphics card**: every job passed
(unit tests, setup, clean installation, upgrades from 1.2.1 and 2.0.0-beta.1, the acceptance run with the real plug-in
installers, screenshots, measurements, uninstall). It ran with trial pictures in the same format; the release run repeats
all of it with the final ones and publishes only if everything passes.

| Compared on the same machine | First frame | Catalog painted | Idle private memory |
|---|---|---|---|
| 1.2.1 → 2.0.0-beta.2 | 544 → 551 ms | 701 → 726 ms | 99.8 → 70.9 MiB |
| 2.0.0-beta.1 → 2.0.0-beta.2 | 745 → 712 ms | 1001 → 946 ms | 173.5 → 70.7 MiB |

Idle CPU 0 %. The installed size grows from 149 to about 192 MiB (the films).

**Not checked:** a PC with a graphics card, Windows 10, display scaling above 100 %, a screen reader by ear, films beside a
DAW playing audio. The films were seen playing in a separate run with full motion; the measured run uses Windows' own
setting, which on that server is reduced motion.
