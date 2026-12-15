"""Vector figures for render-report.py, using its registered Times New Roman fonts."""
def pipeline():
 d=Drawing(490,300)
 box(d,0,234,140,56,['Открытые данные','метаданные + файл'])
 box(d,175,234,140,56,['Пул до 4 workers','блок 16 байт + HMAC'])
 box(d,350,234,140,56,['Очередь','до 32 блоков'])
 arrow(d,140,262,175,262);arrow(d,315,262,350,262)
 box(d,350,130,140,56,['Один запрос','RoomSend за раз'])
 box(d,175,130,140,56,['Сервер подтвердил','приём блока'])
 arrow(d,420,234,420,186);arrow(d,350,158,315,158)
 arrow(d,245,186,245,234)
 d.add(String(255,208,'Освобождается место',fontName='TNR',fontSize=11))
 box(d,0,130,140,56,['Параметры режима','IV и номер блока','или обратная связь'])
 arrow(d,105,186,200,234)
 for i,t in enumerate(['IV и набивка относятся ко всему сообщению.',
  'Первый блок отправляется сразу; шифрование продолжается при отправке.',
  'Пул держит до 4 результатов; заполненная очередь тормозит выдачу.',
  'Успех передачи - после завершения всех запросов очереди.']):
  d.add(String(245,91-i*18,t,textAnchor='middle',fontName='TNR',fontSize=12))
 return d

def entity(d,x,top,w,title,fields):
 h=29+15*len(fields)
 d.add(Rect(x,top-h,w,h,fillColor=colors.white,strokeColor=colors.black,strokeWidth=.7))
 d.add(Rect(x,top-25,w,25,fillColor=colors.HexColor('#edf1f5'),strokeColor=colors.black,strokeWidth=.7))
 d.add(String(x+9,top-17,title,fontName='TNR-Bold',fontSize=12))
 for i,f in enumerate(fields):
  assert pdfmetrics.stringWidth(f,'TNR',10.5)<w-16, f
  d.add(String(x+8,top-41-i*15,f,fontName='TNR',fontSize=10.5))
 return top-h

def relation(d,points,label,x,y,logical=False):
 for (x1,y1),(x2,y2) in zip(points,points[1:]):
  d.add(Line(x1,y1,x2,y2,strokeColor=colors.black,strokeWidth=.8,strokeDashArray=[4,3] if logical else []))
 d.add(String(x,y,label,fontName='TNR',fontSize=10.5))

def idb_schema():
 d=Drawing(490,390)
 entity(d,0,385,225,'rooms',['PK id: string','a, b; members?: RoomMember[]','algorithm, mode, padding: string','closed: number','publicA?, publicB?: string','connected, peerConnected: boolean','dhModulus, dhGenerator: string'])
 entity(d,265,385,225,'keys',['PK id: string (id комнаты)','privateKey: string','publicKey: string'])
 entity(d,0,178,225,'messages',['PK id: room|sender|message_id','room, sender: string','meta: FileMetadata','blob: Blob','time: number'])
 entity(d,265,178,225,'parts',['PK id: messageId|part','messageId; room; sender; message','part, parts: number','encryptedBlock','INDEX messageId'])
 relation(d,[(225,320),(265,320)],'1:0..1',227,333,True)
 relation(d,[(110,251),(110,178)],'1:N (room)',120,215,True)
 relation(d,[(225,125),(265,125)],'1:N',232,137,True)
 return d

def rooms_schema():
 d=Drawing(490,400)
 entity(d,0,395,225,'users',['PK login: TEXT','salt: TEXT NOT NULL','password: TEXT NOT NULL (хеш)'])
 entity(d,265,395,225,'contacts',['PK (a, b)','a, b: TEXT','requester: TEXT','status: TEXT'])
 entity(d,0,255,225,'rooms',['PK id: TEXT','a, b: TEXT','algorithm, mode, padding: TEXT','closed: INTEGER DEFAULT 0','publicA, publicB: TEXT','dhModulus, dhGenerator: TEXT'])
 entity(d,265,255,225,'room_members',['PK (room, login)','FK room → rooms.id','login: TEXT NOT NULL','position: INTEGER NOT NULL','publicKey: TEXT','UQ (room, position)'])
 entity(d,265,110,225,'schema_migrations',['PK version: INTEGER','name: TEXT NOT NULL','checksum: TEXT NOT NULL','applied_utc: TEXT NOT NULL'])
 relation(d,[(225,355),(265,355)],'1:N',231,368,True)
 relation(d,[(110,321),(110,255)],'1:N',120,285,True)
 relation(d,[(225,200),(265,200)],'1:N',232,212)
 return d

def delivery_schema():
 d=Drawing(490,380)
 entity(d,0,375,225,'messages',['PK (room, sender, message_id)','FK room → rooms.id','sender, message_id, recipient: TEXT','parts: INTEGER (0..1048833)','status: TEXT','envelope: TEXT NOT NULL','created_utc, updated_utc: TEXT'])
 entity(d,265,375,225,'message_fragments',['PK (room, sender, message_id, part)','FK (room, sender, message_id)','  → messages (тот же состав PK)','part: INTEGER (0..1048832)','status: TEXT; payload: TEXT (NULL)','payload_hash: TEXT NOT NULL','attempts: INTEGER DEFAULT 0','retry_at: INTEGER DEFAULT 0'])
 entity(d,265,180,225,'message_receipts',['PK receipt: TEXT','FK (room, sender, message_id, part)','  → message_fragments (PK)','recipient: TEXT; broker_reply: TEXT','acknowledged: INTEGER (0/1)','expires: INTEGER'])
 relation(d,[(225,305),(265,305)],'1:N',232,318)
 relation(d,[(375,226),(375,180)],'1:N',386,199)
 for i,t in enumerate(['envelope:','V, Iv, Delta, Length','Логины sender и recipient:','ссылки без SQL FK']):
  d.add(String(10,171-i*17,t,fontName='TNR',fontSize=11))
 return d

# Sequence diagrams: request arrows are solid; response arrows are dashed.
def sequence_base(labels, height):
 d=Drawing(490,height)
 xs=[55,435] if len(labels)==2 else [45,245,445]
 for x,label in zip(xs,labels):
  box(d,x-45,height-37,90,30,[label])
  d.add(Line(x,height-37,x,15,strokeColor=colors.HexColor('#888888'),strokeWidth=.7,strokeDashArray=[3,3]))
 return d,xs

def seq_arrow(d,x1,x2,y,label,reply=False):
 d.add(Line(x1,y,x2,y,strokeColor=colors.black,strokeWidth=.8,strokeDashArray=[4,3] if reply else []))
 direction=1 if x2>x1 else -1
 d.add(Polygon([x2,y,x2-5*direction,y+2.5,x2-5*direction,y-2.5],fillColor=colors.black,strokeColor=colors.black))
 size=11 if abs(x2-x1)>250 else 10
 assert pdfmetrics.stringWidth(label,'TNR',size)<abs(x2-x1)-6,label
 w=pdfmetrics.stringWidth(label,'TNR',size)
 d.add(Rect((x1+x2-w)/2-3,y+3,w+6,13,fillColor=colors.white,strokeColor=None))
 d.add(String((x1+x2)/2,y+5,label,textAnchor='middle',fontName='TNR',fontSize=size))

def seq_note(d,x,y,w,lines):
 h=15*len(lines)+10
 d.add(Rect(x-w/2,y-h/2,w,h,fillColor=colors.HexColor('#edf1f5'),strokeColor=colors.HexColor('#8798a8'),strokeWidth=.5))
 for i,line in enumerate(lines):
  assert pdfmetrics.stringWidth(line,'TNR',10)<w-8,line
  d.add(String(x,y+(len(lines)-1)*7.5-i*15-3,line,textAnchor='middle',fontName='TNR',fontSize=10))

def rpc_auth():
 d,(a,api)=sequence_base(['Клиент','API'],510)
 seq_note(d,200,448,270,['Регистрация: локально создать salt и вычислить scrypt'])
 seq_arrow(d,a,api,414,'Auth.Register(login, hash, salt)')
 seq_arrow(d,api,a,380,'RegisterResponse: ok',True)
 seq_note(d,245,347,300,['Регистрация завершена; вход выполняется отдельно'])
 seq_arrow(d,a,api,313,'Auth.GetSalt(login)')
 seq_arrow(d,api,a,279,'SaltResponse: salt',True)
 seq_note(d,155,248,200,['Локально: hash = scrypt(password, salt)'])
 seq_arrow(d,a,api,214,'Auth.Login(login, hash)')
 seq_arrow(d,api,a,180,'LoginResponse; шлюз устанавливает HttpOnly-cookie',True)
 seq_arrow(d,a,api,146,'Account.State()')
 seq_arrow(d,api,a,112,'StateResponse: user, contacts, rooms',True)
 seq_arrow(d,a,api,78,'Auth.Logout() - по действию пользователя')
 seq_arrow(d,api,a,44,'LogoutResponse: ok; сессия удалена',True)
 return d

def rpc_keys():
 d,(a,api,b)=sequence_base(['Клиент A','API','Клиент B'],580)
 seq_arrow(d,a,api,518,'Contacts.ContactRequest(B)')
 seq_arrow(d,b,api,484,'Contacts.ContactAnswer(A, true)')
 seq_arrow(d,a,api,450,'Rooms.RoomCreate(B, настройки)')
 seq_arrow(d,api,a,416,'RoomCreateResponse: id',True)
 seq_note(d,245,385,370,['Оба клиента узнают состояние комнаты через Account.State()', 'Далее используются методы сервиса KeyExchange'])
 seq_arrow(d,a,api,344,'GetParameters(room)')
 seq_arrow(d,b,api,314,'GetParameters(room)')
 seq_note(d,245,282,360,['Каждый клиент получает p, g; создаёт DH-пару и сохраняет в IndexedDB'])
 seq_arrow(d,a,api,244,'PublishKey(room, publicA)')
 seq_arrow(d,b,api,214,'PublishKey(room, publicB)')
 seq_note(d,245,180,270,['PublishKey фиксирует подключение пользователя к комнате'])
 seq_arrow(d,a,api,145,'GetPeerKey(room)')
 seq_arrow(d,api,a,115,'user B, publicB',True)
 seq_arrow(d,b,api,85,'GetPeerKey(room)')
 seq_arrow(d,api,b,55,'user A, publicA',True)
 seq_note(d,245,18,345,['Локально: DH + HKDF; сравнение отпечатков; ключи готовы к передаче'])
 return d

def rpc_messages():
 d,(a,api,b)=sequence_base(['Клиент A','API','Клиент B'],560)
 seq_note(d,245,489,360,['Условие: участники подключены, сеансовые ключи получены', 'Повтор для каждого блока: шифрование 16 байт + HMAC, очередь до 32'])
 seq_arrow(d,a,api,442,'Chat.RoomSend(блок, message_id)')
 seq_note(d,245,411,230,['SQLite: queued; ответ без ожидания RabbitMQ'])
 seq_arrow(d,api,a,377,'ok, message_id, status',True)
 seq_arrow(d,b,api,343,'Chat.RoomReceive(room)')
 seq_arrow(d,api,b,309,'message + receipt',True)
 seq_note(d,345,272,265,['Клиент B: HMAC → блок в IndexedDB', 'Последний недостающий блок: собрать, расшифровать', 'и сохранить готовое сообщение перед ACK'])
 seq_arrow(d,b,api,220,'Chat.RoomAck(room, receipt)')
 seq_note(d,245,187,230,['SQLite: delivered, payload очищен', 'Затем BasicAck: удаление из очереди'])
 seq_arrow(d,api,b,148,'RoomAckResponse: ok',True)
 seq_note(d,245,110,400,['Дополнительные действия (не обязательные шаги цикла):', 'Chat.RoomCancel(room, id) - отмена; Chat.RoomMessageStatus - запрос статуса'])
 seq_note(d,245,54,400,['Rooms.RoomLeave(room, both) - отключение одного или обоих участников', 'Rooms.RoomClose(room) - закрытие комнаты; Contacts.ContactRemove - удаление контакта'])
 return d

def api_broker():
 d=Drawing(490,560)
 def label(y,text):
  d.add(String(0,y,text,fontName='TNR-Bold',fontSize=12))
 def row(y,items):
  for x,lines in zip([0,175,345],items): box(d,x,y,145 if x!=175 else 140,54,lines)
  arrow(d,145,y+27,175,y+27);arrow(d,315,y+27,345,y+27)
 def note(y,text):
  assert pdfmetrics.stringWidth(text,'TNR',11)<490,text
  d.add(String(245,y,text,textAnchor='middle',fontName='TNR',fontSize=11))
 label(542,'1. Приём блока: Chat.RoomSend')
 row(476,[['Клиент A','зашифрованный блок'],['API','проверка запроса'],['SQLite outbox','статус queued']])
 note(457,'Ответ ok, message_id, status возвращается после записи в SQLite, без ожидания RabbitMQ.')
 label(424,'2. Публикация: фоновая задача API')
 row(358,[['API','DispatchMessages'],['Producer worker','HTTP POST /send'],['RabbitMQ: очередь','поле recipient']])
 note(339,'При успехе - sent в SQLite; при сбое блок сохраняется для повторной отправки.')
 label(306,'3. Получение блока: Chat.RoomReceive')
 row(240,[['Клиент B','RoomReceive(room)'],['API','ожидание блока'],['Consumer worker','POST /receive; RabbitMQ']])
 note(221,'Ответ: consumer → API (квитанция в SQLite) → клиент B; поля message и receipt.')
 label(188,'4. Подтверждение после локального сохранения: Chat.RoomAck')
 row(122,[['Клиент B','RoomAck(receipt)'],['API → SQLite','delivered; payload=NULL'],['Consumer worker','POST /ack; BasicAck']])
 note(103,'Сначала фиксируется подтверждение в SQLite, затем удаляется запись из очереди.')
 note(65,'Chat.RoomCancel(room, id): отмена сообщения и прекращение дальнейшей выдачи.')
 note(43,'Chat.RoomMessageStatus(room, message_id): чтение статуса и счётчиков из SQLite.')
 note(17,'Клиенты вызывают gRPC-Web / Protobuf; внутренние запросы workers - HTTP / JSON.')
 return d
