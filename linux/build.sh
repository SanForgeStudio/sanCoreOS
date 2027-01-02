#!/bin/bash
# Copyright 2025 sanCore, SanForge Studio
# Created By: Sander Kerkhoff
#
# Makes sanCore-linux.iso: Debian 13 with the red desktop of sanCore. Run it as root on Debian 13 or Ubuntu 24.04.
#   ./build.sh [work folder]
# A second run uses what the first one made. Delete <work folder>/root to start over, or only its 'engine' for a new AI engine.
set -e
here=$(cd "$(dirname "$0")" && pwd)
work=${1:-$here/../output-linux}
mirror=${MIRROR:-http://deb.debian.org/debian}
security=${SECURITY:-http://security.debian.org/debian-security}
llama=0.3.38
tools=(mmdebstrap debian-archive-keyring squashfs-tools xorriso mtools dosfstools grub-pc-bin grub-common fonts-dejavu-core
       python3-pip cmake ninja-build g++ libvulkan-dev glslc spirv-headers)
mkdir -p "$work"
cd "$work"
step() { echo; echo "== $*"; }

step "Tools"
missing=$(dpkg-query -W -f '${db:Status-Status} ${Package}\n' "${tools[@]}" 2>&1 | grep -v '^installed ' || true)
[ -z "$missing" ] || apt-get install -y "${tools[@]}"

if [ ! -d engine ]; then
    step "The AI engine (llama.cpp), for every kind of processor and for Vulkan"
    export CMAKE_ARGS="-DGGML_NATIVE=OFF -DGGML_BACKEND_DL=ON -DGGML_CPU_ALL_VARIANTS=ON -DGGML_VULKAN=ON -DGGML_OPENMP=OFF \
        -DLLAVA_BUILD=OFF -DMTMD_BUILD=OFF -DLLAMA_BUILD_TOOLS=OFF -DLLAMA_CURL=OFF"
    pip wheel --no-deps --no-binary llama-cpp-python -w wheel "llama-cpp-python==$llama"
    rm -rf unpacked && mkdir unpacked
    python3 -m zipfile -e wheel/llama_cpp_python-*.whl unpacked
    cp unpacked/bin/libggml-*.so unpacked/llama_cpp/lib/
    mkdir engine
    cp -r unpacked/llama_cpp engine/
    cp -r unpacked/llama_cpp_python-*.dist-info engine/
fi

if [ ! -f root/.complete ]; then
    step "Debian with everything in packages.txt"
    rm -rf root
    mmdebstrap --variant=minbase --keyring=/usr/share/keyrings/debian-archive-keyring.gpg --components="main contrib non-free non-free-firmware" \
        --aptopt='Acquire::Retries "5"' --dpkgopt='path-exclude=/usr/share/doc/*' --dpkgopt='path-include=/usr/share/doc/*/copyright' \
        --include="$(grep -v '^#' "$here/packages.txt" | tr -s ' \n' ',' | sed 's/^,//; s/,$//')" \
        trixie root \
        "deb $mirror trixie main contrib non-free non-free-firmware" \
        "deb $mirror trixie-updates main contrib non-free non-free-firmware" \
        "deb $security trixie-security main contrib non-free non-free-firmware"
    # Installing on a PC needs one of these two, which can not be there at the same time
    mkdir -p root/var/cache/sancore-debs
    (cd root/var/cache/sancore-debs && chmod 777 . && for name in grub-pc grub-efi-amd64; do
        file=$(chroot ../../.. apt-cache show "$name" | sed -n 's/^Filename: //p' | head -1)
        curl -fsSLO "$mirror/$file"
    done)
    touch root/.complete
fi

step "sanCore"
# The mirrors of Debian itself, whatever was used to build
cat > root/etc/apt/sources.list <<'END'
deb http://deb.debian.org/debian trixie main contrib non-free non-free-firmware
deb http://deb.debian.org/debian trixie-updates main contrib non-free non-free-firmware
deb http://security.debian.org/debian-security trixie-security main contrib non-free non-free-firmware
END
share=root/usr/share/sancore
rm -rf "$share" root/usr/lib/sancore
install -d "$share" root/usr/lib/sancore root/usr/share/xsessions root/etc/lightdm/lightdm.conf.d root/etc/skel/.config/gtk-3.0
cp -r "$here/shell" "$share/shell"
rm -rf "$share/shell/__pycache__"
install -m 755 "$here"/system/{session.py,install,keep,after-install} root/usr/lib/sancore/
install -m 755 "$here"/system/sancore-* root/usr/bin/
install -m 644 "$here"/apps/* root/usr/share/applications/
install -Dm 644 -t root/usr/share/icons/hicolor/scalable/apps "$here"/icons/*.svg
install -Dm 644 -t root/etc/xdg/xfce4/xfconf/xfce-perchannel-xml "$here"/config/*.xml
install -m 644 "$here/config/gtk.css" root/etc/skel/.config/gtk-3.0/gtk.css
install -m 644 "$here/config/sancore.desktop" root/usr/share/xsessions/
install -m 644 "$here/config/lightdm.conf" root/etc/lightdm/lightdm.conf.d/50-sancore.conf
install -m 644 "$here/config/lightdm-gtk-greeter.conf" root/etc/lightdm/lightdm-gtk-greeter.conf
cp -r "$here/calamares/." root/etc/calamares/
rm -f root/usr/share/applications/calamares*.desktop root/etc/xdg/autostart/calamares-desktop-icon.desktop
chroot root python3 -c '
from gi.repository import GdkPixbuf
picture = GdkPixbuf.Pixbuf.new_from_file_at_size("/usr/share/icons/hicolor/scalable/apps/sancore.svg", 256, 256)
picture.savev("/etc/calamares/branding/sancore/logo.png", "png", [], [])'
cp "$here/theme/make-theme.py" root/tmp/
chroot root python3 /tmp/make-theme.py /usr/share/themes/sanCore /usr/share/sancore/background.png
rm root/tmp/make-theme.py
cp -r engine/* root/usr/lib/python3/dist-packages/
cp -r root/var/cache/sancore-debs "$share/debs"
echo sancore > root/etc/hostname
printf '127.0.0.1\tlocalhost\n127.0.1.1\tsancore\n::1\tlocalhost ip6-localhost ip6-loopback\n' > root/etc/hosts
# These belong to the PC that builds, not to the one that starts
: > root/etc/resolv.conf
: > root/etc/machine-id
rm -f root/var/lib/dbus/machine-id
rm -f root/etc/os-release
sed 's/^PRETTY_NAME=.*/PRETTY_NAME="sanCore 1.0 Linux edition (Debian 13)"/' root/usr/lib/os-release > root/etc/os-release
chroot root gtk-update-icon-cache -qf /usr/share/icons/hicolor
chroot root systemctl -q enable NetworkManager bluetooth lightdm power-profiles-daemon
echo "LANG=en_US.UTF-8" > root/etc/default/locale
sed -i 's/^# *\(en_US\|nl_NL\).UTF-8/\1.UTF-8/' root/etc/locale.gen
chroot root locale-gen > /dev/null

step "What starts from the stick"
rm -rf iso && mkdir -p iso/live iso/boot/grub/i386-pc iso/.disk
echo "sanCore 1.0 Linux edition" > iso/.disk/info
cp "$(ls root/boot/vmlinuz-* | sort -V | tail -1)" iso/live/vmlinuz
cp "$(ls root/boot/initrd.img-* | sort -V | tail -1)" iso/live/initrd.img
mksquashfs root iso/live/filesystem.squashfs -noappend -quiet -comp "${COMPRESSION:-xz}" -b 1M -e .complete -wildcards \
    -e 'var/cache/apt/*.bin' 'var/cache/apt/archives/*.deb' 'var/lib/apt/lists/*_*' 'tmp/*' 'run/*' 'root/.*' 'usr/share/doc/*/changelog*' 'boot/initrd.img-*.bak'
cp "$here/boot/grub.cfg" iso/boot/grub/
cp "$share/background.png" iso/boot/grub/
grub-mkfont -s 18 -o iso/boot/grub/font.pf2 /usr/share/fonts/truetype/dejavu/DejaVuSansMono.ttf
# Old PCs (BIOS)
grub-mkimage -O i386-pc-eltorito -p /boot/grub -o iso/boot/grub/i386-pc/eltorito.img biosdisk iso9660 part_gpt part_msdos
cp /usr/lib/grub/i386-pc/*.{mod,lst} iso/boot/grub/i386-pc/
# New PCs (UEFI), with the files that Microsoft and Debian signed, so it also starts with Secure Boot on
rm -rf efi efi.img && mkdir -p efi/EFI/BOOT efi/EFI/debian
cp root/usr/lib/shim/shimx64.efi.signed efi/EFI/BOOT/BOOTX64.EFI
cp root/usr/lib/shim/mmx64.efi.signed efi/EFI/BOOT/mmx64.efi 2> /dev/null || cp root/usr/lib/shim/mmx64.efi efi/EFI/BOOT/
cp root/usr/lib/grub/x86_64-efi-signed/gcdx64.efi.signed efi/EFI/BOOT/grubx64.efi
cat > efi/EFI/debian/grub.cfg <<'END'
search --file --set=root /.disk/info
set prefix=($root)/boot/grub
configfile $prefix/grub.cfg
END
cp -r efi/EFI iso/
mkdir -p iso/boot/grub/x86_64-efi
cp root/usr/lib/grub/x86_64-efi/*.{mod,lst} iso/boot/grub/x86_64-efi/
truncate -s 12M efi.img
mkfs.fat -n SANCORE-EFI efi.img > /dev/null
mcopy -s -i efi.img efi/EFI ::

step "The ISO"
rm -f sanCore-linux.iso
xorriso -as mkisofs -quiet -r -J -joliet-long -iso-level 3 -V SANCORE -o sanCore-linux.iso \
    --grub2-mbr /usr/lib/grub/i386-pc/boot_hybrid.img --protective-msdos-label -partition_cyl_align off -partition_offset 16 --mbr-force-bootable \
    -append_partition 2 C12A7328-F81F-11D2-BA4B-00A0C93EC93B efi.img -appended_part_as_gpt \
    -c /boot.catalog -b boot/grub/i386-pc/eltorito.img -no-emul-boot -boot-load-size 4 -boot-info-table --grub2-boot-info \
    -eltorito-alt-boot -e --interval:appended_partition_2:all:: -no-emul-boot iso
ls -lh "$work/sanCore-linux.iso"
