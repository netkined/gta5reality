# Living Los Santos v1.0.1 — готовые файлы

Это готовая к установке сборка мода (**не тестировалась в игре**, см. основной README.md).
Исправляет фатальный дефект v1.0.0: та DLL ссылалась на сборки .NET Core, и ScriptHookVDotNet логировал `Dependency load failure` (сборка `System.Private.CoreLib` не загружалась в .NET Framework 4.8). v1.0.1 скомпилирован только против эталонных сборок .NET Framework 4.8.

| Файл | Что это |
|---|---|
| `LivingLosSantos.dll` | сам мод, сборка 1.0.1.0 (56 КБ) |
| `LivingLosSantos.ini` | конфигурация (обязательно рядом с DLL) — без изменений относительно v1.0.0 |
| `build-manifest.json` | sha256 сборки и способ сборки |

## Установка
1. `dinput8.dll` (ScriptHookV, под вашу версию игры) — в корень игры.
2. `ScriptHookVDotNet.dll` и `ScriptHookVDotNet3.dll` — v3.7.0-nightly.206 или новее (на играх ≥ 1.0.3258.0 официальный v3.6.0 падает).
3. Создайте папку `scripts\` в корне игры, если её нет.
4. Скопируйте `LivingLosSantos.dll` и `LivingLosSantos.ini` в `scripts\` (при обновлении с v1.0.0 — достаточно заменить только `LivingLosSantos.dll`, `LivingLosSantos.ini` не менялся).
5. В игре: F8 — вкл/выкл мода, F9 — отладочный оверлей. Лог: `scripts\LivingLosSantos.log`; ошибки загрузки ищите в `ScriptHookVDotNet.log` в корне игры.

SHA-256:
```
8a33c4f4e07688d7c3a929d9b79cc286e9e11c450a9e7e382e96792b6d6af677  LivingLosSantos.dll
93627bfe64f285052f197c2716606870f972d2a5378ca3fd806dfda5c66a7ed2  LivingLosSantos.ini
```

Состав ссылок сборки (проверяется автоматически в `tools/build.py`): `mscorlib 4.0.0.0`, `System.Core 4.0.0.0`, `System.Windows.Forms 4.0.0.0` (токены .NET Framework `b77a5c561934e089`), `ScriptHookVDotNet3 3.6.0.0` (в игре привязывается к установленной nightly через resolver SHVDN по имени и мажорной версии).

Удаление — просто удалите оба файла из `scripts\`.
