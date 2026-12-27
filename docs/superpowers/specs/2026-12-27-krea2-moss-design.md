# M45: Krea 2 and MOSS-Image checkpoints, and editing a picture (approved by the owner 2026-12-27)

**Where it stands (2026-12-27):** steps 1 to 4 are done (step 1 was stopped part way). The editing trial chose fast Qwen-Image-Edit-2511, FLUX.2 klein 4B and Krea 2 with its editing LoRAs; step 5 became 5a and 5b, planned in `docs/PLAN.md`. No pictures are made without the owner’s yes for that session. Results are in `docs/PLAN.md`, "M45".

**Why.** The owner (2026-12-27): "add two new image model types: Moss and Krea2", with their checkpoints and LoRAs. Two Krea 2 files (FP8 and BF16) were supplied: "Curious which works better, but the option to use either should be open to the user." The same day: "I want to add image editing", and with the approval: "for editing you may go beyond just those two LoRAs. Download what you need from hugging face to try editing on other checkpoint models."

The owner's file names and the prompts inside the files' metadata stay out of the repo. Below they are described, not named.

## What was found (2026-12-27; headers and samples read, nothing run)

**The pinned picture engine names both models** (`master-1221-9e2415c`: `docs/models/krea2.md`, `docs/models/moss_image.md`, server recipes `krea2-turbo` and `moss-image-base`). Neither has been run in DOG.ai or on this PC. The trial uses this engine as it is; a fault that is the engine's is reported with a proposal, not built around.

**The files** (`D:\dogai-additionals`, read only):

| File | What its header says |
|---|---|
| Krea 2, BF16, 25.6 GB | The drawing model alone. Metadata: converted from the FP8 file. |
| Krea 2, FP8 all-in-one, 18.6 GB | The drawing model (13.1 GB, scaled FP8), with its text encoder (Qwen3-VL 4B, 5.2 GB) and VAE inside. Saved recipe: 7 steps, guidance 1, Euler, `beta` scheduler. |
| Moss "base", BF16, 10.2 GB | The drawing model alone. Saved recipe: 30 steps, guidance 3, Euler, `simple` scheduler, made from the "flex" model with a speed-up LoRA partly taken back out. |
| Moss "flex", FP8, 5.1 GB | The drawing model alone. FP8 without scales in every tensor, norms and biases too; no `model.diffusion_model.` prefix; one extra tensor (`model_sampling.sigmas`). Its maker's page: 10 to 20 steps, guidance 1 to 2. |
| 3 Krea 2 LoRAs for text to image | Two ordinary, one LoKr. |
| 2 Moss LoRAs | One ordinary (separate `q`, `k`, `v`, where the model has one `qkv`), one LoKr. |
| 2 Krea 2 editing LoRAs, 1.8 GB each | Byte for byte the published "General Edit V2" and "Identity Edit V2" (`conradlocke/krea2-identity-edit`; checksums match). Nothing in their headers says they edit. |

**FP8 against BF16 (Krea 2): the same model.** 10.2 million values sampled from all 256 FP8 tensors: every one is within one BF16 rounding step of the BF16 file's, and the 174 tensors that are BF16 in both files are byte for byte the same. BF16 holds no detail that FP8 lacks, so the pictures should look the same. BF16 is larger than the 24 GB card, so it should be slower. The trial confirms both.

**The two Moss files are described by their maker as two variants** (a quick "flex" and a slower "base"). Their weights are nearly the same: 99.7% of 1.5 million sampled values in the FP8 flex file are exactly the base file's value rounded to FP8. Whether they draw differently enough to need their own settings is for the trial.

**Files both models also need:**

| File | Size | On this PC |
|---|---|---|
| Qwen3-VL 4B text encoder, Q8_0 GGUF (Krea 2) | 4.28 GB | Downloaded 2026-12-27 for the trial (`Qwen/Qwen3-VL-4B-Instruct-GGUF`, Apache 2.0) |
| Its vision part, `mmproj` F16 (Krea 2, editing only) | 0.84 GB | Downloaded, same repository |
| Qwen-Image VAE (Krea 2) | 0.25 GB | Yes, already pinned. Comfy-Org's Krea 2 repository ships this same file; the engine's page names Wan 2.1's. |
| Qwen3.5 9B text encoder, Q8_0 GGUF, and its vision part (Moss) | 9.53 GB and 0.92 GB | Yes, in the scratch folder |
| Qwen3.5 `tokenizer.json` (Moss) | 20 MB | Downloaded (`OpenMOSS-Team/MOSS-Image-Base`, Apache 2.0) |
| FLUX.2 VAE (Moss) | 0.34 GB | Yes, already pinned for FLUX.2 klein |
| Two Moss editing LoRAs | 0.50 and 0.30 GB | Downloaded: `akhaliq/MOSS-Image-Edit-HQ` armV5 (Apache 2.0) and `chinoll/Moss-Image-Edit` (its page names no license for the file, so trial only) |

The owner allowed any download the work requires (2026-12-27). The new files are in `D:\dogai-b-data\m45\models`, each checked against its published SHA-256.

**Editing: what the engine and the LoRAs offer.**

- **Krea 2 and Moss require an editing LoRA.** Neither edits by itself. The picture goes in twice: through the text encoder's vision part, and as a reference beside the new picture.
- **General Edit V2:** plain instructions (remove, recolor, relight, change the season, background, clothes or sign text, add an object, restyle). 8 steps at guidance 1. **Large removals work best on Krea 2 Raw** at 20 steps, which the owner doesn't have.
- **Identity Edit V2:** one picture of a person, and that person in a new scene, pose and outfit; or a scene picture plus a person picture, put together. It ignores removals and recolors.
- **Never both at full strength** (its page: the picture becomes noise).
- **Two ways in the engine.** The ordinary request has a `ref_images` list (its recipe `krea2-turbo-edit`, written for another LoRA maker's format). The engine's scripts, which DOG.ai has used for sound since M40, set each reference's size and place. The engine's newest pages have a script for **version 1.1** of the identity LoRA. **Nothing there names V2**, whose page asks for controls (`ref_boost`, `beside`) the engine's pages do not have. So V2 may work less well here than in ComfyUI, and the trial must show it.
- **Moss:** the engine's pages have a script for each of the two Moss editing LoRAs. The first was trained on Moss SFT; the owner's checkpoints are merges.
- The pinned engine ignores the parts of a Krea 2 LoRA that change norms or modulation (fixed in newer builds). None of the owner's five Krea 2 LoRAs has such parts.

**Other models that edit** (the owner's approval allows them; the pinned engine's pages show each with a reference picture, except Krea 2's version 1.1, which only the newest pages show; none run here for editing):

| Model | Needs an editing LoRA | License | Files |
|---|---|---|---|
| **Qwen-Image-Edit-2511** (Q6_K, 17.9 GB) | No, made for editing | Apache 2.0 | Downloaded with the vision part of its encoder (1.35 GB) and a 4-step speed LoRA (0.85 GB, Apache 2.0). Its encoder and VAE are the ones the owner has for Qwen-Image-2512. |
| **FLUX.2 klein 4B** | No | Apache 2.0 | All in the scratch folder. DOG.ai already offers it for drawing. |
| **FLUX.2 klein 9B** | No | FLUX Non-Commercial | All in the scratch folder. DOG.ai already offers it for drawing. |
| **Qwen Image 2.1** | No | Research or evaluation only | In the scratch folder; the vision part of its encoder (1.16 GB) downloaded. DOG.ai already offers it for drawing. |
| **Krea 2 with Identity Edit 1.1** | Yes | Krea 2 Community License | Downloaded (1.83 GB): the version the engine's newest page names. |
| **Anima with an editing LoRA** | Yes | Apache 2.0 | `bladealternate/anima-reference-edit` (0.37 GB) is gated: its maker lets people in by hand, so the owner would have to ask. The one found for drawn characters. |

In reserve, not downloaded: LongCat Image Edit (6.7 GB, Apache 2.0).

**Licenses.** MOSS-Image: Apache 2.0. Krea 2 Community License (read by an agent 2026-12-27): the owner of a picture is whoever made it (§5.3); commercial use is free under $1 million a year (§2.3); it asks for a "content filter" in a "deployment" (§4.2) and does not say whether private use on one's own PC counts. DOG.ai would not pass on any Krea 2 file. **The two Krea 2 editing LoRAs are free for personal, unpaid use only:** selling the pictures, client work and advertising require a license from their maker. They also forbid sexual or deceptive pictures of real people without consent. DOG.ai says the first beside them.

## Approaches: the checkpoints

- **A. Two new checkpoint families, as Anima is (recommended).** Drop a checkpoint into the checkpoints folder; DOG.ai recognizes it by its header, gives it a settings card, and offers only the LoRAs made for it. Both precisions simply appear as two checkpoints, so either can be picked.
- **B. Two more "Writes words" models, as Qwen-Image-2512 is.** Pinned files only, no LoRAs, no settings card. The owner's own checkpoints and LoRAs could not be used.
- **C. Images › Create only.** Smaller, but no story, chat or portrait pictures.

**Where A cannot copy Anima:**

- Prompts are sentences, not tags.
- LoRA matching is a two-way question today (Anima or not). It becomes one question per family.
- Anima refuses FP8 files. Here FP8 is wanted.
- Moss needs a fourth file (the tokenizer).
- These models probably need most of the card, so a loaded chat model probably has to be set aside. Measured, never assumed.

## Approaches: editing

- **A. An Edit tab in Images, beside Create and Saved pictures (recommended).** Pick a picture, say what to change, **Generate**, compare before and after, **Save**. An **Edit…** button wherever a picture can be animated today brings the picture there. Create stays as it is.
- **B. "Start from a picture…" in Create,** as the Video page has. One place fewer, but most of Create's controls and helpers are for describing a new picture, and an edit needs an instruction, an editing LoRA and few settings.
- **C. Edit… only in a picture's large view.** Smallest, but no room for a second picture or for trying again.

What the Edit tab holds:

```
 Images      Create | Edit | Saved pictures
 ┌─ Before ─────────┐ ┌─ After ──────────┐   What to do
 │                  │ │                  │    (•) Change this picture
 │   your picture   │ │   the new one    │    ( ) Put this person in a new scene
 │                  │ │                  │   Second picture   Choose… (scene)
 └──────────────────┘ └──────────────────┘   Model    …
   Choose a picture…     Save | Try again     LoRA     (Krea 2 and Moss only)
 ┌──────────────────────────────────────┐    Seed     New seed
 │ Make it winter, with snow on the roof│
 └──────────────────────────────────────┘  Generate
```

## Goals

- A Krea 2 or Moss checkpoint dropped into the checkpoints folder is recognized and can be picked, in either precision.
- Each starts from settings that suit its variant, read from its file name and editable: Krea 2 (7 or 8 steps, guidance 1), Moss base (30, guidance 3), Moss flex (about 15, guidance 1, if the trial finds it differs from base). The trial sets the numbers.
- Their LoRAs, LoKr files included, go into the same LoRAs folder and are offered only with their own family.
- The shared files are one pinned download per family. Until they are here, a checkpoint is listed with what is missing.
- Kept pictures can be drawn again the same.
- **Editing:** a picture from a file, Create, Saved pictures, a portrait, a story or a chat can be changed by a plain instruction, or its person put into a new scene. The original never changes; the result is a new picture that can be saved, and edited again.

## Not in M45

- Painting over a part of a picture (masks), extending a picture past its edges, and redrawing a picture at a "strength". Editing is by instruction only.
- Editing inside a story or chat (an edited picture does not replace the one there).
- Editing with SDXL checkpoints. Anima only if its gated LoRA arrives in time for the trial and passes.
- An engine update, INT8 and GGUF checkpoints, recommended checkpoint downloads.

## Defaults (say so to change one)

1. **Where they draw:** everywhere a checkpoint can be picked: Images, story and chat pictures, portraits, the test picture.
2. **Pick automatically** still prefers an SDXL checkpoint. Adding these files changes nothing until one is picked.
3. **The all-in-one file** counts as a checkpoint with its own text encoder and VAE if the engine can read them; otherwise it uses the shared files.
4. **Text encoders** are the makers' standard ones. The Moss checkpoint's maker used an uncensored version; the trial compares only if the standard one causes trouble.
5. **SDXL, Anima and the five word-writing models do not change.** Their requests and start switches stay byte for byte.
6. **The bar.** A family is built only if:
   - each supplied checkpoint of that family loads and draws with no broken picture in 20 (one precision failing does not stop the family; that file is listed with the reason);
   - the same seed gives the same picture twice;
   - a Normal-size picture takes at most 60 seconds once loaded (Moss base may take longer: 30 steps with guidance);
   - each text-to-image LoRA is fully applied and visibly changes the picture;
   - the owner likes the pictures on unnamed side-by-side sheets.
7. **Editing LoRAs are told by the owner, with a guess to start from.** Their headers look like any other Krea 2 LoRA's. DOG.ai guesses from the file name ("edit", "identity") and the LoRA's Settings have **Used for**: drawing, changing a picture, or a person in a new scene. An editing LoRA is not offered in Create.
8. **A saved edit keeps the picture it came from** in DOG.ai's database, or it could not be drawn again. It is encrypted, backed up and deleted with it. Until **Save**, a chosen picture is in memory only.
9. **Size:** the picture's own shape, at the size the trial finds safe; a file's picture is scaled down, never cut, when it changes a picture.
10. **The rule "Images sends no input picture" ends for the Edit tab only.** Create, stories, chats and portraits still send none, and a test holds that.
11. **The bar for editing** (each model or LoRA by itself; one that fails is left out with the reason): of 20 edits of made-up pictures, at least 15 do what was asked and leave the rest recognizably alone; for putting a person in a new scene, at least 15 of 20 show the same person; an edit takes at most 90 seconds once loaded; the same seed gives the same picture; the owner finds them good enough on side-by-side sheets. **At most three ways to edit are built,** the best by count and by the owner's eye, so the Edit tab stays simple. **If editing fails, the checkpoints are still built.**
12. **The trial's pictures** are ones DOG.ai drew, the made-up people of the guide, and the dog photographs the owner allowed for tests. No photograph of a real person is used.

## Steps (one per session)

| # | Step | Delivers | Model / effort |
|---|---|---|---|
| 1 | **Trial: drawing** | No app code. Both models, both precisions, the LoRAs, memory; the verdict. | Opus 5.6, high (tricky engine and memory work; the advisor for the verdict) |
| 2 | **Trial: editing** | No app code. The models made for editing first (Qwen-Image-Edit-2511, FLUX.2 klein 4B and 9B, Qwen Image 2.1), then Krea 2 and Moss with their editing LoRAs; the verdict; steps 3 to 6 in detail. | Opus 5.6, high (six models to compare, and no ready recipe for V2) |
| 3 | **Core, storage and engine** | Both families and their LoRAs recognized; cards; shared files; start switches and requests pinned by tests; memory lines; kept pictures. No screen. | Opus 5.6, high (LoRA matching and memory touch every picture path) |
| 4 | **Screens: drawing** | Get models, Installed, Settings, Create, the picture maker, Looks, the test picture, each looked at in the app at 1,400 and 700 px. | Opus 5.6, medium (follows Anima's screens) |
| 5 | **Editing** | The edit request and its storage (a rebuild of the pictures table), the Edit tab, **Edit…** on every picture, **Used for** on LoRAs, all looked at in the app. | Opus 5.6, high (a new request, a migration and a new screen) |
| 6 | **Finish** | Recorded requests compared with today's build; leak check with source pictures, plain and locked; upgrade check; `CLAUDE.md`; guide changes logged. | Opus 5.6, medium (known recipes) |

If the editing trial finds more work than step 5 can hold, step 5 becomes two.

**What the drawing trial answers** (scratch folder on D:, hard links, the owner's folders read only):

1. **Loading each file:** the all-in-one as one file (`-m`) and with separate encoder and VAE; Moss flex with its unusual layout; whether the engine reads both kinds of FP8.
2. **FP8 against BF16 for Krea 2:** the same seeds side by side, seconds a picture, card and memory use.
3. **Moss's extras:** the tokenizer switch; whether the server applies the layer skipping its page describes or the request must ask for it.
4. **LoRAs:** each one against a copy with zero weights, and the engine's own count of what it applied.
5. **Settings:** steps, guidance and scheduler per variant, by eye; both Moss files at both recipes (15 steps at guidance 1, 30 at guidance 3); `beta` is in the engine's list but not yet in DOG.ai's.
6. **Memory, in the app:** alone, beside a loaded 9B chat model, beside another program on the card, and with less RAM, reading what Windows can still commit.
7. **Sizes and Make larger:** whether the hires fix looks right.
8. **Prompts as DOG.ai builds them:** a described character's looks kept, two characters told apart, words in the picture, ratings (at guidance 1 negative words do nothing).
9. **The Krea 2 license,** read in full.

**What the editing trial answers:**

1. **Does V2 work here at all:** through `ref_images`, and through a script of DOG.ai's own built on the engine's page for version 1.1. If only version 1.1 or 1.2 works, that is reported with their pages' license.
2. **Without the missing controls:** how much is lost without `ref_boost` and `beside`.
3. **Which checkpoint edits best:** the owner's Krea 2 (a merge) against the makers' Turbo, and Raw for large removals. Raw or Turbo FP8 is 13.1 GB each, downloaded only if needed.
4. **Moss:** the two editing LoRAs on the owner's Moss base and flex.
5. **The other models:** the same 20 edits on each, with the same pictures and words; Qwen-Image-Edit-2511 with and without its speed LoRA. All go through the plain request (`ref_images`) first.
6. **Two pictures:** a scene and a person together.
7. **Editing an edit:** how many times before it visibly wears out.
8. **Drawn pictures as well as photographs:** the LoRAs' own examples are mostly photographs, and DOG.ai's pictures are mostly drawn.
9. **Memory and time,** with the vision part loaded too.

## Before step 1

- The model folders work is committed (2026-12-27, all 2,668 tests passing).
- `docs/PLAN.md` has M45's place in the milestone table and points here.
