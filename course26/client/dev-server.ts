import {networkPort, networkUrl, networkValue} from './network-config.ts';
import http from 'node:http';
import {readFile} from 'node:fs/promises';
import path from 'node:path';
import {fileURLToPath} from 'node:url';
const root = path.join(path.dirname(fileURLToPath(import.meta.url)), 'dist');
export interface ClientOptions {
  host?: string;
  port?: number;
  backend?: string;
}
export async function createClient({
  host = networkValue('CLIENT_HOST'),
  port = networkPort('CLIENT_PORT'),
  backend = process.env.BACKEND_URL || networkUrl('HOST', 'PORT'),
}: ClientOptions = {}) {
  const upstream = new URL(backend);
  if (upstream.protocol !== 'http:') {
    throw new Error('Development proxy expects an http backend');
  }
  const server = http.createServer(async (req, res) => {
    res.setHeader('X-Content-Type-Options', 'nosniff');
    res.setHeader('Referrer-Policy', 'no-referrer');
    res.setHeader(
      'Content-Security-Policy',
      "default-src 'self'; script-src 'self'; worker-src 'self'; img-src 'self' blob:; media-src blob:; style-src 'self'; connect-src 'self'; object-src 'none'; base-uri 'none'; frame-ancestors 'none'",
    );
    if (
      /^\/course26\.(Chat|Auth|KeyExchange|Account|Contacts|Rooms)\//.test(
        req.url ?? '/',
      )
    ) {
      // Preserve the browser's Host and Origin so the backend can validate them.
      const proxy = http.request(
        {
          hostname: upstream.hostname,
          port: upstream.port || 80,
          path: req.url,
          method: req.method,
          headers: {...req.headers, connection: 'close'},
          agent: false,
        },
        response => {
          res.writeHead(response.statusCode ?? 502, response.headers);
          response.pipe(res);
        },
      );
      proxy.setTimeout(15000, () =>
        proxy.destroy(new Error('Backend timeout')),
      );
      proxy.on('error', () => {
        if (!res.headersSent) {
          res.writeHead(502);
          res.end('Backend unavailable');
        } else {
          res.destroy();
        }
      });
      res.on('close', () => proxy.destroy());
      req.pipe(proxy);
      return;
    }
    try {
      if (!['GET', 'HEAD'].includes(req.method ?? 'GET')) {
        res.writeHead(404);
        res.end();
        return;
      }
      const url = new URL(req.url ?? '/', upstream);
      const name = decodeURIComponent(url.pathname);
      const target = path.resolve(
        root,
        name === '/' ? 'index.html' : '.' + name,
      );
      if (!target.startsWith(root + path.sep)) {
        res.writeHead(403);
        res.end();
        return;
      }
      const data = await readFile(target);
      const types: Record<string, string> = {
        '.html': 'text/html; charset=utf-8',
        '.js': 'text/javascript; charset=utf-8',
        '.css': 'text/css; charset=utf-8',
      };
      const type = types[path.extname(target)] || 'application/octet-stream';
      res.writeHead(200, {'Content-Type': type, 'Cache-Control': 'no-cache'});
      res.end(req.method === 'HEAD' ? undefined : data);
    } catch {
      res.writeHead(404);
      res.end('Not found');
    }
  });
  server.requestTimeout = 15000;
  server.headersTimeout = 10000;
  await new Promise<void>((resolve, reject) => {
    server.once('error', reject);
    server.listen(port, host, resolve);
  });
  return {
    server,
    port: (server.address() as import('node:net').AddressInfo).port,
    close: async () => {
      server.closeAllConnections();
      await new Promise<void>((resolve, reject) =>
        server.close(error => (error ? reject(error) : resolve())),
      );
    },
  };
}
if (process.argv[1] === fileURLToPath(import.meta.url)) {
  const app = await createClient();
  console.log(
    `Course26 client: http://${networkValue('CLIENT_HOST')}:${app.port}`,
  );
  for (const signal of ['SIGINT', 'SIGTERM']) {
    process.on(signal, () => app.close().then(() => process.exit(0)));
  }
}
