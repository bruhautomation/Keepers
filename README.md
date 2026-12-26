# Keepers

Keepers is a small, fast app for picking the good photos out of a folder, on Windows and Mac.

![Keepers showing one photo with its state, score and exposure on the left, the next photos on the right, and every key along the bottom](docs/keepers.webp)

- **The keys are on screen.** The bar along the bottom always shows what each key does right now, and you can click them too.
- **Compare two at a time.** Near-identical shots sit side by side and turn like pages. Discard one and the other meets the next photo.
- **Blurry photos are found for you.** One key lists the shots that look blurry, too dark or blown out. You decide what goes.
- **Undo goes all the way back**, one step per key press, even for a hundred photos changed at once.
- **Nothing is deleted.** When you finish, the photos you selected move into a `Selected` folder. Every other file stays where it was.

It runs on your computer, with no account, and never goes online.

## Install

Download from the [latest release](https://github.com/bruhautomation/Keepers/releases/latest).

| File | For |
|---|---|
| `Keepers-Setup.exe` | Windows 10 or 11, installed for you alone. No administrator needed. |
| `Keepers-Windows-portable.zip` | Windows, with nothing installed. Unzip it anywhere, a USB stick included, and open `Keepers.exe`. |
| `Keepers-Mac.dmg` | macOS 12 or later, Apple silicon or Intel. Drag Keepers to Applications. |
| `Keepers-Mac.zip` | The same Mac app without the disk image. It runs from any folder. |

The files aren't code-signed, so your computer asks once before opening them:

- **Windows:** select **More info**, then **Run anyway**.
- **Mac:** select **Done**, then open **System Settings › Privacy & Security** and select **Open Anyway** beside Keepers.

## Use

1. Press <kbd>O</kbd> and pick a folder, or drop one on the window.
2. Press <kbd>Space</kbd> to select a photo and move on, <kbd>→</kbd> to skip it, <kbd>X</kbd> to discard it. <kbd>Backspace</kbd> (<kbd>Delete</kbd> on a Mac) undoes.
3. Press <kbd>F</kbd> to finish. The photos you selected move into `Selected`, inside the same folder.

<kbd>F1</kbd> lists every key.

## Documentation

[bruhautomation.com/keepers](https://bruhautomation.com/keepers/) has the [Quick Start](https://bruhautomation.com/keepers/quickstart/), the [User Guide](https://bruhautomation.com/keepers/guide/) and [every shortcut](https://bruhautomation.com/keepers/reference/).

## Build it yourself

Neither version needs anything beyond what the system vendor provides.

- **Windows:** `build.ps1` uses the C# compiler that comes with Windows and writes `Keepers.exe`. `build.ps1 -Test` builds the tests.
- **Mac:** `mac/build.sh` uses Apple's command line tools (`xcode-select --install`) and writes `mac/build/Keepers.app`. `mac/build.sh test` builds the tests.

The tests drive the real window with key presses, on photos that `test/make_photos.py` draws. GitHub runs them for every change.

To release a new version, add it at the top of `CHANGELOG.md`. GitHub then builds, tests, tags and publishes it.

`src` is the Windows app (C#, WPF) and `mac/src` is the Mac app (Swift, AppKit). They share no code, but follow the same design and read each other's `.keepers` files.

[Report a problem](https://github.com/bruhautomation/Keepers/issues/new) if something is wrong or missing.

## Licence

[MIT](LICENSE). The photos in the pictures are [credited here](docs/PHOTOS.md).
