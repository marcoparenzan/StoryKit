# StoryImages — Proposal

**Status: waiting for the owner's approval. No code has been written.**

## What it is

A tool to develop a character set: characters that stay themselves from one picture to the next, with their reference
images and poses. It opens a folder of pictures and works on it. It looks and behaves like StoryPoint, with the same
technology and assistant, in this repository.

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

## Using it

| View | Contents |
|---|---|
| Set | A table of characters and poses: approved, to review, missing. Thumbnails from the real files; filter by character and pose |
| Character | Name, description, rules ("discreet moustache"), reference images with their role (identity, body, clothes, style) |
| Pose | One picture large, beside the references; approve, reject, generate again with a correction |
| Style | Drawing technique, background, size: given to every generation |

- **Open folder** reads characters, poses and checklists from the file names. Nothing has to be converted.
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

## Your folder is safe

- Existing files are never renamed, moved or deleted.
- StoryImages writes in `.storyimages/` (its description of the set, candidates, rejected pictures), and adds a file
  to `poses/…` only when a candidate is approved.
- Replacing an approved picture moves the old one to `.storyimages/replaced/`.
- Pictures and descriptions sent for generation go to the model service; each one is listed before sending.

## Phases

| Phase | Result | Cost |
|---|---|---|
| I1 | Open the folder, table, character sheets, large view, checks, index sheet, in the browser | none |
| I2 | Generation with references: one pilot pose, your approval, then batches and review | paid requests |
| I3 | Desktop application in the Start menu, with the Windows folder dialog | none |
| I4 | StoryPoint takes pictures and references from the set | paid when generating |

## Not included

Sprite sheets, animations and their JSON (the folder has some: they are shown as pictures); drawing or retouching;
training a model.

## To decide

1. Is it right that StoryImages writes in your folder as described above? The alternative is a copy of the folder.
2. Are sprite sheets and their frames needed now?
3. After I1, generation (I2) first, or the desktop application (I3)?
