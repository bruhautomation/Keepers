# Keepers

A small full-screen photo picker for Windows. Double-click `Keepers.exe`, open a folder, and flip through.
The bar along the bottom always shows what each key does right now. You can click those too.

## How it works

1. Open a folder (**O**, or drop one on the window). **T** changes the order: oldest, newest, best score, name.
2. **Space** selects a photo and moves on. On a selected photo, **Space** unselects it. **→** skips, **X** discards,
   **Backspace** undoes. Selected photos have a green frame.
3. **B** shows photos that look blurry, too dark or blown out. Check them, then **Enter** discards the lot.
4. **Tab** flips between Selected and Not selected. **S**, **N** and **A** go straight to selected, not selected and all.
5. **F** finishes: selected photos move into a `Selected` folder inside the original folder. Everything else, including
   blurry and discarded photos, stays where it was.
6. **E** opens the `Selected` folder, ready to drag into Google Photos.

**F1** lists every shortcut.

## Comparing two photos (C)

The later photo is on the right, the one before it on the left. **→** and **←** turn the page by one photo.
**Space**, **X** and scores act on the right photo; press **↑** (or click) to switch to the left one. If you discard one,
the other stays and meets the next photo. **Z** zooms both to the same spot.

## Changing many at once (G)

In the grid, highlight photos by dragging across them, with **Shift+arrows**, **Shift+click**, **Ctrl+click** or **Ctrl+A**.
Then **Space** selects them all, **U** marks them not selected, **X** discards them and **1–5** scores them. One
**Backspace** undoes the whole batch.

## Good to know

- Nothing moves until you finish. If you quit first, it asks, and it can remember your picks for next time.
- Undo still works after finishing; press **F** again to move the photos back.
- Nothing is ever deleted, overwritten or edited. "Discarded" only hides a photo inside the app.
- Scores, discards and your place are kept in a small hidden file called `.keepers` in the photo folder.
- If a photo has both a RAW and a JPG, only the JPG is shown and moved.
- Opens JPG, HEIC, PNG, WebP, TIFF and most RAW files. Videos are ignored.

## Rebuilding

`build.ps1` uses the compiler that comes with Windows. `build.ps1 -Test` builds the tests in `test`.
