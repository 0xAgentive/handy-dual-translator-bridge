# Project instructions

## Purpose
Build a Windows companion for Handy 0.9.4 that exposes a local OpenAI-compatible post-processing endpoint and translates Handy transcripts through explicit, user-selected providers. The product supports Google Translate Web as an owner-approved personal-use provider and Chromium Local Translator as an optional local provider. The product must not use Google Cloud Translation, Gemini, unofficial translation endpoints, telemetry, or remote developer services.

## Repository map
- `src/native/Bridge.Core`: shared .NET 8 core for config, DPAPI secret storage, loopback HTTP, Native Messaging framing, named-pipe relay, protected spans, logging, and diagnostics.
- `src/native/Bridge.App`: WinForms tray companion.
- `src/native/Bridge.Host`: console Native Messaging host.
- `src/extension`: Edge/Chrome MV3 extension, including provider adapters.
- `tests/native`: no-dependency .NET test harness.
- `tests/extension`: Node-based extension unit tests.
- `tests/e2e`: Chrome runtime probes.
- `tests/security`: source security scan.
- `docs`, `evidence`, `schemas`, `patches`, `scripts`, `installer`, `dist`: release support areas.

## Setup
Supported local developer tools on Windows x64:
- .NET SDK 8.0.422.
- Node.js 24.16.0 and npm 11.13.0.
- Microsoft Edge Stable for Google Translate Web runtime validation.
- Google Chrome 151.0.7922.108 for Chromium Local Translator probing in the current environment; re-record the exact version after any update.

## Validation contract
- Focused tests/full tests/type checks: `powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\test.ps1`.
- Production build: `powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\build.ps1`.
- Packaging and clean extraction: `powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\package.ps1`.
- Chromium Local Translator probe: `node .\tests\e2e\chrome-translator-probe.mjs 'C:\Program Files\Google\Chrome\Application\chrome.exe' 9326 --headed --initialize`.

## Architecture constraints
- HTTP must bind only to `127.0.0.1`.
- Handy endpoint must require bearer auth.
- The selected-provider model id is `translated-dictation-selected-ru-en`.
- The Google Translate Web model id is `google-translate-web-ru-en`.
- The Chromium Local Translator model id is `chromium-local-translator-ru-en`.
- Prompt for Handy must be exactly `${output}`.
- Normal logs must not include transcript text, translation text, audio, tokens, cookies, browser profile data, or clipboard contents.
- Extension must not request cookies/history/bookmarks/debugger/webRequest, wildcard page access, unrelated website access, or broad Google-domain access.
- True fail-closed insertion for Handy 0.9.4 requires the optional Handy patch or equivalent upstream change.

## Google Translate Web isolated-runtime scoped exception

The rejected `0.3.0-rc.1` extension-owned inactive-tab route is evidence-only. New production Google Translate Web work belongs only under `src/native/Bridge.WebAutomation`, whose closer `AGENTS.md` defines the exact exception.

Allowed only in that subtree and only for the owner-approved interactive personal-use translated-dictation workflow:
- pinned Microsoft Playwright for .NET;
- installed Microsoft Edge Stable through channel `msedge`;
- a product-owned private headless browser process and non-persistent browser context;
- DOM interaction with the consumer `https://translate.google.com/` text page;
- browser-level input, exact source readback, rendered language verification, strict primary-result extraction, and an independently implemented witness;
- a separately gated bounded `text=` URL-state route only when browser input fails its protected gate;
- bounded user-initiated requests, safe context recycling, synthetic evidence screenshots, and explicit manual-gate detection.

Still forbidden everywhere:
- attaching to or importing state from the owner’s main Edge/Chrome profile;
- cookies, passwords, OAuth tokens, history, extensions, account sessions, or storage-state import/export;
- an externally reachable remote-debugging port or `chrome.debugger` in a user profile;
- Google Cloud Translation, Gemini, `googletrans`, direct `/translate_a`, undocumented endpoints, copied internal RPCs, or reverse-engineered tokens;
- stealth plugins, automation-marker hiding, user-agent spoofing for evasion, CAPTCHA solving or outsourcing, proxy/account rotation, fingerprint spoofing, or anti-abuse evasion;
- background bulk translation, high-volume scraping, wildcard page access, unrelated sites, silent provider fallback, or insertion of untranslated text after failure.

The provider must remain isolated, versioned, rate-bounded, user-initiated, observable, removable, content-free in normal logs, and fail-closed. The optional MV3 extension is local-provider-only after migration.

## Change policy
Require explicit user approval before modifying installed Handy settings, writing registry entries, installing into the main Chrome profile, enabling startup, replacing Handy binaries, or running real app insertion tests.

## Definition of done
For an actual release candidate, policy/security scans, automated tests, production build, Google Translate Web live validation, optional Chromium Local Translator validation, Native Messaging registration, extension runtime, real Handy end-to-end dictation, rollback, packaging, hashes, docs, and secret scans must all be complete. Any missing critical floor must be marked `not_evaluated` or failed; do not call the result an RC.
