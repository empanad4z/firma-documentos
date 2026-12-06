// Load simulation for the demo (docs/simulacion.md): the two demo clients send documents at a constant rate and
// SIGNERS people sign them, each at their own pace, until DURATION ends or the container stops.
// Parameters come from the environment, with the defaults of docker-compose.simulation.yml.

import exec from 'k6/execution';
import http from 'k6/http';
import { sleep } from 'k6';
import { Counter } from 'k6/metrics';

const api = __ENV.API_URL || 'http://api:8080';
const docsPerMinute = integer('DOCS_PER_MINUTE', 30);
const maxSigners = Math.min(Math.max(integer('MAX_SIGNERS', 3), 1), 10);
const sequentialRate = number('SEQUENTIAL_RATE', 0.5);
const signers = integer('SIGNERS', 4);
const signerPause = number('SIGNER_PAUSE', 2);
const rejectRate = number('REJECT_RATE', 0.05);
const duration = __ENV.DURATION || '24h';

const clients = [
  { name: 'A', key: __ENV.CLIENT_A_API_KEY },
  { name: 'B', key: __ENV.CLIENT_B_API_KEY },
];

const pdf = open('/simulation/valid.pdf', 'b');

const documentsSent = new Counter('sim_documents_sent');
const signaturesRequested = new Counter('sim_signatures_requested');
const rejections = new Counter('sim_rejections');
const unexpectedResponses = new Counter('sim_unexpected_responses');
const concurrencyRetries = new Counter('sim_concurrency_retries');

// One scenario sends the documents; each person who signs is a scenario of their own with one VU, so the index
// that splits the documents among them is fixed (see sign).
const scenarios = {};
if (docsPerMinute > 0) {
  scenarios.generate = {
    executor: 'constant-arrival-rate',
    exec: 'generate',
    rate: docsPerMinute,
    timeUnit: '1m',
    duration,
    preAllocatedVUs: 2,
    maxVUs: 50,
  };
}
for (let index = 0; index < signers; index++) {
  scenarios[`sign_${index}`] = {
    executor: 'constant-vus',
    exec: 'sign',
    vus: 1,
    duration,
    env: { SIGNER_INDEX: String(index) },
  };
}

export const options = {
  scenarios,
  setupTimeout: '30s',
  summaryTrendStats: ['avg', 'p(95)', 'max'],
};

// Registers a demo receiver URL for each client, so the notifier sends notices too (ADR 0020).
export function setup() {
  const receiver = __ENV.WEBHOOK_RECEIVER_URL;
  if (!receiver) {
    return;
  }

  for (const client of clients) {
    const session = crypto.randomUUID();
    const response = http.put(`${api}/webhook`, JSON.stringify({ url: `${receiver}/${session}` }), {
      headers: { 'X-Api-Key': client.key, 'Content-Type': 'application/json' },
      tags: { name: 'PUT /webhook' },
    });
    if (expect(response, 200)) {
      console.log(`Client ${client.name} notices: ${__ENV.WEBHOOK_RECEIVER_PUBLIC_URL}/s/${session}`);
    }
  }
}

// A client sends a document with 1 to MAX_SIGNERS signers, in order with probability SEQUENTIAL_RATE.
export function generate() {
  const iteration = exec.scenario.iterationInTest;
  const client = clients[iteration % clients.length];
  const count = 1 + Math.floor(Math.random() * maxSigners);
  const sequential = Math.random() < sequentialRate;
  const document = {
    title: `Contrato simulado ${iteration + 1}`,
    documentType: 'Contrato',
    signingOrder: sequential ? 'SEQUENTIAL' : 'PARALLEL',
    signers: newSigners(count).map((signer, position) => ({ ...signer, position: sequential ? position + 1 : undefined })),
  };

  const response = http.post(
    `${api}/documents`,
    { file: http.file(pdf, 'contrato.pdf', 'application/pdf'), document: JSON.stringify(document) },
    { headers: { 'X-Api-Key': client.key, 'Idempotency-Key': crypto.randomUUID() }, tags: { name: 'POST /documents' } },
  );
  if (expect(response, 202)) {
    documentsSent.add(1, { client: client.name });
  }
}

// A person goes through the documents in progress and acts on each of their PENDING signers: asks the client for
// the token, then signs or, with probability REJECT_RATE, rejects. Each person takes only the documents whose id
// falls on their index, so two people never issue a token for the same signer, which would annul the other's.
export function sign() {
  const index = Number(__ENV.SIGNER_INDEX);
  let acted = false;

  for (const client of clients) {
    let cursor = null;
    do {
      const query = `status=IN_PROGRESS&limit=100${cursor ? `&cursor=${encodeURIComponent(cursor)}` : ''}`;
      const response = http.get(`${api}/documents?${query}`, {
        headers: { 'X-Api-Key': client.key },
        tags: { name: 'GET /documents' },
      });
      if (!expect(response, 200)) {
        break;
      }

      const page = response.json();
      for (const document of page.items) {
        if (hash(document.id) % signers !== index) {
          continue;
        }

        for (const signer of document.signers.filter((candidate) => candidate.status === 'PENDING')) {
          const rejected = act(client, document.id, signer.id);
          acted = true;
          sleep(signerPause);
          if (rejected) {
            break;
          }
        }
      }

      cursor = page.nextCursor;
    } while (cursor);
  }

  if (!acted) {
    sleep(signerPause);
  }
}

// Returns true when the signer rejected: the document is REJECTED and its other signers can no longer act.
function act(client, documentId, signerId) {
  const issued = retryingConflicts(() =>
    http.post(`${api}/documents/${documentId}/signers/${signerId}/token`, null, {
      headers: { 'X-Api-Key': client.key },
      tags: { name: 'POST /documents/{id}/signers/{signerId}/token' },
    }),
  );
  if (!expect(issued, 200)) {
    return false;
  }

  const headers = { 'X-Signer-Token': issued.json('token'), 'Content-Type': 'application/json' };
  if (Math.random() < rejectRate) {
    const response = retryingConflicts(() =>
      http.post(`${api}/signer/reject`, JSON.stringify({ reason: 'Rechazo simulado' }), {
        headers,
        tags: { name: 'POST /signer/reject' },
      }),
    );
    if (expect(response, 200)) {
      rejections.add(1);
    }
    return true;
  }

  const response = retryingConflicts(() => http.post(`${api}/signer/sign`, null, { headers, tags: { name: 'POST /signer/sign' } }));
  if (expect(response, 202)) {
    signaturesRequested.add(1);
  }
  return false;
}

// A 409 CONCURRENCY_CONFLICT means the worker changed the document at that same moment, for example applying
// another signer's signature: like a client, the simulator tries again, up to 3 more times (ADR 0010).
function retryingConflicts(request) {
  let response = request();
  for (let retry = 1; retry <= 3 && response.status === 409 && String(response.body).includes('"CONCURRENCY_CONFLICT"'); retry++) {
    concurrencyRetries.add(1);
    sleep(0.2 * retry);
    response = request();
  }
  return response;
}

// Signers with distinct, valid RUTs and an email made from the RUT.
function newSigners(count) {
  const names = ['Ana Pérez', 'Bruno Soto', 'Carla Díaz', 'Diego Muñoz', 'Elena Rojas', 'Felipe Castro'];
  const bodies = new Set();
  while (bodies.size < count) {
    bodies.add(5000000 + Math.floor(Math.random() * 20000000));
  }

  return [...bodies].map((body, position) => ({
    rut: `${body}-${checkDigit(body)}`,
    name: names[position % names.length],
    email: `firmante.${body}@example.com`,
  }));
}

// Modulo 11 check digit of a Chilean RUT.
function checkDigit(body) {
  let sum = 0;
  let factor = 2;
  for (let rest = body; rest > 0; rest = Math.floor(rest / 10)) {
    sum += (rest % 10) * factor;
    factor = factor === 7 ? 2 : factor + 1;
  }

  const digit = 11 - (sum % 11);
  return digit === 11 ? '0' : digit === 10 ? 'K' : String(digit);
}

// FNV-1a of the document's id: spreads the documents evenly among the people who sign.
function hash(text) {
  let value = 0x811c9dc5;
  for (let position = 0; position < text.length; position++) {
    value ^= text.charCodeAt(position);
    value = Math.imul(value, 0x01000193) >>> 0;
  }
  return value;
}

// Counts and logs a response other than the expected one; with the default parameters there should be none.
function expect(response, status) {
  if (response.status === status) {
    return true;
  }

  const name = `${response.request.method} ${response.request.url.replace(/^https?:\/\/[^/]+/, '').replace(/[0-9a-f-]{36}/g, '{id}').split('?')[0]}`;
  unexpectedResponses.add(1, { request: name, status: String(response.status) });
  console.warn(`${name}: expected ${status}, got ${response.status} ${String(response.body).slice(0, 300)}`);
  return false;
}

function integer(name, fallback) {
  return Math.floor(number(name, fallback));
}

function number(name, fallback) {
  const value = Number(__ENV[name]);
  return __ENV[name] === undefined || __ENV[name] === '' || Number.isNaN(value) ? fallback : value;
}
