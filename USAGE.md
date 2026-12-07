# StoryKit — Usage

## Installation

### Prerequisites

| Need | For |
|---|---|
| .NET 11 SDK | everything |
| Internet at the first build | NuGet packages and the standalone Tailwind CSS compiler (about 110 MB, checksum verified; no Node) |
| `maui-windows` workload and the WebView2 runtime | the StoryPoint desktop application only |
| A model deployed on Azure AI Foundry | the assistants and picture generation (optional, paid) |

### Packages that are not public yet

Three dependencies are not on nuget.org: **`RalfAI.Providers`**, **`CodeSharp`** and **`PySharp.CodeSharp`** (preview
versions). Until they are published, a build needs a package source that contains them:

```text
dotnet nuget add source <folder with the packages> --name StoryKitLocal
```

Without them the restore fails.

### Build, test, run

From the repository root:

```text
dotnet build StoryKit.slnx
dotnet test --solution StoryKit.slnx --no-build

dotnet run --project src/StoryWords.Server      # http://localhost:5220
dotnet run --project src/StoryImages.Server     # http://localhost:5230
dotnet run --project src/StoryPoint.Server      # http://localhost:5210
```

Build output goes to `artifacts/`. To put it elsewhere, create `Directory.Build.local.props` (not in the repository):

```xml
<Project>
  <PropertyGroup>
    <ArtifactsPath>/path/to/build/output</ArtifactsPath>
  </PropertyGroup>
</Project>
```

### Install as commands

Each server can be a global .NET tool that starts and opens the browser:

```text
dotnet pack src/StoryPoint.Server -c Release -o <package folder>
dotnet tool install -g StoryPoint.Tool --prerelease --add-source <package folder>
```

The same with `StoryWords` and `StoryImages` (commands `storypoint`, `storywords`, `storyimages`). To update, pack with a
new version (`-p:Version=0.1.0-net11-preview.<n>`) and run `dotnet tool update` with it: NuGet keeps the old copy of a
version it already has. `--no-browser` and `--urls` are accepted; Ctrl+C stops the server. Installed commands do not
read user secrets.

### StoryPoint desktop application (Windows)

```text
dotnet workload install maui-windows
dotnet run --project src/StoryPoint.Desktop
```

`dotnet publish src/StoryPoint.Desktop -c Release` gives a folder to copy; there is no installer. The project is not
part of `StoryKit.slnx`, so that the rest builds without the workload.

## Configuration

Settings come from `appsettings.json`, environment variables (`__` for `:`), command-line arguments or, in the
Development environment, user secrets (the three servers share them).

| Setting | Meaning | Default |
|---|---|---|
| `StoryPoint:Workspace` | Folder of the documents | `<user folder>/StoryPoint` |
| `StoryWords:Folder` | Folder of the StoryWords projects | `<user folder>/StoryWords` |
| `StoryImages:Library` | Folder of the StoryImages projects | see [StoryImages](docs/storyimages/USAGE.md) |
| `StoryKit:AiConfigFile` | A JSON file with the `AzureAIFoundry` section | — |
| `RALFAI_CONFIG_PATH` | A RalfAI configuration file or folder, used when no file is named | — |

The settings of the assistant, of pictures and of speech are listed in
[StoryPoint's usage](docs/storypoint/USAGE.md#the-assistant-optional). **Keys never go into the repository.** Every
request to a model costs money and sends your content to that service.

## Using the applications

- [StoryPoint](docs/storypoint/USAGE.md)
- [StoryWords](docs/storywords/USAGE.md)
- [StoryImages](docs/storyimages/USAGE.md), with a [lesson on sprites](docs/storyimages/lessons/sprites.ipynb)
