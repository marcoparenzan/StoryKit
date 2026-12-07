# StoryKit — Roadmap

## Applications

- [StoryPoint](docs/storypoint/ROADMAP.md)
- [StoryWords](docs/storywords/ROADMAP.md)
- [StoryImages](docs/storyimages/ROADMAP.md)

## From idea to presentation (functions of the applications)

- [ ] One storyboard format in a shared library ([design](docs/storywords/DESIGN.md))
- [ ] StoryImages draws the scenes of a storyboard, stating the number of paid requests first
- [ ] StoryPoint creates and updates the presentation from the storyboard
- [ ] StoryWords edits the storyboard

## Consistency belongs to the project ([principle](docs/PRINCIPLES.md))

- [x] A StoryImages project is one document: style, items, poses, pictures, sprite sheets
- [ ] Take an item from another project
- [ ] The project also links the story and the presentation; StoryWords and StoryPoint read it
- [ ] The instructions added to prompts can be read and changed in the project
- [ ] Compare consistency across image models

## Deployment of every application

- [ ] Blazor Hybrid hosts for StoryWords and StoryImages (StoryPoint has one, Windows only)
- [ ] Azure web app: authentication and users, mounted storage share, secrets, spending limits, scripts off or isolated
- [ ] Deployment description (infrastructure as code) and instructions

## Publication

- [ ] Publish the repository on GitHub
- [ ] Make `RalfAI.Providers`, `CodeSharp` and `PySharp.CodeSharp` available to everyone, or remove the need for them
- [ ] Continuous build and tests
