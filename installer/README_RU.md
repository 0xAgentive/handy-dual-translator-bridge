# Графический установщик

`scripts/build-installer.ps1` собирает небольшой per-user WinForms bootstrapper на системном .NET Framework и встраивает payload ровно один раз. Пользовательский runtime приложения остаётся self-contained.

Поддерживаются Install/Repair/Uninstall, транзакционная замена с rollback, HKCU Native Messaging registration, per-user startup с явным opt-out, сохранение пользовательских данных при обычном удалении и отдельное подтверждение их полного удаления. Reparse/junction-деревья не удаляются рекурсивно; ownership проверяется по marker и registry.

Setup не изменяет settings/binary Handy и не устанавливает extension в основной профиль браузера. Эти действия требуют отдельного backup/preflight/подтверждения в приложении.

Текущая идентичность Setup — `0.5.0-rc.1`, file version `0.5.0.1`. Setup остаётся `NotSigned`; это допустимо только для owner-local acceptance с явным согласием. Code signing и clean-account distribution matrix — отдельные distribution gates.
