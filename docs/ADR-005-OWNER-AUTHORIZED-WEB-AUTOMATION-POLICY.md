# ADR-005: Owner-Authorized Google Translate Web Automation Policy

Status: **superseded by the scoped native policy in ADR-007**.

The earlier MV3 consumer-tab exception was used for `0.3.0-rc.1` Route A and is preserved only as rejected-route evidence. It no longer authorizes page access from the production extension.

Current authorization is limited to `src/native/Bridge.WebAutomation`: pinned Microsoft.Playwright for .NET, installed Edge channel `msedge`, a product-owned headless process, non-persistent context and the visible consumer `https://translate.google.com/` DOM. All main-profile/session import, private endpoints, evasion, CAPTCHA solving, bulk use, content logging and silent fallback bans remain in force.
