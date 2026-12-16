# Ringo Windows x64

The Ringo distribution lives in this repository under tags of the form `r4n.ringo-v1.0.0-beta.3`, published by the
catalog workflow from `mirror/inbox/r4n.ringo/<version>/`. The product source is R4N-WAV/TIME-SIGNATURE-VST3.

From 1.0.0-beta.3 the installer is not rebuilt here. Ship the `Ringo-build` artifact of a Ringo CI run whose Windows
`verify` job passed (silent install, installed DLL hash equal to the build, file properties, VST3 host against the
installed path, uninstall) and whose `validator` job passed:

```sh
bash publisher/ringo/build.sh /path/to/Ringo-build /path/to/preview.wav mirror/inbox/r4n.ringo/<version>
```

The script checks the installer and DLL against the hashes reviewed for that run, then writes the manifest with the
product repository and commit as source. Add `notes.md` and `source.json` (`{"repo":"R4N-WAV/R4N-LAUNCHER","tag":"r4n.ringo-v<version>"}`),
update `catalog/presentation/r4n.ringo.json` (releaseId, version, revision, screenshots captured from that build)
and push to the default branch. Only the installer, manifest and audio preview are published; never the Blender file.
The cover comes from running Blender in background mode with Studio/Ringo.blend and publisher/ringo/cover.py.
