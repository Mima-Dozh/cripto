# Запуск API

В этой папке находится точка входа ASP.NET Core: `Program.cs`.
Она вызывает `Startup.RunAsync(args)`. Класс `Startup` настраивает Kestrel,
регистрирует зависимости через `ConfigureServices`, подключает middleware и
маршруты через `Configure`, затем запускает приложение. Режим `--migrate`
также обрабатывается в `Startup`, без запуска API и подключения к RabbitMQ и Redis.
Нужны .NET 10 SDK, Redis и отдельно запущенные RabbitMQ producer и consumer.
Адреса workers задаются через `BROKER_PRODUCER_URL` (по умолчанию порт 8082) и
`BROKER_CONSUMER_URL` (8083). Их остановка не блокирует запуск самого API.

```sh
./start.sh
```

Скрипт собирает проект и запускает API на `http://127.0.0.1:8081`,
gRPC — на `127.0.0.1:50051`. Проверка: `GET /healthz`.
На HTTP-порту Grpc.AspNetCore.Web принимает бинарные запросы Connect-Web.
Оба транспорта вызывают одни и те же реализации gRPC-сервисов; проверка Origin
и cookie/Bearer-авторизация выполняются в `ChatEndpoint`.
Данные по умолчанию сохраняются в `course26/data`.

Запуск через SDK из корня `course26`:

```sh
DATA_DIR="$PWD/data" dotnet run --project server/gRPC/Course26.Server.csproj
```

Конфигурация и устройство DI описаны в `server/README.md` относительно корня проекта.

Код доступа к SQLite вынесен в `server/DataAccess/` (описание — `server/DataAccess/README.md`).

Миграции выполняются автоматически. Для обновления только схемы без RabbitMQ, Redis и HTTP:

```sh
DATA_DIR="$PWD/data" dotnet run --project server/gRPC/Course26.Server.csproj -- --migrate
```
