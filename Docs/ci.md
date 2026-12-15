# CI/CD

Workflow: `.github/workflows/build.yml`. Запускается на push в `release`, PR в `release` и вручную через Actions → Unity Android CI → Run workflow. Используется облачный `ubuntu-22.04`, официальный Unity CLI и Editor 6000.6.5f1 с Android-модулями.

15.12.2026: реальный [run 49586179307](https://github.com/splittech/pudge-wars-ar/actions/runs/49586179307) ветки `codex/laboratory-completion-20261215`, commit 313c38b, прошёл checkout/LFS/NuGet/подготовку runner/установку CLI и Editor, но завершился failure на Activate Personal license. Тесты и Android build не запускались. Пользователь попросил пока оставить облачную активацию заблокированной. Успешный CI и отрицательные прогоны не считаются выполненными.

`Scripts/ci/Protect-UnityLog.ps1` очищает служебные accessToken/password/username/serial/manualLicenseFile и Authorization Bearer из Unity-логов перед публикацией. Очистка выполняется в finally локального CI-скрипта и отдельным always-шагом workflow; при ошибке очистки artifact upload не выполняется. Проверка очистки использует синтетические значения, не настоящие учётные данные.

Общая точка запуска тех же проверок локально:

```powershell
./Scripts/ci/Run-UnityChecks.ps1
```

Требуются Unity CLI, Unity 6000.6.5f1 с Android Build Support (SDK, NDK, OpenJDK), активированная лицензия, Git LFS и .NET SDK 10. Скрипт восстанавливает закреплённый NuGetForUnity CLI 4.5.0 и зависимости из `Assets/packages.config`, запускает EditMode и только после успешного непустого NUnit-отчёта собирает Development APK. Для NuGetForUnity, собранного под .NET 9, на время восстановления разрешён переход на установленный .NET 10.

`-TestsOnly` пропускает сборку. `-SkipRestore` допустим после отдельного восстановления зависимостей. Скрипт возвращает ошибку при неуспешном завершении внешней команды, отсутствии отчёта или провале тестов.

- Отчёт: `Artifacts/editmode.xml`.
- APK: `Builds/Android/pudge-wars-ar.apk`.
- Логи Unity: `Artifacts/EditMode.log`, `Artifacts/Android.log`.
- Сборка: `Game.Editor.CiBuild.BuildAndroid`, IL2CPP, ARM64, Development, debug-подпись. Включённые сцены берутся из EditorBuildSettings, первой должна быть Boot Scene. Локальные настройки сборки восстанавливаются в `finally`.

## Активация облачного раннера

Используется экспериментальный импорт Personal `.ulf` отдельным запуском Unity Editor. Тесты и Android-сборка остаются на официальном Unity CLI. Проверка 12.12.2026: последний реальный run завершился ошибкой Activate Personal license (experimental); успешная активация не подтверждена. Переносимость локальной лицензии не гарантируется. Он основан на идее [активации Personal из документации GameCI](https://game.ci/docs/github/activation/), но GameCI Actions и Docker в этом workflow не используются.

### Что сделать перед первым запуском

1. В Unity Hub войти в аккаунт с Personal и проверить лицензию в Settings → Licenses. Если лицензии нет, добавить бесплатную Personal через Add. Не возвращать и не удалять действующую локальную лицензию ради проверки.
2. Найти `C:\ProgramData\Unity\Unity_lic.ulf`. Это скрытый системный каталог. Если файла нет, не создавать фиктивный файл: активация в Hub не всегда создаёт `.ulf`, тогда этот эксперимент пока запустить нечем.
3. Открыть репозиторий GitHub → Settings → Secrets and variables → Actions → New repository secret. Добавить:
   - `UNITY_LICENSE` — полное текстовое содержимое `.ulf`, без Base64 и дополнительных кавычек.
   - `UNITY_EMAIL` — почта того же аккаунта Unity.
   - `UNITY_PASSWORD` — пароль этого аккаунта Unity.
4. Старый `UNITY_CI_SERIAL` больше не используется и может быть удалён. Не коммитить `.ulf` и не присылать пароль или файл в чат.
5. Закоммитить workflow, `Scripts/ci/`, `.config/dotnet-tools.json`, `Assets/Game/Scripts/Editor/CiBuild.cs` и `.meta`, а также необходимые исходники проекта. Отправить в ветку `release`. Для ручного запуска `workflow_dispatch` файл должен также присутствовать в default branch репозитория.
6. Открыть Actions → Unity Android CI → Run workflow → выбрать `release`. Push и PR в `release` также запускают проверку автоматически.
7. Проверить шаг Activate Personal license (experimental), затем тесты и сборку. После успешного запуска скачать `android-<run_id>-<attempt>` в Artifacts; APK находится в `Builds/Android/` внутри архива.

Скрипт `Scripts/ci/Activate-PersonalLicense.sh` импортирует файл через `-manualLicenseFile`, затем запускает пустой проект с учётными данными и проверяет `unity license status`. Любой неуспех останавливает job до тестов. Нет `|| true`, маскирующего ошибку активации. Вход через Editor не является входом `unity auth login`; CLI использует уже установленную машинную лицензию.

Файл, пробный проект и сырые логи активации находятся в `$RUNNER_TEMP`, не публикуются и очищаются через `always()`. Personal не возвращается командой для серийных лицензий; временная машина уничтожается GitHub. Удаление локального файла не является возвратом серверной активации. Лимиты/состояние лицензии проверяются в Unity при соответствующей ошибке. Локальная лицензия разработчика этим workflow не изменяется.

Если активация упала, не считать это ошибкой тестов и не обходить её проверку. Нужно проверить наличие настоящего `.ulf`, совпадение аккаунта и доступность его входа; переносимость Personal на свежую Linux-машину может оказаться ограничением данного подхода. Реальный успешный прогон после настройки секретов остаётся обязательной приёмкой.

Проверка изменений 01.12.2026: actionlint 1.7.12 и `bash -n` прошли; защитный отказ локального запуска скрипта проверен. Локальная активация не выполнялась. C# не менялся, повторные Unity-тесты и сборка для этого изменения не запускались.

## Проверки и артефакты

Checkout скачивает LFS, затем выполняются `git lfs fsck`, восстановление закреплённого NuGet CLI и пакетов до первого импорта Unity. UPM использует `Packages/packages-lock.json`; после сборки проверяется отсутствие изменений файлов зависимостей. CLI устанавливается официальным установщиком из stable-канала, его фактическая версия записывается в метаданные. Сторонние Actions закреплены полными SHA.

EditMode и APK последовательно выполняются в одном job, чтобы использовать одну установку Editor и одну активацию. После провала тестов APK не собирается. Android APK предназначен для ручной установки и подписан debug-ключом временного runner; это не релиз для магазина, debug-ключ между запусками не сохраняется.

Artifact `android-<run_id>-<attempt>` хранит XML, логи, `build-metadata.json` и APK 30 дней. При провале публикуются уже созданные отчёты, но job остаётся ошибочным. Метаданные содержат реальный checkout commit (для PR это merge commit), source SHA, ссылку на run, версии Unity/CLI и UTC. Это доставка тестовой сборки через Actions; публикация в Google Play не настроена.

Внешние fork PR не исполняются с секретами: отдельный job выдаёт ошибку о необходимости доверенного запуска, основной пропускается. После ревью сопровождающий переносит изменения в ветку этого репозитория и запускает обычную проверку. Не использовать `pull_request_target` для запуска кода PR с секретами.

После настройки лицензии выполнить успешный workflow, скачать artifact и проверить установку APK. В отдельной тестовой ветке проверить падение теста и сборки: job должен завершиться ошибкой, APK после неуспешных тестов отсутствовать, доступные отчёты сохраняться. Эти реальные GitHub-прогоны пока не выполнены; локальная проверка их не заменяет. ARCore и LAN/Wi-Fi остаются ручной приёмкой.

Локальная проверка 30.11.2026: NuGet restore прошёл; EditMode 569/569 Passed; `unity build --target Android --execute-method Game.Editor.CiBuild.BuildAndroid` завершился с кодом 0 и создал APK 96 644 549 байт с `lib/arm64-v8a/libil2cpp.so`. Actionlint 1.7.12 проверил workflow без ошибок (без дополнительных shellcheck/pyflakes). Проверка обработки отчётов с подменой внешнего CLI подтвердила отказ при Failed, пустом или отсутствующем NUnit XML. В логе локальной сборки есть предупреждение о проверке подписи LicensingClient; оно не помешало успешной сборке.

## Проверка ЛР 8, 12.12.2026

EditMode: 650/650 Passed; actionlint 1.7.12: exit 0 (без shellcheck/pyflakes). Шесть fixtures Scripts/ci/Test-UnityChecks.ps1 проверяют запрет сборки после неуспешных тестов и сохранение ошибки build. Это локальная подмена CLI; реальные негативные GitHub-прогоны ещё открыты.

Read-only API подтвердил доступность workflow и имена трёх секретов. Последний [run 46477228969](https://github.com/splittech/pudge-wars-ar/actions/runs/46477228969) остановился на активации лицензии. Значения секретов не читались и не менялись. Метаданные теперь записываются перед активацией. Подробные доказательства и локальные артефакты: [Lab08](Reports/Labs/Lab08/README.md).

Финальная локальная Android-сборка ЛР 8: exit 0, IL2CPP ARM64 Development APK 80 324 257 байт, apksigner verify Passed (v2), SHA256 4434F1ECEE653CE9A8DDC9B3547A7F8E25380DB42CD70A93FD269F34C20518C3. [Manifest](Reports/Labs/Lab08/raw/build-manifest.json). adb devices -l пуст; установка не проверена. Локальное предупреждение LicensingClient has failed validation не помешало build и не заменяет облачную активацию.
