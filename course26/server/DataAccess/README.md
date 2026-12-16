# DataAccess — работа с базой данных

- `server/ApplicationCore/Interfaces/IChatStore.cs` (от корня проекта) — контракт доступа к пользователям, контактам и комнатам.
- `Database.cs` — SQLite: соединение, запуск миграций, параметризованные запросы и операции хранения.
- `MessageDelivery.cs` — реализация `IMessageDeliveryStore`: сообщения, зашифрованная
  очередь фрагментов, статусы, идемпотентность и постоянные квитанции ACK.

Единая миграция `0001_InitialSchema.cs` создаёт все таблицы, включая
`messages`, `message_fragments`, `message_receipts`.
Шифротекст хранится до ACK/отмены; затем payload очищается, а хеш и идентификаторы
остаются для устранения дублей. Переходы статусов и запись фрагментов транзакционны.

Пространство имён: `Course26.Server.DataAccess`. Реализация регистрируется в DI через
`AddCourse26` как singleton; контейнер освобождает соединение при завершении.
Доступ из ChatApplication сериализуется общим SemaphoreSlim.

Расположение файла `server.sqlite` задаётся DATA_DIR. При запуске через
`gRPC/start.sh` по умолчанию используется каталог `course26/data`.

Это отдельная библиотека `Course26.DataAccess.csproj`, расположенная рядом с `gRPC`.
API подключает её через ProjectReference; зависимости SQLite находятся в этой библиотеке.

- [Migrations](Migrations/README.md) — миграции в C# с SQL-командами, история и транзакционное обновление схемы.

DataAccess зависит от ApplicationCore и реализует его интерфейс. Ядро не ссылается на DataAccess.
