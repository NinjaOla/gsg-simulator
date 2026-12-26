# Instructions for all agents

Every coding agent in this repository follows this file. Claude Code reads it
through [CLAUDE.md](CLAUDE.md), GitHub Copilot through
[.github/copilot-instructions.md](.github/copilot-instructions.md), which also
holds the architecture rules.


## tools and helper scripts:
### .NET 10+ File-Based Apps (Project-Less C#)

Prefer single-file `.cs` apps without a `.csproj` for standalone C# scripts, tools, or prototypes unless multiple files are required.

- **CLI:** Run with `dotnet run <file>.cs` or `dotnet <file>.cs` (pass app args after `--`). Build with `dotnet build <file>.cs`. Convert to a standard project with `dotnet project convert <file>.cs`.
- **Directives:** Place at the very top of the `.cs` file (above `using` statements):
  - `#:package <Id>@<Version>` (version optional)
  - `#:sdk <SdkName>` (e.g., `Microsoft.NET.Sdk.Web`)
  - `#:property <Key>=<Value>` (e.g., `PublishAot=false`)
  - `#:project <PathToCsproj>`
- **Constraints:** Keep all code in a single `.cs` file; `ImplicitUsings` and `Nullable` are enabled by default.


## Third-party licences

[THIRD-PARTY.md](THIRD-PARTY.md) lists everything here that somebody else made.
**Update it in the same commit** when you add, replace or remove:

- a dataset, or a file made from one, however small or simplified
- a package reference
- code, shaders or text copied or closely adapted from elsewhere
- a font, picture, sound, 3D model or generated asset with terms attached

Steps:

1. **Read the licence at the source**, not in a blog or search result. If you
   could not, write **Check** in the licence column. Never guess.
2. **Fill in the row:** what, where in the repository, source link, licence, what
   we must do. For data, add the version or the date you fetched it.
3. **Credit needed?** Add the exact line under "Must be shown to players".
4. **Stop and ask the user first** if the licence forbids commercial use, forbids
   changes, demands that our own code is shared (GPL, AGPL), costs money, or if
   there is no licence at all. No licence means no permission.
5. **Share-alike data** (such as OpenStreetMap, ODbL) stays in its own files. Do
   not mix it into files with other terms.
6. **Removing something?** Remove its row and its credit line too.

Mention the change in your final message: what was added, and its licence.
