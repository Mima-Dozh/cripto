# Сервер C# / .NET 10

ASP.NET Core обслуживает настоящий HTTP/2 gRPC (50051) и бинарный unary
gRPC-Web (8081). Оба транспорта через ChatEndpoint вызывают один ChatApplication. Статические
файлы клиента сервер не раздаёт. Контракт: `proto/chat/chat.proto` относительно корня проекта.

Общий корень для путей в `.csproj` задаётся свойством `Course26Root` в
`Directory.Build.props`. Ссылки на проекты, контракты и конфигурацию строятся от него.

Нужны .NET 10 SDK, Redis и отдельные RabbitMQ workers. Команды для workers из корня
курсовой: `./server/BrokerWorker/start.sh producer` и `./server/BrokerWorker/start.sh consumer`.
API запускается из каталога `server`:

```sh
dotnet build gRPC/Course26.Server.csproj -c Release
./start.sh
```

Скрипт использует `course26/data`, сохраняя существующую SQLite. При запуске
DLL напрямую DATA_DIR по умолчанию равен `data` относительно текущего каталога.
Пакеты NuGet восстанавливаются по `.csproj`. Файлы `packages.lock.json` создаются
локально и игнорируются Git; Docker не требует их наличия.

Сетевые значения загружаются из корневого `.env` (при сборке копируется как
`network.env`). `COURSE26_CONFIG` задаёт другой путь. Переменные окружения
переопределяют файл; URL workers собираются из `PRODUCER_HOST/PORT` и
`CONSUMER_HOST/PORT`, если полный URL не задан.

| Переменная | По умолчанию |
| --- | --- |
| HOST / PORT | 127.0.0.1 / 8081 |
| GRPC_HOST / GRPC_PORT | 127.0.0.1 / 50051 |
| BROKER_PRODUCER_URL | http://127.0.0.1:8082 |
| BROKER_CONSUMER_URL | http://127.0.0.1:8083 |
| REDIS_CONNECTION | 127.0.0.1:6379 |
| REDIS_KEY_PREFIX | course26:session: |
| DATA_DIR | data |

`GET /healthz` доступен после проверки Redis, подготовки DH и восстановления
маршрутов комнат из SQLite. Доступность RabbitMQ workers не блокирует старт API.

- `gRPC/Program.cs` — точка входа, вызывающая `Startup.RunAsync(args)`.
- `gRPC/Startup.cs` — запуск приложения, настройка Kestrel, DI и HTTP/gRPC-конвейера.
- `gRPC/Services/BrowserSecurityMiddleware.cs` — заголовки безопасности; кадры gRPC-Web обрабатывает стандартный Grpc.AspNetCore.Web.
- `gRPC/Services/ChatService.cs` — RPC доставки сообщений и запроса их статуса.
- `gRPC/Services/MessageDeliveryWorker.cs` — повторная отправка неподтверждённых фрагментов из SQLite.
- `gRPC/Services/ChatEndpoint.cs` — преобразование protobuf ↔ модели приложения и ошибок.
- `ApplicationCore/Services/ChatApplication.cs` — авторизация, ACL, комнаты, сессии и квитанции.
- `DataAccess/Database.cs` — SQLite и SQL с параметрами.
- `DataAccess/MessageDelivery.cs` — durable outbox, статусы сообщений, дедупликация и квитанции ACK.
- `DataAccess/Migrations/` — версии схемы и автоматическое применение миграций.
- `Infrastructure/Sessions/RedisSessionStore.cs` — сессии в Redis с фиксированным TTL.
- `Infrastructure/Messaging/RabbitMessageBroker.cs` — устойчивые очереди, publisher confirms и удаление по ACK.
- `Infrastructure/Messaging/RemoteMessageBroker.cs` — gRPC-клиент двух независимых workers.
- `BrokerWorker/Startup.cs` — запуск gRPC-процесса в режиме producer или consumer.
- `BrokerWorker/BrokerService.cs` — внутренние gRPC-методы работы с RabbitMQ.
- `Infrastructure/Security/Security.cs` — совместимый scrypt (Bouncy Castle), SHA-256, RNG и проверка DH.
- `Tests/` — исполняемый тест настоящего HTTP/2 gRPC-клиента.

Состояние и SQLite защищены SemaphoreSlim. На время long polling блокировка
отпускается; после получения повторно проверяются сессия и подключение,
при закрытом подключении сообщение возвращается NAK. Сессии хранятся в Redis с TTL 12 часов,
пароли и публичные ключи совместимы с предыдущей C++-версией.

Из корня курсовой `npm test` собирает C#-сервер и gRPC-тест, проверяет
TypeScript и запускает клиентские и интеграционные проверки с реальными RabbitMQ и Redis.

## Архитектура

Используется Clean Architecture из [Microsoft Learn](https://learn.microsoft.com/ru-ru/dotnet/architecture/modern-web-apps-azure/common-web-application-architectures).
API, producer и consumer развёртываются отдельными процессами; проекты разделяют ответственность,
а зависимости направлены к ядру:

```text
gRPC ────────────────> ApplicationCore
 ├──> Infrastructure ───> ApplicationCore
 └──> DataAccess ────────> ApplicationCore
BrokerWorker ───> Infrastructure ───> ApplicationCore
```

- `ApplicationCore` — модели запросов и результатов, сценарии, проверки, ошибки,
  интерфейсы хранилища, брокера и криптографии. Нет ссылок на другие проекты,
  ASP.NET, gRPC, SQLite, RabbitMQ или Redis. Единственный пакет — абстракции журналирования.
- `Infrastructure` — реализации RabbitMQ, RedisSessionStore и криптографических операций.
- `DataAccess` — инфраструктура хранения, выделенная в отдельную библиотеку:
  SQLite и SQL-миграции. Контракт `IChatStore` принадлежит ядру.
- `gRPC` — внешний слой: Kestrel, gRPC/gRPC-Web, отображение контрактов и ошибок,
  конфигурация и композиция DI. Только точка композиции создаёт реализации
  инфраструктуры; транспортные обработчики вызывают интерфейс приложения.
- `Tests` — проверки DI, границ архитектуры, миграций и настоящий gRPC-клиент.

Контракты в `proto/` описывают сервисы Chat (доставка сообщений), Auth, KeyExchange,
Account (состояние пользователя), Contacts и Rooms. Каждый RPC имеет собственные
protobuf-запрос и ответ. Модели ядра — обычные C#-классы;
присутствие необязательных `accept` и `part` сохраняется при преобразовании.
Существующие SQL-миграции и данные не меняются. `ChatApplication` хранит состояние
в singleton; все gRPC-сервисы используют общий `ChatEndpoint` для браузерных и нативных вызовов.

## Dependency Injection

`AddCourse26` в `gRPC/Services/ServiceCollectionExtensions.cs` регистрирует:

- `ISessionStore → RedisSessionStore` и `IConnectionMultiplexer` — singleton для сессий.
- `IChatStore → Database`, `IMessageBroker → RemoteMessageBroker`, `IServerSecurity → Security`
  и `TimeProvider.System` как singleton. Контейнер освобождает SQLite, HTTP-клиенты workers и соединение Redis.
- `ChatApplication` и `IChatApplication` как **один** singleton: нативный gRPC и
  gRPC-Web используют общие сессии, подключения и квитанции.
- `CookieAuthentication` и `BrowserSecurityMiddleware` как transient; `ChatEndpoint` проверяет Origin и режим авторизации.
- `SessionInitialization` проверяет Redis до запуска API.
- `BrokerInitialization` как hosted service: восстановление участников комнат из SQLite
  в маршрутизатор; прямого подключения API к RabbitMQ нет.

`ChatApplication` зависит от интерфейсов ядра. Тип сообщения брокера `BrokerMessage`
не зависит от RabbitMQ.Client. Проверки формата остаются чистыми статическими
функциями; хеширование, генерация ID и DH-проверка внедряются как сервис.
Настройки передаются через `ServerOptions`; прежние переменные окружения сохранены.
Контейнер проверяет граф зависимостей и времена жизни при запуске.

Проверка DI без реального брокера:

```sh
dotnet build Tests/GrpcSmoke.csproj -c Release
dotnet Tests/bin/Release/net10.0/GrpcSmoke.dll --di
```

Тест подменяет брокер и часы, проверяет восстановление очередей, общий экземпляр
для обоих транспортов и истечение сессии. Он также включён в `npm test`.

## Папка запуска API

`gRPC/` содержит запускаемый ASP.NET Core-проект, Program.cs, Startup.cs, DI-регистрации,
транспортные адаптеры и собственный start.sh. `Tests/` расположен отдельно и ссылается на
проект `gRPC/Course26.Server.csproj`.

При работающих RabbitMQ и Redis:

```sh
cd gRPC
./start.sh
```

API: `http://127.0.0.1:8081`, gRPC: `127.0.0.1:50051`.
Скрипт сохраняет прежний каталог данных `course26/data`.
Запуск `./start.sh` из `server/` также работает через обёртку.

## Миграции базы

Миграции применяются автоматически до запуска API и сохраняют существующие
аккаунты, контакты и комнаты. История находится в `schema_migrations`.
Подробности и правила добавления новых версий: [DataAccess/Migrations](DataAccess/Migrations/README.md).

Из корня `course26` миграции можно выполнить отдельно от RabbitMQ, Redis и HTTP:

```sh
DATA_DIR="$PWD/data" dotnet run --project server/gRPC/Course26.Server.csproj -- --migrate
```

## Семантика RabbitMQ

Устойчивый direct exchange направляет блок по recipient в очередь получателя.
Persistent-публикация подтверждается publisher confirm. Consumer использует
manual ACK: BasicAck удаляет запись, BasicNack возвращает её в очередь.
Разрыв соединения возвращает неподтверждённые записи. SQLite хранит статусы
доставки, отмену и квитанции для повтора ACK. Отдельных offsets и TTL нет.

```sh
dotnet server/Tests/bin/Release/net10.0/GrpcSmoke.dll --rabbitmq amqp://localhost:5672
```

## Проверка генерируемых параметров DH

После сборки `Tests/GrpcSmoke.csproj` из корня проекта:

```sh
dotnet server/Tests/bin/Release/net10.0/GrpcSmoke.dll --dh-storage
dotnet server/Tests/bin/Release/net10.0/GrpcSmoke.dll --dh /tmp/course26-dh-check-new
dotnet server/Tests/bin/Release/net10.0/GrpcSmoke.dll --di /tmp/course26-dh-check-new
```

Для `--dh` выбирайте новый тестовый каталог, отдельно от рабочих данных.
Проверяются генерация, повторная загрузка, проверка публичных ключей и сохранение
параметров комнаты. `--dh-storage` проверяет хранение p/g в SQLite,
конкурентную инициализацию и отказ от некорректных параметров. `--di` принимает
каталог с подготовленной SQLite и также проверяет передачу новых параметров через
protobuf и подключение к новым и старым комнатам.

Обработчики `ChatService`, `AuthService`, `KeyExchangeService`, `AccountService`,
`ContactsService` и `RoomsService` зарегистрированы отдельно.
Grpc.AspNetCore.Web передаёт браузерный вызов в соответствующий gRPC-обработчик;
внутренний результат ApplicationCore проецируется только на поля ответа этого RPC.
Cookie авторизации имеет Path=/ для доступа ко всем сервисам.
