# Story 002: Content Validator

> **Epic**: Party Chat
> **Status**: Ready
> **Layer**: Feature
> **Type**: Logic
> **Manifest Version**: 2026-11-06

## Context

**GDD**: `design/gdd/party-chat.md` CR-PC-3, CR-PC-6, AC-PC-5, AC-PC-6b, AC-PC-7
**Requirement**: `TR-pc-002`
*(Requirement text lives in `docs/architecture/tr-registry.yaml` — read fresh at review time)*

**ADR Governing Implementation**: ADR-014: Inbound Request Dispatch and Tick Order; ADR-012: Server/Client Assembly Boundary
**ADR Decision Summary**: Request handling runs server side in `IronGrind.ServerLogic`; the server validates every client field before acting and answers with a typed rejection.

**Engine**: Unity 6.3 LTS | **Risk**: LOW
**Engine Notes**: N/A — pure C#.

**Control Manifest Rules (this layer)**:
- Required: server-side validation of all client input; gameplay limits from constants / config, not literals
- Forbidden: trusting client-side limits; truncating client text

---

## Acceptance Criteria

- [ ] **AC-1 Order**: checks run in order, first failure wins: (1) valid UTF-8 → else `InvalidEncoding`; (2) no U+0000–U+001F or U+007F → else `InvalidContent`; (3) at least 1 codepoint → else `MessageEmpty`; (4) at most `PARTY_CHAT_MAX_CODEPOINTS` (128) codepoints → else `MessageTooLong`. Later checks are not evaluated.
- [ ] **AC-2** (AC-PC-5): 0 bytes → `MessageEmpty`.
- [ ] **AC-3** (AC-PC-6b): 129 ASCII chars → `MessageTooLong`; 128 ASCII chars → valid.
- [ ] **AC-4** (AC-PC-7): a non-UTF-8 sequence → `InvalidEncoding`.
- [ ] **AC-5 Codepoints, not bytes**: 128 three-byte BMP chars (384 bytes) → valid; 96 four-byte chars (384 bytes) → valid. No truncation, no semantic filter (CR-PC-6).

---

## Implementation Notes

- New `src/ServerLogic/PartyChat/PartyChatContentValidator.cs`: `PartyChatRejectedReason? Validate(ReadOnlySpan<byte> textBytes)` (or a `bool TryValidate(..., out reason)`); static or stateless.
- Decode with a strict UTF-8 check (`new UTF8Encoding(false, true)` throws on invalid input — prefer a non-throwing manual scan or `Utf8.ToUtf16` with `OperationStatus` so the hot path does not use exceptions). Overlong encodings and lone surrogates count as invalid.
- Count codepoints (a surrogate pair is one codepoint).
- U+0085 and other C1 controls are **not** in the GDD's list; do not reject them (note at readiness if this looks wrong).
- No allocation on the validation path where practical; the relay needs the validated bytes, not a `string`.

---

## Out of Scope

- Story 001: wire length checks (`ChatMalformedPayload`).
- Story 004: sending `PartyChatRejected`.

---

## QA Test Cases

*Lean mode: written at `/create-stories` 2026-11-26; refine at `/story-readiness`.*

- **AC-1**: `[0xFF, 0x00]` → `InvalidEncoding` (not InvalidContent); `"a\u0001"` → `InvalidContent`; 129 chars containing `\n` → `InvalidContent` (not MessageTooLong); 0x7F → `InvalidContent`; 0x1F → `InvalidContent`; 0x20 → valid.
- **AC-2**: empty span → `MessageEmpty`.
- **AC-3**: 128 'a' → valid; 129 'a' → `MessageTooLong`.
- **AC-4**: lone 0xC3; overlong `0xC0 0xAF`; encoded surrogate `0xED 0xA0 0x80`; truncated 4-byte → each `InvalidEncoding`.
- **AC-5**: 128 × "€" (3 bytes) → valid; 96 × "😀" → valid; 129 × "€" → `MessageTooLong` (387 bytes; validator is not the byte gate).

---

## Test Evidence

**Story Type**: Logic
**Required evidence**: `tests/EditMode/PartyChat/PartyChat_Validation_tests.cs` — must exist and pass

**Status**: [ ] Not yet created

---

## Dependencies

- Depends on: Story 001 (`PartyChatRejectedReason`, constants)
- Unlocks: Story 004
