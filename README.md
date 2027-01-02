<html>
  
<div align="center">
  <img alt="sanCore" src="https://github.com/sanDigitals/sanCore/assets/97965051/bdf8c8b7-7eb2-4901-a5d6-cce7ec90f726" width="200" />
</div>

#

<br/>
<b>sanCore</b> is a lightweight Operating System built on the COSMOS framework made using C#. Designed for simplicity, speed, and modularity, sanCore can run directly on real hardware, with a desktop you use with the mouse and the original command line one click away. It’s an ever-growing system, continually expanding with new features and tools to empower users with full control.<br/>


## Two editions

| | sanCore | sanCore, Linux edition |
| --- | --- | --- |
| Kernel | Our own, made with Cosmos | Linux, with Debian 13 |
| For | Learning and full control of every line | Every day, games and emergencies |
| Games, Blender, Wi-Fi, Bluetooth | No | Yes |
| Change the desktop while it runs | No | Yes, by hand or with the AI on your PC |
| Read more | This page | [Linux edition](docs/LINUX.md) |

Both have the same red desktop. The rest of this page is about the edition on our own kernel.

## Features

Here are a bunch of features that currently reside in sanCore, sanCore is still a simple yet fun system.

- **Desktop:** Icons, windows, a taskbar, a start menu with search, right-click menus and a Recycle Bin. With Settings for the screen, network, colors, apps, time and disks.

- **USB and Device Recognition:** USB keyboards, mice, hubs and storage are recognised, also when plugged in while running. The Devices app lists all hardware sanCore finds and whether it has a driver.

- **Files:** A file manager and notepad for FAT32 disks and USB sticks. Disks open read-only until you press "Allow saving". Press "Finish saving" before pulling a stick out.

- **Internet:** Wired network that sets itself up, and a browser with tables, forms, pictures (PNG and JPEG), favorites and downloads. It does not run JavaScript or keep cookies, so sites that need those do not work.

- **App Store:** Install apps and games with a click, or open a `.sanapp` file from anywhere. Make your own with "Make app file" in My apps. In the terminal: `store`, `install` and `uninstall`. See [apps and the store](docs/APPS.md).

- **Windows Programs:** Runs `.exe` files for the command line, such as 7-Zip, from Files or the terminal. Programs with windows, games, installers and .NET do not work, and it is much slower than Windows. See [Windows programs](docs/WINDOWS.md).

- **Graphics Drivers:** For Intel processors with built-in graphics (2nd to 14th generation Core), AMD Ryzen 7000 and 9000 built-in graphics, VMware and virtio. Every other card, NVIDIA too, shows the picture without its own driver. These come with Cosmos. Settings > System shows which one is in use.

- **Build Your Own Apps:** Write programs in SanScript, the sanCore language, with the Code app: colors, Run and Stop, and errors shown on the line they are on. Programs can open windows, draw, use the mouse and save files. Saved programs show up in My apps. Start with the [language guide](docs/LANGUAGE.md) or one of the examples.

- **Local AI Assistant:** A small language model that runs on your own PC, without the internet. It answers questions, opens apps, reads and writes files and writes SanScript programs. It remembers what you tell it, and asks before it saves or deletes a file. In the Assistant app, or in the terminal with `ai (question)`. See [AI model](#ai-model).

- **Security Tools:** Find the devices on your network, scan ports, ping, look up names, check a site's certificate and encryption, watch your own network traffic (saved captures open in Wireshark) and look inside files. In the Security app, and as commands: `netscan`, `portscan`, `ping`, `dns`, `webcheck`, `packets`, `hash` and `hex`. Only scan systems that are yours or that you have permission to test.

- **Text Mode:** The original command line, from the start menu. Type `gui` to return.

- **Information Display:** Retrieve system details.

- **System Operations:** Perform actions like shutting down and rebooting.

- **Interactive Help:** Access help with `help` for command information.

- **Admin Access:** Elevate privileges using `adminaccess` for administrative functions such as accessing more network systems. Or using the AI System

- **Error Handling:** Receive user friendly error messages.

- **User Friendly Terminal:** Interact with an intuitive text based environment.

- **Bare Metal Hardware Support:** This OS can be booted onto real hardware.

## Roadmap

1. **Desktop and devices (done):** GUI, mouse, USB, device manager, calculator, clock, terminal.
2. **Files and internet (done):** file manager, notepad, saving to disk and USB sticks, wired network and HTTPS.
3. **Build your own apps (done):** the SanScript language and an IDE inside the OS.
4. **Security toolkit (done):** terminal commands and an app to test your own network and systems.
5. **Local AI agent (done):** a small GGUF model on the processor, which remembers what you tell it and can use the OS.
6. **Desktop like you know it (done):** desktop icons, Recycle Bin, Settings, App Store, installable apps, and a browser.
7. **Windows programs (first version done):** simple .exe files for the command line. Programs with windows are a much larger step.
8. **Voice and webcam:** needs drivers that Cosmos does not have yet, so this comes last.

## Building

sanCore uses [Cosmos gen3](https://github.com/CosmosOS/Cosmos), which needs a 64-bit PC.

1. Install the .NET 10 SDK and [Cosmos gen3](https://cosmosos.github.io/articles/user/install.html).
2. Build: `cd sanCore` and then `dotnet publish -c Debug -r linux-x64 -o ../output-x64` (`linux-x64` is correct on Windows too).
3. Boot `output-x64/sanCore.iso` in a virtual machine, or write it to a USB stick and start a PC from it.

The home folder `/ram` lives in memory and is empty after a restart. To keep files, save them on a FAT32 disk or USB stick. NTFS, exFAT and Wi-Fi are not supported.

## AI model

The assistant needs a model file, which is too large to come with sanCore.

1. Download [qwen2.5-1.5b-instruct-q4_0.gguf](https://huggingface.co/Qwen/Qwen2.5-1.5B-Instruct-GGUF) (1.1 GB, Apache 2.0).
2. To let it write better programs and games, also download [qwen2.5-coder-1.5b-instruct-q4_0.gguf](https://huggingface.co/Qwen/Qwen2.5-Coder-1.5B-Instruct-GGUF). sanCore uses it on its own when it writes a program.
3. Copy them to a USB stick with FAT32, plug it in, and open **Assistant**.

The first model needs a PC with 2 GB of memory, and both together 4 GB. With less memory, use [qwen2.5-0.5b-instruct-q8_0.gguf](https://huggingface.co/Qwen/Qwen2.5-0.5B-Instruct-GGUF), which makes more mistakes. Other Qwen2.5, Qwen3, Llama, SmolLM2 and Granite 4 models work too, as Q8_0, Q4_0, Q4_K_M or F16 files.

It uses one processor core, so answers take a while on an older PC. Small models make mistakes: check what matters.

What it learns is a plain text file, `ai/memory.txt`, on the first disk where you allowed saving. You can read it, change it, or delete it.

## Media

The desktop:

![sanCore desktop](docs/desktop.png)

The browser:

![Internet app](docs/browser.png)

The security tools:

![Security app](docs/security.png)

The text mode:

![sancore1](https://github.com/user-attachments/assets/36e5a46e-f4ae-4c1f-b50b-77313371dda0)

https://github.com/user-attachments/assets/05e51350-f1e0-4cfe-ba10-909e10ff0f7c


## Dependencies
- [Cosmos](https://github.com/Cosmos) (Powered by)
