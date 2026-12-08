# ADR-001: Translation Runtime

Status: **superseded in part by ADR-007**.

The original decision selected MV3 + Native Messaging for Chromium Local. That remains valid only for the optional local provider.

Current split:

- Google Translate Web: native `GoogleTranslateWebIsolatedProvider`, installed Edge Stable, Playwright transport, headless non-persistent context;
- Chromium Local: MV3 offscreen Translator API + Native Messaging;
- Handy: authenticated loopback HTTP through one self-contained App EXE.

The `0.3.0-rc.1` extension-owned consumer-tab web route failed inactive/no-focus evidence and is not a production route.
