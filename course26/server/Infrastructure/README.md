# Infrastructure

RabbitMessageBroker реализует IMessageBroker через RabbitMQ.Client. Устойчивые direct
exchanges и очереди получателей, persistent-публикация с confirms, manual ACK/NACK.
ACK удаляет запись из очереди. Закрытие канала возвращает неподтверждённые записи.
Отмена и дедупликация принадлежат ApplicationCore и SQLite.

RemoteMessageBroker обращается к двум gRPC workers (HTTP/2): Send — producer,
Receive/Ack/Nack/Discard — consumer. Оба поддерживают удаление комнаты и проверку готовности Check.
Контракт ../../proto/broker/broker.proto генерирует C#-клиент и базовый класс сервиса.
BrokerProtocol сохраняет поля фрагмента и типы ошибок при передаче через gRPC.

RedisSessionStore реализует ISessionStore и использует общий IConnectionMultiplexer.
Security предоставляет scrypt, SHA-256, RNG и проверку DH.
DiffieHellmanConfiguration генерирует и сохраняет параметры группы в DATA_DIR.
