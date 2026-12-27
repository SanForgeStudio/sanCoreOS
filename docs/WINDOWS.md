# Windows programs

sanCore can run Windows programs for the command line: `.exe` files that work
with text, for 64 and 32 bit Windows. This is a first version.

## Starting one

Put the program on a FAT32 USB stick. Then either:

- double-click it in **Files**. It opens in a window of its own.
- or use the **Terminal**, where you can give it something to do:

```
cd /usb0p0/tools
7za a photos.7z pictures
```

`run 7za.exe a photos.7z pictures` does the same. Names with spaces go between
quotes. Ctrl+C or closing the window stops a program. Ctrl+Z tells it that there
is no more input.

To let a program save on the stick, press **Allow saving** in Files first.

## What works

Tested inside sanCore:

- 7-Zip 21.07 (`7za.exe`): pack, test and hash files
- ripgrep 14.1 (`rg.exe`): search text in files
- small programs in C and C++, for 32 and 64 bit

Many programs still need something that sanCore does not have. They stop with a
message that says what was missing.

## What does not work

- programs with windows, buttons or graphics, so also games
- installers. Look for a "portable" or "command line" version instead
- programs made with .NET
- programs that use the internet, start other programs or need a driver
- some programs made with recent versions of Visual Studio, when an error
  happens in them that they want to handle themselves
- programs that need more than about 1 GB of memory

## Speed

sanCore reads the instructions of the program one by one instead of giving them
to the processor. That is safe, but tens of times slower than on Windows. It uses
one processor core. The graphics card has nothing to do with it.

## Safety

A program gets its own piece of memory and cannot reach that of sanCore. It can
read all your disks, but it can only change files in the folder it starts in and
the folders below that. It has no access to the network. When **Settings > Apps**
only allows apps from the App Store, `.exe` files do not start either.

To the program your disks have letters: `C:` is the memory disk, and `D:` and
further are the disks and USB sticks.
