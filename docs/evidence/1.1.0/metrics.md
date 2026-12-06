# R4N Launcher measurements (packaged Release build)

Machine: Microsoft Windows Server 2025 Datacenter 10.0.26100.0; AMD EPYC 9V45 96-Core Processor                ; 4 logical CPUs; 16 GB RAM. Power plan: Power Scheme GUID: 8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c  (High performance)
Launcher 1.1.0+d496ee54e812830b747d200e00e323cbb4e98f1f, installed size 141.9 MiB (self-contained .NET runtime included).

| Scenario | Target | Measured |
|---|---|---|
| First launch to verified, painted catalog (network) | report separately | first frame 555 ms, catalog ready 706 ms |
| Warm launch to cached catalog, 10 runs | median <= 1500 ms | first frame median 527 ms (worst 531); catalog ready median 659 ms (worst 662) |
| Idle visible, 302 s after 60 s settling | <= 0.2 % of one core; private <= 120 MiB | CPU 0.021 %; private median 68.4 MiB (max 68.7); working set 57.8 MiB; 60 samples |
| Minimized, 60 s | no periodic work | CPU 0.026 %; private 65.5 MiB |
| After normal exit | 0 launcher processes | 0 |

## Transitions (request to first frame; frame intervals over 600 ms)

| Transition | Reduced motion | First frame | Frames | p50 | p95 | Max |
|---|---|---|---|---|---|---|
| open-page | True | 36.8 ms | 22 | 31.1 ms | 33 ms | 53.2 ms |
| open-viewer | True | 0.6 ms | 23 | 31 ms | 33 ms | 33.1 ms |
| back-to-grid | True | 0.7 ms | 23 | 31 ms | 32.8 ms | 33 ms |
| open-settings | True | 5.1 ms | 22 | 31 ms | 36.9 ms | 38.1 ms |
| open-page | False | 25.3 ms | 35 | 15.6 ms | 32.1 ms | 36.6 ms |
| back-to-grid | False | 1.3 ms | 40 | 15.6 ms | 15.7 ms | 31.2 ms |
| open-page | False | 12.4 ms | 36 | 15.6 ms | 31.2 ms | 45.3 ms |
| back-to-grid | False | 0.9 ms | 40 | 15.6 ms | 20.9 ms | 31.2 ms |
| open-page | False | 6.9 ms | 33 | 15.6 ms | 31.2 ms | 46.9 ms |
| back-to-grid | False | 0.7 ms | 38 | 15.6 ms | 31.2 ms | 31.2 ms |
| open-page | False | 5.9 ms | 39 | 15.6 ms | 21.1 ms | 46.9 ms |
| back-to-grid | False | 0.6 ms | 39 | 15.6 ms | 15.6 ms | 15.6 ms |
| open-page | True | 25 ms | 22 | 31 ms | 32.6 ms | 50.3 ms |
| back-to-grid | True | 1.4 ms | 23 | 31 ms | 32.1 ms | 32.1 ms |
| open-page | True | 12.2 ms | 22 | 31 ms | 32 ms | 33 ms |
| back-to-grid | True | 0.9 ms | 23 | 31 ms | 32.1 ms | 33.1 ms |
| open-page | True | 7.4 ms | 23 | 31 ms | 32.5 ms | 33.1 ms |
| back-to-grid | True | 0.6 ms | 23 | 31 ms | 33.1 ms | 34 ms |
| open-page | True | 5.8 ms | 39 | 15.6 ms | 31 ms | 40.5 ms |
| back-to-grid | True | 0.5 ms | 40 | 15.6 ms | 23.6 ms | 40.5 ms |

## UI checks

| Check | Result |
|---|---|
| cryCard | True |
| cryPageStatus | Beta build installed (newer than stable) |
| viewerFocus | Close screenshot viewer |
| backFocus | Open Cry |
| backFocusOk | True |
| settingsFocus | Close settings |
| repairScan | 1 of 4 installations have damaged or missing files: Kural. |
| repairButtonShown | True |
| settingsReturnFocus | Settings |
| batchStartsEmpty | True |
| promptEditorOpenAfterSave | True |
| promptReopenTitle | CI reopen check |
| promptReopenOk | True |
| backDuringEntry_full | Open Cry |
| backDuringEntry_reduced | Open Cry |
