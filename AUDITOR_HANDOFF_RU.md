# Auditor Handoff — 0.5.0-rc.2

Предмет аудита — кандидат с native isolated Google Translate Web route и acceptance-integrity v2. Extension-owned Google route остаётся rejected historical evidence; production extension не имеет Google page access.

До финализации нельзя считать `candidate-package-manifest.json` релизным манифестом: его schema 1.0 фиксирует `release_authority=false`, 0 PASS и 40 `not_evaluated`. При freeze его hash входит в `CANDIDATE_FREEZE.json`; финализатор архивирует его внутрь Evidence ZIP и только затем создаёт schema-4 `release-manifest.json`.

Аудитор должен потребовать одновременно:

- annotated tag `v0.5.0-rc.2` на чистом exact commit/tree;
- совпадающие hashes Source/Portable/Setup/Extension, Bridge, Probe, patched Handy, config и всех схем;
- exact Handy upstream commit/tree и patch SHA-256 `09382c904045de28a25540e66bad58c29ad066605549de9b48fd6a12711f6a01`;
- exact clean-wrapper patched Handy SHA-256 `96679925b012697e3e9908fecc4452a5531ba6ba1b19546342ea7119d6041b6c` (48 686 080 bytes, version 0.9.4, `NotSigned`);
- immutable physical run records schema 2.0 с session-HMAC и реальными Handy lifecycle events;
- объективные Probe target deltas и foreground trace;
- web comparison с не менее чем 55 normal successes, 5 expected failures и 5 reviewed synthetic screenshots;
- rollback исходного Handy/settings и последующий final restore exact candidate;
- locator/hash-bound карту ровно P0-01..P0-40;
- final acceptance report 40 PASS, 0 fail, 0 not-evaluated и связанный hash-chain ledger;
- schema-4 `release-manifest.json` и полный `FILE_HASHES.sha256`.

Нулевые выборки, CLI-only результаты, нажатия кнопок, duplicate/late/unbound events и смешанные candidate identities не имеют authority. Setup и patched Handy остаются unsigned owner-local artifacts. Handy build не заявлен byte-reproducible между разными абсолютными checkout paths; freeze должен ссылаться только на hash `966799…1b6c`. Evidence не должен содержать пользовательский текст, bearer token, DPAPI blob, cookies, browser profile или защищённые backups.
