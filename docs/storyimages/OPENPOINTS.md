# StoryImages — Open points

## Known limits

- Browser only; folders are chosen by writing their path.
- The pictures of the source are not copied as approved poses: the poses start as missing.
- No undo; rejected and replaced pictures can be taken back one at a time.
- Pictures cannot be renamed, and a pose with pictures cannot be removed from the list.
- Sizes larger than what the model draws are enlarged, without added detail. Transparent backgrounds are not asked.
- No cost or token count is shown for pictures; no spending limit.
- The checks look only at the corners and the border pixels.
- Sprite sheets and animations are not handled.
- Chat answers are plain text; the chat sends the latest 20 messages, with the latest 6 attached files and the
  reference pictures of the set each time (more is sent to the model, which costs more).

## Not tested

- The real image service was used by the owner on 2026-11-30 (see [DESIGN.md](DESIGN.md)); not checked: cost, limits,
  transparent backgrounds, pictures that are not square.
- The owner's folder: reading it was designed on its structure, and tests use a copy of that shape.
- Browsers other than Edge; narrow windows; large libraries.
- Items made from a folder of pictures and the index sheet were removed on 2026-12-07; they are to be redone.
- A removed item is brought back only by hand, from the copy of `project.yaml` in `.storyimages/history/`.
