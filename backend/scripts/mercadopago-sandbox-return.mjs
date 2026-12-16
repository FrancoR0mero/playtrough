import { createServer, request as forward } from 'node:http';

const localSubscription = 'http://localhost:4200/subscription';
const webhookPath = '/api/webhooks/mercadopago';
const maxWebhookBytes = 16_384;
const relayPort = Number(process.argv[2] ?? 5081);
const page = `<!doctype html>
<html lang="es">
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<meta http-equiv="refresh" content="0;url=${localSubscription}">
<title>Volver a Playtrough</title>
<a href="${localSubscription}">Volver a Mi suscripción en Playtrough</a>
</html>`;

async function forwardWebhook(request, response) {
  if (!request.headers['x-request-id'] || !request.headers['x-signature']) {
    response.writeHead(401).end();
    return;
  }

  const chunks = [];
  let bytes = 0;
  try {
    for await (const chunk of request.iterator({ destroyOnReturn: false })) {
      bytes += chunk.length;
      if (bytes > maxWebhookBytes) {
        response.writeHead(413, { Connection: 'close' }).end();
        return;
      }
      chunks.push(chunk);
    }
  } catch {
    response.writeHead(400).end();
    return;
  }

  const body = Buffer.concat(chunks, bytes);
  const upstream = forward({
    hostname: '127.0.0.1',
    port: 5000,
    path: request.url,
    method: 'POST',
    headers: {
      'content-type': request.headers['content-type'] ?? 'application/json',
      'content-length': bytes,
      'x-request-id': request.headers['x-request-id'],
      'x-signature': request.headers['x-signature'],
    },
    timeout: 10_000,
  }, (result) => {
    if (result.statusCode >= 400) logWebhookRejection(request.url, body, result);
    result.resume();
    response.writeHead(result.statusCode ?? 502, { 'Cache-Control': 'no-store' }).end();
  });
  upstream.on('timeout', () => upstream.destroy(new Error('La API local no respondió.')));
  upstream.on('error', () => {
    if (!response.headersSent) response.writeHead(502).end();
  });
  upstream.end(body);
}

function logWebhookRejection(url, body, result) {
  const query = new URL(url, 'http://localhost').searchParams;
  let event;
  try {
    event = JSON.parse(body);
  } catch {
    console.warn('Webhook rechazado', { status: result.statusCode, validJson: false });
    return;
  }
  const resource = query.getAll('data.id');
  const topics = query.getAll('type');
  console.warn('Webhook rechazado', {
    status: result.statusCode,
    hasProblemDetails: result.headers['content-type']?.includes('problem+json') ?? false,
    resourceCount: resource.length,
    idsMatch: String(event?.data?.id) === resource[0],
    topicCount: topics.length,
    topicsMatch: event?.type === topics[0],
    queryTopicMatchesEntity: event?.entity != null && event.entity === topics[0],
    hasEventId: ['string', 'number'].includes(typeof event?.id),
    liveMode: event?.live_mode === true,
    hasLiveMode: event != null && Object.hasOwn(event, 'live_mode'),
  });
}

createServer({ requestTimeout: 15_000 }, (request, response) => {
  const path = request.url?.split('?')[0];
  if (path === webhookPath && request.method === 'POST') {
    void forwardWebhook(request, response);
    return;
  }
  if (path !== '/subscription' || !['GET', 'HEAD'].includes(request.method)) {
    response.writeHead(404).end();
    return;
  }

  response.writeHead(200, {
    'Content-Type': 'text/html; charset=utf-8',
    'Cache-Control': 'no-store',
    'Referrer-Policy': 'no-referrer',
  });
  response.end(request.method === 'HEAD' ? undefined : page);
}).listen(relayPort, '127.0.0.1');
