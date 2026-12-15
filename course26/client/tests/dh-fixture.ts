import {getDiffieHellman} from 'node:crypto';
import type {DhParameters} from '#client/shared/types.js';

// A known safe group is only a test fixture; production uses server parameters.
const group = getDiffieHellman('modp14');
export const parameters: DhParameters = {
  modulusHex: group.getPrime('hex'),
  generatorHex: group.getGenerator('hex'),
};
export const modulus = BigInt('0x' + parameters.modulusHex);
