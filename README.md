# R4N Launcher

Windows x64 desktop app to discover, install, update, repair and remove R4N plug-ins, with a private local
prompt library. Work in progress on this branch; see docs/ when complete.

- `catalog/` – the signed product catalog (built hourly by `.github/workflows/catalog.yml`)
- `publisher/kit/` – release tooling copied into each plug-in repository
- `src/`, `tests/` – the launcher (C#/.NET 10, WPF)
