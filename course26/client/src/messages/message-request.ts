import type {
  EncryptedMessageFragment,
  Mode,
  SendMessageRequest,
} from '#client/shared/types.js';

export function sendMessageRequest(
  fragment: EncryptedMessageFragment,
  mode: Mode,
): SendMessageRequest {
  return {
    room: fragment.room,
    user: fragment.sender,
    encryptedMessage: fragment.cipher,
    iv: fragment.iv,
    ...(mode === 'RandomDelta' ? {delta: fragment.delta} : {}),
    messageId: fragment.id,
    part: fragment.part,
    parts: fragment.parts,
    length: fragment.length,
    tag: fragment.tag,
    v: fragment.v,
    recipient: fragment.recipient,
  };
}
