# R4N Launcher measurements (packaged Release build)

Machine: Microsoft Windows Server 2025 Datacenter 10.0.26100.0; AMD EPYC 9V74 80-Core Processor                ; 4 logical CPUs; 16 GB RAM. Power plan: Power Scheme GUID: 8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c  (High performance)
Launcher 1.2.0+f5b5ec7af4ee6fb067549b9f64c2289f8b9147f8, installed size 142.9 MiB (self-contained .NET runtime included).

| Scenario | Target | Measured |
|---|---|---|
| First launch to verified, painted catalog (network) | report separately | first frame 772 ms, catalog ready 1955 ms |
| Warm launch to cached catalog, 20 runs | median <= 1500 ms | first frame median 707 ms (worst 752); catalog ready median 930 ms (worst 1071) |
| Idle visible, 121 s after 30 s settling | <= 0.2 % of one core; private <= 120 MiB | CPU 0 %; private median 89.9 MiB (max 90); working set 158.5 MiB; 24 samples |
| Minimized, 60 s | no periodic work | CPU 0 %; private 89.7 MiB |
| After normal exit | 0 launcher processes | 0 |

## Transitions (request to first frame; frame intervals over 600 ms)

| Transition | Reduced motion | First frame | Frames | p50 | p95 | Max |
|---|---|---|---|---|---|---|
| open-page | True | 78.9 ms | 39 | 15.6 ms | 41 ms | 100 ms |
| open-viewer | True | 0.4 ms | 42 | 15.6 ms | 15.6 ms | 15.6 ms |
| back-to-grid | True | 1.2 ms | 41 | 15.6 ms | 15.6 ms | 15.6 ms |
| open-page | True | 9.3 ms | 40 | 15.6 ms | 24.1 ms | 31.2 ms |
| back-to-grid | True | 1.1 ms | 41 | 15.6 ms | 15.6 ms | 22.1 ms |
| open-page | True | 13 ms | 40 | 15.6 ms | 15.6 ms | 35.7 ms |
| back-to-grid | True | 1.5 ms | 41 | 15.6 ms | 15.6 ms | 16 ms |
| open-page | True | 10.6 ms | 40 | 15.6 ms | 22.5 ms | 31.2 ms |
| back-to-grid | True | 1.2 ms | 42 | 15.6 ms | 15.6 ms | 15.6 ms |
| open-page | True | 12 ms | 37 | 15.6 ms | 31.2 ms | 43.2 ms |
| back-to-grid | True | 1.5 ms | 41 | 15.6 ms | 15.6 ms | 17.1 ms |
| open-page | True | 7.9 ms | 41 | 15.6 ms | 15.6 ms | 22 ms |
| back-to-grid | True | 0.9 ms | 42 | 15.6 ms | 15.6 ms | 15.6 ms |
| open-page | True | 10.1 ms | 39 | 15.6 ms | 29.6 ms | 31.2 ms |
| back-to-grid | True | 1.1 ms | 42 | 15.6 ms | 15.6 ms | 15.6 ms |
| open-page | True | 10.5 ms | 41 | 15.6 ms | 15.6 ms | 28.8 ms |
| back-to-grid | True | 0.9 ms | 41 | 15.6 ms | 15.6 ms | 31.2 ms |
| open-page | True | 6.9 ms | 38 | 15.6 ms | 31.2 ms | 31.2 ms |
| back-to-grid | True | 1.1 ms | 42 | 15.6 ms | 15.6 ms | 15.6 ms |
| open-page | True | 15.9 ms | 40 | 15.6 ms | 30.6 ms | 31.2 ms |
| back-to-grid | True | 1.4 ms | 42 | 15.6 ms | 15.6 ms | 15.6 ms |
| open-page | True | 14.3 ms | 40 | 15.6 ms | 15.6 ms | 35.5 ms |
| back-to-grid | True | 1.2 ms | 42 | 15.6 ms | 15.6 ms | 15.6 ms |
| open-settings | True | 13.4 ms | 38 | 15.6 ms | 15.6 ms | 51.9 ms |
| open-page | False | 42.8 ms | 35 | 15.6 ms | 32.9 ms | 45.8 ms |
| back-to-grid | False | 2.4 ms | 36 | 15.6 ms | 31.2 ms | 31.2 ms |
| open-page | False | 26.1 ms | 33 | 15.6 ms | 31.2 ms | 51 ms |
| back-to-grid | False | 1.8 ms | 40 | 15.6 ms | 15.6 ms | 31.2 ms |
| open-page | False | 14.4 ms | 33 | 15.6 ms | 31.2 ms | 35.4 ms |
| back-to-grid | False | 1.3 ms | 40 | 15.6 ms | 31.2 ms | 46.9 ms |
| open-page | False | 11.3 ms | 29 | 15.6 ms | 31.2 ms | 31.2 ms |
| back-to-grid | False | 1.4 ms | 30 | 15.6 ms | 31.2 ms | 31.2 ms |
| open-page | True | 41.1 ms | 41 | 15.6 ms | 39.5 ms | 54.3 ms |
| back-to-grid | True | 2.6 ms | 42 | 15.6 ms | 15.6 ms | 15.6 ms |
| open-page | True | 25.8 ms | 38 | 15.6 ms | 15.6 ms | 64 ms |
| back-to-grid | True | 1.6 ms | 40 | 15.6 ms | 21.7 ms | 31.2 ms |
| open-page | True | 14.1 ms | 41 | 15.6 ms | 15.6 ms | 27.8 ms |
| back-to-grid | True | 1.3 ms | 41 | 15.6 ms | 15.6 ms | 22.4 ms |
| open-page | True | 11.2 ms | 38 | 15.6 ms | 31.2 ms | 51 ms |
| back-to-grid | True | 1.3 ms | 38 | 15.6 ms | 15.6 ms | 31.2 ms |

## UI checks

| Check | Result |
|---|---|
| screen | 1920x1080, work area 1920x1032 |
| cryLatestOnCard | Installed  4; Latest 1.0.0; Installed 0.4.0; Latest 0.4.0; Installed Atelier; Installed 1.1.0; Latest 1.1.0; Installed Cry; Latest 0.6.0; Latest 1.0.0; Installed 0.2.0; Latest 0.2.0; Installed Kural; Installed 1.0.0; Latest 1.0.0; Installed Neethi; Latest 1.0.0; Latest 0.5.2 |
| noChannelSummary | True |
| checkBusyWithinMs | 176 |
| checkResult | Checked just now · no newer published versions |
| checkResultMs | 383 |
| cryCard | True |
| cryPage | Installed 1.1.0; Latest 1.1.0; Installed Cry |
| viewerFocus | Close screenshot viewer |
| homeFromPageFocus | Open Cry |
| homeFromPageOk | True |
| homeTwiceStillHome | True |
| homeAddsNoHistory | True |
| page_Anbu | Latest 1.0.0 |
| page_Atelier | Installed 0.4.0; Latest 0.4.0; Installed Atelier |
| page_Cry | Installed 1.1.0; Latest 1.1.0; Installed Cry |
| page_IH1 | Latest 0.6.0 |
| page_Isai | Latest 1.0.0 |
| page_Kural | Installed 0.2.0; Latest 0.2.0; Installed Kural |
| page_Neethi | Installed 1.0.0; Latest 1.0.0; Installed Neethi |
| page_Thudi | Latest 1.0.0 |
| page_X | Latest 0.5.2 |
| checkFilesProduct | Atelier |
| checkFilesVisibleMs | 2615, 2314, 2641, 2254, 2689, 2641, 2829, 2790, 2806, 2738 |
| checkFilesWithin2000to3150 | True |
| maximizedRect | -8,-8 1936x1048 |
| maximizeButtonBecameRestore | True |
| minimized | True |
| settingsFocus | Close settings |
| fleetScanVisibleMs | 2044 |
| repairScan | 1 of 4 installations have damaged or missing files: Kural. |
| repairButtonShown | True |
| settingsReturnFocus | Settings |
| batchStartsEmpty | True |
| promptEditorOpenAfterSave | True |
| promptReopenTitle | CI reopen check: a long title that keeps going to show how the editor heading wraps |
| promptReopenOk | True |
| promptBodyExact | True |
| promptClipboardExact | True |
| homeFromPromptsByKeyboard | True |
| homeFromPromptsFocus | Open Atelier |
| backDuringEntry_full | Open Cry |
| backDuringEntry_reduced | Open Cry |
