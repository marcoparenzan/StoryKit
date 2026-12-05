# StoryImages — Open points

## Defects

- The chat sends attachments only with the last message, so it cannot see a picture attached before and asks for it
  again (seen by the owner on 2026-11-30). It does not see the reference pictures either.

## Known limits

- Browser only; folders are chosen by writing their path.
- A set made from a folder gets one reference picture per character; more are added by hand. A character whose folder
  name differs from its file names keeps the long pose names.
- The pictures of the source are not copied as approved poses: the poses start as missing.
- No undo; rejected and replaced pictures can be taken back one at a time.
- Pictures cannot be renamed, and a pose with pictures cannot be removed from the list.
- Sizes larger than what the model draws are enlarged, without added detail. Transparent backgrounds are not asked.
- No cost or token count is shown for pictures; no spending limit.
- The checks look only at the corners and the border pixels.
- Sprite sheets and animations are not handled.
- Chat answers are plain text; the chat sends the latest 20 messages, and attachments only with the last one.

## Not tested

- The real image service was used by the owner on 2026-11-30 (see [DESIGN.md](DESIGN.md)); not checked: cost, limits,
  transparent backgrounds, pictures that are not square.
- The owner's folder: reading it was designed on its structure, and tests use a copy of that shape.
- Browsers other than Edge; narrow windows; large libraries.
