# Apps and the App Store

## Installing

Open **App Store**, press **Install**, and choose a disk. The app shows up in
the start menu, and on the desktop if you want. Apps on the memory disk are
gone after a restart, so allow saving on a real disk or USB stick first:
**Settings > Privacy and security**.

A `.sanapp` file from somewhere else works too: open it in **Files**, or click
it on a site in **Internet**. sanCore warns you when an app does not come from
the store. You can change that in **Settings > Apps**, which is also the place to
uninstall apps.

In the terminal: `store`, `install Snake`, `install /usb0p0/MyApp.sanapp` and
`uninstall Snake`.

An app is a SanScript program. It can use its own window and the files in its
own folder, and nothing else.

Some Windows `.exe` files work too: see [Windows programs](WINDOWS.md).

## Making an app

Write a program in **Code** and save it. Then select it in **My apps** and press
**Make app file**. That gives a `.sanapp` file that anyone with sanCore can
install.

You can also make one on another PC. A `.sanapp` file is a ZIP file, without
folders in it, of at most 8 MB, with at least these two files:

- `main.san`: the program
- `app.txt`: what sanCore needs to know about it

```
id: yourname.mygame
name: My game
version: 1.0
publisher: Your name
description: One line about the game.
main: main.san
symbol: ★
color: #3a9a4c
```

`id` must stay the same in every version, because sanCore uses it to find the
version to replace. `symbol` is the character on the icon.

## The store

The store is the `store` folder of this repository:

- `apps/`: the source of every app
- `packages/`: the `.sanapp` files
- `catalog.txt`: the list that sanCore reads

After a change in `apps/`, raise `version` in its `app.txt` and run
`python3 tools/make-store.py`. The apps come with sanCore, and sanCore also looks
for newer ones in the `main` branch on GitHub. It only installs a file when its
SHA-256 is the same as the one in the catalog.
