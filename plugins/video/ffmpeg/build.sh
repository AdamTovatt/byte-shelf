#!/usr/bin/env bash
# The video plugin's ffmpeg and ffprobe, built of the tarballs in sources.txt, each checked against its SHA-256:
#
#   build.sh binaries <build> <out>   ffmpeg-<build>-<runtime>.tar.xz of this machine's runtime, built in the pinned
#                                     Alpine image (inside.sh), so it needs Docker
#   build.sh source <build> <out>     ffmpeg-<build>-source.tar.xz: the tarballs and these scripts, their source
#
# The tarballs are kept in <out>/sources, so a second run downloads none; only those sources.txt lists are built of
# or gathered. ffmpeg.yml runs both as the tag ffmpeg-<build> is pushed, and publishes what they make as that release.
set -euo pipefail

if [[ $# -ne 3 || ( "$1" != binaries && "$1" != source ) ]]; then
    echo "Usage: build.sh binaries|source <build> <out>" >&2
    exit 2
fi
COMMAND="$1"
BUILD="$2"
HERE="$(cd "$(dirname "$0")" && pwd)"
mkdir -p "$3"
OUT="$(cd "$3" && pwd)"
# Alpine 3.22, by the digest of its index of every architecture, so both builds are of one image.
IMAGE="alpine@sha256:49340b346798875b5592e5d420241f2f9cfba5f47e62ebb1446a1b34734e898f"
REPOSITORY="https://github.com/AdamTovatt/byte-shelf"
RELEASE="ffmpeg-$BUILD"
SOURCE="$RELEASE-source"

STAGE="$(mktemp -d)"
trap 'rm -rf "$STAGE"' EXIT
CACHE="$OUT/sources"
mkdir -p "$CACHE" "$STAGE/tarballs"
while read -r NAME URL SHA256; do
    [[ -z "$NAME" || "$NAME" == \#* ]] && continue
    FILE="$CACHE/$(basename "$URL")"
    if [[ ! -f "$FILE" ]]; then
        curl -fsSL --retry 3 -o "$FILE.part" "$URL"
        mv "$FILE.part" "$FILE"
    fi
    if ! echo "$SHA256  $FILE" | sha256sum --check --quiet --status; then
        echo "$NAME, from $URL, has the SHA-256 $(sha256sum "$FILE" | cut -d' ' -f1), not the pinned $SHA256. It was removed." >&2
        rm -f "$FILE"
        exit 1
    fi
    cp "$FILE" "$STAGE/tarballs/"
done < "$HERE/sources.txt"

if [[ "$COMMAND" == binaries ]]; then
    case "$(uname -m)" in
        x86_64) RUNTIME=linux-x64 ;;
        aarch64) RUNTIME=linux-arm64 ;;
        *) echo "No ffmpeg is built for $(uname -m)." >&2; exit 1 ;;
    esac
    NAME="$RELEASE-$RUNTIME"
    mkdir "$STAGE/out"
    docker run --rm \
        -v "$STAGE/tarballs:/src:ro" -v "$HERE:/scripts:ro" -v "$STAGE/out:/out" \
        -e NAME="$NAME" -e RUNTIME="$RUNTIME" -e RELEASE="$RELEASE" -e SOURCE="$SOURCE.tar.xz" -e REPOSITORY="$REPOSITORY" \
        -e OWNER="$(id -u):$(id -g)" \
        "$IMAGE" sh /scripts/inside.sh
    tar -C "$STAGE/out" -cJf "$OUT/$NAME.tar.xz" "$NAME"
else
    mkdir -p "$STAGE/$SOURCE/build"
    cp "$STAGE/tarballs"/* "$STAGE/$SOURCE/"
    cp "$HERE/build.sh" "$HERE/inside.sh" "$HERE/sources.txt" "$STAGE/$SOURCE/build/"
    tar -C "$STAGE" -cJf "$OUT/$SOURCE.tar.xz" "$SOURCE"
fi
