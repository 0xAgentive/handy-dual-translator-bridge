# Риски web-автоматизации

Consumer Google Translate — внешний UI, а не стабильный API. Возможны изменения DOM, локализации, consent/CAPTCHA/unusual-traffic/sign-in gates, network outage и задержка result stabilization.

Контроли:

- отдельный headless Edge без user profile и внешнего debug port;
- один bounded request, deadline/cancellation, максимум одна безопасная recovery attempt;
- exact source readback, rendered languages, один primary target result;
- отдельный witness и current-generation marker/hashes;
- reset/recycle/idle shutdown и kill switch;
- synthetic-only screenshot/DOM evidence;
- fail-closed без обхода gates, evasion или provider fallback.

Playwright transport и consumer layout всё равно остаются хрупкой зависимостью. Даже успешный nonempty result не является доказательством корректности без readback, language, witness, focus и provenance checks.
