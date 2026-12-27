# Model folders: text models grouped, no empty folders left

Approved by the owner 2026-12-24 ("Use your suggested layout").

**Why:** text models lay loose at the top of the models folder beside `image`, `video` and `voice`, and deleting one left its folder behind (17 empty ones on the owner's PC).

## Layout

```
Models
  text\chat\<repository>\...      text\search\<repository>\...
  image\...   video\...   voice\...      (as before)
```

A loose search or chat file goes straight into `text\search` or `text\chat`.

## Rules

- **New downloads** go to `text\chat\<repository>` or, for a document search model (its use case, header or name), `text\search\<repository>`.
- **The first start** (while `<models>\text` is not there) moves what is at the top of the models folder:
  - a folder with a text model, or an unfinished one (`.gguf.part`), directly in it and no `.gguf` deeper, by renaming it whole;
  - a loose text model with all its parts, and the projectors beside it.
  - Never moved: `image`, `video`, `voice`, links, folders starting with a dot, a folder that is, holds or lies in an extra folder, a name already taken in the new place. What cannot be moved stays and still works.
  - Then folders at the top with no file at any depth go, and an empty folder of a picture model kind.
- **Saved paths follow the files, at every start:** a path under the models folder that is gone, while the same path under `text\chat` or `text\search` exists, is rewritten (default models, last model, assistants, downloads, model records). Worked out from the disk, not from a list of moves, so a start cut short and a backup from before are put right too.
- **Deleting** a model, or taking an unfinished download off the list, removes its folder when nothing is left in it. Standard folders stay. Extra folders are never touched.
- **Test runs:** with `DOGAI_DATA_DIR` set and `DOGAI_MODELS_DIR` not set nothing is moved: such a run takes the owner's real models folder.

## Approaches

1. `text\chat` and `text\search` (chosen): matches how `image` splits checkpoints and LoRAs.
2. One `text` folder: simpler, says less.
3. New folders for new downloads only: leaves the owner's folder mixed.

## Not in this

Screens and their words, the voice folder, moving files inside `image` or `video`, extra folders.
