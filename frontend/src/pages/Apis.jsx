import { useState } from "react";
import { Link, useNavigate } from "react-router";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { CircleCheck, Download, Pencil, Plug, Plus } from "lucide-react";
import { createApi, deleteApi, importSpec, listApis, updateApi } from "../api";
import { formatWhen } from "../lib/format";
import ApiForm from "../components/ApiForm";
import ImportPanel, { summaryText } from "../components/ImportPanel";
import { EmptyState, ErrorAlert, Notice, PageHeader, TableSkeleton } from "../components/ui";

export default function Apis() {
  const qc = useQueryClient();
  const navigate = useNavigate();
  const apis = useQuery({ queryKey: ["apis"], queryFn: listApis });
  // panel: null | { kind: "new" } | { kind: "edit", api } | { kind: "import", api }
  const [panel, setPanel] = useState(null);
  const [summary, setSummary] = useState(null);

  const save = useMutation({
    mutationFn: async ({ api, data, importAfter }) => {
      const saved = api ? await updateApi(api.id, data) : await createApi(data);
      if (!importAfter) return { saved };
      try {
        return { saved, summary: await importSpec(saved.id) };
      } catch (err) {
        return { saved, importError: err };
      }
    },
    onSuccess: ({ saved, summary: s, importError }, { api }) => {
      qc.invalidateQueries({ queryKey: ["apis"] });
      setPanel(null);
      if (s || importError) navigate(`/apis/${saved.id}`, { state: { importSummary: s, importError: importError?.message } });
      else if (!api) navigate(`/apis/${saved.id}`);
    },
  });

  const remove = useMutation({
    mutationFn: (id) => deleteApi(id),
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: ["apis"] });
      setPanel(null);
    },
  });

  const openPanel = (p) => {
    save.reset();
    remove.reset();
    setSummary(null);
    setPanel(p);
  };

  const list = apis.data ?? [];

  return (
    <div>
      <PageHeader
        title="APIs"
        subtitle="Sistemas cujos endpoints viram ferramentas."
        actions={
          <button type="button" className="btn btn-primary" onClick={() => openPanel({ kind: "new" })}>
            <Plus size={16} aria-hidden />
            Nova API
          </button>
        }
      />

      {summary && (
        <div className="mb-4">
          <Notice tone="ok" icon={CircleCheck}>
            Importação de <b>{summary.name}</b>: {summaryText(summary.result)}. Operações novas entram desativadas.
          </Notice>
        </div>
      )}

      {apis.isPending ? (
        <TableSkeleton rows={2} cols={5} />
      ) : apis.isError ? (
        <ErrorAlert error={apis.error} />
      ) : list.length === 0 ? (
        panel?.kind !== "new" && (
          <EmptyState
            icon={Plug}
            title="Nenhuma API cadastrada"
            text="Cadastre uma API com a URL da spec OpenAPI para transformar os endpoints dela em ferramentas MCP."
            action={
              <button type="button" className="btn btn-primary" onClick={() => openPanel({ kind: "new" })}>
                <Plus size={16} aria-hidden />
                Nova API
              </button>
            }
          />
        )
      ) : (
        <div className="card overflow-x-auto">
          <table className="table-base [&_td]:align-middle">
            <thead>
              <tr>
                <th>Nome</th>
                <th>URL base</th>
                <th>Ferramentas ativas</th>
                <th>Última importação</th>
                <th>Credencial</th>
                <th className="w-px">
                  <span className="sr-only">Ações</span>
                </th>
              </tr>
            </thead>
            <tbody>
              {list.map((api) => (
                <tr key={api.id} className="transition-colors duration-200 hover:bg-primary-soft/40">
                  <td>
                    <Link to={`/apis/${api.id}`} className="font-semibold text-fg no-underline hover:text-primary">
                      {api.name}
                    </Link>
                  </td>
                  <td className="max-w-[320px] truncate font-mono text-[0.8125rem]" title={api.baseUrl}>
                    {api.baseUrl}
                  </td>
                  <td className="whitespace-nowrap">
                    {api.enabledCount} de {api.operationCount}
                  </td>
                  <td className="whitespace-nowrap">
                    {api.lastImportedAt ? formatWhen(api.lastImportedAt) : <span className="text-muted">nunca</span>}
                  </td>
                  <td>
                    {api.hasCredential ? (
                      <span className="tag tag-ok">configurada</span>
                    ) : (
                      <span className="tag tag-warn">ausente</span>
                    )}
                  </td>
                  <td>
                    <div className="flex justify-end gap-1">
                      <button
                        type="button"
                        className="btn btn-ghost"
                        onClick={() => openPanel({ kind: "import", api })}
                        title="Importar spec"
                      >
                        <Download size={15} aria-hidden />
                        <span className="hidden lg:inline">Importar spec</span>
                      </button>
                      <button
                        type="button"
                        className="btn btn-ghost"
                        onClick={() => openPanel({ kind: "edit", api })}
                        aria-label={`Editar ${api.name}`}
                        title="Editar"
                      >
                        <Pencil size={15} aria-hidden />
                      </button>
                    </div>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}

      {panel && (
        <div className="mt-5">
          {panel.kind === "import" ? (
            <ImportPanel
              key={panel.api.id}
              api={panel.api}
              onCancel={() => setPanel(null)}
              onDone={(result) => {
                setPanel(null);
                setSummary({ name: panel.api.name, result });
              }}
            />
          ) : (
            <ApiForm
              key={panel.kind === "edit" ? panel.api.id : "new"}
              api={panel.kind === "edit" ? panel.api : null}
              busy={save.isPending || remove.isPending}
              error={save.error || remove.error}
              onCancel={() => setPanel(null)}
              onSubmit={(data, { importAfter }) =>
                save.mutate({ api: panel.kind === "edit" ? panel.api : null, data, importAfter })
              }
              onDelete={
                panel.kind === "edit"
                  ? () => {
                      if (window.confirm(`Excluir a API ${panel.api.name}? As operações e os vínculos com servidores serão apagados.`))
                        remove.mutate(panel.api.id);
                    }
                  : undefined
              }
            />
          )}
        </div>
      )}
    </div>
  );
}
