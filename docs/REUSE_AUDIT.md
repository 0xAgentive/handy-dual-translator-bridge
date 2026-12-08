# Reuse Audit

Updated: 2026-08-08.

- Handy 0.9.4 Custom provider contract is reused; its default failure behavior is patched rather than replaced with a new transcription engine.
- Microsoft.Playwright 1.61.0 is reused only as the private installed-Edge transport in the scoped native subtree.
- Chromium MV3 Native Messaging/offscreen patterns are reused for the optional built-in Translator API provider.
- .NET 8 WinForms/DPAPI/HttpListener/named-pipe facilities provide the native companion without Electron/Python runtime.
- SDK Roslyn + system .NET Framework provide a small graphical bootstrapper, avoiding a second self-contained .NET 8 payload.

Rejected: Google Cloud/Gemini/unofficial endpoints, generic remote translation relays, broad browser extensions, user-profile automation, extension-owned Google web tabs and any silent fallback. No third-party complete Handy → dual-provider → fail-closed insertion product was adopted.
