# Owner decisions

Later decisions override earlier documents, including `Prompt-completo.md`.

| Date | Decision | Effect |
|---|---|---|
| 2026-11-28 | All code in C#. | Application, tests, samples and tooling are C#. JavaScript only as small browser interop modules (accepted with the approval below). |
| 2026-11-28 | The native format is **YAML**, not XML with XSD. | Replaces the XML requirement of §2 and §17–§18. The main file is `story.yaml`; validation is done in C# with line and column. Folder and ZIP rules of §2 are unchanged. |
| 2026-11-28 | Scripting: CodeSharp contract, C# scripting. | CodeSharp has no C# implementation yet, so the adapter is written in `StoryPoint.Scripting.CSharp` (phase 6). The Science repositories are not modified. |
| 2026-11-28 | Proposal approved ("vai"). | Phase 1 starts. D2–D6 are still open and are asked again in the phase that needs them. |
| 2026-11-28 | D3, PDF library: **SkiaSharp** (MIT). Taken from "procedi" in answer to the recommendation. | Phase 4 uses it in `StoryPoint.Export.Pdf`. PDFsharp 6.5+, iText and QuestPDF are not used. |
| 2026-11-28 | D6, AI provider: **Azure AI Foundry** with the GPT deployment named in the owner's configuration file (`gpt-6.1-sol`). | Phase 5 uses it through the Responses interface. Only the `AzureAIFoundry` section of that file is read; the OpenAI and Anthropic keys in it are not used. |

The same file has Azure Speech settings. They will serve phase 7; the licence of the Speech SDK (D2) is still to be approved.

Open interpretation: whether PySharp should still be offered as a second scripting language (§17 requires it, so it
stays planned until the owner says otherwise).
