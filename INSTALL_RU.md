# Установка кандидата 0.5.0-rc.1

Основной артефакт — `Handy-Dual-Translator-Bridge-0.5.0-rc.1-Setup.exe`.

1. Сверьте SHA-256 по `FILE_HASHES.sha256`. Setup и patched Handy неподписаны; продолжайте только при осознанном согласии владельца.
2. Запустите Setup от обычного пользователя. Каталог по умолчанию: `%LOCALAPPDATA%\HandyDualTranslatorBridge`.
3. Опция запуска вместе с Windows включена по умолчанию. Она использует только `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` текущего пользователя и доступна также в главном окне.
4. После установки откроется единое главное окно. Нажмите «Проверить перевод»: тест использует только синтетическую фразу.
5. В разделе Handy сначала выполните dry-run. Изменение settings и замена Handy разрешены только после backup, endpoint preflight и отдельного подтверждения.
6. Для финального owner-RC выполните встроенную расширенную приёмку на exact frozen candidate; обычная кнопка проверки не создаёт release-authority.

Setup сам не меняет Handy binary/settings и не устанавливает extension в основной браузерный профиль. Сценарий `--install-current-user <каталог>` включает автозапуск; для явного отказа используйте `--install-current-user <каталог> --no-startup`.

До появления schema-4 `release-manifest.json` с P0 40/40 пакет считается кандидатом, ожидающим физическую приёмку.
