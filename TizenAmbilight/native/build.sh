#!/bin/sh
# Rebuild res/libtzcapturec.so. TV userland is 32-bit ARM EABI5 soft-float (readelf -h of any TV library),
# so the stub must match: a hard-float object is refused by the TV's dynamic linker.
set -eu
cd "$(dirname "$0")"
clang --target=armv7a-linux-gnueabi -mfloat-abi=soft -mthumb -O2 -fPIC -shared -nostdlib \
  -fuse-ld=lld -Wl,--hash-style=both -Wl,-soname,libtzcapturec.so -Wl,--build-id=none \
  -o ../res/libtzcapturec.so tzcapturec_stub.c
# .comment holds the compiler and linker version strings: the only bytes that differed between toolchains.
llvm-objcopy --remove-section=.comment ../res/libtzcapturec.so
readelf -h ../res/libtzcapturec.so | grep -q 'soft-float ABI'
# The committed binary was built with clang and lld 23.1.5. A different hash means a different toolchain
# produced different code or layout: compare with readelf/objdump before committing it.
(cd ../res && sha256sum -c ../native/libtzcapturec.so.sha256)
echo "ok: ../res/libtzcapturec.so"
