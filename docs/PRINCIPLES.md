# The principle behind StoryKit

## Why

Generative AI can draw beautiful pictures, which makes two old wishes possible: drawing comics, and telling technical
stories as comics, many of them. The hard part is not one picture. It is **staying consistent** across many: in the
drawing, in who the characters are, in the words and in their meaning. With general chat clients this is very hard,
also when they offer skills or memory: here the thing to keep is a way of representing, and the only interface to the
model is a prompt.

## The principle

**Everything that keeps the work consistent belongs to the project, as files of the person who makes it.**

- Prompts, style, rules, descriptions and reference pictures are stored with the project, not in a chat service and
  not in the memory of one application on one machine.
- They can be used again in later work sessions.
- The model can be changed; the consistency stays.
- The person decides every step, above all those that cost money or send pictures of people.

## Where StoryKit stands

| What | Today |
|---|---|
| Description, rules, references of a subject | In `project.yaml` and `resources/` of the project |
| What was asked and answered | In `project.yaml` of StoryImages and in the chats of StoryWords (each can read the others) |
| The words sent for each picture, and the model | Stored with the picture |
| Reusing poses | Copied between items of a project; **not yet between projects** |
| One style for a whole story | In `project.yaml`: words, rules and pictures |
| A project that gathers story, pictures and presentation | The pictures are in it; **story and presentation are not linked yet** |
| The instructions the programs add to prompts | **In the code,** not editable in the project |
| Changing model or provider | The service is configurable, but **consistency across models is not tested** |

What is missing is planned work, see [ROADMAP.md](../ROADMAP.md).
