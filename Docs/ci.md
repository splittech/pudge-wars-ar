# Android CI на Windows

[Unity Android CI](https://github.com/splittech/pudge-wars-ar/actions/workflows/build.yml) запускается вручную, при push в `release` и для внутренних PR в `release`. Обычный push в рабочую ветку не запускает сборку. Конфигурация находится в [.github/workflows/build.yml](../.github/workflows/build.yml).

## Подготовка ПК

- Windows x64, Windows PowerShell 5.1, Git с LFS и Credential Manager, .NET SDK 10 и Unity CLI в PATH.
- Unity 6000.6.5f1 с Android Build Support, SDK, NDK и OpenJDK. Войдите в Unity Hub и активируйте Personal под тем же пользователем Windows. Workflow проверяет локальную лицензию. Загрузка .ulf и секреты UNITY_LICENSE, UNITY_EMAIL, UNITY_PASSWORD больше не используются.
- Распакуйте официальный Windows x64 runner из [настроек репозитория](https://github.com/splittech/pudge-wars-ar/settings/actions/runners) в отдельный каталог `C:\Dev\PudgeRunner`. На текущем ПК пакет уже установлен. Для другого пути передайте скрипту `-RunnerDirectory`. Регистрацию выполняет скрипт.
- Git Credential Manager должен вернуть для github.com учётные данные администратора репозитория с доступом к регистрации runner и чтению настроек Actions. Скрипт получает временный токен регистрации и удаляет его из окружения перед запуском listener.

## Ручной запуск

1. Проверьте ветку, код и очередь Actions. Запустите из корня проекта в PowerShell.

```powershell
powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File .\Scripts\ci\Start-Runner.ps1
```

2. Дождитесь `Listening for Jobs`. Оставьте терминал открытым. На странице [Unity Android CI](https://github.com/splittech/pudge-wars-ar/actions/workflows/build.yml) нажмите **Run workflow**, выберите доверенную ветку с новой версией workflow и подтвердите запуск. Для ЛР 8 используйте `codex/laboratory-completion-20261215`.
3. Проверьте задачу **EditMode and Android ARM64 APK** и скачайте артефакт на странице запуска. Статус задачи определяет GitHub. Нулевой код выхода listener возможен и при провале сборки.
4. После одной задачи runner снимается с регистрации, в том числе при ошибке. Перед повтором запустите скрипт снова. Для автоматических триггеров запустите его до push или открытия PR.

Параметр `-CheckOnly` проверяет наличие файлов, команд, политику внешних PR и очередь без регистрации. При непустой очереди проверьте задания, отмените только ненужные и заново запланируйте доверенный запуск после подключения. Если процесс остановлен до получения задания, проверьте регистрацию в Settings → Actions → Runners. Для уже зарегистрированного одноразового runner после проверки очереди можно возобновить ожидание через `C:\Dev\PudgeRunner\run.cmd` из каталога runner.

## Ограничения безопасности

Репозиторий публичный. В Settings → Actions → General требуется одобрение всех внешних авторов. В текущем workflow внешние PR получают отказ на GitHub-hosted машине. Сам PR может менять workflow, поэтому не одобряйте выполнение непроверенного кода. Runner принимает первое подходящее задание и имеет права пользователя Windows. Проверка очереди не гарантирует, что следующая задача принадлежит вам. Регистрация одноразовая, однако время ожидания задания не ограничено. Остановите ожидание через Ctrl+C, если запуск отложен.

Используйте доверенный ПК и отдельный рабочий каталог. Параметр `--ephemeral` снимает регистрацию, но файлы в `_work` и `_diag` остаются на диске. Checkout очищает рабочую копию перед сборкой. Не храните в ней личные файлы. Системная политика PowerShell не меняется. Для процессов задания действует `RemoteSigned`.

## Проверка и результаты

Checkout с Git LFS → проверка инструментов и лицензии → восстановление NuGetForUnity → EditMode → непустой успешный NUnit XML → Android IL2CPP ARM64 Development APK → проверка файлов зависимостей. Используется [Run-UnityChecks.ps1](../Scripts/ci/Run-UnityChecks.ps1). Сборка с debug-подписью предназначена для испытаний.

Артефакт `android-<run_id>-<attempt>` хранится 30 дней. Содержит метаданные коммита, XML, очищенные логи, при успешной сборке APK и SHA256. При ошибке тестов сборка пропускается. После успешной подготовки и очистки логов публикуются доступные отчёты. При раннем отказе артефакта может не быть. Не публикуйте сырые журналы runner.

Для локальной проверки обработки ошибок выполните `powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File .\Scripts\ci\Test-UnityChecks.ps1`. Скрипт имитирует ответы CLI. Для приёмки ЛР 8 нужны реальный успешный запуск, установка APK на Android и отдельные проверки отказов тестов и сборки.

## История перехода

[Облачная попытка](https://github.com/splittech/pudge-wars-ar/actions/runs/49586179307) остановилась на импорте Personal. [Первый Windows-запуск](https://github.com/splittech/pudge-wars-ar/actions/runs/50063008905) прошёл checkout, затем PowerShell заблокировал временный скрипт до проверки лицензии. Для следующего запуска добавлена политика RemoteSigned на уровне задания.
