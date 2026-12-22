# EPIC — Паритет с PPAC-подходом (движок деплоя)

**Заведён:** 2026-12-21
**Старт работ:** 2026-12-24 (четверг) — по решению владельца «делать будем с четверга».
**Повод:** разбор родственного проекта [NathanClouseAX/d365fo-cicd-ppac](https://github.com/NathanClouseAX/d365fo-cicd-ppac)
(Azure DevOps пайплайны для CI/CD D365 F&O без LCS). Сравнили их механику с нашим движком.

## Контекст: что у нас УЖЕ есть (проверено по коду 2026-12-21)

Чтобы не строить дубли:

- **Readiness-gate перед деплоем — реализован и ON по умолчанию.** До длинного `pac package deploy`,
  пока деплой ещё отменяем, движок делает:
  1. `PacAuthService.BindAsync` — `pac auth create/select/who` с отловом «Could not connect / not a
     member / Forbidden».
  2. `PreDeployAuthValidator` — подтверждает, что бинд именно к нужному окружению (URL/имя/friendly name).
  3. `PreDeployFoHostValidator` — `pac package show` ловит «FO Application Host занят /
     ExternalOrchestration / не в Ready state», бросает «подожди и повтори, установку не начинали».
     Включается `VerifyFoHostReadyOnDeploy` (дефолт true — ON).
- **Кнопка проверки статуса окружения — есть.** Environments → на строке с Service Principal иконка
  `NetworkCheck` «Test connection» (`Environments.razor` → `TestRowConnection` →
  `EnvironmentService.TestConnectionAsync` → `pac auth who` + показ Organization friendly name).
  Более глубокий standalone-probe (`package show`) невозможен без пакета-zip.

## Задачи к реализации

### P1 — Таймаут деплоя (реальная дыра) — ✅ СДЕЛАНО (2026-12-21)
**Проблема:** `PacCliExecutor.RunAsync` делает `await process.WaitForExitAsync()` **без таймаута и без
CancellationToken**. Отмена разрешена только до старта install; после — запрещена. Зависший `pac`
висит вечно и блокирует всю очередь (воркер один, деплои сериализованы).
**Файл:** `src/DeployPortal/Services/Deployment/PacCli/PacCliExecutor.cs:121`.
**Решение (согласовано):** настройка `DeployTimeoutMinutes` (дефолт 240). По истечении — kill процесса
+ статус **NeedsReview** (не Failed: исход неизвестен). Протянуть CancellationToken/таймаут в
`ExecuteAsync`/`RunAsync`, прокинуть из deploy-пути. Настройка в Settings (ключ в `FileSettingKeys`).
**Тест:** процесс, который висит дольше таймаута → kill + NeedsReview; нормальный деплой не тронут.

### P2 — Авто-ожидание занятого хоста (delta к readiness) — ✅ СДЕЛАНО (2026-12-22)
**Идея (их подход):** вместо «упали сразу, повторишь руками» — поллить занятый FO-хост с бэкоффом
до таймаута (у них 30 мин), и начинать install как освободится.
**Где:** вокруг `PreDeployFoHostValidator` / deploy-пути в `DeployService`.
**Открытый вопрос:** бюджет ожидания и интервал поллинга (предложить дефолты, напр. ждать до 30 мин,
проба каждые 60 с). Держать окно отменяемым (пока не стартовал install — отмена работает).
**Тест:** busy → busy → ready ⇒ дождались и пошли; busy до таймаута ⇒ понятный отказ, install не начат.

### P3 — Нотификации о завершении деплоя — ⏸ ОТЛОЖЕНО (2026-12-22, решение владельца «пока обойдёмся — посмотрим как пойдёт»)
**Опасение владельца:** «у нас нет аутентификации, как это делать». Варианты по сложности auth:
- **In-app (0 auth):** уже есть SignalR live-лог; добавить toast/баннер «деплой X: Success/Failed».
- **Telegram (bot-token + chat-id в секретах):** не OAuth, просто токен. Дёшево.
- **Teams/Email:** Teams incoming webhook Microsoft сворачивает; SMTP = логин/пароль. Не советуем.
**Открытый вопрос (не решён):** только in-app toast, или ещё Telegram-канал?

## Антипаттерны их реализации (наши анти-требования — НЕ повторять)
- Verify-джоб глотает ошибки API → exit 0 (недоступный API = «успех»). У нас Judge честнее
  (неполный лог → NeedsReview).
- Статус читается из состояния окружения, а не из операции деплоя → промежуточное состояние = зелёно.
- `cleanup` без guard на пустой список веток → при выключенном dry-run снёс бы все branch-окружения.
- DMF refresh с `waitUntilFinished:false` стартует, не дождавшись copy БД.

## Прогресс
- 2026-12-21 — эпик заведён, находки зафиксированы.
- 2026-12-21 — **P1 реализован** (владелец попросил стартовать раньше четверга). `ExecuteAsync`/`DeployAsync`
  получили `TimeSpan? timeout`; `PacCliResult.TimedOut`; по таймауту — kill дерева процессов + ExitCode -1;
  `DeployService` при `TimedOut` отдаёт NeedsReview минуя Judge; настройка `DeployTimeoutMinutes` (дефолт 240,
  0 = выкл) в Settings UI. Тесты: реальный kill по таймауту, «успел в срок», NeedsReview в DeployService.
  Всего 184 теста зелёные.
- 2026-12-22 — **P2 реализован.** `PreDeployFoHostValidator` теперь при занятом хосте (busy-маркеры)
  не падает сразу, а переопрашивает `pac package show` каждые 60с до бюджета `FoHostReadyWaitMinutes`
  (дефолт 15, 0 = падать сразу — прежнее поведение). Проброшен host-`CancellationToken` через
  `IDeploymentValidator.ValidateAsync` и `IDeployService.DeployPackageAsync` → ожидание прерывается при
  остановке приложения. Настройка в Settings UI (зависит от probe-переключателя). Пользовательский
  Cancel отрабатывает на гейте после текущего ожидания (ограничение первой версии — см. ниже).
  Тесты: дождались готовности (2 пробы), бюджет исчерпан → отказ, отмена по ct. Всего 187 тестов зелёные.

  **Ограничение P2 (возможный follow-up):** пользовательский Cancel во время ожидания занятого хоста
  применяется не мгновенно, а на гейте `onInstallStarting` после текущего ожидания. Для мгновенной
  отмены нужен per-deployment CancellationTokenSource в оркестраторе, который тронет `CancelAsync`
  (более крупное изменение). Сейчас сознательно не делаем — ждём именно тогда, когда хост занят.
- 2026-12-22 — **P3 отложен** по решению владельца («я думаю мы пока обойдёмся — посмотрим как пойдёт»).
  Канал не выбран; возвращаемся, если появится потребность в уведомлениях о завершении деплоя.
  Итог эпика: P1 и P2 сделаны и закоммичены (`c3f8a36`, `f90b07e`), 187 тестов зелёные.
