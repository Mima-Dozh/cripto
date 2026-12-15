# Infrastructure

RabbitMessageBroker реализует IMessageBroker через RabbitMQ.Client. Устойчивые direct
exchanges и очереди получателей, persistent-публикация с confirms, manual ACK/NACK.
ACK удаляет запись из очереди. Закрытие канала возвращает неподтверждённые записи.
Отмена и дедупликация принадлежат ApplicationCore и SQLite.

RemoteMessageBroker обращается к двум HTTP workers: Send — producer,
Receive/Ack/Nack — consumer. Оба поддерживают удаление комнаты.

RedisSessionStore реализует ISessionStore и использует общий IConnectionMultiplexer.
Security предоставляет scrypt, SHA-256, RNG и проверку DH.
DiffieHellmanConfiguration генерирует и сохраняет параметры группы в DATA_DIR.
