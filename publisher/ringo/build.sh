#!/usr/bin/env bash
set -euo pipefail
# Package a Ringo release for mirror/inbox from the product repository's own CI build.
#   bash publisher/ringo/build.sh <Ringo-build artifact dir> <preview.wav> <output dir>
# The artifact (R4N-WAV/TIME-SIGNATURE-VST3, workflow "Build and test Ringo", artifact Ringo-build) holds
# dist/Ringo-<version>-win-x64-setup.exe and build/Ringo.vst3. Ship only an artifact whose Windows verify
# job passed: it installs that setup silently, compares the installed DLL with build/Ringo.vst3, runs the
# VST3 host against the installed path and uninstalls. Never upload the Blender file.
artifact=$(realpath "${1:?expected the Ringo-build artifact folder}")
preview=$(realpath "${2:?expected the preview wav}")
out=$(realpath -m "${3:?expected output folder}")
cd "$(dirname "$0")"
version=1.0.0-beta.3
commit=d9e162d0091b49cad641bc7e82d021e60372dc79          # TIME-SIGNATURE-VST3, CI run 49675831552
exe="$artifact/dist/Ringo-$version-win-x64-setup.exe"
sha256sum -c - <<SUMS
3c0cb88475a9d670d627cca25774b0a7bba860c4100a8cbc9a9e372f67c88dfb  $exe
8ecf954b8dec4da9663b3479e65427be90cd9ea3be135e11cd8fe54ef0fb6b97  $artifact/build/Ringo.vst3
SUMS
mkdir -p "$out"
bundle=$(mktemp -d)/Ringo.vst3
mkdir -p "$bundle/Contents/x86_64-win"
cp "$artifact/build/Ringo.vst3" "$bundle/Contents/x86_64-win/Ringo.vst3"
cp "$exe" "$out/"
cp "$preview" "$out/Ringo-Comparison.wav"
python3 ../kit/r4n_manifest.py make --product-id r4n.ringo --display-name Ringo --version "$version" \
    --category Effect --repo R4N-WAV/TIME-SIGNATURE-VST3 --commit "$commit" \
    --description 'Rearrange drum loops into new time signatures with audible groupings, independent metronomes, swing, transient-aware slicing and Character.' \
    --family nsis --uninstall-key '4 Audio Ringo' --installer "$out/$(basename "$exe")" --bundle-name Ringo.vst3 \
    --bundle-dir "$bundle" --preview "4/4 to 7/8, then swing and Character=$out/Ringo-Comparison.wav" \
    --out "$out/r4n-manifest.json"
