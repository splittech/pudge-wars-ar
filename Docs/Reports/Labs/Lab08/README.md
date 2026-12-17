# ЛР 8 — профилирование и Android CI

Актуализация 17.12.2026: итоговый локальный Android ARM64 IL2CPP APK собран успешно после 660/660 EditMode Passed; [параметры и SHA256](../Acceptance20261217/android-build.json). Подпись APK проверена. Облачный CI не перезапускался по указанию пользователя; установка на Android остаётся открытой.

12.12.2026. Рабочая копия без нового commit. Полная локальная матрица выполнена; успешный облачный run и установка на Android остаются открытыми.

## Реализация

Load-стенд принимает `--loadlab-hz 10|20|30|60` и `--loadlab-packing float|half`; handshake проверяет совпадение настроек. Симуляция и движения наблюдателей остаются 30 Гц. Публикация имеет отдельную частоту, на 60 Гц допустимо повторение состояния между тиками. CSV различает configured rate, фактические публикации сервера и суммарные доставки снимков клиенту (включая initial state после AOI). Это разные величины, deliveries/s не выдаются за частоту одного объекта.

LoadTargetNet использует собственную сериализацию позиции: две координаты занимают 8 байт в float и 4 в half. В initial state дополнительно передаётся index, в каждом снимке — bool формата и время double. Начальный payload тела компонента: 21 против 17 байт; служебные поля Mirror/transport идут отдельно. Экономия не составляет 2× для всего трафика. Обычные герои/крюки сохраняют float. Протокол 20.

Half допускает [-100;100] на ось. Максимальная ошибка по оси 0,03125, Euclidean-бюджет 0,045 ед.; NaN/Infinity и выход за область запрещены на обоих концах. AOI считает исходные float. Ошибка упаковки измеряется на сервере до отправки; у клиента без исходного float она N/A.

RuntimePerformanceWindow добавлен обоим recorder: FPS по сумме unscaled frame time, Main Thread через ProfilerRecorder (ns → ms), GC Allocated In Frame (bytes/frame). При отсутствии валидного счётчика — N/A. Warmup не входит в окно измерения. LoadTestRecorder также подписывается на транспортные payload callbacks; bytes/batches не называются UDP-пакетами. Источник указан явно. Headless FPS фиксируется 60 независимо от sendRate через override ConfigureHeadlessFrameRate. Main Thread включает ожидание кадра; это не активное CPU-время и не доказательство производительности Android AR. Предварительный прогон с базовым Mirror (FPS=sendRate) остановлен; его CSV сохранены отдельно в raw/preliminary-headless-capped и исключаются из итоговой матрицы.

## Матрица

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File Docs/Reports/Labs/Lab08/Run-Matrix.ps1 -Series all
powershell -NoProfile -ExecutionPolicy Bypass -File Docs/Reports/Labs/Lab08/Analyze.ps1 -InputDirectory Docs/Reports/Labs/Lab08/raw/local-loopback -OutputPath Docs/Reports/Labs/Lab08/summary.csv
```

Перед запуском собрать новый development Player методом Game.Editor.LoadTestSceneBuilder.BuildWindows с активным Win64. Старый Player протокола 18 из ЛР 5 не содержит новых счётчиков/упаковки и не подходит.

Baseline: 10/25/50/100 целей × 10/20/30/60 Гц, float/all (16 конфигураций). Затем half/all при 100/30, distance/grid с float при 100/30, итог half/grid. Всего 20 конфигураций, каждая dedicated + 10 отдельных клиентов, 10 с прогрева + ≥60 с × 3. Ожидаемая длительность полной матрицы — около 80 минут, без сборки/анализа. `-Series packing|aoi|combined|baseline` позволяет выполнять серии отдельно. Параметры неизменны внутри повтора. Скрипт копирует только новые CSV в raw/local-loopback; ClientSeconds <210 — только smoke и не считается полной серией.

Анализатор группирует build/seed/count/AOI/radius/interval/rate/packing, требует десять клиентов с тремя полными повторами и сравнивает упаковку/AOI только с float/all той же частоты/нагрузки. Неполные серии не дают коэффициента выигрыша. Mean CPU/GC/FPS и transport batches сохраняются отдельно. Данные прежнего ЛР 5 нельзя подставлять в новую матрицу.

## Автоматические проверки

Первый прогон: 648/648. После добавления проверки реального сериализатора: **650/650 EditMode Passed**, [XML](raw/editmode.xml). HalfArenaTests проверяет 20 000 координат, точные границы, невалидные исходные и wire-значения, размер и round-trip реального LoadTargetNet initial state. Один запуск Editor аварийно завершился при старте Unity BuildReportRestService/HttpListener до тестов; [контекст](raw/startup-crash.txt). Повтор с явным project path и -nographics прошёл успешно. Это не было ошибкой теста и не скрыто старым XML.

CI guard проверен скриптом `Scripts/ci/Test-UnityChecks.ps1`: ненулевой exit тестов, Failed/пустой/отсутствующий XML не запускают build; ошибка build сохраняет неуспех; positive fixture допускает ровно один build. [Результаты](raw/ci-guard-fixtures.txt). Это подмена CLI для проверки управления потоком, без настоящего APK или GitHub job.

## Облачный CI — проверенная доступность и блокировка

Read-only GitHub API подтвердил доступ к репозиторию и workflow, наличие секретов UNITY_LICENSE/UNITY_EMAIL/UNITY_PASSWORD (значения не читались/не выводились). Последний [run 46477228969](https://github.com/splittech/pudge-wars-ar/actions/runs/46477228969) завершился failure на **Activate Personal license (experimental)**. Безопасное сообщение job: Personal .ulf import failed; Tests and build were not started (exit 1). Это не успешная сборка. Существующая локальная лицензия не заменяет активацию runner; секреты не изменялись, локальный .ulf не пересылался.

Workflow уже имеет push/PR release и workflow_dispatch, последовательные тесты → APK и upload always с хранением 30 дней. Запись metadata перенесена перед активацией, чтобы даже отказ лицензии имел ссылку/run/commit/version. XML обязан быть непустым и успешным. Скрипт Run-UnityChecks поддерживает отдельный каталог артефактов для изолированных guard fixtures.

Для завершения: подготовить проверяемый remote commit, исправить активацию лицензии на runner, выполнить настоящий Actions run, скачать artifact, установить APK на Android; затем в отдельной тестовой ветке проверить падение теста и сборки. Эти действия не подменены mock-проверками. Незакоммиченные изменения пользователя не отправлялись автоматически.

## Результаты

Полная матрица завершена: **20/20 complete=True, 660 CSV**. [Таблицы и условия](results.md), [client summary](load-summary.csv), [server summary](server-summary.csv). При 100/30 сокращение входящего Mirror-трафика: half/all **17,232%**, distance **87,797%**, grid **85,618%**, half/grid **86,561%**. Максимальная ошибка half в записанных выборках **0,043876 ≤0,045**. Тесты: 650/650.

Журналы Player скопированы в raw/player-logs до следующего запуска Editor. Предварительные CSV с привязанным к sendRate FPS лежат отдельно и не входят в эти 660 файлов. Все числа относятся к headless Windows loopback; Main Thread включает ожидание кадра.

Финальный локальный Android APK из окончательного кода собран успешно (exit 0): **80 324 257 байт**, IL2CPP ARM64 Development. apksigner verify подтвердил подпись v2; ZIP содержит lib/arm64-v8a/libil2cpp.so. SHA256: 4434F1ECEE653CE9A8DDC9B3547A7F8E25380DB42CD70A93FD269F34C20518C3. Подключённых устройств adb нет, установка не проверена. В локальном логе есть предупреждение LicensingClient has failed validation; оно не помешало успешной сборке и не доказывает облачную активацию. Контрольные суммы/размеры фиксируются в [manifest](raw/build-manifest.json). Облачная активация, настоящий успешный Actions artifact, установка на Android и реальные отрицательные CI-прогоны остаются PENDING.

Серверная сводка воспроизводится:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File Docs/Reports/Labs/Lab08/Summarize-Server.ps1 -InputDirectory Docs/Reports/Labs/Lab08/raw/local-loopback -OutputPath Docs/Reports/Labs/Lab08/server-summary.csv
```
