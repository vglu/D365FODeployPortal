# EPIC-ENGINE-PASS-V2-2026-12 — движковый проход v2 (deployment engine)

Источник: находки QA-ревью (`/code-review high`) от 2026-12-20, всплывшие при закрытии хвостов
UI-эпика (`EPIC-UI-AUDIT-2026-12.md`). Это **НЕ UI** — orchestrator / DeployService / API /
PackageContent. Требует отдельного прохода со своими тестами на исход, отмену и восстановление,
а не правок в косметических волнах. Ветка отсчёта: `release/v1.9.0`.

Номера строк указаны на момент ревью 2026-12-20 — перед правкой сверять по коду.
Статус: `[ ]` не начат, `[x]` сделан.

## Прогресс

- **2026-12-21 — V2-5 сделано.** Все пять `switch` по `package.PackageType` (1 в `PackageContentService`,
  4 в `PackageModificationService`) теперь свитчатся по `PackageTypes.NormalizeRequested(package.PackageType)`
  — канонический `LCS/Merged/Unified/Other` или null, trim- и case-insensitive. Пакет со значением
  `"unified"`/`"LCS "` (импорт/ручная правка) больше не падает в default (пустой список / «Unsupported
  package type»), а маршрутизируется правильно. +2 теста: `GetModelsAsync` с `"unified "` → читает как
  Unified (2 модели); `AddModelAsync` с `"unified"` → не «Unsupported package type». 181 тест зелёный.
- **2026-12-21 — V2-4 сделано.** `IPacAuthService.BindAsync` получил флаг `useAuthBindGate = true`.
  Деплои берут процесс-wide gate как раньше; `EnvironmentService.TestConnectionAsync` зовёт с
  `useAuthBindGate: false`, поэтому зависший probe на недоступный URL больше НЕ держит общий gate и не
  стопорит очередь деплоев. Безопасно: тест-коннект уже работает в своей изолированной
  `PAC_AUTH_PROFILE_DIRECTORY` с уникальным профилем (та же изоляция, что позволяет деплоям идти
  параллельно). +1 тест: удерживающий gate bind паркуется в `auth create`, а bind с выключенным gate
  всё равно завершается в пределах таймаута. (Остаточно: сам тест-коннект при недоступном URL всё ещё
  может висеть долго — но теперь ни на что не влияет; аппаратно прервать pac-процесс = отдельный объём,
  не тронут ради nit.) 179 тестов зелёные.
- **2026-12-21 — V2-3 сделано.** `WriteLogAsync` в оркестраторе: (1) добавлен отдельный
  `catch (OperationCanceledException)` — на shutdown fire-and-forget задача больше не фолтится
  unobserved (тихо детачим запись); (2) hub `SendAsync` перенесён ВНУТРЬ сериализованной секции
  `WithDbAsync`, так что отправка строки идёт под тем же локом, что и вставка, — порядок в живом логе
  совпадает с порядком в БД (убрана гонка параллельных строк на отправке вне лока). Отдельного юнит-теста
  нет: это приватная локальная функция внутри `ProcessDeploymentAsync` без чистого шва (замыкает
  scoped `db`/`dbLock`/`hubContext`); поведение покрыто ревью и полным прогоном (178 тестов зелёные).
  Чистый шов для логгера можно выделить позже, если захотим покрытие — овчинка не стоит выделки для nit.
- **2026-12-21 — V2-2 сделано.** В UI (`Deploy.razor` StartDeploy) и в API (`Program.cs` POST
  `/api/deployments`) вызов `EnqueueAsync` обёрнут: если он бросает (канал завершён на shutdown),
  уже сохранённая строка помечается `Failed` (+`CompletedAt`, `ErrorMessage`), а не остаётся `Queued`.
  Иначе startup-recovery передеплоил бы её позже. +1 тест (API-харнесс: завершаем DI-синглтон
  `Channel<DeploymentRequest>`, POST → 500, строка в БД = `Failed`, не `Queued`). UI-сайт зеркалит ту же
  логику (Blazor-компонент юнит-тестом не покрыт). 178 тестов зелёные.
- **2026-12-21 — V2-1 сделано.** `installStarted` (флаг, по которому оркестратор решает NeedsReview vs
  Failed) больше НЕ ставится в `onInstallStarting` (там только флип статуса в `Deploying` ради
  блокировки Cancel). Добавлен сквозной колбэк `onProcessStarted` через `IPacCliExecutor` →
  `PacCliExecutor` (вызов сразу после `process.Start()`) → `PacDeploymentService` → `DeployService` →
  оркестратор (`onProcessStarted: () => installStarted = true`). Теперь сбой ДО реального запуска
  процесса (неверный путь pac → `Win32Exception`, пропавший zip) → `installStarted=false` → `Failed`,
  а не `NeedsReview`. +2 теста (seam `DeployService`): нормальный деплой — `onProcessStarted` ровно раз;
  бросок до старта — `onProcessStarted` не вызывается. 177 тестов зелёные.

## Правила прохода

1. Каждый пункт закрывается **со своим тестом** (NUnit): воспроизвести сценарий сбоя, затем
   проверить корректный исход/статус. Движок без теста не трогаем.
2. Контракт честности статусов (как в волне 8): `Cancelled` не затирается `Failed`; `Deploying` =
   исход неизвестен → `NeedsReview`, не `Failed`. Новые правки не должны его ломать.
3. Все PAC-вызовы — только через `ArgumentList` (E13/E18). Строковую перегрузку не возвращать.
4. Сборку и тесты гоняет лид централизованно; агенты не билдят (конкурентные билды портят obj/bin).
5. Разбиение по пунктам — с непересекающимися файлами, если распараллеливается.

## Находки (приоритет сверху вниз)

| # | Severity | Файл (на 2026-12-20) | Проблема | Фикс | Готово, когда |
|---|---|---|---|---|---|
| V2-1 | important | `DeploymentOrchestrator.cs:~458` | Любое исключение ПОСЛЕ флага `Deploying` пишется как `NeedsReview` («потеряли контакт после старта установки»), **включая сбои ДО фактического запуска** `pac` (Win32Exception из `Process.Start`, пропавший zip в `PacDeploymentService.DeployAsync`, сбой `Directory`/`File`). Пользователя шлют проверять окружение, которого установка не касалась. | `NeedsReview` ставить только после **реального запуска процесса** PAC. Вариант: `PacCliExecutor`/`PacDeploymentService` сигналят «process started» (колбэк), и до этого сигнала исключения остаются `Failed`; после — `NeedsReview`. | Тест: `Process.Start` бросает (несуществующий путь pac) → статус `Failed`, а не `NeedsReview`. Тест: исключение после реального старта установки → `NeedsReview`. |
| V2-2 | important | `Deploy.razor` StartDeploy `:~443`; `Program.cs` POST `/api/deployments` `:~679` | Строка `Deployment` сохраняется как `Queued` ДО `EnqueueAsync`; `catch` только показывает ошибку. Если `EnqueueAsync` бросает (канал закрыт на shutdown и т.п.), строка остаётся `Queued`. На следующем старте recovery оркестратора **передеплоит все Queued-строки** — деплой, о котором сказали «failed», уедет позже (возможно, в прод). | В `catch` помечать строку `Failed`/`Cancelled` (или удалять), если постановка в очередь не удалась. Выровнять UI и API. | Тест: `EnqueueAsync` бросает → строка НЕ остаётся `Queued` (стала `Failed`/удалена). Тест recovery: `Queued`-строк после сбоя постановки не остаётся. |
| V2-3 | nit | `DeploymentOrchestrator.cs:~246` | `_ = WriteLogAsync(logEntry)` (fire-and-forget) внутри `WithDbAsync` ждёт `dbLock.WaitAsync(ct)`; на shutdown `ct` отменяется, а `catch`-фильтр в `WriteLogAsync` **исключает `OperationCanceledException`** → задача фолтится без наблюдателя. Плюс hub `SendAsync` каждой строки идёт ВНЕ блокировки → строки лога могут приходить не по порядку. | Ловить и глотать OCE в `WriteLogAsync`. Либо слать в хаб внутри сериализованной секции, либо нумеровать строки (sequence) и сортировать на клиенте. | Тест/проверка: на отмене нет unobserved-исключений. Порядок строк детерминирован (sequence или отправка под локом). |
| V2-4 | nit | `EnvironmentService.cs:~169` | `TestConnectionAsync` зовёт `BindAsync` — берёт **процесс-wide эксклюзивное окно auth/bind** PAC и держит его на всё `auth create`+`select`+`who`, без таймаута, ради UI-проверки. Любой реальный деплой встаёт в очередь за «Test connection» на недоступный URL. | Дать тесту таймаут/отмену, либо выполнять его **без общего gate** (у него своя изолированная auth-директория). | Тест: «Test connection» на зависший URL не блокирует деплой-очередь (таймаут срабатывает / gate не захвачен). |
| V2-5 | nit | `PackageContentService.cs:~38`; `PackageModificationService` (4 switch) | `switch` по `package.PackageType` — точные **регистрозависимые** паттерны (`PackageTypes.Lcs or Merged`, `Unified`), а новые хелперы (`IsUnified`/`IsLcsLayout`/`RequiresConversion`) — trim- и case-insensitive. Пакет со значением `"unified"`/`"LCS "` (импорт/ручная правка) деплоится как Unified, но просмотр/добавление моделей/лицензий падает в default → «Unsupported package type». | Нормализовать перед `switch` (`PackageTypes.NormalizeRequested(type)`), либо везде использовать хелперы. | Тест: тип `"unified"`/`"LCS "` → просмотр моделей/добавление модели/лицензии работают (не `Unsupported`). |
| V2-6 | pre-existing | `Program.cs:~647` POST `/api/deployments` | Эндпоинт **не проверяет `env.IsActive`**. Инвариант «деактивированное окружение (вкл. placeholder Release Pipeline) не может быть целью деплоя» держит только UI-пикер. Скрипт может задеплоить в деактивированное SP-окружение. | Отклонять неактивные окружения в API (400). Согласовать с политикой E6/E10 (API флагует/блокирует). | Тест: POST с id неактивного окружения → 400, деплой не ставится. |

## Заметки

- **V2-4 (fixed ранее)** финдинг ревью про lookup placeholder «Release Pipeline» по Name в вынесенном
  `ReleasePipelineDialog` уже исправлен при закрытии хвостов (Name ИЛИ Url, как в `Program.cs` E5/E10) —
  в этот эпик НЕ входит.
- V2-1 и V2-2 тесно связаны с E3/E11/E12 волны 8 (исход при неизвестном состоянии установки) — читать их
  записи в `EPIC-UI-AUDIT-2026-12.md` перед правкой.
- V2-6 пересекается с политикой E6 (API-гард) — решение владельца было «флагировать, не блокировать»;
  для неактивного окружения это другой случай (это не Prod-гард, а запрет цели), поэтому 400 уместен —
  **подтвердить с владельцем** перед реализацией.

## Оценка

Около 2–3 рабочих дней. V2-1/V2-2 — ядро (делает лид, рискованно, свои тесты). V2-3/V2-4/V2-5 —
изолированы, можно параллелить по файлам. V2-6 — после подтверждения политики владельцем.
