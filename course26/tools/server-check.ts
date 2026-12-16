import {spawnSync} from 'node:child_process';
import {networkPort, networkValue} from '#project/client/network-config.ts';

const mode = process.argv[2];
if (!['--rabbitmq', '--rabbitmq-processes', '--redis'].includes(mode)) {
  throw new Error('Expected --rabbitmq, --rabbitmq-processes or --redis');
}
const redis = mode === '--redis';
const endpoint =
  process.env[redis ? 'REDIS_CONNECTION' : 'RABBITMQ_URI'] ||
  `${redis ? '' : 'amqp://'}${networkValue(redis ? 'REDIS_HOST' : 'RABBITMQ_HOST')}:${networkPort(redis ? 'REDIS_PORT' : 'RABBITMQ_PORT')}`;
const result = spawnSync(
  process.env.DOTNET_BIN || 'dotnet',
  ['server/Tests/bin/Release/net10.0/GrpcSmoke.dll', mode, endpoint],
  {stdio: 'inherit'},
);
if (result.error) {
  throw result.error;
}
process.exitCode = result.status ?? 1;
