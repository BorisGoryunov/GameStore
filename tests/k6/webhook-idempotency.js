import http from 'k6/http';
import { check, sleep } from 'k6';

const baseUrl = (__ENV.BASE_URL || 'http://api:8080').replace(/\/$/, '');

export const options = {
  scenarios: {
    duplicate_payment_webhooks: {
      executor: 'shared-iterations',
      vus: 10,
      iterations: 50,
      maxDuration: '30s',
    },
  },
  thresholds: {
    checks: ['rate>0.99'],
    http_req_failed: ['rate<0.01'],
  },
};

export function setup() {
  let ready = false;
  for (let attempt = 0; attempt < 60; attempt++) {
    const response = http.get(`${baseUrl}/swagger/index.html`, { timeout: '2s' });
    if (response.status === 200) {
      ready = true;
      break;
    }

    sleep(0.5);
  }

  if (!ready) {
    throw new Error(`API did not become ready at ${baseUrl}`);
  }

  const orderNumber = `k6-${Date.now()}-${Math.floor(Math.random() * 1_000_000)}`;
  const response = http.post(
    `${baseUrl}/api/Orders`,
    JSON.stringify({ sku: 'KEY-CS2-PRIME', orderNumber }),
    { headers: { 'Content-Type': 'application/json' } },
  );

  if (response.status !== 201) {
    throw new Error(`Order creation failed with HTTP ${response.status}: ${response.body}`);
  }

  const order = response.json();
  return {
    orderId: order.id,
    orderNumber,
    eventId: `k6-event-${orderNumber}`,
  };
}

export default function (order) {
  const response = http.post(
    `${baseUrl}/api/webhook/payment`,
    JSON.stringify({
      event_id: order.eventId,
      order_id: order.orderNumber,
      status: 'paid',
      amount: 1290,
      currency: 'RUB',
      created_at: new Date().toISOString(),
    }),
    { headers: { 'Content-Type': 'application/json' } },
  );

  check(response, {
    'webhook returns HTTP 200': (res) => res.status === 200,
    'webhook resolves to the same order': (res) =>
      res.status === 200 && res.json('orderId') === order.orderId,
  });
}

export function teardown(order) {
  let delivered = false;
  for (let attempt = 0; attempt < 50; attempt++) {
    const response = http.get(`${baseUrl}/api/Orders/${order.orderId}`);
    if (response.status === 200) {
      const currentOrder = response.json();
      if (currentOrder.status === 4 && currentOrder.deliveredCode) {
        delivered = true;
        break;
      }
    }

    sleep(0.2);
  }

  check({ delivered }, {
    'duplicate webhooks result in one delivered order': (result) => result.delivered,
  });

  if (!delivered) {
    throw new Error(`Order ${order.orderNumber} was not delivered`);
  }
}
