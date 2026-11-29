#!/bin/sh
# Builds static ffmpeg and ffprobe in the Alpine container build.sh starts, of the tarballs it checked (/src), into
# /out/$NAME/ with their licences and what they are (BUILD.txt), owned by $OWNER. build.sh names what it makes:
# $NAME, $RUNTIME, $RELEASE, the source asset $SOURCE and the $REPOSITORY that publishes them.
# Each library is static, and so is musl, so they run on any Linux of their architecture.
set -eu

# x264's and libvpx's configure are bash scripts, libvpx's needs GNU diff, and it turns its arm assembly into gas
# with perl.
apk add --no-cache bash diffutils perl build-base nasm meson ninja pkgconf linux-headers

PREFIX=/build/prefix
export PKG_CONFIG_PATH="$PREFIX/lib/pkgconfig"
JOBS="$(nproc)"
mkdir -p /build
cd /build
for TARBALL in /src/*; do tar -xf "$TARBALL"; done

# The musl linked in is the image's; its tarball is its source and licence, so they must be of one version.
MUSL="$(apk list --installed musl | sed -n 's/^musl-\([0-9.]*\)-r.*/\1/p')"
if [ ! -d "/build/musl-$MUSL" ]; then
    echo "The image links musl $MUSL, but sources.txt has the tarball of $(ls -d /build/musl-*)." >&2
    exit 1
fi

# For png, of which the storyboard is made.
cd /build/zlib-*
./configure --prefix="$PREFIX" --static
make -j"$JOBS" install

cd /build/x264-*
./configure --prefix="$PREFIX" --enable-static --enable-pic --disable-cli --disable-opencl
make -j"$JOBS" install

cd /build/libwebp-*
./configure --prefix="$PREFIX" --enable-static --disable-shared --disable-gif --disable-jpeg --disable-png --disable-tiff --disable-wic
make -j"$JOBS" install

cd /build/dav1d-*
meson setup build --prefix="$PREFIX" --libdir=lib --buildtype=release --default-library=static -Denable_tools=false -Denable_tests=false
ninja -C build install

# Its VP9 encoder alone, for the tests: the browser test's Chromium plays no H.264.
cd /build/libvpx-*
./configure --prefix="$PREFIX" --enable-static --disable-shared --enable-pic --disable-examples --disable-tools --disable-docs --disable-unit-tests --disable-vp8 --disable-vp9-decoder
make -j"$JOBS" install

# Of what ffmpeg has of its own, every decoder, demuxer, parser and bitstream filter, as the plugin reads whatever
# video is stored, with dav1d, as ffmpeg's own AV1 decoder decodes only with a GPU. Of everything else, only what the
# plugin and its tests use, and wrapped_avframe and pcm_s16le, without which -f null, how a video is checked by hand,
# does not run.
cd /build/ffmpeg-*
./configure \
    --prefix="$PREFIX" \
    --pkg-config-flags=--static \
    --extra-cflags="-I$PREFIX/include" \
    --extra-ldflags="-L$PREFIX/lib" \
    --extra-ldexeflags=-static \
    --enable-gpl \
    --disable-everything \
    --disable-autodetect \
    --disable-doc \
    --disable-debug \
    --disable-ffplay \
    --enable-libx264 \
    --enable-libwebp \
    --enable-libdav1d \
    --enable-libvpx \
    --enable-zlib \
    --enable-decoders \
    --enable-demuxers \
    --enable-parsers \
    --enable-bsfs \
    --enable-encoder=libx264,libwebp,aac,png,rawvideo,libvpx_vp9,wrapped_avframe,pcm_s16le \
    --enable-muxer=mp4,ipod,matroska,webm,image2,rawvideo,null \
    --enable-protocol=http,tcp,file,pipe \
    --enable-indev=lavfi \
    --enable-filter=scale,setsar,tile,format,null,anull,aresample,aformat,transpose,hflip,vflip,rotate,crop,testsrc2,sine,color,drawbox,noise
make -j"$JOBS"
strip ffmpeg ffprobe

OUT="/out/$NAME"
mkdir -p "$OUT"
cp ffmpeg ffprobe "$OUT/"
{
    cat COPYING.GPLv2
    printf '\n\nlibwebp, which it is built with:\n\n'
    cat /build/libwebp-*/COPYING
    printf '\n'
    cat /build/libwebp-*/PATENTS
    printf '\n\ndav1d, which it is built with:\n\n'
    cat /build/dav1d-*/COPYING
    printf '\n\nzlib, which it is built with:\n\n'
    cat /build/zlib-*/LICENSE
    printf '\n\nlibvpx, which it is built with:\n\n'
    cat /build/libvpx-*/LICENSE
    printf '\n'
    cat /build/libvpx-*/PATENTS
    printf '\n\nmusl, which it is built with:\n\n'
    cat "/build/musl-$MUSL/COPYRIGHT"
} > "$OUT/LICENSE.txt"
{
    echo "ffmpeg and ffprobe ${PWD##*/ffmpeg-}, static, for $RUNTIME: $RELEASE of plugins/video/ffmpeg in $REPOSITORY,"
    echo "under the GPL version 2 or later (LICENSE.txt)."
    echo
    echo "Their source, with the scripts that built them: $SOURCE, an asset of the release $RELEASE of"
    echo "$REPOSITORY and of each of its releases that ships the video plugin."
    echo
    echo "Built of these, each the tarball at its URL with its SHA-256:"
    grep -v '^#' /scripts/sources.txt
    echo
    echo "Configured with:"
    ./ffmpeg -hide_banner -buildconf | sed -n 's/^ *--/--/p'
} > "$OUT/BUILD.txt"
chown -R "$OWNER" "$OUT"
