# Story 002: Content Validator

> **Epic**: Party Chat
> **Status**: Complete
> **Layer**: Feature
> **Type**: Logic
> **Manifest Version**: 2026-11-06
> **Estimate**: 2 h

## Context

**GDD**: `design/gdd/party-chat.md` CR-PC-3, CR-PC-6, AC-PC-5, AC-PC-6b, AC-PC-7
**Requirement**: `TR-pc-002`
*(Requirement text lives in `docs/architecture/tr-registry.yaml` — read fresh at review time)*

**ADR Governing Implementation**: ADR-014: Inbound Request Dispatch and Tick Order; ADR-012: Server/Client Assembly Boundary
**ADR Decision Summary**: Request handling runs server side in `IronGrind.ServerLogic`; the server validates every client field before acting and answers with a typed rejection.

**Engine**: Unity 6.3 LTS | **Risk**: LOW
**Engine Notes**: Pure C#. API compatibility is .NET Standard 2.1 (`apiCompatibilityLevel: 6`): `System.Text.Unicode.Utf8` and `System.Text.Rune` are not available.

**Control Manifest Rules (this layer)**:
- Required: server-side validation of all client input; gameplay limits from constants / config, not literals
- Forbidden: trusting client-side limits; truncating client text

---

## Acceptance Criteria

- [x] **AC-1 Order**: checks run in order, first failure wins: (1) valid UTF-8 → else `InvalidEncoding`; (2) no U+0000–U+001F or U+007F → else `InvalidContent`; (3) at least 1 codepoint → else `MessageEmpty`; (4) at most `PARTY_CHAT_MAX_CODEPOINTS` (128) codepoints → else `MessageTooLong`. Later checks are not evaluated.
- [x] **AC-2** (AC-PC-5): 0 bytes → `MessageEmpty`.
- [x] **AC-3** (AC-PC-6b): 129 ASCII chars → `MessageTooLong`; 128 ASCII chars → valid.
- [x] **AC-4** (AC-PC-7): a non-UTF-8 sequence → `InvalidEncoding`.
- [x] **AC-5 Codepoints, not bytes**: 128 three-byte BMP chars (384 bytes) → valid; 96 four-byte chars (384 bytes) → valid. No truncation, no semantic filter (CR-PC-6).

---

## Implementation Notes

- New `src/ServerLogic/PartyChat/PartyChatContentValidator.cs`: `PartyChatRejectedReason? Validate(ReadOnlySpan<byte> textBytes)` (or a `bool TryValidate(..., out reason)`); static or stateless.
- Hand-written single-pass UTF-8 scan (no `UTF8Encoding`, `Utf8` or `Rune`). Reject: overlong forms (lead C0/C1; E0 followed by 80–9F; F0 followed by 80–8F), surrogates (ED followed by A0–BF), above U+10FFFF (F4 followed by 90+; leads F5–FF), stray continuation bytes, and truncated sequences.
- Count codepoints and check control characters in the same loop (a 4-byte sequence is one codepoint). Encoding errors anywhere in the buffer win over control characters (check 1 before check 2), so finish the scan before returning `InvalidContent`, or scan for encoding first.
- U+0085 and other C1 controls are **not** in the GDD's list; do not reject them (note at readiness if this looks wrong).
- No allocation on the validation path where practical; the relay needs the validated bytes, not a `string`.

---

## Performance

Runs once per inbound chat request: one pass over at most `PARTY_CHAT_MAX_BYTES` (384) bytes, zero allocation, no exceptions, no `string` built; returns only the reason (or valid).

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
- **AC-4**: lone 0xC3; overlong `0xC0 0xAF`; encoded surrogate `0xED 0xA0 0x80`; truncated 4-byte; above U+10FFFF `0xF4 0x90 0x80 0x80` → each `InvalidEncoding`.
- **AC-5**: 128 × "€" (3 bytes) → valid; 96 × "😀" → valid; 129 × "€" → `MessageTooLong` (387 bytes; validator is not the byte gate).

---

## Test Evidence

**Story Type**: Logic
**Required evidence**: `tests/EditMode/PartyChat/PartyChat_Validation_tests.cs` — must exist and pass

**Status**: [x] Created, 53 cases passing (2026-11-26)

---

## Dependencies

- Depends on: Story 001 (`PartyChatRejectedReason`, constants)
- Unlocks: Story 004

---

## Completion Notes
**Completed**: 2026-11-26
**Criteria**: 5/5 passing (none deferred)
**Deviations**: None
**Test Evidence**: Logic: `tests/EditMode/PartyChat/PartyChat_Validation_tests.cs` (53 cases); suite `-testCategory "!Database"` 9272/9272 (18:02:31Z)
**Code Review**: Complete (`/code-review` 2026-11-26: validator split into TryValidate / TryReadSequence / TryClassifyLead; `reason` undefined on success, read only on false — Story 004 must not read it after a true return)
