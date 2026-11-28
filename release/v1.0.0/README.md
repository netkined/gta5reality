> ⚠️ **ВНИМАНИЕ (2026-11-28): эта сборка НЕ работает в игре.** DLL v1.0.0 ссылается на сборки .NET Core (`System.Private.CoreLib`), и SHVDN отклоняет её загрузку (`Dependency load failure` в `ScriptHookVDotNet.log`). Используйте исправленную сборку из [`release/v1.0.1/`](../v1.0.1/README.md) (тег `v1.0.1`).

# Living Los Santos v1.0.0 — готовые файлы

Это готовая к установке сборка мода (**не тестировалась в игре**, см. основной README.md).

| Файл | Что это |
|---|---|
| `LivingLosSantos.dll` | сам мод (56 КБ) |
| `LivingLosSantos.ini` | конфигурация (обязательно рядом с DLL) |
| `build-manifest.json` | sha256 сборки и способ сборки |

## Установка
1. `dinput8.dll` (ScriptHookV, под вашу версию игры) — в корень игры.
2. `ScriptHookVDotNet.dll` и `ScriptHookVDotNet3.dll` — в корень игры (или `scripts\`).
   На играх ≥ 1.0.3258.0 нужна свежая nightly-сборка SHVDN, официальный v3.6.0 падает.
3. Создайте папку `scripts\` в корне игры, если её нет.
4. Скопируйте `LivingLosSantos.dll` и `LivingLosSantos.ini` в `scripts\`.
5. В игре: F8 — вкл/выкл мода, F9 — отладочный оверлей. Лог: `scripts\LivingLosSantos.log`.

SHA-256:
```
7d7820625e11a1d206506333f0d346f96efdddcd68e9bc53034338d85bb15fa9  LivingLosSantos.dll
93627bfe64f285052f197c2716606870f972d2a5378ca3fd806dfda5c66a7ed2  LivingLosSantos.ini
```

Удаление — просто удалите оба файла из `scripts\`.
