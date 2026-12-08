# Откат и восстановление кандидата

Полный release drill выполняется на точных хэшах:

1. остановить только candidate-owned companion/Edge процессы;
2. восстановить byte-exact исходный подписанный Handy и исходные settings/hotkeys;
3. удалить candidate Native Messaging registration и unpacked extension;
4. удалить companion, сохранив защищённый backup вне публичных артефактов;
5. физически проверить обычную русскую диктовку и отсутствие translated automation;
6. установить тот же frozen Setup, восстановить patched Handy/settings/effective hotkey;
7. выполнить по одной реальной web и ordinary вставке;
8. проверить финальный желаемый state и exact hashes.

Откат считается PASS только при наличии hash-bound rollback report. Его итог и идентичность восстановленных/повторно установленных файлов находятся в отдельном post-freeze Evidence ZIP; сам этот документ не подменяет живую проверку.
