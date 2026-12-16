#!/usr/bin/env bash
set -euo pipefail
# Input is the extracted Ringo review package. Never upload the Blender file.
payload=$(realpath "${1:?expected extracted Ringo package}")
out=$(realpath -m "${2:?expected output folder}")
# optional third argument: the version to package (default 1.0.0-beta.1)
cd "$(dirname "$0")"
version=${3:-1.0.0-beta.1}   # a new release of the same reviewed binary: pass its version
mkdir -p "$out"
echo "4df92796f7671ca59d86dc5360471d2071d16a80280d912c62353c6b90e8a774  $payload/Ringo.vst3/Contents/x86_64-win/Ringo.vst3" | sha256sum -c -
exe="$out/Ringo-$version-win-x64-setup.exe"
makensis -V3 -DVERSION="$version" -DPAYLOAD="$payload" -DOUTPUT="$exe" Ringo.nsi
cp "$payload/Comparison.wav" "$out/Ringo-Comparison.wav"
python3 ../kit/r4n_manifest.py make --product-id r4n.ringo --display-name Ringo --version "$version" \
    --category Effect --repo R4N-WAV/R4N-LAUNCHER --commit "$(git rev-parse HEAD)" \
    --description 'Rearrange drum loops into new time signatures with independent metronomes, swing and transient-aware slicing.' \
    --family nsis --uninstall-key '4 Audio Ringo' --installer "$exe" --bundle-name Ringo.vst3 \
    --bundle-dir "$payload/Ringo.vst3" --preview "4/4 to 7/8, then swing and Character=$out/Ringo-Comparison.wav" \
    --out "$out/r4n-manifest.json"
