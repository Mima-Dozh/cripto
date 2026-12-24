import {StateError} from '#client/shared/errors.js';
interface Elements {
  identity: HTMLElement;
  logout: HTMLButtonElement;
  notice: HTMLElement;
  auth: HTMLElement;
  authForm: HTMLFormElement;
  login: HTMLInputElement;
  password: HTMLInputElement;
  register: HTMLButtonElement;
  loginButton: HTMLButtonElement;
  loginError: HTMLElement;
  registerForm: HTMLFormElement;
  registerLogin: HTMLInputElement;
  registerPassword: HTMLInputElement;
  confirmPassword: HTMLInputElement;
  registerButton: HTMLButtonElement;
  registerError: HTMLElement;
  showLogin: HTMLButtonElement;
  workspace: HTMLElement;
  refresh: HTMLButtonElement;
  contactForm: HTMLFormElement;
  contactLogin: HTMLInputElement;
  contacts: HTMLElement;
  requests: HTMLElement;
  rooms: HTMLElement;
  newChat: HTMLButtonElement;
  roomForm: HTMLFormElement;
  peer: HTMLSelectElement;
  algorithm: HTMLSelectElement;
  mode: HTMLSelectElement;
  padding: HTMLSelectElement;
  empty: HTMLElement;
  chat: HTMLElement;
  chatTitle: HTMLElement;
  chatInfo: HTMLElement;
  join: HTMLButtonElement;
  leave: HTMLButtonElement;
  leaveBoth: HTMLButtonElement;
  closeChat: HTMLButtonElement;
  fingerprint: HTMLElement;
  messages: HTMLElement;
  sendQueue: HTMLUListElement;
  encryptProgress: HTMLProgressElement;
  sendProgress: HTMLProgressElement;
  receiveProgress: HTMLProgressElement;
  decryptProgress: HTMLProgressElement;
  operation: HTMLElement;
  cancel: HTMLButtonElement;
  resume: HTMLButtonElement;
  sendForm: HTMLFormElement;
  messageText: HTMLTextAreaElement;
  file: HTMLInputElement;
  fileName: HTMLElement;
  sendButton: HTMLButtonElement;
}
export function getElement<K extends keyof Elements>(id: K): Elements[K] {
  const element = document.getElementById(id);
  if (!element) {
    throw new StateError('Missing UI element: ' + id);
  }
  return element as Elements[K];
}
interface SaveHandle {
  createWritable(): Promise<{
    write(data: Blob): Promise<void>;
    close(): Promise<void>;
  }>;
}
declare global {
  interface Window {
    showSaveFilePicker?: (options: {
      suggestedName: string;
    }) => Promise<SaveHandle>;
  }
}
