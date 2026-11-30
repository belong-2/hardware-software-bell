import "./proxy";

import {
  createServer,
  type IncomingMessage,
  type ServerResponse,
} from "node:http";

import app, { getStationWorkflowState, ringStation } from "./app";

console.log({
  BOT_ID: process.env.BOT_ID,
  CLIENT_ID: process.env.CLIENT_ID,
  CLIENT_SECRET: process.env.CLIENT_SECRET,
  TENANT_ID: process.env.TENANT_ID,
  BOT_PASSWORD: !!process.env.BOT_PASSWORD,
  SECRET_BOT_PASSWORD: !!process.env.SECRET_BOT_PASSWORD,
});

const TEAMS_PORT = Number(process.env.PORT ?? process.env.port ?? 3978);

const BELL_API_PORT = 3980;
const MAX_REQUEST_BODY_BYTES = 16 * 1024;

interface RingPayload {
  stationId?: unknown;
  deviceId?: unknown;
  buttonId?: unknown;
  buttonSequence?: unknown;
}

const sendJson = (
  response: ServerResponse,
  statusCode: number,
  value: unknown,
): void => {
  if (response.writableEnded) {
    return;
  }

  const json = JSON.stringify(value);

  response.writeHead(statusCode, {
    "Content-Type": "application/json; charset=utf-8",
    "Content-Length": Buffer.byteLength(json),
    "Cache-Control": "no-store",
  });

  response.end(json);
};

const readJsonBody = async (request: IncomingMessage): Promise<unknown> =>
  new Promise((resolve, reject) => {
    const chunks: Buffer[] = [];
    let totalBytes = 0;

    request.on("data", (chunk: Buffer | string) => {
      const buffer = Buffer.isBuffer(chunk) ? chunk : Buffer.from(chunk);

      totalBytes += buffer.length;

      if (totalBytes > MAX_REQUEST_BODY_BYTES) {
        reject(new Error("Request body exceeds the allowed size."));

        request.destroy();
        return;
      }

      chunks.push(buffer);
    });

    request.on("end", () => {
      try {
        const body = Buffer.concat(chunks).toString("utf8");

        if (!body.trim()) {
          reject(new Error("Request body is required."));
          return;
        }

        resolve(JSON.parse(body));
      } catch {
        reject(new Error("Request body must contain valid JSON."));
      }
    });

    request.on("error", reject);
  });

const parseRingPayload = (
  value: unknown,
): {
  stationId: string;
  deviceId: string;
  buttonId: number;
  buttonSequence: number;
} => {
  if (typeof value !== "object" || value === null) {
    throw new Error("Request body must be a JSON object.");
  }

  const payload = value as RingPayload;

  if (typeof payload.stationId !== "string" || !payload.stationId.trim()) {
    throw new Error("stationId is required.");
  }

  if (typeof payload.deviceId !== "string" || !payload.deviceId.trim()) {
    throw new Error("deviceId is required.");
  }

  if (
    typeof payload.buttonId !== "number" ||
    !Number.isInteger(payload.buttonId) ||
    payload.buttonId < 1 ||
    payload.buttonId > 5
  ) {
    throw new Error("buttonId must be an integer from 1 through 5.");
  }

  if (
    typeof payload.buttonSequence !== "number" ||
    !Number.isInteger(payload.buttonSequence) ||
    payload.buttonSequence < 0 ||
    payload.buttonSequence > 0xffffffff
  ) {
    throw new Error("buttonSequence must be an unsigned 32-bit integer.");
  }

  return {
    stationId: payload.stationId.trim(),

    deviceId: payload.deviceId.trim(),

    buttonId: payload.buttonId,

    buttonSequence: payload.buttonSequence,
  };
};

const bellApi = createServer(async (request, response) => {
  const url = new URL(
    request.url ?? "/",
    `http://${request.headers.host ?? "localhost"}`,
  );

  /*
   * GET /api/helpdesk-bell/v1/health
   */
  if (
    request.method === "GET" &&
    url.pathname === "/api/helpdesk-bell/v1/health"
  ) {
    sendJson(response, 200, {
      status: "ok",
    });

    return;
  }

  /*
   * GET /api/helpdesk-bell/v1/stations/{stationId}/state
   */
  const stationStateMatch = url.pathname.match(
    /^\/api\/helpdesk-bell\/v1\/stations\/([^/]+)\/state$/,
  );

  if (request.method === "GET" && stationStateMatch) {
    const stationId = decodeURIComponent(stationStateMatch[1]);

    try {
      const state = getStationWorkflowState(stationId);

      sendJson(response, 200, state);
    } catch (error) {
      const message =
        error instanceof Error ? error.message : "Unknown station.";

      sendJson(response, 404, {
        error: message,
      });
    }

    return;
  }

  /*
   * POST /api/helpdesk-bell/v1/rings
   */
  if (
    request.method === "POST" &&
    url.pathname === "/api/helpdesk-bell/v1/rings"
  ) {
    try {
      const rawPayload = await readJsonBody(request);

      const payload = parseRingPayload(rawPayload);

      console.log("BELL RING RECEIVED", payload);

      const helpdeskRequest = await ringStation(payload.stationId);

      sendJson(response, 201, {
        requestId: helpdeskRequest.id,

        stationId: helpdeskRequest.stationId,

        state: helpdeskRequest.state,

        version: helpdeskRequest.version,

        requestedAt: helpdeskRequest.requestedAt.toISOString(),
      });
    } catch (error) {
      const message = error instanceof Error ? error.message : "Unknown error.";

      if (message.includes("already has an active")) {
        sendJson(response, 409, {
          error: message,
        });

        return;
      }

      if (
        message.startsWith("Unknown Helpdesk Bell station") ||
        message.startsWith("Unknown or disabled bell station")
      ) {
        sendJson(response, 404, {
          error: message,
        });

        return;
      }

      const clientErrors = [
        "Request body",
        "stationId",
        "deviceId",
        "buttonId",
        "buttonSequence",
      ];

      if (clientErrors.some((prefix) => message.startsWith(prefix))) {
        sendJson(response, 400, {
          error: message,
        });

        return;
      }

      console.error("Bell API error:", error);

      sendJson(response, 500, {
        error: "Unable to create Helpdesk Bell request.",
      });
    }

    return;
  }

  sendJson(response, 404, {
    error: "Not found.",
  });
});

// --------------------------------------------------------------------
// Startup
// --------------------------------------------------------------------

(async () => {
  await app.start();

  console.log(`Teams agent listening on ${TEAMS_PORT}`);

  bellApi.listen(BELL_API_PORT, "127.0.0.1", () => {
    console.log(`Mock PSU API listening on http://127.0.0.1:${BELL_API_PORT}`);
  });
})();
