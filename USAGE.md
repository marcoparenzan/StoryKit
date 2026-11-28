# StoryPoint — Usage

## Installation

There is nothing to install: the application does not exist yet (phase 0).

Prerequisite for what is here: the **.NET 11 SDK**.

## Check the format draft

From the repository root:

```
dotnet run --file ops/ValidateFormatSample.cs -- docs/format/story-v1.draft.xsd docs/format/sample
```

It validates the sample document against the draft schema, checks that deliberately broken variants are rejected and
compares the resource hashes. Exit code 0 means no failure. The build output of a file-based app goes to the .NET
temporary folder, not into the repository.
