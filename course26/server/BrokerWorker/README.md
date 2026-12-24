# Независимые процессы RabbitMQ

Из корня проекта:

```sh
./server/BrokerWorker/start.sh producer
./server/BrokerWorker/start.sh consumer
```

RABBITMQ_URI задаёт AMQP URI. По умолчанию адрес собирается из RABBITMQ_HOST и
RABBITMQ_PORT общего .env. BROKER_WORKER_URL переопределяет адрес gRPC worker (HTTP/2);
иначе используются PRODUCER_HOST/PORT или CONSUMER_HOST/PORT.
API получает BROKER_PRODUCER_URL и BROKER_CONSUMER_URL.

Сервис `course26.broker.BrokerTransport`:
- Producer: `Send`.
- Consumer: `Receive`, `Ack`, `Nack`, `Discard`.
- Оба: `Remove` и `Check`.

`Check` сообщает о готовности gRPC-процесса без подключения к RabbitMQ.
Запрос содержит room, members, user и fragment, reply или delivered.
Контракт находится в `../../proto/broker/broker.proto`.
Настройка сервера — `Startup.cs`, обработчики — `BrokerService.cs`.
Старые HTTP/JSON-ручки удалены; внутренние методы доступны только доверенному API.
URL сохраняет схему `http://`: worker использует HTTP/2 без TLS.
API и оба worker необходимо обновлять вместе.

Проверка процесса из корня проекта после сборки Tests:

```sh
dotnet server/Tests/bin/Release/net10.0/GrpcSmoke.dll --broker-check http://127.0.0.1:8082
```

Канал publisher использует confirms; consumer держит не более одного ожидающего
ACK блока на получателя. Через 30 секунд неподтверждённый блок возвращается в очередь.
Квитанции не переживают падение consumer: AMQP delivery tags привязаны к каналу.
RabbitMQ автоматически возвращает неподтверждённые сообщения при закрытии соединения.
После BasicAck выполняется QueueDeclarePassive по тому же каналу для подтверждения
обработки ACK брокером. Подтверждённую запись нельзя получить повторно из очереди.

Отмена хранится в SQLite API; API подтверждает отменённые/доставленные дубли без
выдачи клиенту. Очереди durable, сообщения persistent, TTL и dead-letter отсутствуют.
Шифротекст удаляется из SQLite при клиентском ACK. При неопределённом исходе
публикации допустимы дубли, устраняемые API по идентификаторам блока.

Compose использует отдельный том rabbit_messages. Прежние данные брокера не
переносятся и не удаляются автоматически. Для внешнего брокера передайте учётные
данные через окружение; разрешение guest в Compose предназначено только для локального запуска.
