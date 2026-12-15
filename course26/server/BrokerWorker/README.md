# Независимые процессы RabbitMQ

Из корня проекта:

```sh
./server/BrokerWorker/start.sh producer
./server/BrokerWorker/start.sh consumer
```

RABBITMQ_URI задаёт AMQP URI. По умолчанию адрес собирается из RABBITMQ_HOST и
RABBITMQ_PORT общего .env. BROKER_WORKER_URL переопределяет адрес HTTP worker;
иначе используются PRODUCER_HOST/PORT или CONSUMER_HOST/PORT.
API получает BROKER_PRODUCER_URL и BROKER_CONSUMER_URL.

Producer: POST /send. Consumer: POST /receive, /ack, /nack. Оба: POST /remove.
GET /healthz сообщает о готовности HTTP-процесса. Запрос содержит room, members,
user и fragment либо reply. Внутренние ручки доступны только доверенному API.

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
