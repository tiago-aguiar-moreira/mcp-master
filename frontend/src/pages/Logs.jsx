import { useState } from "react";
import { keepPreviousData, useQuery } from "@tanstack/react-query";
import { ChevronLeft, ChevronRight, RefreshCw, ScrollText, X } from "lucide-react";
import { getLog, listLogs, listServers } from "../api";
import { formatLogTime, prettyJson } from "../lib/format";
import { Card, CodeBlock, EmptyState, ErrorAlert, PageHeader, Skeleton, TableSkeleton } from "../components/ui";

const PAGE_SIZE = 25;

function StatusTag({ log }) {
  if (log.statusCode == null) return <span className="tag tag-bad">{log.isError ? "falha" : "-"}</span>;
  return <span className={`tag ${log.isError || log.statusCode >= 400 ? "tag-bad" : "tag-ok"}`}>{log.statusCode}</span>;
}

export default function Logs() {
  const [serverId, setServerId] = useState("");
  const [tool, setTool] = useState("");
  const [errorsOnly, setErrorsOnly] = useState(false);
  const [page, setPage] = useState(1);
  const [selectedId, setSelectedId] = useState(null);

  const servers = useQuery({ queryKey: ["servers"], queryFn: listServers });
  const filters = { serverId, tool: tool.trim(), errorsOnly, page, pageSize: PAGE_SIZE };
  const logs = useQuery({
    queryKey: ["logs", filters],
    queryFn: () => listLogs(filters),
    placeholderData: keepPreviousData,
    staleTime: 0,
  });

  const changeFilter = (setter) => (value) => {
    setter(value);
    setPage(1);
  };

  const total = logs.data?.total ?? 0;
  const items = logs.data?.items ?? [];
  const first = total === 0 ? 0 : (page - 1) * PAGE_SIZE + 1;
  const last = Math.min(page * PAGE_SIZE, total);
  // Sugestões de ferramenta a partir do que está na página atual.
  const toolNames = [...new Set(items.map((l) => l.toolName))].sort();

  return (
    <div>
      <PageHeader
        title="Logs"
        subtitle="Chamadas de ferramentas dos últimos 30 dias."
        actions={
          <button type="button" className="btn btn-secondary" onClick={() => logs.refetch()} disabled={logs.isFetching}>
            <RefreshCw size={15} aria-hidden />
            Atualizar
          </button>
        }
      />

      <div className="mb-3 flex flex-wrap items-end gap-3">
        <div>
          <label className="label" htmlFor="log-server">
            Servidor
          </label>
          <select id="log-server" className="input w-auto py-1.5 text-sm" value={serverId} onChange={(e) => changeFilter(setServerId)(e.target.value)}>
            <option value="">Todos</option>
            {(servers.data ?? []).map((s) => (
              <option key={s.id} value={s.id}>
                {s.name} ({s.slug})
              </option>
            ))}
          </select>
        </div>
        <div>
          <label className="label" htmlFor="log-tool">
            Ferramenta
          </label>
          <input
            id="log-tool"
            className="input w-56 py-1.5 font-mono text-sm"
            list="log-tool-names"
            placeholder="todas"
            value={tool}
            onChange={(e) => changeFilter(setTool)(e.target.value)}
          />
          <datalist id="log-tool-names">
            {toolNames.map((t) => (
              <option key={t} value={t} />
            ))}
          </datalist>
        </div>
        <label className="inline-flex cursor-pointer items-center gap-2 pb-2 text-sm">
          <input
            type="checkbox"
            className="h-4 w-4 accent-[rgb(var(--primary))]"
            checked={errorsOnly}
            onChange={(e) => changeFilter(setErrorsOnly)(e.target.checked)}
          />
          Só erros
        </label>
      </div>

      {logs.isPending ? (
        <TableSkeleton rows={4} cols={5} />
      ) : logs.isError ? (
        <ErrorAlert error={logs.error} />
      ) : items.length === 0 ? (
        <EmptyState
          icon={ScrollText}
          title="Nenhuma chamada registrada"
          text={
            serverId || tool || errorsOnly
              ? "Nenhuma chamada corresponde aos filtros."
              : "As chamadas que o Claude fizer às ferramentas aparecem aqui."
          }
          action={
            <button type="button" className="btn btn-secondary" onClick={() => logs.refetch()}>
              <RefreshCw size={15} aria-hidden />
              Atualizar
            </button>
          }
        />
      ) : (
        <>
          <div className={`card overflow-x-auto transition-opacity duration-200 ${logs.isPlaceholderData ? "opacity-60" : ""}`}>
            <table className="table-base [&_td]:align-middle">
              <thead>
                <tr>
                  <th>Quando</th>
                  <th>Servidor</th>
                  <th>Ferramenta</th>
                  <th>Status</th>
                  <th className="!text-right">Duração</th>
                </tr>
              </thead>
              <tbody>
                {items.map((log) => (
                  <tr
                    key={log.id}
                    tabIndex={0}
                    aria-selected={selectedId === log.id}
                    onClick={() => setSelectedId(log.id)}
                    onKeyDown={(e) => (e.key === "Enter" || e.key === " ") && (e.preventDefault(), setSelectedId(log.id))}
                    className={`cursor-pointer transition-colors duration-200 ${
                      selectedId === log.id ? "bg-primary-soft" : "hover:bg-primary-soft/40"
                    }`}
                  >
                    <td className="whitespace-nowrap tabular-nums">{formatLogTime(log.at)}</td>
                    <td className="font-mono text-[0.8125rem]">{log.serverSlug}</td>
                    <td className="font-mono text-[0.8125rem]">{log.toolName}</td>
                    <td>
                      <StatusTag log={log} />
                    </td>
                    <td className="whitespace-nowrap text-right tabular-nums">{log.durationMs} ms</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
          <div className="mt-3 flex items-center justify-between gap-2">
            <span className="text-sm text-muted tabular-nums">
              {first}–{last} de {total}
            </span>
            <div className="flex gap-1">
              <button type="button" className="btn btn-secondary px-2.5" onClick={() => setPage((p) => p - 1)} disabled={page <= 1} aria-label="Página anterior">
                <ChevronLeft size={16} aria-hidden />
              </button>
              <button type="button" className="btn btn-secondary px-2.5" onClick={() => setPage((p) => p + 1)} disabled={last >= total} aria-label="Próxima página">
                <ChevronRight size={16} aria-hidden />
              </button>
            </div>
          </div>
        </>
      )}

      {selectedId != null && <LogDetail id={selectedId} onClose={() => setSelectedId(null)} />}
    </div>
  );
}

function LogDetail({ id, onClose }) {
  const log = useQuery({ queryKey: ["log", id], queryFn: () => getLog(id), staleTime: Infinity });
  const close = (
    <button type="button" className="btn btn-ghost" onClick={onClose} aria-label="Fechar detalhe">
      <X size={16} aria-hidden />
    </button>
  );

  if (log.isPending) {
    return (
      <Card className="mt-5" actions={close}>
        <div className="space-y-2">
          <Skeleton className="h-4 w-1/2" />
          <Skeleton className="h-24" />
        </div>
      </Card>
    );
  }
  if (log.isError) {
    return (
      <Card className="mt-5" actions={close}>
        <ErrorAlert error={log.error} />
      </Card>
    );
  }

  const l = log.data;
  const title = [
    l.toolName,
    formatLogTime(l.at),
    l.statusCode != null ? `HTTP ${l.statusCode}` : l.isError ? "falha" : null,
    `${l.durationMs} ms`,
  ]
    .filter(Boolean)
    .join(" · ");

  return (
    <Card className="mt-5 animate-fade-in" title={<span className="font-mono">{title}</span>} actions={close}>
      {l.url && (
        <p className="mb-3 break-all font-mono text-[0.8125rem] text-muted">
          {l.httpMethod} {l.url}
        </p>
      )}
      <div className="grid gap-4 lg:grid-cols-2">
        <div className="min-w-0">
          <p className="label">Argumentos enviados pela LLM</p>
          <CodeBlock label="Argumentos">{prettyJson(l.argumentsJson) || "{}"}</CodeBlock>
        </div>
        <div className="min-w-0">
          <p className="label">Resposta</p>
          <CodeBlock label="Resposta">{l.responseExcerpt ? prettyJson(l.responseExcerpt) : "(sem resposta)"}</CodeBlock>
        </div>
      </div>
    </Card>
  );
}
