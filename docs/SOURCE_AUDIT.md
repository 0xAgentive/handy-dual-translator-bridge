# Source Audit

Checked: 2026-08-10 Europe/Moscow.

- Final Closeout Handoff v3.0.0 SHA-256: `14ac373ca9b20377127cfa3130af177734c485340b8d7164ab39b4982b362482`.
- Donor Source ZIP SHA-256: `733f88f9b371760bde2b6a53373e67ca6653178d1b709b776a975c2fcec2232c`.
- Imported baseline commit: `722f8143c5ff5aea69c1d93f0aa3c58ea9e73f23`; tree `5bef176bbd9faa8b758256f960d3345a67449568`.
- Rejected extension-owned Google Route A remains archive/evidence only.

Handy source is exact upstream `v0.9.4`, commit `17d6c763413e3e29ec5cee76aa19ad01eccb73b2`, tree `741615b433d5722e19a52180a1dd11b4150f4c90`. Patch SHA-256 is `06190c5484f6085a79fc9336bebe56f8b0a10f88cc7f084276c5dde4f6e82093`; Cargo tests 132/132 and Tauri release build passed. Fresh binary SHA-256 is `60d083b4035a6098518b7795f27e9c28a9711a263385996ed45ce7ac7edddbf6`.

Microsoft.Playwright is pinned at 1.61.0 and launches installed Edge Stable; no browser binary or user profile is redistributed/imported. Browser/dependency/Handy/source changes invalidate corresponding live evidence.

Final candidate Git identity and package hashes are generated only after the clean tagged freeze. Current installed state and physical results are captured separately in restricted backup and public metadata-only Evidence; no historical hash can promote the candidate.
