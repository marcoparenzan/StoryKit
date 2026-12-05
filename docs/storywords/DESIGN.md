# StoryWords — From an idea to a story that can be staged

**Status: proposed on 2026-12-05 from the owner's description. Nothing here is built.**

StoryWords develops an idea in a tree of conversations. It should then turn it into what the other applications need:
characters and pictures for [StoryImages](../storyimages/DESIGN.md), scenes for StoryPoint.

```text
idea ──loop: refine, extend──> story ──breakdown──> characters, objects, backgrounds ──> StoryImages projects
                                       └──────────> scenes, in order ─────────────────> StoryPoint presentation
```

## Loops that refine and extend

A loop is a question the assistant keeps working on, on a theme: it proposes, the person accepts, corrects or refuses,
and it goes again. Ready-made loops: *extend*, *make precise*, *find contradictions*, *change the tone*, *shorten*.

- One round per click; a limit of rounds can be asked, never an endless loop. Each round costs money.
- What is accepted becomes the **current version** of the story, kept apart from the conversation.

## Breakdown

From the current story the assistant proposes two lists, both edited by the person:

| List | Each entry |
|---|---|
| Cast | Name, kind (character, object, background), description, rules |
| Scenes | Number, title, when and where, what happens, words said, who and what is in it, picture wanted |

An example of the result, made by hand from the owner's Christmas story, is in `StoryKit\StoryWords\storia.md` of the
owner's configuration folder.

## Handing over

| To | What is written | Notes |
|---|---|---|
| StoryImages | One subject per cast entry, in the project of the story; the poses each scene asks for | Needs the projects of StoryImages (its phase R2); until then, one set per entry |
| StoryPoint | One slide per scene: title, text, notes, a place for the picture | Through StoryPoint's own commands, so that it stays an ordinary document |

Handing over again updates what was handed over and keeps what the person changed there, as copied slides do in
StoryPoint. No application writes into another's files without being asked.

## Storyboard (asked by the owner, 2026-12-05)

A story to be told in pictures aims at **16–20 slots**, one picture each. Every slot says: setting, positions, goal,
characters, objects and backgrounds, and the words shown or said. Characters and objects are names of StoryImages sets,
so that StoryImages can draw them and StoryPoint can make one slide per slot. The first one was written by hand, with 18
slots, as `StoryKit\StoryWords\storyboard.md`; StoryWords does not produce or read it yet. This takes the place of the
free list of scenes in phase W-B.

## Phases

| Phase | Result |
|---|---|
| W-A | Current version of a story, apart from the conversation |
| W-B | Cast and scenes: proposed, edited, saved |
| W-C | Create the sets in StoryImages |
| W-D | Create the presentation in StoryPoint |
| W-E | Loops |

## To confirm

- Is the order right? Loops come last because the ordinary chat already refines.
- Is one idea one story, or can an idea hold several?
