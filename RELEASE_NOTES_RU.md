# Release Notes

## 0.5.0-rc.1 — acceptance-integrity candidate

- authority физической приёмки перенесена с кнопок оператора на HMAC-связанные события реального lifecycle patched Handy и объективный target delta Insertion Probe;
- duplicate, late, spoofed, unbound и mixed-candidate evidence отклоняются fail-closed;
- run records, physical report, ledger, candidate freeze, P0 gate map и final manifest получили строгие schema v2/v4;
- предварительный пакет создаёт только `candidate-package-manifest.json` с `release_authority=false`; `release-manifest.json` появляется исключительно после доказанных P0 40/40;
- синхронизированы native/Setup/extension версии `0.5.0-rc.1` / `0.5.0.1`;
- Handy patch дополнен acceptance-only current-user IPC без сохранения текста и прошёл 136/136 Rust tests на exact upstream 0.9.4;
- до freeze/live acceptance кандидат не объявляется `DELIVERED_OWNER_RC`.

## Исторические preview и baseline

## 0.5.0-alpha.3 — Google Web performance preview

- выбранный Google Translate Web заранее прогревается в изолированном headless Edge при запуске приложения, без отправки пользовательского текста;
- прежний двухминутный idle-default безопасно обновляется до одного часа с резервной копией конфигурации;
- плановая ротация после 50 запросов пересоздаёт только непостоянный browser context, сохраняя прогретый процесс Edge; integrity failure по-прежнему закрывает runtime полностью;
- частый 100-миллисекундный опрос результата заменён ожиданием целевых DOM-мутаций с ограниченной контрольной проверкой;
- неизменны 650 мс стабилизации, exact source readback, rendered `ru → en`, current-generation mutation, однозначный primary result и независимый DOM witness;
- metadata-only журнал получил отдельные длительности запуска runtime, подготовки страницы, очистки, ввода, проверки языков, ожидания результата и witness;
- `alpha.2` superseded; версия остаётся preview и не наследует RC-статус замороженного кандидата.

## 0.5.0-alpha.2 — UX-preview

- `alpha.1` superseded: устранён цикл «Завершить настройку», который ошибочно связывал обычное подключение preview с физической RC-приёмкой;
- настройки, готовность и расширенная проверка объединены в одном окне;
- добавлен onboarding-first главный экран по выбранному визуальному варианту;
- автозапуск включён по умолчанию в Setup и управляется из приложения;
- запуск вместе с Windows остаётся тихим в области уведомлений, а ручной повторный запуск открывает уже работающий экземпляр;
- после установки первое главное окно открывается видимо, без скрытого технического процесса;
- отдельный пустой Owner Acceptance Wizard заменён встроенной понятной проверкой с заполненным начальным состоянием и безопасными сообщениями об ошибках;
- защищённая проверка Google Translate Web сохраняется только для текущей версии приложения и остаётся валидной после штатного закрытия простаивающего изолированного Edge;
- SHA-256 анализа Handy нормализуется до канонического регистра, поэтому уже найденная безопасная конфигурация больше не отображается как «Handy не найден»;
- три шага обычного подключения больше не зависят от физической RC-приёмки: после безопасного dry-run и проверки endpoint главный экран переходит в состояние «Подключение завершено»;
- физическая release-проверка в alpha явно помечена как недоступная и не блокирует обычную работу preview;
- добавлен фирменный значок приложения;
- версия является preview и не наследует RC-статус замороженного кандидата.

## 0.4.0-rc.5 — замороженный closeout baseline

Кандидат закрывает путь owner acceptance, freeze и rollback поверх alpha.2:

- pre-live `rc.1` superseded: защищённый backup теперь корректно применяет current-user SID в `icacls`, восстанавливается после незавершённой попытки и безопасно читает отсутствующее startup-значение;
- pre-live `rc.2` superseded: uninstall сначала выполняет bounded retry удаления exact owned tree и только после успеха убирает registry registration, исключая частичное удаление при кратковременной блокировке EXE;
- pre-live `rc.3` superseded: expected cancellation/timeout records сохраняют pinned runtime identity, а их ledger использует `completed`, не смешивая успешную negative-проверку с обычным translation outcome `success`;
- pre-live `rc.4` superseded: run-record schema и validator принимают и строго проверяют полную Playwright runtime identity с pinned 1.61.0, lock SHA-256 и driver version;

- Google Translate Web работает только через native isolated Playwright/Edge consumer DOM с browser input, exact source readback, rendered-language checks, strict current-generation result и независимым DOM witness;
- URL-state source route удалён из production; extension остаётся local-only;
- добавлены current-user acceptance IPC, expiring token, bounded fault injection, immutable metadata-only run records и readiness, привязанная к exact report;
- Owner Acceptance Wizard проверяет physical hotkeys, exactly-one insertion, ordinary flow, local provider, fail-closed families и external targets;
- Insertion Probe проверяет sentinel/focus/duplicate/late insertion без сохранения текста;
- Setup получил точный non-interactive current-user lifecycle с autostart off;
- web evidence теперь обязано совпадать с full frozen Source/Portable/Setup/Extension/Bridge/Handy/config identity и сохраняет только synthetic screenshots;
- добавлены `New-CandidateFreeze.ps1`, защищённый owner backup и `Finalize-OwnerRelease.ps1` с картой 40 P0;
- release manifest schema v3 разделяет owner release и distribution status;
- fresh patched Handy собран из точного v0.9.4: Cargo 132/132, frontend lint/build и Tauri release build PASS.

Setup и patched Handy остаются unsigned; autostart выключен. Итог физической приёмки и rollback не вшиваются задним числом в production packages, а публикуются в отдельном hash-bound Evidence ZIP и финальном manifest.
