# Ringo Windows x64

The Ringo distribution lives in this repository under tags of the form `r4n.ringo-v1.0.0-beta.1`. The product source stays outside the launcher. Build from the extracted Ringo review package with NSIS 3.11 including the amd64-unicode target.

```sh
bash publisher/ringo/build.sh /path/to/extracted-review /path/to/empty-output
```

The build checks the reviewed DLL hash and stamps the current packaging commit in the manifest. Run setup with /S in a clean Windows test environment, verify the installed tree with publisher/kit/r4n_manifest.py verify --strict, repeat for Repair and remove using the registered UninstallString and /S. Only publish the installer, manifest and audio preview. Refresh the page releaseId, version and revision for each new release. The cover comes from running Blender in background mode with Studio/Ringo.blend and publisher/ringo/cover.py from the launcher repository root.
