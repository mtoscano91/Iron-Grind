# Technical Preferences

<!-- Populated by /setup-engine. Updated as the user makes decisions throughout development. -->
<!-- All agents reference this file for project-specific standards and conventions. -->

## Engine & Language

- **Engine**: Unity 6.3 LTS
- **Language**: C#
- **Rendering**: URP (Universal Render Pipeline) — required for mobile performance
- **Physics**: Unity Physics (3D)

## Input & Platform

<!-- Written by /setup-engine. Read by /ux-design, /ux-review, /test-setup, /team-ui, and /dev-story -->
<!-- to scope interaction specs, test helpers, and implementation to the correct input methods. -->

- **Target Platforms**: iOS (primary), Android (later)
- **Input Methods**: Touch
- **Primary Input**: Touch
- **Gamepad Support**: None
- **Touch Support**: Full
- **Platform Notes**: Landscape orientation. Touch-only — no hover interactions.
  Safe area insets required for notched iPhones (iPhone X+). All UI must be
  reachable with thumbs in landscape hold.

## Naming Conventions

- **Classes**: PascalCase (e.g., `PlayerController`)
- **Public fields/properties**: PascalCase (e.g., `MoveSpeed`)
- **Private fields**: _camelCase (e.g., `_moveSpeed`)
- **Methods**: PascalCase (e.g., `TakeDamage()`)
- **Signals/Events**: C# events using PascalCase (e.g., `OnHealthChanged`)
- **Files**: PascalCase matching class (e.g., `PlayerController.cs`)
- **Scenes/Prefabs**: PascalCase (e.g., `PlayerCharacter.prefab`)
- **Constants**: UPPER_SNAKE_CASE (e.g., `MAX_ENHANCEMENT_LEVEL`)

## Performance Budgets

- **Target Framerate**: 60fps
- **Frame Budget**: 16.6ms
- **Draw Calls**: ≤100 per frame (mobile strict)
- **Memory Ceiling**: 1.5GB

## Testing

- **Framework**: Unity Test Framework (NUnit, built-in)
- **Minimum Coverage**: TBD
- **Required Tests**: Balance formulas, gameplay systems, networking (if applicable)

## Forbidden Patterns

<!-- Add patterns that should never appear in this project's codebase -->
- [None configured yet — add as architectural decisions are made]

## Allowed Libraries / Addons

<!-- Add approved third-party dependencies here -->
- **Npgsql 8.0.9** (the last version with a .NET Standard build; 9.0 dropped it — NuGet API, 2026-10-16) and its NuGet dependencies — PostgreSQL client, server only (`IronGrind.ServerLogic`), ADR-006 / ADR-012 / ADR-015. Approved 2026-10-16; the DLL list is in `docs/server-libraries.md` (Character Persistence Story 012).
- **Dapper 2.1.66** — micro-ORM, server only (`IronGrind.ServerLogic`), ADR-006. Approved 2026-10-16.
- Delivery: DLLs taken from NuGet and committed under `Assets/Plugins/Server/`, versions and sources recorded in `docs/` (user decision 2026-10-16; no NuGet-for-Unity tool).
- Netcode for GameObjects 2.13.3 (`com.unity.netcode.gameobjects`, with Unity Transport 2.6.0) — ADR-004, already in `Packages/manifest.json` since 2026-10-09.
- **Gateway packages** — `Konscious.Security.Cryptography.Argon2` 1.3.1, `Npgsql` 10.0.3, `Dapper` 2.1.89: gateway only (`gateway/IronGrind.Gateway`, NuGet PackageReference), ADR-016 Decision 7, pinned 2026-11-06 (Authentication Story 004). The gateway's Npgsql 10.0.3 is separate from the Unity server's Npgsql 8.0.9 DLLs above (different process, different target framework).
- **Multiplayer Play Mode 2.0.2** (`com.unity.multiplayer.playmode`) — Editor-only dev tool, not in any build; second client (virtual player) for the ClientBootstrap two-client run, Entity Display story 010. Installed by the user via the Package Manager 2026-12-11.
- **Microsoft.AspNetCore.Mvc.Testing 10.0.14** — gateway tests only (`gateway/IronGrind.Gateway.Tests`, `WebApplicationFactory<Program>`), Authentication Story 012, pinned 2026-11-06. Not referenced by the gateway or any shipped project.

## Architecture Decisions Log

<!-- Quick reference linking to full ADRs in docs/architecture/ -->
- [No ADRs yet — use /architecture-decision to create one]

## Engine Specialists

<!-- Written by /setup-engine when engine is configured. -->
<!-- Read by /code-review, /architecture-decision, /architecture-review, and team skills -->
<!-- to know which specialist to spawn for engine-specific validation. -->

- **Primary**: unity-specialist
- **Language/Code Specialist**: unity-specialist (C# review — primary covers it)
- **Shader Specialist**: unity-shader-specialist (Shader Graph, HLSL, URP/HDRP materials)
- **UI Specialist**: unity-ui-specialist (UI Toolkit UXML/USS, UGUI Canvas, runtime UI)
- **Additional Specialists**: unity-dots-specialist (ECS, Jobs system, Burst compiler), unity-addressables-specialist (asset loading, memory management, content catalogs)
- **Routing Notes**: Invoke primary for architecture and general C# code review. Invoke DOTS specialist for any ECS/Jobs/Burst code. Invoke shader specialist for rendering and visual effects. Invoke UI specialist for all interface implementation. Invoke Addressables specialist for asset management systems.

### File Extension Routing

<!-- Skills use this table to select the right specialist per file type. -->

| File Extension / Type | Specialist to Spawn |
|-----------------------|---------------------|
| Game code (.cs files) | unity-specialist |
| Shader / material files (.shader, .shadergraph, .mat) | unity-shader-specialist |
| UI / screen files (.uxml, .uss, Canvas prefabs) | unity-ui-specialist |
| Scene / prefab / level files (.unity, .prefab) | unity-specialist |
| Native extension / plugin files (.dll, native plugins) | unity-specialist |
| General architecture review | unity-specialist |
