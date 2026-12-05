# StoryImages — Redesign: pictures to tell a story

**Status: proposed on 2026-12-05 from the owner's description. Nothing here is built.** It replaces the scope of
[PROPOSAL.md](PROPOSAL.md), including its exclusion of sprite sheets. The application stays; its model changes.

## Who it is for

Someone who **cannot draw** and needs pictures for a story that **keep the same style** and the same characters,
from the first to the last.

Two ways of working, always together:

| Way | Meaning |
|---|---|
| Words | Describe a style, a character, an object, a background or a pose, and have it made |
| Pictures | Upload what exists: style examples, a photo, a character, a sheet of poses, a finished picture |

Everything below accepts words, pictures, or both. An uploaded picture can be used as it is, without generating.

## Is it possible?

Yes. The parts differ in how far they can be trusted.

| Part | Verdict |
|---|---|
| Styles, subjects, poses, references, folders, lists | Certain: ordinary program work |
| Sprite sheets, resizing, ZIP, index files | Certain: done on the computer, no model, no cost |
| Pictures from words and reference pictures | Works with the deployed model |
| Same character and style across many pictures | **Close, not exact.** Needs references every time and a person who looks |
| Reproducing a pose from a picture | Likely good for the gesture, not precise on angles and proportions |
| Smooth animation (walk cycles) | **The weakest**: size and details change between frames |
| Transparent background | To be verified; a fallback is described below |

### What the first real pictures showed

Made by the owner on 2026-11-30 with `gpt-image-2.5-flare`:

- A sheet of 14 poses, made with reference pictures, kept one character recognisably the same in all of them.
- Eight frames of a walk, made **without any reference picture**, changed clothes, proportions and drawing style from
  one frame to another. Words alone do not hold a character.
- The figures on the sheet were not on a regular grid (5, 5 and 4 in a row), so cutting a sheet cannot assume one.
- About 10 to 20 seconds passed between one walk frame and the next.
- The chat could not see a picture attached in an earlier message, and asked for it again and again. This was a defect of
  StoryImages, corrected on 2026-12-05.

## The model

```text
library/
├─ styles/<style>/          reusable in every project
└─ <project>/               one story
   ├─ settings              style used, picture size, format
   ├─ subjects/<subject>/   a character, an object or a background: description, references, pictures
   ├─ poses/                pose catalog of the project, usable by every subject
   └─ export/               sprites, sheets, ZIP
```

Today a set is one subject. It becomes a **subject inside a project**.

| Element | Made of |
|---|---|
| **Style** | Name; traits; free description; rules; reference pictures |
| **Subject** | Kind (character, object, background); name; description; guided fields; rules; reference pictures |
| **Pose** | Name; description; optional pose picture |
| **Picture** | Subject, pose, file, state; what was sent; the picture it was refined from; whether it is a reference |
| **Reference** | A picture, its role (identity, body, clothes, style, pose), on or off |

### Styles

A style is chosen from, and saved to, a list. It is composed of traits picked from lists, each with free text:

| Trait | Examples |
|---|---|
| Line | clean and even · thick outline · sketch · none |
| Colour | black and white · grey tones · flat colour · shaded |
| Proportions | realistic · cartoon · large head |
| Expression | restrained · lively |
| Detail | essential · rich |
| Background | white · simple · full scene |

**Style test:** one fixed scene made in a style, to compare styles before using one.

Names of artists and strips (for example Dilbert, or Giorgio Cavazzano's Disney work) are better turned into traits:
the service may refuse a name, and pictures that imitate a living artist or a published character raise rights
questions, above all if published. A style reference can also leak its characters into the result. Suggested: find
the style with examples, then approve **your own** pictures made in it and use those as style references.

### Subjects

- Created from words, from an uploaded picture, or **extracted from a picture**: choose the figure, then the model
  proposes a description for you to correct.
- Guided fields depend on the kind. Character: age, build, face, hair, signs, clothes, accessories. Object: shape,
  material, colours, size beside a character. Background: place, time, light, view, free space for characters.
- A first **model sheet** (front, side, back, a few expressions) is made and approved before the poses.
- A background has views instead of poses.

### Poses

A pose can be:

- written: a name and a description;
- a picture: one figure used only for its pose;
- **imported from a sheet**: the program finds the figures, you correct the boxes and names, the model may propose
  names and descriptions;
- imported from a text file, one pose per line or per heading (`name: description`).

One catalog serves every subject: "all poses" for a new character is one choice.

## Making a picture

What is sent, shown before sending: style (traits, rules, references) + subject (description, rules, references) +
pose (description, picture) + the size.

- **References go by default.** Making a character with no reference warns first (it does today).
- **Refine:** from any picture, say what to change. The picture goes as reference with the correction; the result is a
  new version, and earlier ones stay.
- **Becomes a reference / stops being one:** a switch on every picture, so the style converges. One master reference
  stays fixed, or small changes add up and the character drifts.
- **Batch:** all missing poses of a subject, or of several. The count is shown first; pictures are made one at a time;
  stop and resume; approved poses are skipped; a limit per batch.
- Nothing is spent without a button. The price of a picture is not known to the program: check it in Azure.

### Size and format

Default 1024 × 1024 PNG, set for the project and changeable for a pose (a background is usually wider). The model
draws square, 3:2 or 2:3; other sizes are fitted without stretching. JPEG can be chosen at export.

## Export: sprites and sheets

No model is used. The originals are never changed.

| Setting | Default |
|---|---|
| Grid | 8 × 8 (64 poses) |
| Sheet size | 4096 × 4096, so cells of 512 |
| Space inside a cell | 16 pixels on each side |
| Background | transparent if available, else white |
| Alignment | figures centred, feet on one line, one scale for the whole subject |

- Scale and position can be corrected for one pose: a crouching figure must not be enlarged to fill its cell.
- More poses than cells give more sheets.
- Output: `export/<date>/` with one PNG per pose, the sheets, a JSON file giving the name and rectangle of every
  sprite, and a ZIP of it all. One command exports every subject of the project.
- **Transparency:** first ask the model for it, if the deployed one accepts (not tried). Otherwise remove the white
  from the edges inwards: good with a closed outline, but it leaves white between arm and body and can eat white
  clothes. A plain coloured background chosen for removal is the second fallback.

## The lesson

Asked by the owner on 2026-12-05: at the end, a short lesson on **how to talk to a generative AI** to get these
pictures and sprites, as a notebook run in JupyterSharp, with RalfAI prompts.

| Step | What it shows |
|---|---|
| 1 | A character from words alone, twice: it changes |
| 2 | The same with reference pictures: it holds |
| 3 | What a prompt is made of: style, subject, pose, framing, background, what to avoid |
| 4 | Style as traits; one scene in two styles |
| 5 | Poses: words, pose picture, both |
| 6 | Refining: say what to change and what to keep |
| 7 | Choosing a master reference; why chains of corrections drift |
| 8 | From approved pictures to a sprite sheet (no model) |
| 9 | Limits, cost, rights |

- Prompts shown are those that were really used, with their results, the failed ones too.
- Results are saved with the notebook, so it can be read without paying; running a cell that generates is a choice.
- Characters and pictures in it must be ones the owner may publish. No key or private path in the notebook.
- **Obstacle:** JupyterSharp cannot load the Ralf kernel today (the plugin is still built for the old JupyterNet; suite
  open point S4). It must be migrated first, in the RalfAI repository, or the lesson starts with C# cells and the Ralf
  prompts written as text. RalfAI has an image notebook, `src/notebooks/ralf-images.ipynb`, to look at first.

## Desktop application

Asked by the owner on 2026-12-05: StoryImages also as a **Blazor Hybrid** application (.NET MAUI), as StoryPoint is.

- `StoryImages.Desktop` hosts the same `StoryImages.UI`; the browser version stays.
- Windows dialogs for folders and files, drop of pictures, title bar, Start menu entry, install script.
- What StoryPoint.Desktop already does for this moves to a shared `StoryKit` desktop library, used by both.
- Like StoryPoint.Desktop it targets `net11.0-windows10.0.19041.0` and stays outside the solution file.

Placed after R2, when the new model and its folders are settled and before the screens that gain most from real
dialogs. It can be moved earlier.

## Moving from today

The sets made so far are trials and need not be kept (the owner, 2026-12-05): **no conversion**. The new application
uses folder format version 2 and does not read version 1. Nothing is deleted by the program.

## Phases

Each ends with something to try.

| Phase | Result | Paid requests to try it |
|---|---|---|
| R0 | **Done 2026-12-05:** the chat sees the references and earlier attachments (the warning for no reference existed already) | a few |
| R1 | Export: sprites, sheets, JSON, ZIP, from the approved pictures of today | none |
| R2 | Projects and subjects (character, object, background), new folder format | none |
| D | Desktop application in the Start menu (see below) | none |
| R3 | Style library with traits, style references, style test | some |
| R4 | Pose catalog; import from a sheet or a file; batch | many: one per pose |
| R5 | Refine, versions, promote and remove references | some |
| R6 | The lesson, as a JupyterSharp notebook | some |

R1 comes early because it needs no model and gives a usable result at once.

Not included: drawing or retouching by hand, training a model, video, putting pictures on pages (StoryPoint does
that).

## To confirm

| Question | Assumed |
|---|---|
| Is a project one story with several subjects? | Yes |
| Are styles shared by all projects? | Yes; a project takes a copy, so a later change does not alter finished work |
| "Forms to guide a character": fields to fill, or sketched shapes? | Fields; a sketch can always be added as a reference |
| Are walk cycles and other animations needed soon? | No: story poses first |
| Order of the phases | As above |
