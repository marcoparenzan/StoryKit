# StoryImages — Architecture (as implemented)

| Project | Role | References |
|---|---|---|
| `StoryImages.Core` | The image set, its YAML, the folder operations, reading a source folder, work on pixels, the chat's tools and the words sent for a picture | StoryKit.Packages, StoryKit.AI; SkiaSharp |
| `StoryImages.UI` | `ImagesController`, Blazor components, the pictures served to the page, style sheet | Core, StoryKit.UI |
| `StoryImages.Server` | Blazor Server host, loopback only, test models for the browser check | UI, StoryKit.AI.AgentFramework |

The image model is behind `IImageMaker` (StoryKit.AI); `FoundryImageMaker` (StoryKit.AI.AgentFramework) calls the
generation address without references and the editing address with them, one `image[]` part per picture, building the
request itself because the library's convenient method takes one picture only. A request is never repeated on its own.

## A picture

```text
chat ─> SetAssistant (tools: request_picture, add_poses, propose_similar_set) ─> requests stored in the message
request ─> Plan (references and prompt, shown) ─> confirm ─> IImageMaker ─> fit to size ─> candidate file
candidate ─> Approve ─> poses/<set>-<pose>.png      (the earlier one moves to .storyimages/replaced)
```

- The assistant only records requests. Money is spent after a button, one request at a time, and a series stops at
  failures that would repeat.
- A project is one document (`StoryProject`). `SetSession` is one item of it and compares that item with what it last read before writing, so that other items can change meanwhile.
- Pictures reach the browser re-encoded as PNG by `PictureStore`, addressed by hash; only pictures a window asked to
  show can be fetched.
- A source folder is read by `SourceFolder`, which never writes; making sets inside it is refused.
