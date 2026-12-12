#!/usr/bin/env bash
# Launch an existing QA VM using disposable disk, firmware and TPM copies.
set -euo pipefail
if [ "$#" -ne 4 ]; then
    printf 'Uso: %s <vm-base> <supporto.iso> <cartella-nuova> <sysroot-strumenti>\n' "$0" >&2
    exit 2
fi
base=$(realpath "$1")
media=$(realpath "$2")
target=$3
sysroot=$(realpath "$4")
if [ -e "$target" ]; then
    printf 'La cartella di destinazione esiste già: %s\n' "$target" >&2
    exit 1
fi
for path in "$base/os.qcow2" "$base/uefi.fd" "$base/tpm" "$media" "$sysroot/usr/bin/swtpm"; do
    if [ ! -e "$path" ]; then printf 'Risorsa mancante: %s\n' "$path" >&2; exit 1; fi
done
mkdir -m 700 -p "$target/tpm"
target=$(realpath "$target")
cp "$base/uefi.fd" "$target/uefi.fd"
cp -a "$base/tpm/." "$target/tpm/"
qemu-img create -f qcow2 -F qcow2 -b "$base/os.qcow2" "$target/os.qcow2" >/dev/null
lib="$sysroot/usr/lib/x86_64-linux-gnu"
LD_LIBRARY_PATH="$lib:$lib/swtpm${LD_LIBRARY_PATH:+:$LD_LIBRARY_PATH}" \
    "$sysroot/usr/bin/swtpm" socket --tpm2 --tpmstate "dir=$target/tpm" \
    --ctrl "type=unixio,path=$target/tpm.sock" --pid "file=$target/tpm.pid" --daemon
qemu-system-x86_64 -daemonize -pidfile "$target/qemu.pid" \
    -machine q35,accel=kvm,smm=on -cpu host -smp 4,sockets=1,cores=4,threads=1 -m 6144 \
    -nic none -display none -vnc "unix:$target/vnc.sock" \
    -global driver=cfi.pflash01,property=secure,value=on \
    -drive if=pflash,format=raw,unit=0,readonly=on,file=/usr/share/OVMF/OVMF_CODE_4M.secboot.fd \
    -drive "if=pflash,format=raw,unit=1,file=$target/uefi.fd" \
    -drive "if=none,file=$target/os.qcow2,format=qcow2,id=os" \
    -device ide-hd,drive=os,bus=ide.0,bootindex=1 \
    -drive "if=none,file=$media,media=cdrom,readonly=on,id=media" \
    -device ide-cd,drive=media,bus=ide.1 \
    -device qemu-xhci -device usb-tablet \
    -chardev "socket,id=tpm,path=$target/tpm.sock" \
    -tpmdev emulator,id=t0,chardev=tpm -device tpm-tis,tpmdev=t0 \
    -monitor "unix:$target/monitor.sock,server=on,wait=off" -serial "file:$target/serial.log"
printf 'VM avviata. VNC: %s/vnc.sock; monitor: %s/monitor.sock\n' "$target" "$target"
