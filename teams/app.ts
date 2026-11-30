import {
  stripMentionsText,
  TokenCredentials,
  MessageActivityInput,
} from "@microsoft/teams.api";
import { App } from "@microsoft/teams.apps";
import { LocalStorage } from "@microsoft/teams.common";
import config from "./config";
import { ManagedIdentityCredential } from "@azure/identity";
import {
  AdaptiveCard,
  ExecuteAction,
  TextBlock,
  FactSet,
} from "@microsoft/teams.cards";

// region Setup

const storage = new LocalStorage();

const createTokenFactory = () => {
  return async (
    scope: string | string[],
    tenantId?: string,
  ): Promise<string> => {
    const managedIdentityCredential = new ManagedIdentityCredential({
      clientId: process.env.CLIENT_ID,
    });
    const scopes = Array.isArray(scope) ? scope : [scope];
    const tokenResponse = await managedIdentityCredential.getToken(scopes, {
      tenantId,
    });

    return tokenResponse.token;
  };
};

const tokenCredentials: TokenCredentials = {
  clientId: process.env.CLIENT_ID || "",
  token: createTokenFactory(),
};

const credentialOptions =
  config.MicrosoftAppType === "UserAssignedMsi"
    ? { ...tokenCredentials }
    : undefined;

const app = new App({
  ...credentialOptions,
  storage,
  skipAuth: !process.env.CLIENT_ID,
});

// endregion

// region Types

type RequestState = "waiting" | "assigned" | "closed";
type CloseReason = "completed" | "cancelled" | "assignment-timeout";
type ActionName = "take" | "takeover" | "release" | "complete" | "cancel";

interface BellStation {
  id: string;
  name: string;
  enabled: boolean;
}

interface HelpdeskRequest {
  id: string;
  stationId: string;
  stationName: string;

  state: RequestState;
  version: number;
  requestedAt: Date;
  lastChangedAt: Date;

  assignedAt?: Date;
  assignedToId?: string;
  assignedToName?: string;

  closedAt?: Date;
  closedByName?: string;
  closeReason?: CloseReason;

  channelId: string;
  messageId?: string;
}

interface RequestActionData {
  action?: ActionName;
  actionId?: string;
  requestId?: string;
  version?: number;
}

// endregion

// region Configuration and in-memory state

const notificationChannelId =
  "19:qBCghz66GbuiPbgwm2rJJ0PKdOOdpTXcD0Tfi9vn9E81@thread.tacv2";

// Prototype station catalog. The future PSU API/device registry should own this.
// A stable station ID should map to one physical buzzer/device input.
const stations = new Map<string, BellStation>([
  [
    "stafford-bell-1",
    {
      id: "stafford-bell-1",
      name: "Stafford Helpdesk - Bell 1",
      enabled: true,
    },
  ],
  [
    "stafford-bell-2",
    {
      id: "stafford-bell-2",
      name: "Stafford Helpdesk - Bell 2",
      enabled: true,
    },
  ],
]);

// Every request remains addressable by its immutable request ID.
const requestsById = new Map<string, HelpdeskRequest>();

// Enforces at most one active request per physical station/buzzer.
const activeRequestIdByStation = new Map<string, string>();

// Deduplicates Teams retries in this local single-process prototype.
// PSU should persist action IDs in production.
const processedActionIds = new Map<string, number>();
const ACTION_ID_RETENTION_MS = 2 * 60 * 60 * 1000;

const ASSIGNMENT_TIMEOUT_MS = 60 * 60 * 1000;
const EXPIRATION_CHECK_MS = 30 * 1000;

// endregion

// region Helpers

const actionMessage = (value: string) => ({
  statusCode: 200 as const,
  type: "application/vnd.microsoft.activity.message" as const,
  value,
});

const markChanged = (request: HelpdeskRequest): void => {
  request.version++;
  request.lastChangedAt = new Date();
};

const rememberAction = (actionId: string): void => {
  processedActionIds.set(actionId, Date.now());
};

const purgeOldActionIds = (): void => {
  const cutoff = Date.now() - ACTION_ID_RETENTION_MS;
  for (const [actionId, processedAt] of processedActionIds) {
    if (processedAt < cutoff) {
      processedActionIds.delete(actionId);
    }
  }
};

const formatTime = (date: Date): string =>
  date.toLocaleTimeString([], {
    hour: "numeric",
    minute: "2-digit",
  });

const createActionData = (
  request: HelpdeskRequest,
  action: ActionName,
): Required<RequestActionData> => ({
  action,
  actionId: crypto.randomUUID(),
  requestId: request.id,
  version: request.version,
});

const getStation = (stationId: string): BellStation | undefined => {
  const station = stations.get(stationId);
  return station?.enabled ? station : undefined;
};

const getRequest = (requestId: string): HelpdeskRequest | undefined =>
  requestsById.get(requestId);

const getActiveRequestForStation = (
  stationId: string,
): HelpdeskRequest | undefined => {
  const requestId = activeRequestIdByStation.get(stationId);
  if (!requestId) {
    return undefined;
  }

  const request = requestsById.get(requestId);
  if (!request || request.state === "closed") {
    activeRequestIdByStation.delete(stationId);
    return undefined;
  }

  return request;
};

const getActiveRequests = (): HelpdeskRequest[] =>
  [...activeRequestIdByStation.values()]
    .map((requestId) => requestsById.get(requestId))
    .filter(
      (request): request is HelpdeskRequest =>
        request !== undefined && request.state !== "closed",
    );

const releaseStationReservation = (request: HelpdeskRequest): void => {
  if (activeRequestIdByStation.get(request.stationId) === request.id) {
    activeRequestIdByStation.delete(request.stationId);
  }
};

// endregion

// region Card rendering

const createCardHeader = () =>
  new TextBlock("🔔 Walk-Up Helpdesk Request")
    .withWeight("Bolder")
    .withSize("Medium");

const createWaitingCard = (request: HelpdeskRequest): AdaptiveCard => {
  const card = new AdaptiveCard(
    createCardHeader(),
    new TextBlock("Someone is waiting at the Helpdesk desk.").withWrap(true),
    new FactSet(
      { title: "Station", value: request.stationName },
      { title: "Status", value: "Waiting" },
      { title: "Requested", value: formatTime(request.requestedAt) },
      { title: "Request", value: request.id },
    ),
  );

  card.withActions(
    new ExecuteAction({ title: "I'll Take It" }).withData(
      createActionData(request, "take"),
    ),
    new ExecuteAction({ title: "Cancel Request" }).withData(
      createActionData(request, "cancel"),
    ),
  );

  return card;
};

const createAssignedCard = (request: HelpdeskRequest): AdaptiveCard => {
  const assignee = request.assignedToName ?? "A technician";
  const expiresAt = request.assignedAt
    ? new Date(request.assignedAt.getTime() + ASSIGNMENT_TIMEOUT_MS)
    : undefined;

  const card = new AdaptiveCard(
    createCardHeader(),
    new TextBlock(`✅ ${assignee} is taking this request.`)
      .withWeight("Bolder")
      .withWrap(true),
    new FactSet(
      { title: "Station", value: request.stationName },
      { title: "Status", value: "Assigned" },
      { title: "Assigned to", value: assignee },
      { title: "Requested", value: formatTime(request.requestedAt) },
      {
        title: "Auto-close",
        value: expiresAt ? formatTime(expiresAt) : "Unknown",
      },
      { title: "Request", value: request.id },
    ),
  );

  card.withActions(
    new ExecuteAction({ title: "Release" }).withData(
      createActionData(request, "release"),
    ),
    new ExecuteAction({ title: "Take Over" }).withData(
      createActionData(request, "takeover"),
    ),
    new ExecuteAction({ title: "Complete" }).withData(
      createActionData(request, "complete"),
    ),
  );

  return card;
};

const createClosedCard = (request: HelpdeskRequest): AdaptiveCard => {
  let result: string;

  switch (request.closeReason) {
    case "assignment-timeout":
      result = "⏱️ Automatically closed after being assigned for one hour.";
      break;
    case "cancelled":
      result = `Request cancelled by ${request.closedByName ?? "a technician"}.`;
      break;
    case "completed":
    default:
      result = `✅ Completed by ${request.closedByName ?? "a technician"}.`;
      break;
  }

  return new AdaptiveCard(
    createCardHeader(),
    new TextBlock(result).withWeight("Bolder").withWrap(true),
    new FactSet(
      { title: "Station", value: request.stationName },
      { title: "Status", value: "Closed" },
      { title: "Requested", value: formatTime(request.requestedAt) },
      {
        title: "Closed",
        value: request.closedAt ? formatTime(request.closedAt) : "Unknown",
      },
      { title: "Request", value: request.id },
    ),
  );
};

const renderRequestCard = (request: HelpdeskRequest): AdaptiveCard => {
  switch (request.state) {
    case "waiting":
      return createWaitingCard(request);
    case "assigned":
      return createAssignedCard(request);
    case "closed":
      return createClosedCard(request);
  }
};

// endregion

// region Teams message management

const publishRequestCard = async (request: HelpdeskRequest): Promise<void> => {
  const activity = new MessageActivityInput().addCard(
    "adaptive",
    renderRequestCard(request),
  );

  if (request.messageId) {
    activity.withId(request.messageId);
  }

  const result = await app.send(request.channelId, activity);

  if (!request.messageId && result?.id) {
    request.messageId = result.id;
  }
};

const createRequest = async (
  stationId: string,
  channelId: string,
): Promise<HelpdeskRequest> => {
  const station = getStation(stationId);
  if (!station) {
    throw new Error(`Unknown or disabled bell station: ${stationId}`);
  }

  const activeRequest = getActiveRequestForStation(stationId);
  if (activeRequest) {
    throw new Error(`${station.name} already has an active walk-up request.`);
  }

  const now = new Date();
  const request: HelpdeskRequest = {
    id: crypto.randomUUID(),
    stationId: station.id,
    stationName: station.name,
    state: "waiting",
    version: 1,
    requestedAt: now,
    lastChangedAt: now,
    channelId,
  };

  // Reserve the station before the first await. Two simultaneous rings from
  // the same station therefore cannot both create active requests.
  requestsById.set(request.id, request);
  activeRequestIdByStation.set(stationId, request.id);

  try {
    await publishRequestCard(request);
    return request;
  } catch (error) {
    requestsById.delete(request.id);
    releaseStationReservation(request);
    throw error;
  }
};

const closeRequest = async (
  request: HelpdeskRequest,
  reason: CloseReason,
  closedByName: string,
): Promise<void> => {
  request.state = "closed";
  request.closeReason = reason;
  request.closedAt = new Date();
  request.closedByName = closedByName;
  markChanged(request);

  await publishRequestCard(request);
  releaseStationReservation(request);
};

// endregion

// region Card actions

app.on("card.action", async ({ activity }) => {
  console.log("Card action received.");
  const data = activity.value?.action?.data as RequestActionData | undefined;

  if (
    !data?.action ||
    !data.actionId ||
    !data.requestId ||
    data.version === undefined
  ) {
    return actionMessage("The Helpdesk Bell action was invalid or incomplete.");
  }

  purgeOldActionIds();

  if (processedActionIds.has(data.actionId)) {
    return actionMessage("That action was already processed.");
  }

  const request = getRequest(data.requestId);
  if (!request) {
    rememberAction(data.actionId);
    return actionMessage("That request no longer exists.");
  }

  if (data.version !== request.version) {
    await publishRequestCard(request);
    rememberAction(data.actionId);

    const owner = request.assignedToName
      ? ` It is currently assigned to ${request.assignedToName}.`
      : "";

    return actionMessage(`Someone else updated this request.${owner}`);
  }

  if (request.state === "closed") {
    rememberAction(data.actionId);
    return actionMessage("That request is already closed.");
  }

  const userId =
    activity.from?.aadObjectId ?? activity.from?.id ?? "unknown-user";
  const userName = activity.from?.name ?? "Unknown technician";

  switch (data.action) {
    case "take": {
      if (request.state !== "waiting") {
        rememberAction(data.actionId);
        return actionMessage("This request has already been assigned.");
      }

      request.state = "assigned";
      request.assignedToId = userId;
      request.assignedToName = userName;
      request.assignedAt = new Date();
      markChanged(request);
      rememberAction(data.actionId);

      await publishRequestCard(request);
      return actionMessage(`Request assigned to ${userName}.`);
    }

    case "takeover": {
      if (request.state !== "assigned") {
        rememberAction(data.actionId);
        return actionMessage("Only an assigned request can be taken over.");
      }

      if (request.assignedToId === userId) {
        rememberAction(data.actionId);
        return actionMessage("You already own this request.");
      }

      request.assignedToId = userId;
      request.assignedToName = userName;
      request.assignedAt = new Date();
      markChanged(request);
      rememberAction(data.actionId);

      await publishRequestCard(request);
      return actionMessage(`Request transferred to ${userName}.`);
    }

    case "release": {
      if (request.state !== "assigned") {
        rememberAction(data.actionId);
        return actionMessage("This request is not currently assigned.");
      }

      if (request.assignedToId !== userId) {
        rememberAction(data.actionId);
        return actionMessage(
          "Only the assigned technician can release this request. Use Take Over if you are taking ownership.",
        );
      }

      request.state = "waiting";
      request.assignedToId = undefined;
      request.assignedToName = undefined;
      request.assignedAt = undefined;
      markChanged(request);
      rememberAction(data.actionId);

      await publishRequestCard(request);
      return actionMessage("Request released back to the team.");
    }

    case "complete": {
      if (request.state !== "assigned") {
        rememberAction(data.actionId);
        return actionMessage(
          "The request must be assigned before it can be completed.",
        );
      }

      if (request.assignedToId !== userId) {
        rememberAction(data.actionId);
        return actionMessage(
          "Only the assigned technician can complete this request.",
        );
      }

      rememberAction(data.actionId);
      await closeRequest(request, "completed", userName);
      return actionMessage("Request completed.");
    }

    case "cancel": {
      if (request.state !== "waiting") {
        rememberAction(data.actionId);
        return actionMessage("Only a waiting request can be cancelled.");
      }

      rememberAction(data.actionId);
      await closeRequest(request, "cancelled", userName);
      return actionMessage("Request cancelled.");
    }
  }
});

// endregion

// region Assignment expiration

setInterval(async () => {
  const now = Date.now();
  const expiredRequests = getActiveRequests().filter(
    (request) =>
      request.state === "assigned" &&
      request.assignedAt !== undefined &&
      now - request.assignedAt.getTime() >= ASSIGNMENT_TIMEOUT_MS,
  );

  for (const candidate of expiredRequests) {
    const expectedVersion = candidate.version;
    const request = requestsById.get(candidate.id);

    if (
      !request ||
      request.state !== "assigned" ||
      request.version !== expectedVersion ||
      !request.assignedAt ||
      Date.now() - request.assignedAt.getTime() < ASSIGNMENT_TIMEOUT_MS
    ) {
      continue;
    }

    await closeRequest(request, "assignment-timeout", "Helpdesk Bell");
  }
}, EXPIRATION_CHECK_MS);

// endregion

// region Chat commands

app.on("message", async (context) => {
  const text = stripMentionsText(context.activity).trim().toLowerCase();
  const [command, stationId] = text.split(/\s+/, 2);

  switch (command) {
    case "ring": {
      const targetStationId = stationId || "stafford-bell-1";

      try {
        await createRequest(targetStationId, notificationChannelId);
      } catch (error) {
        await context.send(
          error instanceof Error ? error.message : "Unable to create request.",
        );
      }
      return;
    }

    case "status": {
      const activeRequests = getActiveRequests();
      if (activeRequests.length === 0) {
        await context.send("Nobody is currently waiting.");
        return;
      }

      for (const request of activeRequests) {
        await publishRequestCard(request);
      }
      return;
    }

    case "stations": {
      const stationList = [...stations.values()]
        .filter((station) => station.enabled)
        .map((station) => `- **${station.id}**: ${station.name}`)
        .join("\n");

      await context.send(`Available bell stations:\n${stationList}`);
      return;
    }

    case "reset": {
      const activeRequests = stationId
        ? [getActiveRequestForStation(stationId)].filter(
            (request): request is HelpdeskRequest => request !== undefined,
          )
        : getActiveRequests();

      if (activeRequests.length === 0) {
        await context.send("There are no active requests to reset.");
        return;
      }

      const resetByName = context.activity.from?.name ?? "System";
      for (const request of activeRequests) {
        await closeRequest(request, "cancelled", resetByName);
      }
      return;
    }

    default:
      await context.send(
        "Commands: **ring [station-id]**, **status**, **stations**, **reset [station-id]**.",
      );
  }
});

// endregion

export default app;
export const ringStation = async (
  stationId: string,
): Promise<HelpdeskRequest> => {
  const station = stations.get(stationId);

  if (!station) {
    throw new Error(`Unknown Helpdesk Bell station: ${stationId}`);
  }

  if (!station.enabled) {
    throw new Error(`${station.name} is disabled.`);
  }

  return createRequest(station.id, notificationChannelId);
};
export interface StationWorkflowState {
  stationId: string;
  state: "idle" | "waiting" | "assigned";
  version: number;
  assignedToName?: string;
}
export const getStationWorkflowState = (
  stationId: string,
): StationWorkflowState => {
  const station = getStation(stationId);

  if (!station) {
    throw new Error(`Unknown or disabled Helpdesk Bell station: ${stationId}`);
  }

  const request = getActiveRequestForStation(stationId);

  if (!request) {
    return {
      stationId,
      state: "idle",
      version: 0,
    };
  }

  switch (request.state) {
    case "waiting":
      return {
        stationId,
        state: "waiting",
        version: request.version,
      };

    case "assigned":
      return {
        stationId,
        state: "assigned",
        version: request.version,
        assignedToName: request.assignedToName,
      };

    case "closed":
      return {
        stationId,
        state: "idle",
        version: request.version,
      };
  }
};
