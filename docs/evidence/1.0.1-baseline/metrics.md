# R4N Launcher measurements (packaged Release build)

Machine: Microsoft Windows Server 2025 Datacenter 10.0.26100.0; AMD EPYC 7763 64-Core Processor                ; 4 logical CPUs; 16 GB RAM. Power plan: Power Scheme GUID: 8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c  (High performance)
Launcher 1.0.1+2466bd42b21ad983c53106a811d83fd0d17c8fe6, installed size 139 MiB (self-contained .NET runtime included).

| Scenario | Target | Measured |
|---|---|---|
| First launch to verified, painted catalog (network) | report separately | first frame 890 ms, catalog ready 1200 ms |
| Warm launch to cached catalog, 10 runs | median <= 1500 ms | first frame median 728 ms (worst 742); catalog ready median 869 ms (worst 873) |
| Idle visible, 302 s after 60 s settling | <= 0.2 % of one core; private <= 120 MiB | CPU 0.016 %; private median 67.4 MiB (max 67.6); working set 56.6 MiB; 60 samples |
| Minimized, 61 s | no periodic work | CPU 0 %; private 65 MiB |
| After normal exit | 0 launcher processes | 0 |
