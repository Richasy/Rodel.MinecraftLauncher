# Rodel.MinecraftLauncher Contributor Instructions

> Follow `eng-core` for workflow, review, and worktree gates, and `rodel-ui-craft` for Sprout desktop UI craft; RMCL's sharp-corner architectural visual DNA, micro-bevel surfaces, and prototype spec stay authoritative in [`design/DESIGN.md`](design/DESIGN.md) and [`design/README.md`](design/README.md).

## Reference Map

- **Architecture & boundaries**: [`doc/ARCHITECTURE.md`](doc/ARCHITECTURE.md) (module layout, MEAI turn-loop & Core policy boundary, instance/shared-dependency storage), [`doc/CORE_API.md`](doc/CORE_API.md)
- **Product scope & limits**: [`doc/ALIGNMENT.md`](doc/ALIGNMENT.md), [`doc/DEVELOPMENT.md`](doc/DEVELOPMENT.md), [`doc/RESTRICTIONS.md`](doc/RESTRICTIONS.md)
- **Unified AI & CLI**: [`doc/AI.md`](doc/AI.md), [`doc/AI-SPEC.md`](doc/AI-SPEC.md), [`doc/AI-MANAGED-TOOLS.md`](doc/AI-MANAGED-TOOLS.md), [`doc/CLI.md`](doc/CLI.md), [`doc/CLI-DESIGN.md`](doc/CLI-DESIGN.md)
- **Native Sprout UI**: [`design/README.md`](design/README.md), [`design/DESIGN.md`](design/DESIGN.md), [`doc/APP-REFACTOR-CHARTER.md`](doc/APP-REFACTOR-CHARTER.md), [`doc/KEYBOARD.md`](doc/KEYBOARD.md)
- **Formal tests**: [`test/README.md`](test/README.md), [`test/GUIDELINES.md`](test/GUIDELINES.md)

## Standard Verification Gates

```powershell
# Solution build (Debug)
dotnet build Rodel.MinecraftLauncher.slnx -c Debug

# Repo-wide & App code style (all enabled info+ diagnostics, no whitelists; pass -Fix to apply)
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\check-style.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\format-native-ui.ps1 -Check

# 15-language localization parity check
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\check-localization.ps1

# Offline formal tests (MSTest + Microsoft.Testing.Platform; see test/README.md for targeted filters)
dotnet test --project test\Rodel.MinecraftLauncher.Core.Tests\Rodel.MinecraftLauncher.Core.Tests.csproj -c Release
dotnet test --project test\Rodel.MinecraftLauncher.Cli.Tests\Rodel.MinecraftLauncher.Cli.Tests.csproj -c Release --filter "TestCategory!=Live"
dotnet test --project test\Rodel.MinecraftLauncher.Assistant.Tests\Rodel.MinecraftLauncher.Assistant.Tests.csproj -c Release
dotnet test --project test\Rodel.MinecraftLauncher.App.Tests\Rodel.MinecraftLauncher.App.Tests.csproj -c Debug
dotnet test --project test\Rodel.Minecraft.Skins.Tests\Rodel.Minecraft.Skins.Tests.csproj -c Release
dotnet test --project test\Rodel.MinecraftLauncher.Rendering.Tests\Rodel.MinecraftLauncher.Rendering.Tests.csproj -c Release

# Default unpackaged NativeAOT EXE + Inno Setup per-user installer (requires RODEL_MICROSOFT_CLIENT_ID & Inno Setup 7)
pwsh -File scripts\package-exe.ps1
```

- **Text-only fast path**: Pure documentation edits require link checks and `git diff --check` — skip builds, VMs, and full test runs.
- **Verify after `-Fix`**: Confirm style/format fixes with the matching verify pass and exit code; never maintain diagnostic-ID whitelists.

## Architecture & Core Invariants

1. **Two product entrypoints only**: `CLI` (`rodel-mc.exe`) and `Sprout App` → `Core` → internal `Assistant` library. `Assistant` never references `Core` and ships no standalone EXE; `Core` and `App` never reference CLI parsing; `App` never depends on or bundles `CLI` or runs internal MCP loopbacks.
2. **Independent libraries & external Sprout**: `Rodel.Minecraft.Skins` and `Rodel.Minecraft.Seeds` (with standalone Gradle adapter under `java/seed-explorer/`) never reference `Core`, `CLI`, `Sprout`, or `AI`. Consume `Sprout` strictly as an external NuGet package — never copy or embed its source here.
3. **Unified in-process AI & MEAI loop**: Core executes AI in-process via MEAI `FunctionInvokingChatClient` + custom `IChatClient` providers (no vendor SDKs, no parallel agent loop; keep MEAI beyond DTOs). Cross-command CLI `host_owned` uses `rodel-mc.exe ai serve`; bundled native MCP components live in `Assets/AiMcp`. Local models use Core-owned `Rodel.Inference` Embedded (no standalone `rin` service / port `11925`). Built-in AI and CLI/MCP share Core typed tools and STJ source-generated schemas.
4. **CLI & 15-language localization**: `System.CommandLine` owns command trees, routing, `--language` pre-parse, and help (`Strings/CliStrings.resx`). Feature registration and parameter mapping live in `Commands/Groups`; `LauncherCommands` only composes and `LauncherApplication` only orchestrates leases/lifecycle. App (`Strings/<lang>/Resources.resw`) and CLI share 15 locales via `LauncherLanguages` (`--language` > `RODEL_CLI_LANGUAGE` > OS UI language; `zh-Hans`/`zh-Hant` split; English fallback).
5. **NativeAOT, serialization & compatibility**: NativeAOT is verified from day 1 without narrowing Minecraft compatibility. Fixed CLI/MCP protocols use typed models + `System.Text.Json` source-gen metadata; unknown/third-party JSON stays open. Pre-release policy: drop shims for abandoned dev-only CLI/task formats while keeping real game versions, saves, and manual configs compatible.
6. **Optional cloud services & online mod catalog**: CurseForge online stays behind injectable `ICurseForgeProvider` (offline by default, never reads CF keys); keep CF ZIP offline import/export and Modrinth online flows. Microsoft login is optional; offline accounts and manual instances stay first-class. First-party mods live in `Richasy/Rodel.MinecraftMods` and install online via `OpenModCatalogClient` (`catalog.json` / `RODEL_MODS_CATALOG_SOURCE`); no offline `mods/` tree or `Assets/BuiltInMods` is bundled.
7. **Instance storage & non-destructive imports**: Separate per-instance `game`/version metadata from shared `dependencies` under data root (default `%USERPROFILE%\.rmcl`); isolate shared deps before mutation. Copy-migration (`Migrate=true, Copy=true`) never mutates sources; "Link existing instance" is explicit zero-copy unmanaged registration and never auto-deletes external game files. Use atomic temp-write/replace updates; prefer compatibility, recovery, and clear diagnostics over speculative gates.
8. **Core runtime & style rules**: Core never captures async sync context (`RuntimeService` owns execution); content scanning uses bounded concurrency and single handles. All `public` methods/properties (including inside `internal` types) require concise XML docs; use `string.Empty` (`RCS1078`) outside compile-time constants.

## Native Sprout App, Packaging & VM Isolation

- **App composition & chrome**: Runtime assets are self-contained in `src\Rodel.MinecraftLauncher.App\Assets` (never reference `design/` at runtime). Keep `LauncherShell` composition-only (logic in feature folders, shared geometry in `Layout/LauncherLayout.cs`). Preserve Sprout native caption/non-client chrome (`CaptionButton.All`, `HTMAXBUTTON`, Snap); never replace window buttons with client `Button`s.
- **Theme purity & analyzers**: Pure `[View]` leaves follow the [native theme resource rules](design/DESIGN.md#原生主题资源与框架外观职责) — pass immutable appearance snapshots explicitly (`SPROUT074` + `RMLUI001` for hand-written `IView` + `RMLUI002` against frozen default-style reads). Format App code with SDK `dotnet format` + `.editorconfig` only (no CSharpier; preserve Sprout DSL tree indentation).
- **Packaging & storage**: Default debug/run/release is unpackaged EXE (`SproutPackageFormat=None` via `scripts\package-exe.ps1`; `AppStorage` routes preferences to HKCU and state/cache to LocalAppData); MSIX sideload is reserved for explicit package-identity checks.
- **VM-only native verification**: Ban Computer Use and dual-monitor coordinate clicks; verify native UI via code, CLI, and Windows UIA (`PID`/`AutomationId`/patterns) inside an isolated VM. Never treat Core/mock passes as native UI, packaging, or Minecraft launch proof. Follow [`test/GUIDELINES.md`](test/GUIDELINES.md) value review before adding regressions.

## Branching & Integration

- Branch daily work from latest `main` (default `codex/` prefix) and merge via squash-merge PR after explicit user behavior review; never push directly to `main` (even with owner token).
- Keep primary `main` clean; clean up temporary exploration directories before finishing and never commit TRX files, screenshots, build outputs, credentials, or personal saves.
