# 4 Audio Launcher measurements (packaged Release build)

Machine: Microsoft Windows Server 2025 Datacenter 10.0.26100.0; AMD EPYC 9V45 96-Core Processor                ; 4 logical CPUs; 16 GB RAM. Power plan: Power Scheme GUID: 8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c  (High performance)
Launcher 2.0.0-beta.2+dda7b8b72ac2309de087966ee5aab21354ea7ba3, installed size 191.5 MiB (self-contained .NET runtime included).

| Scenario | Target | Measured |
|---|---|---|
| First launch to verified, painted catalog (network) | report separately | first frame 604 ms, catalog ready 984 ms |
| Warm launch to cached catalog, 20 runs | median <= 1500 ms | first frame median 592 ms (worst 646); catalog ready median 787 ms (worst 841) |
| First picture up (view: pictures) | report separately | median 786 ms |
| Idle visible, 121 s after 30 s settling | <= 0.2 % of one core; private <= 120 MiB | CPU 0 %; private median 85.1 MiB (max 85.2); working set 171 MiB; 24 samples |
| Minimized, 60 s | no periodic work | CPU 0 %; private 85.8 MiB |
| After normal exit | 0 launcher processes | 0 |

## Transitions (request to first frame; frame intervals over 600 ms)

## UI checks

| Check | Result |
|---|---|
| screen | 1920x1080, work area 1920x1032 |
| opensMaximized | True |
| maximizedRect | -8,-8 1936x1048 |
| maximizeButtonIsRestore | True |
| restoredRect | 460,176 1000x680 |
| restoredAsPlanned | True |
| view | pictures, starts with Anbu |
| names | Show Anbu, Show MQ-5, Show Neethi, Show Isai, Show Thudi, Show X, Show Cry, Show IH1, Show Kural, Show Ninaivu, Show Ringo, Show Arai, Show Atelier, Show Audio Gallery, Show SAMPLE |
| arrowKey | Cry, then Show IH1 |
| tabFromNames | Install IH1 |
| sections | Mixing, Instrument, Effect, Tools & Applications |
| manageVersions | Installed  4; Latest 2.0.0-beta.4; Latest 0.3.0-beta.2; Installed 1.0.0; Latest 1.0.0; Installed Neethi; Latest 1.0.0; Latest 1.0.0; Latest 0.5.2; Installed 1.6.0; Latest 1.6.0; Installed Cry; Latest 0.6.0; Installed 2.0.0-beta.1; Latest 2.0.0-beta.1; Installed Kural; Latest 0.4.0; Latest 1.0.0-beta.4 |
| searchFocus | Search plug-ins |
| searchFinds | Open Kural |
| escapeEndsSearch | True |
| tool_Audio Gallery | Opens r4n-wav.github.io in your browser. enabled=True |
| tool_Audio Gallery_backFocus | Open Audio Gallery |
| tool_Arai | link unavailable, enabled=False |
| tool_Arai_backFocus | Open Arai |
| tool_SAMPLE | Opens r4n-wav.github.io in your browser. enabled=True |
| tool_SAMPLE_backFocus | Open SAMPLE |
| noChannelSummary | True |
| checkBusyWithinMs | 230 |
| checkResult | Checked just now · no newer published versions |
| checkResultMs | 602 |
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
| page_Kural | Installed 2.0.0-beta.1; Latest 2.0.0-beta.1; Installed Kural |
| page_MQ-5 | Latest 0.3.0-beta.2 |
| page_Neethi | Installed 1.0.0; Latest 1.0.0; Installed Neethi |
| page_Ninaivu | Latest 0.4.0 |
| page_Ringo | Latest 1.0.0-beta.4 |
| page_Thudi | Latest 1.0.0 |
| page_X | Latest 0.5.2 |
| checkFilesProduct | Atelier |
| checkFilesVisibleMs | 2729, 2952, 3124, 2436, 2436, 2822, 2600, 2408, 2932, 2503 |
| checkFilesWithin2000to3150 | True |
| maximizedAgainRect | -8,-8 1936x1048 |
| minimized | True |
| secondStartExits | True |
| secondStartRestoresMaximized | True |
| privateMiBAfter10to50Pages | 265.8, 266.6, 274.9, 270.8, 270 |
| settingsFocus | Close settings |
| fleetScanVisibleMs | 2222 |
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
| pageFromListShowsPicture | True |
| pageFromListBluePoints | 2898 |
| manageReturnFocus | Open Cry |
| backDuringEntry_full | Open Cry |
| backDuringEntry_reduced | Open Cry |
