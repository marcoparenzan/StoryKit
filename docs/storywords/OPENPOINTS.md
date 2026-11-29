# StoryWords — Open points

## Known limits

- Browser only; no desktop application, no speech, no export to a story.
- Answers are shown as plain text; Markdown from the model is not rendered.
- No answer can be generated again: only a message without an answer can be sent again. Messages cannot be edited
  or deleted one by one.
- Themes cannot be merged or split. Dragging puts a theme under another or at the top, not between two siblings.
- Proposals and messages being written are lost when the idea is closed or the page reloaded.
- A stopped or failed answer is not kept.
- Everything is written at once, without recovery copies: after closing, a deletion can be taken back only by hand
  (the conversation files stay in `themes/`).
- A change made outside is noticed only at the next write; attachments changed outside are noticed only on opening.
- A document in one ZIP file can be opened, but the application does not create one.
- Attachments are held in memory and a whole idea is rewritten file by file at each change: large ideas are untested.
- The token estimate is rough; there is no budget or limit on spending.
- Word and PowerPoint files give their text only, without tables' layout, notes or pictures.

## Not tested

- **The real model**: no request has been sent to the service by StoryWords. Answers, proposals through its tools,
  pictures and above all PDF files are unverified with it. Tests and the browser check use simulated assistants.
- Browsers other than Edge; narrow windows (below 1100 pixels), touch.
- Long conversations and ideas with hundreds of themes (performance of the tree and of the preview, which is computed
  at every change).
- Two windows by hand (the rule is tested in code).
