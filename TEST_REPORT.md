# Test Report — 0.5.0-rc.1 work-in-progress

Дата: 2026-08-11. Этот файл различает уже выполненные проверки и обязательные проверки окончательных frozen bytes. Он не подменяет owner acceptance report.

## Подтверждено на текущем исходном дереве

- acceptance-integrity handoff v4 verified and imported from exact donor;
- strict native contract: 65/65 PASS;
- extension contract: 21/21 PASS;
- semantic evidence validator self-test: 2 valid records and 2 ledger entries accepted, 4 invalid records rejected;
- security source scan: repository 0 violations, 2 positive-scope fixtures accepted, 11 forbidden fixtures rejected;
- secret scan: 242 files, 0 violations;
- все JSON-схемы синтаксически валидны; runtime/schema authority tests PASS;
- Handy patch применяется к exact upstream commit/tree, `git apply --check` и `git diff --check` PASS;
- exact patched Handy Rust tests: 136/136 PASS;
- Handy Bun frozen install, ESLint, frontend production build и Tauri release build: PASS;
- exact clean-wrapper patched `handy.exe`: 48 686 080 bytes, SHA-256 `96679925b012697e3e9908fecc4452a5531ba6ba1b19546342ea7119d6041b6c`, version 0.9.4, `NotSigned`;
- patch SHA-256: `09382c904045de28a25540e66bad58c29ad066605549de9b48fd6a12711f6a01`;
- production .NET projects synchronized to `0.5.0-rc.1` / file version `0.5.0.1`; dependency versions не менялись.
- locked production build: PASS;
- preliminary package rehearsal: reproducible Setup, deterministic ZIP, clean extraction, exact payload, packaged validator и secret scan PASS.
- independent clean-worktree `Build-PatchedHandy.ps1` verification: PASS; first manual build from another absolute checkout had a different hash at the same size, so cross-path Handy byte reproducibility is not claimed.

## Ещё требуется на окончательных байтах

- окончательный повтор `scripts/package.ps1` после последнего documentation/hash update;
- clean commit, annotated tag `v0.5.0-rc.1` и `CANDIDATE_FREEZE.json`;
- live Google Web comparison на exact frozen inputs;
- current-user install/repair/uninstall/final-install;
- физический microphone → Handy → translation → exactly-one insertion, ordinary dictation и fail-closed families;
- rollback исходного Handy/settings и final restore exact candidate.

Предварительная упаковка создаёт `candidate-package-manifest.json` schema 1.0 без release-authority. Итоговый `release-manifest.json` schema 4.0 допустим только после полного P0 40/40. До этого текущий статус — candidate awaiting owner acceptance, а не `DELIVERED_OWNER_RC`.
