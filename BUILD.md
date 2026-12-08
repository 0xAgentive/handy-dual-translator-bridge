# Build, package, freeze и finalization

Проверенная среда: Windows x64, .NET SDK 8.0.422, Node.js 24.16.0, npm 11.13.0. End-user runtime self-contained; установленный Edge используется через channel `msedge`, browser binary не упаковывается.

Базовые команды:

    powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\test.ps1
    powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\build.ps1
    powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\package.ps1

Exact Handy 0.9.4 из чистого upstream checkout собирается воспроизводимым wrapper:

    powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\Build-PatchedHandy.ps1 `
      -SourceRepository <clean-upstream-v0.9.4-checkout> `
      -OutputPath .\dist\frozen-inputs\handy-0.9.4-patched-0.5.0-rc.1.exe

Скрипт сам проверяет commit/tree/patch hash, запускает Rust/frontend проверки и корректно восстанавливает кириллические user paths после Visual Studio DevShell. Необязательный `-CargoTargetDirectory` позволяет безопасно переиспользовать build cache.

`build.ps1` использует locked restore, single-file compression и отделяет PDB. `package.ps1` дважды строит Setup и требует одинаковый hash, создаёт deterministic ZIP, выполняет clean extraction, exact-payload comparison и secret scan. Результат до приёмки называется только `candidate-package-manifest.json` и содержит `release_authority=false`.

После окончательного чистого commit и annotated tag создаётся freeze:

    powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\New-CandidateFreeze.ps1 `
      -Version 0.5.0-rc.1 `
      -HandyPatchedPath <exact-patched-handy.exe> `
      -OriginalHandyPath <original-signed-handy.exe> `
      -OriginalSettingsPath <original-settings.json>

Freeze требует exact Source/Portable/Setup/Extension, extracted Bridge/Probe/config, patched/original Handy, original settings, полный schema inventory, clean HEAD и annotated tag. Hash предварительного package manifest также входит в freeze.

После freeze production artifacts не пересобираются. Web comparison, физическая acceptance и rollback выполняются только на этих байтах. Любая production-правка означает новый `rc.N`.

`Finalize-OwnerRelease.ps1` принимает physical report/records/ledger, web comparison, rollback report, curated evidence и locator-bound карту P0-01..P0-40. Только при полном 40/40 он архивирует предварительный manifest внутрь Evidence ZIP, создаёт final schema-4 `release-manifest.json` и пересчитывает `FILE_HASHES.sha256`.
