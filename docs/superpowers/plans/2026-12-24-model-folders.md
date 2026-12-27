# Model folders: plan

**Spec:** `docs/superpowers/specs/2026-12-24-model-folders-design.md`. Test first in each task; one commit at the end.

1. **`EmptyFolders` (Core/Models/ModelFolders.cs):** `Remove(folder)` (one folder: exists, not a standard name, not a link, no entries) and `RemoveUp(folder, root)` (climbs, strictly inside `root`). Never throws.
2. **`TextModels` (same file):** `Folder(modelsDirectory, search)`, `ForRepo(modelsDirectory, repo, search)`, `LooksLikeSearch(names)`. `DownloadButton` takes `Search` and uses it; `RecommendedTab` and `RepoView` pass it.
3. **`TextModelFolders` (Engine):** `Tidy(models, extraFolders)` moves and cleans; `Moved(models, path)` gives the new path of a saved one, or null; `FollowAsync(...)` rewrites the saved ones. Called in `App` after the first-run defaults and before the model services.
4. **Deletes:** `LibraryTab`, `ImageLibrary.DeleteFile`, `VideoLibrary.DeleteOther`, `VideoLoraLibrary.Delete`, `LtxCheckpointLibrary.Delete`, `DownloadManager.RemoveAsync`.
5. **Check:** all tests; the app on a throwaway folder shaped like the owner's.

**Most likely to bite:** a paused download whose folder moved; a projector left behind; two models sharing a folder when one is deleted; a models folder on a drive that is not there; an extra folder inside the models folder.
