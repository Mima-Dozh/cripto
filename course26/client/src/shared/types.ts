import type {MessageInitShape} from '@bufbuild/protobuf';
import type {rpcMethods} from '#client/rpc/rpc-methods.js';
import type {SerializedError} from '#client/shared/errors.js';
export type Bytes = Uint8Array<ArrayBuffer>;
export type Progress = (value: number) => void;
export type Algorithm = 'MAGENTA' | 'Twofish';
export type Mode =
  'ECB' | 'CBC' | 'PCBC' | 'CFB' | 'OFB' | 'CTR' | 'RandomDelta';
export type Padding = 'Zeros' | 'ANSI_X923' | 'PKCS7' | 'ISO10126';
export interface CipherConfig {
  algorithm: Algorithm;
  mode: Mode;
  padding: Padding;
}
export interface TransformOptions extends CipherConfig {
  iv: Bytes;
  delta?: Bytes;
  length?: number;
}
export interface DhParameters {
  modulusHex: string;
  generatorHex: string;
}
export interface KeyPair {
  privateKey: string;
  publicKey: string;
}
export interface DerivedKey {
  key: Bytes;
  fingerprint: string;
}
export interface MessageRoom extends CipherConfig {
  id: string;
  participants: readonly string[];
}
export interface RoomKeys {
  room: string;
  user: string;
  keys: ReadonlyMap<string, DerivedKey>;
}
export interface Address {
  room: string;
  sender: string;
  recipient: string;
  id: string;
  part: number;
  parts: number;
}
export interface EncryptedMessageFragment extends Address {
  v: number;
  iv: string;
  delta: string;
  length: number;
  cipher: string;
  tag: string;
}
export type DeliveryStatus = 'queued' | 'sent' | 'delivered' | 'cancelled';
export interface MessageDeliveryState {
  messageId: string;
  status: DeliveryStatus;
  parts: number;
  acceptedParts: number;
  sentParts: number;
  deliveredParts: number;
}
export type SendMessageRequest = RpcRequests['room/send'];
export interface FileMetadata {
  type: 'text' | 'file';
  name: string;
  mime: string;
  size: number;
}
export interface Opened {
  meta: FileMetadata;
  data: Bytes;
}
export interface Contact {
  a: string;
  b: string;
  requester: string;
  status: 'pending' | 'accepted';
}
export interface RoomMember {
  login: string;
  publicKey?: string;
  connected?: boolean;
}
export interface Room extends CipherConfig {
  members?: RoomMember[];
  id: string;
  a: string;
  b: string;
  closed: number;
  publicA?: string;
  publicB?: string;
  connected: boolean;
  peerConnected: boolean;
  dhModulus: string;
  dhGenerator: string;
}
export interface LocalRoom extends Room {
  archived: boolean;
}
export interface State {
  user: string;
  contacts: Contact[];
  rooms: Room[];
}
export interface KeyRecord extends KeyPair {
  id: string;
}
export interface MessageRecord {
  id: string;
  room: string;
  sender: string;
  meta: FileMetadata;
  blob: Blob;
  time: number;
}
export interface PartAddress {
  id: string;
  messageId: string;
  part: number;
  parts: number;
  room: string;
  sender: string;
  message: string;
}
export type PartRecord = PartAddress & {
  encryptedBlock: EncryptedMessageFragment;
};
export interface Stores {
  rooms: Room;
  keys: KeyRecord;
  messages: MessageRecord;
  parts: PartRecord;
}
export type Route = keyof typeof rpcMethods;
// Protobuf presence remains optional on the wire for server validation.
// Application calls require their fields except these explicitly optional inputs.
type RequestInput<T> = Required<
  Omit<T, '$typeName' | '$unknown' | 'delta' | 'both' | 'peers'>
> &
  Pick<T, Extract<keyof T, 'delta' | 'both' | 'peers'>>;
export type RpcRequests = {
  [K in Route]: RequestInput<MessageInitShape<(typeof rpcMethods)[K]['input']>>;
};
export type RpcReplies = {
  [K in Route]: K extends 'room/message-status'
    ? MessageDeliveryState
    : K extends 'room/send'
      ? {ok: boolean; messageId: string; status: DeliveryStatus}
      : K extends 'key/parameters'
        ? DhParameters
        : K extends 'key/peer'
          ? {user: string; publicKey?: string}
          : K extends 'login'
            ? {token: string; user: string}
            : K extends 'auth/salt'
              ? {salt: string}
              : K extends 'state'
                ? State
                : K extends 'room/create'
                  ? {id: string}
                  : K extends 'room/receive'
                    ? | {message: null; receipt?: never}
                      | {message: EncryptedMessageFragment; receipt: string}
                    : {ok: boolean};
};
export type KeyWorkerRequest =
  | {op: 'newKey'; parameters: DhParameters}
  | ({
      op: 'derive';
      peer: string;
      context: string;
      parameters: DhParameters;
    } & KeyPair);
export type MessageWorkerRequest =
  | OpenBlocksRequest
  | {
      op: 'sealBlocks';
      data: Bytes;
      meta: FileMetadata;
      key: Bytes;
      config: CipherConfig;
      address: Address;
    };
export interface OpenBlocksRequest {
  op: 'openBlocks';
  blocks: EncryptedMessageFragment[];
  key: Bytes;
  config: CipherConfig;
  expected: Pick<Address, 'room' | 'sender' | 'recipient'>;
}
export interface WorkerResults {
  newKey: KeyPair;
  derive: DerivedKey;
  sealBlocks: {parts: number};
  openBlocks: Opened;
}
export type WorkerReply =
  | {progress: number}
  | {block: EncryptedMessageFragment}
  | {error: SerializedError}
  | {result: WorkerResults[keyof WorkerResults]};

export type WorkerRequest = KeyWorkerRequest | MessageWorkerRequest;
export type KeyTask = <M extends KeyWorkerRequest>(
  message: M,
  signal?: AbortSignal,
) => Promise<WorkerResults[M['op']]>;
export type MessageTask = <M extends MessageWorkerRequest>(
  message: M,
  signal?: AbortSignal,
  progress?: Progress,
  onBlock?: (block: EncryptedMessageFragment) => Promise<void>,
) => Promise<WorkerResults[M['op']]>;
