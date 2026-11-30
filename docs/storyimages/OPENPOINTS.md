# StoryImages — Open points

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

- **The real image service**: no picture has been made by StoryImages with it. Whether the deployed model accepts
  reference pictures at the editing address, how faithful the results are and what they cost are unknown. The request
  format was checked against a simulated server.
- The real chat model with the tools of a set.
- The owner's folder: reading it was designed on its structure, and tests use a copy of that shape.
- Browsers other than Edge; narrow windows; large libraries.
