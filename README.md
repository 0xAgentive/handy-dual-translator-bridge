# Handy Dual Translator Bridge

Windows companion for **Handy 0.9.4** that exposes an authenticated, loopback-only OpenAI-compatible post-processing endpoint (`http://127.0.0.1:48731/v1`) and translates user-initiated dictation (`ru -> en`) with strict fail-closed guarantees.

> **Candidate Identity:** `0.5.0-rc.2` (native & Setup file version `0.5.0.2`, MV3 extension version `0.5.0.2`).  
> Pre-acceptance `candidate-package-manifest.json` explicitly carries `release_authority: false` until physical Handy acceptance and `Finalize-OwnerRelease.ps1` complete.

---

## Architecture

```mermaid
flowchart LR
    H[Handy 0.9.4] -->|POST /v1/chat/completions\nBearer Auth + 127.0.0.1| S[OpenAiCompatServer]
    S --> C[TranslationCoordinator\nFIFO Queue + Fail-Closed]
    C -->|Default Route| W[Bridge.WebAutomation\nPlaywright Isolated Edge]
    C -->|Optional Local Route| N[Bridge.Host Named Pipe\nMV3 Extension]
    W -->|Non-persistent Context| G[translate.google.com\nDOM + Witness Check]
    N -->|Offscreen Document| L[Chromium Local Translator API]
```

## Key Features & Security Guarantees

- **Loopback-Only & Authenticated:** Binds exclusively to `127.0.0.1:48731`, enforces `Host` validation and constant-time Bearer token verification stored via Windows DPAPI (`SecretStore`).
- **Isolated Google Translate Web Route:** Uses pinned `Microsoft.Playwright` + installed Microsoft Edge Stable in a non-persistent headless context. Never imports cookies, passwords, history, or user browser profiles.
- **Dual-Verification & Fail-Closed:** Verifies exact source readback, rendered language pair, primary DOM result, and an independent second DOM witness (`GoogleTranslateWitness`). Never silently falls back between providers or inserts untranslated text on failure.
- **Privacy-First Logging:** `SafeLogger` enforces a strict metadata allowlist—transcripts, translations, tokens, and clipboard contents are never written to logs or support bundles.
- **Minimal MV3 Extension:** Optional local-only Chrome/Edge extension requests only `nativeMessaging` and `offscreen` permissions with zero web `host_permissions`.

---

## Quick Install (3 Steps)

1. **Run the Installer:** Download or build `Handy-Dual-Translator-Bridge-0.5.0-rc.2-Setup.exe` and run it (per-user install into `%LOCALAPPDATA%\HandyDualTranslatorBridge`).
2. **Apply Fail-Closed Handy Patch (Required for Safe Insertion):** Build or apply `patches/handy-fail-closed.patch` to Handy 0.9.4 via `.\scripts\Build-PatchedHandy.ps1` so Handy enforces `post_processing_failure_policy = "block"`.
3. **Auto-Configure Handy:** Run `.\scripts\configure-handy.ps1` (or use the tray app UI) to bind Handy's custom post-processor to `http://127.0.0.1:48731/v1` with model `translated-dictation-selected-ru-en` and prompt `${output}`.

---

## Development & Verification

### Prerequisites (Windows x64)
- .NET SDK `8.0.x`
- Node.js `24.x` & npm
- Microsoft Edge Stable (for Google Translate Web isolated runtime)

### Commands
```powershell
# Run full native (72 tests), extension (21 tests), evidence, security, and secret scans
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\test.ps1

# Build production binaries and Playwright driver layout into dist\publish\
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\build.ps1

# Build Setup.exe, reproducible deterministic ZIPs, and validate clean extraction
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\package.ps1
```

---

## Repository Layout

| Path | Description |
| :--- | :--- |
| `src/native/Bridge.Core` | Loopback HTTP server, DPAPI `SecretStore`, config migrations, `TranslationCoordinator`, `SafeLogger`, `HandyConfigurationTransaction` |
| `src/native/Bridge.WebAutomation` | Isolated Playwright Edge runtime, DOM locators, consent gate handler, and second DOM witness |
| `src/native/Bridge.App` | WinForms tray application, settings dashboard, and owner acceptance wizard |
| `src/native/Bridge.Host` | Native Messaging stdio host & named-pipe relay |
| `src/native/Bridge.Acceptance` | Physical acceptance telemetry, HMAC session authority, and P0 gate evaluator |
| `src/extension` | Permission-minimized MV3 extension for optional Chromium Local Translator API |
| `tests/` | Native `.NET` test harness, extension unit tests, e2e probes, and security/secret scanners |
| `patches/` | Optional fail-closed + acceptance telemetry patch for Handy 0.9.4 |
| `schemas/` | Strict JSON schemas for config, native protocol, evidence, and release manifests |

---

## Documentation (Russian)

- [README_RU.md](README_RU.md) — Обзор проекта и маршрутов
- [USER_GUIDE_RU.md](USER_GUIDE_RU.md) — Руководство пользователя
- [INSTALL_RU.md](INSTALL_RU.md) — Подробная инструкция по установке
- [HANDY_INTEGRATION_RU.md](HANDY_INTEGRATION_RU.md) & [HANDY_PATCH_RU.md](HANDY_PATCH_RU.md) — Интеграция и патч для Handy 0.9.4
- [ARCHITECTURE.md](ARCHITECTURE.md) — Архитектура и границы изоляции
- [PRIVACY_RU.md](PRIVACY_RU.md) & [SECURITY.md](SECURITY.md) — Приватность и модель безопасности
- [BUILD.md](BUILD.md) — Сборка из исходников
