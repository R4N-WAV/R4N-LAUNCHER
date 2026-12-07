# R4N Launcher measurements (packaged Release build)

Machine: Microsoft Windows Server 2025 Datacenter 10.0.26100.0; AMD EPYC 9V74 80-Core Processor                ; 4 logical CPUs; 16 GB RAM. Power plan: Power Scheme GUID: 8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c  (High performance)
Launcher 1.1.0+ddf946ea0393711edb9e7c68ee827fe3719aa136, installed size 141.9 MiB (self-contained .NET runtime included).

| Scenario | Target | Measured |
|---|---|---|
| First launch to verified, painted catalog (network) | report separately | first frame  ms, catalog ready  ms |
| Warm launch to cached catalog, 20 runs | median <= 1500 ms | first frame median 660 ms (worst 972); catalog ready median 864 ms (worst 1415) |
| Idle visible, 121 s after 30 s settling | <= 0.2 % of one core; private <= 120 MiB | CPU 0 %; private median 69.2 MiB (max 69.3); working set 147.5 MiB; 24 samples |
| Minimized, 60 s | no periodic work | CPU 0 %; private 69.1 MiB |
| After normal exit | 0 launcher processes | 0 |

## Transitions (request to first frame; frame intervals over 600 ms)

| Transition | Reduced motion | First frame | Frames | p50 | p95 | Max |
|---|---|---|---|---|---|---|


## UI checks

| Check | Result |
|---|---|
| baselineOnly | True |
