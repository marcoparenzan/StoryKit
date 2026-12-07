# StoryWords — Open points

- Tried with the real model once (2026-12-07, a small story: it wrote it and created scenes and sprites). Not tried on
  long discussions, moving or removing.
- The assistant at the side was tried with the real model once (2026-12-07, on a copy of a story: listing, moving a
  scene and showing it). Copying, replacing everywhere and renumbering are covered by tests or instructions only.
- The two chats do much the same: whether the one below the object is still wanted is to be decided by use.
- Whether the side panel is open is not remembered.
- Undo lasts while the window is open; afterwards only the copies in `.storywords/history/` remain, restored by hand.
- Removing an object leaves its chat file, which the chat can no longer read.
- The model decides when to read the other conversations: it can miss one. Of a very long one only the newest part is read.
- Attached files of other conversations are only named, not sent again.
- A text field is saved when you leave it, not while typing.
