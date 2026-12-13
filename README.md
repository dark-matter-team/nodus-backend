# Nodus Backend (.NET 10 Web API)

## Вимоги
- **.NET 10 SDK**
- **PostgreSQL 16** (локально або через Docker)

## Швидкий старт (Локальний запуск)

1. **Запустити базу даних PostgreSQL** (якщо використовується Docker):
   ```bash
   docker compose up -d
   ```
   *(Або використовувати локально встановлений PostgreSQL 16 на порту `5432`, налаштування підключення — у `Nodus.Api/appsettings.Development.json`).*

2. **Запустити сервер та відкрити Swagger UI:**
   ```bash
   cd Nodus.Api
   dotnet run
   ```
   Після запуску сторінка з усіма 20 ендпоінтами доступна в браузері за адресою:
   `http://localhost:5033/swagger`

### Міграції БД
Міграції застосовуються самі під час старту сервера: він створює таблиці в порожній базі й доганяє стару після `git pull`. У лозі видно, які міграції застосовано. Якщо міграція падає, сервер не стартує, а помилка видна в лозі.

- Вмикає це налаштування `Database:ApplyMigrationsOnStartup` (`true` в `appsettings.json`). На Azure — App Setting `Database__ApplyMigrationsOnStartup`.
- Вимкнути: `"Database": { "ApplyMigrationsOnStartup": false }` у `appsettings.Development.json`. Тоді застосовуйте міграції вручну:
  ```bash
  cd Nodus.Api
  dotnet ef database update
  ```
- Застосовувати міграції під час старту безпечно лише для одного екземпляра сервера, як у нас зараз.

## Структура проєкту

Чотири проєкти-шари. Межі між ними перевіряє компілятор: шар не може використати код шару, на який у нього немає посилання.

| Проєкт | Що містить | Залежить від |
|---|---|---|
| `Nodus.Domain` | Сутності (`User`, `Roadmap`, `RoadmapNode`, `NodeChecklistItem`, `NodeResource`), enum'и, `FieldLimits` | нічого |
| `Nodus.Application` | Сценарії (сервіси Roadmaps, Nodes, Catalog, Auth, Generation) та їхні DTO; інтерфейси до всього зовнішнього (`IAppDbContext`, `IEmailSender`, `IAiGenerationClient`, `ITokenService`, `IPasswordHasher`, `IGoogleTokenValidator`); час — через `TimeProvider` з .NET; винятки; options | `Domain` |
| `Nodus.Infrastructure` | Реалізації інтерфейсів: `AppDbContext` + конфігурації сутностей + міграції, MailKit, клієнт AI-сервісу, JWT / BCrypt / Google, фонові воркери | `Application`, `Domain` |
| `Nodus.Api` | Контролери, middleware (обробка помилок, rate limits, перевірка версії токена), `Program.cs` — збирає все через DI | `Application`, `Infrastructure` |

**Правило залежностей:** посилання йдуть лише всередину: `Api → Infrastructure → Application → Domain`. `Domain` і `Application` нічого не знають про HTTP, PostgreSQL, SMTP чи AI-провайдера — лише про свої інтерфейси.

**Куди класти новий код:**
- нова таблиця / поле → сутність у `Domain`, конфігурація й міграція в `Infrastructure`;
- нова бізнес-логіка → сервіс у `Application`;
- виклик зовнішньої системи → інтерфейс в `Application`, реалізація в `Infrastructure`;
- новий ендпоінт → тонкий контролер в `Api`, який лише викликає сервіс з `Application`.

**Окремого репозиторію на кожну сутність немає:** сервіси працюють через `IAppDbContext`, бо EF Core вже реалізує repository і unit of work.

**Стан переходу:** зараз у `Domain` перенесено сутності, enum'и та `FieldLimits`; у `Application` — винятки, `IAppDbContext`, контракт AI-генерації (`IAiGenerationClient` і чернетка дерева у форматі відповіді AI-сервісу), маппер чернетки в дерево, `GenerationService` і `GenerationProcessor` (обробка черги генерацій); у `Infrastructure` — HTTP-клієнт AI-сервісу і фоновий `GenerationWorker`. Решта коду поки лежить у `Nodus.Api` і переїжджає невеликими PR без зміни поведінки. Новий код одразу пишемо у правильному шарі.

### AI-генерація

Дерево будує окремий AI-сервіс із репозиторію `agent` (`RemoteAiGenerationClient`, `POST /v1/generate`, контракт — `ai-service-contract.md`). Своєї копії ШІ-коду і ключів моделі в бекенді немає. Налаштування — секція `Ai` в `appsettings.json`:
- `Ai:BaseUrl` — адреса сервісу: локально `http://localhost:5191`, на Azure — внутрішня адреса `nodus-ai`;
- `Ai:ApiKey` — той самий ключ, що `Service:ApiKey` у сервісі: локально `local-dev-key`, на Azure — секрет, не в Git.

Без цих двох значень бекенд не стартує (налаштування перевіряються при запуску).

Локально без ключів моделі: у репозиторії `agent` запустити сервіс із фейковим провайдером — `Agent__Provider=Fake dotnet run --project src/Roadmap.Api`. Він одразу повертає однакове дерево, без мережі й без витрат.

Бекенд надсилає `X-Request-Id` = id генерації (видно в логах обох сервісів), робить один повтор, якщо сервіс не відповів, і один — на `429` з коротким `Retry-After`; `503`, таймаут (`Ai:TimeoutSeconds`, 200 с) і скасування не повторює. Відповідь перевіряється (`AiDraftValidator`) до збереження дерева.

## Архітектурні рішення

Записані в [`docs/decisions/`](docs/decisions/): чому так, які були варіанти і коли переглянути.
