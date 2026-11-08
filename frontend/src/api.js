// Cliente da API administrativa. Erros da API vêm como { error: "<mensagem em pt-BR>" }.
export class ApiError extends Error {
  constructor(status, message) {
    super(message);
    this.status = status;
  }
}

async function request(method, path, body) {
  const res = await fetch(`/api${path}`, {
    method,
    credentials: "same-origin",
    headers: body !== undefined ? { "Content-Type": "application/json" } : {},
    body: body !== undefined ? JSON.stringify(body) : undefined,
  });
  if (res.status === 401) {
    // Sessão do Easy Auth expirou: recarregar faz o App Service redirecionar para o login.
    window.location.reload();
    return new Promise(() => {});
  }
  if (!res.ok) {
    const data = await res.json().catch(() => null);
    throw new ApiError(res.status, data?.error || `Falha na requisição (HTTP ${res.status}).`);
  }
  if (res.status === 204) return null;
  const text = await res.text();
  return text ? JSON.parse(text) : null;
}

const qs = (params) => {
  const entries = Object.entries(params).filter(([, v]) => v !== undefined && v !== null && v !== "" && v !== false);
  return entries.length ? `?${new URLSearchParams(entries).toString()}` : "";
};

// APIs e operações
export const listApis = () => request("GET", "/apis");
export const getApi = (id) => request("GET", `/apis/${id}`);
export const createApi = (data) => request("POST", "/apis", data);
export const updateApi = (id, data) => request("PUT", `/apis/${id}`, data);
export const deleteApi = (id) => request("DELETE", `/apis/${id}`);
// Sem specJson a API baixa a spec pela specUrl cadastrada.
export const importSpec = (id, specJson) => request("POST", `/apis/${id}/import`, specJson ? { specJson } : {});
export const listOperations = (apiId) => request("GET", `/apis/${apiId}/operations`);
export const patchOperation = (id, data) => request("PATCH", `/operations/${id}`, data);

// Servidores MCP
export const listServers = () => request("GET", "/servers");
export const getServer = (id) => request("GET", `/servers/${id}`);
export const createServer = (data) => request("POST", "/servers", data);
export const updateServer = (id, data) => request("PUT", `/servers/${id}`, data);
export const deleteServer = (id) => request("DELETE", `/servers/${id}`);
export const linkOperations = (id, operationIds) => request("PUT", `/servers/${id}/operations`, { operationIds });
export const generateToken = (id) => request("POST", `/servers/${id}/token`);

// Logs
export const listLogs = ({ serverId, tool, errorsOnly, page, pageSize }) =>
  request("GET", `/logs${qs({ serverId, tool, errorsOnly, page, pageSize })}`);
export const getLog = (id) => request("GET", `/logs/${id}`);
