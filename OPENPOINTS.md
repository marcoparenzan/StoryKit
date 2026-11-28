# StoryPoint — Open points

## Waiting for the owner

D1–D8 in [docs/PROPOSAL.md](docs/PROPOSAL.md), section 0: approval, Speech SDK licence, PDF library, script
isolation, MAUI workload, AI provider, C# scripting adapter, meaning of "all code in C#".

## Not verified

- No prototype or spike has been run.
- APIs of SkiaSharp 4, HarfBuzzSharp, TextMateSharp, Microsoft Agent Framework and the Speech SDK.
- Licences of transitive and native dependencies (including `Onigwrap`).
- Injecting arbitrary variables into Roslyn scripting through the CodeSharp contract.
- The draft XSD does not check reference kinds, `..` in paths, source/resource exclusivity or keyframe order.

## Found in other projects (not modified)

- `PySharp.CodeSharp` cannot cancel a running script and has no separate error stream (documented there).
- PySharp scripts can load .NET assemblies through `clr`: any isolation must be at process or OS level.
