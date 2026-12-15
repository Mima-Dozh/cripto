import {membersOf, messageRoom, isDirectRoom} from '#client/rooms/rooms.js';
import {newPasswordSalt, passwordHash} from '#client/auth/password-hash.js';
import {KeyExchange} from '#client/key-exchange/key-exchange.js';
import {MessageTransfer} from '#client/messages/message-transfer.js';
import {keyStorage, messageStorage} from '#client/storage/chat-storage.js';
import {WorkerClient} from '#client/workers/worker-client.js';
import {MessageClient} from '#client/workers/message-client.js';
import {getElement} from '#client/ui/dom.js';
import {
  errorMessage,
  isAbortError,
  StateError,
  ValidationError,
} from '#client/shared/errors.js';
import type {
  State,
  RoomKeys,
  KeyWorkerRequest,
  LocalRoom,
  Room,
  Algorithm,
  Mode,
  Padding,
  Route,
  RpcRequests,
  RpcReplies,
  Bytes,
  FileMetadata,
} from '#client/shared/types.js';
import {rpc, RpcError} from '#client/rpc/rpc.js';
import {database, all} from '#client/storage/storage.js';
import {roomHistory} from '#client/rooms/history.js';
import {utf8, text} from '#client/crypto/bytes.js';

let user: string | null = null;
// Remove credentials saved by older versions of the client.
sessionStorage.removeItem('token');
sessionStorage.removeItem('user');
let authenticating = true;
let db: IDBDatabase | null = null;
let state: (Omit<State, 'rooms'> & {rooms: LocalRoom[]}) | null = null;
let selected: LocalRoom | null = null;
let secret: RoomKeys | null = null;
let keyExchange: KeyExchange | null = null;
let messageTransfer: MessageTransfer | null = null;
const keyWorker = new WorkerClient<KeyWorkerRequest>('/workers/key-worker.js');
const messageWorker = new MessageClient();
let keyController = new AbortController();
let messageController = new AbortController();
let busy = false;
let paused = false;
let receiving = false;
let syncing = false;
let transfer: {room: string; id: string} | null = null;
let urls: string[] = [];
let noticeTimer: number | undefined;
function localDatabase(): IDBDatabase {
  if (!db) {
    throw new StateError('Требуется вход');
  }
  return db;
}
function currentUser(): string {
  if (!user) {
    throw new StateError('Требуется вход');
  }
  return user;
}
function currentRoom(): Room {
  if (!selected) {
    throw new StateError('Выберите чат');
  }
  return selected;
}
function notice(message: string, error = false) {
  getElement('notice').textContent = message;
  getElement('notice').className = error ? 'error' : '';
  clearTimeout(noticeTimer);
  noticeTimer = setTimeout(() => (getElement('notice').textContent = ''), 7000);
}
async function api<K extends Route>(
  route: K,
  body: RpcRequests[K],
  signal?: AbortSignal,
): Promise<RpcReplies[K]> {
  const requestUser = user;
  try {
    const result = await rpc(route, body, {
      cookie: true,
      user: requestUser,
      signal,
    });
    if (user !== requestUser) {
      throw new DOMException('Аккаунт изменён', 'AbortError');
    }
    return result;
  } catch (error) {
    if (
      error instanceof RpcError &&
      error.code === 16 &&
      route !== 'login' &&
      user === requestUser
    ) {
      await signOut(false);
    }
    throw error;
  }
}
function action(fn: (event?: Event) => unknown) {
  return async (e?: Event) => {
    e?.preventDefault();
    try {
      await fn(e);
    } catch (err) {
      if (!isAbortError(err)) {
        notice(errorMessage(err), true);
      }
    }
  };
}
function button(label: string, fn: () => unknown, cls = '') {
  const b = document.createElement('button');
  b.textContent = label;
  b.className = cls;
  b.onclick = action(fn);
  return b;
}
function peerOf(r: Room) {
  return membersOf(r)
    .filter(m => m.login !== user)
    .map(m => m.login)
    .join(', ');
}
function pauseTransfers() {
  paused = true;
  messageController.abort();
  messageController = new AbortController();
  getElement('operation').textContent =
    'Операции отменены; получение приостановлено';
}
function stop() {
  pauseTransfers();
  keyController.abort();
  keyController = new AbortController();
}
async function signOut(remote = true) {
  stop();
  if (remote && user) {
    await api('logout', {});
  }
  user = null;
  keyExchange = null;
  messageTransfer = null;
  state = null;
  selected = null;
  secret = null;
  for (const url of urls) {
    URL.revokeObjectURL(url);
  }
  urls = [];
  getElement('messages').replaceChildren();
  getElement('chat').hidden = true;
  getElement('empty').hidden = false;
  db?.close();
  db = null;
  getElement('workspace').hidden = true;
  getElement('auth').hidden = false;
  showAuthForm(false);
  getElement('logout').hidden = true;
  getElement('identity').textContent = '';
}
async function signedIn() {
  db = await database(currentUser());
  const sessionUser = currentUser();
  const sessionDb = db;
  const sessionApi = <K extends Route>(
    route: K,
    request: RpcRequests[K],
    signal?: AbortSignal,
  ) => {
    if (user !== sessionUser || db !== sessionDb) {
      throw new DOMException('Аккаунт изменён', 'AbortError');
    }
    return api(route, request, signal);
  };
  keyExchange = new KeyExchange(
    sessionUser,
    keyStorage(sessionDb),
    (message, signal) => keyWorker.run(message, signal),
    {
      parameters: (room, signal) =>
        sessionApi('key/parameters', {room}, signal),
      peer: (room, signal) => sessionApi('key/peer', {room}, signal),
      publish: async (room, publicKey, signal) => {
        await sessionApi('key/publish', {room, publicKey}, signal);
      },
    },
  );
  messageTransfer = new MessageTransfer(
    sessionUser,
    messageStorage(sessionDb),
    sessionApi,
    (message, signal, progress, onBlock) =>
      messageWorker.run(message, signal, progress, onBlock),
  );
  getElement('auth').hidden = true;
  getElement('workspace').hidden = false;
  getElement('logout').hidden = false;
  getElement('identity').textContent = user;
  paused = false;
  state = {
    user: currentUser(),
    contacts: [],
    rooms: await roomHistory(localDatabase(), []),
  };
  renderLists();
  await messageTransfer.restoreHistory(messageController.signal);
  await sync();
}
function setAuthBusy(value: boolean) {
  authenticating = value;
  for (const id of [
    'loginButton',
    'registerButton',
    'register',
    'showLogin',
  ] as const) {
    getElement(id).disabled = value;
  }
}
function showAuthForm(registration: boolean) {
  getElement('authForm').hidden = registration;
  getElement('registerForm').hidden = !registration;
  getElement('password').value = '';
  getElement('registerPassword').value = '';
  getElement('confirmPassword').value = '';
  getElement('confirmPassword').setCustomValidity('');
  getElement('loginError').textContent = '';
  getElement('registerError').textContent = '';
  getElement(registration ? 'registerLogin' : 'login').focus();
}
function authAction(
  errorId: 'loginError' | 'registerError',
  fn: () => Promise<void>,
) {
  return async (event: Event) => {
    event.preventDefault();
    if (authenticating) {
      return;
    }
    getElement(errorId).textContent = '';
    setAuthBusy(true);
    try {
      await fn();
    } catch (error) {
      if (!isAbortError(error)) {
        getElement(errorId).textContent = errorMessage(error);
      }
    } finally {
      setAuthBusy(false);
    }
  };
}
getElement('register').onclick = () => showAuthForm(true);
getElement('showLogin').onclick = () => showAuthForm(false);
function validateConfirmation() {
  getElement('confirmPassword').setCustomValidity(
    getElement('registerPassword').value === getElement('confirmPassword').value
      ? ''
      : 'Пароли не совпадают',
  );
}
getElement('registerPassword').oninput = validateConfirmation;
getElement('confirmPassword').oninput = validateConfirmation;
getElement('authForm').onsubmit = authAction('loginError', async () => {
  if (!getElement('authForm').reportValidity()) {
    return;
  }
  const login = getElement('login').value;
  const password = getElement('password').value;
  const {salt} = await api('auth/salt', {login});
  const hash = await passwordHash(password, salt);
  const r = await api('login', {login, hash});
  user = r.user;
  getElement('password').value = '';
  await signedIn();
});
getElement('registerForm').onsubmit = authAction('registerError', async () => {
  validateConfirmation();
  if (!getElement('registerForm').reportValidity()) {
    return;
  }
  const login = getElement('registerLogin').value;
  const salt = newPasswordSalt();
  const hash = await passwordHash(getElement('registerPassword').value, salt);
  await api('register', {login, hash, salt});
  getElement('registerForm').reset();
  showAuthForm(false);
  getElement('login').value = login;
  getElement('password').focus();
  notice('Аккаунт создан. Введите пароль, чтобы войти.');
});
getElement('logout').onclick = action(() => signOut());
getElement('refresh').onclick = action(() => sync());
getElement('contactForm').onsubmit = action(async () => {
  await api('contact/request', {login: getElement('contactLogin').value});
  getElement('contactLogin').value = '';
  notice('Запрос отправлен');
  await sync();
});
getElement('newChat').onclick = () => {
  getElement('roomForm').hidden = !getElement('roomForm').hidden;
};
getElement('roomForm').onsubmit = action(async () => {
  const r = await api('room/create', {
    peer: getElement('peer').value,
    algorithm: getElement('algorithm').value as Algorithm,
    mode: getElement('mode').value as Mode,
    padding: getElement('padding').value as Padding,
  });
  getElement('roomForm').hidden = true;
  await sync();
  await select(r.id);
});
function renderLists() {
  if (!state) {
    return;
  }
  const oldPeer = getElement('peer').value;
  for (const n of ['contacts', 'requests', 'rooms', 'peer'] as const) {
    getElement(n).replaceChildren();
  }
  for (const c of state.contacts) {
    const peer = c.a === user ? c.b : c.a;
    if (c.status === 'accepted') {
      const row = document.createElement('div');
      row.className = 'contact';
      const name = document.createElement('span');
      name.textContent = peer;
      row.append(
        name,
        button('Удалить', async () => {
          if (confirm('Удалить контакт и закрыть общие чаты?')) {
            await api('contact/remove', {login: peer});
            await sync();
          }
        }),
      );
      getElement('contacts').append(row);
      const o = document.createElement('option');
      o.value = peer;
      o.textContent = peer;
      getElement('peer').append(o);
    } else {
      const row = document.createElement('div');
      row.className = 'request';
      const name = document.createElement('span');
      name.textContent =
        peer + (c.requester === user ? ' · ожидает ответа' : '');
      row.append(name);
      if (c.requester !== user) {
        for (const accept of [true, false]) {
          row.append(
            button(accept ? 'Принять' : 'Отклонить', async () => {
              await api('contact/answer', {login: peer, accept});
              await sync();
            }),
          );
        }
      }
      getElement('requests').append(row);
    }
  }
  if (
    [...getElement('peer').options].some(option => option.value === oldPeer)
  ) {
    getElement('peer').value = oldPeer;
  }
  for (const r of state.rooms) {
    const b = button(
      '',
      () => select(r.id),
      'room' + (selected?.id === r.id ? ' active' : ''),
    );
    const name = document.createElement('strong');
    const sub = document.createElement('small');
    name.textContent = peerOf(r);
    sub.textContent =
      r.algorithm +
      ' · ' +
      r.mode +
      (r.archived
        ? ' · архив на устройстве'
        : r.connected
          ? ' · подключён'
          : '');
    b.append(name, sub);
    getElement('rooms').append(b);
  }
  if (!getElement('contacts').children.length) {
    getElement('contacts').textContent = 'Пока нет контактов';
  }
  if (!getElement('requests').children.length) {
    getElement('requests').textContent = 'Нет запросов';
  }
}
async function sync() {
  if (!user || syncing) {
    return;
  }
  syncing = true;
  try {
    const sessionUser = user;
    const sessionDb = localDatabase();
    const nextState = await api('state', {});
    const rooms = await roomHistory(sessionDb, nextState.rooms);
    if (user !== sessionUser || db !== sessionDb) {
      return;
    }
    state = {...nextState, rooms};
    if (selected) {
      const next = state.rooms.find(r => r.id === selected?.id);
      if (!next) {
        stop();
        selected = null;
        secret = null;
        getElement('chat').hidden = true;
        getElement('empty').hidden = false;
      } else {
        if (next.archived && !selected.archived) {
          stop();
          secret = null;
        }
        selected = next;
      }
    }
    renderLists();
    if (selected) {
      await prepare();
      renderChat();
      if (!paused && selected.connected && secret && !receiving) {
        void receiveLoop();
      }
    }
  } finally {
    syncing = false;
  }
}
async function select(id: string) {
  if (busy) {
    throw new StateError('Сначала завершите или отмените передачу');
  }
  stop();
  selected = state?.rooms.find(r => r.id === id) ?? null;
  if (!selected) {
    return;
  }
  secret = null;
  paused = false;
  getElement('chat').hidden = false;
  getElement('empty').hidden = true;
  await prepare();
  renderLists();
  renderChat();
  await renderMessages();
  if (selected.connected && secret && !receiving) {
    void receiveLoop();
  }
}
async function prepare() {
  const room = selected;
  const exchange = keyExchange;
  const signal = keyController.signal;
  if (!room || room.archived || !isDirectRoom(room) || !exchange) {
    return;
  }
  const ready = await exchange.prepare(room, signal);
  signal.throwIfAborted();
  if (selected?.id === room.id && exchange === keyExchange) {
    const restore = !secret;
    secret = ready;
    if (restore && ready && messageTransfer) {
      await messageTransfer.restoreHistory(
        signal,
        {room: messageRoom(room), ready},
        event => {
          getElement(
            event.type === 'receive' ? 'receiveProgress' : 'decryptProgress',
          ).value = event.value;
        },
      );
      signal.throwIfAborted();
    }
  }
}
function renderChat() {
  if (!selected) {
    return;
  }
  getElement('chatTitle').textContent = peerOf(selected);
  getElement('chatInfo').textContent =
    `${selected.algorithm} / ${selected.mode} / ${selected.padding} · ` +
    `${selected.connected ? 'вы подключены' : 'вы отключены'} · ` +
    `собеседник ${selected.peerConnected ? 'подключён' : 'отключён'}`;
  getElement('fingerprint').textContent = secret
    ? [...secret.keys]
        .map(([login, key]) => `${login}: ${key.fingerprint}`)
        .join(' · ')
    : 'Ожидание ключа собеседника';
  if (selected.archived) {
    getElement('chatInfo').textContent =
      'Локальная история · чат недоступен на сервере';
    getElement('fingerprint').textContent = 'Просмотр сохранённой переписки';
  }
  const readOnly = selected.archived || !isDirectRoom(selected);
  if (!selected.archived && !isDirectRoom(selected)) {
    getElement('chatInfo').textContent =
      'Групповой чат больше не поддерживается. Создайте чат с одним собеседником.';
    getElement('fingerprint').textContent = 'Просмотр сохранённой переписки';
  }
  getElement('sendForm').hidden = readOnly;
  getElement('join').disabled = readOnly || selected.connected;
  getElement('leaveBoth').disabled = selected.archived;
  getElement('closeChat').disabled = selected.archived;
  getElement('resume').disabled = readOnly;
  getElement('leave').disabled = !selected.connected;
  getElement('sendButton').disabled =
    readOnly || busy || !selected.connected || !secret;
}
getElement('join').onclick = action(async () => {
  if (!keyExchange) {
    throw new StateError('Требуется вход');
  }
  const signal = keyController.signal;
  await keyExchange.join(currentRoom(), signal);
  signal.throwIfAborted();
  paused = false;
  await sync();
  notice('Подключение установлено');
});
getElement('leave').onclick = action(async () => {
  stop();
  await api('room/leave', {room: currentRoom().id});
  await sync();
});
getElement('leaveBoth').onclick = action(async () => {
  stop();
  await api('room/leave', {room: currentRoom().id, both: true});
  await sync();
});
getElement('closeChat').onclick = action(async () => {
  if (
    confirm(
      'Закрыть чат для всех участников? Локальная история ' +
        'останется на устройстве.',
    )
  ) {
    stop();
    await api('room/close', {room: currentRoom().id});
    await sync();
  }
});
getElement('file').onchange = () => {
  getElement('fileName').textContent =
    getElement('file').files?.[0]?.name || 'До 16 МиБ';
};
async function renderMessages() {
  if (!selected || !db) {
    return;
  }
  const rid = currentRoom().id;
  const sessionDb = db;
  const sessionUser = user;
  const records = (await all(sessionDb, 'messages'))
    .filter(x => x.room === rid)
    .sort((a, b) => a.time - b.time);
  if (selected?.id !== rid || db !== sessionDb || user !== sessionUser) {
    return;
  }
  for (const u of urls) {
    URL.revokeObjectURL(u);
  }
  urls = [];
  getElement('messages').replaceChildren();
  for (const m of records) {
    const row = document.createElement('article');
    row.className = 'bubble' + (m.sender === user ? ' mine' : '');
    const who = document.createElement('small');
    who.textContent =
      m.sender +
      ' · ' +
      new Date(m.time).toLocaleTimeString('ru', {
        hour: '2-digit',
        minute: '2-digit',
      });
    row.append(who);
    if (m.meta.type === 'text') {
      const p = document.createElement('p');
      p.textContent = text(new Uint8Array(await m.blob.arrayBuffer()));
      if (selected?.id !== rid || db !== sessionDb || user !== sessionUser) {
        return;
      }
      row.append(p);
    } else {
      const p = document.createElement('p');
      p.textContent = m.meta.name + ' · ' + m.blob.size + ' байт';
      row.append(p);
      if (
        ['image/png', 'image/jpeg', 'image/gif', 'image/webp'].includes(
          m.meta.mime,
        )
      ) {
        const img = document.createElement('img');
        img.src = URL.createObjectURL(m.blob);
        urls.push(img.src);
        img.alt = m.meta.name;
        row.append(img);
      }
      row.append(
        button('Сохранить файл', async () => {
          if (window.showSaveFilePicker) {
            const handle = await window.showSaveFilePicker({
              suggestedName: m.meta.name,
            });
            const out = await handle.createWritable();
            await out.write(m.blob);
            await out.close();
          } else {
            const a = document.createElement('a');
            a.href = URL.createObjectURL(m.blob);
            a.download = m.meta.name;
            a.click();
            setTimeout(() => URL.revokeObjectURL(a.href), 10000);
          }
        }),
      );
    }
    getElement('messages').append(row);
  }
  getElement('messages').scrollTop = getElement('messages').scrollHeight;
}
getElement('sendForm').onsubmit = action(async () => {
  if (busy || !selected?.connected || !secret) {
    throw new StateError('Подключитесь и дождитесь обмена ключами');
  }
  const r = selected;
  const ready = secret;
  const service = messageTransfer;
  const signal = messageController.signal;
  if (!service) {
    throw new StateError('Требуется вход');
  }
  const file = getElement('file').files?.[0];
  let bytes: Bytes;
  let meta: FileMetadata;
  if (file) {
    if (file.size > 16 * 1024 * 1024) {
      throw new ValidationError('Максимальный размер файла — 16 МиБ');
    }
    bytes = new Uint8Array(await file.arrayBuffer());
    meta = {
      type: 'file',
      name: file.name,
      mime: file.type || 'application/octet-stream',
      size: file.size,
    };
  } else {
    bytes = utf8(getElement('messageText').value);
    if (!bytes.length) {
      throw new ValidationError('Введите сообщение или выберите файл');
    }
    if (bytes.length > 16 * 1024 * 1024) {
      throw new ValidationError('Сообщение слишком большое');
    }
    meta = {
      type: 'text',
      name: 'message.txt',
      mime: 'text/plain',
      size: bytes.length,
    };
  }
  signal.throwIfAborted();
  busy = true;
  renderChat();
  try {
    await service.send(messageRoom(r), ready, bytes, meta, signal, event => {
      switch (event.type) {
        case 'start':
          transfer = {room: event.room, id: event.id};
          break;
        case 'part':
          getElement('operation').textContent =
            `Блок ${event.part + 1} из ${event.parts}`;
          break;
        case 'encrypt':
          getElement('encryptProgress').value = event.value;
          break;
        case 'send':
          getElement('sendProgress').value = event.value;
          break;
      }
    });
    signal.throwIfAborted();
    getElement('messageText').value = '';
    getElement('file').value = '';
    getElement('fileName').textContent = 'До 16 МиБ';
    getElement('operation').textContent = 'Передано брокеру';
    getElement('encryptProgress').value = 1;
    await renderMessages();
  } catch (e) {
    if (service === messageTransfer && signal === messageController.signal) {
      pauseTransfers();
    }
    throw e;
  } finally {
    busy = false;
    transfer = null;
    renderChat();
  }
});
async function receiveLoop() {
  if (receiving || !selected || !secret || !messageTransfer) {
    return;
  }
  receiving = true;
  const room = selected;
  const ready = secret;
  const service = messageTransfer;
  const signal = messageController.signal;
  try {
    while (
      user &&
      !paused &&
      selected?.id === room.id &&
      selected.connected &&
      !signal.aborted
    ) {
      const received = await service.receive(
        messageRoom(room),
        ready,
        signal,
        event => {
          getElement(
            event.type === 'receive' ? 'receiveProgress' : 'decryptProgress',
          ).value = event.value;
        },
      );
      signal.throwIfAborted();
      if (received) {
        await renderMessages();
        getElement('operation').textContent = 'Фрагмент получен и подтверждён';
      }
    }
  } catch (error) {
    if (!isAbortError(error)) {
      notice(errorMessage(error), true);
      if (service === messageTransfer && signal === messageController.signal) {
        paused = true;
      }
    }
  } finally {
    receiving = false;
  }
}
getElement('cancel').onclick = action(async () => {
  const t = transfer;
  const service = messageTransfer;
  pauseTransfers();
  if (t && service) {
    await service.cancel(t.room, t.id);
  }
});
getElement('resume').onclick = action(async () => {
  paused = false;
  await sync();
});
setInterval(() => {
  if (user) {
    sync().catch(e => {
      if (!isAbortError(e)) {
        notice(errorMessage(e), true);
      }
    });
  }
}, 2500);
async function restoreSession() {
  getElement('auth').hidden = true;
  try {
    const restored = await api('state', {});
    user = restored.user;
    await signedIn();
  } catch (error) {
    if (!(error instanceof RpcError && error.code === 16)) {
      notice(errorMessage(error), true);
    }
  } finally {
    setAuthBusy(false);
    getElement('auth').hidden = user !== null;
  }
}
void restoreSession();
