# StoryWords — Open points

- Tried with the real model once (2026-12-07, a small story: it wrote it and created scenes and sprites). Not tried on
  long discussions, moving or removing.
- Undo lasts while the window is open; afterwards only the copies in `.storywords/history/` remain, restored by hand.
- Removing an object leaves its chat file, which the chat can no longer read.
- The model decides when to read the other conversations: it can miss one. Of a very long one only the newest part is read.
- Attached files of other conversations are only named, not sent again.
- A text field is saved when you leave it, not while typing.

- Scenes: a picture can show a character twice, or an extra that looks like one; draw it again saying so.
- A story with the line `pictures:` cannot be read by versions of StoryWords made before it.

