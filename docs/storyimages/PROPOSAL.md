# StoryImages — Proposal

**A [redesign](DESIGN.md) with a wider scope was proposed on 2026-12-05.**

**Status: built on 2026-12-01 after the owner described it further (chat, attachments, sizes, similar characters, a
folder of image sets).** What is built differs: each set is one subject, in its own folder with `set.yaml`; the chat
is the main way to ask for pictures. See [FORMAT.md](FORMAT.md) and [ROADMAP.md](ROADMAP.md).

## What it is

A tool to develop a character set: characters that stay themselves from one picture to the next, with their reference
images and poses. New pictures are made **in a folder of their own**, starting from the references of an earlier
result. It looks and behaves like StoryPoint, with the same technology and assistant, in this repository.

Asked by the owner on 2026-11-30, with `D:\Dev\MarcoParenzan\MarcoParenzanComicsStyleContext\poses` as the model.

## The folder as it is today

Read only, on 2026-11-30:

- `poses/<character>/v5/<character>-<pose>.png`, a `POSES.md` checklist per character, `poses/POSE-CATALOG.md` with
  the production rules and a table of characters and poses. Pose sheets and other references at the root.
- 18 character folders; the catalog lists 10. 88 PNG files under `poses`, 65 of them poses of Marco.
- `marco1.png`, named as the identity reference of Marco, **is not in the folder**.
- The folder is not under version control: what is overwritten or deleted is lost.
- Its history (`CRONOLOGIA-RICHIESTE-E-EVOLUZIONE-RALFAI.md`) shows what made the set work: sending reference images
  to the generator (identity, and an approved pose for the body), one approved pilot, then batches, each picture
  looked at.

## Two folders

| Folder | Role |
|---|---|
| **Source** (the earlier result, or its copy) | Only read: characters, reference pictures, pose names |
| **Set** (another folder, chosen by the owner) | Everything new: descriptions, copies of the chosen references, candidates, approved pictures |

**New set from a folder** reads the source, lists its characters and poses, and copies into the set the reference
pictures chosen (by default the neutral pose of each character). The set then lives on its own: the source can be
moved or removed. More characters and references can be added later, from any folder. A new set can also start empty.

```text
my-set/
├─ set.yaml                      style, characters, rules, poses, which picture was approved
├─ references/<character>/       copied reference pictures
├─ poses/<character>/<character>-<pose>.png      approved pictures, named as in the source
└─ .storyimages/                 candidates, rejected and replaced pictures
```

## Using it

| View | Contents |
|---|---|
| Set | A table of characters and poses: approved, to review, missing. Thumbnails from the real files; filter by character and pose |
| Character | Name, description, rules ("discreet moustache"), reference images with their role (identity, body, clothes, style) |
| Pose | One picture large, beside the references; approve, reject, generate again with a correction |
| Style | Drawing technique, background, size: given to every generation |

- **New set from a folder** reads characters, poses and checklists from the file names. Nothing has to be converted.
- **Index sheet**: one picture, or a PDF, composed from the real files. No AI redraws them.
- **Checks without AI**: size, white background, drawing that touches the edges (a cut hand or object).
- The table can be written out as the Markdown catalog.

## Generating

1. Choose cells of the table (or one pose, new for a character).
2. For each, see what will be sent: the references, the description of the pose (words, or a piece cut from a pose
   sheet), the style and rules.
3. **Generate** says how many requests are made. Nothing is spent without that button.
4. Results are **candidates**: compare them with the references; approving one makes it the file of the pose.

The assistant helps to describe characters and poses and to turn a correction into a rule. It never generates by
itself.

**To be verified first, with paid requests:** that the deployed image model (`gpt-image-2.5-flare` in your history)
accepts one or more reference images through the service, and what a picture costs. The history says it did, through
another program; StoryPoint today sends text only. Reference images make identity much closer, not exact.

## Files are safe

- Nothing is ever written in the source folder.
- In the set, a file appears under `poses/` only when a candidate is approved.
- Replacing an approved picture moves the old one to `.storyimages/replaced/`; nothing is deleted.
- Pictures and descriptions sent for generation go to the model service; each one is listed before sending.

## Phases

| Phase | Result | Cost |
|---|---|---|
| I1 | New set from a folder, table, character sheets, large view, checks, index sheet, in the browser | none |
| I2 | Generation with references: one pilot pose, your approval, then batches and review | paid requests |
| I3 | Desktop application in the Start menu, with the Windows folder dialog | none |
| I4 | StoryPoint takes pictures and references from the set | paid when generating |

## Not included

Sprite sheets, animations and their JSON (the folder has some: they are shown as pictures); drawing or retouching;
training a model.

## To decide

Answered on 2026-11-30: the existing folder is a result; **new pictures are generated in another folder**.

Assumed unless said otherwise: generation (I2) comes right after I1; sprite sheets stay excluded.
