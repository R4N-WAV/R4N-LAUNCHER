# 4 Audio Launcher measurements (packaged Release build)

Machine: Microsoft Windows Server 2025 Datacenter 10.0.26100.0; AMD EPYC 9V74 80-Core Processor                ; 4 logical CPUs; 16 GB RAM. Power plan: Power Scheme GUID: 8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c  (High performance)
Launcher 2.0.0-beta.1+7a239cf46cbfef64a7a7447b485042b0475a9090, installed size 148.8 MiB (self-contained .NET runtime included).

| Scenario | Target | Measured |
|---|---|---|
| First launch to verified, painted catalog (network) | report separately | first frame 903 ms, catalog ready 1363 ms |
| Warm launch to cached catalog, 20 runs | median <= 1500 ms | first frame median 833 ms (worst 863); catalog ready median 1064 ms (worst 1258) |
| Balls (scene: 3d) | report separately | first median 1063 ms, all median 1319 ms |
| Idle visible, 121 s after 30 s settling | <= 0.2 % of one core; private <= 120 MiB | CPU 0 %; private median 153.8 MiB (max 153.9); working set 203.5 MiB; 24 samples |
| Minimized, 60 s | no periodic work | CPU 0 %; private 155.6 MiB |
| After normal exit | 0 launcher processes | 0 |

## Transitions (request to first frame; frame intervals over 600 ms)

| Transition | Reduced motion | First frame | Frames | p50 | p95 | Max |
|---|---|---|---|---|---|---|
| open-page | True | 27.3 ms | 37 | 15.6 ms | 31.2 ms | 31.2 ms |
| back-to-grid | True | 1.7 ms | 38 | 15.6 ms | 31.2 ms | 44.8 ms |
| open-page | True | 16.2 ms | 37 | 15.6 ms | 31.2 ms | 31.2 ms |
| back-to-grid | True | 1.5 ms | 40 | 15.6 ms | 16.9 ms | 31.2 ms |
| open-page | True | 6 ms | 39 | 15.6 ms | 31.2 ms | 31.2 ms |
| back-to-grid | True | 1.5 ms | 40 | 15.6 ms | 15.6 ms | 31.2 ms |
| open-page | True | 39.8 ms | 36 | 15.6 ms | 31.2 ms | 46.9 ms |
| open-viewer | True | 20.7 ms | 38 | 15.6 ms | 31.2 ms | 31.2 ms |
| back-to-grid | True | 1.7 ms | 40 | 15.6 ms | 16.6 ms | 31.2 ms |
| open-page | True | 1125.2 ms | 1 | 0 ms | 0 ms | 0 ms |
| back-to-grid | True | 1.8 ms | 39 | 15.6 ms | 31.2 ms | 50.8 ms |
| open-page | True | 20.1 ms | 26 | 15.6 ms | 83.4 ms | 109.4 ms |
| back-to-grid | True | 1.6 ms | 39 | 15.6 ms | 31.2 ms | 31.2 ms |
| open-page | True | 18.4 ms | 36 | 15.6 ms | 31.2 ms | 62.5 ms |
| back-to-grid | True | 1.6 ms | 41 | 15.6 ms | 15.6 ms | 31.2 ms |
| open-page | True | 20.1 ms | 26 | 15.6 ms | 69.9 ms | 1093.8 ms |
| back-to-grid | True | 2.3 ms | 39 | 15.6 ms | 31.2 ms | 31.2 ms |
| open-page | True | 9 ms | 36 | 15.6 ms | 31.2 ms | 62.5 ms |
| back-to-grid | True | 1.7 ms | 40 | 15.6 ms | 31.2 ms | 31.2 ms |
| open-page | True | 21.8 ms | 6 | 62.5 ms | 796.9 ms | 796.9 ms |
| back-to-grid | True | 1.9 ms | 37 | 15.6 ms | 31.2 ms | 31.2 ms |
| open-page | True | 33.5 ms | 25 | 15.6 ms | 93.8 ms | 109.4 ms |
| back-to-grid | True | 1.8 ms | 36 | 15.6 ms | 31.2 ms | 62.5 ms |
| open-page | True | 12.4 ms | 39 | 15.6 ms | 31.2 ms | 49.2 ms |
| back-to-grid | True | 4.7 ms | 38 | 15.6 ms | 31.2 ms | 31.2 ms |
| open-page | True | 12.7 ms | 18 | 15.6 ms | 171.9 ms | 171.9 ms |
| back-to-grid | True | 2.4 ms | 38 | 15.6 ms | 31.2 ms | 31.2 ms |
| open-page | True | 27 ms | 29 | 15.6 ms | 68.9 ms | 93.8 ms |
| back-to-grid | True | 1.7 ms | 38 | 15.6 ms | 31.2 ms | 31.2 ms |
| open-page | True | 11.9 ms | 24 | 15.6 ms | 62.5 ms | 187.5 ms |
| back-to-grid | True | 2.3 ms | 38 | 15.6 ms | 31.2 ms | 46.9 ms |
| open-page | True | 29.8 ms | 16 | 15.6 ms | 187.5 ms | 187.5 ms |
| back-to-grid | True | 2.1 ms | 39 | 15.6 ms | 31.2 ms | 31.2 ms |
| open-page | True | 17.3 ms | 35 | 15.6 ms | 31.2 ms | 78.1 ms |
| back-to-grid | True | 1.5 ms | 38 | 15.6 ms | 31.2 ms | 31.2 ms |
| open-page | True | 16.7 ms | 36 | 15.6 ms | 31.2 ms | 46.9 ms |
| back-to-grid | True | 1.8 ms | 34 | 15.6 ms | 31.2 ms | 46.9 ms |
| open-page | True | 16.4 ms | 34 | 15.6 ms | 31.2 ms | 31.2 ms |
| back-to-grid | True | 1.7 ms | 35 | 15.6 ms | 31.2 ms | 31.2 ms |
| open-page | True | 16.5 ms | 35 | 15.6 ms | 31.2 ms | 46.9 ms |
| back-to-grid | True | 1.7 ms | 35 | 15.6 ms | 31.2 ms | 46.9 ms |
| open-page | True | 12.9 ms | 36 | 15.6 ms | 31.2 ms | 31.2 ms |
| back-to-grid | True | 1.6 ms | 35 | 15.6 ms | 31.2 ms | 31.2 ms |
| open-page | True | 4.2 ms | 34 | 15.6 ms | 31.2 ms | 46.9 ms |
| back-to-grid | True | 1.7 ms | 36 | 15.6 ms | 31.2 ms | 46.9 ms |
| open-page | True | 13.1 ms | 36 | 15.6 ms | 31.2 ms | 31.2 ms |
| back-to-grid | True | 1.6 ms | 35 | 15.6 ms | 31.2 ms | 46.9 ms |
| open-page | True | 13.1 ms | 34 | 15.6 ms | 31.2 ms | 46.9 ms |
| back-to-grid | True | 1.7 ms | 38 | 15.6 ms | 31.2 ms | 31.2 ms |
| open-page | True | 12.4 ms | 37 | 15.6 ms | 31.2 ms | 31.2 ms |
| back-to-grid | True | 1.6 ms | 35 | 15.6 ms | 31.2 ms | 31.2 ms |
| open-page | True | 12.6 ms | 34 | 15.6 ms | 31.2 ms | 46.9 ms |
| back-to-grid | True | 1.7 ms | 35 | 15.6 ms | 31.2 ms | 46.9 ms |
| open-page | True | 3.4 ms | 36 | 15.6 ms | 31.2 ms | 31.2 ms |
| back-to-grid | True | 1.6 ms | 38 | 15.6 ms | 31.2 ms | 31.2 ms |
| open-page | True | 17.8 ms | 32 | 15.6 ms | 31.2 ms | 85.6 ms |
| back-to-grid | True | 1.7 ms | 33 | 15.6 ms | 31.2 ms | 31.2 ms |
| open-page | True | 12.4 ms | 33 | 15.6 ms | 31.2 ms | 46.9 ms |
| back-to-grid | True | 1.7 ms | 36 | 15.6 ms | 31.2 ms | 46.9 ms |
| open-page | True | 14.1 ms | 34 | 15.6 ms | 31.2 ms | 46.9 ms |
| back-to-grid | True | 1.6 ms | 34 | 15.6 ms | 31.2 ms | 46.9 ms |
| open-page | True | 13.1 ms | 36 | 15.6 ms | 31.2 ms | 31.2 ms |
| back-to-grid | True | 1.6 ms | 36 | 15.6 ms | 31.2 ms | 31.2 ms |
| open-page | True | 8.4 ms | 35 | 15.6 ms | 31.2 ms | 46.9 ms |
| back-to-grid | True | 1.7 ms | 33 | 15.6 ms | 31.2 ms | 46.9 ms |
| open-page | True | 12.5 ms | 34 | 15.6 ms | 31.2 ms | 46.9 ms |
| back-to-grid | True | 1.7 ms | 35 | 15.6 ms | 31.2 ms | 46.9 ms |
| open-page | True | 12.3 ms | 36 | 15.6 ms | 31.2 ms | 31.2 ms |
| back-to-grid | True | 1.7 ms | 36 | 15.6 ms | 31.2 ms | 31.2 ms |
| open-page | True | 12.4 ms | 35 | 15.6 ms | 31.2 ms | 31.2 ms |
| back-to-grid | True | 1.6 ms | 36 | 15.6 ms | 31.2 ms | 31.2 ms |
| open-page | True | 12.1 ms | 36 | 15.6 ms | 31.2 ms | 31.2 ms |
| back-to-grid | True | 1.6 ms | 34 | 15.6 ms | 31.2 ms | 31.2 ms |
| open-page | True | 3.5 ms | 36 | 15.6 ms | 31.2 ms | 46.9 ms |
| back-to-grid | True | 1.7 ms | 38 | 15.6 ms | 15.6 ms | 46.9 ms |
| open-page | True | 16.7 ms | 35 | 15.6 ms | 31.2 ms | 62.5 ms |
| back-to-grid | True | 1.6 ms | 33 | 15.6 ms | 31.2 ms | 46.9 ms |
| open-page | True | 17 ms | 34 | 15.6 ms | 31.2 ms | 46.9 ms |
| back-to-grid | True | 1.6 ms | 37 | 15.6 ms | 31.2 ms | 31.2 ms |
| open-page | True | 12.4 ms | 36 | 15.6 ms | 31.2 ms | 46.9 ms |
| back-to-grid | True | 1.6 ms | 33 | 15.6 ms | 31.2 ms | 46.9 ms |
| open-page | True | 12.4 ms | 33 | 15.6 ms | 31.2 ms | 31.2 ms |
| back-to-grid | True | 1.6 ms | 37 | 15.6 ms | 31.2 ms | 31.2 ms |
| open-page | True | 4.8 ms | 36 | 15.6 ms | 31.2 ms | 46.9 ms |
| back-to-grid | True | 1.7 ms | 33 | 15.6 ms | 46.9 ms | 46.9 ms |
| open-page | True | 12.4 ms | 32 | 15.6 ms | 46.9 ms | 46.9 ms |
| back-to-grid | True | 1.7 ms | 36 | 15.6 ms | 31.2 ms | 46.9 ms |
| open-page | True | 11.8 ms | 37 | 15.6 ms | 31.2 ms | 46.9 ms |
| back-to-grid | True | 1.6 ms | 36 | 15.6 ms | 31.2 ms | 46.9 ms |
| open-page | True | 16.8 ms | 36 | 15.6 ms | 31.2 ms | 31.2 ms |
| back-to-grid | True | 1.6 ms | 37 | 15.6 ms | 31.2 ms | 31.2 ms |
| open-page | True | 11.7 ms | 37 | 15.6 ms | 31.2 ms | 31.2 ms |
| back-to-grid | True | 1.6 ms | 36 | 15.6 ms | 31.2 ms | 31.2 ms |
| open-page | True | 4.9 ms | 35 | 15.6 ms | 31.2 ms | 46.9 ms |
| back-to-grid | True | 1.7 ms | 37 | 15.6 ms | 31.2 ms | 46.9 ms |
| open-page | True | 16.2 ms | 33 | 15.6 ms | 46.9 ms | 84.7 ms |
| back-to-grid | True | 1.7 ms | 35 | 15.6 ms | 31.2 ms | 46.9 ms |
| open-page | True | 12.6 ms | 37 | 15.6 ms | 31.2 ms | 31.2 ms |
| back-to-grid | True | 1.6 ms | 34 | 15.6 ms | 31.2 ms | 46.9 ms |
| open-page | True | 12.4 ms | 33 | 15.6 ms | 46.9 ms | 46.9 ms |
| back-to-grid | True | 1.7 ms | 36 | 15.6 ms | 31.2 ms | 46.9 ms |
| open-page | True | 12.7 ms | 36 | 15.6 ms | 31.2 ms | 31.2 ms |
| back-to-grid | True | 1.6 ms | 37 | 15.6 ms | 31.2 ms | 31.2 ms |
| open-page | True | 3.9 ms | 36 | 15.6 ms | 31.2 ms | 31.2 ms |
| back-to-grid | True | 1.7 ms | 35 | 15.6 ms | 31.2 ms | 31.2 ms |
| open-page | True | 12.6 ms | 35 | 15.6 ms | 31.2 ms | 31.2 ms |
| back-to-grid | True | 1.6 ms | 35 | 15.6 ms | 31.2 ms | 31.2 ms |
| open-page | True | 12.6 ms | 34 | 15.6 ms | 31.2 ms | 46.9 ms |
| back-to-grid | True | 1.7 ms | 34 | 15.6 ms | 31.2 ms | 46.9 ms |
| open-page | True | 12.9 ms | 36 | 15.6 ms | 31.2 ms | 31.2 ms |
| back-to-grid | True | 1.7 ms | 36 | 15.6 ms | 31.2 ms | 31.2 ms |
| open-page | True | 12.6 ms | 34 | 15.6 ms | 31.2 ms | 46.9 ms |
| back-to-grid | True | 1.7 ms | 34 | 15.6 ms | 31.2 ms | 46.9 ms |
| open-page | True | 3.6 ms | 35 | 15.6 ms | 31.2 ms | 46.9 ms |
| back-to-grid | True | 1.7 ms | 37 | 15.6 ms | 31.2 ms | 46.9 ms |
| open-page | True | 23.1 ms | 33 | 15.6 ms | 31.2 ms | 62.5 ms |
| back-to-grid | True | 1.7 ms | 37 | 15.6 ms | 31.2 ms | 31.2 ms |
| open-page | True | 12.7 ms | 37 | 15.6 ms | 31.2 ms | 31.2 ms |
| back-to-grid | True | 1.7 ms | 35 | 15.6 ms | 31.2 ms | 31.2 ms |
| open-page | True | 13.6 ms | 34 | 15.6 ms | 31.2 ms | 31.2 ms |
| back-to-grid | True | 2.2 ms | 33 | 15.6 ms | 31.2 ms | 31.2 ms |
| open-page | True | 12.4 ms | 32 | 15.6 ms | 31.2 ms | 46.9 ms |
| back-to-grid | True | 1.6 ms | 33 | 15.6 ms | 31.2 ms | 46.9 ms |
| open-page | True | 3.8 ms | 35 | 15.6 ms | 31.2 ms | 46.9 ms |
| back-to-grid | True | 2 ms | 36 | 15.6 ms | 31.2 ms | 46.9 ms |
| open-page | True | 12.3 ms | 36 | 15.6 ms | 31.2 ms | 31.2 ms |
| back-to-grid | True | 1.6 ms | 36 | 15.6 ms | 31.2 ms | 31.2 ms |
| open-page | True | 12.1 ms | 37 | 15.6 ms | 31.2 ms | 31.2 ms |
| back-to-grid | True | 5.7 ms | 37 | 15.6 ms | 31.2 ms | 31.2 ms |
| open-page | True | 12.3 ms | 35 | 15.6 ms | 31.2 ms | 31.2 ms |
| back-to-grid | True | 1.6 ms | 34 | 15.6 ms | 31.2 ms | 31.2 ms |
| open-page | True | 12 ms | 36 | 15.6 ms | 31.2 ms | 31.2 ms |
| back-to-grid | True | 1.7 ms | 37 | 15.6 ms | 31.2 ms | 31.2 ms |
| open-page | True | 3.7 ms | 36 | 15.6 ms | 31.2 ms | 46.9 ms |
| back-to-grid | True | 1.7 ms | 36 | 15.6 ms | 31.2 ms | 46.9 ms |
| open-settings | True | 4.9 ms | 35 | 15.6 ms | 31.2 ms | 97.1 ms |
| open-page | True | 37.8 ms | 38 | 15.6 ms | 57.3 ms | 64.2 ms |
| back-to-grid | True | 2.7 ms | 42 | 15.6 ms | 15.6 ms | 15.6 ms |
| open-page | False | 70 ms | 30 | 15.6 ms | 46.9 ms | 93.8 ms |
| back-to-grid | False | 3.7 ms | 21 | 15.6 ms | 187.5 ms | 187.5 ms |
| open-page | False | 31.2 ms | 30 | 15.6 ms | 46.9 ms | 61.8 ms |
| back-to-grid | False | 3 ms | 17 | 31.2 ms | 156.2 ms | 156.2 ms |
| open-page | False | 28.2 ms | 33 | 15.6 ms | 31.2 ms | 44.9 ms |
| back-to-grid | False | 2.3 ms | 26 | 15.6 ms | 78.1 ms | 156.2 ms |
| open-page | False | 13.6 ms | 17 | 31.2 ms | 78.1 ms | 78.1 ms |
| back-to-grid | False | 2.1 ms | 13 | 62.5 ms | 78.1 ms | 78.1 ms |
| open-page | True | 45.8 ms | 38 | 15.6 ms | 41.5 ms | 82 ms |
| back-to-grid | True | 4 ms | 39 | 15.6 ms | 31.2 ms | 31.2 ms |
| open-page | True | 31.6 ms | 37 | 15.6 ms | 31.2 ms | 57.2 ms |
| back-to-grid | True | 2.7 ms | 40 | 15.6 ms | 31.2 ms | 31.2 ms |
| open-page | True | 24.3 ms | 39 | 15.6 ms | 31.2 ms | 43.7 ms |
| back-to-grid | True | 2.4 ms | 40 | 15.6 ms | 16.4 ms | 31.2 ms |
| open-page | True | 12.3 ms | 36 | 15.6 ms | 31.2 ms | 53.3 ms |
| back-to-grid | True | 1.9 ms | 37 | 15.6 ms | 31.2 ms | 31.2 ms |

## UI checks

| Check | Result |
|---|---|
| screen | 1920x1080, work area 1920x1032 |
| scene | 3d |
| opensMaximized | True |
| maximizedRect | -8,-8 1936x1048 |
| maximizeButtonIsRestore | True |
| restoredRect | 460,176 1000x680 |
| restoredAsPlanned | True |
| orbHelp |  |
| tabReachesOrbs | Open Anbu |
| sections | Mixing, Instrument, Effect, Tools & Applications |
| orbs | Open Anbu, Open Kural, Open MQ-5, Open Neethi, Open Isai, Open Thudi, Open X, Open Cry, Open IH1, Open Ninaivu, Open Ringo, Open Arai, Open Atelier, Open Audio Gallery, Open SAMPLE |
| manageVersions | Installed and latest versions with their actions, in rows; Installed and latest versions with their actions, in rows; Installed  4; Latest 2.0.0-beta.4; Installed 0.2.0; Latest 0.2.0; Installed Kural; Latest 0.3.0-beta.2; Installed 1.0.0; Latest 1.0.0; Installed Neethi; Latest 1.0.0; Latest 1.0.0; Latest 0.5.2; Installed 1.6.0; Latest 1.6.0; Installed Cry; Latest 0.6.0 |
| tool_Audio Gallery | Opens r4n-wav.github.io in your browser. enabled=True |
| tool_Audio Gallery_backFocus | Open Audio Gallery |
| tool_Arai | link unavailable, enabled=False |
| tool_Arai_backFocus | Open Arai |
| tool_SAMPLE | Opens r4n-wav.github.io in your browser. enabled=True |
| tool_SAMPLE_backFocus | Open SAMPLE |
| noChannelSummary | True |
| checkBusyWithinMs | 64 |
| checkResult | Checked just now · no newer published versions |
| checkResultMs | 398 |
| cryCard | True |
| cryPage | About version 1.1.0; Installed 1.6.0; Latest 1.6.0; Installed Cry; Details for 1.6.0 are not published yet. This page describes 1.1.0. |
| viewerFocus | Close screenshot viewer |
| homeFromPageFocus | Open Cry |
| homeFromPageOk | True |
| homeTwiceStillHome | True |
| homeAddsNoHistory | True |
| page_Anbu | Latest 2.0.0-beta.4 |
| page_Atelier | Installed 0.4.0; Latest 0.4.0; Installed Atelier |
| page_Cry | Installed 1.6.0; Latest 1.6.0; Installed Cry |
| page_IH1 | Latest 0.6.0 |
| page_Isai | Latest 1.0.0 |
| page_Kural | Installed 0.2.0; Latest 0.2.0; Installed Kural |
| page_MQ-5 | Latest 0.3.0-beta.2 |
| page_Neethi | Installed 1.0.0; Latest 1.0.0; Installed Neethi |
| page_Ninaivu | Latest 0.1.0 |
| page_Ringo | Latest 1.0.0-beta.4 |
| page_Thudi | Latest 1.0.0 |
| page_X | Latest 0.5.2 |
| checkFilesProduct | Atelier |
| checkFilesVisibleMs | 2408, 2532, 2832, 2500, 2493, 2260, 2850, 2537, 2361, 2824 |
| checkFilesWithin2000to3150 | True |
| maximizedAgainRect | -8,-8 1936x1048 |
| minimized | True |
| secondStartExits | True |
| secondStartRestoresMaximized | True |
| privateMiBAfter10to50Pages | 326.9, 328.7, 330.2, 332.6, 326.2 |
| settingsFocus | Close settings |
| fleetScanVisibleMs | 2908 |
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
| homeFromPromptsFocus | Open SAMPLE |
| opensMaximizedAfterClosingNormal | True |
| startsInManage | True |
| pageFromManageShowsBall | True |
| pageFromManageBluePoints | 1332 |
| manageReturnFocus | Open Cry |
| backDuringEntry_full | Open Cry |
| backDuringEntry_reduced | Open Cry |
