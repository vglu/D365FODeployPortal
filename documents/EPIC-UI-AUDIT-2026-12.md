# EPIC-UI-AUDIT-2026-12 — план по результатам полного аудита интерфейса

Источник: аудит всех страниц и компонентов (2026-12-18). Ветка отсчёта: `release/v1.9.0`.
Код при аудите не менялся. Находки получены чтением кода, кроме п. A4 (проверен по `MudBlazor.min.css` 8.15.0).
Статус каждого пункта: `[ ]` не начат, `[x]` сделан. Приоритеты: P0 / P1 / P2.

## Правила, обязательные для всех волн

1. **Быстрый фильтр запрещён** (правило владельца). Фильтрация таблиц: только фильтр по столбцу или расширенный фильтр, всегда с названием столбца и условия («Name contains», «Status is»). Это касается и кода, и текстов, и тестов.
2. Токены и палитра: только `var(--mud-palette-*)` и `--dp-*`. Жёстко заданные цвета и inline-стили не добавлять.
3. Соблюдать `documents/UI-PATTERNS.md` (нет `Typo.subtitle1/2`, нет `Breakpoint.None` без проверки, Secondary/Tertiary только для шагов).
4. Терминология только по `GLOSSARY.md`.
5. Каждая волна: билд, существующие тесты, проверка в светлой и тёмной теме, проверка с клавиатуры.

---

## Прогресс

- **2026-12-20 — Закрытие хвостов эпика** (ветка `release/v1.9.0`): все волны 1–8 реализованы и
  закоммичены; добавлена пропущенная запись о Волне 4 (работа была, записи в прогрессе не было).
  **CI-гард на запрет быстрого фильтра** (правило владельца): новый тест `QuickFilterBanTests`
  статически сканирует все `.razor` и падает, если появится `Placeholder="Search/Filter/Find/Quick filter"`
  над таблицей; расширенные/постолбцовые `FilterFunc`-фильтры (Packages) НЕ флагуются — это одобренный
  паттерн. **G6 (ранее отложен) выполнен:** диалог **Merge** вынесен в `MergeDialog.razor`
  (стратегия/конфликты/имя вычисляются из `SelectedPackages` при открытии, на успех — колбэк `OnMerged`
  → `LoadData`); диалог **Release Pipeline** вынесен в `ReleasePipelineDialog.razor` вместе со своим
  result-диалогом (всё состояние org/project/PAT/pipeline/feed/upload внутри; принимает `Package`,
  сам пишет запись истории `HandedOff` — родителю ничего не возвращает). Родители (`Packages.razor`,
  `Deploy.razor`) похудели: удалены соответствующие поля состояния, методы и неиспользуемые инъекции
  (`MergeSvc`; `SecretSvc`/`ReleaseService`/`JS`). Структурные утилиты без цвета (`dp-strong`,
  `dp-pipeline-list`, `dp-release-url`, `dp-merge-*`) перенесены из scoped `.razor.css` в глобальный
  `app.css` — чтобы стили применялись независимо от scope нового компонента. Поведение один-в-один.
  Сборка зелёная (0 предупреждений), 175 тестов (+1 гард). QA-ревью (`/code-review high`): из 7 находок
  только одна в новом коде — lookup placeholder «Release Pipeline» в вынесенном диалоге матчил только по
  Name; выровнено на Name ИЛИ Url (как в Program.cs E5/E10), чтобы не ловить unique-constraint. Остальные
  6 — предсуществующие баги движка вне рамок этой косметики (ещё 2 important: NeedsReview при ошибке ДО
  старта установки; Queued-строка не помечается Failed при сбое EnqueueAsync — кандидаты в будущий
  движковый проход).
- **2026-12-20 — Волна 8 (харднинг движка) реализована и закоммичена** (ветка `release/v1.9.0`).
  Сделано: **E13 (SECURITY)** — у `IPacCliExecutor` добавлена перегрузка с `ProcessStartInfo.ArgumentList`;
  `PacAuthService` передаёт все `auth create/select/who` токенами (URL/Tenant/AppId/secret больше нельзя
  вклинить лишними аргументами), попутно убрана утечка секрета в лог (маскировка `--clientSecret`);
  плюс defense-in-depth — валидаторы Environments отклоняют пробелы/кавычки в URL и Tenant.
  **E1** — дренаж fire-and-forget логов и финальный `StatusChanged` перенесены в `finally` (ранние
  выходы их больше не пропускают; строка «Cancelled» не теряется). **E3/E12** — переход в `Deploying`
  вынесен к реальному старту установки через колбэк `onInstallStarting` из `DeployService` (отмена
  работает всё окно auth/bind); исключение ПОСЛЕ старта установки → `NeedsReview`, не `Failed`.
  **E4** — сравнение целевого окружения по хосту, а не подстроке (и fail-safe → `NeedsReview`, если
  хост не парсится). **E11** — `ReadLogFileAsync` ловит все исключения (не только `IOException`);
  нечитаемый/отсутствующий лог при exit 0 без результата → `NeedsReview`, не `Failed`. **E14** —
  в catch записи лога Added-сущность детачится (не залипает Deploying). **E15** — литералы группы хаба
  сведены к `DeployLogHub.GroupName`. **E5/E10** — стартовый апдейт деактивирует легаси-активный
  placeholder «Release Pipeline» (матч по Name ИЛИ Url, без дубля). **E7** — Archive/Delete в UI только
  для терминальных статусов + `TryAdvanceAsync`/`FinishAsync` терпимы к удалённой в процессе строке.
  **E8** — `ISettingsService.SettingsChanged`; MainLayout перерисовывает баннер Simulate без навигации.
  **E9** — в API-DTO деплоя добавлено `IsTerminal`. **E16** — догрузка после реконнекта обёрнута в
  try/catch (видимое состояние ошибки вместо залипшего «Connected»). **E17** — дроп во время загрузки
  даёт обратную связь, а не молча теряется. Сделано мной (ядро + security) и тремя агентами (E16/E17,
  E8, E7-UI). Сборка зелёная (0 предупреждений), 174 теста (+10: Judge E4/E11, E13-контракт,
  onInstallStarting true/false, событие настроек). QA-ревью волны 8 нашло регрессии в моих же правках —
  все исправлены сразу: дубль-insert placeholder (матч по Name ИЛИ Url), fail-open в E4 (→ NeedsReview),
  hub-push в `TryAdvanceAsync` на пути установки обёрнут в try/catch, handler MainLayout не оставляет
  unobserved-исключение.
  **Пункты-политики — решены владельцем 2026-12-20 и реализованы:** E2 — добавлено поле `IsSimulated`
  (миграция `EnsureColumn`), статус симуляции остаётся Success, но в истории отдельный чип «Simulated»
  (outcome.AsSimulated → FinishAsync сохраняет флаг). E6 — API не блокирует, но пишет в лог деплоя
  предупреждение «Started via API … without the UI production guard» для Prod/Unknown-целей. E10 —
  Unknown-окружения трактуются как боевые: требуют типизированного подтверждения (ввод имени). Мультипрод —
  подтверждение требует ввести имена ВСЕХ gated-целей (prod + unknown) через запятую, не только первого.
  Сборка зелёная, 174 теста. **E18 (новый, nit/security) — реализовано 2026-12-20:**
  `PacDeploymentService` (`package deploy`/`package show`) и `PreDeployFoHostValidator` переведены на
  `ArgumentList`-форму (`new List<string>{…}`); строковая перегрузка `ExecuteAsync` полностью удалена из
  `IPacCliExecutor`/`PacCliExecutor`, так что единственный путь вызова PAC — список дискретных токенов, и
  инъекция аргументов из путей (`TempWorkingDir`) невозможна by design. Тесты обновлены на список-перегрузку;
  сборка зелёная, 174 теста.
- **2026-12-19 — Волна 7 реализована и закоммичена** (ветка `release/v1.9.0`): гигиена и рефакторинг.
  Фундамент (лид): новый общий `SizeDisplay.Format(long)` — убраны 4 копии `FormatSize`
  (Deploy/PackageDetails/Packages + бэкендовый `FormatSizeStatic` в PackageService) [G5]; `FormatTime`
  из G5 уже закрыт `TimeDisplay` (волна 3). G1: цвета ссылок/валидации в `app.css` переведены на
  `var(--mud-palette-primary|success|error)`, тень sticky-колонки — на `color-mix` из `text-primary`.
  G7: drop-zone переведён на `var(--dp-ease-out)` и добавлен в блок `prefers-reduced-motion`
  (+ `translateY:none` для master-detail при reduced-motion). Пять параллельных агентов по файлам:
  Deploy (sentence-case, `PackageTypeChip` вместо локального `PkgTypeColor`, dismiss-guard диалога
  Release Pipeline), Packages (**вынесен `LoadFromBuildDialog` — E11**, шаг 1/2 виден, `colspan`→
  `@ActiveColumnCount`), Environments (**вынесены `SpSetupGuideDialog` и `ImportFromScriptDialog`**,
  единый термин «Service principal»/«Friendly name»), Settings/Help/Error/PackageDetails (Help: все
  `Typo.subtitle*`→`h6`/`body2`, маркеры шагов `color:white`→`.dp-step-number` c `primary-text`),
  Home/layout (inline-цвета→`.razor.css`, контакты теперь один раз в About, aria-labels иконок AppBar,
  убраны невалидные `iconcolor`/`initiallyexpanded`). G2: в страницах не осталось inline `Style=`
  (структурные layout-стили во `MudMainContent`/`MudContainer` оставлены — без цвета/размера шрифта).
  G3: `Typo.subtitle1/2` вычищены. G8: `PageTitle` везде, `DialogOptions` по UI-PATTERNS §1.3.
  Сборка зелёная (0 предупреждений), 164 теста (обновил 3 E2E-строки под sentence-case: «Upload
  package», «Select package», «Start deployment»). QA-ревью волны 7 — **ноль находок в файлах волны**;
  все 10 находок — предсуществующие баги движка (E1/E3/E4/E5/E7/E10/E11/E12/E14) + 2 новых нита
  движка (E16 reconnect-догрузка без try/catch, E17 drop во время загрузки). **G6 (тогда отложено):**
  Merge- и Release-Pipeline-диалоги НЕ вынесены — казалось, слишком много общего изменяемого состояния.
  **Выполнено 2026-12-20** при закрытии хвостов (см. верхнюю запись): оба оказались чисто извлекаемы —
  Merge принимает выбор и возвращает колбэк, Release Pipeline самодостаточен (пишет свою историю).
- **2026-12-18 — Волны 1 и 2 реализованы** (ветка `release/v1.9.0`, пока без коммита).
  Сборка зелёная, все 164 теста проходят. Сделано пятью параллельными агентами (по странице)
  поверх общего фундамента (`StatusChip`, `ConfirmDestructiveDialog`, `EnvironmentType`,
  `EnvironmentTypeDisplay`, `DeploymentStatusDisplay.Label`, правка токена `gray`), затем
  интеграция и QA-ревью (`/code-review high`).
- Добавлен новый терминальный статус `HandedOff` (B7): строки Release Pipeline больше не
  показывают зелёный Success.
- **Исправления по QA-ревью:** перенос `Type` через export/import окружений; предупреждение о
  неклассифицированном окружении в диалоге деплоя; устойчивость цикла live-поллинга к разовой
  ошибке БД; `FinishAsync` больше не затирает `Cancelled` статусом `Failed` (контракт честной
  отмены v1.9.0); промежуточные переходы (Converting/Deploying) теперь шлют `StatusChanged`.
- **2026-12-19 — Волна 6 реализована и закоммичена** (ветка `release/v1.9.0`): Home, лог-вьюер,
  служебные страницы. Home: блок «Needs attention» (Failed за 7 дней, NeedsReview, Running/Queued,
  tool-warnings) + состояния загрузки (скелетоны)/ошибки (Retry)/пустое (CTA «Deploy your first
  package»); карточки-счётчики стали настоящими ссылками (`MudLink`), доки свёрнуты и уехали вниз,
  дубль Swagger-алерта убран. DeploymentDetail: Copy log / Download .log, фильтр по столбцу Level,
  строки лога без переноса (горизонтальный скролл — фикс фиксированного `ItemSize=22`), состояние
  ошибки загрузки с Retry вместо вечного спиннера. Error.razor переписан на MudBlazor (без
  Bootstrap), Request ID с нативной кнопкой Copy, «Back to dashboard», dev-текст только в
  Development. Новый themed 404 (`NotFound.razor`, catch-all `/{*route:nonfile}`). Self-host Roboto
  (`wwwroot/fonts/*.woff2` из @fontsource, `css/fonts.css`) вместо Google Fonts; `color-scheme` и
  media-based `theme-color` в App.razor. Доки «Deployment Info»/«Getting Started» вынесены из
  Settings в новую страницу `/help` (+ пункт меню Help, «You are here» заменён ссылкой на Settings).
  Сборка зелёная, 164 теста (обновил 2 E2E под новый UI: дашборд всегда показывает счётчики,
  «Deployment Info» проверяется на /help). QA-ревью волны 6 — ноль находок в UI-файлах волны;
  все находки движка добавлены в Волну 8 (вкл. E13 security — arg injection в PAC CLI).
- **2026-12-19 — Волна 5 реализована и закоммичена** (ветка `release/v1.9.0`): пакеты.
  Общий `PackageTypeChip` + `PackageTypeDisplay` (единый цвет/подсказка типа, убран дубль
  `PkgTypeColor` в Packages/PackageDetails). Загрузка: XHR-прогресс по файлам, причина сбоя на
  файл, подсчёт проигнорированных не-zip, оконные dragover/drop-гарды, фикс мерцания dragleave,
  `disposeDropZone` + `IAsyncDisposable`. Множественные числа в сообщениях. Панель выбора
  «N selected · Merge · Delete · Clear». Merge: нумерация пакетов + подпись о порядке по времени
  загрузки, «LCS merge». Confirm с пояснением для Convert/Download as Unified. PackageDetails:
  сводка (Id/размер/дата/источник), действия Download/Deploy, хлебные крошки, параллельная
  загрузка вкладок (`Task.WhenAll` + try/catch), GB в FormatSize. AddPackageFileDialog: drag-drop,
  лимит 512 МБ в подсказке, индикатор + блокировка Esc/Cancel при busy, обёртка ex.Message.
  ViewLicenseDialog: **исправлен баг** (форматировался только корень XML — теперь весь документ),
  подпись «Not valid XML — showing source text», убран StateHasChanged в OnParametersSet,
  `role="region"`/`tabindex`/aria-label, Copy — основное действие. ArtifactTreeNode: aria-labels
  чекбоксов и раскрытия, общий стейт раскрытия в родителе (`_expandedTreeNodes`), пояснение
  про папку→zip. **E11 (полное вынесение Load-from-build в отдельный диалог) отложено в G6
  волны 7**; сделаны мелкие победы: «Search builds»→«Load builds», алерт лимита → подсказка.
  Сборка зелёная, 164 теста. QA-ревью волны 5 не нашло находок в UI-файлах волны (все находки —
  предсуществующие баги движка, уже в Волне 8).
- **2026-12-19 — Волна 4 реализована и закоммичена** (ветка `release/v1.9.0`): формы и настройки.
  Environments (`472475c`): форма окружения на `MudForm` с inline-валидацией (GUID для Tenant/App ID,
  URL, обязательный Tenant ID), защита от двойного Save (`_saving`), «Test connection» (`pac auth who`)
  в диалоге и в строке таблицы, секрет — показать/скрыть + «установлен» вместо пустого поля +
  `autocomplete="new-password"`, режим авторизации радиокнопками (SP рекомендуется / Interactive),
  шапка с «Add Environment»/«SP Setup Guide» на виду и Export/Import в «More», предупреждения об
  учётных данных в экспорте и о массовом обновлении при импорте. Settings (`62081d0`): sticky-панель
  Save с «Unsaved changes»/«Discard changes», `MudNumericField` с Min/Max для concurrent deployments и
  честный текст о перезапуске, секреты, панель Tool Status выше + состояние загрузки/отклик на Refresh,
  убраны декоративные иконки-адорнменты, радио без Secondary/Tertiary. QA-ревью волны 4 (`c1fb0ba`):
  изоляция цикла деплоя, источник типа пакета, placeholder-окружение; найденные баги движка перенесены
  в Волну 8 (`a65f4ab`, E7). Сборка зелёная, 164 теста.
- **2026-12-18 — Волна 3 реализована** (ещё без коммита на момент записи): единый хелпер
  `TimeDisplay` (UTC явно), общий компонент `DeploymentTable` для обеих вкладок History,
  сортировка/пагинация/уведомление о лимите 100, пустые состояния во всех таблицах, Archive не
  жёлтый, формат времени сведён к UTC везде (вкл. Home и фильтр дат Packages). Полная миграция на
  MudDataGrid сознательно НЕ делалась (риск для выбора/merge/раскрытия; запрет быстрого фильтра и
  так выполнен). Сборка зелёная, 164 теста проходят. QA-ревью волны 3 вынесло баги движея в Волну 8.
- **Отложено из ревью (не блокеры, в следующие волны):**
  - Мультипрод: типизированное подтверждение просит ввести имя только первого prod-окружения.
  - Порядок строк лога: отправка в хаб вне блокировки БД — возможна перестановка (pre-existing).
  - Simulate всё ещё пишет Success в истории (pre-existing; теперь виден баннер из B10).
  - Деплой-префлайт держит список типов пакетов строкой — свести к `PackageTypes`.
  - Мелочи от агентов: чекбоксы строк MudTable без aria-label (внутренние), `Breakpoint.None`
    на активной таблице Packages, карточки Home не настоящие ссылки, иконки AppBar без aria-label.

## Волна 8 — харднинг движка деплоя (НЕ UI; выявлено QA-ревью волны 3, 2026-12-18)

Предсуществующие баги в движке (orchestrator / DeployService / OutcomeJudge), всплывшие при
ревью. НЕ входят в UI-аудит, требуют отдельной задачи со своими тестами на отмену/исход.
Не трогались в волнах 1–3, кроме уже сделанной защиты `FinishAsync` от затирания `Cancelled`.

- **E1 (important):** на пути отмены до установки строка лога «Cancelled by user…» уходит
  fire-and-forget, а `dbLock`-дренаж и финальный `StatusChanged` стоят ПОСЛЕ try/finally и
  пропускаются ранними `return`/`throw`. Итог: Cancelled-строка может не дойти (disposed
  DbContext). Фикс: дренаж + финальный `StatusChanged` перенести в `finally`, чтобы шли и на
  ранних выходах.
- **E2 (important):** при `SimulateDeployment=true` возвращается `Succeeded` → в истории зелёный
  Success и «Package Deployer reported success». Фикс: отдельный исход для симуляции (NeedsReview
  или флаг Simulated), не Success. (Сейчас частично смягчено баннером B10.)
- **E3 (important):** любое исключение после старта установки (статус Deploying) пишется как
  Failed, хотя Deploying = исход неизвестен (см. ADR и восстановление при рестарте). Риск —
  пользователь передеплоит поверх идущей установки. Фикс: при Deploying писать NeedsReview.
- **E4 (pre-existing):** проверка «не то окружение» в `DeploymentOutcomeJudge` — подстрокой
  (`Contains`), `org.crm.dynamics.com` матчит `myorg.crm...`. Фикс: сравнивать host URI; пустой
  expected → NeedsReview.
- **E5 (pre-existing):** авто-окружение «Release Pipeline» активно и Type=Unknown → попадает в
  пикер деплоя и триггерит предупреждение. Фикс: `IsActive=false` или исключать в пикере/`GetActiveAsync`.
- **E6 (nit):** prod-гард только в UI; `POST /api/deployments` деплоит в любой SP-окружение без
  проверки Type. Решить: API отклоняет/флагует Prod и Unknown, либо зафиксировать «гард только в UI».
- **E7 (ревью волны 4):** архивирование незавершённого деплоя + «удалить навсегда» → `FinishAsync`/
  `TryAdvanceAsync` падают на `ReloadAsync` (строки нет), исключение улетает из воркера. Фикс:
  прятать/блокировать Archive для нефинальных статусов и делать `FinishAsync` терпимым к пропавшей строке.
- **E8 (nit):** баннер симуляции в MainLayout читает флаг только при рендере лейаута; сохранение в
  Settings не перерисовывает лейаут — баннер обновляется лишь при навигации. Фикс: событие из
  SettingsService, на которое MainLayout подписан.
- **E9 (nit):** новые терминальные статусы `NeedsReview`/`HandedOff` отдаются REST API строкой;
  клиенты, считающие финалом только Success/Failed/Cancelled, зависнут в опросе. Фикс:
  задокументировать в OpenAPI/релиз-ноутах, подумать про поле `isTerminal`.
- **E10 (ревью волны 5):** на обновлённой БД `Type` добавлен `DEFAULT 0` (Unknown) → prod-гард
  с вводом имени (волна 2) не срабатывает для старых боевых окружений: обычный «Start deployment».
  Также placeholder «Release Pipeline» на старых БД остаётся `IsActive=true` (E5 чинит только новые
  БД). Фикс: разовый startup-апдейт (деактивировать placeholder по Name+Url) и решить UX для
  Unknown-гарда (требовать ввод имени для Unknown тоже, либо обязать классификацию перед деплоем).
  Деплой-гард — вопрос UX, согласовать с владельцем.
- **E11 (ревью волны 5):** исключение в `ReadLogFileAsync` ловится только как `IOException`; прочие
  (например `UnauthorizedAccessException`) после старта установки улетают и пишутся как Failed
  вместо NeedsReview (связано с E3). Фикс: ловить все исключения чтения лога, судить по выводу PAC.
- **E12 (ревью волны 5):** статус Deploying и запрет Cancel ставятся до фактической установки
  (ещё до auth-bind gate/валидаторов). Фикс: переносить переход Deploying к самому
  `DeployAsync` (через колбэк из DeployService), либо держать Converting до освобождения bind-окна.
- **E13 (ревью волны 6, SECURITY/important):** валидаторы URL/Tenant в Environments (ослаблены в
  волне 4) пропускают пробелы/кавычки/лишние токены; `PacAuthService` строит `--tenant {..}`/
  `--environment {..}` интерполяцией строки, а кнопка Test connection запускает это на несохранённом
  вводе формы → argument injection в PAC CLI (`contoso.crm.dynamics.com/ --foo`, tenant `a.b"--x`).
  Фикс: строгий charset без пробелов/кавычек И/ИЛИ передавать аргументы через
  `ProcessStartInfo.ArgumentList` (а не одну строку). Приоритетный пункт волны 8.
- **E14 (ревью волны 6):** при сбое записи строки лога Added-сущность остаётся в долгоживущем
  `DbContext` оркестратора; каждый следующий `SaveChangesAsync` повторяет вставку и может падать
  тем же образом (deployment залипает в Deploying до рестарта). Фикс: в catch `WriteLogAsync`
  делать `Entry(logEntry).State = Detached`, либо писать строки лога через короткоживущий
  DbContext из фабрики.
- **E15 (ревью волны 6, nit):** оркестратор шлёт в группу хаба литералом `$"deployment-{id}"`
  (строки 195/258/294/429), хотя добавлен `DeployLogHub.GroupName(int)`. Свести к хелперу.
- **E16 (ревью волны 7, nit):** в `DeploymentDetail.razor` обработчик `Reconnected` догружает данные
  (`LoadDeploymentAsync`/`LoadLogsAsync`) ВНЕ try/catch, а `SafeInvokeAsync` глотает только
  `ObjectDisposedException`. Разовая ошибка БД («database is locked») после реконнекта → необработанное
  исключение в SignalR-колбэке, статус остаётся «Connected» со старыми данными. Фикс: обернуть догрузку
  в try/catch и ставить состояние ошибки/Disconnected.
- **E17 (ревью волны 7, nit):** в `packages-upload.js` дроп файлов во время идущей загрузки
  (`busy === true`) молча отбрасывается после снятия подсветки — пользователь без обратной связи.
  Фикс: сообщать «загрузка идёт, повторите после завершения» либо ставить файлы в очередь.

## Волна 1 — быстрые победы и нарушения правил (P0, около 2 дней)

| # | Задача | Где | Готово, когда |
|---|---|---|---|
| A1 | Убрать быстрые фильтры: поле «Search…» и `FilterFunc`/`EnvFilter`/`PkgFilter`/`_searchText` | `Packages.razor:83`, `Environments.razor:44`, `Deploy.razor:62,131` | Полей поиска над таблицами нет. На их месте фильтры по столбцам (см. C1) |
| A2 | Общий компонент `StatusChip` + `DeploymentStatusDisplay.Label()`/`Icon()`. Подпись «Needs review», иконка у каждого статуса, Cancelled нейтральный, Warning только «нужен человек» | `DeploymentStatusDisplay.cs`, `Deployments.razor:62`, `DeploymentDetail.razor:46`, `Home.razor` | Один компонент во всех трёх местах, статусы различимы без цвета |
| A3 | Баннер статуса на странице деплоя: Warning для NeedsReview (причина + что проверить), Info для Cancelled | `DeploymentDetail.razor:46-48, 90` | Для каждого финального статуса есть объяснение и следующий шаг |
| A4 | Исправить имя переменной: `--mud-palette-background-grey` на `--mud-palette-background-gray` (подтверждено по MudBlazor 8.15.0) | `app.css` (строки 60, 171, 194, 278), `tokens.css`, `Environments.razor:194,254` | `grep background-grey` пуст, фоны видны в обеих темах |
| A5 | `aria-label` на все icon-кнопки и чекбоксы, `aria-expanded` у раскрытия строк | `Packages`, `PackageDetails`, `Deployments`, `Environments`, `Deploy`, `ArtifactTreeNode` | В каждой иконке есть имя, содержащее объект («Edit @name») |
| A6 | Заголовки страниц: `Typo.h4` + `Tag="h1"` на всех страницах. `FocusOnNavigate` начинает работать | все страницы | После навигации фокус на заголовке |
| A7 | Массовое удаление пакетов: проверка использования для каждого, список заблокированных, честный итог (удалено/пропущено), ошибки не глотать | `Packages.razor:1391-1395` | Тест: пакет в деплое не удаляется, итог верный |
| A8 | Опечатка «Unpkg» на «Nupkg», скрывать колонку для Unified | `PackageDetails.razor:46` | — |
| A9 | Опечатка-класс `mud-secondary-text` на `mud-text-secondary` | `Packages.razor:369` | — |

## Волна 2 — безопасность действий и живые данные (P0/P1, около 4 дней)

| # | Задача | Где | Готово, когда |
|---|---|---|---|
| B1 | Диалог подтверждения запуска: пакет, тип, окружения (имя + URL), режим авторизации. Для production ввод имени окружения. Перед стартом проверка (тип пакета, наличие учётных данных) | `Deploy.razor:205-210, 434-462` | Запуск без подтверждения невозможен |
| B2 | Тип окружения (Dev / UAT / Prod) как поле `Environment` и чип в списках и диалогах | `Environments.razor`, модель, миграция | Prod визуально выделен везде, где выбирается |
| B3 | Частичный сбой очереди: собрать результат по каждому окружению, итог «Queued 2 of 3, failed: X (причина)» | `Deploy.razor:455-458` | — |
| B4 | SignalR: обработчики `Reconnecting/Reconnected/Closed`, повторный вход в группу, перезагрузка данных, чип «Reconnecting…», защита `StartAsync`, `LeaveDeploymentGroup` при выходе | `DeploymentDetail.razor:199-228`, `Hubs/` | Тест: после обрыва лог догружается и идёт дальше |
| B5 | Лог: время в ISO-8601 UTC, `InvokeAsync` вокруг `_logs.Add`, при смене статуса перезагружать только строку деплоя, не весь лог | `DeploymentDetail.razor:206-224`, Hub | Нет гонки и дублей, время одинаково у живых и загруженных строк |
| B6 | Cancel: показывать отключённым с причиной («Установка уже началась») вместо исчезновения | `DeploymentDetail.razor:19, 226-227` | — |
| B7 | Release Pipeline: не Success, а отдельная метка «Передано в Azure DevOps»; ссылка на релиз кликабельная с копированием | `Deploy.razor:658, 672` | Статус не вводит в заблуждение |
| B8 | Текст «deployed in parallel» заменить на «поставлено в очередь, установки стартуют по мере освобождения воркеров» (согласовать с v1.8.4) | `Deploy.razor:190` | — |
| B9 | Подтверждения удаления: общий диалог с красной кнопкой подтверждения и описанием последствий (имя, размер, что затронуто). Заменить `ShowMessageBox` для Delete, Remove model, Delete environment | `Packages`, `PackageDetails:314`, `Environments:925`, `Deployments:379` | Один компонент `ConfirmDestructiveDialog` |
| B10 | Simulate: постоянный баннер в AppBar/Home, пока режим включён | `Settings.razor`, `MainLayout.razor`, `Home.razor` | Забыть выключенный Simulate нельзя |

## Волна 3 — таблицы, фильтры, History (P1, около 4 дней)

| # | Задача | Готово, когда |
|---|---|---|
| C1 | Единый паттерн таблицы на `MudDataGrid` с `Filterable`/`Sortable`: фильтры по столбцам с названием условия + диалог расширенного фильтра. Применить: Packages (Active/Archive), PackageDetails (Models, Licenses, Changelog), Environments, Deploy (пакеты, окружения), Deployments (обе вкладки) | Нигде нет полей поиска. Автоприменение без кнопки «Filter» |
| C2 | History: фильтры Status (множественный), Queued (between), Package, Environment, Duration; сортировка; пагинация; уведомление о лимите 100 | — |
| C3 | Живое обновление History: подписка на `StatusChanged` для строк в нефинальных состояниях | Статусы меняются без перезагрузки |
| C4 | Время: единый хелпер `FormatTime` (дата + время + часовой пояс, UTC в tooltip). Перевод в локальное время на клиенте, а не на сервере | Одинаковый формат на всех страницах |
| C5 | Длительность: для нефинальных статусов «running», для Cancelled/NeedsReview без `CompletedAt` прочерк | — |
| C6 | Строка в History: ID/Package ссылкой на деталь, весь ряд кликабелен, Archive не Warning | — |
| C7 | Извлечь `DeploymentTable` (обе вкладки дублируются на 90%) | Один компонент, две конфигурации |
| C8 | Пустые состояния (`NoRecordsContent`) во всех таблицах с CTA и «Сбросить фильтры» | — |
| C9 | Выделение строк в Deploy: нормальные радио/чекбоксы с подписями, исправить `role="radiogroup"` | Проверка скринридером |
| C10 | Таблицы: `Breakpoint.Sm`, `FixedHeader`, ограничение высоты там, где сейчас `None`/фиксированные пиксели | — |

## Волна 4 — формы и настройки (P1, около 4 дней)

| # | Задача | Где |
|---|---|---|
| D1 | Форма окружения на `MudForm`: inline-ошибки, проверка GUID (Tenant/App ID) и URL, обязательность Tenant ID, защита от двойного Save (`_saving`), предупреждение о несохранённых данных при Esc | `Environments.razor:96-146, 617-632` |
| D2 | «Test connection» (проверка `pac auth who`) в диалоге и в строке таблицы | `Environments.razor`, сервис PAC |
| D3 | Секрет: показать/скрыть, «установлен» вместо пустого поля, `autocomplete="new-password"`, срок действия/rotate | `Environments`, `Settings:170-178` |
| D4 | Режим авторизации радиокнопками («Service Principal (рекомендуется)» / «Interactive»), единая терминология SP/Interactive | `Environments.razor:101-103`, чипы |
| D5 | Переключатель Active: подпись, объяснение, обработка ошибки | `Environments.razor:83-84` |
| D6 | Шапка Environments: «Add Environment» и «SP Setup Guide» на виду, Export/Import в меню «More»; единый регистр | `Environments.razor:14-38` |
| D7 | Предупреждения: экспорт содержит учётные данные; массовое обновление при импорте требует подтверждения; превью сгенерированных имён | `Environments:189-269, 357-391` |
| D8 | Settings: sticky-панель Save, индикатор «Unsaved changes», «Discard changes» вместо «Reset to Saved» | `Settings.razor:227-240` |
| D9 | Settings: `MudNumericField` с Min/Max для concurrent deployments, честный текст о перезапуске | `Settings.razor:37-41, 524` |
| D10 | Settings: убрать декоративные иконки-адорнменты без действия или сделать проверку пути | `Settings.razor:126-137, 200-204` |
| D11 | Settings: панель Tool Status поднять выше, добавить состояние загрузки и отклик на Refresh | `Settings.razor:54-99` |
| D12 | Радио в Settings: убрать Secondary/Tertiary, упростить содержимое для скринридера | `Settings.razor:109-122, 147-161` |

## Волна 5 — Packages, загрузка, конвертация (P1, около 4 дней)

| # | Задача | Где |
|---|---|---|
| E1 | Загрузка: прогресс по каждому файлу (XHR progress), причина сбоя на файл, сообщение о проигнорированных не-zip, защита от открытия zip браузером при промахе, фильтрация `dragleave`, очистка слушателей | `packages-upload.js`, `Packages.razor:44-53, 1056-1104` |
| E2 | Единое сообщение о загрузке с правильными множественными числами; тип для нескольких файлов показывать по каждому | `Packages.razor:1058, 1070, 1100` |
| E3 | Панель выбора: «3 selected: Merge · Delete · Clear», Delete отделить от Merge | `Packages.razor:60-81` |
| E4 | Merge: показать порядок слияния (нумерация), «UDE Merge» на «Unified merge», убрать двусмысленное «Keep from package N» | `Packages.razor:318-417` |
| E5 | Convert/Download as Unified: пояснение разницы, подтверждение, индикатор длительной операции | `Packages.razor:153-178, 1159` |
| E6 | Archive: тот же набор возможностей, что у Active (сортировка, фильтры, truncate, sticky Actions) | `Packages.razor:256-313` |
| E7 | PackageDetails: сводка (Id, размер, дата, источник), действия Download/Convert/Deploy, хлебные крошки, один чип типа вместо двух, Merged одного цвета везде, `Task.WhenAll` и try/catch в загрузке | `PackageDetails.razor` |
| E8 | AddPackageFileDialog: drag-drop, лимиты в подсказке, индикатор и блокировка Esc при `_busy`, обернуть `ex.Message` | `AddPackageFileDialog.razor` |
| E9 | ViewLicenseDialog: форматировать весь XML, а не только корень; подпись «не XML, показан исходный текст»; убрать `StateHasChanged` в `OnParametersSet`; проверить `copyToClipboard`; `role="region" tabindex="0"`; Copy как основное действие | `ViewLicenseDialog.razor` |
| E10 | ArtifactTreeNode: подписи чекбоксов, `AriaLabel` у раскрытия, хранение раскрытия в родителе, пояснение про выбор папки | `ArtifactTreeNode.razor`, `Packages.razor:571` |
| E11 | Load from build: вынести в `LoadFromBuildDialog.razor`, кнопку «Search builds» переименовать в «Load builds», алерт лимита сделать подсказкой, шаг 1/2 видимый | `Packages.razor:443-625` |
| E12 | Единый «Package contents» вместо «Properties»/«Manage content»; «Package type» везде, «Format» убрать | `Packages`, `PackageDetails` |

## Волна 6 — Home, лог-вьюер, служебные страницы (P1/P2, около 3 дней)

| # | Задача | Где |
|---|---|---|
| F1 | Home: первым блоком «Требует внимания» (Failed за 7 дней, NeedsReview, Running/Queued, предупреждения инструментов), ссылки в History с предустановленным фильтром по столбцу Status | `Home.razor:51-137` |
| F2 | Home: доки API/Swagger вниз и свернуть, убрать дубль алерта, состояние загрузки/ошибки/пустое с CTA «Deploy your first package», ссылки вместо `@onclick` на карточках | `Home.razor:10-110` |
| F3 | Лог-вьюер: `role="log"` + `aria-label`, статусная строка `aria-live="polite"` вне лога, кнопка «Jump to latest», автоскролл по позиции до добавления, авто-выключение при прокрутке вверх, Copy/Download .log, фильтр по столбцу Level | `DeploymentDetail.razor:146-162`, `log-scroll.js` |
| F4 | Высота строки лога: отказаться от фиксированного `ItemSize=22` (nowrap + горизонтальный скролл или раскрытие) | `DeploymentDetail.razor:154` |
| F5 | DeploymentDetail: состояние «не найдено» и ошибка загрузки вместо вечного спиннера | `DeploymentDetail.razor:164-167` |
| F6 | `Error.razor`: MudBlazor вместо Bootstrap-классов, понятный текст, Request ID с копированием, «Back to Dashboard», текст для разработки только в Development | `Error.razor` |
| F7 | `Routes.razor`: темизованная страница 404 | `Routes.razor` |
| F8 | Свой хостинг Roboto вместо Google Fonts, `color-scheme`, динамичный `theme-color` | `App.razor:7,13` |
| F9 | Вынести документацию из Settings («Deployment Info», «Getting Started») на страницу Help, реальный статус вместо «You are here» | `Settings.razor:243-443` |

## Волна 7 — гигиена и рефакторинг (P2, около 4 дней)

| # | Задача |
|---|---|
| G1 | Цвета в `app.css`: `a`, `.valid/.invalid`, `.validation-message`, тень sticky-колонки, `color:white` в нумерованных маркерах (через `*-text` палитры), `rgba(0,0,0,…)` на `color-mix` из палитры |
| G2 | Inline-стили в классы (`.dp-*`): список по аудиту (Deploy 37, 81, 137, 144, 150, 182, 266; Packages 23, 268, 353, 361, 465, 466, 511, 563; Environments 194, 195, 199, 254; Settings 72; Home 13) |
| G3 | `Typo.subtitle1/2` заменить (Deploy 265, 277; Packages 227, 495, 562; PackageDetails 36, 86, 116; Environments 189, 250, 414-475) |
| G4 | Единый регистр заголовков (sentence case) и тексты: `!` в сообщениях, plural-формы, «Friendly Name» — один вариант, «SP/Service Principal/App Registration» — один вариант, без эмодзи и капса в диалоге удаления |
| G5 | Общие хелперы: `FormatSize` (с GB), `PkgTypeColor` → `PackageTypeChip`, `FormatTime`; удалить дубли |
| G6 | Распил: `Environments` → `SpSetupGuideDialog`, `ImportFromScriptDialog`; `Deploy` → `ReleasePipelineDialog` (+ `MudStepper`); `Packages` → диалоги Merge/Edit/LoadFromBuild/ArchiveTable |
| G7 | Motion: `.packages-drop-zone` на `var(--dp-ease-out)` + в блок reduced-motion; убрать `translateY` из `@starting-style` при reduced-motion; проверить, что `.mud-button-root` не затирает чужие transition |
| G8 | Мелочи: `_logger_ConvertLog` (странное имя), `colspan="8"` вычислять, `DialogOptions` (`MaxWidth`/`FullWidth`) по UI-PATTERNS, Dismiss-страховка у диалога Release Pipeline на время загрузки, `devOpsTaskUrl` (мёртвое поле), `PageTitle` у страниц, About-диалог и футер: не дублировать контакты три раза |
| G9 | Проверка токенов: каждый токен в `tokens.css` где-то используется (правило 2 файла); обновить таблицу в `EPIC-UI-OVERLAP-FIX.md` |

## Тесты и приёмка

- Автотесты: bulk delete (A7), статус-лейблы (A2), форматирование времени (C4), валидация GUID/URL (D1), reconnect-логика (B4, интеграционный).
- Ручная проверка каждой волны: светлая и тёмная тема, клавиатура (Tab/Enter/Esc/пробел), экран 1280 и 390 px, скринридер на три ключевых потока (загрузить пакет, запустить деплой, разобрать NeedsReview).
- Автопроверка на запрет быстрого фильтра: тест или grep-проверка в CI на `Placeholder="Search"` над таблицами и `FilterFunc` без привязки к столбцу.
- Каждая волна — отдельная ветка/релиз, запись в `RELEASE_NOTES`.

## Что не проверено аудитом

- Страница `MainLayout`/`NavMenu` и `DeploymentStatusDisplay.cs` прочитаны частично. Тексты ссылок и роли в навигации нужно перепроверить в B/A-волнах.
- Контраст и тема проверялись по коду, не в браузере. Живой проход по обеим темам нужен в Волне 1.
- Эндпоинт `/api/packages/upload` (аутентификация и antiforgery) вынесен как вопрос к бэкенду, в план не включён.

## Оценка

Около 25 рабочих дней суммарно по семи волнам. Волны 1–2 закрывают все P0 и дают основной эффект. Остальные идут независимо, в любом порядке, кроме C1, от которого зависят A1 и часть F1.
