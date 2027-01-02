# sanCore, Linux edition

The same red sanCore, on the open Linux kernel. Because Linux has drivers for nearly every PC, this edition runs Steam games, Blender, Wi-Fi, Bluetooth, webcams and Vulkan, which the sanCore kernel can not. The edition on the sanCore kernel (folder `sanCore`) stays as it is.

It is built on Debian 13, which is made by volunteers and not by a company.

![Task Manager in the Linux edition](linux.png)

## Start it

1. Write `sanCore-linux.iso` to a USB stick of 8 GB or more, for example with [balenaEtcher](https://etcher.balena.io) or `dd`. This erases the stick.
2. Start the PC from the stick (often F12, F11 or Esc right after turning it on). Nothing on the PC changes.
3. To remember files, apps and changes on the stick: **Emergency > Keep my files on this stick**, and restart.
4. To put it on the PC: **Install sanCore** on the desktop. That can erase the disk you choose, so make a copy of your files first.

Without step 3 or 4 everything is gone after a restart. The user is `sancore` and the password is `live`.

## Change it while it runs

Every part of the desktop is a file in `~/sanCore`: the taskbar, the start menu, the wallpaper, the apps, and the window you change them in. Open **Change sanCore**, or use any editor.

- Save a file, and only the parts that use it start again. Your other windows stay open.
- A change that does not work is put back by itself. What you wrote is kept in `~/sanCore/broken`.
- Every change that works is in the history, so you can always go back.
- **Ask AI** lets the AI on your PC write the change. You see what it wants to change before it does anything.

This is about the desktop and its apps. The Linux kernel and the base system are changed with updates, and the kernel needs a restart.

## The AI on your PC

Open **Assistant** and choose a model. It is downloaded once from Hugging Face, and works without the internet after that.

| Model | Size | Memory of the PC | For |
| --- | --- | --- | --- |
| Qwen2.5 1.5B | 1.1 GB | 4 GB | Chat |
| Qwen2.5 Coder 7B | 4.7 GB | 10 GB | Chat and changing sanCore |

Any other `.gguf` file in the folder `Models` works too. A graphics card is used through Vulkan when it has the memory. Without one, a change in a large file takes minutes.

## Games

**App Store > Steam** installs Steam. Games for Windows run through Proton, which translates DirectX 9 to 12 into Vulkan. In Steam: Settings > Compatibility > Enable Steam Play for all titles.

- Most games work. [ProtonDB](https://www.protondb.com) says how well for each game.
- Some online games with anti-cheat refuse Linux. sanCore can not change that, and does not try to get around it.
- AMD and Intel graphics work right away. NVIDIA needs **App Store > NVIDIA driver**, on an installed sanCore.

## Surveillance

Shows webcams near a place that their owners put online for everyone, from OpenStreetMap, and your own cameras (`rtsp://` or `http://`). Links that are only a number, which are nearly always devices that somebody forgot to protect, are left out. Security cameras can be shown as a place on the map, never their picture.

Searching sends the name of the place to OpenStreetMap. For more webcams, add a free key of Windy.

## Emergency

Works without the internet: messages between sanCore PCs on the same network or hotspot, a hotspot, a lamp and SOS light, battery saver, your own emergency information, getting lost files back and repairing disks. The offline library and the radio are in the App Store, so install them before you need them.

Messages are not encrypted: everyone on the same network can read them.

## Shortcuts

| Keys | |
| --- | --- |
| Windows key | Start menu |
| Ctrl+Shift+Esc | Task Manager |
| Windows+C | Change sanCore |
| Windows+E | Files |
| Windows+Arrows | Window to half of the screen, large, or away |
| Windows+Shift+S | Picture of a part of the screen |

## Build it

On Debian 13 or Ubuntu 24.04, with 25 GB free: `sudo linux/build.sh`. The ISO is in `output-linux`.

| Folder | |
| --- | --- |
| `shell` | The desktop and its apps, what ends up in `~/sanCore` |
| `system` | What starts and protects the desktop, and what needs to be administrator |
| `theme`, `icons`, `config` | The look of windows and other apps, and shortcuts |
| `calamares` | The installer |
| `packages.txt` | Everything that is installed from Debian |
